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
    public void Buffers_are_reused_while_reading_and_released_when_idle(bool native)
    {
        var pool = new BlockPool(Chunk, native ? Next.Platforms.Platform.Current : null);
        pool.ReadStarted();

        var first = pool.Rent();
        pool.Return(first);
        var again = pool.Rent();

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
    public async Task A_read_never_holds_more_than_its_budget_and_waits_only_for_its_own_blocks()
    {
        var pool = new BlockPool(Chunk);
        var budget = new ReadBudget(2);
        pool.ReadStarted();
        var one = await RentAsync(pool, budget, Ct);
        await RentAsync(pool, budget, Ct);

        var third = RentAsync(pool, budget, Ct).AsTask();
        await Task.Delay(50, Ct);
        Assert.False(third.IsCompleted);   // su reserva está gastada: espera a sus carriles

        // Otra lectura con su propia reserva no espera a la primera.
        await RentAsync(pool, new ReadBudget(1), Ct).AsTask().WaitAsync(Timeout, Ct);

        one.SetReferences(1);
        one.Release();
        await third.WaitAsync(Timeout, Ct);
        Assert.Equal(2, budget.InUse);
    }

    [Fact]
    public async Task A_native_buffer_holds_what_was_written_to_it()
    {
        var pool = new BlockPool(Chunk, Next.Platforms.Platform.Current);
        pool.ReadStarted();
        var block = await RentAsync(pool, new ReadBudget(1), Ct);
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
        var pool = new BlockPool(Chunk);
        var budget = new ReadBudget(4);
        pool.ReadStarted();
        var block = await RentAsync(pool, budget, Ct);
        block.SetReferences(3);

        block.Release();
        block.Release();
        Assert.Equal(1, pool.InUse);
        Assert.Equal(1, budget.InUse);

        block.Release();
        Assert.Equal(0, pool.InUse);
        Assert.Equal(0, budget.InUse);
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

        Assert.Equal((0, 0), engine.Memory.Blocks);
        Assertions.SameTree(Path.Combine(src.Path, "Big"), Path.Combine(a.Path, "Big"));
        Assertions.SameTree(Path.Combine(src.Path, "Big"), Path.Combine(b.Path, "Big"));
    }

    // Mientras se copia solo se suelta lo que no ha hecho falta desde la última vez.
    [Fact]
    public void Trimming_keeps_what_is_being_used()
    {
        var pool = new BlockPool(Chunk);
        pool.ReadStarted();
        var peak = Enumerable.Range(0, 10).Select(_ => pool.Rent()).ToList();
        foreach (var buffer in peak) pool.Return(buffer);
        Assert.Equal(0, pool.Trim(1));                          // acaban de usarse
        for (var i = 0; i < 5; i++)
        {
            var (one, two) = (pool.Rent(), pool.Rent());
            pool.Return(one);
            pool.Return(two);
        }
        Assert.Equal(0, pool.Trim(9L * Chunk));                 // sobran 8: no compensa
        for (var i = 0; i < 5; i++) pool.Return(pool.Rent());
        Assert.Equal(9L * Chunk, pool.Trim(9L * Chunk));        // con uno basta
        Assert.Equal((1, Chunk), (pool.Idle, pool.LiveBytes));
        pool.ReadEnded();
        Assert.Equal(0, pool.LiveBytes);
    }

    private static async ValueTask<Block> RentAsync(BlockPool pool, ReadBudget budget, CancellationToken cancel)
    {
        await budget.TakeAsync(cancel);
        return Block.Rent(pool, budget);
    }
}
