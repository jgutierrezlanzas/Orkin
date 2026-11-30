using Microsoft.EntityFrameworkCore;
using Orkin.Cotizador.Core.Application.Plantillas;
using Orkin.Cotizador.Core.Domain.Catalogos;
using Orkin.Cotizador.Core.Domain.Comun;
using Orkin.Cotizador.Core.Domain.Entidades;
using Orkin.Cotizador.Core.Infrastructure.Persistence;

namespace Orkin.Cotizador.Tests.Plantillas;

/// <summary>
/// D-22: la gestión de plantillas trabaja sobre las tablas legacy. Estas pruebas verifican que
/// el servicio respete sus claves (<c>PLANTILLA</c>, <c>CONSECUTIVO</c>), sus códigos (<c>SI/NO</c>)
/// y la auditoría <c>FECHA_CREACION</c>/<c>USUARIO_CREACION</c>, sin crear tablas paralelas.
/// </summary>
public sealed class PlantillaServiceTests
{
    private sealed class UsuarioPrueba : IContextoUsuario
    {
        public Guid? UsuarioId => Guid.NewGuid();
        public string? NombreUsuario => "AZAPATA";
        public string? Ip => null;
        public string? Agente => null;
        public string? TraceId => null;
    }

    private sealed class Laboratorio : IAsyncDisposable
    {
        private readonly string _nombre = $"pl-{Guid.NewGuid()}";

        public Laboratorio()
        {
            Contexto = Crear();
            SembrarVistas();
        }

        public CotizadorDbContext Contexto { get; }

        public CotizadorDbContext Relectura() => Crear();

        private CotizadorDbContext Crear() =>
            new(new DbContextOptionsBuilder<CotizadorDbContext>().UseInMemoryDatabase(_nombre).Options);

        /// <summary>Las vistas vv* son de solo lectura; en la prueba se siembran códigos válidos.</summary>
        private void SembrarVistas()
        {
            Contexto.Set<VistaLocacionErp>().Add(new VistaLocacionErp
            {
                Codigo = "L0070", Nombre = "LOCACIÓN DE PRUEBA", Cliente = "000081", Activo = "SI"
            });
            Contexto.Set<VistaPlagaErp>().Add(new VistaPlagaErp
            {
                Codigo = "P01", Descripcion = "PLAGA DE PRUEBA", Activo = "SI"
            });
            Contexto.Set<VistaFrecuenciaErp>().Add(new VistaFrecuenciaErp
            {
                Codigo = "MENS", Descripcion = "MENSUAL DE PRUEBA", Activo = "SI"
            });
            Contexto.Set<VistaEquipoErp>().Add(new VistaEquipoErp
            {
                Codigo = "E01", Descripcion = "EQUIPO DE PRUEBA", Activo = "SI"
            });
            // El servicio resuelve el tinyint de la acción por Codigo antes de escribir la bitácora.
            Contexto.Set<AccionAuditoriaCatalogo>().AddRange(
                new AccionAuditoriaCatalogo { Codigo = "APROBADO", Nombre = "Aprobado", Orden = 6 },
                new AccionAuditoriaCatalogo
                {
                    Codigo = "DESBLOQUEO_AUTORIZADO", Nombre = "Desbloqueo autorizado", Orden = 13
                },
                new AccionAuditoriaCatalogo { Codigo = "DESBLOQUEADO", Nombre = "Desbloqueado", Orden = 14 });
            Contexto.SaveChanges();
        }

        public async ValueTask DisposeAsync() => await Contexto.DisposeAsync();
    }

    private static PlantillaService Servicio(Laboratorio laboratorio)
        => new(laboratorio.Contexto, new UsuarioPrueba());

    private static PlantillaGuardar DatosBase(string descripcion = "Fumigación básica") => new(
        "000081", "L0070", "Calle 1", null, "Contacto", "555", null, descripcion, "Notas", "SI",
        [
            new PlantillaOrdenTrabajoDetalle
            {
                CodigoArticulo = "PQ001", DescripArticulo = "Producto A", TipoPlaga = "P01",
                Cantidad = 2m, CostoUnitario = 10m, MaximoPermitido = 99m
            },
            new PlantillaOrdenTrabajoDetalle
            {
                CodigoArticulo = "MT002", DescripArticulo = "Producto B", Cantidad = 1m,
                CostoUnitario = 5m, MaximoPermitido = 50m
            }
        ],
        [new PlantillaOrdenTrabajoServicio { CodigoServicio = "S01", CodigoFrecuencia = "MENS" }],
        [new PlantillaOrdenTrabajoEquipos { CodigoEquipo = "E01", Utilizado = "SI" }]);

