using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Jobs;


namespace Xpress.Engine.Copy.Features.Planning;

/// <summary>Lo que dio un recorrido.</summary>
internal sealed record Scanned(IReadOnlyList<ScannedFile> Files, IReadOnlyList<ScanFailure> Failures, IReadOnlyList<ScannedFolder> Folders);

/// <summary>
/// Recorre lo tirado y mira qué hay ya en los destinos. Solo lee. Lo usan la planificación (en su cola) y la
/// vista previa.
/// </summary>
internal sealed class SourceScanner(IVolumes volumes, IDevices devices, IFileFilter filter, MomentaryPause pause)
{
    public string VolumeOf(string path) => volumes.RootOf(path);

    /// <param name="batch">Cada cuántos ficheros se entrega un lote a <paramref name="flush"/> (null: todo al final).</param>
    /// <param name="progress">Dónde se apunta lo visto; null, si nadie lo vigila.</param>
    public async Task<Scanned> ScanAsync(ScanSources scan, int? batch, Action<IReadOnlyList<ScannedFile>> flush, CancellationToken stop, ScanProgress? progress = null)
    {
        progress ??= new ScanProgress();
        if (scan.Fixed is { Count: > 0 } items)
        {
            List<(FixedFile File, SourceFile Source)> found = [];
            foreach (var file in items)
            {
                if (LookAt(file, progress, stop) is { } source)
                {
                    found.Add((file, source));
                }
            }

            await WhileStoppedAsync(scan, progress, stop, () =>
            {
                foreach (var same in found.GroupBy(f => f.Source.FullPath))
                {
                    PlaceFixed([.. same], scan, progress, stop);
                }
            }).ConfigureAwait(false);
        }
        // Todo lo tirado, en un solo orden. Una carpeta, por lo que lleva dentro.
        foreach (var thrown in scan.Paths.OrderBy(p => PlaceOf(p, progress), NaturalOrder.Instance))
        {
            await ScanPathAsync(thrown, scan, progress, stop, () =>
            {
                if (batch is { } size && progress.Files.Count >= size)
                {
                    flush(Take(progress));
                }
            }).ConfigureAwait(false);
        }
        progress.Path = null;
        return new Scanned(Take(progress), [.. progress.Failures], [.. progress.Folders]);
    }

    /// <summary>Lo visto y aún sin entregar.</summary>
    public static IReadOnlyList<ScannedFile> Take(ScanProgress progress)
    {
        var files = new List<ScannedFile>(progress.Files.Count);
        while (progress.Files.TryDequeue(out var file))
        {
            files.Add(file);
        }

        return files;
    }

    /// <summary>Null: no está, y no se sabe cómo era.</summary>
    private SourceFile? LookAt(FixedFile file, ScanProgress progress, CancellationToken stop)
    {
        progress.Start(file.Source);
        var seen = devices.At(file.Source).Files.Look(file.Source);
        stop.ThrowIfCancellationRequested();
        if (seen is { } there)
        {
            return new SourceFile(file.Source, there.Length, there.LastWriteUtc ?? default, volumes.RootOf(file.Source));
        }

        if (file.Known is { } known)
        {
            return new SourceFile(file.Source, known.Length, known.LastWriteUtc, known.Volume ?? volumes.RootOf(file.Source));
        }

        progress.Failures.Enqueue(new ScanFailure(file.Source, ReasonCode.SourceMissing, null));
        progress.Done[file.Source] = true;
        return null;
    }

    /// <summary>Todos los sitios de un mismo origen a la vez: si algo se cuelga a mitad, se repite entero o no se repite.</summary>
    private void PlaceFixed(IReadOnlyList<(FixedFile File, SourceFile Source)> same, ScanSources scan, ScanProgress progress, CancellationToken stop)
    {
        List<ScannedFile> placed = [.. same.Select(s => new ScannedFile(s.Source,
            [.. scan.Targets.Where(t => s.File.Only?.Contains(t.Id) != false).Select(t => PlaceAt(t, s.File.Relative, scan.LookAtTargets, progress))]))];
        stop.ThrowIfCancellationRequested();   // si se dejó por colgado, lo que diga ya no vale
        foreach (var file in placed)
        {
            progress.Files.Enqueue(file);
        }

        progress.Done[same[0].File.Source] = true;
    }

    /// <summary>
    /// Mira en los destinos con la escritura parada en ellos. Solo eso: recorrer el origen, que puede ser largo, va antes y no para a nadie.
    /// </summary>
    private async Task WhileStoppedAsync(ScanSources scan, ScanProgress progress, CancellationToken stop, Action look)
    {
        List<TargetId> looked = scan.LookAtTargets ? [.. scan.Targets.Where(t => t.Online).Select(t => t.Id)] : [];
        using var stopped = await pause.StopAsync(looked, progress.Beat).ConfigureAwait(false);
        progress.Stopped = stopped;
        stop.ThrowIfCancellationRequested();
        look();
    }

