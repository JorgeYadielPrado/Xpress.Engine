using Xpress.Engine.Copy.Next.Features.Notify;

namespace Xpress.Engine.Copy.Next;

/// <summary>Una tirada: lo que se pidió copiar de una vez. Termina siempre, también al cerrar el motor.</summary>
internal sealed class CopyJob
{
    private readonly JobSink _sink;

    internal CopyJob(JobId id, JobSink sink)
    {
        Id = id;
        _sink = sink;
    }

    public JobId Id { get; }

    /// <summary>Termina cuando todo lo de la tirada acabó, con el recuento.</summary>
    public Task<JobResult> Completion => _sink.Completion;

    /// <summary>Los eventos de la tirada desde que se creó; termina con <see cref="JobFinished"/>.</summary>
    public IAsyncEnumerable<CopyEvent> ReadEventsAsync(CancellationToken cancellationToken = default) =>
        _sink.Events.ReadAllAsync(cancellationToken);
}
