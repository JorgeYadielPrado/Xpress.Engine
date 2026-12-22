namespace Xpress.Engine.Copy.Next.Tests.Oracle.Scenarios;

/// <summary>
/// F9 — Cerrar, apagón y seguir (plan §5): lo pendiente se continúa, lo entregado no se repite ni se pierde de
/// la cuenta, y cada disco vuelve por su marca. Del motor viejo: <c>JournalTests</c>. Cada motor escribe y lee
/// su propio diario.
/// </summary>
public sealed class SessionScenarios
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string MakeShow(TempDir src, int files = 8)
    {
        for (var i = 0; i < files; i++) src.File($"Show/e{i}.bin", 200_000, seed: i);
        return Path.Combine(src.Path, "Show");
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition, string what)
    {
        var limit = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (!await condition())
        {
            Assert.True(DateTime.UtcNow < limit, $"No se cumplió: {what}");
            await Task.Delay(20, Ct);
        }
    }

    /// <summary>
    /// Copia hasta que el diario recoge <paramref name="done"/> entregados, sin dejar que pase de ahí, y se lo lleva tal como estaba:
    /// lo que quedaría tras un apagón. Luego cierra. Devuelve la copia del diario.
    /// </summary>
    private static async Task<string> CutAsync(EngineFactory engines, string show, TempDir data, int done, CopySetup? setup, params string[] roots)
    {
        var journal = Path.Combine(data.Path, "session.json");
        var cut = Path.Combine(data.Path, "corte.json");
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writes = 0;
        var tap = new IoTap { BeforeWrite = async () =>
        {
            if (Interlocked.Increment(ref writes) > done + 1) await hold.Task;   // no depende de lo rápido que vaya el equipo
            await Task.Delay(100);
        } };
        await using var engine = engines.Create(new EngineSetup { JournalPath = journal, Tap = tap });
        var targets = new List<TargetRef>();
        foreach (var root in roots) targets.Add(await engine.AddTargetAsync(root));
        engine.Copy([show], targets, setup);
        await WaitUntilAsync(() =>
        {
            if (File.Exists(journal)) File.Copy(journal, cut, overwrite: true);
            return Task.FromResult(engine.ReadJournal(cut) is { } s && s.Delivered >= done);
        }, "el diario recoge lo entregado");
        hold.SetResult();
        return cut;
    }

    // Flujo 3: apagón. Lo completo no se vuelve a copiar y la cuenta sale entera.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task A_copy_cut_by_a_power_loss_is_continued(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        using var data = new TempDir("data");
        var show = MakeShow(src);
        var cut = await CutAsync(engines, show, data, 5, null, a.Path, b.Path);
        var there = Assertions.Files(a.Path).Concat(Assertions.Files(b.Path)).Count(f => f.EndsWith(".bin", StringComparison.Ordinal));
        var session = File.ReadAllLines(Path.Combine(a.Path, Assertions.SessionMarker))[1];
        var journal = Path.Combine(data.Path, "nuevo.json");

        await using var engine = engines.Create(new EngineSetup { JournalPath = journal });
        Assert.True(engine.ReadJournal(cut) is { Unfinished: true, Pending: > 0 });
        await (await engine.RestoreAsync(cut)).Completion.WaitAsync(Timeout, Ct);

        foreach (var root in new[] { a.Path, b.Path })
        {
            Assertions.SameTree(show, Path.Combine(root, "Show"));
            Assertions.NoPartials(root);
        }
        await WaitUntilAsync(() => Task.FromResult(engine.Started.Count + there == 16), "solo se copia lo que faltaba");
        Assert.Equal(2, (await engine.TargetsAsync()).Count);
        Assert.Equal(session, File.ReadAllLines(Path.Combine(a.Path, Assertions.SessionMarker))[1]);
        // Terminado, el diario se queda con lo entregado, para reconocer los discos.
        await WaitUntilAsync(() => Task.FromResult(engine.ReadJournal(journal) is { Delivered: 16, Unfinished: false }), "el diario se queda con lo entregado");
    }

    // Flujo 1 y 2: cerrar a mitad guarda lo pendiente, no lo da por cancelado.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Closing_in_the_middle_keeps_what_is_pending(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var data = new TempDir("data");
        var show = MakeShow(src);
        await CutAsync(engines, show, data, 2, null, a.Path);

        var journal = Path.Combine(data.Path, "session.json");
        await using var engine = engines.Create(new EngineSetup());
        var saved = engine.ReadJournal(journal);
        Assert.NotNull(saved);
        Assert.True(saved.Pending > 0);
        Assert.True(saved.Pending + saved.Delivered >= 8);

        await (await engine.RestoreAsync(journal)).Completion.WaitAsync(Timeout, Ct);
        Assertions.SameTree(show, Path.Combine(a.Path, "Show"));
        Assertions.NoPartials(a.Path);
    }

    // El disco no está al seguir: espera, y sigue solo cuando aparece. En otra ruta, al registrarla.
    [Theory, MemberData(nameof(Engines.WithIsolation), MemberType = typeof(Engines))]
    public async Task A_device_that_is_not_there_waits_and_continues_when_it_appears(EngineFactory engines, bool elsewhere)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var data = new TempDir("data");
        var show = MakeShow(src);
        var cut = await CutAsync(engines, show, data, 2, null, a.Path);
        var away = Path.Combine(data.Path, "fuera");
        Directory.Move(a.Path, away);

        await using var engine = engines.Create(new EngineSetup());
        var job = await engine.RestoreAsync(cut);
        await Task.Delay(1500, Ct);
        Assert.False(job.Completion.IsCompleted);
        Assert.False(Directory.Exists(a.Path));                               // el motor nunca crea la raíz

        if (elsewhere) await engine.AddTargetAsync(away);
        else Directory.Move(away, a.Path);
        await job.Completion.WaitAsync(Timeout, Ct);
        Assertions.SameTree(show, Path.Combine(elsewhere ? away : a.Path, "Show"));
        Assert.Single(await engine.TargetsAsync());
    }

    // La app lo registra al arrancar, antes de «Continuar»: es el mismo, con lo suyo.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task A_device_registered_before_restoring_gets_its_session_back(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var data = new TempDir("data");
        var show = MakeShow(src);
        var cut = await CutAsync(engines, show, data, 2, null, a.Path);

        await using var engine = engines.Create(new EngineSetup());
        await engine.AddTargetAsync(a.Path);
        await (await engine.RestoreAsync(cut)).Completion.WaitAsync(Timeout, Ct);
        Assertions.SameTree(show, Path.Combine(a.Path, "Show"));
        var again = await engine.AddTargetAsync(a.Path);
        Assert.Equal([again.Handle], await engine.TargetsAsync());
        Assert.Equal(8, (await engine.DeliveredAsync(again)).Count);
    }

    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Loading_the_same_session_twice_adds_nothing(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var data = new TempDir("data");
        var show = MakeShow(src);
        var cut = await CutAsync(engines, show, data, 2, null, a.Path);

        await using var engine = engines.Create(new EngineSetup());
        var first = await engine.RestoreAsync(cut);
        var second = await engine.RestoreAsync(cut);
        await Task.WhenAll(first.Completion, second.Completion).WaitAsync(Timeout, Ct);
        var target = await engine.AddTargetAsync(a.Path);
        Assert.Single(await engine.TargetsAsync());
        Assert.Equal(8, (await engine.DeliveredAsync(target)).Count);
        Assertions.SameTree(show, Path.Combine(a.Path, "Show"));
        Assertions.NoPartials(a.Path);
    }

    // El origen cambió después: lo que hay en el disco es viejo y se copia la versión de ahora.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task A_source_changed_since_then_is_copied_again(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var data = new TempDir("data");
        var show = MakeShow(src);
        var cut = await CutAsync(engines, show, data, 2, null, a.Path);
        var last = Path.Combine(show, "e7.bin");
        var there = Path.Combine(a.Path, "Show", "e7.bin");
        Assert.False(File.Exists(there));
        File.Copy(last, there);                                              // llegó justo antes del apagón
        File.SetLastWriteTimeUtc(there, File.GetLastWriteTimeUtc(last));
        var old = File.GetLastWriteTimeUtc(last);
        src.File("Show/e7.bin", 200_000, seed: 99);
        File.SetLastWriteTimeUtc(last, old.AddMinutes(5));

        await using var engine = engines.Create(new EngineSetup());
        await (await engine.RestoreAsync(cut)).Completion.WaitAsync(Timeout, Ct);
        Assertions.SameTree(show, Path.Combine(a.Path, "Show"));
    }

    // Lo fallido vuelve como fallido, lo que no cabía sigue esperando sitio, y el alias también vuelve.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Failures_no_room_and_the_alias_come_back(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var data = new TempDir("data");
        var journal = Path.Combine(data.Path, "session.json");
        src.File("Show/1.bin", 100_000, seed: 1);
        src.File("Show/2.bin", 100_000, seed: 2);
        src.File("Show/3.bin", 500_000, seed: 3);
        var show = Path.Combine(src.Path, "Show");
        var full = OperatingSystem.IsWindows() ? unchecked((int)0x80070070) : 28;
        var writes = 0;
        await using (var engine = engines.Create(new EngineSetup
        {
            JournalPath = journal, FreeSpace = _ => 450_000,
            Tap = new IoTap { BeforeWrite = () => Interlocked.Increment(ref writes) == 2 ? throw new IOException("lleno", full) : Task.CompletedTask },
        }))
        {
            var target = await engine.AddTargetAsync(a.Path, new TargetSetup { ManualNoRoom = true });
            engine.SetAlias(target, "Ana");
            Assert.Equal(new Outcome(1, 0, 1, 0, NoRoom: 1), await engine.Copy([show], [target]).Completion.WaitAsync(Timeout, Ct));
        }

        await using var again = engines.Create(new EngineSetup { FreeSpace = _ => 10_000_000 });
        Assert.Equal(new Saved(1, 0, 1, 1, 0, true), again.ReadJournal(journal));
        await (await again.RestoreAsync(journal)).Completion.WaitAsync(Timeout, Ct);
        var back = await again.AddTargetAsync(a.Path);
        Assert.Equal("ANA", await again.AliasAsync(back));
        Assert.Equal(["Done", "Failed", "NoRoom"], (await again.WorkAsync(back)).Select(w => w.State).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(again.Seen, e => e.Kind is "FileFailed" or "FileCompleted");   // ya se avisó cuando pasó

        await again.RetryFailedAsync(back);
        await (await again.RequeueNoRoomAsync(back))!.Completion.WaitAsync(Timeout, Ct);
        await WaitUntilAsync(async () => (await again.DeliveredAsync(back)).Count == 3, "se copia todo");
        Assertions.SameTree(show, Path.Combine(a.Path, "Show"));
    }

    // Flujo 5: un apagón nunca quita un origen antes de tiempo, y al seguir se termina de mover.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task A_move_cut_in_the_middle_is_finished_and_nothing_else_loses_its_source(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var reference = new TempDir("ref");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        using var data = new TempDir("data");
        var show = MakeShow(src, 4);
        MakeShow(reference, 4);
        var kept = src.File("Copia/solo.bin", 200_000, seed: 50);             // de otra tirada, que solo copia
        var journal = Path.Combine(data.Path, "session.json");
        var cut = Path.Combine(data.Path, "corte.json");
        await using (var engine = engines.Create(new EngineSetup { JournalPath = journal }))
        {
            var ta = await engine.AddTargetAsync(a.Path);
            var tb = await engine.AddTargetAsync(b.Path);
            await engine.Copy([src.File("marca.bin", 10)], [tb]).Completion.WaitAsync(Timeout, Ct);   // que B tenga su marca
            engine.Pause(tb);
            engine.Copy([show], [ta, tb], new CopySetup { Move = true });
            engine.Copy([Path.Combine(src.Path, "Copia")], [tb]);
            await WaitUntilAsync(() =>
            {
                if (File.Exists(journal)) File.Copy(journal, cut, overwrite: true);
                return Task.FromResult(engine.ReadJournal(cut) is { Moves: 4, Delivered: 5, Pending: 5 });
            }, "el diario recoge lo movido a medias");
        }
        Assert.Equal(4, Assertions.Files(show).Count);

        await using var again = engines.Create(new EngineSetup());
        var result = await (await again.RestoreAsync(cut)).Completion.WaitAsync(Timeout, Ct);

        Assert.Equal(4, result.Removed);
        Assert.False(Directory.Exists(show));
        Assertions.SameTree(Path.Combine(reference.Path, "Show"), Path.Combine(b.Path, "Show"));
        await Task.Delay(300, Ct);
        Assert.True(File.Exists(kept));                                       // solo se copiaba: su origen se queda
        Assert.True(File.Exists(Path.Combine(b.Path, "Copia", "solo.bin")));
    }

    // Al seguir, un fichero para dos discos se lee una vez para los dos.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task What_two_disks_were_missing_is_read_once(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        using var data = new TempDir("data");
        for (var i = 0; i < 4; i++) src.File($"Show/e{i}.bin", 2_000_000, seed: i);
        var journal = Path.Combine(data.Path, "session.json");
        await using (var engine = engines.Create(new EngineSetup { JournalPath = journal }))
        {
            var ta = await engine.AddTargetAsync(a.Path);
            var tb = await engine.AddTargetAsync(b.Path);
            await engine.Copy([src.File("marca.bin", 10)], [ta, tb]).Completion.WaitAsync(Timeout, Ct);
            engine.PauseAll();
            engine.Copy([Path.Combine(src.Path, "Show")], [ta, tb]);
            await WaitUntilAsync(async () => await engine.WorkCountAsync(ta) == 5 && await engine.WorkCountAsync(tb) == 5, "en cola");
        }

        var tap = new IoTap();
        await using var again = engines.Create(new EngineSetup { Tap = tap, SharedChunk = 4_000_000 });
        await (await again.RestoreAsync(journal)).Completion.WaitAsync(Timeout, Ct);
        Assert.Equal((4, 8), (tap.Reads, tap.Writes));
    }

    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task A_damaged_or_missing_journal_is_ignored(EngineFactory engines)
    {
        using var data = new TempDir("data");
        var path = Path.Combine(data.Path, "session.json");
        await using var engine = engines.Create(new EngineSetup());
        Assert.Null(engine.ReadJournal(path));
        foreach (var text in new[] { "", "basura", "{}", "{\"SavedAt\":\"2026-01-01T00:00:00Z\",\"SavedUtc\":\"2026-01-01T00:00:00Z\",\"Moves\":[],\"Targets\":[{}]}", "{\"Targets\":[{\"Session" })
        {
            File.WriteAllText(path, text);
            Assert.Null(engine.ReadJournal(path));
        }
    }

    // Solo el nuevo: sus parciales tienen nombre propio en cada intento (el viejo pisa el suyo). Los que dejó un
    // apagón se quitan al volver a esa carpeta; los de quien escribe ahora y los del usuario, no.
    [Fact]
    public async Task Partials_left_by_a_power_loss_are_removed_when_copying_there_again()
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        var show = MakeShow(src);
        var orphan = a.File("Show/e1.bin.0123abcd.xpart", 5_000);
        var gone = a.File("Show/ya-no-se-copia.bin.89abcdef.xpart", 5_000);
        var users = a.File("Show/mio.xpart", 10);
        var busy = a.File("Show/otro.bin.ffffffff.xpart", 10);
        using var writing = File.OpenHandle(busy, FileMode.Open, FileAccess.Write, FileShare.None);
        await using var engine = Engines.Factories.Single(f => f.Name == "new").Create(new EngineSetup());
        await engine.Copy([show], [await engine.AddTargetAsync(a.Path)]).Completion.WaitAsync(Timeout, Ct);

        Assert.False(File.Exists(orphan));
        Assert.False(File.Exists(gone));
        Assert.True(File.Exists(users));
        Assert.True(File.Exists(busy));
    }

    // Solo el nuevo: el origen no está al seguir (su disco sin enchufar). Espera; no se pierde ni falla.
    [Fact]
    public async Task What_was_pending_waits_for_a_source_that_is_not_there_yet()
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var data = new TempDir("data");
        var show = MakeShow(src);
        var volume = src.Path;
        var journal = Path.Combine(data.Path, "session.json");
        var engines = Engines.Factories.Single(f => f.Name == "new");
        await using (var engine = engines.Create(new EngineSetup { JournalPath = journal, VolumeOf = _ => volume }))
        {
            var target = await engine.AddTargetAsync(a.Path);
            await engine.Copy([src.File("marca.bin", 10)], [target]).Completion.WaitAsync(Timeout, Ct);
            engine.Pause(target);
            engine.Copy([show], [target]);
            await WaitUntilAsync(async () => await engine.WorkCountAsync(target) == 9, "en cola");
        }
        var away = src.Path + ".fuera";
        Directory.Move(src.Path, away);

        await using var again = engines.Create(new EngineSetup { VolumeOf = _ => volume, SourceProbeEvery = TimeSpan.FromMilliseconds(50) });
        var job = await again.RestoreAsync(journal);
        await Task.Delay(500, Ct);
        Assert.False(job.Completion.IsCompleted);
        Directory.Move(away, src.Path);

        Assert.Equal(new Outcome(8, 0, 0, 0), await job.Completion.WaitAsync(Timeout, Ct));
        Assertions.SameTree(show, Path.Combine(a.Path, "Show"));
    }
}
