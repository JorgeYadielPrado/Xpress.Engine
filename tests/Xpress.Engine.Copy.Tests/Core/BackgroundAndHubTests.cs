using Xpress.Engine.Copy.Core;

namespace Xpress.Engine.Copy.Tests.Core;

public sealed class BackgroundAndHubTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Background_work_is_drained_and_its_failures_are_reported()
    {
        var faults = new List<Exception>();
        var work = new BackgroundWork((e, _) => { lock (faults) { faults.Add(e); } });
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        work.Track(release.Task);
        work.Track(Task.FromException(new IOException("disk")));
        work.Track(Task.FromCanceled(new CancellationToken(true)));

        Assert.False(await work.DrainAsync(TimeSpan.FromMilliseconds(50), TimeProvider.System));
        release.SetResult();
        Assert.True(await work.DrainAsync(TimeSpan.FromSeconds(5), TimeProvider.System));
        Assert.Equal(0, work.Count);
        // La cancelación no es un fallo; el error de disco sí se avisa.
        Assert.IsType<IOException>(Assert.Single(faults));
    }

    [Fact]
    public async Task Each_subscriber_gets_every_event_and_a_slow_one_does_not_block_publishing()
    {
        var hub = new EventHub<int>();
        using var fast = hub.Subscribe();
        using var slow = hub.Subscribe();
        for (var i = 0; i < 10_000; i++)
        {
            hub.Publish(i);
        }

        hub.Complete();

        var fastSeen = new List<int>();
        await foreach (var e in fast.Reader.ReadAllAsync(Ct))
        {
            fastSeen.Add(e);
        }

        Assert.Equal(10_000, fastSeen.Count);
        var slowSeen = 0;
        while (slow.Reader.TryRead(out _))
        {
            slowSeen++;
        }

        Assert.Equal(10_000, slowSeen);

        // Quien se suscribe tras cerrar nace cerrado y no espera para siempre.
        using var late = hub.Subscribe();
        Assert.False(await late.Reader.WaitToReadAsync(Ct));
    }

    [Fact]
    public void Dropping_a_subscription_stops_its_delivery()
    {
        var hub = new EventHub<int>();
        var subscription = hub.Subscribe();
        Assert.Equal(1, hub.Count);
        subscription.Dispose();
        hub.Publish(1);
        Assert.Equal(0, hub.Count);
    }
}
