using Xpress.Engine.Copy;

namespace Xpress.Engine.Devices.Platforms;

/// <summary>
/// Windows: los volúmenes con letra y los que no la tienen. El tipo sale del bus del disco físico, sin WMI: así todas las particiones de un disco
/// interno son internas, tengan el tamaño que tengan.
/// </summary>
internal sealed class WindowsDeviceProvider : VolumeProvider
{
    private readonly LetterlessVolumes _letterless = new(TimeProvider.System);

    // El tipo de unidad lo dice Windows sin preguntar al disco.
    protected override IEnumerable<string> Mounted()
    {
        if (!OperatingSystem.IsWindows())
        {
            return [];
        }

        // Los volúmenes, antes que las letras: a uno que se la den en medio se le ve con ella.
        var volumes = WindowsVolumes.All();
        List<string> letters = [.. DriveInfo.GetDrives().Where(d => d.DriveType is DriveType.Fixed or DriveType.Removable or DriveType.Network).Select(d => d.RootDirectory.FullName)];
        if (volumes.Any(v => v.Letter is null))
        {
            // Con otra pregunta: la de arriba a veces no la dice.
            Dictionary<string, string> named = new(StringComparer.OrdinalIgnoreCase);
            foreach (var letter in letters)
            {
                if (WindowsVolumes.NameOf(letter) is { } name)
                {
                    named[name] = letter;
                }
            }

            volumes = [.. volumes.Select(v => v with { Letter = v.Letter ?? named.GetValueOrDefault(v.Name) })];
        }

        return _letterless.Roots(letters, volumes);
    }

    // Los de letra los eligió el usuario; de los demás, fuera los de Windows (arranque, recuperación).
    protected override bool IsForFiles(string root) =>
        !OperatingSystem.IsWindows() || !IsLetterless(root) || PartitionRules.IsForFiles(WindowsVolumes.Partition(root));

    private static bool IsLetterless(string root) => root.StartsWith(@"\\?\", StringComparison.Ordinal);

    protected override DeviceInfo? Describe(string root, string format, long total)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        var isSystem = string.Equals(root, Path.GetPathRoot(Environment.SystemDirectory), StringComparison.OrdinalIgnoreCase);
        var name = IsLetterless(root) ? root : WindowsVolumes.NameOf(root);
        var (label, serial) = WindowsVolumes.Describe(root);
        var type = WindowsVolumes.TypeOf(root);

        if (type == DriveType.Network)
        {
            var share = WindowsVolumes.ShareOf(root) is { } address ? $"share:{ShareAddress.KeyOf(address)}" : null;
            return new DeviceInfo(share ?? NoId, root, label, DeviceKind.Network, DeviceBus.Network, false, false, format, total, 0, null,
                DeviceIdentity.Of(("VolumeSerial", serial)));
        }

        var disk = WindowsVolumes.DiskOf(root);
        var bus = BusOf(disk?.Bus);
        var removable = type == DriveType.Removable || disk?.IsRemovable == true;
        var kind = isSystem ? DeviceKind.Boot
            : type == DriveType.Removable ? DeviceKind.Memory
            : bus switch
            {
                DeviceBus.SdCard => DeviceKind.Memory,
                DeviceBus.Usb or DeviceBus.FireWire => VolumeRules.PortableKind(removable, total),
                DeviceBus.Virtual => DeviceKind.External,
                _ => DeviceKind.Internal,   // SATA, NVMe, SAS, RAID, SCSI, ATA, Storage Spaces
            };
        return new DeviceInfo(name ?? serial ?? NoId, root, label, kind, bus, removable, isSystem, format, total, 0, disk?.Model,
            DeviceIdentity.Of(("VolumeGuid", name), ("VolumeSerial", serial), ("DiskSerial", disk?.Serial)));
    }

    // STORAGE_BUS_TYPE
    private static DeviceBus BusOf(int? value) => value switch
    {
        1 => DeviceBus.Scsi,
        2 or 3 => DeviceBus.Ata,
        4 => DeviceBus.FireWire,
        7 => DeviceBus.Usb,
        8 => DeviceBus.Raid,
        10 => DeviceBus.Sas,
        11 => DeviceBus.Sata,
        12 or 13 => DeviceBus.SdCard,
        14 or 15 => DeviceBus.Virtual,
        16 => DeviceBus.Spaces,
        17 => DeviceBus.Nvme,
        _ => DeviceBus.Unknown,
    };
}
