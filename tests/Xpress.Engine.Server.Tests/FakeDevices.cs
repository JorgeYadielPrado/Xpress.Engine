using Xpress.Engine.Devices;
using Xpress.Engine.Server.Modules.Copy.Shared.Devices;

namespace Xpress.Engine.Server.Tests;

/// <summary>Dispositivos de mentira: carpetas temporales que se enchufan y se quitan.</summary>
internal sealed class FakeDevices : IDeviceProvider
{
    private volatile IReadOnlyList<DeviceInfo> _all = [];

    public DeviceSource Source => new(List, _ => null);

    public IReadOnlyList<DeviceInfo> List() => _all;

    public FakeDevices Plug(string root, DeviceKind kind = DeviceKind.Memory, string? label = null, bool system = false, string? id = null, string? serial = null)
    {
        _all = [.. _all, new DeviceInfo(id ?? Path.GetFileName(root), root, label, kind, DeviceBus.Usb, true, system, "exFAT", 1000, 500, null, Xpress.Engine.Copy.DeviceIdentity.Of(("VolumeSerial", serial ?? Path.GetFileName(root))))];
        return this;
    }

    public void Unplug(string root) => _all = [.. _all.Where(d => d.Root != root)];
}
