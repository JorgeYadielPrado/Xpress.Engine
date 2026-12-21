using Xpress.Engine.Copy.Next.Features.Move;

namespace Xpress.Engine.Copy.Next.Tests.Features;

/// <summary>Cuándo se puede quitar un origen (<see cref="MoveRules"/>), sin disco.</summary>
public sealed class MoveRulesTests
{
    private static MoveLeg Leg(int target, LegState state, ReasonCode why = default) => new(new(target), "a") { State = state, Why = why };

    private static MoveDecision Decide(int readers, bool open, params MoveLeg[] legs) => MoveRules.Decide(legs, readers, (_, _) => open);

    [Fact]
    public void Only_with_every_target_done_and_nobody_reading_it()
    {
        Assert.True(Decide(0, false, Leg(1, LegState.Done), Leg(2, LegState.Done)).Remove);
        Assert.Equal(MoveDecision.Wait, Decide(0, false, Leg(1, LegState.Done), Leg(2, LegState.Pending)));
        Assert.Equal(MoveDecision.Wait, Decide(1, false, Leg(1, LegState.Done)));
    }

    [Fact]
    public void Behind_another_copy_it_waits_until_that_one_ends()
    {
        Assert.Equal(MoveDecision.Wait, Decide(0, true, Leg(1, LegState.Behind)));
        Assert.True(Decide(0, false, Leg(1, LegState.Behind)).Remove);
    }

    [Fact]
    public void Lost_on_one_target_or_with_no_target_left_it_stays()
    {
        Assert.Equal(ReasonCode.MoveCancelled, Decide(3, true, Leg(1, LegState.Pending), Leg(2, LegState.Lost, ReasonCode.MoveCancelled)).Keep);
        Assert.Equal(ReasonCode.MoveIncomplete, Decide(0, false).Keep);
    }
}
