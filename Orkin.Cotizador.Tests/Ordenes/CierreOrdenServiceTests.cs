// Bloque D: los SPs de Exactus y el UPDATE de SERVICIO_REALIZADO no se ejecutan sobre una base
// real. Se sustituyen por dobles para comprobar el orden de las llamadas, la marcación y la bitácora.
#pragma warning disable xUnit1051

using System.Security.Cryptography;
using System.Text;

using Microsoft.EntityFrameworkCore;
using Orkin.Cotizador.Core.Application.Inventario;
using Orkin.Cotizador.Core.Application.Ordenes;
using Orkin.Cotizador.Core.Domain.Catalogos;
using Orkin.Cotizador.Core.Domain.Comun;
using Orkin.Cotizador.Core.Domain.Entidades;
using Orkin.Cotizador.Core.Infrastructure.Persistence;

namespace Orkin.Cotizador.Tests.Ordenes;

public sealed class CierreOrdenServiceTests
{
    private const string OrdenNumero = "0000123";
    private const long IdVisita = 456;
    private const long Plantilla = 7;

    private const string MensajeYaAnulada =
        "!!! ATENCION !!! ESTA ORDEN DE TRABAJO YA ESTA ANULADA";
    private const string MensajeNoAprobada =
        "La orden debe estar aprobada (AP) antes de cerrarla; primero genere la requisa.";
    private const string MensajeSinRequisa =
        "La orden no tiene una requisa generada; no se puede cerrar.";
    private const string MensajeSinDocumento =
        "La requisa está aprobada pero no tiene documento de inventario; el legacy no permite generarlo.";
    private const string ErrorTransferencia =
        "1. EL DOCUMENTO DE INVENTARIO YA FUE TRANSFERIDO A EXACTUS";

    private sealed class UsuarioPrueba : IContextoUsuario
    {
        public Guid? UsuarioId => Guid.NewGuid();
        public string? NombreUsuario => "AZAPATA";
        public string? Ip => null;
        public string? Agente => null;
        public string? TraceId => null;
    }

    /// <summary>Imita a los SPs: el de generación inserta el documento y el de traslado lo marca.</summary>
    private sealed class ExactusFalso(CotizadorDbContext contexto) : IExactusService
    {
        public int Generaciones { get; private set; }
        public int Transferencias { get; private set; }
        public string? ErrorTransferencia { get; set; }
        public bool InsertaDocumento { get; set; } = true;

        public Task<ExactusResultado> GenerarDesdeRequisaAsync(
            string requisaNumero,
            CancellationToken cancellationToken = default)
        {
            Generaciones++;
            if (InsertaDocumento)
            {
                contexto.DocumentoInventario.Add(Documento(requisaNumero, "NO"));
                contexto.SaveChanges();
            }

            return Task.FromResult(new ExactusResultado(
                true, "Documento de inventario generado satisfactoriamente.", null));
        }

        public Task<ExactusResultado> TransferirAsync(
            string documentoInventario,
            CancellationToken cancellationToken = default)
        {
            Transferencias++;
            if (ErrorTransferencia is not null)
            {
                return Task.FromResult(new ExactusResultado(false, ErrorTransferencia, null));
            }

            var documento = contexto.DocumentoInventario
                .Single(d => d.DocumentoInv == documentoInventario);
            documento.Transferido = "SI";
            contexto.SaveChanges();

            return Task.FromResult(new ExactusResultado(
                true, "Documento de inventario trasladado a Exactus satisfactoriamente.", null));
        }
    }

    /// <summary>Imita el UPDATE crudo: marca las filas de la orden en el contexto de pruebas.</summary>
    private sealed class MarcadorFalso(CotizadorDbContext contexto) : IMarcadorServicioRealizado
    {
        public int Llamadas { get; private set; }
        public int Resultado { get; set; } = 1;

        public async Task<int> MarcarAsync(
            string ordenNumero,
            long idVisita,
            CancellationToken cancellationToken = default)
        {
            Llamadas++;
            if (Resultado == 0)
            {
                return 0;
            }

            var filas = await contexto.OrdenTrabajo
                .Where(o => o.OrdenNumero == ordenNumero &&
                            o.IdVisita == idVisita &&
                            (o.Estado == null || o.Estado != "AN"))
                .ToListAsync(cancellationToken);
            foreach (var fila in filas)
            {
                fila.ServicioRealizado = "SI";
            }

            await contexto.SaveChangesAsync(cancellationToken);
            return filas.Count;
        }
    }

    private sealed class Laboratorio : IAsyncDisposable
    {
        private readonly string _nombre = $"cierre-{Guid.NewGuid()}";

