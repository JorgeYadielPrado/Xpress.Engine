using Xpress.Engine.Copy.Next;
using Xpress.Engine.Devices;
using Xpress.Engine.Explorer.Devices;
using Xpress.Engine.Explorer;

namespace Xpress.Engine.Server.Next.Modules.Copy.Shared.Devices;

/// <summary>De dónde salen los dispositivos: los del sistema, o los de mentira de una prueba.</summary>
/// <param name="LinkTo">Cómo se habla con uno que no es una carpeta (un celular), por su raíz.</param>
internal sealed record DeviceSource(IDeviceProvider Provider, Func<string, DeviceLink?> LinkTo)
{
    public static DeviceSource System { get; } = new(DeviceProvider.System, root => PhoneAt(DeviceProvider.Phones, root));

    public static DeviceLink? PhoneAt(MtpDeviceProvider? phones, string root) =>
        phones?.DriverFor(root) is MtpTargetDriver phone ? new DeviceLink(new OldDriver(phone), new PhoneDevice(FilePath.Full(root), phone)) : null;
}

/// <param name="Driver">Con quién se copia a él.</param>
/// <param name="Files">Con quién se mira y se cambia lo que tiene.</param>
internal sealed record DeviceLink(ITargetDriver Driver, IFileDevice Files);
