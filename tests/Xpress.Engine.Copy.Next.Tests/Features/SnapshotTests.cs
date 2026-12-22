using Xpress.Engine.Copy.Next.Features.NoRoom;

namespace Xpress.Engine.Copy.Next.Tests.Features;

/// <summary>Lo que se calcula de la foto de un destino.</summary>
public sealed class SnapshotTests
{
    private static TargetSnapshot Of(FileCounts files, IReadOnlyList<RunningFile>? running = null, long? free = null, double average = 0) =>
        new(new TargetId(1), "/usb", null, true, false, files, 0, EndingCounts.None, new RoomInfo(free, 0, 0), new SpeedInfo(average, 0, TimeSpan.Zero), running ?? []);

    // El último está escrito entero, pero aún se asegura en el disco: no se ve terminado.
    [Fact]
    public void It_is_not_100_until_the_last_file_is_closed()
    {
        var closing = Of(new FileCounts(1, 50, 2, 100, 0, 0), [new RunningFile(new TransferId(1), "/usb/b", 50, 50)]);
        Assert.Equal((100L, 100L, 99.9, 0L), (closing.ProgressDone, closing.ProgressTotal, closing.Percent, closing.BytesRemaining));
        Assert.Equal(100, Of(new FileCounts(2, 100, 2, 100, 0, 0)).Percent);
        Assert.Equal(100, Of(FileCounts.None).Percent);
        Assert.Equal(0, Of(new FileCounts(0, 0, 1, 0, 0, 0)).Percent);         // solo queda uno vacío
    }

    [Fact]
    public void What_is_left_gives_the_time_and_the_free_space_at_the_end()
    {
        var t = Of(new FileCounts(1, 50, 3, 250, 0, 0), [new RunningFile(new TransferId(1), "/usb/b", 40, 100)], free: 1_000, average: 16);
        Assert.Equal((160L, 840L, TimeSpan.FromSeconds(10)), (t.BytesRemaining, t.FreeAfter, t.Eta));
        Assert.Null((t with { Speed = SpeedInfo.None }).Eta);
        Assert.Null((t with { Room = new RoomInfo(null, 0, 0) }).FreeAfter);
    }

    [Fact]
    public void What_waits_for_room_is_counted_until_it_leaves()
    {
        var space = new TargetSpace(auto: true);
        space.Add(new NoRoomEntry(new TransferId(1), "a", "/s/a", 10));
        space.Add(new NoRoomEntry(new TransferId(2), "b", "/s/b", 20));
        space.Add(new NoRoomEntry(new TransferId(3), "a", "/s/a", 15));         // la misma ruta, otra vez
        Assert.Equal((2, 35L), (space.ToInfo(connected: true).NoRoomFiles, space.ToInfo(connected: true).NoRoomBytes));
        space.RemovePath("b");
        Assert.Equal(15, space.ToInfo(connected: true).NoRoomBytes);
        space.Clear();
        Assert.Equal(0, space.ToInfo(connected: true).NoRoomBytes);
    }
}
