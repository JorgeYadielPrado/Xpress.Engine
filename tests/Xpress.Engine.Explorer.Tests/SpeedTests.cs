using System.Diagnostics;
using Xpress.Engine.Copy.Next.Tests;

namespace Xpress.Engine.Explorer.Tests;

/// <summary>Sola: con otras pruebas a la vez mediría a las otras.</summary>
[CollectionDefinition(nameof(Alone), DisableParallelization = true)]
public sealed class Alone;

/// <summary>Que no sea más lento que el viejo. Con holgura: solo salta si algo se tuerce de verdad.</summary>
[Collection(nameof(Alone))]
public sealed class SpeedTests(ITestOutputHelper output)
{
    [Fact]
    public async Task Deleting_thousands_takes_what_the_old_one_took()
    {
        async Task<TimeSpan> TimeAsync(bool next)
        {
            using var dst = new TempDir("dst");
            for (var i = 0; i < 5_000; i++) dst.File($"Lote/{i / 100}/{i}.bin", 10);
            await using var explorer = await Explorers.CreateAsync(next, dst.Path);
            var clock = Stopwatch.StartNew();
            Assert.Equal(5_000, (await explorer.DeleteAsync(["Lote"])).Files);
            return clock.Elapsed;
        }
        var (old, mine) = (TimeSpan.MaxValue, TimeSpan.MaxValue);
        for (var i = 0; i < 3; i++) (old, mine) = (Min(old, await TimeAsync(false)), Min(mine, await TimeAsync(true)));
        NotSlower("borrar", old, mine);
    }

    /// <summary>Una carpeta de decenas de miles y otras miles dentro, con otra carga en la cola del mismo disco: lo que se pide todo el rato.</summary>
    [Fact]
    public async Task Looking_at_tens_of_thousands_while_copying_takes_what_the_old_one_took()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        for (var i = 0; i < 20_000; i++) dst.File($"Mucho/{i}.bin", 10);
        for (var i = 0; i < 3_000; i++) dst.File($"Mucho/c{i}/x.bin", 10);
        for (var i = 0; i < 20_000; i++) src.File($"Mucho/n{i}.bin", 10);
        Dictionary<string, TimeSpan> old = await TimesAsync(false), mine = await TimesAsync(true);
        foreach (var what in old.Keys) NotSlower(what, old[what], mine[what]);

        async Task<Dictionary<string, TimeSpan>> TimesAsync(bool next)
        {
            await using var explorer = await Explorers.CreateAsync(next, dst.Path);
            explorer.Pause();
            _ = await explorer.ThrowAsync(Path.Combine(src.Path, "Mucho"), 20_000);
            return new()
            {
                ["abrir"] = await BestAsync(async () => Assert.Equal(43_000, (await explorer.BrowseAsync("Mucho")).Count)),
                ["abrir una de dentro"] = await BestAsync(async () => Assert.Single(await explorer.BrowseAsync("Mucho/c7"))),
                ["buscar"] = await BestAsync(async () => Assert.Equal(500, (await explorer.SearchAsync("9")).Rows.Count)),
                ["buscar lo que no está"] = await BestAsync(async () => Assert.Empty((await explorer.SearchAsync("nada")).Rows)),
            };
        }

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

    private void NotSlower(string what, TimeSpan old, TimeSpan mine)
    {
        output.WriteLine($"{what}: viejo {old.TotalMilliseconds:0.0} ms, nuevo {mine.TotalMilliseconds:0.0} ms");
        Assert.True(mine < old * 1.5 + TimeSpan.FromMilliseconds(200), $"{what}: viejo {old}, nuevo {mine}");
    }

    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;
}
