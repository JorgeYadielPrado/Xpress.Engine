using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Xpress.Engine.Copy.Next.Io;

/// <summary>Asegurar en el dispositivo lo que el sistema tiene en caché de un fichero abierto.</summary>
internal static class DiskSync
{
    /// <summary>
    /// En macOS, <see cref="RandomAccess.FlushToDisk"/> es <c>F_FULLFSYNC</c>: además obliga al
    /// dispositivo a vaciar su propia caché y espera; en un SSD deja la escritura un 20 % más lenta
    /// (medido en F1 con <c>SpeedComparisonTests</c>). Ahí basta <c>fsync</c>: los datos llegan al
    /// dispositivo. En el resto de sistemas, el volcado normal.
    /// </summary>
    public static void Flush(SafeFileHandle handle)
    {
        if (!OperatingSystem.IsMacOS())
        {
            RandomAccess.FlushToDisk(handle);
            return;
        }
        var added = false;
        handle.DangerousAddRef(ref added);
        try
        {
            if (fsync((int)handle.DangerousGetHandle()) < 0)
                throw new IOException(Marshal.GetPInvokeErrorMessage(Marshal.GetLastPInvokeError()));
        }
        finally
        {
            if (added) handle.DangerousRelease();
        }
    }

    // DllImport y no LibraryImport: este pide una clase partial, y el motor no trocea clases.
    [DllImport("libc", SetLastError = true)]
    private static extern int fsync(int fd);
}
