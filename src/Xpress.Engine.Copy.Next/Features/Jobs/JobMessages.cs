using Xpress.Engine.Copy.Next.Core;

namespace Xpress.Engine.Copy.Next.Features.Jobs;

/// <summary>
/// Empieza una tirada: unas rutas hacia unos destinos. La fachada ya validó la petición y creó su
/// id; el comando solo encola, nunca espera.
/// </summary>
internal sealed record StartJob(JobId Id, IReadOnlyList<string> Paths, IReadOnlyList<TargetId> Targets, CopyOptions Options) : ICommand;

/// <summary>Cierra lo que quede abierto al cerrar el motor: toda tirada termina.</summary>
internal sealed record CloseJobs : IRequest<int>;

/// <summary>Hay una tirada nueva que planificar.</summary>
internal sealed record JobOpened(JobId Id, IReadOnlyList<string> Paths, IReadOnlyList<TargetId> Targets, CopyOptions Options) : IFact;

/// <summary>La tirada terminó: todo lo suyo acabó de una forma u otra.</summary>
internal sealed record JobEnded(JobId Id, JobResult Result) : IFact;
