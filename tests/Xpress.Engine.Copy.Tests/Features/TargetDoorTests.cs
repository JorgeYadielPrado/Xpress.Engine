using Xpress.Engine.Copy.Features.Connection;

namespace Xpress.Engine.Copy.Tests.Features;

/// <summary>
/// Quién es el aparato que llega y si los que están siguen siendo ellos (<see cref="TargetDoor"/>), sin disco: el uuid
/// manda; sin él, la marca y sus números de serie; sin nada de eso, sus datos completos y ficheros presentes, y nunca entre dos; ante la duda, no es él.
/// </summary>
public sealed class TargetDoorTests
{
    private static readonly TargetId _a = new(1), _b = new(2);
    private static readonly DeviceIdentity _usb = DeviceIdentity.Of(("SerialNumber", "AAA"), ("VolumeSerial", "1111"));

    private static Target Entry(string root, bool connected, bool markerEver = false, bool marker = true, DeviceIdentity? identity = null)
    {
        var target = new Target(_a, Disks.At(root, identity), new TargetConfig { SessionMarker = marker }, Guid.NewGuid(), connected);
        if (markerEver && connected)
        {
            target.Mark.Placed();
        }
        else if (markerEver)
        {
            target.Mark.WasThere();
        }

        return target;
    }

    private static Registration Decide(Dictionary<TargetId, Target> targets, string root, Guid? marker = null,
        DeviceIdentity? identity = null, bool valid = false, params TargetId[] evidenced) =>
        TargetDoor.Decide(targets, new Newcomer(root, marker, valid, identity ?? DeviceIdentity.Empty) { Evidenced = evidenced });

    [Fact]
    public void Its_marker_brings_a_disconnected_target_back_wherever_it_is()
    {
        var a = Entry("/old", connected: false, markerEver: true);
        Assert.Equal(new Registration(Arrival.Back, _a, ReconnectHow.Marker), Decide(new() { [_a] = a }, "/new", a.Session));
    }

    [Fact]
    public void A_connected_target_with_its_marker_elsewhere_is_not_moved_the_newcomer_is_a_twin()
    {
        var a = Entry("/old", connected: true, markerEver: true);
        var decision = Decide(new() { [_a] = a }, "/new", a.Session);
        Assert.Equal(Arrival.New, decision.Arrival);
        Assert.Equal(_a, decision.Twin);
        Assert.Null(decision.Adopt);
    }

    [Fact]
    public void In_its_own_root_a_marked_target_is_the_same_only_with_its_marker()
    {
        var a = Entry("/usb", connected: true, markerEver: true);
        Assert.Equal(Arrival.Same, Decide(new() { [_a] = a }, "/usb", a.Session).Arrival);
        var other = Decide(new() { [_a] = a }, "/usb", marker: null);
        Assert.Equal(Arrival.New, other.Arrival);
        Assert.Equal(_a, other.Displaced);
    }

    [Fact]
    public void In_its_own_root_an_unmarked_target_is_judged_by_its_identity()
    {
        var a = Entry("/usb", connected: true, marker: false, identity: _usb);
        Assert.Equal(Arrival.Same, Decide(new() { [_a] = a }, "/usb", identity: _usb).Arrival);
        Assert.Equal(Arrival.Same, Decide(new() { [_a] = a }, "/usb").Arrival);   // sin datos, no hay con qué dudar
        Assert.Equal(_a, Decide(new() { [_a] = a }, "/usb", identity: DeviceIdentity.Of(("SerialNumber", "BBB"))).Displaced);
    }

    [Fact]
    public void Without_marker_identity_and_files_bring_back_one_that_never_had_a_marker()
    {
        var a = Entry("/old", connected: false, marker: false, identity: _usb);
        var back = Decide(new() { [_a] = a }, "/new", identity: DeviceIdentity.Of(("VolumeSerial", "1111")), evidenced: _a);
        Assert.Equal(new Registration(Arrival.Back, _a, ReconnectHow.Identity), back);
        // Sin sus ficheros, o con una clave común distinta: nuevo.
        Assert.Equal(Arrival.New, Decide(new() { [_a] = a }, "/new", identity: _usb).Arrival);
        Assert.Equal(Arrival.New, Decide(new() { [_a] = a }, "/new", identity: DeviceIdentity.Of(("SerialNumber", "AAA"), ("VolumeSerial", "2222")), evidenced: _a).Arrival);
    }

    private static readonly DeviceIdentity _sure = DeviceIdentity.Of(("DiskSerial", "AAA"), ("VolumeSerial", "1111"), ("VolumeGuid", "x"));

