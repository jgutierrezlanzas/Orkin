using Microsoft.EntityFrameworkCore;
using Orkin.Cotizador.Core.Application.Comun;
using Orkin.Cotizador.Core.Domain.Catalogos;
using Orkin.Cotizador.Core.Domain.Comun;
using Orkin.Cotizador.Core.Domain.Entidades;
using Orkin.Cotizador.Core.Infrastructure.Persistence;

namespace Orkin.Cotizador.Core.Application.Plantillas;

/// <summary>Una plantilla para la grilla: cabecera legacy + conteos + nombre de cliente.</summary>
public sealed record PlantillaResumen(
    PlantillaOrdenTrabajo Cabecera,
    int Detalles,
    int Servicios,
    int Equipos,
    string? ClienteNombre,
    PlantillaEstadoInfo Estado);

/// <summary>Página de la grilla de selección: evita cargar miles de plantillas en el cliente.</summary>
public sealed record PlantillaListadoPaginado(
    IReadOnlyList<PlantillaResumen> Items,
    int Total,
    int Pagina,
    int TamanoPagina);

/// <summary>Una plantilla completa: cabecera legacy y sus tres colecciones en las tablas originales.</summary>
public sealed record PlantillaCompleta(
    PlantillaOrdenTrabajo Cabecera,
    IReadOnlyList<PlantillaOrdenTrabajoDetalle> Detalles,
    IReadOnlyList<PlantillaOrdenTrabajoServicio> Servicios,
    IReadOnlyList<PlantillaOrdenTrabajoEquipos> Equipos,
    string? ClienteNombre,
    PlantillaEstadoInfo Estado);

/// <summary>
/// Estado calculado de una plantilla. <c>Bloqueada</c> no se persiste: es la combinación de
/// aprobación y desbloqueo. Las plantillas sin fila propia están pendientes y son editables.
/// </summary>
public sealed record PlantillaEstadoInfo(
    bool Aprobada,
    bool Desbloqueada,
    DateTime? AprobadaUtc,
    string? AprobadaPor,
    DateTime? DesbloqueadaUtc,
    string? DesbloqueadaPor)
{
    public static PlantillaEstadoInfo Pendiente { get; } = new(false, false, null, null, null, null);

    public bool Bloqueada => Aprobada && !Desbloqueada;

    public string Estado => Desbloqueada ? "DESBLOQUEADA" : Aprobada ? "BLOQUEADA" : "PENDIENTE";
}

/// <summary>Resultado de autorizar un desbloqueo. El token claro se entrega una sola vez.</summary>
public sealed record PlantillaDesbloqueoAutorizado(Guid Id, string Token, DateTime ExpiraUtc);

/// <summary>Datos editables de una plantilla. Las claves (<c>PLANTILLA</c>, <c>CONSECUTIVO</c>) las
/// asigna el servicio, igual que hacía <c>PlantillasRepository</c> con <c>MAX + 1</c>.</summary>
public sealed record PlantillaGuardar(
    string? Cliente,
    string? Locacion,
    string? Direccion,
    string? Tecnico,
    string? Contacto,
    string? Telefono,
    string? Vehiculo,
    string? DescripTrabajo,
    string? Notas,
    string? Activo,
    IReadOnlyList<PlantillaOrdenTrabajoDetalle> Detalles,
    IReadOnlyList<PlantillaOrdenTrabajoServicio> Servicios,
    IReadOnlyList<PlantillaOrdenTrabajoEquipos> Equipos);

/// <summary>
/// Gestión de las plantillas del WinForms sobre <b>sus propias tablas</b>:
/// <c>Plantilla_Orden_Trabajo</c>, <c>_Detalle</c>, <c>_Servicio</c> y <c>_Equipos</c> (D-22).
/// <para>
/// No hay tablas paralelas ni migración de datos: lo que se migró es esta lógica (antes en
/// <c>PlantillasRepository</c> y <c>FrmCrudPlantillas</c>), respetando claves, códigos ERP,
/// <c>ACTIVO = SI/NO</c> y los consecutivos <c>MAX + 1</c> del legacy.
/// </para>
/// </summary>
public sealed class PlantillaService
{
    private const string ActivoCorto = "S";
    private const string ActivoSi = "SI";
    private const string ActivoNo = "NO";

    // Códigos de dbo.AccionAuditoriaCatalogo. La semilla es la fuente de verdad; este servicio
    // solo nombra la intención y ResolverAccionId traduce el código al tinyint de la fila.
    private const string AccionAprobado = "APROBADO";
    private const string AccionDesbloqueoAutorizado = "DESBLOQUEO_AUTORIZADO";
    private const string AccionDesbloqueado = "DESBLOQUEADO";

    // Valores del filtro de estado de la grilla; coinciden con PlantillaEstadoInfo.Estado.
    private const string EstadoPendiente = "PENDIENTE";
    private const string EstadoBloqueada = "BLOQUEADA";
    private const string EstadoDesbloqueada = "DESBLOQUEADA";

    /// <summary>
    /// Seis dígitos son cómodos de transcribir, pero solo tienen un millón de combinaciones.
    /// Por eso la vigencia es corta y además hay un tope de intentos. La política la comparte
    /// <see cref="TokenDesbloqueo"/> con el desbloqueo de requisas.
    /// </summary>
    private static readonly TimeSpan VigenciaToken = TokenDesbloqueo.Vigencia;

    private const int MaxIntentosToken = TokenDesbloqueo.MaxIntentos;

    private readonly CotizadorDbContext _contexto;
    private readonly IContextoUsuario _usuario;

    public PlantillaService(CotizadorDbContext contexto, IContextoUsuario? usuario = null)
    {
        _contexto = contexto;
        _usuario = usuario ?? new ContextoUsuarioSistema();
    }

    // ── Lectura ───────────────────────────────────────────────────────────────────

