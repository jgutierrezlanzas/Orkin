using System.Globalization;

using Microsoft.EntityFrameworkCore;
using Orkin.Cotizador.Core.Domain.Entidades;
using Orkin.Cotizador.Core.Domain.MotorCalculo;
using Orkin.Cotizador.Core.Infrastructure.Persistence;

namespace Orkin.Cotizador.Core.Application.Catalogos;

/// <summary>
/// Tipos de cambio de la plataforma. El único origen es Softland: la vista
/// <c>dbo.vvTipoCambioSoftland</c> se lee para mostrar y el SP
/// <c>dbo.SINCO_SINCRONIZAR_TIPO_CAMBIO</c> materializa <c>dbo.TipoCambio</c>. No hay alta ni
/// edición manual (D-24 y decisión de fuente única).
/// <para>El motor usa el último valor con fecha ≤ a la cotización y, si no hay ninguno tan
/// antiguo, el último registrado (cuya fecha se devuelve para avisar en la UI).</para>
/// </summary>
public sealed class TipoCambioService
{
    private const string ConsultaSoftland =
        "SELECT CodigoTipoCambio, DescripcionTipoCambio, Fecha, Valor, CodigoExterno, " +
        "UsuarioSoftland, RowPointerSoftland FROM dbo.vvTipoCambioSoftland ORDER BY Fecha DESC";

    private const string EjecutarSincronizacion =
        "EXEC dbo.SINCO_SINCRONIZAR_TIPO_CAMBIO @SoloUltimo, @ErpConexionId";

    private const string ObjetosFaltantes =
        "La vista dbo.vvTipoCambioSoftland o el SP dbo.SINCO_SINCRONIZAR_TIPO_CAMBIO no existen " +
        "en la base de plataforma. Ejecute los scripts de scripts/sql/ en ese orden antes de " +
        "sincronizar.";

    private readonly CotizadorDbContext _contexto;
    private readonly ILectorSql _lector;

    public TipoCambioService(CotizadorDbContext contexto, ILectorSql lector)
    {
        _contexto = contexto;
        _lector = lector;
    }

    public async Task<IReadOnlyList<TipoCambio>> ListarAsync(
        bool incluirInactivos = false,
        CancellationToken cancellationToken = default)
    {
        IQueryable<TipoCambio> query = _contexto.TipoCambio
            .AsNoTracking()
            .Include(t => t.Fuente);

        if (!incluirInactivos)
        {
            query = query.Where(t => t.IsActive);
        }

        return await query
            .OrderByDescending(t => t.Fecha)
            .ToListAsync(cancellationToken);
    }

    public async Task<TipoCambio?> ObtenerPorIdAsync(Guid id, CancellationToken cancellationToken = default)
        => await _contexto.TipoCambio
            .AsNoTracking()
            .Include(t => t.Fuente)
            .FirstOrDefaultAsync(t => t.Id == id, cancellationToken);

