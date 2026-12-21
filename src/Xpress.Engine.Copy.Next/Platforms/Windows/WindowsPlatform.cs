using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Xpress.Engine.Copy.Next.Platforms.Windows;

/// <summary>Windows: rutas sin mayúsculas, volumen por letra o recurso de red, y RAM libre del sistema.</summary>
internal sealed class WindowsPlatform : IPlatform
{
    public StringComparer PathComparer => StringComparer.OrdinalIgnoreCase;

    public StringComparison PathComparison => StringComparison.OrdinalIgnoreCase;

    /// <summary>Windows ya frena la escritura él solo: se vuelca solo al final.</summary>
    public long FlushEvery => long.MaxValue;

    public void Flush(SafeFileHandle handle) => RandomAccess.FlushToDisk(handle);

    public string VolumeRootOf(string fullPath) => Path.GetPathRoot(fullPath) ?? fullPath;

    public long? AvailableRam()
    {
        var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        return GlobalMemoryStatusEx(ref status) ? (long)status.AvailablePhysical : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhysical;
        public ulong AvailablePhysical;
        public ulong TotalPageFile;
        public ulong AvailablePageFile;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtendedVirtual;
    }

    // DllImport y no LibraryImport: este pide una clase partial, y el motor no trocea clases.
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
}
