using Xpress.Engine.Copy.Core;

namespace Xpress.Engine.Copy.Tests.Core;

/// <summary>La pausa interna: se espera a que el disco quede quieto, pero no para siempre, y se suelta una vez.</summary>
public sealed class MomentaryPauseTests
{
    private static readonly TargetId[] _both = [new(1), new(2)];

    private sealed class Asked(bool open = true) : IInbox
    {
        public List<ICommand> Commands { get; } = [];
        public bool Post(ICommand command)
        {
            Commands.Add(command);
            return open;
        }
        public Task<TResult> AskAsync<TResult>(IRequest<TResult> request) => throw new NotSupportedException();
    }

    [Fact]
    public async Task It_waits_until_nothing_is_written_and_lets_them_go_together()
    {
        var inbox = new Asked();
        var stopping = new MomentaryPause(inbox).StopAsync(_both);
        var stop = Assert.IsType<StopAMoment>(Assert.Single(inbox.Commands));
        Assert.Equal(_both, stop.Targets);
        Assert.False(stopping.IsCompleted);
        stop.Quiet();
        var stopped = await stopping;
        Assert.Single(inbox.Commands);
        stopped.Dispose();
        stopped.Dispose();
        Assert.Equal(_both, Assert.IsType<GoOn>(inbox.Commands[1]).Targets);
        Assert.Equal(2, inbox.Commands.Count);
    }

    [Fact]
    public async Task A_disk_that_does_not_answer_does_not_hold_it()
    {
        var (inbox, beats) = (new Asked(), 0);
        using (await new MomentaryPause(inbox).StopAsync(_both, () => beats++).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken))
        {
            Assert.True(beats > 5);   // quien vigila sabe que solo se espera
        }

        Assert.IsType<GoOn>(inbox.Commands[^1]);
    }

    [Fact]
    public async Task With_nobody_to_stop_or_the_engine_closed_it_does_nothing()
    {
        var (inbox, closed) = (new Asked(), new Asked(open: false));
        (await new MomentaryPause(inbox).StopAsync([])).Dispose();
        (await new MomentaryPause(closed).StopAsync(_both)).Dispose();
        Assert.Empty(inbox.Commands);
        Assert.Single(closed.Commands);
    }
}
