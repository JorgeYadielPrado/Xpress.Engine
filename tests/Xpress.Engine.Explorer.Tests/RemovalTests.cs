using Xpress.Engine.Copy;
using Xpress.Engine.Copy.Tests;

namespace Xpress.Engine.Explorer.Tests;

/// <summary>Quitar tirando. Se va lo tirado, y nada más.</summary>
public sealed class RemovalTests
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(30);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static string In(params string[] parts) => Path.Combine(parts);

    private static string Show(TempDir src)
    {
        src.File("Show/T1/e1.bin", 300_000, seed: 1);
        src.File("Show/T1/e2.bin", 200_000, seed: 2);
        src.File("Show/e3.bin", 100_000, seed: 3);
        return In(src.Path, "Show");
    }

    /// <summary>Lo que hay, sin la marca de la sesión, tampoco a medio escribir.</summary>
    private static string Left(string folder) => string.Join(' ', Directory.EnumerateFileSystemEntries(folder, "*", SearchOption.AllDirectories)
        .Select(e => Path.GetRelativePath(folder, e).Replace('\\', '/')).Where(e => !Paths.IsMarker(e)).Order(StringComparer.Ordinal));

    [Fact]
    public async Task What_was_thrown_goes_away_with_its_folders_and_can_be_thrown_again()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = Show(src);
        await using var explorer = await ExplorerUnderTest.CreateAsync(dst.Path);
        await (await explorer.ThrowAsync(show, 3)).WaitAsync(_timeout, Ct);

        var (seen, remove) = await explorer.PlanRemovalAsync(show);
        Assert.Equal(new(3, 600_000, 0, 0, 0), seen);
        Assert.Equal("Show Show/T1 Show/T1/e1.bin Show/T1/e2.bin Show/e3.bin", Left(dst.Path));   // mirar no quita
        Assert.Equivalent(new Deleted(3, 600_000, []), await remove());
        Assert.Equal("", Left(dst.Path));
        Assert.Empty(await explorer.DeliveredAsync());

        await (await explorer.ThrowAsync(show, 3)).WaitAsync(_timeout, Ct);
        Assert.Equal(3, (await explorer.DeliveredAsync()).Count);
    }

    [Fact]
    public async Task What_is_different_or_someone_elses_stays_and_what_the_system_hides_does_not_keep_a_folder()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = Show(src);
        await using var explorer = await ExplorerUnderTest.CreateAsync(dst.Path);
        await (await explorer.ThrowAsync(show, 3)).WaitAsync(_timeout, Ct);
        File.WriteAllBytes(In(dst.Path, "Show", "e3.bin"), new byte[1234]);
        dst.File("Show/T1/.DS_Store", 10);
        dst.File("Show/mio.txt", 10);
        src.File("Show/T1/no copiado.bin", 10);

        var (seen, remove) = await explorer.PlanRemovalAsync(show);
        Assert.Equal(new(2, 500_000, 1, 1, 0), seen);
        await remove();
        Assert.Equal("Show Show/e3.bin Show/mio.txt", Left(dst.Path));
    }

    [Fact]
    public async Task The_folder_it_was_dropped_on_stays()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = Show(src);
        await using var explorer = await ExplorerUnderTest.CreateAsync(dst.Path);
        await (await explorer.ThrowAsync(show, 3)).WaitAsync(_timeout, Ct);
        Directory.CreateDirectory(In(dst.Path, "Docs"));
        TestDisk.MustBeTemporary(dst.Path);
        Directory.Move(In(dst.Path, "Show"), In(dst.Path, "Docs", "Show"));

        Assert.Equal(new(0, 0, 0, 3, 0), (await explorer.PlanRemovalAsync(show)).Seen);
        var (seen, remove) = await explorer.PlanRemovalAsync(show, "Docs");
        Assert.Equal(new(3, 600_000, 0, 0, 0), seen);
        await remove();
        Assert.Equal("Docs", Left(dst.Path));
    }

    [Fact]
    public async Task What_still_waits_leaves_the_list()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = Show(src);
        await using var explorer = await ExplorerUnderTest.CreateAsync(dst.Path);
        explorer.Pause();
        var done = await explorer.ThrowAsync(show, 3);
        var (seen, remove) = await explorer.PlanRemovalAsync(show);
        Assert.Equal(new(0, 0, 0, 3, 3), seen);
        await remove();
        await done.WaitAsync(_timeout, Ct);
        Assert.Empty(await explorer.BrowseAsync());
        explorer.Resume();
        Assert.Equal("", Left(dst.Path));
    }

    [Fact]
    public async Task A_device_that_is_not_there_is_refused()
    {
        using var src = new TempDir("src");
        var show = Show(src);
        using var dst = new TempDir("dst");
        await using var explorer = await ExplorerUnderTest.CreateAsync(dst.Path);
        TestDisk.MustBeTemporary(dst.Path);
        while (Directory.Exists(dst.Path))
        {
            try
            {
                Directory.Delete(dst.Path, recursive: true);
            }
            catch (IOException)
            {
                await Task.Delay(10, Ct);   // aún está escribiendo ahí su marca
            }
        }
        for (var i = 0; !(await explorer.PlanRemovalAsync(show)).Seen.Refused; i++)
        {
            Assert.True(i < 300, "se sigue dando por conectado");
            await Task.Delay(50, Ct);
        }
        await Assert.ThrowsAsync<InvalidOperationException>((await explorer.PlanRemovalAsync(show)).Remove);
    }

    // ───────── solo el nuevo ─────────

    // Se corta a mitad de un fichero: no queda ni el parcial.
    [Fact]
    public async Task What_is_being_copied_is_cancelled_and_leaves_nothing()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        src.File("Big/grande.bin", 60_000_000);
        await using var engine = TestDisk.Engine(src, dst);
        await using var explorer = TestDisk.Explorer(engine);
        var target = await engine.AddTargetAsync(dst.Path);
        var job = engine.Copy([In(src.Path, "Big")], [target]);
        while ((await engine.SnapshotAsync()).Targets[0].Running.Count == 0 && !job.Completion.IsCompleted)
        {
            await Task.Yield();
        }

        var result = await explorer.Remove(await explorer.PlanRemovalAsync([In(src.Path, "Big")], [target], cancel: Ct)).Completion.WaitAsync(_timeout, Ct);
        Assert.Empty(result.Failed);
        await job.Completion.WaitAsync(_timeout, Ct);
        Assert.DoesNotContain("grande", Left(dst.Path), StringComparison.Ordinal);
        Assert.Equal(0, await target.WorkCountAsync());
    }

    // Tirar para quitar algo que ya está en el propio destino borraría el original.
    [Fact]
    public async Task The_original_is_never_taken_for_the_copy()
    {
        using var dst = new TempDir("dst");
        dst.File("Fotos/a.jpg", 100);
        await using var engine = TestDisk.Engine(dst);
        await using var explorer = TestDisk.Explorer(engine);
        var target = await engine.AddTargetAsync(dst.Path);
        var plans = await explorer.PlanRemovalAsync([In(dst.Path, "Fotos")], [target], cancel: Ct);
        Assert.Equal((0, 1), (plans[0].Files.Count, plans[0].Different.Count));
        await explorer.Remove(plans).Completion.WaitAsync(_timeout, Ct);
        Assert.Contains("Fotos/a.jpg", Left(dst.Path), StringComparison.Ordinal);
    }

    // Lo que llega después no es de esa tirada: su carpeta se queda.
    [Fact]
    public async Task A_folder_where_something_else_is_going_stays()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = Show(src);
        await using var engine = TestDisk.Engine(src, dst);
        await using var explorer = TestDisk.Explorer(engine);
        var target = await engine.AddTargetAsync(dst.Path);
        await engine.Copy([show], [target]).Completion.WaitAsync(_timeout, Ct);
        var plans = await explorer.PlanRemovalAsync([show], [target], cancel: Ct);
        src.File("Show/T1/e4.bin", 50_000, seed: 4);
        target.Pause();
        var before = await target.WorkCountAsync();
        var job = engine.Copy([show], [target]);
        while (await target.WorkCountAsync() <= before)
        {
            await Task.Delay(10, Ct);
        }

        Assert.Equal(3, (await explorer.Remove(plans).Completion.WaitAsync(_timeout, Ct)).Files);
        target.Resume();
        await job.Completion.WaitAsync(_timeout, Ct);
        Assert.Equal("Show Show/T1 Show/T1/e4.bin", Left(dst.Path));
    }
}