    private async Task ScanPathAsync(string thrown, ScanSources scan, ScanProgress progress, CancellationToken stop, Action added)
    {
        progress.Start(thrown);
        var device = devices.At(thrown).Files;
        var isFolder = device.FolderExists(thrown);
        var isThere = isFolder || device.Look(thrown) is not null;
        stop.ThrowIfCancellationRequested();
        if (!isThere)
        {
            var disk = volumes.RootOf(thrown);
            var away = devices.At(disk).Presence.RootExists(disk) ? null : disk;
            stop.ThrowIfCancellationRequested();
            progress.Failures.Enqueue(new ScanFailure(thrown, ReasonCode.SourceMissing, null, away));
            progress.Done[thrown] = true;
            return;
        }
        var volume = volumes.RootOf(thrown);
        try
        {
            List<SourceFile> found = [.. Expand(thrown, isFolder, volume, scan.Strict, progress).Where(s => !progress.Before.Contains(s.FullPath))];
            await WhileStoppedAsync(scan, progress, stop, () =>
            {
                foreach (var source in found)
                {
                    var placed = scan.Targets.Select(t => Place(t, scan, volume, thrown, isFolder, source, progress)).ToList();
                    stop.ThrowIfCancellationRequested();
                    progress.Files.Enqueue(new ScannedFile(source, placed));
                    progress.SeenHere.Enqueue(source.FullPath);
                    added();
                }
            }).ConfigureAwait(false);
        }
        catch (Exception e) when (scan.Strict && e is IOException or UnauthorizedAccessException)
        {
            stop.ThrowIfCancellationRequested();
            progress.Failures.Enqueue(new ScanFailure(thrown, ReasonCode.Other, e.Message));   // hay algo que no se pudo ver
        }
        if (isFolder)
        {
            progress.Folders.Enqueue(new ScannedFolder(thrown, volume));
        }

        progress.Done[thrown] = true;
    }

    /// <summary>Por dónde se ordena lo tirado: una carpeta, por lo que lleva dentro.</summary>
    private string PlaceOf(string thrown, ScanProgress progress)
    {
        progress.Path = thrown;
        progress.Beat();
        return devices.At(thrown).Files.FolderExists(thrown) ? DevicePath.Join(thrown, "") : thrown;
    }

    /// <summary>Los ficheros de lo tirado en orden natural, sin parciales ni marcas del motor. En una carpeta, los que deja el filtro.</summary>
    private IEnumerable<SourceFile> Expand(string thrown, bool isFolder, string volume, bool strict, ScanProgress progress)
    {
        var device = devices.At(thrown);
        if (!isFolder)
        {
            if (!Paths.IsEngineFile(thrown) && device.Files.Look(thrown) is { } seen)
            {
                yield return new SourceFile(thrown, seen.Length, seen.LastWriteUtc ?? default, volume);
            }

            yield break;
        }
        var found = (device.Tree?.Files(thrown, strict ? TreeLook.EverythingOrFail : TreeLook.Everything, filter) ?? [])
            .Where(f =>
            {
                progress.Beat();   // una carpeta enorme tarda, pero avanza
                return !Paths.IsEngineFile(f.Path);
            })
            .OrderBy(f => DevicePath.Relative(thrown, f.Path), NaturalOrder.Instance);
        foreach (var file in found)
        {
            yield return new SourceFile(file.Path, file.Length, file.LastWriteUtc ?? default, volume, thrown);
        }
    }

    private Placement Place(ScanTarget target, ScanSources scan, string volume, string thrown, bool isFolder, SourceFile source, ScanProgress progress) =>
        PlaceAt(target, StructureRules.Relative(target.Structure, scan.OnlyFiles, volume, thrown, isFolder, source.FullPath), scan.LookAtTargets, progress);

    private Placement PlaceAt(ScanTarget target, string relative, bool look, ScanProgress progress)
    {
        var destination = DevicePath.Join(target.Root, relative);
        if (!look || !target.Online)
        {
            return new Placement(target.Id, relative, destination, null);
        }

        progress.Asking = target;
        progress.Beat();
        var seen = devices.At(destination).Files.Look(destination);
        progress.Asking = null;
        // Sin fecha no se sabe si es el mismo: se copia.
        return new Placement(target.Id, relative, destination, seen is { LastWriteUtc: { } date } there ? new Stamp(there.Length, date) : null);
    }
}
