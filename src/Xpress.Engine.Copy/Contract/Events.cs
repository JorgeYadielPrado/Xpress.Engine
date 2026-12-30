namespace Xpress.Engine.Copy;

/// <summary>Un fichero hacia un destino, visto desde fuera.</summary>
internal sealed record TransferInfo(TransferId Id, JobId JobId, TargetId TargetId, string SourcePath, string DestinationPath, long Length, DateTime? LastWriteUtc = null);

/// <summary>Cuántas transferencias de una tirada acabaron de cada forma.</summary>
/// <param name="Bytes">Lo que ocupaban todas.</param>
internal sealed record JobResult(int Completed, int Skipped, int Failed, int Cancelled, int NoRoom = 0, int SourcesRemoved = 0, int SourcesKept = 0, long Bytes = 0);

/// <summary>Algo que pasó en el motor y que la interfaz puede mostrar.</summary>
internal abstract record CopyEvent(DateTimeOffset At);

internal sealed record FileStarted(DateTimeOffset At, TransferInfo Transfer) : CopyEvent(At);

/// <param name="IsRecopy">Esa ruta ya se había copiado a ese destino en la sesión: no es una entrega nueva (no se cobra otra vez).</param>
internal sealed record FileCompleted(DateTimeOffset At, TransferInfo Transfer, bool IsRecopy = false) : CopyEvent(At);

/// <param name="Reason">El texto, en el idioma del motor.</param>
internal sealed record FileSkipped(DateTimeOffset At, TransferInfo Transfer, ReasonCode Code, string Reason) : CopyEvent(At);

internal sealed record FileFailed(DateTimeOffset At, TransferInfo Transfer, ReasonCode Code, string Reason) : CopyEvent(At);

/// <summary>Un intento falló sin ser definitivo: se reintenta tras su espera. <paramref name="Attempt"/> empieza en 1.</summary>
internal sealed record FileRetrying(DateTimeOffset At, TransferInfo Transfer, int Attempt, ReasonCode Code, string Reason) : CopyEvent(At);
/// <summary>El fichero vuelve a esperar sin gastar un intento (su origen no responde, su disco no está…).</summary>
internal sealed record FileRequeued(DateTimeOffset At, TransferInfo Transfer, ReasonCode Code, string Reason) : CopyEvent(At);
/// <summary>De una tirada, esto no cabe en un destino: quedó en su lista «No caben» (no es un fallo).</summary>
internal sealed record FilesNoRoom(DateTimeOffset At, JobId JobId, TargetId TargetId, int Files, long Bytes) : CopyEvent(At);

/// <summary>De una tirada, esto no cabe en un destino que no lo guarda (<see cref="TargetConfig.KeepNoRoom"/>): no se copia.</summary>
internal sealed record FilesLeftOut(DateTimeOffset At, JobId JobId, TargetId TargetId, int Files, long Bytes) : CopyEvent(At);

/// <summary>Lo de «No caben» se volvió a planificar en una tirada nueva: a mano o, con <paramref name="Auto"/>, solo.</summary>
internal sealed record NoRoomRequeued(DateTimeOffset At, JobId JobId, TargetId TargetId, int Files, long Bytes, bool Auto) : CopyEvent(At);

/// <summary>Lo que falló hacia un destino vuelve a copiarse en una tirada nueva: a mano o, con <paramref name="Auto"/>, porque volvió.</summary>
internal sealed record FailedRequeued(DateTimeOffset At, JobId JobId, TargetId TargetId, int Files, bool Auto) : CopyEvent(At);

/// <summary>Un fichero ya no está en el destino: sobraba (espejo, sincronizar o diferencias) o lo quitó otro (tirada 0).</summary>
internal sealed record FileDeleted(DateTimeOffset At, JobId JobId, TargetId TargetId, string Path, long Length) : CopyEvent(At);

/// <summary>Un fichero está en otra ruta del destino: lo movió la tirada a su sitio, u otro lo cambió (tirada 0).</summary>
internal sealed record FileMoved(DateTimeOffset At, JobId JobId, TargetId TargetId, string From, string To, long Length) : CopyEvent(At);

/// <summary>Mover: el origen ya estaba en todos sus destinos y se quitó (del todo o a la papelera).</summary>
internal sealed record SourceRemoved(DateTimeOffset At, JobId JobId, string Path, bool Recycled) : CopyEvent(At);

/// <summary>Mover: el origen se queda (algún destino no lo tiene, se canceló, cambió o no se pudo quitar).</summary>
internal sealed record SourceKept(DateTimeOffset At, JobId JobId, string Path, ReasonCode Code, string Reason) : CopyEvent(At);

/// <summary>Un destino se desconectó: sus ficheros esperan a que vuelva, sin gastar intentos.</summary>
internal sealed record TargetDisconnected(DateTimeOffset At, TargetId TargetId, string Root) : CopyEvent(At);

