using System.Diagnostics;
using System.Text;
using Xpress.Engine.Copy.Next.Platforms;

namespace Xpress.Engine.Copy.Next.Tests.Oracle.Scenarios;

/// <summary>
/// Nombres con acentos en un disco exFAT de verdad (una imagen), en macOS: el sistema los lista descompuestos y
/// por ese nombre no los borra ni da error. Lo que el motor dice que quitó, no está. Se mira siempre listando la
/// carpeta, que es lo que ve la persona. Solo el motor nuevo: el viejo dice que los quitó y siguen ahí.
/// </summary>
public sealed class AccentedNamesScenarios
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static IEngineUnderTest Create() => Engines.Factories.Single(f => f.Name == "new").Create(new EngineSetup());
    /// <summary>Termina así; si no, el fallo dice todo lo que vio el motor (una vez falló a ratos y no se supo por qué).</summary>
    private static async Task EndsAsync(IEngineUnderTest engine, IJobUnderTest job, Outcome expected)
    {
        var done = await Task.WhenAny(job.Completion, Task.Delay(Timeout, Ct)) == job.Completion ? await job.Completion : null;
        Assert.True(done == expected, $"Esperado {expected}\nTerminó {done?.ToString() ?? "no"}\n{string.Join('\n', engine.Seen)}");
    }

    private const string Untouchable = "\u0958.txt";   // ni compuesto ni descompuesto vuelve a ser el que se escribió

    [Fact]
    public async Task Deleting_by_the_listed_name_deletes_or_says_it_did_not()
    {
        await using var disk = await ExFatDisk.CreateAsync();
        foreach (var name in new[] { "Canción.txt", "Canción.txt".Normalize(NormalizationForm.FormD), "\uFEFFmañana.txt", "normal.txt" })
        {
            disk.File(name);
            Assert.True(Platform.Current.DeleteFile(Assert.Single(disk.Listed(""))));
            Assert.Empty(disk.Listed(""));
        }
        Directory.CreateDirectory(Path.Combine(disk.Root, "Álbum"));
        Assert.True(Platform.Current.DeleteEmptyFolder(Assert.Single(disk.Listed(""))));
        Assert.Empty(disk.Listed(""));
        Assert.True(Platform.Current.DeleteFile(Path.Combine(disk.Root, "no está.txt")));

        disk.File(Untouchable);
        Assert.False(Platform.Current.DeleteFile(Assert.Single(disk.Listed(""))));
        Assert.Single(disk.Listed(""));
    }

    [Fact]
    public async Task Mirror_removes_what_it_says_it_removed()
    {
        await using var disk = await ExFatDisk.CreateAsync();
        using var src = new TempDir("src");
        src.File("Show/Canción.txt", 5_000);
        disk.File("Show/Canción vieja.txt");
        disk.File("Show/Álbum/ñu.txt");
        await using var engine = Create();
        var job = engine.Copy([Path.Combine(src.Path, "Show")], [await engine.AddTargetAsync(disk.Root)], new CopySetup { Mode = SyncMode.Mirror });
        await job.Completion.WaitAsync(Timeout, Ct);

        Assert.Equal(["Canción.txt"], disk.Listed("Show").Select(f => Path.GetFileName(f).Normalize()));
        Assert.Equal(2, (await job.EventsAsync()).Count(e => e.Kind == "FileDeleted"));
    }

    [Fact]
    public async Task Sync_moves_an_accented_file_to_its_place()
    {
        await using var disk = await ExFatDisk.CreateAsync();
        using var src = new TempDir("src");
        var file = src.File("Show/Año/Canción.txt", 5_000);
        File.SetLastWriteTimeUtc(disk.File("Show/ayer/Canción.txt", File.ReadAllBytes(file)), File.GetLastWriteTimeUtc(file));
        await using var engine = Create();
        var job = engine.Copy([Path.Combine(src.Path, "Show")], [await engine.AddTargetAsync(disk.Root)], new CopySetup { Mode = SyncMode.Sync });
        await job.Completion.WaitAsync(Timeout, Ct);

        Assert.Single(await job.EventsAsync(), e => e.Kind == "FileMoved");
        Assert.Equal(["Año"], disk.Listed("Show").Select(f => Path.GetFileName(f).Normalize()));
        Assert.Single(disk.Listed("Show/Año"));
    }

    [Fact]
    public async Task Moving_from_the_disk_removes_the_sources_and_their_folders()
    {
        await using var disk = await ExFatDisk.CreateAsync();
        using var a = new TempDir("a");
        disk.File("Show/Álbum/Canción.txt");
        disk.File("Show/normal.txt");
        await using var engine = Create();
        var job = engine.Copy([Path.Combine(disk.Root, "Show")], [await engine.AddTargetAsync(a.Path)], new CopySetup { Move = true });

        await EndsAsync(engine, job, new Outcome(2, 0, 0, 0, Removed: 2));
        Assert.Empty(disk.Listed(""));
        Assert.Equal(2, Assertions.Files(a.Path).Count);
    }

    // No hay forma de borrarlo por el nombre que da el disco: se queda, y se dice.
    [Fact]
    public async Task A_source_that_cannot_be_removed_is_reported_as_kept()
    {
        await using var disk = await ExFatDisk.CreateAsync();
        using var a = new TempDir("a");
        disk.File("Show/" + Untouchable);
        await using var engine = Create();
        var job = engine.Copy([Path.Combine(disk.Root, "Show")], [await engine.AddTargetAsync(a.Path)], new CopySetup { Move = true });

        await EndsAsync(engine, job, new Outcome(1, 0, 0, 0, Kept: 1));
        Assert.Single(disk.Listed("Show"));
    }

    // El mismo fichero desde el exFAT (que lo lista descompuesto) y desde el disco del Mac: es uno.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_same_file_from_two_disks_that_write_accents_differently_goes_once(bool samePath)
    {
        await using var disk = await ExFatDisk.CreateAsync();
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        var here = src.File("Show/Canción.txt", 5_000);
        File.SetLastWriteTimeUtc(disk.File("Show/Canción.txt", File.ReadAllBytes(here)), File.GetLastWriteTimeUtc(here));
        await using var engine = Create();
        var target = await engine.AddTargetAsync(a.Path);
        engine.Pause(target);
        var first = engine.Copy([here], [target]);
        var second = engine.Copy([samePath ? Assert.Single(disk.Listed("Show")) : Path.Combine(disk.Root, "Show")], [target]);
        await second.Completion.WaitAsync(Timeout, Ct);                      // con el primero aún esperando
        engine.Resume(target);

        await EndsAsync(engine, first, new Outcome(1, 0, 0, 0));
        await EndsAsync(engine, second, new Outcome(0, 1, 0, 0));
        Assert.Equal(samePath ? "AlreadyQueued" : "AlreadyOnTarget", Assert.Single(await second.EventsAsync(), e => e.Kind == "FileSkipped").Code);
        Assert.Equal(["Canción.txt"], Assertions.Files(a.Path).Select(f => f.Normalize()));
    }

    // Lo que dejó a medias un apagón se limpia al volver a entrar en la carpeta.
    [Fact]
    public async Task An_orphan_partial_is_cleaned()
    {
        await using var disk = await ExFatDisk.CreateAsync();
        using var src = new TempDir("src");
        disk.File("Canción.txt.0123abcd.xpart");
        await using var engine = Create();
        await engine.Copy([src.File("otra.txt", 5_000)], [await engine.AddTargetAsync(disk.Root)]).Completion.WaitAsync(Timeout, Ct);
        Assert.Equal(["otra.txt"], disk.Listed("").Select(Path.GetFileName));
    }

    /// <summary>Una imagen exFAT montada en una carpeta temporal.</summary>
    private sealed class ExFatDisk(TempDir home) : IAsyncDisposable
    {
        public string Root { get; } = Path.Combine(home.Path, "disk");

        public static async Task<ExFatDisk> CreateAsync()
        {
            Assert.SkipUnless(OperatingSystem.IsMacOS(), "Es cosa de macOS con exFAT");
            var home = new TempDir("exfat");
            var disk = new ExFatDisk(home);
            var image = Path.Combine(home.Path, "disk.dmg");
            Directory.CreateDirectory(disk.Root);
            await RunAsync("create", "-size", "64m", "-fs", "ExFAT", "-volname", "XPACCENT", "-o", image);
            await RunAsync("attach", image, "-nobrowse", "-mountpoint", disk.Root);
            return disk;
        }

        public string File(string relative, byte[]? content = null)
        {
            var path = Path.Combine(Root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            System.IO.File.WriteAllBytes(path, content ?? [1, 2, 3]);
            return path;
        }

        /// <summary>Lo que hay en una carpeta, con el nombre que da el disco y sin lo oculto del sistema.</summary>
        public List<string> Listed(string folder) =>
            [.. Directory.EnumerateFileSystemEntries(Path.Combine(Root, folder)).Where(e => !Path.GetFileName(e).StartsWith('.'))];

        private static async Task RunAsync(params string[] args)
        {
            using var process = Process.Start(new ProcessStartInfo("hdiutil", args) { RedirectStandardError = true, RedirectStandardOutput = true })!;
            var (output, error) = (process.StandardOutput.ReadToEndAsync(), process.StandardError.ReadToEndAsync());
            await process.WaitForExitAsync();
            Assert.True(process.ExitCode == 0, $"hdiutil {args[0]}: {await output}{await error}");
        }

        public async ValueTask DisposeAsync()
        {
            await RunAsync("detach", Root, "-force");
            home.Dispose();
        }
    }
}
