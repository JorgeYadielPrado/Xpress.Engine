namespace Xpress.Engine.Copy.Tests.Scenarios;

/// <summary>
/// Un disco que está pero no contesta. No estorba a los demás, la tirada termina y lo dice, no se acumulan preguntas sin contestar, y si
/// vuelve a contestar lo suyo se copia solo.
/// </summary>
public sealed class HungDiskScenarios
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(40);
    private static readonly TimeSpan _stall = TimeSpan.FromMilliseconds(250);
    private static readonly CopyOptions _fast = new() { Retries = 1, RetryDelays = [TimeSpan.Zero] };
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class Hangs : IIoThrottle, IDeviceProbe
    {
        private readonly TaskCompletionSource _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly ManualResetEventSlim _wake = new();
        private int _probes, _writes;
        public TargetId Target { get; set; }
        public string? Source { get; init; }
        public string? DeadRoot { get; set; }
        public int Probes => Volatile.Read(ref _probes);
        public int Writes => Volatile.Read(ref _writes);

        public Task BeforeReadAsync(string path, int size) => Source is { } dead && path.StartsWith(dead, StringComparison.Ordinal) ? _answer.Task : Task.CompletedTask;

        public Task BeforeWriteAsync(TargetId target, int size)
        {
            if (target != Target)
            {
                return Task.CompletedTask;
            }

            Interlocked.Increment(ref _writes);
            return _answer.Task;
        }

        private void Ask(string root)
        {
            if (root != DeadRoot)
            {
                return;
            }

            Interlocked.Increment(ref _probes);
            _wake.Wait();
        }

        public bool RootExists(string root) { Ask(root); return Disks.Presence.RootExists(root); }
        public bool Responds(string root) { Ask(root); return Disks.Presence.Responds(root); }
        public long? FreeSpace(string root) { Ask(root); return Disks.Presence.FreeSpace(root); }

        public void Answer() { _answer.TrySetResult(); _wake.Set(); }
    }

    private static CopyEngine Create(Hangs hangs, TimeSpan? backoff = null) => CopyEngine.Create(new EngineOptions
    {
        StallTimeout = _stall,
        SharedChunk = 256 * 1024,
        Timings = new EngineTimings { DeviceProbeWindow = TimeSpan.FromMilliseconds(50), ProbeTimeout = TimeSpan.FromMilliseconds(200), ProbeBackoff = backoff ?? TimeSpan.FromSeconds(10), FreeSpaceInterval = TimeSpan.FromMilliseconds(200) },
    }, new EngineServices { Throttle = hangs, Devices = hangs });

    // 60 ficheros: uno a uno serían 60 × 2 × 250 ms. Los demás discos lo tienen todo, y la tirada termina.
    [Theory]
    [InlineData(false, 300_000)]
    [InlineData(true, 300_000)]
    [InlineData(false, 1_500_000)]
    [InlineData(true, 1_500_000)]
    public async Task After_three_files_that_hang_the_rest_are_not_tried(bool isolated, int size)
    {
        using var src = new TempDir("src");
        using var bad = new TempDir("bad");
        using var good = new TempDir("good");
        for (var i = 0; i < 60; i++)
        {
            src.File($"Show/{i:00}.bin", size, seed: i);
        }

        var hangs = new Hangs();
        await using var engine = Create(hangs);
        var hung = await engine.AddTargetAsync(bad.Path, new TargetConfig { Read = isolated ? ReadMode.Isolated : ReadMode.Shared });
        var fine = await engine.AddTargetAsync(good.Path);
        hangs.Target = hung.Id;
        var show = Path.Combine(src.Path, "Show");

        var result = await engine.Copy([show], [hung, fine], _fast).Completion.WaitAsync(_timeout, Ct);
        Assert.Equal((60, 60), (result.Completed, result.Failed));
        Assertions.SameTree(show, Path.Combine(good.Path, "Show"));
        Assert.InRange(hangs.Writes, 1, 12);

        // Contesta por fin: lo que falló se copia solo.
        hangs.Target = default;
        hangs.Answer();
        await UntilAsync(async () => (await hung.DeliveredAsync()).Count == 60, "se copia solo");
        Assertions.SameTree(show, Path.Combine(bad.Path, "Show"));
        Assertions.NoPartials(bad.Path);
    }

    // Uno que se cuelga de vez en cuando, con otros que sí entran entre medias, no se abandona.
    [Fact]
    public async Task A_disk_that_hangs_now_and_then_is_not_given_up()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        for (var i = 0; i < 12; i++)
        {
            src.File($"Show/{i:00}.bin", 300_000, seed: i);
        }

        var hangs = new Now();
        await using var engine = CopyEngine.Create(new EngineOptions { StallTimeout = _stall, Timings = new EngineTimings { DeviceProbeWindow = TimeSpan.FromMilliseconds(50) } }, new EngineServices { Throttle = hangs });
        var target = await engine.AddTargetAsync(dst.Path);
        var result = await engine.Copy([Path.Combine(src.Path, "Show")], [target], new CopyOptions { Retries = 0 }).Completion.WaitAsync(_timeout, Ct);
        Assert.Equal((6, 6), (result.Completed, result.Failed));
    }

    private sealed class Now : IIoThrottle
    {
        private int _writes;
        public Task BeforeReadAsync(string path, int size) => Task.CompletedTask;
        public Task BeforeWriteAsync(TargetId target, int size) => Interlocked.Increment(ref _writes) % 2 == 0 ? new TaskCompletionSource().Task : Task.CompletedTask;
    }

    // El que no contesta es el origen: no se le echa la culpa al destino, que sigue copiando de otros.
    [Fact]
    public async Task A_source_that_hangs_is_not_blamed_on_the_target()
    {
        using var dead = new TempDir("dead");
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        for (var i = 0; i < 6; i++)
        {
            dead.File($"{i}.bin", 1_500_000, seed: i);
        }

        for (var i = 0; i < 6; i++)
        {
            src.File($"b{i}.bin", 1_500_000, seed: 10 + i);
        }

        var hangs = new Hangs { Source = dead.Path };
        await using var engine = Create(hangs);
        var target = await engine.AddTargetAsync(dst.Path);
        var bad = await engine.Copy([dead.Path], [target], new CopyOptions { Retries = 0 }).Completion.WaitAsync(_timeout, Ct);
        Assert.Equal(6, bad.Failed);
        var good = await engine.Copy([src.Path], [target], _fast).Completion.WaitAsync(_timeout, Ct);
        Assert.Equal((6, 0), (good.Completed, good.Failed));
        hangs.Answer();
    }

    // Una lectura se cuelga y, ya abandonada, vuelve con un error (lo normal al sacar el disco): su trozo se suelta igual.
    [Fact]
    public async Task A_read_that_hangs_and_then_fails_gives_its_ram_back()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var file = src.File("a.bin", 3_000_000);
        var fails = new HangsThenFails();
        await using var engine = CopyEngine.Create(new EngineOptions { StallTimeout = _stall, SharedChunk = 256 * 1024 }, new EngineServices { Throttle = fails });
        var result = await engine.Copy([file], [await engine.AddTargetAsync(dst.Path)], _fast).Completion.WaitAsync(_timeout, Ct);
        Assert.Equal(1, result.Completed);
        fails.Late.SetException(new IOException("ya no está"));
        await UntilAsync(async () => (await engine.SnapshotAsync()).RamInUse == 0, "suelta la RAM");
    }

    private sealed class HangsThenFails : IIoThrottle
    {
        private int _reads;
        public TaskCompletionSource Late { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task BeforeReadAsync(string path, int size) => Interlocked.Increment(ref _reads) == 2 ? Late.Task : Task.CompletedTask;
        public Task BeforeWriteAsync(TargetId target, int size) => Task.CompletedTask;
    }

    // Un disco que no contesta a nada, vigilado un buen rato: una pregunta de cada, no una por vuelta.
    [Fact]
    public async Task Questions_without_answer_do_not_pile_up()
    {
        using var dst = new TempDir("dst");
        var hangs = new Hangs();
        await using var engine = Create(hangs, backoff: TimeSpan.FromMilliseconds(1));
        await engine.AddTargetAsync(dst.Path);
        hangs.DeadRoot = dst.Path;
        await Task.Delay(6_000, Ct);
        Assert.InRange(hangs.Probes, 1, 3);
        hangs.Answer();
    }

    private sealed class SlowRoom : IDeviceProbe
    {
        public bool RootExists(string root) => Disks.Presence.RootExists(root);
        public bool Responds(string root) => Disks.Presence.Responds(root);
        public long? FreeSpace(string root)
        {
            Thread.Sleep(300);
            return 1_000;
        }
    }

    // Lento no es colgado: con una pregunta en marcha se espera a que conteste. Sin eso se copiaría sin saber si cabe.
    [Fact]
    public async Task A_slow_answer_is_waited_for()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        await using var engine = CopyEngine.Create(null, new EngineServices { Devices = new SlowRoom() });
        var target = await engine.AddTargetAsync(dst.Path);   // ya está preguntando cuánto queda
        var result = await engine.Copy([src.File("a.bin", 2_000_000)], [target]).Completion.WaitAsync(_timeout, Ct);
        Assert.Equal((0, 1), (result.Completed, result.NoRoom));
    }

    private sealed class HangingVolumes(string dead, ManualResetEventSlim wake) : IFileFilter, IVolumes
    {
        public string RootOf(string fullPath) => fullPath.StartsWith(dead, StringComparison.Ordinal) ? dead : Path.GetPathRoot(fullPath)!;
        public bool IncludeFolder(string fullPath, FileAttributes attributes) => true;
        public bool IncludeFile(string fullPath, FileAttributes attributes, long length)
        {
            if (fullPath.StartsWith(dead, StringComparison.Ordinal))
            {
                wake.Wait();
            }

            return true;
        }
    }

    // Una carpeta de red colgada al recorrerla: ella falla, lo tirado con ella se copia, y lo que se tira después empieza.
    [Fact]
    public async Task A_folder_that_never_answers_does_not_stop_what_comes_after()
    {
        using var dead = new TempDir("dead");
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        dead.File("x/1.bin", 10);
        dead.File("y/2.bin", 10);
        src.File("Bien/a.bin", 10_000);
        var after = src.File("despues.bin", 10_001);
        using var wake = new ManualResetEventSlim();
        var pieces = new HangingVolumes(dead.Path, wake);
        await using var engine = CopyEngine.Create(new EngineOptions { StallTimeout = _stall }, new EngineServices { Filter = pieces, Volumes = pieces });
        var target = await engine.AddTargetAsync(dst.Path);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var first = engine.Copy([Path.Combine(dead.Path, "x"), Path.Combine(src.Path, "Bien"), Path.Combine(dead.Path, "y")], [target]);
        var second = engine.Copy([after], [target]);

        var result = await first.Completion.WaitAsync(_timeout, Ct);
        Assert.True((result.Completed, result.Failed) == (1, 2), $"{result}");
        Assert.Equal(1, (await second.Completion.WaitAsync(_timeout, Ct)).Completed);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5));
        wake.Set();
    }

    private static async Task UntilAsync(Func<Task<bool>> condition, string what)
    {
        var limit = DateTime.UtcNow + _timeout;
        while (!await condition())
        {
            Assert.True(DateTime.UtcNow < limit, $"No llegó: {what}");
            await Task.Delay(20, Ct);
        }
    }
}
