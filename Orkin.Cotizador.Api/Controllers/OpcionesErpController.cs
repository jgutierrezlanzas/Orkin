using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orkin.Cotizador.Api.DTOs;
using Orkin.Cotizador.Api.Extensions;
using Orkin.Cotizador.Core.Domain.Comun;
using Orkin.Cotizador.Core.Domain.Entidades;
using Orkin.Cotizador.Core.Infrastructure.Persistence;

namespace Orkin.Cotizador.Api.Controllers;

/// <summary>
/// Opciones legibles para los códigos ERP que el WinForms capturaba a ciegas. Todo sale de las
/// vistas <c>vv*</c> existentes: no se copian catálogos (D-20), no hay tablas paralelas (D-22) y
/// esta es la única API de opciones (D-21). Lo que se guarda en la plantilla sigue siendo el código.
/// </summary>
[ApiController]
[Route("api/catalogos/opciones-erp")]
[Produces("application/json")]
[Authorize("CATALOGOS.VER")]
public sealed class OpcionesErpController : ControllerBase
{
    private const string Activo = "SI";
    // vvClientes y vvArticulos usan 'S'; vvTipoServicios y vvTecnicos usan 'SI'. Verificados en
    // SINCOERPORKIN: 935, 201, 43 y 14 filas activas respectivamente (consulta de solo lectura).
    private const string ActivoCorto = "S";
    // Georreferencia de vvLocacionesClientes: de 1.888 filas, 20 tienen latitud y longitud
    // dentro de Nicaragua; el resto son 0, NULL o centinelas (±1, ±2). Solo se muestran esas.
    private const decimal LatitudNicaraguaMin = 10m;
    private const decimal LatitudNicaraguaMax = 16m;
    private const decimal LongitudNicaraguaMin = -88m;
    private const decimal LongitudNicaraguaMax = -82m;
    private readonly CotizadorDbContext _contexto;

    public OpcionesErpController(CotizadorDbContext contexto)
    {
        _contexto = contexto;
    }

