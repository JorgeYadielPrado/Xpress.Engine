using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Jobs;


namespace Xpress.Engine.Copy.Features.Planning;

/// <summary>Lo que dio un recorrido.</summary>
internal sealed record Scanned(IReadOnlyList<ScannedFile> Files, IReadOnlyList<ScanFailure> Failures, IReadOnlyList<ScannedFolder> Folders);

/// <summary>
/// Recorre lo tirado y mira qué hay ya en los destinos. Solo lee. Lo usan la planificación (en su cola) y la
/// vista previa.
/// </summary>
internal sealed class SourceScanner(IVolumes volumes, IDevices devices, IFileFilter filter, MomentaryPause pause, TimeProvider time)
{
    /// <summary>Cada cuánto se apunta que un celular sigue contestando.</summary>
    private static readonly TimeSpan _beat = TimeSpan.FromMilliseconds(100);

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
        // De un celular, quien lo pide ya dice cómo es: preguntarle por miles, uno a uno, tardaría más que copiarlos.
        var (seen, failed) = file.Known is not null && DevicePath.IsAddress(file.Source) ? (null, null) : Look(file.Source, progress);
        stop.ThrowIfCancellationRequested();
        if (seen is { IsFolder: false, File: var there })
        {
            return new SourceFile(file.Source, there.Length, there.LastWriteUtc ?? default, volumes.RootOf(file.Source));
        }

        if (file.Known is { } known)
        {
            return new SourceFile(file.Source, known.Length, known.LastWriteUtc, known.Volume ?? volumes.RootOf(file.Source));
        }

        progress.Failures.Enqueue(failed ?? new ScanFailure(file.Source, ReasonCode.SourceMissing, null));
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
        var (seen, failed) = Look(thrown, progress);
        var volume = volumes.RootOf(thrown);
        stop.ThrowIfCancellationRequested();
        if (seen is not { } what)
        {
            var isAway = failed is null && IsAway(volume);
            stop.ThrowIfCancellationRequested();
            progress.Failures.Enqueue(failed ?? (isAway && !devices.ComesBack(volume) ? new ScanFailure(thrown, ReasonCode.SourceDisconnected, null)
                : new ScanFailure(thrown, ReasonCode.SourceMissing, null, isAway ? volume : null)));
            progress.Done[thrown] = true;
            return;
        }
        var isFolder = what.IsFolder;
        List<ScanFailure> unread = [];
        try
        {
            List<SourceFile> found = [.. Expand(thrown, what, volume, scan.Strict, progress, (path, why) => unread.Add(new ScanFailure(path, ReasonCode.Other, why.Message))).Where(s => !progress.Before.Contains(s.FullPath))];
            if (unread.Count > 0 && IsAway(volume))
            {
                Wait();   // no es que no se deje leer: se lo llevaron a mitad
                return;
            }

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
        catch (ReasonException e) when (IsSilent(e))
        {
            stop.ThrowIfCancellationRequested();
            if (IsAwaited(e, volume))
            {
                Wait();
                return;
            }

            progress.Silent[DevicePath.LineOf(thrown)!] = e.Code;
            progress.Failures.Enqueue(new ScanFailure(thrown, e.Code, null));
            progress.Done[thrown] = true;
            return;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            stop.ThrowIfCancellationRequested();
            if (devices.ComesBack(volume) && IsAway(volume))
            {
                Wait();
                return;
            }

            progress.Failures.Enqueue(new ScanFailure(thrown, ReasonCode.Other, e.Message));   // hay algo que no se pudo ver
        }
        unread.ForEach(progress.Failures.Enqueue);
        if (isFolder)
        {
            progress.Folders.Enqueue(new ScannedFolder(thrown, volume));
        }

        progress.Done[thrown] = true;

        // Se recorre entero cuando vuelva.
        void Wait()
        {
            stop.ThrowIfCancellationRequested();
            progress.Failures.Enqueue(new ScanFailure(thrown, ReasonCode.SourceMissing, null, volume));
            progress.Done[thrown] = true;
        }
    }

    private bool IsAway(string volume) => !devices.At(volume).Presence.RootExists(volume);

    /// <summary>Por dónde se ordena lo tirado: una carpeta, por lo que lleva dentro.</summary>
    private string PlaceOf(string thrown, ScanProgress progress)
    {
        progress.Path = thrown;
        progress.Beat();
        return Look(thrown, progress).Seen is { IsFolder: true } ? DevicePath.Join(thrown, "") : thrown;
    }

    /// <summary>Qué es algo que se quiere copiar o, si es de un celular que no contesta, por qué no se sabe.</summary>
    private (SourceSeen? Seen, ScanFailure? Failed) Look(string path, ScanProgress progress)
    {
        var phone = DevicePath.LineOf(path);
        if (phone is not null && progress.Silent.TryGetValue(phone, out var before))
        {
            return (null, new ScanFailure(path, before, null));
        }

        try
        {
            using var alive = Alive(path, progress);
            return (devices.At(path).Reader.Look(path), null);
        }
        catch (ReasonException e) when (IsAwaited(e, volumes.RootOf(path)))
        {
            return (null, new ScanFailure(path, ReasonCode.SourceMissing, null, volumes.RootOf(path)));
        }
        catch (ReasonException e) when (phone is not null && IsSilent(e))
        {
            progress.Silent[phone] = e.Code;
            return (null, new ScanFailure(path, e.Code, null));
        }
        catch (Exception e) when (phone is not null && e is IOException or UnauthorizedAccessException)
        {
            return (null, new ScanFailure(path, ReasonCode.Other, e.Message));
        }
    }

    /// <summary>No está, pero va a volver: se recorre entero entonces.</summary>
    private bool IsAwaited(ReasonException e, string volume) => e.Code == ReasonCode.SourceDisconnected && devices.ComesBack(volume);

    private static bool IsSilent(ReasonException e) => e.Code is ReasonCode.DeviceBusy or ReasonCode.SourceDisconnected;

    /// <summary>
    /// Mientras se le pregunta a un celular, se avanza: con miles de fotos tarda en decir qué tiene, y ya lleva él la cuenta de si se colgó.
    /// </summary>
    private ITimer? Alive(string path, ScanProgress progress) => DevicePath.IsAddress(path) ? time.CreateTimer(_ => progress.Beat(), null, _beat, _beat) : null;

    /// <summary>Los ficheros de lo tirado en orden natural, sin parciales ni marcas del motor. En una carpeta, los que deja el filtro.</summary>
    private IEnumerable<SourceFile> Expand(string thrown, SourceSeen what, string volume, bool strict, ScanProgress progress, Action<string, Exception> unread)
    {
        if (!what.IsFolder)
        {
            if (!Paths.IsEngineFile(thrown))
            {
                yield return new SourceFile(thrown, what.File.Length, what.File.LastWriteUtc ?? default, volume);
            }

            yield break;
        }
        using var alive = Alive(thrown, progress);
        var found = devices.At(thrown).Reader.Files(thrown, strict ? TreeLook.EverythingOrFail : TreeLook.Everything, filter, unread)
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
