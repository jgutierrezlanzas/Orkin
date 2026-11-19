namespace Orkin.Cotizador.Core.Domain.Entidades;

/// <summary>
/// Desbloqueo autorizado de una requisa <b>legacy</b>. Vive en tabla propia porque
/// <c>dbo.Requisa</c> pertenece al ERP y no se le agregan columnas.
/// <para>
/// A diferencia de las plantillas, acá no hay <c>REQUISAS.APROBAR</c>: la aprobación la hace el
/// legacy cuando pone <c>ESTADO = AP</c>. Por eso <c>Aprobada</c> se deriva de la cabecera y esta
/// tabla solo guarda cuándo se autorizó la edición de esa requisa aprobada. <c>Bloqueada</c> no se
/// persiste: es <c>AP &amp;&amp; !Desbloqueada</c>.
/// </para>
/// </summary>
public class RequisaEstado
{
    /// <summary>PK legacy <c>REQUISA_NUMERO</c>. No es FK: la tabla legacy no se migra.</summary>
    public string RequisaNumero { get; set; } = null!;

    /// <summary><c>true</c> después de consumir un token autorizado; sigue vigente al editar.</summary>
    public bool Desbloqueada { get; set; }

    public DateTime? DesbloqueadaUtc { get; set; }

    public string? DesbloqueadaPor { get; set; }

    public byte[] RowVersion { get; set; } = [];
}

/// <summary>
/// Token de un solo uso para desbloquear una requisa aprobada. Igual que en plantillas, el texto
/// claro nunca se guarda: solo su SHA-256.
/// </summary>
public class RequisaDesbloqueoToken
{
    public Guid Id { get; set; }

    public string RequisaNumero { get; set; } = null!;

    /// <summary>SHA-256 en hexadecimal del token; índice único para que el lookup sea un seek.</summary>
    public string TokenHash { get; set; } = null!;

    public DateTime CreadoUtc { get; set; }

    public DateTime ExpiraUtc { get; set; }

    public string? CreadoPor { get; set; }

    public DateTime? ConsumidoUtc { get; set; }

    public string? ConsumidoPor { get; set; }

    /// <summary>Seis dígitos tienen un millón de combinaciones: hace falta tope de intentos.</summary>
    public int Intentos { get; set; }

    /// <summary>Emitir otro token o volver a enllavar invalida los que no se usaron.</summary>
    public DateTime? RevocadoUtc { get; set; }

    public string? RevocadoPor { get; set; }

    public byte[] RowVersion { get; set; } = [];
}
