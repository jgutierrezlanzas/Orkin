using System.Net;

namespace Orkin.Cotizador.Core.Application.Notificaciones;

/// <summary>
/// Plantillas de los avisos que salen de los SPs legacy. Viven acá porque nadie las pidió editables
/// desde Administración (ADR-018): cambiar una es un cambio de código, no un parámetro.
/// <para>Todo dato que viene del ERP se codifica en HTML antes de meterse en el cuerpo. Un nombre
/// de cliente con <c>&lt;</c> no puede convertirse en markup del correo.</para>
/// </summary>
public static class PlantillasCorreo
{
    private const string Encabezado =
        "<div style=\"font-family:Segoe UI,Arial,sans-serif;color:#222;border-top:4px solid #E31837;padding:16px;\">" +
        "<h2 style=\"color:#E31837;margin:0 0 12px;\">ORKIN</h2>";

    private const string Pie =
        "<p style=\"font-size:11px;color:#777;margin-top:20px;\">" +
        "Este aviso fue generado automáticamente.</p></div>";

    public static string Visita(
        string cliente,
        string nombreCliente,
        string locacion,
        string servicio,
        string fechaInicio,
        string horaInicio,
        string fechaFinal,
        string horaFinal,
        string tecnico,
        string contacto)
    {
        var filas = new[]
        {
            ("Cliente", $"{cliente} — {nombreCliente}"),
            ("Locación", locacion),
            ("Servicio", servicio),
            ("Inicio", $"{fechaInicio} {horaInicio}".Trim()),
            ("Final", $"{fechaFinal} {horaFinal}".Trim()),
            ("Técnico", tecnico),
            ("Contacto", contacto)
        };

        var cuerpo = string.Concat(filas.Select(f =>
            $"<tr><td style=\"padding:4px 12px 4px 0;color:#666;\">{Html(f.Item1)}</td>" +
            $"<td style=\"padding:4px 0;\">{Html(f.Item2)}</td></tr>"));

        return Encabezado +
            "<p>Se tiene programada la siguiente visita:</p>" +
            $"<table style=\"border-collapse:collapse;font-size:14px;\">{cuerpo}</table>" +
            "<p>Por favor confirme la recepción de este aviso.</p>" + Pie;
    }

    public static string RequisasErradas(string numero, IReadOnlyList<string> lineas)
    {
        var detalle = string.Concat(lineas.Select(l => $"<li>{Html(l)}</li>"));

        return Encabezado +
            $"<p>La requisa <strong>{Html(numero)}</strong> tiene líneas con costo unitario " +
            "menor o igual a cero, o centro de costo sin asignar.</p>" +
            $"<ul style=\"font-size:13px;\">{detalle}</ul>" +
            "<p>Revísela en el módulo de requisas antes de trasladarla al ERP.</p>" + Pie;
    }

