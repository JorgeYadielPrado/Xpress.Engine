namespace Xpress.Engine.Devices;

/// <summary>Lo que se decide igual en todos los sistemas sobre un volumen. Puro.</summary>
internal static class VolumeRules
{
    private const long SmallDisk = 64L * 1024 * 1024 * 1024;

    private static readonly HashSet<string> NetworkFormats = new(StringComparer.Ordinal) { "smbfs", "afpfs", "nfs", "nfs4", "webdav", "cifs", "smb3", "fuse.sshfs", "9p" };

    public static bool IsNetwork(string format) => NetworkFormats.Contains(format);

    /// <summary>
    /// Un disco USB o Thunderbolt: medio extraíble o menos de 64 GB es memoria, como en el Copier. Es el único sitio donde cuenta el tamaño: hay
    /// memorias que se presentan como disco fijo y el bus no las distingue.
    /// </summary>
    public static DeviceKind PortableKind(bool removable, long totalBytes) => removable || totalBytes < SmallDisk ? DeviceKind.Memory : DeviceKind.External;

    /// <summary>
    /// El nombre común del sistema de ficheros en todos los sistemas: «FAT32», «exFAT», «NTFS», «APFS»… (en el Mac, por ejemplo, .NET da
    /// «msdos» tanto para FAT16 como para FAT32).
    /// </summary>
    public static string FileSystemName(string raw) => raw.ToLowerInvariant() switch
    {
        "msdos" or "vfat" or "fat32" => "FAT32",
        "fat" or "fat16" => "FAT16",
        "exfat" => "exFAT",
        "ntfs" or "ntfs3" or "fuseblk" => "NTFS",
        "apfs" => "APFS",
        "hfs" => "HFS+",
        "refs" => "ReFS",
        "smbfs" or "cifs" or "smb3" => "SMB",
        _ => raw,
    };
}
