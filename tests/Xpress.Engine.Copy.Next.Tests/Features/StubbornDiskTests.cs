using Microsoft.Win32.SafeHandles;
using Xpress.Engine.Copy.Next.Features.Move;
using Xpress.Engine.Copy.Next.Features.Pipeline;
using Xpress.Engine.Copy.Next.Features.Sync;
using Xpress.Engine.Copy.Next.Platforms;

namespace Xpress.Engine.Copy.Next.Tests.Features;

/// <summary>
/// Un disco que no borra: a veces lo dice con un error y a veces se calla. Quien borra nunca dice que lo hizo. Con el
/// disco simulado, en cualquier sistema; el exFAT de verdad, en <c>AccentedNamesScenarios</c>.
/// </summary>
public sealed class StubbornDiskTests
{
    private sealed class Stubborn(bool silent) : IDiskFiles
    {
        public List<string> Secured { get; } = [];
        public long FlushEvery => long.MaxValue;
        public SafeFileHandle Create(string path, long length, WriteMode mode) => throw new NotSupportedException();
        public void Flush(SafeFileHandle handle) => RandomAccess.FlushToDisk(handle);
        public void Secure(string path) => Secured.Add(path);
        public bool DeleteFile(string path) => silent ? false : throw new IOException("ocupado");
        public bool DeleteEmptyFolder(string path) => DeleteFile(path);
        public void Hide(string path) => throw new NotSupportedException();
    }

    private static MovedSource Moved(string source, string destination) =>
        new(source, new FileInfo(source).Length, File.GetLastWriteTimeUtc(source), "/", null, [destination]);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Moving_keeps_the_source_and_says_so(bool silent)
    {
        using var dir = new TempDir();
        var source = dir.File("a/x.bin", 100);
        Assert.Equal(ReasonCode.RemoveFailed, new SourceRemover(Disks.Everywhere(new Stubborn(silent)), null, null).Remove(Moved(source, dir.File("b/x.bin", 100)), recycle: false, emptyFolders: true).Keep);
        Assert.True(File.Exists(source));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_mirror_reports_it_as_a_failure_and_not_as_deleted(bool silent)
    {
        using var dir = new TempDir();
        dir.File("Show/x.bin", 100);
        var done = new SyncProgress();
        var file = Path.Combine("Show", "x.bin");
        var request = new SyncRequest(new TargetId(1), dir.Path, CopyMode.Mirror, TimeSpan.Zero, ["Show"], [], new HashSet<string>(), []);
        new SyncDisk(Disks.Everywhere(new Stubborn(silent))).Apply(request, [new SyncFile(file, 100)], [], done, () => { }, CancellationToken.None);
        Assert.Empty(done.Deleted);
        Assert.Equal(ReasonCode.DeleteFailed, Assert.Single(done.Failed).Code);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_partial_that_stays_is_remembered(bool silent) =>
        Assert.False(new DiskWriter(new Stubborn(silent), Platform.Current).Discard("/x/a.bin.0123abcd.xpart"));

    // Antes de quitar el origen, todas sus copias tienen que estar aseguradas.
    [Fact]
    public void Every_copy_is_secured_before_the_source_can_go()
    {
        using var dir = new TempDir();
        var (source, copy) = (dir.File("a/x.bin", 100), dir.File("b/x.bin", 100));
        File.SetLastWriteTimeUtc(copy, File.GetLastWriteTimeUtc(source));
        var disk = new Stubborn(silent: true);
        Assert.Null(new SourceRemover(Disks.Everywhere(disk), null, null).Check(Moved(source, copy)));
        Assert.Equal([copy], disk.Secured);
    }
}
