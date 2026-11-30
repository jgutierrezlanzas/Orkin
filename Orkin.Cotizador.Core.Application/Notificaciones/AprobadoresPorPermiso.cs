using Microsoft.EntityFrameworkCore;

using Orkin.Cotizador.Core.Infrastructure.Persistence;

namespace Orkin.Cotizador.Core.Application.Notificaciones;

/// <summary>
/// Resuelve quién puede aprobar desde la base, con las mismas reglas que el token JWT: permiso
/// directo vigente, o permiso de un rol activo; una denegación directa vigente gana sobre el rol.
/// <para><b>Por qué es una consulta pública y no un método privado del servicio:</b> es la regla que
/// decide a quién se le envía una solicitud de aprobación. Equivocarse aquí no produce un error,
/// produce un correo que nadie recibe, así que merece pruebas sin levantar la API.</para>
/// </summary>
public static class AprobadoresPorPermiso
{
    /// <summary>
    /// Correos distintos de los usuarios activos con el permiso vigente. La vigencia se evalúa con
    /// <paramref name="ahora"/> para que la prueba sea determinista y la consulta traducible a SQL.
    /// </summary>
    public static IQueryable<string> Correos(
        CotizadorDbContext contexto,
        string codigoPermiso,
        DateTime ahora)
        => contexto.Usuario
            .Where(u => u.EsActivo && u.Email != null && u.Email != "")
            .Where(u =>
                !contexto.UsuarioPermiso.Any(p =>
                    p.UsuarioId == u.Id &&
                    p.Permiso.Codigo == codigoPermiso &&
                    !p.Concedido &&
                    (p.VigenteHasta == null || p.VigenteHasta > ahora)) &&
                (
                    contexto.UsuarioPermiso.Any(p =>
                        p.UsuarioId == u.Id &&
                        p.Permiso.Codigo == codigoPermiso &&
                        p.Concedido &&
                        (p.VigenteHasta == null || p.VigenteHasta > ahora)) ||
                    contexto.UsuarioRol.Any(ur =>
                        ur.UserId == u.Id &&
                        contexto.Rol.Any(r =>
                            r.Id == ur.RoleId &&
                            r.EsActivo &&
                            r.Permisos.Any(rp => rp.Permiso.Codigo == codigoPermiso)))
                ))
            .Select(u => u.Email!)
            .Distinct();
}
