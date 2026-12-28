using Xpress.Engine.Devices;
using DeviceKind = Xpress.Engine.Devices.DeviceKind;

namespace Xpress.Engine.Server.Modules.Copy.Shared.Devices;

/// <summary>De quién es el alias que hay guardado aquí. El id no basta: Windows da a veces el mismo a dos memorias.</summary>
internal static class AliasOwner
{
    /// <summary>Lo elegido, con ese alias y de quién es; null, sin él.</summary>
    public static DeviceChoice Give(DeviceChoice choice, DeviceInfo info, string? alias, bool isPending) => choice with
    {
        Alias = alias,
        AliasVolume = alias is null ? null : VolumeIds.VolumeOf(info),
        AliasDisk = alias is null ? null : VolumeIds.DiskOf(info),
        AliasBytes = alias is null ? null : info.TotalBytes,
        AliasMark = null,
        IsAliasPending = isPending,
    };

    public static bool IsSameVolume(DeviceInfo info, DeviceChoice chosen) => chosen.AliasVolume is { } volume && volume == VolumeIds.VolumeOf(info);

    /// <summary>
    /// El de ese alias es este, con certeza. Un disco, por su número de serie, aunque lo formateen. Una memoria, solo si además es el mismo volumen:
    /// el número puede ser el del lector, y las del mismo lote salen iguales de fábrica. Ante la duda, no es él.
    /// </summary>
    public static bool IsSure(DeviceInfo info, DeviceChoice chosen)
    {
        if (info.IsSystem || info.Kind is DeviceKind.Phone or DeviceKind.Network)
        {
            return true;   // no se cambian por otro: son siempre el de su id
        }

        var isSameDisk = chosen.AliasDisk is { } disk && disk == VolumeIds.DiskOf(info);
        return info.Kind == DeviceKind.Memory ? isSameDisk && IsSameVolume(info, chosen)
            : isSameDisk || (chosen.AliasDisk is null && IsSameVolume(info, chosen));
    }
}
