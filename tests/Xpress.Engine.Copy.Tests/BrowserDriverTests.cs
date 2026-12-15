namespace Xpress.Engine.Copy.Tests;

/// <summary>
/// El explorador en un destino que no es una carpeta de este equipo (un disco de otro equipo): todo
/// pasa por el <see cref="ITargetBrowser"/> del driver, con el mismo estado de cada fichero y los
/// mismos contadores que en un disco local.
/// </summary>
public sealed class BrowserDriverTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Una carpeta de verdad detrás de una raíz que no existe, sin <c>FileSystem</c>: como un disco de otro equipo.</summary>
    private sealed class RemoteLike(string folder) : ITargetDriver, ITargetBrowser
    {
        private readonly FileSystemTargetDriver _disk = new(folder);

        public string Root { get; } = Path.Combine(Path.GetTempPath(), "xpress-remote-like-" + Guid.NewGuid().ToString("N")[..8]);
        public int Lists;

        public TargetDriverCapabilities Capabilities { get; } = new()
        {
            WritesInChunks = true, WritesAtOffset = false, Renames = true, SetsDate = true, Unbuffered = false, FileSystem = false,
        };
        public bool RootExists() => _disk.RootExists();
        public bool Responds() => _disk.Responds();
        public long? FreeSpace() => _disk.FreeSpace();
        public IReadOnlyList<TargetFileStat?> Stat(IReadOnlyList<string> paths) => _disk.Stat(paths);
        public ITargetPart OpenPart(TargetPartRequest request, Action<string>? abandoned = null) => _disk.OpenPart(request with { WriteMode = WriteMode.Buffered }, abandoned);
        public bool DeletePart(string path) => _disk.DeletePart(path);
        public Guid? ReadMarker() => _disk.ReadMarker();
        public void WriteMarker(Guid sessionId) => _disk.WriteMarker(sessionId);
        public void DeleteMarker() => _disk.DeleteMarker();

        public IReadOnlyList<TargetEntry>? List(string folder, bool recursive = false, bool hidden = false)
        {
            Interlocked.Increment(ref Lists);
            return _disk.List(folder, recursive, hidden);
        }
        /// <summary>Para hacer de dispositivo ocupado: contesta en lugar de leer.</summary>
        public Func<string, TargetListing>? Busy;
        public TargetListing Browse(string folder) => Busy?.Invoke(folder) ?? new TargetListing(List(folder));
        public TargetEntry? Entry(string path) => _disk.Entry(path);
        public (long Free, long Total)? Space() => _disk.Space();
        public void CreateFolder(string path) => _disk.CreateFolder(path);
        public void Move(string from, string to) => _disk.Move(from, to);
        public void Delete(string path) => _disk.Delete(path);
    }

    [Fact]
    public async Task The_explorer_works_through_the_driver_with_the_same_states_and_counters()
    {
        using var src = new TempDir("src");
        using var disk = new TempDir("disk");
        for (var i = 0; i < 3; i++) src.File($"Show/e{i}.bin", 50_000, seed: i);
        var show = Path.Combine(src.Path, "Show");
        var remote = new RemoteLike(disk.Path);

        await using var engine = CopyEngine.Create();
        await using var log = await EventLog.StartAsync(engine);
        var target = engine.AddTarget(remote);
        var options = new CopyOptions { Structure = Structure.KeepFolder };
        await engine.Copy([show], [target], options).Completion.WaitAsync(Timeout, Ct);
        Assert.False(Directory.Exists(remote.Root));   // nunca se abre la raíz por su cuenta

        // Mirar: la carpeta y sus ficheros entregados, del driver.
        var root = target.Explorer.Browse();
        var folder = Assert.Single(root.Entries);
        Assert.True(folder.IsFolder);
        Assert.Equal("Show", folder.Name);
        Assert.True(root.Free > 0 && root.Total > 0);
        var files = target.Explorer.Browse("Show").Entries;
        Assert.Equal(["e0.bin", "e1.bin", "e2.bin"], files.Select(e => e.Name));
        Assert.All(files, e => Assert.Equal((EntryState.Delivered, 50_000L), (e.State, e.Length)));
        Assert.True(remote.Lists > 0);
        Assert.Throws<ArgumentException>(() => target.Explorer.Browse(".."));
        Assert.Throws<InvalidOperationException>(() => target.Explorer.Delete([""], cancellationToken: TestContext.Current.CancellationToken));

        // Buscar, carpeta nueva y renombrar.
        Assert.Equal(Path.Combine("Show", "e2.bin"), Assert.Single(target.Explorer.Search("E2", "", 10, Ct).Entries).Path);
        Assert.Equal("Nueva", target.Explorer.CreateFolder("", "Nueva"));
        Assert.True(Directory.Exists(Path.Combine(disk.Path, "Nueva")));
        Assert.Throws<IOException>(() => target.Explorer.CreateFolder("", "Nueva"));
        Assert.Equal(Path.Combine("Show", "uno.bin"), target.Explorer.Rename(Path.Combine("Show", "e0.bin"), "uno.bin"));
        Assert.True(File.Exists(Path.Combine(disk.Path, "Show", "uno.bin")));
        Assert.Contains(target.Explorer.Browse("Show").Entries, e => e is { Name: "uno.bin", State: EntryState.Delivered });

        // Borrar: lo borrado deja de contar.
        var result = target.Explorer.Delete([Path.Combine("Show", "e1.bin"), "Nueva"], cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal((1, 50_000L), (result.Files, result.Bytes));
        Assert.Empty(result.Failed);
        Assert.False(File.Exists(Path.Combine(disk.Path, "Show", "e1.bin")));
        Assert.False(Directory.Exists(Path.Combine(disk.Path, "Nueva")));
        var stats = engine.GetSnapshot().Targets.Single();
        Assert.Equal((2, 100_000L), (stats.FilesDone, stats.BytesDone));
        await log.WaitForAsync(e => e is FileDeleted { Path: var p } && p.EndsWith("e1.bin"));

        // Una carpeta entera, también lo oculto de dentro.
        File.WriteAllText(Path.Combine(disk.Path, "Show", ".oculto"), "x");
        var all = target.Explorer.Delete(["Show"], cancellationToken: TestContext.Current.CancellationToken);
        Assert.Empty(all.Failed);
        Assert.False(Directory.Exists(Path.Combine(disk.Path, "Show")));
        Assert.Equal(0, engine.GetSnapshot().Targets.Single().FilesDone);
    }

    [Fact]
    public async Task A_driver_that_cannot_browse_is_refused_clearly()
    {
        await using var engine = CopyEngine.Create();
        var target = engine.AddTarget(new FakeMtpDriver());
        Assert.Throws<NotSupportedException>(() => target.Explorer.Browse());
    }

    [Fact]
    public async Task A_busy_device_shows_what_it_saw_last_or_says_it_is_busy()
    {
        using var disk = new TempDir("disk");
        disk.File("Show/uno.bin", 1_000, seed: 1);
        var remote = new RemoteLike(disk.Path);
        await using var engine = CopyEngine.Create();
        var target = engine.AddTarget(remote);

        Assert.False(target.Explorer.Browse("Show").FromCache);

        var seen = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
        remote.Busy = _ => new TargetListing([new TargetEntry("Show/visto.bin", false, 5, seen)], FromCache: true, AsOf: seen);
        var cached = target.Explorer.Browse("Show");
        Assert.True(cached.FromCache);
        Assert.Equal(seen, cached.AsOf);
        Assert.Equal(["visto.bin"], cached.Entries.Select(e => e.Name));

        remote.Busy = _ => throw EngineErrors.Reason(ReasonCode.TargetBusy, remote.Root, "video.mp4");
        var busy = Assert.ThrowsAny<IOException>(() => target.Explorer.Browse("Otra"));
        Assert.Equal(ReasonCode.TargetBusy, EngineErrors.ReasonOf(busy));
        Assert.Contains("video.mp4", busy.Message);
    }

    [Fact]
    public async Task Mirror_through_the_driver_deletes_what_is_left_over_and_its_empty_folders()
    {
        using var src = new TempDir("src");
        using var disk = new TempDir("disk");
        for (var i = 0; i < 3; i++) src.File($"Show/e{i}.bin", 50_000, seed: i);
        var show = Path.Combine(src.Path, "Show");
        // En el «dispositivo» sobra un fichero y una carpeta entera; lo de fuera del alcance no se toca.
        disk.File("Show/sobra.bin", 1_000, seed: 9);
        disk.File("Show/vieja/otro.bin", 1_000, seed: 8);
        disk.File("Fuera/queda.bin", 1_000, seed: 7);
        var remote = new RemoteLike(disk.Path);
        await using var engine = CopyEngine.Create();
        await using var log = await EventLog.StartAsync(engine);
        var target = engine.AddTarget(remote);

        var result = await engine.Copy([show], [target], new CopyOptions { Mode = CopyMode.Mirror }).Completion.WaitAsync(Timeout, Ct);

        Assert.Equal(0, result.Failed);
        Assertions.SameTree(show, Path.Combine(disk.Path, "Show"));
        Assert.False(Directory.Exists(Path.Combine(disk.Path, "Show", "vieja")));
        Assert.True(File.Exists(Path.Combine(disk.Path, "Fuera", "queda.bin")));
        await log.WaitForAsync(e => log.Of<FileDeleted>().Count() == 2);
    }

    [Fact]
    public async Task Sync_through_the_driver_copies_instead_of_moving_across_folders()
    {
        using var src = new TempDir("src");
        using var disk = new TempDir("disk");
        src.File("Show/s1/e1.bin", 50_000, seed: 1);
        var show = Path.Combine(src.Path, "Show");
        // Ya está, pero en otra carpeta: un driver solo renombra dentro de la misma, así que se copia y el viejo se borra.
        Directory.CreateDirectory(Path.Combine(disk.Path, "Show", "viejo"));
        File.Copy(Path.Combine(show, "s1", "e1.bin"), Path.Combine(disk.Path, "Show", "viejo", "e1.bin"));
        var remote = new RemoteLike(disk.Path);
        await using var engine = CopyEngine.Create();
        var target = engine.AddTarget(remote);

        var result = await engine.Copy([show], [target], new CopyOptions { Mode = CopyMode.Sync }).Completion.WaitAsync(Timeout, Ct);

        Assert.Equal(0, result.Failed);
        Assertions.SameTree(show, Path.Combine(disk.Path, "Show"));
        Assert.False(Directory.Exists(Path.Combine(disk.Path, "Show", "viejo")));
    }

    [Fact]
    public async Task Removing_a_drop_through_the_driver_deletes_only_the_same_files()
    {
        using var src = new TempDir("src");
        using var disk = new TempDir("disk");
        for (var i = 0; i < 3; i++) src.File($"Show/sub/e{i}.bin", 50_000, seed: i);
        var show = Path.Combine(src.Path, "Show");
        var remote = new RemoteLike(disk.Path);
        await using var engine = CopyEngine.Create();
        var target = engine.AddTarget(remote);
        await engine.Copy([show], [target]).Completion.WaitAsync(Timeout, Ct);
        // Uno lo cambiaron en el dispositivo: ya no es el mismo y se queda.
        File.WriteAllBytes(Path.Combine(disk.Path, "Show", "sub", "e2.bin"), [1, 2, 3]);

        var plan = Assert.Single(engine.PlanRemoval([show], [target], new CopyOptions()));
        Assert.Null(plan.Refused);
        Assert.Equal(2, plan.Remove.Count);
        Assert.Single(plan.Different);
        var done = await target.Explorer.RemoveDroppedAsync(plan, cancellationToken: Ct);

        Assert.Equal(2, done.Files);
        Assert.Equal(["e2.bin"], Directory.GetFiles(Path.Combine(disk.Path, "Show", "sub")).Select(Path.GetFileName));
    }
}
