using System.Text.Json.Nodes;
using Xpress.Engine.Copy;
using Xpress.Engine.Copy.Tests;
using Xpress.Engine.Server.Modules.Copy.Features.History;

namespace Xpress.Engine.Server.Tests;

/// <summary>Lo que se hizo en un día y si el motor va bien.</summary>
public sealed class HistoryTests
{
    private static readonly Guid _device = Guid.NewGuid();
    private static readonly DateOnly _day = new(2026, 12, 23);

    [Fact]
    public async Task What_was_copied_today_is_seen()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        await using var server = await TestServer.StartAsync();
        var target = await server.AddTargetAsync(dst.Path);
        await server.FinishedAsync((long)(await server.PostAsync("copy/copies", new { paths = new[] { src.File("a.bin", 10) }, targets = new[] { target } })).Body!["id"]!);

        JsonNode day;
        var limit = DateTime.UtcNow.AddSeconds(10);
        while ((int)(day = (await server.GetAsync($"copy/history/{DateTime.Now:yyyy-MM-dd}")).Body!)["files"]! == 0 && DateTime.UtcNow < limit)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);   // se apunta aparte de la copia
        }

        Assert.Equal((1, 10L), ((int)day["files"]!, (long)day["bytes"]!));
        var item = Assert.Single(Assert.Single(day["devices"]!.AsArray())!["items"]!.AsArray())!;
        Assert.Equal(("a.bin", "copied"), ((string)item["path"]!, (string)item["what"]!));
        Assert.Equal(0, (int)(await server.GetAsync("copy/history/2020-01-01")).Body!["files"]!);
        Assert.Equal(400, (await server.GetAsync("copy/history/ayer")).Status);
    }

    [Fact]
    public void A_delivery_written_twice_counts_once_unless_it_was_deleted()
    {
        Assert.Equal(1, Of(HistoryEvent.Copied, HistoryEvent.Copied).Files);
        var again = Of(HistoryEvent.Copied, HistoryEvent.Deleted, HistoryEvent.Deleted, HistoryEvent.Copied);
        Assert.Equal((2, 0), (again.Files, again.Deleted));
        Assert.Equal((1, 1, 7L), (Of(HistoryEvent.Copied, HistoryEvent.Deleted).Files, Of(HistoryEvent.Copied, HistoryEvent.Deleted).Deleted, Of(HistoryEvent.Deleted).DeletedBytes));
    }

    [Fact]
    public void Only_what_is_still_not_copied_is_a_failure()
    {
        Assert.Equal((0, 1), (Of(HistoryEvent.Failed, HistoryEvent.Copied).Failed, Of(HistoryEvent.Failed, HistoryEvent.Failed).Failed));
        Assert.Empty(Of(HistoryEvent.Moved).Devices);
    }

    [Fact]
    public async Task The_engine_says_it_is_fine()
    {
        await using var server = await TestServer.StartAsync();
        var health = (await server.GetAsync("copy/health")).Body!;
        Assert.Equal(0, (int)health["faults"]!);
        Assert.True((long)health["processMemory"]! > 0);
    }

    private static DaySummary Of(params HistoryEvent[] events)
    {
        var none = new Dictionary<string, string>();
        return DaySummary.Of(_day, [.. events.Select((e, i) => new HistoryEntry(DateTimeOffset.UnixEpoch.AddMinutes(i), e, _device, "/usb", none, none, "a.bin", "/src/a.bin", 7))]);
    }
}
