namespace Xpress.Engine.Copy.Next.Tests.Oracle.Scenarios;

/// <summary>
/// F3 — Controlar lo que se copia (plan §5): pausar un disco o todo, cancelar un disco o la tirada, y
/// añadir mientras copia. Del motor viejo: <c>PauseAllCloneTests</c> (la pausa general),
/// <c>JobProgressTests</c> (pausa y cancelación) y <c>CopyJob.Add</c>.
/// </summary>
public sealed class ControlScenarios
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(90);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const int Chunk = 256 * 1024;
    private const int Big = 3 * 1024 * 1024 + 17;

    /// <summary>Cuatro ficheros pequeños (los copia cada disco él mismo).</summary>
    private static string Small(TempDir src, string name = "Show", int count = 4)
    {
        for (var i = 0; i < count; i++) src.File($"{name}/s1/e{i}.bin", 200_000, seed: i);
        return Path.Combine(src.Path, name);
    }

    /// <summary>Tres grandes (pasan por el lector compartido).</summary>
    private static string Large(TempDir src, string name = "Movies", int count = 3)
    {
        for (var i = 0; i < count; i++) src.File($"{name}/m{i}.mkv", Big + i, seed: 10 + i);
        return Path.Combine(src.Path, name);
    }

    /// <summary>Un motor que escribe despacio (para pausar o cancelar a mitad).</summary>
    private static (IEngineUnderTest Engine, IoTap Tap) Slow(EngineFactory engines, int writeMs = 4)
    {
        var tap = new IoTap { BeforeWrite = () => Task.Delay(writeMs, Ct) };
        return (engines.Create(new EngineSetup { SharedChunk = Chunk, Tap = tap }), tap);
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

    private static bool HasPartials(string root) =>
        Directory.EnumerateFiles(root, "*.xpart", SearchOption.AllDirectories).Any();

    // Flujo 3: pausar todo. PauseAllCloneTests.Pause_all_stops_every_target_and_resume_finishes
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Pause_all_stops_every_disk_and_resume_finishes(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        var show = Small(src);
        await using var engine = engines.Create();
        var ta = await engine.AddTargetAsync(a.Path);
        engine.PauseAll();
        var tb = await engine.AddTargetAsync(b.Path, new TargetSetup { Isolated = true });   // llega en pausa

        var job = engine.Copy([show], [ta, tb]);
        await Task.Delay(300, Ct);
        Assert.True(await engine.IsPausedAsync());
        Assert.True(await engine.IsPausedAsync(ta));
        Assert.True(await engine.IsPausedAsync(tb));
        Assert.Empty(await engine.DeliveredAsync(ta));
        Assert.Empty(await engine.DeliveredAsync(tb));
        Assert.False(job.Completion.IsCompleted);

        engine.ResumeAll();
        Assert.Equal(new Outcome(8, 0, 0, 0), await job.Completion.WaitAsync(Timeout, Ct));
        Assert.False(await engine.IsPausedAsync());
        Assertions.SameTree(show, Path.Combine(b.Path, "Show"));
    }

    // PauseAllCloneTests.A_target_paused_by_itself_stays_paused_after_resume_all
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task A_disk_paused_by_itself_stays_paused_after_resume_all(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        var show = Small(src);
        await using var engine = engines.Create();
        var ta = await engine.AddTargetAsync(a.Path);
        var tb = await engine.AddTargetAsync(b.Path);
        engine.Pause(tb);
        engine.PauseAll();
        engine.Resume(tb);   // con la pausa general sigue esperando
        Assert.True(await engine.IsPausedAsync(tb));
        engine.Pause(tb);

        var job = engine.Copy([show], [ta, tb]);
        engine.ResumeAll();
        await WaitUntilAsync(async () => (await engine.DeliveredAsync(ta)).Count == 4, "el disco no pausado termina");
        Assert.True(await engine.IsPausedAsync(tb));
        Assert.Empty(await engine.DeliveredAsync(tb));

        engine.Resume(tb);
        Assert.Equal(8, (await job.Completion.WaitAsync(Timeout, Ct)).Completed);
    }

    // Flujo 2: pausar un disco en el acto. El otro no se frena. El viejo corta lo que escribía y lo empieza de cero; el nuevo
    // lo conserva y sigue donde iba (pedido por el usuario; HoldScenarios).
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Pausing_a_disk_now_does_not_slow_the_other_down(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        var movies = Large(src);
        var (engine, tap) = Slow(engines);
        await using (engine)
        {
            var ta = await engine.AddTargetAsync(a.Path);
            var tb = await engine.AddTargetAsync(b.Path);
            var job = engine.Copy([movies], [ta, tb]);
            await WaitUntilAsync(() => Task.FromResult(tap.Writes > 4), "empieza a escribir");

            engine.Pause(tb);
            await WaitUntilAsync(async () => (await engine.DeliveredAsync(ta)).Count == 3, "el otro disco termina");
            if (engines.Name == "old") await WaitUntilAsync(() => Task.FromResult(!HasPartials(b.Path)), "el parcial cortado se quita");
            else Assert.True(HasPartials(b.Path));
            Assert.True((await engine.DeliveredAsync(tb)).Count < 3);
            Assert.False(job.Completion.IsCompleted);

            engine.Resume(tb);
            Assert.Equal(new Outcome(6, 0, 0, 0), await job.Completion.WaitAsync(Timeout, Ct));
            Assertions.SameTree(movies, Path.Combine(b.Path, "Movies"));
            Assertions.NoPartials(b.Path);
        }
    }

    // Pausar entre ficheros: termina lo que tiene en curso y no empieza nada más. Con grandes y RAM de
    // sobra «en curso» puede ser todo lo ya leído (los dos motores igual), así que va con pequeños, que
    // cada disco copia de uno en uno.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Pausing_a_disk_at_the_next_file_starts_nothing_new(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        var show = Small(src, count: 30);
        var (engine, tap) = Slow(engines, writeMs: 15);
        await using (engine)
        {
            var ta = await engine.AddTargetAsync(a.Path);
            var tb = await engine.AddTargetAsync(b.Path);
            var job = engine.Copy([show], [ta, tb]);
            await WaitUntilAsync(async () => (await engine.DeliveredAsync(tb)).Count > 1, "empieza a copiar");

            engine.Pause(tb, atNextFile: true);
            await WaitUntilAsync(async () => (await engine.DeliveredAsync(ta)).Count == 30, "el otro disco termina");
            var landed = (await engine.DeliveredAsync(tb)).Count;
            await Task.Delay(200, Ct);
            Assert.Equal(landed, (await engine.DeliveredAsync(tb)).Count);   // no empieza nada nuevo
            Assert.True(landed < 30, $"Entregó {landed} de 30 tras pausar");
            Assert.True(await engine.IsPausedAsync(tb));
            Assertions.NoPartials(b.Path);

            engine.Resume(tb);
            Assert.Equal(new Outcome(60, 0, 0, 0), await job.Completion.WaitAsync(Timeout, Ct));
            Assertions.SameTree(show, Path.Combine(b.Path, "Show"));
        }
    }

    // Flujo 6: cancelar un disco entero. Lo suyo termina como cancelado y no deja nada a medias.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Cancelling_a_disk_cancels_what_it_has_left(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        var movies = Large(src);
        var (engine, tap) = Slow(engines);
        await using (engine)
        {
            var ta = await engine.AddTargetAsync(a.Path);
            var tb = await engine.AddTargetAsync(b.Path);
            var job = engine.Copy([movies], [ta, tb]);
            await WaitUntilAsync(() => Task.FromResult(tap.Writes > 4), "empieza a escribir");

            engine.Cancel(tb);
            var outcome = await job.Completion.WaitAsync(Timeout, Ct);

            Assert.Equal(6, outcome.Completed + outcome.Cancelled);
            Assert.InRange(outcome.Cancelled, 1, 3);
            Assertions.SameTree(movies, Path.Combine(a.Path, "Movies"));
            Assertions.NoPartials(b.Path);
            foreach (var landed in Assertions.Files(b.Path)) Assertions.SameFile(Path.Combine(src.Path, landed), Path.Combine(b.Path, landed));
        }
    }

    // Flujo 6: cancelar la tirada. Completion termina; lo que llegó está entero y no queda nada a medias.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Cancelling_the_job_mid_copy_ends_it_cleanly(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        var movies = Large(src);
        var (engine, tap) = Slow(engines);
        await using (engine)
        {
            var ta = await engine.AddTargetAsync(a.Path);
            var tb = await engine.AddTargetAsync(b.Path, new TargetSetup { Isolated = true });
            var job = engine.Copy([movies], [ta, tb]);
            await WaitUntilAsync(() => Task.FromResult(tap.Writes > 4), "empieza a escribir");

            job.Cancel();
            var outcome = await job.Completion.WaitAsync(Timeout, Ct);

            Assert.Equal(6, outcome.Completed + outcome.Cancelled);
            Assert.True(outcome.Cancelled > 0);
            foreach (var dst in new[] { a, b })
            {
                Assertions.NoPartials(dst.Path);
                foreach (var landed in Assertions.Files(dst.Path)) Assertions.SameFile(Path.Combine(src.Path, landed), Path.Combine(dst.Path, landed));
            }
        }
    }

    // Flujo 1: añadir mientras copia. Se suma a la misma tirada y llega todo.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Adding_while_copying_lands_everything_in_the_same_job(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        var movies = Large(src);
        var show = Small(src);
        var (engine, tap) = Slow(engines);
        await using (engine)
        {
            var ta = await engine.AddTargetAsync(a.Path);
            var job = engine.Copy([movies], [ta]);
            await WaitUntilAsync(() => Task.FromResult(tap.Writes > 2), "empieza a escribir");

            await job.AddAsync([show]);

            Assert.Equal(new Outcome(7, 0, 0, 0), await job.Completion.WaitAsync(Timeout, Ct));
            Assertions.SameTree(movies, Path.Combine(a.Path, "Movies"));
            Assertions.SameTree(show, Path.Combine(a.Path, "Show"));
        }
    }

    // Una tirada terminada no se reabre.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Adding_to_a_finished_job_fails(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        var show = Small(src);
        await using var engine = engines.Create();
        var job = engine.Copy([show], [await engine.AddTargetAsync(a.Path)]);
        await job.Completion.WaitAsync(Timeout, Ct);

        await Assert.ThrowsAsync<InvalidOperationException>(() => job.AddAsync([show]));
    }
}
