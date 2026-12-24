using Microsoft.Win32.SafeHandles;
using Xpress.Engine.Copy.Platforms.Unix;

namespace Xpress.Engine.Copy.Platforms.Linux;

/// <summary>Linux: rutas que distinguen mayúsculas, volcado cada 16 MB y la RAM libre de <c>/proc/meminfo</c>.</summary>
internal sealed class LinuxPlatform : IPlatform
{
    public StringComparer PathComparer => StringComparer.Ordinal;

    public StringComparison PathComparison => StringComparison.Ordinal;

    public bool HidesByName => true;

    /// <summary>
    /// Linux acepta gigas en su caché al instante y luego tarda en vaciarla de golpe (con varios destinos
    /// a la vez, mucho); volcando cada 16 MB, el ritmo es el del disco.
    /// </summary>
    public long FlushEvery => 16L * 1024 * 1024;

    public SafeFileHandle Create(string path, long length, WriteMode mode) => mode == WriteMode.Unbuffered ? LinuxDirect.Create(path)
        : File.OpenHandle(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, FileOptions.Asynchronous);

    private const int _einval = 22;

    public bool IsUnbufferedRejected(int hresult) => hresult == _einval;

    public void Flush(SafeFileHandle handle) => RandomAccess.FlushToDisk(handle);

    public IDisposable? Start(string reason) => LinuxKeepAwake.Start(reason);

    public nint TakePages(int length) => UnixPages.Take(length, anonymous: 0x20);

    public void ReturnPages(nint pages, int length) => UnixPages.Return(pages, length);

    public void Secure(string path) => UnixFiles.Secure(path, Flush);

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

    public string RootOf(string fullPath) => UnixVolumes.RootOf(fullPath);

    /// <summary><c>MemAvailable</c>: lo que el núcleo calcula que puede dar sin tirar de swap.</summary>
    public long? AvailableRam()
    {
        try
        {
            foreach (var line in File.ReadLines("/proc/meminfo"))
            {
                if (!line.StartsWith("MemAvailable:", StringComparison.Ordinal))
                {
                    continue;
                }

                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                return parts.Length >= 2 && long.TryParse(parts[1], out var kb) ? kb * 1024 : null;
            }
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public ReasonCode? PermanentError(int hresult) => UnixErrors.Permanent(hresult);

    // ENETDOWN, ENETUNREACH, ENETRESET, ECONNRESET, ETIMEDOUT, EHOSTDOWN, EHOSTUNREACH, ESTALE.
    private static readonly HashSet<int> _network = [100, 101, 102, 104, 110, 112, 113, 116];

    public bool IsNetworkError(int hresult) => _network.Contains(hresult);

    public void Hide(string path)
    {
        // El punto inicial ya lo oculta.
    }
}
