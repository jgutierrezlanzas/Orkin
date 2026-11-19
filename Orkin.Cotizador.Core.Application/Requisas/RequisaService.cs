using System.Security.Cryptography;
using System.Text;

using Microsoft.EntityFrameworkCore;
using Orkin.Cotizador.Core.Application.Comun;
using Orkin.Cotizador.Core.Application.Ordenes;
using Orkin.Cotizador.Core.Domain.Catalogos;
using Orkin.Cotizador.Core.Domain.Comun;
using Orkin.Cotizador.Core.Domain.Entidades;
using Orkin.Cotizador.Core.Infrastructure.Persistence;

namespace Orkin.Cotizador.Core.Application.Requisas;

/// <summary>Fila de la grilla: cabecera legacy, nombres legibles y bodega de la primera línea.</summary>
public sealed record RequisaResumen(
    Requisa Cabecera,
    string? ClienteNombre,
    string? LocacionNombre,
    string? Bodega,
    int Lineas,
    int Tecnicos,
    RequisaEstadoInfo Estado);

/// <summary>Requisa completa sobre las tres tablas originales.</summary>
public sealed record RequisaCompleta(
    Requisa Cabecera,
    IReadOnlyList<RequisaDetalle> Lineas,
    IReadOnlyList<RequisaTecnico> Tecnicos,
    string? ClienteNombre,
    string? LocacionNombre,
    string? Bodega,
    IReadOnlyDictionary<string, string> NombresTecnico,
    RequisaEstadoInfo Estado);

/// <summary>
/// Estado calculado de una requisa. No existe <c>REQUISAS.APROBAR</c>: <c>Aprobada</c> se deriva
/// del <c>ESTADO = AP</c> que pone el legacy al generar la requisa. <c>Desbloqueada</c> sí se guarda
/// en tabla propia, y <c>Bloqueada</c> es solo la combinación de ambos.
/// </summary>
public sealed record RequisaEstadoInfo(
    string? EstadoLegacy,
    bool Desbloqueada,
    DateTime? DesbloqueadaUtc,
    string? DesbloqueadaPor)
{
    private const string CodigoAprobada = "AP";
    private const string CodigoAnulada = "AN";

    public static RequisaEstadoInfo Nuevo(string? estadoLegacy) => new(estadoLegacy, false, null, null);

    public bool Aprobada => EstadoLegacy == CodigoAprobada;

    public bool Anulada => EstadoLegacy == CodigoAnulada;

    public bool Bloqueada => Aprobada && !Desbloqueada;

    public string Estado => Anulada
        ? "ANULADA"
        : Desbloqueada ? "DESBLOQUEADA" : Aprobada ? "BLOQUEADA" : "GENERADA";
}

/// <summary>Resultado de autorizar un desbloqueo. El token claro se entrega una sola vez.</summary>
public sealed record RequisaDesbloqueoAutorizado(Guid Id, string Token, DateTime ExpiraUtc);

/// <summary>Datos editables. La clave, el consecutivo y los importes calculados los resuelve el
/// servicio, igual que el WinForms: el formulario nunca elige <c>CONSECUTIVO</c>, <c>SOBFAL</c>
/// ni <c>COSTO_TOTAL</c>.</summary>
public sealed record RequisaGuardar(
    string? Cliente,
    DateOnly? FechaRequisa,
    DateOnly? FechaOrden,
    string? Locacion,
    string? Instrucciones,
    string? Bodega,
    IReadOnlyList<RequisaDetalle> Lineas,
    IReadOnlyList<RequisaTecnico> Tecnicos);

/// <summary>
/// Gestión de requisas sobre las <b>tres tablas legacy existentes</b> (D-22): <c>Requisa</c>,
/// <c>Requisa_Detalle</c> y <c>Requisa_Tecnicos</c>.
/// <para>La requisa ya fue creada por <c>SINCO_GENERA_REQUISA</c> cuando la Fase 4 generó la orden;
/// acá no se vuelve a ejecutar ese SP. La opción «Nueva desde orden» delega en
/// <see cref="OrdenTrabajoService.GenerarRequisaAsync"/>, que es el mismo flujo de siempre, y la
/// anulación delega en <see cref="OrdenTrabajoService.AnularAsync"/>. No hay SP ni tabla nueva.</para>
/// </summary>
public sealed class RequisaService
{
    private const string ActivoCorto = "S";
    private const string ActivoSi = "SI";
    private const string Aprobada = "AP";
    private const string Anulada = "AN";

