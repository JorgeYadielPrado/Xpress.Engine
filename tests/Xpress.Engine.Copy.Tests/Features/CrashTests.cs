using System.Diagnostics;
using System.Reflection;

namespace Xpress.Engine.Copy.Tests.Features;

/// <summary>
/// Volver después de caerse: el proceso que copia se mata de verdad, sin avisarle, una y otra vez, y al abrirlo sigue donde iba.
/// </summary>
public sealed class CrashTests
{
    private const string _where = "XPRESS_CRASH_DIR";
    private const int _files = 40;
    private static readonly string[] _roots = ["a", "b"];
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
        for (var round = 0; round < 15; round++)
        {
            await KillAsync(10, move, seed: 100 + round);
        }
    }

    private static async Task KillAsync(int times, bool move, int seed)
    {
        using var dir = new TempDir("crash");
        using var kept = new TempDir("kept");
        for (var i = 0; i < _files; i++)
        {
            var size = i % 4 == 0 ? 3_000_000 + i : 90_000 + i;
            dir.File($"src/Show/{i:00}.bin", size, seed: i);
            kept.File($"Show/{i:00}.bin", size, seed: i);
        }
        foreach (var root in _roots)
        {
            Directory.CreateDirectory(Path.Combine(dir.Path, root));
        }

        if (move)
        {
            dir.File("move", 1);
        }

        dir.File("slow", 1);
        var (random, killed) = (new Random(seed), 0);
        for (var i = 0; i < times; i++)
        {
            using var child = Start(dir.Path);
            await UntilAsync(() => child.HasExited || File.Exists(Path.Combine(dir.Path, "ready")), "arranca");
            await Task.Delay(random.Next(0, 1_800), Ct);
            if (child.HasExited)
            {
                break;
            }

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
        foreach (var root in _roots)
        {
            Assertions.SameTree(Path.Combine(kept.Path, "Show"), Path.Combine(dir.Path, root, "Show"));
            Assertions.NoPartials(Path.Combine(dir.Path, root));
        }
        // La cuenta dice lo que hay en cada disco, ni de más ni de menos.
        var bytes = new DirectoryInfo(Path.Combine(kept.Path, "Show")).EnumerateFiles().Sum(f => f.Length);
        Assert.Equal($"{_files} {bytes}|{_files} {bytes}", await File.ReadAllTextAsync(Path.Combine(dir.Path, "done"), Ct));
        Assert.Equal(!move, Directory.Exists(Path.Combine(dir.Path, "src", "Show")));
    }

    /// <summary>Con su nombre final, entero; y lo que falte en algún destino sigue en el origen.</summary>
    private static void NothingIsHalfDone(string dir, string kept)
    {
        foreach (var expected in Directory.EnumerateFiles(Path.Combine(kept, "Show")))
        {
            var name = Path.GetFileName(expected);
            var copies = _roots.Select(r => Path.Combine(dir, r, "Show", name)).ToList();
            foreach (var copy in copies.Where(File.Exists))
            {
                Assertions.SameFile(expected, copy);
            }

            Assert.True(File.Exists(Path.Combine(dir, "src", "Show", name)) || copies.All(File.Exists), $"Se perdió {name}");
        }
    }

    private static bool IsChild => Environment.GetEnvironmentVariable(_where) is not null;

    private static Process Start(string dir)
    {
        var exe = Path.Combine(AppContext.BaseDirectory, Assembly.GetExecutingAssembly().GetName().Name + (OperatingSystem.IsWindows() ? ".exe" : ""));
        var start = new ProcessStartInfo(exe, ["-method", $"{typeof(CrashTests).FullName}.{nameof(The_one_that_gets_killed)}", "-explicit", "only"])
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.Environment[_where] = dir;
        var process = Process.Start(start)!;
        process.OutputDataReceived += (_, line) => { if (line.Data?.Contains("[FAIL]", StringComparison.Ordinal) == true) { File.AppendAllText(Path.Combine(dir, "errors"), line.Data); } };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return process;
    }

    // El proceso aparte: lo que haría una app al abrirse. Si hay sesión sin acabar, sigue; si no, empieza.
    [Fact(Explicit = true)]
    public async Task The_one_that_gets_killed()
    {
        Assert.SkipUnless(IsChild, "lo arranca Killed_again_and_again");
        var dir = Environment.GetEnvironmentVariable(_where)!;
        var journal = Path.Combine(dir, "data", "session.json");
        var saved = SavedSession.Read(journal);
        var slow = File.Exists(Path.Combine(dir, "slow"));
        await using var engine = CopyEngine.Create(new EngineOptions { JournalPath = journal, KeepAwake = false },
            new EngineServices { Throttle = slow ? new Slow() : null });
        var targets = new List<CopyTarget>();
        foreach (var root in _roots)
        {
            targets.Add(await engine.AddTargetAsync(Path.Combine(dir, root)));
        }

        var jobs = saved is null
            ? [engine.Copy([Path.Combine(dir, "src", "Show")], targets, new CopyOptions { Move = File.Exists(Path.Combine(dir, "move")) ? new MoveOptions() : null })]
            : await engine.RestoreAsync(saved);
        await UntilAsync(() => SavedSession.Read(journal) is not null, "apunta la sesión");
        await File.WriteAllTextAsync(Path.Combine(dir, "ready"), "", Ct);
        await Task.WhenAll(jobs.Select(j => j.Completion));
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
            if (Interlocked.Increment(ref _writes) > 3)
            {
                await Closing.Task;
            }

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
            await Task.WhenAll((await again.RestoreAsync(SavedSession.Read(path)!)).Select(j => j.Completion)).WaitAsync(TimeSpan.FromSeconds(60), Ct);
            Assertions.SameTree(src.Path, dst.Path);
        }
        File.Delete(path);
        Assert.Null(SavedSession.Read(path));
    }

    // Se cae mientras aún recorre lo tirado: nada de eso está en la cola, y vuelve entero, con su estructura y sus opciones.
    [Theory]
    [InlineData(null)]
    [InlineData(2)]   // por lotes: parte ya estaba en la cola
    public async Task What_was_still_being_scanned_comes_back(int? batch)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        using var data = new TempDir("data");
        var (path, cut) = (Path.Combine(data.Path, "session.json"), Path.Combine(data.Path, "corte.json"));
        for (var i = 0; i < 6; i++)
        {
            src.File($"One/{i}.bin", 50_000 + i, seed: i);
        }

        for (var i = 0; i < 6; i++)
        {
            src.File($"One2/{i}.bin", 55_000 + i, seed: 30 + i);
        }

        for (var i = 0; i < 6; i++)
        {
            src.File($"Two/{i}.bin", 60_000 + i, seed: 10 + i);
        }

        for (var i = 0; i < 3; i++)
        {
            src.File($"Moved/{i}.bin", 70_000 + i, seed: 20 + i);
        }

        var stuck = new StuckAt("One2");
        await using (var engine = CopyEngine.Create(new EngineOptions { JournalPath = path, PlanBatch = batch, Timings = new EngineTimings { JournalDelay = TimeSpan.FromMilliseconds(30) } },
            new EngineServices { Filter = stuck, Throttle = new Slow() }))
        {
            var (one, two) = (await engine.AddTargetAsync(a.Path), await engine.AddTargetAsync(b.Path));
            engine.Copy([Path.Combine(src.Path, "One"), Path.Combine(src.Path, "One2")], [one, two]);
            var later = engine.Copy([Path.Combine(src.Path, "Two")], [one, two], new CopyOptions
            {
                StructureOf = t => t == one.Id ? Structure.Custom("Cine").Within("Mías") : null,
                Retries = 7,
            });
            var moved = engine.Copy([Path.Combine(src.Path, "Moved")], [two], new CopyOptions { Move = new MoveOptions() });
            await UntilAsync(() => SavedSession.Read(path) is { Drops.Count: 3 } now && (batch is null || now.Files > 0), "se apunta lo tirado");
            File.Copy(path, cut);   // la caída: lo que hay en el disco en ese momento
            later.Cancel();
            moved.Cancel();
            stuck.Go.Set();
        }
        foreach (var root in new[] { a.Path, b.Path })
        {
            foreach (var folder in Directory.GetDirectories(root))
            {
                Directory.Delete(folder, recursive: true);
            }
        }

        var saved = SavedSession.Read(cut)!;
        Assert.True(saved.Unfinished);
        Assert.Equal(7, saved.Drops[1].Options.Retries);
        await using var again = CopyEngine.Create(new EngineOptions { JournalPath = path });
        var jobs = await again.RestoreAsync(saved);
        Assert.Equal(4, jobs.Count);
        await Task.WhenAll(jobs.Select(j => j.Completion)).WaitAsync(TimeSpan.FromSeconds(60), Ct);
        foreach (var root in new[] { a.Path, b.Path })
        {
            foreach (var folder in new[] { "One", "One2" })
            {
                Assertions.SameTree(Path.Combine(src.Path, folder), Path.Combine(root, folder));
            }
        }

        Assertions.SameTree(Path.Combine(src.Path, "Two"), Path.Combine(a.Path, "Mías", "Cine", "Two"));
        Assertions.SameTree(Path.Combine(src.Path, "Two"), Path.Combine(b.Path, "Two"));
        Assert.Equal(3, Assertions.Files(Path.Combine(b.Path, "Moved")).Count);
        Assert.False(Directory.Exists(Path.Combine(src.Path, "Moved")));
        await UntilAsync(() => SavedSession.Read(path) is { Unfinished: false, Drops.Count: 0 }, "ya no queda nada apuntado");
    }

    // Se cae otra vez nada más volver, con lo que faltaba aún sin mirar: tampoco se pierde. Y lo cancelado no vuelve.
    [Fact]
    public async Task Falling_again_right_after_coming_back_loses_nothing()
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        for (var i = 0; i < 5; i++)
        {
            src.File($"One/{i}.bin", 50_000 + i, seed: i);
        }

        src.File("Two/x.bin", 10);
        SavedSession first, second;
        await using (var engine = CopyEngine.Create())
        {
            var target = await engine.AddTargetAsync(a.Path);
            target.Pause();
            engine.Copy([Path.Combine(src.Path, "One")], [target]);
            while (await target.WorkCountAsync() < 5)
            {
                await Task.Delay(5, Ct);
            }

            first = (await engine.SessionAsync())!;
        }
        var stuck = new StuckAt("Two");
        await using (var engine = CopyEngine.Create(null, new EngineServices { Filter = stuck }))
        {
            var cancelled = engine.Copy([Path.Combine(src.Path, "Two")], [await engine.AddTargetAsync(b.Path)]);
            await engine.RestoreAsync(first);   // espera detrás de lo que se está recorriendo
            Assert.Single((await engine.SessionAsync())!.Drops);
            cancelled.Cancel();
            second = (await engine.SessionAsync())!;
            stuck.Go.Set();
        }
        Assert.Empty(second.Drops);
        Assert.Equal(5, Assert.Single(second.Targets).Pending.Count);
        await using var again = CopyEngine.Create();
        await Task.WhenAll((await again.RestoreAsync(second)).Select(j => j.Completion)).WaitAsync(TimeSpan.FromSeconds(30), Ct);
        Assertions.SameTree(Path.Combine(src.Path, "One"), Path.Combine(a.Path, "One"));
        Assert.Empty(Assertions.Files(b.Path));
    }

    /// <summary>El recorrido se queda parado al entrar en esa carpeta.</summary>
    private sealed class StuckAt(string folder) : IFileFilter
    {
        public ManualResetEventSlim Go { get; } = new();
        public bool IncludeFolder(string fullPath, FileAttributes attributes) => true;
        public bool IncludeFile(string fullPath, FileAttributes attributes, long length)
        {
            if (Path.GetFileName(Path.GetDirectoryName(fullPath)) == folder)
            {
                Go.Wait(TimeSpan.FromSeconds(20));
            }

            return true;
        }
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
