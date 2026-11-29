using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

using Orkin.Cotizador.Core.Application.Notificaciones;
using Orkin.Cotizador.Core.Domain.Entidades;
using Orkin.Cotizador.Core.Infrastructure.Persistence;

namespace Orkin.Cotizador.Tests.Notificaciones;

/// <summary>
/// Quién recibe una solicitud de aprobación se decide en la base, con las mismas reglas que el
/// token JWT. Una equivocación acá no lanza nada: simplemente el aprobador nunca recibe el correo.
/// </summary>
public sealed class AprobadoresPorPermisoTests
{
    private const string Codigo = "PLANTILLAS.APROBAR";
    private static readonly DateTime Ahora = new(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task Un_rol_activo_con_el_permiso_hace_al_usuario_aprobador()
    {
        await using var contexto = Contexto();
        var permiso = Permiso();
        var rol = Rol(activo: true);
        var usuario = Usuario("ana@orkin.com.ni");

        contexto.Add(permiso);
        contexto.Add(rol);
        contexto.Add(usuario);
        contexto.Add(new RolPermiso { RolId = rol.Id, PermisoId = permiso.Id, Rol = rol, Permiso = permiso });
        contexto.Add(new IdentityUserRole<Guid> { UserId = usuario.Id, RoleId = rol.Id });
        await contexto.SaveChangesAsync();

        var correos = await AprobadoresPorPermiso.Correos(contexto, Codigo, Ahora).ToListAsync();

        Assert.Equal(["ana@orkin.com.ni"], correos);
    }

    [Fact]
    public async Task Un_rol_inactivo_no_hace_al_usuario_aprobador()
    {
        await using var contexto = Contexto();
        var permiso = Permiso();
        var rol = Rol(activo: false);
        var usuario = Usuario("ana@orkin.com.ni");

        contexto.AddRange(permiso, rol, usuario);
        contexto.Add(new RolPermiso { RolId = rol.Id, PermisoId = permiso.Id, Rol = rol, Permiso = permiso });
        contexto.Add(new IdentityUserRole<Guid> { UserId = usuario.Id, RoleId = rol.Id });
        await contexto.SaveChangesAsync();

        Assert.Empty(await AprobadoresPorPermiso.Correos(contexto, Codigo, Ahora).ToListAsync());
    }

    [Fact]
    public async Task Una_denegacion_directa_vigente_gana_sobre_el_rol()
    {
        await using var contexto = Contexto();
        var permiso = Permiso();
        var rol = Rol(activo: true);
        var usuario = Usuario("ana@orkin.com.ni");

        contexto.AddRange(permiso, rol, usuario);
        contexto.Add(new RolPermiso { RolId = rol.Id, PermisoId = permiso.Id, Rol = rol, Permiso = permiso });
        contexto.Add(new IdentityUserRole<Guid> { UserId = usuario.Id, RoleId = rol.Id });
        contexto.Add(new UsuarioPermiso
        {
            UsuarioId = usuario.Id,
            PermisoId = permiso.Id,
            Usuario = usuario,
            Permiso = permiso,
            Concedido = false,
            VigenteHasta = Ahora.AddDays(1)
        });
        await contexto.SaveChangesAsync();

        Assert.Empty(await AprobadoresPorPermiso.Correos(contexto, Codigo, Ahora).ToListAsync());
    }

    [Fact]
    public async Task Una_denegacion_vencida_no_impide_el_permiso_del_rol()
    {
        await using var contexto = Contexto();
        var permiso = Permiso();
        var rol = Rol(activo: true);
        var usuario = Usuario("ana@orkin.com.ni");

        contexto.AddRange(permiso, rol, usuario);
        contexto.Add(new RolPermiso { RolId = rol.Id, PermisoId = permiso.Id, Rol = rol, Permiso = permiso });
        contexto.Add(new IdentityUserRole<Guid> { UserId = usuario.Id, RoleId = rol.Id });
        contexto.Add(new UsuarioPermiso
        {
            UsuarioId = usuario.Id,
            PermisoId = permiso.Id,
            Usuario = usuario,
            Permiso = permiso,
            Concedido = false,
            VigenteHasta = Ahora.AddDays(-1)
        });
        await contexto.SaveChangesAsync();

        Assert.Equal(["ana@orkin.com.ni"],
            await AprobadoresPorPermiso.Correos(contexto, Codigo, Ahora).ToListAsync());
    }

    [Fact]
    public async Task Un_concesion_directa_vigente_alcanza_y_la_vencida_no()
    {
        await using var contexto = Contexto();
        var permiso = Permiso();
        var vigente = Usuario("vigente@orkin.com.ni");
        var vencida = Usuario("vencida@orkin.com.ni");

        contexto.AddRange(permiso, vigente, vencida);
        contexto.Add(new UsuarioPermiso
        {
            UsuarioId = vigente.Id, PermisoId = permiso.Id, Usuario = vigente, Permiso = permiso,
            Concedido = true, VigenteHasta = Ahora.AddHours(1)
        });
        contexto.Add(new UsuarioPermiso
        {
            UsuarioId = vencida.Id, PermisoId = permiso.Id, Usuario = vencida, Permiso = permiso,
            Concedido = true, VigenteHasta = Ahora.AddSeconds(-1)
        });
        await contexto.SaveChangesAsync();

        Assert.Equal(["vigente@orkin.com.ni"],
            await AprobadoresPorPermiso.Correos(contexto, Codigo, Ahora).ToListAsync());
    }

    [Fact]
    public async Task Un_usuario_inactivo_o_sin_correo_no_recibe_la_solicitud()
    {
        await using var contexto = Contexto();
        var permiso = Permiso();
        var inactivo = Usuario("inactivo@orkin.com.ni");
        inactivo.EsActivo = false;
        var sinCorreo = Usuario("sin-correo@orkin.com.ni");
        sinCorreo.Email = null;

        contexto.AddRange(permiso, inactivo, sinCorreo);
        contexto.Add(new UsuarioPermiso
        {
            UsuarioId = inactivo.Id, PermisoId = permiso.Id, Usuario = inactivo, Permiso = permiso
        });
        contexto.Add(new UsuarioPermiso
        {
            UsuarioId = sinCorreo.Id, PermisoId = permiso.Id, Usuario = sinCorreo, Permiso = permiso
        });
        await contexto.SaveChangesAsync();

        Assert.Empty(await AprobadoresPorPermiso.Correos(contexto, Codigo, Ahora).ToListAsync());
    }

    private static CotizadorDbContext Contexto()
        => new(new DbContextOptionsBuilder<CotizadorDbContext>()
            .UseInMemoryDatabase($"aprobadores-{Guid.NewGuid():N}")
            .Options);

    private static Permiso Permiso()
        => new()
        {
            Id = Guid.NewGuid(),
            Codigo = Codigo,
            Nombre = "Aprobar plantillas",
            ModuloId = 1
        };

    private static Rol Rol(bool activo)
        => new()
        {
            Id = Guid.NewGuid(),
            Name = $"Aprobador-{Guid.NewGuid():N}",
            NormalizedName = "APROBADOR",
            EsActivo = activo,
            NivelAccesoId = 1
        };

    private static Usuario Usuario(string correo)
        => new()
        {
            Id = Guid.NewGuid(),
            UserName = correo,
            NormalizedUserName = correo.ToUpperInvariant(),
            Email = correo,
            NormalizedEmail = correo.ToUpperInvariant(),
            NombreCompleto = correo,
            EsActivo = true
        };
}
