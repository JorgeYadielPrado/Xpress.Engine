using System.Collections.Concurrent;
using Xpress.Engine.Explorer.Devices;

namespace Xpress.Engine.Explorer.Views;

/// <summary>Lee por adelantado lo que diga el ajuste de cada dispositivo (<see cref="DiskView.Ahead"/>), desde que se empieza a usar.</summary>
internal sealed class AheadReader(DeviceTable devices, Learner learner) : IAsyncDisposable
{
    private readonly ConcurrentDictionary<Device, AheadRun> _runs = new();
    private volatile bool _closed;

    /// <summary>Se abrió una carpeta.</summary>
    public void Opened(Device device, string folder, IReadOnlyList<Item> inside) => Go(device, folder, inside);

    /// <summary>Se empieza a usar un dispositivo, o cambió su ajuste.</summary>
    public async Task RestartAsync(Device device)
    {
        if (_runs.TryRemove(device, out var before))
        {
            await before.StopAsync().ConfigureAwait(false);
        }

        Go(device, null, []);
    }

    public AheadState StateOf(Device device) => new(device.View.Ahead, device.Memory.Count, _runs.TryGetValue(device, out var run) ? run.Pending : 0);

    private void Go(Device device, string? folder, IReadOnlyList<Item> inside)
    {
        if (_closed || device.View.Ahead == Ahead.Off)
        {
            return;
        }
        // Dentro puede haber montado otro disco: ese, con su ajuste.
        _runs.GetOrAdd(device, d => new AheadRun(d, learner, item => devices.Of(item.Path) == d)).Go(folder, inside);
    }

    public async ValueTask DisposeAsync()
    {
        _closed = true;
        await Task.WhenAll(_runs.Values.Select(r => r.StopAsync())).ConfigureAwait(false);
    }
}
