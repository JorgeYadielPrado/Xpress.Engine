using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Planning;
using Xpress.Engine.Copy.Features.Readers;

namespace Xpress.Engine.Copy.Features.Transfers;

/// <summary>Cómo acabó una transferencia. Solo hay un camino de cierre: <see cref="TransferEnded"/>.</summary>
internal enum Ending { Completed, Skipped, Failed, Cancelled, NoRoom }

/// <summary>Una transferencia en cola, con lo que hace falta para copiarla.</summary>
/// <param name="Drop">La carpeta tirada de la que viene (null: suelto).</param>
internal sealed record QueuedTransfer(TransferInfo Transfer, string Relative, string Volume, DateTime LastWriteUtc = default, string? Drop = null);

/// <summary>
/// Entraron transferencias en cola, todas las de una planificación a la vez y en su orden: quien las
/// reparte ve juntos los destinos de un mismo fichero (y puede leerlo una sola vez para todos).
/// </summary>
internal sealed record TransfersQueued(IReadOnlyList<QueuedTransfer> Transfers) : IFact;

/// <summary>
/// Se atendió lo admitido de un recorrido: lo que entra en cola ya se publicó. Quien admite puede seguir
/// con lo siguiente, con todo lo anterior contado.
/// </summary>
internal sealed record FilesTaken(JobId Job, long Scan, bool Last) : IFact;

/// <summary>Empezó a copiarse (lo publica quien la reparte).</summary>
/// <param name="From">Sigue desde ese byte: ya había empezado antes de que su destino se parara.</param>
internal sealed record TransferStarted(TransferInfo Transfer, long From = 0) : IFact;

/// <summary>
/// Una transferencia terminó, de la forma que sea. Es el único hecho de cierre: contadores, tirada,
/// inventario, eventos y lo que venga reaccionan aquí.
/// </summary>
/// <param name="Relative">Su ruta dentro del destino.</param>
/// <param name="WasQueued">Llegó a estar en cola (lo omitido al planificar, no).</param>
/// <param name="Detail">El detalle de la razón, si lo hay (el mensaje del sistema; de lo repetido, dónde está).</param>
/// <param name="LastWriteUtc">La fecha del origen, si se sabe.</param>
internal sealed record TransferEnded(TransferInfo Transfer, string Relative, Ending Ending, ReasonCode? Code, string? Detail, bool WasQueued, DateTime? LastWriteUtc = null) : IFact
{
    /// <summary>El fichero está en el destino: se copió, o ya estaba.</summary>
    public bool IsOnTarget => Ending == Ending.Completed || IsAlreadyThere;

    /// <summary>No hizo falta copiarlo: ya estaba, igual y en su ruta.</summary>
    public bool IsAlreadyThere => Ending == Ending.Skipped && Code == ReasonCode.AlreadyThere;
}

/// <summary>El trabajador escribió el fichero entero, lo verificó y le dio su nombre final.</summary>
internal sealed record WriteFinished(TransferId Id, long Length) : ICommand;

/// <summary>Su destino está parado y soltó la lectura; lo escrito hasta <paramref name="Upto"/> se conserva.</summary>
internal sealed record WritePaused(TransferId Id, long Upto) : ICommand;

/// <summary>Al empezar a copiarla, su origen mide otra cosa que al planificarla: se copia como está ahora.</summary>
internal sealed record SourceIsNow(TransferId Id, long Length) : ICommand;

/// <summary>Una transferencia abierta tiene otro tamaño: su origen cambió. Lleva el nuevo.</summary>
internal sealed record TransferResized(TransferInfo Transfer, long Before) : IFact;

/// <summary>El intento de escritura falló (o se canceló); el parcial ya se quitó.</summary>
/// <param name="Permanent">El error es definitivo: repetir fallaría igual.</param>
/// <param name="Device">Si el destino dijo que está ocupado o que ya no atiende: no es cosa del fichero.</param>
/// <param name="Network">El camino al fichero se cortó (error de red, o desapareció de golpe): antes de gastar un intento se mira si se cayó el origen.</param>
internal sealed record WriteFailed(TransferId Id, ReasonCode Code, string? Detail, bool Cancelled, bool Permanent = false, bool Network = false, FaultKind Device = FaultKind.Other) : ICommand;

/// <summary>
/// Un intento falló sin que nadie lo cortara. La transferencia sigue abierta y fuera de toda cola: quien
/// lleva los reintentos decide si vuelve (<c>RetryReady</c>) o se da por fallida (<c>GaveUp</c>).
/// </summary>
/// <param name="Switched">Se leía de un disco que ya se cambió por otro: del nuevo aún no se ha intentado.</param>
internal sealed record AttemptFailed(TransferInfo Transfer, ReasonCode Code, string? Detail, bool Permanent, bool Network = false, FaultKind Device = FaultKind.Other, bool Switched = false) : IFact;

