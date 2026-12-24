using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Xpress.Engine.Copy.Platforms.MacOS;

/// <summary>
/// Que lo escrito en un fichero no se quede en la caché del sistema (<c>F_NOCACHE</c>).
/// <para>
/// <c>fcntl</c> tiene un número variable de argumentos, y en Apple Silicon esos van por la pila, no por los registros.
/// Declararla con tres enteros compila y contesta que sí, pero no apaga nada: los ficheros se quedan
/// enteros en la caché (medido con <c>mincore</c>, 22-12-2026). Por eso aquí se llenan antes los ocho registros.
/// </para>
/// </summary>
internal static class MacCache
{
    private const int _noCache = 48;   // F_NOCACHE

    public static void TurnOff(SafeFileHandle handle)
    {
        var added = false;
        handle.DangerousAddRef(ref added);
        try
        {
            var fd = (int)handle.DangerousGetHandle();
            var result = RuntimeInformation.ProcessArchitecture == Architecture.Arm64
                ? fcntl(fd, _noCache, 0, 0, 0, 0, 0, 0, 1)
                : fcntl(fd, _noCache, 1);
            if (result < 0)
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

    [DllImport("libc", SetLastError = true)]
    private static extern int fcntl(int fd, int command, nint value);

    [DllImport("libc", SetLastError = true)]
    private static extern int fcntl(int fd, int command, nint x2, nint x3, nint x4, nint x5, nint x6, nint x7, nint value);
}
