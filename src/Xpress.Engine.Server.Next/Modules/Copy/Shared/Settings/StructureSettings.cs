using Xpress.Engine.Copy.Next;
using DeviceKind = Xpress.Engine.Devices.DeviceKind;

namespace Xpress.Engine.Server.Next.Modules.Copy.Shared.Settings;

/// <summary>Qué carpetas se crean en cada tipo de destino.</summary>
/// <param name="CustomFolder">El nombre de la carpeta, donde el modo es «customFolder».</param>
/// <param name="AddDate">Con la fecha detrás.</param>
/// <param name="DisksInside">
/// Al soltar dentro de una carpeta del destino, también. Si no, como en un explorador: lo que se suelta queda en ella.
/// </param>
internal sealed record StructureSettings(
    StructureMode Disks = StructureMode.Preserve, StructureMode Memories = StructureMode.KeepFolder, StructureMode Phones = StructureMode.CustomFolder,
    string CustomFolder = "Xpress_Copy", bool AddDate = false, bool DisksInside = false, bool MemoriesInside = false, bool PhonesInside = false)
{
    /// <summary>Dónde queda lo que se tira a un destino de ese tipo; null, una carpeta que no está en ninguno conocido.</summary>
    /// <param name="into">La carpeta del destino en la que se suelta; null, no se soltó en una.</param>
    public Structure For(DeviceKind? kind, string? into)
    {
        var (mode, inside) = kind switch
        {
            DeviceKind.Memory => (Memories, MemoriesInside),
            DeviceKind.Phone => (Phones, PhonesInside),
            _ => (Disks, DisksInside),
        };
        var name = AddDate ? $"{CustomFolder} ({DateTime.Now:dd-MM-yyyy})" : CustomFolder;
        return new Structure(into is null || inside ? mode : StructureMode.NoStructure, name).Within(into);
    }

    /// <summary>Lanza si la carpeta no puede existir.</summary>
    public void Check() => Structure.Custom(CustomFolder);
}
