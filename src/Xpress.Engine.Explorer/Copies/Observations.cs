using System.Collections.Concurrent;
using System.Threading.Channels;
using Xpress.Engine.Copy;
using Xpress.Engine.Explorer.Devices;
using Xpress.Engine.Observer;

namespace Xpress.Engine.Explorer.Copies;

/// <summary>
/// Qué se observa por si lo cambia otro programa: los destinos del motor, enteros, para que sus cuentas digan lo que hay; y las carpetas abiertas en
/// un panel. Nunca lo que se mira en modo virtual, ni un celular.
/// </summary>
internal sealed class Observations : IAsyncDisposable
{
    private static readonly TimeSpan _startLimit = TimeSpan.FromMilliseconds(300);

    private readonly CopyEngine _engine;
    private readonly DeviceTable _devices;
    private readonly DiskObserver _observer;
    private readonly Channel<bool> _asked = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
    private readonly Task _working;
    // Los que ya se escuchan y de los que se olvidó lo que se sabía de antes: hasta entonces, eso puede ser viejo.
    private readonly ConcurrentDictionary<Observation, bool> _upToDate = [];
    private volatile IReadOnlyDictionary<TargetId, Observation> _targets = new Dictionary<TargetId, Observation>();

    public Observations(CopyEngine engine, DeviceTable devices, DiskObserver observer)
    {
        (_engine, _devices, _observer) = (engine, devices, observer);
        _working = Task.Run(WorkAsync);
        LookAgain();
    }

    /// <summary>Pudo haber destinos nuevos, o haberse ido alguno. No espera.</summary>
    public void LookAgain() => _asked.Writer.TryWrite(true);

    /// <summary>Si de esa carpeta se cuenta todo lo que pasa: entonces lo que se sabe de ella vale.</summary>
    public bool Covers(string folder) => _targets.Values.Any(o => o.IsListening && _upToDate.ContainsKey(o) && FilePath.IsIn(o.Folder, folder));

    /// <summary>Observa una carpeta que se va a abrir, hasta que se cierre. Null si no se puede o ya se observa con todo su disco.</summary>
    public async Task<IDisposable?> OpenAsync(string folder)
    {
        LookAgain();
        if (!CanObserve(folder) || Covers(folder))
        {
            return null;
        }

        var observation = _observer.Observe(folder, deep: false);
        // Primero se escucha y después se lee: así no se escapa nada. Pero abrir una carpeta no espera a un disco lento.
        var started = observation.Started;
        if (await Task.WhenAny(started, Task.Delay(_startLimit, TimeProvider.System)).ConfigureAwait(false) != started)
        {
            _ = LateAsync(observation);
        }

        return observation;
    }

    /// <summary>Empezó tarde: lo que pasó entre medias no se sabe.</summary>
    private async Task LateAsync(Observation observation)
    {
        if (await observation.Started.ConfigureAwait(false))
        {
            _devices.InUse(observation.Folder)?.Doubt(observation.Folder);
        }
    }

    private bool CanObserve(string folder) => !DevicePath.IsAddress(folder) && !_devices.Of(folder).View.FromMemory;

    private async Task WorkAsync()
    {
        while (await _asked.Reader.WaitToReadAsync().ConfigureAwait(false))
        {
            _asked.Reader.TryRead(out _);
            try
            {
                await FollowTargetsAsync().ConfigureAwait(false);
            }
            catch (Exception) { continue; }   // el motor o el observador se cerraban, o un disco no se dejó: se vuelve a mirar cuando algo cambie
        }
    }

    private async Task FollowTargetsAsync()
    {
        var wanted = (await _engine.SnapshotAsync().ConfigureAwait(false)).Targets.Where(t => t.IsConnected && CanObserve(t.Root)).ToDictionary(t => t.Id, t => FilePath.Full(t.Root));
        var now = new Dictionary<TargetId, Observation>();
        foreach (var (id, old) in _targets)
        {
            if (wanted.TryGetValue(id, out var root) && Paths.Comparer.Equals(root, old.Folder) && (old.IsListening || !old.Started.IsCompleted))
            {
                now[id] = old;
            }
            else
            {
                _upToDate.TryRemove(old, out _);
                old.Dispose();
            }
        }
        foreach (var (id, root) in wanted.Where(w => !now.ContainsKey(w.Key)))
        {
            // Donde no se pudo, no se insiste a cada paso: cuando vuelva a conectarse.
            if (_targets.TryGetValue(id, out var before) && before.IsRefused && Paths.Comparer.Equals(before.Folder, root))
            {
                now[id] = before;
            }
            else
            {
                now[id] = _observer.Observe(root, deep: true);
                _ = StartedAsync(id, now[id]);
            }
        }
        _targets = now;
    }

    /// <summary>Lo que se borró antes de empezar a escuchar no se contó: el motor lo mira, y lo que se sabía se vuelve a leer.</summary>
    private async Task StartedAsync(TargetId target, Observation observation)
    {
        if (!await observation.Started.ConfigureAwait(false))
        {
            return;
        }

        _devices.InUse(observation.Folder)?.Doubt(observation.Folder);
        _upToDate[observation] = true;
        try
        {
            await _engine.Target(target).RefreshAsync().ConfigureAwait(false);
        }
        catch (Exception) { return; }   // se quitó el destino o se cerró el motor entre medias
    }

    /// <summary>El observador es de quien lo creó: se cierra él.</summary>
    public async ValueTask DisposeAsync()
    {
        _asked.Writer.TryComplete();
        await _working.ConfigureAwait(false);
    }
}
