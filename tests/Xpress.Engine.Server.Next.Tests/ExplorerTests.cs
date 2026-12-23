using System.Text.Json.Nodes;
using Xpress.Engine.Copy.Next.Tests;
using Xpress.Engine.Devices;

namespace Xpress.Engine.Server.Next.Tests;

/// <summary>El explorador por la API: mirar, cambiar y seguir lo que se hace por detrás.</summary>
public sealed class ExplorerTests : IDisposable
{
    private readonly TempDir _dir = new("dir");
    private readonly TempDir _other = new("other");

    private static string Q(string path) => Uri.EscapeDataString(path);

    private static string Names(JsonNode? listing) => listing!["entries"] is null ? listing.ToJsonString() : string.Join(' ', listing!["entries"]!.AsArray().Select(e => (string)e!["name"]!));

    [Fact]
    public async Task A_folder_is_seen_sorted_and_filtered()
    {
        _dir.File("b/x.bin", 10);
        _dir.File("a.txt", 30);
        _dir.File("c.mkv", 20);
        await using var server = await TestServer.StartAsync();
        Assert.Equal("FolderNotRemembered", (string)(await server.GetAsync($"copy/explorer/list?path={Q(_dir.Path)}&remembered=true")).Body!["code"]!);
        var all = (await server.GetAsync($"copy/explorer/list?path={Q(_dir.Path)}")).Body!;
        Assert.Equal("b a.txt c.mkv", Names(all));
        Assert.Equal(Path.GetDirectoryName(_dir.Path), (string)all["parent"]!);
        Assert.True((long)all["totalBytes"]! > 0);
        Assert.Equal("b c.mkv a.txt", Names((await server.GetAsync($"copy/explorer/list?path={Q(_dir.Path)}&sort=size&remembered=true")).Body));
        Assert.Equal("c.mkv", Names((await server.GetAsync($"copy/explorer/list?path={Q(_dir.Path)}&filter={Q("*.mkv")}")).Body));
        Assert.Equal("x.bin", Names((await server.GetAsync($"copy/explorer/search?path={Q(_dir.Path)}&text=x.b")).Body));
        Assert.Equal(3, (await server.GetAsync($"copy/explorer/flatten?path={Q(_dir.Path)}")).Body!["entries"]!.AsArray().Count);
        var size = (await server.PostAsync("copy/explorer/measure", new { paths = new[] { _dir.Path } })).Body!;
        Assert.Equal((3, 60L), ((int)size["files"]!, (long)size["bytes"]!));
    }

