using System.Runtime.InteropServices;

namespace Xpress.Engine.Copy.Platforms.Windows;

/// <summary>
/// Windows: una petición de energía (se ve con <c>powercfg /requests</c>). No <c>SetThreadExecutionState</c>: vale solo para el hilo que
/// la llama, y aquí ningún hilo es fijo.
/// </summary>
internal sealed class WindowsKeepAwake : IDisposable
{
    private const uint _simpleString = 1;
    private const int _systemRequired = 1;
    private static readonly nint _invalid = -1;

    private nint _request;

    private WindowsKeepAwake(nint request) => _request = request;

    public static WindowsKeepAwake? Start(string reason)
    {
        var context = new ReasonContext { Flags = _simpleString, Reason = reason };
        var request = PowerCreateRequest(ref context);
        if (request == 0 || request == _invalid)
        {
            return null;
        }

        if (PowerSetRequest(request, _systemRequired))
        {
            return new WindowsKeepAwake(request);
        }

        CloseHandle(request);
        return null;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _request, 0) is not 0 and var request)
        {
            PowerClearRequest(request, _systemRequired);
            CloseHandle(request);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ReasonContext
    {
        public uint Version;
        public uint Flags;
        [MarshalAs(UnmanagedType.LPWStr)] public string Reason;

        // La otra forma de dar la razón es más larga: se deja su sitio.
        private readonly nint _rest1;
        private readonly nint _rest2;
    }

    // DllImport y no LibraryImport: este pide una clase partial, y el motor no trocea clases.
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern nint PowerCreateRequest(ref ReasonContext context);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PowerSetRequest(nint request, int type);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PowerClearRequest(nint request, int type);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint handle);
}
