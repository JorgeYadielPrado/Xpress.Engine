using System.Threading.Channels;
using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Targets;

namespace Xpress.Engine.Copy.Features.Move;

/// <summary>
/// Lleva la E/S de mover (<see cref="SourceRemover"/>): unos pocos orígenes a la vez y con plazo
/// (<paramref name="limit"/>). Contesta siempre. Lo que no se puede comprobar no se quita.
/// </summary>
internal sealed class MoveWorker(ProbeKit kit, SourceRemover sources, IVolumes volumes, TimeSpan limit, CancellationToken closing)
{
    private const int _atOnce = 4;

    private readonly Channel<Func<Task>> _queue = Channel.CreateUnbounded<Func<Task>>();

    public void Register(Routes routes)
    {
        routes.Effect<VerifyMoved>(verify => _queue.Writer.TryWrite(() => VerifyAsync(verify)));
        routes.Effect<RemoveSource>(remove => _queue.Writer.TryWrite(() => RemoveAsync(remove)));
        for (var i = 0; i < _atOnce; i++)
        {
            kit.Work.Track(RunAsync());
        }
    }

    private async Task RunAsync()
    {
        await Task.Yield();   // fuera del hilo del coordinador
        try
        {
            await foreach (var next in _queue.Reader.ReadAllAsync(closing).ConfigureAwait(false))
            {
                await next().ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (closing.IsCancellationRequested)
        {
            return;   // el motor se cierra: lo que no se quitó se queda
        }
    }

    private async Task VerifyAsync(VerifyMoved verify)
    {
        var (answered, keep) = await kit.TryAsync(() => new Answer(sources.Check(verify.Source)),
            DeviceTimeLimit.LimitFor(limit, verify.Source.Length * verify.Source.Destinations.Count)).ConfigureAwait(false);
        // Sin respuesta, o con un error de disco: no se sabe, se queda.
        kit.Inbox.Post(new MovedVerified(verify.Entry, answered && keep is not null ? keep.Keep : ReasonCode.MoveIncomplete));
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _volumes = new(Paths.Comparer);

    /// <summary>Los destinos que están en ese disco.</summary>
    private async Task<IReadOnlyCollection<TargetId>> OnDiskAsync(string volume)
    {
        var roots = await kit.Inbox.AskAsync(new GetFolders()).ConfigureAwait(false);
        return (await kit.TryAsync(() => roots.Where(r => Paths.Comparer.Equals(_volumes.GetOrAdd(r.Root, volumes.RootOf), volume)).Select(r => r.Target).ToList())
            .ConfigureAwait(false)).Value ?? [];
    }

    private sealed record Answer(ReasonCode? Keep, string? Detail = null);

    private async Task RemoveAsync(RemoveSource remove)
    {
        if (closing.IsCancellationRequested)
        {
            kit.Inbox.Post(new SourceRemovalDone(remove.Entry, ReasonCode.EngineClosed, null));
            return;
        }
        // Si en ese disco además se está copiando, espera: es un momento.
        using var stopped = await kit.Pause.StopAsync(await OnDiskAsync(remove.Source.Volume).ConfigureAwait(false)).ConfigureAwait(false);
        var recycle = remove.Options.Removal == SourceRemoval.Recycle;
        var (answered, done) = await kit.TryAsync(() =>
        {
            var (keep, detail) = sources.Remove(remove.Source, recycle, remove.Options.RemoveEmptyFolders);
            return new Answer(keep, detail);
        }, limit).ConfigureAwait(false);
        kit.Inbox.Post(!answered || done is null
            ? new SourceRemovalDone(remove.Entry, ReasonCode.RemoveFailed, null)
            : new SourceRemovalDone(remove.Entry, done.Keep, done.Detail));
    }
}
