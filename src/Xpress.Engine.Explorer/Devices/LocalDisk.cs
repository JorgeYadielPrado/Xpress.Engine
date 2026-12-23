using System.IO.Enumeration;

namespace Xpress.Engine.Explorer.Devices;

/// <summary>Un volumen de este equipo: un disco, una memoria, un recurso de red montado.</summary>
internal sealed class LocalDisk(string root, IFileEditor editor) : IFileDevice
{
    public IFileEditor Editor => editor;

    public bool IsHere() => Directory.Exists(root);

    public IReadOnlyList<Item>? List(string folder)
    {
        try { return [.. Read(folder)]; }
        catch (DirectoryNotFoundException) { return null; }
    }

    public Item? Look(string path)
    {
        try
        {
            var attributes = File.GetAttributes(path);
            var isFolder = attributes.HasFlag(FileAttributes.Directory);
            var info = new FileInfo(path);
            return ToItem(path, isFolder, isFolder || !info.Exists ? 0 : info.Length, info.LastWriteTimeUtc, attributes);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return null; }
    }

    // Aunque otro lo tenga abierto para escribir: solo se mira.
    public Stream Open(string path) => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 0, FileOptions.SequentialScan);

    public Space? Space()
    {
        try
        {
            var drive = new DriveInfo(root);
            return new Space(drive.AvailableFreeSpace, drive.TotalSize);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;   // un recurso de red puede no decirlo
        }
    }

    private static FileSystemEnumerable<Item> Read(string folder) =>
        new(folder, ToItem, new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false });   // lo oculto se decide al enseñarlo

    private static Item ToItem(ref FileSystemEntry e) => ToItem(e.ToSpecifiedFullPath(), e.IsDirectory, e.IsDirectory ? 0 : e.Length, e.LastWriteTimeUtc.UtcDateTime, e.Attributes);

    private static Item ToItem(string path, bool isFolder, long length, DateTime lastWriteUtc, FileAttributes attributes) =>
        new(path, isFolder, length, lastWriteUtc, (attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0, attributes.HasFlag(FileAttributes.ReparsePoint));
}
