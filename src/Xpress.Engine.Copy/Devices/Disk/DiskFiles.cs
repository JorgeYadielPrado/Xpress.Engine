using Xpress.Engine.Copy.Platforms;

namespace Xpress.Engine.Copy;

/// <summary>Mirar ficheros de un disco.</summary>
internal sealed class DiskFiles(IDiskFiles system) : IDeviceFiles
{
    public FileSeen? Look(string path)
    {
        var file = new FileInfo(path);
        return file.Exists ? new FileSeen(file.Length, file.LastWriteTimeUtc) : null;
    }

    public bool MayBeThere(string path)
    {
        try
        {
            return !File.GetAttributes(path).HasFlag(FileAttributes.Directory);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return false; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
    }

    public bool FolderExists(string path) => Directory.Exists(path);

    public void Secure(string path) => system.Secure(path);

    /// <summary>
    /// Con uno abierto en exclusiva, abrir el mismo fichero otra vez falla. Si no se puede ni leer, se da por que lo es: ante
    /// la duda, el origen se queda.
    /// </summary>
    public bool IsAlso(string path, string other)
    {
        using var only = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.None);
        try
        {
            using var second = File.OpenHandle(other, FileMode.Open, FileAccess.Read, FileShare.Read);
            return false;
        }
        catch (IOException)
        {
            return true;
        }
    }
}