    /// <summary>
    /// Listado de la grilla. <paramref name="estado"/> acepta <c>PENDIENTE</c>, <c>BLOQUEADA</c> o
    /// <c>DESBLOQUEADA</c>; vacío o desconocido significa todos. El filtro se aplica en SQL, igual
    /// que el de activas, antes de contar las hijas y los estados del rango.
    /// </summary>
    public async Task<IReadOnlyList<PlantillaResumen>> ListarAsync(
        string? texto = null,
        string? cliente = null,
        bool soloActivas = true,
        string? estado = null,
        CancellationToken cancellationToken = default)
    {
        var cabeceras = await Filtrar(texto, cliente, soloActivas, soloAprobadas: false, estado)
            .OrderBy(p => p.Plantilla)
            .ToListAsync(cancellationToken);

        return await AResumenesAsync(cabeceras, cancellationToken);
    }

    /// <summary>
    /// Variante paginada para el selector de plantillas de las visitas. El filtro se aplica en SQL
    /// y solo se traen las hijas y los estados del rango de la página, no de las 3.500 plantillas.
    /// El selector pide <c>soloAprobadas</c>: las pendientes no son válidas para programar visitas.
    /// </summary>
    public async Task<PlantillaListadoPaginado> ListarPaginadoAsync(
        int pagina,
        int tamanio,
        string? texto = null,
        string? cliente = null,
        bool soloActivas = true,
        bool soloAprobadas = false,
        CancellationToken cancellationToken = default)
    {
        var paginaNormalizada = Math.Max(1, pagina);
        var tamanioNormalizado = Math.Clamp(tamanio, 1, 100);
        var consulta = Filtrar(texto, cliente, soloActivas, soloAprobadas);

        var total = await consulta.CountAsync(cancellationToken);
        var cabeceras = await consulta
            .OrderBy(p => p.Plantilla)
            .Skip((paginaNormalizada - 1) * tamanioNormalizado)
            .Take(tamanioNormalizado)
            .ToListAsync(cancellationToken);

        var items = await AResumenesAsync(cabeceras, cancellationToken);
        return new PlantillaListadoPaginado(items, total, paginaNormalizada, tamanioNormalizado);
    }

    private IQueryable<PlantillaOrdenTrabajo> Filtrar(
        string? texto, string? cliente, bool soloActivas, bool soloAprobadas, string? estado = null)
    {
        var consulta = _contexto.PlantillaOrdenTrabajo.AsNoTracking();
        var estados = _contexto.PlantillaEstado.AsNoTracking();

        if (soloAprobadas)
        {
            // El estado vive en tabla propia (no se le agrega nada a la tabla legacy). EXISTS
            // se traduce a SQL y se aplica antes del COUNT y de la paginación: el total del
            // selector nunca cuenta plantillas pendientes.
            consulta = consulta.Where(p => estados
                .Any(e => e.Plantilla == p.Plantilla && e.Aprobada));
        }

        // La columna Estado de la grilla se calcula como Desbloqueada > Aprobada > Pendiente.
        // El filtro reproduce esa misma precedencia para que la etiqueta y el resultado coincidan.
        switch (estado?.Trim().ToUpperInvariant())
        {
            case EstadoPendiente:
                consulta = consulta.Where(p => !estados
                    .Any(e => e.Plantilla == p.Plantilla && (e.Aprobada || e.Desbloqueada)));
                break;
            case EstadoBloqueada:
                consulta = consulta.Where(p => estados
                    .Any(e => e.Plantilla == p.Plantilla && e.Aprobada && !e.Desbloqueada));
                break;
            case EstadoDesbloqueada:
                consulta = consulta.Where(p => estados
                    .Any(e => e.Plantilla == p.Plantilla && e.Desbloqueada));
                break;
        }

        if (soloActivas)
        {
            consulta = consulta.Where(p => p.Activo == ActivoSi);
        }

        if (!string.IsNullOrWhiteSpace(cliente))
        {
            consulta = consulta.Where(p => p.Cliente == cliente.Trim());
        }

        var filtro = texto?.Trim();
        if (!string.IsNullOrWhiteSpace(filtro))
        {
            // El legacy buscaba por nombre de cliente y descripción. Acá además se busca por el
            // número de plantilla cuando el filtro es numérico (la grilla nueva lo muestra).
            var esNumero = long.TryParse(filtro, out var numero);
            consulta = consulta.Where(p =>
                (p.DescripTrabajo ?? string.Empty).Contains(filtro) ||
                (p.Cliente ?? string.Empty).Contains(filtro) ||
                (p.Locacion ?? string.Empty).Contains(filtro) ||
                (esNumero && p.Plantilla == numero));
        }

        return consulta;
    }

    private async Task<IReadOnlyList<PlantillaResumen>> AResumenesAsync(
        List<PlantillaOrdenTrabajo> cabeceras,
        CancellationToken cancellationToken)
    {
        if (cabeceras.Count == 0)
        {
            return [];
        }

        // Las hijas se cuentan por rango de PLANTILLA en vez de por IN (...): incluso una sola
        // página puede tener ids muy separados y un IN extenso supera los parámetros de SQL Server.
        var desde = LimiteInt(cabeceras.Min(p => p.Plantilla));
        var hasta = LimiteInt(cabeceras.Max(p => p.Plantilla));

        var detalles = await ConteoDetallesAsync(desde, hasta, cancellationToken);
        var servicios = await ConteoServiciosAsync(desde, hasta, cancellationToken);
        var equipos = await ConteoEquiposAsync(desde, hasta, cancellationToken);
        var estados = await EstadosRangoAsync(desde, hasta, cancellationToken);

        var nombresCliente = await NombresClienteAsync(
            cabeceras.Select(p => p.Cliente).Where(c => !string.IsNullOrWhiteSpace(c)).Distinct(),
            cancellationToken);

        return cabeceras.Select(p => new PlantillaResumen(
            p,
            detalles.GetValueOrDefault(p.Plantilla),
            servicios.GetValueOrDefault(p.Plantilla),
            equipos.GetValueOrDefault(p.Plantilla),
            p.Cliente is null ? null : nombresCliente.GetValueOrDefault(p.Cliente.Trim()),
            estados.GetValueOrDefault(p.Plantilla) ?? PlantillaEstadoInfo.Pendiente)).ToList();
    }

