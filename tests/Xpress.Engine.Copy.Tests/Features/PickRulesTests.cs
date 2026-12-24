using Xpress.Engine.Copy.Features.Dispatch;

namespace Xpress.Engine.Copy.Tests.Features;

/// <summary>El orden de Xpress al elegir qué copiar (<see cref="PickRules"/>), sin disco.</summary>
public sealed class PickRulesTests
{
    private static SourceEntry Entry(long arrival, int fanout = 1, long first = 0)
    {
        var entry = new SourceEntry($"/src/f{arrival}", 10, new TransferId(arrival)) { FirstOrder = first };
        for (var i = 0; i < fanout; i++)
        {
            entry.Join(new TransferId(arrival * 100 + i), new TargetId(i + 1));
        }

        return entry;
    }

    private static ReadOption Read(SourceEntry entry, int priority = 0, bool allReady = true, int ready = 1) => new(entry, priority, allReady, ready);

    [Fact]
    public void Copy_first_wins_and_goes_in_the_order_it_was_asked()
    {
        var early = Read(Entry(1));
        var askedSecond = Read(Entry(5, first: 2), priority: -5);
        var askedFirst = Read(Entry(9, first: 1), priority: -5);

        Assert.True(PickRules.Beats(askedSecond, early));
        Assert.True(PickRules.Beats(askedFirst, askedSecond));
    }

    [Fact]
    public void Then_priority_then_more_disks_then_all_ready_then_arrival()
    {
        var older = Entry(1);
        var newer = Entry(2);

        Assert.True(PickRules.Beats(Read(newer, priority: 1), Read(older)));
        Assert.True(PickRules.Beats(Read(newer, allReady: true), Read(older, allReady: false)));
        Assert.True(PickRules.Beats(Read(newer, ready: 2), Read(older, ready: 1)));
        // Dos de los tres que lo esperan son más que uno solo, aunque al tercero haya que leérselo después.
        Assert.True(PickRules.Beats(Read(newer, allReady: false, ready: 2), Read(older, allReady: true, ready: 1)));
        Assert.False(PickRules.Beats(Read(older, allReady: true, ready: 1), Read(newer, allReady: false, ready: 2)));
        Assert.True(PickRules.Beats(Read(older), Read(newer)));
        Assert.False(PickRules.Beats(Read(older), Read(older)));
    }

    [Fact]
    public void Direct_copies_go_first_asked_then_to_more_disks_then_by_arrival()
    {
        List<SourceEntry> entries = [Entry(1), Entry(2, fanout: 2), Entry(3), Entry(4, first: 1)];

        entries.Sort(PickRules.CompareDirect);

        Assert.Equal([4L, 2L, 1L, 3L], entries.Select(e => e.First.Value));
    }
}
