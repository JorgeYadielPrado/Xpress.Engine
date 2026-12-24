using Xpress.Engine.Copy.Tests;

namespace Xpress.Engine.Server.Tests;

/// <summary>Copiar por la API, con ficheros de verdad.</summary>
public sealed class CopyTests
{
    [Fact]
    public async Task A_folder_goes_whole_to_two_targets()
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        src.File("One/1.bin", 3_000_000);
        src.File("2.bin", 10, seed: 2);
        await using var server = await TestServer.StartAsync();
        int[] targets = [await server.AddTargetAsync(a.Path), await server.AddTargetAsync(b.Path)];

        var (status, copy) = await server.PostAsync("copy/copies", new { paths = new[] { src.Path }, targets });
        Assert.Equal(200, status);
        var end = await server.FinishedAsync((long)copy!["id"]!);

        Assert.Equal((4, 4, 100d, true), ((int)end["result"]!["completed"]!, (int)end["filesDone"]!, (double)end["percent"]!, (bool)end["isPlanned"]!));
        Assertions.SameTree(src.Path, Path.Combine(a.Path, Path.GetFileName(src.Path)));
        Assertions.SameTree(src.Path, Path.Combine(b.Path, Path.GetFileName(src.Path)));
        Assert.Equal([100d, 100d], (await server.GetAsync("copy/targets")).Body!.AsArray().Select(t => (double)t!["percent"]!));
    }

    [Fact]
    public async Task What_is_asked_arrives_to_the_engine()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var file = src.File("Serie/1.bin", 10);
        await using var server = await TestServer.StartAsync();
        var target = await server.AddTargetAsync(dst.Path);
        var copy = (await server.PostAsync("copy/copies", new
        {
            paths = new[] { file },
            targets = new[] { target },
            structure = "customFolder",
            customFolder = "Hoy",
            into = "Cliente",
            move = "delete",
        })).Body!;
        await server.FinishedAsync((long)copy["id"]!);
        Assert.Equal(["Cliente/Hoy/Serie/1.bin"], Assertions.Files(dst.Path));
        Assert.False(File.Exists(file));
    }

    [Fact]
    public async Task A_paused_target_waits_takes_more_paths_and_goes_on()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        await using var server = await TestServer.StartAsync();
        var target = await server.AddTargetAsync(dst.Path);
        Assert.Equal(200, (await server.PostAsync($"copy/targets/{target}/pause")).Status);
        var id = (long)(await server.PostAsync("copy/copies", new { paths = new[] { src.File("1.bin", 10) }, targets = new[] { target } })).Body!["id"]!;
        Assert.Equal(200, (await server.PostAsync($"copy/copies/{id}/paths", new { paths = new[] { src.File("2.bin", 20) } })).Status);
        Assert.True((bool)(await server.GetAsync("copy/targets")).Body![0]!["isPaused"]!);
        Assert.Empty(Assertions.Files(dst.Path));

        Assert.Equal(200, (await server.PostAsync($"copy/targets/{target}/resume")).Status);
        await server.FinishedAsync(id);
        Assertions.SameTree(src.Path, dst.Path);
        var (status, error) = await server.PostAsync($"copy/copies/{id}/paths", new { paths = new[] { src.Path } });
        Assert.Equal((409, "JobFinished"), (status, (string)error!["code"]!));
    }

    [Fact]
    public async Task A_mirror_says_before_what_it_would_delete()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        src.File("Serie/1.bin", 10);
        dst.File("Serie/sobra.bin", 5);
        await using var server = await TestServer.StartAsync();
        var target = await server.AddTargetAsync(dst.Path);
        var ask = new { paths = new[] { Path.Combine(src.Path, "Serie") }, targets = new[] { target }, mode = "mirror" };

        var plan = Assert.Single((await server.PostAsync("copy/copies/preview", ask)).Body!.AsArray())!;
        Assert.Equal(["Serie/sobra.bin"], plan["delete"]!.AsArray().Select(f => ((string)f!["path"]!).Replace('\\', '/')));
        Assert.Equal(["Serie/1.bin"], plan["copy"]!.AsArray().Select(f => ((string)f!["path"]!).Replace('\\', '/')));
        Assert.Equal(["Serie/sobra.bin"], Assertions.Files(dst.Path));

        await server.FinishedAsync((long)(await server.PostAsync("copy/copies", ask)).Body!["id"]!);
        Assert.Equal(["Serie/1.bin"], Assertions.Files(dst.Path));
    }

    [Fact]
    public async Task A_target_is_cloned_from_the_originals()
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        await using var server = await TestServer.StartAsync();
        var from = await server.AddTargetAsync(a.Path);
        var to = await server.AddTargetAsync(b.Path);
        await server.FinishedAsync((long)(await server.PostAsync("copy/copies", new { paths = new[] { src.File("1.bin", 10) }, targets = new[] { from } })).Body!["id"]!);
        await server.FinishedAsync((long)(await server.PostAsync("copy/copies/clone", new { from, targets = new[] { to } })).Body!["id"]!);
        Assertions.SameTree(a.Path, b.Path);
    }

    [Fact]
    public async Task With_everything_paused_a_single_file_is_cancelled()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        await using var server = await TestServer.StartAsync();
        var target = await server.AddTargetAsync(dst.Path);
        await server.PostAsync("copy/pause");
        var copy = (long)(await server.PostAsync("copy/copies", new { paths = new[] { src.File("1.bin", 10), src.File("2.bin", 20) }, targets = new[] { target } })).Body!["id"]!;
        System.Text.Json.Nodes.JsonArray work;
        while ((work = (await server.GetAsync($"copy/targets/{target}/work")).Body!.AsArray()).Count < 2)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        Assert.True((bool)(await server.GetAsync("copy/snapshot")).Body!["isPaused"]!);
        var file = (long)work[0]!["id"]!;
        Assert.True((bool)(await server.DeleteAsync($"copy/files/{file}")).Body!["cancelled"]!);
        Assert.False((bool)(await server.DeleteAsync($"copy/files/{file}")).Body!["cancelled"]!);
        await server.PostAsync("copy/resume");
        await server.FinishedAsync(copy);
        Assert.Equal(["2.bin"], Assertions.Files(dst.Path));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Cancelling_answers_when_nothing_is_left(bool wholeTarget)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        await using var server = await TestServer.StartAsync();
        var target = await server.AddTargetAsync(dst.Path);
        await server.PostAsync($"copy/targets/{target}/pause");
        var id = (long)(await server.PostAsync("copy/copies", new { paths = new[] { src.File("1.bin", 10) }, targets = new[] { target } })).Body!["id"]!;
        if (wholeTarget)
        {
            while ((int)(await server.GetAsync("copy/targets")).Body![0]!["files"]!["total"]! == 0)
            {
                await Task.Delay(10, TestContext.Current.CancellationToken);
            }

            Assert.Equal(200, (await server.PostAsync($"copy/targets/{target}/cancel")).Status);
        }
        else
        {
            Assert.Equal(200, (await server.DeleteAsync($"copy/copies/{id}")).Status);
        }

        Assert.Equal(1, (int)(await server.FinishedAsync(id))["result"]!["cancelled"]!);
        Assert.Empty(Assertions.Files(dst.Path));
    }
}
