using Xpress.Engine.Copy;
using Xpress.Engine.Explorer.Devices;

namespace Xpress.Engine.Explorer.Copies;

/// <summary>
/// Oye lo que hace el motor y lo apunta en lo que se sabe de cada disco: lo que entrega, lo que mueve y lo que quita. Así lo copiado se ve sin
/// volver a leer, lo pidiera quien lo pidiera.
/// </summary>
internal sealed class CopyWatch : IAsyncDisposable
{
    private readonly CopyEngine _engine;
    private readonly DeviceTable _devices;
    private readonly EventFeed _events;
    private readonly SemaphoreSlim _one = new(1);
    private readonly Task _listening;
    private readonly HashSet<TargetId> _known = [];

    public CopyWatch(CopyEngine engine, DeviceTable devices)
    {
        (_engine, _devices, _events) = (engine, devices, engine.OpenEvents());
        _listening = Task.Run(ListenAsync);
    }

    /// <summary>Hay un destino nuevo, o uno que se fue o volvió.</summary>
    public Action TargetsChanged { get; set; } = () => { };

    /// <summary>Apunta todo lo que ya pasó: quien vaya a mirar de memoria lo pide antes, y ve lo último que se copió.</summary>
    public async Task CatchUpAsync()
    {
        await _one.WaitAsync().ConfigureAwait(false);
        try
        {
            // Si algo falla (el motor se cerró, un error que nadie previó) no se sabe qué quedó sin apuntar: se olvida todo y se vuelve a leer.
            try
            {
                await NoteAllAsync().ConfigureAwait(false);
            }
            catch (Exception)
            {
                foreach (var device in _devices.All)
                {
                    device.Doubt(device.Root);
                }
            }
        }
        finally
        {
            _one.Release();
        }
    }

    private async Task NoteAllAsync()
    {
        Dictionary<TargetId, string>? roots = null;
        while (_events.TryRead(out var happened))
        {
            if (happened is FileDeleted or FileMoved)
            {
                roots ??= (await _engine.SnapshotAsync().ConfigureAwait(false)).Targets.ToDictionary(t => t.Id, t => t.Root);
            }

            Note(happened, roots ?? []);
        }
    }

    private async Task ListenAsync()
    {
        while (await _events.WaitAsync().ConfigureAwait(false))
        {
            await CatchUpAsync().ConfigureAwait(false);
        }
    }

    private void Note(CopyEvent happened, Dictionary<TargetId, string> roots)
    {
        switch (happened)
        {
            case FileStarted { Transfer: var file }:
                if (_known.Add(file.TargetId))
                {
                    TargetsChanged();
                }

                _devices.InUse(file.DestinationPath)?.Own.Add(file.DestinationPath, isThere: true);
                break;
            case SessionFound or TargetReconnected:
                TargetsChanged();
                break;
            case FileCompleted { Transfer: var file }:
                if (file.LastWriteUtc is { } date)
                {
                    _devices.InUse(file.DestinationPath)?.Arrived(new Item(file.DestinationPath, false, file.Length, date, Paths.IsHiddenByName(file.DestinationPath)));
                }
                else
                {
                    Doubt(FilePath.Parent(file.DestinationPath)!);
                }

                break;
            case FileDeleted e when roots.TryGetValue(e.TargetId, out var root):
                Left(FilePath.Join(root, e.Path));
                break;
            case FileMoved e when roots.TryGetValue(e.TargetId, out var root):
                Left(FilePath.Join(root, e.From));
                var to = FilePath.Join(root, e.To);
                // Si lo movió el explorador, ya lo apuntó él.
                if (_devices.InUse(to) is { } device && !(device.Memory.TryLook(to, out var known) && known is not null))
                {
                    device.Doubt(FilePath.Parent(to)!);
                }

                break;
            case SourceRemoved e:
                Left(e.Path);
                break;
            // Se fue: lo que vuelva puede ser otro disco, o el mismo cambiado.
            case TargetDisconnected e:
                Doubt(_devices.InUse(e.Root)?.Root ?? e.Root);
                TargetsChanged();
                break;
        }
    }

    private void Left(string path) => _devices.InUse(path)?.Left(path);

    private void Doubt(string folder) => _devices.InUse(folder)?.Doubt(folder);

    public async ValueTask DisposeAsync()
    {
        _events.Dispose();
        await _listening.ConfigureAwait(false);
    }
}
