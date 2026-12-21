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
    private static readonly EnumerationOptions AllFiles = new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = true,
        AttributesToSkip = 0,
    };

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
        var files = new List<ScannedFile>();
        var failures = new List<ScanFailure>();
        foreach (var (path, relative) in scan.Fixed ?? [])
        {
            closing.ThrowIfCancellationRequested();
            var info = new FileInfo(path);
            if (!info.Exists)
            {
                failures.Add(new ScanFailure(path, ReasonCode.SourceMissing, null));
                continue;
            }
            files.Add(new ScannedFile(Look(info, volumes.RootOf(path)), [.. scan.Targets.Select(t => PlaceAt(t, relative, scan.LookAtTargets))]));
        }
        foreach (var thrown in scan.Paths)
        {
            closing.ThrowIfCancellationRequested();
            var isFolder = Directory.Exists(thrown);
            if (!isFolder && !File.Exists(thrown))
            {
                failures.Add(new ScanFailure(thrown, ReasonCode.SourceMissing, null));
                continue;
            }
            var volume = volumes.RootOf(thrown);
            foreach (var source in Expand(thrown, isFolder, volume))
            {
                closing.ThrowIfCancellationRequested();
                var placements = scan.Targets.Select(t => Place(t, scan, volume, thrown, isFolder, source)).ToList();
                files.Add(new ScannedFile(source, placements));
                if (batch is not { } size || files.Count < size) continue;
                inbox.Post(new SourcesScanned(scan.Job, scan.Scan, files, [], Last: false));
                files = [];
            }
        }
        inbox.Post(new SourcesScanned(scan.Job, scan.Scan, files, failures));
    }

    /// <summary>Los ficheros de lo tirado en orden natural, sin parciales ni marcas del motor.</summary>
    private static IEnumerable<SourceFile> Expand(string thrown, bool isFolder, string volume)
    {
        if (!isFolder)
        {
            if (!Paths.IsEngineFile(thrown)) yield return Look(new FileInfo(thrown), volume);
            yield break;
        }
        var found = new DirectoryInfo(thrown).EnumerateFiles("*", AllFiles)
            .Where(f => !Paths.IsEngineFile(f.FullName))
            .Select(f => (Relative: Path.GetRelativePath(thrown, f.FullName), File: f))
            .OrderBy(f => f.Relative, NaturalOrder.Instance);
        foreach (var (_, file) in found) yield return Look(file, volume, thrown);
    }

    private static SourceFile Look(FileInfo file, string volume, string? drop = null) =>
        new(file.FullName, file.Length, file.LastWriteTimeUtc, volume, drop);

    private static Placement Place(ScanTarget target, ScanSources scan, string volume, string thrown, bool isFolder, SourceFile source)
    {
        var relative = StructureRules.Relative(target.Structure, scan.OnlyFiles, volume, thrown, isFolder, source.FullPath);
        return PlaceAt(target, relative, scan.LookAtTargets);
    }

    private static Placement PlaceAt(ScanTarget target, string relative, bool look)
    {
        var destination = Path.Combine(target.Root, relative);
        Stamp? existing = null;
        if (look)
        {
            var there = new FileInfo(destination);
            if (there.Exists) existing = new Stamp(there.Length, there.LastWriteTimeUtc);
        }
        return new Placement(target.Id, relative, destination, existing);
    }
}
