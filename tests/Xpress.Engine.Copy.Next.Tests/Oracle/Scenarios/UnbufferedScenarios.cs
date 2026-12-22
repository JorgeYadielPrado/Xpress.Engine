namespace Xpress.Engine.Copy.Next.Tests.Oracle.Scenarios;

/// <summary>Escribir sin la caché del sistema (<c>UnbufferedTests</c> del motor viejo): alineado, y el fichero queda idéntico.</summary>
public sealed class UnbufferedScenarios
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private const int Chunk = 64 * 1024;

    // Every_size_is_copied_exactly_to_shared_and_isolated_targets. Con límite de pequeño 1, todos van sin caché.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Every_size_lands_exactly(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var shared = new TempDir("shared");
        using var isolated = new TempDir("iso");
        long[] sizes = [2, 4095, 4096, 4097, Chunk - 1, Chunk, Chunk + 1, 3 * Chunk + 123, 5 * 1024 * 1024 + 7];
        foreach (var size in sizes) src.File($"Show/{size}.bin", size, seed: (int)(size % 1000) + 1);
        var show = Path.Combine(src.Path, "Show");
        await using var engine = engines.Create(new EngineSetup { SharedChunk = Chunk });
        TargetRef[] targets =
        [
            await engine.AddTargetAsync(shared.Path, new TargetSetup { Unbuffered = true, SmallFileLimit = 1 }),
            await engine.AddTargetAsync(isolated.Path, new TargetSetup { Unbuffered = true, SmallFileLimit = 1, Isolated = true, IsolatedRead = (Chunk, 4L * Chunk) }),
        ];
        Assert.Equal(new Outcome(2 * sizes.Length, 0, 0, 0), await engine.Copy([show], targets).Completion.WaitAsync(Timeout, Ct));
        foreach (var dst in new[] { shared, isolated })
        {
            Assertions.SameTree(show, Path.Combine(dst.Path, "Show"));
            Assertions.NoPartials(dst.Path);
        }
    }

    // Buffered_and_unbuffered_targets_share_the_same_throw: el mismo trozo leído vale para los dos.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task One_with_cache_and_one_without_share_the_read(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        var file = src.File("x.bin", 40L * Chunk + 17);
        var tap = new IoTap();
        await using var engine = engines.Create(new EngineSetup { SharedChunk = Chunk, Tap = tap });
        TargetRef[] targets = [await engine.AddTargetAsync(a.Path), await engine.AddTargetAsync(b.Path, new TargetSetup { Unbuffered = true })];
        Assert.Equal(2, (await engine.Copy([file], targets).Completion.WaitAsync(Timeout, Ct)).Completed);
        Assert.Equal(41, tap.Reads);
        Assertions.SameFile(file, Path.Combine(a.Path, "x.bin"));
        Assertions.SameFile(file, Path.Combine(b.Path, "x.bin"));
    }

    // An_unaligned_chunk_is_rejected_when_the_target_is_added
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task An_unaligned_chunk_is_rejected(EngineFactory engines)
    {
        using var dst = new TempDir("dst");
        await using var engine = engines.Create();
        await Assert.ThrowsAsync<ArgumentException>(async () =>
            await engine.AddTargetAsync(dst.Path, new TargetSetup { Unbuffered = true, Isolated = true, IsolatedRead = (1000, 10_000) }));
    }
}
