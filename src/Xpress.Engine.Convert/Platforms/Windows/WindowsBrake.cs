using System.Runtime.InteropServices;

namespace Xpress.Engine.Convert.Platforms.Windows;

internal static partial class WindowsBrake
{
    private const uint _suspendAndResume = 0x0800;

    public static void Set(int process, bool isOn)
    {
        var handle = OpenProcess(_suspendAndResume, inherit: false, process);
        if (handle == 0)
        {
            return;
        }

        _ = isOn ? NtSuspendProcess(handle) : NtResumeProcess(handle);
        CloseHandle(handle);
    }

    [LibraryImport("kernel32.dll")]
    private static partial nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int process);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);

    [LibraryImport("ntdll.dll")]
    private static partial int NtSuspendProcess(nint handle);

    [LibraryImport("ntdll.dll")]
    private static partial int NtResumeProcess(nint handle);
}
