namespace Xpress.Engine.Copy.Next.Tests.Oracle.Scenarios;

/// <summary>
/// F1 — Copiar a un disco (plan §5). Portados de CopyTests, StructureTests y EmptyFileTests del motor
/// viejo con las mismas aserciones; corren en cada motor de <see cref="Engines.All"/>.
/// </summary>
public sealed class CopyToOneDiskScenarios
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Origen típico: «Show» con subcarpetas, un vacío, pequeños y grandes.</summary>
    private static string MakeShow(TempDir dir)
    {
        dir.File("Show/T01/E01.mkv", 5 * 1024 * 1024 + 123, seed: 1);
        dir.File("Show/T01/E02.mkv", 3 * 1024 * 1024, seed: 2);
        dir.File("Show/T02/E01.mkv", 700_000, seed: 3);
        dir.File("Show/T02/notas.txt", 0, seed: 4);
        dir.File("Show/poster.jpg", 1, seed: 5);
        return Path.Combine(dir.Path, "Show");
    }

    // Flujo 1: copia básica. CopyTests.Defaults_copy_a_folder_to_two_targets (a un disco).
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task A_folder_lands_whole_and_identical(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = MakeShow(src);

        await using var engine = engines.Create(new EngineSetup { CopyEmptyFiles = true });
        var outcome = await engine.Copy([show], [await engine.AddTargetAsync(dst.Path)]).Completion.WaitAsync(Timeout, Ct);

        Assert.Equal(new Outcome(5, 0, 0, 0), outcome);
        Assertions.SameTree(show, Path.Combine(dst.Path, "Show"));
        Assertions.NoPartials(dst.Path);
    }

    // Flujo 2: nada a medias. CopyTests.Partial_files_in_the_origin_are_never_copied.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Partial_files_in_the_origin_are_never_copied(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        src.File("Show/a.bin", 300_000, seed: 1);
        src.File("Show/a.bin.xpart", 120_000, seed: 2);
        src.File("Show/b.bin", 2_000_000, seed: 3);
        src.File("Show/b.bin.1a2b3c4d.xpart", 50_000, seed: 4);
        var show = Path.Combine(src.Path, "Show");

        await using var engine = engines.Create();
        var outcome = await engine.Copy([show], [await engine.AddTargetAsync(dst.Path)]).Completion.WaitAsync(Timeout, Ct);

        Assert.Equal(new Outcome(2, 0, 0, 0), outcome);
        Assert.Equal(["Show/a.bin", "Show/b.bin"], Assertions.Files(dst.Path));
        Assertions.SameFile(Path.Combine(show, "a.bin"), Path.Combine(dst.Path, "Show", "a.bin"));
        Assertions.SameFile(Path.Combine(show, "b.bin"), Path.Combine(dst.Path, "Show", "b.bin"));
    }

    // CopyTests.Last_write_time_is_preserved.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task The_date_of_each_file_is_kept(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var file = src.File("a.bin", 10_000);
        var stamp = new DateTime(2020, 5, 17, 10, 30, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(file, stamp);

        await using var engine = engines.Create();
        await engine.Copy([file], [await engine.AddTargetAsync(dst.Path)]).Completion.WaitAsync(Timeout, Ct);

        Assert.Equal(stamp, File.GetLastWriteTimeUtc(Path.Combine(dst.Path, "a.bin")));
    }

    // Flujo 3: ya estaba. CopyTests.Second_run_skips_identical_files.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Copying_again_skips_what_is_already_identical(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = MakeShow(src);

        await using var engine = engines.Create(new EngineSetup { CopyEmptyFiles = true });
        var target = await engine.AddTargetAsync(dst.Path);
        await engine.Copy([show], [target]).Completion.WaitAsync(Timeout, Ct);
        var second = engine.Copy([show], [target]);

        Assert.Equal(new Outcome(0, 5, 0, 0), await second.Completion.WaitAsync(Timeout, Ct));
        Assert.All(await second.EventsAsync(), e => Assert.NotEqual("FileCompleted", e.Kind));
    }

    // CopyTests.Changed_file_is_copied_again_and_replaced_safely.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task A_changed_file_is_copied_again_and_replaced(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var file = src.File("a.bin", 50_000, seed: 1);

        await using var engine = engines.Create();
        var target = await engine.AddTargetAsync(dst.Path);
        await engine.Copy([file], [target]).Completion.WaitAsync(Timeout, Ct);
        src.File("a.bin", 80_000, seed: 9);
        var second = await engine.Copy([file], [target]).Completion.WaitAsync(Timeout, Ct);

        Assert.Equal(1, second.Completed);
        Assertions.SameFile(file, Path.Combine(dst.Path, "a.bin"));
        Assertions.NoPartials(dst.Path);
    }

    // Flujo 4: disco no montado. CopyTests.Impossible_configurations_are_rejected_clearly (la raíz).
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task A_target_whose_root_does_not_exist_is_rejected_and_never_created(EngineFactory engines)
    {
        using var dst = new TempDir("dst");
        var missing = Path.Combine(dst.Path, "nope");

        await using var engine = engines.Create();
        await Assert.ThrowsAsync<DirectoryNotFoundException>(() => engine.AddTargetAsync(missing));
        Assert.False(Directory.Exists(missing));
    }

    // Flujo 5: vacíos. EmptyFileTests (los dos).
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Empty_files_are_skipped_by_default_with_their_reason(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        src.File("Show/E01.mkv", 1000, seed: 1);
        src.File("Show/vacio.txt", 0, seed: 2);

        await using var engine = engines.Create();
        var job = engine.Copy([Path.Combine(src.Path, "Show")], [await engine.AddTargetAsync(dst.Path)]);

        Assert.Equal(new Outcome(1, 1, 0, 0), await job.Completion.WaitAsync(Timeout, Ct));
        Assert.False(File.Exists(Path.Combine(dst.Path, "Show", "vacio.txt")));
        var skipped = Assert.Single(await job.EventsAsync(), e => e.Kind == "FileSkipped");
        Assert.Equal("EmptyFile", skipped.Code);
        Assert.Contains("Empty file", skipped.Text, StringComparison.Ordinal);
    }

    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Empty_files_are_copied_when_asked(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        src.File("Show/E01.mkv", 1000, seed: 1);
        src.File("Show/vacio.txt", 0, seed: 2);

        await using var engine = engines.Create(new EngineSetup { CopyEmptyFiles = true });
        var outcome = await engine.Copy([Path.Combine(src.Path, "Show")], [await engine.AddTargetAsync(dst.Path)]).Completion.WaitAsync(Timeout, Ct);

        Assert.Equal(2, outcome.Completed);
        Assert.Equal(0, new FileInfo(Path.Combine(dst.Path, "Show", "vacio.txt")).Length);
    }

    // CopyTests.FilesOnly_flattens_and_skips_name_collisions y StructureTests.Two_files_with_the_same_name...
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Flattening_never_overwrites_a_file_with_the_same_name(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        src.File("Show/T01/E01.mkv", 1000, seed: 1);
        src.File("Show/T02/E01.mkv", 2000, seed: 2);
        src.File("Show/T02/E02.mkv", 3000, seed: 3);

        await using var engine = engines.Create();
        var outcome = await engine.Copy([Path.Combine(src.Path, "Show")], [await engine.AddTargetAsync(dst.Path)],
            new CopySetup { Layout = Layout.OnlyFiles }).Completion.WaitAsync(Timeout, Ct);

        Assert.Equal(new Outcome(2, 1, 0, 0), outcome);
        Assert.Equal(["E01.mkv", "E02.mkv"], Assertions.Files(dst.Path));
        // Gana el primero en orden natural (T01), no el último como en el Copier.
        Assertions.SameFile(Path.Combine(src.Path, "Show", "T01", "E01.mkv"), Path.Combine(dst.Path, "E01.mkv"));
    }

    private const string Folder = "Peliculas/Accion/Saga";
    private const string OneFile = "Peliculas/Accion/x.mkv";
    private const string RootFolder = "Saga";
    private const string RootFile = "x.mkv";

    /// <summary>StructureTests.Table: dónde queda lo que se tira, modo a modo (la tabla del Copier).</summary>
    public static TheoryData<EngineFactory, Layout, string, string, bool, string> Structures()
    {
        var rows = new (Layout, string, string, bool, string)[]
        {
            (Layout.Preserve, Folder, "", false, "Peliculas/Accion/Saga/2001/x.mkv"),
            (Layout.Preserve, OneFile, "", false, "Peliculas/Accion/x.mkv"),
            (Layout.Preserve, RootFolder, "", false, "Saga/2001/x.mkv"),
            (Layout.Preserve, RootFile, "", false, "x.mkv"),
            (Layout.KeepFolder, Folder, "", false, "Saga/2001/x.mkv"),
            (Layout.KeepFolder, OneFile, "", false, "Accion/x.mkv"),
            (Layout.KeepFolder, RootFolder, "", false, "Saga/2001/x.mkv"),
            (Layout.KeepFolder, RootFile, "", false, "x.mkv"),
            (Layout.OnlyFiles, Folder, "", false, "x.mkv"),
            (Layout.OnlyFiles, OneFile, "", false, "x.mkv"),
            (Layout.OnlyFiles, RootFolder, "", false, "x.mkv"),
            (Layout.OnlyFiles, RootFile, "", false, "x.mkv"),
            (Layout.CustomFolder, Folder, "Xpress_Copy", false, "Xpress_Copy/Saga/2001/x.mkv"),
            (Layout.CustomFolder, OneFile, "Xpress_Copy", false, "Xpress_Copy/Accion/x.mkv"),
            (Layout.CustomFolder, RootFolder, "Xpress_Copy", false, "Xpress_Copy/Saga/2001/x.mkv"),
            (Layout.CustomFolder, RootFile, "Xpress_Copy", false, "Xpress_Copy/x.mkv"),
            (Layout.NoStructure, Folder, "", false, "Saga/2001/x.mkv"),
            (Layout.NoStructure, OneFile, "", false, "x.mkv"),
            (Layout.NoStructure, RootFolder, "", false, "Saga/2001/x.mkv"),
            (Layout.NoStructure, RootFile, "", false, "x.mkv"),
            (Layout.TopFolder, Folder, "", false, "Accion/Saga/2001/x.mkv"),
            (Layout.TopFolder, OneFile, "", false, "Peliculas/Accion/x.mkv"),
            (Layout.TopFolder, RootFolder, "", false, "Saga/2001/x.mkv"),
            (Layout.TopFolder, RootFile, "", false, "x.mkv"),
            (Layout.Preserve, Folder, "", true, "x.mkv"),
            (Layout.KeepFolder, OneFile, "", true, "x.mkv"),
            (Layout.TopFolder, Folder, "", true, "x.mkv"),
            (Layout.NoStructure, RootFolder, "", true, "x.mkv"),
            (Layout.CustomFolder, Folder, "Xpress_Copy", true, "Xpress_Copy/x.mkv"),
            (Layout.CustomFolder, OneFile, "Xpress_Copy", true, "Xpress_Copy/x.mkv"),
        };
        var data = new TheoryData<EngineFactory, Layout, string, string, bool, string>();
        foreach (var engine in Engines.Factories)
            foreach (var (layout, thrown, custom, onlyFiles, expected) in rows)
                data.Add(engine, layout, thrown, custom, onlyFiles, expected);
        return data;
    }

    [Theory, MemberData(nameof(Structures))]
    public async Task What_is_thrown_lands_where_the_Copier_puts_it(EngineFactory engines, Layout layout, string thrown, string custom, bool onlyFiles, string expected)
    {
        using var disk = new TempDir("E");
        using var dst = new TempDir("F");
        disk.File("Peliculas/Accion/Saga/2001/x.mkv", 1000, seed: 1);
        disk.File("Peliculas/Accion/x.mkv", 1000, seed: 2);
        disk.File("Saga/2001/x.mkv", 1000, seed: 3);
        disk.File("x.mkv", 1000, seed: 4);

        await using var engine = engines.Create(new EngineSetup { VolumeRoot = disk.Path });
        var setup = new CopySetup { Layout = layout, CustomFolder = custom.Length > 0 ? custom : null, OnlyFiles = onlyFiles };
        var outcome = await engine.Copy([Path.Combine(disk.Path, thrown)], [await engine.AddTargetAsync(dst.Path)], setup).Completion.WaitAsync(Timeout, Ct);

        Assert.Equal(1, outcome.Completed);
        Assert.Equal([expected], Assertions.Files(dst.Path));
    }

    // StructureTests.Delivered_files_are_recorded_by_their_path_in_the_target.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Delivered_files_are_recorded_by_their_path_in_the_target(EngineFactory engines)
    {
        using var disk = new TempDir("E");
        using var dst = new TempDir("F");
        disk.File("Peliculas/Accion/Saga/2001/x.mkv", 1000, seed: 1);

        await using var engine = engines.Create(new EngineSetup { VolumeRoot = disk.Path });
        var target = await engine.AddTargetAsync(dst.Path);
        await engine.Copy([Path.Combine(disk.Path, Folder)], [target], new CopySetup { Layout = Layout.TopFolder })
            .Completion.WaitAsync(Timeout, Ct);

        var delivered = Assert.Single(await engine.DeliveredAsync(target));
        Assert.Equal("Accion/Saga/2001/x.mkv", delivered.Replace('\\', '/'));
    }

    // StructureTests.Each_target_can_have_its_own_structure_in_the_same_throw.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Each_target_can_have_its_own_structure_in_the_same_throw(EngineFactory engines)
    {
        using var disk = new TempDir("E");
        using var hdd = new TempDir("hdd");
        using var memory = new TempDir("mem");
        using var cell = new TempDir("cell");
        disk.File("Peliculas/Accion/Saga/2001/x.mkv", 1000, seed: 1);

        await using var engine = engines.Create(new EngineSetup { VolumeRoot = disk.Path });
        var targets = new[] { await engine.AddTargetAsync(hdd.Path), await engine.AddTargetAsync(memory.Path), await engine.AddTargetAsync(cell.Path) };
        var setup = new CopySetup
        {
            PerTarget = new Dictionary<int, (Layout, string?)>
            {
                [0] = (Layout.Preserve, null),
                [1] = (Layout.KeepFolder, null),
                [2] = (Layout.CustomFolder, "Xpress_Copy"),
            },
        };
        await engine.Copy([Path.Combine(disk.Path, Folder)], targets, setup).Completion.WaitAsync(Timeout, Ct);

        Assert.Equal(["Peliculas/Accion/Saga/2001/x.mkv"], Assertions.Files(hdd.Path));
        Assert.Equal(["Saga/2001/x.mkv"], Assertions.Files(memory.Path));
        Assert.Equal(["Xpress_Copy/Saga/2001/x.mkv"], Assertions.Files(cell.Path));
    }
}
