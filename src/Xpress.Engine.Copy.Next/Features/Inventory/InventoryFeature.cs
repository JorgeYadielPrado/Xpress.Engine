using Xpress.Engine.Copy.Next.Core;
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
        routes.Fact<TransferEnded>(OnEnded);
        routes.Fact<SessionRenewed>((f, _) => _targets.Remove(f.Target));   // sesión nueva: lo entregado se olvida
        routes.Fact<TargetSynced>((f, turn) =>
        {
            if (!_targets.TryGetValue(f.Outcome.Target, out var inventory)) return;
            Tell(f.Outcome.Target, inventory.Report(f.Outcome.Deleted.Select(d => d.Path), f.Outcome.Moved), outside: false, turn);
        });
        routes.Fact<Collecting>((f, _) =>
        {
            foreach (var (id, inventory) in _targets) f.Draft.Of(id).Delivered = inventory.ToSave();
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
        var arrived = fact.Ending == Ending.Completed
            || (fact.Ending == Ending.Skipped && fact.Code == ReasonCode.AlreadyThere);
        if (arrived) Of(fact.Transfer.TargetId).Deliver(fact.Relative, fact.Transfer.Length, fact.Transfer.SourcePath, fact.LastWriteUtc);
    }

    private InventoryTotals OnGet(GetInventory request, Turn turn) =>
        _targets.TryGetValue(request.Target, out var inventory) ? new(inventory.Files, inventory.Bytes) : new(0, 0);

    private TargetInventory Of(TargetId target)
    {
        if (!_targets.TryGetValue(target, out var inventory)) _targets[target] = inventory = new TargetInventory();
        return inventory;
    }
}
