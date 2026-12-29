namespace Xpress.Engine.Explorer.Devices;

/// <summary>Lo que hace pensar que un disco está dañado: Windows lo dice al leerlo, o en una carpeta hay nombres repetidos.</summary>
internal static class DiskDamage
{
    private const int _fileCorrupt = unchecked((int)0x80070570);   // ERROR_FILE_CORRUPT
    private const int _diskCorrupt = unchecked((int)0x80070571);   // ERROR_DISK_CORRUPT

    public static bool IsSaidBy(Exception error) => error is IOException { HResult: _fileCorrupt or _diskCorrupt };
}