    [HttpGet]
    public async Task<IResult> Listar(
        [FromQuery] string? cliente = null,
        CancellationToken cancellationToken = default)
    {
        // El detalle de la locación es el NOMBRE del cliente, no su código: el combo debe leerse
        // solo. Si el cliente ya no está en vvClientes se conserva el código como último recurso.
        // Los campos de contacto/georreferencia se proyectan crudos y se componen en memoria:
        // EF no traduciría los formateadores a SQL y el catálogo sigue siendo solo lectura.
        var locacionesCrudas = await (
            from l in _contexto.VistaLocacionErp.AsNoTracking()
            where l.Activo == Activo &&
                  (string.IsNullOrWhiteSpace(cliente) || l.Cliente == cliente.Trim())
            join c in _contexto.VistaClienteErp.AsNoTracking() on l.Cliente equals c.Cliente into clientesJoin
            from c in clientesJoin.DefaultIfEmpty()
            orderby l.Codigo
            select new
            {
                l.Codigo,
                Nombre = string.IsNullOrWhiteSpace(l.Nombre) ? l.Codigo : l.Nombre!,
                Cliente = c == null || string.IsNullOrWhiteSpace(c.NombreCliente) ? l.Cliente : c.NombreCliente,
                l.Contacto1,
                l.Contacto2,
                l.Contacto3,
                l.Telefono,
                l.Convencional,
                l.Correo1,
                l.Correo2,
                l.Correo3,
                l.ZonaBarrio,
                l.CodigoDepartamento,
                l.CodigoMunicipio,
                l.Latitud,
                l.Longitud
            })
            .ToListAsync(cancellationToken);

        var locaciones = locacionesCrudas
            .Select(l => new OpcionErpResponse(
                Codigo: l.Codigo,
                Descripcion: l.Nombre,
                Detalle: l.Cliente,
                Contactos: Unir(l.Contacto1, l.Contacto2, l.Contacto3),
                Telefono: Unir(l.Telefono, l.Convencional),
                Correo: Unir(l.Correo1, l.Correo2, l.Correo3),
                Ubicacion: DescribirUbicacion(l.ZonaBarrio, l.CodigoDepartamento, l.CodigoMunicipio),
                Coordenadas: FormatearCoordenadas(l.Latitud, l.Longitud)))
            .ToList();

        var vehiculos = await _contexto.VistaVehiculoErp
            .AsNoTracking()
            .Where(v => v.Activo == Activo)
            .OrderBy(v => v.Codigo)
            .Select(v => new OpcionErpResponse(
                v.Codigo,
                string.IsNullOrWhiteSpace(v.Descripcion) ? v.Codigo : v.Descripcion!,
                DetalleVehiculo(v.Placa, v.TipoVehiculo)))
            .ToListAsync(cancellationToken);

        var plagas = await ListarOpcionSimpleAsync(_contexto.VistaPlagaErp, cancellationToken);
        var ubicaciones = await ListarOpcionSimpleAsync(_contexto.VistaUbicacionErp, cancellationToken);

        var dosificaciones = await _contexto.VistaDosificacionErp
            .AsNoTracking()
            .Where(v => v.Activo == Activo)
            .OrderBy(v => v.Codigo)
            .Select(v => new OpcionErpResponse(
                v.Codigo,
                string.IsNullOrWhiteSpace(v.Descripcion) ? v.Codigo : v.Descripcion!,
                v.Cantidad.HasValue
                    ? v.Cantidad.Value.ToString("0.########", CultureInfo.InvariantCulture)
                    : null,
                v.CodigoUnidadMedida))
            .ToListAsync(cancellationToken);

        var metodos = await ListarOpcionSimpleAsync(_contexto.VistaMetodoAplicacionErp, cancellationToken);

        var frecuencias = await _contexto.VistaFrecuenciaErp
            .AsNoTracking()
            .Where(v => v.Activo == Activo)
            .OrderBy(v => v.Codigo)
            .Select(v => new OpcionErpResponse(
                v.Codigo,
                string.IsNullOrWhiteSpace(v.Descripcion) ? v.Codigo : v.Descripcion!,
                v.NumeroServicios.HasValue
                    ? v.NumeroServicios.Value.ToString(CultureInfo.InvariantCulture)
                    : null))
            .ToListAsync(cancellationToken);

        var equipos = await ListarOpcionSimpleAsync(_contexto.VistaEquipoErp, cancellationToken);

        // Fase 5: las bodegas salen de vvBodegas, la misma vista que validaba el WinForms. No se
        // copian a una tabla propia y tampoco se crea un endpoint nuevo (D-20/D-21).
        var bodegas = await _contexto.VistaBodegaErp
            .AsNoTracking()
            .Where(b => b.Activo == Activo)
            .OrderBy(b => b.Codigo)
            .Select(b => new OpcionErpResponse(
                b.Codigo,
                string.IsNullOrWhiteSpace(b.Descripcion) ? b.Codigo : b.Descripcion!,
                b.BodegaPrincipal == "SI" ? "Principal" : null))
            .ToListAsync(cancellationToken);

        // Catálogos que antes se duplicaban en dbo.* y que el cotizador ahora consume por código
        // (D-24). Todo sale de las mismas vv*: CAT_CLIENTE, DESCRIPCION/TIPOACTIVIDAD, INICIALES y
        // COSTO_UNITARIO/UNIDAD_VENTA/CLASIFICACION. Unidades y clasificaciones se derivan de los
        // propios artículos para no crear un catálogo paralelo con los 12/10 códigos descartados.
        var clientes = await _contexto.VistaClienteErp
            .AsNoTracking()
            .Where(c => c.Activo == ActivoCorto)
            .OrderBy(c => c.Cliente)
            .Select(c => new OpcionErpResponse(
                c.Cliente,
                string.IsNullOrWhiteSpace(c.NombreCliente) ? c.Cliente : c.NombreCliente!,
                null,
                null,
                c.CategoriaCliente))
            .ToListAsync(cancellationToken);

        var tiposServicio = await _contexto.VistaTipoServicioErp
            .AsNoTracking()
            .Where(v => v.Activo == Activo)
            .OrderBy(v => v.Codigo)
            .Select(v => new OpcionErpResponse(
                v.Codigo,
                string.IsNullOrWhiteSpace(v.Descripcion) ? v.Codigo : v.Descripcion!,
                v.TipoActividad))
            .ToListAsync(cancellationToken);

        var tecnicos = await _contexto.VistaTecnicoErp
            .AsNoTracking()
            .Where(v => v.Activo == Activo)
            .OrderBy(v => v.Codigo)
            .Select(v => new OpcionErpResponse(
                v.Codigo,
                string.IsNullOrWhiteSpace(v.NombreCompleto) ? v.Codigo : v.NombreCompleto!,
                v.Iniciales))
            .ToListAsync(cancellationToken);

        var articulos = await _contexto.VistaArticuloErp
            .AsNoTracking()
            .Where(a => a.Activo == ActivoCorto)
            .OrderBy(a => a.CodigoArticulo)
            .Select(a => new OpcionErpResponse(
                a.CodigoArticulo,
                !string.IsNullOrWhiteSpace(a.DescripArticulo)
                    ? a.DescripArticulo!
                    : (string.IsNullOrWhiteSpace(a.Descripcion) ? a.CodigoArticulo : a.Descripcion!),
                a.Amortizable,
                a.UnidadVenta,
                a.Clasificacion,
                a.CostoUnitario))
            .ToListAsync(cancellationToken);

        var activosAmortizables = articulos
            .Where(a => string.Equals(a.Detalle, Activo, StringComparison.OrdinalIgnoreCase))
            .ToList();

        var unidades = articulos
            .Where(a => !string.IsNullOrWhiteSpace(a.UnidadMedida))
            .GroupBy(a => a.UnidadMedida!, StringComparer.OrdinalIgnoreCase)
            .Select(g => new OpcionErpResponse(g.Key, g.Key))
            .OrderBy(o => o.Codigo)
            .ToList();

        var clasificaciones = articulos
            .Where(a => !string.IsNullOrWhiteSpace(a.Clasificacion))
            .GroupBy(a => a.Clasificacion!, StringComparer.OrdinalIgnoreCase)
            .Select(g => new OpcionErpResponse(g.Key, g.Key))
            .OrderBy(o => o.Codigo)
            .ToList();

        var respuesta = new OpcionesErpResponse(
            locaciones, vehiculos, plagas, ubicaciones, dosificaciones, metodos, frecuencias, equipos, bodegas,
            clientes, tiposServicio, tecnicos, articulos, activosAmortizables, unidades, clasificaciones);
        return ApiResponse<OpcionesErpResponse>.Ok(respuesta).AHttp();
    }

