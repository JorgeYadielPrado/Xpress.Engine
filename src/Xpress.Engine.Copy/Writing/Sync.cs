using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Xpress.Engine.Copy.Internal;

/// <summary>Volcar un fichero al dispositivo.</summary>
internal static partial class Sync
{
    /// <summary>
    /// Manda al dispositivo lo que el sistema tiene en caché de ese fichero. En macOS,
    /// <see cref="RandomAccess.FlushToDisk"/> es <c>F_FULLFSYNC</c>: además obliga al dispositivo a
    /// vaciar su propia caché interna y espera, lo que en un SSD reducía la escritura a la mitad.
    /// Ahí se usa <c>fsync</c>, que deja los datos en el dispositivo sin ese coste.
    /// </summary>
    public static void Flush(SafeFileHandle handle)
    {
        if (!OperatingSystem.IsMacOS())
        {
            RandomAccess.FlushToDisk(handle);
            return;
        }
        if (fsync((int)handle.DangerousGetHandle()) < 0)
            throw new ReasonIOException(ReasonCode.FlushFailed, Marshal.GetLastPInvokeError());
    }

    /// <summary>
    /// Asegura en el disco un fichero ya cerrado (por su ruta): lo que el sistema aún tenga en caché va al
    /// dispositivo. Fuera de Windows basta abrirlo para leer; Windows pide abrirlo para escribir (no se
    /// escribe nada: la fecha no cambia). Un fichero de solo lectura en Windows no se puede abrir así:
    /// se deja como está (NTFS asegura sus metadatos por su cuenta, y el fichero ya se cerró entero).
    /// </summary>
    public static void FlushFile(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            using var read = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            Flush(read);
            return;
        }
        if (File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly)) return;
        using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        Flush(handle);
    }

    /// <summary>
    /// Asegura en el disco una carpeta (sus entradas: que un renombrado ya hecho sobreviva a un apagón).
    /// Solo en macOS y Linux, donde el renombrado no es seguro hasta volcar la carpeta; en Windows no
    /// hace nada (NTFS y exFAT lo registran solos).
    /// </summary>
    public static void FlushFolder(string path)
    {
        if (OperatingSystem.IsWindows()) return;
        var fd = open(path, 0);   // O_RDONLY
        if (fd < 0) throw new ReasonIOException(ReasonCode.FlushFailed, Marshal.GetLastPInvokeError());
        try
        {
            if (fsync(fd) < 0)
            {
                var error = Marshal.GetLastPInvokeError();
                // Hay sistemas de ficheros que no admiten volcar una carpeta (EINVAL): ahí no hay nada que hacer.
                if (error != Einval) throw new ReasonIOException(ReasonCode.FlushFailed, error);
            }
        }
        finally
        {
            close(fd);
        }
    }

    private const int Einval = 22;

    [LibraryImport("libc", SetLastError = true)]
    private static partial int fsync(int fd);

    [LibraryImport("libc", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int open(string path, int flags);

    [LibraryImport("libc", SetLastError = true)]
    private static partial int close(int fd);
}
