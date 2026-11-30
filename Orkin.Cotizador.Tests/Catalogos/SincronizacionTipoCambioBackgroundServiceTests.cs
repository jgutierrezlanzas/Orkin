using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Orkin.Cotizador.Core.Application.Catalogos;
using Orkin.Cotizador.Core.Infrastructure.Persistence;

namespace Orkin.Cotizador.Tests.Catalogos;

/// <summary>
/// El job reemplaza al botón de sincronización: tiene que cargar el histórico antes de que la
/// API abra el puerto y no puede tumbar el proceso si los scripts todavía no están aplicados.
/// </summary>
public sealed class SincronizacionTipoCambioBackgroundServiceTests
{
    private sealed class LectorQueRegistra(
        List<Dictionary<string, object?>> filas,
        List<(string Sql, (string Nombre, object? Valor)[] Parametros)> llamadas,
        Exception? fallo = null) : ILectorSql
    {
        public Task<List<Dictionary<string, object?>>> ConsultarAsync(
            string sql,
            CancellationToken cancellationToken = default,
            params (string Nombre, object? Valor)[] parametros)
        {
            llamadas.Add((sql, parametros));

            if (fallo is not null)
            {
                throw fallo;
            }

            return Task.FromResult(filas);
        }
    }

    private sealed class Ambito(IServiceProvider proveedor) : IServiceScope
    {
        public IServiceProvider ServiceProvider => proveedor;
        public void Dispose() { }
    }

    private sealed class FabricaAmbito(IServiceProvider proveedor) : IServiceScopeFactory
    {
        public IServiceScope CreateScope() => new Ambito(proveedor);
    }

    private static (SincronizacionTipoCambioBackgroundService Job,
                   List<(string Sql, (string Nombre, object? Valor)[] Parametros)> Llamadas)
        CrearJob(Exception? fallo = null)
    {
        var llamadas = new List<(string Sql, (string Nombre, object? Valor)[] Parametros)>();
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

        var contexto = new CotizadorDbContext(
            new DbContextOptionsBuilder<CotizadorDbContext>()
                .UseInMemoryDatabase($"sync-tc-{Guid.NewGuid()}")
                .Options);
        var servicio = new TipoCambioService(contexto, new LectorQueRegistra(filas, llamadas, fallo));

        var contenedor = new ServiceCollection();
        contenedor.AddSingleton(servicio);

        var job = new SincronizacionTipoCambioBackgroundService(
            new FabricaAmbito(contenedor.BuildServiceProvider()),
            new ConfigurationBuilder().Build(),
            TimeProvider.System,
            NullLogger<SincronizacionTipoCambioBackgroundService>.Instance);

        return (job, llamadas);
    }

    [Fact]
    public async Task StartAsync_CargaElHistoricoCompletoAntesDeResponder()
    {
        var (job, llamadas) = CrearJob();

        try
        {
            await job.StartAsync(CancellationToken.None);

            var llamada = Assert.Single(llamadas);
            Assert.Contains("SINCO_SINCRONIZAR_TIPO_CAMBIO", llamada.Sql, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(("@SoloUltimo", (object?)false), llamada.Parametros);
        }
        finally
        {
            await job.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task StartAsync_SinLosScripts_NoTumbaLaApi()
    {
        var (job, llamadas) = CrearJob(new SincronizacionTipoCambioException(
            "La vista dbo.vvTipoCambioSoftland no existe."));

        try
        {
            await job.StartAsync(CancellationToken.None);

            Assert.Single(llamadas);
        }
        finally
        {
            await job.StopAsync(CancellationToken.None);
        }
    }
}
