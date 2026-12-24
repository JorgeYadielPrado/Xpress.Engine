using System.Diagnostics;
using Xpress.Engine.Copy.Tests;

namespace Xpress.Engine.Explorer.Tests;

/// <summary>Sola: con otras pruebas a la vez mediría a las otras.</summary>
[CollectionDefinition(nameof(Alone), DisableParallelization = true)]
public sealed class Alone;

/// <summary>Que mirar y borrar mucho no tarde. Con holgura: solo salta si algo se tuerce de verdad.</summary>
[Collection(nameof(Alone))]
[Trait("Category", "Speed")]
public sealed class SpeedTests(ITestOutputHelper output)
{
    [Fact]
    public async Task Deleting_thousands_is_quick()
    {
        using var dst = new TempDir("dst");
        for (var i = 0; i < 5_000; i++)
        {
            dst.File($"Lote/{i / 100}/{i}.bin", 10);
        }

        await using var explorer = await ExplorerUnderTest.CreateAsync(dst.Path);
        var clock = Stopwatch.StartNew();
        Assert.Equal(5_000, (await explorer.DeleteAsync(["Lote"])).Files);
        Quick("borrar", clock.Elapsed, seconds: 5);
    }

    /// <summary>Una carpeta de decenas de miles y otras miles dentro, con otra carga en la cola del mismo disco: lo que se pide todo el rato.</summary>
    [Fact]
    public async Task Looking_at_tens_of_thousands_while_copying_is_quick()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        for (var i = 0; i < 20_000; i++)
        {
            dst.File($"Mucho/{i}.bin", 10);
        }

        for (var i = 0; i < 3_000; i++)
        {
            dst.File($"Mucho/c{i}/x.bin", 10);
        }

        for (var i = 0; i < 20_000; i++)
        {
            src.File($"Mucho/n{i}.bin", 10);
        }

        await using var explorer = await ExplorerUnderTest.CreateAsync(dst.Path);
        explorer.Pause();
        _ = await explorer.ThrowAsync(Path.Combine(src.Path, "Mucho"), 20_000);

        Quick("abrir", await BestAsync(async () => Assert.Equal(43_000, (await explorer.BrowseAsync("Mucho")).Count)), seconds: 1);
        Quick("abrir una de dentro", await BestAsync(async () => Assert.Single(await explorer.BrowseAsync("Mucho/c7"))), seconds: 0.2);
        Quick("buscar", await BestAsync(async () => Assert.Equal(500, (await explorer.SearchAsync("9")).Rows.Count)), seconds: 1);
        Quick("buscar lo que no está", await BestAsync(async () => Assert.Empty((await explorer.SearchAsync("nada")).Rows)), seconds: 1);

        static async Task<TimeSpan> BestAsync(Func<Task> look)
        {
            var best = TimeSpan.MaxValue;
            for (var i = 0; i < 5; i++)
            {
                var clock = Stopwatch.StartNew();
                await look();
                best = Min(best, clock.Elapsed);
            }
            return best;
        }
    }

    private void Quick(string what, TimeSpan took, double seconds)
    {
        output.WriteLine($"{what}: {took.TotalMilliseconds:0.0} ms");
        Assert.True(took.TotalSeconds < seconds, $"{what}: {took.TotalSeconds:0.00} s, y como mucho {seconds} s");
    }

    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;
}
