namespace Xpress.Engine.Copy.Next.Tests.Oracle.Scenarios;

/// <summary>
/// F6 — No cabe (plan §5): se copia en orden hasta donde cabe; desde el primero que no, ese y los que lo
/// siguen esperan en «No caben», que no es un fallo. Vuelven a mano o solos cuando hay sitio, se quitan o
/// se vacían. Del motor viejo: <c>NoRoomTests</c>. El espacio es de mentira: una capacidad menos lo que hay.
/// </summary>
public sealed class NoRoomScenarios
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class Disk(long capacity)
    {
        private long _capacity = capacity;
        public long Capacity { set => Volatile.Write(ref _capacity, value); }

        public long? Free(string root) => Math.Max(0, Volatile.Read(ref _capacity) - Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Sum(f => { try { return new FileInfo(f).Length; } catch (IOException) { return 0; } }));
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

    private static string MakeShow(TempDir src, params long[] sizes)
    {
        for (var i = 0; i < sizes.Length; i++) src.File($"Show/{Name(i)}", sizes[i], seed: i);
        return Path.Combine(src.Path, "Show");
    }

    private static string Name(int i) => $"{i + 1} {(char)('A' + i)}.bin";
    private static string Rel(int i) => Path.Combine("Show", Name(i));

    private static async Task<string[]> Waiting(IEngineUnderTest engine, TargetRef target) =>
        [.. (await engine.NoRoomAsync(target)).Select(n => n.Path)];

    // El orden del corte es el de la lista: el natural («Cap 2» antes que «Cap 10»), y así se copia.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task A_drop_is_queued_and_copied_in_natural_order(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        foreach (var name in new[] { "Cap 10", "Cap 2", "Cap 1" }) src.File($"Serie/{name}.bin", 10_000, seed: name.Length);
        await using var engine = engines.Create(new EngineSetup());
        var target = await engine.AddTargetAsync(dst.Path, new TargetSetup { Isolated = true });
        engine.Pause(target);

        var job = engine.Copy([Path.Combine(src.Path, "Serie")], [target]);
        await WaitUntilAsync(async () => await engine.WorkCountAsync(target) == 3, "se encola todo");
        string[] natural = ["Cap 1.bin", "Cap 2.bin", "Cap 10.bin"];
        Assert.Equal(natural, (await engine.WorkAsync(target)).Select(w => Path.GetFileName(w.Path)));

        engine.Resume(target);
        await job.Completion.WaitAsync(Timeout, Ct);
        Assert.Equal(natural, (await job.EventsAsync()).Where(e => e.Kind == "FileCompleted").Select(e => Path.GetFileName(e.Path)));
    }

    // Flujo 1: entra A; B no cabe, y C cabría pero va detrás de B (no se salta capítulos).
    [Theory, MemberData(nameof(Engines.WithIsolation), MemberType = typeof(Engines))]
    public async Task What_does_not_fit_is_cut_in_order_and_is_no_failure(EngineFactory engines, bool isolated)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = MakeShow(src, 100_000, 500_000, 200_000);
        await using var engine = engines.Create(new EngineSetup { FreeSpace = new Disk(450_000).Free, FreeSpaceInterval = TimeSpan.FromMilliseconds(50) });
        var target = await engine.AddTargetAsync(dst.Path, new TargetSetup { Isolated = isolated });

        var job = engine.Copy([show], [target]);

        Assert.Equal(new Outcome(1, 0, 0, 0, NoRoom: 2), await job.Completion.WaitAsync(Timeout, Ct));
        Assert.Equal([Rel(0)], Assertions.Files(dst.Path).Select(f => f.Replace('/', Path.DirectorySeparatorChar)));
        Assert.Equal([Rel(1), Rel(2)], await Waiting(engine, target));
        Assert.Equal([Rel(0)], await engine.DeliveredAsync(target));      // los contadores dicen lo que hay
        var work = await engine.WorkAsync(target);
        Assert.Equal(["Done", "NoRoom", "NoRoom"], work.Select(w => w.State));
        var events = await job.EventsAsync();
        Assert.DoesNotContain(events, e => e.Kind == "FileFailed");
        Assert.Equal(("2", "700000"), Assert.Single(events, e => e.Kind == "FilesNoRoom") is var cut ? (cut.Code, cut.Text) : default);

        await Task.Delay(400, Ct);                                          // sigue sin caber: no se mueve solo
        Assert.DoesNotContain(engine.Seen, e => e.Kind == "NoRoomRequeued");
        Assert.Equal(2, (await engine.NoRoomAsync(target)).Count);
    }

    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task What_is_already_queued_counts_against_the_free_space(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        src.File("One/a.bin", 300_000, seed: 1);
        src.File("Two/b.bin", 200_000, seed: 2);
        await using var engine = engines.Create(new EngineSetup { FreeSpace = new Disk(450_000).Free });
        var target = await engine.AddTargetAsync(dst.Path);
        engine.Pause(target);

        var first = engine.Copy([Path.Combine(src.Path, "One")], [target]);
        var second = engine.Copy([Path.Combine(src.Path, "Two")], [target]);
        await WaitUntilAsync(async () => (await engine.NoRoomAsync(target)).Count == 1, "la segunda no cabe: la primera ya ocupa su sitio");

        engine.Resume(target);
        Assert.Equal(new Outcome(1, 0, 0, 0), await first.Completion.WaitAsync(Timeout, Ct));
        Assert.Equal(new Outcome(0, 0, 0, 0, NoRoom: 1), await second.Completion.WaitAsync(Timeout, Ct));
        Assert.Equal([Path.Combine("Two", "b.bin")], await Waiting(engine, target));
    }

    // Cada disco con lo suyo: el que tiene sitio lo recibe todo aunque el otro no.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task A_full_disk_does_not_cut_the_others(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var small = new TempDir("small");
        using var big = new TempDir("big");
        var show = MakeShow(src, 100_000, 500_000, 200_000);
        await using var engine = engines.Create(new EngineSetup { FreeSpace = root => new Disk(root == small.Path ? 450_000 : 50_000_000).Free(root) });
        var a = await engine.AddTargetAsync(small.Path);
        var b = await engine.AddTargetAsync(big.Path);

        Assert.Equal(new Outcome(4, 0, 0, 0, NoRoom: 2), await engine.Copy([show], [a, b]).Completion.WaitAsync(Timeout, Ct));
        Assertions.SameTree(show, Path.Combine(big.Path, "Show"));
        Assert.Empty(await engine.NoRoomAsync(b));
    }

    // Se elige cuál: ese entra aunque vaya detrás, y los demás siguen esperando.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Only_the_chosen_one_is_requeued(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = MakeShow(src, 100_000, 500_000, 200_000);
        var disk = new Disk(450_000);
        await using var engine = engines.Create(new EngineSetup { FreeSpace = disk.Free });
        var target = await engine.AddTargetAsync(dst.Path, new TargetSetup { ManualNoRoom = true });
        await engine.Copy([show], [target]).Completion.WaitAsync(Timeout, Ct);
        Assert.Equal([Rel(1), Rel(2)], await Waiting(engine, target));

        var job = await engine.RequeueNoRoomAsync(target, Rel(2));
        Assert.Equal(new Outcome(1, 0, 0, 0), await job!.Completion.WaitAsync(Timeout, Ct));
        Assert.Equal([Rel(1)], await Waiting(engine, target));
        Assert.Null(await engine.RequeueNoRoomAsync(target, "no está"));
    }

    // Flujo 2, a mano: entra lo que ahora cabe y el resto vuelve a la lista.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Requeue_by_hand_copies_what_now_fits(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = MakeShow(src, 100_000, 500_000, 200_000);
        var disk = new Disk(450_000);
        await using var engine = engines.Create(new EngineSetup { FreeSpace = disk.Free });
        var target = await engine.AddTargetAsync(dst.Path, new TargetSetup { ManualNoRoom = true });
        await engine.Copy([show], [target]).Completion.WaitAsync(Timeout, Ct);

        disk.Capacity = 700_000;                                            // sitio para B, no para C
        var job = await engine.RequeueNoRoomAsync(target);
        Assert.NotNull(job);
        Assert.Equal(new Outcome(1, 0, 0, 0, NoRoom: 1), await job.Completion.WaitAsync(Timeout, Ct));
        Assert.Equal([Rel(2)], await Waiting(engine, target));
        await WaitUntilAsync(() => Task.FromResult(engine.Seen.Any(e => e is { Kind: "NoRoomRequeued", Code: "Manual", Text: "2" })), "aviso");

        disk.Capacity = 10_000_000;
        await (await engine.RequeueNoRoomAsync(target))!.Completion.WaitAsync(Timeout, Ct);
        Assert.Empty(await engine.NoRoomAsync(target));
        Assertions.SameTree(show, Path.Combine(dst.Path, "Show"));
        Assertions.NoPartials(dst.Path);
        Assert.Null(await engine.RequeueNoRoomAsync(target));               // nada más que volver a encolar
        Assert.Equal(3, (await engine.DeliveredAsync(target)).Count);
    }

    // Flujo 2, solo: alguien borra en el disco sin avisar; se nota y entra lo que esperaba.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task When_free_space_grows_what_waited_enters_by_itself(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = MakeShow(src, 100_000, 300_000, 200_000);
        await using var engine = engines.Create(new EngineSetup { FreeSpace = new Disk(450_000).Free, FreeSpaceInterval = TimeSpan.FromMilliseconds(50) });
        var target = await engine.AddTargetAsync(dst.Path);
        Assert.Equal(new Outcome(2, 0, 0, 0, NoRoom: 1), await engine.Copy([show], [target]).Completion.WaitAsync(Timeout, Ct));

        File.Delete(Path.Combine(dst.Path, Rel(1)));

        await WaitUntilAsync(() => Task.FromResult(File.Exists(Path.Combine(dst.Path, Rel(2)))), "C se copia solo");
        await WaitUntilAsync(async () => (await engine.WorkAsync(target)).All(w => w.State == "Done"), "copiado");
        Assert.Empty(await engine.NoRoomAsync(target));
        Assert.Contains(engine.Seen, e => e is { Kind: "NoRoomRequeued", Code: "Auto" });
        Assertions.SameFile(Path.Combine(show, Name(2)), Path.Combine(dst.Path, Rel(2)));
    }

    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task With_auto_requeue_off_nothing_moves_by_itself(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = MakeShow(src, 100_000, 300_000, 200_000);
        await using var engine = engines.Create(new EngineSetup { FreeSpace = new Disk(450_000).Free, FreeSpaceInterval = TimeSpan.FromMilliseconds(50) });
        var target = await engine.AddTargetAsync(dst.Path, new TargetSetup { ManualNoRoom = true });
        await engine.Copy([show], [target]).Completion.WaitAsync(Timeout, Ct);

        File.Delete(Path.Combine(dst.Path, Rel(1)));
        await Task.Delay(500, Ct);

        Assert.DoesNotContain(engine.Seen, e => e.Kind == "NoRoomRequeued");
        Assert.Equal([Rel(2)], await Waiting(engine, target));
    }

    // Flujo 3: quitar una fila, vaciar; tirar otra vez lo mismo no la duplica.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task The_list_can_be_trimmed_and_emptied_and_a_path_is_listed_once(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = MakeShow(src, 100_000, 500_000, 200_000, 50_000);
        await using var engine = engines.Create(new EngineSetup { FreeSpace = new Disk(450_000).Free });
        var target = await engine.AddTargetAsync(dst.Path, new TargetSetup { ManualNoRoom = true });
        await engine.Copy([show], [target]).Completion.WaitAsync(Timeout, Ct);
        Assert.Equal([Rel(1), Rel(2), Rel(3)], await Waiting(engine, target));

        await engine.Copy([show], [target]).Completion.WaitAsync(Timeout, Ct);
        Assert.Equal([Rel(1), Rel(2), Rel(3)], await Waiting(engine, target));
        Assert.Equal(4, await engine.WorkCountAsync(target));

        var c = (await engine.NoRoomAsync(target)).Single(n => n.Path == Rel(2));
        Assert.Equal(1, await engine.RemoveFromWorkAsync(target, [c.Id]));
        Assert.Equal([Rel(1), Rel(3)], await Waiting(engine, target));
        Assert.Equal(2, await engine.ClearNoRoomAsync(target));
        Assert.Empty(await engine.NoRoomAsync(target));
        Assert.Equal(0, await engine.ClearNoRoomAsync(target));
        Assert.Equal(1, await engine.WorkCountAsync(target));               // solo queda lo entregado
    }

    // Sin saber el espacio, no se corta nada: que lo diga el disco.
    [Theory, MemberData(nameof(Engines.WithIsolation), MemberType = typeof(Engines))]
    public async Task Without_known_free_space_everything_is_queued(EngineFactory engines, bool throws)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = MakeShow(src, 100_000, 500_000, 200_000);
        await using var engine = engines.Create(new EngineSetup { FreeSpace = _ => throws ? throw new IOException("sin respuesta") : null });
        var target = await engine.AddTargetAsync(dst.Path);

        Assert.Equal(new Outcome(3, 0, 0, 0), await engine.Copy([show], [target]).Completion.WaitAsync(Timeout, Ct));
        Assertions.SameTree(show, Path.Combine(dst.Path, "Show"));
    }

    // Lo que esperaba sitio ya no está en el origen: sale de la lista y se avisa, sin insistir.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task What_waited_and_lost_its_source_leaves_the_list(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = MakeShow(src, 100_000, 500_000);
        await using var engine = engines.Create(new EngineSetup { FreeSpace = new Disk(450_000).Free });
        var target = await engine.AddTargetAsync(dst.Path, new TargetSetup { ManualNoRoom = true });
        await engine.Copy([show], [target]).Completion.WaitAsync(Timeout, Ct);
        File.Delete(Path.Combine(show, Name(1)));

        var job = await engine.RequeueNoRoomAsync(target);
        await job!.Completion.WaitAsync(Timeout, Ct);
        Assert.Contains(await job.EventsAsync(), e => e.Kind == "ItemFailed");
        await WaitUntilAsync(async () => await engine.WorkCountAsync(target) == 1, "sale de la lista");
        Assert.Empty(await engine.NoRoomAsync(target));
    }
}
