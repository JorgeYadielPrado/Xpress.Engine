using Xpress.Engine.Copy.Platforms;

namespace Xpress.Engine.Copy;

/// <summary>Recorrer, mover y borrar en un disco.</summary>
internal sealed class DiskTree(IDiskFiles system) : IDeviceTree
{
    private const FileAttributes _notVisible = Paths.Hidden | FileAttributes.ReparsePoint;

    public IEnumerable<FoundFile> Files(string folder, TreeLook look, IFileFilter? filter = null) => Files(folder, look, filter, null);

    /// <param name="unread">A quién se le dice la carpeta que no se deja leer. Null: se salta la que no da permiso, y lo demás lanza.</param>
    public IEnumerable<FoundFile> Files(string folder, TreeLook look, IFileFilter? filter, Action<string, Exception>? unread)
    {
        if (look == TreeLook.Visible && !IsRealFolder(new DirectoryInfo(folder)))
        {
            return [];
        }

        return new FolderWalk(filter, look == TreeLook.Visible ? _notVisible : 0, IsSkipped).Files(folder);

        bool IsSkipped(string path, Exception why)
        {
            if (look == TreeLook.EverythingOrFail)
            {
                return false;
            }

            unread?.Invoke(path, why);
            return unread is not null || why is UnauthorizedAccessException;
        }
    }

    private static bool IsRealFolder(DirectoryInfo folder) => folder.Exists && !folder.Attributes.HasFlag(FileAttributes.ReparsePoint);

    public IReadOnlyList<string> Folders(string folder)
    {
        try
        {
            return Directory.GetDirectories(folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    public void Move(string from, string to)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        File.Move(from, to, overwrite: false);
    }

    public bool DeleteFile(string path, bool evenReadOnly = false)
    {
        var file = new FileInfo(path);
        if (evenReadOnly && file is { Exists: true, IsReadOnly: true })
        {
            file.IsReadOnly = false;
        }

        return system.DeleteFile(path);
    }

    public bool IsEmpty(string folder)
    {
        try
        {
            return Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    public bool DeleteIfEmpty(string folder) => IsEmpty(folder) && system.DeleteEmptyFolder(folder);

    /// <summary>De las más hondas a las de arriba. Una que no se deje borrar se queda: no es un fallo.</summary>
    public void DeleteEmptyInside(string folder, Action beat, CancellationToken stop)
    {
        var top = new DirectoryInfo(folder);
        if (!IsRealFolder(top))
        {
            return;
        }

        try
        {
            foreach (var inside in top.EnumerateDirectories("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = _notVisible }).OrderByDescending(d => d.FullName.Length).ToList())
            {
                if (stop.IsCancellationRequested)
                {
                    return;
                }

                beat();
                try
                {
                    DeleteIfEmpty(inside.FullName);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    System.Diagnostics.Trace.TraceWarning(e.Message);
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceWarning(e.Message);
        }
    }
}
