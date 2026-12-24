using Xpress.Engine.Copy;
using Xpress.Engine.Explorer.Devices;
using Xpress.Engine.Observer;

namespace Xpress.Engine.Explorer.Copies;

/// <summary>
/// Lo que cambian otros programas: lo apunta en lo que se sabe de cada disco, se lo dice a los paneles y, si era algo que el motor entregó, al motor,
/// para que deje de contarlo. El sistema avisa también de lo que hace la app: eso ya se sabe y no se mira.
/// </summary>
internal sealed class OutsideWatch : IAsyncDisposable
{
    private readonly CopyEngine _engine;
    private readonly DeviceTable _devices;
    private readonly DiskObserver _observer;
    private readonly CopyWatch _copies;
    private readonly OutsideHistory _history;
    private readonly Task _reading;

    public OutsideWatch(CopyEngine engine, DeviceTable devices, DiskObserver observer, CopyWatch copies, OutsideHistory history)
    {
        (_engine, _devices, _observer, _copies, _history) = (engine, devices, observer, copies, history);
        _reading = Task.Run(ReadAsync);
    }

    private async Task ReadAsync()
    {
        await foreach (var seen in _observer.ReadAsync().ConfigureAwait(false))
        {
            // Lo que va a la papelera del disco se fue.
            List<Change> changes = [.. seen.Select(c => c is { Kind: ChangeKind.Renamed, From: { } from } && FilePath.IsInBin(c.Path) ? new Change(c.Root, ChangeKind.Gone, from) : c)];
            // Primero lo que hizo el motor, para no tomarlo por ajeno.
            await _copies.CatchUpAsync().ConfigureAwait(false);
            await _history.NoteAsync(changes).ConfigureAwait(false);
            await NoteAsync(changes).ConfigureAwait(false);
            try
            {
                await TellEngineAsync(changes).ConfigureAwait(false);
            }
            catch (Exception) { continue; }   // el motor se cerraba, o el destino se fue: al volver se mira entero
        }
    }

    private async Task NoteAsync(IReadOnlyList<Change> changes)
    {
        foreach (var lost in changes.Where(c => c.Kind == ChangeKind.Lost))
        {
            _devices.InUse(lost.Path)?.Doubt(lost.Path);
        }

        var touched = changes.Where(c => c.Kind != ChangeKind.Lost).SelectMany(Paths)
            .Where(p => _devices.InUse(p.Path) is { } device && !device.Own.Has(p.Path, p.IsThere)).Select(p => p.Path);
        foreach (var folder in touched.Distinct(Copy.Paths.Comparer).GroupBy(p => FilePath.Parent(p) ?? p, Copy.Paths.Comparer))
        {
            if (_devices.InUse(folder.Key) is { } device)
            {
                await device.NoticeAsync(folder.Key, [.. folder]).ConfigureAwait(false);
            }
        }

        static IEnumerable<(string Path, bool IsThere)> Paths(Change change)
        {
            if (change.From is { } from)
            {
                yield return (from, false);
            }

            yield return (change.Path, change.Kind != ChangeKind.Gone);
        }
    }

    /// <summary>Solo lo que se fue o cambió de nombre: lo demás no quita nada de lo entregado.</summary>
    private async Task TellEngineAsync(IReadOnlyList<Change> changes)
    {
        List<(string Path, string? To)> left = [.. changes.Where(c => c.Kind is ChangeKind.Gone or ChangeKind.Renamed).Select(c => c.From is { } from ? (from, (string?)c.Path) : (c.Path, null))];
        if (left.Count == 0 && changes.All(c => c.Kind != ChangeKind.Lost))
        {
            return;
        }

        foreach (var target in (await _engine.SnapshotAsync().ConfigureAwait(false)).Targets.Where(t => t.IsConnected))
        {
            if (changes.Any(c => c.Kind == ChangeKind.Lost && FilePath.IsIn(c.Path, target.Root)))
            {
                await _engine.Target(target.Id).RefreshAsync().ConfigureAwait(false);
                continue;
            }
            var here = left.Where(l => FilePath.IsIn(target.Root, l.Path) && _devices.InUse(l.Path)?.Own.Has(l.Path, isThere: false) != true).ToList();
            if (here.Count == 0)
            {
                continue;
            }

            await _engine.Target(target.Id).RefreshAsync([.. here.Select(l => FilePath.Below(target.Root, l.Path))],
                [.. here.Where(l => l.To is not null && FilePath.IsIn(target.Root, l.To)).Select(l => (FilePath.Below(target.Root, l.Path), FilePath.Below(target.Root, l.To!)))]).ConfigureAwait(false);
        }
    }

    /// <summary>Cierra también el observador: es suyo desde que se le dio.</summary>
    public async ValueTask DisposeAsync()
    {
        _observer.Dispose();
        await _reading.ConfigureAwait(false);
        await _history.DisposeAsync().ConfigureAwait(false);
    }
}
