using System.Diagnostics;
using System.Text.Json.Nodes;
using Xpress.Engine.Copy.Tests;

namespace Xpress.Engine.Server.Tests;

/// <summary>Convertir, como lo haría la app. Que el resultado esté bien lo prueban los del motor de convertir.</summary>
public sealed class ConvertTests
{
    private static readonly object _mp4 = new { format = "mp4" };

    private static async Task<JsonNode> WaitAsync(TestServer server, string id, params string[] states)
    {
        for (var limit = DateTime.UtcNow.AddSeconds(30); DateTime.UtcNow < limit; await Task.Delay(20, TestContext.Current.CancellationToken))
        {
            if ((await server.GetAsync("convert/jobs")).Body!.AsArray().FirstOrDefault(job => (string)job!["id"]! == id) is { } job && states.Contains((string)job["state"]!))
            {
                return job;
            }
        }

        throw new TimeoutException();
    }

    private static async Task<string> AddAsync(TestServer server, string source, string output)
    {
        var (status, added) = await server.PostAsync("convert/jobs", new { files = new[] { new { source, output } }, profile = _mp4 });
        Assert.Equal(200, status);
        return (string)added![0]!["id"]!;
    }

    [Fact]
    public async Task Without_ffmpeg_everything_answers_and_says_what_is_missing()
    {
        await using var server = await TestServer.StartAsync();
        using var dir = new TempDir("videos");
        var source = dir.File("Serie/T1/a.mkv", 100);
        dir.File("Serie/leeme.txt", 5);

        Assert.Contains((await server.GetAsync("convert/formats")).Body!.AsArray(), one => (string)one!["format"]! == "avi" && (string)one["video"]![0]! == "mpeg4");
        Assert.False((bool)(await server.GetAsync("convert/tools")).Body!["isReady"]!);
        var found = (await server.PostAsync("convert/files", new { paths = new[] { Path.Combine(dir.Path, "Serie") } })).Body!["files"]!.AsArray();
        Assert.Equal(Path.Combine("Serie", "T1", "a.mkv"), (string)Assert.Single(found)!["relative"]!);
        Assert.Equal("toolsMissing", (string)(await server.PostAsync("convert/analyze", new { sources = new[] { source }, profile = new { profile = _mp4 } })).Body![0]!["look"]!["problem"]!["code"]!);
        Assert.Equal(409, (await server.PostAsync("convert/preview", new { source, profile = _mp4 })).Status);

        var id = await AddAsync(server, source, Path.Combine(dir.Path, "a.mp4"));
        var job = await WaitAsync(server, id, "failed");
        Assert.Equal("toolsMissing", (string)job["problem"]!["code"]!);
        Assert.NotEqual("ToolsMissing", (string)job["problem"]!["message"]!);
    }

