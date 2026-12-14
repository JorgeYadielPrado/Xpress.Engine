namespace Xpress.Engine.Host.Services;

/// <summary>
/// Un dispositivo llega con la marca válida de una sesión de otro arranque (<see cref="SessionFound"/>):
/// el engine ya sigue con esa sesión. Si esa sesión tiene trabajo guardado (la copia sin terminar o una
/// sesión con nombre), esta app la continúa sola; si no, solo lo anota. En los dos casos el usuario puede
/// empezar otra (<c>POST /api/targets/{id}/session/reset</c>).
/// </summary>
public sealed class SessionFinder(CopyEngine engine, Sessions sessions, SessionRestorer restorer, EventFeed feed, DeviceCatalog devices)
{
    private readonly Lock _sync = new();
    // Sesiones con nombre ya continuadas en este arranque: otro dispositivo de la misma no la repite.
    private readonly HashSet<string> _continued = [];

    public Task StartAsync()
    {
        var listening = new TaskCompletionSource();
        _ = Task.Run(async () =>
        {
            var events = engine.Events.GetAsyncEnumerator();
            var next = events.MoveNextAsync();
            listening.TrySetResult();
            try
            {
                while (await next)
                {
                    if (events.Current is SessionFound found) Handle(found);
                    next = events.MoveNextAsync();
                }
            }
            catch (OperationCanceledException) { /* cierre */ }
            finally { await events.DisposeAsync(); }
        });
        return listening.Task;
    }

    internal void Handle(SessionFound found)
    {
        if (engine.FindTarget(found.TargetId) is not { } target) return;
        var name = devices.NameOf(target.Root);
        var age = found.MarkedUtc is DateTime at ? $" (de hace {Ago(DateTime.UtcNow - at)})" : "";
        try
        {
            if (sessions.Previous() is { } recovery && recovery.Targets.Any(t => t.SessionId == found.SessionId))
            {
                var what = recovery.Unfinished ? "copia sin terminar retomada al conectarlo" : "sesión anterior recuperada al conectarlo";
                if (restorer.Continue(recovery, $"{name}: {what}") is null)
                {
                    sessions.DiscardRecovery();
                    return;
                }
            }
            foreach (var (saved, session) in sessions.Saved())
            {
                if (!session.Targets.Any(t => t.SessionId == found.SessionId)) continue;
                lock (_sync) if (!_continued.Add(saved)) return;
                if (restorer.Continue(session, $"{name}: sesión «{saved}» retomada al conectarlo") is null) return;
            }
            feed.Note($"{name}: sigue con su sesión anterior{age}. Si es otra copia, empieza una sesión nueva.", "acc");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            feed.Note($"{name}: no se pudo retomar su sesión anterior: {e.Message}", "warn");
        }
    }

    private static string Ago(TimeSpan span) =>
        span.TotalMinutes < 1 ? "un momento" : span.TotalHours < 1 ? $"{(int)span.TotalMinutes} min" : $"{(int)span.TotalHours} h";
}
