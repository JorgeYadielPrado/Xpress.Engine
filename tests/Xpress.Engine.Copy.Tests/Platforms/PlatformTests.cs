using Xpress.Engine.Copy.Platforms;

namespace Xpress.Engine.Copy.Tests.Platforms;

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
        var root = Platform.Current.RootOf(path);

        Assert.StartsWith(Path.TrimEndingDirectorySeparator(root), path, Platform.Current.PathComparison);
    }

    [Fact]
    public void The_space_of_a_disk_is_known()
    {
        var space = Platform.Current.SpaceOf(Path.GetTempPath());
        Assert.NotNull(space);
        Assert.InRange(space.Value.Free, 1, space.Value.Total);
        Assert.Null(Platform.Current.SpaceOf(OperatingSystem.IsWindows() ? @"Q:\xpress-no-está" : "/xpress-no-está/a"));
    }

    [Fact]
    public void A_folder_whose_name_starts_with_two_dots_is_inside()
    {
        var root = Path.GetFullPath(Path.GetTempPath());
        Assert.True(Paths.IsUnder(root, Path.Combine(root, "..mías", "a.txt")));
        Assert.True(Paths.IsUnder(Path.GetPathRoot(root)!, root));
        Assert.False(Paths.IsUnder(Path.Combine(root, "a"), Path.Combine(root, "ab")));
        Assert.False(Paths.IsUnder(Path.Combine(root, "a"), Path.Combine(root, "a")));
        Assert.False(Paths.IsUnder(Path.Combine(root, "a"), root));
    }

    // Sin él, lo de un disco sin montar pasaría por ser del disco del sistema, que sí está: «no existe» en vez de esperarlo.
    [Fact]
    public void A_disk_that_is_not_mounted_is_still_a_disk()
    {
        var disk = OperatingSystem.IsWindows() ? @"Q:\" : OperatingSystem.IsMacOS() ? "/Volumes/xpress-no-montado" : "/mnt/xpress-no-montado";
        if (Directory.Exists(disk))
        {
            return;
        }

        Assert.Equal(disk, Platform.Current.RootOf(Path.Combine(disk, "Show", "a.bin")));
        Assert.Equal(disk, Platform.Current.RootOf(disk));
        if (OperatingSystem.IsMacOS())
        {
            Assert.Equal("/", Platform.Current.RootOf("/Volumes"));
        }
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
