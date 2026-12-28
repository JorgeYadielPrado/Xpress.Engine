namespace Xpress.Engine.Copy.Tests.Scenarios;

/// <summary>
/// Disco colgado: una operación de disco que no responde en su plazo (<c>StallTimeout</c>) se abandona y el intento se reintenta solo;
/// los demás discos siguen. Las esperas legítimas (pausa, un disco lento que avanza) no cuentan.
/// </summary>
public sealed class StallScenarios
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan _stall = TimeSpan.FromMilliseconds(300);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly CopySetup _fastRetries = new() { RetryDelays = [TimeSpan.FromMilliseconds(10)] };

    private static string Show(TempDir src, int files, int size)
    {
        for (var i = 0; i < files; i++)
        {
            src.File($"Show/e{i}.bin", size, seed: i);
        }

        return Path.Combine(src.Path, "Show");
    }

    private static bool Same(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Lo colgado se reintentó, y todo reintento fue por no responder (en una máquina cargada una
    /// operación de verdad también puede pasar del plazo corto de estos tests: reintentarla es lo correcto).
    /// </summary>
    private static void OnlyStalls(IReadOnlyList<Observed> events)
    {
        var retries = events.Where(e => e.Kind == "FileRetrying").ToList();
        Assert.NotEmpty(retries);
        Assert.All(retries, r => Assert.Equal("Stalled", r.Code));
    }

    [Theory, InlineData(false), InlineData(true)]
    public async Task A_write_that_never_returns_is_abandoned_and_retried(bool isolated)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = Show(src, 3, 2 * 1024 * 1024);
        var hang = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writes = 0;
        var tap = new IoTap { BeforeWrite = () => Interlocked.Increment(ref writes) == 3 ? hang.Task : Task.CompletedTask };
        await using var engine = Engines.Create(new EngineSetup { Tap = tap, SharedChunk = 256 * 1024, StallTimeout = _stall });
        var target = await engine.AddTargetAsync(dst.Path, new TargetSetup { Isolated = isolated });

        var job = engine.Copy([show], [target], _fastRetries);
        var result = await job.Completion.WaitAsync(_timeout, Ct);

        Assert.Equal(0, result.Failed);
        OnlyStalls(await job.EventsAsync());
        Assertions.SameTree(show, Path.Combine(dst.Path, "Show"));
        Assertions.NoPartials(dst.Path);
        hang.SetResult();   // el disco «vuelve»: lo abandonado termina sin tocar nada
        await Task.Delay(200, Ct);
        Assertions.SameTree(show, Path.Combine(dst.Path, "Show"));
        Assertions.NoPartials(dst.Path);
        Assert.Equal(0, engine.RamInUse);
    }

    [Fact]
    public async Task A_small_file_copied_whole_that_never_returns_is_abandoned_and_retried()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = Show(src, 4, 8 * 1024);
        var hang = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writes = 0;
        var tap = new IoTap { BeforeWrite = () => Interlocked.Increment(ref writes) == 2 ? hang.Task : Task.CompletedTask };
        await using var engine = Engines.Create(new EngineSetup { Tap = tap, StallTimeout = _stall });
        var target = await engine.AddTargetAsync(dst.Path);   // los pequeños, enteros (Direct)

        var job = engine.Copy([show], [target], _fastRetries);
        var result = await job.Completion.WaitAsync(_timeout, Ct);

        Assert.Equal(0, result.Failed);
        OnlyStalls(await job.EventsAsync());
        Assertions.SameTree(show, Path.Combine(dst.Path, "Show"));
        Assertions.NoPartials(dst.Path);
        hang.SetResult();
    }

    [Fact]
    public async Task A_hung_disk_never_holds_back_the_others()
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        var show = Show(src, 3, 2 * 1024 * 1024);
        var hang = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tap = new IoTap { BeforeWriteTo = root => Same(root, a.Path) ? hang.Task : Task.CompletedTask };
        await using var engine = Engines.Create(new EngineSetup { Tap = tap, SharedChunk = 256 * 1024, StallTimeout = _stall });
        var hung = await engine.AddTargetAsync(a.Path);
        var ok = await engine.AddTargetAsync(b.Path);

        var job = engine.Copy([show], [hung, ok], new CopySetup { Retries = 0 });
        var result = await job.Completion.WaitAsync(_timeout, Ct);

        // El sano lo tiene todo; el colgado falla sus ficheros y la tirada termina.
        Assertions.SameTree(show, Path.Combine(b.Path, "Show"));
        Assert.Equal(new Outcome(3, 0, 3, 0), result);
        Assert.All((await job.EventsAsync()).Where(e => e.Kind == "FileFailed"), f => Assert.Equal("Stalled", f.Code));
        Assertions.NoPartials(a.Path);
        hang.SetResult();
        // Lo abandonado despierta, se limpia y devuelve su memoria: se espera a que pase, tarde lo que tarde el equipo.
        for (var until = DateTime.UtcNow + _timeout; DateTime.UtcNow < until && (engine.RamInUse != 0 || Directory.EnumerateFiles(a.Path, "*.xpart", SearchOption.AllDirectories).Any());)
        {
            await Task.Delay(50, Ct);
        }

        Assertions.NoPartials(a.Path);
        Assert.Equal(0, engine.RamInUse);
    }

    [Theory, InlineData(false), InlineData(true)]
    public async Task A_slow_disk_that_keeps_going_and_a_long_pause_never_count_as_stalls(bool isolated)
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("CI") is "true", "Depende de tiempos reales: no fiable en los runners del CI");
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = Show(src, 2, 2 * 1024 * 1024);
        var stall = TimeSpan.FromSeconds(1);
        var writes = 0;
        // Cada trozo tarda un tercio del plazo: lento, pero avanza.
        var tap = new IoTap
        {
            BeforeWrite = async () =>
            {
                Interlocked.Increment(ref writes);
                await Task.Delay(stall / 3, Ct);
            },
        };
        await using var engine = Engines.Create(new EngineSetup { Tap = tap, SharedChunk = 512 * 1024, StallTimeout = stall });
        var target = await engine.AddTargetAsync(dst.Path, new TargetSetup { Isolated = isolated });

        var job = engine.Copy([show], [target], _fastRetries);
        var limit = DateTime.UtcNow + _timeout;
        while (Volatile.Read(ref writes) < 1)
        {
            Assert.True(DateTime.UtcNow < limit, "No empezó a escribir.");
            await Task.Delay(10, Ct);
        }
        engine.Pause(target, atNextFile: true);
        await Task.Delay(stall * 3, Ct);   // en pausa mucho más que el plazo
        engine.Resume(target);
        var result = await job.Completion.WaitAsync(_timeout, Ct);

        Assert.Equal(0, result.Failed);
        Assert.DoesNotContain(await job.EventsAsync(), e => e.Kind == "FileRetrying");
        Assertions.SameTree(show, Path.Combine(dst.Path, "Show"));
        Assertions.NoPartials(dst.Path);
    }

    [Fact]
    public async Task Closing_with_an_operation_that_never_returns_does_not_hang()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = Show(src, 2, 2 * 1024 * 1024);
        var hang = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tap = new IoTap
        {
            BeforeWrite = () =>
            {
                writing.TrySetResult();
                return hang.Task;   // nunca vuelve
            },
        };
        var engine = Engines.Create(new EngineSetup { Tap = tap, SharedChunk = 256 * 1024, StallTimeout = _stall });
        var job = engine.Copy([show], [await engine.AddTargetAsync(dst.Path)]);
        await writing.Task.WaitAsync(_timeout, Ct);

        await engine.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(20), Ct);
        await job.Completion.WaitAsync(_timeout, Ct);
        hang.SetResult();
    }

    // Se avisa una vez cuando deja de contestar y otra cuando vuelve. El lento es él, no el otro ni el origen.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_disk_that_takes_long_to_answer_is_announced_and_also_when_it_answers(bool isolated)
    {
        using var src = new TempDir("src");
        using var slow = new TempDir("slow");
        using var fast = new TempDir("fast");
        var file = src.File("Show/e.bin", 3_000_000);
        var answer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var engine = (EngineUnderTest)Engines.Create(new EngineSetup
        {
            SlowAfter = TimeSpan.FromMilliseconds(300),
            SharedChunk = 1024 * 1024,
            Tap = new IoTap { BeforeWriteTo = root => root == slow.Path ? answer.Task : Task.CompletedTask },
        });
        List<TargetRef> targets = [await engine.AddTargetAsync(slow.Path, new TargetSetup { Isolated = isolated }), await engine.AddTargetAsync(fast.Path)];
        var job = engine.Copy([file], targets);

        await WaitSeenAsync(engine, "Slow");
        Assert.Equal([true, false], (await engine.SnapshotAsync()).Targets.Select(t => t.IsSlow));
        answer.SetResult();
        Assert.Equal(new Outcome(2, 0, 0, 0), await job.Completion.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken));
        await WaitSeenAsync(engine, "Responds");
        Assert.Equal(["Slow", "Responds"], engine.Seen.Where(e => e.Kind == "TargetSlow").Select(e => e.Code));
    }

    // Lo lento es leer el origen: de los discos no se dice nada.
    [Fact]
    public async Task A_slow_source_is_not_blamed_on_the_disk()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var file = src.File("Show/e.bin", 3_000_000);
        await using var engine = Engines.Create(new EngineSetup
        {
            SlowAfter = TimeSpan.FromMilliseconds(800),
            SharedChunk = 1024 * 1024,
            Tap = new IoTap { BeforeRead = () => Task.Delay(1_800) },
        });
        await engine.Copy([file], [await engine.AddTargetAsync(dst.Path)]).Completion.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
        Assert.DoesNotContain(engine.Seen, e => e.Kind == "TargetSlow");
    }

    private static async Task WaitSeenAsync(IEngineUnderTest engine, string code)
    {
        var limit = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (!engine.Seen.Any(e => e.Kind == "TargetSlow" && e.Code == code))
        {
            Assert.True(DateTime.UtcNow < limit, $"No se avisó: {code}");
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
    }
}