    [Fact]
    public async Task What_is_being_prepared_is_told_by_its_channel()
    {
        await using var server = await TestServer.StartAsync();
        using var dir = new TempDir("videos");
        var (a, b) = (dir.File("Serie/a.mkv", 10), dir.File("Serie/b.mkv", 10));
        await using var live = server.WatchAsync(TestContext.Current.CancellationToken, "convert/drafts/live").GetAsyncEnumerator(TestContext.Current.CancellationToken);
        Assert.True(await live.MoveNextAsync());
        Assert.True((bool)live.Current["isAll"]!);
        Assert.Empty(live.Current["drafts"]!.AsArray());

        Assert.Equal(200, (await server.PutAsync("convert/drafts/profiles", new { common = "tv", all = new { tv = new { profile = _mp4, leastSaving = 10 } } })).Status);
        var added = (await server.PostAsync("convert/drafts", new { paths = new[] { Path.Combine(dir.Path, "Serie") } })).Body!;
        Assert.Equal((2, false), ((int)added["count"]!, (bool)added["isCut"]!));
        await UntilAsync(news => news["drafts"]!.AsArray().Count == 2);
        Assert.Equal(("tv", "reading", false), ((string)live.Current["common"]!, (string)live.Current["drafts"]![0]!["state"]!, (bool)live.Current["drafts"]![0]!["isReady"]!));

        await server.PutAsync("convert/drafts/choices", new { choices = new Dictionary<string, object> { [a] = new { isForced = true, notes = "mío" } } });
        await UntilAsync(news => news["drafts"]!.AsArray() is [{ } only] && (string)only["source"]! == a && (bool)only["isReady"]! && (string)only["choice"]!["notes"]! == "mío");
        await server.PostAsync("convert/drafts/remove", new { sources = new[] { b } });
        await UntilAsync(news => news["gone"]!.AsArray() is [{ } gone] && (string)gone! == b);
        Assert.Equal(400, (await server.PutAsync("convert/drafts/profiles", new { all = new { Bad = new { profile = new { format = "mp4", video = new { quality = 900 } } } } })).Status);
        Assert.Equal(400, (await server.PostAsync("convert/drafts/back", new { files = new[] { new { source = "a.mkv", relative = "a.mkv", length = 1, choice = new { } } } })).Status);

        async Task UntilAsync(Func<JsonNode, bool> isIt)
        {
            do
            {
                Assert.True(await live.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken));
            }
            while (!isIt(live.Current));
        }
    }

    [Fact]
    public async Task Only_video_and_sound_are_taken_also_one_by_one()
    {
        await using var server = await TestServer.StartAsync();
        using var dir = new TempDir("videos");
        var paths = new[] { "a.MKV", "b.mp3", "VIDEO.DAT", "c.pdf", "d.jpg", "e.srt", "f.zip", "sin extension", "._a.mkv" }.Select(name => dir.File(name, 5)).ToArray();

        var found = (await server.PostAsync("convert/files", new { paths })).Body!["files"]!.AsArray();
        Assert.Equal(["a.MKV", "b.mp3", "VIDEO.DAT"], found.Select(one => (string)one!["relative"]!));
        Assert.Empty((await server.PostAsync("convert/files", new { paths = paths[3..] })).Body!["files"]!.AsArray());
    }

    [Fact]
    public async Task With_folder_names_only_what_is_in_them_is_taken()
    {
        await using var server = await TestServer.StartAsync();
        using var dir = new TempDir("videos");
        dir.File("Semana/PASIÓN TURCA [12-03-2026]/1.mkv", 5);
        dir.File("Semana/Niños/Nin\u0303os 2/1.mkv", 5);
        dir.File("Semana/Otra/1.mkv", 5);
        var paths = new[] { Path.Combine(dir.Path, "Semana") };

        Assert.Equal(["PASIÓN TURCA [12-03-2026]"], await TakenAsync("pasion turca"));
        Assert.Equal(["Niños", "PASIÓN TURCA [12-03-2026]"], await TakenAsync("Turca", " niños 2 "));
        Assert.Empty(await TakenAsync("no está"));
        Assert.Equal(3, (await TakenAsync()).Length);
        Assert.Equal(3, (await TakenAsync("  ")).Length);

        async Task<string[]> TakenAsync(params string[] folders) =>
            [.. (await server.PostAsync("convert/files", new { paths, folders })).Body!["files"]!.AsArray().Select(one => ((string)one!["relative"]!).Split('/', '\\')[1]).Order(StringComparer.Ordinal)];
    }

    [Fact]
    public async Task The_queue_tells_which_profile_each_one_uses()
    {
        await using var server = await TestServer.StartAsync();
        using var dir = new TempDir("videos");
        await server.PostAsync("convert/jobs", new
        {
            files = new[] { new { source = dir.File("a.mkv", 10), output = Path.Combine(dir.Path, "a.mp4") } },
            profile = new { format = "mp4", video = new { width = 500, quality = 63 } },
            profileName = "Mi televisor",
        });

        var job = Assert.Single((await server.GetAsync("convert/jobs")).Body!.AsArray())!;
        Assert.Equal("Mi televisor", (string)job["profileName"]!);
        Assert.Equal((500, 63), ((int)job["profile"]!["video"]!["width"]!, (int)job["profile"]!["video"]!["quality"]!));
    }

    [Fact]
    public async Task The_queue_is_paused_ordered_cancelled_retried_and_emptied()
    {
        await using var server = await TestServer.StartAsync();
        using var dir = new TempDir("videos");
        var settings = (await server.PutAsync("convert/settings", new { parallel = 99, isPaused = true })).Body!;
        Assert.Equal((8, true), ((int)settings["parallel"]!, (bool)settings["isPaused"]!));

        var (a, b) = (await AddAsync(server, dir.File("a.mkv", 1), Path.Combine(dir.Path, "a.mp4")), await AddAsync(server, dir.File("b.mkv", 1), Path.Combine(dir.Path, "b.mp4")));
        var again = await server.PostAsync("convert/jobs", new { files = new[] { new { source = Path.Combine(dir.Path, "a.mkv"), output = Path.Combine(dir.Path, "a.mp4") } }, profile = _mp4 });
        Assert.Equal("outputTaken", (string)again.Body![0]!["problem"]!["code"]!);

        Assert.Equal(200, (await server.PostAsync("convert/jobs/move", new { ids = new[] { b }, before = a })).Status);
        Assert.Equal([b, a], (await server.GetAsync("convert/jobs")).Body!.AsArray().Select(job => (string)job!["id"]!));
        await server.PostAsync("convert/jobs/pause", new { ids = new[] { a } });
        await WaitAsync(server, a, "paused");
        await server.PostAsync("convert/jobs/resume", new { ids = new[] { a } });
        await WaitAsync(server, a, "waiting");
        await server.PostAsync("convert/jobs/cancel", new { ids = new[] { a } });
        await WaitAsync(server, a, "cancelled");
        await server.PostAsync("convert/jobs/retry", new { ids = new[] { a } });
        await WaitAsync(server, a, "waiting");
        await server.PostAsync("convert/jobs/remove", new { ids = new[] { a, b } });
        Assert.Empty((await server.GetAsync("convert/jobs")).Body!.AsArray());
        Assert.True((bool)(await server.GetAsync("convert/settings")).Body!["isPaused"]!);
    }

    [Theory]
    [InlineData("""{"source":"/x/a.mkv","profile":{"format":"mp4","video":{"quality":500}}}""", "profile.video.quality")]
    [InlineData("""{"source":"a.mkv","profile":{"format":"mp4"}}""", "source")]
    [InlineData("""{"source":"/x/a.mkv","profile":{"format":"gif"}}""", "profile.format")]
    public async Task A_wrong_value_says_which_one(string body, string field)
    {
        await using var server = await TestServer.StartAsync();
        var (status, error) = await server.PostTextAsync("convert/preview", OperatingSystem.IsWindows() ? body.Replace("/x/", "C:/x/") : body, "application/json");
        Assert.Equal((400, "InvalidRequest"), (status, (string)error!["code"]!));
        Assert.True(error["fields"]!.AsObject().ContainsKey(field));
    }

    [Fact]
    public async Task With_ffmpeg_a_video_is_looked_at_previewed_and_converted()
    {
        var tools = Environment.GetEnvironmentVariable("XPRESS_FFMPEG");
        Assert.SkipWhen(tools is null, "FFmpeg is not here: set XPRESS_FFMPEG to its folder.");
        using var dir = new TempDir("videos");
        var source = Path.Combine(dir.Path, "a.mkv");
        using (var make = Process.Start(Path.Combine(tools, "ffmpeg"), ["-v", "error", "-f", "lavfi", "-i", "testsrc2=s=320x240:r=25:d=2", "-f", "lavfi", "-i", "sine=d=2", source]))
        {
            await make.WaitForExitAsync(TestContext.Current.CancellationToken);
        }

        await using var server = await TestServer.StartAsync(tools: tools);
        var seen = (await server.PostAsync("convert/analyze", new { sources = new[] { source }, profile = new { profile = _mp4 } })).Body![0]!["look"]!;
        Assert.Equal((320, "1"), ((int)seen["media"]!["video"]!["width"]!, (string)seen["audioTracks"]![0]!));
        Assert.True((long)seen["estimate"]!["bytes"]! > 0);
        Assert.StartsWith("data:image/jpeg;base64,", (string)(await server.PostAsync("convert/preview", new { source, profile = _mp4, sample = "Hola" })).Body!["image"]!);

        var job = await WaitAsync(server, await AddAsync(server, source, Path.Combine(dir.Path, "sale", "a.mp4")), "done", "failed");
        Assert.Equal("done", (string)job["state"]!);
        Assert.Equal(new FileInfo(Path.Combine(dir.Path, "sale", "a.mp4")).Length, (long)job["outputLength"]!);
    }

    [Fact]
    public async Task The_queue_goes_to_another_computer_in_a_file()
    {
        await using var home = await TestServer.StartAsync();
        await using var shop = await TestServer.StartAsync();
        using var dir = new TempDir("videos");
        var path = Path.Combine(dir.Path, "cola.json");
        Assert.Equal("NothingLeft", (string)(await home.PostAsync("convert/queue-file", new { path })).Body!["code"]!);
        Assert.Equal(400, (await home.PostAsync("convert/queue-file", new { path = "cola.json" })).Status);

        var id = await AddAsync(home, dir.File("a.mkv", 100), Path.Combine(dir.Path, "a.mp4"));
        await WaitAsync(home, id, "failed");
        Assert.Equal(1, (int)(await home.PostAsync("convert/queue-file", new { path })).Body!["count"]!);

        var look = (await shop.PostAsync("convert/queue-file/read", new { path })).Body!;
        Assert.Equal((1, 0, 0, true), ((int)look["found"]!, (int)look["drafts"]!, look["missing"]!.AsArray().Count, (bool)look["canStay"]!));
        Assert.Equal(400, (await shop.PostAsync("convert/queue-file/load", new { path, place = "folder" })).Status);
        Assert.Equal(1, (int)(await shop.PostAsync("convert/queue-file/load", new { path, place = "same" })).Body!["added"]!);
        Assert.Equal(Path.Combine(dir.Path, "a.mp4"), (string)(await shop.GetAsync("convert/jobs")).Body![0]!["output"]!);

        var (status, refused) = await shop.PostAsync("convert/queue-file/read", new { path = dir.File("otro.json", 10) });
        Assert.Equal((409, "NotAQueue"), (status, (string)refused!["code"]!));
    }
}