/// <summary>
/// Dejó de copiarse sin que nadie la cancelara (su destino se fue, o está parado y estorbaba): vuelve a la cola en su sitio,
/// sin gastar nada.
/// </summary>
/// <param name="From">Lo ya escrito, que se conserva: seguirá desde ese byte. 0: su parcial se quitó y empieza de nuevo.</param>
internal sealed record TransferRequeued(TransferInfo Transfer, long From = 0) : IFact;

/// <summary>Una que esperaba con su parcial se cancela: ya no puede empezar. Termina cuando el parcial se quite.</summary>
internal sealed record TransferWithdrawn(TransferId Id) : IFact;

/// <summary>Cancela un fichero hacia un destino. Los demás destinos siguen. Contesta si estaba vivo.</summary>
internal sealed record CancelTransfer(TransferId Id) : IRequest<bool>;

/// <summary>Lo que va en camino hacia un destino (en cola o copiándose), con su origen.</summary>
internal sealed record GetOpen(TargetId Target) : IRequest<IReadOnlyList<(string Relative, string Source)>>;

/// <summary>Cancela todo lo abierto de un destino.</summary>
internal sealed record CancelTarget(TargetId Target) : ICommand;

/// <summary>Cancela todo lo abierto que se lee de un disco de origen. Contesta cuánto.</summary>
internal sealed record CancelVolume(string Volume) : IRequest<int>;

/// <summary>
/// Lo que se lee de un disco pasa a leerse de otro. Contesta cuánto de lo abierto cambió.
/// </summary>
/// <param name="Folders">La carpeta de antes y la nueva.</param>
/// <param name="Files">Dónde está ahora cada fichero, por su ruta de antes. Ya se comprobó que es el mismo.</param>
internal sealed record SwitchSource(string From, string To, FolderPair Folders, IReadOnlyDictionary<string, SourceFile> Files) : IRequest<(int Files, long Bytes)>;

/// <summary>Una transferencia abierta que cambió de origen.</summary>
/// <param name="Before">Su ruta de origen de antes.</param>
internal sealed record SwitchedTransfer(TransferInfo Transfer, string Before, DateTime LastWriteUtc);

/// <summary>
/// Unos ficheros tienen otro origen. Lo que se esté leyendo del de antes termina de leerse de él; si falla, se
/// reintenta del nuevo.
/// </summary>
/// <param name="Files">Por la ruta de antes: también lo que falló o no cupo.</param>
/// <param name="Open">Lo abierto que cambió.</param>
internal sealed record SourceSwitched(string From, string To, FolderPair Folders, IReadOnlyDictionary<string, SourceFile> Files, IReadOnlyList<SwitchedTransfer> Open) : IFact;

/// <summary>Una tirada se canceló (lo suyo abierto termina después).</summary>
internal sealed record JobCancelled(JobId Job) : IFact;

/// <summary>
/// Un destino no contesta: se colgó en varios ficheros seguidos. Lo que le falta falla ya: uno a uno serían horas, y la tirada
/// tiene que terminar y decirlo.
/// </summary>
internal sealed record TargetHung(TargetId Target) : IFact;

/// <summary>Una operación que se había dado por colgada contestó por fin.</summary>
internal sealed record LateAnswer(TargetId Target) : ICommand;

/// <summary>Un destino que no contestaba vuelve a contestar: lo que falló por eso se puede copiar.</summary>
internal sealed record TargetAnswers(TargetId Target) : IFact;

/// <summary>Un destino se canceló entero (sus transferencias terminan después): deja de contar para lo que se mueve.</summary>
internal sealed record TargetCancelled(TargetId Target) : IFact;

/// <summary>Cancela todo lo de una tirada, también lo que aún se esté planificando.</summary>
internal sealed record CancelJob(JobId Job) : ICommand;

/// <summary>Al cerrar el motor: lo que no terminó se da por cancelado.</summary>
internal sealed record CloseTransfers : IRequest<int>;

/// <summary>
/// Antes de reintentar, mirar el origen otra vez: si cambió, el reintento copia la versión nueva entera
/// (E/S: lo hace su trabajador).
/// </summary>
internal sealed record LookAtSource(TransferId Id, string Path, string? Volume) : IEffect;

/// <summary>Lo que hay ahora en el origen: su tamaño, o null si ya no está.</summary>
/// <param name="IsAway">No está ni su disco: el fichero no falta, falta el origen entero.</param>
internal sealed record SourceLooked(TransferId Id, string Path, long? Length, bool IsAway = false) : ICommand;