    /// <summary>
    /// Aviso que recibe cada aprobador. Trae el registro que se quiere aprobar, quién lo pide y dos
    /// enlaces: el panel con la notificación abierta —donde está el botón de acción— y el registro.
    /// </summary>
    public static string SolicitudAprobacion(
        string entidad,
        string registro,
        string resumen,
        string solicitante,
        string urlWeb,
        Guid notificacionId)
    {
        var abrir = Enlace(urlWeb, $"/notificaciones?abrir={notificacionId:N}");
        var esPlantilla = string.Equals(entidad, AprobacionClave.Plantilla, StringComparison.Ordinal);
        var esDesbloqueoPlantilla = string.Equals(
            entidad, AprobacionClave.DesbloqueoPlantilla, StringComparison.Ordinal);
        var destino = esPlantilla || esDesbloqueoPlantilla
            ? $"/plantillas?registro={Uri.EscapeDataString(registro)}"
            : $"/requisas?registro={Uri.EscapeDataString(registro)}";
        var ver = Enlace(urlWeb, destino);
        var accion = esPlantilla
            ? "Aprobar plantilla"
            : esDesbloqueoPlantilla ? "Autorizar desbloqueo" : "Autorizar desbloqueo";
        var nombre = esPlantilla || esDesbloqueoPlantilla ? "plantilla" : "requisa";

        return Encabezado +
            $"<p>Se solicita su aprobación para la <strong>{Html(nombre)}</strong> " +
            $"<strong>{Html(registro)}</strong>.</p>" +
            $"<table style=\"border-collapse:collapse;font-size:14px;\">" +
            $"<tr><td style=\"padding:4px 12px 4px 0;color:#666;\">Solicitada por</td>" +
            $"<td style=\"padding:4px 0;\">{Html(solicitante)}</td></tr>" +
            $"<tr><td style=\"padding:4px 12px 4px 0;color:#666;\">Resumen</td>" +
            $"<td style=\"padding:4px 0;\">{Html(resumen)}</td></tr></table>" +
            $"<p style=\"margin-top:16px;\">" +
            $"<a href=\"{Html(abrir)}\" style=\"background:#E31837;color:#fff;padding:10px 16px;" +
            $"text-decoration:none;border-radius:4px;\">{accion}</a></p>" +
            $"<p style=\"font-size:13px;\">Si prefiere revisar el registro antes de decidir, " +
            $"<a href=\"{Html(ver)}\">ábralo acá</a>. El botón lo lleva a su panel de notificaciones; " +
            "si no tiene sesión abierta, ingrese con su usuario y volverá a esta solicitud.</p>" + Pie;
    }

    /// <summary>
    /// Confirmación para quien pidió la aprobación. En requisas incluye el token de un solo uso,
    /// para que funcione tanto desde el correo como desde el panel de notificaciones.
    /// </summary>
    public static string AprobacionConcedida(
        string entidad,
        string registro,
        string aprobador,
        string urlWeb,
        string? token = null,
        DateTime? expiraUtc = null)
    {
        var esPlantilla = string.Equals(entidad, AprobacionClave.Plantilla, StringComparison.Ordinal) ||
            string.Equals(entidad, AprobacionClave.DesbloqueoPlantilla, StringComparison.Ordinal);
        var destino = esPlantilla
            ? $"/plantillas?registro={Uri.EscapeDataString(registro)}"
            : $"/requisas?registro={Uri.EscapeDataString(registro)}";
        var ver = Enlace(urlWeb, destino);
        var nombre = esPlantilla ? "plantilla" : "requisa";

        var cuerpo = Encabezado +
            $"<p>La <strong>{Html(nombre)}</strong> " +
            $"<strong>{Html(registro)}</strong> fue " +
            $"{Html(esPlantilla && token is null ? "aprobada" : "autorizada para desbloqueo")} " +
            $"por {Html(aprobador)}.</p>";

        if (!string.IsNullOrWhiteSpace(token))
        {
            cuerpo +=
                "<p>Su token de desbloqueo es " +
                $"<strong style=\"font-size:18px;letter-spacing:2px;\">{Html(token)}</strong>. " +
                "Es de un solo uso y vence " +
                $"{Html(expiraUtc?.ToLocalTime().ToString("dd/MM/yyyy HH:mm") ?? "en diez minutos")}.</p>";
        }

        return cuerpo +
            $"<p><a href=\"{Html(ver)}\">Abrir el registro</a> para continuar con el trabajo.</p>" + Pie;
    }

    /// <summary>Compone el enlace absoluto sin duplicar barras ni inventar un dominio.</summary>
    private static string Enlace(string urlWeb, string ruta)
    {
        var origen = (urlWeb ?? string.Empty).Trim().TrimEnd('/');
        return string.IsNullOrEmpty(origen) ? ruta : origen + ruta;
    }

    private static string Html(string? valor) => WebUtility.HtmlEncode(valor ?? string.Empty);
}
