using Xpress.Engine.Copy.Next;

namespace Xpress.Engine.Explorer.Devices.RecycleBins;

/// <summary>La papelera del sistema: la del Explorador de Windows, la del Finder o la de freedesktop en Linux.</summary>
internal static class SystemRecycleBin
{
    public static IRecycleBin Current { get; } =
        OperatingSystem.IsWindows() ? new WindowsRecycleBin()
        : OperatingSystem.IsMacOS() ? new MacRecycleBin()
        : new FreedesktopRecycleBin();
}
