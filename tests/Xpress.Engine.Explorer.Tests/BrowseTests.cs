using System.Globalization;
using Xpress.Engine.Copy;
using Xpress.Engine.Copy.Tests;
using Xpress.Engine.Explorer.Devices;

namespace Xpress.Engine.Explorer.Tests;

/// <summary>Ver y buscar.</summary>
public sealed class BrowseTests
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(30);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static string In(params string[] parts) => Path.Combine(parts);

    private static string Show(TempDir src)
    {
        foreach (var (name, i) in new[] { "e1.bin", "e2.bin", "e10.bin" }.Select((n, i) => (n, i)))
        {
            src.File($"Show/{name}", 50_000 + i, seed: i);
        }

        src.File("Show/Extra/Canción.bin", 7_000, seed: 9);
        return In(src.Path, "Show");
    }

    [Fact]
    public async Task What_the_engine_left_is_told_from_what_was_there()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        dst.File("Show/viejo.bin", 1_000);
        dst.File("Otra/x.bin", 1_000);
        dst.File("suelto.txt", 10);
        await using var explorer = await ExplorerUnderTest.CreateAsync(dst.Path);
        await (await explorer.ThrowAsync(Show(src), 4)).WaitAsync(_timeout, Ct);

        Assert.Equal([new("Otra", true, 0, "None"), new("Show", true, 0, "None"), new("suelto.txt", false, 10, "None")], await explorer.BrowseAsync());
        Assert.Equal([
            new(In("Show", "Extra"), true, 0, "None"),
            new(In("Show", "e1.bin"), false, 50_000, "Delivered"),
            new(In("Show", "e2.bin"), false, 50_001, "Delivered"),
            new(In("Show", "e10.bin"), false, 50_002, "Delivered"),
            new(In("Show", "viejo.bin"), false, 1_000, "None")], await explorer.BrowseAsync("Show"));
    }

    [Fact]
    public async Task What_waits_is_seen_before_it_exists_and_its_folders_count_it()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        await using var explorer = await ExplorerUnderTest.CreateAsync(dst.Path);
        explorer.Pause();
        var done = await explorer.ThrowAsync(Show(src), 4);

        Assert.Equal([new("Show", true, 0, "None", Pending: 4)], await explorer.BrowseAsync());
        var inside = await explorer.BrowseAsync("Show");
        Assert.Equal(new(In("Show", "Extra"), true, 0, "None", Pending: 1), inside[0]);
        Assert.All(inside.Skip(1), r => Assert.Equal("Queued", r.State));
        Assert.Equal([In("Show", "Extra", "Canción.bin")], (await explorer.SearchAsync("cancion")).Rows.Select(r => r.Path));

        explorer.Resume();
        await done.WaitAsync(_timeout, Ct);
        Assert.All((await explorer.BrowseAsync("Show")).Skip(1), r => Assert.Equal("Delivered", r.State));
    }

    [Fact]
    public async Task A_leftover_partial_is_seen_and_the_marker_and_the_hidden_are_not()
    {
        using var dst = new TempDir("dst");
        dst.File("a.mkv.0a1b2c3d.xpart", 1_000);
        dst.Hidden(".oculto", 10);
        dst.File(Assertions.SessionMarker, 0);
        dst.File(Assertions.SessionMarker + ".4b525460.xpart", 0);   // la marca, mientras se escribe
        await using var explorer = await ExplorerUnderTest.CreateAsync(dst.Path);
        // El motor limpia los parciales suyos solo al copiar: aquí no se ha copiado nada.
        Assert.Equal([new("a.mkv.0a1b2c3d.xpart", false, 1_000, "Partial")], await explorer.BrowseAsync());
    }

    [Fact]
    public async Task A_folder_that_is_not_there_is_said()
    {
        using var dst = new TempDir("dst");
        await using var explorer = await ExplorerUnderTest.CreateAsync(dst.Path);
        await Assert.ThrowsAsync<DirectoryNotFoundException>(() => explorer.BrowseAsync("no está"));
    }

    [Fact]
    public async Task Searching_takes_every_word_without_case_or_accents()
    {
        using var dst = new TempDir("dst");
        foreach (var name in new[] { "Fotos/Mamá en la Playa.jpg", "Fotos/playa.png", "Fotos/2024/PLAYA_mama 2.jpg", "Otra/mama playa.txt", "Mama/Playa/x.txt" })
        {
            dst.File(name, 10);
        }

        await using var explorer = await ExplorerUnderTest.CreateAsync(dst.Path);

        var (rows, truncated) = await explorer.SearchAsync("playa MAMÁ", "Fotos");
        Assert.Equal([In("Fotos", "2024", "PLAYA_mama 2.jpg"), In("Fotos", "Mamá en la Playa.jpg")], rows.Select(r => r.Path.Normalize()));
        Assert.False(truncated);
        Assert.Equal(5, (await explorer.SearchAsync("playa")).Rows.Count);   // también la carpeta
        (rows, truncated) = await explorer.SearchAsync("playa", limit: 2);
        Assert.Equal((2, true), (rows.Count, truncated));
        await Assert.ThrowsAsync<ArgumentException>(() => explorer.SearchAsync("  "));
    }

    // ───────── solo el nuevo ─────────

    [Fact]
    public async Task Any_folder_can_be_opened_sorted_and_filtered()
    {
        using var disk = new TempDir("disk");
        disk.File("b.txt", 30);
        disk.File("a.zip", 10);
        disk.File("c.avi", 20);
        disk.File("Z/x", 1);
        disk.Hidden(".oculto", 5);
        foreach (var (name, day) in new[] { ("b.txt", 1), ("a.zip", 3), ("c.avi", 2) })
        {
            File.SetLastWriteTimeUtc(In(disk.Path, name), new DateTime(2020, 1, day, 0, 0, 0, DateTimeKind.Utc));
        }

        await using var engine = CopyEngine.Create();
        var explorer = new FileExplorer(engine);
        async Task<string> Names(ViewOptions options) => string.Join(' ', (await explorer.ListAsync(disk.Path, options)).Entries.Select(e => e.Name));

        Assert.Equal("Z a.zip b.txt c.avi", await Names(new()));
        Assert.Equal("Z c.avi b.txt a.zip", await Names(new() { Descending = true }));
        Assert.Equal("Z a.zip c.avi b.txt", await Names(new() { Sort = SortBy.Size }));
        Assert.Equal("Z a.zip c.avi b.txt", await Names(new() { Sort = SortBy.Date, Descending = true }));
        Assert.Equal("Z c.avi b.txt a.zip", await Names(new() { Sort = SortBy.Kind }));
        Assert.Equal("Z .oculto a.zip b.txt c.avi", await Names(new() { Hidden = true }));
        Assert.Equal("a.zip", await Names(new() { Filter = "ZIP" }));
        Assert.True((await explorer.ListAsync(disk.Path)).Space!.Free > 0);
        await Assert.ThrowsAsync<ArgumentException>(() => explorer.ListAsync("Fotos"));
        await Assert.ThrowsAsync<ArgumentException>(() => explorer.ListAsync(""));
    }

    // Dos destinos dentro de la carpeta que se mira: lo que les falta cuenta en la que lleva a cada uno.
    [Fact]
    public async Task What_is_copied_shows_wherever_you_look_from()
    {
        using var src = new TempDir("src");
        using var disk = new TempDir("disk");
        var (a, b) = (Directory.CreateDirectory(In(disk.Path, "Discos", "A")).FullName, Directory.CreateDirectory(In(disk.Path, "Discos", "B")).FullName);
        await using var engine = CopyEngine.Create();
        CopyTarget[] targets = [await engine.AddTargetAsync(a), await engine.AddTargetAsync(b)];
        foreach (var t in targets)
        {
            t.Pause();
        }

        var job = engine.Copy([Show(src)], targets);
        while (await targets[0].WorkCountAsync() + await targets[1].WorkCountAsync() < 8)
        {
            await Task.Delay(10, Ct);
        }

        var explorer = new FileExplorer(engine);
        Assert.Equal([("A", 4), ("B", 4)], (await explorer.ListAsync(In(disk.Path, "Discos"))).Entries.Select(e => (e.Name, e.Pending)));
        Assert.Equal([("Discos", 8)], (await explorer.ListAsync(disk.Path)).Entries.Select(e => (e.Name, e.Pending)));
        Assert.Equal(2, (await explorer.SearchAsync("e10", disk.Path, cancel: Ct)).Entries.Count);
        job.Cancel();
        await job.Completion.WaitAsync(_timeout, Ct);
        Assert.All((await explorer.ListAsync(disk.Path)).Entries, e => Assert.Equal(0, e.Pending));
    }

    [Fact]
    public async Task Each_panel_goes_its_own_way()
    {
        using var disk = new TempDir("disk");
        disk.File("Fotos/2024/a.jpg", 1);
        disk.File("Series/b.mkv", 1);
        await using var engine = CopyEngine.Create();
        var explorer = new FileExplorer(engine);
        var (left, right) = (explorer.OpenPanel(disk.Path), explorer.OpenPanel(In(disk.Path, "Series")));
        right.Options = new() { Filter = "nada" };

        await left.GoAsync(In(disk.Path, "Fotos"));
        Assert.Equal(["a.jpg"], (await left.GoAsync(In(disk.Path, "Fotos", "2024"))).Entries.Select(e => e.Name));
        await Assert.ThrowsAsync<DirectoryNotFoundException>(() => left.GoAsync(In(disk.Path, "no está")));
        Assert.Equal(In(disk.Path, "Fotos", "2024"), left.Folder);
        Assert.Equal(In(disk.Path, "Fotos"), (await left.BackAsync())!.Folder);
        Assert.Equal(disk.Path, (await left.BackAsync())!.Folder);
        Assert.Null(await left.BackAsync());
        Assert.Equal(In(disk.Path, "Fotos"), (await left.ForwardAsync())!.Folder);
        Assert.Equal(disk.Path, (await left.UpAsync())!.Folder);
        Assert.False(left.CanGoForward);   // al ir a otro lado se olvida

        Assert.Equal(In(disk.Path, "Series"), right.Folder);
        Assert.Empty((await right.RefreshAsync()).Entries);
        Assert.Null(await explorer.OpenPanel(Path.GetPathRoot(disk.Path)!).UpAsync());
    }

    // Un enlace a la carpeta que lo contiene no hace buscar sin fin.
    [Fact]
    public async Task A_link_to_its_own_folder_is_seen_but_not_followed()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "crear enlaces pide permiso");
        using var disk = new TempDir("disk");
        disk.File("a/hola.txt", 1);
        Directory.CreateSymbolicLink(In(disk.Path, "a", "vuelta"), disk.Path);
        await using var engine = CopyEngine.Create();
        var explorer = new FileExplorer(engine);
        Assert.Equal([In(disk.Path, "a", "hola.txt")], (await explorer.SearchAsync("hola", disk.Path, cancel: Ct)).Entries.Select(e => e.Path));
        Assert.Equal(["vuelta", "hola.txt"], (await explorer.ListAsync(In(disk.Path, "a"))).Entries.Select(e => e.Name));
    }

    private sealed class FakeDisk : IFileDevice
    {
        public ManualResetEventSlim Answer { get; } = new(initialState: true);
        public bool Here { get; set; } = true;
        public int Asked;

        public bool IsHere() => Here;

        public IReadOnlyList<Item>? List(string folder)
        {
            Interlocked.Increment(ref Asked);
            Answer.Wait(Ct);
            return Here ? [] : null;
        }

        public Item? Look(string path) => null;
        public Stream Open(string path) => throw new NotSupportedException();
        public Space? Space() => null;
        public IFileEditor Editor => throw new NotSupportedException();
    }

    [Fact]
    public async Task A_hung_disk_does_not_hang_who_looks_nor_pile_up_questions_from_other_panels()
    {
        var disk = new FakeDisk();
        await using var engine = CopyEngine.Create();
        var explorer = new FileExplorer(engine, new ExplorerOptions(), new DeviceTable(p => Path.GetPathRoot(p)!, _ => disk, new ExplorerOptions { AnswerLimit = TimeSpan.FromMilliseconds(100) }));
        var root = Path.GetPathRoot(Path.GetTempPath())!;
        Panel[] panels = [explorer.OpenPanel(In(root, "a")), explorer.OpenPanel(In(root, "b"))];
        disk.Answer.Reset();
        for (var i = 0; i < 3; i++)
        {
            foreach (var panel in panels)
            {
                await Assert.ThrowsAsync<NoAnswerException>(() => panel.RefreshAsync().WaitAsync(_timeout, Ct));
            }
        }

        Assert.Equal(1, disk.Asked);

        disk.Answer.Set();
        for (var i = 0; ; i++)
        {
            try
            {
                Assert.Empty((await panels[1].RefreshAsync()).Entries);
                break;
            }
            catch (IOException) when (i < 100) { await Task.Delay(20, Ct); }
        }
        disk.Here = false;
        await Assert.ThrowsAsync<InvalidOperationException>(() => panels[0].RefreshAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => explorer.SearchAsync("x", root, cancel: Ct));
    }

    [Fact]
    public void Every_text_is_in_both_languages()
    {
        foreach (var culture in new[] { CultureInfo.InvariantCulture, CultureInfo.GetCultureInfo("es") })
        {
            var set = Texts.Strings.GetResourceSet(culture, createIfNotExists: true, tryParents: false)!;
            var keys = set.Cast<System.Collections.DictionaryEntry>().Select(e => (string)e.Key).Order(StringComparer.Ordinal);
            Assert.Equal(Enum.GetNames<TextKey>().Order(StringComparer.Ordinal), keys);
        }
    }
}
