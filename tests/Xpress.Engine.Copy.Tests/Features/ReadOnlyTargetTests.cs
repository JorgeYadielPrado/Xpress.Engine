using Microsoft.Win32.SafeHandles;
using Xpress.Engine.Copy.Platforms;

namespace Xpress.Engine.Copy.Tests.Features;

/// <summary>Lo que en el destino está de solo lectura. Solo Windows se niega a tocarlo.</summary>
public sealed class ReadOnlyTargetTests
{
    /// <summary>Se niega a borrar lo de solo lectura, como Windows.</summary>
    private sealed class Refuses : IDiskFiles
    {
        public long FlushEvery => long.MaxValue;
        public SafeFileHandle Create(string path, long length, WriteMode mode) => throw new NotSupportedException();
        public void Flush(SafeFileHandle handle) => throw new NotSupportedException();
        public void Secure(string path) => throw new NotSupportedException();
        public bool DeleteFile(string path)
        {
            if (new FileInfo(path).IsReadOnly)
            {
                throw new UnauthorizedAccessException();
            }

            File.Delete(path);
            return true;
        }
        public bool DeleteEmptyFolder(string path) => throw new NotSupportedException();
        public void Hide(string path) => throw new NotSupportedException();
    }

    [Fact]
    public void A_read_only_partial_goes_where_the_system_refuses()
    {
        using var dir = new TempDir();
        var part = dir.File("a.bin", 10);
        File.SetAttributes(part, FileAttributes.ReadOnly);
        Assert.True(DiskWriter.Quit(new Refuses(), part));
        Assert.False(File.Exists(part));
    }

    [Fact]
    public void One_that_was_there_is_replaced()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Solo Windows se niega");
        using var dir = new TempDir();
        var there = dir.File("a.bin", 10);
        File.SetAttributes(there, FileAttributes.ReadOnly);
        var part = Disks.At(dir.Path).Writer.Start(there, 0, WriteMode.Buffered);
        part.Seal(DateTime.UtcNow);
        Assert.Equal(0, new FileInfo(there).Length);
    }

    [Fact]
    public async Task A_partial_copied_from_one_can_be_removed()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Solo Windows se niega");
        using var dir = new TempDir();
        var source = dir.File("a.bin", 10);
        File.SetAttributes(source, FileAttributes.ReadOnly);
        var part = await Disks.At(dir.Path).Writer.CopyAsync(source, Path.Combine(dir.Path, "b", "a.bin"), 10, CancellationToken.None);
        var gone = part.Discard();
        File.SetAttributes(source, FileAttributes.Normal);
        Assert.True(gone);
        Assert.Empty(Directory.GetFiles(Path.Combine(dir.Path, "b")));
    }
}
