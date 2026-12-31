using System.Text.Json.Nodes;
using Xpress.Engine.Copy;
using Xpress.Engine.Copy.Tests;

namespace Xpress.Engine.Server.Tests;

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

    // Lo que ya está: igual, otro con su nombre, y el mismo en otra carpeta.
    [Fact]
    public async Task What_is_already_there_is_copied_or_not_as_set()
    {
        using var usb = new TempDir("usb");
        using var src = new TempDir("src");
        await using var server = await TestServer.StartAsync();
        var target = await server.AddTargetAsync(usb.Path);
        var first = src.File("1/a.bin", 1_000, seed: 1);
        var other = src.File("2/a.bin", 2_000, seed: 2);

        await CopyAsync(first, "");
        await CopyAsync(first, "");
        Assert.Equal(0, await RecopiedAsync());
        await server.PatchAsync("copy/settings", new { files = new { skipIdentical = false } });
        await CopyAsync(first, "");
        Assert.Equal(1, await RecopiedAsync());

        await server.PatchAsync("copy/settings", new { files = new { conflicts = "keepFirst" } });
        await CopyAsync(other, "");
        Assert.Equal(1_000, new FileInfo(Path.Combine(usb.Path, "a.bin")).Length);
        await server.PatchAsync("copy/settings", new { files = new { conflicts = "replace" } });
        await CopyAsync(other, "");
        Assert.Equal(2_000, new FileInfo(Path.Combine(usb.Path, "a.bin")).Length);

        await CopyAsync(other, "x");
        Assert.False(File.Exists(Path.Combine(usb.Path, "x", "a.bin")));
        await server.PatchAsync("copy/settings", new { files = new { repeats = "copyEveryPath" } });
        await CopyAsync(other, "x");
        Assert.True(File.Exists(Path.Combine(usb.Path, "x", "a.bin")));

        async Task CopyAsync(string path, string into) =>
            await server.FinishedAsync((long)(await server.PostAsync("copy/copies", new { paths = new[] { path }, targets = new[] { target }, into, structure = "noStructure" })).Body!["id"]!);

        async Task<int> RecopiedAsync() => (int)(await server.GetAsync("copy/targets")).Body!.AsArray().Single(t => (int)t!["id"]! == target)!["files"]!["recopied"]!;
    }

    // Vale también en los destinos que ya hay; en los de pegar no, que siguen a su manera.
    [Fact]
    public async Task What_does_not_fit_is_treated_as_set_also_where_it_was_already_copying()
    {
        using var usb = new TempDir("usb");
        using var later = new TempDir("later");
        using var pasted = new TempDir("pasted");
        await using var server = await TestServer.StartAsync();
        var target = server.Engine.Target(new TargetId(await server.AddTargetAsync(usb.Path)));
        var paste = await server.Engine.AddTargetAsync(pasted.Path, new TargetConfig { SessionMarker = false, AutoRequeueNoRoom = false });

        await server.PatchAsync("copy/settings", new { files = new { autoRequeueNoRoom = false } });
        Assert.Equal((true, false), await OfAsync(target));
        await server.PatchAsync("copy/settings", new { files = new { keepNoRoom = false } });
        Assert.Equal((false, false), await OfAsync(target));
        Assert.Equal((false, false), await OfAsync(server.Engine.Target(new TargetId(await server.AddTargetAsync(later.Path)))));
        await server.PatchAsync("copy/settings", new { files = new { keepNoRoom = true, autoRequeueNoRoom = true } });
        Assert.Equal((true, true), await OfAsync(target));
        Assert.Equal((true, false), await OfAsync(paste));

        static async Task<(bool, bool)> OfAsync(CopyTarget target) => await target.ConfigAsync() is { } its ? (its.KeepNoRoom, its.AutoRequeueNoRoom) : default;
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
