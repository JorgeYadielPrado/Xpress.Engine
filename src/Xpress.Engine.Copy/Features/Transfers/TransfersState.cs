namespace Xpress.Engine.Copy.Features.Transfers;

/// <summary>Por dónde va una transferencia abierta.</summary>
internal enum Stage
{
    /// <summary>En cola, a la espera de su reintento o de que se quite su parcial.</summary>
    Queued,

    /// <summary>Se está copiando.</summary>
    Running,

    /// <summary>En la cola, con su parcial a medias.</summary>
    Kept,
}

/// <summary>Por qué se corta una transferencia, de menos a más: si hay varias razones, manda la última.</summary>
internal enum CutReason
{
    None,

    /// <summary>Su destino no contesta: falla en cuanto se corte.</summary>
    Hung,

    /// <summary>Otro fichero ocupa su ruta: termina como sustituida.</summary>
    Replaced,

    /// <summary>La cancelaron: termina como cancelada, falle o no mientras tanto.</summary>
    Cancelled,
}

/// <summary>Una transferencia abierta (en cola o en curso), con todo lo que se sabe de ella. Las terminadas no se guardan.</summary>
internal sealed class OpenTransfer(TransferInfo info, string relative, DateTime lastWriteUtc, string? volume)
{
    public TransferInfo Info { get; set; } = info;
    public string Relative { get; } = relative;
    public DateTime LastWriteUtc { get; set; } = lastWriteUtc;
    public string? Volume { get; set; } = volume;
    public Stage Stage { get; set; }

    /// <summary>Por qué se corta. Termina cuando su escritura conteste.</summary>
    public CutReason Cut { get; private set; }

    /// <summary>Se lee de un disco que se cambió por otro: si falla, se intenta del nuevo.</summary>
    public bool IsSwitched { get; set; }

    public bool IsRunning => Stage == Stage.Running;
    public bool IsCancelled => Cut == CutReason.Cancelled;

    /// <summary>Se corta por esa razón. Falso si ya se cortaba por esa o por otra que manda más.</summary>
    public bool CutFor(CutReason reason)
    {
        if (Cut >= reason)
        {
            return false;
        }

        Cut = reason;
        return true;
    }

    /// <summary>Su intento acabó y vuelve a la cola: que entonces no contestara su destino ya no cuenta.</summary>
    public void BackToQueue()
    {
        Stage = Stage.Queued;
        if (Cut == CutReason.Hung)
        {
            Cut = CutReason.None;
        }
    }
}

/// <summary>
/// Las transferencias abiertas. Qué ruta de un destino es de cuál lo lleva el destino (<see cref="TargetWork"/>).
/// </summary>
internal sealed class TransfersState
{
    private long _lastId;

    public Dictionary<TransferId, OpenTransfer> Open { get; } = [];

    /// <summary>Lo que espera, sin estar en cola, a que se corte el que ocupa su ruta (por el id de ese).</summary>
    public Dictionary<TransferId, QueuedTransfer> Parked { get; } = [];

    /// <summary>Tiradas canceladas: lo que aún se planifique de ellas nace cancelado.</summary>
    public HashSet<JobId> CancelledJobs { get; } = [];

    public TransferId NextId() => new(++_lastId);
}
