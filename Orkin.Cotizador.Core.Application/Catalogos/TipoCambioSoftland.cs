namespace Orkin.Cotizador.Core.Application.Catalogos;

/// <summary>
/// Fila de <c>dbo.vvTipoCambioSoftland</c>: el histórico de la tasa oficial (OFIC) tal como está
/// en Softland. Es solo lectura; la tabla de la plataforma se llena con el SP de sincronización.
/// </summary>
public sealed record TipoCambioSoftland(
    string CodigoTipoCambio,
    string? DescripcionTipoCambio,
    DateOnly Fecha,
    decimal Valor,
    string? CodigoExterno,
    string? UsuarioSoftland,
    string? RowPointerSoftland);

/// <summary>Resultado de <c>dbo.SINCO_SINCRONIZAR_TIPO_CAMBIO</c>.</summary>
public sealed record ResultadoSincronizacionTipoCambio(
    int Insertados,
    int Actualizados,
    int Omitidos,
    DateOnly? UltimaFecha,
    decimal? UltimoValor);

/// <summary>
/// La vista o el SP no existen en la base de plataforma. No es un error del servidor ni algo que
/// quien cotiza pueda arreglar: hay que ejecutar los scripts de <c>scripts/sql/</c>. Por eso se
/// traduce a un código propio y no a <c>ERROR_INTERNO</c>.
/// </summary>
public sealed class SincronizacionTipoCambioException : Exception
{
    public SincronizacionTipoCambioException(string mensaje)
        : base(mensaje) { }
}
