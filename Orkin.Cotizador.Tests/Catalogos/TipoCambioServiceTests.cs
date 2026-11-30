using Microsoft.EntityFrameworkCore;
using Orkin.Cotizador.Core.Application.Catalogos;
using Orkin.Cotizador.Core.Domain.Catalogos;
using Orkin.Cotizador.Core.Domain.Entidades;
using Orkin.Cotizador.Core.Domain.MotorCalculo;
using Orkin.Cotizador.Core.Infrastructure.Persistence;

namespace Orkin.Cotizador.Tests.Catalogos;

/// <summary>
/// Una fecha sin tipo de cambio no debe bloquear la cotización: se usa el último registrado y
/// se devuelve su fecha para que la interfaz avise de que el valor no es el de ese día.
/// </summary>
public sealed class TipoCambioServiceTests
{
    private static CotizadorDbContext CrearContexto(string nombre)
        => new(new DbContextOptionsBuilder<CotizadorDbContext>().UseInMemoryDatabase(nombre).Options);

    /// <summary>
    /// Las pruebas de vigencia no tocan la vista ni el SP: el lector solo existe para satisfacer
    /// la dependencia del servicio.
    /// </summary>
    private sealed class LectorSinFilas : ILectorSql
    {
        public Task<List<Dictionary<string, object?>>> ConsultarAsync(
            string sql,
            CancellationToken cancellationToken = default,
            params (string Nombre, object? Valor)[] parametros)
            => Task.FromResult(new List<Dictionary<string, object?>>());
    }

    private sealed class LectorConFilas(
        List<Dictionary<string, object?>> filas,
        List<(string Sql, (string Nombre, object? Valor)[] Parametros)>? llamadas = null) : ILectorSql
    {
        public Task<List<Dictionary<string, object?>>> ConsultarAsync(
            string sql,
            CancellationToken cancellationToken = default,
            params (string Nombre, object? Valor)[] parametros)
        {
            llamadas?.Add((sql, parametros));
            return Task.FromResult(filas);
        }
    }

    private static TipoCambio Valor(DateOnly fecha, decimal valor, bool activo = true)
        => new()
        {
            Fecha = fecha,
            Valor = valor,
            // El servicio hace Include(Fuente): sin la fila del catálogo el proveedor en memoria
            // descarta el registro, así que la prueba también siembra su fuente.
            Fuente = new FuenteTipoCambioCatalogo { Codigo = "MANUAL", Nombre = "Manual" },
            OrigenDatoId = 1,
            IsActive = activo
        };

    [Fact]
    public async Task ObtenerVigenteAsync_ConValorALaFecha_DevuelveEseValor()
    {
        var contexto = CrearContexto($"tc-{Guid.NewGuid()}");
        contexto.TipoCambio.AddRange(
            Valor(new DateOnly(2026, 11, 10), 36.50m),
            Valor(new DateOnly(2026, 11, 20), 36.70m));
        await contexto.SaveChangesAsync();

        var servicio = new TipoCambioService(contexto, new LectorSinFilas());
        var tc = await servicio.ObtenerVigenteAsync(new DateOnly(2026, 11, 15));

        Assert.NotNull(tc);
        Assert.Equal(new DateOnly(2026, 11, 10), tc.Fecha);
        Assert.Equal(36.50m, tc.Valor);
    }

    [Fact]
    public async Task ObtenerVigenteAsync_SinValorTanAntiguo_UsaElUltimoRegistrado()
    {
        var contexto = CrearContexto($"tc-{Guid.NewGuid()}");
        contexto.TipoCambio.AddRange(
            Valor(new DateOnly(2026, 11, 10), 36.50m),
            Valor(new DateOnly(2026, 11, 20), 36.70m));
        await contexto.SaveChangesAsync();

        var servicio = new TipoCambioService(contexto, new LectorSinFilas());
        var tc = await servicio.ObtenerVigenteAsync(new DateOnly(2026, 11, 1));

        Assert.NotNull(tc);
        Assert.Equal(new DateOnly(2026, 11, 20), tc.Fecha);
        Assert.Equal(36.70m, tc.Valor);
    }

