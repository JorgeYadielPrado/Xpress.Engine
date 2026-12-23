using System.Diagnostics;
using System.Text.Json.Nodes;
using Xpress.Engine.Copy.Next.Tests;

namespace Xpress.Engine.Server.Next.Tests;

/// <summary>El canal en vivo: la foto primero, luego solo lo que cambia.</summary>
public sealed class LiveTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_channel_tells_a_copy_from_start_to_end()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        await using var server = await TestServer.StartAsync();
        var target = await server.AddTargetAsync(dst.Path);
        await using var live = server.WatchAsync(Ct).GetAsyncEnumerator(Ct);

        Assert.True(await live.MoveNextAsync());
        var first = live.Current["snapshot"]!;
        Assert.Equal((dst.Path, 0), ((string)first["targets"]![0]!["root"]!, (int)first["targets"]![0]!["files"]!["total"]!));

        await server.PostAsync("copy/copies", new { paths = new[] { src.File("a.bin", 10), src.File("b.bin", 20) }, targets = new[] { target } });
        List<JsonNode> happened = [];
        JsonNode? last = null;
        while (!happened.Any(h => (string)h["kind"]! == "JobFinished") && await live.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(20), Ct))
        {
            happened.AddRange(live.Current["happened"]!.AsArray()!);
            last = live.Current["snapshot"] ?? last;
        }
        Assert.Equal(2, happened.Count(h => (string)h["kind"]! == "FileCompleted"));
        Assert.Contains("a.bin", (string)happened.First(h => (string)h["kind"]! == "FileCompleted")["text"]!);
        Assert.Equal((2, 100d), ((int)last!["targets"]![0]!["files"]!["done"]!, (double)last["targets"]![0]!["percent"]!));
        Assert.Equal(2, (int)(await server.GetAsync("copy/snapshot")).Body!["targets"]![0]!["files"]!["done"]!);
    }

    [Fact]
    public async Task Nothing_is_sent_while_nothing_changes()
    {
        await using var server = await TestServer.StartAsync();
        await using var live = server.WatchAsync(Ct).GetAsyncEnumerator(Ct);
        Assert.True(await live.MoveNextAsync());
        var next = live.MoveNextAsync().AsTask();
        await Task.WhenAny(next, Task.Delay(1_500, Ct));
        Assert.False(next.IsCompleted);
        await server.StopAsync();
        Assert.False(await next);
    }

    [Fact]
    public async Task An_open_channel_does_not_hold_the_server_when_it_closes()
    {
        await using var server = await TestServer.StartAsync();
        await using var live = server.WatchAsync(Ct).GetAsyncEnumerator(Ct);
        Assert.True(await live.MoveNextAsync());
        var clock = Stopwatch.StartNew();
        await server.StopAsync();
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"{clock.Elapsed}");
    }
}
