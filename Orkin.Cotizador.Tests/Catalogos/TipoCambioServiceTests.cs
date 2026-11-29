using Microsoft.EntityFrameworkCore;
using Orkin.Cotizador.Core.Application.Catalogos;
using Orkin.Cotizador.Core.Domain.Catalogos;
using Orkin.Cotizador.Core.Domain.Entidades;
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

        var servicio = new TipoCambioService(contexto);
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

        var servicio = new TipoCambioService(contexto);
        var tc = await servicio.ObtenerVigenteAsync(new DateOnly(2026, 11, 1));

        Assert.NotNull(tc);
        Assert.Equal(new DateOnly(2026, 11, 20), tc.Fecha);
        Assert.Equal(36.70m, tc.Valor);
    }

    [Fact]
    public async Task ObtenerVigenteAsync_SinValores_DevuelveNull()
    {
        var contexto = CrearContexto($"tc-{Guid.NewGuid()}");
        var servicio = new TipoCambioService(contexto);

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

        var servicio = new TipoCambioService(contexto);
        var tc = await servicio.ObtenerVigenteAsync(new DateOnly(2026, 11, 1));

        Assert.NotNull(tc);
        Assert.Equal(new DateOnly(2026, 11, 10), tc.Fecha);
    }
}
