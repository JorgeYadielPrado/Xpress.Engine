using System.Xml.Linq;
using Xpress.Engine.Copy;

namespace Xpress.Engine.Devices.Platforms;

/// <summary>macOS: el tipo sale de <c>diskutil info -plist</c> (Internal, RemovableMedia, BusProtocol).</summary>
internal sealed class MacDeviceProvider : VolumeProvider
{
    private static readonly TimeSpan _toolLimit = TimeSpan.FromSeconds(5);

    protected override IEnumerable<string> Mounted() =>
        DriveInfo.GetDrives().Select(d => d.RootDirectory.FullName)
            .Where(root => root == "/" || (root.StartsWith("/Volumes/", StringComparison.Ordinal)
                && !root.StartsWith("/Volumes/Recovery", StringComparison.Ordinal)
                && !IsSystemAlias(root)));

    // «/Volumes/Macintosh HD» es el mismo volumen del sistema que «/».
    private static bool IsSystemAlias(string root)
    {
        try
        {
            return new DirectoryInfo(root).LinkTarget is "/";
        }
        catch (IOException) { return false; }
    }

    protected override DeviceInfo? Describe(string root, string format, long total)
    {
        var isSystem = root == "/";
        if (VolumeRules.IsNetwork(format))
        {
            return Share(root, format, total, MountSource(root));
        }

        // Sin respuesta no se adivina qué es.
        if (DiskUtil(root) is not { } info)
        {
            return null;
        }

        string? Str(string key) => info.TryGetValue(key, out var v) && v is string s && s.Length > 0 ? s : null;
        bool Flag(string key) => info.TryGetValue(key, out var v) && v is true;

        var bus = Str("BusProtocol") switch
        {
            "USB" => DeviceBus.Usb,
            "SATA" => DeviceBus.Sata,
            "PCI-Express" or "PCI" => DeviceBus.Nvme,
            "Apple Fabric" => DeviceBus.AppleFabric,
            "Thunderbolt" => DeviceBus.Thunderbolt,
            "SAS" => DeviceBus.Sas,
            "Secure Digital" => DeviceBus.SdCard,
            "FireWire" => DeviceBus.FireWire,
            "Disk Image" or "Virtual Interface" => DeviceBus.Virtual,
            _ => DeviceBus.Unknown,
        };
        var removable = Flag("RemovableMedia") || Flag("Removable");
        var kind = isSystem ? DeviceKind.Boot
            : bus == DeviceBus.SdCard ? DeviceKind.Memory
            : Flag("Internal") && !removable && bus != DeviceBus.Usb ? DeviceKind.Internal
            : bus == DeviceBus.Virtual ? DeviceKind.External
            : VolumeRules.PortableKind(removable, total);
        var uuid = Str("VolumeUUID");
        if (Str("FilesystemName") is { } fsName && fsName.StartsWith("MS-DOS ", StringComparison.Ordinal))
        {
            format = fsName["MS-DOS ".Length..];   // «MS-DOS FAT32» → «FAT32» (msdos no distingue FAT16 de FAT32)
        }

        var label = Str("VolumeName") ?? (isSystem ? null : Path.GetFileName(root));
        return new DeviceInfo(uuid ?? (isSystem ? root : NoId), root, label, kind, bus, removable, isSystem, format, total, 0, Str("MediaName"),
            DeviceIdentity.Of(("VolumeUUID", uuid), ("DiskUUID", Str("DiskUUID"))));
    }

    /// <summary>De dónde viene un montaje de red. Null si no se sabe.</summary>
    private static string? MountSource(string root)
    {
        // «//usuario@nas/Series on /Volumes/Series (smbfs, nodev, nosuid, mounted by usuario)»
        var target = $" on {Path.TrimEndingDirectorySeparator(root)} (";
        foreach (var line in SystemTool.Run("/sbin/mount", _toolLimit).Output.Split('\n'))
        {
            if (line.IndexOf(target, StringComparison.Ordinal) is var at and > 0)
            {
                return line[..at];
            }
        }

        return null;
    }

    /// <summary>Las claves simples del plist de diskutil (texto, números y verdadero/falso). Null si no contestó.</summary>
    private static Dictionary<string, object>? DiskUtil(string root)
    {
        var answer = SystemTool.Run("/usr/sbin/diskutil", _toolLimit, "info", "-plist", root);
        if (!answer.Ok || answer.Output.Length == 0)
        {
            return null;
        }

        var dict = XDocument.Parse(answer.Output).Root?.Element("dict");
        if (dict is null)
        {
            return null;
        }

        var values = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var key in dict.Elements("key"))
        {
            if (key.NextNode is not XElement value)
            {
                continue;
            }

            values[key.Value] = value.Name.LocalName switch
            {
                "true" => true,
                "false" => false,
                _ => value.Value,
            };
        }
        return values;
    }
}
