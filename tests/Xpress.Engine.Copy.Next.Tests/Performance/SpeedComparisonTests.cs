using System.Diagnostics;
using Xpress.Engine.Copy.Next.Tests.Oracle;

namespace Xpress.Engine.Copy.Next.Tests.Performance;

/// <summary>
/// Salida de F1 y F2 (plan §5): copiar a uno o a varios discos va igual de rápido en el motor nuevo. Se mide en los dos
/// con el mismo origen: un fichero grande y muchos pequeños. Son explícitos (escriben gigas): se corren
/// a mano con <c>dotnet test --filter SpeedComparisonTests -- xUnit.Explicit=on</c> y se anota el
/// resultado en <c>docs/refactor-engine-copy/oraculo.md</c>.
/// </summary>
public sealed class SpeedComparisonTests(ITestOutputHelper output)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact(Explicit = true)]
    public async Task A_big_file_goes_as_fast_as_in_the_old_engine()
    {
        using var src = new TempDir("src");
        var big = src.File("big.bin", 2L * 1024 * 1024 * 1024, seed: 7);
        await Compare([big], "1 x 2 GB");
    }

    [Fact(Explicit = true)]
    public async Task Many_small_files_go_as_fast_as_in_the_old_engine()
    {
        using var src = new TempDir("src");
        for (var i = 0; i < 5_000; i++) src.File($"Small/{i:0000}.bin", 8 * 1024, seed: i);
        await Compare([Path.Combine(src.Path, "Small")], "5.000 x 8 KB");
    }

    [Fact(Explicit = true)]
    public async Task A_big_file_to_three_disks_goes_as_fast_as_in_the_old_engine()
    {
        using var src = new TempDir("src");
        var big = src.File("big.bin", 2L * 1024 * 1024 * 1024, seed: 7);
        await Compare([big], "1 x 2 GB a 3 discos", disks: 3);
    }

    [Fact(Explicit = true)]
    public async Task Many_small_files_to_three_disks_go_as_fast_as_in_the_old_engine()
    {
        using var src = new TempDir("src");
        for (var i = 0; i < 5_000; i++) src.File($"Small/{i:0000}.bin", 8 * 1024, seed: i);
        await Compare([Path.Combine(src.Path, "Small")], "5.000 x 8 KB a 3 discos", disks: 3);
    }

    [Fact(Explicit = true)]
    public async Task A_mix_to_three_disks_goes_as_fast_as_in_the_old_engine()
    {
        using var src = new TempDir("src");
        for (var i = 0; i < 2_000; i++) src.File($"Mix/small/{i:0000}.bin", 20 * 1024, seed: i);
        for (var i = 0; i < 20; i++) src.File($"Mix/big/{i:00}.bin", 40L * 1024 * 1024, seed: 1000 + i);
        await Compare([Path.Combine(src.Path, "Mix")], "2.000 x 20 KB + 20 x 40 MB a 3 discos", disks: 3);
    }

    // Aislado: su lector lee por delante y todo se asegura, también lo pequeño.
    [Fact(Explicit = true)]
    public async Task A_big_file_to_an_isolated_target_goes_as_fast_as_in_the_old_engine()
    {
        using var src = new TempDir("src");
        var big = src.File("big.bin", 2L * 1024 * 1024 * 1024, seed: 7);
        await Compare([big], "1 x 2 GB aislado", isolated: true);
    }

    [Fact(Explicit = true)]
    public async Task Many_small_files_to_an_isolated_target_go_as_fast_as_in_the_old_engine()
    {
        using var src = new TempDir("src");
        for (var i = 0; i < 2_000; i++) src.File($"Small/{i:0000}.bin", 100 * 1024, seed: i);
        await Compare([Path.Combine(src.Path, "Small")], "2.000 x 100 KB aislado", isolated: true);
    }

    private async Task Compare(IReadOnlyList<string> paths, string label, int disks = 1, bool isolated = false)
    {
        var all = new List<string>();
        var times = new Dictionary<string, TimeSpan>();
        // Tres rondas alternando quién va primero (el segundo paga que el disco aún vacía lo del primero),
        // y de cada motor, su mejor tiempo: así el ruido del disco no decide.
        for (var round = 0; round < 3; round++)
        {
            var order = round % 2 == 0 ? Engines.Factories : Engines.Factories.Reverse();
            foreach (var factory in order)
            {
                var dsts = Enumerable.Range(0, disks).Select(i => new TempDir($"dst{i}")).ToList();
                try
                {
                await using var engine = factory.Create(new EngineSetup { CopyEmptyFiles = true });
                var targets = new List<TargetRef>();
                foreach (var dst in dsts) targets.Add(await engine.AddTargetAsync(dst.Path, new TargetSetup { Isolated = isolated }));
                var clock = Stopwatch.StartNew();
                var outcome = await engine.Copy(paths, targets).Completion.WaitAsync(TimeSpan.FromMinutes(10), Ct);
                clock.Stop();
                all.Add($"{factory.Name} {clock.Elapsed.TotalSeconds:0.00}");
                Assert.Equal(0, outcome.Failed);
                if (!times.TryGetValue(factory.Name, out var best) || clock.Elapsed < best) times[factory.Name] = clock.Elapsed;
                }
                finally
                {
                    foreach (var dst in dsts) dst.Dispose();
                }
            }
        }
        output.WriteLine($"{label} — rondas: {string.Join(" · ", all)}");
        foreach (var (name, time) in times) output.WriteLine($"{label} — {name}: {time.TotalSeconds:0.00} s");
        Assert.True(times["new"] <= times["old"] * 1.10, $"new {times["new"]} vs old {times["old"]}");
    }
}
