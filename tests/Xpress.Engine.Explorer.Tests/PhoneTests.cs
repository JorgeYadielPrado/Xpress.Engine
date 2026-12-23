using Xpress.Engine.Server.Next.Modules.Copy.Shared.Devices;
using Xpress.Engine.Copy.Next;
using Xpress.Engine.Copy.Next.Tests;
using Xpress.Engine.Copy.Next.Tests.Phones;
using Xpress.Engine.Devices;
using Xpress.Engine.Devices.Tests;
using static Xpress.Engine.Copy.Next.Tests.Phones.PhoneKit;

namespace Xpress.Engine.Explorer.Tests;

/// <summary>
/// Un celular en el explorador, con el driver MTP de verdad sobre un teléfono de mentira. Las reglas del viejo (<c>MtpTargetDriverTests</c>, lo que es
/// del explorador, y <c>PhoneExplorerTests</c>).
/// </summary>
public sealed class PhoneTests
{
    private static readonly string Root = FakeMtpPhone.Root.TrimEnd('/');

    private static string At(params string[] names) => string.Join('/', [Root, .. names]);

    private static string Names(Listing listing) => string.Join(' ', listing.Entries.Select(e => e.Name));

    /// <summary>Un celular conectado, y el explorador que lo mira.</summary>
    private sealed class Kit : IAsyncDisposable
    {
        public Kit(DiskView? view = null)
        {
            Provider = new MtpDeviceProvider(Phone, Phone) { IdleClose = TimeSpan.FromSeconds(2), InfoInterval = TimeSpan.Zero, RetryInterval = TimeSpan.Zero };
            Provider.Refresh();
            var mtp = (MtpTargetDriver)Provider.DriverFor(FakeMtpPhone.Root)!;
            Driver = new OldDriver(mtp);
            Explorer = new FileExplorer(Engine, new ExplorerOptions { Views = new DeviceViews { Phone = view ?? new DiskView() }, TargetFor = _ => Small });
            Connect = () => Explorer.Connect(FakeMtpPhone.Root, new PhoneDevice(Root, mtp), Driver);
            Connect();
        }

        public FakeMtpPhone Phone { get; } = new();
        public MtpDeviceProvider Provider { get; }
        public Action Connect { get; }
        public CopyEngine Engine { get; } = NewEngine();
        public OldDriver Driver { get; }
        public FileExplorer Explorer { get; }

        /// <summary>Deja la copia parada a mitad del primer fichero hasta que se suelta.</summary>
        public async Task<(CopyJob Job, ManualResetEventSlim Go)> UploadAsync(string show)
        {
            var (go, inside) = (new ManualResetEventSlim(), new ManualResetEventSlim());
            Phone.BeforeWrite = (name, written) =>
            {
                if (written == 0 || name.StartsWith(".xpress", StringComparison.Ordinal)) return;
                inside.Set();
                go.Wait(Limit);
            };
            var job = Engine.Copy([show], [await Engine.AddTargetAsync(Driver, Small)]);
            await UntilAsync(() => inside.IsSet, "se está subiendo");
            return (job, go);
        }

        public async ValueTask DisposeAsync()
        {
            Phone.BeforeWrite = null;
            await Explorer.DisposeAsync();
            await Engine.DisposeAsync();
            Assert.Empty(Phone.Violations);
        }
    }

    [Fact]
    public async Task It_is_seen_and_changed_like_a_disk()
    {
        await using var kit = new Kit();
        kit.Phone.Put("DCIM/Camera/a.jpg", new byte[10]);
        kit.Phone.Put("DCIM/b.jpg", new byte[20]);
        var panel = kit.Explorer.OpenPanel(FakeMtpPhone.Root);
        Assert.Equal("DCIM", Names(await panel.RefreshAsync()));
        Assert.Null(panel.Parent);   // por encima no hay carpetas
        Assert.Equal("Camera b.jpg", Names(await panel.GoAsync(At("DCIM"))));
        Assert.Equal(Root, panel.Parent);
        Assert.NotNull((await panel.UpAsync())!.Space);
        Assert.Null(await panel.UpAsync());

        Assert.Equal(At("DCIM", "Nueva"), await kit.Explorer.CreateFolderAsync(At("DCIM"), "Nueva"));
        await Assert.ThrowsAsync<IOException>(() => kit.Explorer.CreateFolderAsync(At("DCIM"), "Nueva"));
        await Assert.ThrowsAnyAsync<IOException>(() => kit.Explorer.CreateFolderAsync(At("No está"), "Nueva"));
        await kit.Explorer.RenameAsync(At("DCIM", "Camera"), "Cámara");
        await kit.Explorer.RenameAsync(At("DCIM", "Cámara", "a.jpg"), "c.jpg");   // el teléfono le dio otro id a la carpeta
        await Assert.ThrowsAsync<IOException>(() => kit.Explorer.RenameAsync(At("DCIM", "Cámara"), "Nueva"));
        Assert.Equal("Cámara Nueva b.jpg", Names(await kit.Explorer.ListAsync(At("DCIM"))));
        Assert.Equal(["DCIM/b.jpg", "DCIM/Cámara/c.jpg"], kit.Phone.Files.Keys.OrderBy(k => k.Length));

        Assert.Equal(10, (await kit.Explorer.LookAsync(At("DCIM", "Cámara", "c.jpg")))!.Length);
        Assert.Equal(new Measured(2, 3, 30, 0), await kit.Explorer.MeasureAsync([At("DCIM")], cancel: Ct));
        Assert.Equal([At("DCIM", "Cámara", "c.jpg")], (await kit.Explorer.SearchAsync("c.jpg", Root, cancel: Ct)).Entries.Select(e => e.Path));

        var deleted = await kit.Explorer.Delete([At("DCIM", "Cámara")]).Completion;
        Assert.Equal((1, 0), (deleted.Files, deleted.Failed.Count));
        Assert.Equal("Nueva b.jpg", Names(await kit.Explorer.ListAsync(At("DCIM"))));
        Assert.Throws<ArgumentException>(() => { kit.Explorer.Delete([Root]); });
        Assert.Throws<ArgumentException>(() => { kit.Explorer.OpenPanel(Root + "/../otro"); });
    }

