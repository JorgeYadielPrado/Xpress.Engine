using System.Reflection;

namespace Xpress.Engine.Copy.Tests;

/// <summary>
/// La fachada pública: <see cref="ICopyEngine"/> tiene todo lo que tiene <see cref="CopyEngine"/>
/// (una app puede depender de la interfaz sin perder nada), y las fachadas por área llevan al mismo
/// estado que el engine.
/// </summary>
public sealed class FacadeTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Every_public_member_of_the_engine_is_in_its_interface()
    {
        var map = typeof(CopyEngine).GetInterfaceMap(typeof(ICopyEngine));
        var implemented = map.TargetMethods.ToHashSet();
        var missing = typeof(CopyEngine)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => !implemented.Contains(m) && m.Name != nameof(CopyEngine.DisposeAsync))
            .Select(m => m.Name)
            .ToList();
        Assert.True(missing.Count == 0, "Faltan en ICopyEngine: " + string.Join(", ", missing));
    }

    [Fact]
    public async Task Memory_facade_changes_the_engine_in_place()
    {
        await using var engine = CopyEngine.Create();
        engine.Memory.ProcessRam = 64.MB();
        engine.Memory.Mode = MemoryMode.Throughput;
        engine.Memory.LimitRam = true;

        Assert.Equal(64.MB(), engine.Memory.ProcessRam);
        Assert.Equal(MemoryMode.Throughput, engine.Memory.Mode);
        Assert.True(engine.Memory.LimitRam);
    }

    [Fact]
    public async Task Reader_control_pauses_the_reader_of_its_volume()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        src.File("Show/E01.mkv", 1000, seed: 1);

        await using var engine = CopyEngine.Create();
        var reader = engine.Readers[src.Path];
        Assert.Equal(src.Path, reader.Volume);
        Assert.True(reader.Pause());
        Assert.False(reader.Pause());
        Assert.True(reader.Resume());
        Assert.Throws<ArgumentException>(() => engine.Readers[" "]);

        var result = await engine.Copy(Path.Combine(src.Path, "Show"), [dst.Path]).Completion.WaitAsync(Timeout, Ct);
        Assert.Equal(1, result.Completed);
    }

    [Fact]
    public async Task Target_facades_see_the_same_target()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        src.File("Show/E01.mkv", 1000, seed: 1);

        await using var engine = CopyEngine.Create();
        var target = engine.AddTarget(dst.Path, new TargetConfig { IndexDepth = IndexDepth.Root });
        var result = await engine.Copy([Path.Combine(src.Path, "Show")], [target]).Completion.WaitAsync(Timeout, Ct);
        Assert.Equal(1, result.Completed);

        Assert.Equal(IndexDepth.Root, target.Explorer.IndexDepth);
        Assert.Contains(target.Explorer.Search("E01", cancellationToken: Ct).Entries, e => e.Name == "E01.mkv");
        Assert.Contains(target.WorkList.GetItems(), w => w.State == WorkState.Done);
        Assert.Equal(target.WorkList.GetItems().Count, target.WorkList.Count);
        Assert.Empty(target.WorkList.GetNoRoom());
    }
}