    /// <summary>
    /// Histórico de Softland tal como está en la vista. Se muestra en pantalla antes y después de
    /// sincronizar; no escribe nada en el ERP.
    /// </summary>
    public async Task<IReadOnlyList<TipoCambioSoftland>> ListarSoftlandAsync(
        CancellationToken cancellationToken = default)
    {
        try
        {
            var filas = await _lector.ConsultarAsync(ConsultaSoftland, cancellationToken);

            return filas.Select(f => new TipoCambioSoftland(
                Texto(f, "CodigoTipoCambio") ?? string.Empty,
                Texto(f, "DescripcionTipoCambio"),
                Fecha(f, "Fecha"),
                Numero(f, "Valor"),
                Texto(f, "CodigoExterno"),
                Texto(f, "UsuarioSoftland"),
                Texto(f, "RowPointerSoftland"))).ToList();
        }
        catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number is 208 or 2812)
        {
            // 208 = invalid object name, 2812 = stored procedure not found. Los dos significan
            // "no corrieron los scripts", y eso tiene una instrucción concreta para el administrador.
            throw new SincronizacionTipoCambioException(ObjetosFaltantes);
        }
    }

    /// <summary>
    /// Ejecuta el SP en la base de plataforma. <paramref name="soloUltimo"/> = <c>true</c> es la
    /// operación de todos los días; <c>false</c> carga el histórico completo, necesario la primera
    /// vez para que el motor pueda cotizar fechas anteriores a la última tasa.
    /// </summary>
    public async Task<ResultadoSincronizacionTipoCambio> SincronizarAsync(
        bool soloUltimo = true,
        Guid? erpConexionId = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var filas = await _lector.ConsultarAsync(
                EjecutarSincronizacion,
                cancellationToken,
                ("@SoloUltimo", soloUltimo),
                ("@ErpConexionId", erpConexionId));

            var fila = filas.Count > 0
                ? filas[0]
                : new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);

            return new ResultadoSincronizacionTipoCambio(
                Entero(fila, "Insertados"),
                Entero(fila, "Actualizados"),
                Entero(fila, "Omitidos"),
                FechaNula(fila, "UltimaFecha"),
                NumeroNulo(fila, "UltimoValor"));
        }
        catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number is 208 or 2812)
        {
            throw new SincronizacionTipoCambioException(ObjetosFaltantes);
        }
    }

    /// <summary>
    /// Obtiene el último tipo de cambio con fecha ≤ a la dada (para la cotización). Si no hay
    /// ninguno tan antiguo, devuelve el último registrado: la cotización no se bloquea por una
    /// fecha sin valor, y la fecha del registro viaja en la respuesta para que la interfaz avise
    /// de que el valor no es el de ese día.
    /// </summary>
    public async Task<TipoCambio?> ObtenerVigenteAsync(
        DateOnly fecha,
        CancellationToken cancellationToken = default)
    {
        IQueryable<TipoCambio> consulta = _contexto.TipoCambio
            .AsNoTracking()
            .Include(t => t.Fuente)
            .Where(t => t.IsActive);

        var vigente = await consulta
            .Where(t => t.Fecha <= fecha)
            .OrderByDescending(t => t.Fecha)
            .FirstOrDefaultAsync(cancellationToken);

        if (vigente is not null)
        {
            return vigente;
        }

        return await consulta
            .OrderByDescending(t => t.Fecha)
            .FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>
    /// Obtiene el tipo de cambio vigente y devuelve sus datos esenciales como tupla.
    /// <para>Si no hay ninguno, es un error de negocio y no un fallo técnico: el middleware lo
    /// traduce a <c>CALCULO_INVALIDO</c> (422) con la acción que debe tomar quien cotiza.</para>
    /// </summary>
    public async Task<(Guid Id, decimal Valor, DateOnly Fecha)> ObtenerAsync(
        DateOnly fecha,
        CancellationToken cancellationToken = default)
    {
        var tc = await ObtenerVigenteAsync(fecha, cancellationToken)
            ?? throw new CalculoInvalidoException(
                $"No hay tipo de cambio registrado para calcular la cotización del {fecha:yyyy-MM-dd}. " +
                "La sincronización desde Softland es automática; verifique los scripts SQL y el log de la API.",
                "TIPO_CAMBIO_NO_ENCONTRADO");

        return (tc.Id, tc.Valor, tc.Fecha);
    }

    // Los valores vienen de un DbDataReader, así que el tipo CLR exacto depende del proveedor.
    // Convertir con CultureInfo.InvariantCulture evita que un servidor con configuración
    // regional distinta cambie el separador decimal de la tasa.
    private static string? Texto(Dictionary<string, object?> fila, string columna)
        => fila.TryGetValue(columna, out var valor) ? valor?.ToString() : null;

    private static DateOnly Fecha(Dictionary<string, object?> fila, string columna)
        => DateOnly.FromDateTime(Convert.ToDateTime(
            fila.TryGetValue(columna, out var valor) ? valor : null, CultureInfo.InvariantCulture));

    private static DateOnly? FechaNula(Dictionary<string, object?> fila, string columna)
    {
        if (!fila.TryGetValue(columna, out var valor) || valor is null)
        {
            return null;
        }

        return DateOnly.FromDateTime(Convert.ToDateTime(valor, CultureInfo.InvariantCulture));
    }

    private static decimal Numero(Dictionary<string, object?> fila, string columna)
        => Convert.ToDecimal(
            fila.TryGetValue(columna, out var valor) ? valor : null, CultureInfo.InvariantCulture);

    private static decimal? NumeroNulo(Dictionary<string, object?> fila, string columna)
    {
        if (!fila.TryGetValue(columna, out var valor) || valor is null)
        {
            return null;
        }

        return Convert.ToDecimal(valor, CultureInfo.InvariantCulture);
    }

    private static int Entero(Dictionary<string, object?> fila, string columna)
        => Convert.ToInt32(
            fila.TryGetValue(columna, out var valor) ? valor : 0, CultureInfo.InvariantCulture);
}