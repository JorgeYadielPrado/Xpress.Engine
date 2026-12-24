using Microsoft.Win32.SafeHandles;
using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Move;
using Xpress.Engine.Copy.Features.Pipeline;
using Xpress.Engine.Copy.Features.Progress;
using Xpress.Engine.Copy.Features.Sync;
using Xpress.Engine.Copy.Platforms;

namespace Xpress.Engine.Copy.Tests.Features;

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

    /// <summary>Como Windows: un fichero que aún se está asegurando no se deja borrar.</summary>
    private sealed class BusyWhileFlushing(ManualResetEventSlim answers) : IDiskFiles
    {
        private int _flushing;
        public long FlushEvery => long.MaxValue;
        public SafeFileHandle Create(string path, long length, WriteMode mode) => File.OpenHandle(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, FileOptions.Asynchronous);
        public void Flush(SafeFileHandle handle)
        {
            Volatile.Write(ref _flushing, 1);
            answers.Wait(TimeSpan.FromSeconds(30));
            Volatile.Write(ref _flushing, 0);
        }
        public void Secure(string path) => throw new NotSupportedException();
        public bool DeleteFile(string path)
        {
            if (Volatile.Read(ref _flushing) == 1)
            {
                throw new IOException("en uso");
            }

            File.Delete(path);
            return true;
        }
        public bool DeleteEmptyFolder(string path) => throw new NotSupportedException();
        public void Hide(string path) => throw new NotSupportedException();
    }

    // Asegurarlo se cuelga y se abandona: cuando el disco contesta, su parcial se va.
    [Fact]
    public async Task A_partial_left_by_a_hung_flush_goes_when_the_disk_answers()
    {
        using var dir = new TempDir();
        using var answers = new ManualResetEventSlim();
        var work = new BackgroundWork((_, _) => { });
        var guard = new IoGuard(TimeSpan.FromMilliseconds(100), TimeProvider.System, work, CancellationToken.None);
        var io = new PipelineContext(new Inbox(), null!, null!, null!, null, null!, guard, Disks.Everywhere(new BusyWhileFlushing(answers)), null!, new WriteMeter(TimeProvider.System), CancellationToken.None);
        var writing = new FileWriting(io, new FileAddress(new TransferId(1), new TargetId(1), dir.Path, Path.Combine(dir.Path, "a.bin")), 100);
        await writing.StartAsync(WriteMode.Buffered, DateTime.UtcNow);
        await writing.WriteAsync(new byte[100], 0, CancellationToken.None);
        await Assert.ThrowsAsync<AbandonedException>(writing.FinishAsync);
        await writing.QuitAsync();
        Assert.Single(Directory.GetFiles(dir.Path));

        answers.Set();
        for (var i = 0; i < 250 && Directory.GetFiles(dir.Path).Length > 0; i++)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }

        Assert.Empty(Directory.GetFiles(dir.Path));
    }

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
