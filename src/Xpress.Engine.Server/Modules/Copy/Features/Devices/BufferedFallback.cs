using Xpress.Engine.Copy;

namespace Xpress.Engine.Server.Modules.Copy.Features.Devices;

/// <summary>
/// Un destino que no admite escribir sin caché (muchos recursos de red) falla con su razón y el motor no cambia nada por su
/// cuenta: aquí se decide pasarlo a con caché y copiar otra vez lo que falló.
/// </summary>
internal sealed class BufferedFallback(CopyEngine engine, Shared.RunningCopies running, ILogger<BufferedFallback> log) : BackgroundService
{
    private readonly EventFeed _events = engine.OpenEvents();   // desde ya: ninguno se escapa mientras arranca

    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        while (await _events.WaitAsync().WaitAsync(stopping))
        {
            while (_events.TryRead(out var e))
            {
                if (e is FileFailed { Code: ReasonCode.UnbufferedNotSupported } failed)
                {
                    await UseCacheAsync(engine.Target(failed.Transfer.TargetId));
                }
            }
        }
    }

    private async Task UseCacheAsync(CopyTarget target)
    {
        try
        {
            await target.SetWriteModeAsync(WriteMode.Buffered);
            if (await target.RetryFailedAsync() is { } copy)
            {
                running.Add(copy);
            }
        }
        catch (Exception e)
        {
            log.LogError(e, "{Target}", target.Id);
        }
    }

    public override void Dispose()
    {
        _events.Dispose();
        base.Dispose();
    }
}
