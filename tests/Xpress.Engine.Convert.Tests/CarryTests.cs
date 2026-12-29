using Xpress.Engine.Convert.Media;
using Xpress.Engine.Copy.Tests;

namespace Xpress.Engine.Convert.Tests;

/// <summary>Seguir la cola en otro equipo: dos motores, cada uno con lo suyo, y una carpeta que hace de disco externo y cambia de sitio.</summary>
public sealed class CarryTests : IAsyncDisposable
{
    private readonly TempDir _dir = new("carry");
    private readonly FakeTools _tools = new();
    private readonly List<ConvertEngine> _engines = [];
    private string _disk;
    private ConvertEngine? _stranger;

    public CarryTests() => _disk = Path.Combine(_dir.Path, "E");

    private string QueueFile => Path.Combine(_disk, "cola.json");

    private ConvertEngine Open(string computer)
    {
        var engine = new ConvertEngine(new ConvertOptions { Folder = Path.Combine(_dir.Path, computer) }, _tools);
        _engines.Add(engine);
        return engine;
    }

    private async Task CloseAsync(ConvertEngine engine)
    {
        _engines.Remove(engine);
        await engine.DisposeAsync();
    }

    private string Video(string name)
    {
        name = name.Replace('/', Path.DirectorySeparatorChar);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(_disk, name))!);
        File.WriteAllBytes(Path.Combine(_disk, name), new byte[1000]);
        return Path.Combine(_disk, name);
    }

    private ConvertRequest Request(string name, string? output = null) =>
        new(Video($"in/{name}.mkv"), output ?? Path.Combine(_disk, "out", name + ".mp4"), new ConvertProfile(), ProfileName: "Tele");

    /// <summary>Otro equipo, otra letra.</summary>
    private void MoveDisk(string letter)
    {
        var next = Path.Combine(_dir.Path, letter);
        Directory.Move(_disk, next);
        _disk = next;
    }

    private static async Task UntilAsync(Func<bool> isTrue)
    {
        for (var limit = DateTime.UtcNow.AddSeconds(30); !isTrue(); await Task.Delay(10, TestContext.Current.CancellationToken))
        {
            Assert.True(DateTime.UtcNow < limit, "It never happened.");
        }
    }

    private void Hold(string held) =>
        _tools.Convert = async (command, cancel) =>
        {
            if (command.Arguments[^1].Contains(held))
            {
                await Task.Delay(Timeout.Infinite, cancel);
            }

            return FakeTools.Written(command);
        };

    /// <summary>Lo que diría un equipo que no tiene nada.</summary>
    private async Task<(CarriedLook? Look, CarryProblem? Problem)> LookAsync()
    {
        _stranger ??= Open("stranger");
        return await _stranger.Carrier.LookAsync(QueueFile, TestContext.Current.CancellationToken);
    }

    private async Task<int> LeftAsync() => (await LookAsync()).Look is { } look ? look.Found + look.Drafts + look.Missing.Count : -1;

    private async Task UntilLeftAsync(int count)
    {
        for (var limit = DateTime.UtcNow.AddSeconds(30); await LeftAsync() != count; await Task.Delay(10, TestContext.Current.CancellationToken))
        {
            Assert.True(DateTime.UtcNow < limit, $"{await LeftAsync()} left, not {count}.");
        }
    }

    [Fact]
    public async Task After_a_power_cut_the_rest_goes_on_in_another_computer()
    {
        Hold("b.mp4");
        var home = Open("home");
        home.Queue.Change(new ConvertSettings(Parallel: 1));
        home.Queue.Add([
            Request("a"),
            Request("b") with { AudioTracks = ["2"], Profile = new ConvertProfile(Video: new VideoProfile(Quality: 55)) },
            Request("c"),
        ]);
        await home.Carrier.SaveAsync(QueueFile);
        // El primero acaba y sale solo del fichero; el segundo se queda a medias.
        await UntilLeftAsync(2);

        // El disco se va tal como quedó: nadie guardó nada al irse la corriente.
        await CloseAsync(home);
        MoveDisk("F");
        _tools.Convert = (command, _) => Task.FromResult(FakeTools.Written(command));
        var shop = Open("shop");
        var (look, _) = await LookAsync();
        Assert.Equal((2, 0, true), (look!.Found, look.Missing.Count, look.CanStay));
        Assert.Empty(shop.Queue.Jobs);

        var (load, _) = await shop.Carrier.LoadAsync(QueueFile, CarryPlace.Same, null);
        Assert.Equal(new CarriedLoad(2, 0, 0, 0, 0), load);
        await UntilAsync(() => shop.Queue.Jobs.All(job => job.State == JobState.Done));
        var second = shop.Queue.Jobs[0].Request;
        Assert.Equal((Path.Combine(_disk, "in", "b.mkv"), Path.Combine(_disk, "out", "b.mp4")), (second.Source, second.Output));
        Assert.Equal(("Tele", 55, "2"), (second.ProfileName, second.Profile.Video!.Quality, Assert.Single(second.AudioTracks!)));
        Assert.True(File.Exists(Path.Combine(_disk, "out", "c.mp4")));
        await UntilLeftAsync(0);
    }

    [Fact]
    public async Task The_first_computer_never_writes_over_what_the_second_did()
    {
        Hold(".mp4");
        var (home, shop) = (Open("home"), Open("shop"));
        home.Queue.Add([Request("a"), Request("b"), Request("c")]);
        await home.Carrier.SaveAsync(QueueFile);
        await shop.Carrier.LoadAsync(QueueFile, CarryPlace.Folder, Path.Combine(_dir.Path, "elsewhere"));

        await home.Queue.CancelAsync(home.Queue.Jobs.Select(job => job.Id).ToHashSet());
        await CloseAsync(home);
        Assert.Equal(3, await LeftAsync());

        await shop.Queue.CancelAsync(new HashSet<Guid> { shop.Queue.Jobs[0].Id });
        await UntilLeftAsync(2);
    }

    [Fact]
    public async Task What_is_already_converted_is_not_done_again_and_what_is_missing_waits_in_the_file()
    {
        Hold(".mp4");
        var (home, shop) = (Open("home"), Open("shop"));
        home.Queue.Add([Request("a"), Request("b"), Request("c")]);
        await home.Carrier.SaveAsync(QueueFile);
        await CloseAsync(home);
        MoveDisk("F");
        Video("out/a.mp4");
        File.Delete(Path.Combine(_disk, "in", "c.mkv"));

        Assert.Equal("c.mkv", Assert.Single((await LookAsync()).Look!.Missing));
        Assert.Equal(new CarriedLoad(1, 0, 1, 1, 0), (await shop.Carrier.LoadAsync(QueueFile, CarryPlace.Same, null)).Load);
        Assert.Equal(2, await LeftAsync());
        // Cargarla dos veces no la dobla.
        Assert.Equal(new CarriedLoad(0, 0, 1, 1, 0), (await shop.Carrier.LoadAsync(QueueFile, CarryPlace.Same, null)).Load);
        Assert.Single(shop.Queue.Jobs);
        await shop.Queue.CancelAsync(shop.Queue.Jobs.Select(job => job.Id).ToHashSet());
        await UntilLeftAsync(1);
    }

    [Fact]
    public async Task What_came_out_in_the_first_computer_comes_out_where_it_is_told_with_its_folders()
    {
        Hold(".mp4");
        var (home, shop) = (Open("home"), Open("shop"));
        var done = Path.Combine(_dir.Path, "done");
        var subtitle = Video("in/a.es.srt");
        var mark = Video("logo.png");
        home.Queue.Add([
            Request("a", Path.Combine(done, "Ana", "a.mp4")) with { SubtitleTracks = [subtitle], Profile = new ConvertProfile(Watermark: new Watermark(mark)) },
            Request("b", Path.Combine(done, "Luis", "b.mp4")) with { Profile = new ConvertProfile(Watermark: new Watermark(Path.Combine(_dir.Path, "gone.png"))) },
        ]);
        await home.Carrier.SaveAsync(QueueFile);
        await CloseAsync(home);
        MoveDisk("F");

        Assert.Equal("gone.png", Path.GetFileName(Assert.Single((await LookAsync()).Look!.MissingImages)));
        var other = Path.Combine(_dir.Path, "other");
        await shop.Carrier.LoadAsync(QueueFile, CarryPlace.Folder, other);
        var (first, second) = (shop.Queue.Jobs[0].Request, shop.Queue.Jobs[1].Request);
        Assert.Equal((Path.Combine(other, "Ana", "a.mp4"), Path.Combine(other, "Luis", "b.mp4")), (first.Output, second.Output));
        Assert.Equal((Path.Combine(_disk, "in", "a.es.srt"), Path.Combine(_disk, "logo.png")), (Assert.Single(first.SubtitleTracks!), first.Profile.Watermark!.Image));

        var third = Open("third");
        await third.Carrier.LoadAsync(QueueFile, CarryPlace.Beside, null);
        Assert.Equal(Path.Combine(_disk, "in", "a.mp4"), third.Queue.Jobs[0].Request.Output);
    }

    [Fact]
    public async Task Without_its_disk_the_file_is_left_alone()
    {
        Hold("b.mp4");
        var home = Open("home");
        home.Queue.Add([Request("a", Path.Combine(_dir.Path, "a.mp4")), Request("b")]);
        await home.Carrier.SaveAsync(QueueFile);
        await UntilLeftAsync(1);
        File.Delete(QueueFile);
        await home.Queue.CancelAsync(home.Queue.Jobs.Select(job => job.Id).ToHashSet());
        await CloseAsync(home);
        Assert.False(File.Exists(QueueFile));
    }

    [Fact]
    public async Task What_failed_goes_too_and_with_nothing_left_there_is_no_file()
    {
        var home = Open("home");
        Assert.Equal(CarryProblem.NothingLeft, (await home.Carrier.SaveAsync(QueueFile)).Problem);
        _tools.Convert = (_, _) => Task.FromResult(FakeTools.Bad("no"));
        home.Queue.Add([Request("a")]);
        await UntilAsync(() => home.Queue.Jobs[0].State == JobState.Failed);
        Assert.Equal(1, (await home.Carrier.SaveAsync(QueueFile)).Count);
        Assert.Equal(CarryProblem.QueueNotWritable, (await home.Carrier.SaveAsync(Path.Combine(_disk, "nowhere", "cola.json"))).Problem);
        await home.Queue.RemoveAsync(home.Queue.Jobs.Select(job => job.Id).ToHashSet());
        await CloseAsync(home);
        Assert.Equal(1, await LeftAsync());
    }

    [Theory]
    [InlineData("hola", nameof(CarryProblem.NotAQueue))]
    [InlineData("null", nameof(CarryProblem.NotAQueue))]
    [InlineData("""{ "name": "otra cosa" }""", nameof(CarryProblem.NotAQueue))]
    [InlineData("""{ "XpressQueue": 1 }""", nameof(CarryProblem.NotAQueue))]
    [InlineData("""{ "XpressQueue": 1, "Videos": [null] }""", nameof(CarryProblem.NotAQueue))]
    [InlineData("""{ "XpressQueue": 1, "Videos": [{ "Under": "a.mp4", "Request": { "Source": "a", "Output": "b" } }] }""", nameof(CarryProblem.NotAQueue))]
    [InlineData("""{ "XpressQueue": 1, "Videos": [{ "Under": "a.mp4", "Request": { "Source": "a", "Output": "b", "Profile": { "Video": { "Quality": 900 } } } }] }""", nameof(CarryProblem.NotAQueue))]
    [InlineData("""{ "XpressQueue": 2, "Videos": "de otra forma" }""", nameof(CarryProblem.NewerQueue))]
    [InlineData(null, nameof(CarryProblem.QueueNotReadable))]
    public async Task What_is_not_a_queue_says_so(string? text, string problem)
    {
        Directory.CreateDirectory(_disk);
        if (text is not null)
        {
            await File.WriteAllTextAsync(QueueFile, text, TestContext.Current.CancellationToken);
        }

        Assert.Equal(problem, (await LookAsync()).Problem.ToString());
        Assert.Equal(problem, (await Open("home").Carrier.LoadAsync(QueueFile, CarryPlace.Beside, null)).Problem.ToString());
    }

    [Fact]
    public async Task A_tampered_file_never_writes_out_of_the_chosen_folder()
    {
        Hold(".mp4");
        var home = Open("home");
        home.Queue.Add([Request("a")]);
        await home.Carrier.SaveAsync(QueueFile);
        var text = await File.ReadAllTextAsync(QueueFile, TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(QueueFile, text.Replace("\"Under\":\"a.mp4\"", "\"Under\":\"../../x.mp4\""), TestContext.Current.CancellationToken);
        var shop = Open("shop");
        var chosen = Path.Combine(_dir.Path, "chosen");
        await shop.Carrier.LoadAsync(QueueFile, CarryPlace.Folder, chosen);
        Assert.Equal(Path.Combine(chosen, "x.mp4"), shop.Queue.Jobs[0].Request.Output);
    }

    private static DraftProfiles Using(string common, params string[] others) =>
        new(common, others.Append(common).ToDictionary(name => name, _ => new DraftProfile(new ConvertProfile())));

    private static (FoundFile, DraftChoice) Prepared(string path, DraftChoice? choice = null) => (new FoundFile(path, Path.Combine("in", Path.GetFileName(path)), 1000), choice ?? new DraftChoice());

    [Fact]
    public async Task What_was_being_prepared_is_prepared_again_as_it_was()
    {
        var home = Open("home");
        home.Drafts.Use(Using("tele", "dvd", "mine"));
        var subtitle = Video("in/b.es.srt");
        home.Drafts.Add([Prepared(Video("in/a.mkv")), Prepared(Video("in/b.mkv"), new("dvd", ["2"], [subtitle], true, "Ana")), Prepared(Video("in/c.mkv"), new("mine")), Prepared(Video("in/d.mkv"))]);
        Assert.Equal(4, (await home.Carrier.SaveAsync(QueueFile)).Count);

        // Lo que se cambia y lo que se quita después también vale.
        home.Drafts.Choose(new Dictionary<string, DraftChoice> { [Path.Combine(_disk, "in", "a.mkv")] = new(Notes: "Luis") });
        home.Drafts.Remove([Path.Combine(_disk, "in", "d.mkv")]);
        await CloseAsync(home);
        MoveDisk("F");
        File.Delete(Path.Combine(_disk, "in", "c.mkv"));
        Video("in/e.mkv");

        var shop = Open("shop");
        shop.Drafts.Use(Using("dvd"));
        var look = (await shop.Carrier.LookAsync(QueueFile, TestContext.Current.CancellationToken)).Look!;
        Assert.Equal((0, 2, 1, "c.mkv", false), (look.Found, look.Drafts, look.OtherProfile, Assert.Single(look.Missing), look.CanStay));
        Assert.Equal(new CarriedLoad(0, 2, 0, 1, 0), (await shop.Carrier.LoadAsync(QueueFile, CarryPlace.Beside, null)).Load);

        var (a, b) = (shop.Drafts.Now.Drafts[0], shop.Drafts.Now.Drafts[1]);
        Assert.Equal((Path.Combine(_disk, "in", "a.mkv"), Path.Combine("in", "a.mkv"), 1000, null, "Luis"), (a.Source, a.Relative, a.Length, a.Choice.Profile, a.Choice.Notes));
        // El de todos en este equipo ya es el suyo.
        Assert.Equal((null, "2", Path.Combine(_disk, "in", "b.es.srt"), true, "Ana"),
            (b.Choice.Profile, Assert.Single(b.Choice.AudioTracks!), Assert.Single(b.Choice.SubtitleTracks!), b.Choice.IsForced, b.Choice.Notes));
        shop.Drafts.Remove([a.Source, b.Source]);
        await UntilLeftAsync(1);
    }

    [Fact]
    public async Task A_profile_the_other_computer_has_but_does_not_use_for_all_stays_on_its_videos()
    {
        var (home, shop) = (Open("home"), Open("shop"));
        home.Drafts.Use(Using("tele"));
        home.Drafts.Add([Prepared(Video("in/a.mkv"))]);
        await home.Carrier.SaveAsync(QueueFile);
        shop.Drafts.Use(Using("dvd", "tele"));
        await shop.Carrier.LoadAsync(QueueFile, CarryPlace.Beside, null);
        Assert.Equal("tele", Assert.Single(shop.Drafts.Now.Drafts).Choice.Profile);
    }

    [Fact]
    public async Task What_was_being_prepared_and_is_sent_to_convert_leaves_the_file_only_when_converted()
    {
        Hold("b.mp4");
        var home = Open("home");
        home.Drafts.Add([Prepared(Video("in/a.mkv")), Prepared(Video("in/b.mkv")), Prepared(Video("in/c.mkv"))]);
        await home.Carrier.SaveAsync(QueueFile);
        home.Queue.Add([Request("a"), Request("b")]);
        home.Drafts.Remove([Path.Combine(_disk, "in", "a.mkv"), Path.Combine(_disk, "in", "b.mkv")]);
        await UntilLeftAsync(2);
        await CloseAsync(home);
        var look = (await LookAsync()).Look!;
        Assert.Equal((1, 1, true), (look.Found, look.Drafts, look.CanStay));
    }

    [Theory]
    [InlineData("../../x.mkv")]
    [InlineData("/x.mkv")]
    public async Task A_tampered_file_never_gives_folders_that_go_out(string relative)
    {
        var (home, shop) = (Open("home"), Open("shop"));
        home.Drafts.Add([Prepared(Video("in/a.mkv"))]);
        await home.Carrier.SaveAsync(QueueFile);
        var text = await File.ReadAllTextAsync(QueueFile, TestContext.Current.CancellationToken);
        Assert.Contains("\"in/a.mkv\"", text);
        await File.WriteAllTextAsync(QueueFile, text.Replace("\"Relative\":\"in/a.mkv\"", $"\"Relative\":\"{relative}\""), TestContext.Current.CancellationToken);
        await shop.Carrier.LoadAsync(QueueFile, CarryPlace.Beside, null);
        Assert.Equal("a.mkv", Assert.Single(shop.Drafts.Now.Drafts).Relative);
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var engine in _engines)
        {
            await engine.DisposeAsync();
        }

        _dir.Dispose();
    }
}
