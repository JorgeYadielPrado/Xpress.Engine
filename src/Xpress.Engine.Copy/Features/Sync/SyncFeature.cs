using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Jobs;
using Xpress.Engine.Copy.Features.Planning;
using Xpress.Engine.Copy.Features.Transfers;

namespace Xpress.Engine.Copy.Features.Sync;

/// <summary>
/// Diferencias, espejo y sincronizar: cuando le toca a la tirada, en cada destino primero
/// se mueve y se borra (<see cref="SyncRules"/>) y luego se encola lo que falte. Un destino que no se puede
/// tocar con seguridad (el origen no se vio entero, el alcance sería su raíz) no se toca en absoluto.
/// </summary>
internal sealed class SyncFeature(ITargetPlaces places, ITargetWork work)
{
    private readonly Dictionary<long, FilesPlanned> _running = [];
    private readonly HashSet<JobId> _cancelled = [];

    public void Register(Routes routes)
    {
        routes.Request<GetSyncViews, IReadOnlyList<SyncView>>((r, _) => Views(r.Targets));
        routes.Fact<SyncDue>(OnDue);
        routes.Command<TargetsSynced>(OnSynced);
        routes.Fact<JobCancelled>((f, turn) =>
        {
            _cancelled.Add(f.Job);
            foreach (var (scan, plan) in _running.Where(r => r.Value.Job == f.Job))
            {
                foreach (var target in plan.Sync!.Scopes.Keys)
                {
                    turn.Run(new StopSync(scan, target));
                }
            }
        });
        routes.Fact<TargetCancelled>((f, turn) =>
        {
            foreach (var (scan, _) in _running.Where(r => r.Value.Sync!.Scopes.ContainsKey(f.Target)))
            {
                turn.Run(new StopSync(scan, f.Target));
            }
        });
        routes.Fact<JobEnded>((f, _) => _cancelled.Remove(f.Id));
    }

    private List<SyncView> Views(IEnumerable<TargetId> targets) => [.. targets.Where(id => places.RootOf(id) is not null)
        .Select(id => new SyncView(id, places.RootOf(id)!, places.IsConnected(id), new HashSet<string>(work.GoingTo(id), Paths.Comparer)))];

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
            if (SyncRules.Refuses(order, view) is { } why)
            {
                turn.Publish(new TargetSynced(plan.Job, view.Root, new SyncOutcome(view.Target, [], [], [], why)));
            }
            else
            {
                requests.Add(SyncRules.RequestFor(order, view, plan.Files));
            }
        }
        _running[plan.Scan] = plan;
        turn.Run(new SyncTargets(plan.Scan, requests));
    }

    private void OnSynced(TargetsSynced synced, Turn turn)
    {
        if (!_running.Remove(synced.Scan, out var plan))
        {
            return;
        }

        var files = new List<PlannedFile>();
        foreach (var outcome in synced.Outcomes)
        {
            turn.Publish(new TargetSynced(plan.Job, places.RootOf(outcome.Target) ?? "", outcome));
            files.AddRange(SyncRules.Remaining(plan.Sync!.Mode, plan.Files.Where(f => f.Target == outcome.Target), outcome.Refused is not null, outcome.Moved));
        }
        turn.Publish(new PlanSynced(plan.Scan, files));
    }
}
