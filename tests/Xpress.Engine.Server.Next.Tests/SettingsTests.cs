using System.Text.Json.Nodes;
using Xpress.Engine.Copy.Next.Tests;

namespace Xpress.Engine.Server.Next.Tests;

/// <summary>Los ajustes por la API: se cambian sueltos, se guardan y se aplican.</summary>
public sealed class SettingsTests
{
    [Fact]
    public async Task Only_what_comes_changes_and_it_is_kept()
    {
        using var data = new TempDir("data");
        await using (var server = await TestServer.StartAsync(data: data.Path))
        {
            Assert.Equal("basic", Text(await SeenAsync(server), "memory", "preset"));
            var changed = await server.PatchAsync("copy/settings", new { general = new { moveRemoval = "delete", pauseMinutes = 15 }, files = new { smallFiles = "shared" } });
            Assert.Equal(200, changed.Status);
            Assert.False((bool)changed.Body!["restartRequired"]!);
        }
        await using (var server = await TestServer.StartAsync(data: data.Path))
        {
            var settings = await SeenAsync(server);
            Assert.Equal(("delete", "15", "shared", "es"),
                (Text(settings, "general", "moveRemoval"), Text(settings, "general", "pauseMinutes"), Text(settings, "files", "smallFiles"), Text(settings, "general", "language")));
            var back = (await server.PatchAsync("copy/settings", new JsonObject { ["general"] = new JsonObject { ["moveRemoval"] = null } })).Body!["settings"]!;
            Assert.Equal(("recycle", "15"), (Text(back, "general", "moveRemoval"), Text(back, "general", "pauseMinutes")));
        }
    }

    [Fact]
    public async Task The_language_changes_at_once()
    {
        await using var server = await TestServer.StartAsync();
        Assert.Equal("No existe ese destino.", (string)(await server.PostAsync("copy/targets/99/pause")).Body!["message"]!);
        await server.PatchAsync("copy/settings", new { general = new { language = "en" } });
        Assert.Equal("That target does not exist.", (string)(await server.PostAsync("copy/targets/99/pause")).Body!["message"]!);
    }

    [Fact]
    public async Task What_only_holds_at_start_says_so()
    {
        await using var server = await TestServer.StartAsync();
        Assert.True((bool)(await server.PatchAsync("copy/settings", new { files = new { sharedChunk = 1024 * 1024 } })).Body!["restartRequired"]!);
        Assert.False((bool)(await server.PatchAsync("copy/settings", new { files = new { sharedChunk = 7 * 1024 * 1024 } })).Body!["restartRequired"]!);
    }

    [Fact]
    public async Task What_is_not_valid_changes_nothing()
    {
        await using var server = await TestServer.StartAsync();
        var (status, error) = await server.PatchAsync("copy/settings", new { files = new { sharedChunk = 1 }, general = new { language = "en" } });
        Assert.Equal((400, "SharedChunkOutOfRange"), (status, (string)error!["code"]!));
        (status, error) = await server.PatchAsync("copy/settings", new { general = new { language = "fr" } });
        Assert.Equal((400, "InvalidRequest"), (status, (string)error!["code"]!));
        Assert.Equal("No es válido.", (string)error["fields"]!["general.language"]!);
        Assert.Equal("es", Text(await SeenAsync(server), "general", "language"));
    }

    [Fact]
    public async Task Broken_settings_do_not_stop_it_from_starting()
    {
        using var data = new TempDir("data");
        Directory.CreateDirectory(Path.Combine(data.Path, "copy"));
        await File.WriteAllTextAsync(Path.Combine(data.Path, "copy", "settings.json"), "{ roto", TestContext.Current.CancellationToken);
        await using var server = await TestServer.StartAsync(data: data.Path);
        Assert.Equal("es", Text(await SeenAsync(server), "general", "language"));
    }

    [Fact]
    public async Task Writing_without_cache_needs_a_chunk_that_fits()
    {
        await using var server = await TestServer.StartAsync();
        var (status, error) = await server.PatchAsync("copy/settings", new { files = new { sharedChunk = 1_000_001 } });
        Assert.Equal((400, "UnbufferedChunkAlignment"), (status, (string)error!["code"]!));
        (status, error) = await server.PatchAsync("copy/settings", new { structure = new { customFolder = "../fuera" } });
        Assert.Equal((400, "InvalidFolderName"), (status, (string)error!["code"]!));
    }

    [Fact]
    public async Task The_memory_levels_are_for_this_computer()
    {
        await using var server = await TestServer.StartAsync();
        var levels = (await server.GetAsync("copy/settings/memory-presets")).Body!;
        Assert.Equal(["basic", "balanced"], levels["presets"]!.AsArray().Select(p => (string)p!["preset"]!));
        Assert.True((long)levels["machineRam"]! > 0);
    }

    private static async Task<JsonNode> SeenAsync(TestServer server) => (await server.GetAsync("copy/settings")).Body!["settings"]!;

    private static string? Text(JsonNode settings, string group, string name) => settings[group]![name]?.ToString();
}
