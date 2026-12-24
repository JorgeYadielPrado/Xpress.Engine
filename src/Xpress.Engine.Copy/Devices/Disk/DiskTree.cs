using System.IO.Enumeration;
using Xpress.Engine.Copy.Platforms;

namespace Xpress.Engine.Copy;

/// <summary>Recorrer, mover y borrar en un disco.</summary>
internal sealed class DiskTree(IDiskFiles system) : IDeviceTree
{
    private static EnumerationOptions Options(TreeLook look) => new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = look != TreeLook.EverythingOrFail,
        AttributesToSkip = look == TreeLook.Visible ? Paths.Hidden | FileAttributes.ReparsePoint : 0,
    };

    public IEnumerable<FoundFile> Files(string folder, TreeLook look, IFileFilter? filter = null)
    {
        var top = new DirectoryInfo(folder);
        if (look == TreeLook.Visible && !IsRealFolder(top))
        {
            return [];
        }

        return new FileSystemEnumerable<FoundFile>(folder, (ref entry) => Found((FileInfo)entry.ToFileSystemInfo()), Options(look))
        {
            ShouldIncludePredicate = (ref entry) => !entry.IsDirectory && filter?.IncludeFile(entry.ToFullPath(), entry.Attributes, entry.Length) != false,
            ShouldRecursePredicate = (ref entry) => filter?.IncludeFolder(entry.ToFullPath(), entry.Attributes) != false,
        };

        static FoundFile Found(FileInfo file) => new(file.FullName, file.Length, file.LastWriteTimeUtc);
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
            foreach (var inside in top.EnumerateDirectories("*", Options(TreeLook.Visible)).OrderByDescending(d => d.FullName.Length).ToList())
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
