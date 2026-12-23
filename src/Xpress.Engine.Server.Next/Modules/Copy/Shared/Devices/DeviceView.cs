using Xpress.Engine.Copy.Next;
using Xpress.Engine.Devices;
using DeviceKind = Xpress.Engine.Devices.DeviceKind;

namespace Xpress.Engine.Server.Next.Modules.Copy.Shared.Devices;

/// <summary>Un dispositivo conectado, como lo ve la app.</summary>
/// <param name="Name">El que le pone el sistema.</param>
/// <param name="Alias">El que se le puso.</param>
/// <param name="IsSystem">El del equipo.</param>
/// <param name="Target">El destino que es, si lo es.</param>
/// <param name="DetectedKind">El tipo que dice el sistema, por si se cambió.</param>
/// <param name="Visible">Es un destino en cuanto se conecta.</param>
/// <param name="CanDelete">Se puede borrar en él.</param>
/// <param name="Problem">Por qué no se pudo usar como destino.</param>
internal sealed record DeviceView(
    string Id, string Name, string? Alias, string Root, long TotalBytes, long FreeBytes, string Format, bool IsSystem, int? Target,
    DeviceKind Kind, DeviceKind DetectedKind, DeviceBus Bus, string? Model, bool Visible, bool CanDelete, string? Problem)
{
    public static DeviceView Of(Device device, IReadOnlyList<TargetSnapshot> targets)
    {
        var (info, inside) = (device.Info, targets.Where(t => device.Holds(t.Root)).ToList());
        return new DeviceView(info.Id, device.Name, device.Alias, info.Root, info.TotalBytes, info.FreeBytes, info.FileSystem, info.IsSystem,
            (inside.Find(t => t.IsConnected) ?? inside.FirstOrDefault())?.Id.Value, device.Kind, info.Kind, info.Bus, info.Model, device.Visible, device.CanDelete, device.Problem);
    }
}