    // Códigos de dbo.AccionAuditoriaCatalogo: la semilla es la fuente de verdad.
    private const string AccionDesbloqueoAutorizado = "DESBLOQUEO_AUTORIZADO";
    private const string AccionDesbloqueado = "DESBLOQUEADO";

    private static readonly TimeSpan VigenciaToken = TokenDesbloqueo.Vigencia;
    private const int MaxIntentosToken = TokenDesbloqueo.MaxIntentos;

    private readonly CotizadorDbContext _contexto;
    private readonly OrdenTrabajoService _ordenes;
    private readonly IContextoUsuario _usuario;

    public RequisaService(
        CotizadorDbContext contexto,
        OrdenTrabajoService ordenes,
        IContextoUsuario? usuario = null)
    {
        _contexto = contexto;
        _ordenes = ordenes;
        _usuario = usuario ?? new ContextoUsuarioSistema();
    }

    // ── Lectura ───────────────────────────────────────────────────────────────────

    /// <summary>Listado del modo <c>RequisaGenerada</c>, acotado por <paramref name="limite"/> porque
    /// el ERP tiene más de 42.000 requisas y la pantalla no necesita cargarlas todas.</summary>
    public async Task<IReadOnlyList<RequisaResumen>> ListarAsync(
        string? texto = null,
        string? cliente = null,
        string? estado = null,
        DateOnly? desde = null,
        DateOnly? hasta = null,
        int limite = 200,
        CancellationToken cancellationToken = default)
    {
        var consulta = _contexto.Requisa.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(cliente))
        {
            consulta = consulta.Where(r => r.Cliente == cliente.Trim());
        }

        var filtroEstado = string.IsNullOrWhiteSpace(estado) ? null : estado.Trim().ToUpperInvariant();
        if (filtroEstado is not null)
        {
            consulta = consulta.Where(r => r.Estado == filtroEstado);
        }

        if (desde is { } d)
        {
            consulta = consulta.Where(r => r.FechaRequisa >= d);
        }

        if (hasta is { } h)
        {
            consulta = consulta.Where(r => r.FechaRequisa <= h);
        }

        var filtro = texto?.Trim();
        if (!string.IsNullOrWhiteSpace(filtro))
        {
            // Contains sobre un parámetro se traduce a CHARINDEX y funciona en el ERP. El problema
            // de compatibilidad era Contains(lista) → OPENJSON('$'), que no se usa acá.
            consulta = consulta.Where(r =>
                r.RequisaNumero.Contains(filtro) ||
                (r.OrdenNumero ?? string.Empty).Contains(filtro) ||
                (r.Cliente ?? string.Empty).Contains(filtro) ||
                (r.Instrucciones ?? string.Empty).Contains(filtro));
        }

        var cabeceras = await consulta
            .OrderByDescending(r => r.FechaRequisa)
            .ThenByDescending(r => r.RequisaNumero)
            .Take(Math.Clamp(limite, 1, 500))
            .ToListAsync(cancellationToken);

        if (cabeceras.Count == 0)
        {
            return [];
        }

        var min = cabeceras.Min(r => r.RequisaNumero) ?? string.Empty;
        var max = cabeceras.Max(r => r.RequisaNumero) ?? string.Empty;

        var lineas = await ResumenLineasAsync(min, max, cancellationToken);
        var tecnicos = await ConteoTecnicosAsync(min, max, cancellationToken);
        var estados = await EstadosRangoAsync(min, max, cabeceras, cancellationToken);
        var nombresCliente = await NombresClienteAsync(cabeceras.Select(r => r.Cliente), cancellationToken);
        var nombresLocacion = await NombresLocacionAsync(cabeceras, cancellationToken);

