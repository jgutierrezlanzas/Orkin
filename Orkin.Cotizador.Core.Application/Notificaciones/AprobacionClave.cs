namespace Orkin.Cotizador.Core.Application.Notificaciones;

/// <summary>
/// Codifica la intención de una solicitud de aprobación dentro de <c>ClaveNegocio</c>.
/// <para><b>Por qué vive acá y no en una tabla nueva:</b> <c>dbo.NotificacionEnviada</c> ya es la
/// bitácora de cada correo y ya tiene una clave de negocio para evitar duplicados. Meter la
/// entidad, el registro, el solicitante y —cuando corresponde— el token en esa clave da a la bandeja
/// toda la información que necesita para dibujar el botón correcto sin migración ni tabla espejo.
/// Es texto corto, determinista y legible en SQL cuando hay que diagnosticar un envío.</para>
/// <para><b>El solicitante se guarda como Guid, no como correo.</b> La columna mide 200 caracteres y
/// un correo puede ocupar 256; truncar la clave por la derecha habría destruido el identificador de
/// la notificación justo cuando más se necesita. El nombre y el correo se resuelven desde
/// <c>seg.Usuario</c> al mostrar la bandeja y al confirmar la aprobación.</para>
/// <para><b>El token viaja en claro solo en la notificación de respuesta.</b> Ya viaja en claro en el
/// correo, es de un solo uso y dura diez minutos; esconderlo en la base mientras el correo lo
/// muestra no aumentaría la seguridad y sí impediría que el panel lo pusiera a disposición del
/// solicitante. La huella que se valida sigue siendo la única que guarda la tabla de tokens.</para>
/// </summary>
public static class AprobacionClave
{
    private const string Prefijo = "APROBACION";

    /// <summary>Prefijo que distingue las filas de aprobación en la bandeja, estén enviadas o no.</summary>
    public const string PrefijoClave = Prefijo + "|";

    private const string Solicitud = "SOL";
    private const string Respuesta = "RES";
    private const string SinToken = "-";
    private const string FormatoId = "N";

    public const string Plantilla = "PLANTILLA";
    public const string DesbloqueoPlantilla = "DESBLOQUEO_PLANTILLA";
    public const string Requisa = "REQUISA";

    /// <summary>Clave de una solicitud enviada a los aprobadores.</summary>
    public static string Solicitar(
        string entidad,
        string registro,
        Guid solicitanteId,
        Guid notificacionId)
        => string.Join('|',
            Prefijo, Solicitud, entidad, registro,
            solicitanteId.ToString(FormatoId), SinToken, notificacionId.ToString(FormatoId));

    /// <summary>Clave de la respuesta al solicitante. El token solo se incluye en desbloqueos.</summary>
    public static string Responder(
        string entidad,
        string registro,
        Guid solicitanteId,
        Guid notificacionId,
        string? token = null)
        => string.Join('|',
            Prefijo, Respuesta, entidad, registro,
            solicitanteId.ToString(FormatoId),
            string.IsNullOrWhiteSpace(token) ? SinToken : token,
            notificacionId.ToString(FormatoId));

    /// <summary>Lee la clave; <c>null</c> cuando la fila es un aviso legacy sin intención de aprobación.</summary>
    public static AprobacionResumen? Leer(string? clave)
    {
        if (string.IsNullOrWhiteSpace(clave))
        {
            return null;
        }

        var partes = clave.Split('|');
        if (partes.Length != 7 ||
            !string.Equals(partes[0], Prefijo, StringComparison.Ordinal) ||
            !Guid.TryParseExact(partes[4], FormatoId, out var solicitanteId) ||
            !Guid.TryParseExact(partes[6], FormatoId, out var notificacionId))
        {
            return null;
        }

        var esSolicitud = string.Equals(partes[1], Solicitud, StringComparison.Ordinal);
        var esRespuesta = string.Equals(partes[1], Respuesta, StringComparison.Ordinal);

        if (!esSolicitud && !esRespuesta)
        {
            return null;
        }

        var entidad = partes[2];
        var esPlantilla = string.Equals(entidad, Plantilla, StringComparison.Ordinal);
        var esDesbloqueoPlantilla = string.Equals(entidad, DesbloqueoPlantilla, StringComparison.Ordinal);
        var esRequisa = string.Equals(entidad, Requisa, StringComparison.Ordinal);

        if (!esPlantilla && !esDesbloqueoPlantilla && !esRequisa)
        {
            return null;
        }

        var token = string.Equals(partes[5], SinToken, StringComparison.Ordinal) ? null : partes[5];
        var registro = partes[3];

        string accion;
        if (esSolicitud)
        {
            accion = esPlantilla
                ? "APROBAR_PLANTILLA"
                : esDesbloqueoPlantilla
                    ? "AUTORIZAR_DESBLOQUEO_PLANTILLA"
                    : "AUTORIZAR_REQUISA";
        }
        else if (esPlantilla)
        {
            accion = "VER_PLANTILLA";
        }
        else if (esDesbloqueoPlantilla)
        {
            accion = token is null ? "VER_PLANTILLA" : "USAR_TOKEN_PLANTILLA";
        }
        else
        {
            accion = token is null ? "VER_REQUISA" : "USAR_TOKEN_REQUISA";
        }

        return new AprobacionResumen(
            esSolicitud,
            entidad,
            registro,
            solicitanteId.ToString(FormatoId),
            notificacionId,
            token,
            accion);
    }
}

/// <summary>Intención extraída de una clave de aprobación.</summary>
public sealed record AprobacionResumen(
    bool EsSolicitud,
    string Entidad,
    string Registro,
    string Solicitante,
    Guid NotificacionId,
    string? Token,
    string AccionCodigo);