    private static async Task<List<OpcionErpResponse>> ListarOpcionSimpleAsync<TEntidad>(
        DbSet<TEntidad> origen,
        CancellationToken cancellationToken)
        where TEntidad : class, IOpcionErpView
    {
        return await origen
            .AsNoTracking()
            .Where(v => v.Activo == Activo)
            .OrderBy(v => v.Codigo)
            .Select(v => new OpcionErpResponse(
                v.Codigo,
                string.IsNullOrWhiteSpace(v.Descripcion) ? v.Codigo : v.Descripcion!))
            .ToListAsync(cancellationToken);
    }

    /// <summary>Junta los valores no vacíos del ERP en un solo texto legible.</summary>
    private static string? Unir(params string?[] valores)
    {
        var partes = valores
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Select(v => v!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return partes.Length == 0 ? null : string.Join(" · ", partes);
    }

    private static string? DescribirUbicacion(string? zona, string? departamento, string? municipio)
    {
        var partes = new List<string>();
        if (!string.IsNullOrWhiteSpace(zona))
        {
            partes.Add(zona.Trim());
        }

        var dep = string.IsNullOrWhiteSpace(departamento) ? null : departamento.Trim();
        var mun = string.IsNullOrWhiteSpace(municipio) ? null : municipio.Trim();
        if (dep != null || mun != null)
        {
            partes.Add($"D.{dep ?? "-"} / M.{mun ?? "-"}");
        }

        return partes.Count == 0 ? null : string.Join(" · ", partes);
    }

    /// <summary>
    /// Muestra la georreferencia solo si ambas columnas caen en el rango de Nicaragua. Los ceros,
    /// nulos y centinelas que hay en el ERP se dejan sin dato en lugar de pintarse como coordenadas.
    /// </summary>
    private static string? FormatearCoordenadas(decimal? latitud, decimal? longitud)
    {
        if (!latitud.HasValue || !longitud.HasValue)
        {
            return null;
        }

        var lat = latitud.Value;
        var lon = longitud.Value;
        if (lat < LatitudNicaraguaMin || lat > LatitudNicaraguaMax ||
            lon < LongitudNicaraguaMin || lon > LongitudNicaraguaMax)
        {
            return null;
        }

        return $"{lat.ToString("F6", CultureInfo.InvariantCulture)}, " +
               $"{lon.ToString("F6", CultureInfo.InvariantCulture)}";
    }

    private static string? DetalleVehiculo(string? placa, string? tipo)
    {
        var partes = new[] { placa, tipo }
            .Where(p => !string.IsNullOrWhiteSpace(p) && !p!.Trim().Equals("ND", StringComparison.OrdinalIgnoreCase))
            .Select(p => p!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return partes.Length == 0 ? null : string.Join(" · ", partes);
    }
}
