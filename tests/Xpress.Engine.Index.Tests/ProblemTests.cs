using System.Diagnostics;
using Xpress.Engine.Copy.Tests;
using Xpress.Engine.Index.Names;
using Xpress.Engine.Index.Reading;

namespace Xpress.Engine.Index.Tests;

/// <summary>Un disco que no se deja leer lo dice, y deja de decirlo al arreglarse.</summary>
public sealed class ProblemTests
{
    private static readonly TimeSpan _limit = TimeSpan.FromSeconds(20);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Folders_the_disk_does_not_let_read_are_counted_until_they_read_well()
    {
        using var disk = Disk();
        using var data = new TempDir("index");
        var reader = new BadReader { Bad = path => path.EndsWith("mala 1", StringComparison.Ordinal) || path.EndsWith("mala 2", StringComparison.Ordinal) };
        await using var index = new DiskIndex(Options(data), reader);
        await index.AddAsync(disk.Path, Ct);
        await UntilAsync(() => Place(index).State == PlaceState.Ready);

        Assert.Equal(2, Place(index).Problem?.Folders);
        Assert.Equal(1, index.Search(new IndexQuery("buena.mkv")).Total);   // lo demás se encuentra
        var at = Place(index).Problem!.At;

        await ReadAgainAsync(index);
        Assert.Equal(at, Place(index).Problem?.At);   // es el mismo, no otro

        reader.Bad = _ => false;
        await ReadAgainAsync(index);
        Assert.Null(Place(index).Problem);
    }

    [Fact]
    public async Task A_folder_without_permission_is_not_a_problem()
    {
        using var disk = Disk();
        using var data = new TempDir("index");
        var reader = new BadReader { Bad = path => path.EndsWith("mala 1", StringComparison.Ordinal), Error = new UnauthorizedAccessException() };
        await using var index = new DiskIndex(Options(data), reader);
        await index.AddAsync(disk.Path, Ct);
        await UntilAsync(() => Place(index).State == PlaceState.Ready);

        Assert.Null(Place(index).Problem);
    }

    [Fact]
    public async Task A_disk_that_cannot_be_read_at_all_says_so_until_it_can()
    {
        using var disk = Disk();
        using var data = new TempDir("index");
        var reader = new BadReader { Bad = _ => true };
        await using var index = new DiskIndex(Options(data), reader);
        await index.AddAsync(disk.Path, Ct);
        await UntilAsync(() => Place(index).Problem is { Folders: 0 });

        reader.Bad = _ => false;
        await UntilAsync(() => Place(index) is { State: PlaceState.Ready, Problem: null });
    }

    private static TempDir Disk()
    {
        var disk = new TempDir("disk");
        disk.File("buena/buena.mkv", 1);
        disk.File("mala 1/a.mkv", 1);
        disk.File("mala 2/b.mkv", 1);
        return disk;
    }

    private static IndexOptions Options(TempDir data) =>
        new() { Folder = data.Path, LookEvery = TimeSpan.FromMilliseconds(50), UpdateEvery = TimeSpan.FromMilliseconds(50), Rest = 0 };

    private static PlaceInfo Place(DiskIndex index) => Assert.Single(index.Places);

    private static async Task ReadAgainAsync(DiskIndex index)
    {
        var before = Place(index).ReadAt;
        Assert.True(index.Refresh(Place(index).Id));
        await UntilAsync(() => Place(index) is { State: PlaceState.Ready } now && now.ReadAt != before);
    }

    private static async Task UntilAsync(Func<bool> happens)
    {
        var watch = Stopwatch.StartNew();
        while (!happens())
        {
            Assert.True(watch.Elapsed < _limit, "No pasó");
            await Task.Delay(10, Ct);
        }
    }

    /// <summary>Lee de verdad, menos las que se diga: esas fallan como un disco dañado.</summary>
    private sealed class BadReader : IFolderReader
    {
        private readonly FolderReader _real = new();

        public required Func<string, bool> Bad { get; set; }

        public Exception Error { get; init; } = new IOException("disco", OperatingSystem.IsWindows() ? unchecked((int)0x80070570) : 5);

        public void Read(string folder, NameBatch found)
        {
            if (Bad(folder))
            {
                throw Error;
            }

            _real.Read(folder, found);
        }
    }
}
