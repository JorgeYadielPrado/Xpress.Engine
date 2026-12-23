using System.Diagnostics;

namespace Xpress.Engine.Copy.Next.Tests.Performance;

/// <summary>
/// Con un disco o una memoria de verdad. A mano: <c>XPRESS_REAL_DISK=/Volumes/X</c>. Solo escribe en una carpeta suya, que quita al acabar.
/// </summary>
public sealed class RealDiskTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(8);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class Own : IDisposable
    {
        public Own(string variable = "XPRESS_REAL_DISK")
        {
            var disk = Environment.GetEnvironmentVariable(variable);
            Assert.SkipWhen(string.IsNullOrEmpty(disk) || !Directory.Exists(disk), $"sin {variable}");
            Path = System.IO.Path.Combine(disk!, "xpress-prueba-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose() => Directory.Delete(Path, recursive: true);
    }

    private static void Say(string text) => TestContext.Current.TestOutputHelper?.WriteLine(text);

    /// <summary>Copia un fichero grande y, a mitad, se vuelven a tirar muchos que ya están: solo hay que comprobarlos.</summary>
    [Theory(Explicit = true)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Checking_what_is_there_while_it_writes(bool isolated)
    {
        using var src = new TempDir("src");
        var read = isolated ? ReadMode.Isolated : ReadMode.Shared;
        using var disk = new Own();
        for (var i = 0; i < 1_500; i++) src.File($"Old/{i / 100:00}/{i:0000}.bin", 4_000, seed: i);
        var big = src.File("big.bin", 200_000_000);
        await using var engine = CopyEngine.Create();
        var target = await engine.AddTargetAsync(disk.Path, new TargetConfig { Read = read });
        var watch = Stopwatch.StartNew();
        await engine.Copy([Path.Combine(src.Path, "Old")], [target]).Completion.WaitAsync(Timeout, Ct);
        Say($"{read}: 1.500 pequeños en {watch.Elapsed.TotalSeconds:0.0} s");

        watch.Restart();
        var copy = engine.Copy([big], [target]);
        while ((await engine.SnapshotAsync()).Targets[0].ProgressDone < 6_100_000 + 20_000_000) await Task.Delay(20, Ct);
        var checking = Stopwatch.StartNew();
        var again = engine.Copy([Path.Combine(src.Path, "Old")], [target]);
        Assert.Equal(1_500, (await again.Completion.WaitAsync(Timeout, Ct)).Skipped);
        var checkedIn = checking.Elapsed;
        var alone = copy.Completion.IsCompleted;
        Assert.Equal(1, (await copy.Completion.WaitAsync(Timeout, Ct)).Completed);
        Say($"{read}: comprobar 1.500 a mitad {checkedIn.TotalSeconds:0.00} s; el de 200 MB, entero, {watch.Elapsed.TotalSeconds:0.0} s{(alone ? " (la copia acabó antes)" : "")}");
        Assertions.SameFile(big, Path.Combine(disk.Path, "big.bin"));
        Assertions.NoPartials(disk.Path);
    }

    /// <summary>
    /// Lo mismo con el disco recién puesto: el sistema no recuerda nada de él y comprobar es leerlo de verdad. Lo desmonta y lo monta (macOS).
    /// </summary>
    [Theory(Explicit = true)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Checking_a_disk_just_plugged_while_it_writes(bool isolated)
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "diskutil");
        const int files = 6_000;
        var config = new TargetConfig { Read = isolated ? ReadMode.Isolated : ReadMode.Shared };
        using var src = new TempDir("src");
        using var disk = new Own();
        for (var i = 0; i < files; i++) src.File($"Old/{i / 40:000}/{i:0000}.bin", 1_000, seed: i);
        var big = src.File("big.bin", 250_000_000);
        await using (var before = CopyEngine.Create())
            await before.Copy([Path.Combine(src.Path, "Old")], [await before.AddTargetAsync(disk.Path, config)]).Completion.WaitAsync(Timeout, Ct);
        for (var round = 0; round < 3; round++)
        {
            Remount(Environment.GetEnvironmentVariable("XPRESS_REAL_DISK")!);
            await using var engine = CopyEngine.Create();
            var target = await engine.AddTargetAsync(disk.Path, config);
            var watch = Stopwatch.StartNew();
            var copy = engine.Copy([big], [target], new CopyOptions { SkipIdentical = false });
            while ((await engine.SnapshotAsync()).Targets[0].Running.Sum(r => r.Written) < 20_000_000) await Task.Delay(10, Ct);
            var checking = Stopwatch.StartNew();
            var again = engine.Copy([Path.Combine(src.Path, "Old")], [target]);
            await again.Completion.WaitAsync(Timeout, Ct);
            var checkedIn = checking.Elapsed;
            var alone = copy.Completion.IsCompleted;
            await copy.Completion.WaitAsync(Timeout, Ct);
            Say($"{(isolated ? "Isolated" : "Shared")}: recién puesto, comprobar {files} {checkedIn.TotalSeconds:0.0} s; todo {watch.Elapsed.TotalSeconds:0.0} s{(alone ? " (la copia acabó antes)" : "")}");
        }
    }

    /// <summary>Lo mismo con los dos motores, en orden viejo-nuevo-nuevo-viejo: una memoria se calienta y va cada vez más lenta.</summary>
    [Theory(Explicit = true)]
    [InlineData(true, 1_500, 0)]
    [InlineData(true, 0, 2)]
    [InlineData(false, 1_500, 0)]
    [InlineData(false, 0, 2)]
    [InlineData(true, 6_000, 20)]
    [InlineData(false, 6_000, 20)]
    public async Task As_fast_as_the_old_engine(bool isolated, int small, int big)
    {
        using var src = new TempDir("src");
        using var disk = new Own();
        for (var i = 0; i < small; i++) src.File($"Show/{i / 100:00}/{i:0000}.bin", 20_000, seed: i);
        for (var i = 0; i < big; i++) src.File($"Show/big{i}.bin", 150_000_000, seed: 9_000 + i);
        var show = Path.Combine(src.Path, "Show");
        foreach (var next in new[] { false, true, true, false })
        {
            var to = Directory.CreateDirectory(Path.Combine(disk.Path, Guid.NewGuid().ToString("N")[..6])).FullName;
            var watch = Stopwatch.StartNew();
            if (next)
            {
                await using var engine = CopyEngine.Create();
                var target = await engine.AddTargetAsync(to, new TargetConfig { Read = isolated ? ReadMode.Isolated : ReadMode.Shared });
                Assert.Equal(small + big, (await engine.Copy([show], [target]).Completion.WaitAsync(Timeout, Ct)).Completed);
            }
            else
            {
                await using var engine = Copy.CopyEngine.Create();
                var target = engine.AddTarget(to, new Copy.TargetConfig { Read = isolated ? Copy.Read.Isolated() : Copy.Read.Shared() });
                Assert.Equal(small + big, (await engine.Copy([show], [target]).Completion.WaitAsync(Timeout, Ct)).Completed);
            }
            var done = watch.Elapsed;
            Run("sync");   // lo que aún esté en la caché del sistema
            Say($"{(next ? "nuevo" : "viejo")} {(isolated ? "aislado" : "compartido")} {(small > 0 ? $"{small} de 20 KB" : $"{big} de 150 MB")}: {done.TotalSeconds:0.0} s, en el disco {watch.Elapsed.TotalSeconds:0.0} s");
            Assertions.SameTree(show, Path.Combine(to, "Show"));
        }
    }

    /// <summary>Un disco rápido y otro lento (<c>XPRESS_SLOW_DISK</c>) a la vez, con los dos motores: cuánto tarda cada uno en tener lo suyo.</summary>
    [Theory(Explicit = true)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_fast_disk_and_a_slow_one_as_fast_as_the_old_engine(bool isolated)
    {
        using var src = new TempDir("src");
        using var fast = new Own();
        using var slow = new Own("XPRESS_SLOW_DISK");
        for (var i = 0; i < 1_000; i++) src.File($"Show/{i / 100:00}/{i:0000}.bin", 20_000, seed: i);
        for (var i = 0; i < 8; i++) src.File($"Show/big{i}.bin", 150_000_000, seed: 9_000 + i);
        var show = Path.Combine(src.Path, "Show");
        foreach (var next in new[] { false, true, true, false })
        {
            string[] to = [.. new[] { fast, slow }.Select(d => Directory.CreateDirectory(Path.Combine(d.Path, Guid.NewGuid().ToString("N")[..6])).FullName)];
            var ended = new TimeSpan[2];
            var watch = Stopwatch.StartNew();
            async Task WatchAsync(int which, Func<Task<int>> done)
            {
                while (await done() < 1_008) await Task.Delay(50, Ct);
                ended[which] = watch.Elapsed;
            }
            if (next)
            {
                await using var engine = CopyEngine.Create();
                var config = new TargetConfig { Read = isolated ? ReadMode.Isolated : ReadMode.Shared };
                CopyTarget[] targets = [await engine.AddTargetAsync(to[0], config), await engine.AddTargetAsync(to[1], config)];
                var job = engine.Copy([show], targets);
                await Task.WhenAll([job.Completion, .. targets.Select((t, i) => WatchAsync(i, async () => (await t.InventoryAsync()).Files))]).WaitAsync(Timeout, Ct);
            }
            else
            {
                await using var engine = Copy.CopyEngine.Create();
                var config = new Copy.TargetConfig { Read = isolated ? Copy.Read.Isolated() : Copy.Read.Shared() };
                Copy.Target[] targets = [engine.AddTarget(to[0], config), engine.AddTarget(to[1], config)];
                var job = engine.Copy([show], targets);
                await Task.WhenAll([job.Completion, .. targets.Select((t, i) => WatchAsync(i, () => Task.FromResult(engine.GetSnapshot().Targets.Single(x => x.Id == t.Id).FilesDone)))]).WaitAsync(Timeout, Ct);
            }
            Run("sync");
            Say($"{(next ? "nuevo" : "viejo")} {(isolated ? "aislado" : "compartido")}: rápido {ended[0].TotalSeconds:0.0} s, lento {ended[1].TotalSeconds:0.0} s, en el disco {watch.Elapsed.TotalSeconds:0.0} s");
            foreach (var copy in to)
            {
                Assertions.SameTree(show, Path.Combine(copy, "Show"));
                Directory.Delete(copy, recursive: true);
            }
        }
    }

    private static void Remount(string volume)
    {
        var device = Run("diskutil", "info", volume).Split('\n').First(l => l.Contains("Device Node", StringComparison.Ordinal)).Split(':')[1].Trim();
        Run("diskutil", "unmount", device);
        Run("diskutil", "mount", device);
        Assert.True(Directory.Exists(volume));
    }

    private static string Run(string program, params string[] arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(program, arguments) { RedirectStandardOutput = true, RedirectStandardError = true })!;
        var text = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"{program} {string.Join(' ', arguments)}: {text} {process.StandardError.ReadToEnd()}");
        return text;
    }
}
