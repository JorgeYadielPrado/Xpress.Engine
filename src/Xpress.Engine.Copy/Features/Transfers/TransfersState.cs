namespace Xpress.Engine.Copy.Features.Transfers;

/// <summary>Una transferencia abierta (en cola o en curso). Las terminadas no se guardan.</summary>
internal sealed record OpenTransfer(TransferInfo Info, string Relative, DateTime LastWriteUtc = default, string? Volume = null);

/// <summary>
/// Las transferencias abiertas. Qué ruta de un destino es de cuál lo lleva el destino (<see cref="TargetWork"/>).
/// </summary>
internal sealed class TransfersState
{
    private long _lastId;

    public Dictionary<TransferId, OpenTransfer> Open { get; } = [];

    /// <summary>Sustituidos mientras se copiaban: terminan como tales cuando su escritura conteste.</summary>
    public HashSet<TransferId> Replaced { get; } = [];

    /// <summary>Lo que espera, sin estar en cola, a que se corte el que ocupa su ruta (por el id de ese).</summary>
    public Dictionary<TransferId, QueuedTransfer> Parked { get; } = [];

    /// <summary>Las que se están copiando (las demás esperan en una cola).</summary>
    public HashSet<TransferId> Running { get; } = [];

    /// <summary>Esperan en la cola con su parcial a medias (<see cref="WritePaused"/>).</summary>
    public HashSet<TransferId> Kept { get; } = [];

    /// <summary>Canceladas mientras se copiaban: terminan como canceladas cuando su escritura conteste.</summary>
    public HashSet<TransferId> Cancelling { get; } = [];

    /// <summary>Su destino no contesta: fallan en cuanto se corten.</summary>
    public HashSet<TransferId> Hanging { get; } = [];

    /// <summary>Se están leyendo de un disco que se cambió por otro: si fallan, se intentan del nuevo.</summary>
    public HashSet<TransferId> Switched { get; } = [];

    /// <summary>Tiradas canceladas: lo que aún se planifique de ellas nace cancelado.</summary>
    public HashSet<JobId> CancelledJobs { get; } = [];

    public TransferId NextId() => new(++_lastId);
}
