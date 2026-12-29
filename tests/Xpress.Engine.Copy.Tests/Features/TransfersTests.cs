using System.Collections.Concurrent;
using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Admission;
using Xpress.Engine.Copy.Features.Connection;
using Xpress.Engine.Copy.Features.Failures;
using Xpress.Engine.Copy.Features.Planning;
using Xpress.Engine.Copy.Features.Targets;
using Xpress.Engine.Copy.Features.Transfers;
using Xpress.Engine.Copy.Tests.Core;
using Scanned = Xpress.Engine.Copy.Features.Planning.SourceFile;
using Switched = Xpress.Engine.Copy.Features.Transfers.SourceSwitched;

namespace Xpress.Engine.Copy.Tests.Features;

/// <summary>El ciclo de vida de las transferencias, solo con el coordinador (sin disco).</summary>
public sealed class TransfersTests
{
    /// <summary>Un destino que está en esa raíz (el 1).</summary>
    private static TargetRegistry At(string root)
    {
        var targets = new TargetRegistry();
        targets.Add(Disks.At(root), new TargetConfig(), Guid.NewGuid());
        return targets;
    }

    /// <summary>Lo que se observa sale al cerrar el lote, y la respuesta a una pregunta sale antes: hay que esperarlo.</summary>
    private static async Task SeenAsync<T>(ConcurrentQueue<T> seen, int count)
    {
        var limit = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (seen.Count < count && DateTime.UtcNow < limit)
        {
            await Task.Delay(1, TestContext.Current.CancellationToken);
        }
    }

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
        new TransfersFeature(At("/new")).Register(routes);
        routes.Request<Emit, bool>((e, turn) =>
        {
            foreach (var fact in e.Facts)
            {
                turn.Publish(fact);
            }

            return true;
        });
        routes.Observe<TransferEnded>(ended.Enqueue);
        routes.Observe<TransfersQueued>(f => { foreach (var q in f.Transfers) { queued.Enqueue(q.Transfer.DestinationPath); } });
        routes.Effect<LookAtSource>(_ => { });
        routes.Effect<Xpress.Engine.Copy.Features.Pipeline.StopTransfer>(_ => { });
        await using var rig = new Rig(routes, TimeProvider.System, (e, _) => throw e);
        FilesAdmitted Plan(string root) => new(new JobId(1),
            [new PlannedFile(target, new Scanned("/s/a", 1, default, "/s"), "a", Path.Combine(root, "a"), null)], 1, true);

        await rig.AskAsync(new Emit([
            new TargetRegistered(target, "/old", new TargetConfig()),
            new TargetCameBack(target, "/old", "/new", ReconnectHow.Marker),
            Plan("/old"),
            Plan("/new"),
        ]));
        await SeenAsync(ended, 1);

