namespace Xpress.Engine.Copy.Tests.Features;

/// <summary>Una lista de ficheros con su sitio ya decidido: lo que pide un explorador.</summary>
public sealed class PlacedFilesTests
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(30);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static string In(params string[] parts) => Path.Combine(parts);

    private static PlacedFile Placed(string source, CopyTarget target, string path)
    {
        var info = new FileInfo(source);
        return new PlacedFile(source, target, path, info.Length, info.LastWriteTimeUtc);
    }

    [Fact]
    public async Task Each_one_goes_to_its_place_with_its_name_also_hidden_and_empty()
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        var (big, hidden, empty) = (src.File("grande.bin", 9_000_000), src.File(".oculto", 10), src.File("vacío.txt", 0));
        await using var engine = CopyEngine.Create();
        var (ta, tb) = (await engine.AddTargetAsync(a.Path), await engine.AddTargetAsync(b.Path));
        // El mismo fichero dos veces en un disco, y con otro nombre en el otro.
        var result = await engine.CopyFiles([Placed(big, ta, "uno.bin"), Placed(big, ta, In("X", "dos.bin")), Placed(big, tb, "uno.bin"),
            Placed(hidden, ta, ".oculto"), Placed(empty, tb, "vacío (2).txt")]).Completion.WaitAsync(_timeout, Ct);

        Assert.Equal((5, 0, 0), (result.Completed, result.Skipped, result.Failed));
        Assert.Equal([".oculto", "X/dos.bin", "uno.bin"], Assertions.Files(a.Path));
        Assert.Equal(["uno.bin", "vacío (2).txt"], Assertions.Files(b.Path).Select(f => f.Normalize()));
        Assert.Equal(File.ReadAllBytes(big), File.ReadAllBytes(In(a.Path, "X", "dos.bin")));
    }

    [Fact]
    public async Task Beside_itself_with_another_name_and_never_over_itself()
    {
        using var disk = new TempDir("disk");
        var file = disk.File("a.bin", 3_000_000);
        await using var engine = CopyEngine.Create();
        var target = await engine.AddTargetAsync(disk.Path);
        var result = await engine.CopyFiles([Placed(file, target, "a (2).bin"), Placed(file, target, "a.bin")]).Completion.WaitAsync(_timeout, Ct);
        Assert.Equal((1, 1), (result.Completed, result.Skipped));
        Assert.Equal(File.ReadAllBytes(file), File.ReadAllBytes(In(disk.Path, "a (2).bin")));
    }

    [Fact]
    public async Task Moved_the_source_goes_when_every_place_has_it()
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        var file = src.File("a.bin", 3_000_000);
        var bytes = File.ReadAllBytes(file);
        await using var engine = CopyEngine.Create();
        var (ta, tb) = (await engine.AddTargetAsync(a.Path), await engine.AddTargetAsync(b.Path));
        tb.Pause();
        var job = engine.CopyFiles([Placed(file, ta, "x.bin"), Placed(file, tb, "y.bin")], new CopyOptions { Move = new MoveOptions() });
        while (!File.Exists(In(a.Path, "x.bin")))
        {
            await Task.Delay(10, Ct);
        }

        Assert.True(File.Exists(file));
        tb.Resume();
        Assert.Equal(1, (await job.Completion.WaitAsync(_timeout, Ct)).SourcesRemoved);
        Assert.False(File.Exists(file));
        Assert.Equal(bytes, File.ReadAllBytes(In(b.Path, "y.bin")));
    }

    [Fact]
    public async Task What_makes_no_sense_is_refused()
    {
        using var disk = new TempDir("disk");
        var file = disk.File("a.bin", 10);
        await using var engine = CopyEngine.Create();
        await using var another = CopyEngine.Create();
        var (target, foreign) = (await engine.AddTargetAsync(disk.Path), await another.AddTargetAsync(disk.Path));
        foreach (var path in new[] { "", "..", In("..", "x"), disk.Path })
        {
            Assert.Throws<ArgumentException>(() => engine.CopyFiles([Placed(file, target, path)]));
        }

        Assert.Throws<ArgumentException>(() => engine.CopyFiles([]));
        Assert.Throws<ArgumentException>(() => engine.CopyFiles([Placed(file, foreign, "x")]));
        Assert.Throws<ArgumentException>(() => engine.CopyFiles([Placed(file, target, "x")], new CopyOptions { Mode = CopyMode.Mirror }));
    }
}
