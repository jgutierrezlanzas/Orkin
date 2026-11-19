using System.Security.Cryptography;
using System.Text;

using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Orkin.Cotizador.Core.Application.Inventario;
using Orkin.Cotizador.Core.Domain.Catalogos;
using Orkin.Cotizador.Core.Domain.Comun;
using Orkin.Cotizador.Core.Domain.Entidades;
using Orkin.Cotizador.Core.Infrastructure.Persistence;

namespace Orkin.Cotizador.Core.Application.Ordenes;

/// <summary>Resultado observable del cierre (Bloque D). Trae el documento que se usó para que la
/// pantalla pueda decir exactamente qué se generó y qué se transfirió.</summary>
public sealed record CierreOrdenResultado(
    string OrdenNumero,
    long IdVisita,
    string? PaqueteInventario,
    string? DocumentoInventario,
    bool GeneroDocumento,
    bool Transfirio,
    bool YaCerrada,
    string ServicioRealizado,
    string Mensaje);

/// <summary>
/// Escribe <c>SERVICIO_REALIZADO = SI</c> en las filas legacy de la orden. Va aparte y con SQL
/// crudo por dos razones: la tabla pertenece al ERP (D-22) y el interceptor de auditoría no debe
/// convertir este hecho de negocio en un simple <c>ACTUALIZADO</c>. El servicio escribe después una
/// sola fila con la acción <c>ORDEN_CERRADA</c>.
/// </summary>
public interface IMarcadorServicioRealizado
{
    Task<int> MarcarAsync(
        string ordenNumero,
        long idVisita,
        CancellationToken cancellationToken = default);
}

/// <inheritdoc />
public sealed class MarcadorServicioRealizado : IMarcadorServicioRealizado
{
    private readonly CotizadorDbContext _contexto;

    public MarcadorServicioRealizado(CotizadorDbContext contexto) => _contexto = contexto;

    public async Task<int> MarcarAsync(
        string ordenNumero,
        long idVisita,
        CancellationToken cancellationToken = default)
    {
        // Una orden puede tener varias filas, una por plantilla. Se marcan todas las de la visita
        // menos las anuladas, igual que la edición de cabecera del Bloque B aplica a todas las GE.
        const string sql = """
            UPDATE dbo.Orden_Trabajo
            SET SERVICIO_REALIZADO = 'SI'
            WHERE ORDEN_NUMERO = @p0
              AND ID_VISITA = @p1
              AND (ESTADO IS NULL OR ESTADO <> 'AN')
            """;

        try
        {
            return await _contexto.Database.ExecuteSqlRawAsync(
                sql, new object[] { ordenNumero, idVisita }, cancellationToken);
        }
        catch (SqlException ex)
        {
            throw new InvalidOperationException(ex.Message, ex);
        }
    }
}

/// <summary>
/// Bloque D: cierre de la orden <b>hasta transferir a Softland</b>. El orden real legacy es primero
/// generar el documento de inventario desde la requisa y después trasladarlo; ambos pasos delegan
/// en los SPs originales a través de <see cref="IExactusService"/>. Solo al terminar se marca
/// <c>SERVICIO_REALIZADO = SI</c> y se registra la intención en la bitácora.
/// <para>
/// <b>No se genera asiento contable propio.</b> La contabilidad la hace Softland al aplicar el
/// documento transferido; acá no se crea tabla, movimiento ni registro paralelo (D-20/D-22).
/// </para>
/// </summary>
public sealed class CierreOrdenService
{
    private const string Aprobada = "AP";
    private const string Anulada = "AN";
    private const string Si = "SI";

    // Código de dbo.AccionAuditoriaCatalogo: la semilla es la fuente de verdad.
    private const string AccionCerrada = "ORDEN_CERRADA";

