using Xpress.Engine.Convert.Drafts;
using Xpress.Engine.Convert.Media;
using Xpress.Engine.Copy.Tests;

namespace Xpress.Engine.Convert.Tests;

/// <summary>Lo que se prepara para convertir, con un ffprobe de mentira: pedir nunca espera, y se mira solo, unos pocos a la vez.</summary>
public sealed class DraftTests : IAsyncDisposable
{
    private readonly TempDir _dir = new("drafts");
    private readonly FakeTools _tools = new();
    private readonly SemaphoreSlim _gate = new(0);
    private ConvertEngine? _engine;

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private DraftList Drafts => (_engine ??= Open()).Drafts;

    private ConvertEngine Open() => new(new ConvertOptions { Folder = Path.Combine(_dir.Path, "data") }, _tools);

    private FoundFile File(string name, long length = 100_000_000)
    {
        var path = _dir.File(name, 10);
        using var file = System.IO.File.OpenWrite(path);
        file.SetLength(length);
        return new FoundFile(path, name, length);
    }

    private IEnumerable<(FoundFile, DraftChoice)> Files(int from, int count) => [.. Enumerable.Range(from, count).Select(n => (File($"{n:000}.mkv", 10), new DraftChoice()))];

    /// <summary>La lista entera, según la ve ahora quien la abre.</summary>
    private async Task<IReadOnlyList<Draft>> AllAsync()
    {
        using var watch = Drafts.Watch();
        return (await watch.NextAsync(Cancel)).Drafts;
    }

    private async Task<IReadOnlyList<Draft>> UntilAsync(Func<IReadOnlyList<Draft>, bool> isIt)
    {
        for (var limit = DateTime.UtcNow.AddSeconds(30); DateTime.UtcNow < limit; await Task.Delay(10, Cancel))
        {
            if (await AllAsync() is var all && isIt(all))
            {
                return all;
            }
        }

        throw new TimeoutException();
    }

    private Task<IReadOnlyList<Draft>> AllReadAsync() => UntilAsync(all => all.All(one => one.State != DraftState.Reading));

    private static DraftProfiles Using(DraftProfile profile) => new("one", new Dictionary<string, DraftProfile> { ["one"] = profile });

    [Fact]
    public async Task More_can_be_added_while_the_first_ones_are_being_read()
    {
        _tools.Look = (_, cancel) => _gate.WaitAsync(cancel);
        Drafts.Add(Files(0, 200));
        _gate.Release(50);
        await UntilAsync(all => all.Count(one => one.State == DraftState.Good) == 50);
        Drafts.Add(Files(200, 300));
        Assert.Equal(500, (await AllAsync()).Count);

        _gate.Release(450);
        var all = await AllReadAsync();
        Assert.Equal(Enumerable.Range(0, 500).Select(n => $"{n:000}.mkv"), all.Select(one => one.Relative));
        Assert.Equal(500, _tools.Looked.Distinct().Count());
        Assert.Equal(500, _tools.Looked.Count);
    }

    [Theory]
    [InlineData(null, 2)]
    [InlineData(5, 5)]
    public async Task They_are_read_two_at_a_time_or_as_many_as_said(int? readers, int most)
    {
        var (running, seen, sync) = (0, 0, new Lock());
        _tools.Look = async (_, cancel) =>
        {
            lock (sync)
            {
                seen = Math.Max(seen, ++running);
            }

            await _gate.WaitAsync(cancel);
            lock (sync)
            {
                running--;
            }
        };
        _engine = Open();
        if (readers is { } said)
        {
            _engine.Queue.Change(_engine.Queue.Settings with { Readers = said });
        }

        Drafts.Add(Files(0, 40));
        for (var limit = DateTime.UtcNow.AddSeconds(30); DateTime.UtcNow < limit && Volatile.Read(ref running) < most;)
        {
            await Task.Delay(10, Cancel);
        }

        _gate.Release(40);
        await AllReadAsync();
        Assert.Equal(most, seen);
    }

    [Fact]
    public async Task What_is_taken_off_is_not_read()
    {
        _tools.Look = (_, cancel) => _gate.WaitAsync(cancel);
        var files = Files(0, 20).ToList();
        Drafts.Add(files);
        Drafts.Remove(files.Skip(5).Select(one => one.Item1.Path));
        _gate.Release(20);
        Assert.Equal(5, (await AllReadAsync()).Count);
        Drafts.Add(Files(30, 1));
        await UntilAsync(all => all.Count == 6 && all[^1].State == DraftState.Good);
        Assert.True(_tools.Looked.Count <= 8, string.Join(' ', _tools.Looked));   // los cinco, el de después y, como mucho, los dos que ya se miraban
    }

