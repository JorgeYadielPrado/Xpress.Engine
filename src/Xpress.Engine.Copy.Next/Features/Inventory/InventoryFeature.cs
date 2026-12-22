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
        routes.Fact<TargetSynced>((f, _) =>
        {
            if (!_targets.TryGetValue(f.Outcome.Target, out var inventory)) return;
            foreach (var move in f.Outcome.Moved) inventory.Move(move.From, move.To);
            foreach (var file in f.Outcome.Deleted) inventory.Forget(file.Path);
        });
        routes.Fact<Collecting>((f, _) =>
        {
            foreach (var (id, inventory) in _targets) f.Draft.Of(id).Delivered = inventory.ToSave();
        });
        routes.Request<GetSources, IReadOnlyList<(string, string)>>((r, _) => _targets.TryGetValue(r.Target, out var i) ? [.. i.Sources()] : []);
        routes.Request<GetInventory, InventoryTotals>(OnGet);
        routes.Request<GetDelivered, IReadOnlyList<string>>((r, _) => _targets.TryGetValue(r.Target, out var i) ? i.Delivered() : []);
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
