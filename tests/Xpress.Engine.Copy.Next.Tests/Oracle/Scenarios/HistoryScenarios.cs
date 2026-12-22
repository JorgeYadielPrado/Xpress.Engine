namespace Xpress.Engine.Copy.Next.Tests.Oracle.Scenarios;

/// <summary>
/// F11 — «Hoy»: el historial de lo copiado, con su dispositivo, y que una ruta nunca se entregue (ni se cobre) dos
/// veces en la sesión. Del motor viejo: <c>HistoryTests</c> y lo de cobrar de <c>RecopyTests</c>.
/// </summary>
public sealed class HistoryScenarios
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static IEngineUnderTest New(EngineSetup setup) => Engines.Factories.Single(f => f.Name == "new").Create(setup);
    private static string In(string file) => Path.Combine("Show", file);

    private static string Show(TempDir src, int files = 3)
    {
        for (var i = 0; i < files; i++) src.File($"Show/e{i}.bin", 100_000, seed: i);
        return Path.Combine(src.Path, "Show");
    }

    private static async Task<IReadOnlyList<Noted>> HistoryAsync(IEngineUnderTest engine, string dir, int lines)
    {
        var limit = DateTime.UtcNow + TimeSpan.FromSeconds(20);
        while (true)
        {
            var read = engine.ReadHistory(dir);
            if (read.Count >= lines) return read;
            Assert.True(DateTime.UtcNow < limit, $"Solo {read.Count} de {lines} líneas");
            await Task.Delay(20, Ct);
        }
    }

    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Each_file_is_written_down_with_its_device_while_the_engine_runs(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        using var data = new TempDir("data");
        var dir = Path.Combine(data.Path, "historial");
        await using var engine = engines.Create(new EngineSetup { HistoryDir = dir });
        var target = await engine.AddTargetAsync(dst.Path, new TargetSetup { Identity = [("VolumeSerial", "1234")] });
        engine.SetLabels(target, new Dictionary<string, string> { ["name"] = "USB Ana" });
        await engine.Copy([Show(src)], [target]).Completion.WaitAsync(Timeout, Ct);

        var lines = await HistoryAsync(engine, dir, 3);
        Assert.Equal([In("e0.bin"), In("e1.bin"), In("e2.bin")], lines.Select(l => l.Path).Order(StringComparer.Ordinal));
        var session = await engine.SessionAsync(target);
        Assert.All(lines, l => Assert.Equal(("Copied", 100_000L, false, session, "1234", "USB Ana"), (l.Event, l.Size, l.IsRecopy, l.Session, l.Device["VolumeSerial"], l.Labels["name"])));
    }

    // Lo borraron y se tira otra vez: se copia, pero no es una entrega nueva. En los eventos y en el historial.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task A_path_is_delivered_once_however_many_times_it_is_copied(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        using var data = new TempDir("data");
        var show = Show(src, files: 2);
        await using var engine = engines.Create(new EngineSetup { HistoryDir = data.Path });
        var target = await engine.AddTargetAsync(dst.Path);
        await engine.Copy([show], [target]).Completion.WaitAsync(Timeout, Ct);
        Directory.Delete(Path.Combine(dst.Path, "Show"), recursive: true);
        var again = engine.Copy([show], [target]);
        Assert.Equal(new Outcome(2, 0, 0, 0), await again.Completion.WaitAsync(Timeout, Ct));

        Assert.Equal(["Recopy", "Recopy"], (await again.EventsAsync()).Where(e => e.Kind == "FileCompleted").Select(e => e.Code));
        var copied = (await HistoryAsync(engine, data.Path, 4)).Where(l => l.Event == "Copied").ToList();
        Assert.Equal((2, 2), (copied.Count(l => !l.IsRecopy), copied.Count(l => l.IsRecopy)));
    }

    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task A_failure_is_written_down_with_its_reason(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        using var data = new TempDir("data");
        await using var engine = engines.Create(new EngineSetup { HistoryDir = data.Path, Tap = new IoTap { BeforeWrite = () => throw new IOException("Error de E/S.") }, DeviceProbeWindow = TimeSpan.FromMilliseconds(100) });
        var target = await engine.AddTargetAsync(dst.Path);
        await engine.Copy([Show(src, files: 1)], [target], new CopySetup { Retries = 0 }).Completion.WaitAsync(Timeout, Ct);
        var line = Assert.Single(await HistoryAsync(engine, data.Path, 1));
        Assert.Equal(("Failed", In("e0.bin"), "Error de E/S."), (line.Event, line.Path, line.Reason));
    }

    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task What_a_mirror_deletes_is_written_down(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        using var data = new TempDir("data");
        dst.File("Show/sobra.bin", 500);
        await using var engine = engines.Create(new EngineSetup { HistoryDir = data.Path });
        await engine.Copy([Show(src, files: 1)], [await engine.AddTargetAsync(dst.Path)], new CopySetup { Mode = SyncMode.Mirror }).Completion.WaitAsync(Timeout, Ct);
        var line = Assert.Single(await HistoryAsync(engine, data.Path, 2), l => l.Event == "Deleted");
        Assert.Equal((In("sobra.bin"), 500L), (line.Path, line.Size));
    }

    // Lo que otro borra y renombra también queda, y renombrado sigue siendo una entrega ya hecha.
    [Fact]
    public async Task What_someone_else_changes_is_written_down_once()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        using var data = new TempDir("data");
        var show = Show(src);
        await using var engine = New(new EngineSetup { HistoryDir = data.Path });
        var target = await engine.AddTargetAsync(dst.Path);
        await engine.Copy([show], [target]).Completion.WaitAsync(Timeout, Ct);
        await using (var change = await ((CopyTarget)target.Handle).ChangeAsync(["Show"], cancel: Ct))
        {
            File.Delete(Path.Combine(dst.Path, In("e0.bin")));
            File.Move(Path.Combine(dst.Path, In("e1.bin")), Path.Combine(dst.Path, In("nuevo.bin")));
            change.Renamed(In("e1.bin"), In("nuevo.bin"));
        }
        await engine.Copy([show], [target], new CopySetup { Repeats = Repeated.CopyEveryPath }).Completion.WaitAsync(Timeout, Ct);
        var lines = (await HistoryAsync(engine, data.Path, 7)).Skip(3).ToList();
        Assert.Equal([("Moved", In("nuevo.bin")), ("Deleted", In("e0.bin"))], lines.Where(l => l.Event != "Copied").Select(l => (l.Event, l.Path)).OrderDescending());
        Assert.Equal(2, lines.Count(l => l is { Event: "Copied", IsRecopy: true }));   // e0 y e1, en rutas que ya se copiaron
    }

    // La sesión se guarda y se sigue: lo que se copió y se borró sigue sin ser una entrega nueva. Lo de antes no se repite.
    [Fact]
    public async Task It_is_still_delivered_once_after_a_saved_session()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        using var data = new TempDir("data");
        var show = Show(src, files: 2);
        var journal = Path.Combine(data.Path, "session.json");
        await using (var engine = New(new EngineSetup { JournalPath = journal }))
        {
            var target = await engine.AddTargetAsync(dst.Path);
            ((CopyTarget)target.Handle).SetLabels(new Dictionary<string, string> { ["name"] = "ANA" });
            await engine.Copy([show], [target]).Completion.WaitAsync(Timeout, Ct);
            File.Delete(Path.Combine(dst.Path, In("e0.bin")));
            await ((CopyTarget)target.Handle).RefreshAsync();
        }
        await using var again = New(new EngineSetup { HistoryDir = data.Path });
        await (await again.RestoreAsync(journal)).Completion.WaitAsync(Timeout, Ct);
        await again.Copy([show], [await again.AddTargetAsync(dst.Path)]).Completion.WaitAsync(Timeout, Ct);
        var line = Assert.Single(await HistoryAsync(again, data.Path, 1));
        Assert.Equal(("Copied", In("e0.bin"), true), (line.Event, line.Path, line.IsRecopy));
        Assert.Contains("ANA", File.ReadAllText(Directory.GetFiles(data.Path, "*.jsonl").Single()), StringComparison.Ordinal);   // lo que anotó la app del disco
    }

    // En el motor viejo, asegurar cada línea en el disco hizo la copia de pequeños trece veces más lenta.
    [Fact]
    public async Task It_does_not_slow_down_many_small_files()
    {
        using var src = new TempDir("src");
        using var data = new TempDir("data");
        for (var i = 0; i < 2_000; i++) src.File($"Show/f{i:0000}.bin", 2_048, seed: i);
        async Task<TimeSpan> CopyAsync(string? history)
        {
            using var dst = new TempDir("dst");
            await using var engine = New(new EngineSetup { HistoryDir = history });
            var target = await engine.AddTargetAsync(dst.Path);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            await engine.Copy([Path.Combine(src.Path, "Show")], [target]).Completion.WaitAsync(Timeout, Ct);
            return watch.Elapsed;
        }
        await CopyAsync(null);   // calentar
        var without = await CopyAsync(null);
        var with = await CopyAsync(data.Path);
        TestContext.Current.SendDiagnosticMessage($"sin historial {without.TotalSeconds:0.00} s, con {with.TotalSeconds:0.00} s");
        Assert.True(with < without * 2 + TimeSpan.FromSeconds(1), $"Con historial {with.TotalSeconds:0.00} s, sin él {without.TotalSeconds:0.00} s");
    }

    // Al cerrar no se pierde ninguna línea.
    [Fact]
    public async Task Everything_is_on_disk_after_closing()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        using var data = new TempDir("data");
        for (var i = 0; i < 1_500; i++) src.File($"Show/f{i:0000}.bin", 100, seed: i);
        var engine = New(new EngineSetup { HistoryDir = data.Path });
        await engine.Copy([Path.Combine(src.Path, "Show")], [await engine.AddTargetAsync(dst.Path)]).Completion.WaitAsync(Timeout, Ct);
        await engine.DisposeAsync();
        Assert.Equal(1_500, engine.ReadHistory(data.Path).Count);
    }
}
