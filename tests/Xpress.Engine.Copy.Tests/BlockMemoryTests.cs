using Xpress.Engine.Copy.Internal;

namespace Xpress.Engine.Copy.Tests;

/// <summary>
/// Búferes de bloque en memoria nativa (<see cref="BlockMemory.Native"/>): la copia sale idéntica,
/// cada búfer se libera exactamente una vez, y una escritura abandonada por atasco nunca ve su búfer
/// devuelto (ni liberado) mientras sigue en marcha.
/// </summary>
public sealed class BlockMemoryTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan Stall = TimeSpan.FromMilliseconds(300);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const int Chunk = 64 * 1024;

    private static CopyOptions FastRetries => new() { RetryDelays = [TimeSpan.FromMilliseconds(10)] };

    /// <summary>Búferes nativos alquilados (vivos y no guardados en el pool).</summary>
    private static int Rented(BlockPool pool) => pool.NativeLive - pool.Retained;

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var limit = DateTime.UtcNow + Timeout;
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < limit, "timeout");
            await Task.Delay(10, Ct);
        }
    }

    [Fact]
    public void The_default_is_managed()
    {
        Assert.Equal(BlockMemory.Managed, new EngineOptions().Memory.Blocks);
        var pool = new BlockPool(Chunk);
        pool.Return(pool.Rent(Chunk));
        Assert.Equal(0, pool.NativeLive);
    }

    [Fact]
    public void A_native_pool_reuses_by_size_class_and_frees_everything_on_clear()
    {
        var pool = new BlockPool(Chunk, BlockMemory.Native);

        var final = pool.Rent(3000);
        Assert.NotNull(final.Native);
        Assert.Equal(4096, final.Length);
        final.Memory.Span.Fill(7);
        pool.Return(final);
        Assert.Equal(final, pool.Rent(3000));      // la misma memoria, no una nueva
        pool.Return(final);

        var whole = pool.Rent(Chunk);
        Assert.Equal(Chunk, whole.Length);
        Assert.Equal(2, pool.NativeLive);
        Assert.Equal(4096L + Chunk, pool.NativeLiveBytes);
        pool.Return(whole);

        pool.Clear();

        Assert.Equal(0, pool.NativeLive);
        Assert.Equal(0, pool.NativeLiveBytes);
        Assert.Equal(0, pool.Retained);
    }

    [Fact]
    public void A_native_buffer_frees_only_once()
    {
        var buffer = new NativeBuffer(Chunk);
        Assert.Equal(Chunk, buffer.Memory.Length);
        buffer.Free();
        Assert.Throws<InvalidOperationException>(buffer.Free);
        Assert.Throws<ObjectDisposedException>(() => buffer.GetSpan());
    }

    [Theory]
    [InlineData(MemoryMode.Bounded)]
    [InlineData(MemoryMode.Throughput)]
    public async Task A_native_copy_to_shared_and_isolated_targets_is_identical_and_frees_everything(MemoryMode mode)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        using var c = new TempDir("c");
        for (var i = 0; i < 6; i++) src.File($"Show/big{i}.bin", 9 * Chunk + 123 * i, seed: i + 1);
        for (var i = 0; i < 20; i++) src.File($"Show/small/s{i}.bin", 100 + 997 * i, seed: 50 + i);
        var show = Path.Combine(src.Path, "Show");

        var engine = CopyEngine.Create(new EngineOptions
        {
            SharedChunk = Chunk,
            Memory = new() { SharedRam = 16L * Chunk, Mode = mode, Blocks = BlockMemory.Native },
        });
        var shared1 = engine.AddTarget(a.Path, new TargetConfig { SmallFiles = SmallFileCopy.Shared });
        var shared2 = engine.AddTarget(b.Path, new TargetConfig { SmallFiles = SmallFileCopy.Shared });
        var isolated = engine.AddTarget(c.Path, new TargetConfig { Read = Read.Isolated(chunk: 32.KB(), maxRam: 256.KB()) });

        var result = await engine.Copy([show], [shared1, shared2, isolated]).Completion.WaitAsync(Timeout, Ct);

        Assert.Equal(0, result.Failed);
        foreach (var dir in new[] { a, b, c })
        {
            Assertions.SameTree(show, Path.Combine(dir.Path, "Show"));
            Assertions.NoPartials(dir.Path);
        }
        Assert.Equal(0, engine.GetSnapshot().SharedRamInUse);
        Assert.True(engine.Memory.NativeLiveBytes > 0);    // guardados en el pool hasta el reposo
        Assert.Equal(0, Rented(engine.Ram.Shared.Pool));

        await engine.DisposeAsync();

        Assert.Equal(0, engine.Memory.NativeLiveBytes);    // cerrar libera todo lo guardado
    }

    [Fact]
    public async Task Native_memory_is_freed_when_the_pool_is_released_while_working()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        src.File("Show/a.bin", 20 * Chunk, seed: 3);
        var show = Path.Combine(src.Path, "Show");
        await using var engine = CopyEngine.Create(new EngineOptions { SharedChunk = Chunk, Memory = new() { Blocks = BlockMemory.Native } });
        var target = engine.AddTarget(dst.Path);

        await engine.Copy([show], [target]).Completion.WaitAsync(Timeout, Ct);
        Assert.True(engine.Memory.NativeLiveBytes > 0);

        Assert.True(engine.Ram.ReleaseIdle());

        Assert.Equal(0, engine.Memory.NativeLiveBytes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_abandoned_write_keeps_its_buffer_until_it_really_ends(bool isolated)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        for (var i = 0; i < 3; i++) src.File($"Show/e{i}.bin", 512 * 1024, seed: i);
        var show = Path.Combine(src.Path, "Show");
        var io = new FakeEngineIo();
        var hang = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writes = 0;
        io.BeforeWrite = (_, _) => Interlocked.Increment(ref writes) == 3 ? hang.Task : Task.CompletedTask;
        await using var engine = CopyEngine.Create(
            new EngineOptions { SharedChunk = Chunk, StallTimeout = Stall, Memory = new() { Blocks = BlockMemory.Native } },
            new EngineServices { Io = io });
        var target = engine.AddTarget(dst.Path, new TargetConfig
        {
            Read = isolated ? Read.Isolated(chunk: Chunk, maxRam: 1.MB()) : Read.Shared(),
            SmallFiles = SmallFileCopy.Shared,
        });
        var pool = isolated ? target.IsolatedBudget!.Pool : engine.Ram.Shared.Pool;

        var result = await engine.Copy([show], [target], FastRetries).Completion.WaitAsync(Timeout, Ct);

        Assert.Equal(0, result.Failed);
        Assertions.SameTree(show, Path.Combine(dst.Path, "Show"));
        // La contabilidad vuelve a 0, pero el búfer de la escritura colgada sigue fuera del pool.
        Assert.Equal(0, engine.GetSnapshot().SharedRamInUse);
        if (isolated) Assert.Equal(0, target.IsolatedBudget!.InUse);
        Assert.Equal(1, Rented(pool));

        hang.SetResult();   // el disco «vuelve»: la escritura abandonada termina y suelta su búfer

        await WaitUntilAsync(() => Rented(pool) == 0);
        // Tras 2 s sin trabajo el engine ya vacía los pools él solo (TelemetryService): en un equipo
        // lento puede adelantarse y entonces aquí no queda nada que soltar. Lo que importa es que vuelva.
        engine.Ram.ReleaseIdle();
        Assert.Equal(0, pool.NativeLive);
    }

    [Fact]
    public async Task Closing_mid_copy_with_native_memory_frees_everything()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        for (var i = 0; i < 8; i++) src.File($"Show/e{i}.bin", 1024 * 1024, seed: i);
        var show = Path.Combine(src.Path, "Show");
        var io = new FakeEngineIo { BeforeWrite = (_, _) => Task.Delay(5) };
        var engine = CopyEngine.Create(new EngineOptions { SharedChunk = Chunk, Memory = new() { Blocks = BlockMemory.Native } }, new EngineServices { Io = io });
        var target = engine.AddTarget(dst.Path, new TargetConfig { SmallFiles = SmallFileCopy.Shared });
        var job = engine.Copy([show], [target]);
        await WaitUntilAsync(() => engine.Memory.NativeLiveBytes > 0);

        await engine.DisposeAsync().AsTask().WaitAsync(Timeout, Ct);
        await job.Completion.WaitAsync(Timeout, Ct);

        Assert.Equal(0, engine.Memory.NativeLiveBytes);
        Assertions.NoPartials(dst.Path);
    }
}
