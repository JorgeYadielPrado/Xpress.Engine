using static Xpress.Engine.Copy.Tests.Phones.PhoneKit;

namespace Xpress.Engine.Copy.Tests.Features;

/// <summary>
/// Se tira algo, o se sigue una sesión, y su disco no está: tras un reinicio, un disco externo puede tardar más en montarse que la app en
/// abrirse. Se espera a que vuelva. Si el disco sí está y el fichero no, falla.
/// </summary>
public sealed class MissingSourceTests
{
    /// <summary>Dos discos de origen en carpetas, que se pueden sacar.</summary>
    private sealed class World : IVolumes, IDisposable
    {
        private readonly TempDir _pc = new("pc");
        public string E => Path.Combine(_pc.Path, "E");
        public string F => Path.Combine(_pc.Path, "F");
        public TempDir Dst { get; } = new("dst");

        public World()
        {
            for (var i = 0; i < 4; i++)
            {
                _pc.File($"E/Show/{i}.bin", 100_000 + i, seed: i);
            }

            for (var i = 0; i < 3; i++)
            {
                _pc.File($"F/Otra/{i}.bin", 200_000 + i, seed: 50 + i);
            }
        }

        public static void Pull(string disk) => Directory.Move(disk, disk + "-fuera");
        public static void PlugIn(string disk) => Directory.Move(disk + "-fuera", disk);

        public string RootOf(string fullPath) => new[] { E, F }.FirstOrDefault(d => fullPath.StartsWith(d, StringComparison.Ordinal)) ?? "/";

        public CopyEngine NewEngine(string? journal = null) => CopyEngine.Create(
            new EngineOptions { JournalPath = journal, Timings = new EngineTimings { SourceProbeEvery = TimeSpan.FromMilliseconds(50), JournalDelay = TimeSpan.FromMilliseconds(20) } },
            new EngineServices { Volumes = this });

        public void Same(string disk, string folder) => Assertions.SameTree(Path.Combine(disk, folder), Path.Combine(Dst.Path, folder));

        public void Dispose() { _pc.Dispose(); Dst.Dispose(); }
    }

    [Fact]
    public async Task It_waits_for_the_disk_and_the_rest_goes_on()
    {
        using var w = new World();
        World.Pull(w.E);
        await using var engine = w.NewEngine();
        var log = Log(engine);
        var target = await engine.AddTargetAsync(w.Dst.Path);
        var job = engine.Copy([Path.Combine(w.E, "Show"), Path.Combine(w.F, "Otra"), Path.Combine(w.F, "no está")], [target]);
        await UntilAsync(async () => (await target.InventoryAsync()).Files == 3, "lo del otro disco se copia");
        await UntilAsync(() => log.OfType<SourceAvailability>().Any(a => a.Volume == w.E && a.IsAway), "se dice cuál falta");
        Assert.True((await engine.SnapshotAsync()).Readers.Single(r => r.Volume == w.E).IsAway);
        Assert.False(job.Completion.IsCompleted);

        World.PlugIn(w.E);
        var result = await job.Ends();
        Assert.Equal((7, 1), (result.Completed, result.Failed));   // el que falta en un disco que sí está
        w.Same(w.E, "Show");
        await UntilAsync(() => log.OfType<JobFinished>().Any(), "avisa del final");
        Assert.Equal([true, false], log.OfType<SourceAvailability>().Select(a => a.IsAway));
        Assert.Equal(ReasonCode.SourceMissing, Assert.Single(log.OfType<ItemFailed>()).Code);
    }

    // Los dos faltan, y vuelven uno a uno.
    [Fact]
    public async Task Each_disk_goes_on_as_it_comes_back()
    {
        using var w = new World();
        World.Pull(w.E);
        World.Pull(w.F);
        await using var engine = w.NewEngine();
        var target = await engine.AddTargetAsync(w.Dst.Path);
        var job = engine.Copy([Path.Combine(w.E, "Show"), Path.Combine(w.F, "Otra")], [target]);
        await Task.Delay(200, Ct);
        World.PlugIn(w.F);
        await UntilAsync(async () => (await target.InventoryAsync()).Files == 3, "lo del primero que vuelve");
        World.PlugIn(w.E);
        Assert.Equal((7, 0), (await job.Ends()) is var r ? (r.Completed, r.Failed) : default);
    }

    [Fact]
    public async Task Cancelling_or_closing_does_not_wait()
    {
        using var w = new World();
        World.Pull(w.E);
        CopyJob closed;
        await using (var engine = w.NewEngine())
        {
            var target = await engine.AddTargetAsync(w.Dst.Path);
            var cancelled = engine.Copy([Path.Combine(w.E, "Show")], [target]);
            closed = engine.Copy([Path.Combine(w.E, "Show")], [target]);
            await UntilAsync(async () => (await engine.SnapshotAsync()).Readers.Any(r => r.IsAway), "espera");
            cancelled.Cancel();
            await cancelled.Ends();
            await Task.Delay(200, Ct);
            Assert.True((await engine.SnapshotAsync()).Readers.Single(r => r.Volume == w.E).IsAway);   // la otra aún lo necesita
            Assert.False(closed.Completion.IsCompleted);
        }
        await closed.Ends();
    }

    // Un espejo no borra nada hasta que se ve el origen.
    [Fact]
    public async Task A_mirror_touches_nothing_until_it_is_back()
    {
        using var w = new World();
        var mine = w.Dst.File("Show/mio.txt", 10);
        World.Pull(w.E);
        await using var engine = w.NewEngine();
        var target = await engine.AddTargetAsync(w.Dst.Path);
        var job = engine.Copy([Path.Combine(w.E, "Show")], [target], new CopyOptions { Mode = CopyMode.Mirror });
        await Task.Delay(300, Ct);
        Assert.True(File.Exists(mine));
        World.PlugIn(w.E);
        Assert.Equal((4, 0), (await job.Ends()) is var r ? (r.Completed, r.Failed) : default);
        w.Same(w.E, "Show");
    }

    // Se cae todo mientras espera, y al volver a abrir el disco sigue sin estar.
    [Fact]
    public async Task It_is_saved_and_waits_again_after_reopening()
    {
        using var w = new World();
        using var data = new TempDir("data");
        var journal = Path.Combine(data.Path, "session.json");
        World.Pull(w.E);
        SavedSession? saved = null;
        await using (var first = w.NewEngine(journal))
        {
            first.Copy([Path.Combine(w.E, "Show")], [await first.AddTargetAsync(w.Dst.Path)]);
            await UntilAsync(async () => (await first.SnapshotAsync()).Readers.Any(r => r.IsAway), "espera");
            await UntilAsync(() => (saved = SavedSession.Read(journal)) is { Drops.Count: 1 }, "queda apuntado");
        }
        await using var again = w.NewEngine();
        var jobs = await again.RestoreAsync(saved!);
        await UntilAsync(async () => (await again.SnapshotAsync()).Readers.Any(r => r.IsAway), "espera otra vez");
        World.PlugIn(w.E);
        foreach (var job in jobs)
        {
            Assert.Equal(0, (await job.Ends()).Failed);
        }

        w.Same(w.E, "Show");
    }
}
