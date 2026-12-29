namespace Xpress.Engine.Index.Reading;

/// <summary>Si una carpeta no se pudo leer por culpa del disco. Sin permiso, o porque ya no está, no lo es.</summary>
internal static class DiskFault
{
    private const int _windows = unchecked((int)0x80070000);

    /// <summary>ERROR_CRC, SECTOR_NOT_FOUND, READ_FAULT, DEVICE_HARDWARE_ERROR, IO_DEVICE, FILE_CORRUPT y DISK_CORRUPT.</summary>
    private static readonly int[] _onWindows = [23, 27, 30, 483, 1117, 1392, 1393];

    /// <summary>EIO en los dos; EBADMSG y EUCLEAN, los de un sistema de ficheros roto en Linux.</summary>
    private static readonly int[] _onUnix = OperatingSystem.IsLinux() ? [5, 74, 117] : [5];

    public static bool IsSaidBy(Exception error) => error is IOException && (OperatingSystem.IsWindows()
        ? _onWindows.Contains(error.HResult ^ _windows)
        : _onUnix.Contains(error.HResult));
}
