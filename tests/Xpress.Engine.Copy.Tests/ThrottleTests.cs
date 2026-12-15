namespace Xpress.Engine.Copy.Tests;

/// <summary>El freno de diagnóstico (<see cref="IIoThrottle"/>): pasa por cada lectura y escritura, y la copia sigue igual.</summary>
public sealed class ThrottleTests
{
    [Theory]
    [InlineData(SmallFileCopy.Direct, 10_000)]
    [InlineData(SmallFileCopy.Shared, 10_000)]
    [InlineData(SmallFileCopy.Direct, 3_000_000)]
    public async Task The_throttle_sees_reads_and_writes(SmallFileCopy small, int size)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        src.File("Show/a.bin", size, seed: 1);
        var throttle = new CountingThrottle();

        await using var engine = CopyEngine.Create(null, new EngineServices { Throttle = throttle });
        var target = engine.AddTarget(dst.Path, new TargetConfig { SmallFiles = small });
        var result = await engine.Copy([Path.Combine(src.Path, "Show")], [target]).Completion
            .WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);

        Assert.Equal(1, result.Completed);
        Assert.True(throttle.Reads > 0 && throttle.Writes > 0, $"lecturas {throttle.Reads}, escrituras {throttle.Writes}");
        Assertions.SameTree(Path.Combine(src.Path, "Show"), Path.Combine(dst.Path, "Show"));
    }

    private sealed class CountingThrottle : IIoThrottle
    {
        private int _reads, _writes;
        public int Reads => _reads;
        public int Writes => _writes;

        public Task BeforeReadAsync(string path, int size)
        {
            Interlocked.Increment(ref _reads);
            return Task.CompletedTask;
        }

        public Task BeforeWriteAsync(Target target, int size)
        {
            Interlocked.Increment(ref _writes);
            return Task.CompletedTask;
        }
    }
}
