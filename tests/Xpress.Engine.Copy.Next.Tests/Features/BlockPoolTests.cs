using Xpress.Engine.Copy.Next.Features.Pipeline;

namespace Xpress.Engine.Copy.Next.Tests.Features;

/// <summary>
/// Los búferes de los trozos compartidos: se reutilizan mientras se copia y se sueltan sin trabajo
/// (PerformanceTests.Block_buffers_are_reused_during_the_copy_and_released_when_idle del motor viejo).
/// </summary>
public sealed class BlockPoolTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const int Chunk = 64 * 1024;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Buffers_are_reused_while_reading_and_released_when_idle(bool native)
    {
        var pool = new BlockPool(Chunk, 8 * Chunk, native ? BlockMemory.Native : BlockMemory.Managed);
        pool.ReadStarted();

        var first = await pool.RentAsync(Ct);
        pool.Return(first);
        var again = await pool.RentAsync(Ct);

        Assert.Same(first, again);
        Assert.Equal(1, pool.InUse);

        pool.Return(again);
        Assert.Equal(1, pool.Idle);   // la lectura sigue: se guarda

        Assert.Equal(Chunk, pool.LiveBytes);

        pool.ReadEnded();
        Assert.Equal(0, pool.Idle);   // sin lecturas ni búferes en uso: RAM a 0
        Assert.Equal(0, pool.LiveBytes);
    }

    [Fact]
    public async Task The_ram_ceiling_holds_whoever_asks_for_one_more_chunk()
    {
        var pool = new BlockPool(Chunk, 2 * Chunk);
        pool.ReadStarted();
        var one = await pool.RentAsync(Ct);
        await pool.RentAsync(Ct);

        var third = pool.RentAsync(Ct).AsTask();
        await Task.Delay(50, Ct);
        Assert.False(third.IsCompleted);   // el techo está lleno: espera

        pool.Return(one);
        await third.WaitAsync(Timeout, Ct);
        Assert.Equal(2, pool.InUse);
    }

    [Fact]
    public void The_ceiling_is_never_below_one_chunk()
    {
        Assert.Equal(1, new BlockPool(Chunk, 10).Capacity);
        Assert.Equal(3, new BlockPool(Chunk, 3 * Chunk + 5).Capacity);
    }

    [Fact]
    public async Task A_native_buffer_holds_what_was_written_to_it()
    {
        var pool = new BlockPool(Chunk, Chunk, BlockMemory.Native);
        pool.ReadStarted();
        var block = await Block.RentAsync(pool, Ct);
        block.Space.Span.Fill(7);
        block.Filled(0, 100);

        Assert.All(block.Data.ToArray(), b => Assert.Equal(7, b));
        block.SetReferences(1);
        block.Release();
        pool.ReadEnded();
        Assert.Equal(0, pool.LiveBytes);
    }

    [Fact]
    public async Task A_block_goes_back_to_the_pool_only_when_every_lane_released_it()
    {
        var pool = new BlockPool(Chunk, 8 * Chunk);
        pool.ReadStarted();
        var block = await Block.RentAsync(pool, Ct);
        block.SetReferences(3);

        block.Release();
        block.Release();
        Assert.Equal(1, pool.InUse);

        block.Release();
        Assert.Equal(0, pool.InUse);
        Assert.Throws<InvalidOperationException>(block.Release);   // soltar de más es un error del motor
        pool.ReadEnded();
    }

    [Fact]
    public async Task After_copying_to_several_disks_no_buffer_is_left()
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        src.File("Big/one.bin", 30 * 1024 * 1024 + 7, seed: 1);
        src.File("Big/two.bin", 12 * 1024 * 1024, seed: 2);
        await using var engine = CopyEngine.Create();
        var targets = new[] { await engine.AddTargetAsync(a.Path), await engine.AddTargetAsync(b.Path) };

        await engine.Copy([Path.Combine(src.Path, "Big")], targets).Completion.WaitAsync(Timeout, Ct);

        Assert.Equal((0, 0), engine.Blocks);
        Assertions.SameTree(Path.Combine(src.Path, "Big"), Path.Combine(a.Path, "Big"));
        Assertions.SameTree(Path.Combine(src.Path, "Big"), Path.Combine(b.Path, "Big"));
    }
}
