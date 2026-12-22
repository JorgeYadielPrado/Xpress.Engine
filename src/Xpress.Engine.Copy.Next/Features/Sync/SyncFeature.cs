using Xpress.Engine.Copy.Next.Core;
using Xpress.Engine.Copy.Next.Features.Connection;
using Xpress.Engine.Copy.Next.Features.Jobs;
using Xpress.Engine.Copy.Next.Features.Planning;
using Xpress.Engine.Copy.Next.Features.Targets;
using Xpress.Engine.Copy.Next.Features.Transfers;

namespace Xpress.Engine.Copy.Next.Features.Sync;

/// <summary>
/// Diferencias, espejo y sincronizar (plan §3.3, «Sync»): cuando le toca a la tirada, en cada destino primero
/// se mueve y se borra (<see cref="SyncRules"/>) y luego se encola lo que falte. Un destino que no se puede
/// tocar con seguridad (el origen no se vio entero, el alcance sería su raíz) no se toca en absoluto.
/// </summary>
internal sealed class SyncFeature
{
    private readonly Dictionary<TargetId, SyncTarget> _targets = [];
    private readonly Dictionary<long, FilesPlanned> _running = [];
    private readonly HashSet<JobId> _cancelled = [];

    public void Register(Routes routes)
    {
        routes.Fact<TargetRegistered>((f, _) => _targets[f.Id] = new SyncTarget(f.Root, f.Online));
        routes.Fact<TargetRetired>((f, _) => _targets.Remove(f.Id));
        routes.Fact<TargetWentOffline>((f, _) => On(f.Target, t => t.Online = false));
        routes.Fact<TargetCameBack>((f, _) => On(f.Target, t => (t.Root, t.Online) = (f.NewRoot, true)));
        routes.Fact<TransfersQueued>((f, _) =>
        {
            foreach (var queued in f.Transfers) On(queued.Transfer.TargetId, t => t.Open[queued.Transfer.Id] = queued.Relative);
        });
        routes.Fact<TransferEnded>((f, _) => On(f.Transfer.TargetId, t => t.Open.Remove(f.Transfer.Id)));
        routes.Request<GetSyncViews, IReadOnlyList<SyncView>>((r, _) => Views(r.Targets));
        routes.Fact<SyncDue>(OnDue);
        routes.Command<TargetsSynced>(OnSynced);
        routes.Fact<JobCancelled>((f, turn) =>
        {
            _cancelled.Add(f.Job);
            foreach (var (scan, plan) in _running) if (plan.Job == f.Job) turn.Run(new StopSync(scan));
        });
        routes.Fact<JobEnded>((f, _) => _cancelled.Remove(f.Id));
    }

    private void On(TargetId id, Action<SyncTarget> change)
    {
        if (_targets.TryGetValue(id, out var target)) change(target);
    }

    private List<SyncView> Views(IEnumerable<TargetId> targets) => [.. targets.Where(_targets.ContainsKey).Select(id => _targets[id].View(id))];

    private void OnDue(SyncDue due, Turn turn)
    {
        var plan = due.Plan;
        if (_cancelled.Contains(plan.Job))
        {
            turn.Publish(new PlanSynced(plan.Scan, plan.Files));   // cancelada antes de empezar: no se borra nada
            return;
        }
        var order = plan.Sync!;
        var requests = new List<SyncRequest>();
        foreach (var view in Views(order.Scopes.Keys))
        {
            if (SyncRules.Refuses(order, view) is { } why) turn.Publish(new TargetSynced(plan.Job, view.Root, new SyncOutcome(view.Target, [], [], [], why)));
            else requests.Add(SyncRules.RequestFor(order, view, plan.Files));
        }
        _running[plan.Scan] = plan;
        turn.Run(new SyncTargets(plan.Scan, requests));
    }

    private void OnSynced(TargetsSynced synced, Turn turn)
    {
        if (!_running.Remove(synced.Scan, out var plan)) return;
        var files = new List<PlannedFile>();
        foreach (var outcome in synced.Outcomes)
        {
            turn.Publish(new TargetSynced(plan.Job, _targets.GetValueOrDefault(outcome.Target)?.Root ?? "", outcome));
            files.AddRange(SyncRules.Remaining(plan.Sync!.Mode, plan.Files.Where(f => f.Target == outcome.Target), outcome.Refused is not null, outcome.Moved));
        }
        turn.Publish(new PlanSynced(plan.Scan, files));
    }
}
