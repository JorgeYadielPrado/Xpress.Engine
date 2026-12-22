namespace Xpress.Engine.Copy.Next.Features.Transfers;

/// <summary>Una transferencia abierta (en cola o en curso). Las terminadas no se guardan.</summary>
internal sealed record OpenTransfer(TransferInfo Info, string Relative, DateTime LastWriteUtc = default, string? Volume = null);

/// <summary>
/// Las transferencias abiertas y las rutas de destino ocupadas: nunca hay dos transferencias abiertas
/// hacia el mismo fichero.
/// </summary>
internal sealed class TransfersState
{
    private long _lastId;

    public Dictionary<TransferId, OpenTransfer> Open { get; } = [];

    /// <summary>Quién va hacia cada fichero de destino.</summary>
    public Dictionary<string, TransferId> BusyDestinations { get; } = new(Paths.Comparer);

    /// <summary>Sustituidos mientras se copiaban: terminan como tales cuando su escritura conteste.</summary>
    public HashSet<TransferId> Replaced { get; } = [];

    /// <summary>Lo que espera, sin estar en cola, a que se corte el que ocupa su ruta (por el id de ese).</summary>
    public Dictionary<TransferId, QueuedTransfer> Parked { get; } = [];

    /// <summary>Las que se están copiando (las demás esperan en una cola).</summary>
    public HashSet<TransferId> Running { get; } = [];

    /// <summary>Canceladas mientras se copiaban: terminan como canceladas cuando su escritura conteste.</summary>
    public HashSet<TransferId> Cancelling { get; } = [];

    /// <summary>Tiradas canceladas: lo que aún se planifique de ellas nace cancelado.</summary>
    public HashSet<JobId> CancelledJobs { get; } = [];

    public TransferId NextId() => new(++_lastId);
}