    [Fact]
    public async Task While_it_uploads_looking_never_waits_nor_cuts_the_file_and_changes_go_before_the_next_one()
    {
        using var src = new TempDir("src");
        var show = Show(src, 3, 400_000);
        await using var kit = new Kit();
        kit.Phone.Put("DCIM/a.jpg", new byte[10]);
        kit.Phone.Put("Otra/b.jpg", new byte[10]);
        await kit.Explorer.ListAsync(Root);
        await kit.Explorer.ListAsync(At("DCIM"));
        var (job, go) = await kit.UploadAsync(show);

        var seen = await kit.Explorer.ListAsync(At("DCIM")).WaitAsync(TimeSpan.FromSeconds(10), Ct);
        Assert.Equal((true, "a.jpg"), (seen.FromMemory, Names(seen)));
        await Assert.ThrowsAsync<Explorer.Devices.BusyException>(() => kit.Explorer.ListAsync(At("Otra")).WaitAsync(TimeSpan.FromSeconds(10), Ct));
        Assert.Equal(1, (await kit.Explorer.SearchAsync("a", Root, cancel: Ct)).Unread);   // en la que no se sabe

        // Se pide todo a la vez y se ve ya; lo hace al acabar el fichero.
        var creating = kit.Explorer.CreateFolderAsync(At("DCIM"), "Nueva");
        var naming = kit.Explorer.RenameAsync(At("DCIM", "Nueva"), "Viaje");
        var deleting = kit.Explorer.Delete([At("DCIM", "a.jpg")]);
        await UntilAsync(async () => (await kit.Explorer.ListAsync(At("DCIM"))).Entries.Any(e => e.Edit == EntryEdit.Deleting), "se va a borrar");
        var pending = (await kit.Explorer.ListAsync(At("DCIM"))).Entries;
        Assert.Equal([("Nueva", EntryEdit.Creating), ("a.jpg", EntryEdit.Deleting)], pending.Select(e => (e.Name, e.Edit)));
        Assert.False(creating.IsCompleted || naming.IsCompleted || deleting.Completion.IsCompleted);
        Assert.DoesNotContain(kit.Phone.Files.Keys, k => k.StartsWith("Show", StringComparison.Ordinal));

        kit.Phone.BeforeWrite = null;
        go.Set();
        Assert.Equal(At("DCIM", "Viaje"), await naming.WaitAsync(Limit, Ct));
        Assert.Empty((await deleting.Completion.WaitAsync(Limit, Ct)).Failed);
        var result = await job.Ends();
        Assert.Equal((3, 0), (result.Completed, result.Failed));
        Assert.Equal(0, kit.Phone.Reverts);   // ningún fichero se cortó
        Assert.Equal([("Viaje", EntryEdit.None)], (await kit.Explorer.ListAsync(At("DCIM"))).Entries.Select(e => (e.Name, e.Edit)));
        Assert.All((await kit.Explorer.FlattenAsync(At("Show"), cancel: Ct)).Entries, e => Assert.Equal(EntryState.Delivered, e.State));
    }