        public Laboratorio()
        {
            Contexto = new CotizadorDbContext(
                new DbContextOptionsBuilder<CotizadorDbContext>()
                    .UseInMemoryDatabase(_nombre)
                    .Options);
            Exactus = new ExactusFalso(Contexto);
            Marcador = new MarcadorFalso(Contexto);
        }

        public CotizadorDbContext Contexto { get; }
        public ExactusFalso Exactus { get; }
        public MarcadorFalso Marcador { get; }

        public CierreOrdenService Servicio => new(
            Contexto,
            new InventarioService(Contexto, Exactus),
            Marcador,
            new UsuarioPrueba());

        public ValueTask DisposeAsync() => Contexto.DisposeAsync();
    }

    private static OrdenTrabajo Orden(string estado, string servicioRealizado = "NO") => new()
    {
        OrdenNumero = OrdenNumero,
        IdVisita = IdVisita,
        Plantilla = Plantilla,
        Cliente = "000081",
        Estado = estado,
        ServicioRealizado = servicioRealizado,
        FechaOrden = new DateOnly(2026, 11, 19)
    };

    private static Requisa Requisa(string estado) => new()
    {
        RequisaNumero = OrdenNumero,
        OrdenNumero = OrdenNumero,
        Estado = estado,
        FechaRequisa = new DateOnly(2026, 11, 19),
        FechaOrden = new DateOnly(2026, 11, 19),
        RequisaPendiente = "NO",
        UsuarioCreacion = "SINCOERP"
    };

    private static DocumentoInventario Documento(string requisa, string transferido) => new()
    {
        PaqueteInventario = "INV",
        DocumentoInv = "DI-0001",
        RequisaNumero = requisa,
        Referencia = requisa,
        Seleccionado = "NO",
        Usuario = "SINCOERP",
        Transferido = transferido,
        FechaHorCreacion = new DateTime(2026, 11, 19),
        FechaDocumento = new DateTime(2026, 11, 19)
    };

    private static void Sembrar(Laboratorio laboratorio, OrdenTrabajo? orden, Requisa? requisa,
        DocumentoInventario? documento)
    {
        laboratorio.Contexto.AccionAuditoriaCatalogo.Add(new AccionAuditoriaCatalogo
        {
            Codigo = "ORDEN_CERRADA", Nombre = "Orden cerrada", Orden = 15
        });
        if (orden is not null)
        {
            laboratorio.Contexto.OrdenTrabajo.Add(orden);
        }

        if (requisa is not null)
        {
            laboratorio.Contexto.Requisa.Add(requisa);
        }

        if (documento is not null)
        {
            laboratorio.Contexto.DocumentoInventario.Add(documento);
        }

        laboratorio.Contexto.SaveChanges();
    }

    private static Guid GuidParaOrden() => new(
        SHA256.HashData(Encoding.UTF8.GetBytes($"ORDEN:{OrdenNumero}:{IdVisita}")).AsSpan(0, 16));

    [Fact]
    public async Task Cerrar_GeneraDocumentoTransfiereMarcaYAudita()
    {
        await using var laboratorio = new Laboratorio();
        Sembrar(laboratorio, Orden("AP"), Requisa("GE"), null);

        var resultado = await laboratorio.Servicio.CerrarAsync(
            new OrdenClave(OrdenNumero, IdVisita, Plantilla));

        Assert.Equal(1, laboratorio.Exactus.Generaciones);
        Assert.Equal(1, laboratorio.Exactus.Transferencias);
        Assert.Equal(1, laboratorio.Marcador.Llamadas);
        Assert.True(resultado.GeneroDocumento);
        Assert.True(resultado.Transfirio);
        Assert.False(resultado.YaCerrada);
        Assert.Equal("SI", resultado.ServicioRealizado);
        Assert.Equal("DI-0001", resultado.DocumentoInventario);

        var orden = await laboratorio.Contexto.OrdenTrabajo.SingleAsync();
        Assert.Equal("SI", orden.ServicioRealizado);
        Assert.Equal("SI", (await laboratorio.Contexto.DocumentoInventario.SingleAsync()).Transferido);

        var registros = await laboratorio.Contexto.RegistroAuditoria.ToListAsync();
        var registro = Assert.Single(registros);
        Assert.Equal(nameof(OrdenTrabajo), registro.Entidad);
        Assert.Equal(GuidParaOrden(), registro.EntidadId);
        Assert.Equal("AZAPATA", registro.NombreUsuario);
        Assert.Contains("Cierre de la orden", registro.Motivo!);
        Assert.Contains("sin asiento contable propio", registro.Motivo!);

        var accion = await laboratorio.Contexto.AccionAuditoriaCatalogo.SingleAsync();
        Assert.Equal(accion.Id, registro.AccionId);
    }