    [Fact]
    public async Task Crear_AsignaSiguientePlantillaYAduitoriaLegacy()
    {
        await using var laboratorio = new Laboratorio();
        var plantilla = await Servicio(laboratorio).CrearAsync(DatosBase());

        Assert.Equal(1, plantilla.Cabecera.Plantilla);
        Assert.Equal("000081", plantilla.Cabecera.Cliente);
        Assert.Equal("SI", plantilla.Cabecera.Activo);
        Assert.Equal(DateOnly.FromDateTime(DateTime.Today), plantilla.Cabecera.FechaCreacion);
        Assert.Equal("AZAPATA", plantilla.Cabecera.UsuarioCreacion);
        // FrmCrudPlantillas dejaba TECNICO y VEHICULO vacíos en el alta.
        Assert.Equal(string.Empty, plantilla.Cabecera.Tecnico);
        Assert.Equal(string.Empty, plantilla.Cabecera.Vehiculo);
    }

    [Fact]
    public async Task Crear_RenumerizaDesdeUnoYCalculaCostoTotal()
    {
        await using var laboratorio = new Laboratorio();
        var plantilla = await Servicio(laboratorio).CrearAsync(DatosBase());

        Assert.Equal([1, 2], plantilla.Detalles.Select(d => d.Consecutivo).ToArray());
        Assert.Equal(20m, plantilla.Detalles[0].CostoTotal);
        Assert.Equal(5m, plantilla.Detalles[1].CostoTotal);
        Assert.Equal("SI", Assert.Single(plantilla.Equipos).Utilizado);
    }

    [Fact]
    public async Task Crear_SinHijosObligatorios_LanzaError()
    {
        await using var laboratorio = new Laboratorio();
        var servicio = Servicio(laboratorio);
        var datos = DatosBase() with { Equipos = [] };

        await Assert.ThrowsAsync<InvalidOperationException>(() => servicio.CrearAsync(datos));
        Assert.Empty(await laboratorio.Contexto.PlantillaOrdenTrabajo.ToListAsync());
    }

    [Fact]
    public async Task Crear_CodigoFueraDelCatalogoErp_LanzaError()
    {
        await using var laboratorio = new Laboratorio();
        var servicio = Servicio(laboratorio);
        var datos = DatosBase() with { Locacion = "L9999" };

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => servicio.CrearAsync(datos));

