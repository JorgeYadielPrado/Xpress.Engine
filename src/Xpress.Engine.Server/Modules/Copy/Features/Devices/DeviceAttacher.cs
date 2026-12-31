using Xpress.Engine.Copy;
using Xpress.Engine.Server.Modules.Copy.Shared.Devices;

namespace Xpress.Engine.Server.Modules.Copy.Features.Devices;

/// <summary>
/// Hace destino a cada dispositivo visible que aparece. Uno que vuelve se registra otra vez y el motor lo reconoce. Cada uno va
/// por su cuenta: el que no contesta no retiene a los demás.
/// </summary>
internal sealed class DeviceAttacher(CopyEngine engine, SeenDevices seen, DeviceTargets targets)
{
    /// <summary>Lo más que se espera en una vuelta a los que tardan.</summary>
    private static readonly TimeSpan _patience = TimeSpan.FromSeconds(1);

    private readonly Dictionary<string, Task> _going = new(StringComparer.OrdinalIgnoreCase);
    // Los que no valen hasta que los quiten y los pongan, o se cambie algo de ellos.
    private readonly HashSet<string> _refused = new(StringComparer.OrdinalIgnoreCase);

    public async Task AttachAsync(IReadOnlyList<Device> devices)
    {
        lock (_refused)
        {
            _refused.IntersectWith(devices.Select(d => d.Info.Root));
        }

        foreach (var done in _going.Where(g => g.Value.IsCompleted).Select(g => g.Key).ToList())
        {
            _going.Remove(done);
        }

        var now = (await engine.SnapshotAsync()).Targets;
        foreach (var device in devices)
        {
            // Lleva escrito que es él: su número de volumen, si lo formatearon, es el de ahora.
            if (device.TargetIn(now) is { IsConnected: true, Uuid: { } uuid } its && uuid == device.Uuid)
            {
                engine.Target(its.Id).SetIdentity(device.Info.Identity);
            }

            if (device.Visible && !IsRefused(device) && !_going.ContainsKey(device.Info.Root) && device.TargetIn(now) is not { IsConnected: true })
            {
                _going[device.Info.Root] = Task.Run(() => TryAttachAsync(device));
            }
        }

        await Task.WhenAll(_going.Values).WaitAsync(_patience).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    /// <summary>Cambió algo de él: se prueba otra vez.</summary>
    public void Retry(Device device)
    {
        lock (_refused)
        {
            _refused.Remove(device.Info.Root);
        }

        seen.Problem(device.Info.Root, null);
    }

    private bool IsRefused(Device device)
    {
        lock (_refused)
        {
            return _refused.Contains(device.Info.Root);
        }
    }

    private async Task TryAttachAsync(Device device)
    {
        try
        {
            await targets.AttachAsync(device);
            seen.Problem(device.Info.Root, null);
        }
        catch (Exception e)
        {
            seen.Problem(device.Info.Root, e);
            if (WillRetry(device, e))
            {
                return;
            }

            lock (_refused)
            {
                _refused.Add(device.Info.Root);
            }
        }
    }

    /// <summary>
    /// Ocupado, no deja leer su marca: darlo de alta como nuevo perdería su sesión, y se prueba otra vez. También un celular que
    /// el sistema aún lista y ya no atiende, y lo que nadie previó. Un disco que no se deja usar, no.
    /// </summary>
    private static bool WillRetry(Device device, Exception e) => !device.IsFolder || e is ReasonException or not (IOException or UnauthorizedAccessException);
}
