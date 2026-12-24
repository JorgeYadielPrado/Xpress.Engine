namespace Xpress.Engine.Copy.Tests.Scenarios;

/// <summary>
/// Una memoria que se desconecta y vuelve es la misma: nunca entra como otro destino. Le pasó a quien probaba la app; para eso lleva su <c>.xpress-session</c>.
/// </summary>
public sealed class SameStickScenarios
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(30);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly IReadOnlyList<(string, string)> _usb = [("SerialNumber", "AAA111"), ("VolumeSerial", "1234")];
    private static readonly TargetSetup _setup = new() { Isolated = true, Identity = _usb };

    private static async Task CopyAsync(IEngineUnderTest engine, TempDir src, TargetRef usb, string name) =>
        Assert.Equal(1, (await engine.Copy([src.File(name, 50_000)], [usb]).Completion.WaitAsync(_timeout, Ct)).Completed);

    /// <summary>Hay un solo destino, con la sesión de antes, y se le sigue copiando.</summary>
    private static async Task IsTheSameAsync(IEngineUnderTest engine, TempDir src, TargetRef back, Guid session, string root)
    {
        Assert.Equal(session, await engine.SessionAsync(back));
        Assert.Single(await engine.TargetsAsync());
        await CopyAsync(engine, src, back, "despues.bin");
        Assert.True(File.Exists(Path.Combine(root, "despues.bin")));
        Assert.Equal(["antes.bin", "despues.bin"], await engine.DeliveredAsync(back));
    }

    // Vuelve con otra letra antes de que el motor note que se fue.
    [Fact]
    public async Task Back_at_another_letter_before_anyone_noticed_it_left()
    {
        using var src = new TempDir("src");
        using var pc = new TempDir("pc");
        var (e, f) = (Path.Combine(pc.Path, "E"), Path.Combine(pc.Path, "F"));
        Directory.CreateDirectory(e);
        await using var engine = Engines.Create();
        var usb = await engine.AddTargetAsync(e, _setup);
        await CopyAsync(engine, src, usb, "antes.bin");
        var session = await engine.SessionAsync(usb);

        Directory.Move(e, f);
        await IsTheSameAsync(engine, src, await engine.AddTargetAsync(f, _setup), session, f);
    }

    // Recién conectada, está pero no deja leer su marca: no se sabe quién es, y no entra como otra. Luego sí.
    [Fact]
    public async Task Busy_when_it_comes_back()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Se hace con permisos de Unix");
        using var src = new TempDir("src");
        using var pc = new TempDir("pc");
        var (e, f) = (Path.Combine(pc.Path, "E"), Path.Combine(pc.Path, "F"));
        Directory.CreateDirectory(e);
        await using var engine = Engines.Create();
        var usb = await engine.AddTargetAsync(e, _setup);
        await CopyAsync(engine, src, usb, "antes.bin");
        var session = await engine.SessionAsync(usb);

        Directory.Move(e, f);
        var mark = Path.Combine(f, Assertions.SessionMarker);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(mark, UnixFileMode.None);
        }

        await Assert.ThrowsAnyAsync<IOException>(() => engine.AddTargetAsync(f, _setup));
        Assert.Single(await engine.TargetsAsync());
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(mark, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        await IsTheSameAsync(engine, src, await engine.AddTargetAsync(f, _setup), session, f);
    }

    // El tirón dejó la marca vacía: es de una copia nuestra, y con sus datos y sus ficheros es ella.
    [Fact]
    public async Task Its_mark_was_damaged_when_it_was_pulled_out()
    {
        using var src = new TempDir("src");
        using var pc = new TempDir("pc");
        var (e, f) = (Path.Combine(pc.Path, "E"), Path.Combine(pc.Path, "F"));
        Directory.CreateDirectory(e);
        await using var engine = Engines.Create();
        var usb = await engine.AddTargetAsync(e, _setup);
        await CopyAsync(engine, src, usb, "antes.bin");
        var session = await engine.SessionAsync(usb);

        Directory.Move(e, f);
        var limit = DateTime.UtcNow + _timeout;
        while (await engine.IsConnectedAsync(usb) && DateTime.UtcNow < limit)
        {
            await Task.Delay(20, Ct);
        }

        File.SetAttributes(Path.Combine(f, Assertions.SessionMarker), FileAttributes.Normal);
        await File.WriteAllBytesAsync(Path.Combine(f, Assertions.SessionMarker), [], Ct);
        await IsTheSameAsync(engine, src, await engine.AddTargetAsync(f, _setup), session, f);
    }

    // Una memoria clonada, con la marca copiada y las dos puestas: son dos.
    [Fact]
    public async Task A_clone_plugged_at_the_same_time_is_another()
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        await using var engine = Engines.Create();
        var usb = await engine.AddTargetAsync(a.Path, _setup);
        await CopyAsync(engine, src, usb, "antes.bin");
        File.Copy(Path.Combine(a.Path, Assertions.SessionMarker), Path.Combine(b.Path, Assertions.SessionMarker));
        var clone = await engine.AddTargetAsync(b.Path, _setup);
        Assert.NotEqual(await engine.SessionAsync(usb), await engine.SessionAsync(clone));
        Assert.Equal(2, (await engine.TargetsAsync()).Count);
    }
}
