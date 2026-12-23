using Xpress.Engine.Copy.Next;
using Xpress.Engine.Devices;

namespace Xpress.Engine.Server.Next.Modules.Copy.Shared.Devices;

/// <summary>De dónde salen los dispositivos: los del sistema, o los de mentira de una prueba.</summary>
/// <param name="DriverFor">Cómo se habla con uno que no es una carpeta (un celular), por su raíz.</param>
internal sealed record DeviceSource(IDeviceProvider Provider, Func<string, ITargetDriver?> DriverFor)
{
    public static DeviceSource System { get; } = new(DeviceProvider.System, root => DeviceProvider.Phones?.DriverFor(root) is { } phone ? new OldDriver(phone) : null);
}
