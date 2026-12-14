using Xpress.Engine.Devices.Platforms;

namespace Xpress.Engine.Devices.Tests;

/// <summary>
/// El montaje automático de Linux sobre un <c>/sys</c>, un <c>/proc/self/mounts</c> y un
/// <c>/dev/disk/by-uuid</c> de mentira, y un «udisksctl» que solo apunta lo que le piden.
/// </summary>
public sealed class LinuxAutoMountTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly List<string> _calls = [];
    private readonly List<string> _mounted = [];

    private string Sys => Path.Combine(_dir.Path, "sys");
    private string Mounts => Path.Combine(_dir.Path, "mounts");
    private string ByUuid => Path.Combine(_dir.Path, "by-uuid");

    public LinuxAutoMountTests()
    {
        Directory.CreateDirectory(Path.Combine(Sys, "block"));
        Directory.CreateDirectory(ByUuid);
        // El disco interno: montado, sin «removable».
        Disk("sda", removable: false, "sda1");
        Uuid("1111", "sda1");
        _mounted.Add("/dev/sda1");
        WriteMounts();
    }

    public void Dispose() => _dir.Dispose();

    private LinuxAutoMount Create() => new(Sys, Mounts, ByUuid, device =>
    {
        _calls.Add(device);
        _mounted.Add(device);
        WriteMounts();
        return (true, false, "");
    });

    private void Disk(string name, bool removable, params string[] partitions)
    {
        var disk = Path.Combine(Sys, "block", name);
        Directory.CreateDirectory(disk);
        File.WriteAllText(Path.Combine(disk, "removable"), removable ? "1\n" : "0\n");
        foreach (var part in partitions)
        {
            Directory.CreateDirectory(Path.Combine(disk, part));
            File.WriteAllText(Path.Combine(disk, part, "partition"), "1");
        }
    }

    private void Unplug(string name)
    {
        Directory.Delete(Path.Combine(Sys, "block", name), recursive: true);
        _mounted.RemoveAll(d => d.StartsWith("/dev/" + name, StringComparison.Ordinal));
        WriteMounts();
    }

    private void Uuid(string uuid, string node) => File.CreateSymbolicLink(Path.Combine(ByUuid, uuid), "../../" + node);

    private void WriteMounts() =>
        File.WriteAllLines(Mounts, _mounted.Select((d, i) => $"{d} /media/u/D{i} vfat rw 0 0"));

    [Fact]
    public void A_usb_partition_without_mount_is_mounted_once()
    {
        var mounter = Create();
        Disk("sdb", removable: true, "sdb1", "sdb2");
        Uuid("AAAA", "sdb1");   // sdb2 no tiene sistema de ficheros: no se toca

        var attempts = mounter.MountNew();

        Assert.Equal(["/dev/sdb1"], _calls);
        Assert.True(Assert.Single(attempts).Mounted);
        Assert.Empty(mounter.MountNew());
    }

    [Fact]
    public void What_the_user_unmounts_stays_unmounted_until_it_is_plugged_again()
    {
        var mounter = Create();
        Disk("sdb", removable: true, "sdb1");
        Uuid("AAAA", "sdb1");
        mounter.MountNew();

        // El usuario lo desmonta: sigue enchufado, no se vuelve a montar.
        _mounted.Remove("/dev/sdb1");
        WriteMounts();
        Assert.Empty(mounter.MountNew());

        // Se desenchufa y se vuelve a enchufar: se monta otra vez.
        Unplug("sdb");
        Assert.Empty(mounter.MountNew());
        Disk("sdb", removable: true, "sdb1");
        mounter.MountNew();

        Assert.Equal(["/dev/sdb1", "/dev/sdb1"], _calls);
    }

    [Fact]
    public void Internal_disks_and_what_is_already_mounted_are_left_alone()
    {
        var mounter = Create();
        Disk("sdc", removable: false, "sdc1");   // interno, sin montar
        Uuid("CCCC", "sdc1");
        Disk("sdd", removable: true, "sdd1");    // ya montado al verlo: si luego se desmonta, se deja
        Uuid("DDDD", "sdd1");
        _mounted.Add("/dev/sdd1");
        WriteMounts();

        Assert.Empty(mounter.MountNew());
        _mounted.Remove("/dev/sdd1");
        WriteMounts();
        Assert.Empty(mounter.MountNew());
        Assert.Empty(_calls);
    }

    [Fact]
    public void A_card_without_partition_table_is_mounted_whole_and_failures_are_reported()
    {
        var mounter = new LinuxAutoMount(Sys, Mounts, ByUuid, device => (false, false, "Not authorized\n"));
        Disk("mmcblk0", removable: false);
        Uuid("EEEE", "mmcblk0");

        var attempt = Assert.Single(mounter.MountNew());

        Assert.Equal("/dev/mmcblk0", attempt.Device);
        Assert.False(attempt.Mounted);
        Assert.Equal("Not authorized", attempt.Detail);
    }

    [Fact]
    public void Without_udisksctl_it_stops_trying()
    {
        var calls = 0;
        var mounter = new LinuxAutoMount(Sys, Mounts, ByUuid, _ =>
        {
            calls++;
            throw new System.ComponentModel.Win32Exception();
        });
        Disk("sdb", removable: true, "sdb1");
        Uuid("AAAA", "sdb1");

        Assert.Empty(mounter.MountNew());
        Assert.True(mounter.Unavailable);
        Disk("sde", removable: true, "sde1");
        Uuid("BBBB", "sde1");
        Assert.Empty(mounter.MountNew());
        Assert.Equal(1, calls);
    }
}
