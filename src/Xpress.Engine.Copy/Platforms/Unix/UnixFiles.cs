using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Xpress.Engine.Copy.Platforms.Unix;

/// <summary>macOS y Linux: asegurar en el disco un fichero cerrado y su carpeta.</summary>
internal static class UnixFiles
{
    private const int _einval = 22;

    /// <summary>
    /// Abrirlo para leer basta para volcarlo. La carpeta también se vuelca: aquí un renombrado no es
    /// seguro hasta entonces.
    /// </summary>
    public static void Secure(string path, Action<SafeFileHandle> flush)
    {
        using (var file = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            flush(file);
        }

        if (Path.GetDirectoryName(path) is { } folder)
        {
            FlushFolder(folder);
        }
    }

    private static void FlushFolder(string path)
    {
        var folder = open(path, 0);   // O_RDONLY
        if (folder < 0)
        {
            throw Failed(Marshal.GetLastPInvokeError());
        }

        try
        {
            // Hay sistemas de ficheros que no admiten volcar una carpeta (EINVAL): ahí no hay más que hacer.
            if (fsync(folder) < 0 && Marshal.GetLastPInvokeError() is var error && error != _einval)
            {
                throw Failed(error);
            }
        }
        finally
        {
            _ = close(folder);
        }
    }

    private static IOException Failed(int error) => new(Marshal.GetPInvokeErrorMessage(error), error);

    // DllImport y no LibraryImport: este pide una clase partial, y el motor no trocea clases.
    [DllImport("libc", SetLastError = true)]
    private static extern int open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);

    [DllImport("libc", SetLastError = true)]
    private static extern int fsync(int fd);

    [DllImport("libc", SetLastError = true)]
    private static extern int close(int fd);
}
