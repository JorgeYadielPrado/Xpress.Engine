using Xpress.Engine.Copy;
using Xpress.Engine.Host.Services;

namespace Xpress.Engine.Host.Tests;

/// <summary>
/// La sesión de la vez anterior: lo sin terminar se pregunta; lo terminado no, pero se guarda para que
/// un dispositivo que vuelve con su marca recupere su sesión con lo copiado.
/// </summary>
public sealed class SessionsTests : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly string _dir = Directory.CreateTempSubdirectory("xpress-sessions-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Folder(string name)
    {
        var path = Path.Combine(_dir, name);
        Directory.CreateDirectory(path);
        return path;
    }

    private async Task<Guid> CopyFinishedAsync(Sessions sessions, string device)
    {
        var src = Folder("src-" + Path.GetFileName(device));
        await File.WriteAllBytesAsync(Path.Combine(src, "a.bin"), new byte[1000], Ct);
        await File.WriteAllBytesAsync(Path.Combine(src, "b.bin"), new byte[2000], Ct);
        await using var engine = CopyEngine.Create(new EngineOptions { Storage = new() { JournalPath = sessions.JournalPath } });
        var target = engine.AddTarget(device);
        await engine.Copy([src], [target]).Completion.WaitAsync(TimeSpan.FromSeconds(30), Ct);
        return target.SessionId;
    }

    [Fact]
    public async Task A_finished_session_is_not_asked_about_but_is_kept_to_recognise_its_device()
    {
        var sessions = new Sessions(Folder("data"));
        var usb = Folder("usb");
        var first = await CopyFinishedAsync(sessions, usb);

        sessions.TakePrevious();
        Assert.Null(sessions.Recovery());                       // nada «sin terminar» que preguntar
        var previous = sessions.Previous();
        Assert.NotNull(previous);
        Assert.Equal(2, Assert.Single(previous.Targets, t => t.SessionId == first).Delivered.Count);

        // Otro arranque sin ese dispositivo y con otra copia terminada: se recuerdan las dos.
        var other = Folder("other");
        var second = await CopyFinishedAsync(sessions, other);
        sessions.TakePrevious();
        Assert.Null(sessions.Recovery());
        var kept = sessions.Previous()!.Targets.Select(t => t.SessionId).ToHashSet();
        Assert.Equal(2, kept.Count);
        Assert.Contains(first, kept);
        Assert.Contains(second, kept);
        // Lo terminado no se puede guardar como «copia sin terminar».
        Assert.NotNull(sessions.SaveRecovery("x", replace: false));
    }

    [Fact]
    public async Task A_finished_session_past_the_chosen_validity_is_forgotten()
    {
        var sessions = new Sessions(Folder("data"));
        var first = await CopyFinishedAsync(sessions, Folder("usb"));
        sessions.TakePrevious();

        // Al arrancar otra vez con una validez más corta que lo que pasó, la anterior ya no se recuerda.
        var second = await CopyFinishedAsync(sessions, Folder("other"));
        sessions.TakePrevious(TimeSpan.FromTicks(1));

        var kept = sessions.Previous()!.Targets.Select(t => t.SessionId).ToList();
        Assert.Equal([second], kept);
        Assert.DoesNotContain(first, kept);
    }
}