        return cabeceras.Select(r =>
        {
            var resumenLineas = lineas.GetValueOrDefault(r.RequisaNumero);
            return new RequisaResumen(
                r,
                r.Cliente is null ? null : nombresCliente.GetValueOrDefault(r.Cliente.Trim()),
                nombresLocacion.GetValueOrDefault((r.Cliente, r.Locacion)),
                resumenLineas?.Bodega,
                resumenLineas?.Total ?? 0,
                tecnicos.GetValueOrDefault(r.RequisaNumero),
                estados.GetValueOrDefault(r.RequisaNumero) ?? RequisaEstadoInfo.Nuevo(r.Estado));
        }).ToList();
    }

    /// <summary>Detalle completo, o <c>null</c> si el número no existe en el ERP.</summary>
    public async Task<RequisaCompleta?> ObtenerAsync(
        string numero,
        CancellationToken cancellationToken = default)
    {
        var cabecera = await _contexto.Requisa.AsNoTracking()
            .FirstOrDefaultAsync(r => r.RequisaNumero == numero, cancellationToken);

        if (cabecera is null)
        {
            return null;
        }

        var lineas = await _contexto.RequisaDetalle.AsNoTracking()
            .Where(d => d.RequisaNumero == numero)
            .OrderBy(d => d.Consecutivo).ToListAsync(cancellationToken);
        var tecnicos = await _contexto.RequisaTecnico.AsNoTracking()
            .Where(t => t.RequisaNumero == numero)
            .OrderBy(t => t.Consecutivo).ThenBy(t => t.CodigoTecnico)
            .ToListAsync(cancellationToken);

        var nombresCliente = await NombresClienteAsync([cabecera.Cliente], cancellationToken);
        var nombresLocacion = await NombresLocacionAsync([cabecera], cancellationToken);
        var nombresTecnico = await NombresTecnicoAsync(
            tecnicos.Select(t => t.CodigoTecnico), cancellationToken);
        var estado = await EstadoAsync(numero, cancellationToken)
            ?? RequisaEstadoInfo.Nuevo(cabecera.Estado);

        return new RequisaCompleta(
            cabecera,
            lineas,
            tecnicos,
            cabecera.Cliente is null ? null : nombresCliente.GetValueOrDefault(cabecera.Cliente.Trim()),
            nombresLocacion.GetValueOrDefault((cabecera.Cliente, cabecera.Locacion)),
            lineas.FirstOrDefault()?.Bodega,
            nombresTecnico,
            estado);
    }

    // ── Escritura ─────────────────────────────────────────────────────────────────

    /// <summary>
    /// Alta reutilizando el flujo existente de orden de trabajo: el mismo
    /// <c>SINCO_GENERA_REQUISA</c> que ya usa la Fase 4, sin duplicar lógica ni SP. Si la orden ya
    /// tiene requisa, el servicio de órdenes devuelve el mensaje legacy tal cual.
    /// </summary>
    public async Task<RequisaCompleta> CrearDesdeOrdenAsync(
        OrdenClave clave,
        CancellationToken cancellationToken = default)
    {
        await _ordenes.GenerarRequisaAsync(clave, cancellationToken);

        return await ObtenerAsync(clave.OrdenNumero, cancellationToken)
            ?? throw new InvalidOperationException("No se pudo releer la requisa generada.");
    }

    /// <summary>Edita cabecera, líneas y técnicos solo mientras la requisa sigue en <c>GE</c>.</summary>
    public async Task<RequisaCompleta> ActualizarAsync(
        string numero,
        RequisaGuardar datos,
        CancellationToken cancellationToken = default)
    {
        var cabecera = await _contexto.Requisa
            .FirstOrDefaultAsync(r => r.RequisaNumero == numero, cancellationToken)
            ?? throw new KeyNotFoundException($"No existe la requisa {numero}.");

        var estado = await EstadoAsync(numero, cancellationToken)
            ?? RequisaEstadoInfo.Nuevo(cabecera.Estado);
        ValidarEditable(cabecera.Estado, estado.Desbloqueada);
        await ValidarAsync(datos, cancellationToken);

        cabecera.Cliente = Limite(datos.Cliente, 20);
        cabecera.FechaRequisa = datos.FechaRequisa ?? cabecera.FechaRequisa;
        cabecera.FechaOrden = datos.FechaOrden;
        cabecera.Locacion = Limite(datos.Locacion, 5);
        cabecera.Instrucciones = datos.Instrucciones;
        // ESTADO, ORDEN_NUMERO, REQUISA_PENDIENTE y la auditoría no se tocan: son del SP legacy.

        await GuardarHijosAsync(numero, datos, cancellationToken);
        await _contexto.SaveChangesAsync(cancellationToken);

        return await ObtenerAsync(numero, cancellationToken)
            ?? throw new InvalidOperationException("No se pudo releer la requisa actualizada.");
    }

    /// <summary>
    /// Anula la requisa delegando en <see cref="OrdenTrabajoService.AnularAsync"/>, que invoca
    /// <c>SINCO_ANULAR_ORDENES_DE_TRABAJO</c> con la orden relacionada. Ese SP pone en <c>AN</c> la
    /// orden y la requisa; no se crea otro SP y no se borra ninguna fila.
    /// </summary>
    public async Task AnularAsync(string numero, CancellationToken cancellationToken = default)
    {
        var cabecera = await _contexto.Requisa.AsNoTracking()
            .FirstOrDefaultAsync(r => r.RequisaNumero == numero, cancellationToken)
            ?? throw new KeyNotFoundException($"No existe la requisa {numero}.");

        var ordenNumero = cabecera.OrdenNumero ?? numero;
        var orden = await _contexto.OrdenTrabajo.AsNoTracking()
            .Where(o => o.OrdenNumero == ordenNumero)
            .OrderBy(o => o.Plantilla)
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new KeyNotFoundException($"No existe la orden {ordenNumero} asociada a la requisa.");

        await _ordenes.AnularAsync(
            new OrdenClave(orden.OrdenNumero, orden.IdVisita, orden.Plantilla),
            cancellationToken);
    }

    // ── Desbloqueo autorizado (Bloque C) ───────────────────────────────────────────

    /// <summary>
    /// Emite un token de un solo uso para editar una requisa que el legacy aprobó (<c>AP</c>).
    /// Quien lo genera tiene <c>REQUISAS.DESBLOQUEAR</c>; quien lo consume necesita
    /// <c>REQUISAS.EDITAR</c>. No existe <c>REQUISAS.APROBAR</c>: la aprobación es del legacy.
    /// </summary>
    public async Task<RequisaDesbloqueoAutorizado> AutorizarDesbloqueoAsync(
        string numero,
        CancellationToken cancellationToken = default)
    {
        var cabecera = await RequerirRequisaAsync(numero, cancellationToken);
        var estado = await EstadoAsync(numero, cancellationToken)
            ?? RequisaEstadoInfo.Nuevo(cabecera.Estado);

        if (!estado.Aprobada)
        {
            throw new InvalidOperationException(
                "La requisa todavía no fue aprobada por el legacy; no hay nada que desbloquear.");
        }

        if (estado.Desbloqueada)
        {
            throw new InvalidOperationException(
                "La requisa ya está desbloqueada; no se necesita un token nuevo.");
        }

        var ahora = DateTime.UtcNow;
        await RevocarTokensAsync(numero, ahora, cancellationToken);

        var token = TokenDesbloqueo.Generar();
        var fila = new RequisaDesbloqueoToken
        {
            Id = Guid.NewGuid(),
            RequisaNumero = numero,
            TokenHash = TokenDesbloqueo.Huella(token),
            CreadoUtc = ahora,
            ExpiraUtc = ahora.Add(VigenciaToken),
            CreadoPor = UsuarioCreacion()
        };
        _contexto.RequisaDesbloqueoToken.Add(fila);

        await RegistrarAuditoriaAsync(
            AccionDesbloqueoAutorizado,
            numero,
            "Autorizado el desbloqueo de la requisa; token de un solo uso.",
            ahora,
            cancellationToken);

        await _contexto.SaveChangesAsync(cancellationToken);
        return new RequisaDesbloqueoAutorizado(fila.Id, token, fila.ExpiraUtc);
    }

    /// <summary>
    /// Consume el token y permite editar la requisa aprobada. No cambia el <c>ESTADO</c> legacy:
    /// sigue en <c>AP</c>. El desbloqueo queda grabado hasta que el legacy vuelva a aprobarla, igual
    /// que en plantillas, donde solo otra aprobación vuelve a enllavar.
    /// </summary>
    public async Task<RequisaEstadoInfo> DesbloquearAsync(
        string numero,
        string token,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new InvalidOperationException("El token de desbloqueo es obligatorio.");
        }

        var cabecera = await RequerirRequisaAsync(numero, cancellationToken);
        var ahora = DateTime.UtcNow;

        // Se busca el token vigente de la requisa, no por hash: así se puede contar un intento
        // fallido. Al emitir uno nuevo se revocan los anteriores, así que hay a lo sumo uno.
        var fila = await _contexto.RequisaDesbloqueoToken
            .Where(t => t.RequisaNumero == numero && t.ConsumidoUtc == null && t.RevocadoUtc == null)
            .OrderByDescending(t => t.CreadoUtc)
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new InvalidOperationException(
                "No hay un token vigente para esta requisa; solicite uno nuevo.");

        if (fila.ExpiraUtc <= ahora)
        {
            throw new InvalidOperationException("Ese token venció; solicite uno nuevo.");
        }

        if (!TokenDesbloqueo.Coincide(token, fila.TokenHash))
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

        var estado = await EstadoAsync(numero, cancellationToken)
            ?? RequisaEstadoInfo.Nuevo(cabecera.Estado);
        if (!estado.Aprobada)
        {
            throw new InvalidOperationException("La requisa no está aprobada.");
        }

        if (estado.Desbloqueada)
        {
            throw new InvalidOperationException("La requisa ya está desbloqueada.");
        }

        var filaEstado = await _contexto.RequisaEstado
            .FirstOrDefaultAsync(e => e.RequisaNumero == numero, cancellationToken);

        if (filaEstado is null)
        {
            filaEstado = new RequisaEstado { RequisaNumero = numero };
            _contexto.RequisaEstado.Add(filaEstado);
        }

        fila.ConsumidoUtc = ahora;
        fila.ConsumidoPor = UsuarioCreacion();
        filaEstado.Desbloqueada = true;
        filaEstado.DesbloqueadaUtc = ahora;
        filaEstado.DesbloqueadaPor = UsuarioCreacion();

        await RegistrarAuditoriaAsync(
            AccionDesbloqueado,
            numero,
            "Token de desbloqueo consumido; la requisa aprobada vuelve a ser editable.",
            ahora,
            cancellationToken);

        await _contexto.SaveChangesAsync(cancellationToken);
        return AInfo(filaEstado, cabecera.Estado);
    }

    // ── Internos del desbloqueo ─────────────────────────────────────────────────────

    private async Task<Requisa> RequerirRequisaAsync(
        string numero,
        CancellationToken cancellationToken)
        => await _contexto.Requisa.AsNoTracking()
            .FirstOrDefaultAsync(r => r.RequisaNumero == numero, cancellationToken)
           ?? throw new KeyNotFoundException($"No existe la requisa {numero}.");

    private async Task<RequisaEstadoInfo?> EstadoAsync(
        string numero,
        CancellationToken cancellationToken)
    {
        var estado = await _contexto.RequisaEstado.AsNoTracking()
            .FirstOrDefaultAsync(e => e.RequisaNumero == numero, cancellationToken);
        return estado is null ? null : AInfo(estado, null);
    }

    /// <summary>Rango en SQL y estados legados en memoria: evita un IN con cientos de números.</summary>
    private async Task<IReadOnlyDictionary<string, RequisaEstadoInfo>> EstadosRangoAsync(
        string min,
        string max,
        IEnumerable<Requisa> cabeceras,
        CancellationToken cancellationToken)
    {
        var legado = cabeceras.ToDictionary(r => r.RequisaNumero, r => r.Estado);
        var filas = await _contexto.RequisaEstado.AsNoTracking()
            .Where(e => string.Compare(e.RequisaNumero, min) >= 0 &&
                        string.Compare(e.RequisaNumero, max) <= 0)
            .ToListAsync(cancellationToken);

        var estados = filas.ToDictionary(
            e => e.RequisaNumero,
            e => AInfo(e, legado.GetValueOrDefault(e.RequisaNumero)));

        foreach (var (numero, estado) in legado)
        {
            estados.TryAdd(numero, RequisaEstadoInfo.Nuevo(estado));
        }

        return estados;
    }

    private static RequisaEstadoInfo AInfo(RequisaEstado e, string? estadoLegacy) => new(
        estadoLegacy,
        e.Desbloqueada,
        e.DesbloqueadaUtc,
        e.DesbloqueadaPor);

    private async Task RevocarTokensAsync(
        string numero,
        DateTime ahora,
        CancellationToken cancellationToken)
    {
        var vigentes = await _contexto.RequisaDesbloqueoToken
            .Where(t => t.RequisaNumero == numero && t.ConsumidoUtc == null && t.RevocadoUtc == null)
            .ToListAsync(cancellationToken);

        foreach (var token in vigentes)
        {
            token.RevocadoUtc = ahora;
            token.RevocadoPor = UsuarioCreacion();
        }
    }

    /// <summary>
    /// Escribe la intención en <c>aud.RegistroAuditoria</c>. El interceptor no audita
    /// <c>RequisaEstado</c> por <c>EntityState</c>, así que este es el único relato del hecho.
    /// </summary>
    private async Task RegistrarAuditoriaAsync(
        string codigoAccion,
        string numero,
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
            Entidad = nameof(Requisa),
            EntidadId = GuidParaRequisa(numero),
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

    /// <summary>La bitácora exige un <c>Guid</c> y la requisa tiene clave <c>string</c>.</summary>
    private static Guid GuidParaRequisa(string numero)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes("REQUISA:" + numero));
        return new Guid(hash.AsSpan(0, 16));
    }

    private string UsuarioCreacion()
    {
        var nombre = string.IsNullOrWhiteSpace(_usuario.NombreUsuario)
            ? "SISTEMA"
            : _usuario.NombreUsuario.Trim();
        return Limite(nombre, 25)!;
    }

    // ── Reglas del WinForms ────────────────────────────────────────────────────────

    private const string MensajeAprobada =
        "No puede guardar, ya que esta requisa se encuentra aprobada.";
    private const string MensajeBodega = "Debe seleccionar una bodega valida.";

    private static void ValidarEditable(string? estado, bool desbloqueada)
    {
        // El WinForms bloquea AP y AN al abrir la requisa; el único mensaje de guardado que define
        // es este, así que se reutiliza para ambos sin inventar un texto nuevo. El Bloque C abre
        // una excepción solo para AP cuando se consumió un token: AN sigue intocable.
        if (estado == Anulada || (estado == Aprobada && !desbloqueada))
        {
            throw new InvalidOperationException(MensajeAprobada);
        }
    }

    private async Task ValidarAsync(
        RequisaGuardar datos,
        CancellationToken cancellationToken)
    {
        if (datos.Lineas.Count == 0)
        {
            throw new InvalidOperationException("Debe establecer un producto para esta plantilla.");
        }

        if (string.IsNullOrWhiteSpace(datos.Cliente))
        {
            throw new InvalidOperationException("Debe seleccionar un cliente.");
        }

        if (datos.Tecnicos.Count == 0)
        {
            throw new InvalidOperationException("Debe seleccionar al menos un técnico.");
        }

        var bodega = Limite(datos.Bodega, 4);
        if (bodega is null)
        {
            throw new InvalidOperationException(MensajeBodega);
        }

        var bodegasValidas = await _contexto.VistaBodegaErp.AsNoTracking()
            .Where(b => b.Activo == "SI")
            .Select(b => b.Codigo)
            .ToListAsync(cancellationToken);

        if (!bodegasValidas.Contains(bodega))
        {
            throw new InvalidOperationException(MensajeBodega);
        }

        var cliente = datos.Cliente.Trim();
        var locacion = Limite(datos.Locacion, 5);
        var existeLocacion = locacion is not null && await _contexto.VistaLocacionErp.AsNoTracking()
            .AnyAsync(l => l.Codigo == locacion && l.Cliente == cliente, cancellationToken);

        if (!existeLocacion)
        {
            throw new InvalidOperationException(
                "La locación no existe para este cliente, por favor valide en su ERP que exista la locación " +
                (locacion ?? string.Empty) + " para el cliente " + cliente + ".");
        }

        foreach (var linea in datos.Lineas)
        {
            if (linea.CantidadEntregada is < 0)
            {
                throw new InvalidOperationException("La cantidad entregada no puede ser menor a cero");
            }

            if (linea.CantidadUtilizada is < 0)
            {
                throw new InvalidOperationException("La cantidad utilizada no puede ser menor a cero");
            }

            // Bug heredado de FormDetalleRequisa: el mensaje de "devuelta" se dispara con la
            // cantidad utilizada. Se conserva (y documenta) para no cambiar el comportamiento.
            if (linea.CantidadUtilizada is < 0)
            {
                throw new InvalidOperationException("La cantidad devuelta no puede ser menor a cero");
            }

            // Cálculo legacy: (entregada - utilizada - devuelta) * -1. El signo está invertido en
            // el WinForms original; se reproduce tal cual para no alterar lo que ve el usuario.
            linea.CantidadSobfal = Math.Round(
                ((linea.CantidadEntregada ?? 0) - (linea.CantidadUtilizada ?? 0) -
                 (linea.CantidadDevuelta ?? 0)) * -1, 0);
            linea.CostoTotal = Math.Round(
                (linea.CantidadUtilizada ?? 0) * (linea.CostoUnitario ?? 0), 2);
        }
    }

    private async Task GuardarHijosAsync(
        string numero,
        RequisaGuardar datos,
        CancellationToken cancellationToken)
    {
        var bodega = Limite(datos.Bodega, 4);
        var lineasActuales = await _contexto.RequisaDetalle
            .Where(d => d.RequisaNumero == numero)
            .OrderBy(d => d.Consecutivo).ToListAsync(cancellationToken);
        var tecnicosActuales = await _contexto.RequisaTecnico
            .Where(t => t.RequisaNumero == numero)
            .OrderBy(t => t.Consecutivo).ToListAsync(cancellationToken);

        // Las listas originales se conservan para saber qué filas hay que borrar: las nuevas se
        // agregan a las listas de trabajo y no deben entrar en el RemoveRange.
        var lineasOriginales = lineasActuales.ToList();
        var tecnicosOriginales = tecnicosActuales.ToList();

        var maximoLinea = lineasActuales.Count == 0 ? 0 : lineasActuales.Max(d => d.Consecutivo);
        foreach (var origen in datos.Lineas)
        {
            var destino = lineasActuales.FirstOrDefault(d => d.Consecutivo == origen.Consecutivo);
            if (destino is null)
            {
                destino = new RequisaDetalle
                {
                    RequisaNumero = numero,
                    Consecutivo = ++maximoLinea
                };
                lineasActuales.Add(destino);
                _contexto.RequisaDetalle.Add(destino);
            }

            destino.Bodega = bodega;
            destino.CodigoArticulo = Limite(origen.CodigoArticulo, 10);
            destino.DescripArticulo = Limite(origen.DescripArticulo, 50);
            destino.CantidadEntregada = RedondearEntero(origen.CantidadEntregada);
            destino.CantidadUtilizada = RedondearEntero(origen.CantidadUtilizada);
            destino.CantidadDevuelta = RedondearEntero(origen.CantidadDevuelta);
            destino.CantidadSobfal = RedondearEntero(origen.CantidadSobfal);
            destino.CostoUnitario = origen.CostoUnitario is { } unitario ? Math.Round(unitario, 6) : null;
            destino.CostoTotal = origen.CostoTotal is { } total ? Math.Round(total, 2) : null;
            destino.CentroCosto = Limite(origen.CentroCosto, 25);
            destino.CuentaContable = Limite(origen.CuentaContable, 25);
            // UMEDIDA no está en el formulario de edición: se conserva la del SP legacy.
        }

        var maximoTecnico = tecnicosActuales.Count == 0 ? 0 : tecnicosActuales.Max(t => t.Consecutivo);
        foreach (var origen in datos.Tecnicos)
        {
            var codigo = Limite(origen.CodigoTecnico, 4)
                ?? throw new InvalidOperationException("El técnico requiere código.");
            var iniciales = Limite(origen.Iniciales, 2)
                ?? throw new InvalidOperationException("El técnico requiere iniciales.");
            var destino = tecnicosActuales.FirstOrDefault(t =>
                t.CodigoTecnico == codigo && t.Iniciales == iniciales);

            if (destino is null)
            {
                destino = new RequisaTecnico
                {
                    RequisaNumero = numero,
                    Consecutivo = ++maximoTecnico,
                    CodigoTecnico = codigo,
                    Iniciales = iniciales
                };
                tecnicosActuales.Add(destino);
                _contexto.RequisaTecnico.Add(destino);
                continue;
            }

            destino.Iniciales = iniciales;
        }

        var lineasEnviadas = datos.Lineas.Select(l => l.Consecutivo).ToHashSet();
        var tecnicosEnviados = datos.Tecnicos
            .Select(t => (Limite(t.CodigoTecnico, 4), Limite(t.Iniciales, 2)))
            .ToHashSet();

        _contexto.RequisaDetalle.RemoveRange(
            lineasOriginales.Where(d => !lineasEnviadas.Contains(d.Consecutivo)));
        _contexto.RequisaTecnico.RemoveRange(
            tecnicosOriginales.Where(t => !tecnicosEnviados.Contains((t.CodigoTecnico, t.Iniciales))));
    }

    // ── Consultas auxiliares (rango + agrupación en memoria) ────────────────────────

    private sealed record ResumenLineas(int Total, string? Bodega);

    private async Task<Dictionary<string, ResumenLineas>> ResumenLineasAsync(
        string min,
        string max,
        CancellationToken cancellationToken)
    {
        var filas = await _contexto.RequisaDetalle.AsNoTracking()
            .Where(d => string.Compare(d.RequisaNumero, min) >= 0 &&
                        string.Compare(d.RequisaNumero, max) <= 0)
            .OrderBy(d => d.RequisaNumero).ThenBy(d => d.Consecutivo)
            .Select(d => new { d.RequisaNumero, d.Bodega })
            .ToListAsync(cancellationToken);

        return filas.GroupBy(f => f.RequisaNumero).ToDictionary(
            g => g.Key,
            g => new ResumenLineas(g.Count(), g.First().Bodega));
    }

    private async Task<Dictionary<string, int>> ConteoTecnicosAsync(
        string min,
        string max,
        CancellationToken cancellationToken)
    {
        var agrupados = await _contexto.RequisaTecnico.AsNoTracking()
            .Where(t => string.Compare(t.RequisaNumero, min) >= 0 &&
                        string.Compare(t.RequisaNumero, max) <= 0)
            .GroupBy(t => t.RequisaNumero)
            .Select(g => new { Numero = g.Key, Total = g.Count() })
            .ToListAsync(cancellationToken);

        return agrupados.ToDictionary(g => g.Numero, g => g.Total);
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

    private async Task<IReadOnlyDictionary<(string? Cliente, string? Locacion), string>> NombresLocacionAsync(
        IEnumerable<Requisa> cabeceras,
        CancellationToken cancellationToken)
    {
        var codigos = cabeceras
            .Where(r => !string.IsNullOrWhiteSpace(r.Locacion))
            .Select(r => r.Locacion!)
            .Distinct().ToList();
        if (codigos.Count == 0)
        {
            return new Dictionary<(string?, string?), string>();
        }

        var min = codigos.Min();
        var max = codigos.Max();
        var locaciones = await _contexto.VistaLocacionErp.AsNoTracking()
            .Where(l => string.Compare(l.Codigo, min) >= 0 && string.Compare(l.Codigo, max) <= 0)
            .Select(l => new { l.Codigo, l.Cliente, l.Nombre })
            .ToListAsync(cancellationToken);

        return cabeceras
            .Select(r => (Clave: (r.Cliente, r.Locacion), Nombre: locaciones
                .FirstOrDefault(l => l.Codigo == r.Locacion && l.Cliente == r.Cliente)?.Nombre))
            .Where(x => !string.IsNullOrWhiteSpace(x.Nombre))
            .GroupBy(x => x.Clave)
            .ToDictionary(g => g.Key, g => g.First().Nombre!);
    }

    private async Task<IReadOnlyDictionary<string, string>> NombresTecnicoAsync(
        IEnumerable<string> codigos,
        CancellationToken cancellationToken)
    {
        var lista = codigos
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Select(c => c.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (lista.Count == 0)
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        var min = lista.Min();
        var max = lista.Max();
        var tecnicos = await _contexto.VistaTecnicoErp.AsNoTracking()
            .Where(v => v.Activo == ActivoSi &&
                        string.Compare(v.Codigo, min) >= 0 &&
                        string.Compare(v.Codigo, max) <= 0)
            .Select(v => new { Codigo = v.Codigo.Trim(), v.NombreCompleto, v.Iniciales })
            .ToListAsync(cancellationToken);

        return tecnicos
            .Where(t => lista.Contains(t.Codigo, StringComparer.OrdinalIgnoreCase))
            .GroupBy(t => t.Codigo, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                g => g.Key,
                g => g.Select(t => t.NombreCompleto)
                        .FirstOrDefault(n => !string.IsNullOrWhiteSpace(n))?.Trim()
                    ?? g.Select(t => t.Iniciales)
                        .FirstOrDefault(n => !string.IsNullOrWhiteSpace(n))?.Trim()
                    ?? g.Key,
                StringComparer.OrdinalIgnoreCase);
    }

    private static decimal? RedondearEntero(decimal? valor)
        => valor is { } v ? Math.Round(v, 0) : null;

    private static string? Limite(string? valor, int maximo)
        => valor is null ? null : (valor.Trim() is { Length: > 0 } t ? t[..Math.Min(t.Length, maximo)] : null);
}
