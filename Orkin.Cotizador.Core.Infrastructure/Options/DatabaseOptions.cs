using Microsoft.Data.SqlClient;

namespace Orkin.Cotizador.Core.Infrastructure.Options;

/// <summary>
/// Configuración de la conexión a SQL Server (ADR-006). Se enlaza desde la sección
/// <c>Database</c> de <c>appsettings</c> y de las variables de entorno, que DotNetEnv inyecta antes.
/// <para>La cadena de conexión <b>no</b> está en un valor por defecto: si faltara, la conexión se
/// registra igual pero falla al primer uso, y ese error dice "no hay cadena de conexión" en lugar de
/// apuntar a una base que no es la del ambiente.</para>
/// </summary>
public sealed class DatabaseOptions
{
    public const string Seccion = "Database";

    /// <summary>Cadena de conexión. Viene de <c>ConnectionStrings__CotizadorDb</c> o de <c>.env</c>.</summary>
    public string ConnectionString { get; set; } = null!;

    /// <summary>
    /// Espera máxima de un comando. Alto a propósito: una importación del ERP o un reporte de
    /// cotizaciones legue de minutos, y cortarlos produce errores confusos.
    /// </summary>
    public int CommandTimeoutSegundos { get; set; } = 180;

    /// <summary>
    /// Reintentos ante fallos transitorios. Cubre el arranque de la API mientras SQL Server
    /// todavía está levantándose en el contenedor de desarrollo.
    /// </summary>
    public int MaxRetryCount { get; set; } = 5;

    /// <summary>
    /// Aplicar las migraciones pendientes al arrancar.
    /// <para>En Staging y Producción se deja en <c>true</c> en el ENV_FILE de la API: la API aplica
    /// solo lo que falta con <c>MigrateAsync</c> (idempotente) y el pipeline no ejecuta
    /// <c>dotnet ef</c>. Con <c>false</c>, el arranque falla si hay pendientes en lugar de dejar la
    /// aplicación levantada contra un esquema viejo.</para>
    /// </summary>
    public bool AplicarMigracionesAlArrancar { get; set; } = true;

    /// <summary>
    /// Red de seguridad: detecta la base del ERP por su <b>nombre exacto</b> para que ni un arranque
    /// manual (fuera del pipeline, que ya la rechaza) pueda aplicar migraciones ahí. Cada entorno
    /// nombra su BD de plataforma como quiera; un nombre que solo contenga «SINCOERPORKIN» no es la
    /// BD del ERP.
    /// </summary>
    public bool ApuntaAlErp
    {
        get
        {
            if (string.IsNullOrWhiteSpace(ConnectionString))
            {
                return false;
            }

            var constructor = new SqlConnectionStringBuilder(ConnectionString);
            return string.Equals(
                constructor.InitialCatalog,
                "SINCOERPORKIN",
                StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// Exponer los datos sensibles en los mensajes de error. <c>false</c> siempre fuera de
    /// desarrollo: un <c>SqlException</c> puede traer el texto de la consulta con valores.
    /// </summary>
    public bool EnableSensitiveDataLogging { get; set; }
}
