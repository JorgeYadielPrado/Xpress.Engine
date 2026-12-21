using Xpress.Engine.Copy.Next.Features.Connection;

namespace Xpress.Engine.Copy.Next.Tests.Features;

/// <summary>
/// Cuándo un destino se da por desconectado y cuándo se reengancha (<see cref="ConnectionRules"/>), sin
/// disco: nunca se reengancha sin certeza (su marca, o sin marca nunca y con sus ficheros presentes).
/// </summary>
public sealed class ConnectionRulesTests
{
    private static readonly TargetId Id = new(1);
    private static readonly Guid Session = Guid.NewGuid();

    private static TargetSeen There(Guid? marker, bool read = true, bool evidence = false) => new(Id, RootAnswer.There, read, marker, evidence);

    private static readonly TargetSeen Gone = new(Id, RootAnswer.Gone, false, null, false);
    private static readonly TargetSeen Unknown = new(Id, RootAnswer.Unknown, false, null, false);

    private static Verdict Connected(TargetSeen seen, bool markerOnDisk = true, int missing = 0) =>
        ConnectionRules.Judge(connected: true, markerOnDisk, markerEver: markerOnDisk, Session, seen, missing);

    private static Verdict Away(TargetSeen seen, bool markerEver = true) =>
        ConnectionRules.Judge(connected: false, markerOnDisk: markerEver, markerEver, Session, seen, 0);

    [Fact]
    public void A_connected_target_whose_root_is_gone_is_disconnected() => Assert.Equal(Verdict.Disconnect, Connected(Gone));

    [Fact]
    public void A_probe_that_does_not_answer_changes_nothing()
    {
        Assert.Equal(Verdict.Keep, Connected(Unknown));
        Assert.Equal(Verdict.Keep, Away(Unknown));
    }

    [Fact]
    public void Another_marker_in_its_root_is_another_device() => Assert.Equal(Verdict.Disconnect, Connected(There(Guid.NewGuid())));

    [Fact]
    public void Its_marker_missing_once_is_not_enough_twice_is()
    {
        Assert.Equal(Verdict.Keep, Connected(There(null), missing: 1));
        Assert.Equal(Verdict.Disconnect, Connected(There(null), missing: ConnectionRules.MissingMarkerLimit));
    }

    [Fact]
    public void A_busy_device_that_does_not_let_read_its_marker_is_kept()
    {
        Assert.Equal(Verdict.Keep, Connected(There(null, read: false), missing: 5));
        Assert.Equal(0, ConnectionRules.Missing(true, There(null, read: false), 0));
    }

    [Fact]
    public void Without_its_marker_written_a_connected_target_is_not_judged_by_it() =>
        Assert.Equal(Verdict.Keep, Connected(There(Guid.NewGuid()), markerOnDisk: false));

    [Fact]
    public void It_comes_back_by_its_marker() => Assert.Equal(Verdict.BackByMarker, Away(There(Session)));

    [Fact]
    public void Another_marker_or_no_marker_after_having_one_never_comes_back()
    {
        Assert.Equal(Verdict.Keep, Away(There(Guid.NewGuid(), evidence: true)));
        Assert.Equal(Verdict.Keep, Away(There(null, evidence: true)));
    }

    [Fact]
    public void Never_marked_it_comes_back_only_with_its_files_there()
    {
        Assert.Equal(Verdict.BackByPath, Away(There(null, evidence: true), markerEver: false));
        Assert.Equal(Verdict.Keep, Away(There(null, evidence: false), markerEver: false));
        Assert.Equal(Verdict.Keep, Away(There(null, read: false, evidence: true), markerEver: false));
    }
}
