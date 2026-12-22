using Xpress.Engine.Copy.Next.Features.Planning;

namespace Xpress.Engine.Copy.Next.Features.Admission;

/// <summary>Por dónde va el lote al que le toca entrar.</summary>
internal enum AdmissionStep
{
    /// <summary>Aún no le ha tocado, o espera a que se sepa el espacio.</summary>
    Pending,

    /// <summary>Se borra y se mueve en sus destinos.</summary>
    Syncing,

    /// <summary>Se ve qué ya está y qué no cabe, y entra.</summary>
    Entering,
}

/// <summary>Un lote planificado que espera su turno.</summary>
internal sealed class HeldPlan(long ticket, FilesPlanned plan)
{
    /// <summary>Su número: varios lotes pueden ser del mismo recorrido.</summary>
    public long Ticket { get; } = ticket;
    public FilesPlanned Plan { get; set; } = plan;
    public AdmissionStep Step { get; set; }

    /// <summary>Falta borrar y mover en sus destinos (<see cref="FilesPlanned.Sync"/>).</summary>
    public bool NeedsSync { get; set; } = plan.Sync is not null;

    /// <summary>Ya se sabe el espacio de sus destinos.</summary>
    public bool RoomKnown { get; set; }
}
