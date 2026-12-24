using System.Globalization;
using System.Threading.Channels;
using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Jobs;

namespace Xpress.Engine.Copy.Features.Planning;

/// <summary>
/// Recorre lo tirado y mira qué hay ya en los destinos, fuera del coordinador. Las tiradas esperan en una
/// cola (un <see cref="Channel{T}"/>) y un solo lector las resuelve de una en una, en el orden en que se
/// tiraron: tirar nunca bloquea, y lo tirado después nunca se cuela delante. Contesta con
/// <see cref="SourcesScanned"/> (por lotes si <paramref name="batch"/> lo pide); pase lo que pase contesta,
/// para que la tirada pueda terminar. Un disco que no contesta en <paramref name="limit"/> no la deja esperando, ni a ella ni a las
/// que vienen detrás: lo suyo se da por no recorrido y se sigue.
/// </summary>
internal sealed class PlanningWorker(ProbeKit kit, SourceScanner scanner, int? batch, TimeSpan limit, CancellationToken closing)
{
    private readonly Channel<ScanSources> _queue = Channel.CreateUnbounded<ScanSources>(new UnboundedChannelOptions { SingleReader = true });

    public void Register(Routes routes)
    {
        routes.Effect<ScanSources>(scan => _queue.Writer.TryWrite(scan));
        kit.Work.Track(RunAsync());
    }

    private async Task RunAsync()
    {
        await Task.Yield();   // fuera del hilo del coordinador
        try
        {
            await foreach (var scan in _queue.Reader.ReadAllAsync(closing).ConfigureAwait(false))
            {
                await RunAsync(scan).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (closing.IsCancellationRequested)
        {
            return;   // el motor se cierra: él termina las tiradas
        }
    }

    private async Task RunAsync(ScanSources scan)
    {
        var failures = new List<ScanFailure>();
        var folders = new List<ScannedFolder>();
        var files = new List<ScannedFile>();
        void Send(IReadOnlyList<ScannedFile> seen) => kit.Inbox.Post(new SourcesScanned(scan.Job, scan.Scan, seen, [], Last: false));
        var left = scan;
        var before = new HashSet<string>(Paths.Comparer);
        while (true)
        {
            var progress = new ScanProgress { Before = before };
            bool answered;
            try
            {
                answered = await ScanAsync(left, progress, found => files.AddRange(found), Send).ConfigureAwait(false);
            }
            catch (Exception e) when (!closing.IsCancellationRequested)
            {
                // Lo ya entregado en lotes se queda; lo tirado se da por no recorrido.
                kit.Inbox.Post(new SourcesScanned(scan.Job, scan.Scan, [], [.. Thrown(left).Select(p => new ScanFailure(p, ReasonCode.Other, e.Message))]));
                return;
            }
            failures.AddRange(progress.Failures);
            folders.AddRange(progress.Folders);
            if (answered)
            {
                break;
            }

            files.AddRange(SourceScanner.Take(progress));
            before = [.. before, .. progress.SeenHere];
            left = Without(left, progress, failures);
        }
        kit.Inbox.Post(new SourcesScanned(scan.Job, scan.Scan, files, failures, Folders: folders));
    }

    /// <summary>Recorre mientras avance. Contesta false si un disco dejó de contestar.</summary>
    private async Task<bool> ScanAsync(ScanSources scan, ScanProgress progress, Action<IReadOnlyList<ScannedFile>> done, Action<IReadOnlyList<ScannedFile>> send)
    {
        using var quit = CancellationTokenSource.CreateLinkedTokenSource(closing);
        var token = quit.Token;
        var running = Task.Run(() => scanner.ScanAsync(scan, scan.Strict ? null : batch, send, token, progress), token);
        while (true)
        {
            var before = progress.Beats;
            try
            {
                done((await running.WaitAsync(limit, kit.Time, closing).ConfigureAwait(false)).Files);
                return true;
            }
            catch (TimeoutException)
            {
                if (progress.Beats != before)
                {
                    continue;   // tarda, pero avanza
                }

                await quit.CancelAsync().ConfigureAwait(false);
                progress.Stopped?.Dispose();   // no va a soltarlos él
                kit.Abandoned.Track(running);
                return false;
            }
        }
    }

    private static IEnumerable<string> Thrown(ScanSources scan) => scan.Paths.Concat((scan.Fixed ?? []).Select(f => f.Source));

    /// <summary>
    /// Lo que queda por recorrer sin el que no contesta. Si era un destino, se sigue sin mirar qué tiene ya. Si era el origen, sin lo
    /// que se tiró de ese disco: preguntarle uno a uno sería esperar lo mismo cada vez.
    /// </summary>
    private ScanSources Without(ScanSources scan, ScanProgress progress, List<ScanFailure> failures)
    {
        var done = progress.Done.Keys.ToHashSet(Paths.Comparer);
        List<string> paths = [.. scan.Paths.Where(p => !done.Contains(p))];
        List<FixedFile> items = [.. (scan.Fixed ?? []).Where(f => !done.Contains(f.Source))];
        if (progress.Asking is ScanTarget hung)
        {
            return scan with { Paths = paths, Fixed = items, Targets = [.. scan.Targets.Select(t => t.Id == hung.Id ? t with { Online = false } : t)] };
        }

        var volume = scanner.VolumeOf(progress.Path!);
        bool Hangs(string path) => Paths.Comparer.Equals(path, progress.Path) || Paths.Comparer.Equals(scanner.VolumeOf(path), volume);
        failures.AddRange(paths.Concat(items.Select(f => f.Source)).Where(Hangs)
            .Select(p => new ScanFailure(p, ReasonCode.Stalled, limit.TotalSeconds.ToString("0.#", CultureInfo.InvariantCulture))));
        return scan with { Paths = [.. paths.Where(p => !Hangs(p))], Fixed = [.. items.Where(f => !Hangs(f.Source))] };
    }
}
