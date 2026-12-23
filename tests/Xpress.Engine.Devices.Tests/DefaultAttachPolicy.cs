using Xpress.Engine.Copy;

namespace Xpress.Engine.Devices.Tests;

/// <summary>La política más simple: engancha todo lo que no es el disco del sistema ni un teléfono; memorias y teléfonos leen aislados.</summary>
internal sealed class DefaultAttachPolicy(ICopyEngine engine, IDeviceProvider provider) : IAttachPolicy<DeviceInfo>
{
    public IReadOnlyList<DeviceInfo> List() => provider.List();

    public string RootOf(DeviceInfo device) => device.Root;

    public bool ShouldAttach(DeviceInfo device) => !device.IsSystem && DevicePaths.IsFolder(device.Root);

    public Target Attach(DeviceInfo device)
    {
        var config = new TargetConfig
        {
            Read = device.Kind is DeviceKind.Memory or DeviceKind.Phone ? Read.Isolated() : Read.Shared(),
        };
        var target = engine.AddTarget(device.Root, config, device.Identity);
        target.Labels = new Dictionary<string, string> { ["name"] = device.Label ?? device.Root };
        return target;
    }
}
