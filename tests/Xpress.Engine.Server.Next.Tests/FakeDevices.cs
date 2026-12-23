using Xpress.Engine.Devices;
using Xpress.Engine.Server.Next.Modules.Copy.Shared.Devices;
using OldIdentity = Xpress.Engine.Copy.DeviceIdentity;

namespace Xpress.Engine.Server.Next.Tests;

/// <summary>Dispositivos de mentira: carpetas temporales que se enchufan y se quitan.</summary>
internal sealed class FakeDevices : IDeviceProvider
{
    private volatile IReadOnlyList<DeviceInfo> _all = [];

    public DeviceSource Source => new(List, _ => null);

    public IReadOnlyList<DeviceInfo> List() => _all;

    public FakeDevices Plug(string root, DeviceKind kind = DeviceKind.Memory, string? label = null, bool system = false)
    {
        _all = [.. _all, new DeviceInfo(Path.GetFileName(root), root, label, kind, DeviceBus.Usb, true, system, "exFAT", 1000, 500, null, OldIdentity.Of(("VolumeSerial", Path.GetFileName(root))))];
        return this;
    }

    public void Unplug(string root) => _all = [.. _all.Where(d => d.Root != root)];
}
