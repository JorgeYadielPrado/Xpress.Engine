using System.Collections.Concurrent;
using System.Diagnostics;
using Xpress.Engine.Copy.Tests;
using Xpress.Engine.Index.Names;
using Xpress.Engine.Index.Reading;

namespace Xpress.Engine.Index.Tests;

/// <summary>El índice sobre carpetas de verdad: leer, buscar, enterarse de los cambios, irse y volver.</summary>
public sealed class IndexTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly TimeSpan _limit = TimeSpan.FromSeconds(20);

    /// <summary>Un disco de mentira (una carpeta) y el índice.</summary>
    private sealed class Kit : IAsyncDisposable
    {
        private readonly TempDir _data = new("index");

        public Kit(IFolderReader? reader = null, Func<IndexOptions, IndexOptions>? change = null)
        {
            var options = new IndexOptions { Folder = _data.Path, LookEvery = TimeSpan.FromMilliseconds(100), UpdateEvery = TimeSpan.FromMilliseconds(50) };
            Options = change?.Invoke(options) ?? options;
            Reader = reader ?? IFolderReader.ForThisSystem;
            Index = new DiskIndex(Options, Reader);
        }

        public IndexOptions Options { get; }
        public IFolderReader Reader { get; }
        public TempDir Disk { get; } = new("disk");
        public DiskIndex Index { get; private set; }

        public PlaceInfo Place => Assert.Single(Index.Places);

        public async Task<Guid> AddAsync(string? path = null)
        {
            var added = await Index.AddAsync(path ?? Disk.Path, Ct);
            Assert.Equal(AddOutcome.Added, added.Outcome);
            await UntilAsync(() => Index.Places.Single(p => p.Id == added.Place!.Id).State == PlaceState.Ready);
            return added.Place!.Id;
        }

        public string[] Names(string text) => Names(new IndexQuery(text));

        public string[] Names(IndexQuery query) => [.. Index.Search(query).Entries.Select(e => e.Name)];

        public async Task ReopenAsync()
        {
            await Index.DisposeAsync();
            Index = new DiskIndex(Options, Reader);
        }

        public async ValueTask DisposeAsync()
        {
            await Index.DisposeAsync();
            Disk.Dispose();
            _data.Dispose();
        }
    }

    private static async Task UntilAsync(Func<bool> happens)
    {
        var watch = Stopwatch.StartNew();
        while (!happens())
        {
            Assert.True(watch.Elapsed < _limit, "No pasó a tiempo");
            await Task.Delay(20, Ct);
        }
    }

    [Fact]
    public async Task Spare_ram_is_returned_after_reading_and_asked_again_if_it_could_not()
    {
        var asked = 0;
        await using var kit = new Kit(change: o => o with { ReturnRam = () => Task.FromResult(Interlocked.Increment(ref asked) == 2) });
        await kit.AddAsync();
        await UntilAsync(() => Volatile.Read(ref asked) == 2);
        await Task.Delay(400, Ct);
        Assert.Equal(2, asked);
    }

    [Fact]
    public async Task Wildcards_choose_by_how_a_name_starts_or_ends()
    {
        await using var kit = new Kit();
        kit.Disk.File("Dark/Dark 1.MP4", 1);
        kit.Disk.File("Dark/Dark 2.mp4.txt", 2);
        kit.Disk.File("Lost 1.mp4", 3);
        await kit.AddAsync();

        Assert.Equal(["Dark 1.MP4", "Lost 1.mp4"], kit.Names("*.mp4").Order());
        Assert.Equal(["Dark 1.MP4"], kit.Names("dark *.mp4"));
        Assert.Equal(["Lost 1.mp4"], kit.Names("lo*"));
        Assert.Equal(4, kit.Names("*").Length);
        Assert.Empty(kit.Names("mp4*"));
    }

    [Fact]
    public async Task What_is_on_a_disk_is_found_without_accents_and_in_any_order()
    {
        await using var kit = new Kit();
        kit.Disk.File("Películas/Acción/El Último Día.mkv", 10);
        kit.Disk.File("Música/dia.mp3", 5);
        await kit.AddAsync();

        Assert.Equal(["El Último Día.mkv"], kit.Names("dia ultimo"));
        Assert.Equal(["dia.mp3", "El Último Día.mkv"], kit.Names("DÍA"));   // el que se llama así, primero
        var found = Assert.Single(kit.Index.Search(new IndexQuery("ultimo")).Entries);
        Assert.Equal((EntryKind.Video, 10L), (found.Kind, found.Length));
        var copy = Assert.Single(found.Copies);
        Assert.True(copy.IsConnected);
        Assert.True(File.Exists(copy.Path));
        Assert.Equal((2, 3, 15L), (kit.Place.Files, kit.Place.Folders, kit.Place.Bytes));
    }

    [Fact]
    public async Task A_word_can_be_in_its_folder_but_one_must_be_in_the_name_unless_asked()
    {
        await using var kit = new Kit();
        kit.Disk.File("Dark/Temporada 1/1x01.mkv", 1);
        kit.Disk.File("Friends/Temporada 1/1x01.mkv", 2);
        await kit.AddAsync();

        Assert.EndsWith(Path.Combine("Dark", "Temporada 1", "1x01.mkv"), Assert.Single(Assert.Single(kit.Index.Search(new IndexQuery("dark 1x01")).Entries).Copies).Path);
        Assert.Equal(["Dark"], kit.Names("dark"));
        Assert.Equal(["1x01.mkv", "Dark", "Temporada 1"], kit.Names(new IndexQuery("dark") { InPath = true }).Order(StringComparer.Ordinal));
        Assert.Empty(kit.Names("dark friends"));
        Assert.Empty(kit.Names("  "));
    }

    [Fact]
    public async Task Best_first_then_folders_then_natural_order()
    {
        await using var kit = new Kit();
        foreach (var name in new[] { "Rocky.mkv", "Rocky 10.mkv", "Rocky 2.mkv", "El rocky.mkv", "aerocky.mkv" })
        {
            kit.Disk.File(name, 1);
        }

        Directory.CreateDirectory(Path.Combine(kit.Disk.Path, "Rocky todas"));
        await kit.AddAsync();

        Assert.Equal(["Rocky.mkv", "Rocky todas", "Rocky 2.mkv", "Rocky 10.mkv", "El rocky.mkv", "aerocky.mkv"], kit.Names("rocky"));
        Assert.Equal(["Rocky.mkv", "Rocky todas"], kit.Names(new IndexQuery("rocky") { Limit = 2 }));
        Assert.Equal(6, kit.Index.Search(new IndexQuery("rocky") { Limit = 2 }).Total);
    }

    [Fact]
    public async Task Filters_and_other_orders()
    {
        await using var kit = new Kit();
        kit.Disk.File("a uno.mkv", 300);
        kit.Disk.File("a dos.mkv", 100);
        kit.Disk.File("a tres.mp3", 200);
        Directory.CreateDirectory(Path.Combine(kit.Disk.Path, "a carpeta"));
        await kit.AddAsync();

        Assert.Equal(["a uno.mkv", "a tres.mp3", "a dos.mkv"], kit.Names(new IndexQuery("a") { MinLength = 1, Order = FoundOrder.Length, Descending = true }));
        Assert.Equal(["a dos.mkv", "a uno.mkv"], kit.Names(new IndexQuery("a") { Kind = EntryKind.Video }));
        Assert.Equal(["a carpeta"], kit.Names(new IndexQuery("a") { Kind = EntryKind.Folder }));
        Assert.Equal(["a tres.mp3"], kit.Names(new IndexQuery("a") { MinLength = 150, MaxLength = 250 }));
        Assert.Empty(kit.Names(new IndexQuery("a") { Place = Guid.NewGuid() }));
    }

    [Fact]
    public async Task The_same_file_on_two_disks_is_one_with_two_copies()
    {
        await using var kit = new Kit();
        using var other = new TempDir("other");
        kit.Disk.File("Peli.mkv", 50);
        other.File("Copia/peli.mkv", 50);
        other.File("Otra/Peli.mkv", 51);
        await kit.AddAsync();
        await kit.AddAsync(other.Path);

        var found = kit.Index.Search(new IndexQuery("peli"));
        Assert.Equal(3, found.Total);
        Assert.Equal([2, 1], found.Entries.Select(e => e.Copies.Count).OrderDescending());
    }

    [Fact]
    public async Task What_changes_on_the_disk_changes_in_the_index()
    {
        await using var kit = new Kit();
        kit.Disk.File("Series/Dark/1x01.mkv", 10);
        kit.Disk.File("borrar.txt", 1);
        await kit.AddAsync();

        kit.Disk.File("Series/Dark/1x02 ñ.mkv", 20);
        kit.Disk.File("Nueva/Muy/Dentro/tesoro.mkv", 5);
        File.Delete(Path.Combine(kit.Disk.Path, "borrar.txt"));
        await UntilAsync(() => kit.Names("1x02").Length == 1 && kit.Names("tesoro").Length == 1 && kit.Names("borrar").Length == 0);

        Directory.Move(Path.Combine(kit.Disk.Path, "Series"), Path.Combine(kit.Disk.Path, "Mis series"));
        await UntilAsync(() => kit.Index.Search(new IndexQuery("1x01")).Entries is [{ Copies: [var copy] }] && copy.Path.Contains("Mis series", StringComparison.Ordinal));
        kit.Disk.File("Mis series/Dark/1x01.mkv", 99);
        await UntilAsync(() => kit.Index.Search(new IndexQuery("1x01")).Entries is [{ Length: 99 }]);

        Directory.Delete(Path.Combine(kit.Disk.Path, "Mis series"), recursive: true);
        await UntilAsync(() => kit.Names("dark").Length == 0 && kit.Names("1x0").Length == 0);
        Assert.Equal((1, 3), (kit.Place.Files, kit.Place.Folders));
    }

    [Fact]
    public async Task Hidden_and_system_things_are_not_there()
    {
        await using var kit = new Kit();
        kit.Disk.Hidden(".oculta/secreto.txt", 1);
        kit.Disk.File("System Volume Information/secreto.txt", 1);
        kit.Disk.File("$RECYCLE.BIN/secreto.txt", 1);
        kit.Disk.File("secreto.mkv.xpart", 1);
        kit.Disk.File("secreto.mkv", 1);
        await kit.AddAsync();
        Assert.Equal(["secreto.mkv"], kit.Names("secreto"));
    }

    [Fact]
    public async Task A_link_to_a_folder_is_not_entered()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Crear enlaces pide permisos en Windows");
        }

        await using var kit = new Kit();
        kit.Disk.File("Real/peli.mkv", 1);
        Directory.CreateSymbolicLink(Path.Combine(kit.Disk.Path, "Real", "vuelta"), kit.Disk.Path);
        await kit.AddAsync();
        Assert.Equal(1, kit.Index.Search(new IndexQuery("peli")).Total);
    }

    /// <summary>Desenchufado se sigue buscando en él; al volver, se pone al día.</summary>
    [Fact]
    public async Task A_disk_that_leaves_is_still_searched_and_comes_back()
    {
        await using var kit = new Kit();
        kit.Disk.File("peli.mkv", 1);
        await kit.AddAsync();

        var away = kit.Disk.Path + "-fuera";
        Directory.Move(kit.Disk.Path, away);
        await UntilAsync(() => kit.Place.State == PlaceState.Away);
        Assert.False(Assert.Single(Assert.Single(kit.Index.Search(new IndexQuery("peli")).Entries).Copies).IsConnected);

        File.WriteAllText(Path.Combine(away, "otra peli.mkv"), "x");
        Directory.Move(away, kit.Disk.Path);
        await UntilAsync(() => kit.Place.State == PlaceState.Ready && kit.Names("peli").Length == 2);
    }

    [Fact]
    public async Task What_changed_is_saved_when_the_disk_leaves()
    {
        await using var kit = new Kit();
        await kit.AddAsync();
        kit.Disk.File("peli.mkv", 1);
        await UntilAsync(() => kit.Names("peli").Length == 1);
        Directory.Delete(kit.Disk.Path, recursive: true);
        await UntilAsync(() => kit.Place.State == PlaceState.Away);

        await using var after = new DiskIndex(kit.Options, kit.Reader);   // como si se hubiera ido la luz: el otro no se cerró
        await UntilAsync(() => after.Search(new IndexQuery("peli")).Entries.Count == 1);
    }

    [Fact]
    public async Task After_a_restart_it_searches_at_once_even_unplugged()
    {
        await using var kit = new Kit();
        kit.Disk.File("Serie/peli.mkv", 1);
        var id = await kit.AddAsync();
        await kit.Index.DisposeAsync();
        Directory.Delete(kit.Disk.Path, recursive: true);
        await kit.ReopenAsync();

        await UntilAsync(() => kit.Place.State == PlaceState.Away);
        Assert.Equal(["peli.mkv"], kit.Names("peli"));
        Assert.Equal((id, 1), (kit.Place.Id, kit.Place.Files));
        Assert.NotNull(kit.Place.ReadAt);
    }

    [Fact]
    public async Task A_place_is_not_added_twice_nor_one_inside_another()
    {
        await using var kit = new Kit();
        kit.Disk.File("Dentro/a.txt", 1);
        var id = await kit.AddAsync();
        foreach (var path in new[] { kit.Disk.Path, Path.Combine(kit.Disk.Path, "Dentro"), Path.GetDirectoryName(kit.Disk.Path)! })
        {
            var added = await kit.Index.AddAsync(path, Ct);
            Assert.Equal((AddOutcome.Overlaps, id), (added.Outcome, added.Place!.Id));
        }
        Assert.Equal(AddOutcome.NotFound, (await kit.Index.AddAsync(Path.Combine(kit.Disk.Path, "nada"), Ct)).Outcome);
    }

    [Fact]
    public async Task A_removed_place_is_forgotten()
    {
        await using var kit = new Kit();
        kit.Disk.File("peli.mkv", 1);
        var id = await kit.AddAsync();
        Assert.True(await kit.Index.RemoveAsync(id));
        Assert.False(await kit.Index.RemoveAsync(id));
        Assert.False(kit.Index.Refresh(id));
        Assert.Empty(kit.Names("peli"));
        Assert.Empty(Directory.GetFiles(kit.Options.Folder, "*.names"));
        await kit.ReopenAsync();
        Assert.Empty(kit.Index.Places);
    }

    /// <summary>Un disco que no contesta no impide leer otro, buscar ni cerrar.</summary>
    [Fact]
    public async Task A_hung_disk_only_stops_itself()
    {
        using var never = new ManualResetEventSlim();
        try
        {
            await using var kit = new Kit(new OddReader((path, _) => { if (path.EndsWith("colgada", StringComparison.Ordinal)) { never.Wait(); } }));
            kit.Disk.File("a la vista.mkv", 1);
            kit.Disk.File("colgada/a.txt", 1);
            using var other = new TempDir("other");
            other.File("otro.mkv", 1);
            // Las dos carpetas están en el mismo disco de verdad: la segunda espera su turno, así que se añade la primera.
            await kit.AddAsync(other.Path);
            await kit.Index.AddAsync(kit.Disk.Path, Ct);
            await UntilAsync(() => kit.Names("vista").Length == 1);   // se busca en lo que va leído
            Assert.Equal(["otro.mkv"], kit.Names("otro"));
            other.File("nuevo.mkv", 1);
            await UntilAsync(() => kit.Names("nuevo").Length == 1);
            var watch = Stopwatch.StartNew();
            await kit.Index.DisposeAsync();
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5));
        }
        finally { never.Set(); }
    }

    [Fact]
    public async Task A_folder_that_cannot_be_read_does_not_stop_the_rest()
    {
        await using var kit = new Kit(new OddReader((path, times) =>
        {
            if (path.EndsWith("prohibida", StringComparison.Ordinal))
            {
                throw new UnauthorizedAccessException();
            }

            if (path.EndsWith("rara", StringComparison.Ordinal))
            {
                throw new InvalidOperationException();
            }
        }));
        kit.Disk.File("prohibida/a.txt", 1);
        kit.Disk.File("rara/a.txt", 1);
        kit.Disk.File("buena/a.txt", 1);
        await kit.AddAsync();
        Assert.Equal(1, kit.Index.Search(new IndexQuery("a.txt")).Total);
    }

    /// <summary>Si la primera lectura falla entera, se intenta otra vez.</summary>
    [Fact]
    public async Task A_failed_reading_is_tried_again()
    {
        await using var kit = new Kit(new OddReader((_, times) => { if (times == 1) { throw new IOException(); } }));
        kit.Disk.File("peli.mkv", 1);
        await kit.AddAsync();
        Assert.Equal(["peli.mkv"], kit.Names("peli"));
    }

    [Fact]
    public async Task While_the_disk_is_busy_nothing_is_read()
    {
        var quiet = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var kit = new Kit(change: o => o with { WaitQuiet = (_, cancel) => quiet.Task.WaitAsync(cancel) });
        kit.Disk.File("peli.mkv", 1);
        await kit.Index.AddAsync(kit.Disk.Path, Ct);
        await Task.Delay(400, Ct);
        Assert.Equal((PlaceState.Reading, 0), (kit.Place.State, kit.Place.Files));
        quiet.SetResult();
        await UntilAsync(() => kit.Names("peli").Length == 1);
    }

    /// <summary>Lee de verdad, después de lo que diga la prueba; le dice cuántas veces van con esa carpeta.</summary>
    private sealed class OddReader(Action<string, int> before) : IFolderReader
    {
        private readonly FolderReader _real = new();
        private readonly ConcurrentDictionary<string, int> _times = new();

        public void Read(string folder, NameBatch found)
        {
            before(folder, _times.AddOrUpdate(folder, 1, (_, times) => times + 1));
            _real.Read(folder, found);
        }
    }

    [Fact]
    public async Task A_disk_that_comes_back_with_another_letter_is_found()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Solo Windows tiene letras.");
        var used = DriveInfo.GetDrives().Select(d => char.ToUpperInvariant(d.Name[0])).ToHashSet();
        var free = Enumerable.Range('F', 21).Select(c => (char)c).Where(c => !used.Contains(c)).Take(2).ToArray();
        await using var kit = new Kit();
        kit.Disk.File("cine/Dune.mkv", 1);
        try
        {
            Subst($"{free[0]}: \"{kit.Disk.Path}\"");
            await kit.AddAsync($@"{free[0]}:\cine");
            Subst($"{free[0]}: /d");
            await UntilAsync(() => kit.Place.State == PlaceState.Away);

            Subst($"{free[1]}: \"{kit.Disk.Path}\"");
            await UntilAsync(() => kit.Place.State == PlaceState.Ready);
            Assert.Equal($@"{free[1]}:\cine", kit.Place.Path);
            Assert.Equal(["Dune.mkv"], kit.Names("dune"));
        }
        finally
        {
            Subst($"{free[1]}: /d");
        }

        static void Subst(string what)
        {
            using var done = Process.Start(new ProcessStartInfo("subst", what) { CreateNoWindow = true })!;
            done.WaitForExit();
        }
    }
}
