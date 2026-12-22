using Xpress.Engine.Copy.Next.Features.NoRoom;
using Xpress.Engine.Copy.Next.Features.Planning;
using Scanned = Xpress.Engine.Copy.Next.Features.Planning.SourceFile;

namespace Xpress.Engine.Copy.Next.Tests.Features;

/// <summary>El corte en orden (<see cref="NoRoomRules"/>) y la cuenta del espacio (<see cref="TargetSpace"/>), sin disco.</summary>
public sealed class NoRoomRulesTests
{
    private static readonly TargetId A = new(1), B = new(2);

    private static PlannedFile File(TargetId target, string name, long length, ReasonCode? skip = null) =>
        new(target, new Scanned($"/s/{name}", length, default, "/s"), name, $"/t{target.Value}/{name}", skip);

    private static string Cut(IReadOnlyList<PlannedFile> files) =>
        string.Join(" ", files.Where(f => f.Skip == ReasonCode.NoRoom).Select(f => $"{f.Target.Value}{f.Relative}"));

    [Fact]
    public void From_the_first_that_does_not_fit_everything_after_it_waits_in_that_target_only()
    {
        PlannedFile[] files = [File(A, "a", 100), File(A, "b", 500), File(A, "c", 10), File(B, "a", 100), File(B, "b", 500), File(B, "c", 10)];
        HashSet<TargetId> cut = [];
        Assert.Equal("1b 1c", Cut(NoRoomRules.Admit(files, t => t == A ? 450 : 610, (_, _) => false, cut)));
        // Con lotes, el corte sigue en el siguiente del mismo recorrido.
        Assert.Equal("1d", Cut(NoRoomRules.Admit([File(A, "d", 1), File(B, "d", 0)], _ => 300, (_, _) => false, cut)));
    }

    [Fact]
    public void What_is_skipped_or_already_on_its_way_asks_for_no_room()
    {
        PlannedFile[] files = [File(A, "same", 900, ReasonCode.AlreadyThere), File(A, "open", 900), File(A, "x", 100)];
        Assert.Equal("", Cut(NoRoomRules.Admit(files, _ => 100, (_, r) => r == "open", [])));
    }

    [Fact]
    public void Unknown_free_space_cuts_nothing() =>
        Assert.Equal("", Cut(NoRoomRules.Admit([File(A, "a", long.MaxValue)], _ => null, (_, _) => false, [])));

    private static Target Usb()
    {
        var target = new Target(A, new DiskDevice("/usb"), new TargetConfig(), Guid.NewGuid());
        target.Room.Measured(1000, target.Room.Epoch);
        return target;
    }

    private static KnownFile Coming(string path, long length, long id) => new(path, "/s/" + path, length, null, default, null, KnownState.Open, new TransferId(id));

    [Fact]
    public void A_low_reading_while_writing_is_ignored_and_a_higher_one_is_not()
    {
        var usb = Usb();
        usb.Contents.Expect(Coming("a", 300, 1));
        Assert.Equal(700, usb.RoomLeft);
        usb.Room.Started(new(1));
        usb.Room.Measured(1, usb.Room.Epoch);        // el parcial ya está reservado
        Assert.Equal(700, usb.RoomLeft);
        usb.Room.Measured(5000, usb.Room.Epoch);     // alguien borró algo
        Assert.Equal(4700, usb.RoomLeft);
    }

    [Fact]
    public void A_reading_from_before_a_write_ended_is_not_counted_and_what_is_written_leaves_the_free_space()
    {
        var usb = Usb();
        usb.Contents.Expect(Coming("a", 300, 1));
        usb.Contents.Expect(Coming("b", 100, 2));
        usb.Room.Started(new(1));
        var asked = usb.Room.Epoch;
        usb.Contents.Deliver(Coming("a", 300, 1));
        usb.Room.Stopped(new(1));
        usb.Room.Written(300);
        Assert.Equal((700L, 600L), (usb.Room.Free!.Value, usb.RoomLeft!.Value));
        usb.Room.Measured(1000, asked);
        Assert.Equal(600, usb.RoomLeft);
        usb.Contents.Drop("b", new(2));              // cancelado: su sitio queda libre
        Assert.Equal(700, usb.RoomLeft);
    }
}
