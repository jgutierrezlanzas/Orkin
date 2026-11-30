using System.Net.Http.Json;
using Orkin.Cotizador.UI.Web.Client.Models;

namespace Orkin.Cotizador.UI.Web.Client.Services;

/// <summary>Acceso a las tablas legacy de plantillas a través de la API única (D-22).</summary>
public sealed class PlantillaService
{
    private readonly HttpClient _http;

    public PlantillaService(HttpClient http)
    {
        _http = http;
    }

    public async Task<List<PlantillaModel>> ListarAsync(
        string? texto = null, string? cliente = null, bool soloActivas = true, string? estado = null)
    {
        var parametros = new List<string>();

        if (!string.IsNullOrWhiteSpace(texto))
        {
            parametros.Add($"texto={Uri.EscapeDataString(texto.Trim())}");
        }

        if (!string.IsNullOrWhiteSpace(cliente))
        {
            parametros.Add($"cliente={Uri.EscapeDataString(cliente.Trim())}");
        }

        parametros.Add($"soloActivas={soloActivas.ToString().ToLowerInvariant()}");

        if (!string.IsNullOrWhiteSpace(estado))
        {
            parametros.Add($"estado={Uri.EscapeDataString(estado.Trim().ToUpperInvariant())}");
        }

        var respuesta = await _http.GetFromJsonAsync<ApiResponse<List<PlantillaModel>>>(
            "api/plantillas?" + string.Join('&', parametros));
        return respuesta?.Datos ?? [];
    }

    /// <summary>
    /// Búsqueda paginada: el selector no carga las más de 3.000 plantillas de una vez y por defecto
    /// solo pide aprobadas.
    /// </summary>
    public async Task<PaginatedPlantillas> ListarPaginadoAsync(
        int pagina, int tamanio, string? texto = null, string? cliente = null,
        bool soloActivas = true, bool soloAprobadas = true,
        CancellationToken cancellationToken = default)
    {
        var parametros = new List<string>
        {
            $"pagina={pagina}",
            $"tamanio={tamanio}",
            $"soloActivas={soloActivas.ToString().ToLowerInvariant()}",
            $"soloAprobadas={soloAprobadas.ToString().ToLowerInvariant()}"
        };

        if (!string.IsNullOrWhiteSpace(texto))
        {
            parametros.Add($"texto={Uri.EscapeDataString(texto.Trim())}");
        }

        if (!string.IsNullOrWhiteSpace(cliente))
        {
            parametros.Add($"cliente={Uri.EscapeDataString(cliente.Trim())}");
        }

        var respuesta = await _http.GetFromJsonAsync<ApiResponse<PaginatedPlantillas>>(
            "api/plantillas/buscar?" + string.Join('&', parametros), cancellationToken);
        return respuesta?.Datos ?? new PaginatedPlantillas();
    }

    public async Task<PlantillaModel?> ObtenerAsync(long plantilla)
    {
        var respuesta = await _http.GetFromJsonAsync<ApiResponse<PlantillaModel>>($"api/plantillas/{plantilla}");
        return respuesta?.Datos;
    }

    public async Task<ApiResponse<PlantillaModel>?> GuardarAsync(PlantillaModel modelo, bool esEdicion)
    {
        var request = new
        {
            modelo.Cliente,
            modelo.Locacion,
            modelo.Direccion,
            modelo.Tecnico,
            modelo.Contacto,
            modelo.Telefono,
            modelo.Vehiculo,
            modelo.DescripcionTrabajo,
            modelo.Notas,
            // El legacy guarda SI/NO, pero el contrato de la API es bool. Mandar el texto tal cual
            // hacía que el enlazador fallara en silencio y el PUT llegara con el cuerpo nulo.
            Activo = string.Equals(modelo.Activo, "SI", StringComparison.OrdinalIgnoreCase),
            Detalles = modelo.Detalles.Select(d => new
            {
                d.CodigoArticulo,
                d.DescripArticulo,
                d.TipoPlaga,
                d.LugarTratar,
                d.Area,
                d.Concentracion,
                d.CodigoDosificacion,
                d.MetodoAplicacion,
                d.Cantidad,
                d.Umedida,
                d.CostoUnitario,
                d.MaximoPermitido
            }).ToList(),
            Servicios = modelo.Servicios.Select(s => new
            {
                s.CodigoServicio,
                s.CodigoFrecuencia
            }).ToList(),
            Equipos = modelo.Equipos.Select(e => new
            {
                e.CodigoEquipo,
                e.Utilizado
            }).ToList()
        };

        var response = esEdicion
            ? await _http.PutAsJsonAsync($"api/plantillas/{modelo.Plantilla}", request)
            : await _http.PostAsJsonAsync("api/plantillas", request);

        return await response.Content.ReadFromJsonAsync<ApiResponse<PlantillaModel>>();
    }

    /// <summary>Pide aprobación por correo y panel; no aprueba la plantilla.</summary>
    public async Task<ApiResponse<SolicitudAprobacionResultadoVista>?> SolicitarAprobacionAsync(long plantilla)
    {
        var respuesta = await _http.PostAsync($"api/plantillas/{plantilla}/solicitar-aprobacion", content: null);
        return await respuesta.Content.ReadFromJsonAsync<ApiResponse<SolicitudAprobacionResultadoVista>>();
    }

    public async Task<ApiResponse<PlantillaModel>?> CopiarAsync(long plantilla, string? descripcionTrabajo)
    {
        var response = await _http.PostAsJsonAsync(
            $"api/plantillas/{plantilla}/copiar", new { DescripcionTrabajo = descripcionTrabajo });
        return await response.Content.ReadFromJsonAsync<ApiResponse<PlantillaModel>>();
    }

    /// <summary>La API responde 204 SinContenido: no hay cuerpo que deserializar.</summary>
    public async Task<bool> DarDeBajaAsync(long plantilla)
    {
        var response = await _http.DeleteAsync($"api/plantillas/{plantilla}");
        return response.IsSuccessStatusCode;
    }

    public async Task<ApiResponse<PlantillaEstadoModel>?> AprobarAsync(long plantilla)
    {
        var response = await _http.PostAsJsonAsync($"api/plantillas/{plantilla}/aprobar", new { });
        return await response.Content.ReadFromJsonAsync<ApiResponse<PlantillaEstadoModel>>();
    }

    /// <summary>Pide un token a los autorizadores; no desbloquea ni emite el token acá.</summary>
    public async Task<ApiResponse<SolicitudAprobacionResultadoVista>?> SolicitarDesbloqueoAsync(long plantilla)
    {
        var respuesta = await _http.PostAsync($"api/plantillas/{plantilla}/solicitar-desbloqueo", content: null);
        return await respuesta.Content.ReadFromJsonAsync<ApiResponse<SolicitudAprobacionResultadoVista>>();
    }

    public async Task<ApiResponse<AutorizarDesbloqueoPlantillaModel>?> AutorizarDesbloqueoAsync(long plantilla)
    {
        var response = await _http.PostAsJsonAsync(
            $"api/plantillas/{plantilla}/autorizar-desbloqueo", new { });
        return await response.Content.ReadFromJsonAsync<ApiResponse<AutorizarDesbloqueoPlantillaModel>>();
    }

    public async Task<ApiResponse<PlantillaEstadoModel>?> DesbloquearAsync(long plantilla, string token)
    {
        var response = await _http.PostAsJsonAsync(
            $"api/plantillas/{plantilla}/desbloquear", new { Token = token });
        return await response.Content.ReadFromJsonAsync<ApiResponse<PlantillaEstadoModel>>();
    }
}