    private const string MensajeYaAnulada =
        "!!! ATENCION !!! ESTA ORDEN DE TRABAJO YA ESTA ANULADA";
    private const string MensajeNoAprobada =
        "La orden debe estar aprobada (AP) antes de cerrarla; primero genere la requisa.";
    private const string MensajeSinRequisa =
        "La orden no tiene una requisa generada; no se puede cerrar.";
    private const string MensajeSinDocumento =
        "La requisa está aprobada pero no tiene documento de inventario; no se puede generar el documento.";
    private const string MensajeNoReleido =
        "No se pudo releer el documento de inventario generado.";
    private const string MensajeNoMarcada =
        "No se pudo marcar la orden como servicio realizado.";

    private readonly CotizadorDbContext _contexto;
    private readonly InventarioService _inventario;
    private readonly IMarcadorServicioRealizado _marcador;
    private readonly IContextoUsuario _usuario;

    public CierreOrdenService(
        CotizadorDbContext contexto,
        InventarioService inventario,
        IMarcadorServicioRealizado marcador,
        IContextoUsuario? usuario = null)
    {
        _contexto = contexto;
        _inventario = inventario;
        _marcador = marcador;
        _usuario = usuario ?? new ContextoUsuarioSistema();
    }

    /// <summary>
    /// Genera el documento si la requisa todavía no lo tiene, lo transfiere si hace falta y solo
    /// entonces marca la orden. Si ya está cerrada no repite ninguna llamada a los SPs.
    /// </summary>
    public async Task<CierreOrdenResultado> CerrarAsync(
        OrdenClave clave,
        CancellationToken cancellationToken = default)
    {
        var orden = await _contexto.OrdenTrabajo.AsNoTracking()
            .FirstOrDefaultAsync(o =>
                o.OrdenNumero == clave.OrdenNumero &&
                o.IdVisita == clave.IdVisita &&
                o.Plantilla == clave.Plantilla,
                cancellationToken)
            ?? throw new KeyNotFoundException($"No existe la orden {clave.OrdenNumero}.");

        if (orden.Estado == Anulada)
        {
            throw new InvalidOperationException(MensajeYaAnulada);
        }

        if (orden.Estado != Aprobada)
        {
            throw new InvalidOperationException(MensajeNoAprobada);
        }

        if (orden.ServicioRealizado == Si)
        {
            return new CierreOrdenResultado(
                clave.OrdenNumero,
                clave.IdVisita,
                null,
                null,
                false,
                false,
                true,
                Si,
                "La orden ya está marcada como servicio realizado; no se repitió ninguna transferencia.");
        }

        var requisa = await _contexto.Requisa.AsNoTracking()
            .FirstOrDefaultAsync(r => r.RequisaNumero == clave.OrdenNumero, cancellationToken)
            ?? throw new InvalidOperationException(MensajeSinRequisa);

        if (requisa.Estado == Anulada)
        {
            throw new InvalidOperationException(MensajeYaAnulada);
        }

        var documento = await DocumentoAsync(clave.OrdenNumero, cancellationToken);
        var genero = false;
        var transfirio = false;
        string? mensajeGenerado = null;
        string? mensajeTransferido = null;

        if (documento is null)
        {
            // El SP de generación rechaza una requisa ya aprobada: ese es el caso de devolución
            // total, donde el propio legacy la lleva a AP sin crear documento.
            if (requisa.Estado == Aprobada)
            {
                throw new InvalidOperationException(MensajeSinDocumento);
            }

            var generado = await _inventario.GenerarDesdeRequisaAsync(
                clave.OrdenNumero, cancellationToken);
            if (!generado.Exitoso)
            {
                throw new InvalidOperationException(generado.Mensaje);
            }

            genero = true;
            mensajeGenerado = generado.Mensaje;
            documento = await DocumentoAsync(clave.OrdenNumero, cancellationToken)
                ?? throw new InvalidOperationException(MensajeNoReleido);
        }

        if (!string.Equals(documento.Transferido, Si, StringComparison.OrdinalIgnoreCase))
        {
            var transferido = await _inventario.TransferirAsync(
                documento.PaqueteInventario, documento.DocumentoInv, cancellationToken);
            if (!transferido.Exitoso)
            {
                throw new InvalidOperationException(transferido.Mensaje);
            }

            transfirio = true;
            mensajeTransferido = transferido.Mensaje;
        }

        var afectadas = await _marcador.MarcarAsync(
            clave.OrdenNumero, clave.IdVisita, cancellationToken);
        if (afectadas == 0)
        {
            throw new InvalidOperationException(MensajeNoMarcada);
        }

        await RegistrarAuditoriaAsync(
            clave, documento, genero, transfirio, DateTime.UtcNow, cancellationToken);

        var avisos = new List<string>();
        if (mensajeGenerado is not null)
        {
            avisos.Add(mensajeGenerado);
        }

        if (mensajeTransferido is not null)
        {
            avisos.Add(mensajeTransferido);
        }

        avisos.Add(
            "Orden cerrada: servicio realizado y documento transferido a Softland. " +
            "No se generó asiento contable propio.");

        return new CierreOrdenResultado(
            clave.OrdenNumero,
            clave.IdVisita,
            documento.PaqueteInventario,
            documento.DocumentoInv,
            genero,
            transfirio,
            false,
            Si,
            string.Join(' ', avisos));
    }

