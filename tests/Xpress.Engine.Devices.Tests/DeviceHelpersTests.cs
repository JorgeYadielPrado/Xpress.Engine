namespace Xpress.Engine.Devices.Tests;

public sealed class DeviceHelpersTests
{
    [Theory]
    [InlineData("msdos", "FAT32")]
    [InlineData("vfat", "FAT32")]
    [InlineData("exfat", "exFAT")]
    [InlineData("ntfs3", "NTFS")]
    [InlineData("apfs", "APFS")]
    [InlineData("smbfs", "SMB")]
    [InlineData("zfs", "zfs")]
    public void FileSystemName_is_the_same_on_every_system(string raw, string expected) =>
        Assert.Equal(expected, VolumeRules.FileSystemName(raw));

    // Una raíz («/», «C:\») ya acaba en separador: con otro más, nada quedaría dentro de ella.
    [Fact]
    public void A_volume_root_contains_its_folders()
    {
        var volume = Path.GetPathRoot(Path.GetTempPath())!;
        Assert.Equal(volume, DevicePaths.WithSeparator(volume));
        Assert.Equal(Path.Combine(volume, "x") + Path.DirectorySeparatorChar, DevicePaths.WithSeparator(Path.Combine(volume, "x") + Path.DirectorySeparatorChar));
        Assert.Equal("mtp://serie/almacén/", DevicePaths.WithSeparator("mtp://serie/almacén"));
        Assert.Equal("mtp://serie/almacén/", DevicePaths.WithSeparator("mtp://serie/almacén/"));
        Assert.True(DevicePaths.IsValidFolder(Path.GetTempPath()));
        Assert.False(DevicePaths.IsValidFolder("mtp://serie/almacén/"));
        Assert.False(DevicePaths.IsValidFolder("suelta"));
    }
}
