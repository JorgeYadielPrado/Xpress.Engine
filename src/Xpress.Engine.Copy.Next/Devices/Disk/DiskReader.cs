using Microsoft.Win32.SafeHandles;

namespace Xpress.Engine.Copy.Next;

/// <summary>Leer ficheros de un disco.</summary>
internal sealed class DiskReader : IDeviceReader
{
    public IOpenFile Open(string path) =>
        new OpenFile(File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, FileOptions.SequentialScan));

    private sealed class OpenFile(SafeFileHandle handle) : IOpenFile
    {
        public ValueTask<int> ReadAsync(Memory<byte> into, long offset, CancellationToken cancel) => RandomAccess.ReadAsync(handle, into, offset, cancel);

        public void Dispose() => handle.Dispose();
    }
}
