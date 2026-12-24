using System.Runtime.InteropServices;

namespace Xpress.Engine.Convert.Platforms.Unix;

internal static partial class UnixBrake
{
    // Los números cambian entre macOS y Linux.
    private static readonly int _stop = OperatingSystem.IsMacOS() ? 17 : 19;
    private static readonly int _continue = OperatingSystem.IsMacOS() ? 19 : 18;

    public static void Set(int process, bool isOn) => _ = Kill(process, isOn ? _stop : _continue);

    [LibraryImport("libc", EntryPoint = "kill")]
    private static partial int Kill(int process, int signal);
}
