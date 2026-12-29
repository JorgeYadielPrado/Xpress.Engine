using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Xpress.Engine.Copy.Tests;
using Xpress.Engine.Explorer.Copies;
using Xpress.Engine.Explorer.Devices;
using Xpress.Engine.Explorer.Views;

namespace Xpress.Engine.Explorer.Tests;

/// <summary>Lo raro que dice un disco dañado nunca deja una carpeta sin abrir.</summary>
public sealed partial class OddDiskTests
{
    [Fact]
    public void A_file_on_its_way_to_where_a_folder_has_its_name_does_not_stop_the_list()
    {
        var path = Path.Combine(Path.GetTempPath(), "Show");
        var copies = new CopiesIn([new CopyAt(path, 10, EntryState.Queued)], []);
        var entry = Assert.Single(ListingRules.Merge(Path.GetTempPath(), [Item.NewFolder(path)], copies, new ViewOptions(), fromMemory: false));
        Assert.True(entry.IsFolder);
    }

    // Una fecha que .NET no sabe representar: el fichero sale sin ella, y se copia.
    [Fact]
    public async Task An_impossible_date_is_no_date()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Otros sistemas no dejan ponerla.");
        using var dir = new TempDir("disk");
        using var target = new TempDir("usb");
        var odd = dir.File("Show/a.mp3", 10);
        dir.File("Show/b.mp3", 10);
        using (var handle = File.OpenHandle(odd, FileMode.Open, FileAccess.Write))
        {
            var never = 0x7000_0000_0000_0000;
            Assert.True(SetFileTime(handle, 0, 0, never));
        }

        await using var engine = TestDisk.Engine(dir);
        await using var explorer = new FileExplorer(engine);
        Assert.Equal(["a.mp3", "b.mp3"], (await explorer.ListAsync(Path.Combine(dir.Path, "Show"))).Entries.Select(e => e.Name));
        var result = await engine.Copy([Path.Combine(dir.Path, "Show")], [await engine.AddTargetAsync(target.Path)]).Completion.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        Assert.Equal((2, 0), (result.Completed, result.Failed));
    }

    [LibraryImport("kernel32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetFileTime(SafeFileHandle file, nint created, nint accessed, in long written);
}
