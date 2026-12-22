
namespace Xpress.Engine.Copy.Next.Features.Planning;

/// <summary>Lo que dio un recorrido.</summary>
internal sealed record Scanned(IReadOnlyList<ScannedFile> Files, IReadOnlyList<ScanFailure> Failures, IReadOnlyList<ScannedFolder> Folders);

/// <summary>
/// Recorre lo tirado y mira qué hay ya en los destinos. Solo lee. Lo usan la planificación (en su cola) y la
/// vista previa.
/// </summary>
internal sealed class SourceScanner(IVolumes volumes, IDevices devices, IFileFilter filter)
{
    /// <param name="batch">Cada cuántos ficheros se entrega un lote a <paramref name="flush"/> (null: todo al final).</param>
    public Scanned Scan(ScanSources scan, int? batch, Action<IReadOnlyList<ScannedFile>> flush, CancellationToken stop)
    {
        var files = new List<ScannedFile>();
        var failures = new List<ScanFailure>();
        var folders = new List<ScannedFolder>();
        foreach (var file in scan.Fixed ?? [])
        {
            stop.ThrowIfCancellationRequested();
            var seen = devices.At(file.Source).Files.Look(file.Source);
            if (seen is null && file.Known is null)
            {
                failures.Add(new ScanFailure(file.Source, ReasonCode.SourceMissing, null));
                continue;
            }
            var source = seen is { } there
                ? new SourceFile(file.Source, there.Length, there.LastWriteUtc ?? default, volumes.RootOf(file.Source))
                : new SourceFile(file.Source, file.Known!.Length, file.Known.LastWriteUtc, file.Known.Volume ?? volumes.RootOf(file.Source));
            files.Add(new ScannedFile(source, [.. scan.Targets.Where(t => file.Only?.Contains(t.Id) != false)
                .Select(t => PlaceAt(t, file.Relative, scan.LookAtTargets))]));
        }
        foreach (var thrown in scan.Paths.OrderBy(PlaceOf, NaturalOrder.Instance))   // todo lo tirado, en un solo orden
        {
            stop.ThrowIfCancellationRequested();
            var device = devices.At(thrown).Files;
            var isFolder = device.FolderExists(thrown);
            if (!isFolder && device.Look(thrown) is null)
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

    /// <summary>Por dónde se ordena lo tirado: una carpeta, por lo que lleva dentro.</summary>
    private string PlaceOf(string thrown) => devices.At(thrown).Files.FolderExists(thrown) ? DevicePath.Join(thrown, "") : thrown;

    /// <summary>Los ficheros de lo tirado en orden natural, sin parciales ni marcas del motor. En una carpeta, los que deja el filtro.</summary>
    private IEnumerable<SourceFile> Expand(string thrown, bool isFolder, string volume, bool strict)
    {
        var device = devices.At(thrown);
        if (!isFolder)
        {
            if (!Paths.IsEngineFile(thrown) && device.Files.Look(thrown) is { } seen) yield return new SourceFile(thrown, seen.Length, seen.LastWriteUtc ?? default, volume);
            yield break;
        }
        var found = (device.Tree?.Files(thrown, strict ? TreeLook.EverythingOrFail : TreeLook.Everything, filter) ?? [])
            .Where(f => !Paths.IsEngineFile(f.Path))
            .OrderBy(f => DevicePath.Relative(thrown, f.Path), NaturalOrder.Instance);
        foreach (var file in found) yield return new SourceFile(file.Path, file.Length, file.LastWriteUtc ?? default, volume, thrown);
    }

    private Placement Place(ScanTarget target, ScanSources scan, string volume, string thrown, bool isFolder, SourceFile source) =>
        PlaceAt(target, StructureRules.Relative(target.Structure, scan.OnlyFiles, volume, thrown, isFolder, source.FullPath), scan.LookAtTargets);

    private Placement PlaceAt(ScanTarget target, string relative, bool look)
    {
        var destination = DevicePath.Join(target.Root, relative);
        // Sin fecha no se sabe si es el mismo: se copia.
        Stamp? existing = look && target.Online && devices.At(destination).Files.Look(destination) is { LastWriteUtc: { } date } there ? new Stamp(there.Length, date) : null;
        return new Placement(target.Id, relative, destination, existing);
    }
}
