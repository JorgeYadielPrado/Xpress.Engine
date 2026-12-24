using System.Text.Json.Nodes;
using Xpress.Engine.Copy;
using Xpress.Engine.Copy.Tests;

namespace Xpress.Engine.Server.Tests;

/// <summary>Un destino por la API: sus datos, su lista de trabajo y volver a intentar.</summary>
public sealed class TargetTests
{
    [Fact]
    public async Task Only_what_comes_changes()
    {
        using var dst = new TempDir("dst");
        await using var server = await TestServer.StartAsync();
        var path = $"copy/targets/{await server.AddTargetAsync(dst.Path)}";

        await server.PatchAsync(path, new { alias = "Cliente", priority = 3 });
        Assert.Equal(("CLIENTE", 3), await SeenAsync());
        Assert.Equal(200, (await server.PatchAsync(path, new { priority = 1, writeMode = "buffered" })).Status);
        Assert.Equal(("CLIENTE", 1), await SeenAsync());
        await server.PatchAsync(path, new { alias = "" });
        Assert.Equal((null, 1), await SeenAsync());

        async Task<(string?, int)> SeenAsync()
        {
            var target = (await server.GetAsync("copy/targets")).Body![0]!;
            return ((string?)target["alias"], (int)target["priority"]!);
        }
    }

    [Fact]
    public async Task The_work_list_is_seen_reordered_and_shortened()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        await using var server = await TestServer.StartAsync();
        var target = await server.AddTargetAsync(dst.Path);
        await server.PostAsync($"copy/targets/{target}/pause");
        var copy = await CopyAsync(server, target, src.File("a.bin", 10), src.File("b.bin", 20), src.File("c.bin", 30));
        JsonArray work;
        while ((work = await WorkAsync(server, target)).Count < 3)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        Assert.All(work, w => Assert.Equal("queued", (string)w!["state"]!));
        Assert.Equal([Path.Combine(src.Path, "a.bin"), Path.Combine(src.Path, "b.bin"), Path.Combine(src.Path, "c.bin")], work.Select(w => (string)w!["source"]!));
        var ids = work.ToDictionary(w => (string)w!["path"]!, w => (long)w!["id"]!);

        Assert.Equal(2, (int)(await server.PostAsync($"copy/targets/{target}/work/first", new { ids = new[] { ids["c.bin"], ids["b.bin"], 999 } })).Body!["moved"]!);
        Assert.Equal(["c.bin", "b.bin", "a.bin"], (await WorkAsync(server, target)).Select(w => (string)w!["path"]!));
        Assert.False((bool)(await server.PostAsync($"copy/targets/{target}/work/move", new { ids = new[] { ids["a.bin"] }, before = ids["c.bin"] })).Body!["moved"]!);   // no es aislado
        Assert.Equal(1, (int)(await server.PostAsync($"copy/targets/{target}/work/remove", new { ids = new[] { ids["b.bin"] } })).Body!["removed"]!);

        await server.PostAsync($"copy/targets/{target}/resume");
        await server.FinishedAsync(copy);
        Assert.Equal(["a.bin", "c.bin"], Assertions.Files(dst.Path));
        Assert.All(await WorkAsync(server, target), w => Assert.Equal("done", (string)w!["state"]!));
        Assert.Equal(1, (int)(await server.PostAsync($"copy/targets/{target}/work/forget", new { paths = new[] { "a.bin" } })).Body!["forgotten"]!);
        Assert.Single(await WorkAsync(server, target));
    }

    [Fact]
    public async Task What_failed_says_why_and_is_copied_again()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        await using var server = await TestServer.StartAsync();
        var target = await server.AddTargetAsync(dst.Path);
        var inTheWay = Directory.CreateDirectory(Path.Combine(dst.Path, "a.bin"));
        await server.Engine.Copy([src.File("a.bin", 10)], await server.Engine.TargetsAsync(), new CopyOptions { Retries = 0 }).Completion;
        var failed = Assert.Single(await WorkAsync(server, target))!;
        Assert.Equal("failed", (string)failed["state"]!);
        Assert.NotEmpty((string)failed["code"]!);
        Assert.NotEmpty((string)failed["reason"]!);

        inTheWay.Delete();
        var again = (long)(await server.PostAsync($"copy/targets/{target}/retry")).Body!["copy"]!;
        Assert.Equal(1, (int)(await server.FinishedAsync(again))["result"]!["completed"]!);
        Assert.Null((await server.PostAsync($"copy/targets/{target}/retry")).Body!["copy"]);
    }

    [Fact]
    public async Task What_was_deleted_outside_stops_counting_and_a_new_session_starts_at_zero()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        await using var server = await TestServer.StartAsync();
        var target = await server.AddTargetAsync(dst.Path);
        await server.FinishedAsync(await CopyAsync(server, target, src.File("a.bin", 10), src.File("b.bin", 20)));
        File.Delete(Path.Combine(dst.Path, "a.bin"));
        var there = (await server.PostAsync($"copy/targets/{target}/refresh")).Body!;
        Assert.Equal((1, 20), ((int)there["files"]!, (int)there["bytes"]!));

        Assert.Equal(200, (await server.PostAsync($"copy/targets/{target}/new-session")).Status);
        Assert.Empty(await WorkAsync(server, target));
        Assert.True(File.Exists(Path.Combine(dst.Path, "b.bin")));
        var (status, error) = await server.PostAsync($"copy/targets/{target}/reconnect", new { path = dst.Path });
        Assert.Equal((409, "TargetStillConnected"), (status, (string)error!["code"]!));
    }

    [Fact]
    public async Task With_everything_in_there_is_nothing_without_room()
    {
        using var dst = new TempDir("dst");
        await using var server = await TestServer.StartAsync();
        var path = $"copy/targets/{await server.AddTargetAsync(dst.Path)}/no-room";
        Assert.Empty((await server.GetAsync(path)).Body!.AsArray());
        Assert.Null((await server.PostAsync($"{path}/requeue", new { })).Body!["copy"]);
        Assert.Equal(0, (int)(await server.DeleteAsync(path)).Body!["removed"]!);
    }

    private static async Task<long> CopyAsync(TestServer server, int target, params string[] paths) =>
        (long)(await server.PostAsync("copy/copies", new { paths, targets = new[] { target } })).Body!["id"]!;

    private static async Task<JsonArray> WorkAsync(TestServer server, int target) => (await server.GetAsync($"copy/targets/{target}/work")).Body!.AsArray();
}
