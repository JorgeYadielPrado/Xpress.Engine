using Xpress.Engine.Copy.Next;
using Xpress.Engine.Devices;
using Xpress.Engine.Explorer.Devices;
using Xpress.Engine.Explorer;

namespace Xpress.Engine.Server.Next.Modules.Copy.Shared.Devices;

/// <summary>De dónde salen los dispositivos: los del sistema, o los de mentira de una prueba.</summary>
/// <param name="List">Los que hay ahora.</param>
/// <param name="LinkTo">Cómo se habla con uno que no es una carpeta (un celular), por su raíz.</param>
internal sealed record DeviceSource(Func<IReadOnlyList<DeviceInfo>> List, Func<string, DeviceLink?> LinkTo)
{
    public static DeviceSource System { get; } = new(() => [.. DeviceProvider.System.List().Select(AtHome)], root => PhoneAt(DeviceProvider.Phones, root));

    public static DeviceLink? PhoneAt(MtpDeviceProvider? phones, string root) =>
        phones?.DriverFor(root) is MtpTargetDriver phone ? new DeviceLink(new OldDriver(phone), new PhoneDevice(FilePath.Full(root), phone)) : null;

    /// <summary>El del equipo, en Mac y Linux, es la carpeta del usuario: en «/» no se puede escribir.</summary>
    private static DeviceInfo AtHome(DeviceInfo device) =>
        device.IsSystem && !OperatingSystem.IsWindows() ? device with { Root = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) } : device;
}

/// <param name="Driver">Con quién se copia a él.</param>
/// <param name="Files">Con quién se mira y se cambia lo que tiene.</param>
internal sealed record DeviceLink(ITargetDriver Driver, IFileDevice Files);
