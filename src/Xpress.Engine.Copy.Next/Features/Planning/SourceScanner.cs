using Xpress.Engine.Copy.Next.Features.Jobs;

namespace Xpress.Engine.Copy.Next.Features.Planning;

/// <summary>Lo que dio un recorrido.</summary>
internal sealed record Scanned(IReadOnlyList<ScannedFile> Files, IReadOnlyList<ScanFailure> Failures, IReadOnlyList<ScannedFolder> Folders);

/// <summary>
/// Recorre lo tirado y mira qué hay ya en los destinos. Solo lee. Lo usan la planificación (en su cola) y la
/// vista previa.
/// </summary>
internal sealed class SourceScanner(IVolumes volumes)
{
    private static EnumerationOptions AllFiles(bool strict) => new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = !strict,
        AttributesToSkip = 0,
    };

    /// <param name="batch">Cada cuántos ficheros se entrega un lote a <paramref name="flush"/> (null: todo al final).</param>
    public Scanned Scan(ScanSources scan, int? batch, Action<IReadOnlyList<ScannedFile>> flush, CancellationToken stop)
    {
        var files = new List<ScannedFile>();
        var failures = new List<ScanFailure>();
        var folders = new List<ScannedFolder>();
        foreach (var file in scan.Fixed ?? [])
        {
            stop.ThrowIfCancellationRequested();
            var info = new FileInfo(file.Source);
            if (!info.Exists && file.Known is null)
            {
                failures.Add(new ScanFailure(file.Source, ReasonCode.SourceMissing, null));
                continue;
            }
            var source = info.Exists
                ? Look(info, volumes.RootOf(file.Source))
                : new SourceFile(file.Source, file.Known!.Length, file.Known.LastWriteUtc, file.Known.Volume ?? volumes.RootOf(file.Source));
            files.Add(new ScannedFile(source, [.. scan.Targets.Where(t => file.Only?.Contains(t.Id) != false)
                .Select(t => PlaceAt(t, file.Relative, scan.LookAtTargets))]));
        }
        foreach (var thrown in scan.Paths)
        {
            stop.ThrowIfCancellationRequested();
            var isFolder = Directory.Exists(thrown);
            if (!isFolder && !File.Exists(thrown))
            {
                failures.Add(new ScanFailure(thrown, ReasonCode.SourceMissing, null));
                continue;
            }
            var volume = volumes.RootOf(thrown);
            if (isFolder) folders.Add(new ScannedFolder(thrown, volume));
            try
            {
                foreach (var source in Expand(thrown, isFolder, volume, scan.Strict))
                {
                    stop.ThrowIfCancellationRequested();
                    files.Add(new ScannedFile(source, [.. scan.Targets.Select(t => Place(t, scan, volume, thrown, isFolder, source))]));
                    if (batch is not { } size || files.Count < size) continue;
                    flush(files);
                    files = [];
                }
            }
            catch (Exception e) when (scan.Strict && e is IOException or UnauthorizedAccessException)
            {
                failures.Add(new ScanFailure(thrown, ReasonCode.Other, e.Message));   // hay algo que no se pudo ver
            }
        }
        return new Scanned(files, failures, folders);
    }

    /// <summary>Los ficheros de lo tirado en orden natural, sin parciales ni marcas del motor.</summary>
    private static IEnumerable<SourceFile> Expand(string thrown, bool isFolder, string volume, bool strict)
    {
        if (!isFolder)
        {
            if (!Paths.IsEngineFile(thrown)) yield return Look(new FileInfo(thrown), volume);
            yield break;
        }
        var found = new DirectoryInfo(thrown).EnumerateFiles("*", AllFiles(strict))
            .Where(f => !Paths.IsEngineFile(f.FullName))
            .Select(f => (Relative: Path.GetRelativePath(thrown, f.FullName), File: f))
            .OrderBy(f => f.Relative, NaturalOrder.Instance);
        foreach (var (_, file) in found) yield return Look(file, volume, thrown);
    }

    private static SourceFile Look(FileInfo file, string volume, string? drop = null) =>
        new(file.FullName, file.Length, file.LastWriteTimeUtc, volume, drop);

    private static Placement Place(ScanTarget target, ScanSources scan, string volume, string thrown, bool isFolder, SourceFile source) =>
        PlaceAt(target, StructureRules.Relative(target.Structure, scan.OnlyFiles, volume, thrown, isFolder, source.FullPath), scan.LookAtTargets);

    private static Placement PlaceAt(ScanTarget target, string relative, bool look)
    {
        var destination = Path.Combine(target.Root, relative);
        Stamp? existing = null;
        if (look && target.Online)
        {
            var there = new FileInfo(destination);
            if (there.Exists) existing = new Stamp(there.Length, there.LastWriteTimeUtc);
        }
        return new Placement(target.Id, relative, destination, existing);
    }
}
