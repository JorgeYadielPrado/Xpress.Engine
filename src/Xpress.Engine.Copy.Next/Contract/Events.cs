namespace Xpress.Engine.Copy.Next;

/// <summary>Un fichero hacia un destino, visto desde fuera.</summary>
internal sealed record TransferInfo(TransferId Id, JobId JobId, TargetId TargetId, string SourcePath, string DestinationPath, long Length);

/// <summary>Cuántas transferencias de una tirada acabaron de cada forma.</summary>
internal sealed record JobResult(int Completed, int Skipped, int Failed, int Cancelled);

/// <summary>Algo que pasó en el motor y que la interfaz puede mostrar.</summary>
internal abstract record CopyEvent(DateTimeOffset At);

internal sealed record FileStarted(DateTimeOffset At, TransferInfo Transfer) : CopyEvent(At);

internal sealed record FileCompleted(DateTimeOffset At, TransferInfo Transfer) : CopyEvent(At);

/// <param name="Reason">El texto, en el idioma del motor.</param>
internal sealed record FileSkipped(DateTimeOffset At, TransferInfo Transfer, ReasonCode Code, string Reason) : CopyEvent(At);

internal sealed record FileFailed(DateTimeOffset At, TransferInfo Transfer, ReasonCode Code, string Reason) : CopyEvent(At);

/// <summary>Un intento falló sin ser definitivo: se reintenta tras su espera. <paramref name="Attempt"/> empieza en 1.</summary>
internal sealed record FileRetrying(DateTimeOffset At, TransferInfo Transfer, int Attempt, ReasonCode Code, string Reason) : CopyEvent(At);
/// <summary>El fichero vuelve a esperar sin gastar un intento (su origen no responde, su disco no está…).</summary>
internal sealed record FileRequeued(DateTimeOffset At, TransferInfo Transfer, ReasonCode Code, string Reason) : CopyEvent(At);
internal sealed record FileCancelled(DateTimeOffset At, TransferInfo Transfer) : CopyEvent(At);

/// <summary>Algo tirado que no se pudo ni planificar (no existe, no se puede leer).</summary>
internal sealed record ItemFailed(DateTimeOffset At, JobId JobId, string Path, ReasonCode Code, string Reason) : CopyEvent(At);

internal sealed record JobFinished(DateTimeOffset At, JobId JobId, JobResult Result) : CopyEvent(At);
