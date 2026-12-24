using Xpress.Engine.Copy;

namespace Xpress.Engine.Server.Modules.Copy.Features.Sessions;

/// <summary>Un dispositivo que vuelve con una sesión de otro arranque sigue solo con lo que le faltaba.</summary>
internal sealed class ReturningDevices(CopyEngine engine, SessionContinuer sessions, ILogger<ReturningDevices> log) : BackgroundService
{
    private readonly EventFeed _events = engine.OpenEvents();   // desde ya: ninguno se escapa mientras arranca

    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        while (await _events.WaitAsync().WaitAsync(stopping))
        {
            while (_events.TryRead(out var e))
            {
                if (e is SessionFound found)
                {
                    await ContinueAsync(found.Session);
                }
            }
        }
    }

    /// <summary>Si no puede, se queda guardada: se puede seguir a mano.</summary>
    private async Task ContinueAsync(Guid session)
    {
        try
        {
            await sessions.ContinueForAsync(session);
        }
        catch (Exception e)
        {
            log.LogError(e, "{Session}", session);
        }
    }

    public override void Dispose()
    {
        _events.Dispose();
        base.Dispose();
    }
}
