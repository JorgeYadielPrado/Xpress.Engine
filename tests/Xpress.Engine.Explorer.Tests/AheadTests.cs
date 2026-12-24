using Xpress.Engine.Copy;
using Xpress.Engine.Copy.Tests;
using Xpress.Engine.Explorer.Devices;

namespace Xpress.Engine.Explorer.Tests;

/// <summary>Lo que se lee por adelantado, por tipo de dispositivo.</summary>
public sealed class AheadTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Un explorador con dos discos, uno de cada tipo.</summary>
    private sealed class Kit : IAsyncDisposable
    {
        public Kit(DeviceViews views)
        {
            foreach (var dir in new[] { Disk, Memory })
            {
                dir.File("A/B/C/D/f.bin", 1_000);
            }

            Disk.File("Otra/X/f.bin", 10);
            Disk.File("Sistema/X/f.bin", 10);
            Engine = TestDisk.Engine(Disk, Memory);
            var options = new ExplorerOptions { Views = views, TypeOf = root => root == Memory.Path ? DeviceType.Memory : DeviceType.Disk };
            Explorer = new FileExplorer(Engine, options, new DeviceTable(Engine.VolumeOf, root => new LocalDisk(root, new LocalEditor(root, Engine.TreeAt(root)!), Engine.SpaceOf), options));
        }

        public TempDir Disk { get; } = new("disk");
        public TempDir Memory { get; } = new("memory");
        public CopyEngine Engine { get; }
        public FileExplorer Explorer { get; }

        /// <summary>Las carpetas que se conocen cuando ya no queda nada que leer.</summary>
        public async Task<string> KnownAsync(TempDir dir)
        {
            var until = DateTime.UtcNow.AddSeconds(30);
            while (Explorer.AheadOf(dir.Path) is not { Pending: 0 })
            {
                Assert.True(DateTime.UtcNow < until, "no acaba");
                await Task.Delay(10, Ct);
            }
            List<string> known = [];
            foreach (var folder in Directory.EnumerateDirectories(dir.Path, "*", SearchOption.AllDirectories).Prepend(dir.Path).Order(StringComparer.Ordinal))
            {
                if (await Explorer.RememberedAsync(folder) is not null)
                {
                    known.Add(Path.GetRelativePath(dir.Path, folder).Replace('\\', '/'));
                }
            }

            return string.Join(' ', known);
        }

        public async ValueTask DisposeAsync()
        {
            await Explorer.DisposeAsync();
            await Engine.DisposeAsync();
            Disk.Dispose();
            Memory.Dispose();
        }
    }

    [Fact]
    public async Task By_default_only_the_root_is_read_ahead()
    {
        await using var kit = new Kit(new DeviceViews());
        await kit.Explorer.ListAsync(Path.Combine(kit.Disk.Path, "A"));
        Assert.Equal(". A", await kit.KnownAsync(kit.Disk));
    }

    [Fact]
    public async Task Two_levels_are_the_folder_you_open_and_one_more_and_never_the_skipped()
    {
        await using var kit = new Kit(new DeviceViews { Disk = new() { Ahead = Ahead.Two, Skip = ["Sistema"] } });
        await kit.Explorer.ListAsync(kit.Disk.Path);
        Assert.Equal(". A Otra", await kit.KnownAsync(kit.Disk));
        await kit.Explorer.ListAsync(Path.Combine(kit.Disk.Path, "A", "B"));
        Assert.Equal(". A A/B A/B/C Otra", await kit.KnownAsync(kit.Disk));
    }

    [Fact]
    public async Task Each_type_has_its_own_and_it_can_be_changed_while_in_use()
    {
        await using var kit = new Kit(new DeviceViews { Disk = new() { Ahead = Ahead.Off }, Memory = new() { Ahead = Ahead.Full } });
        await kit.Explorer.ListAsync(Path.Combine(kit.Disk.Path, "A"));
        await kit.Explorer.ListAsync(Path.Combine(kit.Memory.Path, "A"));
        Assert.Equal("A", await kit.KnownAsync(kit.Disk));
        Assert.Equal(". A A/B A/B/C A/B/C/D", await kit.KnownAsync(kit.Memory));
        Assert.Equal(1_000, Assert.Single((await kit.Explorer.ListAsync(kit.Memory.Path)).Entries).Size);

        await kit.Explorer.SetViewAsync(DeviceType.Disk, new DiskView { Ahead = Ahead.Full });   // sin abrir nada
        Assert.Equal(". A A/B A/B/C A/B/C/D Otra Otra/X Sistema Sistema/X", await kit.KnownAsync(kit.Disk));
    }

    [Fact]
    public async Task On_one_device_it_is_only_yes_or_no_and_how_much_is_of_its_type()
    {
        await using var kit = new Kit(new DeviceViews { Disk = new() { Ahead = Ahead.Off }, Memory = new() { Ahead = Ahead.Two } });
        await kit.Explorer.SetAheadAsync(kit.Memory.Path, false);
        Assert.Equal("", await kit.KnownAsync(kit.Memory));
        await kit.Explorer.SetAheadAsync(kit.Memory.Path, true);   // empieza sin que nadie lo abra
        Assert.Equal(". A", await kit.KnownAsync(kit.Memory));
        await kit.Explorer.SetAheadAsync(kit.Disk.Path, true);   // su tipo no lee nada: la raíz
        Assert.Equal(".", await kit.KnownAsync(kit.Disk));
        await kit.Explorer.SetViewAsync(DeviceType.Disk, new DiskView { Ahead = Ahead.Two });
        Assert.Equal(". A Otra Sistema", await kit.KnownAsync(kit.Disk));
    }

    [Fact]
    public async Task In_virtual_opening_a_folder_reads_it_alone_and_who_shows_sizes_is_told()
    {
        await using var kit = new Kit(new DeviceViews { Memory = new() { Ahead = Ahead.Two, FromMemory = true } });
        var told = kit.Explorer.ReadChangesAsync(Ct);
        await kit.Explorer.ListAsync(Path.Combine(kit.Memory.Path, "A", "B"));
        Assert.Equal(". A A/B", await kit.KnownAsync(kit.Memory));
        await kit.Explorer.DisposeAsync();
        List<string> folders = [];
        await foreach (var folder in told)
        {
            folders.Add(Path.GetRelativePath(kit.Memory.Path, folder));
        }

        Assert.Equal([".", "A"], folders.Order(StringComparer.Ordinal));
    }
}
