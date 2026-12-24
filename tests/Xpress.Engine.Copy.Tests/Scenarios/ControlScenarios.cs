namespace Xpress.Engine.Copy.Tests.Scenarios;

/// <summary>Controlar lo que se copia: pausar un disco o todo, cancelar un disco o la tirada, y añadir mientras copia.</summary>
public sealed class ControlScenarios
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(90);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const int _chunk = 256 * 1024;
    private const int _big = 3 * 1024 * 1024 + 17;

    /// <summary>Cuatro ficheros pequeños (los copia cada disco él mismo).</summary>
    private static string Small(TempDir src, string name = "Show", int count = 4)
    {
        for (var i = 0; i < count; i++)
        {
            src.File($"{name}/s1/e{i}.bin", 200_000, seed: i);
        }

        return Path.Combine(src.Path, name);
    }

    /// <summary>Tres grandes (pasan por el lector compartido).</summary>
    private static string Large(TempDir src, string name = "Movies", int count = 3)
    {
        for (var i = 0; i < count; i++)
        {
            src.File($"{name}/m{i}.mkv", _big + i, seed: 10 + i);
        }

        return Path.Combine(src.Path, name);
    }

    /// <summary>Un motor que escribe despacio (para pausar o cancelar a mitad).</summary>
    private static (IEngineUnderTest Engine, IoTap Tap) Slow(int writeMs = 4)
    {
        var tap = new IoTap { BeforeWrite = () => Task.Delay(writeMs, Ct) };
        return (Engines.Create(new EngineSetup { SharedChunk = _chunk, Tap = tap }), tap);
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition, string what)
    {
        var limit = DateTime.UtcNow + _timeout;
        while (!await condition())
        {
            Assert.True(DateTime.UtcNow < limit, $"No llegó: {what}");
            await Task.Delay(10, Ct);
        }
    }

    private static bool HasPartials(string root) =>
        Directory.EnumerateFiles(root, "*.xpart", SearchOption.AllDirectories).Any();

    // Pausar todo.
    [Fact]
    public async Task Pause_all_stops_every_disk_and_resume_finishes()
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        var show = Small(src);
        await using var engine = Engines.Create();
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
        Assert.Equal(new Outcome(8, 0, 0, 0), await job.Completion.WaitAsync(_timeout, Ct));
        Assert.False(await engine.IsPausedAsync());
        Assertions.SameTree(show, Path.Combine(b.Path, "Show"));
    }

    [Fact]
    public async Task A_disk_paused_by_itself_stays_paused_after_resume_all()
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        var show = Small(src);
        await using var engine = Engines.Create();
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
        Assert.Equal(8, (await job.Completion.WaitAsync(_timeout, Ct)).Completed);
    }

    // Pausar un disco en el acto. El otro no se frena. Lo que escribía
    // se conserva y sigue donde iba (HoldScenarios).
    [Fact]
    public async Task Pausing_a_disk_now_does_not_slow_the_other_down()
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        var movies = Large(src);
        var (engine, tap) = Slow();
        await using (engine)
        {
            var ta = await engine.AddTargetAsync(a.Path);
            var tb = await engine.AddTargetAsync(b.Path);
            var job = engine.Copy([movies], [ta, tb]);
            await WaitUntilAsync(() => Task.FromResult(tap.Writes > 4), "empieza a escribir");

            engine.Pause(tb);
            await WaitUntilAsync(async () => (await engine.DeliveredAsync(ta)).Count == 3, "el otro disco termina");
            Assert.True(HasPartials(b.Path));
            Assert.True((await engine.DeliveredAsync(tb)).Count < 3);
            Assert.False(job.Completion.IsCompleted);

            engine.Resume(tb);
            Assert.Equal(new Outcome(6, 0, 0, 0), await job.Completion.WaitAsync(_timeout, Ct));
            Assertions.SameTree(movies, Path.Combine(b.Path, "Movies"));
            Assertions.NoPartials(b.Path);
        }
    }

    // Pausar entre ficheros: termina lo que tiene en curso y no empieza nada más. Con grandes y RAM de
    // sobra «en curso» puede ser todo lo ya leído, así que va con pequeños, que
    // cada disco copia de uno en uno.
    [Fact]
    public async Task Pausing_a_disk_at_the_next_file_starts_nothing_new()
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        var show = Small(src, count: 30);
        var (engine, tap) = Slow(writeMs: 15);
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
            Assert.Equal(new Outcome(60, 0, 0, 0), await job.Completion.WaitAsync(_timeout, Ct));
            Assertions.SameTree(show, Path.Combine(b.Path, "Show"));
        }
    }

    // Cancelar un disco entero. Lo suyo termina como cancelado y no deja nada a medias.
    [Fact]
    public async Task Cancelling_a_disk_cancels_what_it_has_left()
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        var movies = Large(src);
        var (engine, tap) = Slow();
        await using (engine)
        {
            var ta = await engine.AddTargetAsync(a.Path);
            var tb = await engine.AddTargetAsync(b.Path);
            var job = engine.Copy([movies], [ta, tb]);
            await WaitUntilAsync(() => Task.FromResult(tap.Writes > 4), "empieza a escribir");

            engine.Cancel(tb);
            var outcome = await job.Completion.WaitAsync(_timeout, Ct);

            Assert.Equal(6, outcome.Completed + outcome.Cancelled);
            Assert.InRange(outcome.Cancelled, 1, 3);
            Assertions.SameTree(movies, Path.Combine(a.Path, "Movies"));
            Assertions.NoPartials(b.Path);
            foreach (var landed in Assertions.Files(b.Path))
            {
                Assertions.SameFile(Path.Combine(src.Path, landed), Path.Combine(b.Path, landed));
            }
        }
    }

    // Cancelar la tirada. Completion termina; lo que llegó está entero y no queda nada a medias.
    [Fact]
    public async Task Cancelling_the_job_mid_copy_ends_it_cleanly()
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        var movies = Large(src);
        var (engine, tap) = Slow();
        await using (engine)
        {
            var ta = await engine.AddTargetAsync(a.Path);
            var tb = await engine.AddTargetAsync(b.Path, new TargetSetup { Isolated = true });
            var job = engine.Copy([movies], [ta, tb]);
            await WaitUntilAsync(() => Task.FromResult(tap.Writes > 4), "empieza a escribir");

            job.Cancel();
            var outcome = await job.Completion.WaitAsync(_timeout, Ct);

            Assert.Equal(6, outcome.Completed + outcome.Cancelled);
            Assert.True(outcome.Cancelled > 0);
            foreach (var dst in new[] { a, b })
            {
                Assertions.NoPartials(dst.Path);
                foreach (var landed in Assertions.Files(dst.Path))
                {
                    Assertions.SameFile(Path.Combine(src.Path, landed), Path.Combine(dst.Path, landed));
                }
            }
        }
    }

    // Añadir mientras copia. Se suma a la misma tirada y llega todo.
    [Fact]
    public async Task Adding_while_copying_lands_everything_in_the_same_job()
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        var movies = Large(src);
        var show = Small(src);
        var (engine, tap) = Slow();
        await using (engine)
        {
            var ta = await engine.AddTargetAsync(a.Path);
            var job = engine.Copy([movies], [ta]);
            await WaitUntilAsync(() => Task.FromResult(tap.Writes > 2), "empieza a escribir");

            await job.AddAsync([show]);

            Assert.Equal(new Outcome(7, 0, 0, 0), await job.Completion.WaitAsync(_timeout, Ct));
            Assertions.SameTree(movies, Path.Combine(a.Path, "Movies"));
            Assertions.SameTree(show, Path.Combine(a.Path, "Show"));
        }
    }

    // Una tirada terminada no se reabre.
    [Fact]
    public async Task Adding_to_a_finished_job_fails()
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        var show = Small(src);
        await using var engine = Engines.Create();
        var job = engine.Copy([show], [await engine.AddTargetAsync(a.Path)]);
        await job.Completion.WaitAsync(_timeout, Ct);

        await Assert.ThrowsAsync<InvalidOperationException>(() => job.AddAsync([show]));
    }
}
