using Xpress.Engine.Copy.Features.Planning;

namespace Xpress.Engine.Copy.Features.Admission;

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

    /// <summary>Los destinos que se cancelaron mientras esperaba.</summary>
    public HashSet<TargetId> Cancelled { get; } = [];

    /// <summary>El lote sin lo de los destinos cancelados: es lo que se le da a quien le toque.</summary>
    /// <param name="files">Lo que queda de él, si alguien ya quitó algo.</param>
    public FilesPlanned Wanted(IReadOnlyList<PlannedFile>? files = null)
    {
        var plan = files is null ? Plan : Plan with { Files = files };
        return Cancelled.Count == 0
            ? plan
            : plan with
            {
                Files = [.. plan.Files.Where(f => !Cancelled.Contains(f.Target))],
                Sync = plan.Sync is { } order ? order with { Scopes = order.Scopes.Where(s => !Cancelled.Contains(s.Key)).ToDictionary() } : null,
            };
    }

    /// <summary>Ya se sabe el espacio de sus destinos.</summary>
    public bool RoomKnown { get; set; }
}
