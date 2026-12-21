namespace Xpress.Engine.Copy.Next.Tests.Oracle.Scenarios;

/// <summary>
/// F8b — Diferencias, espejo y sincronizar (plan §5): dejar la carpeta de lo tirado en el destino igual que el
/// origen, sin tocar nada fuera de ella; con vista previa. Del motor viejo: <c>SyncTests</c>.
/// </summary>
public sealed class SyncScenarios
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static CopySetup Mode(SyncMode mode) => new() { Mode = mode };
    private static string In(params string[] parts) => Path.Combine(["Show", .. parts]);

    /// <summary>Origen con a, b y s1/e1. El destino ya tiene a (igual), cosas de más en Show y otras fuera.</summary>
    private sealed class World : IDisposable
    {
        public TempDir Src { get; } = new("src");
        public TempDir Dst { get; } = new("dst");
        public string Show { get; }

        public World()
        {
            Src.File("Show/a.bin", 50_000, seed: 1);
            Src.File("Show/b.bin", 60_000, seed: 2);
            Src.File("Show/s1/e1.bin", 70_000, seed: 3);
            Show = Path.Combine(Src.Path, "Show");
            Dst.File("Show/extra.bin", 10_000, seed: 9);
            Dst.File("Show/old/deep/x.bin", 10_000, seed: 8);
            Dst.File("Other/keep.bin", 10_000, seed: 7);
            Dst.File("root.bin", 10_000, seed: 6);
            Clone("a.bin", "a.bin");
        }

        /// <summary>Un fichero del origen, igual (también la fecha), en otra ruta de Show en el destino.</summary>
        public void Clone(string from, string to)
        {
            var target = There(to);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(Path.Combine(Show, from), target);
            File.SetLastWriteTimeUtc(target, File.GetLastWriteTimeUtc(Path.Combine(Show, from)));
        }

        public string There(params string[] parts) => Path.Combine([Dst.Path, "Show", .. parts]);

        public void OutsideUntouched()
        {
            Assert.True(File.Exists(Path.Combine(Dst.Path, "Other", "keep.bin")));
            Assert.True(File.Exists(Path.Combine(Dst.Path, "root.bin")));
        }

        public void Dispose()
        {
            Src.Dispose();
            Dst.Dispose();
        }
    }

    private static void Permit(string folder, UnixFileMode mode)
    {
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(folder, mode);
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition, string what)
    {
        var limit = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (!await condition())
        {
            Assert.True(DateTime.UtcNow < limit, $"No se cumplió: {what}");
            await Task.Delay(20, Ct);
        }
    }

    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Differences_deletes_what_is_not_in_the_origin_and_copies_nothing(EngineFactory engines)
    {
        using var w = new World();
        await using var engine = engines.Create(new EngineSetup());
        var job = engine.Copy([w.Show], [await engine.AddTargetAsync(w.Dst.Path)], Mode(SyncMode.Differences));

        Assert.Equal(new Outcome(0, 0, 0, 0), await job.Completion.WaitAsync(Timeout, Ct));
        Assert.Equal(["Other/keep.bin", "Show/a.bin", "root.bin"], Assertions.Files(w.Dst.Path));
        Assert.False(Directory.Exists(w.There("old")));                       // vacía: se quita
        var events = await job.EventsAsync();
        Assert.Equal([In("extra.bin"), In("old", "deep", "x.bin")], events.Where(e => e.Kind == "FileDeleted").Select(e => e.Path!).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(events, e => e.Kind == "FileStarted");
    }

    [Theory, MemberData(nameof(Engines.WithIsolation), MemberType = typeof(Engines))]
    public async Task Mirror_leaves_the_folder_identical_to_the_origin(EngineFactory engines, bool isolated)
    {
        using var w = new World();
        await using var engine = engines.Create(new EngineSetup());
        var target = await engine.AddTargetAsync(w.Dst.Path, new TargetSetup { Isolated = isolated });
        var job = engine.Copy([w.Show], [target], Mode(SyncMode.Mirror) with { SkipIdentical = false });

        // a.bin ya estaba igual: no se vuelve a copiar aunque no se pida saltar idénticos.
        Assert.Equal(new Outcome(2, 1, 0, 0), await job.Completion.WaitAsync(Timeout, Ct));
        Assertions.SameTree(w.Show, w.There());
        w.OutsideUntouched();
    }

    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Sync_moves_a_file_that_is_elsewhere_instead_of_copying_it(EngineFactory engines)
    {
        using var w = new World();
        w.Clone(Path.Combine("s1", "e1.bin"), Path.Combine("viejo", "e1.bin"));
        await using var engine = engines.Create(new EngineSetup());
        var job = engine.Copy([w.Show], [await engine.AddTargetAsync(w.Dst.Path)], Mode(SyncMode.Sync));

        Assert.Equal(new Outcome(1, 2, 0, 0), await job.Completion.WaitAsync(Timeout, Ct));
        Assertions.SameTree(w.Show, w.There());
        w.OutsideUntouched();
        var events = await job.EventsAsync();
        Assert.Equal((In("viejo", "e1.bin"), In("s1", "e1.bin")), Assert.Single(events, e => e.Kind == "FileMoved") is var m ? (m.Text, m.Path) : default);
        Assert.Single(events, e => e.Kind == "FileStarted");                  // solo b.bin
    }

    // Otro fichero que se llama igual y mide lo mismo (otra tarjeta de fotos): nunca se da por bueno.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Sync_never_moves_a_file_with_the_same_name_and_size_but_another_date(EngineFactory engines)
    {
        using var w = new World();
        var other = w.Dst.File("Show/viejo/e1.bin", 70_000, seed: 42);
        File.SetLastWriteTimeUtc(other, File.GetLastWriteTimeUtc(Path.Combine(w.Show, "s1", "e1.bin")).AddDays(-30));
        await using var engine = engines.Create(new EngineSetup());
        var job = engine.Copy([w.Show], [await engine.AddTargetAsync(w.Dst.Path)], Mode(SyncMode.Sync));

        Assert.Equal(new Outcome(2, 1, 0, 0), await job.Completion.WaitAsync(Timeout, Ct));
        Assertions.SameTree(w.Show, w.There());
        Assert.DoesNotContain(await job.EventsAsync(), e => e.Kind == "FileMoved");
    }

    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task The_preview_says_what_will_be_done_and_changes_nothing(EngineFactory engines)
    {
        using var w = new World();
        w.Clone(Path.Combine("s1", "e1.bin"), Path.Combine("viejo", "e1.bin"));
        var before = Assertions.Files(w.Dst.Path);
        await using var engine = engines.Create(new EngineSetup());
        var target = await engine.AddTargetAsync(w.Dst.Path);

        var mirror = await engine.PreviewAsync([w.Show], target, Mode(SyncMode.Mirror));
        Assert.Null(mirror.Refused);
        Assert.Equal(["Show"], mirror.Scopes);
        Assert.Equal([In("extra.bin"), In("old", "deep", "x.bin"), In("viejo", "e1.bin")], mirror.Delete);
        Assert.Equal(90_000, mirror.DeleteBytes);
        Assert.Equal([In("b.bin"), In("s1", "e1.bin")], mirror.Copy);

        var sync = await engine.PreviewAsync([w.Show], target, Mode(SyncMode.Sync));
        Assert.Equal([$"{In("viejo", "e1.bin")} > {In("s1", "e1.bin")}"], sync.Move);
        Assert.Equal([In("b.bin")], sync.Copy);

        // Copiar no borra: ni sobrantes ni alcance; lo idéntico no cuenta; en la raíz no se rechaza.
        var copy = await engine.PreviewAsync([w.Show], target, new CopySetup());
        Assert.Equal((null, 0, 0, 2), (copy.Refused, copy.Scopes.Count, copy.Delete.Count, copy.Copy.Count));
        Assert.Null((await engine.PreviewAsync([w.Show], target, new CopySetup { Layout = Layout.OnlyFiles })).Refused);
        Assert.Equal(before, Assertions.Files(w.Dst.Path));
    }

    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task A_scope_that_is_the_root_of_the_device_is_refused_and_nothing_is_touched(EngineFactory engines)
    {
        using var w = new World();
        var before = Assertions.Files(w.Dst.Path);
        await using var engine = engines.Create(new EngineSetup());
        var target = await engine.AddTargetAsync(w.Dst.Path);
        var setup = Mode(SyncMode.Mirror) with { Layout = Layout.OnlyFiles };

        Assert.Equal("RootScope", (await engine.PreviewAsync([w.Show], target, setup)).Refused);
        var job = engine.Copy([w.Show], [target], setup);
        Assert.Equal(new Outcome(0, 0, 1, 0), await job.Completion.WaitAsync(Timeout, Ct));
        Assert.Equal(before, Assertions.Files(w.Dst.Path));
        Assert.Contains(await job.EventsAsync(), e => e is { Kind: "ItemFailed", Code: "RootScope" });
    }

    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Engine_files_hidden_files_and_loose_files_are_never_deleted(EngineFactory engines)
    {
        using var w = new World();
        w.Dst.File("Show/c.bin.xpart", 1_000, seed: 5);
        w.Dst.File("Show/.oculto", 1_000, seed: 4);
        var loose = w.Src.File("suelto.bin", 1_000, seed: 3);
        await using var engine = engines.Create(new EngineSetup());

        await engine.Copy([w.Show, loose], [await engine.AddTargetAsync(w.Dst.Path)], Mode(SyncMode.Mirror)).Completion.WaitAsync(Timeout, Ct);

        Assert.True(File.Exists(w.There("c.bin.xpart")));
        if (!OperatingSystem.IsWindows()) Assert.True(File.Exists(w.There(".oculto")));
        Assert.True(File.Exists(Path.Combine(w.Dst.Path, "suelto.bin")));
        Assert.False(File.Exists(w.There("extra.bin")));
        w.OutsideUntouched();
    }

    // Flujo 2: si el origen no se vio entero, lo que falta parecería que sobra. No se borra nada.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task If_part_of_the_origin_is_missing_nothing_is_deleted(EngineFactory engines)
    {
        using var w = new World();
        var before = Assertions.Files(w.Dst.Path);
        await using var engine = engines.Create(new EngineSetup());
        var job = engine.Copy([w.Show, Path.Combine(w.Src.Path, "no-existe")], [await engine.AddTargetAsync(w.Dst.Path)], Mode(SyncMode.Mirror));

        Assert.Equal(new Outcome(0, 0, 2, 0), await job.Completion.WaitAsync(Timeout, Ct));
        Assert.Contains(await job.EventsAsync(), e => e is { Kind: "ItemFailed", Code: "SourceIncomplete" });
        Assert.Equal(before, Assertions.Files(w.Dst.Path));
    }

    // Lo que no se pudo leer parecería que sobra (arreglado en el viejo el 21-12-2026).
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task An_unreadable_folder_in_the_origin_deletes_nothing(EngineFactory engines)
    {
        if (OperatingSystem.IsWindows()) Assert.Skip("Los permisos se quitan de otra forma en Windows.");
        using var w = new World();
        w.Clone(Path.Combine("s1", "e1.bin"), Path.Combine("s1", "e1.bin"));
        var before = Assertions.Files(w.Dst.Path);
        var locked = Path.Combine(w.Show, "s1");
        Permit(locked, UnixFileMode.None);
        try
        {
            await using var engine = engines.Create(new EngineSetup());
            var target = await engine.AddTargetAsync(w.Dst.Path);
            Assert.Equal("SourceIncomplete", (await engine.PreviewAsync([w.Show], target, Mode(SyncMode.Mirror))).Refused);
            await engine.Copy([w.Show], [target], Mode(SyncMode.Mirror)).Completion.WaitAsync(Timeout, Ct);
            Assert.Equal(before, Assertions.Files(w.Dst.Path));
        }
        finally { Permit(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); }
    }

    // Un enlace dentro del alcance lleva fuera de él; ni se sigue ni se borra (también arreglado en el viejo).
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task A_link_inside_the_folder_is_neither_followed_nor_deleted(EngineFactory engines)
    {
        if (OperatingSystem.IsWindows()) Assert.Skip("Crear enlaces pide permisos en Windows.");
        using var w = new World();
        using var elsewhere = new TempDir("elsewhere");
        var precious = elsewhere.File("fotos/unica.bin", 1_000);
        Directory.CreateSymbolicLink(w.There("enlace"), elsewhere.Path);
        await using var engine = engines.Create(new EngineSetup());

        await engine.Copy([w.Show], [await engine.AddTargetAsync(w.Dst.Path)], Mode(SyncMode.Mirror)).Completion.WaitAsync(Timeout, Ct);
        Assert.True(File.Exists(precious));
        Assert.True(Directory.Exists(w.There("enlace")));
        Assert.False(File.Exists(w.There("extra.bin")));
    }

    // Cancelada antes de que le toque: no se borra nada. Solo el nuevo: se retiene la tirada de delante en la
    // medida del espacio, que en el viejo va por otro camino.
    [Fact]
    public async Task A_mirror_cancelled_before_its_turn_deletes_nothing()
    {
        using var w = new World();
        using var hold = new ManualResetEventSlim();
        var before = Assertions.Files(w.Dst.Path);
        var first = w.Src.File("primera.bin", 1_000);
        await using var engine = Engines.Factories.Single(f => f.Name == "new").Create(new EngineSetup
        {
            FreeSpace = _ =>
            {
                hold.Wait(TimeSpan.FromSeconds(1.5), Ct);
                return null;
            },
        });
        var target = await engine.AddTargetAsync(w.Dst.Path);
        var ahead = engine.Copy([first], [target]);
        var mirror = engine.Copy([w.Show], [target], Mode(SyncMode.Mirror));
        await Task.Delay(300, Ct);                                            // recorrida, esperando su turno
        mirror.Cancel();
        hold.Set();

        Assert.Equal(new Outcome(0, 0, 0, 3), await mirror.Completion.WaitAsync(Timeout, Ct));
        await ahead.Completion.WaitAsync(Timeout, Ct);
        Assert.Equal([.. before.Append("primera.bin").Order(StringComparer.Ordinal)], Assertions.Files(w.Dst.Path));
    }

    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task What_cannot_be_deleted_is_a_failure_and_the_rest_is_done(EngineFactory engines)
    {
        if (OperatingSystem.IsWindows()) Assert.Skip("Los permisos se quitan de otra forma en Windows.");
        using var w = new World();
        var locked = w.There("old", "deep");
        Permit(locked, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            await using var engine = engines.Create(new EngineSetup());
            var job = engine.Copy([w.Show], [await engine.AddTargetAsync(w.Dst.Path)], Mode(SyncMode.Mirror));
            Assert.Equal(new Outcome(2, 1, 1, 0), await job.Completion.WaitAsync(Timeout, Ct));
            Assert.Contains(await job.EventsAsync(), e => e is { Kind: "ItemFailed", Code: "DeleteFailed" });
            Assert.True(File.Exists(Path.Combine(locked, "x.bin")));
            Assert.False(File.Exists(w.There("extra.bin")));
        }
        finally { Permit(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); }
    }

    // Lo que otra tirada lleva hacia esa carpeta no sobra, aunque no esté en lo tirado.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task What_another_drop_is_taking_there_is_not_touched(EngineFactory engines)
    {
        using var w = new World();
        using var more = new TempDir("more");
        more.File("Show/extra.bin", 20_000, seed: 77);
        await using var engine = engines.Create(new EngineSetup());
        var target = await engine.AddTargetAsync(w.Dst.Path);
        engine.Pause(target);
        var other = engine.Copy([Path.Combine(more.Path, "Show")], [target]);
        await WaitUntilAsync(async () => await engine.WorkCountAsync(target) == 1, "la otra en cola");
        var mirror = engine.Copy([w.Show], [target], Mode(SyncMode.Mirror));
        await WaitUntilAsync(async () => (await engine.WorkAsync(target)).Any(r => r.Path == In("b.bin")), "el espejo en cola");
        Assert.True(File.Exists(w.There("extra.bin")));
        Assert.False(File.Exists(w.There("old", "deep", "x.bin")));

        engine.Resume(target);
        Assert.Equal(1, (await other.Completion.WaitAsync(Timeout, Ct)).Completed);
        Assert.Equal(2, (await mirror.Completion.WaitAsync(Timeout, Ct)).Completed);
        Assertions.SameFile(Path.Combine(more.Path, "Show", "extra.bin"), w.There("extra.bin"));
    }

    // Lo que la sesión dejó y el espejo borra o mueve: los contadores dicen lo que hay.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task What_is_deleted_or_moved_leaves_the_counters_right(EngineFactory engines)
    {
        using var w = new World();
        File.Delete(w.There("a.bin"));                                       // que lo deje todo la sesión
        await using var engine = engines.Create(new EngineSetup());
        var target = await engine.AddTargetAsync(w.Dst.Path);
        await engine.Copy([w.Show], [target]).Completion.WaitAsync(Timeout, Ct);
        Assert.Equal(3, (await engine.DeliveredAsync(target)).Count);

        File.Delete(Path.Combine(w.Show, "b.bin"));
        Directory.Move(Path.Combine(w.Show, "s1"), Path.Combine(w.Show, "s2"));
        await engine.Copy([w.Show], [target], Mode(SyncMode.Sync)).Completion.WaitAsync(Timeout, Ct);

        Assertions.SameTree(w.Show, w.There());
        Assert.Equal([In("a.bin"), In("s2", "e1.bin")], await engine.DeliveredAsync(target));
        Assert.Equal([In("a.bin"), In("s2", "e1.bin")], (await engine.WorkAsync(target)).Select(r => r.Path).Order(StringComparer.Ordinal));
    }

    // El espejo hace sitio antes de copiar: lo que no cabía con lo sobrante, cabe.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task The_space_is_measured_after_deleting(EngineFactory engines)
    {
        using var w = new World();
        w.Dst.File("Show/enorme.bin", 500_000, seed: 5);
        long Free(string root) => 650_000 - Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Sum(f => { try { return new FileInfo(f).Length; } catch (IOException) { return 0; } });
        await using var engine = engines.Create(new EngineSetup { FreeSpace = root => Free(root) });

        Assert.Equal(new Outcome(2, 1, 0, 0), await engine.Copy([w.Show], [await engine.AddTargetAsync(w.Dst.Path)], Mode(SyncMode.Mirror)).Completion.WaitAsync(Timeout, Ct));
        Assertions.SameTree(w.Show, w.There());
    }

    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Moving_and_deleting_on_the_target_do_not_mix(EngineFactory engines)
    {
        using var w = new World();
        await using var engine = engines.Create(new EngineSetup());
        var target = await engine.AddTargetAsync(w.Dst.Path);
        Assert.Throws<ArgumentException>(() => { engine.Copy([w.Show], [target], Mode(SyncMode.Mirror) with { Move = true }); });
    }
}
