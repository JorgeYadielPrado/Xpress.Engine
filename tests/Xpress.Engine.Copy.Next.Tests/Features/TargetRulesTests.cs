using Xpress.Engine.Copy.Next.Features.Targets;

namespace Xpress.Engine.Copy.Next.Tests.Features;

/// <summary>
/// Quién es el dispositivo que se registra (<see cref="TargetRules"/>), sin disco: la marca manda; sin
/// ella, identidad completa y ficheros presentes, y nunca entre dos; ante la duda, es nuevo.
/// </summary>
public sealed class TargetRulesTests
{
    private static readonly TargetId A = new(1), B = new(2);
    private static readonly DeviceIdentity Usb = DeviceIdentity.Of(("SerialNumber", "AAA"), ("VolumeSerial", "1111"));

    private static RegisteredTarget Entry(string root, bool connected, bool markerEver = false, bool marker = true, DeviceIdentity? identity = null) =>
        new(root, new TargetConfig { SessionMarker = marker }, Guid.NewGuid(), identity ?? DeviceIdentity.Empty)
        {
            Connected = connected,
            MarkerOnDisk = connected && markerEver,
            MarkerEver = markerEver,
        };

    private static Registration Decide(Dictionary<TargetId, RegisteredTarget> targets, string root, Guid? marker = null,
        DeviceIdentity? identity = null, bool valid = false, params TargetId[] evidenced) =>
        TargetRules.Decide(targets, root, marker, valid, identity ?? DeviceIdentity.Empty, evidenced);

    [Fact]
    public void Its_marker_brings_a_disconnected_target_back_wherever_it_is()
    {
        var a = Entry("/old", connected: false, markerEver: true);
        Assert.Equal(new Registration(Arrival.Back, A, ReconnectHow.Marker), Decide(new() { [A] = a }, "/new", a.Session));
    }

    [Fact]
    public void A_connected_target_with_its_marker_elsewhere_is_not_moved_the_newcomer_is_a_twin()
    {
        var a = Entry("/old", connected: true, markerEver: true);
        var decision = Decide(new() { [A] = a }, "/new", a.Session);
        Assert.Equal(Arrival.New, decision.Arrival);
        Assert.Equal(A, decision.Twin);
        Assert.Null(decision.Adopt);
    }

    [Fact]
    public void In_its_own_root_a_marked_target_is_the_same_only_with_its_marker()
    {
        var a = Entry("/usb", connected: true, markerEver: true);
        Assert.Equal(Arrival.Same, Decide(new() { [A] = a }, "/usb", a.Session).Arrival);
        var other = Decide(new() { [A] = a }, "/usb", marker: null);
        Assert.Equal(Arrival.New, other.Arrival);
        Assert.Equal(A, other.Displaced);
    }

    [Fact]
    public void In_its_own_root_an_unmarked_target_is_judged_by_its_identity()
    {
        var a = Entry("/usb", connected: true, marker: false, identity: Usb);
        Assert.Equal(Arrival.Same, Decide(new() { [A] = a }, "/usb", identity: Usb).Arrival);
        Assert.Equal(Arrival.Same, Decide(new() { [A] = a }, "/usb").Arrival);   // sin datos, no hay con qué dudar
        Assert.Equal(A, Decide(new() { [A] = a }, "/usb", identity: DeviceIdentity.Of(("SerialNumber", "BBB"))).Displaced);
    }

    [Fact]
    public void Without_marker_identity_and_files_bring_back_one_that_never_had_a_marker()
    {
        var a = Entry("/old", connected: false, marker: false, identity: Usb);
        var back = Decide(new() { [A] = a }, "/new", identity: DeviceIdentity.Of(("VolumeSerial", "1111")), evidenced: A);
        Assert.Equal(new Registration(Arrival.Back, A, ReconnectHow.Identity), back);
        // Sin sus ficheros, o con una clave común distinta: nuevo.
        Assert.Equal(Arrival.New, Decide(new() { [A] = a }, "/new", identity: Usb).Arrival);
        Assert.Equal(Arrival.New, Decide(new() { [A] = a }, "/new", identity: DeviceIdentity.Of(("SerialNumber", "AAA"), ("VolumeSerial", "2222")), evidenced: A).Arrival);
    }

    [Fact]
    public void A_session_that_had_its_marker_is_never_recognised_without_it()
    {
        var a = Entry("/old", connected: false, markerEver: true, identity: Usb);
        Assert.Equal(Arrival.New, Decide(new() { [A] = a }, "/new", identity: Usb, evidenced: A).Arrival);
    }

    [Fact]
    public void Two_possible_sessions_are_never_guessed()
    {
        var targets = new Dictionary<TargetId, RegisteredTarget>
        {
            [A] = Entry("/a", connected: false, marker: false, identity: Usb),
            [B] = Entry("/b", connected: false, marker: false, identity: Usb),
        };
        var decision = Decide(targets, "/new", identity: Usb, evidenced: [A, B]);
        Assert.Equal(Arrival.New, decision.Arrival);
        Assert.Equal([A, B], decision.Candidates);
    }

    [Fact]
    public void A_valid_marker_of_nobody_is_adopted_and_an_expired_one_is_not()
    {
        var session = Guid.NewGuid();
        Assert.Equal(session, Decide([], "/usb", session, valid: true).Adopt);
        Assert.Null(Decide([], "/usb", session, valid: false).Adopt);
    }
}
