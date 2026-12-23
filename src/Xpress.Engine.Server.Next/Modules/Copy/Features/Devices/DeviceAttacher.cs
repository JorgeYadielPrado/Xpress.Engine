using Xpress.Engine.Copy.Next;
using Xpress.Engine.Devices;
using Xpress.Engine.Explorer;
using Xpress.Engine.Server.Next.Modules.Copy.Shared;
using Xpress.Engine.Server.Next.Modules.Copy.Shared.Devices;
using Xpress.Engine.Server.Next.Modules.Copy.Shared.Settings;
using DeviceKind = Xpress.Engine.Devices.DeviceKind;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Devices;

/// <summary>
/// Hace destino a cada dispositivo visible que aparece. Uno que vuelve se registra otra vez y el motor lo reconoce. Cada uno va
/// por su cuenta: el que no contesta no retiene a los demás.
/// </summary>
internal sealed class DeviceAttacher(CopyEngine engine, SeenDevices seen, SettingsStore settings, DeviceSource source, FileExplorer explorer)
{
    /// <summary>Lo más que se espera en una vuelta a los que tardan.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(1);

    private readonly Dictionary<string, Task> _going = new(StringComparer.OrdinalIgnoreCase);
    // Los que no valen hasta que los quiten y los pongan, o se cambie algo de ellos.
    private readonly HashSet<string> _refused = new(StringComparer.OrdinalIgnoreCase);

    public async Task AttachAsync(IReadOnlyList<Device> devices)
    {
        lock (_refused) _refused.IntersectWith(devices.Select(d => d.Info.Root));
        foreach (var done in _going.Where(g => g.Value.IsCompleted).Select(g => g.Key).ToList()) _going.Remove(done);
        var targets = (await engine.SnapshotAsync()).Targets.Where(t => t.IsConnected).ToList();
        foreach (var device in devices)
            if (device.Visible && !IsRefused(device) && !_going.ContainsKey(device.Info.Root) && !targets.Exists(t => device.Holds(t.Root)))
                _going[device.Info.Root] = Task.Run(() => TryAttachAsync(device));
        await Task.WhenAll(_going.Values).WaitAsync(Patience).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    /// <summary>Cambió algo de él: se prueba otra vez.</summary>
    public void Retry(Device device)
    {
        lock (_refused) _refused.Remove(device.Info.Root);
        seen.Problem(device.Info.Root, null);
    }

    private bool IsRefused(Device device)
    {
        lock (_refused) return _refused.Contains(device.Info.Root);
    }

    private async Task TryAttachAsync(Device device)
    {
        try
        {
            await AttachAsync(device);
            seen.Problem(device.Info.Root, null);
        }
        catch (Exception e)
        {
            seen.Problem(device.Info.Root, e);
            if (WillRetry(device, e)) return;
            lock (_refused) _refused.Add(device.Info.Root);
        }
    }

    /// <summary>
    /// Ocupado, no deja leer su marca: darlo de alta como nuevo perdería su sesión, y se prueba otra vez. También un celular que
    /// el sistema aún lista y ya no atiende, y lo que nadie previó. Un disco que no se deja usar, no.
    /// </summary>
    private static bool WillRetry(Device device, Exception e) => !device.IsFolder || e is ReasonException or not (IOException or UnauthorizedAccessException);

    private async Task AttachAsync(Device device)
    {
        var info = device.Info;
        var isolated = device.Kind is DeviceKind.Memory or DeviceKind.Phone;
        var data = new DeviceData
        {
            Kind = isolated ? Xpress.Engine.Copy.Next.DeviceKind.Memory : Xpress.Engine.Copy.Next.DeviceKind.Disk,
            Identity = Xpress.Engine.Copy.Next.DeviceIdentity.From(info.Identity.Values),
            Label = info.Label, Model = info.Model, Format = info.FileSystem, TotalBytes = info.TotalBytes,
        };
        var config = settings.Current.ForDevice(device.Kind);
        CopyTarget target;
        if (device.IsFolder) target = await engine.AddTargetAsync(info.Root, config, data);
        else
        {
            var link = source.LinkTo(info.Root) ?? throw new ReasonException(ReasonCode.TargetDisconnected);
            target = await engine.AddTargetAsync(link.Driver, config with { WriteMode = WriteMode.Buffered }, data);
            explorer.Connect(info.Root, link.Files, link.Driver);
        }
        target.SetLabels(DeviceLabels.Of(device));
        if (device.Alias is { } alias) target.SetAlias(alias);
        await explorer.SetAheadAsync(info.Root, device.ReadsAhead);
    }
}
