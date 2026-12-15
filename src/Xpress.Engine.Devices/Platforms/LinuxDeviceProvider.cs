using Xpress.Engine.Copy;

namespace Xpress.Engine.Devices.Platforms;

/// <summary>Linux: el tipo sale de <c>/sys/block</c> (removable y la ruta del bus) y la etiqueta de <c>/dev/disk/by-label</c>.</summary>
internal sealed class LinuxDeviceProvider : CachingProvider
{
    protected override IEnumerable<(DriveInfo, string)> Mounted()
    {
        HashSet<string> listed;
        try { listed = ListedMounts(File.ReadLines("/proc/self/mounts")).ToHashSet(StringComparer.Ordinal); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { yield break; }
        foreach (var drive in ReadyDrives())
        {
            var root = drive.RootDirectory.FullName;
            if (listed.Contains(root == "/" ? root : Path.TrimEndingDirectorySeparator(root))) yield return (drive, root);
        }
    }

    // Partes del sistema que nunca son un disco para copiar, aunque tengan su propia partición.
    // /home cuenta solo él mismo (la partición de las casas): lo montado dentro es del usuario.
    private static readonly string[] SystemMounts = ["/boot", "/efi", "/usr", "/var", "/opt", "/tmp", "/snap", "/proc", "/sys", "/dev", "/run"];

    /// <summary>
    /// Qué montajes de <c>/proc/self/mounts</c> son dispositivos: «/», cada disco real (<c>/dev/…</c>,
    /// sin imágenes <c>loop</c>) esté donde esté montado y cada recurso de red. Fuera, las partes del
    /// sistema (<c>/boot</c>, <c>/var</c>, la partición <c>/home</c>…, salvo <c>/run/media</c>). Un disco montado
    /// varias veces (bind, contenedores) sale una sola vez, por su primer montaje.
    /// </summary>
    internal static IEnumerable<string> ListedMounts(IEnumerable<string> mountsLines)
    {
        var sources = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in mountsLines)
        {
            var parts = line.Split(' ');
            if (parts.Length < 3) continue;
            var source = Unescape(parts[0]);
            var mount = Unescape(parts[1]);
            var format = parts[2];
            // «/» siempre: es el disco del sistema, venga de donde venga (overlay en un contenedor).
            if (mount == "/")
            {
                sources.Add(source);
                yield return mount;
                continue;
            }
            if (IsSystemMount(mount)) continue;
            var network = DeviceProvider.NetworkFormats.Contains(format);
            var disk = source.StartsWith("/dev/", StringComparison.Ordinal) && !source.StartsWith("/dev/loop", StringComparison.Ordinal);
            if (!network && !disk) continue;
            if (!sources.Add(source)) continue;
            yield return mount;
        }
    }

    private static bool IsSystemMount(string mount)
    {
        if (mount == "/home") return true;
        if (mount.StartsWith("/run/media/", StringComparison.Ordinal)) return false;
        foreach (var system in SystemMounts)
            if (mount == system || mount.StartsWith(system + "/", StringComparison.Ordinal)) return true;
        return false;
    }

    private static string Unescape(string s) =>
        s.Replace("\\040", " ", StringComparison.Ordinal).Replace("\\011", "\t", StringComparison.Ordinal);

    protected override DeviceInfo? Describe(DriveInfo drive, string root, string format, long total)
    {
        var isSystem = root == "/";
        if (DeviceProvider.NetworkFormats.Contains(format) || drive.DriveType == DriveType.Network)
            return new DeviceInfo(root, root, Path.GetFileName(root), DeviceKind.Network, DeviceBus.Network, false, false, format, total, 0, null, DeviceProvider.NetworkIdentity(root));

        var device = DeviceOf(root);   // /dev/sdb1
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
            : bus is DeviceBus.Usb or DeviceBus.Thunderbolt || removable ? DeviceProvider.PortableKind(removable, total)
            : DeviceKind.Internal;

        var uuid = name is null ? null : LinkTo("/dev/disk/by-uuid", name);
        var label = (name is null ? null : LinkTo("/dev/disk/by-label", name)?.Replace("\\x20", " ")) ?? (isSystem ? null : Path.GetFileName(root));
        var model = disk is null ? null : Read($"/sys/block/{disk}/device/model");
        return new DeviceInfo(uuid ?? root, root, label, kind, bus, removable, isSystem, format, total, 0, model,
            DeviceIdentity.Of(("VolumeUUID", uuid)));
    }

    private static string? DeviceOf(string root)
    {
        try
        {
            foreach (var line in File.ReadLines("/proc/self/mounts"))
            {
                var parts = line.Split(' ');
                var mount = parts.Length > 2 ? Unescape(parts[1]) : "";
                if (mount == root || (mount.Length > 1 && mount == root.TrimEnd('/')))
                    return parts[0].StartsWith("/dev/", StringComparison.Ordinal) ? parts[0] : null;
            }
        }
        catch (IOException) { }
        return null;
    }

    // sdb1 → sdb; nvme0n1p1 → nvme0n1. La partición tiene el disco como carpeta padre en /sys/class/block.
    private static string? WholeDisk(string name)
    {
        var path = Resolve($"/sys/class/block/{name}");
        if (!Directory.Exists(path)) return null;
        return File.Exists(Path.Combine(path, "partition")) ? Path.GetFileName(Path.GetDirectoryName(path)) : name;
    }

    private static string? LinkTo(string folder, string name)
    {
        try
        {
            foreach (var link in Directory.EnumerateFileSystemEntries(folder))
                if (Path.GetFileName(Resolve(link)) == name) return Path.GetFileName(link);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return null;
    }

    private static string Resolve(string path)
    {
        try { return new FileInfo(path).ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? path; }
        catch (IOException) { return path; }
    }

    private static string? Read(string path)
    {
        try { return File.Exists(path) ? File.ReadAllText(path).Trim() : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}
