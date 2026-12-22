using Xpress.Engine.Copy.Next.Features.Pipeline;
using Xpress.Engine.Copy.Next.Features.Transfers;
using Xpress.Engine.Copy.Next.Platforms;
using Xpress.Engine.Copy.Next.Platforms.Linux;
using Xpress.Engine.Copy.Next.Platforms.MacOS;
using Xpress.Engine.Copy.Next.Platforms.Windows;

namespace Xpress.Engine.Copy.Next.Tests.Features;

/// <summary>Qué errores son definitivos (<see cref="AttemptErrors"/>): se decide por el código, nunca por el dispositivo.</summary>
public sealed class AttemptErrorsTests
{
    private static readonly TransferId Id = new(1);
    private const int Win = unchecked((int)0x80070000);

    private static WriteFailed Of(IIoErrors system, Exception e) => new AttemptErrors(Disks.Everywhere(errors: system)).Of(Id, e, ["/usb/a", "/src/a"], CancellationToken.None);

    private static IIoErrors System(string name) => name switch { "Windows" => new WindowsPlatform(), "Mac" => new MacPlatform(), _ => new LinuxPlatform() };

    // Los de cada sistema, desde cualquiera.
    [Theory]
    [InlineData("Windows", Win | 112, ReasonCode.DiskFull)]
    [InlineData("Windows", Win | 39, ReasonCode.DiskFull)]
    [InlineData("Windows", Win | 223, ReasonCode.FileTooLarge)]
    [InlineData("Windows", Win | 123, ReasonCode.InvalidName)]
    [InlineData("Windows", Win | 32, null)]     // fichero en uso
    [InlineData("Windows", 28, null)]           // un código que no es suyo
    [InlineData("Mac", 28, ReasonCode.DiskFull)]
    [InlineData("Mac", 27, ReasonCode.FileTooLarge)]
    [InlineData("Mac", 5, null)]                // EIO: se reintenta
    [InlineData("Linux", 28, ReasonCode.DiskFull)]
    [InlineData("Linux", 27, ReasonCode.FileTooLarge)]
    [InlineData("Linux", 5, null)]
    internal void Permanent_errors_are_recognised_by_their_code(string system, int code, ReasonCode? expected)
    {
        var failed = Of(System(system), new IOException("x", code));
        Assert.Equal((expected ?? ReasonCode.Other, expected is not null, false), (failed.Code, failed.Permanent, failed.Cancelled));
        Assert.False(failed.Network);
    }

    [Theory]
    [InlineData("Windows", Win | 64)]
    [InlineData("Mac", 50)]
    [InlineData("Linux", 100)]
    public void A_cut_path_is_looked_at_before_spending_an_attempt(string system, int code)
    {
        var errors = System(system);
        Assert.True(Of(errors, new IOException("x", code)).Network);
        Assert.True(Of(errors, new FileNotFoundException("x")).Network);
        Assert.True(Of(errors, new DirectoryNotFoundException("x")).Network);
    }

    [Fact]
    public void What_does_not_depend_on_the_system()
    {
        var errors = System("Linux");
        Assert.Equal((ReasonCode.PathTooLong, true), Of(errors, new PathTooLongException()) is var f ? (f.Code, f.Permanent) : default);
        Assert.True(Of(errors, new OperationCanceledException()).Cancelled);
    }

    [Fact]
    public void Negative_retries_or_delays_are_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new CopyOptions { Retries = -1 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new CopyOptions { RetryDelays = [TimeSpan.FromSeconds(-1)] });
        Assert.Equal(2, new CopyOptions().Retries);
    }

    // StallTests.The_stall_timeout_must_be_positive
    [Fact]
    public void The_stall_timeout_is_thirty_seconds_and_must_be_positive()
    {
        Assert.Equal(TimeSpan.FromSeconds(30), new EngineOptions().StallTimeout);
        Assert.Throws<ArgumentOutOfRangeException>(() => new EngineOptions { StallTimeout = TimeSpan.Zero });
        Assert.Throws<ArgumentOutOfRangeException>(() => new EngineOptions { PlanBatch = 0 });
    }
}
