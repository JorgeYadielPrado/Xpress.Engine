using System.IO.Enumeration;

namespace Xpress.Engine.Copy;

/// <summary>
/// La fecha de un fichero. Un disco dañado puede decir una imposible, que .NET no sabe representar: entonces no tiene, y todo lo demás
/// de él sigue valiendo.
/// </summary>
internal static class FileDates
{
    public static DateTime? Of(FileSystemInfo file)
    {
        try
        {
            return file.LastWriteTimeUtc;
        }
        catch (ArgumentOutOfRangeException) { return null; }
    }

    public static DateTime? Of(ref FileSystemEntry entry)
    {
        try
        {
            return entry.LastWriteTimeUtc.UtcDateTime;
        }
        catch (ArgumentOutOfRangeException) { return null; }
    }
}