    public async Task<PlantillaCompleta?> ObtenerAsync(
        long plantilla,
        CancellationToken cancellationToken = default)
    {
        var cabecera = await _contexto.PlantillaOrdenTrabajo
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Plantilla == plantilla, cancellationToken);

        if (cabecera is null)
        {
            return null;
        }

        return await CompletaAsync(cabecera, cancellationToken);
    }

    // ── Escritura ─────────────────────────────────────────────────────────────────

    public async Task<PlantillaCompleta> CrearAsync(
        PlantillaGuardar datos,
        CancellationToken cancellationToken = default)
    {
        Validar(datos);
        await ValidarAsync(datos, null, cancellationToken);

        var numero = await SiguientePlantillaAsync(cancellationToken);
        var cabecera = new PlantillaOrdenTrabajo
        {
            Plantilla = numero,
            Cliente = Limite(datos.Cliente, 20),
            Locacion = Limite(datos.Locacion, 5),
            Direccion = Limite(datos.Direccion, 100),
            // El WinForms dejaba TECNICO y VEHICULO vacíos en el alta (FrmCrudPlantillas).
            Tecnico = Limite(datos.Tecnico, 4) ?? string.Empty,
            Contacto = Limite(datos.Contacto, 35),
            Telefono = Limite(datos.Telefono, 10),
            Vehiculo = Limite(datos.Vehiculo, 4) ?? string.Empty,
            DescripTrabajo = Limite(datos.DescripTrabajo, 100),
            Notas = Limite(datos.Notas, 100),
            Activo = ActivoSi,
            FechaCreacion = DateOnly.FromDateTime(DateTime.Today),
            UsuarioCreacion = UsuarioCreacion()
        };

        _contexto.PlantillaOrdenTrabajo.Add(cabecera);
        await GuardarHijosAsync(numero, datos, cancellationToken);
        await _contexto.SaveChangesAsync(cancellationToken);

        return (await ObtenerAsync(numero, cancellationToken))!;
    }

    public async Task<PlantillaCompleta> ActualizarAsync(
        long plantilla,
        PlantillaGuardar datos,
        bool activo,
        CancellationToken cancellationToken = default)
    {
        var cabecera = await _contexto.PlantillaOrdenTrabajo
            .FirstOrDefaultAsync(p => p.Plantilla == plantilla, cancellationToken)
            ?? throw new InvalidOperationException($"No existe la plantilla {plantilla}.");

        await ValidarEditableAsync(plantilla, cancellationToken);
        await ValidarAsync(datos, await CompletaAsync(cabecera, cancellationToken), cancellationToken);

        cabecera.Cliente = Limite(datos.Cliente, 20);
        cabecera.Locacion = Limite(datos.Locacion, 5);
        cabecera.Direccion = Limite(datos.Direccion, 100);
        cabecera.Tecnico = Limite(datos.Tecnico, 4);
        cabecera.Contacto = Limite(datos.Contacto, 35);
        cabecera.Telefono = Limite(datos.Telefono, 10);
        cabecera.Vehiculo = Limite(datos.Vehiculo, 4);
        cabecera.DescripTrabajo = Limite(datos.DescripTrabajo, 100);
        cabecera.Notas = Limite(datos.Notas, 100);
        cabecera.Activo = activo ? ActivoSi : ActivoNo;
        // FECHA_CREACION y USUARIO_CREACION son auditoría del alta: no se tocan.

        await GuardarHijosAsync(plantilla, datos, cancellationToken);
        await _contexto.SaveChangesAsync(cancellationToken);

        return (await ObtenerAsync(plantilla, cancellationToken))!;
    }

    /// <summary>
    /// Copia la cabecera y las tres colecciones con un número nuevo. A diferencia del copiador
    /// del WinForms, <c>MAXIMO_PERMITIDO</c> se conserva.
    /// </summary>
    public async Task<PlantillaCompleta> CopiarAsync(
        long plantilla,
        string? descripcionTrabajo = null,
        CancellationToken cancellationToken = default)
    {
        var original = await ObtenerAsync(plantilla, cancellationToken)
            ?? throw new InvalidOperationException($"No existe la plantilla {plantilla}.");

        await ValidarEditableAsync(plantilla, cancellationToken);

        var datos = new PlantillaGuardar(
            original.Cabecera.Cliente,
            original.Cabecera.Locacion,
            original.Cabecera.Direccion,
            original.Cabecera.Tecnico,
            original.Cabecera.Contacto,
            original.Cabecera.Telefono,
            original.Cabecera.Vehiculo,
            descripcionTrabajo ?? original.Cabecera.DescripTrabajo,
            original.Cabecera.Notas,
            ActivoSi,
            original.Detalles.Select(d => new PlantillaOrdenTrabajoDetalle
            {
                CodigoArticulo = d.CodigoArticulo,
                DescripArticulo = d.DescripArticulo,
                TipoPlaga = d.TipoPlaga,
                LugarTratar = d.LugarTratar,
                Area = d.Area,
                Concentracion = d.Concentracion,
                CodigoDosificacion = d.CodigoDosificacion,
                MetodoAplicacion = d.MetodoAplicacion,
                Cantidad = d.Cantidad,
                Umedida = d.Umedida,
                CostoUnitario = d.CostoUnitario,
                CostoTotal = d.CostoTotal,
                MaximoPermitido = d.MaximoPermitido
            }).ToList(),
            original.Servicios.Select(s => new PlantillaOrdenTrabajoServicio
            {
                CodigoServicio = s.CodigoServicio,
                CodigoFrecuencia = s.CodigoFrecuencia
            }).ToList(),
            original.Equipos.Select(e => new PlantillaOrdenTrabajoEquipos
            {
                CodigoEquipo = e.CodigoEquipo,
                Utilizado = e.Utilizado
            }).ToList());

        return await CrearAsync(datos, cancellationToken);
    }

    /// <summary>
    /// Baja lógica: <c>ACTIVO = NO</c>, el mismo código que usa el WinForms. No borra la fila ni
    /// sus líneas, para no destruir datos reales del ERP ni romper <c>Plantilla_Calendario</c>.
    /// </summary>
    public async Task DarDeBajaAsync(
        long plantilla,
        CancellationToken cancellationToken = default)
    {
        var cabecera = await _contexto.PlantillaOrdenTrabajo
            .FirstOrDefaultAsync(p => p.Plantilla == plantilla, cancellationToken)
            ?? throw new InvalidOperationException($"No existe la plantilla {plantilla}.");

        cabecera.Activo = ActivoNo;
        await _contexto.SaveChangesAsync(cancellationToken);
    }

    // ── Aprobación, bloqueo y desbloqueo autorizado ───────────────────────────────

    /// <summary>
    /// Aprueba la plantilla y la enllava. Aprobar de nuevo una plantilla desbloqueada vuelve a
    /// bloquearla y revoca cualquier token que no se hubiera usado.
    /// </summary>
    public async Task<PlantillaEstadoInfo> AprobarAsync(
        long plantilla,
        CancellationToken cancellationToken = default)
    {
        await RequerirPlantillaAsync(plantilla, cancellationToken);

        var ahora = DateTime.UtcNow;
        var estado = await _contexto.PlantillaEstado
            .FirstOrDefaultAsync(e => e.Plantilla == plantilla, cancellationToken);

        if (estado is null)
        {
            estado = new PlantillaEstado { Plantilla = plantilla };
            _contexto.PlantillaEstado.Add(estado);
        }

        estado.Aprobada = true;
        estado.Desbloqueada = false;
        estado.AprobadaUtc = ahora;
        estado.AprobadaPor = UsuarioCreacion();

        await RevocarTokensAsync(plantilla, ahora, cancellationToken);
        await RegistrarAuditoriaAsync(
            AccionAprobado, plantilla, "Plantilla aprobada; queda bloqueada.", ahora, cancellationToken);

        await _contexto.SaveChangesAsync(cancellationToken);
        return AInfo(estado);
    }

    /// <summary>
    /// Emite un token de un solo uso para desbloquear una plantilla aprobada. Quien lo genera
    /// tiene <c>PLANTILLAS.DESBLOQUEAR</c>; quien lo consume necesita <c>PLANTILLAS.EDITAR</c>.
    /// </summary>
    public async Task<PlantillaDesbloqueoAutorizado> AutorizarDesbloqueoAsync(
        long plantilla,
        CancellationToken cancellationToken = default)
    {
        await RequerirPlantillaAsync(plantilla, cancellationToken);

        var estado = await EstadoAsync(plantilla, cancellationToken) ?? PlantillaEstadoInfo.Pendiente;
        if (!estado.Aprobada)
        {
            throw new InvalidOperationException(
                "La plantilla todavía no fue aprobada; no hay nada que desbloquear.");
        }

        if (estado.Desbloqueada)
        {
            throw new InvalidOperationException(
                "La plantilla ya está desbloqueada. Apruébela de nuevo para volver a bloquearla.");
        }

        var ahora = DateTime.UtcNow;
        await RevocarTokensAsync(plantilla, ahora, cancellationToken);

        var token = TokenDesbloqueo.Generar();
        var fila = new PlantillaDesbloqueoToken
        {
            Id = Guid.NewGuid(),
            Plantilla = plantilla,
            TokenHash = TokenDesbloqueo.Huella(token),
            CreadoUtc = ahora,
            ExpiraUtc = ahora.Add(VigenciaToken),
            CreadoPor = UsuarioCreacion()
        };
        _contexto.PlantillaDesbloqueoToken.Add(fila);

        await RegistrarAuditoriaAsync(
            AccionDesbloqueoAutorizado,
            plantilla,
            "Autorizado el desbloqueo de la plantilla; token de un solo uso.",
            ahora,
            cancellationToken);

        await _contexto.SaveChangesAsync(cancellationToken);
        return new PlantillaDesbloqueoAutorizado(fila.Id, token, fila.ExpiraUtc);
    }

    /// <summary>
    /// Consume el token y permite editar la plantilla. No la aprueba ni la desbloquea "para
    /// siempre": al volver a aprobarla se enllava de nuevo.
    /// </summary>
    public async Task<PlantillaEstadoInfo> DesbloquearAsync(
        long plantilla,
        string token,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new InvalidOperationException("El token de desbloqueo es obligatorio.");
        }

        await RequerirPlantillaAsync(plantilla, cancellationToken);

        var ahora = DateTime.UtcNow;

        // Se busca el token vigente de la plantilla, no por hash: así se puede contar un intento
        // fallido. Al emitir uno nuevo se revocan los anteriores, así que hay a lo sumo uno.
        var fila = await _contexto.PlantillaDesbloqueoToken
            .Where(t => t.Plantilla == plantilla && t.ConsumidoUtc == null && t.RevocadoUtc == null)
            .OrderByDescending(t => t.CreadoUtc)
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new InvalidOperationException(
                "No hay un token vigente para esta plantilla; solicite uno nuevo.");

        if (fila.ExpiraUtc <= ahora)
        {
            throw new InvalidOperationException("Ese token venció; solicite uno nuevo.");
        }

        var coincide = TokenDesbloqueo.Coincide(token, fila.TokenHash);

        if (!coincide)
        {
            fila.Intentos++;
            if (fila.Intentos >= MaxIntentosToken)
            {
                fila.RevocadoUtc = ahora;
                fila.RevocadoPor = "LIMITE_INTENTOS";
            }

            await _contexto.SaveChangesAsync(cancellationToken);
            throw new InvalidOperationException(
                fila.Intentos >= MaxIntentosToken
                    ? "Demasiados intentos fallidos; solicite un token nuevo."
                    : $"Token incorrecto. Le quedan {MaxIntentosToken - fila.Intentos} intentos.");
        }

        var estado = await _contexto.PlantillaEstado
            .FirstOrDefaultAsync(e => e.Plantilla == plantilla, cancellationToken);

        if (estado is null || !estado.Aprobada)
        {
            throw new InvalidOperationException("La plantilla no está aprobada.");
        }

        if (estado.Desbloqueada)
        {
            throw new InvalidOperationException("La plantilla ya está desbloqueada.");
        }

        fila.ConsumidoUtc = ahora;
        fila.ConsumidoPor = UsuarioCreacion();
        estado.Desbloqueada = true;
        estado.DesbloqueadaUtc = ahora;
        estado.DesbloqueadaPor = UsuarioCreacion();

        await RegistrarAuditoriaAsync(
            AccionDesbloqueado,
            plantilla,
            "Token de desbloqueo consumido; la plantilla vuelve a ser editable.",
            ahora,
            cancellationToken);

        await _contexto.SaveChangesAsync(cancellationToken);
        return AInfo(estado);
    }

    // ── Internos ──────────────────────────────────────────────────────────────────

    private async Task RequerirPlantillaAsync(
        long plantilla,
        CancellationToken cancellationToken)
    {
        if (!await _contexto.PlantillaOrdenTrabajo
                .AnyAsync(p => p.Plantilla == plantilla, cancellationToken))
        {
            throw new InvalidOperationException($"No existe la plantilla {plantilla}.");
        }
    }

    /// <summary>El bloqueo se valida también en el servicio: un botón escondido no es una regla.</summary>
    private async Task ValidarEditableAsync(
        long plantilla,
        CancellationToken cancellationToken)
    {
        var estado = await EstadoAsync(plantilla, cancellationToken);
        if (estado?.Bloqueada == true)
        {
            throw new InvalidOperationException(
                $"La plantilla {plantilla} está aprobada y bloqueada. " +
                "Solicite un desbloqueo autorizado para editarla.");
        }
    }

    private async Task<PlantillaEstadoInfo?> EstadoAsync(
        long plantilla,
        CancellationToken cancellationToken)
    {
        var estado = await _contexto.PlantillaEstado
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.Plantilla == plantilla, cancellationToken);
        return estado is null ? null : AInfo(estado);
    }

    private async Task<IReadOnlyDictionary<long, PlantillaEstadoInfo>> EstadosRangoAsync(
        int desde,
        int hasta,
        CancellationToken cancellationToken)
    {
        // Mismo criterio que los conteos de hijos: rango en SQL en vez de IN con 3.503 ids.
        var filas = await _contexto.PlantillaEstado
            .AsNoTracking()
            .Where(e => e.Plantilla >= desde && e.Plantilla <= hasta)
            .ToListAsync(cancellationToken);
        return filas.ToDictionary(e => e.Plantilla, AInfo);
    }

    private static PlantillaEstadoInfo AInfo(PlantillaEstado e) => new(
        e.Aprobada,
        e.Desbloqueada,
        e.AprobadaUtc,
        e.AprobadaPor,
        e.DesbloqueadaUtc,
        e.DesbloqueadaPor);

    private async Task RevocarTokensAsync(
        long plantilla,
        DateTime ahora,
        CancellationToken cancellationToken)
    {
        var vigentes = await _contexto.PlantillaDesbloqueoToken
            .Where(t => t.Plantilla == plantilla && t.ConsumidoUtc == null && t.RevocadoUtc == null)
            .ToListAsync(cancellationToken);

        foreach (var token in vigentes)
        {
            token.RevocadoUtc = ahora;
            token.RevocadoPor = UsuarioCreacion();
        }
    }

    /// <summary>
    /// Escribe la intención en <c>aud.RegistroAuditoria</c>. El interceptor no audita
    /// <c>PlantillaEstado</c> por <c>EntityState</c>, así que este es el único relato del hecho.
    /// </summary>
    private async Task RegistrarAuditoriaAsync(
        string codigoAccion,
        long plantilla,
        string motivo,
        DateTime ahora,
        CancellationToken cancellationToken)
    {
        var accion = await _contexto.AccionAuditoriaCatalogo
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.Codigo == codigoAccion, cancellationToken)
            ?? throw new CatalogoNoResueltoException(nameof(AccionAuditoriaCatalogo), codigoAccion);

        _contexto.RegistroAuditoria.Add(new RegistroAuditoria
        {
            Entidad = nameof(PlantillaOrdenTrabajo),
            EntidadId = GuidParaPlantilla(plantilla),
            AccionId = accion.Id,
            UsuarioId = _usuario.UsuarioId,
            NombreUsuario = _usuario.NombreUsuario,
            FechaUtc = ahora,
            Ip = _usuario.Ip,
            Agente = _usuario.Agente is { Length: > 300 } agente ? agente[..300] : _usuario.Agente,
            TraceId = _usuario.TraceId is { Length: > 64 } traza ? traza[..64] : _usuario.TraceId,
            Motivo = motivo
        });
    }

    /// <summary>
    /// La bitácora exige un <c>Guid</c> y la plantilla tiene clave <c>long</c>. Se deriva uno
    /// determinista para que la misma plantilla apunte siempre al mismo <c>EntidadId</c>.
    /// </summary>
    private static Guid GuidParaPlantilla(long plantilla)
    {
        var bytes = new byte[16];
        BitConverter.GetBytes(plantilla).CopyTo(bytes, 0);
        bytes[8] = (byte)'P';
        bytes[9] = (byte)'L';
        bytes[10] = (byte)'A';
        bytes[11] = (byte)'N';
        return new Guid(bytes);
    }

    private async Task<PlantillaCompleta> CompletaAsync(
        PlantillaOrdenTrabajo cabecera,
        CancellationToken cancellationToken)
    {
        var numero = LimiteInt(cabecera.Plantilla);

        var detalles = await _contexto.PlantillaOrdenTrabajoDetalle
            .AsNoTracking()
            .Where(d => d.Plantilla == numero)
            .OrderBy(d => d.Consecutivo)
            .ToListAsync(cancellationToken);
        var servicios = await _contexto.PlantillaOrdenTrabajoServicio
            .AsNoTracking()
            .Where(s => s.Plantilla == numero)
            .OrderBy(s => s.Consecutivo)
            .ToListAsync(cancellationToken);
        var equipos = await _contexto.PlantillaOrdenTrabajoEquipos
            .AsNoTracking()
            .Where(e => e.Plantilla == numero)
            .OrderBy(e => e.Consecutivo)
            .ToListAsync(cancellationToken);

        string? nombreCliente = null;
        if (!string.IsNullOrWhiteSpace(cabecera.Cliente))
        {
            var nombres = await NombresClienteAsync([cabecera.Cliente], cancellationToken);
            nombreCliente = nombres.GetValueOrDefault(cabecera.Cliente.Trim());
        }

        var estado = await EstadoAsync(cabecera.Plantilla, cancellationToken) ?? PlantillaEstadoInfo.Pendiente;
        return new PlantillaCompleta(cabecera, detalles, servicios, equipos, nombreCliente, estado);
    }

    private async Task<int> GuardarHijosAsync(
        long plantilla,
        PlantillaGuardar datos,
        CancellationToken cancellationToken)
    {
        var numero = LimiteInt(plantilla);

        var detallesActuales = await _contexto.PlantillaOrdenTrabajoDetalle
            .Where(d => d.Plantilla == numero).OrderBy(d => d.Consecutivo).ToListAsync(cancellationToken);
        var serviciosActuales = await _contexto.PlantillaOrdenTrabajoServicio
            .Where(s => s.Plantilla == numero).OrderBy(s => s.Consecutivo).ToListAsync(cancellationToken);
        var equiposActuales = await _contexto.PlantillaOrdenTrabajoEquipos
            .Where(e => e.Plantilla == numero).OrderBy(e => e.Consecutivo).ToListAsync(cancellationToken);

        var detallesNuevos = datos.Detalles.OrderBy(d => d.Consecutivo).ToList();
        for (var i = 0; i < detallesNuevos.Count; i++)
        {
            var origen = detallesNuevos[i];
            var consecutivo = i + 1;
            var destino = detallesActuales.FirstOrDefault(d => d.Consecutivo == consecutivo);
            if (destino is null)
            {
                destino = new PlantillaOrdenTrabajoDetalle { Plantilla = numero, Consecutivo = consecutivo };
                _contexto.PlantillaOrdenTrabajoDetalle.Add(destino);
            }

            destino.CodigoArticulo = Limite(origen.CodigoArticulo, 10);
            destino.DescripArticulo = Limite(origen.DescripArticulo, 50) ?? string.Empty;
            destino.TipoPlaga = Limite(origen.TipoPlaga, 4);
            destino.LugarTratar = Limite(origen.LugarTratar, 100);
            destino.Area = origen.Area is { } area ? Math.Round(area, 2) : null;
            destino.Concentracion = Limite(origen.Concentracion, 20);
            destino.CodigoDosificacion = Limite(origen.CodigoDosificacion, 4);
            destino.MetodoAplicacion = Limite(origen.MetodoAplicacion, 4);
            destino.Cantidad = origen.Cantidad is { } cantidad ? Math.Round(cantidad, 0) : null;
            destino.Umedida = Limite(origen.Umedida, 6);
            destino.CostoUnitario = origen.CostoUnitario is { } unitario ? Math.Round(unitario, 6) : null;
            // El legacy calculaba el total en el formulario: CANTIDAD × COSTO_UNITARIO.
            destino.CostoTotal = Math.Round((origen.Cantidad ?? 0) * (origen.CostoUnitario ?? 0), 2);
            destino.MaximoPermitido = origen.MaximoPermitido is { } maximo ? Math.Round(maximo, 0) : null;
        }

        var serviciosNuevos = datos.Servicios.OrderBy(s => s.Consecutivo).ToList();
        for (var i = 0; i < serviciosNuevos.Count; i++)
        {
            var origen = serviciosNuevos[i];
            var consecutivo = i + 1;
            var codigoServicio = Limite(origen.CodigoServicio, 4) ?? string.Empty;
            var codigoFrecuencia = Limite(origen.CodigoFrecuencia, 4) ?? string.Empty;
            var destino = serviciosActuales.ElementAtOrDefault(i);

            // CODIGO_SERVICIO y CODIGO_FRECUENCIA son parte de la PK legacy: si cambian, la fila
            // se sustituye en lugar de intentar modificar la clave de una entidad rastreada.
            if (destino is not null &&
                (destino.CodigoServicio != codigoServicio || destino.CodigoFrecuencia != codigoFrecuencia))
            {
                _contexto.PlantillaOrdenTrabajoServicio.Remove(destino);
                destino = null;
            }

            if (destino is null)
            {
                _contexto.PlantillaOrdenTrabajoServicio.Add(new PlantillaOrdenTrabajoServicio
                {
                    Plantilla = numero,
                    Consecutivo = consecutivo,
                    CodigoServicio = codigoServicio,
                    CodigoFrecuencia = codigoFrecuencia
                });
                continue;
            }

            destino.CodigoServicio = codigoServicio;
            destino.CodigoFrecuencia = codigoFrecuencia;
        }

        var equiposNuevos = datos.Equipos.OrderBy(e => e.Consecutivo).ToList();
        for (var i = 0; i < equiposNuevos.Count; i++)
        {
            var origen = equiposNuevos[i];
            var consecutivo = i + 1;
            var codigoEquipo = Limite(origen.CodigoEquipo, 4);
            var utilizado = string.IsNullOrWhiteSpace(origen.Utilizado)
                ? ActivoSi
                : CodigoSiNo(origen.Utilizado);
            var destino = equiposActuales.ElementAtOrDefault(i);
            if (destino is null)
            {
                _contexto.PlantillaOrdenTrabajoEquipos.Add(new PlantillaOrdenTrabajoEquipos
                {
                    Plantilla = numero,
                    Consecutivo = consecutivo,
                    CodigoEquipo = codigoEquipo,
                    Utilizado = utilizado
                });
                continue;
            }

            destino.CodigoEquipo = codigoEquipo;
            destino.Utilizado = utilizado;
        }

        _contexto.PlantillaOrdenTrabajoDetalle.RemoveRange(
            detallesActuales.Where(d => d.Consecutivo > detallesNuevos.Count));
        _contexto.PlantillaOrdenTrabajoServicio.RemoveRange(
            serviciosActuales.Skip(serviciosNuevos.Count));
        _contexto.PlantillaOrdenTrabajoEquipos.RemoveRange(
            equiposActuales.Skip(equiposNuevos.Count));

        return numero;
    }

    private async Task<long> SiguientePlantillaAsync(CancellationToken cancellationToken)
    {
        // MAX(PLANTILLA) + 1, igual que getPlantillaOrdenTrabajoId() del legacy. Max sobre un
        // nullable devuelve null con la tabla vacía, así que no hace falta DefaultIfEmpty (que
        // no se traduce en todos los providers).
        var maximo = await _contexto.PlantillaOrdenTrabajo
            .MaxAsync(p => (long?)p.Plantilla, cancellationToken);
        return (maximo ?? 0) + 1;
    }

    private async Task<IReadOnlyDictionary<long, int>> ConteoDetallesAsync(
        int desde, int hasta, CancellationToken cancellationToken)
    {
        var filas = await _contexto.PlantillaOrdenTrabajoDetalle.AsNoTracking()
            .Where(d => d.Plantilla >= desde && d.Plantilla <= hasta)
            .GroupBy(d => d.Plantilla)
            .Select(g => new { Plantilla = g.Key, Total = g.Count() })
            .ToListAsync(cancellationToken);
        return filas.ToDictionary(f => (long)f.Plantilla, f => f.Total);
    }

    private async Task<IReadOnlyDictionary<long, int>> ConteoServiciosAsync(
        int desde, int hasta, CancellationToken cancellationToken)
    {
        var filas = await _contexto.PlantillaOrdenTrabajoServicio.AsNoTracking()
            .Where(s => s.Plantilla >= desde && s.Plantilla <= hasta)
            .GroupBy(s => s.Plantilla)
            .Select(g => new { Plantilla = g.Key, Total = g.Count() })
            .ToListAsync(cancellationToken);
        return filas.ToDictionary(f => (long)f.Plantilla, f => f.Total);
    }

    private async Task<IReadOnlyDictionary<long, int>> ConteoEquiposAsync(
        int desde, int hasta, CancellationToken cancellationToken)
    {
        var filas = await _contexto.PlantillaOrdenTrabajoEquipos.AsNoTracking()
            .Where(e => e.Plantilla >= desde && e.Plantilla <= hasta)
            .GroupBy(e => e.Plantilla)
            .Select(g => new { Plantilla = g.Key, Total = g.Count() })
            .ToListAsync(cancellationToken);
        return filas.ToDictionary(f => (long)f.Plantilla, f => f.Total);
    }

    private async Task<IReadOnlyDictionary<string, string>> NombresClienteAsync(
        IEnumerable<string?> codigos,
        CancellationToken cancellationToken)
    {
        var lista = codigos
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Select(c => c!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (lista.Count == 0)
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        // Rango en SQL + conjuntos en memoria: evita el OPENJSON('$') que falla en el ERP.
        var min = lista.Min();
        var max = lista.Max();
        var clientes = await _contexto.VistaClienteErp.AsNoTracking()
            .Where(v => v.Activo == ActivoCorto &&
                        string.Compare(v.Cliente, min) >= 0 &&
                        string.Compare(v.Cliente, max) <= 0)
            .Select(v => new { Codigo = v.Cliente.Trim(), Nombre = v.NombreCliente })
            .ToListAsync(cancellationToken);

        return clientes
            .Where(v => lista.Contains(v.Codigo, StringComparer.OrdinalIgnoreCase))
            .GroupBy(v => v.Codigo, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                g => g.Key,
                g => g.Select(v => v.Nombre)
                    .FirstOrDefault(n => !string.IsNullOrWhiteSpace(n))?.Trim() ?? g.Key,
                StringComparer.OrdinalIgnoreCase);
    }

    private string UsuarioCreacion()
    {
        var nombre = string.IsNullOrWhiteSpace(_usuario.NombreUsuario)
            ? "SISTEMA"
            : _usuario.NombreUsuario.Trim();
        return Limite(nombre, 25)!;
    }

    /// <summary>
    /// Valida los códigos contra las vistas <c>vv*</c> de origen (D-20). Un código que ya estaba
    /// grabado se acepta aunque hoy no esté activo: así se puede editar una plantilla legacy sin
    /// quedar atrapada por un catálogo que cambió después. Los códigos nuevos sí deben existir.
    /// La validación estructural (hijos obligatorios) sigue siendo solo del alta, como en el WinForms.
    /// </summary>
    private async Task ValidarAsync(
        PlantillaGuardar datos,
        PlantillaCompleta? actual,
        CancellationToken cancellationToken)
    {
        var locaciones = await ConjuntoAsync(
            _contexto.VistaLocacionErp.AsNoTracking().Where(v => v.Activo == ActivoSi).Select(v => v.Codigo),
            cancellationToken);
        var vehiculos = await ConjuntoAsync(
            _contexto.VistaVehiculoErp.AsNoTracking().Where(v => v.Activo == ActivoSi).Select(v => v.Codigo),
            cancellationToken);
        var plagas = await ConjuntoAsync(
            _contexto.VistaPlagaErp.AsNoTracking().Where(v => v.Activo == ActivoSi).Select(v => v.Codigo),
            cancellationToken);
        var ubicaciones = await ConjuntoAsync(
            _contexto.VistaUbicacionErp.AsNoTracking().Where(v => v.Activo == ActivoSi).Select(v => v.Codigo),
            cancellationToken);
        var dosificaciones = await ConjuntoAsync(
            _contexto.VistaDosificacionErp.AsNoTracking().Where(v => v.Activo == ActivoSi).Select(v => v.Codigo),
            cancellationToken);
        var metodos = await ConjuntoAsync(
            _contexto.VistaMetodoAplicacionErp.AsNoTracking().Where(v => v.Activo == ActivoSi).Select(v => v.Codigo),
            cancellationToken);
        var frecuencias = await ConjuntoAsync(
            _contexto.VistaFrecuenciaErp.AsNoTracking().Where(v => v.Activo == ActivoSi).Select(v => v.Codigo),
            cancellationToken);
        var equipos = await ConjuntoAsync(
            _contexto.VistaEquipoErp.AsNoTracking().Where(v => v.Activo == ActivoSi).Select(v => v.Codigo),
            cancellationToken);

        var anterioresPlagas = Conjunto(actual?.Detalles.Select(d => d.TipoPlaga));
        var anterioresUbicaciones = Conjunto(actual?.Detalles.Select(d => d.LugarTratar));
        var anterioresDosificaciones = Conjunto(actual?.Detalles.Select(d => d.CodigoDosificacion));
        var anterioresMetodos = Conjunto(actual?.Detalles.Select(d => d.MetodoAplicacion));
        var anterioresFrecuencias = Conjunto(actual?.Servicios.Select(s => s.CodigoFrecuencia));
        var anterioresEquipos = Conjunto(actual?.Equipos.Select(e => e.CodigoEquipo));

        RequerirCodigo("Locación", datos.Locacion, locaciones, Conjunto(new[] { actual?.Cabecera.Locacion }));
        RequerirCodigo("Vehículo", datos.Vehiculo, vehiculos, Conjunto(new[] { actual?.Cabecera.Vehiculo }));

        foreach (var detalle in datos.Detalles)
        {
            RequerirCodigo("Tipo de plaga", detalle.TipoPlaga, plagas, anterioresPlagas);
            RequerirCodigo("Lugar a tratar", detalle.LugarTratar, ubicaciones, anterioresUbicaciones);
            RequerirCodigo("Dosificación", detalle.CodigoDosificacion, dosificaciones, anterioresDosificaciones);
            RequerirCodigo("Método de aplicación", detalle.MetodoAplicacion, metodos, anterioresMetodos);
        }

        foreach (var servicio in datos.Servicios)
        {
            RequerirCodigo("Frecuencia", servicio.CodigoFrecuencia, frecuencias, anterioresFrecuencias);
        }

        foreach (var equipo in datos.Equipos)
        {
            RequerirCodigo("Equipo", equipo.CodigoEquipo, equipos, anterioresEquipos);
        }
    }

    private static async Task<HashSet<string>> ConjuntoAsync(
        IQueryable<string> codigos,
        CancellationToken cancellationToken)
        => Conjunto(await codigos.ToListAsync(cancellationToken));

    private static HashSet<string> Conjunto(IEnumerable<string?>? valores)
        => new(valores?.Where(v => !string.IsNullOrWhiteSpace(v))
            .Select(v => v!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase) ?? [], StringComparer.OrdinalIgnoreCase);

    private static void RequerirCodigo(
        string campo,
        string? codigo,
        HashSet<string> validos,
        HashSet<string> anteriores)
    {
        if (string.IsNullOrWhiteSpace(codigo))
        {
            return;
        }

        var texto = codigo.Trim();
        if (validos.Contains(texto) || anteriores.Contains(texto))
        {
            return;
        }

        throw new InvalidOperationException(
            $"{campo}: el código '{texto}' no existe o está inactivo en el catálogo ERP.");
    }

    private static void Validar(PlantillaGuardar datos)
    {
        if (string.IsNullOrWhiteSpace(datos.Cliente))
        {
            throw new InvalidOperationException("La plantilla requiere un cliente.");
        }

        if (string.IsNullOrWhiteSpace(datos.Locacion))
        {
            throw new InvalidOperationException("La plantilla requiere una locación.");
        }

        if (datos.Detalles.Count == 0 || datos.Servicios.Count == 0 || datos.Equipos.Count == 0)
        {
            throw new InvalidOperationException(
                "La plantilla requiere al menos un producto, un servicio y un equipo.");
        }
    }

    private static string CodigoSiNo(string valor)
        => valor.Trim().Equals("SI", StringComparison.OrdinalIgnoreCase) ||
           valor.Trim().Equals("S", StringComparison.OrdinalIgnoreCase) ||
           valor.Trim().Equals("TRUE", StringComparison.OrdinalIgnoreCase)
            ? ActivoSi
            : ActivoNo;

    private static string? Limite(string? valor, int longitud)
        => valor is null ? null : valor.Trim().Length <= longitud ? valor.Trim() : valor.Trim()[..longitud];

    private static int LimiteInt(long valor)
        => (int)Math.Min(valor, int.MaxValue);
}
