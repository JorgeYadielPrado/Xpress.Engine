namespace Xpress.Engine.Copy.Next.Tests.Oracle.Scenarios;

/// <summary>
/// Un destino aislado (una memoria USB): su propio lector, con su trozo y su RAM, todo por trozos y asegurado, y en pausa se
/// queda en el mismo byte. Del motor viejo, <c>IsolatedWorker</c>.
/// </summary>
public sealed class IsolatedScenarios
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private const int Chunk = 64 * 1024;

    private static async Task UntilAsync(Func<bool> condition, string what)
    {
        var limit = DateTime.UtcNow + Timeout;
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < limit, $"No llegó: {what}");
            await Task.Delay(5, Ct);
        }
    }

    // En trozos de 2 MB, también si es pequeño: uno pequeño no se copia de golpe sin asegurarlo.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task It_copies_by_its_own_chunks(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        src.File("Show/grande.bin", 7L * 1024 * 1024);   // 4 trozos de 2 MB
        src.File("Show/foto.jpg", 300_000, seed: 2);
        var tap = new IoTap();
        await using var engine = engines.Create(new EngineSetup { Tap = tap });
        var usb = await engine.AddTargetAsync(dst.Path, new TargetSetup { Isolated = true });
        Assert.Equal(new Outcome(2, 0, 0, 0), await engine.Copy([Path.Combine(src.Path, "Show")], [usb]).Completion.WaitAsync(Timeout, Ct));
        Assert.Equal((5, 5), (tap.Reads, tap.Writes));
        Assertions.SameTree(Path.Combine(src.Path, "Show"), Path.Combine(dst.Path, "Show"));
    }

    // Con un trozo pequeño también se copia en trozos lo que en un disco iría de golpe.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task A_small_file_goes_by_chunks_too(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var file = src.File("foto.jpg", 5L * Chunk);
        var tap = new IoTap();
        await using var engine = engines.Create(new EngineSetup { Tap = tap });
        var usb = await engine.AddTargetAsync(dst.Path, new TargetSetup { Isolated = true, IsolatedRead = (Chunk, 10L * Chunk) });
        await engine.Copy([file], [usb]).Completion.WaitAsync(Timeout, Ct);
        Assert.Equal((5, 5), (tap.Reads, tap.Writes));
        Assertions.SameFile(file, Path.Combine(dst.Path, "foto.jpg"));
    }

    // La memoria se para un rato: el lector sigue hasta llenar su RAM, y no más.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task It_reads_ahead_until_its_ram_is_full(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var file = src.File("a.bin", 40L * Chunk);
        var stuck = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tap = new IoTap { BeforeWrite = () => stuck.Task };
        await using var engine = engines.Create(new EngineSetup { Tap = tap });
        var usb = await engine.AddTargetAsync(dst.Path, new TargetSetup { Isolated = true, IsolatedRead = (Chunk, 10L * Chunk) });
        var job = engine.Copy([file], [usb]);
        await UntilAsync(() => tap.Reads >= 10, "lee 10 trozos por delante");
        await Task.Delay(200, Ct);
        Assert.Equal(10, tap.Reads);
        stuck.SetResult();
        Assert.Equal(new Outcome(1, 0, 0, 0), await job.Completion.WaitAsync(Timeout, Ct));
        Assertions.SameFile(file, Path.Combine(dst.Path, "a.bin"));
    }

    // En pausa se queda donde iba: al seguir no lee ni escribe nada dos veces.
    [Theory]
    [MemberData(nameof(PauseCases))]
    public async Task Paused_it_stays_at_the_same_byte(EngineFactory engines, bool everything)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var file = src.File("a.bin", 60L * Chunk);
        var tap = new IoTap { BeforeWrite = () => Task.Delay(5, Ct) };
        await using var engine = engines.Create(new EngineSetup { Tap = tap });
        var usb = await engine.AddTargetAsync(dst.Path, new TargetSetup { Isolated = true, IsolatedRead = (Chunk, 4L * Chunk) });
        var job = engine.Copy([file], [usb]);
        await UntilAsync(() => tap.Writes > 10, "va por la mitad");
        if (everything) engine.PauseAll();
        else engine.Pause(usb);
        await Task.Delay(100, Ct);
        var stopped = tap.Writes;
        await Task.Delay(200, Ct);
        Assert.Equal(stopped, tap.Writes);
        Assert.Single(Directory.GetFiles(dst.Path, "*.xpart"));

        if (everything) engine.ResumeAll();
        else engine.Resume(usb);
        Assert.Equal(new Outcome(1, 0, 0, 0), await job.Completion.WaitAsync(Timeout, Ct));
        Assert.Equal((60, 60), (tap.Reads, tap.Writes));
        Assertions.SameFile(file, Path.Combine(dst.Path, "a.bin"));
    }

    public static TheoryData<EngineFactory, bool> PauseCases() => Engines.WithIsolation();

    // Cancelar en pausa termina al momento y no deja nada; cerrar el motor también.
    [Theory]
    [MemberData(nameof(PauseCases))]
    public async Task Cancelled_or_closed_while_paused_leaves_nothing(EngineFactory engines, bool close)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var file = src.File("a.bin", 60L * Chunk);
        var tap = new IoTap { BeforeWrite = () => Task.Delay(5, Ct) };
        IEngineUnderTest? engine = engines.Create(new EngineSetup { Tap = tap });
        try
        {
            var usb = await engine.AddTargetAsync(dst.Path, new TargetSetup { Isolated = true, IsolatedRead = (Chunk, 4L * Chunk) });
            var job = engine.Copy([file], [usb]);
            await UntilAsync(() => tap.Writes > 5, "empieza");
            engine.Pause(usb);
            await Task.Delay(50, Ct);
            if (close) await CloseAsync();
            else job.Cancel();
            Assert.Equal(1, (await job.Completion.WaitAsync(Timeout, Ct)).Cancelled);
        }
        finally
        {
            await CloseAsync();
        }

        Assertions.NoPartials(dst.Path);
        Assert.False(File.Exists(Path.Combine(dst.Path, "a.bin")));

        // Una sola vez: el viejo no admite cerrarse dos.
        async Task CloseAsync()
        {
            if (Interlocked.Exchange(ref engine, null) is { } open) await open.DisposeAsync().AsTask().WaitAsync(Timeout, Ct);
        }
    }

    // Cambió mientras esperaba en la cola: se copia como está ahora, a la primera y leyéndolo una vez.
    [Theory]
    [MemberData(nameof(PauseCases))]
    public async Task A_file_changed_while_it_waited_is_copied_at_the_first_try(EngineFactory engines, bool isolated)
    {
        foreach (var chunks in new[] { 9, 3 })
        {
            using var src = new TempDir("src");
            using var dst = new TempDir("dst");
            var file = src.File("a.bin", 6L * Chunk);
            var tap = new IoTap();
            await using var engine = engines.Create(new EngineSetup { SharedChunk = Chunk, Tap = tap });
            var target = await engine.AddTargetAsync(dst.Path, new TargetSetup { Isolated = isolated, SmallFilesShared = true, IsolatedRead = (Chunk, 4L * Chunk) });
            engine.PauseAll();
            var job = engine.Copy([file], [target]);
            var limit = DateTime.UtcNow + Timeout;
            while (await engine.WorkCountAsync(target) == 0 && DateTime.UtcNow < limit) await Task.Delay(5, Ct);
            src.File("a.bin", (long)chunks * Chunk, seed: 9);
            engine.ResumeAll();
            Assert.Equal(new Outcome(1, 0, 0, 0), await job.Completion.WaitAsync(Timeout, Ct));
            Assert.Equal(chunks, tap.Reads);
            Assert.DoesNotContain(engine.Seen, e => e.Kind.Contains("Retry", StringComparison.Ordinal));
            Assertions.SameFile(file, Path.Combine(dst.Path, "a.bin"));
            Assert.Equal((long)chunks * Chunk, (await engine.ShowAsync(target)).BytesDone);
        }
    }
}
