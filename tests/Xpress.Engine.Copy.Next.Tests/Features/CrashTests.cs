using System.Diagnostics;
using System.Reflection;

namespace Xpress.Engine.Copy.Next.Tests.Features;

/// <summary>
/// Volver después de caerse: el proceso que copia se mata de verdad, sin avisarle, una y otra vez, y al abrirlo sigue donde iba.
/// </summary>
public sealed class CrashTests
{
    private const string Where = "XPRESS_CRASH_DIR";
    private const int Files = 40;
    private static readonly string[] Roots = ["a", "b"];
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Killed_again_and_again_it_ends_with_everything(bool move) => KillAsync(6, move, seed: 6);

    // A mano, para insistir.
    [Theory(Explicit = true)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Killed_for_a_long_while(bool move)
    {
        for (var round = 0; round < 15; round++) await KillAsync(10, move, seed: 100 + round);
    }

    private static async Task KillAsync(int times, bool move, int seed)
    {
        using var dir = new TempDir("crash");
        using var kept = new TempDir("kept");
        for (var i = 0; i < Files; i++)
        {
            var size = i % 4 == 0 ? 3_000_000 + i : 90_000 + i;
            dir.File($"src/Show/{i:00}.bin", size, seed: i);
            kept.File($"Show/{i:00}.bin", size, seed: i);
        }
        foreach (var root in Roots) Directory.CreateDirectory(Path.Combine(dir.Path, root));
        if (move) dir.File("move", 1);
        dir.File("slow", 1);
        var (random, killed) = (new Random(seed), 0);
        for (var i = 0; i < times; i++)
        {
            using var child = Start(dir.Path);
            await UntilAsync(() => child.HasExited || File.Exists(Path.Combine(dir.Path, "ready")), "arranca");
            await Task.Delay(random.Next(0, 1_800), Ct);
            if (child.HasExited) break;
            child.Kill();
            await child.WaitForExitAsync(Ct);
            killed++;
            File.Delete(Path.Combine(dir.Path, "ready"));
            NothingIsHalfDone(dir.Path, kept.Path);
        }
        TestContext.Current.TestOutputHelper?.WriteLine($"Se le mató {killed} veces");
        Assert.True(killed >= Math.Min(times, 3), $"Solo se le mató {killed} veces");

        File.Delete(Path.Combine(dir.Path, "slow"));
        if (!File.Exists(Path.Combine(dir.Path, "done")))
        {
            using var last = Start(dir.Path);
            await UntilAsync(() => last.HasExited, "termina");
        }
        var errors = Path.Combine(dir.Path, "errors");
        Assert.True(File.Exists(Path.Combine(dir.Path, "done")), "No terminó. " + (File.Exists(errors) ? await File.ReadAllTextAsync(errors, Ct) : ""));
        foreach (var root in Roots)
        {
            Assertions.SameTree(Path.Combine(kept.Path, "Show"), Path.Combine(dir.Path, root, "Show"));
            Assertions.NoPartials(Path.Combine(dir.Path, root));
        }
        // La cuenta dice lo que hay en cada disco, ni de más ni de menos.
        var bytes = new DirectoryInfo(Path.Combine(kept.Path, "Show")).EnumerateFiles().Sum(f => f.Length);
        Assert.Equal($"{Files} {bytes}|{Files} {bytes}", await File.ReadAllTextAsync(Path.Combine(dir.Path, "done"), Ct));
        Assert.Equal(!move, Directory.Exists(Path.Combine(dir.Path, "src", "Show")));
    }

    /// <summary>Con su nombre final, entero; y lo que falte en algún destino sigue en el origen.</summary>
    private static void NothingIsHalfDone(string dir, string kept)
    {
        foreach (var expected in Directory.EnumerateFiles(Path.Combine(kept, "Show")))
        {
            var name = Path.GetFileName(expected);
            var copies = Roots.Select(r => Path.Combine(dir, r, "Show", name)).ToList();
            foreach (var copy in copies.Where(File.Exists)) Assertions.SameFile(expected, copy);
            Assert.True(File.Exists(Path.Combine(dir, "src", "Show", name)) || copies.All(File.Exists), $"Se perdió {name}");
        }
    }

    private static bool IsChild => Environment.GetEnvironmentVariable(Where) is not null;

    private static Process Start(string dir)
    {
        var exe = Path.Combine(AppContext.BaseDirectory, Assembly.GetExecutingAssembly().GetName().Name + (OperatingSystem.IsWindows() ? ".exe" : ""));
        var start = new ProcessStartInfo(exe, ["-method", $"{typeof(CrashTests).FullName}.{nameof(The_one_that_gets_killed)}", "-explicit", "only"])
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        start.Environment[Where] = dir;
        var process = Process.Start(start)!;
        process.OutputDataReceived += (_, line) => { if (line.Data?.Contains("[FAIL]", StringComparison.Ordinal) == true) File.AppendAllText(Path.Combine(dir, "errors"), line.Data); };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return process;
    }

    // El proceso aparte: lo que haría una app al abrirse. Si hay sesión sin acabar, sigue; si no, empieza.
    [Fact(Explicit = true)]
    public async Task The_one_that_gets_killed()
    {
        Assert.SkipUnless(IsChild, "lo arranca Killed_again_and_again");
        var dir = Environment.GetEnvironmentVariable(Where)!;
        var journal = Path.Combine(dir, "data", "session.json");
        var saved = SavedSession.Read(journal);
        var slow = File.Exists(Path.Combine(dir, "slow"));
        await using var engine = CopyEngine.Create(new EngineOptions { JournalPath = journal, KeepAwake = false },
            new EngineServices { Throttle = slow ? new Slow() : null });
        var targets = new List<CopyTarget>();
        foreach (var root in Roots) targets.Add(await engine.AddTargetAsync(Path.Combine(dir, root)));
        var job = saved is null
            ? engine.Copy([Path.Combine(dir, "src", "Show")], targets, new CopyOptions { Move = File.Exists(Path.Combine(dir, "move")) ? new MoveOptions() : null })
            : await engine.RestoreAsync(saved);
        await UntilAsync(() => SavedSession.Read(journal) is not null, "apunta la sesión");
        await File.WriteAllTextAsync(Path.Combine(dir, "ready"), "", Ct);
        await job.Completion;
        var totals = new List<string>();
        foreach (var target in await engine.TargetsAsync())
        {
            var (files, bytes) = await target.InventoryAsync();
            totals.Add($"{files} {bytes}");
        }
        await File.WriteAllTextAsync(Path.Combine(dir, "done"), string.Join('|', totals), Ct);
    }

    private sealed class Slow : IIoThrottle
    {
        public Task BeforeReadAsync(string path, int size) => Task.CompletedTask;
        public Task BeforeWriteAsync(TargetId target, int size) => Task.Delay(400);
    }

    private sealed class HeldAfterThree : IIoThrottle
    {
        private int _writes;
        public TaskCompletionSource Closing { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task BeforeReadAsync(string path, int size) => Task.CompletedTask;
        public async Task BeforeWriteAsync(TargetId target, int size)
        {
            await Task.Delay(100);
            if (Interlocked.Increment(ref _writes) > 3) await Closing.Task;
            await Task.Delay(100);
        }
    }

    // El último apunte se daña: vale el de antes. Sin él delante, el de antes no resucita.
    [Fact]
    public async Task A_damaged_session_leaves_the_one_before()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        using var data = new TempDir("data");
        var path = Path.Combine(data.Path, "session.json");
        var files = Enumerable.Range(0, 6).Select(i => src.File($"{i}.bin", 2_000_000 + i, seed: i)).ToList();
        var held = new HeldAfterThree();   // así no termina antes de cerrarlo, por lento que vaya el equipo
        await using (var engine = CopyEngine.Create(new EngineOptions { JournalPath = path, Timings = new EngineTimings { JournalDelay = TimeSpan.FromMilliseconds(30) } },
            new EngineServices { Throttle = held }))
        {
            _ = engine.Copy(files, [await engine.AddTargetAsync(dst.Path)]);
            await UntilAsync(() => File.Exists(path + ".old"), "queda el de antes");
            held.Closing.SetResult();
        }
        foreach (var damage in new[] { "", "{\"SavedAt\":", new string('\0', 500) })
        {
            await File.WriteAllTextAsync(path, damage, Ct);
            var before = SavedSession.Read(path);
            Assert.True(before is { Unfinished: true }, before is null ? "No se leyó: " + string.Join(", ", Directory.GetFiles(data.Path)) : $"Terminada, con {before.Targets.Sum(t => t.Delivered.Count)}");
        }
        await using (var again = CopyEngine.Create())
        {
            await (await again.RestoreAsync(SavedSession.Read(path)!)).Completion.WaitAsync(TimeSpan.FromSeconds(60), Ct);
            Assertions.SameTree(src.Path, dst.Path);
        }
        File.Delete(path);
        Assert.Null(SavedSession.Read(path));
    }

    private static async Task UntilAsync(Func<bool> condition, string what)
    {
        var limit = DateTime.UtcNow + TimeSpan.FromSeconds(60);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < limit, "No llegó: " + what);
            await Task.Delay(10, Ct);
        }
    }
}
