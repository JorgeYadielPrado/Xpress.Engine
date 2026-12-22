using Xpress.Engine.Copy.Next.Platforms;

namespace Xpress.Engine.Copy.Next.Tests.Platforms;

/// <summary>Lo de cada sistema (<c>Platforms/</c>), en el sistema en que corren los tests.</summary>
public sealed class PlatformTests
{
    [Fact]
    public void The_free_ram_is_known_and_below_the_machine_ram()
    {
        var free = Platform.Current.AvailableRam();

        Assert.NotNull(free);
        Assert.InRange(free.Value, 1, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes);
    }

    [Fact]
    public void A_path_belongs_to_a_volume_that_contains_it()
    {
        var path = Path.GetFullPath(Path.GetTempPath());
        var root = Platform.Current.VolumeRootOf(path);

        Assert.StartsWith(Path.TrimEndingDirectorySeparator(root), path, Platform.Current.PathComparison);
    }

    [Fact]
    public void Flushing_a_written_file_works()
    {
        var file = Path.Combine(Path.GetTempPath(), $"xpress-flush-{Guid.NewGuid():N}.bin");
        try
        {
            using var handle = File.OpenHandle(file, FileMode.CreateNew, FileAccess.Write);
            RandomAccess.Write(handle, new byte[4096], 0);
            Platform.Current.Flush(handle);
        }
        finally
        {
            File.Delete(file);
        }
    }

    // Un disco que se fue no es un fichero borrado.
    [Fact]
    public void Deleting_where_the_folder_is_gone_is_an_error_and_not_a_success()
    {
        using var dir = new TempDir();
        Assert.True(Platform.Current.DeleteFile(Path.Combine(dir.Path, "no.txt")));
        Assert.ThrowsAny<IOException>(() => Platform.Current.DeleteFile(Path.Combine(dir.Path, "ya no", "a.txt")));
        Assert.ThrowsAny<IOException>(() => Platform.Current.DeleteEmptyFolder(Path.Combine(dir.Path, "ya no", "b")));
    }
}
