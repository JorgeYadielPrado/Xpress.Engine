using Xpress.Engine.Copy.Internal;

namespace Xpress.Engine.Copy.Tests;

/// <summary>
/// Un dispositivo puede nombrar distinto lo que se copió: macOS lista en NFD y, en FAT/exFAT, sin el BOM
/// inicial. Lo borrado así sigue encontrando su entrega y los contadores cuadran con el disco.
/// </summary>
public sealed class DeviceNameTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Composed_decomposed_and_bom_names_are_the_same_file()
    {
        var c = DeviceNameComparer.Instance;
        Assert.True(c.Equals("Show/Química.mp3", "show/Química.MP3"));
        Assert.True(c.Equals("Show/﻿Química.mp3", "Show/Química.mp3"));
        Assert.Equal(c.GetHashCode("Show/﻿Química.mp3"), c.GetHashCode("SHOW/Química.mp3"));
        Assert.False(c.Equals("Show/Quimica.mp3", "Show/Química.mp3"));
    }

    [Fact]
    public async Task Deleting_by_the_decomposed_name_the_disk_lists_leaves_the_counters_right()
    {
        // Solo en macOS el disco da por iguales «í» compuesta y descompuesta (y lista la descompuesta).
        // En NTFS o ext4 son dos nombres distintos: borrar por uno no toca el otro y el caso no se da.
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Solo macOS trata igual NFC y NFD en el disco");
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        src.File("Show/Química.bin", 10_000, seed: 1);
        src.File("Show/Otra.bin", 10_000, seed: 2);
        await using var engine = CopyEngine.Create();
        var target = engine.AddTarget(dst.Path);
        await engine.Copy([Path.Combine(src.Path, "Show")], [target]).Completion.WaitAsync(Timeout, Ct);

        var result = target.Explorer.Delete([Path.Combine("Show", "Química.bin")], cancellationToken: TestContext.Current.CancellationToken);

        Assert.Empty(result.Failed);
        Assert.False(File.Exists(Path.Combine(dst.Path, "Show", "Química.bin")));
        var stats = engine.GetSnapshot().Targets.Single();
        Assert.Equal((1, 1), (stats.FilesDone, stats.FilesTotal));
        Assert.Single(target.GetDelivered());
    }
}
