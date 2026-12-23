using Xpress.Engine.Copy.Next.Platforms;

namespace Xpress.Engine.Copy.Next.Tests;

/// <summary>Discos para probar piezas sueltas.</summary>
internal static class Disks
{
    public static IDeviceProbe Presence { get; } = new SystemDevices(Platform.Current);

    public static DiskParts Parts(IDiskFiles? system = null, IIoErrors? errors = null) => new(system ?? Platform.Current, errors ?? Platform.Current, Disks.Presence);

    public static IDevice At(string root, DeviceIdentity? identity = null) =>
        new DiskDevice(root, DeviceData.Unknown with { Identity = identity ?? DeviceIdentity.Empty }, Parts());

    /// <summary>En cualquier ruta, un disco de estos.</summary>
    public static IDevices Everywhere(IDiskFiles? system = null, IIoErrors? errors = null) => new DeviceCatalog(Parts(system, errors));
}