        Assert.Equal([Path.Combine("/new", "a")], queued);
        Assert.Equal(ReasonCode.AlreadyQueued, Assert.Single(ended).Code);
    }

    // Uno sustituye a otro que se copia: espera a que se corte, y mientras, su origen cambia de disco. Nadie más lo
    // conoce aún, y cuando entra en cola lo hace con el origen nuevo.
    [Fact]
    public async Task What_waits_to_replace_another_enters_with_its_new_source()
    {
        var target = new TargetId(1);
        var queued = new ConcurrentQueue<QueuedTransfer>();
        var switched = new ConcurrentQueue<Switched>();
        var routes = new Routes();
        new TransfersFeature(At("/t")).Register(routes);
        routes.Request<Emit, bool>((e, turn) =>
        {
            foreach (var fact in e.Facts)
            {
                turn.Publish(fact);
            }

            return true;
        });
        routes.Observe<TransfersQueued>(f => { foreach (var q in f.Transfers) { queued.Enqueue(q); } });
        routes.Observe<Switched>(switched.Enqueue);
        routes.Effect<Xpress.Engine.Copy.Features.Pipeline.StopTransfer>(_ => { });
        await using var rig = new Rig(routes, TimeProvider.System, (e, _) => throw e);
        FilesAdmitted Plan(string source, bool replace) => new(new JobId(1),
            [new PlannedFile(target, new Scanned(source, 1, default, "/d"), "a", "/t/a", null, Replace: replace)], 1, true);

        await rig.AskAsync(new Emit([new TargetRegistered(target, "/t", new TargetConfig()), Plan("/d/1/a", false)]));
        await SeenAsync(queued, 1);
        var first = Assert.Single(queued).Transfer;
        await rig.AskAsync(new Emit([new TransferStarted(first), Plan("/d/2/a", true)]));
        var (files, _) = await rig.AskAsync(new SwitchSource("/d", "/g", new("/d", "/g"), new Dictionary<string, Scanned> { ["/d/2/a"] = new("/g/2/a", 1, default, "/g") }));
        rig.Post(new WriteFailed(first.Id, ReasonCode.Other, null, Cancelled: true));
        await SeenAsync(queued, 2);

        Assert.Equal(1, files);
        Assert.Empty(Assert.Single(switched).Open);
        Assert.Equal(("/g/2/a", "/g"), (queued.Last().Transfer.SourcePath, queued.Last().Volume));
    }

    // Su destino no contestaba, y contestó: el intento falla por lo suyo y se repite. Si luego una pausa lo corta, sigue; no «no contesta».
    [Fact]
    public async Task What_survives_a_hung_target_is_not_failed_by_a_later_pause()
    {
        var target = new TargetId(1);
        var (queued, requeued, ended) = (new ConcurrentQueue<TransferInfo>(), new ConcurrentQueue<TransferInfo>(), new ConcurrentQueue<TransferEnded>());
        var routes = new Routes();
        new TransfersFeature(At("/t")).Register(routes);
        routes.Request<Emit, bool>((e, turn) =>
        {
            foreach (var fact in e.Facts)
            {
                turn.Publish(fact);
            }

            return true;
        });
        routes.Observe<TransfersQueued>(f => { foreach (var q in f.Transfers) { queued.Enqueue(q.Transfer); } });
        routes.Observe<TransferRequeued>(f => requeued.Enqueue(f.Transfer));
        routes.Observe<TransferEnded>(ended.Enqueue);
        routes.Effect<Xpress.Engine.Copy.Features.Pipeline.StopTransfer>(_ => { });
        await using var rig = new Rig(routes, TimeProvider.System, (e, _) => throw e);

        await rig.AskAsync(new Emit([new TargetRegistered(target, "/t", new TargetConfig()),
            new FilesAdmitted(new JobId(1), [new PlannedFile(target, new Scanned("/d/a", 1, default, "/d"), "a", "/t/a", null)], 1, true)]));
        await SeenAsync(queued, 1);
        var one = Assert.Single(queued);
        await rig.AskAsync(new Emit([new TransferStarted(one), new TargetHung(target)]));
        rig.Post(new WriteFailed(one.Id, ReasonCode.Other, null, Cancelled: false));
        await rig.AskAsync(new Emit([new TransferStarted(one)]));
        rig.Post(new WriteFailed(one.Id, ReasonCode.Other, null, Cancelled: true));   // la pausa
        await rig.AskAsync(new Emit([]));
        await SeenAsync(requeued, 1);

        Assert.Empty(ended);
        Assert.Single(requeued);
    }

    // Antes de reintentarlo se mira su origen, y mientras se cambia de disco: que en el de antes ya no esté no lo da por perdido.
    [Fact]
    public async Task What_was_looked_at_in_the_old_disk_is_looked_at_again_in_the_new_one()
    {
        var target = new TargetId(1);
        var queued = new ConcurrentQueue<QueuedTransfer>();
        var requeued = new ConcurrentQueue<string>();
        var ended = new ConcurrentQueue<TransferEnded>();
        var looks = new ConcurrentQueue<LookAtSource>();
        var routes = new Routes();
        new TransfersFeature(At("/t")).Register(routes);
        routes.Request<Emit, bool>((e, turn) =>
        {
            foreach (var fact in e.Facts)
            {
                turn.Publish(fact);
            }

            return true;
        });
        routes.Observe<TransfersQueued>(f => { foreach (var q in f.Transfers) { queued.Enqueue(q); } });
        routes.Observe<TransferRequeued>(f => requeued.Enqueue(f.Transfer.SourcePath));
        routes.Observe<TransferEnded>(ended.Enqueue);
        routes.Effect<LookAtSource>(looks.Enqueue);
        await using var rig = new Rig(routes, TimeProvider.System, (e, _) => throw e);

        await rig.AskAsync(new Emit([new TargetRegistered(target, "/t", new TargetConfig()),
            new FilesAdmitted(new JobId(1), [new PlannedFile(target, new Scanned("/d/a", 1, default, "/d"), "a", "/t/a", null)], 1, true)]));
        await SeenAsync(queued, 1);
        var id = Assert.Single(queued).Transfer.Id;
        await rig.AskAsync(new Emit([new RetryReady(id)]));
        await SeenAsync(looks, 1);
        await rig.AskAsync(new SwitchSource("/d", "/g", new("/d", "/g"), new Dictionary<string, Scanned> { ["/d/a"] = new("/g/a", 1, default, "/g") }));
        rig.Post(new SourceLooked(id, "/d/a", Length: null));
        await SeenAsync(looks, 2);
        rig.Post(new SourceLooked(id, "/g/a", Length: 1));
        await SeenAsync(requeued, 1);

        Assert.Equal([("/d/a", "/d"), ("/g/a", "/g")], looks.Select(l => (l.Path, l.Volume!)));
        Assert.Equal(["/g/a"], requeued);
        Assert.Empty(ended);
    }
}
