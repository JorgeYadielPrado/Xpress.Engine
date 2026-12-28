using Xpress.Engine.Copy;

namespace Xpress.Engine.Devices.Platforms;

/// <summary>Linux: el tipo sale de <c>/sys/block</c> (removable y la ruta del bus) y la etiqueta de <c>/dev/disk/by-label</c>.</summary>
internal sealed class LinuxDeviceProvider : VolumeProvider
{
    protected override IEnumerable<string> Mounted() => Listed(LinuxMounts.Read());

    // Partes del sistema que nunca son un disco para copiar, aunque tengan su propia partición.
    // /home cuenta solo él mismo (la partición de las casas): lo montado dentro es del usuario.
    private static readonly string[] _systemMounts = ["/boot", "/efi", "/usr", "/var", "/opt", "/tmp", "/snap", "/proc", "/sys", "/dev", "/run"];

    /// <summary>
    /// Qué montajes de <c>/proc/self/mounts</c> son dispositivos: «/», cada disco real (<c>/dev/…</c>,
    /// sin imágenes <c>loop</c>) esté donde esté montado y cada recurso de red. Fuera, las partes del
    /// sistema (<c>/boot</c>, <c>/var</c>, la partición <c>/home</c>…, salvo <c>/run/media</c>). Un disco montado
    /// varias veces (bind, contenedores) sale una sola vez, por su primer montaje.
    /// </summary>
    internal static IEnumerable<string> Listed(IEnumerable<LinuxMount> mounts)
    {
        var sources = new HashSet<string>(StringComparer.Ordinal);
        foreach (var mount in mounts)
        {
            // «/» siempre: es el disco del sistema, venga de donde venga (overlay en un contenedor).
            if (mount.Target == "/")
            {
                sources.Add(mount.Source);
                yield return mount.Target;
                continue;
            }
            if (IsSystemMount(mount.Target) || !VolumeRules.IsNetwork(mount.Format) && !mount.IsDisk)
            {
                continue;
            }

            if (sources.Add(mount.Source))
            {
                yield return mount.Target;
            }
        }
    }

    private static bool IsSystemMount(string mount)
    {
        if (mount == "/home")
        {
            return true;
        }

        if (mount.StartsWith("/run/media/", StringComparison.Ordinal))
        {
            return false;
        }

        foreach (var system in _systemMounts)
        {
            if (mount == system || mount.StartsWith(system + "/", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    protected override DeviceInfo? Describe(string root, string format, long total)
    {
        var isSystem = root == "/";
        var mount = LinuxMounts.At(root);
        if (VolumeRules.IsNetwork(format) || new DriveInfo(root).DriveType == DriveType.Network)
        {
            return Share(root, format, total, mount?.Source);
        }

        var device = mount is { IsDisk: true } ? mount.Value.Source : null;   // /dev/sdb1
        var name = device is null ? null : Path.GetFileName(Resolve(device));
        var disk = name is null ? null : WholeDisk(name);   // sdb
        var sysPath = disk is null ? "" : Resolve($"/sys/block/{disk}");
        var removable = disk is not null && Read($"/sys/block/{disk}/removable") == "1";

        var bus = disk is null ? DeviceBus.Unknown
            : sysPath.Contains("/usb", StringComparison.Ordinal) ? DeviceBus.Usb
            : disk.StartsWith("nvme", StringComparison.Ordinal) ? DeviceBus.Nvme
            : disk.StartsWith("mmcblk", StringComparison.Ordinal) ? DeviceBus.SdCard
            : disk.StartsWith("md", StringComparison.Ordinal) ? DeviceBus.Raid
            : sysPath.Contains("/sas", StringComparison.Ordinal) || sysPath.Contains("end_device", StringComparison.Ordinal) ? DeviceBus.Sas
            : sysPath.Contains("/ata", StringComparison.Ordinal) ? DeviceBus.Sata
            : sysPath.Contains("/virtio", StringComparison.Ordinal) ? DeviceBus.Virtual
            : DeviceBus.Unknown;
        var kind = isSystem ? DeviceKind.Boot
            : bus == DeviceBus.SdCard ? DeviceKind.Memory
            : bus is DeviceBus.Usb or DeviceBus.Thunderbolt || removable ? VolumeRules.PortableKind(removable, total)
            : DeviceKind.Internal;

        var uuid = name is null ? null : LinkTo("/dev/disk/by-uuid", name);
        var label = (name is null ? null : LinkTo("/dev/disk/by-label", name)?.Replace("\\x20", " ")) ?? (isSystem ? null : Path.GetFileName(root));
        var model = disk is null ? null : Read($"/sys/block/{disk}/device/model");
        return new DeviceInfo(uuid ?? (isSystem ? root : NoId), root, label, kind, bus, removable, isSystem, format, total, 0, model,
            DeviceIdentity.Of(("VolumeUUID", uuid)));
    }

    // sdb1 → sdb; nvme0n1p1 → nvme0n1. La partición tiene el disco como carpeta padre en /sys/class/block.
    private static string? WholeDisk(string name)
    {
        var path = Resolve($"/sys/class/block/{name}");
        if (!Directory.Exists(path))
        {
            return null;
        }

        return File.Exists(Path.Combine(path, "partition")) ? Path.GetFileName(Path.GetDirectoryName(path)) : name;
    }

    private static string? LinkTo(string folder, string name)
    {
        try
        {
            foreach (var link in Directory.EnumerateFileSystemEntries(folder))
            {
                if (Path.GetFileName(Resolve(link)) == name)
                {
                    return Path.GetFileName(link);
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return null;
    }

    private static string Resolve(string path)
    {
        try
        {
            return new FileInfo(path).ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? path;
        }
        catch (IOException) { return path; }
    }

    private static string? Read(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path).Trim() : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}
