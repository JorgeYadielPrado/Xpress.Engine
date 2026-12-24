using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Xpress.Engine.Copy.Platforms.Unix;

namespace Xpress.Engine.Copy.Platforms.MacOS;

/// <summary>macOS: rutas sin mayúsculas, <c>fsync</c> en vez de <c>F_FULLFSYNC</c>, volcado cada 16 MB y la RAM libre de Mach.</summary>
internal sealed class MacPlatform : IPlatform
{
    private const int _hostVmInfo64 = 4;
    private const int _hostVmInfo64Count = 38;   // sizeof(vm_statistics64) / sizeof(int)

    public StringComparer PathComparer { get; } = new MacPathComparer();

    public StringComparison PathComparison => StringComparison.OrdinalIgnoreCase;

    public bool HidesByName => true;

    /// <summary>
    /// macOS acepta gigas en su caché al instante y luego tarda en vaciarla de golpe (con varios destinos
    /// a la vez, mucho); volcando cada 16 MB, el ritmo es el del disco.
    /// </summary>
    public long FlushEvery => 16L * 1024 * 1024;

    public SafeFileHandle Create(string path, long length, WriteMode mode)
    {
        var handle = File.OpenHandle(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, FileOptions.Asynchronous);
        if (mode == WriteMode.Buffered)
        {
            return handle;
        }

        try
        {
            MacCache.TurnOff(handle);
            return handle;
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    /// <summary><c>F_NOCACHE</c> no rechaza nada: donde no se puede, escribe con caché.</summary>
    public bool IsUnbufferedRejected(int hresult) => false;

    /// <summary>
    /// <see cref="RandomAccess.FlushToDisk"/> es aquí <c>F_FULLFSYNC</c>: además obliga al dispositivo a
    /// vaciar su propia caché y espera; en un SSD deja la escritura un 20 % más lenta (medido). Basta <c>fsync</c>: los datos llegan al dispositivo.
    /// </summary>
    public void Flush(SafeFileHandle handle)
    {
        var added = false;
        handle.DangerousAddRef(ref added);
        try
        {
            if (fsync((int)handle.DangerousGetHandle()) < 0)
            {
                throw new IOException(Marshal.GetPInvokeErrorMessage(Marshal.GetLastPInvokeError()));
            }
        }
        finally
        {
            if (added)
            {
                handle.DangerousRelease();
            }
        }
    }

    public IDisposable? Start(string reason) => MacKeepAwake.Start(reason);

    public nint TakePages(int length) => UnixPages.Take(length, anonymous: 0x1000);

    public void ReturnPages(nint pages, int length) => UnixPages.Return(pages, length);

    public void Secure(string path) => UnixFiles.Secure(path, Flush);

    public bool DeleteFile(string path) => MacDelete.File(path);

    public bool DeleteEmptyFolder(string path) => MacDelete.EmptyFolder(path);

    public string RootOf(string fullPath) => UnixVolumes.RootOf(fullPath);

    /// <summary>
    /// La cuenta del Monitor de Actividad: disponible = total − (fija + comprimida + de apps − purgable).
    /// La caché de ficheros cuenta como disponible: el sistema la suelta cuando hace falta.
    /// </summary>
    public long? AvailableRam()
    {
        var host = mach_host_self();
        var info = new int[_hostVmInfo64Count];
        var count = (uint)_hostVmInfo64Count;
        if (host_statistics64(host, _hostVmInfo64, info, ref count) != 0)
        {
            return null;
        }

        if (host_page_size(host, out var page) != 0)
        {
            return null;
        }
        // Campos natural_t (uint32) de vm_statistics64, por su posición en ints.
        long wired = (uint)info[3], purgeable = (uint)info[22], compressor = (uint)info[32], internalPages = (uint)info[35];
        var used = (wired + compressor + Math.Max(0, internalPages - purgeable)) * (long)page;
        var total = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        return total > 0 ? Math.Max(0, total - used) : null;
    }

    // DllImport y no LibraryImport: este pide una clase partial, y el motor no trocea clases.
    [DllImport("libc", SetLastError = true)]
    private static extern int fsync(int fd);

    [DllImport("libSystem.dylib")]
    private static extern uint mach_host_self();

    [DllImport("libSystem.dylib")]
    private static extern int host_statistics64(uint host, int flavor, [Out] int[] info, ref uint count);

    [DllImport("libSystem.dylib")]
    private static extern int host_page_size(uint host, out nuint pageSize);

    public ReasonCode? PermanentError(int hresult) => UnixErrors.Permanent(hresult);

    // ENETDOWN, ENETUNREACH, ENETRESET, ECONNRESET, ETIMEDOUT, EHOSTDOWN, EHOSTUNREACH, ESTALE (los números de macOS).
    private static readonly HashSet<int> _network = [50, 51, 52, 54, 60, 64, 65, 70];

    public bool IsNetworkError(int hresult) => _network.Contains(hresult);

    public void Hide(string path)
    {
        // El punto inicial ya lo oculta.
    }
}
