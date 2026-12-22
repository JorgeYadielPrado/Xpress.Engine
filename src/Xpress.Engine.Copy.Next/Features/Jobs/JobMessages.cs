using Xpress.Engine.Copy.Next.Core;

namespace Xpress.Engine.Copy.Next.Features.Jobs;

/// <summary>
/// Empieza una tirada: unas rutas hacia unos destinos. La fachada ya validó la petición y creó su
/// id; el comando solo encola, nunca espera.
/// </summary>
internal sealed record StartJob(JobId Id, IReadOnlyList<string> Paths, IReadOnlyList<TargetId> Targets, CopyOptions Options) : ICommand;

/// <summary>Cierra lo que quede abierto al cerrar el motor: toda tirada termina.</summary>
internal sealed record CloseJobs : IRequest<int>;

/// <summary>
/// Añade rutas a una tirada viva: se planifican como las primeras. Contesta false si la tirada ya
/// terminó (no se reabre).
/// </summary>
internal sealed record AddToJob(JobId Id, IReadOnlyList<string> Paths) : IRequest<bool>;

/// <summary>Hay rutas de una tirada que planificar (al empezarla o al añadirle).</summary>
internal sealed record PathsToPlan(JobId Id, IReadOnlyList<string> Paths, IReadOnlyList<TargetId> Targets, CopyOptions Options) : IFact;

/// <summary>Un fichero que ya se sabe dónde va en su destino.</summary>
/// <param name="Only">Solo hacia estos destinos de la tirada (null: a todos).</param>
/// <param name="Known">Cómo era el origen: si ahora no se llega a él, se encola igual y espera a que vuelva.</param>
internal sealed record FixedFile(string Source, string Relative, IReadOnlyList<TargetId>? Only = null, KnownSource? Known = null);

/// <summary>Lo que se sabía de un origen al guardarlo.</summary>
internal sealed record KnownSource(long Length, DateTime LastWriteUtc, string? Volume);

/// <summary>Como <see cref="StartJob"/>, con ficheros que ya tienen su sitio (clonar un destino).</summary>
internal sealed record StartFixedJob(JobId Id, IReadOnlyList<FixedFile> Files, IReadOnlyList<TargetId> Targets, CopyOptions Options) : ICommand;

/// <summary>
/// Empieza una tirada de ficheros con su sitio ya decidido (lo de «No caben» o fallido que vuelve, un clon): se miran otra
/// vez en el origen y se planifican como cualquier otra, detrás de las tiradas de antes.
/// </summary>
internal sealed record FixedToPlan(JobId Id, IReadOnlyList<TargetId> Targets, IReadOnlyList<FixedFile> Files, CopyOptions Options) : IFact;

/// <summary>
/// A una tirada que mueve no le queda nada por copiar: falta saber qué orígenes se quitaron. Termina con
/// <c>MovesSettled</c>.
/// </summary>
/// <param name="Closing">El motor se cierra: no se espera a lo que aún se esté quitando.</param>
internal sealed record JobRanOut(JobId Id, bool Closing) : IFact;

/// <summary>La tirada terminó: todo lo suyo acabó de una forma u otra.</summary>
internal sealed record JobEnded(JobId Id, JobResult Result) : IFact;

/// <summary>Cómo va una tirada; null si ya terminó (o no existe).</summary>
internal sealed record GetJobProgress(JobId Id) : IRequest<JobDraft?>;

/// <summary>Quien sepa algo de lo que esa tirada tiene en curso lo pone en <paramref name="Draft"/>.</summary>
internal sealed record JobPhotoTaken(JobId Id, JobDraft Draft) : IFact;

/// <summary>El progreso de una tirada, mientras se recoge.</summary>
internal sealed class JobDraft(int files, long bytes, int filesSettled, long bytesSettled, bool isPlanned)
{
    public long Writing { get; set; }

    public JobProgress Build() => new(files, bytes, filesSettled, bytesSettled, Writing, isPlanned, IsFinished: false);
}
