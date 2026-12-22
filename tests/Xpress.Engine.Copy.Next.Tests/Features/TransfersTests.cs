using Xpress.Engine.Copy.Next.Features.Admission;
using System.Collections.Concurrent;
using Xpress.Engine.Copy.Next.Core;
using Xpress.Engine.Copy.Next.Features.Connection;
using Xpress.Engine.Copy.Next.Features.NoRoom;
using Xpress.Engine.Copy.Next.Features.Planning;
using Xpress.Engine.Copy.Next.Features.Targets;
using Xpress.Engine.Copy.Next.Features.Transfers;
using Xpress.Engine.Copy.Next.Tests.Core;
using Scanned = Xpress.Engine.Copy.Next.Features.Planning.SourceFile;

namespace Xpress.Engine.Copy.Next.Tests.Features;

/// <summary>El ciclo de vida de las transferencias, solo con el coordinador (sin disco).</summary>
public sealed class TransfersTests
{
    private sealed record Emit(IReadOnlyList<IFact> Facts) : IRequest<bool>;

    // Se planificó con la raíz vieja y el disco volvió en otra: ocupa su ruta de ahora, y nunca hay dos
    // transferencias hacia el mismo fichero.
    [Fact]
    public async Task What_was_planned_for_the_old_root_takes_its_place_in_the_new_one()
    {
        var target = new TargetId(1);
        var ended = new ConcurrentQueue<TransferEnded>();
        var queued = new ConcurrentQueue<string>();
        var routes = new Routes();
        new TransfersFeature().Register(routes);
        routes.Request<Emit, bool>((e, turn) =>
        {
            foreach (var fact in e.Facts) turn.Publish(fact);
            return true;
        });
        routes.Observe<TransferEnded>(ended.Enqueue);
        routes.Observe<TransfersQueued>(f => { foreach (var q in f.Transfers) queued.Enqueue(q.Transfer.DestinationPath); });
        routes.Effect<LookAtSource>(_ => { });
        routes.Effect<Xpress.Engine.Copy.Next.Features.Pipeline.StopTransfer>(_ => { });
        await using var rig = new Rig(routes, TimeProvider.System, (e, _) => throw e);
        FilesAdmitted Plan(string root) => new(new JobId(1),
            [new PlannedFile(target, new Scanned("/s/a", 1, default, "/s"), "a", Path.Combine(root, "a"), null)], 1, true);

        await rig.AskAsync(new Emit([
            new TargetRegistered(target, "/old", new TargetConfig()),
            new TargetCameBack(target, "/old", "/new", ReconnectHow.Marker),
            Plan("/old"),
            Plan("/new"),
        ]));
        await rig.AskAsync(new Emit([]));

        Assert.Equal([Path.Combine("/new", "a")], queued);
        Assert.Equal(ReasonCode.AlreadyQueued, Assert.Single(ended).Code);
    }
}
