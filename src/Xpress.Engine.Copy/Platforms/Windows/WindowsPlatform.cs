using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Xpress.Engine.Copy.Platforms.Windows;

/// <summary>Windows: rutas sin mayúsculas, volumen por letra o recurso de red, y RAM libre del sistema.</summary>
internal sealed class WindowsPlatform : IPlatform
{
    public StringComparer PathComparer => StringComparer.OrdinalIgnoreCase;

    public StringComparison PathComparison => StringComparison.OrdinalIgnoreCase;

    public bool HidesByName => false;

    /// <summary>Windows ya frena la escritura él solo: se vuelca solo al final.</summary>
    public long FlushEvery => long.MaxValue;

    private const FileOptions _noBuffering = (FileOptions)0x20000000;   // FILE_FLAG_NO_BUFFERING

    /// <summary>
    /// Nace con su tamaño final (<c>SetLength</c>, como la suite). La preasignación de .NET reserva más allá del final del
    /// fichero y, si se saca una memoria FAT32 o exFAT a mitad de copia, lo deja «dañado o ilegible» hasta pasar chkdsk.
    /// </summary>
    public SafeFileHandle Create(string path, long length, WriteMode mode)
    {
        var direct = mode == WriteMode.Unbuffered;
        var handle = File.OpenHandle(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, direct ? FileOptions.Asynchronous | _noBuffering : FileOptions.Asynchronous);
        try
        {
            RandomAccess.SetLength(handle, direct ? AlignedBuffer.RoundUp(length) : length);
            return handle;
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    private const int _errorInvalidParameter = 87;

    public bool IsUnbufferedRejected(int hresult) => (uint)hresult >> 16 == 0x8007 && (hresult & 0xFFFF) == _errorInvalidParameter;

    public bool CopyKeepsDate => true;

    public void Flush(SafeFileHandle handle) => RandomAccess.FlushToDisk(handle);

    /// <summary>
    /// Windows pide abrirlo para escribir (no se escribe nada: la fecha no cambia). Uno de solo lectura no
    /// se puede abrir así y se deja como está. La carpeta la registran solos NTFS y exFAT.
    /// </summary>
    public void Secure(string path)
    {
        if (File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly))
        {
            return;
        }

        using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        Flush(handle);
    }

    public bool DeleteFile(string path)
    {
        File.Delete(path);
        return true;
    }

    public bool DeleteEmptyFolder(string path)
    {
        Directory.Delete(path, recursive: false);
        return true;
    }

    public string RootOf(string fullPath) => Path.GetPathRoot(fullPath) ?? fullPath;

    /// <summary>Preguntado a Windows y no con DriveInfo, que solo admite letras: vale también para uno sin letra y para una carpeta de red.</summary>
    public DiskSpace? SpaceOf(string folder) =>
        GetDiskFreeSpaceEx(Path.EndsInDirectorySeparator(folder) ? folder : folder + '\\', out var free, out var total, out _) ? new DiskSpace(free, total) : null;

    [DllImport("kernel32.dll", EntryPoint = "GetDiskFreeSpaceExW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetDiskFreeSpaceEx(string folder, out long free, out long total, out long totalFree);

    public IDisposable? Start(string reason) => WindowsKeepAwake.Start(reason);

    public nint TakePages(int length) => WindowsPages.Take(length);

    public void ReturnPages(nint pages, int length) => WindowsPages.Return(pages);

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

    // HResult = 0x8007xxxx con el código Win32 en los 16 bits bajos.
    private const int _errorHandleDiskFull = 39;
    private const int _errorDiskFull = 112;
    private const int _errorInvalidName = 123;
    private const int _errorFileTooLarge = 223;

    public ReasonCode? PermanentError(int hresult)
    {
        if ((uint)hresult >> 16 != 0x8007)
        {
            return null;
        }

        return (hresult & 0xFFFF) switch
        {
            _errorDiskFull or _errorHandleDiskFull => ReasonCode.DiskFull,
            _errorFileTooLarge => ReasonCode.FileTooLarge,
            _errorInvalidName => ReasonCode.InvalidName,
            _ => null,
        };
    }

    // ERROR_REM_NOT_LIST, BAD_NETPATH, UNEXP_NET_ERR, NETNAME_DELETED, BAD_NET_NAME, SEM_TIMEOUT,
    // NETWORK_UNREACHABLE, CONNECTION_ABORTED, NOT_CONNECTED.
    private static readonly HashSet<int> _network = [51, 53, 59, 64, 67, 121, 1231, 1236, 2250];

    public bool IsNetworkError(int hresult) => (uint)hresult >> 16 == 0x8007 && _network.Contains(hresult & 0xFFFF);

    public void Hide(string path) => File.SetAttributes(path, FileAttributes.Hidden);
}
