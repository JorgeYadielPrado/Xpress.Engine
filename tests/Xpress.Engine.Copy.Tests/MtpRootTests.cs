namespace Xpress.Engine.Copy.Tests;

/// <summary>
/// Un destino cuya raíz no es una carpeta de este equipo sino una dirección (<c>mtp://serie/almacén/</c>):
/// sus rutas son <c>mtp://serie/almacén/Show/e0.bin</c> en todo lo que cuenta el engine (eventos,
/// explorador, mover, espejo, quitar), nunca una ruta inventada a partir de la carpeta actual.
/// </summary>
public sealed class MtpRootTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private const string Root = "mtp://SERIE123/SID-%7B10001%7D/";

    /// <summary>Un dispositivo remoto con explorador, guardado en una carpeta temporal, con raíz URI.</summary>
    private sealed class UriDevice(string folder) : ITargetDriver, ITargetBrowser
    {
        private readonly FileSystemTargetDriver _disk = new(folder);

        public string Root => MtpRootTests.Root;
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
        public IReadOnlyList<TargetEntry>? List(string path, bool recursive = false, bool hidden = false) => _disk.List(path, recursive, hidden);
        public TargetEntry? Entry(string path) => _disk.Entry(path);
        public (long Free, long Total)? Space() => _disk.Space();
        public void CreateFolder(string path) => _disk.CreateFolder(path);
        public void Move(string from, string to) => _disk.Move(from, to);
        public void Delete(string path) => _disk.Delete(path);
    }

    private static string MakeShow(TempDir src, int files = 3)
    {
        for (var i = 0; i < files; i++) src.File($"Show/sub/e{i}.bin", 40_000, seed: i);
        return Path.Combine(src.Path, "Show");
    }

    /// <summary>Ninguna ruta de destino contada por el engine sale de la raíz URI.</summary>
    private static void AllUnderRoot(EventLog log)
    {
        foreach (var path in log.Of<FileCompleted>().Select(c => c.Transfer.DestinationPath))
        {
            Assert.StartsWith(Root, path, StringComparison.Ordinal);
            Assert.DoesNotContain('\\', path);
            Assert.DoesNotContain(Environment.CurrentDirectory, path, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task What_is_queued_inside_a_folder_shows_as_that_folder_not_as_files_here()
    {
        using var src = new TempDir("src");
        using var disk = new TempDir("disk");
        var show = MakeShow(src);
        var device = new UriDevice(disk.Path);
        await using var engine = CopyEngine.Create();
        var target = engine.AddTarget(device);
        target.Pause();
        var job = engine.Copy([show], [target]);
        var limit = DateTime.UtcNow + Timeout;
        while (engine.GetSnapshot().Targets.Single().FilesTotal < 3 && DateTime.UtcNow < limit) await Task.Delay(20, Ct);

        // En cualquier sistema (también en Windows, donde el separador es «\»), lo que va a Show/sub se ve
        // como la carpeta Show con su pendiente, no como ficheros con la ruta en el nombre.
        var root = target.Explorer.Browse("").Entries;
        var folder = Assert.Single(root);
        Assert.Equal("Show", folder.Name);
        Assert.True(folder.IsFolder);
        Assert.Equal(3, folder.Pending);
        var sub = Assert.Single(target.Explorer.Browse("Show").Entries);
        Assert.Equal(("sub", true, 3), (sub.Name, sub.IsFolder, sub.Pending));
        Assert.Equal(3, target.Explorer.Browse("Show/sub").Entries.Count(e => !e.IsFolder && !e.Name.Contains('/')));

        target.Resume();
        Assert.Equal(0, (await job.Completion.WaitAsync(Timeout, Ct)).Failed);
    }

    [Fact]
    public async Task Copying_to_a_phone_gives_destination_paths_under_its_uri()
    {
        using var src = new TempDir("src");
        var show = MakeShow(src);
        var phone = new FakeMtpDriver(root: Root);
        await using var engine = CopyEngine.Create();
        await using var log = await EventLog.StartAsync(engine);
        var target = engine.AddTarget(phone);

        var result = await engine.Copy([show], [target]).Completion.WaitAsync(Timeout, Ct);

        Assert.Equal(0, result.Failed);
        Assert.Equal(Root, target.Root);
        await log.WaitForAsync(_ => log.Of<FileCompleted>().Count() == 3);
        AllUnderRoot(log);
        Assert.Contains(log.Of<FileCompleted>(), c => c.Transfer.DestinationPath == Root + "Show/sub/e0.bin");
        Assert.Equal(File.ReadAllBytes(Path.Combine(show, "sub", "e1.bin")), phone.Files["Show/sub/e1.bin"]);
    }

    [Fact]
    public async Task Moving_to_a_phone_with_a_uri_root_removes_the_source()
    {
        using var src = new TempDir("src");
        var show = MakeShow(src);
        var phone = new FakeMtpDriver(root: Root);
        await using var engine = CopyEngine.Create(null, new EngineServices { RecycleBin = null });
        var target = engine.AddTarget(phone);

        var result = await engine.Copy([show], [target], new CopyOptions { Move = new MoveOptions { Removal = SourceRemoval.Delete } })
            .Completion.WaitAsync(Timeout, Ct);

        Assert.Equal(3, result.SourcesRemoved);
        Assert.Equal(3, phone.Files.Count);
    }

    [Fact]
    public async Task Mirror_explorer_and_removal_work_on_a_uri_root()
    {
        using var src = new TempDir("src");
        using var disk = new TempDir("disk");
        var show = MakeShow(src);
        disk.File("Show/sobra.bin", 1_000, seed: 9);
        var device = new UriDevice(disk.Path);
        await using var engine = CopyEngine.Create();
        await using var log = await EventLog.StartAsync(engine);
        var target = engine.AddTarget(device);

        // Espejo: lo que sobra se borra, lo de la tirada llega.
        var result = await engine.Copy([show], [target], new CopyOptions { Mode = CopyMode.Mirror }).Completion.WaitAsync(Timeout, Ct);
        Assert.Equal(0, result.Failed);
        Assert.False(File.Exists(Path.Combine(disk.Path, "Show", "sobra.bin")));
        Assertions.SameTree(show, Path.Combine(disk.Path, "Show"));
        AllUnderRoot(log);
        await log.WaitForAsync(e => e is FileDeleted { Path: var p } && p.EndsWith("sobra.bin", StringComparison.Ordinal));

        // El explorador entra, renombra y borra con rutas dentro del destino.
        var names = target.Explorer.Browse("Show/sub").Entries.Select(e => e.Name).Order(StringComparer.Ordinal);
        Assert.Equal(["e0.bin", "e1.bin", "e2.bin"], names);
        target.Explorer.Rename("Show/sub/e0.bin", "cero.bin");
        Assert.True(File.Exists(Path.Combine(disk.Path, "Show", "sub", "cero.bin")));
        target.Explorer.Delete(["Show/sub/cero.bin"], cancellationToken: Ct);
        Assert.False(File.Exists(Path.Combine(disk.Path, "Show", "sub", "cero.bin")));

        // Quitar tirando: lo que queda de la tirada se va, con su carpeta.
        var plan = Assert.Single(engine.PlanRemoval([show], [target], new CopyOptions()));
        Assert.Null(plan.Refused);
        Assert.Equal(2, plan.Remove.Count);
        var done = await target.Explorer.RemoveDroppedAsync(plan, cancellationToken: Ct);
        Assert.Equal(2, done.Files);
        Assert.False(Directory.Exists(Path.Combine(disk.Path, "Show", "sub")));
    }
}
