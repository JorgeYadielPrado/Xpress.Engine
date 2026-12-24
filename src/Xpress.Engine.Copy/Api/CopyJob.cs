using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Jobs;
using Xpress.Engine.Copy.Features.Notify;
using Xpress.Engine.Copy.Features.Transfers;

namespace Xpress.Engine.Copy;

/// <summary>Una tirada: lo que se pidió copiar de una vez. Termina siempre, también al cerrar el motor.</summary>
internal sealed class CopyJob
{
    private readonly JobSink _sink;
    private readonly IInbox _inbox;

    internal CopyJob(JobId id, JobSink sink, IInbox inbox)
    {
        Id = id;
        _sink = sink;
        _inbox = inbox;
    }

    public JobId Id { get; }

    /// <summary>Termina cuando todo lo de la tirada acabó, con el recuento.</summary>
    public Task<JobResult> Completion => _sink.Completion;

    /// <summary>Cómo va ahora, también cuando ya terminó.</summary>
    public async Task<JobProgress> ProgressAsync()
    {
        if (!Completion.IsCompleted && await _inbox.AskAsync(new GetJobProgress(Id)).ConfigureAwait(false) is { } going)
        {
            return going.Build();
        }

        var done = await Completion.ConfigureAwait(false);
        var files = done.Completed + done.Skipped + done.Failed + done.Cancelled + done.NoRoom;
        return new JobProgress(files, done.Bytes, files, done.Bytes, 0, IsPlanned: true, IsFinished: true);
    }

    /// <summary>
    /// Añade rutas a la tirada mientras copia: se planifican y copian como las primeras, a los mismos
    /// destinos y con las mismas opciones. Una tirada terminada no se reabre: falla.
    /// </summary>
    public async Task AddAsync(IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (paths.Count == 0)
        {
            throw Texts.Error(m => new ArgumentException(m, nameof(paths)), TextKey.NothingToCopy);
        }

        var full = paths.Select(p => Path.GetFullPath(Path.TrimEndingDirectorySeparator(p))).ToList();
        if (!await _inbox.AskAsync(new AddToJob(Id, full)).ConfigureAwait(false))
        {
            throw Texts.Error(m => new InvalidOperationException(m), TextKey.JobFinished);
        }
    }

    /// <summary>Cancela todo lo que queda de la tirada en todos sus destinos, también lo que aún se planifique.</summary>
    public void Cancel() => _inbox.Post(new CancelJob(Id));

    /// <summary>Los eventos de la tirada desde que se creó; termina con <see cref="JobFinished"/>.</summary>
    public IAsyncEnumerable<CopyEvent> ReadEventsAsync(CancellationToken cancellationToken = default) =>
        _sink.Events.ReadAllAsync(cancellationToken);
}
