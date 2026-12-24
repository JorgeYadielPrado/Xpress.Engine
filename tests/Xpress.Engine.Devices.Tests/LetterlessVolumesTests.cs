using System.Buffers.Binary;
using Xpress.Engine.Devices.Platforms;

namespace Xpress.Engine.Devices.Tests;

/// <summary>Los volúmenes de Windows sin letra: cuándo salen y cuáles no. Son reglas puras, se prueban en cualquier sistema.</summary>
public sealed class LetterlessVolumesTests
{
    private const string _disk = @"\\?\Volume{1}\", _stick = @"\\?\Volume{2}\";

    private sealed class Clock : TimeProvider
    {
        private long _now;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _now;
        public void Pass(TimeSpan time) => _now += time.Ticks;
    }

    [Fact]
    public void One_without_a_letter_is_listed_by_its_name()
    {
        var clock = new Clock();
        var volumes = new LetterlessVolumes(clock);
        WindowsVolume[] there = [new(_disk, null), new(@"\\?\Volume{c}\", @"C:\")];

        Assert.Equal([@"C:\", @"Z:\"], volumes.Roots([@"C:\", @"Z:\"], there));
        clock.Pass(LetterlessVolumes.Grace);
        Assert.Equal([@"C:\", @"Z:\", _disk], volumes.Roots([@"C:\", @"Z:\"], there));
    }

    // Recién puesta, Windows tarda un momento en darle la letra.
    [Fact]
    public void One_whose_letter_comes_late_is_listed_only_by_its_letter()
    {
        var clock = new Clock();
        var volumes = new LetterlessVolumes(clock);

        Assert.Empty(volumes.Roots([], [new(_stick, null)]));
        clock.Pass(TimeSpan.FromSeconds(1));
        Assert.Equal([@"E:\"], volumes.Roots([@"E:\"], [new(_stick, @"E:\")]));
        clock.Pass(LetterlessVolumes.Grace);
        Assert.Equal([@"E:\"], volumes.Roots([@"E:\"], [new(_stick, @"E:\")]));
    }

    [Fact]
    public void One_that_gets_a_letter_later_is_never_two_devices()
    {
        var clock = new Clock();
        var volumes = new LetterlessVolumes(clock);
        volumes.Roots([], [new(_disk, null)]);
        clock.Pass(LetterlessVolumes.Grace);
        Assert.Equal([_disk], volumes.Roots([], [new(_disk, null)]));

        Assert.Equal([_disk], volumes.Roots([@"E:\"], [new(_disk, @"E:\")]));
        Assert.Empty(volumes.Roots([], []));   // lo quitan
        Assert.Equal([@"E:\"], volumes.Roots([@"E:\"], [new(_disk, @"E:\")]));
    }

    [Theory]
    [InlineData("ebd0a0a2-b9e5-4433-87c0-68b6b72699c7", 0UL, true)]    // datos
    [InlineData("ebd0a0a2-b9e5-4433-87c0-68b6b72699c7", 1UL, false)]   // del fabricante
    [InlineData("c12a7328-f81f-11d2-ba4b-00a0c93ec93b", 0UL, false)]   // EFI
    [InlineData("de94bba4-06d1-4d40-a16a-bfd50179d6ac", 0UL, false)]   // recuperación
    [InlineData("e3c9e316-0b5c-4db8-817d-f92df00215ae", 0UL, false)]   // reservada
    public void Windows_own_partitions_are_not_for_files(string type, ulong attributes, bool expected)
    {
        var partition = new byte[144];
        partition[0] = 1;
        new Guid(type).TryWriteBytes(partition.AsSpan(32));
        BinaryPrimitives.WriteUInt64LittleEndian(partition.AsSpan(64), attributes);
        Assert.Equal(expected, PartitionRules.IsForFiles(partition));
    }

    [Theory]
    [InlineData(0x07, false, 500L, true)]
    [InlineData(0x0C, true, 30_000L, true)]    // una memoria que arranca
    [InlineData(0x07, true, 100L, false)]      // «Reservado para el sistema»
    [InlineData(0x27, false, 500L, false)]     // recuperación
    public void So_in_an_old_disk(int type, bool boots, long megabytes, bool expected)
    {
        var partition = new byte[144];
        BinaryPrimitives.WriteInt64LittleEndian(partition.AsSpan(16), megabytes * 1024 * 1024);
        partition[32] = (byte)type;
        partition[33] = boots ? (byte)0x80 : (byte)0;
        Assert.Equal(expected, PartitionRules.IsForFiles(partition));
    }

    [Fact]
    public void One_that_does_not_say_what_it_is_is_not_for_files() => Assert.False(PartitionRules.IsForFiles([]));

    /// <summary>Solo en Windows: por su nombre interno se sabe lo mismo que por su letra, también el espacio.</summary>
    [Fact]
    public void By_its_name_a_volume_says_the_same_as_by_its_letter()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("Solo Windows.");
            return;
        }
        var letter = Path.GetPathRoot(Environment.SystemDirectory)!;
        var volume = Assert.Single(WindowsVolumes.All(), v => letter.Equals(v.Letter, StringComparison.OrdinalIgnoreCase));

        Assert.Equal(volume.Name, WindowsVolumes.NameOf(letter));
        Assert.Equal(new DriveInfo(letter).TotalSize, WindowsVolumes.Measure(volume.Name)!.Value.Total);
        Assert.Equal(new DriveInfo(letter).DriveFormat, WindowsVolumes.Measure(volume.Name)!.Value.Format);
        Assert.Equal(WindowsVolumes.Describe(letter), WindowsVolumes.Describe(volume.Name));
        Assert.Equal(WindowsVolumes.DiskOf(letter), WindowsVolumes.DiskOf(volume.Name));
        Assert.True(PartitionRules.IsForFiles(WindowsVolumes.Partition(volume.Name)));
        Assert.True(Directory.Exists(volume.Name));
    }
}
