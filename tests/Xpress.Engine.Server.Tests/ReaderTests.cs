using System.Text.Json.Nodes;
using Xpress.Engine.Copy.Tests;

namespace Xpress.Engine.Server.Tests;

/// <summary>Los discos de origen por la API.</summary>
public sealed class ReaderTests
{
    [Fact]
    public async Task A_reader_is_paused_changed_and_cancelled()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        await using var server = await TestServer.StartAsync();
        var target = await server.AddTargetAsync(dst.Path);
        await server.PostAsync($"copy/targets/{target}/pause");
        await server.PostAsync("copy/copies", new { paths = new[] { src.File("a.bin", 10), src.File("b.bin", 20) }, targets = new[] { target } });
        JsonNode? reader;
        while ((reader = await SeenAsync(server)) is null)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        var path = $"copy/readers/{(string)reader["id"]!}";

        await server.PostAsync($"{path}/pause");
        Assert.Equal(200, (await server.PatchAsync(path, new { parallel = 3 })).Status);
        reader = (await SeenAsync(server))!;
        Assert.Equal((true, 3), ((bool)reader["isPaused"]!, (int)reader["parallel"]!));
        Assert.Equal(400, (await server.PatchAsync(path, new { parallel = 9 })).Status);
        await server.PostAsync($"{path}/resume");
        Assert.False((bool)(await SeenAsync(server))!["isPaused"]!);

        var (same, error) = await server.PostAsync($"{path}/switch", new { folder = src.Path });
        Assert.Equal((400, "ReaderSameDisk"), (same, (string)error!["code"]!));
        Assert.Equal(503, (await server.PostAsync($"{path}/helpers", new { folder = src.Path + "-no" })).Status);
        Assert.False((bool)(await server.DeleteAsync($"{path}/helpers?volume=X")).Body!["removed"]!);
        Assert.Equal(2, (int)(await server.PostAsync($"{path}/cancel")).Body!["cancelled"]!);
        Assert.Equal((404, "ReaderNotFound"), await NotFoundAsync(server));
    }

    private static async Task<JsonNode?> SeenAsync(TestServer server) => (await server.GetAsync("copy/snapshot")).Body!["readers"]!.AsArray().FirstOrDefault();

    private static async Task<(int, string)> NotFoundAsync(TestServer server)
    {
        var (status, error) = await server.PostAsync($"copy/readers/{Guid.NewGuid()}/pause");
        return (status, (string)error!["code"]!);
    }
}
