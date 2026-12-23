using Xpress.Engine.Devices.Platforms;

namespace Xpress.Engine.Devices.Tests;

/// <summary>
/// Qué montajes de Linux salen como dispositivos. Es una regla sobre las líneas de
/// <c>/proc/self/mounts</c>, así que se prueba en cualquier sistema.
/// </summary>
public sealed class LinuxMountsTests
{
    [Fact]
    public void Real_disks_are_listed_wherever_they_are_mounted()
    {
        string[] mounts =
        [
            "/dev/nvme0n1p2 / ext4 rw,relatime 0 0",
            "proc /proc proc rw 0 0",
            "tmpfs /run tmpfs rw 0 0",
            "/dev/nvme0n1p1 /boot/efi vfat rw 0 0",
            "/dev/nvme0n1p3 /home ext4 rw 0 0",
            "/dev/loop3 /snap/core/123 squashfs ro 0 0",
            "/dev/sdb1 /media/ana/FOTOS vfat rw 0 0",
            "/dev/sdc1 /run/media/ana/COPIA exfat rw 0 0",
            "/dev/sdd1 /data ext4 rw 0 0",
            "/dev/sde1 /home/ana/Disco\\040USB ntfs3 rw 0 0",
            "/dev/sdd1 /srv/espejo ext4 rw 0 0",
            "//nas/series /home/ana/nas cifs rw 0 0",
            "tmpfs /tmp tmpfs rw 0 0",
            "/dev/sdf1 /var/lib/docker ext4 rw 0 0",
        ];

        var listed = LinuxDeviceProvider.Listed(LinuxMounts.Parse(mounts)).ToList();

        Assert.Equal(
            ["/", "/media/ana/FOTOS", "/run/media/ana/COPIA", "/data", "/home/ana/Disco USB", "/home/ana/nas"],
            listed);
    }

    [Fact]
    public void The_root_is_always_listed_even_from_an_overlay()
    {
        Assert.Equal(["/"], LinuxDeviceProvider.Listed(LinuxMounts.Parse(["overlay / overlay rw 0 0"])));
    }
}
