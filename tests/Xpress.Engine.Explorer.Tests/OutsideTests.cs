using System.Collections.Concurrent;
using System.Diagnostics;
using Xpress.Engine.Copy;
using Xpress.Engine.Copy.Tests;

namespace Xpress.Engine.Explorer.Tests;

/// <summary>Lo que cambian otros programas, con los avisos de verdad del sistema.</summary>
[Collection(nameof(Alone))]
public sealed class OutsideTests(ITestOutputHelper output)
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(20);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Un explorador sobre un disco, apuntando las carpetas que dice que cambian.</summary>
    private sealed class Kit : IAsyncDisposable
    {
        private readonly Task _hearing;

        public Kit(ExplorerOptions? options = null, params (string Path, int Length)[] files)
        {
            foreach (var (path, length) in files)
            {
                Disk.File(path, length);
            }

            Engine = TestDisk.Engine(new EngineOptions { HistoryDir = History.Path }, Source, Disk);
            Explorer = new FileExplorer(Engine, options ?? new ExplorerOptions());
            var told = Explorer.ReadChangesAsync();
            _hearing = Task.Run(async () => { await foreach (var folder in told) { Told.Enqueue(Path.GetRelativePath(Disk.Path, folder)); } });
        }

        public TempDir Source { get; } = new("src");
        public TempDir Disk { get; } = new("disk");
        public TempDir History { get; } = new("history");
        public CopyEngine Engine { get; }
        public FileExplorer Explorer { get; }
        public ConcurrentQueue<string> Told { get; } = new();

        public string At(params string[] parts) => Path.Combine([Disk.Path, .. parts]);

        public async Task<string> RememberedAsync(string folder) => await Explorer.RememberedAsync(folder) is { } known ? string.Join(' ', known.Entries.Select(e => $"{e.Name}:{e.Length}")) : "?";

        /// <summary>Copia una carpeta al disco y espera a que ya se observe entero.</summary>
        public async Task<CopyTarget> DeliverAsync(int files, string pattern = "Show/lote/f{0}.bin")
        {
            for (var i = 0; i < files; i++)
            {
                Source.File(string.Format(pattern, i), 1_000, seed: i);
            }

            var target = await Engine.AddTargetAsync(Disk.Path);
            await Engine.Copy([Path.Combine(Source.Path, "Show")], [target]).Completion.WaitAsync(TimeSpan.FromSeconds(60));
            await WatchedAsync();
            return target;
        }

        /// <summary>Se sabe que se observa porque se entera de algo de una carpeta que nadie tiene abierta.</summary>
        public async Task WatchedAsync()
        {
            var probe = Directory.CreateDirectory(At("Sonda")).FullName;
            await Until(async () =>
            {
                await Explorer.ListAsync(probe);
                Told.Clear();
                File.WriteAllText(Path.Combine(probe, Guid.NewGuid().ToString("N")), "x");
                await Task.Delay(400);
                return Told.Contains("Sonda") && await RememberedAsync(probe) != "?";
            }, "se observa");
        }

        public async Task<int> DoneAsync() => (await Engine.SnapshotAsync()).Targets.Single().Files.FilesDone;

        public async ValueTask DisposeAsync()
        {
            await Explorer.DisposeAsync();
            await _hearing;
            await Engine.DisposeAsync();
            Source.Dispose();
            Disk.Dispose();
            History.Dispose();
        }

        public IReadOnlyList<HistoryEntry> Noted() => DayHistory.Read(History.Path, DateOnly.FromDateTime(DateTime.Now));

        /// <summary>Lo que se anotó como hecho por otro, en orden de nombre.</summary>
        public string Outside(ReasonCode code) => string.Join(' ', Noted().Where(e => e.Code == code).Select(e => $"{e.Path.Replace('\\', '/')}:{e.Size}").Order(StringComparer.Ordinal));
    }

    private static async Task Until(Func<Task<bool>> isSo, string what)
    {
        var clock = Stopwatch.StartNew();
        while (!await isSo())
        {
            Assert.True(clock.Elapsed < _timeout, what);
            await Task.Delay(50, Ct);
        }
    }

    [Fact]
    public async Task What_the_finder_does_in_the_open_folder_is_seen_there()
    {
        await using var kit = new Kit(null, ("Show/a.bin", 1_000), ("Otra/x.bin", 1));
        using var panel = kit.Explorer.OpenPanel(kit.At("Show"));
        await panel.RefreshAsync();
        var show = kit.At("Show");

        async Task Sees(Action change, string expected)
        {
            kit.Told.Clear();
            change();
            await Until(async () => await kit.RememberedAsync(show) == expected && kit.Told.Contains("Show"), $"{expected}, y se sabe {await kit.RememberedAsync(show)}");
        }
        await Sees(() => File.WriteAllText(Path.Combine(show, "b.bin"), "x"), "a.bin:1000 b.bin:1");
        await Sees(() => File.AppendAllText(Path.Combine(show, "b.bin"), "yz"), "a.bin:1000 b.bin:3");
        await Sees(() => File.Move(Path.Combine(show, "b.bin"), Path.Combine(show, "c.bin")), "a.bin:1000 c.bin:3");
        await Sees(() => File.Delete(Path.Combine(show, "a.bin")), "c.bin:3");
        await Sees(() => Directory.CreateDirectory(Path.Combine(show, "Sub")), "Sub:0 c.bin:3");

        // Ni un parcial, ni lo de otra carpeta que nadie enseña.
        await Task.Delay(700, Ct);
        kit.Told.Clear();
        File.WriteAllText(Path.Combine(show, "d.mkv.xpart"), "x");
        File.WriteAllText(kit.At("Otra", "y.bin"), "x");
        await Task.Delay(900, Ct);
        Assert.Empty(kit.Told);
    }

    [Fact]
    public async Task A_panel_watches_where_it_is_and_nothing_once_closed()
    {
        await using var kit = new Kit(null, ("A/a.bin", 1), ("B/b.bin", 1));
        var panel = kit.Explorer.OpenPanel(kit.At("A"));
        await panel.RefreshAsync();
        await panel.GoAsync(kit.At("B"));
        await Task.Delay(500, Ct);
        kit.Told.Clear();
        File.WriteAllText(kit.At("A", "x"), "x");
        File.WriteAllText(kit.At("B", "x"), "x");
        await Until(() => Task.FromResult(kit.Told.Contains("B")), "la abierta");
        Assert.DoesNotContain("A", kit.Told);

        panel.Dispose();
        await Task.Delay(500, Ct);
        kit.Told.Clear();
        File.WriteAllText(kit.At("B", "y"), "x");
        await Task.Delay(900, Ct);
        Assert.Empty(kit.Told);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task In_virtual_or_turned_off_nothing_is_watched(bool isVirtual)
    {
        var options = isVirtual ? new ExplorerOptions { Views = new() { Disk = new DiskView { FromMemory = true } } } : new ExplorerOptions { WatchOutside = false };
        await using var kit = new Kit(options, ("A/a.bin", 1));
        await kit.Engine.AddTargetAsync(kit.Disk.Path);
        using var panel = kit.Explorer.OpenPanel(kit.At("A"));
        await panel.RefreshAsync();
        await Task.Delay(500, Ct);
        kit.Told.Clear();
        File.WriteAllText(kit.At("A", "x"), "x");
        await Task.Delay(900, Ct);
        Assert.Empty(kit.Told);
    }

    [Fact]
    public async Task Delivered_files_deleted_outside_in_a_folder_never_opened_stop_counting()
    {
        await using var kit = new Kit();
        await kit.DeliverAsync(6);
        Assert.Equal(6, await kit.DoneAsync());
        File.Delete(kit.At("Show", "lote", "f0.bin"));
        await Until(async () => await kit.DoneAsync() == 5, "uno");
        Directory.Delete(kit.At("Show"), recursive: true);
        await Until(async () => await kit.DoneAsync() == 0, "la carpeta entera");
    }

    [Fact]
    public async Task Thousands_deleted_at_once_stop_counting()
    {
        await using var kit = new Kit();
        await kit.DeliverAsync(4_000);
        Directory.Delete(kit.At("Show"), recursive: true);
        await Until(async () => await kit.DoneAsync() == 0, "todos");
    }

    [Fact]
    public async Task Renamed_outside_keeps_counting()
    {
        await using var kit = new Kit();
        var target = await kit.DeliverAsync(3);
        Directory.Move(kit.At("Show", "lote"), kit.At("Show", "otro"));
        File.Move(kit.At("Show", "otro", "f0.bin"), kit.At("Show", "otro", "g0.bin"));
        await Task.Delay(1_500, Ct);
        Assert.Equal(3, await kit.DoneAsync());
        Assert.Equal(3, (await target.RefreshAsync()).Files);   // y es que se saben en su nombre nuevo
    }

    [Fact]
    public async Task What_the_app_does_is_not_taken_for_someone_elses()
    {
        await using var kit = new Kit();
        await kit.DeliverAsync(3);
        await kit.Explorer.ListAsync(kit.At("Show", "lote"));
        await kit.Explorer.RenameAsync(kit.At("Show", "lote", "f0.bin"), "g0.bin");
        await kit.Explorer.Delete([kit.At("Show", "lote", "f1.bin")]).Completion.WaitAsync(_timeout, Ct);
        await kit.Explorer.ListAsync(kit.Disk.Path);   // lo que dice el motor de esos dos cambios ya se apuntó
        kit.Told.Clear();
        await Task.Delay(1_200, Ct);
        // Windows avisa también de que la carpeta cambió de fecha: es una noticia de la de encima, no de lo que hay en ella.
        Assert.True(!kit.Told.Any(t => t.StartsWith("Show", StringComparison.Ordinal) && !(OperatingSystem.IsWindows() && t == "Show")), string.Join("|", kit.Told));
        Assert.Equal(2, await kit.DoneAsync());
        Assert.Equal("f2.bin:1000 g0.bin:1000", await kit.RememberedAsync(kit.At("Show", "lote")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_others_delete_goes_to_the_history_but_not_renames_nor_what_the_app_deletes(bool records)
    {
        await using var kit = new Kit(new ExplorerOptions { RecordOutsideDeletes = records },
            ("Mio/a.bin", 1_000), ("Mio/b.bin", 2_000), ("Mio/app.bin", 4_000), ("Mio/T1/x.bin", 500), ("Mio/T2/z.bin", 700), ("Mio/bin.bin", 300));
        await kit.DeliverAsync(3);
        foreach (var folder in new[] { "Mio", "Mio/T1", "Mio/T2" })
        {
            await kit.Explorer.ListAsync(kit.At(folder.Split('/')));
        }

        await kit.Explorer.Delete([kit.At("Mio", "app.bin"), kit.At("Show", "lote", "f2.bin")]).Completion.WaitAsync(_timeout, Ct);
        File.Delete(kit.At("Mio", "a.bin"));
        File.Move(kit.At("Mio", "b.bin"), kit.At("Mio", "b2.bin"));
        Directory.Delete(kit.At("Mio", "T1"), recursive: true);
        Directory.Move(kit.At("Mio", "T2"), kit.At("Mio", "T3"));
        Directory.CreateDirectory(kit.At(".Trashes"));
        File.Move(kit.At("Mio", "bin.bin"), kit.At(".Trashes", "bin.bin"));
        File.Move(kit.At("Show", "lote", "f1.bin"), kit.At(".Trashes", "f1.bin"));
        File.Delete(kit.At("Show", "lote", "f0.bin"));   // entregado: se anota siempre, y una sola vez

        var delivered = "Show/lote/f0.bin:1000 Show/lote/f1.bin:1000";
        var expected = records ? "Mio/T1/x.bin:500 Mio/a.bin:1000 Mio/bin.bin:300 " + delivered : delivered;
        await Until(() => Task.FromResult(kit.Outside(ReasonCode.DeletedOutside) == expected), "anotado");
        await Task.Delay(800, Ct);
        Assert.Equal(expected, kit.Outside(ReasonCode.DeletedOutside));
        Assert.Equal(0, await kit.DoneAsync());
        Assert.Equal(["f2.bin"], kit.Noted().Where(e => e.Event == HistoryEvent.Deleted && e.Code is null).Select(e => Path.GetFileName(e.Path)));
    }

    [Fact]
    public async Task What_others_copy_goes_to_the_history_when_it_stops_growing()
    {
        await using var kit = new Kit(null, ("Fotos/vieja.jpg", 3_000_000));
        for (var i = 0; i < 3; i++)
        {
            kit.Source.File($"Show/g{i}.bin", 2_000_000, seed: i);
        }

        await kit.DeliverAsync(3);
        await using (var stream = File.Create(kit.At("Fotos", "video.mp4")))
        {
            for (var i = 0; i < 4; i++)
            {
                stream.Write(new byte[1_000_000]);
                stream.Flush();
                await Task.Delay(400, Ct);
            }
        }

        File.WriteAllText(kit.At("Fotos", "mini.txt"), "x");
        File.Move(kit.At("Fotos", "vieja.jpg"), kit.At("Fotos", "renombrada.jpg"));
        kit.Disk.File("Pelis/Nueva/peli.mkv", 2_000_000);
        kit.Disk.File("Pelis/cancelada.mkv", 2_000_000);
        await Task.Delay(1_000, Ct);
        File.Delete(kit.At("Pelis", "cancelada.mkv"));

        const string expected = "Fotos/video.mp4:4000000 Pelis/Nueva/peli.mkv:2000000";
        await Until(() => Task.FromResult(kit.Outside(ReasonCode.CopiedOutside) == expected), "anotado");
        await Task.Delay(4_000, Ct);   // nada más llega tarde
        Assert.Equal(expected, kit.Outside(ReasonCode.CopiedOutside));
        Assert.DoesNotContain(kit.Noted(), e => e.Event == HistoryEvent.Deleted && !e.Path.Contains("cancelada"));
    }

    /// <summary>Si se pierden avisos se olvida todo el disco: hay que saber qué carpetas, para avisar a quien las enseña.</summary>
    [Fact]
    public async Task Forgetting_a_disk_says_which_folders_were_known()
    {
        await using var kit = new Kit(null, ("A/B/x.bin", 1));
        var (inside, memory) = (kit.At("A", "B"), new Devices.FolderMemory(kit.Disk.Path, 100));
        foreach (var folder in new[] { kit.Disk.Path, kit.At("A"), inside })
        {
            memory.End(memory.Begin(folder), new Devices.LocalDisk(kit.Disk.Path, new Devices.LocalEditor(kit.Disk.Path, kit.Engine.TreeAt(kit.Disk.Path)!), _ => null).List(folder));
        }

        Assert.Equal([kit.Disk.Path, kit.At("A"), inside], memory.Forget(kit.Disk.Path));
        Assert.False(memory.Knows(inside));
    }

    /// <summary>El disco se va mientras se observa y vuelve: se vuelve a observar.</summary>
    [Fact]
    public async Task A_disk_that_leaves_and_returns_is_watched_again()
    {
        await using var kit = new Kit();
        await kit.DeliverAsync(3);
        var away = kit.Disk.Path + "-fuera";
        TestDisk.MustBeTemporary(away);
        Directory.Move(kit.Disk.Path, away);
        try
        {
            await Until(async () => !(await kit.Engine.SnapshotAsync()).Targets.Single().IsConnected, "se fue");
        }
        finally { Directory.Move(away, kit.Disk.Path); }
        await Until(async () => (await kit.Engine.SnapshotAsync()).Targets.Single().IsConnected, "volvió");
        Assert.Equal(3, await kit.DoneAsync());
        await Task.Delay(1_000, Ct);
        File.Delete(kit.At("Show", "lote", "f0.bin"));
        await Until(async () => await kit.DoneAsync() == 2, "se entera otra vez");
    }

    /// <summary>Observar no puede frenar la copia.</summary>
    [Fact, Trait("Category", "Speed")]
    public async Task Copying_thousands_of_small_files_takes_the_same_watched_or_not()
    {
        async Task<TimeSpan> TimeAsync(bool watched)
        {
            await using var kit = new Kit(new ExplorerOptions { WatchOutside = watched });
            for (var i = 0; i < 6_000; i++)
            {
                kit.Source.File($"Show/{i / 100}/{i}.bin", 4_000);
            }

            var target = await kit.Engine.AddTargetAsync(kit.Disk.Path);
            await kit.Explorer.ListAsync(kit.Disk.Path);
            await Task.Delay(500, Ct);
            var clock = Stopwatch.StartNew();
            await kit.Engine.Copy([Path.Combine(kit.Source.Path, "Show")], [target]).Completion.WaitAsync(TimeSpan.FromSeconds(60), Ct);
            return clock.Elapsed;
        }
        var (alone, watched) = (TimeSpan.MaxValue, TimeSpan.MaxValue);
        for (var i = 0; i < 2; i++)
        {
            (alone, watched) = (Min(alone, await TimeAsync(false)), Min(watched, await TimeAsync(true)));
        }

        output.WriteLine($"sin observar {alone.TotalMilliseconds:0} ms, observando {watched.TotalMilliseconds:0} ms");
        Assert.True(watched < alone * 1.2 + TimeSpan.FromMilliseconds(100), $"sin observar {alone}, observando {watched}");

        static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;
    }
}
