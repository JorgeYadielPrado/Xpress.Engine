namespace Xpress.Engine.Copy.Tests.Scenarios;

/// <summary>Cancelar un destino vale también para lo que aún no ha entrado en su cola: lo que se recorre, lo que espera a que vuelva su disco y lo que espera turno.</summary>
public sealed class CancelTargetScenarios
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(30);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Show(TempDir src)
    {
        for (var i = 0; i < 5; i++)
        {
            src.File($"Show/{i}.bin", 50_000 + i, seed: i);
        }

        return Path.Combine(src.Path, "Show");
    }

    /// <summary>El recorrido se queda parado en la carpeta tirada hasta que se le deja seguir.</summary>
    private sealed class HeldScan : IDisposable
    {
        private readonly ManualResetEventSlim _open = new();
        private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Started => _started.Task.WaitAsync(_timeout, Ct);

        public EngineSetup Setup => new()
        {
            VolumeOf = path =>
            {
                if (path.Contains("Show", StringComparison.Ordinal))
                {
                    _started.TrySetResult();
                    _open.Wait(_timeout, Ct);
                }

                return Path.GetPathRoot(path)!;
            },
        };

        public void Release() => _open.Set();

        public void Dispose() => _open.Dispose();
    }

    [Fact]
    public async Task What_was_still_being_read_is_not_copied()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = Show(src);
        using var scan = new HeldScan();
        await using var engine = Engines.Create(scan.Setup);
        var target = await engine.AddTargetAsync(dst.Path);

        var job = engine.Copy([show], [target]);
        await scan.Started;
        engine.Cancel(target);
        Assert.Equal(0, await engine.WorkCountAsync(target));   // ya lo atendió
        scan.Release();

        Assert.Equal(0, (await job.Completion.WaitAsync(_timeout, Ct)).Completed);
        Assert.Empty(Assertions.Files(dst.Path));
    }

    [Fact]
    public async Task The_other_targets_get_it_all_and_what_is_thrown_later_is_copied()
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        var show = Show(src);
        using var scan = new HeldScan();
        await using var engine = Engines.Create(scan.Setup);
        var ta = await engine.AddTargetAsync(a.Path);
        var tb = await engine.AddTargetAsync(b.Path);

        var job = engine.Copy([show], [ta, tb]);
        await scan.Started;
        engine.Cancel(ta);
        Assert.Equal(0, await engine.WorkCountAsync(ta));
        scan.Release();

        Assert.Equal(5, (await job.Completion.WaitAsync(_timeout, Ct)).Completed);
        Assert.Empty(Assertions.Files(a.Path));
        Assertions.SameTree(show, Path.Combine(b.Path, "Show"));

        await engine.Copy([show], [ta]).Completion.WaitAsync(_timeout, Ct);
        Assertions.SameTree(show, Path.Combine(a.Path, "Show"));
    }

    // Recorrida, y a la espera de saber si cabe. En espejo, tampoco se borra nada.
    [Theory]
    [InlineData(SyncMode.Copy)]
    [InlineData(SyncMode.Mirror)]
    public async Task What_was_waiting_for_its_turn_does_nothing(SyncMode mode)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = Show(src);
        var first = src.File("primera.bin", 1_000);
        dst.File("Show/extra.bin", 1_000);
        using var hold = new ManualResetEventSlim();
        await using var engine = Engines.Create(new EngineSetup
        {
            FreeSpace = _ =>
            {
                hold.Wait(_timeout, Ct);
                return null;
            },
        });
        var target = await engine.AddTargetAsync(dst.Path);

        var ahead = engine.Copy([first], [target]);
        var job = engine.Copy([show], [target], new CopySetup { Mode = mode });
        await Task.Delay(300, Ct);   // que se recorra; si no llega a tiempo, es el caso de arriba
        engine.Cancel(target);
        Assert.Equal(0, await engine.WorkCountAsync(target));
        hold.Set();

        await ahead.Completion.WaitAsync(_timeout, Ct);
        Assert.Equal(0, (await job.Completion.WaitAsync(_timeout, Ct)).Completed);
        Assert.Equal([Path.Combine("Show", "extra.bin")], Assertions.Files(dst.Path));
    }

    [Fact]
    public async Task What_was_waiting_for_its_disk_stops_waiting()
    {
        using var pc = new TempDir("pc");
        using var dst = new TempDir("dst");
        var disk = Path.Combine(pc.Path, "E");
        await using var engine = Engines.Create(new EngineSetup
        {
            SourceProbeEvery = TimeSpan.FromMilliseconds(100),
            Unplugged = root => Paths.Comparer.Equals(root, disk),
            VolumeOf = p => p.StartsWith(disk, StringComparison.Ordinal) ? disk : Path.GetPathRoot(p)!,
        });
        var target = await engine.AddTargetAsync(dst.Path);

        var job = engine.Copy([Path.Combine(disk, "Show")], [target]);
        var limit = DateTime.UtcNow + _timeout;
        while (!engine.Seen.Any(e => e is { Kind: "SourceAvailability", Code: "Away" }))
        {
            Assert.True(DateTime.UtcNow < limit, "No dijo que espera a su disco.");
            await Task.Delay(10, Ct);
        }

        engine.Cancel(target);
        await job.Completion.WaitAsync(_timeout, Ct);
    }
}
