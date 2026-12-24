using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Xpress.Engine.Copy.Platforms.Linux;

/// <summary>Crear un fichero que se escribe sin la caché del sistema (<c>O_DIRECT</c>).</summary>
internal static class LinuxDirect
{
    private const int _writeOnly = 0x1, _createNew = 0x40 | 0x80, _closeOnExec = 0x80000;   // O_CREAT | O_EXCL
    private const int _mode = 0b110_100_100;   // 0644

    /// <summary><c>O_DIRECT</c> depende de la arquitectura.</summary>
    private static int Direct => RuntimeInformation.ProcessArchitecture is Architecture.Arm64 or Architecture.Arm ? 0x10000 : 0x4000;

    public static SafeFileHandle Create(string path)
    {
        var fd = open(path, _writeOnly | _createNew | _closeOnExec | Direct, _mode);
        if (fd >= 0)
        {
            return new SafeFileHandle(fd, ownsHandle: true);
        }

        var error = Marshal.GetLastPInvokeError();
        throw new IOException(Marshal.GetPInvokeErrorMessage(error), error);
    }

    // DllImport y no LibraryImport: este pide una clase partial, y el motor no trocea clases.
    [DllImport("libc", SetLastError = true)]
    private static extern int open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags, int mode);
}
