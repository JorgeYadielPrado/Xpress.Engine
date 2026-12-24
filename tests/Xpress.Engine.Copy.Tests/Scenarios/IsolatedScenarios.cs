namespace Xpress.Engine.Copy.Tests.Scenarios;

/// <summary>
/// Un destino aislado (una memoria USB): su propio lector, con su trozo y su RAM, todo por trozos y asegurado, y en pausa se queda en el
/// mismo byte.
/// </summary>
public sealed class IsolatedScenarios
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(60);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private const int _chunk = 64 * 1024;

    private static async Task UntilAsync(Func<bool> condition, string what)
    {
        var limit = DateTime.UtcNow + _timeout;
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < limit, $"No llegó: {what}");
            await Task.Delay(5, Ct);
        }
    }

    // En trozos de 2 MB, también si es pequeño: uno pequeño no se copia de golpe sin asegurarlo.
    [Fact]
    public async Task It_copies_by_its_own_chunks()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        src.File("Show/grande.bin", 7L * 1024 * 1024);   // 4 trozos de 2 MB
        src.File("Show/foto.jpg", 300_000, seed: 2);
        var tap = new IoTap();
        await using var engine = Engines.Create(new EngineSetup { Tap = tap });
        var usb = await engine.AddTargetAsync(dst.Path, new TargetSetup { Isolated = true });
        Assert.Equal(new Outcome(2, 0, 0, 0), await engine.Copy([Path.Combine(src.Path, "Show")], [usb]).Completion.WaitAsync(_timeout, Ct));
        Assert.Equal((5, 5), (tap.Reads, tap.Writes));
        Assertions.SameTree(Path.Combine(src.Path, "Show"), Path.Combine(dst.Path, "Show"));
    }

    // Con un trozo pequeño también se copia en trozos lo que en un disco iría de golpe.
    [Fact]
    public async Task A_small_file_goes_by_chunks_too()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var file = src.File("foto.jpg", 5L * _chunk);
        var tap = new IoTap();
        await using var engine = Engines.Create(new EngineSetup { Tap = tap });
        var usb = await engine.AddTargetAsync(dst.Path, new TargetSetup { Isolated = true, IsolatedRead = (_chunk, 10L * _chunk) });
        await engine.Copy([file], [usb]).Completion.WaitAsync(_timeout, Ct);
        Assert.Equal((5, 5), (tap.Reads, tap.Writes));
        Assertions.SameFile(file, Path.Combine(dst.Path, "foto.jpg"));
    }

    // La memoria se para un rato: el lector sigue hasta llenar su RAM, y no más.
    [Fact]
    public async Task It_reads_ahead_until_its_ram_is_full()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var file = src.File("a.bin", 40L * _chunk);
        var stuck = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tap = new IoTap { BeforeWrite = () => stuck.Task };
        await using var engine = Engines.Create(new EngineSetup { Tap = tap });
        var usb = await engine.AddTargetAsync(dst.Path, new TargetSetup { Isolated = true, IsolatedRead = (_chunk, 10L * _chunk) });
        var job = engine.Copy([file], [usb]);
        await UntilAsync(() => tap.Reads >= 10, "lee 10 trozos por delante");
        await Task.Delay(200, Ct);
        Assert.Equal(10, tap.Reads);
        stuck.SetResult();
        Assert.Equal(new Outcome(1, 0, 0, 0), await job.Completion.WaitAsync(_timeout, Ct));
        Assertions.SameFile(file, Path.Combine(dst.Path, "a.bin"));
    }

    // En pausa se queda donde iba: al seguir no lee ni escribe nada dos veces.
    [Theory, InlineData(false), InlineData(true)]
    public async Task Paused_it_stays_at_the_same_byte(bool everything)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var file = src.File("a.bin", 60L * _chunk);
        var tap = new IoTap { BeforeWrite = () => Task.Delay(5, Ct) };
        await using var engine = Engines.Create(new EngineSetup { Tap = tap });
        var usb = await engine.AddTargetAsync(dst.Path, new TargetSetup { Isolated = true, IsolatedRead = (_chunk, 4L * _chunk) });
        var job = engine.Copy([file], [usb]);
        await UntilAsync(() => tap.Writes > 10, "va por la mitad");
        if (everything)
        {
            engine.PauseAll();
        }
        else
        {
            engine.Pause(usb);
        }

        await Task.Delay(100, Ct);
        var stopped = tap.Writes;
        await Task.Delay(200, Ct);
        Assert.Equal(stopped, tap.Writes);
        Assert.Single(Directory.GetFiles(dst.Path, "*.xpart"));

        if (everything)
        {
            engine.ResumeAll();
        }
        else
        {
            engine.Resume(usb);
        }

        Assert.Equal(new Outcome(1, 0, 0, 0), await job.Completion.WaitAsync(_timeout, Ct));
        Assert.Equal((60, 60), (tap.Reads, tap.Writes));
        Assertions.SameFile(file, Path.Combine(dst.Path, "a.bin"));
    }

    // Cancelar en pausa termina al momento y no deja nada; cerrar el motor también.
    [Theory, InlineData(false), InlineData(true)]
    public async Task Cancelled_or_closed_while_paused_leaves_nothing(bool close)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var file = src.File("a.bin", 60L * _chunk);
        var tap = new IoTap { BeforeWrite = () => Task.Delay(5, Ct) };
        var engine = Engines.Create(new EngineSetup { Tap = tap });
        try
        {
            var usb = await engine.AddTargetAsync(dst.Path, new TargetSetup { Isolated = true, IsolatedRead = (_chunk, 4L * _chunk) });
            var job = engine.Copy([file], [usb]);
            await UntilAsync(() => tap.Writes > 5, "empieza");
            engine.Pause(usb);
            await Task.Delay(50, Ct);
            if (close)
            {
                await CloseAsync();
            }
            else
            {
                job.Cancel();
            }

            Assert.Equal(1, (await job.Completion.WaitAsync(_timeout, Ct)).Cancelled);
        }
        finally
        {
            await CloseAsync();
        }

        Assertions.NoPartials(dst.Path);
        Assert.False(File.Exists(Path.Combine(dst.Path, "a.bin")));

        async Task CloseAsync()
        {
            if (Interlocked.Exchange(ref engine, null) is { } open)
            {
                await open.DisposeAsync().AsTask().WaitAsync(_timeout, Ct);
            }
        }
    }

    // Cambió mientras esperaba en la cola: se copia como está ahora, a la primera y leyéndolo una vez.
    [Theory, InlineData(false), InlineData(true)]
    public async Task A_file_changed_while_it_waited_is_copied_at_the_first_try(bool isolated)
    {
        foreach (var chunks in new[] { 9, 3 })
        {
            using var src = new TempDir("src");
            using var dst = new TempDir("dst");
            var file = src.File("a.bin", 6L * _chunk);
            var tap = new IoTap();
            await using var engine = Engines.Create(new EngineSetup { SharedChunk = _chunk, Tap = tap });
            var target = await engine.AddTargetAsync(dst.Path, new TargetSetup { Isolated = isolated, SmallFilesShared = true, IsolatedRead = (_chunk, 4L * _chunk) });
            engine.PauseAll();
            var job = engine.Copy([file], [target]);
            var limit = DateTime.UtcNow + _timeout;
            while (await engine.WorkCountAsync(target) == 0 && DateTime.UtcNow < limit)
            {
                await Task.Delay(5, Ct);
            }

            src.File("a.bin", (long)chunks * _chunk, seed: 9);
            engine.ResumeAll();
            Assert.Equal(new Outcome(1, 0, 0, 0), await job.Completion.WaitAsync(_timeout, Ct));
            Assert.Equal(chunks, tap.Reads);
            Assert.DoesNotContain(engine.Seen, e => e.Kind.Contains("Retry", StringComparison.Ordinal));
            Assertions.SameFile(file, Path.Combine(dst.Path, "a.bin"));
            Assert.Equal((long)chunks * _chunk, (await engine.ShowAsync(target)).BytesDone);
        }
    }
}