    [Fact]
    public async Task What_cannot_be_says_why()
    {
        var file = _dir.File("a.txt", 1);
        await using var server = await TestServer.StartAsync();
        await FailsAsync(404, "FolderGone", server.GetAsync($"copy/explorer/list?path={Q(_dir.Path + "/no")}"));
        await FailsAsync(400, "PathNotFull", server.GetAsync("copy/explorer/list?path=no"));
        await FailsAsync(400, "SearchMissing", server.GetAsync($"copy/explorer/search?path={Q(_dir.Path)}&text="));
        await FailsAsync(400, "InvalidName", server.PostAsync("copy/explorer/rename", new { path = file, name = "a/b" }));
        await FailsAsync(409, "AlreadyExists", server.PostAsync("copy/explorer/folders", new { parent = _dir.Path, name = "a.txt" }));
        await FailsAsync(409, "NotConnected", server.GetAsync($"copy/explorer/list?path={Q("mtp://nadie/uno")}"));
        await FailsAsync(404, "OperationNotFound", server.GetAsync("copy/operations/99"));

        static async Task FailsAsync(int status, string code, Task<(int Status, JsonNode? Body)> answer) =>
            Assert.Equal((status, code), ((await answer).Status, (string?)(await answer).Body!["code"]));
    }

    [Fact]
    public async Task Things_are_created_renamed_pasted_and_deleted()
    {
        var file = _dir.File("a.txt", 5);
        await using var server = await TestServer.StartAsync();
        var folder = (string)(await server.PostAsync("copy/explorer/folders", new { parent = _dir.Path, name = "Nueva" })).Body!["path"]!;
        Assert.True(Directory.Exists(folder));
        file = (string)(await server.PostAsync("copy/explorer/rename", new { path = file, name = "b.txt" })).Body!["path"]!;
        Assert.Equal("b.txt", Path.GetFileName(file));

        _other.File("b.txt", 9);
        var clash = Assert.Single((await server.PostAsync("copy/explorer/paste/preview", new { paths = new[] { file }, folder = _other.Path })).Body!.AsArray())!;
        Assert.Equal((5L, 9L), ((long)clash["source"]!["length"]!, (long)clash["there"]!["length"]!));
        var pasted = await EndedAsync(server, await server.PostAsync("copy/explorer/paste", new { paths = new[] { file }, folders = new[] { _other.Path, folder }, existing = "keepBoth" }));
        Assert.Equal(("copy", 2), ((string)pasted["kind"]!, (int)pasted["result"]!["files"]!));
        Assert.Equal(["b (2).txt", "b.txt"], Assertions.Files(_other.Path).Order());

        var deleted = await EndedAsync(server, await server.PostAsync("copy/explorer/delete", new { paths = new[] { folder } }));
        Assert.Equal((1, 0), ((int)deleted["result"]!["files"]!, deleted["result"]!["failed"]!.AsArray().Count));
        Assert.False(Directory.Exists(folder));
        Assert.Empty((await server.GetAsync("copy/operations")).Body!.AsArray());
        Assert.Equal(200, (await server.DeleteAsync($"copy/operations/{deleted["id"]}")).Status);   // ya no hace falta recordarla
        Assert.Equal(404, (await server.GetAsync($"copy/operations/{deleted["id"]}")).Status);
    }

    [Fact]
    public async Task Nothing_is_deleted_where_it_is_not_allowed()
    {
        var file = _dir.File("a.txt", 5);
        await using var server = await TestServer.StartAsync(devices: new FakeDevices().Plug(_dir.Path).Source);
        while ((await server.GetAsync("copy/devices")).Body!.AsArray() is not [{ } device] || device["target"] is null) await Task.Delay(20, TestContext.Current.CancellationToken);
        await server.PatchAsync($"copy/devices?id={Path.GetFileName(_dir.Path)}", new { canDelete = false });
        var (status, error) = await server.PostAsync("copy/explorer/delete", new { paths = new[] { file } });
        Assert.Equal((409, "DeleteNotAllowed"), (status, (string)error!["code"]!));
        Assert.True(File.Exists(file));
    }

    [Fact]
    public async Task What_others_change_in_an_open_folder_comes_through_the_channel()
    {
        await using var server = await TestServer.StartAsync();
        await foreach (var news in server.WatchAsync(TestContext.Current.CancellationToken))
        {
            if (news["changedFolders"]!.AsArray().Any(f => Path.GetFileName((string)f!) == Path.GetFileName(_dir.Path))) break;
            if (news["snapshot"] is null || File.Exists(Path.Combine(_dir.Path, "a.txt"))) continue;
            Assert.Equal(200, (await server.PutAsync("copy/explorer/watched", new { folders = new[] { _dir.Path } })).Status);
            await server.GetAsync($"copy/explorer/list?path={Q(_dir.Path)}");
            _dir.File("a.txt", 5);
        }
        Assert.Equal("a.txt", Names((await server.GetAsync($"copy/explorer/list?path={Q(_dir.Path)}")).Body));
    }

    [Fact]
    public async Task A_skipped_folder_is_not_shown_until_it_comes_back()
    {
        _dir.File("Sobra/a.txt", 5);
        await using var server = await TestServer.StartAsync();
        // Las carpetas temporales de macOS están dentro de una que se salta de serie: allí se ve todo.
        await server.PatchAsync("copy/settings", new { explorer = new { disks = new { skip = Array.Empty<string>() } } });
        var sobra = Path.Combine(_dir.Path, "Sobra");
        Assert.Equal(200, (await server.PostAsync("copy/explorer/skip", new { paths = new[] { sobra }, skip = true })).Status);
        var seen = (await server.GetAsync($"copy/explorer/list?path={Q(_dir.Path)}")).Body!;
        Assert.Equal(("", 1), (Names(seen), (int)seen["skippedCount"]!));
        Assert.Equal("Sobra", Names((await server.GetAsync($"copy/explorer/list?path={Q(_dir.Path)}&skipped=true")).Body));
        await server.PostAsync("copy/explorer/skip", new { paths = new[] { sobra }, skip = false });
        Assert.Equal("Sobra", Names((await server.GetAsync($"copy/explorer/list?path={Q(_dir.Path)}")).Body));
        var back = (await server.PatchAsync("copy/settings", new { explorer = new { disks = new { skip = (string[]?)null } } })).Body!;
        Assert.NotEmpty(back["settings"]!["explorer"]!["disks"]!["skip"]!.AsArray());   // las de serie
    }

    [Fact]
    public async Task Dropping_to_remove_takes_out_only_what_the_drop_left()
    {
        using var src = new TempDir("src");
        src.File("show/a.bin", 10);
        src.File("show/b.bin", 20);
        await using var server = await TestServer.StartAsync();
        var target = await server.AddTargetAsync(_dir.Path);
        var drop = new { paths = new[] { Path.Combine(src.Path, "show") }, targets = new[] { target }, structure = "keepFolder" };
        await server.FinishedAsync((long)(await server.PostAsync("copy/copies", drop)).Body!["id"]!);
        _dir.File("show/mio.txt", 1);
        File.WriteAllBytes(Path.Combine(_dir.Path, "show", "b.bin"), new byte[3]);

        var plan = Assert.Single((await server.PostAsync("copy/removals/preview", drop)).Body!.AsArray())!;
        Assert.Equal((1, 10L, 1), ((int)plan["files"]!, (long)plan["bytes"]!, plan["different"]!.AsArray().Count));
        var removed = await EndedAsync(server, await server.PostAsync("copy/removals", drop));
        Assert.Equal(1, (int)removed["result"]!["files"]!);
        Assert.Equal([Path.Combine("show", "b.bin"), Path.Combine("show", "mio.txt")], Assertions.Files(_dir.Path).Order());
        Assert.Equal(0, (int)(await server.PostAsync("copy/removals", drop)).Body!["targets"]!);
    }

    private static async Task<JsonNode> EndedAsync(TestServer server, (int Status, JsonNode? Body) started)
    {
        Assert.Equal(200, started.Status);
        for (var limit = DateTime.UtcNow.AddSeconds(20); DateTime.UtcNow < limit; await Task.Delay(20, TestContext.Current.CancellationToken))
            if ((await server.GetAsync($"copy/operations/{started.Body!["operation"]}")).Body is { } now && now["result"] is not null) return now;
        throw new TimeoutException();
    }

    public void Dispose()
    {
        _dir.Dispose();
        _other.Dispose();
    }
}
