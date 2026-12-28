using System.Text.Json.Nodes;
using Xpress.Engine.Copy.Tests;

namespace Xpress.Engine.Server.Tests;

/// <summary>Las herramientas: se piden, se siguen como una operación y se pregunta lo que encontraron.</summary>
public sealed class ToolTests : IDisposable
{
    private readonly TempDir _left = new("left");
    private readonly TempDir _right = new("right");

    [Fact]
    public async Task Many_are_renamed_after_seeing_how_they_end_up()
    {
        string[] paths = [_left.File("uno.txt", 1), _left.File("dos.txt", 1)];
        await using var server = await TestServer.StartAsync();
        var steps = (await server.PostAsync("copy/tools/rename/preview", new { paths, template = "foto {n:00}" })).Body!;
        Assert.Equal(["foto 01.txt", "foto 02.txt"], steps.AsArray().Select(s => (string)s!["newName"]!));
        Assert.Equal("InvalidRule", (string)(await server.PostAsync("copy/tools/rename/preview", new { paths, find = "(", isRegex = true })).Body!["code"]!);
        var check = new { steps = new[] { new { path = paths[0], newName = "a/b.txt" }, new { path = paths[1], newName = "tres.txt" } } };
        Assert.Equal([false, true], (await server.PostAsync("copy/tools/rename/check", check)).Body!.AsArray().Select(s => s!["problem"] is null));
        await EndedAsync(server, await server.PostAsync("copy/tools/rename", new { steps }));
        Assert.Equal(["foto 01.txt", "foto 02.txt"], Assertions.Files(_left.Path).Order());
    }

    [Fact]
    public async Task Two_folders_are_compared_and_made_equal()
    {
        _left.File("a.txt", 5);
        _right.File("sobra.txt", 5);
        await using var server = await TestServer.StartAsync();
        var id = await EndedAsync(server, await server.PostAsync("copy/tools/compare", new { left = _left.Path, right = _right.Path }));
        var all = (await server.GetAsync($"copy/tools/compare/{id}")).Body!["all"]!.AsArray();
        Assert.Equal([("a.txt", "onlyLeft"), ("sobra.txt", "onlyRight")], all.Select(d => ((string)d!["path"]!, (string)d["kind"]!)));
        var steps = (await server.PostAsync($"copy/tools/compare/{id}/preview", new { way = "toRight", deleteExtra = true })).Body!;
        Assert.Equal(["copyToRight", "deleteRight"], steps.AsArray().Select(s => (string)s!["action"]!));
        await EndedAsync(server, await server.PostAsync($"copy/tools/compare/{id}/sync", new { steps }));
        Assert.Equal(["a.txt"], Assertions.Files(_right.Path));
        Assert.Equal(404, (await server.GetAsync($"copy/tools/duplicates/{id}")).Status);   // era una comparación

        var wrong = await EndedAsync(server, await server.PostAsync("copy/tools/compare", new { left = _left.Path, right = Path.Combine(_left.Path, "dentro") }));
        Assert.Equal((400, "InsideItself"), ((await server.GetAsync($"copy/tools/compare/{wrong}")).Status, (string)(await server.GetAsync($"copy/tools/compare/{wrong}")).Body!["code"]!));
    }

    [Fact]
    public async Task Duplicates_and_checksums_are_found()
    {
        var file = _left.File("a.bin", 100);
        File.Copy(file, Path.Combine(_right.Path, "b.bin"));
        await using var server = await TestServer.StartAsync();
        var id = await EndedAsync(server, await server.PostAsync("copy/tools/duplicates", new { folders = new[] { _left.Path, _right.Path } }));
        var group = Assert.Single((await server.GetAsync($"copy/tools/duplicates/{id}")).Body!["groups"]!.AsArray())!;
        Assert.Equal((100L, 2), ((long)group["spare"]!, group["files"]!.AsArray().Count));

        id = await EndedAsync(server, await server.PostAsync("copy/tools/checksums", new { paths = new[] { file } }));
        var sums = (await server.GetAsync($"copy/tools/checksums/{id}?folder={Uri.EscapeDataString(_left.Path)}")).Body!;
        Assert.Equal(64, ((string)sums["sums"]![0]!["value"]!).Length);
        var list = Path.Combine(_left.Path, "lista.sha256");
        await File.WriteAllTextAsync(list, (string)sums["text"]!, TestContext.Current.CancellationToken);
        id = await EndedAsync(server, await server.PostAsync("copy/tools/checksums/check", new { list }));
        Assert.True((bool)Assert.Single((await server.GetAsync($"copy/tools/checksums/check/{id}")).Body!.AsArray())!["isRight"]!);
    }

    private static async Task<long> EndedAsync(TestServer server, (int Status, JsonNode? Body) started) => (long)(await server.EndedAsync(started))["id"]!;

    public void Dispose()
    {
        _left.Dispose();
        _right.Dispose();
    }
}
