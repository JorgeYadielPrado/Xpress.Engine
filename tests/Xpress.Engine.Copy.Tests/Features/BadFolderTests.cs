using static Xpress.Engine.Copy.Tests.Phones.PhoneKit;

namespace Xpress.Engine.Copy.Tests.Features;

/// <summary>Carpetas de origen que no se dejan leer, que están dañadas, que se van a mitad o que se contienen a sí mismas por un enlace.</summary>
public sealed class BadFolderTests
{
    private const string _rota = "Rota";

    /// <summary>Copia todo; al mirar algo, hace lo que diga la prueba.</summary>
    private sealed class Watched(Action<string> look) : IFileFilter
    {
        public bool IncludeFolder(string fullPath, FileAttributes attributes) => true;

        public bool IncludeFile(string fullPath, FileAttributes attributes, long length)
        {
            look(fullPath);
            return true;
        }
    }

    private sealed class Disk(string root) : IVolumes
    {
        public string RootOf(string path) => path.StartsWith(root, StringComparison.Ordinal) ? root : "/";
    }

    private static void Link(string path, string to)
    {
        try
        {
            Directory.CreateSymbolicLink(path, to);
        }
        catch (IOException) when (OperatingSystem.IsWindows()) { Assert.Skip("Windows no deja crear enlaces sin permiso"); }
    }

    [Fact]
    public async Task A_folder_that_cannot_be_read_is_said_and_the_rest_is_copied()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "los permisos se quitan de otra forma");
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        src.File("Show/x.bin", 1000);
        src.File("Show/Cerrada/y.bin", 1000);
        src.File("Show/Otra/z.bin", 1000);
        var closed = Path.Combine(src.Path, "Show", "Cerrada");
        await using var engine = CopyEngine.Create();
        var log = Log(engine);
        var target = await engine.AddTargetAsync(dst.Path);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(closed, UnixFileMode.None);
        }

        try
        {
            var result = await engine.Copy([Path.Combine(src.Path, "Show")], [target]).Ends();
            Assert.Equal((2, 1), (result.Completed, result.Failed));
            await UntilAsync(() => log.OfType<JobFinished>().Any(), "avisa del final");
            Assert.Equal("Cerrada", Path.GetFileName(Assert.Single(log.OfType<ItemFailed>()).Path));
        }
        finally
        {
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(closed, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }
    }

    [Fact]
    public async Task A_damaged_folder_does_not_spoil_the_others()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        string[] all = ["Antes", _rota, "Seguro"];
        foreach (var name in all)
        {
            src.File($"{name}/{name}.bin", 1000);
        }

        await using var engine = CopyEngine.Create(new EngineOptions(), new EngineServices
        {
            Filter = new Watched(path =>
            {
                if (Path.GetFileName(Path.GetDirectoryName(path)) == _rota)
                {
                    throw new IOException("dañada");
                }
            }),
        });
        var log = Log(engine);
        var target = await engine.AddTargetAsync(dst.Path);
        var result = await engine.Copy([.. all.Select(n => Path.Combine(src.Path, n))], [target]).Ends();
        Assert.Equal((2, 1), (result.Completed, result.Failed));
        await UntilAsync(() => log.OfType<JobFinished>().Any(), "avisa del final");
        Assert.Equal(_rota, Path.GetFileName(Assert.Single(log.OfType<ItemFailed>()).Path));
    }

    [Fact]
    public async Task A_disk_that_leaves_while_it_is_looked_at_is_waited_for()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "No deja mover una carpeta que se está mirando.");
        using var pc = new TempDir("pc");
        using var dst = new TempDir("dst");
        pc.File("E/Show/a.bin", 1000);
        pc.File("E/Show/b.bin", 1000);
        var disk = Path.Combine(pc.Path, "E");
        var pulled = 0;
        await using var engine = CopyEngine.Create(new EngineOptions { Timings = new EngineTimings { SourceProbeEvery = TimeSpan.FromMilliseconds(50) } }, new EngineServices
        {
            Volumes = new Disk(disk),
            Filter = new Watched(_ =>
            {
                if (Interlocked.Exchange(ref pulled, 1) == 0)
                {
                    Directory.Move(disk, disk + "-fuera");
                    throw new IOException("ya no está");
                }
            }),
        });
        var log = Log(engine);
        var target = await engine.AddTargetAsync(dst.Path);
        var job = engine.Copy([Path.Combine(disk, "Show")], [target]);
        await UntilAsync(() => log.OfType<SourceAvailability>().Any(a => a.IsAway), "se dice cuál falta");
        Directory.Move(disk + "-fuera", disk);
        var result = await job.Ends();
        Assert.Equal((2, 0), (result.Completed, result.Failed));
    }

    // «vuelta» lleva a la de encima; «lejos» y «cerca», cada una a donde está la otra. Un enlace normal se sigue, como siempre.
    [Fact]
    public async Task Links_that_go_round_are_followed_once()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        src.File("Show/x.bin", 1000);
        src.File("Fuera/y.bin", 1000);
        Link(Path.Combine(src.Path, "Show", "vuelta"), src.Path);
        Link(Path.Combine(src.Path, "Show", "lejos"), Path.Combine(src.Path, "Fuera"));
        Link(Path.Combine(src.Path, "Fuera", "cerca"), Path.Combine(src.Path, "Show"));
        await using var engine = CopyEngine.Create();
        var target = await engine.AddTargetAsync(dst.Path);
        var result = await engine.Copy([Path.Combine(src.Path, "Show")], [target]).Ends();
        Assert.Equal((2, 0), (result.Completed, result.Failed));
        Assert.Equal(["Show/lejos/y.bin", "Show/x.bin"], Assertions.Files(dst.Path).Select(f => f.Replace('\\', '/')).Where(f => f.EndsWith(".bin", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
    }
}