        Assert.Contains("L9999", error.Message);
        Assert.Empty(await laboratorio.Contexto.PlantillaOrdenTrabajo.ToListAsync());
    }

    [Fact]
    public async Task Copiar_ConservaMaximoPermitidoYUsaNuevoNumero()
    {
        await using var laboratorio = new Laboratorio();
        var servicio = Servicio(laboratorio);
        var original = await servicio.CrearAsync(DatosBase());

        var copia = await servicio.CopiarAsync(original.Cabecera.Plantilla);

        Assert.Equal(2, copia.Cabecera.Plantilla);
        Assert.Equal("SI", copia.Cabecera.Activo);
        Assert.Equal([1, 2], copia.Detalles.Select(d => d.Consecutivo).ToArray());
        // El copiador del WinForms perdía este valor; el de la API lo conserva.
        Assert.Equal([99m, 50m], copia.Detalles.Select(d => d.MaximoPermitido).ToArray());
        Assert.Equal(original.Detalles.Select(d => d.CodigoArticulo), copia.Detalles.Select(d => d.CodigoArticulo));
        Assert.Single(copia.Servicios);
        Assert.Single(copia.Equipos);
    }

    [Fact]
    public async Task DarDeBaja_PoneActivoNoConservaLineas()
    {
        await using var laboratorio = new Laboratorio();
        var servicio = Servicio(laboratorio);
        var plantilla = await servicio.CrearAsync(DatosBase());

        await servicio.DarDeBajaAsync(plantilla.Cabecera.Plantilla);

        var guardada = await servicio.ObtenerAsync(plantilla.Cabecera.Plantilla);
        Assert.Equal("NO", guardada!.Cabecera.Activo);
        Assert.Equal(2, guardada.Detalles.Count);
        Assert.Equal(1, await laboratorio.Contexto.PlantillaOrdenTrabajo.CountAsync());
    }

    [Fact]
    public async Task Actualizar_ReconciliaLineasPorConsecutivo()
    {
        await using var laboratorio = new Laboratorio();
        var servicio = Servicio(laboratorio);
        var plantilla = await servicio.CrearAsync(DatosBase());

        await using var contextoNuevo = laboratorio.Relectura();
        await new PlantillaService(contextoNuevo, new UsuarioPrueba()).ActualizarAsync(
            plantilla.Cabecera.Plantilla,
            DatosBase("Fumigación editada") with
            {
                Detalles =
                [
                    new PlantillaOrdenTrabajoDetalle
                    {
                        CodigoArticulo = "PQ001", DescripArticulo = "Producto A editado",
                        Cantidad = 3m, CostoUnitario = 10m, MaximoPermitido = 77m
                    }
                ],
                Servicios = [],
                Equipos = []
            },
            activo: true);

        var actualizada = await servicio.ObtenerAsync(plantilla.Cabecera.Plantilla);
        Assert.Equal("Fumigación editada", actualizada!.Cabecera.DescripTrabajo);
        Assert.Single(actualizada.Detalles);
        Assert.Equal(77m, actualizada.Detalles[0].MaximoPermitido);
        Assert.Equal(30m, actualizada.Detalles[0].CostoTotal);
        Assert.Empty(actualizada.Servicios);
        Assert.Empty(actualizada.Equipos);
    }

    [Fact]
    public async Task Listar_FiltraPorActivoClienteYTexto()
    {
        await using var laboratorio = new Laboratorio();
        var servicio = Servicio(laboratorio);
        await servicio.CrearAsync(DatosBase("APLICACION NOCTURNA"));
        await servicio.CrearAsync(DatosBase("AREAS COMUNES") with { Cliente = "000092" });

        var todas = await servicio.ListarAsync(soloActivas: false);
        Assert.Equal(2, todas.Count);

        var activas = await servicio.ListarAsync(soloActivas: true);
        Assert.Equal(2, activas.Count);

        await servicio.DarDeBajaAsync(todas[0].Cabecera.Plantilla);
        Assert.Single(await servicio.ListarAsync(soloActivas: true));

        Assert.Single(await servicio.ListarAsync(cliente: "000092"));
        Assert.Single(await servicio.ListarAsync(texto: "NOCTURNA", soloActivas: false));
        Assert.Single(await servicio.ListarAsync(texto: "2"));
    }

    [Fact]
    public async Task Listar_FiltraPorEstadoDeAprobacionYActivo()
    {
        await using var laboratorio = new Laboratorio();
        var servicio = Servicio(laboratorio);
        var pendiente = await servicio.CrearAsync(DatosBase("PENDIENTE"));
        var bloqueada = await servicio.CrearAsync(DatosBase("BLOQUEADA"));
        var desbloqueada = await servicio.CrearAsync(DatosBase("DESBLOQUEADA"));

        await servicio.AprobarAsync(bloqueada.Cabecera.Plantilla);
        await servicio.AprobarAsync(desbloqueada.Cabecera.Plantilla);
        var token = await servicio.AutorizarDesbloqueoAsync(desbloqueada.Cabecera.Plantilla);
        await servicio.DesbloquearAsync(desbloqueada.Cabecera.Plantilla, token.Token);

        Assert.Equal(
            [pendiente.Cabecera.Plantilla],
            (await servicio.ListarAsync(soloActivas: false, estado: "PENDIENTE"))
                .Select(p => p.Cabecera.Plantilla));
        Assert.Equal(
            [bloqueada.Cabecera.Plantilla],
            (await servicio.ListarAsync(soloActivas: false, estado: " bloqueada "))
                .Select(p => p.Cabecera.Plantilla));
        Assert.Equal(
            [desbloqueada.Cabecera.Plantilla],
            (await servicio.ListarAsync(soloActivas: false, estado: "DESBLOQUEADA"))
                .Select(p => p.Cabecera.Plantilla));

        Assert.Equal(3, (await servicio.ListarAsync(soloActivas: false)).Count);
        Assert.Equal(3, (await servicio.ListarAsync(soloActivas: false, estado: "OTRO")).Count);

        await servicio.DarDeBajaAsync(pendiente.Cabecera.Plantilla);
        Assert.Empty(await servicio.ListarAsync(estado: "PENDIENTE"));
        Assert.Single(await servicio.ListarAsync(soloActivas: false, estado: "PENDIENTE"));
    }

    [Fact]
    public async Task ListarPaginado_FiltraEnServidorYDevuelveTotal()
    {
        await using var laboratorio = new Laboratorio();
        var servicio = Servicio(laboratorio);
        var nocturna = await servicio.CrearAsync(DatosBase("APLICACION NOCTURNA"));
        var areasComunes = await servicio.CrearAsync(
            DatosBase("AREAS COMUNES") with { Cliente = "000092" });
        await servicio.AprobarAsync(nocturna.Cabecera.Plantilla);
        await servicio.AprobarAsync(areasComunes.Cabecera.Plantilla);

        // Pendiente: no debe aparecer en el selector ni contarse en el total.
        var pendiente = await servicio.CrearAsync(DatosBase("SIN APROBAR"));

        var primera = await servicio.ListarPaginadoAsync(
            1, 1, soloActivas: false, soloAprobadas: true);
        Assert.Equal(2, primera.Total);
        Assert.Single(primera.Items);
        Assert.Equal(1, primera.Pagina);
        Assert.Equal(1, primera.TamanoPagina);

        var segunda = await servicio.ListarPaginadoAsync(
            2, 1, soloActivas: false, soloAprobadas: true);
        Assert.Equal(2, segunda.Total);
        Assert.Single(segunda.Items);
        Assert.NotEqual(
            primera.Items[0].Cabecera.Plantilla,
            segunda.Items[0].Cabecera.Plantilla);
        Assert.DoesNotContain(
            pendiente.Cabecera.Plantilla,
            primera.Items.Concat(segunda.Items).Select(i => i.Cabecera.Plantilla));

        var filtrada = await servicio.ListarPaginadoAsync(
            1, 10, texto: "NOCTURNA", cliente: "000081",
            soloActivas: false, soloAprobadas: true);
        Assert.Equal(1, filtrada.Total);
        Assert.Single(filtrada.Items);

        var sinCoincidencias = await servicio.ListarPaginadoAsync(
            1, 10, texto: "NO-EXISTE", soloActivas: false, soloAprobadas: true);
        Assert.Equal(0, sinCoincidencias.Total);
        Assert.Empty(sinCoincidencias.Items);
    }

    [Fact]
    public async Task Aprobar_BloqueaEdicionYCopiaYRegistraLaIntencion()
    {
        await using var laboratorio = new Laboratorio();
        var servicio = Servicio(laboratorio);
        var plantilla = await servicio.CrearAsync(DatosBase());
        var id = plantilla.Cabecera.Plantilla;

        var estado = await servicio.AprobarAsync(id);

        Assert.True(estado.Aprobada);
        Assert.True(estado.Bloqueada);
        Assert.Equal("BLOQUEADA", estado.Estado);
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => servicio.ActualizarAsync(id, DatosBase("Editada"), true));
        await Assert.ThrowsAsync<InvalidOperationException>(() => servicio.CopiarAsync(id));

        var aprobadoId = await laboratorio.Contexto.AccionAuditoriaCatalogo
            .Where(a => a.Codigo == "APROBADO").Select(a => a.Id).SingleAsync();
        Assert.Contains(
            await laboratorio.Contexto.RegistroAuditoria.ToListAsync(),
            a => a.AccionId == aprobadoId &&
                 a.EntidadId == GuidParaPlantilla(id) &&
                 a.Motivo!.Contains("bloqueada"));
    }

    [Fact]
    public async Task AutorizarDesbloqueo_SinAprobacion_LanzaError()
    {
        await using var laboratorio = new Laboratorio();
        var servicio = Servicio(laboratorio);
        var plantilla = await servicio.CrearAsync(DatosBase());

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => servicio.AutorizarDesbloqueoAsync(plantilla.Cabecera.Plantilla));
    }

    [Fact]
    public async Task Desbloquear_ConTokenDeSeisDigitos_PermiteEditarYReaprobarVuelveABloquear()
    {
        await using var laboratorio = new Laboratorio();
        var servicio = Servicio(laboratorio);
        var plantilla = await servicio.CrearAsync(DatosBase());
        var id = plantilla.Cabecera.Plantilla;
        await servicio.AprobarAsync(id);

        var autorizado = await servicio.AutorizarDesbloqueoAsync(id);

        Assert.Equal(6, autorizado.Token.Length);
        Assert.All(autorizado.Token, digito => Assert.True(char.IsAsciiDigit(digito)));
        Assert.True(autorizado.ExpiraUtc > DateTime.UtcNow);
        Assert.True(autorizado.ExpiraUtc <= DateTime.UtcNow.AddMinutes(10));

        var desbloqueada = await servicio.DesbloquearAsync(id, autorizado.Token);
        Assert.True(desbloqueada.Desbloqueada);
        Assert.False(desbloqueada.Bloqueada);
        Assert.Equal("DESBLOQUEADA", desbloqueada.Estado);

        // El token se consumió: no sirve una segunda vez.
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => servicio.DesbloquearAsync(id, autorizado.Token));

        var editada = await servicio.ActualizarAsync(id, DatosBase("Editada"), true);
        Assert.Equal("Editada", editada.Cabecera.DescripTrabajo);

        var reaprobada = await servicio.AprobarAsync(id);
        Assert.True(reaprobada.Bloqueada);
        Assert.False(reaprobada.Desbloqueada);
        await Assert.ThrowsAsync<InvalidOperationException>(() => servicio.CopiarAsync(id));
    }

    [Fact]
    public async Task Desbloquear_TokenEquivocadoCuentaIntentosYSeRevocaAlQuinto()
    {
        await using var laboratorio = new Laboratorio();
        var servicio = Servicio(laboratorio);
        var plantilla = await servicio.CrearAsync(DatosBase());
        var id = plantilla.Cabecera.Plantilla;
        await servicio.AprobarAsync(id);
        var autorizado = await servicio.AutorizarDesbloqueoAsync(id);
        var incorrecto = autorizado.Token == "000000" ? "000001" : "000000";

        for (var intento = 0; intento < 4; intento++)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => servicio.DesbloquearAsync(id, incorrecto));
        }

        // El cuarto error todavía deja el token vivo, pero el quinto lo revoca.
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => servicio.DesbloquearAsync(id, incorrecto));

        var fila = await laboratorio.Contexto.PlantillaDesbloqueoToken.SingleAsync();
        Assert.Equal(5, fila.Intentos);
        Assert.NotNull(fila.RevocadoUtc);
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => servicio.DesbloquearAsync(id, autorizado.Token));
    }

    [Fact]
    public async Task Desbloquear_TokenVencido_LanzaError()
    {
        await using var laboratorio = new Laboratorio();
        var servicio = Servicio(laboratorio);
        var plantilla = await servicio.CrearAsync(DatosBase());
        var id = plantilla.Cabecera.Plantilla;
        await servicio.AprobarAsync(id);
        var autorizado = await servicio.AutorizarDesbloqueoAsync(id);

        var fila = await laboratorio.Contexto.PlantillaDesbloqueoToken.SingleAsync();
        fila.ExpiraUtc = DateTime.UtcNow.AddMinutes(-1);
        await laboratorio.Contexto.SaveChangesAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => servicio.DesbloquearAsync(id, autorizado.Token));
    }

    private static Guid GuidParaPlantilla(long plantilla)
    {
        var bytes = new byte[16];
        BitConverter.GetBytes(plantilla).CopyTo(bytes, 0);
        bytes[8] = (byte)'P';
        bytes[9] = (byte)'L';
        bytes[10] = (byte)'A';
        bytes[11] = (byte)'N';
        return new Guid(bytes);
    }
}
