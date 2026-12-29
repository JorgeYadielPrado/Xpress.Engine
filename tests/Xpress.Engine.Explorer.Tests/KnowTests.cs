using System.Collections.Concurrent;
using Xpress.Engine.Copy;
using Xpress.Engine.Copy.Tests;
using Xpress.Engine.Explorer.Devices;

namespace Xpress.Engine.Explorer.Tests;

/// <summary>
/// Lo que se sabe sin volver a mirar. Vale para cualquier disco, no solo los destinos.
/// </summary>
public sealed class KnowTests
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(30);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static string In(params string[] parts) => Path.Combine(parts);

    /// <summary>El disco de verdad, contando las carpetas que se le piden.</summary>
    private sealed class CountedDisk(string root, IFileEditor editor) : IFileDevice
    {
        private readonly LocalDisk _disk = new(root, editor, _ => null);
        public int Reads;

        /// <summary>Contesta varias veces lo mismo, como una memoria dañada.</summary>
        public bool Repeats { get; set; }

        public bool IsHere() => _disk.IsHere();
        public IReadOnlyList<Item>? List(string folder)
        {
            Interlocked.Increment(ref Reads);
            return _disk.List(folder) is { } items && Repeats ? [.. items, .. items, .. items] : _disk.List(folder);
        }
        public Item? Look(string path) => _disk.Look(path);
        public Stream Open(string path) => _disk.Open(path);
        public Space? Space() => _disk.Space();
        public IFileEditor Editor => _disk.Editor;
    }

    private static (FileExplorer Explorer, CountedDisk Disk) Open(CopyEngine engine, TempDir dir, DiskView? view = null, int remembered = 20_000)
    {
        TestDisk.MustBeTemporary(dir.Path);
        var disk = new CountedDisk(dir.Path, new LocalEditor(dir.Path, engine.TreeAt(dir.Path)!));
        var options = new ExplorerOptions { Views = new DeviceViews { Disk = view ?? new DiskView() }, RememberedFolders = remembered };
        return (new FileExplorer(engine, options, new DeviceTable(engine.VolumeOf, _ => disk, options)), disk);
    }

    private static async Task<string> Names(FileExplorer explorer, string folder, ViewOptions? options = null) =>
        string.Join(' ', (await explorer.ListAsync(folder, options)).Entries.Select(e => e.Name));

    private static readonly DiskView _virtual = new() { FromMemory = true, Ahead = Ahead.Off };

    // Cuatro carpetas «LOSBUK~1» en una memoria dañada: se abre igual, y cada nombre sale una vez.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Repeated_names_do_not_stop_a_folder_from_opening(bool fromMemory)
    {
        using var dir = new TempDir("disk");
        dir.File("LOSBUK~1/a.mp3", 1_000);
        dir.File("b.mp3", 500);
        await using var engine = TestDisk.Engine(dir);
        var (explorer, disk) = Open(engine, dir, fromMemory ? _virtual : null);
        await using var _ = explorer;
        disk.Repeats = true;

        Assert.Equal("LOSBUK~1 b.mp3", await Names(explorer, dir.Path));
        Assert.Equal("a.mp3", await Names(explorer, In(dir.Path, "LOSBUK~1")));
        var seen = await explorer.ListAsync(dir.Path);
        Assert.Equal(("LOSBUK~1", 1, 1_000L), seen.Entries.Select(e => (e.Name, e.Items!.Value, e.Size!.Value)).First());
        Assert.True(seen.LooksDamaged);

        // Lo reparan: se vuelve a mirar de verdad, también lo que se recordaba.
        disk.Repeats = false;
        dir.File("FOUND.000", 5);
        await explorer.ListAsync(dir.Path);
        await explorer.ListAsync(In(dir.Path, "LOSBUK~1"));
        var repaired = await explorer.ListAsync(dir.Path);
        Assert.Equal((false, true), (repaired.LooksDamaged, repaired.Entries.Any(e => e.Name == "FOUND.000")));
    }

    // Se ve la raíz de memoria y se copia algo a una carpeta que no había. Sale, también si alguien miró ya la carpeta nueva por dentro.
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task A_new_folder_that_a_copy_makes_is_seen_from_memory(bool isLookedAt, bool isAfter)
    {
        using var src = new TempDir("src");
        using var dir = new TempDir("disk");
        dir.File("Temp 17/17x04.mp4", 10);
        src.File("Temp 18/18x01.mp4", 1_000);
        await using var engine = TestDisk.Engine(src, dir);
        var target = await engine.AddTargetAsync(dir.Path);
        var (explorer, _) = Open(engine, dir, _virtual);
        await using var _1 = explorer;
        var changed = new ConcurrentQueue<string>();
        var listening = Task.Run(async () => { await foreach (var folder in explorer.ReadChangesAsync(Ct)) { changed.Enqueue(folder); } }, Ct);
        Assert.Equal("Temp 17", await Names(explorer, dir.Path));

        Directory.CreateDirectory(In(dir.Path, "Temp 18"));   // la crea el motor antes de su primer fichero
        if (isLookedAt && !isAfter)
        {
            await explorer.ListAsync(In(dir.Path, "Temp 18"));
        }

        await engine.Copy([In(src.Path, "Temp 18")], [target], new CopyOptions { Structure = new Structure(StructureMode.KeepFolder) }).Completion.WaitAsync(_timeout, Ct);
        if (isAfter)
        {
            await explorer.ListAsync(In(dir.Path, "Temp 18"));
        }

        Assert.Equal("Temp 17 Temp 18", await Names(explorer, dir.Path));
        Assert.Equal("18x01.mp4", await Names(explorer, In(dir.Path, "Temp 18")));
        Assert.True(SpinWait.SpinUntil(() => changed.Contains(dir.Path), _timeout), "quien la enseña no se entera");
    }

    // Con lo que se recuerda, solo se enseña lo que se sabe: el txt lo tiene que apuntar quien lo crea.
    [Fact]
    public async Task A_note_shows_at_once_and_never_touches_one_that_was_there()
    {
        using var dir = new TempDir("disk");
        dir.File("Show/e1.mkv", 10);
        dir.File("Show/e2.mkv", 10);
        dir.File("Show/Vol. 1/x.bin", 10);
        await using var engine = TestDisk.Engine(dir);
        var (explorer, disk) = Open(engine, dir, _virtual);
        await using var _ = explorer;
        var show = In(dir.Path, "Show");
        Assert.Equal("Vol. 1 e1.mkv e2.mkv", await Names(explorer, show));
        var other = dir.File("Show/e2.txt", 7);   // de otro programa: aún no se sabe
        var reads = disk.Reads;

        Assert.Equal(In(show, "e1.txt"), await explorer.CreateNoteAsync(In(show, "e1.mkv")));
        await explorer.CreateNoteAsync(In(show, "e2.mkv"));
        await explorer.CreateNoteAsync(In(show, "Vol. 1"));
        await explorer.CreateNoteAsync(In(show, "e0.mkv"));   // el que se acaba de borrar

        Assert.Equal("Vol. 1 e0.txt e1.mkv e1.txt e2.mkv e2.txt Vol. 1.txt", await Names(explorer, show));
        Assert.Equal((reads, 7L), (disk.Reads, new FileInfo(other).Length));
    }

    [Fact]
    public async Task What_was_learned_shows_its_size_before_entering_and_enters_without_reading()
    {
        using var dir = new TempDir("disk");
        dir.File("Series/Show/e1.bin", 1_000);
        dir.File("Series/Show/e2.bin", 2_000);
        dir.File("Series/Otra/x.bin", 500);
        await using var engine = TestDisk.Engine(dir);
        var (explorer, disk) = Open(engine, dir, _virtual);
        await using var _ = explorer;

        Assert.Null(await explorer.RememberedAsync(dir.Path));
        var done = await explorer.Learn(dir.Path).Completion.WaitAsync(_timeout, Ct);
        Assert.Equal((4, 3_500, 0), (done.Files, done.Bytes, done.Failed.Count));
        Assert.Equal(4, disk.Reads);

        var series = Assert.Single((await explorer.ListAsync(dir.Path)).Entries);
        Assert.Equal((2, 3_500), (series.Items, series.Size));
        Assert.Equal([("Otra", 1, 500L), ("Show", 2, 3_000L)], (await explorer.ListAsync(series.Path)).Entries.Select(e => (e.Name, e.Items!.Value, e.Size!.Value)));

        // Lo que hace la app se apunta solo.
        await explorer.RenameAsync(In(series.Path, "Show", "e2.bin"), "e3.bin");
        await explorer.RenameAsync(In(series.Path, "Show"), "Shaw");
        await explorer.CreateFolderAsync(series.Path, "Nueva");
        var reads = disk.Reads;
        Assert.Equal("Nueva Otra Shaw", await Names(explorer, series.Path));
        Assert.Equal(reads, disk.Reads);
        Assert.Equal("e1.bin e3.bin", await Names(explorer, In(series.Path, "Shaw")));   // se llama de otra forma: se lee una vez
        await explorer.Delete([In(series.Path, "Otra")]).Completion.WaitAsync(_timeout, Ct);
        reads = disk.Reads;
        Assert.Equal("Nueva Shaw", await Names(explorer, series.Path));
        Assert.Equal(reads, disk.Reads);

        await explorer.Learn(dir.Path).Completion.WaitAsync(_timeout, Ct);
        Assert.Equal(reads + 1, disk.Reads);   // solo «Nueva»: lo demás ya se sabía
        Assert.Equal(3_000, Assert.Single((await explorer.ListAsync(dir.Path)).Entries).Size);
    }

    [Fact]
    public async Task Learning_goes_as_deep_as_asked_and_not_into_the_skipped()
    {
        using var dir = new TempDir("disk");
        dir.File("A/B/C/d.bin", 1_000);
        dir.File("Android/data/x.bin", 10);
        await using var engine = TestDisk.Engine(dir);
        var (explorer, _) = Open(engine, dir, new DiskView { Skip = ["Android/data"] });
        await using var __ = explorer;

        async Task<bool> Knows(params string[] folder) => await explorer.RememberedAsync(In([dir.Path, .. folder])) is not null;
        await explorer.Learn(dir.Path, levels: 1).Completion.WaitAsync(_timeout, Ct);
        Assert.True(await Knows("A"));
        Assert.False(await Knows("A", "B"));
        await explorer.Learn(dir.Path).Completion.WaitAsync(_timeout, Ct);
        Assert.True(await Knows("A", "B", "C"));
        Assert.True(await Knows("Android"));
        Assert.False(await Knows("Android", "data"));
        Assert.Null((await explorer.ListAsync(dir.Path)).Entries.Single(e => e.Name == "Android").Size);   // falta algo por saber: no se inventa
    }

    [Fact]
    public async Task A_virtual_disk_is_seen_from_memory_and_what_is_copied_shows_anyway()
    {
        using var src = new TempDir("src");
        using var dir = new TempDir("disk");
        dir.File("Fotos/vista.bin", 10);
        src.File("Fotos/nueva.bin", 1_000);
        src.File("Fotos/Dentro/otra.bin", 1_000);
        await using var engine = TestDisk.Engine(src, dir);
        var target = await engine.AddTargetAsync(dir.Path);
        var (explorer, disk) = Open(engine, dir, _virtual);
        await using var _ = explorer;
        var photos = In(dir.Path, "Fotos");

        Assert.False((await explorer.ListAsync(photos)).FromMemory);   // la primera vez no se conoce
        dir.File("Fotos/fuera.bin", 10);
        Assert.Equal("vista.bin", await Names(explorer, photos));
        Assert.True((await explorer.ListAsync(photos)).FromMemory);
        Assert.Empty((await explorer.SearchAsync("fuera", dir.Path, cancel: Ct)).Entries);
        await Assert.ThrowsAsync<IOException>(() => explorer.CreateFolderAsync(photos, "vista.bin"));

        await engine.Copy([In(src.Path, "Fotos")], [target]).Completion.WaitAsync(_timeout, Ct);
        var reads = disk.Reads;
        Assert.Equal("Dentro nueva.bin vista.bin", await Names(explorer, photos));
        Assert.Equal(EntryState.Delivered, (await explorer.ListAsync(photos)).Entries[1].State);
        Assert.Equal(File.GetLastWriteTimeUtc(In(src.Path, "Fotos", "nueva.bin")), (await explorer.LookAsync(In(photos, "nueva.bin")))!.LastWriteUtc!.Value, TimeSpan.FromSeconds(2));
        Assert.Equal(reads, disk.Reads);
        Assert.Equal((3 - 1, 1), ((await explorer.MeasureAsync([photos], cancel: Ct)).Files, (await explorer.MeasureAsync([photos], cancel: Ct)).Unread));   // «Dentro» aún no se conoce

        await explorer.SetViewAsync(DeviceType.Disk, new DiskView());
        Assert.Equal("Dentro fuera.bin nueva.bin vista.bin", await Names(explorer, photos));
        var outside = await explorer.SearchAsync("fuera", dir.Path, cancel: Ct);
        Assert.Equal((1, 0), (outside.Entries.Count, outside.Unread));
    }

    // Al salir de virtual se empieza a observar el disco, y lo que se sabía de antes no vale ni un momento: se busque cuando se busque, sale lo que hay.
    [Fact]
    public async Task What_was_known_in_virtual_is_never_trusted_when_the_disk_starts_to_be_watched()
    {
        using var dir = new TempDir("disk");
        dir.File("Fotos/vista.bin", 10);
        await using var engine = TestDisk.Engine(dir);
        await engine.AddTargetAsync(dir.Path);
        var (explorer, _) = Open(engine, dir, _virtual);
        await using var __ = explorer;
        for (var round = 0; round < 25; round++)
        {
            await explorer.SetViewAsync(DeviceType.Disk, _virtual);
            await explorer.ListAsync(dir.Path);
            await explorer.ListAsync(In(dir.Path, "Fotos"));
            dir.File($"Fotos/fuera{round}.bin", 10);

            await explorer.SetViewAsync(DeviceType.Disk, new DiskView());
            await Task.Delay(round, Ct);
            var found = await explorer.SearchAsync($"fuera{round}.bin", dir.Path, cancel: Ct);
            Assert.Equal((1, 0), (found.Entries.Count, found.Unread));
        }
    }

    [Fact]
    public async Task Skipped_folders_are_hidden_only_when_asked_and_never_while_something_goes_into_them()
    {
        using var src = new TempDir("src");
        using var dir = new TempDir("disk");
        foreach (var file in new[] { "Android/data/a.bin", "DCIM/foto.bin", "Peliculas/Sistema/b.bin", "Peliculas/c.bin" })
        {
            dir.File(file, 1_000);
        }

        src.File("DCIM/n.jpg", 1_000);
        await using var engine = TestDisk.Engine(src, dir);
        var (explorer, _) = Open(engine, dir, new DiskView { Skip = ["Android", "DCIM", "Peliculas/Sistema"], HideSkipped = false });
        await using var __ = explorer;

        Assert.Equal("Android DCIM Peliculas", await Names(explorer, dir.Path));
        await explorer.SetViewAsync(DeviceType.Disk, explorer.ViewOf(dir.Path) with { HideSkipped = true });
        Assert.Equal("Peliculas", await Names(explorer, dir.Path));
        Assert.Equal(2, (await explorer.ListAsync(dir.Path)).SkippedCount);
        Assert.Equal("c.bin", await Names(explorer, In(dir.Path, "Peliculas")));
        Assert.Equal([true, true, false], (await explorer.ListAsync(dir.Path, new() { Skipped = true })).Entries.Select(e => e.IsSkipped));
        Assert.Equal("foto.bin", await Names(explorer, In(dir.Path, "DCIM")));   // entrar a mano, sí

        Assert.Equal(["c.bin"], (await explorer.SearchAsync(".bin", dir.Path, cancel: Ct)).Entries.Select(e => e.Name));
        Assert.Equal(4, (await explorer.SearchAsync(".bin", dir.Path, new() { Skipped = true }, Ct)).Entries.Count);
        Assert.Single((await explorer.SearchAsync(".bin", In(dir.Path, "Android"), cancel: Ct)).Entries);

        var target = await engine.AddTargetAsync(dir.Path);
        target.Pause();
        var job = engine.Copy([In(src.Path, "DCIM")], [target]);
        while (await target.WorkCountAsync() < 1)
        {
            await Task.Delay(10, Ct);
        }

        Assert.Equal("DCIM Peliculas", await Names(explorer, dir.Path));
        target.Resume();
        await job.Completion.WaitAsync(_timeout, Ct);
    }

    [Fact]
    public async Task Measuring_counts_everything_once_and_says_where_it_could_not_look()
    {
        using var dir = new TempDir("disk");
        dir.File("a/1.bin", 1_000);
        dir.File("a/b/2.bin", 500);
        dir.Hidden("a/b/.oculto", 7);
        dir.File("suelto", 3);
        await using var engine = TestDisk.Engine(dir);
        var (explorer, _) = Open(engine, dir);
        await using var __ = explorer;

        Assert.Equal(new Measured(4, 2, 1_510, 0), await explorer.MeasureAsync([In(dir.Path, "a"), In(dir.Path, "a", "b"), In(dir.Path, "suelto")], cancel: Ct));
        Assert.Equal(new Measured(4, 3, 1_510, 0), await explorer.MeasureAsync([dir.Path], cancel: Ct));
        await Assert.ThrowsAsync<FileNotFoundException>(() => explorer.MeasureAsync([In(dir.Path, "no está")], cancel: Ct));

        var entry = await explorer.LookAsync(In(dir.Path, "a", "b"));
        Assert.Equal((2, 507), (entry!.Items, entry.Size));   // al contarla quedó aprendida
        Assert.True((await explorer.LookAsync(In(dir.Path, "a", "b", ".oculto")))!.IsHidden);
        Assert.Null(await explorer.LookAsync(In(dir.Path, "no está")));
    }

    // Una carpeta sin permiso no estropea lo demás, y no se calla.
    [Fact]
    public async Task A_folder_that_does_not_let_look_is_told_and_the_rest_goes_on()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("los permisos van de otra forma");
            return;
        }
        using var dir = new TempDir("disk");
        dir.File("a/1.bin", 1_000);
        dir.File("a/cerrada/2.bin", 500);
        dir.File("a/última/3.bin", 1);
        Directory.CreateDirectory(In(dir.Path, "b"));
        await using var engine = TestDisk.Engine(dir);
        var (explorer, _) = Open(engine, dir);
        await using var __ = explorer;
        var closed = In(dir.Path, "a", "cerrada");
        File.SetUnixFileMode(closed, UnixFileMode.None);
        try
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => explorer.ListAsync(closed));
            Assert.Equal(new Measured(2, 3, 1_001, 1), await explorer.MeasureAsync([In(dir.Path, "a")], cancel: Ct));
            Assert.Equal(1, (await explorer.SearchAsync("bin", dir.Path, cancel: Ct)).Unread);
            var pasted = await explorer.Paste([In(dir.Path, "a")], In(dir.Path, "b")).Completion.WaitAsync(_timeout, Ct);
            Assert.Equal((2, closed), (pasted.Files, Assert.Single(pasted.Failed).Path));
            var deleted = await explorer.Delete([In(dir.Path, "a")]).Completion.WaitAsync(_timeout, Ct);
            Assert.Equal(2, deleted.Files);
            Assert.True(Directory.Exists(closed));
        }
        finally
        {
            File.SetUnixFileMode(closed, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public async Task What_one_panel_changes_is_told_to_the_others()
    {
        using var src = new TempDir("src");
        using var dir = new TempDir("disk");
        for (var i = 0; i < 20; i++)
        {
            src.File($"Show/e{i}.bin", 100, seed: i);
        }

        dir.File("Fotos/a.jpg", 1);
        await using var engine = TestDisk.Engine(src, dir);
        await using var explorer = TestDisk.Explorer(engine);
        await explorer.ListAsync(dir.Path);
        var told = explorer.ReadChangesAsync(Ct);

        await explorer.CreateFolderAsync(dir.Path, "Nueva");
        await explorer.RenameAsync(In(dir.Path, "Fotos", "a.jpg"), "b.jpg");
        await explorer.Paste([In(src.Path, "Show")], dir.Path).Completion.WaitAsync(_timeout, Ct);
        await explorer.DisposeAsync();

        List<string> folders = [];
        await foreach (var folder in told)
        {
            folders.Add(Path.GetRelativePath(dir.Path, folder));
        }

        Assert.Equal([".", "Fotos", "Show"], folders);   // cada una, una vez
    }

    [Fact]
    public async Task What_leaves_is_forgotten()
    {
        using var dir = new TempDir("disk");
        dir.File("Fotos/a.jpg", 1);
        await using var engine = TestDisk.Engine(dir);
        await engine.AddTargetAsync(dir.Path, new TargetConfig { SessionMarker = false });
        var (explorer, _) = Open(engine, dir, _virtual);
        await using var __ = explorer;
        await explorer.ListAsync(dir.Path);
        var away = dir.Path + "-fuera";
        TestDisk.MustBeTemporary(away);
        Directory.Move(dir.Path, away);
        try
        {
            var until = DateTime.UtcNow + _timeout;
            while (await explorer.RememberedAsync(dir.Path) is not null)
            {
                Assert.True(DateTime.UtcNow < until, "lo que se fue se sigue recordando");
                await Task.Delay(50, Ct);
            }
            await Assert.ThrowsAsync<InvalidOperationException>(() => explorer.ListAsync(dir.Path));
        }
        finally
        {
            Directory.Move(away, dir.Path);
        }
    }

    // ───────── la memoria sola ─────────

    private static readonly string _root = Path.GetFullPath(OperatingSystem.IsWindows() ? @"C:\d" : "/d");
    private static Item AFile(params string[] path) => new(In([_root, .. path]), false, 1, default, false);
    private static Item AFolder(params string[] path) => new(In([_root, .. path]), true, 0, default, false);
    private static void Read(FolderMemory memory, string folder, params Item[] items) => memory.End(memory.Begin(folder), items);

    [Fact]
    public void What_changes_while_it_is_read_is_not_remembered_as_it_was()
    {
        var memory = new FolderMemory(_root, 10);
        var reading = memory.Begin(_root);
        memory.Put(AFile("nuevo"));
        memory.End(reading, []);   // se leyó antes de que llegara
        Assert.Null(memory.Find(_root));

        Read(memory, _root, AFile("a"), AFile("a.0a1b2c3d.xpart"));
        Assert.Equal([AFile("a")], memory.Find(_root)!);
        memory.Put(AFile("Dentro", "de", "otra"));
        Assert.Equal(["a", "Dentro"], memory.Find(_root)!.Select(i => Path.GetFileName(i.Path)));
        Assert.False(memory.TryLook(In(_root, "Dentro", "de"), out _));
        Assert.True(memory.TryLook(In(_root, "b"), out var none));
        Assert.Null(none);
    }

    [Fact]
    public void A_folder_known_inside_is_known_from_outside_too()
    {
        var memory = new FolderMemory(_root, 10);
        Read(memory, _root, AFile("a"));
        Read(memory, In(_root, "Nueva"), AFile("Nueva", "1"));   // la miró alguien antes de que se supiera de ella
        memory.Put(AFile("Nueva", "2"));
        Assert.Equal(["a", "Nueva"], memory.Find(_root)!.Select(i => Path.GetFileName(i.Path)));
    }

    // Que llegue algo más abajo no estropea la lectura de una de arriba: se guarda, y con la carpeta nueva.
    [Fact]
    public void A_new_folder_below_does_not_spoil_what_is_being_read_above()
    {
        var memory = new FolderMemory(_root, 10);
        var reading = memory.Begin(_root);
        Read(memory, In(_root, "Nueva"), AFile("Nueva", "1"));
        Assert.Equal([_root], memory.End(reading, [AFile("a")]));   // se leyó antes de que estuviera
        Assert.Equal(["a", "Nueva"], memory.Find(_root)!.Select(i => Path.GetFileName(i.Path)));
    }

    [Fact]
    public void Forgetting_a_disk_forgets_everything_in_it()
    {
        var memory = new FolderMemory(_root, 10);
        Read(memory, In(_root, "a", "b"), AFile("a", "b", "f"));   // ni la raíz ni «a» se conocen
        Assert.Equal([In(_root, "a", "b")], memory.Forget(_root));
        Assert.Equal(0, memory.Count);
    }

    [Fact]
    public void Past_the_limit_the_oldest_is_forgotten_but_never_the_root()
    {
        var memory = new FolderMemory(_root, 3);
        Read(memory, _root, AFolder("a"));
        Read(memory, In(_root, "a"), AFolder("a", "b"));
        Read(memory, In(_root, "a", "b"), AFolder("a", "b", "c"));
        Read(memory, In(_root, "a", "b", "c"), AFile("a", "b", "c", "f"));
        Assert.Equal((3, true, false), (memory.Count, memory.Knows(_root), memory.Knows(In(_root, "a"))));
        memory.Remove(In(_root, "a"));   // la de en medio ya no se conocía: lo de dentro se va igual
        Assert.Equal(1, memory.Count);
        Assert.Equal((0, 0L), memory.SizeOf(_root));
    }
}
