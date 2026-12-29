using Microsoft.Win32.SafeHandles;

namespace Xpress.Engine.Copy;

/// <summary>Leer ficheros de un disco.</summary>
internal sealed class DiskReader(DiskFiles files, DiskTree tree) : IDeviceReader
{
    public SourceSeen? Look(string path) => files.FolderExists(path) ? new SourceSeen(true) : files.Look(path) is { } file ? new SourceSeen(false, file) : null;

    public IEnumerable<FoundFile> Files(string folder, TreeLook look, IFileFilter filter, Action<string, Exception> unread) =>
        tree.Files(folder, look, filter, unread);

    public IOpenFile Open(string path) =>
        new OpenFile(files, path, File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, FileOptions.SequentialScan));

    private sealed class OpenFile(DiskFiles files, string path, SafeFileHandle handle) : IOpenFile
    {
        public FileSeen Look() => files.Look(path) ?? throw new FileNotFoundException(null, path);

        public ValueTask<int> ReadAsync(Memory<byte> into, long offset, CancellationToken cancel) => RandomAccess.ReadAsync(handle, into, offset, cancel);

        public void Dispose() => handle.Dispose();
    }
}
