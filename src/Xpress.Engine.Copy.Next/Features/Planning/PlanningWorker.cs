using Xpress.Engine.Copy.Next.Core;

namespace Xpress.Engine.Copy.Next.Features.Planning;

/// <summary>
/// Recorre lo tirado y mira qué hay ya en los destinos. Corre fuera del coordinador y contesta con
/// <see cref="SourcesScanned"/>; pase lo que pase contesta, para que la tirada pueda terminar.
/// </summary>
internal sealed class PlanningWorker(IInbox inbox, BackgroundWork work, IVolumes volumes, CancellationToken closing)
{
    private static readonly EnumerationOptions AllFiles = new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = true,
        AttributesToSkip = 0,
    };

    public void Register(Routes routes) => routes.Effect<ScanSources>(scan => work.Track(ScanAsync(scan)));

    private async Task ScanAsync(ScanSources scan)
    {
        await Task.Yield();   // fuera del hilo del coordinador
        SourcesScanned result;
        try
        {
            result = Scan(scan);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            result = new SourcesScanned(scan.Job, scan.Scan, [], [.. scan.Paths.Select(p => new ScanFailure(p, ReasonCode.Other, e.Message))]);
        }
        catch (OperationCanceledException)
        {
            return;   // el motor se cierra: él termina la tirada
        }
        inbox.Post(result);
    }

    private SourcesScanned Scan(ScanSources scan)
    {
        var files = new List<ScannedFile>();
        var failures = new List<ScanFailure>();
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
            }
        }
        return new SourcesScanned(scan.Job, scan.Scan, files, failures);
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
        foreach (var (_, file) in found) yield return Look(file, volume);
    }

    private static SourceFile Look(FileInfo file, string volume) => new(file.FullName, file.Length, file.LastWriteTimeUtc, volume);

    private static Placement Place(ScanTarget target, ScanSources scan, string volume, string thrown, bool isFolder, SourceFile source)
    {
        var relative = StructureRules.Relative(target.Structure, scan.OnlyFiles, volume, thrown, isFolder, source.FullPath);
        var destination = Path.Combine(target.Root, relative);
        Stamp? existing = null;
        if (scan.LookAtTargets)
        {
            var there = new FileInfo(destination);
            if (there.Exists) existing = new Stamp(there.Length, there.LastWriteTimeUtc);
        }
        return new Placement(target.Id, relative, destination, existing);
    }
}