    [Fact]
    public async Task ObtenerVigenteAsync_SinValores_DevuelveNull()
    {
        var contexto = CrearContexto($"tc-{Guid.NewGuid()}");
        var servicio = new TipoCambioService(contexto, new LectorSinFilas());

        Assert.Null(await servicio.ObtenerVigenteAsync(new DateOnly(2026, 11, 28)));
    }

    [Fact]
    public async Task ObtenerVigenteAsync_IgnoraValoresInactivos()
    {
        var contexto = CrearContexto($"tc-{Guid.NewGuid()}");
        contexto.TipoCambio.AddRange(
            Valor(new DateOnly(2026, 11, 10), 36.50m),
            Valor(new DateOnly(2026, 11, 20), 36.70m, activo: false));
        await contexto.SaveChangesAsync();

        var servicio = new TipoCambioService(contexto, new LectorSinFilas());
        var tc = await servicio.ObtenerVigenteAsync(new DateOnly(2026, 11, 1));

        Assert.NotNull(tc);
        Assert.Equal(new DateOnly(2026, 11, 10), tc.Fecha);
    }

    [Fact]
    public async Task ObtenerAsync_SinTipoCambio_LanzaErrorAccionable()
    {
        var servicio = new TipoCambioService(CrearContexto($"tc-{Guid.NewGuid()}"), new LectorSinFilas());

        var ex = await Assert.ThrowsAsync<CalculoInvalidoException>(
            () => servicio.ObtenerAsync(new DateOnly(2026, 11, 29)));

        Assert.Equal("TIPO_CAMBIO_NO_ENCONTRADO", ex.Codigo);
        Assert.Contains("Softland", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ListarSoftlandAsync_MapeaLaVistaSinEscribir()
    {
        var filas = new List<Dictionary<string, object?>>
        {
            new(StringComparer.OrdinalIgnoreCase)
            {
                ["CodigoTipoCambio"] = "OFIC",
                ["DescripcionTipoCambio"] = "Tasa Oficial de Cambio",
                ["Fecha"] = new DateTime(2026, 9, 1),
                ["Valor"] = 36.624300m,
                ["CodigoExterno"] = "2026-09-01",
                ["UsuarioSoftland"] = "AVALLE",
                ["RowPointerSoftland"] = "D126123E-2090-4D6A-8415-74D1370E5219"
            }
        };
        var servicio = new TipoCambioService(
            CrearContexto($"tc-{Guid.NewGuid()}"), new LectorConFilas(filas));

        var datos = await servicio.ListarSoftlandAsync();

        var dato = Assert.Single(datos);
        Assert.Equal("OFIC", dato.CodigoTipoCambio);
        Assert.Equal(new DateOnly(2026, 9, 1), dato.Fecha);
        Assert.Equal(36.624300m, dato.Valor);
        Assert.Equal("2026-09-01", dato.CodigoExterno);
    }

    [Fact]
    public async Task SincronizarAsync_PasaParametrosYDevuelveConteos()
    {
        var filas = new List<Dictionary<string, object?>>
        {
            new(StringComparer.OrdinalIgnoreCase)
            {
                ["Insertados"] = 1309,
                ["Actualizados"] = 0,
                ["Omitidos"] = 0,
                ["UltimaFecha"] = new DateTime(2026, 9, 1),
                ["UltimoValor"] = 36.624300m
            }
        };
        var llamadas = new List<(string Sql, (string Nombre, object? Valor)[] Parametros)>();
        var servicio = new TipoCambioService(
            CrearContexto($"tc-{Guid.NewGuid()}"), new LectorConFilas(filas, llamadas));

        var resultado = await servicio.SincronizarAsync(soloUltimo: false);

        Assert.Equal(1309, resultado.Insertados);
        Assert.Equal(new DateOnly(2026, 9, 1), resultado.UltimaFecha);
        Assert.Equal(36.624300m, resultado.UltimoValor);
        var llamada = Assert.Single(llamadas);
        Assert.Contains("SINCO_SINCRONIZAR_TIPO_CAMBIO", llamada.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(("@SoloUltimo", (object?)false), llamada.Parametros);
        Assert.Contains(("@ErpConexionId", (object?)null), llamada.Parametros);
    }
}
