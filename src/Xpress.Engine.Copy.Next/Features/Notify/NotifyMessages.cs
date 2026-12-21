using Xpress.Engine.Copy.Next.Core;

namespace Xpress.Engine.Copy.Next.Features.Notify;

/// <summary>
/// Los eventos de una tirada van a este destino. La fachada lo manda antes de <c>StartJob</c>, así que
/// la tirada nunca tiene un evento sin dueño.
/// </summary>
internal sealed record WatchJob(JobId Job, JobSink Sink) : ICommand;

/// <summary>Esa tirada no llegó a empezar (no había nada que copiar): ya no se le entrega nada.</summary>
internal sealed record UnwatchJob(JobId Job) : ICommand;