/// <summary>
/// Un destino lleva un rato sin contestar a una escritura (<see cref="EngineTimings.SlowAfter"/>), o volvió a contestar.
/// Solo avisa: si no contesta nunca, el intento se abandona a su plazo (<see cref="EngineOptions.StallTimeout"/>).
/// </summary>
internal sealed record TargetSlow(DateTimeOffset At, TargetId TargetId, bool IsSlow) : CopyEvent(At);

/// <summary>
/// Un disco de origen se fue: lo que se lee de él espera, sin gastar intentos y sin límite. O volvió, y sigue solo. Lo de otros
/// orígenes no se para.
/// </summary>
internal sealed record SourceAvailability(DateTimeOffset At, string Volume, bool IsAway) : CopyEvent(At);

/// <summary>
/// Una pausa duró más de lo que se dijo (<see cref="EngineOptions.PauseLimit"/>) y el motor la quitó: la de un destino, la de un
/// disco de origen o, sin ninguno de los dos, la general.
/// </summary>
internal sealed record PauseExpired(DateTimeOffset At, TargetId? TargetId = null, string? Volume = null) : CopyEvent(At);

/// <summary>
/// Unos ficheros hacia un destino se quedaron parados sin razón, y el motor los volvió a poner en marcha. No se pierde nada ni
/// gastan intentos. No debería pasar: si sale, hay algo que arreglar en el motor.
/// </summary>
internal sealed record EngineRecovered(DateTimeOffset At, TargetId TargetId, int Files) : CopyEvent(At);

/// <summary>Cómo se reconoció un destino que volvió.</summary>
internal enum ReconnectHow
{
    /// <summary>Por su marca de sesión.</summary>
    Marker,

    /// <summary>Sin marca nunca: en su ruta, con ficheros de la sesión presentes.</summary>
    Path,

    /// <summary>Por su uuid, por sus números de serie, o por su identidad y ficheros de la sesión presentes.</summary>
    Identity,

    /// <summary>Lo reenganchó el cliente a mano.</summary>
    Manual,
}

/// <summary>Un destino desconectado volvió (quizá en otra ruta) y sigue con su sesión.</summary>
internal sealed record TargetReconnected(DateTimeOffset At, TargetId TargetId, string OldRoot, string NewRoot, ReconnectHow How) : CopyEvent(At);

/// <summary>
/// Llegó un dispositivo que podría ser el de varias sesiones desconectadas: no se adivina. Entró como
/// destino nuevo; el cliente decide reconectando a mano uno de ellos o cancelándolos.
/// </summary>
internal sealed record ReconnectAmbiguous(DateTimeOffset At, TargetId NewTarget, IReadOnlyList<TargetId> Candidates) : CopyEvent(At);

/// <summary>
/// El dispositivo traía la marca válida de una sesión que este motor no tiene (otro arranque): sigue con
/// ella. El cliente puede retomarla o empezar otra con un reinicio de sesión.
/// </summary>
internal sealed record SessionFound(DateTimeOffset At, TargetId TargetId, Guid Session, DateTimeOffset? MarkedAt) : CopyEvent(At);

/// <summary>Se empezó una sesión nueva en un destino: lo entregado se olvidó (los ficheros siguen allí).</summary>
internal sealed record SessionReset(DateTimeOffset At, TargetId TargetId, Guid Session) : CopyEvent(At);

/// <summary>Un destino nuevo tiene los mismos datos que otro conectado (o su marca, clonada): se acepta y se avisa.</summary>
internal sealed record DuplicateIdentity(DateTimeOffset At, TargetId NewTarget, TargetId Existing) : CopyEvent(At);

/// <summary>Un disco que ayudaba a leer falló varias veces seguidas y ya no ayuda: lo suyo lo lee el original.</summary>
internal sealed record HelperStopped(DateTimeOffset At, string Volume, string HelperVolume) : CopyEvent(At);

/// <summary>Lo que se leía de un disco de origen se lee ahora de otro con lo mismo.</summary>
internal sealed record ReaderSwitched(DateTimeOffset At, string Volume, string NewVolume, string FromFolder, string ToFolder, int Files, long Bytes) : CopyEvent(At);

internal sealed record FileCancelled(DateTimeOffset At, TransferInfo Transfer) : CopyEvent(At);

/// <summary>Algo tirado que no se pudo ni planificar (no existe, no se puede leer).</summary>
internal sealed record ItemFailed(DateTimeOffset At, JobId JobId, string Path, ReasonCode Code, string Reason) : CopyEvent(At);

internal sealed record JobFinished(DateTimeOffset At, JobId JobId, JobResult Result) : CopyEvent(At);
