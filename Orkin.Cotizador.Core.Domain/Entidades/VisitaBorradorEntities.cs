namespace Orkin.Cotizador.Core.Domain.Entidades;

/// <summary>
/// Códigos del estado de una visita en borrador. El estado <b>no</b> vive en la tabla legacy:
/// mientras la visita está <c>PENDIENTE</c> solo existe aquí y no toca <c>SINCOERPORKIN</c>.
/// </summary>
public static class VisitaBorradorEstado
{
    /// <summary>Programada pero todavía no confirmada. Editable y reversible sin restricciones.</summary>
    public const string Pendiente = "PENDIENTE";

    /// <summary>Confirmada: ya se materializó en las tablas legacy y puede generar orden de trabajo.</summary>
    public const string Confirmada = "CONFIRMADA";
}

/// <summary>
/// Visita <b>pendiente</b> de confirmación. Tabla propia porque las tablas legacy no tienen una
/// columna de estado: en <c>ProgramacionVisitaConfirmadas</c> la sola existencia de la fila ya
/// significa "confirmada", así que una visita sin confirmar no tiene dónde vivir allí.
/// <para>
/// Al confirmarla, sus datos se copian a las tablas legacy (con <c>ID_VISITA</c> asignado por el
/// servicio) y aquí se guarda el <see cref="IdVisita"/> resultante: la fila queda como constancia
/// del origen y no se vuelve a listar como pendiente.
/// </para>
/// </summary>
public class VisitaBorrador : Comun.BaseEntity
{
    /// <summary>Evento de calendario (varchar 100). Opcional: si no viene, se genera al confirmar.</summary>
    public string? IdCalendario { get; set; }

    public string? Cliente { get; set; }

    public string? Locacion { get; set; }

    public string? TipoServicio { get; set; }

    public DateOnly? FechaInicio { get; set; }

    public TimeSpan? HoraInicio { get; set; }

    public DateOnly? FechaFinal { get; set; }

    public TimeSpan? HoraFinal { get; set; }

    public string? CodigoVehiculo { get; set; }

    public string? Nota { get; set; }

    /// <summary>Plantilla de orden de trabajo que dará origen a la OT al confirmar.</summary>
    public long Plantilla { get; set; }

    /// <summary><see cref="VisitaBorradorEstado"/>.</summary>
    public string Estado { get; set; } = VisitaBorradorEstado.Pendiente;

    /// <summary><c>ID_VISITA</c> legacy asignado al confirmar. <c>null</c> mientras está pendiente.</summary>
    public long? IdVisita { get; set; }

    public DateTime? ConfirmadaUtc { get; set; }

    public Guid? ConfirmadaPor { get; set; }

    public ICollection<VisitaBorradorTecnico> Tecnicos { get; set; } = [];
}

/// <summary>Técnico asignado a una visita pendiente. Clave compuesta (borrador, línea).</summary>
public class VisitaBorradorTecnico
{
    public Guid VisitaBorradorId { get; set; }

    public int Linea { get; set; }

    public string? CodigoTecnico { get; set; }

    public string? Iniciales { get; set; }

    public VisitaBorrador? Visita { get; set; }
}
