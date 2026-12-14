namespace Xpress.Engine.Copy.Tests;

/// <summary>
/// El motor nunca se queda atascado: una operación de E/S que no responde en su plazo
/// (<see cref="EngineOptions.StallTimeout"/>) se abandona y el intento se reintenta, sin que nadie
/// toque nada. Las esperas legítimas (pausa, un disco lento que sí avanza) no cuentan.
/// </summary>
public sealed class StallTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan Stall = TimeSpan.FromMilliseconds(300);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static CopyOptions FastRetries => new() { RetryDelays = [TimeSpan.FromMilliseconds(10)] };

    private static string Show(TempDir src, int files, int size)
    {
        for (var i = 0; i < files; i++) src.File($"Show/e{i}.bin", size, seed: i);
        return Path.Combine(src.Path, "Show");
    }

    private static TargetConfig Config(bool isolated) => new()
    {
        Read = isolated ? Read.Isolated(chunk: 64.KB(), maxRam: 1.MB()) : Read.Shared(),
        SmallFiles = SmallFileCopy.Shared,
    };

    /// <summary>
    /// Lo colgado se reintentó, y todo reintento fue por no responder. Puede haber más de uno: en un
    /// runner lento (Windows con el antivirus) una operación de verdad también pasa del plazo corto
    /// de estos tests, y reintentarla es lo correcto.
    /// </summary>
    private static void OnlyStalls(EventLog log)
    {
        var retries = log.Of<FileRetrying>().ToList();
        Assert.NotEmpty(retries);
        Assert.All(retries, r => Assert.Equal(ReasonCode.Stalled, r.Code));
    }

    private static void Clean(CopyEngine engine, Target target, string root)
    {
        Assertions.NoPartials(root);
        Assert.Equal(0, engine.GetSnapshot().SharedRamInUse);
        if (target.IsolatedBudget is { } budget) Assert.Equal(0, budget.InUse);
        Assert.Equal(0, engine.ActiveTransferCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_write_that_never_returns_is_abandoned_and_retried(bool isolated)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = Show(src, 3, 512 * 1024);
        var io = new FakeEngineIo();
        var hang = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writes = 0;
        io.BeforeWrite = (_, _) => Interlocked.Increment(ref writes) == 3 ? hang.Task : Task.CompletedTask;
        await using var engine = CopyEngine.Create(new EngineOptions { SharedChunk = 64.KB(), StallTimeout = Stall }, new EngineServices { Io = io });
        await using var log = await EventLog.StartAsync(engine);
        var target = engine.AddTarget(dst.Path, Config(isolated));

        var result = await engine.Copy([show], [target], FastRetries).Completion.WaitAsync(Timeout, Ct);

        Assert.Equal(0, result.Failed);
        OnlyStalls(log);
        Assertions.SameTree(show, Path.Combine(dst.Path, "Show"));
        Clean(engine, target, dst.Path);
        hang.SetResult();   // el disco «vuelve»: lo abandonado termina sin tocar nada
    }

    [Fact]
    public async Task A_hung_target_never_holds_back_the_others()
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        var show = Show(src, 3, 256 * 1024);
        var io = new FakeEngineIo();
        var hang = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Target? hung = null;
        io.BeforeWrite = (t, _) => t == hung ? hang.Task : Task.CompletedTask;
        await using var engine = CopyEngine.Create(new EngineOptions { SharedChunk = 64.KB(), StallTimeout = Stall }, new EngineServices { Io = io });
        await using var log = await EventLog.StartAsync(engine);
        hung = engine.AddTarget(a.Path, new TargetConfig { SmallFiles = SmallFileCopy.Shared });
        var ok = engine.AddTarget(b.Path, new TargetConfig { SmallFiles = SmallFileCopy.Shared });

        var result = await engine.Copy([show], [hung, ok], new CopyOptions { Retries = 0 }).Completion.WaitAsync(Timeout, Ct);

        // El sano lo tiene todo; el colgado falla sus ficheros (se reintentarán) y el trabajo termina.
        Assertions.SameTree(show, Path.Combine(b.Path, "Show"));
        Assert.Equal(3, result.Failed);
        Assert.All(log.Of<FileFailed>(), f => Assert.Equal((hung.Id, ReasonCode.Stalled), (f.Transfer.TargetId, f.Code)));
        Assertions.NoPartials(a.Path);
        Assert.Equal(0, engine.GetSnapshot().SharedRamInUse);
        hang.SetResult();
    }

    [Fact]
    public async Task A_seal_or_rename_that_never_returns_is_abandoned_and_retried_in_the_same_place()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = Show(src, 2, 300 * 1024);
        var driver = new HangingDriver(dst.Path) { HangCompletes = 1 };
        await using var engine = CopyEngine.Create(new EngineOptions { StallTimeout = Stall });
        await using var log = await EventLog.StartAsync(engine);
        var target = engine.AddTarget(driver, new TargetConfig { Read = Read.Isolated(chunk: 64.KB(), maxRam: 1.MB()) });

        var result = await engine.Copy([show], [target], FastRetries).Completion.WaitAsync(Timeout, Ct);

        Assert.Equal(0, result.Failed);
        OnlyStalls(log);
        Assertions.SameTree(show, Path.Combine(dst.Path, "Show"));
        Clean(engine, target, dst.Path);
        // El sellado colgado vuelve después: como su intento ya se canceló, no renombra nada.
        driver.Release();
        await Task.Delay(100, Ct);
        Assertions.SameTree(show, Path.Combine(dst.Path, "Show"));
        Assertions.NoPartials(dst.Path);
    }

    [Fact]
    public async Task A_small_file_copied_whole_that_never_returns_is_abandoned_and_retried()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = Show(src, 4, 8 * 1024);
        var io = new FakeEngineIo();
        var hang = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writes = 0;
        io.BeforeWrite = (_, _) => Interlocked.Increment(ref writes) == 2 ? hang.Task : Task.CompletedTask;
        await using var engine = CopyEngine.Create(new EngineOptions { StallTimeout = Stall }, new EngineServices { Io = io });
        await using var log = await EventLog.StartAsync(engine);
        var target = engine.AddTarget(dst.Path);   // por defecto, los pequeños van enteros (Direct)

        var result = await engine.Copy([show], [target], FastRetries).Completion.WaitAsync(Timeout, Ct);

        Assert.Equal(0, result.Failed);
        OnlyStalls(log);
        Assertions.SameTree(show, Path.Combine(dst.Path, "Show"));
        Clean(engine, target, dst.Path);
        hang.SetResult();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_slow_disk_that_keeps_going_and_a_long_pause_never_count_as_stalls(bool isolated)
    {
        // Mide tiempos reales: en los runners compartidos del CI el pool de hilos va a tirones y daba
        // falsos atascos. Se pasa en local (la batería de cada cambio), no en el CI.
        Assert.SkipWhen(Environment.GetEnvironmentVariable("CI") is "true", "Depende de tiempos reales: no fiable en los runners del CI");
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = Show(src, 2, 256 * 1024);
        var io = new FakeEngineIo();
        var writes = 0;
        // Plazo propio, más holgado que el de los demás tests: aquí nada debe darse por atascado, y en
        // un runner de CI cargado (Windows, temporizador de 15 ms, pool de hilos lento) 300 ms con
        // escrituras de 150 ms se pasaban de vez en cuando. Cada trozo tarda un tercio del plazo:
        // lento, pero avanza.
        var stall = TimeSpan.FromSeconds(1);
        io.BeforeWrite = async (_, _) =>
        {
            Interlocked.Increment(ref writes);
            await Task.Delay(stall / 3);
        };
        await using var engine = CopyEngine.Create(new EngineOptions { SharedChunk = 64.KB(), StallTimeout = stall }, new EngineServices { Io = io });
        await using var log = await EventLog.StartAsync(engine);
        var target = engine.AddTarget(dst.Path, Config(isolated));

        var job = engine.Copy([show], [target], FastRetries);
        while (Volatile.Read(ref writes) < 3) await Task.Delay(10, Ct);
        target.Pause();
        await Task.Delay(stall * 3, Ct);   // en pausa mucho más que el plazo
        target.Resume();
        var result = await job.Completion.WaitAsync(Timeout, Ct);

        Assert.Equal(0, result.Failed);
        Assert.Empty(log.Of<FileRetrying>());
        Assertions.SameTree(show, Path.Combine(dst.Path, "Show"));
        Clean(engine, target, dst.Path);
    }

    [Fact]
    public async Task Closing_the_engine_with_an_operation_that_never_returns_does_not_hang()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = Show(src, 2, 256 * 1024);
        var io = new FakeEngineIo();
        var hang = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        io.BeforeWrite = (_, _) => hang.Task;   // nunca vuelve
        var engine = CopyEngine.Create(new EngineOptions { SharedChunk = 64.KB(), StallTimeout = Stall }, new EngineServices { Io = io });
        var target = engine.AddTarget(dst.Path, new TargetConfig { SmallFiles = SmallFileCopy.Shared });
        var job = engine.Copy([show], [target]);
        while (engine.ActiveTransferCount == 0) await Task.Delay(10, Ct);

        await engine.DisposeAsync().AsTask().WaitAsync(Timeout, Ct);
        await job.Completion.WaitAsync(Timeout, Ct);
        hang.SetResult();
    }

    [Fact]
    public void The_stall_timeout_must_be_positive()
    {
        Assert.Equal(TimeSpan.FromMinutes(2), new EngineOptions().StallTimeout);
        Assert.Throws<ArgumentException>(() => CopyEngine.Create(new EngineOptions { StallTimeout = TimeSpan.Zero }));
    }

    /// <summary>Un sistema de ficheros cuyo sellado y renombrado se cuelga las primeras veces.</summary>
    private sealed class HangingDriver(string root) : ITargetDriver
    {
        private readonly FileSystemTargetDriver _inner = new(root);
        private readonly TaskCompletionSource _hang = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _completes;

        public int HangCompletes { get; init; }

        public void Release() => _hang.TrySetResult();

        public string Root => _inner.Root;
        public TargetDriverCapabilities Capabilities => _inner.Capabilities;
        public bool RootExists() => _inner.RootExists();
        public bool Responds() => _inner.Responds();
        public long? FreeSpace() => _inner.FreeSpace();
        public IReadOnlyList<TargetFileStat?> Stat(IReadOnlyList<string> paths) => _inner.Stat(paths);
        public bool DeletePart(string path) => _inner.DeletePart(path);
        public Guid? ReadMarker() => _inner.ReadMarker();
        public void WriteMarker(Guid sessionId) => _inner.WriteMarker(sessionId);
        public void DeleteMarker() => _inner.DeleteMarker();
        public DateTime? MarkerWrittenUtc() => _inner.MarkerWrittenUtc();

        public ITargetPart OpenPart(TargetPartRequest request, Action<string>? abandoned = null) =>
            new Part(this, _inner.OpenPart(request, abandoned));

        private sealed class Part(HangingDriver driver, ITargetPart inner) : ITargetPart
        {
            public string Path => inner.Path;
            public ValueTask WriteAsync(ReadOnlyMemory<byte> data, long offset, CancellationToken cancellationToken) => inner.WriteAsync(data, offset, cancellationToken);
            public ValueTask<bool> AbortAsync() => inner.AbortAsync();

            public async ValueTask CompleteAsync(CancellationToken cancellationToken)
            {
                if (Interlocked.Increment(ref driver._completes) <= driver.HangCompletes) await driver._hang.Task;
                await inner.CompleteAsync(cancellationToken);
            }
        }
    }
}
