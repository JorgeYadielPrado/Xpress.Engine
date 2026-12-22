namespace Xpress.Engine.Copy.Next.Tests.Oracle.Scenarios;

/// <summary>
/// Una memoria que se desconecta y vuelve es la misma: nunca entra como otro destino. Le pasó a quien probaba la app con el
/// motor viejo (22-12-2026); para eso lleva su <c>.xpress-session</c>.
/// </summary>
public sealed class SameStickScenarios
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly IReadOnlyList<(string, string)> Usb = [("SerialNumber", "AAA111"), ("VolumeSerial", "1234")];
    private static readonly TargetSetup Setup = new() { Isolated = true, Identity = Usb };

    private static async Task CopyAsync(IEngineUnderTest engine, TempDir src, TargetRef usb, string name) =>
        Assert.Equal(1, (await engine.Copy([src.File(name, 50_000)], [usb]).Completion.WaitAsync(Timeout, Ct)).Completed);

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
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Back_at_another_letter_before_anyone_noticed_it_left(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var pc = new TempDir("pc");
        var (e, f) = (Path.Combine(pc.Path, "E"), Path.Combine(pc.Path, "F"));
        Directory.CreateDirectory(e);
        await using var engine = engines.Create();
        var usb = await engine.AddTargetAsync(e, Setup);
        await CopyAsync(engine, src, usb, "antes.bin");
        var session = await engine.SessionAsync(usb);

        Directory.Move(e, f);
        await IsTheSameAsync(engine, src, await engine.AddTargetAsync(f, Setup), session, f);
    }

    // Recién conectada, está pero no deja leer su marca: no se sabe quién es, y no entra como otra. Luego sí.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Busy_when_it_comes_back(EngineFactory engines)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Se hace con permisos de Unix");
        using var src = new TempDir("src");
        using var pc = new TempDir("pc");
        var (e, f) = (Path.Combine(pc.Path, "E"), Path.Combine(pc.Path, "F"));
        Directory.CreateDirectory(e);
        await using var engine = engines.Create();
        var usb = await engine.AddTargetAsync(e, Setup);
        await CopyAsync(engine, src, usb, "antes.bin");
        var session = await engine.SessionAsync(usb);

        Directory.Move(e, f);
        var mark = Path.Combine(f, Assertions.SessionMarker);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(mark, UnixFileMode.None);
        await Assert.ThrowsAnyAsync<IOException>(() => engine.AddTargetAsync(f, Setup));
        Assert.Single(await engine.TargetsAsync());
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(mark, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        await IsTheSameAsync(engine, src, await engine.AddTargetAsync(f, Setup), session, f);
    }

    // El tirón dejó la marca vacía: es de una copia nuestra, y con sus datos y sus ficheros es ella.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Its_mark_was_damaged_when_it_was_pulled_out(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var pc = new TempDir("pc");
        var (e, f) = (Path.Combine(pc.Path, "E"), Path.Combine(pc.Path, "F"));
        Directory.CreateDirectory(e);
        await using var engine = engines.Create();
        var usb = await engine.AddTargetAsync(e, Setup);
        await CopyAsync(engine, src, usb, "antes.bin");
        var session = await engine.SessionAsync(usb);

        Directory.Move(e, f);
        var limit = DateTime.UtcNow + Timeout;
        while (await engine.IsConnectedAsync(usb) && DateTime.UtcNow < limit) await Task.Delay(20, Ct);
        File.SetAttributes(Path.Combine(f, Assertions.SessionMarker), FileAttributes.Normal);
        await File.WriteAllBytesAsync(Path.Combine(f, Assertions.SessionMarker), [], Ct);
        await IsTheSameAsync(engine, src, await engine.AddTargetAsync(f, Setup), session, f);
    }

    // Una memoria clonada, con la marca copiada y las dos puestas: son dos.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task A_clone_plugged_at_the_same_time_is_another(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        await using var engine = engines.Create();
        var usb = await engine.AddTargetAsync(a.Path, Setup);
        await CopyAsync(engine, src, usb, "antes.bin");
        File.Copy(Path.Combine(a.Path, Assertions.SessionMarker), Path.Combine(b.Path, Assertions.SessionMarker));
        var clone = await engine.AddTargetAsync(b.Path, Setup);
        Assert.NotEqual(await engine.SessionAsync(usb), await engine.SessionAsync(clone));
        Assert.Equal(2, (await engine.TargetsAsync()).Count);
    }
}
