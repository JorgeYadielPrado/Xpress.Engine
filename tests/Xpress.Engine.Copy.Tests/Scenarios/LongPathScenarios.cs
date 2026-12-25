namespace Xpress.Engine.Copy.Tests.Scenarios;

/// <summary>Rutas de más de 260 letras, el tope de siempre de Windows: se copian, se mueven y se borran como las demás.</summary>
public sealed class LongPathScenarios
{
    private const int _windowsLimit = 260;
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(60);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly string _deep = string.Join('/', Enumerable.Range(1, 4).Select(i => $"Temporada {i} {new string('x', 60)}"));

    /// <summary>Uno pequeño y otro que va por trozos, al final de unas carpetas muy largas.</summary>
    private static string MakeShow(TempDir dir)
    {
        var small = dir.File($"Show/{_deep}/pequeño.bin", 5_000, seed: 1);
        dir.File($"Show/{_deep}/grande.bin", 6 * 1024 * 1024, seed: 2);
        Assert.True(small.Length > _windowsLimit);
        return Path.Combine(dir.Path, "Show");
    }

    [Theory, InlineData(false, false), InlineData(false, true), InlineData(true, false)]
    public async Task They_are_copied(bool isolated, bool smallShared)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        var show = MakeShow(src);
        await using var engine = Engines.Create(new EngineSetup());
        var target = await engine.AddTargetAsync(a.Path, new TargetSetup { Isolated = isolated, SmallFilesShared = smallShared });

        Assert.Equal(new Outcome(2, 0, 0, 0), await engine.Copy([show], [target]).Completion.WaitAsync(_timeout, Ct));
        Assertions.SameTree(show, Path.Combine(a.Path, "Show"));
        Assertions.NoPartials(a.Path);
    }

    [Fact]
    public async Task Moving_them_removes_the_source_and_its_folders()
    {
        using var src = new TempDir("src");
        using var reference = new TempDir("ref");
        using var a = new TempDir("a");
        var show = MakeShow(src);
        await using var engine = Engines.Create(new EngineSetup());
        var job = engine.Copy([show], [await engine.AddTargetAsync(a.Path)], new CopySetup { Move = true });

        Assert.Equal(new Outcome(2, 0, 0, 0, Removed: 2), await job.Completion.WaitAsync(_timeout, Ct));
        Assertions.SameTree(MakeShow(reference), Path.Combine(a.Path, "Show"));
        Assert.False(Directory.Exists(show));
    }

    [Fact]
    public async Task Mirror_deletes_them_with_their_folders()
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        src.File("Show/nuevo.bin", 5_000);
        MakeShow(a);
        await using var engine = Engines.Create(new EngineSetup());
        var job = engine.Copy([Path.Combine(src.Path, "Show")], [await engine.AddTargetAsync(a.Path)], new CopySetup { Mode = SyncMode.Mirror });
        await job.Completion.WaitAsync(_timeout, Ct);

        Assert.Equal(2, (await job.EventsAsync()).Count(e => e.Kind == "FileDeleted"));
        Assert.Equal(["Show/nuevo.bin"], Assertions.Files(a.Path));
        Assert.Equal([Path.Combine(a.Path, "Show")], Directory.EnumerateDirectories(a.Path, "*", SearchOption.AllDirectories));
    }
}