    private Task<DocumentoInventario?> DocumentoAsync(
        string ordenNumero,
        CancellationToken cancellationToken)
        => _contexto.DocumentoInventario.AsNoTracking()
            .FirstOrDefaultAsync(d => d.RequisaNumero == ordenNumero, cancellationToken);

    /// <summary>
    /// Escribe la intención en <c>aud.RegistroAuditoria</c>. La marcación se hizo con SQL crudo y
    /// <c>OrdenTrabajo</c> no está en el <c>ChangeTracker</c>, así que este es el único relato.
    /// </summary>
    private async Task RegistrarAuditoriaAsync(
        OrdenClave clave,
        DocumentoInventario documento,
        bool genero,
        bool transfirio,
        DateTime ahora,
        CancellationToken cancellationToken)
    {
        var accion = await _contexto.AccionAuditoriaCatalogo
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.Codigo == AccionCerrada, cancellationToken)
            ?? throw new CatalogoNoResueltoException(nameof(AccionAuditoriaCatalogo), AccionCerrada);

        var motivo =
            $"Cierre de la orden {clave.OrdenNumero} (visita {clave.IdVisita}, " +
            $"plantilla {clave.Plantilla}). Documento {documento.DocumentoInv} de la requisa " +
            $"{documento.RequisaNumero}; generado={(genero ? "si" : "no")}, " +
            $"transferido a Softland={(transfirio ? "si" : "ya estaba")}. " +
            "SERVICIO_REALIZADO=SI; sin asiento contable propio.";

        _contexto.RegistroAuditoria.Add(new RegistroAuditoria
        {
            Entidad = nameof(OrdenTrabajo),
            EntidadId = GuidParaOrden(clave),
            AccionId = accion.Id,
            UsuarioId = _usuario.UsuarioId,
            NombreUsuario = _usuario.NombreUsuario,
            FechaUtc = ahora,
            Ip = _usuario.Ip,
            Agente = _usuario.Agente is { Length: > 300 } agente ? agente[..300] : _usuario.Agente,
            TraceId = _usuario.TraceId is { Length: > 64 } traza ? traza[..64] : _usuario.TraceId,
            Motivo = motivo
        });

        await _contexto.SaveChangesAsync(cancellationToken);
    }

    /// <summary>La bitácora exige un <c>Guid</c> y la orden tiene clave compuesta. Se deriva uno
    /// determinista por orden/visita para que todas las plantillas apunten al mismo cierre.</summary>
    private static Guid GuidParaOrden(OrdenClave clave)
    {
        var hash = SHA256.HashData(
            Encoding.UTF8.GetBytes($"ORDEN:{clave.OrdenNumero}:{clave.IdVisita}"));
        return new Guid(hash.AsSpan(0, 16));
    }
}