    [Fact]
    public async Task What_the_profile_leaves_out_is_said_and_can_be_forced()
    {
        Drafts.Use(Using(new DraftProfile(new ConvertProfile(), LargestBytes: 1)));
        var file = File("a.mkv");
        Drafts.Add([(file, new DraftChoice())]);
        var one = Assert.Single(await AllReadAsync());
        Assert.Equal((DraftState.TooBig, false), (one.State, one.IsReady));

        Drafts.Use(Using(new DraftProfile(new ConvertProfile(), LeastSaving: 100)));
        Assert.Equal(DraftState.LittleSaving, Assert.Single(await AllReadAsync()).State);

        Drafts.Choose(new Dictionary<string, DraftChoice> { [file.Path] = new(IsForced: true, Notes: "mine") });
        one = Assert.Single(await AllReadAsync());
        Assert.Equal((DraftState.Good, true, "mine"), (one.State, one.IsReady, one.Choice.Notes));
        Assert.Single(_tools.Looked);   // el fichero es el mismo: no hace falta volver a abrirlo
    }

    [Fact]
    public async Task Without_limits_it_can_go_before_being_read()
    {
        _tools.Look = (_, cancel) => _gate.WaitAsync(cancel);
        Drafts.Add(Files(0, 1));
        Assert.True(Assert.Single(await AllAsync()).IsReady);
        Drafts.Use(Using(new DraftProfile(new ConvertProfile(), LeastSaving: 10)));
        Assert.False(Assert.Single(await AllAsync()).IsReady);
        _gate.Release(5);
        await AllReadAsync();
    }

    [Fact]
    public async Task The_list_is_still_there_next_time_and_goes_on()
    {
        _tools.Look = (_, cancel) => _gate.WaitAsync(cancel);
        var files = Files(0, 10).ToList();
        Drafts.Add(files);
        Drafts.Choose(new Dictionary<string, DraftChoice> { [files[9].Item1.Path] = new(Notes: "mine") });
        await _engine!.DisposeAsync();

        _engine = Open();
        _gate.Release(20);
        var all = await AllReadAsync();
        Assert.Equal(10, all.Count);
        Assert.Equal("mine", all[9].Choice.Notes);
        await _engine.DisposeAsync();

        var looked = _tools.Looked.Count;
        _engine = Open();
        Assert.All(await AllAsync(), one => Assert.Equal(DraftState.Good, one.State));
        Assert.Equal(looked, _tools.Looked.Count);
    }

    [Fact]
    public async Task One_that_breaks_the_reading_fails_alone()
    {
        _tools.Look = (name, _) => name == "001.mkv" ? throw new InvalidOperationException("boom") : Task.CompletedTask;
        Drafts.Add(Files(0, 4));
        var all = await AllReadAsync();
        Assert.Equal((DraftState.Impossible, ConvertProblem.Unexpected), (all[1].State, all[1].Analysis!.Problem));
        Assert.Equal(3, all.Count(one => one.State == DraftState.Good));
    }

    [Fact]
    public async Task Without_ffmpeg_they_wait_for_it()
    {
        _tools.AreThere = false;
        Drafts.Add(Files(0, 3));
        Assert.All(await AllAsync(), one => Assert.Equal(DraftState.Reading, one.State));
        _tools.AreThere = true;
        Assert.All(await AllReadAsync(), one => Assert.Equal(DraftState.Good, one.State));
    }

    [Fact]
    public async Task Whoever_watches_is_told_all_first_and_then_only_what_changes()
    {
        Drafts.Add(Files(0, 3));
        await AllReadAsync();
        using var watch = Drafts.Watch();
        var first = await watch.NextAsync(Cancel);
        Assert.Equal((true, 3), (first.IsAll, first.Drafts.Count));

        Drafts.Remove([first.Drafts[0].Source]);
        var next = await watch.NextAsync(Cancel);
        Assert.False(next.IsAll);
        Assert.Empty(next.Drafts);
        Assert.Equal([first.Drafts[0].Source], next.Gone);

        Drafts.Add(Files(9, 1));
        Assert.Equal("009.mkv", Assert.Single((await watch.NextAsync(Cancel)).Drafts).Relative);
    }

    public async ValueTask DisposeAsync()
    {
        if (_engine is not null)
        {
            await _engine.DisposeAsync();
        }

        _gate.Dispose();
        _dir.Dispose();
    }
}
