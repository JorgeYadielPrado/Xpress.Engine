using Xpress.Engine.Copy;
using Xpress.Engine.Explorer.Devices;
using Xpress.Engine.Observer;

namespace Xpress.Engine.Explorer.Copies;

/// <summary>Le dice al motor qué anotar en su historial de lo que otros programas borran y copian en sus destinos. Lo que solo cambia de nombre no se anota.</summary>
internal sealed class OutsideHistory : IAsyncDisposable
{
    private readonly CopyEngine _engine;
    private readonly DeviceTable _devices;
    private readonly bool _deletes;
    private readonly Arrivals? _arrivals;

    public OutsideHistory(CopyEngine engine, DeviceTable devices, ExplorerOptions options)
    {
        (_engine, _devices, _deletes) = (engine, devices, options.RecordOutsideDeletes);
        _arrivals = options.RecordOutsideCopies ? new Arrivals(devices, options.OutsideCopyMinBytes, NoteArrivedAsync) : null;
    }

    /// <summary>Va antes de apuntar los cambios: de lo que ya no está, lo que ocupaba solo lo dice lo que se sabía.</summary>
    public async Task NoteAsync(IReadOnlyList<Change> changes)
    {
        try
        {
            await NoteAllAsync(changes).ConfigureAwait(false);
        }
        catch (Exception) { return; }   // el motor se cerraba: ya no hay historial donde anotar
    }

    private async Task NoteAllAsync(IReadOnlyList<Change> changes)
    {
        if (_deletes)
        {
            var gone = changes.Where(c => c.Kind == ChangeKind.Gone && IsOthers(c.Path, isThere: false)).SelectMany(c => _devices.InUse(c.Path)!.Memory.FilesAt(c.Path));
            await TellAsync([.. gone.DistinctBy(i => i.Path, Paths.Comparer)], []).ConfigureAwait(false);
        }
        if (_arrivals is null)
        {
            return;
        }

        var roots = await RootsAsync().ConfigureAwait(false);
        foreach (var change in changes)
        {
            switch (change.Kind)
            {
                case ChangeKind.Lost or ChangeKind.Gone:
                    _arrivals.Drop(change.Path);
                    break;
                case ChangeKind.Changed:
                    _arrivals.Touch(change.Path);
                    break;
                case ChangeKind.Renamed:
                    _arrivals.Rename(change.From!, change.Path);
                    break;
                case ChangeKind.Appeared when roots.Any(r => FilePath.IsIn(r.Root, change.Path)) && IsOthers(change.Path, isThere: true) && !FilePath.IsInBin(change.Path):
                    await _arrivals.AddAsync(change.Path).ConfigureAwait(false);
                    break;
            }
        }
    }

    private async Task NoteArrivedAsync(IReadOnlyList<Item> arrived)
    {
        try
        {
            await TellAsync([], arrived).ConfigureAwait(false);
        }
        catch (Exception) { return; }   // lo mismo
    }

    private bool IsOthers(string path, bool isThere) => _devices.InUse(path) is { } device && !device.Own.Has(path, isThere);

    private async Task<IReadOnlyList<TargetSnapshot>> RootsAsync() => [.. (await _engine.SnapshotAsync().ConfigureAwait(false)).Targets.Where(t => t.IsConnected)];

    private async Task TellAsync(IReadOnlyList<Item> gone, IReadOnlyList<Item> arrived)
    {
        if (gone.Count + arrived.Count == 0)
        {
            return;
        }

        foreach (var target in await RootsAsync().ConfigureAwait(false))
        {
            var (left, came) = (In(gone), In(arrived));
            if (left.Count + came.Count > 0)
            {
                _engine.Target(target.Id).NoteOutside(left, came);
            }

            List<SyncFile> In(IReadOnlyList<Item> items) => [.. items.Where(i => FilePath.IsIn(target.Root, i.Path)).Select(i => new SyncFile(FilePath.Below(target.Root, i.Path), i.Length))];
        }
    }

    public ValueTask DisposeAsync() => _arrivals?.DisposeAsync() ?? ValueTask.CompletedTask;
}
