using System.Diagnostics;
using Xpress.Engine.Copy.Next.Tests;

namespace Xpress.Engine.Explorer.Tests;

/// <summary>Que no sea más lento que el viejo. Con holgura: solo salta si algo se tuerce de verdad.</summary>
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
        output.WriteLine($"viejo {old.TotalMilliseconds:0} ms, nuevo {mine.TotalMilliseconds:0} ms");
        Assert.True(mine < old * 1.5 + TimeSpan.FromMilliseconds(200), $"viejo {old}, nuevo {mine}");

        static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;
    }
}
