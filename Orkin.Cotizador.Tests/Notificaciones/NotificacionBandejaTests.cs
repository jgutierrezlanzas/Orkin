using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Orkin.Cotizador.Core.Application.Notificaciones;
using Orkin.Cotizador.Core.Domain.Catalogos;
using Orkin.Cotizador.Core.Domain.Comun;
using Orkin.Cotizador.Core.Domain.Entidades;
using Orkin.Cotizador.Core.Infrastructure.Persistence;

namespace Orkin.Cotizador.Tests.Notificaciones;

/// <summary>
/// La bandeja es la segunda vía de la aprobación remota. Una solicitud pendiente de envío debe
/// aparecer igual: si dependiera del SMTP, apagar el correo también apagaría al aprobador.
/// </summary>
public sealed class NotificacionBandejaTests
{
    [Fact]
    public async Task Una_solicitud_pendiente_aparece_en_la_bandeja_del_aprobador()
    {
        await using var contexto = new CotizadorDbContext(
            new DbContextOptionsBuilder<CotizadorDbContext>()
                .UseInMemoryDatabase($"bandeja-{Guid.NewGuid():N}")
                .Options);

        var aprobadorId = Guid.NewGuid();
        var solicitanteId = Guid.NewGuid();
        var notificacionId = Guid.NewGuid();

        contexto.Add(new Usuario
        {
            Id = aprobadorId,
            UserName = "ana@orkin.com.ni",
            Email = "ana@orkin.com.ni",
            NombreCompleto = "Ana Aprobador",
            EsActivo = true
        });
        contexto.Add(new Usuario
        {
            Id = solicitanteId,
            UserName = "solicitante@orkin.com.ni",
            Email = "solicitante@orkin.com.ni",
            NombreCompleto = "Solicitante Real",
            EsActivo = true
        });
        contexto.Add(new NotificacionEnviada
        {
            Id = notificacionId,
            TipoId = 2,
            EstadoId = 1, // PENDIENTE: el correo todavía no salió.
            Destinatario = "ana@orkin.com.ni",
            Asunto = "Solicitud de aprobación de plantilla 1042",
            ClaveNegocio = AprobacionClave.Solicitar(
                AprobacionClave.Plantilla, "1042", solicitanteId, notificacionId),
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        });
        await contexto.SaveChangesAsync();

        var servicio = new NotificacionService(
            contexto,
            new CatalogosFijos(),
            proveedor: null!,
            lectorSql: null!,
            validador: null!,
            Options.Create(new NotificacionesOpciones { TamanoBandeja = 50 }),
            new UsuarioFijo(aprobadorId),
            TimeProvider.System,
            NullLogger<NotificacionService>.Instance);

        var bandeja = await servicio.ObtenerBandejaAsync();

        Assert.Equal(1, bandeja.NoLeidas);
        var aviso = Assert.Single(bandeja.Recientes);
        Assert.Equal("APROBAR_PLANTILLA", aviso.AccionCodigo);
        Assert.Equal("1042", aviso.RegistroClave);
        Assert.Equal("Solicitante Real", aviso.Solicitante);
        Assert.Equal("PENDIENTE", aviso.EstadoCodigo);
    }

    private sealed class UsuarioFijo(Guid id) : IContextoUsuario
    {
        public Guid? UsuarioId => id;
        public string? NombreUsuario => "Ana Aprobador";
        public string? Ip => null;
        public string? Agente => null;
        public string? TraceId => null;
    }

    private sealed class CatalogosFijos : ICatalogoResolver
    {
        public Task<byte> IdAsync<T>(string codigo, CancellationToken cancellationToken = default)
            where T : CatalogoDominioBase
            => Task.FromResult(codigo == "ENVIADA" ? (byte)2 : (byte)1);

        public Task<ValorCatalogo> ObtenerAsync<T>(
            string codigo, CancellationToken cancellationToken = default)
            where T : CatalogoDominioBase
            => Task.FromResult(new ValorCatalogo(1, codigo, codigo, null, 1, true));

        public Task<IReadOnlyList<ValorCatalogo>> ListarAsync<T>(
            bool soloActivos = true, CancellationToken cancellationToken = default)
            where T : CatalogoDominioBase
        {
            IReadOnlyList<ValorCatalogo> valores = typeof(T) == typeof(TipoNotificacionCatalogo)
                ? [new(2, "SOLICITUD_APROBACION", "Solicitud de aprobación", null, 2, true)]
                : [
                    new(1, "PENDIENTE", "Pendiente", null, 1, true),
                    new(2, "ENVIADA", "Enviada", null, 2, true)
                ];

            return Task.FromResult(valores);
        }

        public void InvalidarCache()
        {
        }
    }
}
