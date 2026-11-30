namespace Orkin.Cotizador.UI.Web.Client.Models;

/// <summary>Resultado de una vuelta manual de la cola (recoger o procesar).</summary>
public sealed class ResultadoColaVista
{
    public int Encolados { get; set; }
    public int Enviados { get; set; }
    public int Fallidos { get; set; }
    public string? Mensaje { get; set; }
}

/// <summary>
/// Estado del SMTP que devuelve la API. La clave nunca viaja: solo se dice si existe.
/// </summary>
public sealed class NotificacionConfiguracionVista
{
    public bool CorreoHabilitado { get; set; }
    public string Servidor { get; set; } = string.Empty;
    public int Puerto { get; set; }
    public bool UsarSsl { get; set; }
    public string De { get; set; } = string.Empty;
    public string NombreDe { get; set; } = string.Empty;
    public bool TieneCredenciales { get; set; }
    public bool JobHabilitado { get; set; }
    public int IntervaloSegundos { get; set; }
    public int MaximoIntentos { get; set; }
    public int BackoffBaseSegundos { get; set; }
    public bool ValidarDefinicionesSp { get; set; }
    public string CorreoInterno { get; set; } = string.Empty;
    public string UrlWeb { get; set; } = string.Empty;
}

/// <summary>Quiénes fueron notificados al pedir una aprobación.</summary>
public sealed class SolicitudAprobacionResultadoVista
{
    public int Enviados { get; set; }
    public List<string> Destinatarios { get; set; } = [];
    public string? Mensaje { get; set; }
}

/// <summary>Resultado de aprobar una plantilla desde el panel.</summary>
public sealed class ResultadoAprobacionPlantillaVista
{
    public long Plantilla { get; set; }
    public bool Aprobada { get; set; }
    public DateTime? AprobadaUtc { get; set; }
}

/// <summary>Token de un solo uso entregado al autorizar una requisa desde el panel.</summary>
public sealed class ResultadoAutorizacionRequisaVista
{
    public string Numero { get; set; } = string.Empty;
    public string Token { get; set; } = string.Empty;
    public DateTime ExpiraUtc { get; set; }
}

/// <summary>Token de un solo uso entregado al autorizar el desbloqueo de una plantilla.</summary>
public sealed class ResultadoAutorizacionPlantillaVista
{
    public long Plantilla { get; set; }
    public string Token { get; set; } = string.Empty;
    public DateTime ExpiraUtc { get; set; }
}
