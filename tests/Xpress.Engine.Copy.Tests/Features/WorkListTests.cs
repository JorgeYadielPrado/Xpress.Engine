using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Transfers;
using Xpress.Engine.Copy.Features.WorkList;
using Xpress.Engine.Copy.Tests.Core;

namespace Xpress.Engine.Copy.Tests.Features;

public sealed class WorkListTests
{
    private sealed record Emit(IReadOnlyList<IFact> Facts) : IRequest<bool>;

    // Cambió entre que se tiró y se copió: la lista enseña lo que mide ahora.
    [Fact]
    public async Task A_file_that_changed_shows_its_size_of_now()
    {
        var target = new TargetId(1);
        var routes = new Routes();
        new WorkListFeature(new TargetRegistry()).Register(routes);
        routes.Request<Emit, bool>((e, turn) =>
        {
            foreach (var fact in e.Facts)
            {
                turn.Publish(fact);
            }

            return true;
        });
        await using var rig = new Rig(routes, TimeProvider.System, (e, _) => throw e);
        var info = new TransferInfo(new TransferId(1), new JobId(1), target, "/d/a", "/t/a", 10);

        await rig.AskAsync(new Emit([new TransfersQueued([new QueuedTransfer(info, "a", "/d", default, "/d")]), new TransferResized(info with { Length = 25 }, 10)]));

        Assert.Equal(25, Assert.Single(await rig.AskAsync(new GetWork(target))).Length);
    }
}
