using System.Threading.Channels;
using Xpress.Engine.Copy.Next.Core;

namespace Xpress.Engine.Copy.Next.Features.Planning;

/// <summary>
/// Recorre lo tirado y mira qué hay ya en los destinos, fuera del coordinador. Las tiradas esperan en una
/// cola (un <see cref="Channel{T}"/>) y un solo lector las resuelve de una en una, en el orden en que se
/// tiraron: tirar nunca bloquea, y lo tirado después nunca se cuela delante. Contesta con
/// <see cref="SourcesScanned"/> (por lotes si <paramref name="batch"/> lo pide); pase lo que pase contesta,
/// para que la tirada pueda terminar.
/// </summary>
internal sealed class PlanningWorker(IInbox inbox, BackgroundWork work, IVolumes volumes, int? batch, CancellationToken closing)
{
    private readonly SourceScanner _scanner = new(volumes);
    private readonly Channel<ScanSources> _queue = Channel.CreateUnbounded<ScanSources>(new UnboundedChannelOptions { SingleReader = true });

    public void Register(Routes routes)
    {
        routes.Effect<ScanSources>(scan => _queue.Writer.TryWrite(scan));
        work.Track(RunAsync());
    }

    private async Task RunAsync()
    {
        await Task.Yield();   // fuera del hilo del coordinador
        try
        {
            await foreach (var scan in _queue.Reader.ReadAllAsync(closing).ConfigureAwait(false))
                Run(scan);
        }
        catch (OperationCanceledException) when (closing.IsCancellationRequested)
        {
            return;   // el motor se cierra: él termina las tiradas
        }
    }

    private void Run(ScanSources scan)
    {
        try
        {
            Scan(scan);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Lo ya entregado en lotes se queda; lo tirado se da por no recorrido.
            inbox.Post(new SourcesScanned(scan.Job, scan.Scan, [], [.. scan.Paths.Concat((scan.Fixed ?? []).Select(f => f.Source)).Select(p => new ScanFailure(p, ReasonCode.Other, e.Message))]));
        }
    }

    private void Scan(ScanSources scan)
    {
        var found = _scanner.Scan(scan, scan.Strict ? null : batch,
            files => inbox.Post(new SourcesScanned(scan.Job, scan.Scan, files, [], Last: false)), closing);
        inbox.Post(new SourcesScanned(scan.Job, scan.Scan, found.Files, found.Failures, Folders: found.Folders));
    }
}
