using Xpress.Engine.Copy;
using Xpress.Engine.Devices;
using Xpress.Engine.Explorer;
using DeviceKind = Xpress.Engine.Devices.DeviceKind;

namespace Xpress.Engine.Server.Modules.Copy.Shared.Devices;

/// <summary>Un dispositivo conectado, como lo ve la app.</summary>
/// <param name="Name">Con el que se enseña: en Windows, la etiqueta y la letra, «DATOS (E:)».</param>
/// <param name="Label">Solo su etiqueta, «DATOS»; no viene si no tiene.</param>
/// <param name="Alias">El que se le puso. No se guarda aquí: lo recuerda quien lo usa, por su uuid.</param>
/// <param name="IsSystem">El del equipo.</param>
/// <param name="Target">El destino que es, si lo es.</param>
/// <param name="DetectedKind">El tipo que dice el sistema, por si se cambió.</param>
/// <param name="Visible">Es un destino en cuanto se conecta.</param>
/// <param name="CanDelete">Se puede borrar en él.</param>
/// <param name="CanMove">Se puede mover lo que hay en él, si además se puede borrar.</param>
/// <param name="ReadsAhead">Si se eligió que se lea algo de él por adelantado; no viene si es lo de su tipo.</param>
/// <param name="Ahead">Cómo va lo que se lee; no viene si aún no se ha mirado.</param>
/// <param name="Problem">Por qué no se pudo usar como destino.</param>
/// <param name="Uuid">Qué aparato es: lo lleva escrito y no cambia nunca, tampoco en otro equipo. No viene si no lo lleva.</param>
/// <param name="Volume">El número de serie de su volumen: cambia al formatearlo.</param>
/// <param name="Disk">El número de serie del aparato; no viene si no lo dice.</param>
internal sealed record DeviceView(
    string Id, string Name, string? Label, string? Alias, string Root, long TotalBytes, long FreeBytes, string Format, bool IsSystem, int? Target,
    DeviceKind Kind, DeviceKind DetectedKind, DeviceBus Bus, string? Model, bool Visible, bool CanDelete, bool CanMove, bool? ReadsAhead, DeviceView.AheadNow? Ahead, string? Problem, Guid? Uuid, string? Volume, string? Disk)
{
    /// <param name="Folders">Las carpetas que ya se conocen.</param>
    /// <param name="Pending">Las que faltan.</param>
    internal sealed record AheadNow(Ahead Depth, int Folders, int Pending);

    public static DeviceView Of(Device device, IReadOnlyList<TargetSnapshot> targets, FileExplorer explorer)
    {
        var info = device.Info;
        return new DeviceView(info.Id, device.Name, string.IsNullOrWhiteSpace(info.Label) ? null : info.Label.Trim(), device.Alias, info.Root, info.TotalBytes, info.FreeBytes, info.FileSystem, info.IsSystem,
            device.TargetIn(targets)?.Id.Value, device.Kind, info.Kind, info.Bus, info.Model, device.Visible, device.CanDelete, device.CanMove, device.ReadsAhead,
            explorer.AheadOf(info.Root) is { } ahead ? new AheadNow(ahead.Depth, ahead.Folders, ahead.Pending) : null, device.Problem, device.Uuid, VolumeIds.VolumeOf(info), VolumeIds.DiskOf(info));
    }
}
