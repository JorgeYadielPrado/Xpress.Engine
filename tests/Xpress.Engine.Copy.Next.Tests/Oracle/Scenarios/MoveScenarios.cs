namespace Xpress.Engine.Copy.Next.Tests.Oracle.Scenarios;

/// <summary>
/// F7 — Mover (plan §5): el origen se quita solo cuando todos sus destinos lo tienen completo y nadie más lo
/// va a leer; ante la duda, se queda. Del motor viejo: <c>MoveTests</c>. Los destinos se comparan con una
/// copia de referencia, porque el origen desaparece.
/// </summary>
public sealed class MoveScenarios
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly CopySetup Move = new() { Move = true };

    private static string MakeShow(TempDir src, TempDir reference, int files = 6, int size = 300_000)
    {
        for (var i = 0; i < files; i++)
        {
            var name = $"Show/T{1 + i % 2}/e{i}.bin";
            src.File(name, size, seed: i);
            reference.File(name, size, seed: i);
        }
        return Path.Combine(src.Path, "Show");
    }

    private static int Left(string show) => Directory.Exists(show) ? Directory.EnumerateFiles(show, "*", SearchOption.AllDirectories).Count() : 0;

    private static async Task WaitUntilAsync(Func<Task<bool>> condition, string what)
    {
        var limit = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (!await condition())
        {
            Assert.True(DateTime.UtcNow < limit, $"No se cumplió: {what}");
            await Task.Delay(20, Ct);
        }
    }

    private static Task DeliveredAsync(IEngineUnderTest engine, TargetRef target, int files) =>
        WaitUntilAsync(async () => (await engine.DeliveredAsync(target)).Count == files, $"{files} entregados");

    // Flujos 1 y 4: se quita, con sus carpetas vacías hasta la tirada y nunca más arriba.
    [Theory, MemberData(nameof(Engines.WithIsolation), MemberType = typeof(Engines))]
    public async Task Moving_removes_the_source_and_its_empty_folders(EngineFactory engines, bool isolated)
    {
        using var src = new TempDir("src");
        using var reference = new TempDir("ref");
        using var a = new TempDir("a");
        var show = MakeShow(src, reference);
        await using var engine = engines.Create(new EngineSetup());
        var job = engine.Copy([show], [await engine.AddTargetAsync(a.Path, new TargetSetup { Isolated = isolated })], Move);

        Assert.Equal(new Outcome(6, 0, 0, 0, Removed: 6), await job.Completion.WaitAsync(Timeout, Ct));
        Assertions.SameTree(Path.Combine(reference.Path, "Show"), Path.Combine(a.Path, "Show"));
        Assert.False(Directory.Exists(show));
        Assert.True(Directory.Exists(src.Path));
        Assert.Equal(6, (await job.EventsAsync()).Count(e => e is { Kind: "SourceRemoved", Code: "Deleted" }));
    }

    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task A_folder_with_something_else_stays(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        src.File("Show/T1/e1.bin", 50_000);
        src.File("Show/T1/T2/e2.bin", 50_000);
        var show = Path.Combine(src.Path, "Show");
        Directory.CreateDirectory(Path.Combine(show, "vacía"));               // no salió nada de ella: no es de la copia
        await using var engine = engines.Create(new EngineSetup());

        await engine.Copy([show], [await engine.AddTargetAsync(a.Path)], Move).Completion.WaitAsync(Timeout, Ct);
        Assert.False(Directory.Exists(Path.Combine(show, "T1")));
        Assert.True(Directory.Exists(Path.Combine(show, "vacía")));
    }

    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Moving_to_three_targets_waits_for_the_slow_isolated_one(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var reference = new TempDir("ref");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        using var iso = new TempDir("iso");
        var show = MakeShow(src, reference);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var engine = engines.Create(new EngineSetup { Tap = new IoTap { BeforeWriteTo = root => root == iso.Path ? release.Task : Task.CompletedTask } });
        var ta = await engine.AddTargetAsync(a.Path);
        var tb = await engine.AddTargetAsync(b.Path);
        var job = engine.Copy([show], [ta, tb, await engine.AddTargetAsync(iso.Path, new TargetSetup { Isolated = true })], Move);

        await DeliveredAsync(engine, ta, 6);
        await DeliveredAsync(engine, tb, 6);
        await Task.Delay(300, Ct);
        Assert.Equal(6, Left(show));

        release.SetResult();
        Assert.Equal(new Outcome(18, 0, 0, 0, Removed: 6), await job.Completion.WaitAsync(Timeout, Ct));
        Assert.False(Directory.Exists(show));
        foreach (var root in new[] { a.Path, b.Path, iso.Path }) Assertions.SameTree(Path.Combine(reference.Path, "Show"), Path.Combine(root, "Show"));
    }

    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task A_paused_target_keeps_the_source_until_it_finishes(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var reference = new TempDir("ref");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        var show = MakeShow(src, reference);
        await using var engine = engines.Create(new EngineSetup());
        var ta = await engine.AddTargetAsync(a.Path);
        var tb = await engine.AddTargetAsync(b.Path);
        engine.Pause(tb);
        var job = engine.Copy([show], [ta, tb], Move);
        await DeliveredAsync(engine, ta, 6);
        await Task.Delay(300, Ct);
        Assert.Equal(6, Left(show));

        engine.Resume(tb);
        Assert.Equal(new Outcome(12, 0, 0, 0, Removed: 6), await job.Completion.WaitAsync(Timeout, Ct));
        Assertions.SameTree(Path.Combine(reference.Path, "Show"), Path.Combine(b.Path, "Show"));
    }

    // Un destino desenchufado hace esperar al origen; si vuelve, se completa; si se cancela entero, no cuenta.
    [Theory, MemberData(nameof(Engines.WithIsolation), MemberType = typeof(Engines))]
    public async Task An_unplugged_target_keeps_the_source_until_it_returns_or_is_cancelled(EngineFactory engines, bool returns)
    {
        using var src = new TempDir("src");
        using var reference = new TempDir("ref");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        var show = MakeShow(src, reference, files: 4);
        var away = 0;
        await using var engine = engines.Create(new EngineSetup { Unplugged = root => root == b.Path && Volatile.Read(ref away) == 1 });
        var ta = await engine.AddTargetAsync(a.Path);
        var tb = await engine.AddTargetAsync(b.Path);
        Volatile.Write(ref away, 1);
        await WaitUntilAsync(async () => !await engine.IsConnectedAsync(tb), "B se da por desconectado");
        var job = engine.Copy([show], [ta, tb], Move);
        await DeliveredAsync(engine, ta, 4);
        await Task.Delay(300, Ct);
        Assert.Equal(4, Left(show));

        if (returns)
        {
            Volatile.Write(ref away, 0);
            await engine.ReconnectAsync(tb, b.Path);
        }
        else engine.Cancel(tb);

        Assert.Equal(new Outcome(returns ? 8 : 4, 0, 0, returns ? 0 : 4, Removed: 4), await job.Completion.WaitAsync(Timeout, Ct));
        Assert.False(Directory.Exists(show));
        Assertions.SameTree(Path.Combine(reference.Path, "Show"), Path.Combine((returns ? b : a).Path, "Show"));
    }

    // Flujo 2: cancelar un fichero en un destino deja su origen, y se dice por qué.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Cancelling_a_file_on_one_target_keeps_its_source(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var reference = new TempDir("ref");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        var show = MakeShow(src, reference, files: 3);
        await using var engine = engines.Create(new EngineSetup());
        var ta = await engine.AddTargetAsync(a.Path);
        var tb = await engine.AddTargetAsync(b.Path);
        engine.Pause(tb);
        var job = engine.Copy([show], [ta, tb], Move);
        await WaitUntilAsync(async () => await engine.WorkCountAsync(tb) == 3, "planificado");
        var victim = (await engine.WorkAsync(tb))[0];
        Assert.True(await engine.CancelFileAsync(tb, victim.Id));
        engine.Resume(tb);

        Assert.Equal(new Outcome(5, 0, 0, 1, Removed: 2, Kept: 1), await job.Completion.WaitAsync(Timeout, Ct));
        var source = Path.Combine(src.Path, victim.Path);
        Assert.True(File.Exists(source));
        Assert.Contains(await job.EventsAsync(), e => e is { Kind: "SourceKept", Code: "MoveCancelled" } && e.Path == source);
    }

    // Un fichero fallido en un destino: el origen se queda.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task A_file_that_fails_on_one_target_keeps_its_source(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        var file = src.File("uno.bin", 200_000);
        var full = OperatingSystem.IsWindows() ? unchecked((int)0x80070070) : 28;
        await using var engine = engines.Create(new EngineSetup { Tap = new IoTap { BeforeWriteTo = root => root == b.Path ? throw new IOException("lleno", full) : Task.CompletedTask } });
        var job = engine.Copy([file], [await engine.AddTargetAsync(a.Path), await engine.AddTargetAsync(b.Path)], Move);

        Assert.Equal(new Outcome(1, 0, 1, 0, Kept: 1), await job.Completion.WaitAsync(Timeout, Ct));
        await Task.Delay(200, Ct);
        Assert.True(File.Exists(file));
    }

    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task What_did_not_fit_keeps_its_source(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        src.File("Show/1.bin", 100_000, seed: 1);
        src.File("Show/2.bin", 500_000, seed: 2);
        var show = Path.Combine(src.Path, "Show");
        await using var engine = engines.Create(new EngineSetup { FreeSpace = _ => 450_000 });
        var target = await engine.AddTargetAsync(a.Path, new TargetSetup { ManualNoRoom = true });

        Assert.Equal(new Outcome(1, 0, 0, 0, NoRoom: 1, Removed: 1, Kept: 1), await engine.Copy([show], [target], Move).Completion.WaitAsync(Timeout, Ct));
        Assert.False(File.Exists(Path.Combine(show, "1.bin")));
        Assert.True(File.Exists(Path.Combine(show, "2.bin")));
    }

    // Otra tirada aún lo va a leer: se espera a que acabe, aunque la que mueve ya terminara.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task A_copy_of_the_same_file_still_open_holds_the_source(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var reference = new TempDir("ref");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        var show = MakeShow(src, reference, files: 3);
        await using var engine = engines.Create(new EngineSetup());
        var ta = await engine.AddTargetAsync(a.Path);
        var tb = await engine.AddTargetAsync(b.Path);
        engine.Pause(tb);
        var copy = engine.Copy([show], [tb]);
        await WaitUntilAsync(async () => await engine.WorkCountAsync(tb) == 3, "la copia se planifica");
        var move = engine.Copy([show], [ta], Move);
        await DeliveredAsync(engine, ta, 3);
        await Task.Delay(300, Ct);
        Assert.Equal(3, Left(show));

        engine.Resume(tb);
        Assert.Equal(new Outcome(3, 0, 0, 0), await copy.Completion.WaitAsync(Timeout, Ct));
        await move.Completion.WaitAsync(Timeout, Ct);
        await WaitUntilAsync(() => Task.FromResult(!Directory.Exists(show)), "el origen se quita al terminar B");
        Assertions.SameTree(Path.Combine(reference.Path, "Show"), Path.Combine(b.Path, "Show"));
    }

    // Una copia ya va hacia esa misma ruta: se espera a que llegue, no se da por hecha.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Moving_to_where_another_copy_is_already_going_waits_for_it(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        var file = src.File("uno.bin", 200_000);
        await using var engine = engines.Create(new EngineSetup());
        var ta = await engine.AddTargetAsync(a.Path);
        engine.Pause(ta);
        var copy = engine.Copy([file], [ta]);
        await WaitUntilAsync(async () => await engine.WorkCountAsync(ta) == 1, "la copia se planifica");
        await engine.Copy([file], [ta], Move).Completion.WaitAsync(Timeout, Ct);
        await Task.Delay(200, Ct);
        Assert.True(File.Exists(file));

        engine.Resume(ta);
        await copy.Completion.WaitAsync(Timeout, Ct);
        await WaitUntilAsync(() => Task.FromResult(!File.Exists(file)), "se quita al llegar la copia");
        Assert.True(File.Exists(Path.Combine(a.Path, "uno.bin")));
    }

    // Flujo 3: cambió mientras se copiaba.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task A_source_that_changed_stays(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        var file = src.File("uno.bin", 200_000);
        await using var engine = engines.Create(new EngineSetup());
        var ta = await engine.AddTargetAsync(a.Path);
        var tb = await engine.AddTargetAsync(b.Path);
        engine.Pause(tb);
        var job = engine.Copy([file], [ta, tb], Move);
        await DeliveredAsync(engine, ta, 1);
        File.AppendAllText(file, "cambio");
        engine.Resume(tb);

        Assert.Equal(1, (await job.Completion.WaitAsync(Timeout, Ct)).Kept);
        Assert.True(File.Exists(file));
        Assert.Contains(await job.EventsAsync(), e => e is { Kind: "SourceKept", Code: "SourceChangedBeforeRemoval" or "MoveIncomplete" });
    }

    // Entregado, pero alguien lo borró o lo estropeó en el destino antes de que acabara el otro: se queda.
    [Theory, MemberData(nameof(Engines.WithIsolation), MemberType = typeof(Engines))]
    public async Task A_delivered_file_that_is_gone_or_damaged_keeps_the_source(EngineFactory engines, bool damaged)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        var file = src.File("uno.bin", 200_000);
        await using var engine = engines.Create(new EngineSetup());
        var ta = await engine.AddTargetAsync(a.Path);
        var tb = await engine.AddTargetAsync(b.Path);
        engine.Pause(tb);
        var job = engine.Copy([file], [ta, tb], Move);
        await DeliveredAsync(engine, ta, 1);
        var there = Path.Combine(a.Path, "uno.bin");
        if (damaged) File.WriteAllBytes(there, new byte[10]); else File.Delete(there);
        engine.Resume(tb);

        Assert.Equal((0, 1), await job.Completion.WaitAsync(Timeout, Ct) is var o ? (o.Removed, o.Kept) : default);
        Assert.True(File.Exists(file));
        Assert.Contains(await job.EventsAsync(), e => e is { Kind: "SourceKept", Code: "MoveIncomplete" });
    }

    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task What_the_target_already_has_counts_as_delivered(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        var file = src.File("uno.bin", 100_000);
        File.Copy(file, Path.Combine(a.Path, "uno.bin"));
        File.SetLastWriteTimeUtc(Path.Combine(a.Path, "uno.bin"), File.GetLastWriteTimeUtc(file));
        await using var engine = engines.Create(new EngineSetup());

        Assert.Equal(new Outcome(0, 1, 0, 0, Removed: 1), await engine.Copy([file], [await engine.AddTargetAsync(a.Path)], Move).Completion.WaitAsync(Timeout, Ct));
        Assert.False(File.Exists(file));
        Assert.True(Directory.Exists(src.Path));                              // un fichero suelto: su carpeta no se toca
    }

    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Recycling_sends_the_source_and_its_folders_to_the_bin(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var reference = new TempDir("ref");
        using var a = new TempDir("a");
        var show = MakeShow(src, reference, files: 2);
        var recycled = new System.Collections.Concurrent.ConcurrentBag<string>();
        await using var engine = engines.Create(new EngineSetup
        {
            RecycleBin = path =>
            {
                if (Directory.Exists(path)) Directory.Delete(path); else File.Delete(path);
                recycled.Add(path);
            },
        });
        var job = engine.Copy([show], [await engine.AddTargetAsync(a.Path)], Move with { Recycle = true });

        Assert.Equal(2, (await job.Completion.WaitAsync(Timeout, Ct)).Removed);
        Assert.Equal(2, recycled.Count(p => p.EndsWith(".bin", StringComparison.Ordinal)));
        Assert.Contains(show, recycled);
        Assert.Contains(await job.EventsAsync(), e => e is { Kind: "SourceRemoved", Code: "Recycled" });
    }

    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task A_recycle_bin_that_fails_keeps_the_source_and_without_one_it_is_refused(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        var file = src.File("uno.bin", 50_000);
        await using (var engine = engines.Create(new EngineSetup { RecycleBin = _ => throw new InvalidOperationException("papelera rota") }))
        {
            var job = engine.Copy([file], [await engine.AddTargetAsync(a.Path)], Move with { Recycle = true });
            Assert.Equal(1, (await job.Completion.WaitAsync(Timeout, Ct)).Kept);
            Assert.True(File.Exists(file));
            Assert.Contains(await job.EventsAsync(), e => e is { Kind: "SourceKept", Code: "RemoveFailed" });
        }
        await using var without = engines.Create(new EngineSetup());
        var target = await without.AddTargetAsync(a.Path);
        Assert.Throws<ArgumentException>(() => { without.Copy([file], [target], Move with { Recycle = true }); });
    }

    // Cerrar a mitad: la tirada termina y ningún origen se quita sin estar en todos.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Closing_in_the_middle_keeps_what_is_not_everywhere(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var reference = new TempDir("ref");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        var show = MakeShow(src, reference);
        IJobUnderTest job;
        await using (var engine = engines.Create(new EngineSetup()))
        {
            var ta = await engine.AddTargetAsync(a.Path);
            var tb = await engine.AddTargetAsync(b.Path);
            engine.Pause(tb);
            job = engine.Copy([show], [ta, tb], Move);
            await DeliveredAsync(engine, ta, 6);
        }
        Assert.Equal(new Outcome(6, 0, 0, 6, Kept: 6), await job.Completion.WaitAsync(Timeout, Ct));
        Assertions.SameTree(Path.Combine(reference.Path, "Show"), show);
    }

    // Solo el nuevo: el viejo tiene su gancho interno (MoveTests.Every_destination_is_secured…).
    [Fact]
    public async Task Every_target_is_secured_on_disk_before_the_source_goes_and_if_it_cannot_the_source_stays()
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        var one = src.File("uno.bin", 200_000, seed: 1);
        var two = src.File("dos.bin", 200_000, seed: 2);
        var secured = new System.Collections.Concurrent.ConcurrentBag<string>();
        var tap = new IoTap
        {
            BeforeSecure = destination =>
            {
                Assert.True(File.Exists(Path.Combine(src.Path, Path.GetFileName(destination))));
                if (destination == Path.Combine(b.Path, "dos.bin")) throw new IOException("sin volcar");
                secured.Add(destination);
            },
        };
        await using var engine = Engines.Factories.Single(f => f.Name == "new").Create(new EngineSetup { Tap = tap });
        var job = engine.Copy([one, two], [await engine.AddTargetAsync(a.Path), await engine.AddTargetAsync(b.Path)], Move);

        Assert.Equal(new Outcome(4, 0, 0, 0, Removed: 1, Kept: 1), await job.Completion.WaitAsync(Timeout, Ct));
        Assert.False(File.Exists(one));
        Assert.True(File.Exists(two));
        Assert.Contains(Path.Combine(a.Path, "uno.bin"), secured);
        Assert.Contains(Path.Combine(b.Path, "uno.bin"), secured);
        Assert.Contains(await job.EventsAsync(), e => e is { Kind: "SourceKept", Code: "MoveIncomplete" } && e.Path == two);
    }

    // Solo el nuevo: el destino es la propia carpeta del origen por otro camino (un enlace). Quitar el
    // origen sería perder el único fichero que hay.
    [Fact]
    public async Task A_target_that_is_the_source_itself_through_a_link_never_loses_it()
    {
        if (OperatingSystem.IsWindows()) Assert.Skip("Crear enlaces pide permisos en Windows.");
        using var src = new TempDir("src");
        using var links = new TempDir("links");
        var file = src.File("uno.bin", 100_000);
        var link = Path.Combine(links.Path, "otra");
        Directory.CreateSymbolicLink(link, src.Path);
        await using var engine = Engines.Factories.Single(f => f.Name == "new").Create(new EngineSetup());

        var outcome = await engine.Copy([file], [await engine.AddTargetAsync(link)], Move).Completion.WaitAsync(Timeout, Ct);
        Assert.Equal((0, 1), (outcome.Removed, outcome.Kept));
        Assert.True(File.Exists(file));
    }
}
