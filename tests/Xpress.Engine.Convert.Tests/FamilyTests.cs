using System.Diagnostics;
using Xpress.Engine.Convert.Platforms.Windows;

namespace Xpress.Engine.Convert.Tests;

/// <summary>En Windows, FFmpeg queda atado al motor: si lo matan, no sigue solo.</summary>
public sealed class FamilyTests
{
    [Fact]
    public void A_child_is_tied_to_this_process()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Es de Windows.");
        using var child = Process.Start(new ProcessStartInfo("ping", "-n 30 127.0.0.1") { CreateNoWindow = true })!;
        try
        {
            Assert.True(WindowsFamily.Add(child));
        }
        finally
        {
            child.Kill();
        }
    }
}
