using Xpress.Engine.Convert.Platforms.Unix;
using Xpress.Engine.Convert.Platforms.Windows;

namespace Xpress.Engine.Convert.Platforms;

/// <summary>Parar un proceso y dejarlo seguir, en cada sistema. Si justo acaba de terminar, no pasa nada.</summary>
internal static class ProcessBrake
{
    public static void Set(int process, bool isOn)
    {
        if (OperatingSystem.IsWindows())
        {
            WindowsBrake.Set(process, isOn);
        }
        else
        {
            UnixBrake.Set(process, isOn);
        }
    }
}
