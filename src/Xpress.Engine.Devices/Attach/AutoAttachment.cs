namespace Xpress.Engine.Devices;

/// <summary>
/// Un auto-enganche en marcha (<see cref="AutoAttachExtensions.AutoAttach{TDevice}"/>).
/// Cerrarlo para la revisión y espera a que termine; los destinos ya enganchados se quedan.
/// </summary>
public sealed class AutoAttachment<TDevice> : IAsyncDisposable
{
    private readonly CancellationTokenSource _stop;

    internal AutoAttachment(DeviceAttacher<TDevice> attacher, TimeSpan? interval, CancellationToken stopping)
    {
        _stop = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        Attacher = attacher;
        Completion = attacher.Start(_stop.Token, interval);
    }

    /// <summary>El enganche, con sus eventos (<see cref="DeviceAttacher{TDevice}.Attached"/>…).</summary>
    public DeviceAttacher<TDevice> Attacher { get; }

    /// <summary>Termina cuando la revisión para.</summary>
    public Task Completion { get; }

    /// <summary>Para la revisión y espera a que termine.</summary>
    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        await Completion.ConfigureAwait(false);
        _stop.Dispose();
    }
}
