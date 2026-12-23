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

        var devices = engine.AutoAttach(new DefaultAttachPolicy(engine, provider), a => a.Attached += (_, t) => attached.TrySetResult(t), TimeSpan.FromMilliseconds(20), Ct);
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
        await using var devices = engine.AutoAttach(new DefaultAttachPolicy(engine, provider), interval: TimeSpan.FromMilliseconds(20), stopping: closing.Token);

        await closing.CancelAsync();
        await devices.Completion.WaitAsync(TimeSpan.FromSeconds(30), Ct);
        Assert.True(devices.Completion.IsCompletedSuccessfully);
    }
}
