namespace Xpress.Engine.Host.Services;

/// <summary>Enseñar y continuar sesiones: la copia sin terminar y las guardadas con nombre.</summary>
internal sealed class SessionRestorer(CopyEngine engine, JobRegistry jobs, EventFeed feed, DeviceCatalog devices)
{
    /// <summary>Resumen de la sesión para la interfaz.</summary>
    public SessionView ViewOf(string? name, JournalSession session) => new(name, session.SavedUtc,
        [.. session.Targets.Select(t => new SessionDeviceView(t.Root, devices.NameOf(t.Root), t.Pending.Count + t.Failed.Count,
            t.Pending.Sum(f => f.Length) + t.Failed.Sum(f => f.Length)))],
        session.Files, session.Bytes);

    /// <summary>
    /// Continúa una sesión: cada dispositivo espera desconectado y sigue solo en cuanto se conecta.
    /// Devuelve el error (texto y código fijo) o null si se continuó.
    /// </summary>
    public HostError? Continue(JournalSession session, string what)
    {
        try
        {
            var job = engine.Restore(session);
            if (job is not null) jobs.Add(job);
            if (session.Unfinished)
                feed.Note(HostTexts.Format("NoteSessionRestoredUnfinished", what, HostTexts.Plural("CountFiles", session.Files),
                    HostTexts.Plural("CountDevices", session.Targets.Count)), "acc");
            else
                feed.Note(HostTexts.Format("NoteSessionRestored", what), "acc");
            return null;
        }
        catch (ArgumentException e)
        {
            return HostTexts.Error("SessionCannotContinue", e.Message);
        }
    }
}
