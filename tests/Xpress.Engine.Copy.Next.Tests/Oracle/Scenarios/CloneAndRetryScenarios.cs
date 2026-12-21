namespace Xpress.Engine.Copy.Next.Tests.Oracle.Scenarios;

/// <summary>
/// F8a — Clonar un disco en otros y volver a copiar lo que falló, a mano o solo cuando el disco vuelve. Del
/// motor viejo: <c>PauseAllCloneTests</c> (clonar), <c>DisconnectTests</c> y <c>RecopyTests</c>.
/// </summary>
public sealed class CloneAndRetryScenarios
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly int Eio = OperatingSystem.IsWindows() ? unchecked((int)0x8007001F) : 5;
    private static readonly int DiskFull = OperatingSystem.IsWindows() ? unchecked((int)0x80070070) : 28;

    private static string MakeShow(TempDir src, int files = 4)
    {
        for (var i = 0; i < files; i++) src.File($"Show/s1/e{i}.bin", 100_000, seed: i + 1);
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

    // ───────── clonar ─────────

    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Clone_gives_others_the_same_files_in_the_same_place(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        using var c = new TempDir("c");
        var show = MakeShow(src);
        await using var engine = engines.Create(new EngineSetup());
        var ta = await engine.AddTargetAsync(a.Path);
        TargetRef[] others = [await engine.AddTargetAsync(b.Path), await engine.AddTargetAsync(c.Path)];
        await engine.Copy([show], [ta], new CopySetup { Layout = Layout.Preserve }).Completion.WaitAsync(Timeout, Ct);

        // Usarían otra estructura, pero el clon respeta las rutas del modelo.
        var job = await engine.CloneAsync(ta, others, new CopySetup { Layout = Layout.OnlyFiles });

        Assert.Equal(new Outcome(8, 0, 0, 0), await job.Completion.WaitAsync(Timeout, Ct));
        Assertions.SameTree(a.Path, b.Path);
        Assertions.SameTree(a.Path, c.Path);
    }

    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Clone_includes_what_is_on_its_way_and_not_what_was_cancelled(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        var show = MakeShow(src);
        await using var engine = engines.Create(new EngineSetup());
        var ta = await engine.AddTargetAsync(a.Path);
        var tb = await engine.AddTargetAsync(b.Path);
        engine.Pause(ta);
        engine.Copy([show], [ta]);
        await WaitUntilAsync(async () => await engine.WorkCountAsync(ta) == 4, "en cola");
        await engine.CancelFileAsync(ta, (await engine.WorkAsync(ta))[0].Id);

        Assert.Equal(new Outcome(3, 0, 0, 0), await (await engine.CloneAsync(ta, [tb])).Completion.WaitAsync(Timeout, Ct));
        Assert.Equal(["Show/s1/e1.bin", "Show/s1/e2.bin", "Show/s1/e3.bin"], Assertions.Files(b.Path));
    }

    // Se lee del original, nunca del disco modelo: lo que ya no está allí falla y se dice; si se movió, también.
    [Theory, MemberData(nameof(Engines.WithIsolation), MemberType = typeof(Engines))]
    public async Task Clone_reads_only_from_the_original(EngineFactory engines, bool moved)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        var show = MakeShow(src);
        await using var engine = engines.Create(new EngineSetup());
        var ta = await engine.AddTargetAsync(a.Path);
        await engine.Copy([show], [ta], new CopySetup { Move = moved }).Completion.WaitAsync(Timeout, Ct);
        if (!moved) File.Delete(Path.Combine(show, "s1", "e1.bin"));

        var job = await engine.CloneAsync(ta, [await engine.AddTargetAsync(b.Path)]);
        Assert.Equal(moved ? new Outcome(0, 0, 4, 0) : new Outcome(3, 0, 1, 0), await job.Completion.WaitAsync(Timeout, Ct));
        var failed = (await job.EventsAsync()).Where(e => e.Kind == "ItemFailed").ToList();
        Assert.Equal(moved ? 4 : 1, failed.Count);
        Assert.All(failed, f => Assert.Equal(moved ? "SourceMoved" : "SourceMissing", f.Code));
        Assert.False(File.Exists(Path.Combine(b.Path, "Show", "s1", "e1.bin")));
    }

    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Clone_refuses_itself_moving_and_an_empty_target(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        await using var engine = engines.Create(new EngineSetup());
        var ta = await engine.AddTargetAsync(a.Path);
        var tb = await engine.AddTargetAsync(b.Path);
        await engine.Copy([MakeShow(src)], [ta]).Completion.WaitAsync(Timeout, Ct);

        await Assert.ThrowsAsync<ArgumentException>(() => engine.CloneAsync(ta, [ta, tb]));
        await Assert.ThrowsAsync<ArgumentException>(() => engine.CloneAsync(ta, [tb], new CopySetup { Move = true }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => engine.CloneAsync(tb, [ta]));
    }

    // ───────── volver a copiar lo que falló ─────────

    // A mano se reintenta todo, también lo definitivo: se habrá arreglado.
    [Theory, MemberData(nameof(Engines.WithIsolation), MemberType = typeof(Engines))]
    public async Task Failed_files_can_be_copied_again_by_hand(EngineFactory engines, bool permanent)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        var show = MakeShow(src);
        var writes = 0;
        var tap = new IoTap { BeforeWrite = () => Interlocked.Increment(ref writes) == 2 ? throw new IOException("mal", permanent ? DiskFull : Eio) : Task.CompletedTask };
        await using var engine = engines.Create(new EngineSetup { Tap = tap, DeviceProbeWindow = TimeSpan.FromMilliseconds(50) });
        var target = await engine.AddTargetAsync(a.Path);
        Assert.Equal(new Outcome(3, 0, 1, 0), await engine.Copy([show], [target], new CopySetup { Retries = 0 }).Completion.WaitAsync(Timeout, Ct));
        Assert.Single(await engine.WorkAsync(target), w => w.State == "Failed");

        await engine.RetryFailedAsync(target);

        await WaitUntilAsync(async () => (await engine.WorkAsync(target)) is { Count: 4 } work && work.All(w => w.State == "Done"), "se copia lo que falló");
        Assertions.SameTree(show, Path.Combine(a.Path, "Show"));
        await engine.RetryFailedAsync(target);                               // ya no hay nada
        await Task.Delay(200, Ct);
        Assert.Equal(4, await engine.WorkCountAsync(target));
    }

    // Lo que falló hacia un disco que luego se va y vuelve se copia solo; lo definitivo, no.
    [Theory, MemberData(nameof(Engines.WithIsolation), MemberType = typeof(Engines))]
    public async Task What_failed_is_copied_by_itself_when_the_device_comes_back_unless_it_was_definitive(EngineFactory engines, bool permanent)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        var show = MakeShow(src);
        var (writes, away) = (0, 0);
        var tap = new IoTap { BeforeWrite = () => Interlocked.Increment(ref writes) == 2 ? throw new IOException("mal", permanent ? DiskFull : Eio) : Task.CompletedTask };
        await using var engine = engines.Create(new EngineSetup
        {
            Tap = tap, DeviceProbeWindow = TimeSpan.FromMilliseconds(50), Unplugged = _ => Volatile.Read(ref away) == 1,
        });
        var target = await engine.AddTargetAsync(a.Path);
        await engine.Copy([show], [target], new CopySetup { Retries = 0 }).Completion.WaitAsync(Timeout, Ct);

        Volatile.Write(ref away, 1);
        await WaitUntilAsync(async () => !await engine.IsConnectedAsync(target), "se va");
        Volatile.Write(ref away, 0);
        await WaitUntilAsync(async () => await engine.IsConnectedAsync(target), "vuelve");

        if (permanent)
        {
            await Task.Delay(500, Ct);
            Assert.Single(await engine.WorkAsync(target), w => w.State == "Failed");
            return;
        }
        await WaitUntilAsync(async () => (await engine.DeliveredAsync(target)).Count == 4, "se copia lo que falló");
        Assertions.SameTree(show, Path.Combine(a.Path, "Show"));
        Assertions.NoPartials(a.Path);
    }

    // Quitar un fallido de la lista es olvidarlo: ya no se reintenta.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task A_failed_file_taken_off_the_list_is_not_retried(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        var show = MakeShow(src);
        var writes = 0;
        var tap = new IoTap { BeforeWrite = () => Interlocked.Increment(ref writes) == 2 ? throw new IOException("lleno", DiskFull) : Task.CompletedTask };
        await using var engine = engines.Create(new EngineSetup { Tap = tap });
        var target = await engine.AddTargetAsync(a.Path);
        await engine.Copy([show], [target]).Completion.WaitAsync(Timeout, Ct);
        var failed = (await engine.WorkAsync(target)).Single(w => w.State == "Failed");
        Assert.Equal(1, await engine.RemoveFromWorkAsync(target, [failed.Id]));

        await engine.RetryFailedAsync(target);
        await Task.Delay(300, Ct);
        Assert.Equal(3, Assertions.Files(a.Path).Count);
    }

    // Mover con un fallido: al volver a copiarlo bien, su origen se quita.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task A_moved_file_that_failed_loses_its_source_once_the_retry_delivers_it(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        var file = src.File("uno.bin", 100_000);
        var writes = 0;
        var tap = new IoTap { BeforeWrite = () => Interlocked.Increment(ref writes) == 1 ? throw new IOException("lleno", DiskFull) : Task.CompletedTask };
        await using var engine = engines.Create(new EngineSetup { Tap = tap });
        var target = await engine.AddTargetAsync(a.Path);
        Assert.Equal(new Outcome(0, 0, 1, 0, Kept: 1), await engine.Copy([file], [target], new CopySetup { Move = true }).Completion.WaitAsync(Timeout, Ct));

        await engine.RetryFailedAsync(target);
        await WaitUntilAsync(() => Task.FromResult(!File.Exists(file)), "el origen se quita");
        Assert.True(File.Exists(Path.Combine(a.Path, "uno.bin")));
    }

    // ───────── tirar otra vez ─────────

    // RecopyTests: el mismo fichero (con otro contenido) cuenta una vez; idéntico desde otro origen, se omite.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task The_same_file_thrown_again_counts_once(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var again = new TempDir("again");
        using var a = new TempDir("a");
        var show = MakeShow(src);
        await using var engine = engines.Create(new EngineSetup());
        var target = await engine.AddTargetAsync(a.Path);
        await engine.Copy([show], [target]).Completion.WaitAsync(Timeout, Ct);

        for (var i = 0; i < 4; i++)
        {
            var copy = again.File($"Show/s1/e{i}.bin", i == 0 ? 150_000 : 100_000, seed: i + 1);
            File.SetLastWriteTimeUtc(copy, File.GetLastWriteTimeUtc(Path.Combine(show, "s1", $"e{i}.bin")));
        }
        Assert.Equal(new Outcome(1, 3, 0, 0), await engine.Copy([Path.Combine(again.Path, "Show")], [target]).Completion.WaitAsync(Timeout, Ct));
        Assert.Equal(4, (await engine.DeliveredAsync(target)).Count);
        Assert.Equal(4, await engine.WorkCountAsync(target));
        Assertions.SameTree(Path.Combine(again.Path, "Show"), Path.Combine(a.Path, "Show"));
    }

    // Lo que no se puede ni recorrer cuenta como fallo de la tirada.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task A_dropped_path_that_does_not_exist_counts_as_failed(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        await using var engine = engines.Create(new EngineSetup());
        var job = engine.Copy([MakeShow(src), Path.Combine(src.Path, "no-existe")], [await engine.AddTargetAsync(a.Path)]);
        Assert.Equal(new Outcome(4, 0, 1, 0), await job.Completion.WaitAsync(Timeout, Ct));
    }
}
