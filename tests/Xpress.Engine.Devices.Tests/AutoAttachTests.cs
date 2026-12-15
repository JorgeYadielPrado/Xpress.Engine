using Xpress.Engine.Copy;

namespace Xpress.Engine.Devices.Tests;

/// <summary>El auto-enganche de una línea para apps .NET (<see cref="AutoAttachExtensions"/>).</summary>
public sealed class AutoAttachTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_device_that_appears_becomes_a_target_and_closing_stops_the_loop()
    {
        using var dir = new TempDir();
        var provider = new FakeProvider();
        await using var engine = CopyEngine.Create();
        var attached = new TaskCompletionSource<Target>(TaskCreationOptions.RunContinuationsAsynchronously);

        var devices = engine.AutoAttach(provider, a => a.Attached += (_, t) => attached.TrySetResult(t), TimeSpan.FromMilliseconds(20), Ct);
        provider.Devices.Add(FakeProvider.Device(dir.Path, DeviceKind.External));

        var target = await attached.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);
        Assert.Equal(dir.Path, target.Root);

        await devices.DisposeAsync();
        Assert.True(devices.Completion.IsCompletedSuccessfully);
        Assert.Single(engine.Targets);                    // lo enganchado se queda
    }

    [Fact]
    public async Task Cancelling_the_app_token_stops_the_loop_too()
    {
        var provider = new FakeProvider();
        await using var engine = CopyEngine.Create();
        using var closing = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        await using var devices = engine.AutoAttach(provider, interval: TimeSpan.FromMilliseconds(20), stopping: closing.Token);

        await closing.CancelAsync();
        await devices.Completion.WaitAsync(TimeSpan.FromSeconds(30), Ct);
        Assert.True(devices.Completion.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task The_attach_notices_can_be_read_with_await_foreach_until_it_stops()
    {
        using var dir = new TempDir();
        var provider = new FakeProvider();
        await using var engine = CopyEngine.Create();
        var devices = engine.AutoAttach(provider, interval: TimeSpan.FromMilliseconds(20), stopping: Ct);
        var notices = devices.Attacher.ReadEventsAsync(Ct);
        provider.Devices.Add(FakeProvider.Device(dir.Path, DeviceKind.External));

        var seen = new List<AttachEvent<DeviceInfo>>();
        await foreach (var notice in notices.WithCancellation(Ct))
        {
            seen.Add(notice);
            if (notice is DeviceAttached<DeviceInfo>) await devices.DisposeAsync();   // al parar, la lectura termina sola
        }

        var attached = Assert.Single(seen.OfType<DeviceAttached<DeviceInfo>>());
        Assert.Equal(dir.Path, attached.Target.Root);
        Assert.Contains(seen, n => n is DeviceScanFinished<DeviceInfo>);
        await foreach (var late in devices.Attacher.ReadEventsAsync(Ct)) Assert.Fail($"ya parado: {late}");
    }
}
