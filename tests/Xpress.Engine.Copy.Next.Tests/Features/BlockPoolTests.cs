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

    [Fact]
    public void Buffers_are_reused_while_reading_and_released_when_idle()
    {
        var pool = new BlockPool(64 * 1024);
        pool.ReadStarted();

        var first = pool.Rent();
        pool.Return(first);
        var again = pool.Rent();

        Assert.Same(first, again);
        Assert.Equal(1, pool.InUse);

        pool.Return(again);
        Assert.Equal(1, pool.Idle);   // la lectura sigue: se guarda

        pool.ReadEnded();
        Assert.Equal(0, pool.Idle);   // sin lecturas ni búferes en uso: RAM a 0
    }

    [Fact]
    public void A_block_goes_back_to_the_pool_only_when_every_lane_released_it()
    {
        var pool = new BlockPool(64 * 1024);
        pool.ReadStarted();
        var block = new Block(pool);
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
