namespace Orkin.Cotizador.Core.Domain.Entidades;

/// <summary>
/// Estado de aprobación y bloqueo de una plantilla <b>legacy</b>. Vive en tabla propia porque
/// <c>dbo.Plantilla_Orden_Trabajo</c> pertenece al ERP y no se le agregan columnas.
/// <para><c>Bloqueada</c> no se guarda: se calcula como <c>Aprobada &amp;&amp; !Desbloqueada</c>.
/// Una plantilla nueva no tiene fila aquí y se considera <c>PENDIENTE</c> (editable).</para>
/// </summary>
public class PlantillaEstado
{
    /// <summary>Número de plantilla legacy. No es FK: la tabla legacy no se migra.</summary>
    public long Plantilla { get; set; }

    public bool Aprobada { get; set; }

    /// <summary>
    /// <c>true</c> después de consumir un token autorizado. Sigue siendo <c>true</c> aunque se
    /// edite la plantilla: solo otra aprobación vuelve a enllavarla.
    /// </summary>
    public bool Desbloqueada { get; set; }

    public DateTime? AprobadaUtc { get; set; }

    public string? AprobadaPor { get; set; }

    public DateTime? DesbloqueadaUtc { get; set; }

    public string? DesbloqueadaPor { get; set; }

    public byte[] RowVersion { get; set; } = [];
}

/// <summary>
/// Token de un solo uso para desbloquear una plantilla aprobada. Igual que
/// <c>CotizacionAprobacion</c>, el texto claro <b>nunca</b> se guarda: solo su SHA-256.
/// </summary>
public class PlantillaDesbloqueoToken
{
    public Guid Id { get; set; }

    public long Plantilla { get; set; }

    /// <summary>SHA-256 en hexadecimal del token; índice único para que el lookup sea un seek.</summary>
    public string TokenHash { get; set; } = null!;

    public DateTime CreadoUtc { get; set; }

    public DateTime ExpiraUtc { get; set; }

    public string? CreadoPor { get; set; }

    public DateTime? ConsumidoUtc { get; set; }

    public string? ConsumidoPor { get; set; }

    /// <summary>
    /// Intentos fallidos. Un token de seis dígitos tiene solo un millón de combinaciones: sin
    /// este límite, la vigencia corta no alcanza a protegerlo.
    /// </summary>
    public int Intentos { get; set; }

    /// <summary>Reaprobación o emisión de un token nuevo: invalida los que no se usaron.</summary>
    public DateTime? RevocadoUtc { get; set; }

    public string? RevocadoPor { get; set; }

    public byte[] RowVersion { get; set; } = [];
}
