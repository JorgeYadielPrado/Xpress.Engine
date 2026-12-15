namespace Xpress.Engine.Copy.Tests;

/// <summary>Explorar un destino: estados de cada fichero y las operaciones del explorador.</summary>
public sealed class ExplorerTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Show(TempDir src)
    {
        src.File("Show/e1.bin", 50_000, seed: 1);
        src.File("Show/e2.bin", 50_000, seed: 2);
        src.File("Show/e10.bin", 50_000, seed: 3);
        return Path.Combine(src.Path, "Show");
    }

    [Fact]
    public async Task Browse_shows_delivered_files_and_untouched_ones_in_natural_order()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = Show(src);
        dst.File("Show/viejo.bin", 1_000, seed: 9);
        dst.File("Otra/x.bin", 1_000, seed: 8);
        await using var engine = CopyEngine.Create();
        var target = engine.AddTarget(dst.Path);
        await engine.Copy([show], [target], new CopyOptions { Structure = Structure.KeepFolder }).Completion.WaitAsync(Timeout, Ct);

        var root = target.Explorer.Browse();
        Assert.Equal("", root.Folder);
        Assert.Equal(["Otra", "Show"], root.Entries.Select(e => e.Name));
        Assert.All(root.Entries, e => Assert.True(e.IsFolder));
        Assert.True(root.Free > 0);

        var folder = target.Explorer.Browse("Show");
        Assert.Equal(["e1.bin", "e2.bin", "e10.bin", "viejo.bin"], folder.Entries.Select(e => e.Name));
        Assert.All(folder.Entries.Take(3), e => Assert.Equal(EntryState.Delivered, e.State));
        Assert.Equal(EntryState.None, folder.Entries[3].State);
        Assert.Equal(Path.Combine("Show", "e1.bin"), folder.Entries[0].Path);
    }

    [Fact]
    public async Task Queued_files_show_before_they_exist_and_their_folder_counts_them()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = Show(src);
        await using var engine = CopyEngine.Create();
        var target = engine.AddTarget(dst.Path);
        target.Pause();
        var job = engine.Copy([show], [target], new CopyOptions { Structure = Structure.KeepFolder });
        await job.WhenPlanned.WaitAsync(Timeout, Ct);

        var root = target.Explorer.Browse();
        var folder = Assert.Single(root.Entries);
        Assert.Equal("Show", folder.Name);
        Assert.Equal(3, folder.Pending);
        Assert.All(target.Explorer.Browse("Show").Entries, e => Assert.Equal(EntryState.Queued, e.State));

        // Lo que espera turno no se borra ni se renombra.
        var refused = Assert.Throws<InvalidOperationException>(() => target.Explorer.Delete(["Show"], cancellationToken: TestContext.Current.CancellationToken));
        Assert.Contains("cancel it first", refused.Message);   // por defecto, en inglés
        Assert.Throws<InvalidOperationException>(() => target.Explorer.Rename("Show", "Otro"));

        target.Resume();
        await job.Completion.WaitAsync(Timeout, Ct);
        Assert.All(target.Explorer.Browse("Show").Entries, e => Assert.Equal(EntryState.Delivered, e.State));
    }

    [Fact]
    public async Task An_orphan_partial_is_listed_as_partial()
    {
        using var dst = new TempDir("dst");
        dst.File("a.mkv.xpart", 1_000, seed: 1);
        await using var engine = CopyEngine.Create();
        var target = engine.AddTarget(dst.Path);

        var entry = Assert.Single(target.Explorer.Browse().Entries);
        Assert.Equal(EntryState.Partial, entry.State);
    }

    [Fact]
    public async Task Paths_outside_the_device_and_the_root_are_refused()
    {
        using var dst = new TempDir("dst");
        dst.File("a.bin", 1_000);
        await using var engine = CopyEngine.Create();
        var target = engine.AddTarget(dst.Path);

        Assert.Throws<ArgumentException>(() => target.Explorer.Browse(".."));
        Assert.Throws<ArgumentException>(() => target.Explorer.Browse(Path.GetTempPath()));
        Assert.Throws<ArgumentException>(() => target.Explorer.Delete([Path.Combine("..", "x")], cancellationToken: TestContext.Current.CancellationToken));
        Assert.Throws<InvalidOperationException>(() => target.Explorer.Delete([""], cancellationToken: TestContext.Current.CancellationToken));
        Assert.Throws<InvalidOperationException>(() => target.Explorer.Rename("", "x"));
        Assert.Throws<ArgumentException>(() => target.Explorer.CreateFolder("", "a/b"));
        Assert.Throws<ArgumentException>(() => target.Explorer.Rename("a.bin", ".."));
        Assert.True(File.Exists(Path.Combine(dst.Path, "a.bin")));
    }

    /// <summary>Lo que recibe el progreso, en el mismo hilo (Progress&lt;T&gt; lo mandaría a otro).</summary>
    private sealed class Collect : IProgress<DeleteProgress>
    {
        public List<DeleteProgress> Seen { get; } = [];
        public void Report(DeleteProgress value) => Seen.Add(value);
    }

    [Fact]
    public async Task Deleting_reports_progress_file_by_file_with_the_total_first()
    {
        using var dst = new TempDir("dst");
        dst.File("Show/e1.bin", 1_000, seed: 1);
        dst.File("Show/Sub/e2.bin", 2_000, seed: 2);
        dst.File("suelto.bin", 3_000, seed: 3);
        await using var engine = CopyEngine.Create();
        var target = engine.AddTarget(dst.Path);

        var progress = new Collect();
        var result = target.Explorer.Delete(["Show", "suelto.bin", "no-esta.bin"], progress, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(3, result.Files);
        // Lo que ya no está no es un fallo: borrarlo era quitarlo, y ya no está.
        Assert.Empty(result.Failed);
        Assert.Equal(new DeleteProgress(0, 4, 0), progress.Seen[0]);
        Assert.Equal(new DeleteProgress(4, 4, 6_000), progress.Seen[^1]);
        Assert.Equal([0, 1, 2, 3, 4], progress.Seen.Select(p => p.Files));
    }

    [Fact]
    public async Task A_file_that_vanishes_while_deleting_is_not_a_failure()
    {
        using var dst = new TempDir("dst");
        dst.File("Show/e1.mp4", 1_000, seed: 1);
        dst.File("Show/._e1.mp4", 100, seed: 2);
        var io = new FakeEngineIo();
        await using var engine = CopyEngine.Create(null, new EngineServices { Io = io });
        var target = engine.AddTarget(dst.Path);
        // Como macOS en FAT/exFAT: al borrar «e1.mp4» desaparece con él «._e1.mp4».
        // Sea cual sea el primero que se borra, el otro desaparece con él.
        var both = new[] { Path.Combine(dst.Path, "Show", "e1.mp4"), Path.Combine(dst.Path, "Show", "._e1.mp4") };
        var first = true;
        io.OnDelete = file =>
        {
            if (!first) return;
            first = false;
            File.Delete(both.Single(f => f != file));
        };

        var result = target.Explorer.Delete(["Show"], cancellationToken: TestContext.Current.CancellationToken);

        Assert.Empty(result.Failed);
        Assert.False(Directory.Exists(Path.Combine(dst.Path, "Show")));
    }

    [Fact]
    public async Task Deleting_updates_the_device_stats_and_a_new_drop_counts_once()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = Show(src);
        await using var engine = CopyEngine.Create();
        await using var log = await EventLog.StartAsync(engine);
        var target = engine.AddTarget(dst.Path);
        var options = new CopyOptions { Structure = Structure.KeepFolder };
        await engine.Copy([show], [target], options).Completion.WaitAsync(Timeout, Ct);

        var result = target.Explorer.Delete([Path.Combine("Show", "e1.bin")], cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(1, result.Files);
        Assert.Equal(50_000, result.Bytes);
        Assert.Empty(result.Failed);
        // Lo borrado deja de contar: 2 ficheros y 100 000 bytes, no 3 y 150 000.
        Assert.Equal(2, target.GetDelivered().Count);
        Assert.DoesNotContain(target.WorkList.GetItems(), w => w.Path.EndsWith("e1.bin"));
        var stats = engine.GetSnapshot().Targets.Single();
        Assert.Equal((2, 100_000L), (stats.FilesDone, stats.BytesDone));
        Assert.Equal((2, 100_000L), (stats.FilesTotal, stats.BytesTotal));
        await log.WaitForAsync(e => e is FileDeleted { Path: var p } && p.EndsWith("e1.bin"));

        var again = await engine.Copy([show], [target], options).Completion.WaitAsync(Timeout, Ct);
        Assert.Equal(1, again.Completed);
        Assert.True(File.Exists(Path.Combine(dst.Path, "Show", "e1.bin")));
        var t = engine.GetSnapshot().Targets.Single();
        Assert.Equal((3, 150_000L), (t.FilesDone, t.BytesDone));
        Assert.Equal((3, 150_000L), (t.FilesTotal, t.BytesTotal));
        Assert.Equal(1, t.FilesRecopied);                       // ya se entregó en la sesión: no se cobra otra vez

        var folder = target.Explorer.Delete(["Show"], cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(3, folder.Files);
        Assert.False(Directory.Exists(Path.Combine(dst.Path, "Show")));
        Assert.Empty(target.WorkList.GetItems());
        Assert.Empty(target.GetDelivered());
    }

    [Fact]
    public async Task Renaming_keeps_the_delivery_under_the_new_path_and_create_folder_works()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = Show(src);
        await using var engine = CopyEngine.Create();
        var target = engine.AddTarget(dst.Path);
        await engine.Copy([show], [target], new CopyOptions { Structure = Structure.KeepFolder }).Completion.WaitAsync(Timeout, Ct);

        Assert.Equal("Serie", target.Explorer.Rename("Show", "Serie"));
        Assert.All(target.GetDelivered(), d => Assert.StartsWith("Serie" + Path.DirectorySeparatorChar, d.RelativePath));
        Assert.All(target.Explorer.Browse("Serie").Entries, e => Assert.Equal(EntryState.Delivered, e.State));

        Assert.Equal(Path.Combine("Serie", "Temporada 1"), target.Explorer.CreateFolder("Serie", "Temporada 1"));
        Assert.True(Directory.Exists(Path.Combine(dst.Path, "Serie", "Temporada 1")));
        Assert.Throws<IOException>(() => target.Explorer.CreateFolder("Serie", "Temporada 1"));
        Assert.Throws<IOException>(() => target.Explorer.Rename(Path.Combine("Serie", "e1.bin"), "e2.bin"));
    }

    [Fact]
    public async Task Dropping_inside_a_folder_puts_a_file_loose_and_a_folder_with_its_content()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = Show(src);
        await using var engine = CopyEngine.Create();
        var target = engine.AddTarget(dst.Path);
        var into = new CopyOptions { Structure = Structure.Inside(Path.Combine("Serie", "T2")) };

        await engine.Copy([Path.Combine(show, "e1.bin"), show], [target], into).Completion.WaitAsync(Timeout, Ct);

        Assert.True(File.Exists(Path.Combine(dst.Path, "Serie", "T2", "e1.bin")));
        Assert.True(File.Exists(Path.Combine(dst.Path, "Serie", "T2", "Show", "e10.bin")));
        Assert.False(Directory.Exists(Path.Combine(dst.Path, "Serie", "T2", "Show", "Show")));
    }

    [Fact]
    public async Task Dropping_on_the_root_works_like_an_explorer()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = Show(src);
        await using var engine = CopyEngine.Create();
        var target = engine.AddTarget(dst.Path);
        var root = new CopyOptions { Structure = Structure.Inside("") };

        await engine.Copy([Path.Combine(show, "e1.bin"), show], [target], root).Completion.WaitAsync(Timeout, Ct);

        Assert.True(File.Exists(Path.Combine(dst.Path, "e1.bin")));              // fichero: suelto
        Assert.True(File.Exists(Path.Combine(dst.Path, "Show", "e10.bin")));     // carpeta: con lo suyo
    }

    [Fact]
    public async Task A_configured_structure_can_be_applied_inside_a_folder()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = Show(src);
        await using var engine = CopyEngine.Create();
        var target = engine.AddTarget(dst.Path);
        var within = new CopyOptions { Structure = Structure.Custom("Xpress").Within(Path.Combine("Serie", "T2")) };

        await engine.Copy([show], [target], within).Completion.WaitAsync(Timeout, Ct);

        Assert.True(File.Exists(Path.Combine(dst.Path, "Serie", "T2", "Xpress", "Show", "e1.bin")));
        Assert.Throws<ArgumentException>(() => Structure.KeepFolder.Within(".."));
        Assert.Equal(Structure.KeepFolder, Structure.KeepFolder.Within(""));
    }

    [Fact]
    public async Task Search_finds_by_words_without_case_or_accents_inside_the_folder()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = Show(src);
        dst.File("Películas/Acción/La_Película.Final.mkv", 1_000, seed: 1);
        dst.File("Películas/otra.mkv", 1_000, seed: 2);
        dst.File("Música/película.mp3", 1_000, seed: 3);
        await using var engine = CopyEngine.Create();
        var target = engine.AddTarget(dst.Path);
        await engine.Copy([show], [target], new CopyOptions { Structure = Structure.KeepFolder }).Completion.WaitAsync(Timeout, Ct);

        var all = target.Explorer.Search("PELICULA", cancellationToken: Ct);
        Assert.Equal([Path.Combine("Música", "película.mp3"), "Películas", Path.Combine("Películas", "Acción", "La_Película.Final.mkv")],
            all.Entries.Select(e => e.Path));
        Assert.False(all.Truncated);
        Assert.True(all.Entries[1].IsFolder);

        var words = target.Explorer.Search("final pelicula", "Películas", cancellationToken: Ct);
        Assert.Equal("La_Película.Final.mkv", Assert.Single(words.Entries).Name);

        var delivered = target.Explorer.Search("e1", cancellationToken: Ct);
        Assert.Equal(["e1.bin", "e10.bin"], delivered.Entries.Select(e => e.Name));
        Assert.All(delivered.Entries, e => Assert.Equal(EntryState.Delivered, e.State));

        var limited = target.Explorer.Search("e", limit: 2, cancellationToken: Ct);
        Assert.Equal(2, limited.Entries.Count);
        Assert.True(limited.Truncated);

        Assert.Throws<ArgumentException>(() => target.Explorer.Search("  ", cancellationToken: Ct));
        Assert.Throws<ArgumentException>(() => target.Explorer.Search("x", "..", cancellationToken: Ct));
    }

    [Fact]
    public async Task Search_finds_queued_files_that_are_not_on_disk_yet()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = Show(src);
        await using var engine = CopyEngine.Create();
        var target = engine.AddTarget(dst.Path);
        target.Pause();
        var job = engine.Copy([show], [target], new CopyOptions { Structure = Structure.KeepFolder });
        await job.WhenPlanned.WaitAsync(Timeout, Ct);

        var found = target.Explorer.Search("e2", cancellationToken: Ct);
        var entry = Assert.Single(found.Entries);
        Assert.Equal(Path.Combine("Show", "e2.bin"), entry.Path);
        Assert.Equal(EntryState.Queued, entry.State);

        target.Resume();
        await job.Completion.WaitAsync(Timeout, Ct);
    }

    [Fact]
    public async Task Watching_a_folder_counts_outside_changes_but_not_partials()
    {
        using var dst = new TempDir("dst");
        dst.File("Show/a.bin", 1_000, seed: 1);
        await using var engine = CopyEngine.Create();
        var target = engine.AddTarget(dst.Path);
        using var watch = target.Explorer.Watch("Show");
        Assert.Equal("Show", watch.Folder);
        Assert.True(watch.IsWatching);

        async Task<long> Changes(Action change)
        {
            var before = watch.Version;
            change();
            var until = DateTime.UtcNow.AddSeconds(10);
            while (watch.Version == before && DateTime.UtcNow < until) await Task.Delay(50, Ct);
            return watch.Version - before;
        }
        var show = Path.Combine(dst.Path, "Show");
        Assert.True(await Changes(() => File.WriteAllText(Path.Combine(show, "b.bin"), "x")) > 0);
        Assert.True(await Changes(() => File.Move(Path.Combine(show, "b.bin"), Path.Combine(show, "c.bin"))) > 0);
        Assert.True(await Changes(() => File.Delete(Path.Combine(show, "a.bin"))) > 0);
        Assert.True(await Changes(() => Directory.CreateDirectory(Path.Combine(show, "Sub"))) > 0);

        // Un .xpart (el progreso lo da el engine) no cuenta. Se espera a que se calme antes.
        await Task.Delay(1500, Ct);
        var quiet = watch.Version;
        File.WriteAllText(Path.Combine(show, "d.mkv.xpart"), "x");
        await Task.Delay(1500, Ct);
        Assert.Equal(quiet, watch.Version);

        Assert.Throws<DirectoryNotFoundException>(() => target.Explorer.Watch("NoExiste"));
        Assert.Throws<ArgumentException>(() => target.Explorer.Watch(".."));
        watch.Dispose();
        Assert.False(watch.IsWatching);
    }

    [Fact]
    public async Task Watching_can_be_turned_off_for_the_whole_engine()
    {
        using var dst = new TempDir("dst");
        dst.File("Show/a.bin", 1_000, seed: 1);
        await using var engine = CopyEngine.Create(new EngineOptions { Explorer = new() { WatchFolders = false } });
        var target = engine.AddTarget(dst.Path);
        using var watch = target.Explorer.Watch("Show");
        Assert.False(watch.IsWatching);
        File.WriteAllText(Path.Combine(dst.Path, "Show", "b.bin"), "x");
        await Task.Delay(500, Ct);
        Assert.Equal(0, watch.Version);
    }

    [Fact]
    public async Task By_default_only_the_root_folder_is_indexed()
    {
        using var dst = new TempDir("dst");
        dst.File("Fotos/2024/viaje.jpg", 1_500, seed: 1);
        dst.File("Musica/tema.mp3", 800, seed: 2);
        await using var engine = CopyEngine.Create();
        var target = engine.AddTarget(dst.Path);

        // El bucle de reconexión prepara el índice de la raíz: primer nivel visible y nada más.
        await Until(() => target.Explorer.Index is { Complete: true, Folders: >= 1 }, "raíz indexada");
        Assert.Equal(IndexDepth.Root, target.Explorer.Index!.Depth);
        Assert.Equal(1, target.Explorer.Index.Folders);
        Assert.Equal(IndexDepth.Root, engine.GetSnapshot().Targets.Single().Index?.Depth);

        // Entrar en una carpeta la lee al momento, pero no recorre lo de dentro por adelantado.
        Assert.Equal(["Fotos", "Musica"], target.Explorer.Browse().Entries.Select(e => e.Name));
        Assert.Equal(["2024"], target.Explorer.Browse("Fotos").Entries.Select(e => e.Name));
        await Task.Delay(300, Ct);
        Assert.Equal(2, target.Explorer.Index!.Folders);
    }

    [Fact]
    public async Task Two_levels_index_the_folder_you_open_and_one_more()
    {
        using var dst = new TempDir("dst");
        dst.File("A/B/C/d.bin", 1_000, seed: 1);
        await using var engine = CopyEngine.Create();
        var target = engine.AddTarget(dst.Path, new TargetConfig { IndexDepth = IndexDepth.Two });

        // Desde la raíz: la raíz y A (un nivel más), pero no B.
        await Until(() => target.Explorer.Index is { Complete: true, Folders: >= 1 }, "raíz y A indexadas");
        Assert.NotNull(engine.Explorer.IndexOf(target)!.Info("A", []).Items);
        Assert.Null(engine.Explorer.IndexOf(target)!.Info(Path.Combine("A", "B"), []).Items);

        // Entrar en A: se indexa A y un nivel más (B). C queda para cuando se entre en B.
        Assert.Equal(["B"], target.Explorer.Browse("A").Entries.Select(e => e.Name));
        await Until(() => engine.Explorer.IndexOf(target)!.Info(Path.Combine("A", "B"), []).Items is not null, "B indexada al entrar en A");
        Assert.Null(engine.Explorer.IndexOf(target)!.Info(Path.Combine("A", "B", "C"), []).Items);

        // Entrar en B: ahora el nivel siguiente es C.
        Assert.Equal(["C"], target.Explorer.Browse(Path.Combine("A", "B")).Entries.Select(e => e.Name));
        await Until(() => engine.Explorer.IndexOf(target)!.Info(Path.Combine("A", "B", "C"), []).Items is not null, "C indexada al entrar en B");
    }

    [Fact]
    public async Task Full_indexing_is_opt_in_and_crawls_the_device()
    {
        using var dst = new TempDir("dst");
        dst.File("Fotos/2024/viaje.jpg", 1_500, seed: 1);
        dst.File("Fotos/2024/playa.jpg", 2_500, seed: 2);
        await using var engine = CopyEngine.Create();
        var target = engine.AddTarget(dst.Path, new TargetConfig { IndexDepth = IndexDepth.Full });

        await Until(() => target.Explorer.Index is { Complete: true, Folders: >= 3 }, "recorrido completo");
        Assert.Equal(IndexDepth.Full, target.Explorer.Index!.Depth);
        Assert.Equal(2, engine.Explorer.IndexOf(target)!.Info(Path.Combine("Fotos", "2024"), []).Items);
    }

    [Fact]
    public async Task Off_indexing_creates_no_index_and_reads_the_disk_on_every_browse()
    {
        using var dst = new TempDir("dst");
        dst.File("a.bin", 1_000, seed: 1);
        await using var engine = CopyEngine.Create();
        var target = engine.AddTarget(dst.Path, new TargetConfig { IndexDepth = IndexDepth.Off });

        await Task.Delay(1200, Ct);   // deja pasar el tick de reconexión
        Assert.Null(target.Explorer.Index);
        Assert.False(target.Explorer.Browse().FromCache);

        File.WriteAllText(Path.Combine(dst.Path, "b.bin"), "x");
        var again = target.Explorer.Browse();
        Assert.Equal(["a.bin", "b.bin"], again.Entries.Select(e => e.Name));
        Assert.False(again.FromCache);
    }

    [Fact]
    public async Task Changing_the_index_depth_rebuilds_the_index_in_place()
    {
        using var dst = new TempDir("dst");
        dst.File("Fotos/2024/viaje.jpg", 1_500, seed: 1);
        await using var engine = CopyEngine.Create();
        var target = engine.AddTarget(dst.Path);

        await Until(() => target.Explorer.Index is { Complete: true }, "raíz indexada");
        Assert.Equal(IndexDepth.Root, target.Explorer.Index!.Depth);

        target.Explorer.SetIndexDepth(IndexDepth.Full);
        await Until(() => target.Explorer.Index is { Depth: IndexDepth.Full, Complete: true, Folders: >= 3 }, "índice rehecho");
    }

    [Fact]
    public async Task The_index_cache_has_a_cap_and_never_forgets_the_root()
    {
        using var dst = new TempDir("dst");
        for (var i = 0; i < 10; i++) dst.File($"C{i}/f.bin", 10, seed: i);
        await using var engine = CopyEngine.Create(new EngineOptions { Explorer = new() { CacheMaxFolders = 3 } });
        var target = engine.AddTarget(dst.Path, new TargetConfig { IndexDepth = IndexDepth.Full });

        await Until(() => target.Explorer.Index is { Complete: true, Folders: <= 3 }, "tope de caché");
        Assert.Equal(10, engine.Explorer.IndexOf(target)!.Info("", []).Items);
    }

    /// <summary>
    /// Explorador virtual en un disco: navegar sale de la memoria (lo de fuera no se ve, ni se relee de
    /// fondo), pero lo que copia la app aparece al momento. Sin la opción, lo de fuera sí se ve.
    /// </summary>
    [Fact]
    public async Task A_virtual_explorer_browses_from_memory_and_still_sees_its_own_copies()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        Directory.CreateDirectory(Path.Combine(dst.Path, "Fotos"));
        src.File("Fotos/nueva.bin", 1_000, seed: 3);
        await using var engine = CopyEngine.Create(new EngineOptions { Explorer = new() { WatchFolders = false } });
        var target = engine.AddTarget(dst.Path, new TargetConfig { VirtualExplorer = true });

        Assert.Empty(target.Explorer.Browse("Fotos").Entries);
        dst.File("Fotos/fuera.bin", 10, seed: 1);   // de fuera: no se mira
        await Task.Delay(TimeSpan.FromSeconds(4), Ct);
        Assert.Empty(target.Explorer.Browse("Fotos").Entries);

        // Lo que copia la app aparece sin releer el disco.
        await engine.Copy([Path.Combine(src.Path, "Fotos")], [target], new CopyOptions { Structure = Structure.KeepFolder })
            .Completion.WaitAsync(Timeout, Ct);
        Assert.Equal(["nueva.bin"], target.Explorer.Browse("Fotos").Entries.Select(e => e.Name));

        // Quitar la opción vuelve a leer el disco: entonces sí se ve lo de fuera.
        target.Explorer.SetVirtual(false);
        await Until(() => target.Explorer.Browse("Fotos").Entries.Any(e => e.Name == "fuera.bin"), "lo de fuera, sin la opción");
    }

    /// <summary>
    /// En virtual, en un disco también: buscar y comprobar un nombre salen de la memoria, no del disco.
    /// Sin la opción, del disco.
    /// </summary>
    [Fact]
    public async Task On_a_disk_the_virtual_explorer_searches_and_checks_names_in_memory()
    {
        using var dst = new TempDir("dst");
        dst.File("Fotos/vista.bin", 10, seed: 1);
        await using var engine = CopyEngine.Create(new EngineOptions { Explorer = new() { WatchFolders = false } });
        var target = engine.AddTarget(dst.Path, new TargetConfig { VirtualExplorer = true });
        Assert.Equal(["vista.bin"], target.Explorer.Browse("Fotos").Entries.Select(e => e.Name));

        dst.File("Fotos/fuera.bin", 10, seed: 2);   // de fuera, sin que la memoria lo sepa
        Directory.CreateDirectory(Path.Combine(dst.Path, "Fotos", "Fuera"));
        Assert.Contains(target.Explorer.Search("vista", cancellationToken: Ct).Entries, e => e.Name == "vista.bin");
        Assert.Empty(target.Explorer.Search("fuera", cancellationToken: Ct).Entries);
        // El nombre cogido según la memoria se rechaza sin mirar; el que la memoria no tiene, no se mira.
        Assert.Throws<IOException>(() => target.Explorer.CreateFolder("Fotos", "vista.bin"));
        Assert.Equal(Path.Combine("Fotos", "Fuera"), target.Explorer.CreateFolder("Fotos", "Fuera"));

        target.Explorer.SetVirtual(false);
        await Until(() => target.Explorer.Search("fuera", cancellationToken: Ct).Entries.Any(e => e.Name == "fuera.bin"), "lo de fuera, sin la opción");
        Assert.Throws<IOException>(() => target.Explorer.CreateFolder("Fotos", "Fuera"));
    }

    private static async Task Until(Func<bool> condition, string what)
    {
        var until = DateTime.UtcNow.AddSeconds(20);
        while (!condition())
        {
            if (DateTime.UtcNow > until) throw new TimeoutException(what);
            await Task.Delay(30, Ct);
        }
    }

    [Fact]
    public async Task The_explorer_remembers_folders_and_knows_their_size_before_entering()
    {
        using var dst = new TempDir("dst");
        dst.File("Series/Show/e1.bin", 1_000, seed: 1);
        dst.File("Series/Show/e2.bin", 2_000, seed: 2);
        dst.File("Series/Otra/x.bin", 500, seed: 3);
        await using var engine = CopyEngine.Create();
        // Saber el tamaño antes de entrar es recorrer de fondo: ahora es opt-in.
        var target = engine.AddTarget(dst.Path, new TargetConfig { IndexDepth = IndexDepth.Full });

        var first = target.Explorer.Browse("Series");
        Assert.False(first.FromCache);
        // De fondo se leen las subcarpetas: antes de entrar ya se sabe cuántos elementos tienen y cuánto ocupan.
        await Until(() => target.Explorer.Browse("Series").Entries.First(e => e.Name == "Show").Size == 3_000, "tamaño de Show");
        var show = target.Explorer.Browse("Series").Entries.First(e => e.Name == "Show");
        Assert.Equal(2, show.Items);
        await Until(() => target.Explorer.Browse().Entries.Single().Size == 3_500, "tamaño de Series desde la raíz");

        // Entrar en lo ya leído no lee el disco.
        var reads = engine.Explorer.IndexOf(target)!.DiskReads;
        var again = target.Explorer.Browse(Path.Combine("Series", "Show"));
        Assert.True(again.FromCache);
        Assert.Equal(["e1.bin", "e2.bin"], again.Entries.Select(e => e.Name));
        Assert.Equal(reads, engine.Explorer.IndexOf(target)!.DiskReads);

        // Lo que hace el explorador actualiza la memoria sin releer.
        target.Explorer.Rename(Path.Combine("Series", "Show", "e2.bin"), "e3.bin");
        target.Explorer.Delete([Path.Combine("Series", "Otra")], cancellationToken: TestContext.Current.CancellationToken);
        target.Explorer.CreateFolder("Series", "Nueva");
        Assert.Equal(["Nueva", "Show"], target.Explorer.Browse("Series").Entries.Select(e => e.Name));
        Assert.Equal(["e1.bin", "e3.bin"], target.Explorer.Browse(Path.Combine("Series", "Show")).Entries.Select(e => e.Name));
        Assert.Equal(reads, engine.Explorer.IndexOf(target)!.DiskReads);
    }

    [Fact]
    public async Task Delivered_files_and_outside_changes_reach_the_remembered_folder()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = Show(src);
        dst.File("Show/viejo.bin", 1_000, seed: 9);
        // Por defecto solo se indexa la raíz: aquí se cuentan las lecturas de la carpeta y no deben
        // colarse lecturas de fondo de sus subcarpetas.
        await using var engine = CopyEngine.Create();
        var target = engine.AddTarget(dst.Path);
        using var watch = target.Explorer.Watch("Show");
        // La raíz, conocida: así la lectura de fondo que la adelanta al vigilar el dispositivo (cada
        // segundo, a su ritmo) no lee el disco en medio de lo que se mide.
        target.Explorer.Browse();
        Assert.Equal(["viejo.bin"], target.Explorer.Browse("Show").Entries.Select(e => e.Name));

        // Lo entregado aparece sin leer el disco, y quien mira la carpeta se entera.
        var before = watch.Version;
        var reads = engine.Explorer.IndexOf(target)!.DiskReads;
        await engine.Copy([show], [target], new CopyOptions { Structure = Structure.KeepFolder }).Completion.WaitAsync(Timeout, Ct);
        Assert.True(watch.Version > before);
        var listing = target.Explorer.Browse("Show");
        Assert.True(listing.FromCache);   // sale de la memoria del explorador, no del disco
        Assert.Equal(["e1.bin", "e2.bin", "e10.bin", "viejo.bin"], listing.Entries.Select(e => e.Name));
        Assert.All(listing.Entries.Take(3), e => Assert.Equal(EntryState.Delivered, e.State));
        // Como mucho, el revalidador de fondo relee la carpeta una vez si había pasado el margen.
        Assert.InRange(engine.Explorer.IndexOf(target)!.DiskReads, reads, reads + 1);

        // Un cambio de fuera (lo avisa el sistema): la siguiente visita lee el disco.
        File.WriteAllText(Path.Combine(dst.Path, "Show", "fuera.bin"), "x");
        await Until(() => target.Explorer.Browse("Show").Entries.Any(e => e.Name == "fuera.bin"), "fuera.bin");
    }

    [Fact]
    public async Task A_late_notice_about_an_unchanged_file_does_not_reread_the_folder()
    {
        using var dst = new TempDir("dst");
        dst.File("Show/a.bin", 1_000, seed: 1);
        await using var engine = CopyEngine.Create();
        var target = engine.AddTarget(dst.Path);
        target.Explorer.Browse("Show");
        var index = engine.Explorer.IndexOf(target)!;

        // Aviso del sistema sobre un fichero que sigue igual (tarde o repetido): nada que releer.
        index.OutsideChange("Show", "a.bin");
        Assert.True(target.Explorer.Browse("Show").FromCache);

        // Si de verdad cambió (otro tamaño), la próxima visita lee el disco.
        File.WriteAllText(Path.Combine(dst.Path, "Show", "a.bin"), "distinto");
        index.OutsideChange("Show", "a.bin");
        var listing = target.Explorer.Browse("Show");
        Assert.False(listing.FromCache);
        Assert.Equal(8, Assert.Single(listing.Entries).Length);
    }

    [Fact]
    public async Task Without_the_explorer_cache_every_browse_reads_the_disk()
    {
        using var dst = new TempDir("dst");
        dst.File("Show/a.bin", 1_000, seed: 1);
        await using var engine = CopyEngine.Create(new EngineOptions { Explorer = new() { Cache = false } });
        var target = engine.AddTarget(dst.Path);
        var listing = target.Explorer.Browse();
        Assert.False(listing.FromCache);
        Assert.Null(listing.Entries.Single().Items);
        Assert.Null(engine.Explorer.IndexOf(target));
        File.WriteAllText(Path.Combine(dst.Path, "b.bin"), "x");
        Assert.Contains(target.Explorer.Browse().Entries, e => e.Name == "b.bin");
    }

    [Fact]
    public async Task Files_deleted_outside_the_app_go_to_the_history_but_renames_and_own_deletes_do_not()
    {
        using var dst = new TempDir("dst");
        using var data = new TempDir("data");
        dst.File("Show/a.bin", 1_000, seed: 1);
        dst.File("Show/b.bin", 2_000, seed: 2);
        dst.File("Show/c.bin", 3_000, seed: 3);
        dst.File("Show/mia.bin", 4_000, seed: 4);
        dst.File("Show/T1/x.bin", 500, seed: 5);
        dst.File("Show/T1/y.bin", 600, seed: 6);
        dst.File("Show/T2/z.bin", 700, seed: 7);
        var history = Path.Combine(data.Path, "historial");
        await using (var engine = CopyEngine.Create(new EngineOptions { Storage = new() { HistoryDir = history } }))
        {
            var target = engine.AddTarget(dst.Path);
            target.Explorer.Browse("Show");
            target.Explorer.Browse("Show/T1");
            target.Explorer.Browse("Show/T2");

            // Desde la app: no es «de fuera».
            target.Explorer.Delete(["Show/mia.bin"], cancellationToken: TestContext.Current.CancellationToken);
            // Desde fuera: un fichero borrado, uno renombrado, una carpeta borrada y otra renombrada.
            File.Delete(Path.Combine(dst.Path, "Show", "a.bin"));
            File.Move(Path.Combine(dst.Path, "Show", "b.bin"), Path.Combine(dst.Path, "Show", "b2.bin"));
            Directory.Delete(Path.Combine(dst.Path, "Show", "T1"), recursive: true);
            Directory.Move(Path.Combine(dst.Path, "Show", "T2"), Path.Combine(dst.Path, "Show", "T3"));
            await Until(() => target.Explorer.Browse("Show").Entries.Select(e => e.Name).SequenceEqual(["T3", "b2.bin", "c.bin"]), "Show releída");
        }

        var deleted = DayHistory.Read(history, DateOnly.FromDateTime(DateTime.Now)).Where(e => e.Event == HistoryEvent.Deleted).ToList();
        Assert.Equal([Path.Combine("Show", "mia.bin")], deleted.Where(e => e.Reason is null).Select(e => e.Path));
        Assert.Equal(
            new[] { Path.Combine("Show", "T1", "x.bin"), Path.Combine("Show", "T1", "y.bin"), Path.Combine("Show", "a.bin") },
            deleted.Where(e => e.Code == ReasonCode.DeletedOutside).Select(e => e.Path).Order(StringComparer.Ordinal));
        Assert.Equal(1_000, deleted.Single(e => e.Path == Path.Combine("Show", "a.bin")).Size);
    }

    [Fact]
    public async Task Outside_deletes_are_not_recorded_when_the_option_is_off()
    {
        using var dst = new TempDir("dst");
        using var data = new TempDir("data");
        dst.File("Show/a.bin", 1_000, seed: 1);
        var history = Path.Combine(data.Path, "historial");
        await using (var engine = CopyEngine.Create(new EngineOptions { Storage = new() { HistoryDir = history }, Explorer = new() { RecordOutsideDeletes = false } }))
        {
            var target = engine.AddTarget(dst.Path);
            target.Explorer.Browse("Show");
            File.Delete(Path.Combine(dst.Path, "Show", "a.bin"));
            await Until(() => target.Explorer.Browse("Show").Entries.Count == 0, "Show vacía");
        }
        Assert.Empty(DayHistory.Read(history, DateOnly.FromDateTime(DateTime.Now)));
    }

    [Fact]
    public async Task Files_deleted_in_watched_folders_are_recorded_without_a_full_crawl()
    {
        using var dst = new TempDir("dst");
        using var data = new TempDir("data");
        dst.File("Fotos/2024/viaje.jpg", 1_500, seed: 1);
        dst.File("Fotos/2024/playa.jpg", 2_500, seed: 2);
        dst.File("Musica/tema.mp3", 800, seed: 3);
        var history = Path.Combine(data.Path, "historial");
        await using (var engine = CopyEngine.Create(new EngineOptions { Storage = new() { HistoryDir = history } }))
        {
            var target = engine.AddTarget(dst.Path);
            // Carpetas calientes (las que el explorador está mirando): se leen una vez y se vigilan.
            // Para notar que una carpeta entera desaparece hay que vigilar la carpeta que la contiene.
            target.Explorer.Browse();
            target.Explorer.Browse(Path.Combine("Fotos", "2024"));
            target.Explorer.Browse("Musica");
            using var root = target.Explorer.Watch();
            using var photos = target.Explorer.Watch(Path.Combine("Fotos", "2024"));
            using var music = target.Explorer.Watch("Musica");
            // Nadie las vuelve a explorar: el aviso del sistema basta.
            File.Delete(Path.Combine(dst.Path, "Fotos", "2024", "viaje.jpg"));
            Directory.Delete(Path.Combine(dst.Path, "Musica"), recursive: true);
            await Until(() => DayHistory.Read(history, DateOnly.FromDateTime(DateTime.Now)).Count(e => e.Event == HistoryEvent.Deleted) == 2, "borrados anotados");
        }
        var deleted = DayHistory.Read(history, DateOnly.FromDateTime(DateTime.Now));
        Assert.Equal(
            new[] { Path.Combine("Fotos", "2024", "viaje.jpg"), Path.Combine("Musica", "tema.mp3") },
            deleted.Select(e => e.Path).Order(StringComparer.Ordinal));
        Assert.All(deleted, e => Assert.Equal(ReasonCode.DeletedOutside, e.Code));
    }

    [Fact]
    public async Task Files_copied_from_outside_the_app_are_recorded_when_they_stop_growing()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        using var data = new TempDir("data");
        var show = Show(src);
        dst.File("Fotos/vieja.jpg", 3_000_000, seed: 1);
        Directory.CreateDirectory(Path.Combine(dst.Path, "Pelis"));
        var history = Path.Combine(data.Path, "historial");
        await using (var engine = CopyEngine.Create(new EngineOptions { Storage = new() { HistoryDir = history } }))
        {
            var target = engine.AddTarget(dst.Path);
            // Carpetas calientes: se leen una vez y se vigilan; no se recorre el volumen entero.
            target.Explorer.Browse("Fotos");
            target.Explorer.Browse("Pelis");
            using var photos = target.Explorer.Watch("Fotos");
            using var pelis = target.Explorer.Watch("Pelis");

            // Lo que copia la app no es «de fuera».
            await engine.Copy([show], [target], new CopyOptions { Structure = Structure.KeepFolder }).Completion.WaitAsync(Timeout, Ct);
            // Desde fuera: uno que va creciendo, uno pequeño (no cuenta), un renombrado y una carpeta nueva con algo dentro.
            var growing = Path.Combine(dst.Path, "Fotos", "video.mp4");
            await using (var stream = File.Create(growing))
            {
                for (var i = 0; i < 4; i++) { stream.Write(new byte[1_000_000]); stream.Flush(); await Task.Delay(400, Ct); }
            }
            File.WriteAllText(Path.Combine(dst.Path, "Fotos", "mini.txt"), "x");
            File.Move(Path.Combine(dst.Path, "Fotos", "vieja.jpg"), Path.Combine(dst.Path, "Fotos", "renombrada.jpg"));
            dst.File("Pelis/Nueva/peli.mkv", 2_000_000, seed: 2);
            try
            {
                await Until(() => DayHistory.Read(history, DateOnly.FromDateTime(DateTime.Now))
                    .Count(e => e.Code == ReasonCode.CopiedOutside) == 2, "copias de fuera anotadas");
            }
            catch (TimeoutException)
            {
                // Si falla, que diga qué se anotó: falló una vez en CI y no se ha podido reproducir.
                var seen = DayHistory.Read(history, DateOnly.FromDateTime(DateTime.Now)).Select(e => $"{e.Event}/{e.Code} {e.Path} {e.Size}");
                throw new TimeoutException($"copias de fuera anotadas; historial: {string.Join(" | ", seen)}");
            }
            await Task.Delay(4000, Ct);   // nada más llega tarde
        }
        var outside = DayHistory.Read(history, DateOnly.FromDateTime(DateTime.Now)).Where(e => e.Code == ReasonCode.CopiedOutside).ToList();
        Assert.All(outside, e => Assert.Equal(HistoryEvent.Copied, e.Event));
        Assert.True(outside.Count == 2, string.Join(" | ", outside.Select(e => $"{e.Path} {e.Size}")));
        Assert.Equal(
            new[] { Path.Combine("Fotos", "video.mp4"), Path.Combine("Pelis", "Nueva", "peli.mkv") },
            outside.Select(e => e.Path).Order(StringComparer.Ordinal));
        Assert.Equal(4_000_000, outside.Single(e => e.Path.EndsWith("video.mp4")).Size);
        Assert.DoesNotContain(DayHistory.Read(history, DateOnly.FromDateTime(DateTime.Now)), e => e.Event == HistoryEvent.Deleted);
    }

    [Fact]
    public async Task Deleting_the_last_file_of_a_folder_removes_the_folders_left_empty_up_to_the_root()
    {
        using var dst = new TempDir("dst");
        dst.File("a/b/c/solo.bin", 1_000, seed: 1);
        dst.File("a/b/c/.DS_Store", 10, seed: 2);   // basura del sistema: no cuenta como contenido
        dst.File("x/y/uno.bin", 1_000, seed: 3);
        dst.File("x/otro.bin", 1_000, seed: 4);     // x se queda: tiene algo visible
        await using var engine = CopyEngine.Create();
        var target = engine.AddTarget(dst.Path);

        Assert.Empty(target.Explorer.Delete([Path.Combine("a", "b", "c", "solo.bin"), Path.Combine("x", "y", "uno.bin")], cancellationToken: TestContext.Current.CancellationToken).Failed);

        Assert.False(Directory.Exists(Path.Combine(dst.Path, "a")));
        Assert.False(Directory.Exists(Path.Combine(dst.Path, "x", "y")));
        Assert.True(File.Exists(Path.Combine(dst.Path, "x", "otro.bin")));
        Assert.True(Directory.Exists(dst.Path));
    }

    [Fact]
    public async Task Deleting_keeps_the_folder_open_in_the_explorer_even_if_it_empties()
    {
        using var dst = new TempDir("dst");
        dst.File("a/b/solo.bin", 1_000, seed: 1);
        await using var engine = CopyEngine.Create();
        var target = engine.AddTarget(dst.Path);

        Assert.Empty(target.Explorer.Delete([Path.Combine("a", "b", "solo.bin")], keep: Path.Combine("a", "b"), cancellationToken: TestContext.Current.CancellationToken).Failed);

        Assert.True(Directory.Exists(Path.Combine(dst.Path, "a", "b")));
    }
    [Fact]
    public async Task Folders_that_are_not_indexed_are_hidden_only_when_asked_and_never_while_the_app_copies_into_them()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        dst.File("Android/data/a.bin", 1_000, seed: 1);
        dst.File("DCIM/foto.jpg", 1_000, seed: 2);
        dst.File("Peliculas/Sistema/b.bin", 1_000, seed: 3);
        dst.File("Peliculas/c.bin", 1_000, seed: 4);
        await using var engine = CopyEngine.Create();
        var target = engine.AddTarget(dst.Path, new TargetConfig { IndexSkip = ["Android", "DCIM", "Peliculas/Sistema"] });

        // Sin el ajuste se ve todo, como siempre.
        Assert.Equal(["Android", "DCIM", "Peliculas"], target.Explorer.Browse().Entries.Select(e => e.Name));
        Assert.Equal(0, target.Explorer.Browse().HiddenCount);

        // Con el ajuste no salen (tampoco las de dentro de otra carpeta), y se cuentan.
        target.Explorer.SetHideIndexSkip(true);
        var root = target.Explorer.Browse();
        Assert.Equal(["Peliculas"], root.Entries.Select(e => e.Name));
        Assert.Equal(2, root.HiddenCount);
        Assert.Equal(["c.bin"], target.Explorer.Browse("Peliculas").Entries.Select(e => e.Name));

        // Pedidas, salen marcadas; entrar a mano en una sí la lista.
        var all = target.Explorer.Browse(showSkipped: true);
        Assert.Equal(["Android", "DCIM", "Peliculas"], all.Entries.Select(e => e.Name));
        Assert.Equal([true, true, false], all.Entries.Select(e => e.Skipped));
        Assert.Equal(["foto.jpg"], target.Explorer.Browse("DCIM").Entries.Select(e => e.Name));

        // Buscar no entra en las ocultas, salvo si se pide o se busca desde una de ellas.
        Assert.Equal(["c.bin"], target.Explorer.Search(".bin", cancellationToken: Ct).Entries.Select(e => e.Name));
        Assert.Equal(3, target.Explorer.Search(".bin", cancellationToken: Ct, showSkipped: true).Entries.Count);
        Assert.Single(target.Explorer.Search(".bin", "Android", cancellationToken: Ct).Entries);

        // Lo que la app está copiando ahí dentro nunca se esconde.
        src.File("DCIM/n.jpg", 1_000, seed: 5);
        target.Pause();
        var job = engine.Copy([Path.Combine(src.Path, "DCIM")], [target], new CopyOptions { Structure = Structure.KeepFolder });
        await job.WhenPlanned.WaitAsync(Timeout, Ct);
        Assert.Contains(target.Explorer.Browse().Entries, e => e.Name == "DCIM" && e.Pending == 1);
        Assert.Equal(1, target.Explorer.Browse().HiddenCount);
        target.Resume();
        await job.Completion.WaitAsync(Timeout, Ct);
    }

    [Fact]
    public async Task A_delivered_file_deleted_outside_in_a_folder_never_opened_stops_counting()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        using var data = new TempDir("data");
        src.File("Show/a/b/c/hondo.bin", 2_000, seed: 1);
        src.File("Show/a/b/c/otro.bin", 3_000, seed: 2);
        src.File("Show/arriba.bin", 1_000, seed: 3);
        var history = Path.Combine(data.Path, "historial");
        await using var engine = CopyEngine.Create(new EngineOptions { Storage = new() { HistoryDir = history } });
        await using var log = await EventLog.StartAsync(engine);
        var target = engine.AddTarget(dst.Path);
        await engine.Copy([Path.Combine(src.Path, "Show")], [target]).Completion.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
        // Nadie abre el explorador: el índice solo conoce la raíz. El dispositivo entero se vigila igual.
        await Until(() => engine.Explorer.IndexOf(target) is { IsWatchingDevice: true }, "dispositivo vigilado");

        File.Delete(Path.Combine(dst.Path, "Show", "a", "b", "c", "hondo.bin"));

        var deep = Path.Combine("Show", "a", "b", "c", "hondo.bin");
        await Until(() => log.Of<FileDeleted>().Any(d => d.Path == deep), "borrado de fuera notado");
        Assert.Equal(2_000, log.Of<FileDeleted>().Single(d => d.Path == deep).Length);
        Assert.Equal(2, engine.GetSnapshot().Targets.Single().FilesDone);
        Assert.Contains(DayHistory.Read(history, DateOnly.FromDateTime(DateTime.Now)),
            e => e.Event == HistoryEvent.Deleted && e.Code == ReasonCode.DeletedOutside && e.Path == deep);
    }

    [Fact]
    public async Task A_folder_deleted_outside_takes_its_delivered_files_with_it()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        for (var i = 0; i < 5; i++) src.File($"Show/lote/f{i}.bin", 1_000, seed: i);
        src.File("Show/queda.bin", 1_000, seed: 9);
        await using var engine = CopyEngine.Create();
        await using var log = await EventLog.StartAsync(engine);
        var target = engine.AddTarget(dst.Path);
        await engine.Copy([Path.Combine(src.Path, "Show")], [target]).Completion.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
        await Until(() => engine.Explorer.IndexOf(target) is { IsWatchingDevice: true }, "dispositivo vigilado");

        Directory.Delete(Path.Combine(dst.Path, "Show", "lote"), recursive: true);

        await Until(() => log.Of<FileDeleted>().Count() == 5, "los cinco de la carpeta");
        Assert.Equal(1, engine.GetSnapshot().Targets.Single().FilesDone);
    }

    /// <summary>
    /// Lo de Windows: se copian unos capítulos y, con el explorador de la app en su carpeta, se borran
    /// desde el Explorador a los pocos segundos (dentro de la ventana en que el engine aún los tiene por
    /// suyos), unos a la papelera de la memoria (<c>$RECYCLE.BIN</c>, un renombrado) y otros del todo.
    /// Dejan de contar todos y salen de la lista de trabajo.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Files_deleted_outside_right_after_copying_stop_counting(bool explorerOpen)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        for (var i = 0; i < 5; i++) src.File($"Show/cap{i}.bin", 50_000, seed: i);
        await using var engine = CopyEngine.Create();
        await using var log = await EventLog.StartAsync(engine);
        var target = engine.AddTarget(dst.Path);
        // Como en la app: el explorador ya vigila el disco cuando llega la copia, así que el engine
        // apunta lo que escribe y lo tiene por suyo unos segundos.
        Assert.Empty(target.Explorer.Browse().Entries);
        await Until(() => engine.Explorer.IndexOf(target) is { IsWatchingDevice: true }, "dispositivo vigilado");
        await engine.Copy([Path.Combine(src.Path, "Show")], [target]).Completion.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
        if (explorerOpen) Assert.Equal(5, target.Explorer.Browse("Show").Entries.Count);

        var bin = Directory.CreateDirectory(Path.Combine(dst.Path, "$RECYCLE.BIN", "S-1-5-21")).FullName;
        for (var i = 0; i < 5; i++)
        {
            var file = Path.Combine(dst.Path, "Show", $"cap{i}.bin");
            if (i % 2 == 0) File.Move(file, Path.Combine(bin, $"$R{i}.bin"));
            else File.Delete(file);
        }

        await Until(() => log.Of<FileDeleted>().Count() == 5, "los cinco borrados notados");
        Assert.Equal(0, engine.GetSnapshot().Targets.Single().FilesDone);
        Assert.DoesNotContain(target.WorkList.GetItems(), w => w.State == WorkState.Done);
        if (explorerOpen) Assert.Empty(target.Explorer.Browse("Show").Entries);
    }
}
