namespace Xpress.Engine.Host.Services;

/// <summary>
/// Un dispositivo llega con la marca válida de una sesión de otro arranque (<see cref="SessionFound"/>):
/// el engine ya sigue con esa sesión. Si esa sesión tiene trabajo guardado (la copia sin terminar o una
/// sesión con nombre), esta app la continúa sola; si no, solo lo anota. En los dos casos el usuario puede
/// empezar otra (<c>POST /api/targets/{id}/session/reset</c>).
/// </summary>
internal sealed class SessionFinder(CopyEngine engine, Sessions sessions, SessionRestorer restorer, EventFeed feed, DeviceCatalog devices)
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
        var age = found.MarkedUtc is DateTime at ? HostTexts.Format("SessionAge", Ago(DateTime.UtcNow - at)) : "";
        try
        {
            if (sessions.Previous() is { } recovery && recovery.Targets.Any(t => t.SessionId == found.SessionId))
            {
                var what = HostTexts.Get(recovery.Unfinished ? "SessionUnfinishedOnConnect" : "SessionPreviousOnConnect");
                if (restorer.Continue(recovery, HostTexts.Format("NoteDeviceText", name, what)) is null)
                {
                    sessions.DiscardRecovery();
                    return;
                }
            }
            foreach (var (saved, session) in sessions.Saved())
            {
                if (!session.Targets.Any(t => t.SessionId == found.SessionId)) continue;
                lock (_sync) if (!_continued.Add(saved)) return;
                if (restorer.Continue(session, HostTexts.Format("SessionSavedOnConnect", name, saved)) is null) return;
            }
            feed.Note(HostTexts.Format("NoteSessionContinues", name, age), "acc");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            feed.Note(HostTexts.Format("NoteSessionResumeFailed", name, e.Message), "warn");
        }
    }

    private static string Ago(TimeSpan span) =>
        span.TotalMinutes < 1 ? HostTexts.Get("AgoMoment")
        : span.TotalHours < 1 ? HostTexts.Format("AgoMinutes", (int)span.TotalMinutes)
        : HostTexts.Format("AgoHours", (int)span.TotalHours);
}
