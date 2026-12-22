namespace Xpress.Engine.Copy.Next.Tests.Oracle.Scenarios;

/// <summary>F11 — Cómo va una tirada, en todos sus destinos. Del motor viejo: <c>JobProgressTests</c>.</summary>
public sealed class JobProgressScenarios
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<JobShown> UntilAsync(IJobUnderTest job, Func<JobShown, bool> done)
    {
        var limit = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (true)
        {
            var p = await job.ProgressAsync();
            if (done(p)) return p;
            Assert.True(DateTime.UtcNow < limit, $"No llegó: {p}");
            await Task.Delay(10, Ct);
        }
    }

    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task It_counts_every_file_on_every_target_and_each_job_its_own(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        src.File("One/x.bin", 1_000);
        src.File("Two/y.bin", 2_000, seed: 2);
        src.File("Two/z.bin", 3_000, seed: 3);
        await using var engine = engines.Create(new EngineSetup());
        TargetRef[] targets = [await engine.AddTargetAsync(a.Path), await engine.AddTargetAsync(b.Path)];
        engine.Pause(targets[1]);
        var one = engine.Copy([Path.Combine(src.Path, "One")], targets);
        var two = engine.Copy([Path.Combine(src.Path, "Two")], targets);

        var half = await UntilAsync(two, p => p.FilesSettled == 2);
        Assert.Equal(new JobShown(4, 10_000, 2, 5_000, 0, true, false, 50), half);
        two.Cancel();
        await two.Completion.WaitAsync(Timeout, Ct);
        engine.Resume(targets[1]);
        await one.Completion.WaitAsync(Timeout, Ct);
        Assert.Equal(new JobShown(4, 10_000, 4, 10_000, 0, true, true, 100), await two.ProgressAsync());
        Assert.Equal(new JobShown(2, 2_000, 2, 2_000, 0, true, true, 100), await one.ProgressAsync());
    }

    // Un fichero grande: avanza mientras se escribe, sin llegar a 100 hasta terminar.
    [Fact]
    public async Task A_big_file_moves_the_bar_while_it_is_written()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        await using var engine = Engines.Factories.Single(f => f.Name == "new").Create(new EngineSetup { SharedChunk = 64 * 1024, Tap = new IoTap { BeforeWrite = () => Task.Delay(5, Ct) } });
        var other = engine.Copy([src.File("otro.bin", 2_000_000, seed: 2)], [await engine.AddTargetAsync(dst.Path)]);
        var job = engine.Copy([src.File("a.bin", 4_000_000)], [await engine.AddTargetAsync(dst.Path)]);
        var seen = new List<JobShown>();
        while (!job.Completion.IsCompleted)
        {
            seen.Add(await job.ProgressAsync());
            await Task.Delay(10, Ct);
        }
        await other.Completion.WaitAsync(Timeout, Ct);
        Assert.Contains(seen, p => p is { Writing: > 0, Percent: > 0 and < 100 });
        Assert.All(seen, p => Assert.True(p.IsFinished || p.Percent < 100, p.ToString()));
        var bars = seen.Select(p => p.Percent).ToList();
        Assert.Equal(bars.Order(), bars);                                      // nunca va hacia atrás
    }
}
