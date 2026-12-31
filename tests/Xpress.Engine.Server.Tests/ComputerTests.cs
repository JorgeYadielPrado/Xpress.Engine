using System.Text.Json.Nodes;
using Xpress.Engine.Copy.Tests;

namespace Xpress.Engine.Server.Tests;

/// <summary>Copiar de otro equipo: dos servidores de verdad, y lo que da uno llega a un disco del otro.</summary>
public sealed class ComputerTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Uno da y otro recibe, con un cable en medio.</summary>
    private sealed class World : IAsyncDisposable
    {
        public TempDir Src { get; } = new("src");
        public TempDir Dst { get; } = new("dst");
        public required TestServer Giver { get; init; }
        public required TestServer Taker { get; init; }
        public required Cable Cable { get; init; }
        public int Target { get; private set; }

        public static async Task<World> NewAsync()
        {
            var giver = await TestServer.StartAsync();
            var world = new World { Giver = giver, Taker = await TestServer.StartAsync(), Cable = new Cable(giver.Address) };
            world.Target = await world.Taker.AddTargetAsync(world.Dst.Path);
            return world;
        }

        /// <summary>Lo da y dice cómo se llama en el otro.</summary>
        public async Task<string> GiveAsync(string path)
        {
            var (status, given) = await Giver.PostAsync("copy/given", new { paths = new[] { path } });
            Assert.Equal(200, status);
            var connected = await Taker.PutAsync("copy/computers/pc", new { url = Cable.Address, disks = given!["disks"] });
            Assert.Equal(200, connected.Status);
            return "computer://pc/" + (string)given["names"]![0]!;
        }

        public async Task<long> CopyAsync(string address) =>
            (long)(await Taker.PostAsync("copy/copies", new { paths = new[] { address }, targets = new[] { Target } })).Body!["id"]!;

        public string At(string path) => Path.Combine(Dst.Path, Path.GetFileName(path));

        public async ValueTask DisposeAsync()
        {
            await Taker.DisposeAsync();
            await Cable.DisposeAsync();
            await Giver.DisposeAsync();
            Src.Dispose();
            Dst.Dispose();
        }
    }

    private static (int Done, int Failed) Ends(JsonNode end) => ((int)end["result"]!["completed"]!, (int)end["result"]!["failed"]!);

    [Fact]
    public async Task A_folder_arrives_whole_and_again_there_is_nothing_to_do()
    {
        await using var world = await World.NewAsync();
        world.Src.File("Película ñandú/uno.bin", 3_000_000);
        world.Src.File("Película ñandú/Extras #1/50% & más.bin", 10, seed: 2);
        var address = await world.GiveAsync(world.Src.Path);

        Assert.Equal((2, 0), Ends(await world.Taker.FinishedAsync(await world.CopyAsync(address))));
        Assertions.SameTree(world.Src.Path, world.At(world.Src.Path));

        var again = await world.Taker.FinishedAsync(await world.CopyAsync(address));
        Assert.Equal((0, 2), ((int)again["result"]!["completed"]!, (int)again["result"]!["skipped"]!));
        Assert.Empty((await world.Taker.GetAsync("copy/recent")).Body!.AsArray());   // no se podría repetir
    }

    [Fact]
    public async Task What_came_from_it_can_be_taken_out_dropping_it_again()
    {
        await using var world = await World.NewAsync();
        world.Src.File("Serie/uno.bin", 1000);
        world.Src.File("Serie/dos.bin", 10, seed: 2);
        var address = await world.GiveAsync(world.Src.Path);
        await world.Taker.FinishedAsync(await world.CopyAsync(address));
        var mine = Path.Combine(world.At(world.Src.Path), "Serie", "mío.bin");
        await File.WriteAllTextAsync(mine, "no vino de allí", Ct);
        var request = new { paths = new[] { address }, targets = new[] { world.Target } };

        var plan = (await world.Taker.PostAsync("copy/removals/preview", request)).Body![0]!;
        Assert.Equal((2, 0), ((int)plan["files"]!, (int)plan["missing"]!));
        Assert.Equal(200, (await world.Taker.PostAsync("copy/removals", request)).Status);

        while (Directory.GetFiles(Path.GetDirectoryName(mine)!).Length > 1)
        {
            await Task.Delay(20, Ct);
        }

        Assert.True(File.Exists(mine));
        Assert.Equal(2, Directory.GetFiles(Path.Combine(world.Src.Path, "Serie")).Length);
    }

    [Fact]
    public async Task Many_small_files_use_few_connections()
    {
        await using var world = await World.NewAsync();
        for (var i = 0; i < 300; i++)
        {
            world.Src.File($"{i % 7}/{i}.txt", 100 + i, seed: i);
        }

        Assert.Equal((300, 0), Ends(await world.Taker.FinishedAsync(await world.CopyAsync(await world.GiveAsync(world.Src.Path)))));
        Assertions.SameTree(world.Src.Path, world.At(world.Src.Path));
        Assert.InRange(world.Cable.Connections, 1, 20);
    }

    /// <summary>Un tropiezo: se sigue por el byte en que iba, sin que se note.</summary>
    [Fact]
    public async Task A_dropped_connection_goes_on_where_it_was()
    {
        await using var world = await World.NewAsync();
        var file = world.Src.File("grande.bin", 40_000_000);
        var address = await world.GiveAsync(file);
        world.Cable.CutAfter(20_000_000, stays: false);

        Assert.Equal((1, 0), Ends(await world.Taker.FinishedAsync(await world.CopyAsync(address))));
        Assert.Equal(await File.ReadAllBytesAsync(file, Ct), await File.ReadAllBytesAsync(world.At(file), Ct));
    }

    [Fact]
    public async Task Without_network_it_waits_and_goes_on_when_it_is_back()
    {
        await using var world = await World.NewAsync();
        world.Src.File("a.bin", 40_000_000);
        world.Src.File("b.bin", 1_000, seed: 2);
        var address = await world.GiveAsync(world.Src.Path);
        world.Cable.CutAfter(20_000_000, stays: true);
        var id = await world.CopyAsync(address);
        while (!(await ReadersAsync(world.Taker)).Contains("away"))
        {
            await Task.Delay(20, Ct);
        }

        Assert.Null((await world.Taker.GetAsync($"copy/copies/{id}")).Body!["result"]);
        world.Cable.Plug();
        Assert.Equal((2, 0), Ends(await world.Taker.FinishedAsync(id)));
        Assertions.SameTree(world.Src.Path, world.At(world.Src.Path));
    }

    private static async Task<IReadOnlyList<string>> ReadersAsync(TestServer server)
    {
        await foreach (var news in server.WatchAsync(Ct))
        {
            return [.. news["snapshot"]!["readers"]!.AsArray().Select(r => (string)r!["state"]!)];
        }

        return [];
    }

    [Fact]
    public async Task Taking_it_back_or_disconnecting_fails_what_is_left_without_waiting()
    {
        await using var world = await World.NewAsync();
        var address = await world.GiveAsync(world.Src.File("a.bin", 1_000));
        Assert.Equal(200, (await world.Giver.DeleteAsync("copy/given")).Status);
        Assert.Equal((0, 1), Ends(await world.Taker.FinishedAsync(await world.CopyAsync(address))));
        Assert.False(File.Exists(world.At("a.bin")));

        await world.GiveAsync(world.Src.File("a.bin", 1_000));
        Assert.Equal(200, (await world.Taker.DeleteAsync("copy/computers/pc")).Status);
        Assert.Equal((0, 1), Ends(await world.Taker.FinishedAsync(await world.CopyAsync(address))));
        Assert.False(File.Exists(world.At("a.bin")));
    }

    [Fact]
    public async Task Only_what_was_given_can_be_read()
    {
        await using var world = await World.NewAsync();
        world.Src.File("Dada/dentro.txt", 10);
        world.Src.File("Dada y más.txt", 10);
        world.Src.File("secreto.txt", 10);
        var name = (await world.GiveAsync(Path.Combine(world.Src.Path, "Dada")))["computer://pc/".Length..];
        Assert.Equal(200, (await Ask("entry", name + "/dentro.txt")).Status);
        foreach (var other in new[] { name + "/../secreto.txt", name + "/..", name + " y más.txt", name[..name.LastIndexOf('/')], name + "//dentro.txt", "/etc/passwd", "" })
        {
            foreach (var route in new[] { "entry", "folder", "files", "content" })
            {
                Assert.Equal((403, "NotGiven"), await Ask(route, other) is var (status, body) ? (status, (string?)body!["code"]) : default);
            }
        }

        Task<(int Status, JsonNode? Body)> Ask(string route, string what) => world.Giver.GetAsync($"copy/given/{route}?name={Uri.EscapeDataString(what)}");
    }

    [Fact]
    public async Task What_was_given_is_still_given_after_a_restart()
    {
        using var data = new TempDir("data");
        using var src = new TempDir("src");
        var file = src.File("a.bin", 10);
        string name;
        await using (var before = await TestServer.StartAsync(data: data.Path))
        {
            name = (string)(await before.PostAsync("copy/given", new { paths = new[] { file } })).Body!["names"]![0]!;
        }

        await using var after = await TestServer.StartAsync(data: data.Path);
        Assert.Equal(10, (long)(await after.GetAsync($"copy/given/entry?name={Uri.EscapeDataString(name)}")).Body!["entry"]!["length"]!);
    }

    [Fact]
    public async Task It_can_be_pasted_in_a_folder_but_not_moved()
    {
        await using var world = await World.NewAsync();
        world.Src.File("Serie/1.bin", 1_000);
        world.Src.File("Serie/Extras/2.bin", 2_000, seed: 2);
        var address = await world.GiveAsync(Path.Combine(world.Src.Path, "Serie"));
        await world.Taker.EndedAsync(await world.Taker.PostAsync("copy/explorer/paste", new { paths = new[] { address }, folders = new[] { world.Dst.Path } }));
        Assertions.SameTree(Path.Combine(world.Src.Path, "Serie"), world.At("Serie"));

        await world.Taker.EndedAsync(await world.Taker.PostAsync("copy/explorer/paste", new { paths = new[] { address }, folders = new[] { world.Dst.Path }, move = true }));
        Assert.True(File.Exists(Path.Combine(world.Src.Path, "Serie", "1.bin")));
    }

    [Theory]
    [InlineData("ftp://x")]
    [InlineData("nada")]
    public async Task A_computer_that_cannot_be_reached_like_that_is_refused(string url)
    {
        await using var server = await TestServer.StartAsync();
        var (status, error) = await server.PutAsync("copy/computers/pc", new { url, disks = new[] { "C" } });
        Assert.Equal((400, "ComputerNotValid"), (status, (string?)error!["code"]));
    }
}
