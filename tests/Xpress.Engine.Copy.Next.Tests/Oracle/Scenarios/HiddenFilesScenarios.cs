namespace Xpress.Engine.Copy.Next.Tests.Oracle.Scenarios;

/// <summary>
/// Qué se copia de una carpeta (<c>ExtensibilityTests</c> del motor viejo): lo oculto y lo del sistema, no. Uno tirado suelto,
/// siempre.
/// </summary>
public sealed class HiddenFilesScenarios
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Un fichero oculto en cualquier sistema.</summary>
    private static string Hidden(TempDir src, string relative)
    {
        var file = src.File(relative, 100);
        File.SetAttributes(file, FileAttributes.Hidden);
        return file;
    }

    private static string Show(TempDir src)
    {
        src.File("Show/a.mkv", 1_000);
        src.File("Show/T1/b.mkv", 1_000);
        foreach (var name in new[] { ".DS_Store", "._a.mkv", "T1/._b.mkv", "T1/.oculto" }) Hidden(src, "Show/" + name);
        src.File("Show/.cache/dentro.mkv", 1_000);
        new DirectoryInfo(Path.Combine(src.Path, "Show", ".cache")).Attributes |= FileAttributes.Hidden;
        return Path.Combine(src.Path, "Show");
    }

    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task A_folder_leaves_out_what_is_hidden(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        await using var engine = engines.Create();
        var outcome = await engine.Copy([Show(src)], [await engine.AddTargetAsync(dst.Path)]).Completion.WaitAsync(Timeout, Ct);
        Assert.Equal(new Outcome(2, 0, 0, 0), outcome);
        Assert.Equal(["Show/T1/b.mkv", "Show/a.mkv"], Assertions.Files(dst.Path));
    }

    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task A_hidden_file_thrown_by_itself_is_copied(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        await using var engine = engines.Create();
        var outcome = await engine.Copy([Hidden(src, ".oculto")], [await engine.AddTargetAsync(dst.Path)]).Completion.WaitAsync(Timeout, Ct);
        Assert.Equal(1, outcome.Completed);
        Assert.Equal([".oculto"], Assertions.Files(dst.Path));
    }

    private sealed class OnlyMkv : IFileFilter
    {
        public bool IncludeFolder(string fullPath, FileAttributes attributes) => Path.GetFileName(fullPath) != "T1";
        public bool IncludeFile(string fullPath, FileAttributes attributes, long length) => fullPath.EndsWith(".mkv", StringComparison.Ordinal);
    }

    // La app pone el suyo: manda sobre el de serie, también para lo oculto.
    [Fact]
    public async Task The_app_can_use_its_own_filter()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        await using var engine = CopyEngine.Create(null, new EngineServices { Filter = new OnlyMkv() });
        var target = await engine.AddTargetAsync(dst.Path);
        await engine.Copy([Show(src)], [target]).Completion.WaitAsync(Timeout, Ct);
        Assert.Equal(["Show/._a.mkv", "Show/.cache/dentro.mkv", "Show/a.mkv"], Assertions.Files(dst.Path));
    }
}
