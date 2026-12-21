using Xpress.Engine.Copy.Next.Core;

namespace Xpress.Engine.Copy.Next.Features.Transfers;

/// <summary>Cómo acabó una transferencia. Solo hay un camino de cierre: <see cref="TransferEnded"/>.</summary>
internal enum Ending { Completed, Skipped, Failed, Cancelled }

/// <summary>Una transferencia en cola, con lo que hace falta para copiarla.</summary>
internal sealed record QueuedTransfer(TransferInfo Transfer, string Relative, string Volume);

/// <summary>
/// Entraron transferencias en cola, todas las de una planificación a la vez y en su orden: quien las
/// reparte ve juntos los destinos de un mismo fichero (y puede leerlo una sola vez para todos).
/// </summary>
internal sealed record TransfersQueued(IReadOnlyList<QueuedTransfer> Transfers) : IFact;

/// <summary>Empezó a copiarse (lo publica quien la reparte).</summary>
internal sealed record TransferStarted(TransferInfo Transfer) : IFact;

/// <summary>
/// Una transferencia terminó, de la forma que sea. Es el único hecho de cierre: contadores, tirada,
/// inventario, eventos y lo que venga reaccionan aquí.
/// </summary>
/// <param name="Relative">Su ruta dentro del destino.</param>
/// <param name="WasQueued">Llegó a estar en cola (lo omitido al planificar, no).</param>
/// <param name="Detail">El detalle de la razón, si lo hay (el mensaje del sistema).</param>
internal sealed record TransferEnded(TransferInfo Transfer, string Relative, Ending Ending, ReasonCode? Code, string? Detail, bool WasQueued) : IFact;

/// <summary>El trabajador escribió el fichero entero, lo verificó y le dio su nombre final.</summary>
internal sealed record WriteFinished(TransferId Id, long Length) : ICommand;

/// <summary>El intento de escritura falló (o se canceló); el parcial ya se quitó.</summary>
internal sealed record WriteFailed(TransferId Id, ReasonCode Code, string? Detail, bool Cancelled) : ICommand;

/// <summary>Al cerrar el motor: lo que no terminó se da por cancelado.</summary>
internal sealed record CloseTransfers : IRequest<int>;
