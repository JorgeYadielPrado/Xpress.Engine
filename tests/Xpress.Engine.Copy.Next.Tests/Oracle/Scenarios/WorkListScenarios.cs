namespace Xpress.Engine.Copy.Next.Tests.Oracle.Scenarios;

/// <summary>
/// F3 — La lista de trabajo de un destino (plan §5, flujos 4 y 5) y el orden en que se elige qué copiar.
/// Del motor viejo: <c>WorkListTests</c> y <c>PickOrderTests</c>.
/// </summary>
public sealed class WorkListScenarios
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly CopySetup KeepFolder = new() { Layout = Layout.KeepFolder };

    private static string Show(TempDir src, int files)
    {
        for (var i = 0; i < files; i++) src.File($"Show/e{i}.bin", 100_000, seed: i + 1);
        return Path.Combine(src.Path, "Show");
    }

    private static string Folder(TempDir src, string name, int files)
    {
        for (var i = 0; i < files; i++) src.File($"{name}/{name}{i:D2}.bin", 4_000, seed: i + 1);
        return Path.Combine(src.Path, name);
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition, string what)
    {
        var limit = DateTime.UtcNow + Timeout;
        while (!await condition())
        {
            Assert.True(DateTime.UtcNow < limit, $"No llegó: {what}");
            await Task.Delay(10, Ct);
        }
    }

    private static Task QueuedAsync(IEngineUnderTest engine, TargetRef target, int count) =>
        WaitUntilAsync(async () => (await engine.WorkAsync(target)).Count(w => w.State == "Queued") == count, $"{count} en cola");

    /// <summary>Los nombres de fichero que empezaron hacia un destino, en orden.</summary>
    private static List<string> StartedTo(IEngineUnderTest engine, TargetRef target) =>
        [.. engine.Started.Where(p => p.StartsWith(target.Root + Path.DirectorySeparatorChar, StringComparison.Ordinal)).Select(p => Path.GetFileName(p))];

    /// <summary>Los eventos del motor viajan por un canal: los últimos pueden llegar después de terminar.</summary>
    private static Task AllStartedAsync(IEngineUnderTest engine, int files) =>
        WaitUntilAsync(() => Task.FromResult(engine.Started.Count >= files), "llegan los eventos");

    // WorkListTests.The_work_list_shows_queued_and_done_files_and_drops_the_cancelled
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task The_list_shows_queued_and_done_files_and_drops_the_cancelled(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = Show(src, 3);
        await using var engine = engines.Create();
        var target = await engine.AddTargetAsync(dst.Path);
        engine.PauseAll();
        var job = engine.Copy([show], [target], KeepFolder);
        await QueuedAsync(engine, target, 3);

        var cancelled = (await engine.WorkAsync(target)).Single(w => w.Path == Path.Combine("Show", "e1.bin"));
        Assert.True(await engine.CancelFileAsync(target, cancelled.Id));
        Assert.False(await engine.CancelFileAsync(target, cancelled.Id));   // ya no está vivo
        engine.ResumeAll();

        Assert.Equal(new Outcome(2, 0, 0, 1), await job.Completion.WaitAsync(Timeout, Ct));
        var after = await engine.WorkAsync(target);
        Assert.Equal(2, after.Count(w => w.State == "Done"));
        Assert.DoesNotContain(after, w => w.Path == Path.Combine("Show", "e1.bin"));
        Assert.All(after, w => Assert.Equal("Done", w.State));
        Assert.Equal(after.Count, await engine.WorkCountAsync(target));
    }

    // WorkListTests.Removing_from_the_list_cancels_what_waits_and_forgets_it
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Removing_from_the_list_cancels_what_waits_and_forgets_it(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = Show(src, 4);
        await using var engine = engines.Create();
        var target = await engine.AddTargetAsync(dst.Path);
        engine.PauseAll();
        var job = engine.Copy([show], [target], KeepFolder);
        await QueuedAsync(engine, target, 4);

        var work = await engine.WorkAsync(target);
        var cancelled = work.Single(w => w.Path.EndsWith("e0.bin", StringComparison.Ordinal));
        var removed = work.Single(w => w.Path.EndsWith("e1.bin", StringComparison.Ordinal));
        Assert.True(await engine.CancelFileAsync(target, cancelled.Id));
        Assert.Equal(1, await engine.RemoveFromWorkAsync(target, [removed.Id]));
        engine.ResumeAll();

        Assert.Equal(new Outcome(2, 0, 0, 2), await job.Completion.WaitAsync(Timeout, Ct));
        var after = await engine.WorkAsync(target);
        Assert.DoesNotContain(after, w => w.Path.EndsWith("e0.bin", StringComparison.Ordinal));
        Assert.DoesNotContain(after, w => w.Path.EndsWith("e1.bin", StringComparison.Ordinal));
        Assert.False(File.Exists(Path.Combine(dst.Path, "Show", "e1.bin")));

        // Lo cancelado ya no está; lo entregado no se quita así (se borra del dispositivo).
        var done = after.First(w => w.State == "Done");
        Assert.Equal(0, await engine.RemoveFromWorkAsync(target, [cancelled.Id, done.Id]));
        Assert.Equal(2, (await engine.WorkAsync(target)).Count);
        Assert.Equal(2, await engine.WorkCountAsync(target));
    }

    // WorkListTests.Copy_first_jumps_the_queue_in_shared_and_isolated_targets
    [Theory, MemberData(nameof(Engines.WithIsolation), MemberType = typeof(Engines))]
    public async Task Copy_first_jumps_the_queue(EngineFactory engines, bool isolated)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = Show(src, 6);
        await using var engine = engines.Create();
        var target = await engine.AddTargetAsync(dst.Path, new TargetSetup { Isolated = isolated });
        engine.PauseAll();
        var job = engine.Copy([show], [target], KeepFolder);
        await QueuedAsync(engine, target, 6);

        var work = await engine.WorkAsync(target);
        var last = work.Single(w => w.Path.EndsWith("e5.bin", StringComparison.Ordinal));
        var fourth = work.Single(w => w.Path.EndsWith("e3.bin", StringComparison.Ordinal));
        Assert.True(await engine.CopyFirstAsync(target, last.Id));
        Assert.True(await engine.CopyFirstAsync(target, fourth.Id));
        // La lista ya enseña el orden nuevo: lo pedido primero, en el orden en que se pidió.
        var queued = (await engine.WorkAsync(target)).Where(w => w.State == "Queued").ToList();
        Assert.Equal(["e5.bin", "e3.bin"], queued.Take(2).Select(w => Path.GetFileName(w.Path)));
        Assert.True(queued[0].First);
        engine.ResumeAll();

        Assert.Equal(new Outcome(6, 0, 0, 0), await job.Completion.WaitAsync(Timeout, Ct));
        Assert.Equal(["e5.bin", "e3.bin"], StartedTo(engine, target).Take(2));
        Assertions.SameTree(show, Path.Combine(dst.Path, "Show"));
    }

    // WorkListTests.The_work_list_keeps_the_enqueue_order_whatever_the_state
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task The_list_keeps_the_enqueue_order_whatever_the_state(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        for (var i = 0; i < 4; i++) src.File($"B/b{i}.bin", 50_000, seed: i + 1);
        for (var i = 0; i < 4; i++) src.File($"A/a{i}.bin", 50_000, seed: i + 11);
        var tap = new IoTap { BeforeWrite = () => Task.Delay(5, Ct) };
        await using var engine = engines.Create(new EngineSetup { Tap = tap });
        var target = await engine.AddTargetAsync(dst.Path);
        engine.PauseAll();
        var first = engine.Copy([Path.Combine(src.Path, "B")], [target], KeepFolder);
        await WaitUntilAsync(async () => await engine.WorkCountAsync(target) == 4, "la primera tirada en cola");
        var second = engine.Copy([Path.Combine(src.Path, "A")], [target], KeepFolder);
        await WaitUntilAsync(async () => await engine.WorkCountAsync(target) == 8, "las dos tiradas en cola");

        async Task<List<string>> OrderAsync() => [.. (await engine.WorkAsync(target)).Select(w => w.Path)];
        var expected = await OrderAsync();
        Assert.Equal([.. Enumerable.Range(0, 4).Select(i => Path.Combine("B", $"b{i}.bin")),
            .. Enumerable.Range(0, 4).Select(i => Path.Combine("A", $"a{i}.bin"))], expected);

        // A mitad de la copia (unos copiados, uno copiándose, otros en cola) el orden no se mueve.
        engine.ResumeAll();
        var all = Task.WhenAll(first.Completion, second.Completion);
        var mixed = 0;
        while (!all.IsCompleted)
        {
            var work = await engine.WorkAsync(target);
            Assert.Equal(expected, work.Select(w => w.Path));
            if (work.Select(w => w.State).Distinct().Count() > 1) mixed++;
            await Task.Delay(2, Ct);
        }
        await all.WaitAsync(Timeout, Ct);
        Assert.True(mixed > 0, "la lista se leyó con estados mezclados");
        Assert.Equal(expected, await OrderAsync());
        Assert.All(await engine.WorkAsync(target), w => Assert.Equal("Done", w.State));
    }

    // WorkListTests.A_file_moved_by_hand_keeps_its_new_place_after_it_is_copied
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task A_file_moved_by_hand_keeps_its_place_after_it_is_copied(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = Show(src, 5);
        await using var engine = engines.Create();
        var target = await engine.AddTargetAsync(dst.Path);
        engine.PauseAll();
        var job = engine.Copy([show], [target], KeepFolder);
        await QueuedAsync(engine, target, 5);

        var moved = (await engine.WorkAsync(target)).Single(w => w.Path.EndsWith("e3.bin", StringComparison.Ordinal));
        Assert.True(await engine.CopyFirstAsync(target, moved.Id));
        string[] expected = ["e3.bin", "e0.bin", "e1.bin", "e2.bin", "e4.bin"];
        Assert.Equal(expected, (await engine.WorkAsync(target)).Select(w => Path.GetFileName(w.Path)));

        engine.ResumeAll();
        Assert.Equal(new Outcome(5, 0, 0, 0), await job.Completion.WaitAsync(Timeout, Ct));
        Assert.Equal(expected, (await engine.WorkAsync(target)).Select(w => Path.GetFileName(w.Path)));
    }

    // WorkListTests.Cancelling_the_copy_and_throwing_it_again_lists_each_file_once
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Cancelling_and_throwing_again_lists_each_file_once(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = Show(src, 3);
        await using var engine = engines.Create();
        var target = await engine.AddTargetAsync(dst.Path);
        engine.PauseAll();
        var first = engine.Copy([show], [target], KeepFolder);
        await QueuedAsync(engine, target, 3);

        engine.Cancel(target);
        await first.Completion.WaitAsync(Timeout, Ct);
        Assert.Empty(await engine.WorkAsync(target));
        Assert.Equal(0, await engine.WorkCountAsync(target));

        engine.ResumeAll();
        await engine.Copy([show], [target], KeepFolder).Completion.WaitAsync(Timeout, Ct);
        var work = await engine.WorkAsync(target);
        Assert.Equal(3, work.Count);
        Assert.All(work, w => Assert.Equal("Done", w.State));
        Assert.Equal(3, work.Select(w => w.Path).Distinct().Count());
        Assert.Equal(work.Count, await engine.WorkCountAsync(target));
    }

    // WorkListTests.A_failed_file_that_is_copied_later_leaves_the_failed_list
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task A_failed_file_that_is_copied_later_leaves_the_failed_list(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = Show(src, 2);
        var fail = true;
        var diskFull = OperatingSystem.IsWindows() ? unchecked((int)0x80070070) : 28;   // ERROR_DISK_FULL / ENOSPC
        var tap = new IoTap { BeforeWrite = () => Volatile.Read(ref fail) ? throw new IOException("Disco lleno.", diskFull) : Task.CompletedTask };
        await using var engine = engines.Create(new EngineSetup { Tap = tap });
        var target = await engine.AddTargetAsync(dst.Path);

        await engine.Copy([show], [target], KeepFolder).Completion.WaitAsync(Timeout, Ct);
        Assert.Equal(2, (await engine.WorkAsync(target)).Count(w => w.State == "Failed"));

        // Se vuelven a tirar sin error: salen como copiados, no como copiados y fallidos a la vez.
        Volatile.Write(ref fail, false);
        await engine.Copy([show], [target], KeepFolder).Completion.WaitAsync(Timeout, Ct);
        var work = await engine.WorkAsync(target);
        Assert.Equal(2, work.Count);
        Assert.All(work, w => Assert.Equal("Done", w.State));
        Assert.Equal(work.Count, await engine.WorkCountAsync(target));
    }

    // PickOrderTests.Files_go_in_arrival_order_also_with_another_target_paused
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Files_go_in_arrival_order_also_with_another_disk_paused(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        var show = Folder(src, "s", 20);
        await using var engine = engines.Create();
        var ta = await engine.AddTargetAsync(a.Path);
        var tb = await engine.AddTargetAsync(b.Path);
        engine.Pause(tb);
        var job = engine.Copy([show], [ta, tb]);
        await WaitUntilAsync(() => Task.FromResult(StartedTo(engine, ta).Count == 20), "A copiado");
        engine.Resume(tb);
        await job.Completion.WaitAsync(Timeout, Ct);
        await AllStartedAsync(engine, 40);

        List<string> inOrder = [.. Enumerable.Range(0, 20).Select(i => $"s{i:D2}.bin")];
        Assert.Equal(inOrder, StartedTo(engine, ta));
        Assert.Equal(inOrder, StartedTo(engine, tb));
    }

    // PickOrderTests.A_file_that_goes_to_more_targets_and_a_higher_priority_win_over_arrival
    [Theory, MemberData(nameof(Engines.WithSharedSmallFiles), MemberType = typeof(Engines))]
    public async Task More_disks_and_a_higher_priority_win_over_arrival(EngineFactory engines, bool sharedSmall)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        using var c = new TempDir("c");
        var solo = Folder(src, "solo", 10);
        var both = Folder(src, "both", 5);
        var high = Folder(src, "high", 3);
        await using var engine = engines.Create();
        var setup = new TargetSetup { SmallFilesShared = sharedSmall };
        var ta = await engine.AddTargetAsync(a.Path, setup);
        var tb = await engine.AddTargetAsync(b.Path, setup);
        var tc = await engine.AddTargetAsync(c.Path, setup);
        engine.PauseAll();
        // Llegan en este orden: lo que va solo a A, lo que va a A y B, y lo de C, que tiene más prioridad.
        var jobs = new[] { engine.Copy([solo], [ta]), engine.Copy([both], [ta, tb]), engine.Copy([high], [tc]) };
        await WaitUntilAsync(async () => await engine.WorkCountAsync(ta) == 15 && await engine.WorkCountAsync(tb) == 5
            && await engine.WorkCountAsync(tc) == 3, "todo en cola");
        engine.SetPriority(tc, 1);
        engine.ResumeAll();
        await Task.WhenAll(jobs.Select(j => j.Completion)).WaitAsync(Timeout, Ct);
        await AllStartedAsync(engine, 23);
        if (engines.Name == "old")
        {
            // Al quitar la pausa general suelta los discos de uno en uno: con la máquina cargada, elige antes
            // de que estén todos y el orden baila (ver oraculo.md). Su orden lo vigila PickOrderTests.
            Assert.Equal((15, 5, 3), (StartedTo(engine, ta).Count, StartedTo(engine, tb).Count, StartedTo(engine, tc).Count));
            return;
        }

        Assert.Equal(["high00.bin", "high01.bin", "high02.bin"], StartedTo(engine, tc));
        // En A, lo que va a dos destinos va antes que lo que va solo, aunque llegó después; cada grupo en orden.
        var inA = StartedTo(engine, ta);
        Assert.True(inA.IndexOf("both00.bin") < inA.IndexOf("solo00.bin"), string.Join(", ", inA));
        Assert.Equal([.. Enumerable.Range(0, 5).Select(i => $"both{i:D2}.bin")], inA.Where(f => f.StartsWith("both", StringComparison.Ordinal)));
        Assert.Equal([.. Enumerable.Range(0, 10).Select(i => $"solo{i:D2}.bin")], inA.Where(f => f.StartsWith("solo", StringComparison.Ordinal)));
        if (sharedSmall)
        {
            // Por el lector compartido, lo del destino con más prioridad se lee antes que todo lo demás.
            var all = engine.Started.Select(Path.GetFileName).ToList();
            Assert.Equal("high00.bin", all[0]);
        }
    }

    // PickOrderTests.Copy_first_still_jumps_ahead_when_the_queue_is_long
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Copy_first_still_jumps_ahead_when_the_queue_is_long(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        var show = Folder(src, "s", 30);
        await using var engine = engines.Create();
        var ta = await engine.AddTargetAsync(a.Path);
        var tb = await engine.AddTargetAsync(b.Path);
        engine.PauseAll();
        var job = engine.Copy([show], [ta, tb]);
        await WaitUntilAsync(async () => await engine.WorkCountAsync(ta) == 30 && await engine.WorkCountAsync(tb) == 30, "en cola");
        var last = (await engine.WorkAsync(ta)).Single(w => w.Path.EndsWith("s29.bin", StringComparison.Ordinal));
        Assert.True(await engine.CopyFirstAsync(ta, last.Id));
        engine.ResumeAll();
        await job.Completion.WaitAsync(Timeout, Ct);
        await AllStartedAsync(engine, 60);

        Assert.Equal("s29.bin", StartedTo(engine, ta)[0]);
        string[] rest = [.. Enumerable.Range(0, 29).Select(i => $"s{i:D2}.bin")];
        // En el viejo, con la máquina cargada, el resto sale a veces en otro orden (ver oraculo.md).
        if (engines.Name == "new") Assert.Equal(rest, StartedTo(engine, ta).Skip(1));
        else Assert.Equal(rest, StartedTo(engine, ta).Skip(1).Order(StringComparer.Ordinal));
    }

    // Con el destino desenchufado no se puede borrar de él: se quita de lo entregado, y si vuelve a tirarse es una recopia.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Forgetting_what_is_delivered_does_not_touch_the_device(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        foreach (var name in new[] { "a/1.bin", "a/2.bin", "b/3.bin", "ab.bin" }) src.File($"Show/{name}", 10_000, seed: name[^5]);
        var show = Path.Combine(src.Path, "Show");
        await using var engine = engines.Create(new EngineSetup());
        var target = await engine.AddTargetAsync(dst.Path);
        await engine.Copy([show], [target]).Completion.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);

        Assert.Equal(0, await engine.ForgetDeliveredAsync(target, ["no está", ""]));
        Assert.Equal(2, await engine.ForgetDeliveredAsync(target, [Path.Combine("Show", "a")]));   // una carpeta, y no «ab.bin»
        Assert.Equal(0, await engine.ForgetDeliveredAsync(target, [Path.Combine("Show", "a")]));
        Assert.Equal(1, await engine.ForgetDeliveredAsync(target, [Path.Combine("Show", "b", "3.bin")]));
        Assert.Equal([Path.Combine("Show", "ab.bin")], await engine.DeliveredAsync(target));
        Assert.Equal(1, await engine.WorkCountAsync(target));
        Assert.Equal(4, Assertions.Files(dst.Path).Count);
    }
}
