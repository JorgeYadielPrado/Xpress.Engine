namespace Xpress.Engine.Copy.Next.Tests.Scenarios;

/// <summary>Soltar en una carpeta concreta del destino, con cada estructura.</summary>
public sealed class DropIntoFolderScenarios
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Soltar en una carpeta abierta del destino: la estructura se aplica dentro de ella.
    [Theory]
    [MemberData(nameof(Drops))]
    public async Task Dropping_into_a_folder_of_the_target(Layout layout, bool file, string expected)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var path = src.File("Show/T1/e.bin", 5_000);
        await using var engine = Engines.Create(new EngineSetup { VolumeRoot = src.Path });
        var target = await engine.AddTargetAsync(dst.Path);
        await engine.Copy([file ? path : Path.Combine(src.Path, "Show")], [target], new CopySetup { Layout = layout, CustomFolder = layout == Layout.CustomFolder ? "Mía" : null, Within = "Series/Hoy" })
            .Completion.WaitAsync(Timeout, Ct);
        Assert.Equal([expected], Assertions.Files(dst.Path));
    }

    public static TheoryData<Layout, bool, string> Drops()
    {
        var data = new TheoryData<Layout, bool, string>();
        data.Add(Layout.NoStructure, true, "Series/Hoy/e.bin");
        data.Add(Layout.NoStructure, false, "Series/Hoy/Show/T1/e.bin");
        data.Add(Layout.KeepFolder, true, "Series/Hoy/T1/e.bin");
        data.Add(Layout.OnlyFiles, false, "Series/Hoy/e.bin");
        data.Add(Layout.Preserve, true, "Series/Hoy/Show/T1/e.bin");
        data.Add(Layout.CustomFolder, false, "Series/Hoy/Mía/Show/T1/e.bin");
        return data;
    }
}