    // Le borraron lo que llevaba escrito, o es de una versión sin uuid y otro equipo le escribió su sesión.
    [Theory, InlineData(false), InlineData(true)]
    public void Its_two_serial_numbers_bring_it_back_whatever_its_marker_says(bool another)
    {
        var a = Entry("/old", connected: false, markerEver: true, identity: _sure);
        Guid? marker = another ? Guid.NewGuid() : null;
        Registration At(string disk, string volume) => Decide(new() { [_a] = a }, "/new", marker, DeviceIdentity.Of(("DiskSerial", disk), ("VolumeSerial", volume), ("VolumeGuid", "y")), valid: true);
        Assert.Equal(new Registration(Arrival.Back, _a, ReconnectHow.Identity), At("AAA", "1111"));
        Assert.Equal(Arrival.New, At("AAA", "2222").Arrival);   // otra tarjeta en el mismo lector
        Assert.Equal(Arrival.New, At("BBB", "1111").Arrival);   // otra del mismo lote
    }

    private static Registration DecideBy(Guid uuid, Dictionary<TargetId, Target> targets, DeviceIdentity? identity = null, Guid? marker = null) =>
        TargetDoor.Decide(targets, new Newcomer("/new", marker, true, identity ?? DeviceIdentity.Empty) { Uuid = uuid });

    [Fact]
    public void Its_uuid_brings_it_back_with_the_marker_of_another_computer()
    {
        var (uuid, a) = (Guid.NewGuid(), Entry("/old", connected: false, markerEver: true, identity: _sure));
        a.IsNamed(uuid);
        var targets = new Dictionary<TargetId, Target> { [_a] = a };
        Assert.Equal(new Registration(Arrival.Back, _a, ReconnectHow.Identity), DecideBy(uuid, targets, _sure, Guid.NewGuid()));
        Assert.Equal(new Registration(Arrival.Back, _a, ReconnectHow.Marker), DecideBy(uuid, targets, _sure, a.Session));
        // Le copiaron los ficheros ocultos de aquella, o es otra que lleva su marca: no es ella.
        Assert.Equal(Arrival.New, DecideBy(uuid, targets, DeviceIdentity.Of(("DiskSerial", "BBB"), ("VolumeSerial", "2222")), a.Session).Arrival);
        Assert.Equal(Arrival.New, DecideBy(Guid.NewGuid(), targets, _sure, a.Session).Arrival);
    }

    [Fact]
    public void A_connected_one_is_judged_by_its_uuid()
    {
        var a = Entry("/usb", connected: true, markerEver: true);
        var uuid = Guid.NewGuid();
        a.IsNamed(uuid);
        Assert.Equal(Verdict.Keep, TargetDoor.Judge(a, There(Guid.NewGuid()) with { Uuid = uuid }));
        Assert.Equal(Verdict.Disconnect, TargetDoor.Judge(a, There(a.Session) with { Uuid = Guid.NewGuid() }));
        a.Leave();
        Assert.Equal(Verdict.BackByUuid, TargetDoor.Judge(a, There(Guid.NewGuid()) with { Uuid = uuid }));
        Assert.Equal(Verdict.Keep, TargetDoor.Judge(a, There(a.Session) with { Uuid = Guid.NewGuid() }));
    }

    [Fact]
    public void Two_possible_sessions_are_never_guessed()
    {
        var targets = new Dictionary<TargetId, Target>
        {
            [_a] = Entry("/a", connected: false, marker: false, identity: _usb),
            [_b] = Entry("/b", connected: false, marker: false, identity: _usb),
        };
        var decision = Decide(targets, "/new", identity: _usb, evidenced: [_a, _b]);
        Assert.Equal(Arrival.New, decision.Arrival);
        Assert.Equal([_a, _b], decision.Candidates);
    }

    [Fact]
    public void A_valid_marker_of_nobody_is_adopted_and_an_expired_one_is_not()
    {
        var session = Guid.NewGuid();
        Assert.Equal(session, Decide([], "/usb", session, valid: true).Adopt);
        Assert.Null(Decide([], "/usb", session, valid: false).Adopt);
    }

    private static DeviceIdentity Phone(string unique, string port) => DeviceIdentity.Of((DeviceIdentity.Unique, unique), ("pnp", port));

    // Un celular que se fue sin nada copiado y vuelve por otro puerto: no hay ficheros que lo prueben, pero su número de serie basta.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void One_with_data_only_it_has_comes_back_without_files_nor_its_marker(bool markerEver)
    {
        var a = Entry("mtp://A/int", connected: false, markerEver, identity: Phone("A|int", "port-1"));
        var back = Decide(new() { [_a] = a }, "mtp://A/int", identity: Phone("A|int", "port-2"));
        Assert.Equal(new Registration(Arrival.Back, _a, ReconnectHow.Identity), back);
        Assert.Equal(Arrival.New, Decide(new() { [_a] = a }, "mtp://A/sd", identity: Phone("A|sd", "port-1")).Arrival);
    }

