using Xpress.Engine.Copy;
using Xpress.Engine.Explorer.Devices;

namespace Xpress.Engine.Explorer.Copies;

/// <summary>
/// Lo que otro programa está copiando: aparece antes de estar entero, así que se espera a que deje de crecer. No pregunta mientras cambia: el
/// sistema avisa, y se mira una vez al quedarse quieto.
/// </summary>
internal sealed class Arrivals(DeviceTable devices, long minBytes, Func<IReadOnlyList<Item>, Task> done) : IAsyncDisposable
{
    private static readonly TimeSpan _quiet = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan _every = TimeSpan.FromMilliseconds(500);

    private readonly Lock _sync = new();
    private readonly Dictionary<string, (long Length, long Since)> _growing = new(Paths.Comparer);
    private readonly CancellationTokenSource _closing = new();
    private Task _settling = Task.CompletedTask;

    /// <summary>Apareció algo que no puso la app. De una carpeta, lo que ya tenga: puede haber llegado entera de una vez.</summary>
    public async Task AddAsync(string path)
    {
        var open = new Stack<string>([path]);
        while (open.TryPop(out var next))
        {
            if (devices.InUse(next) is not { } device)
            {
                continue;
            }

            try
            {
                if (await device.CheckAsync(next).ConfigureAwait(false) is not { } item)
                {
                    continue;
                }

                if (!item.IsFolder)
                {
                    Grow(next, item.Length);
                }
                else if (!item.IsLink)
                {
                    foreach (var inside in await device.PeekAsync(next).ConfigureAwait(false))
                    {
                        if (!IsGrowing(inside.Path))
                        {
                            open.Push(inside.Path);
                        }
                    }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }   // se fue o no se deja mirar: no se sabe que llegara
        }
    }

    /// <summary>Sigue cambiando.</summary>
    public void Touch(string path)
    {
        lock (_sync)
        {
            if (_growing.TryGetValue(path, out var seen))
            {
                _growing[path] = seen with { Since = TimeProvider.System.GetTimestamp() };
            }
        }
    }

    /// <summary>Cambió de nombre antes de acabar: muchos programas copian con otro y lo ponen al final.</summary>
    public void Rename(string from, string to)
    {
        lock (_sync)
        {
            if (_growing.Remove(from, out var seen))
            {
                _growing[to] = seen;
            }
        }
    }

    /// <summary>De ahí no se sabe nada: se fue, o se perdieron avisos.</summary>
    public void Drop(string folder)
    {
        lock (_sync)
        {
            foreach (var path in _growing.Keys.Where(p => FilePath.IsIn(folder, p)).ToList())
            {
                _growing.Remove(path);
            }
        }
    }

    private bool IsGrowing(string path)
    {
        lock (_sync)
        {
            return _growing.ContainsKey(path);
        }
    }

    private void Grow(string path, long length)
    {
        lock (_sync)
        {
            _growing[path] = (length, TimeProvider.System.GetTimestamp());
            if (_settling.IsCompleted && !_closing.IsCancellationRequested)
            {
                _settling = Task.Run(SettleAsync);
            }
        }
    }

    private async Task SettleAsync()
    {
        while (true)
        {
            await Task.Delay(_every, TimeProvider.System, _closing.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            if (_closing.IsCancellationRequested)
            {
                return;
            }

            List<(string Path, long Length)> still;
            lock (_sync)
            {
                still = [.. _growing.Where(g => TimeProvider.System.GetElapsedTime(g.Value.Since) >= _quiet).Select(g => (g.Key, g.Value.Length))];
            }

            List<Item> arrived = [];
            foreach (var (path, length) in still)
            {
                if (await SettledAsync(path, length).ConfigureAwait(false) is { } item)
                {
                    arrived.Add(item);
                }
            }

            if (arrived.Count > 0)
            {
                await done(arrived).ConfigureAwait(false);
            }

            lock (_sync)
            {
                if (_growing.Count > 0)
                {
                    continue;
                }

                _settling = Task.CompletedTask;   // con el candado: el que llegue ahora arranca otro
                return;
            }
        }
    }

    private async Task<Item?> SettledAsync(string path, long length)
    {
        var device = devices.InUse(path);
        Item? now = null;
        try
        {
            if (device is not null)
            {
                now = await device.CheckAsync(path).ConfigureAwait(false);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { now = null; }   // se fue: no se sabe si acabó
        if (now is { IsFolder: false } item && item.Length != length)
        {
            Grow(path, item.Length);
            return null;
        }
        lock (_sync)
        {
            _growing.Remove(path);
        }

        return now is { IsFolder: false } file && file.Length >= minBytes && !device!.Own.Has(path, isThere: true) ? file : null;
    }

    public async ValueTask DisposeAsync()
    {
        await _closing.CancelAsync().ConfigureAwait(false);
        Task settling;
        lock (_sync)
        {
            settling = _settling;
        }

        await settling.ConfigureAwait(false);   // se puede cerrar dos veces
    }
}
