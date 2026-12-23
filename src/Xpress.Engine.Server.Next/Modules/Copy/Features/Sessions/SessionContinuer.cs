using Xpress.Engine.Copy.Next;
using Xpress.Engine.Server.Next.Modules.Copy.Shared;
using Xpress.Engine.Server.Next.Shared;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Sessions;

/// <summary>
/// Sigue sesiones guardadas, de una en una: dos veces la misma no la sigue dos veces. La que se sigue deja de estar guardada,
/// que ahora es trabajo en curso.
/// </summary>
internal sealed class SessionContinuer(CopyEngine engine, SavedSessions sessions, RunningCopies running)
{
    /// <param name="Copies">Las copias con las que sigue.</param>
    internal sealed record Continued(IReadOnlyList<long> Copies);

    private readonly SemaphoreSlim _turn = new(1, 1);

    public Task<Result<Continued>> ContinueUnfinishedAsync() => ContinueAsync(() => sessions.Unfinished, sessions.Forget);

    public Task<Result<Continued>> ContinueNamedAsync(string name) => ContinueAsync(() => sessions.Find(name), () => sessions.Delete(name));

    /// <summary>Llegó un dispositivo con esta sesión: si hay algo guardado de ella, sigue solo.</summary>
    public async Task ContinueForAsync(Guid session)
    {
        bool Has(SavedSession saved) => saved.Targets.Any(t => t.Session == session);
        if (sessions.Previous is { } previous && Has(previous))
        {
            await ContinueAsync(() => previous, sessions.Forget);
            return;
        }
        if (sessions.Named().FirstOrDefault(s => Has(s.Session)) is { Name: { } name }) await ContinueNamedAsync(name);
    }

    private async Task<Result<Continued>> ContinueAsync(Func<Result<SavedSession>> find, Action done)
    {
        await _turn.WaitAsync();
        try
        {
            var session = find();
            if (!session.Ok) return session.Error;
            var copies = await engine.RestoreAsync(session.Data);
            foreach (var copy in copies) running.Add(copy);
            done();
            return new Continued([.. copies.Select(c => c.Id.Value)]);
        }
        finally { _turn.Release(); }
    }
}