    [Fact]
    public async Task What_it_does_not_let_do_is_said_and_nothing_is_lost()
    {
        using var dst = new TempDir("dst");
        await using var kit = new Kit();
        kit.Phone.Put("DCIM/a.jpg", new byte[10]);
        kit.Phone.Put("Otra/b.jpg", new byte[10]);
        foreach (var (to, move) in new[] { (dst.Path, false), (dst.Path, true), (At("Otra"), false), (At("Otra"), true) })
        {
            var result = await kit.Explorer.Paste([At("DCIM", "a.jpg")], to, new PasteOptions { Move = move }).Completion.WaitAsync(Limit, Ct);
            Assert.Equal((0, At("DCIM", "a.jpg")), (result.Files, Assert.Single(result.Failed).Path));
        }
        Assert.NotNull(Assert.Single(await kit.Explorer.Tools.ChecksumAsync([At("DCIM", "a.jpg")], ChecksumKind.Sha256, cancel: Ct)).Problem);
        await Assert.ThrowsAsync<InvalidOperationException>(() => kit.Explorer.ListAsync("mtp://otro/almacén"));
        kit.Phone.RefusesDeletes = true;
        Assert.Equal(At("DCIM", "a.jpg"), Assert.Single((await kit.Explorer.Delete([At("DCIM")]).Completion.WaitAsync(Limit, Ct)).Failed).Path);
        Assert.Equal(2, kit.Phone.Files.Count);
        Assert.Empty(Directory.EnumerateFileSystemEntries(dst.Path));
    }

    [Fact]
    public async Task It_can_be_pasted_to_and_what_was_thrown_can_be_taken_away()
    {
        using var src = new TempDir("src");
        var show = Show(src, 4, 100_000);
        Directory.CreateDirectory(Path.Combine(show, "Vacía"));
        await using var kit = new Kit();
        kit.Phone.Put("DCIM/a.jpg", new byte[10]);
        var pasted = await kit.Explorer.Paste([show], Root).Completion.WaitAsync(Limit, Ct);
        Assert.Equal((4, 0), (pasted.Files, pasted.Failed.Count));
        Assert.Equal("Extras Vacía e0.bin e2.bin", Names(await kit.Explorer.ListAsync(At("Show"))));
        var difference = await kit.Explorer.Tools.CompareAsync(show, At("Show"), cancel: Ct);
        Assert.All(difference.All, d => Assert.Equal(DifferenceKind.Same, d.Kind));   // la fecha del celular no dice nada

        var target = Assert.Single(await kit.Engine.TargetsAsync());
        var plan = Assert.Single(await kit.Explorer.PlanRemovalAsync([show], [target], cancel: Ct));
        Assert.Equal((4, 0, 0), (plan.Files.Count, plan.Different.Count, plan.Missing));
        Assert.Empty((await kit.Explorer.Remove([plan]).Completion.WaitAsync(Limit, Ct)).Failed);
        Assert.Equal(["DCIM/a.jpg"], kit.Phone.Files.Keys);
    }

    [Fact]
    public async Task Learning_waits_for_the_copy_and_afterwards_virtual_looking_never_asks_it()
    {
        using var src = new TempDir("src");
        var show = Show(src, 2, 400_000);
        await using var kit = new Kit(new DiskView { FromMemory = true });
        kit.Phone.Put("DCIM/Camera/a.jpg", new byte[10]);
        var (job, go) = await kit.UploadAsync(show);
        var lists = kit.Phone.FolderLists;
        var learning = kit.Explorer.Learn(Root);
        await Task.Delay(300, Ct);
        Assert.False(learning.Completion.IsCompleted);
        kit.Phone.BeforeWrite = null;
        go.Set();
        await job.Ends();
        Assert.Empty((await learning.Completion.WaitAsync(Limit, Ct)).Failed);
        Assert.True(kit.Phone.FolderLists > lists);

        lists = kit.Phone.FolderLists;
        Assert.Equal("DCIM Show", Names(await kit.Explorer.ListAsync(Root)));
        Assert.Equal("a.jpg", Names(await kit.Explorer.ListAsync(At("DCIM", "Camera"))));
        Assert.Equal(new Measured(3, 5, 801_010, 0), await kit.Explorer.MeasureAsync([Root], cancel: Ct));
        Assert.Equal(lists, kit.Phone.FolderLists);
        await kit.Explorer.CreateFolderAsync(At("DCIM"), "Nueva");
        Assert.Equal("Camera Nueva", Names(await kit.Explorer.ListAsync(At("DCIM"))));
    }

    [Fact]
    public async Task Unplugged_it_says_so_and_connected_again_it_is_read_again()
    {
        await using var kit = new Kit();
        kit.Phone.Put("DCIM/a.jpg", new byte[10]);
        await kit.Explorer.ListAsync(At("DCIM"));
        kit.Phone.Unplug();
        kit.Provider.Refresh();
        await Assert.ThrowsAsync<InvalidOperationException>(() => kit.Explorer.ListAsync(At("DCIM")));
        await Assert.ThrowsAsync<InvalidOperationException>(() => kit.Explorer.CreateFolderAsync(Root, "Nueva"));
        Assert.Single((await kit.Explorer.Delete([At("DCIM", "a.jpg")]).Completion.WaitAsync(Limit, Ct)).Failed);

        kit.Phone.Plug();
        kit.Provider.Refresh();
        kit.Connect();
        Assert.Null(await kit.Explorer.RememberedAsync(At("DCIM")));
        Assert.Equal("a.jpg", Names(await kit.Explorer.ListAsync(At("DCIM"))));
    }
}
