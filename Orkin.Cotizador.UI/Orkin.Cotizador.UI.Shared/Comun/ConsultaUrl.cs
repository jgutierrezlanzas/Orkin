namespace Orkin.Cotizador.UI.Shared.Comun;

/// <summary>
/// Lectura mínima de la cadena de consulta, compartida por el panel de notificaciones y las
/// pantallas de plantillas y requisas.
/// <para><b>Por qué no usa <c>QueryHelpers</c>:</b> ese tipo vive en <c>Microsoft.AspNetCore.WebUtilities</c>,
/// que no forma parte del paquete del cliente Blazor WebAssembly. Agregar un paquete del servidor
/// para leer un parámetro no vale la dependencia.</para>
/// </summary>
public static class ConsultaUrl
{
    public static string? Valor(string url, string nombre)
    {
        var inicio = url.IndexOf('?');
        if (inicio < 0 || inicio == url.Length - 1)
        {
            return null;
        }

        foreach (var parte in url[(inicio + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var separador = parte.IndexOf('=');
            var clave = separador < 0 ? parte : parte[..separador];

            if (!string.Equals(Uri.UnescapeDataString(clave), nombre, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            return separador < 0
                ? string.Empty
                : Uri.UnescapeDataString(parte[(separador + 1)..].Replace('+', ' '));
        }

        return null;
    }
}