    [Fact]
    public void Its_marker_rules_over_data_only_it_has()
    {
        var a = Entry("mtp://A/int", connected: false, markerEver: true, identity: Phone("A|int", "port-1"));
        var b = Entry("mtp://B/int", connected: false, markerEver: true, identity: Phone("B|int", "port-1"));
        var targets = new Dictionary<TargetId, Target> { [_a] = a, [_b] = b };
        Assert.Equal(new Registration(Arrival.Back, _b, ReconnectHow.Marker), Decide(targets, "mtp://A/int", b.Session, Phone("A|int", "port-1")));
        Assert.Equal(Arrival.New, Decide(targets, "mtp://A/int", Guid.NewGuid(), Phone("A|int", "port-1")).Arrival);
    }

    [Fact]
    public void One_with_data_only_it_has_stays_when_its_marker_is_deleted()
    {
        var a = Entry("mtp://A/int", connected: true, markerEver: true, identity: Phone("A|int", "port-1"));
        a.Mark.Missing = TargetDoor.MissingMarkerLimit;
        Assert.Equal(new Registration(Arrival.Same, _a), Decide(new() { [_a] = a }, "mtp://A/int", identity: Phone("A|int", "port-2")));
        Assert.Equal(Verdict.Keep, TargetDoor.Judge(a, There(null)));
        Assert.Equal(Verdict.Disconnect, TargetDoor.Judge(a, There(Guid.NewGuid())));
        Assert.Equal(Verdict.Disconnect, TargetDoor.Judge(a, _gone));
    }

    // ───────── los que ya están ─────────

    private static readonly Guid _session = Guid.NewGuid();

    private static TargetSeen There(Guid? marker, bool read = true, bool evidence = false) => new(_a, RootAnswer.There, read, marker, evidence);

    private static readonly TargetSeen _gone = new(_a, RootAnswer.Gone, false, null, false);
    private static readonly TargetSeen _unknown = new(_a, RootAnswer.Unknown, false, null, false);

    private static Verdict Connected(TargetSeen seen, bool markerOnDisk = true, int missing = 0)
    {
        var target = new Target(_a, Disks.At("/usb"), new TargetConfig(), _session);
        if (markerOnDisk)
        {
            target.Mark.Placed();
        }

        target.Mark.Missing = missing;
        return TargetDoor.Judge(target, seen);
    }

    private static Verdict Away(TargetSeen seen, bool markerEver = true)
    {
        var target = new Target(_a, Disks.At("/usb"), new TargetConfig(), _session, connected: false);
        if (markerEver)
        {
            target.Mark.WasThere();
        }

        return TargetDoor.Judge(target, seen);
    }

    [Fact]
    public void A_connected_target_whose_root_is_gone_is_disconnected() => Assert.Equal(Verdict.Disconnect, Connected(_gone));

    [Fact]
    public void A_probe_that_does_not_answer_changes_nothing()
    {
        Assert.Equal(Verdict.Keep, Connected(_unknown));
        Assert.Equal(Verdict.Keep, Away(_unknown));
    }

    [Fact]
    public void Another_marker_in_its_root_is_another_device() => Assert.Equal(Verdict.Disconnect, Connected(There(Guid.NewGuid())));

    [Fact]
    public void Its_marker_missing_once_is_not_enough_twice_is()
    {
        Assert.Equal(Verdict.Keep, Connected(There(null), missing: 1));
        Assert.Equal(Verdict.Disconnect, Connected(There(null), missing: TargetDoor.MissingMarkerLimit));
    }

    [Fact]
    public void A_busy_device_that_does_not_let_read_its_marker_is_kept()
    {
        Assert.Equal(Verdict.Keep, Connected(There(null, read: false), missing: 5));
        var target = new Target(_a, Disks.At("/usb"), new TargetConfig(), _session);
        target.Mark.Placed();
        Assert.Equal(0, TargetDoor.Missing(target, There(null, read: false)));
        Assert.Equal(1, TargetDoor.Missing(target, There(null)));
    }

    [Fact]
    public void Without_its_marker_written_a_connected_target_is_not_judged_by_it() =>
        Assert.Equal(Verdict.Keep, Connected(There(Guid.NewGuid()), markerOnDisk: false));

    [Fact]
    public void It_comes_back_by_its_marker() => Assert.Equal(Verdict.BackByMarker, Away(There(_session)));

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

    // Se va y vuelve en otro sitio: es el mismo, con lo que ya se sabía de él.
    [Fact]
    public void A_device_that_leaves_and_comes_back_elsewhere_is_the_same_target()
    {
        var targets = new TargetRegistry();
        var usb = targets.Add(Disks.At("/usb", _usb), new TargetConfig(), _session);
        usb.Mark.Placed();
        usb.Proof.Add("Show/e1.mkv", 10);
        usb.Leave();
        Assert.Equal(("/usb", false), (targets.RootOf(usb.Id), targets.IsConnected(usb.Id)));
        usb.ComeBack("/otro");
        Assert.Same(usb, Assert.Single(targets.All).Value);
        Assert.Equal(("/otro", true, _session, 1), (targets.RootOf(usb.Id), targets.IsConnected(usb.Id), usb.Session, usb.Proof.Files.Count));
    }
}