    [Fact]
    public async Task Cerrar_DocumentoYaTransferido_NoRepiteSpsPeroMarcaYAudita()
    {
        await using var laboratorio = new Laboratorio();
        Sembrar(laboratorio, Orden("AP"), Requisa("AP"), Documento(OrdenNumero, "SI"));

        var resultado = await laboratorio.Servicio.CerrarAsync(
            new OrdenClave(OrdenNumero, IdVisita, Plantilla));

        Assert.Equal(0, laboratorio.Exactus.Generaciones);
        Assert.Equal(0, laboratorio.Exactus.Transferencias);
        Assert.Equal(1, laboratorio.Marcador.Llamadas);
        Assert.False(resultado.GeneroDocumento);
        Assert.False(resultado.Transfirio);
        Assert.Single(await laboratorio.Contexto.RegistroAuditoria.ToListAsync());
    }

    [Fact]
    public async Task Cerrar_OrdenYaMarcada_NoHaceNada()
    {
        await using var laboratorio = new Laboratorio();
        Sembrar(laboratorio, Orden("AP", "SI"), Requisa("AP"), Documento(OrdenNumero, "SI"));

        var resultado = await laboratorio.Servicio.CerrarAsync(
            new OrdenClave(OrdenNumero, IdVisita, Plantilla));

        Assert.True(resultado.YaCerrada);
        Assert.Equal(0, laboratorio.Exactus.Generaciones);
        Assert.Equal(0, laboratorio.Exactus.Transferencias);
        Assert.Equal(0, laboratorio.Marcador.Llamadas);
        Assert.Empty(await laboratorio.Contexto.RegistroAuditoria.ToListAsync());
    }

    [Fact]
    public async Task Cerrar_OrdenGeneradaOAnulada_FallaSinLlamarSps()
    {
        await using var laboratorio = new Laboratorio();
        Sembrar(laboratorio, Orden("GE"), Requisa("GE"), null);

        var generada = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            laboratorio.Servicio.CerrarAsync(new OrdenClave(OrdenNumero, IdVisita, Plantilla)));
        Assert.Equal(MensajeNoAprobada, generada.Message);

        await using var otro = new Laboratorio();
        Sembrar(otro, Orden("AN"), Requisa("AN"), null);
        var anulada = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            otro.Servicio.CerrarAsync(new OrdenClave(OrdenNumero, IdVisita, Plantilla)));
        Assert.Equal(MensajeYaAnulada, anulada.Message);

        Assert.Equal(0, laboratorio.Exactus.Generaciones);
        Assert.Equal(0, otro.Exactus.Generaciones);
        Assert.Equal(0, laboratorio.Marcador.Llamadas);
        Assert.Equal(0, otro.Marcador.Llamadas);
    }

    [Fact]
    public async Task Cerrar_SinRequisa_Falla()
    {
        await using var laboratorio = new Laboratorio();
        Sembrar(laboratorio, Orden("AP"), null, null);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            laboratorio.Servicio.CerrarAsync(new OrdenClave(OrdenNumero, IdVisita, Plantilla)));

        Assert.Equal(MensajeSinRequisa, ex.Message);
        Assert.Equal(0, laboratorio.Exactus.Generaciones);
    }

    [Fact]
    public async Task Cerrar_RequisaAprobadaSinDocumento_FallaPorElLegacy()
    {
        await using var laboratorio = new Laboratorio();
        Sembrar(laboratorio, Orden("AP"), Requisa("AP"), null);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            laboratorio.Servicio.CerrarAsync(new OrdenClave(OrdenNumero, IdVisita, Plantilla)));

        Assert.Equal(MensajeSinDocumento, ex.Message);
        Assert.Equal(0, laboratorio.Exactus.Generaciones);
        Assert.Equal(0, laboratorio.Marcador.Llamadas);
    }

    [Fact]
    public async Task Cerrar_FalloDeTransferencia_NoMarcaNiAudita()
    {
        await using var laboratorio = new Laboratorio();
        Sembrar(laboratorio, Orden("AP"), Requisa("AP"), Documento(OrdenNumero, "NO"));
        laboratorio.Exactus.ErrorTransferencia = ErrorTransferencia;

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            laboratorio.Servicio.CerrarAsync(new OrdenClave(OrdenNumero, IdVisita, Plantilla)));

        Assert.Equal(ErrorTransferencia, ex.Message);
        Assert.Equal(0, laboratorio.Marcador.Llamadas);
        Assert.Empty(await laboratorio.Contexto.RegistroAuditoria.ToListAsync());
        Assert.Equal("NO", (await laboratorio.Contexto.OrdenTrabajo.SingleAsync()).ServicioRealizado);
    }
}
