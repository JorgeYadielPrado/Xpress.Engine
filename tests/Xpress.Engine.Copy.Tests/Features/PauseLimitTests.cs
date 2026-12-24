namespace Xpress.Engine.Copy.Tests.Features;

/// <summary>Quien pausa y se olvida: pasado el tiempo que dijo, el motor quita la pausa, sigue y avisa.</summary>
public sealed class PauseLimitTests
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan _short = TimeSpan.FromMilliseconds(300);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public enum What { Target, Everything, Source }

    private static void Pause(CopyEngine engine, CopyTarget target, string volume, What what)
    {
        if (what == What.Target)
        {
            target.Pause();
        }
        else if (what == What.Everything)
        {
            engine.PauseAll();
        }
        else
        {
            engine.Reader(volume).Pause();
        }
    }

    private static void Resume(CopyEngine engine, CopyTarget target, string volume, What what)
    {
        if (what == What.Target)
        {
            target.Resume();
        }
        else if (what == What.Everything)
        {
            engine.ResumeAll();
        }
        else
        {
            engine.Reader(volume).Resume();
        }
    }

    private sealed class OneVolume(string root) : IVolumes
    {
        public string RootOf(string fullPath) => root;
    }

    private static async Task<List<PauseExpired>> ReadAsync(CopyEngine engine, CancellationToken stop)
    {
        var seen = new List<PauseExpired>();
        try
        {
            await foreach (var e in engine.Events.WithCancellation(stop))
            {
                if (e is PauseExpired expired)
                {
                    seen.Add(expired);
                }
            }
        }
        catch (OperationCanceledException) { return seen; }
        return seen;
    }

    // Disco o memoria, y cada clase de pausa: se quita sola, la copia acaba, y se avisa de cuál era.
    [Theory]
    [InlineData(What.Target, false)]
    [InlineData(What.Target, true)]
    [InlineData(What.Everything, false)]
    [InlineData(What.Everything, true)]
    [InlineData(What.Source, false)]
    [InlineData(What.Source, true)]
    public async Task A_forgotten_pause_ends_by_itself(What what, bool isolated)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var file = src.File("a.bin", 3_000_000);
        await using var engine = CopyEngine.Create(new EngineOptions { PauseLimit = _short }, new EngineServices { Volumes = new OneVolume(src.Path) });
        var target = await engine.AddTargetAsync(dst.Path, new TargetConfig { Read = isolated ? ReadMode.Isolated : ReadMode.Shared });
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var events = ReadAsync(engine, stop.Token);
        Pause(engine, target, src.Path, what);
        var job = engine.Copy([file], [target]);
        Assert.Equal(1, (await job.Completion.WaitAsync(_timeout, Ct)).Completed);
        Assertions.SameFile(file, Path.Combine(dst.Path, "a.bin"));
        await Task.Delay(100, Ct);
        await stop.CancelAsync();
        var expired = Assert.Single(await events);
        Assert.Equal((what == What.Target ? target.Id : (TargetId?)null, what == What.Source ? src.Path : null), (expired.TargetId, expired.Volume));
    }

    // Sin límite, dura lo que haga falta. Quitada a mano y vuelta a poner, cuenta de cero.
    [Theory]
    [InlineData(What.Target)]
    [InlineData(What.Everything)]
    [InlineData(What.Source)]
    public async Task A_pause_lasts_what_it_was_told(What what)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var file = src.File("a.bin", 3_000_000);
        await using var engine = CopyEngine.Create(null, new EngineServices { Volumes = new OneVolume(src.Path) });
        var target = await engine.AddTargetAsync(dst.Path);
        Pause(engine, target, src.Path, what);
        var job = engine.Copy([file], [target]);
        await Task.Delay(_short * 3, Ct);
        Assert.False(job.Completion.IsCompleted);          // de serie, sin límite

        engine.SetPauseLimit(TimeSpan.FromSeconds(2));     // la que ya hay cuenta desde ahora
        await Task.Delay(1_500, Ct);
        engine.SetPauseLimit(null);                        // y se puede quitar
        await Task.Delay(1_000, Ct);
        Assert.False(job.Completion.IsCompleted);

        engine.SetPauseLimit(_short);
        Assert.Equal(1, (await job.Completion.WaitAsync(_timeout, Ct)).Completed);
        Assert.Throws<ArgumentOutOfRangeException>(() => engine.SetPauseLimit(TimeSpan.Zero));
        Resume(engine, target, src.Path, what);
    }

    // Se quita la general, y el que estaba en pausa por su cuenta sigue en la suya hasta que le toque.
    [Fact]
    public async Task Each_pause_counts_its_own_time()
    {
        using var a = new TempDir("a");
        await using var engine = CopyEngine.Create(new EngineOptions { PauseLimit = TimeSpan.FromSeconds(1) });
        var target = await engine.AddTargetAsync(a.Path);
        engine.PauseAll();
        await Task.Delay(700, Ct);
        target.Pause();
        await Task.Delay(700, Ct);
        Assert.False(await engine.IsPausedAsync());
        Assert.True(await target.IsPausedAsync());
        await Task.Delay(600, Ct);
        Assert.False(await target.IsPausedAsync());
    }
}
