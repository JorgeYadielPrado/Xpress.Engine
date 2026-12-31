using System.Collections.Concurrent;
using System.Globalization;
using Xpress.Engine.Copy.Core;

namespace Xpress.Engine.Copy.Features.Sync;

/// <summary>
/// Borra y mueve en los destinos de una tirada, a la vez en todos. Puede tardar lo que haga falta mientras
/// avance; si un disco no contesta nada en <paramref name="limit"/>, se deja ese destino (lo colgado no toca
/// nada más cuando vuelva). Contesta siempre.
/// </summary>
internal sealed class SyncWorker(ProbeKit kit, SyncDisk disk, TimeSpan limit, CancellationToken closing)
{
    private readonly ConcurrentDictionary<(long Scan, TargetId Target), CancellationTokenSource> _running = new();

    public void Register(Routes routes)
    {
        routes.Effect<SyncTargets>(sync =>
        {
            foreach (var one in sync.Targets)
            {
                _running[(sync.Scan, one.Target)] = CancellationTokenSource.CreateLinkedTokenSource(closing);
            }

            kit.Work.Track(RunAsync(sync));
        });
        routes.Effect<StopSync>(s =>
        {
            if (_running.TryGetValue((s.Scan, s.Target), out var stop))
            {
                kit.Work.Track(stop.CancelAsync());
            }
        });
    }

    private async Task RunAsync(SyncTargets sync)
    {
        using var stopped = await kit.Pause.StopAsync([.. sync.Targets.Select(t => t.Target)]).ConfigureAwait(false);
        var outcomes = await Task.WhenAll(sync.Targets.Select(t => SyncAsync(t, _running[(sync.Scan, t.Target)].Token))).ConfigureAwait(false);
        foreach (var one in sync.Targets)
        {
            _running.TryRemove((sync.Scan, one.Target), out _);
        }

        kit.Inbox.Post(new TargetsSynced(sync.Scan, outcomes));
    }

    private async Task<SyncOutcome> SyncAsync(SyncRequest request, CancellationToken stop)
    {
        var done = new SyncProgress();
        using var quit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        var token = quit.Token;
        long beats = 0;
        void Beat() => Interlocked.Increment(ref beats);
        var running = Task.Run(() =>
        {
            var (delete, move) = SyncRules.Compute(request, disk.List(request, Beat), disk.CanMove(request));
            disk.Apply(request, delete, move, done, Beat, token);
        }, CancellationToken.None);
        while (true)
        {
            var before = Interlocked.Read(ref beats);
            try
            {
                await running.WaitAsync(limit, kit.Time).ConfigureAwait(false);
                return Outcome(null, null);
            }
            catch (TimeoutException)
            {
                if (Interlocked.Read(ref beats) != before)
                {
                    continue;   // lento, pero avanza
                }

                await quit.CancelAsync().ConfigureAwait(false);
                kit.Abandoned.Track(running);
                return Outcome(ReasonCode.Stalled, limit.TotalSeconds.ToString("0.#", CultureInfo.InvariantCulture));
            }
            catch (Exception e)
            {
                if (e is not (IOException or UnauthorizedAccessException))
                {
                    kit.Work.Track(running);   // se deja constancia
                }

                return Outcome(ReasonCode.TargetUnreadable, e.Message);   // no se pudo recorrer: no se sabe qué sobra
            }
        }

        SyncOutcome Outcome(ReasonCode? refused, string? detail) => new(request.Target, [.. done.Deleted], [.. done.Moved], [.. done.Failed], refused, detail);
    }
}
