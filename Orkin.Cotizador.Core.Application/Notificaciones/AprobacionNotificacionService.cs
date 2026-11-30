using System.Globalization;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Orkin.Cotizador.Core.Domain.Comun;
using Orkin.Cotizador.Core.Domain.Entidades;
using Orkin.Cotizador.Core.Infrastructure.Persistence;
using Orkin.Cotizador.Core.Application.Plantillas;
using Orkin.Cotizador.Core.Application.Requisas;

namespace Orkin.Cotizador.Core.Application.Notificaciones;

/// <inheritdoc cref="IAprobacionNotificacionService" />
/// <remarks>
/// <para><b>El permiso se resuelve en la base, no en el token del solicitante.</b> Quién recibe el
/// aviso se decide al encolarlo; quien puede ejecutar la acción se decide con el <c>Authorize</c>
/// del endpoint. Así quitarle el permiso a alguien deja de enviarle solicitudes nuevas en cuanto se
/// acaba su sesión, sin tocar secretos ni listas de correo.</para>
/// <para><b>La notificación se marca como atendida al ejecutar la acción.</b> <c>LeidoUtc</c> hace
/// las veces de "resuelta": evita que un doble clic desde el correo apruebe dos veces o emita dos
/// tokens, y mantiene el badge de la campana en cero sin columnas nuevas.</para>
/// </remarks>
public sealed class AprobacionNotificacionService : IAprobacionNotificacionService
{
    private const string PermisoPlantilla = "PLANTILLAS.APROBAR";
    private const string PermisoDesbloqueoPlantilla = "PLANTILLAS.DESBLOQUEAR";
    private const string PermisoRequisa = "REQUISAS.DESBLOQUEAR";

    private readonly CotizadorDbContext _contexto;
    private readonly INotificacionService _notificaciones;
    private readonly PlantillaService _plantillas;
    private readonly RequisaService _requisas;
    private readonly NotificacionesOpciones _opciones;
    private readonly IContextoUsuario _contextoUsuario;
    private readonly TimeProvider _reloj;
    private readonly ILogger<AprobacionNotificacionService> _log;

    public AprobacionNotificacionService(
        CotizadorDbContext contexto,
        INotificacionService notificaciones,
        PlantillaService plantillas,
        RequisaService requisas,
        IOptions<NotificacionesOpciones> opciones,
        IContextoUsuario contextoUsuario,
        TimeProvider reloj,
        ILogger<AprobacionNotificacionService> log)
    {
        _contexto = contexto;
        _notificaciones = notificaciones;
        _plantillas = plantillas;
        _requisas = requisas;
        _opciones = opciones.Value;
        _contextoUsuario = contextoUsuario;
        _reloj = reloj;
        _log = log;
    }

    /// <inheritdoc />
    public async Task<SolicitudAprobacionResultado> SolicitarPlantillaAsync(
        long plantillaId,
        CancellationToken cancellationToken = default)
    {
        var plantilla = await _plantillas.ObtenerAsync(plantillaId, cancellationToken)
            ?? throw new KeyNotFoundException($"No existe la plantilla {plantillaId}.");

        var solicitante = await SolicitanteActualAsync(cancellationToken)
            ?? throw new InvalidOperationException(
                "Su usuario no tiene correo registrado; no se puede enviar la confirmación.");

        var aprobadores = await AprobadoresAsync(PermisoPlantilla, cancellationToken);
        if (aprobadores.Count == 0)
        {
            return new SolicitudAprobacionResultado(0, [],
                $"No hay usuarios activos con el permiso {PermisoPlantilla}.");
        }

        var resumen = string.Join(" · ", new[]
        {
            plantilla.ClienteNombre,
            plantilla.Cabecera.Locacion,
            plantilla.Cabecera.DescripTrabajo
        }.Where(s => !string.IsNullOrWhiteSpace(s)));

        var registro = plantillaId.ToString(CultureInfo.InvariantCulture);
        var asunto = $"Solicitud de aprobación de plantilla {registro}";
        var enviados = 0;

        foreach (var aprobador in aprobadores)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var id = Guid.NewGuid();
            var cuerpo = PlantillasCorreo.SolicitudAprobacion(
                AprobacionClave.Plantilla, registro, resumen,
                await NombreUsuarioAsync(solicitante.Id, cancellationToken), _opciones.UrlWeb, id);

            var encolada = await _notificaciones.EncolarAsync(new SolicitudNotificacion(
                TipoCodigo: "SOLICITUD_APROBACION",
                Destinatario: aprobador,
                Asunto: asunto,
                CuerpoHtml: cuerpo,
                ClaveNegocio: AprobacionClave.Solicitar(
                    AprobacionClave.Plantilla, registro, solicitante.Id, id),
                Id: id), cancellationToken);

            if (encolada.HasValue)
            {
                enviados++;
            }
        }

