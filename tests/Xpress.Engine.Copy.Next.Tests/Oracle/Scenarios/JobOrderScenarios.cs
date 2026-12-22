namespace Xpress.Engine.Copy.Next.Tests.Oracle.Scenarios;

/// <summary>
/// F3 — Tirar y tirar más (plan §5, flujo 1): tirar nunca bloquea, todo se suma, y las tiradas se
/// resuelven de una en una y en el orden en que se tiraron, aunque una tirada pequeña se recorra antes que
/// una grande tirada antes.
/// </summary>
public sealed class JobOrderScenarios
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(120);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Big(TempDir src)
    {
        for (var d = 0; d < 20; d++)
            for (var i = 0; i < 100; i++) src.File($"Big/d{d:D2}/f{i:D3}.bin", 16, seed: d * 100 + i);
        return Path.Combine(src.Path, "Big");
    }

    private static string Small(TempDir src, string name)
    {
        for (var i = 0; i < 3; i++) src.File($"{name}/{name}{i}.bin", 16, seed: i);
        return Path.Combine(src.Path, name);
    }

    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Jobs_thrown_one_after_another_are_queued_in_the_order_they_were_thrown(EngineFactory engines) =>
        await ThrowInOrderAsync(engines.Create());

    [Fact]
    public async Task With_batches_the_order_of_the_jobs_is_the_same() =>
        await ThrowInOrderAsync(Engines.Factories.Single(f => f.Name == "new").Create(new EngineSetup { PlanBatch = 100 }));

    private static async Task ThrowInOrderAsync(IEngineUnderTest created)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var big = Big(src);
        var first = Small(src, "Then");
        var second = Small(src, "Last");
        await using var engine = created;
        var target = await engine.AddTargetAsync(dst.Path);
        engine.PauseAll();

        // Tres tiradas seguidas, sin esperar a nada: la grande se recorre la última en acabar si van a la vez.
        var jobs = new[] { engine.Copy([big], [target]), engine.Copy([first], [target]), engine.Copy([second], [target]) };
        var limit = DateTime.UtcNow + Timeout;
        while (await engine.WorkCountAsync(target) < 2006)
        {
            Assert.True(DateTime.UtcNow < limit, "No se encoló todo.");
            await Task.Delay(10, Ct);
        }

        var order = (await engine.WorkAsync(target)).Select(w => w.Path.Split(Path.DirectorySeparatorChar)[0]).ToList();
        Assert.Equal([.. Enumerable.Repeat("Big", 2000), .. Enumerable.Repeat("Then", 3), .. Enumerable.Repeat("Last", 3)], order);

        engine.ResumeAll();
        foreach (var job in jobs) await job.Completion.WaitAsync(Timeout, Ct);
        Assertions.SameTree(big, Path.Combine(dst.Path, "Big"));
        Assertions.SameTree(second, Path.Combine(dst.Path, "Last"));
    }
}
