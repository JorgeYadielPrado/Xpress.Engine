using Xpress.Engine.Copy.Next.Features.Pipeline;

namespace Xpress.Engine.Copy.Next.Tests.Features;

/// <summary>Qué errores son definitivos (<see cref="AttemptErrors"/>): se decide por el código, nunca por el dispositivo.</summary>
public sealed class AttemptErrorsTests
{
    private static readonly TransferId Id = new(1);

    private static WriteFailedView Of(Exception e)
    {
        var failed = AttemptErrors.Of(Id, e, CancellationToken.None);
        return new(failed.Code, failed.Permanent, failed.Cancelled);
    }

    private sealed record WriteFailedView(ReasonCode Code, bool Permanent, bool Cancelled);

    [Fact]
    public void Permanent_errors_are_recognised_by_their_code()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(new WriteFailedView(ReasonCode.DiskFull, true, false), Of(new IOException("x", unchecked((int)0x80070070))));
            Assert.Equal(new WriteFailedView(ReasonCode.FileTooLarge, true, false), Of(new IOException("x", unchecked((int)0x800700DF))));
            Assert.False(Of(new IOException("x", unchecked((int)0x80070020))).Permanent);   // fichero en uso
        }
        else
        {
            Assert.Equal(new WriteFailedView(ReasonCode.DiskFull, true, false), Of(new IOException("x", 28)));       // ENOSPC
            Assert.Equal(new WriteFailedView(ReasonCode.FileTooLarge, true, false), Of(new IOException("x", 27)));   // EFBIG
            Assert.False(Of(new IOException("x", 5)).Permanent);                                                     // EIO: se reintenta
        }
        Assert.Equal(new WriteFailedView(ReasonCode.PathTooLong, true, false), Of(new PathTooLongException()));
        Assert.True(Of(new OperationCanceledException()).Cancelled);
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
    public void The_stall_timeout_is_two_minutes_and_must_be_positive()
    {
        Assert.Equal(TimeSpan.FromMinutes(2), new EngineOptions().StallTimeout);
        Assert.Throws<ArgumentOutOfRangeException>(() => new EngineOptions { StallTimeout = TimeSpan.Zero });
        Assert.Throws<ArgumentOutOfRangeException>(() => new EngineOptions { PlanBatch = 0 });
    }
}
