using System.Diagnostics;
using Xpress.Engine.Devices.Platforms;

namespace Xpress.Engine.Devices.Tests;

/// <summary>Los programas del sistema a los que se pregunta: con plazo, y sin atascarse por lo que escriben.</summary>
public sealed class SystemToolTests
{
    private const string _shell = "/bin/sh";

    [Fact]
    public void A_hung_program_is_left_on_time()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Usa sh.");
        var clock = Stopwatch.StartNew();
        var answer = SystemTool.Run(_shell, TimeSpan.FromMilliseconds(300), "-c", "sleep 20");
        Assert.True(answer.TimedOut);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"tardó {clock.Elapsed}");
    }

    [Fact]
    public void A_long_answer_arrives_whole()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Usa sh.");
        var answer = SystemTool.Run(_shell, TimeSpan.FromSeconds(20), "-c", "head -c 500000 /dev/zero | tr '\\0' x; echo mal >&2; exit 3");
        Assert.False(answer.Ok);
        Assert.False(answer.TimedOut);
        Assert.Equal(500_000, answer.Output.Length);
        Assert.Equal("mal", answer.Error.Trim());
    }
}
