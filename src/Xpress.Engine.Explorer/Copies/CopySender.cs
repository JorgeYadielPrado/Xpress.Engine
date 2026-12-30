using System.Collections.Concurrent;
using Xpress.Engine.Copy;
using Xpress.Engine.Explorer.Changes;
using Xpress.Engine.Explorer.Devices;

namespace Xpress.Engine.Explorer.Copies;

/// <summary>Le da al motor lo que hay que copiar, cada fichero con su sitio, y apunta cómo acaba cada uno.</summary>
/// <param name="targetFor">Cómo se copia a un disco que aún no es un destino.</param>
internal sealed class CopySender(CopyEngine engine, Func<string, TargetConfig> targetFor)
{
    private readonly ConcurrentDictionary<string, ITargetDriver> _drivers = new(Paths.Comparer);

    /// <summary>Con quién se copia, a él y desde él, en un aparato que no es una carpeta de este equipo.</summary>
    public void Connect(string root, ITargetDriver driver)
    {
        _drivers[FilePath.Full(root)] = driver;
        engine.Connect(driver);
    }

    /// <summary>Termina cuando todo acabó; al cancelar, cuando ya paró de verdad.</summary>
    public async Task SendAsync(IReadOnlyList<(Item Item, string To)> files, bool move, Tally tally, CancellationToken cancel)
    {
        if (files.Count == 0)
        {
            return;
        }

        var targets = new Dictionary<string, (CopyTarget Target, string Root)>(Paths.Comparer);   // por carpeta: hay muchos ficheros en pocas
        List<PlacedFile> placed = [];
        foreach (var (item, to) in files)
        {
            var folder = FilePath.Parent(to)!;
            if (!targets.TryGetValue(folder, out var at))
            {
                targets[folder] = at = await TargetOfAsync(folder).ConfigureAwait(false);
            }

            placed.Add(new PlacedFile(item.Path, at.Target, FilePath.Below(at.Root, to), item.Length, item.LastWriteUtc));
        }
        cancel.ThrowIfCancellationRequested();
        // Se pidió reemplazar: solo se salta lo que tiene la misma hora exacta. Con margen, dos versiones guardadas casi a la vez pasarían por la misma.
        var job = engine.CopyFiles(placed, new CopyOptions { IdenticalTolerance = TimeSpan.Zero, Move = move ? new MoveOptions { RemoveEmptyFolders = false } : null });
        tally.Follow(async () => (await job.ProgressAsync().ConfigureAwait(false)).Writing);
        using var stop = cancel.Register(job.Cancel);
        await foreach (var happened in job.ReadEventsAsync(CancellationToken.None).ConfigureAwait(false))
        {
            await NoteAsync(happened, tally, id => targets.Values.First(t => t.Target.Id == id).Root).ConfigureAwait(false);
        }
    }

    private async Task NoteAsync(CopyEvent happened, Tally tally, Func<TargetId, string> rootOf)
    {
        switch (happened)
        {
            case FileCompleted e:
                tally.Done(e.Transfer.Length);
                break;
            case FileSkipped { Code: ReasonCode.AlreadyThere }:
                tally.Gone();
                break;   // ya estaba igual
            case FileSkipped e:
                tally.Failed(e.Transfer.SourcePath, e.Reason, files: 1);
                break;
            case FileFailed e:
                tally.Failed(e.Transfer.SourcePath, e.Reason, files: 1);
                break;
            case ItemFailed e:
                tally.Failed(e.Path, e.Reason, files: 1);
                break;
            case FilesNoRoom e:
                tally.Failed(rootOf(e.TargetId), await engine.DescribeAsync(e).ConfigureAwait(false), e.Files);
                break;
            case FilesLeftOut e:
                tally.Failed(rootOf(e.TargetId), await engine.DescribeAsync(e).ConfigureAwait(false), e.Files);
                break;
            case SourceKept { Code: ReasonCode.MoveCancelled }:
                break;   // se queda porque se canceló
            case SourceKept e:
                tally.Kept(e.Path, e.Reason);
                break;
        }
    }

    /// <summary>El destino al que toca esa carpeta: el suyo si lo hay (el más cercano) o, si no, el disco entero.</summary>
    private async Task<(CopyTarget, string)> TargetOfAsync(string folder)
    {
        var near = (await engine.SnapshotAsync().ConfigureAwait(false)).Targets.Where(t => t.IsConnected && FilePath.IsIn(t.Root, folder)).MaxBy(t => t.Root.Length);
        if (near is not null)
        {
            return (engine.Target(near.Id), near.Root);
        }

        if (_drivers.FirstOrDefault(d => FilePath.IsIn(d.Key, folder)) is { Value: { } driver } own)
        {
            return (await engine.AddTargetAsync(driver, targetFor(own.Key)).ConfigureAwait(false), own.Key);
        }

        if (DevicePath.IsAddress(folder))
        {
            throw Texts.Error(m => new InvalidOperationException(m), TextKey.CannotWrite);
        }

        var root = engine.VolumeOf(folder);
        return (await engine.AddTargetAsync(root, targetFor(root)).ConfigureAwait(false), root);
    }
}
