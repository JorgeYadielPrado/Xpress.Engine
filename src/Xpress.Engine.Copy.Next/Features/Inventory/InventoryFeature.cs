using Xpress.Engine.Copy.Next.Core;
using Xpress.Engine.Copy.Next.Features.Progress;
using Xpress.Engine.Copy.Next.Features.Session;
using Xpress.Engine.Copy.Next.Features.Sync;
using Xpress.Engine.Copy.Next.Features.Targets;
using Xpress.Engine.Copy.Next.Features.Transfers;

namespace Xpress.Engine.Copy.Next.Features.Inventory;

/// <summary>
/// Dueño único de «qué hay en cada destino». Escucha cómo terminan las transferencias; nadie más
/// toca estos contadores.
/// </summary>
internal sealed class InventoryFeature
{
    private readonly Dictionary<TargetId, TargetInventory> _targets = [];

    public void Register(Routes routes)
    {
        routes.Fact<TransfersQueued>((f, _) =>
        {
            foreach (var queued in f.Transfers) Of(queued.Transfer.TargetId).Expect(queued.Relative, queued.Transfer.Id, queued.Transfer.Length);
        });
        routes.Fact<TransferEnded>(OnEnded);
        routes.Fact<PhotoTaken>((f, _) =>
        {
            foreach (var (id, inventory) in _targets) f.Draft.Of(id).Files = inventory.Counts;
        });
        routes.Fact<SessionRenewed>((f, _) => _targets.Remove(f.Target));   // sesión nueva: lo entregado se olvida
        routes.Fact<TargetSynced>((f, turn) =>
        {
            if (!_targets.TryGetValue(f.Outcome.Target, out var inventory)) return;
            Tell(f.Outcome.Target, inventory.Report(f.Outcome.Deleted.Select(d => d.Path), f.Outcome.Moved), outside: false, turn);
        });
        routes.Fact<TargetRestored>((f, _) =>
        {
            foreach (var path in f.Saved.CopiedAndGone ?? []) Of(f.Target).FirstCopy(path);
        });
        routes.Fact<Collecting>((f, _) =>
        {
            foreach (var (id, inventory) in _targets) (f.Draft.Of(id).Delivered, f.Draft.Of(id).CopiedAndGone) = (inventory.ToSave(), inventory.CopiedAndGone());
        });
        routes.Request<GetSources, IReadOnlyList<(string, string)>>((r, _) => _targets.TryGetValue(r.Target, out var i) ? [.. i.Sources()] : []);
        routes.Request<GetPresent, IReadOnlyList<Present>>((r, _) => _targets.TryGetValue(r.Target, out var i) ? i.At(r.Items) : []);
        routes.Request<ReportDisk, InventoryTotals>((r, turn) =>
        {
            if (!_targets.TryGetValue(r.Target, out var inventory)) return new(0, 0);
            Tell(r.Target, inventory.Report(r.Gone, r.Moved), outside: true, turn);
            return new(inventory.Files, inventory.Bytes);
        });
        routes.Request<GetInventory, InventoryTotals>(OnGet);
        routes.Request<GetDelivered, IReadOnlyList<string>>((r, _) => _targets.TryGetValue(r.Target, out var i) ? i.Delivered() : []);
    }

    private static void Tell(TargetId target, (IReadOnlyList<SyncFile> Gone, IReadOnlyList<SyncMove> Moved) changed, bool outside, Turn turn)
    {
        if (changed.Gone.Count + changed.Moved.Count > 0) turn.Publish(new DeliveredChanged(target, changed.Gone, changed.Moved, outside));
    }

    private void OnEnded(TransferEnded fact, Turn turn)
    {
        var inventory = Of(fact.Transfer.TargetId);
        if (!fact.IsOnTarget)
        {
            inventory.Settle(fact.Relative, fact.Transfer.Id);
            return;
        }
        inventory.Deliver(fact.Relative, fact.Transfer.Length, fact.Transfer.SourcePath, fact.LastWriteUtc);
        inventory.Settle(fact.Relative, fact.Transfer.Id);
        if (fact.Ending != Ending.Completed) return;
        var first = inventory.FirstCopy(fact.Relative);
        // Sin tirada, viene de una sesión guardada: ya se entregó entonces.
        if (fact.Transfer.JobId != default) turn.Publish(new FileDelivered(fact.Transfer, fact.Relative, IsRecopy: !first));
    }

    private InventoryTotals OnGet(GetInventory request, Turn turn) =>
        _targets.TryGetValue(request.Target, out var inventory) ? new(inventory.Files, inventory.Bytes) : new(0, 0);

    private TargetInventory Of(TargetId target)
    {
        if (!_targets.TryGetValue(target, out var inventory)) _targets[target] = inventory = new TargetInventory();
        return inventory;
    }
}