        return new SolicitudAprobacionResultado(enviados, aprobadores);
    }

    /// <inheritdoc />
    public async Task<SolicitudAprobacionResultado> SolicitarRequisaAsync(
        string numero,
        CancellationToken cancellationToken = default)
    {
        var requisa = await _requisas.ObtenerAsync(numero, cancellationToken)
            ?? throw new KeyNotFoundException($"No existe la requisa {numero}.");

        var solicitante = await SolicitanteActualAsync(cancellationToken)
            ?? throw new InvalidOperationException(
                "Su usuario no tiene correo registrado; no se puede enviar la confirmación.");

        var aprobadores = await AprobadoresAsync(PermisoRequisa, cancellationToken);
        if (aprobadores.Count == 0)
        {
            return new SolicitudAprobacionResultado(0, [],
                $"No hay usuarios activos con el permiso {PermisoRequisa}.");
        }

        var resumen = string.Join(" · ", new[]
        {
            requisa.Cabecera.Cliente,
            requisa.LocacionNombre,
            requisa.Cabecera.Instrucciones
        }.Where(s => !string.IsNullOrWhiteSpace(s)));

        var asunto = $"Solicitud de autorización de requisa {numero}";
        var enviados = 0;

        foreach (var aprobador in aprobadores)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var id = Guid.NewGuid();
            var cuerpo = PlantillasCorreo.SolicitudAprobacion(
                AprobacionClave.Requisa, numero, resumen,
                await NombreUsuarioAsync(solicitante.Id, cancellationToken), _opciones.UrlWeb, id);

            var encolada = await _notificaciones.EncolarAsync(new SolicitudNotificacion(
                TipoCodigo: "SOLICITUD_APROBACION",
                Destinatario: aprobador,
                Asunto: asunto,
                CuerpoHtml: cuerpo,
                ClaveNegocio: AprobacionClave.Solicitar(
                    AprobacionClave.Requisa, numero, solicitante.Id, id),
                Id: id), cancellationToken);

            if (encolada.HasValue)
            {
                enviados++;
            }
        }

        return new SolicitudAprobacionResultado(enviados, aprobadores);
    }

    /// <inheritdoc />
    public async Task<SolicitudAprobacionResultado> SolicitarDesbloqueoPlantillaAsync(
        long plantillaId,
        CancellationToken cancellationToken = default)
    {
        var plantilla = await _plantillas.ObtenerAsync(plantillaId, cancellationToken)
            ?? throw new KeyNotFoundException($"No existe la plantilla {plantillaId}.");

        if (!plantilla.Estado.Bloqueada)
        {
            throw new InvalidOperationException(
                "La plantilla no está bloqueada; no hay desbloqueo que autorizar.");
        }

        var solicitante = await SolicitanteActualAsync(cancellationToken)
            ?? throw new InvalidOperationException(
                "Su usuario no tiene correo registrado; no se puede enviar la confirmación.");

        var aprobadores = await AprobadoresAsync(PermisoDesbloqueoPlantilla, cancellationToken);
        if (aprobadores.Count == 0)
        {
            return new SolicitudAprobacionResultado(0, [],
                $"No hay usuarios activos con el permiso {PermisoDesbloqueoPlantilla}.");
        }

        var resumen = string.Join(" · ", new[]
        {
            plantilla.ClienteNombre,
            plantilla.Cabecera.Locacion,
            plantilla.Cabecera.DescripTrabajo
        }.Where(s => !string.IsNullOrWhiteSpace(s)));

        var registro = plantillaId.ToString(CultureInfo.InvariantCulture);
        var asunto = $"Solicitud de token para desbloquear plantilla {registro}";
        var enviados = 0;

        foreach (var aprobador in aprobadores)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var id = Guid.NewGuid();
            var cuerpo = PlantillasCorreo.SolicitudAprobacion(
                AprobacionClave.DesbloqueoPlantilla, registro, resumen,
                await NombreUsuarioAsync(solicitante.Id, cancellationToken), _opciones.UrlWeb, id);

            var encolada = await _notificaciones.EncolarAsync(new SolicitudNotificacion(
                TipoCodigo: "SOLICITUD_APROBACION",
                Destinatario: aprobador,
                Asunto: asunto,
                CuerpoHtml: cuerpo,
                ClaveNegocio: AprobacionClave.Solicitar(
                    AprobacionClave.DesbloqueoPlantilla, registro, solicitante.Id, id),
                Id: id), cancellationToken);

            if (encolada.HasValue)
            {
                enviados++;
            }
        }

        return new SolicitudAprobacionResultado(enviados, aprobadores);
    }

    /// <inheritdoc />
    public async Task<ResultadoAprobacionPlantilla> AprobarPlantillaAsync(
        Guid notificacionId,
        CancellationToken cancellationToken = default)
    {
        var (fila, aprobacion) = await SolicitudParaAccionAsync(
            notificacionId, AprobacionClave.Plantilla, cancellationToken);

        if (!long.TryParse(aprobacion.Registro, NumberStyles.None, CultureInfo.InvariantCulture, out var plantillaId))
        {
            throw new InvalidOperationException("La notificación no trae una plantilla válida.");
        }

        var estado = await _plantillas.AprobarAsync(plantillaId, cancellationToken);
        await ResolverAsync(fila, aprobacion, token: null, cancellationToken);
        await ConfirmarAsync(
            aprobacion, aprobador: await NombreAprobadorAsync(cancellationToken),
            token: null, expiraUtc: null, cancellationToken);

        return new ResultadoAprobacionPlantilla(plantillaId, estado.Aprobada, estado.AprobadaUtc);
    }

    /// <inheritdoc />
    public async Task<ResultadoAutorizacionRequisa> AutorizarRequisaAsync(
        Guid notificacionId,
        CancellationToken cancellationToken = default)
    {
        var (fila, aprobacion) = await SolicitudParaAccionAsync(
            notificacionId, AprobacionClave.Requisa, cancellationToken);

        var autorizado = await _requisas.AutorizarDesbloqueoAsync(aprobacion.Registro, cancellationToken);
        await ResolverAsync(fila, aprobacion, token: autorizado.Token, cancellationToken);
        await ConfirmarAsync(
            aprobacion, aprobador: await NombreAprobadorAsync(cancellationToken),
            token: autorizado.Token, expiraUtc: autorizado.ExpiraUtc, cancellationToken);

        return new ResultadoAutorizacionRequisa(
            aprobacion.Registro, autorizado.Token, autorizado.ExpiraUtc);
    }

    /// <inheritdoc />
    public async Task<ResultadoAutorizacionPlantilla> AutorizarDesbloqueoPlantillaAsync(
        Guid notificacionId,
        CancellationToken cancellationToken = default)
    {
        var (fila, aprobacion) = await SolicitudParaAccionAsync(
            notificacionId, AprobacionClave.DesbloqueoPlantilla, cancellationToken);

        if (!long.TryParse(aprobacion.Registro, NumberStyles.None, CultureInfo.InvariantCulture, out var plantillaId))
        {
            throw new InvalidOperationException("La notificación no trae una plantilla válida.");
        }

        var autorizado = await _plantillas.AutorizarDesbloqueoAsync(plantillaId, cancellationToken);
        await ResolverAsync(fila, aprobacion, token: autorizado.Token, cancellationToken);
        await ConfirmarAsync(
            aprobacion, aprobador: await NombreAprobadorAsync(cancellationToken),
            token: autorizado.Token, expiraUtc: autorizado.ExpiraUtc, cancellationToken);

        return new ResultadoAutorizacionPlantilla(
            plantillaId, autorizado.Token, autorizado.ExpiraUtc);
    }

    /// <summary>
    /// Verifica que la fila sea una solicitud para el correo del usuario actual y que todavía no se
    /// haya atendido. Sin esta comprobación, cualquier persona con el permiso podría ejecutar la
    /// acción pasando el id de la notificación de otro.
    /// </summary>
    private async Task<(NotificacionEnviada Fila, AprobacionResumen Aprobacion)> SolicitudParaAccionAsync(
        Guid notificacionId,
        string entidad,
        CancellationToken cancellationToken)
    {
        var correo = await CorreoDelUsuarioActualAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(correo))
        {
            throw new InvalidOperationException(
                "Su usuario no tiene correo registrado; no se puede verificar la solicitud.");
        }

        var destino = correo.ToUpperInvariant();
        var fila = await _contexto.NotificacionEnviada
            .FirstOrDefaultAsync(
                n => n.Id == notificacionId &&
                     n.Destinatario != null &&
                     n.Destinatario.ToUpper() == destino,
                cancellationToken)
            ?? throw new KeyNotFoundException("La notificación no existe o no le corresponde.");

        var aprobacion = AprobacionClave.Leer(fila.ClaveNegocio);
        if (aprobacion is null || !aprobacion.EsSolicitud ||
            !string.Equals(aprobacion.Entidad, entidad, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Esa notificación no es una solicitud de aprobación.");
        }

        return (fila, aprobacion);
    }

    /// <summary>
    /// Convierte la solicitud en respuesta: cambia la clave y marca la fila como leída en la misma
    /// transacción. Es lo que impide aprobar dos veces aunque el aprobador tenga el correo abierto
    /// en dos dispositivos, sin confundir "abrí el aviso" con "ya lo resolví".
    /// </summary>
    private async Task ResolverAsync(
        NotificacionEnviada fila,
        AprobacionResumen aprobacion,
        string? token,
        CancellationToken cancellationToken)
    {
        if (!Guid.TryParseExact(aprobacion.Solicitante, "N", out var solicitanteId))
        {
            throw new InvalidOperationException("La notificación no trae un solicitante válido.");
        }

        fila.ClaveNegocio = AprobacionClave.Responder(
            aprobacion.Entidad, aprobacion.Registro, solicitanteId, fila.Id, token);
        fila.LeidoUtc = _reloj.GetUtcNow().UtcDateTime;
        await _contexto.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Avisa al solicitante de que su registro ya está aprobado. Si el correo falla, la
    /// aprobación ya ejecutada no se deshace: se deja constancia en el log y se sigue.</summary>
    private async Task ConfirmarAsync(
        AprobacionResumen aprobacion,
        string aprobador,
        string? token,
        DateTime? expiraUtc,
        CancellationToken cancellationToken)
    {
        if (!Guid.TryParseExact(aprobacion.Solicitante, "N", out var solicitanteId))
        {
            _log.LogWarning(
                "La aprobación se ejecutó pero la solicitud {Notificacion} no trae un solicitante válido.",
                aprobacion.NotificacionId);
            return;
        }

        var destino = await CorreoDelUsuarioAsync(solicitanteId, cancellationToken);
        if (destino is null)
        {
            _log.LogWarning(
                "La aprobación se ejecutó pero el solicitante {Usuario} ya no tiene correo registrado.",
                solicitanteId);
            return;
        }

        try
        {
            var id = Guid.NewGuid();
            var cuerpo = PlantillasCorreo.AprobacionConcedida(
                aprobacion.Entidad, aprobacion.Registro, aprobador, _opciones.UrlWeb, token, expiraUtc);

            await _notificaciones.EncolarAsync(new SolicitudNotificacion(
                TipoCodigo: "APROBACION_CONCEDIDA",
                Destinatario: destino,
                Asunto: AsuntoConfirmacion(aprobacion),
                CuerpoHtml: cuerpo,
                ClaveNegocio: AprobacionClave.Responder(
                    aprobacion.Entidad, aprobacion.Registro, solicitanteId, id, token),
                Id: id), cancellationToken);
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex,
                "La aprobación se ejecutó pero no se pudo encolar la confirmación a {Destinatario}.",
                destino);
        }
    }

    private static string AsuntoConfirmacion(AprobacionResumen aprobacion)
        => aprobacion.Entidad switch
        {
            AprobacionClave.Plantilla => $"Plantilla {aprobacion.Registro} aprobada",
            AprobacionClave.DesbloqueoPlantilla =>
                $"Token para desbloquear plantilla {aprobacion.Registro}",
            _ => $"Requisa {aprobacion.Registro} autorizada"
        };

    /// <summary>
    /// Correos de los usuarios activos con el permiso vigente, sea directo o por un rol activo. Una
    /// denegación directa vigente gana sobre el rol, igual que en el token JWT; si la denegación
    /// venció, ya no cuenta.
    /// </summary>
    private async Task<IReadOnlyList<string>> AprobadoresAsync(
        string codigoPermiso,
        CancellationToken cancellationToken)
    {
        var ahora = _reloj.GetUtcNow().UtcDateTime;

        var correos = await AprobadoresPorPermiso
            .Correos(_contexto, codigoPermiso, ahora)
            .ToListAsync(cancellationToken);

        return correos
            .Where(NotificacionService.EsCorreoValido)
            .Select(c => c.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private async Task<(Guid Id, string Email)?> SolicitanteActualAsync(
        CancellationToken cancellationToken)
    {
        var id = _contextoUsuario.UsuarioId;
        if (id is null)
        {
            return null;
        }

        var correo = await CorreoDelUsuarioAsync(id.Value, cancellationToken);
        return correo is null ? null : (id.Value, correo);
    }

    private async Task<string?> CorreoDelUsuarioAsync(Guid id, CancellationToken cancellationToken)
        => (await _contexto.Usuario
                    .AsNoTracking()
                    .Where(u => u.Id == id)
                    .Select(u => u.Email)
                    .FirstOrDefaultAsync(cancellationToken))
               ?.Trim();

    private async Task<string?> CorreoDelUsuarioActualAsync(CancellationToken cancellationToken)
    {
        var id = _contextoUsuario.UsuarioId;
        return id is null ? null : await CorreoDelUsuarioAsync(id.Value, cancellationToken);
    }

    private async Task<string> NombreUsuarioAsync(Guid id, CancellationToken cancellationToken)
        => (await _contexto.Usuario
                    .AsNoTracking()
                    .Where(u => u.Id == id)
                    .Select(u => u.NombreCompleto)
                    .FirstOrDefaultAsync(cancellationToken))
           ?? await CorreoDelUsuarioAsync(id, cancellationToken)
           ?? _contextoUsuario.NombreUsuario
           ?? "Usuario";

    private async Task<string> NombreAprobadorAsync(CancellationToken cancellationToken)
    {
        var id = _contextoUsuario.UsuarioId;
        return id is null
            ? _contextoUsuario.NombreUsuario ?? "Aprobador"
            : await NombreUsuarioAsync(id.Value, cancellationToken);
    }
}
