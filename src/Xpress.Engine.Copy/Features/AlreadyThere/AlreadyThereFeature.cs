using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Changes;
using Xpress.Engine.Copy.Features.NoRoom;
using Xpress.Engine.Copy.Features.Planning;
using Xpress.Engine.Copy.Features.WorkList;

namespace Xpress.Engine.Copy.Features.AlreadyThere;

/// <summary>
/// Decide cada lote que va a entrar con lo que cada destino dice que tiene o espera (<see cref="AlreadyThereRules"/>). Lo que ya se entregó se vuelve a mirar en el disco solo si de ello depende algo. Es
/// la única que decide si algo «ya está», también cuando otro toca el destino.
/// </summary>
internal sealed class AlreadyThereFeature(ITargetPlaces places, ITargetContents contents)
{
    private readonly Dictionary<long, FilesPlanned> _checking = [];
    private readonly HashSet<long> _stale = [];   // alguien empezó a tocar algo mientras se miraba

    public void Register(Routes routes)
    {
        routes.Fact<ChangeStarted>((_, _) => _stale.UnionWith(_checking.Keys));
        routes.Fact<SiftDue>((f, turn) => OnDue(f.Plan, turn));
        routes.Command<ThereChecked>((c, turn) =>
        {
            if (!_checking.Remove(c.Scan, out var plan))
            {
                return;
            }

            if (_stale.Remove(c.Scan))
            {
                OnDue(plan, turn);
            }
            else
            {
                Sift(plan, (target, relative) => c.There.Contains((target, relative)), turn);
            }
        });
        routes.Request<PreviewChecks, IReadOnlyList<ThereCheck>>((r, _) => AlreadyThereRules.Checks(r.Files, default, r.Policy, Known, PlaceNow));
        routes.Request<PreviewSift, IReadOnlyList<PlannedFile>>((r, _) => AlreadyThereRules.Sift(r.Files, default, r.Policy, Known, (t, p) => r.There.Contains((t, p)), []));
    }

    /// <summary>Dónde se puede mirar su disco: solo si está.</summary>
    private string? PlaceNow(TargetId target) => places.IsConnected(target) ? places.RootOf(target) : null;

    private TargetContents? Known(TargetId target) => contents.ContentsOf(target);

    private void OnDue(FilesPlanned plan, Turn turn)
    {
        IReadOnlyList<ThereCheck> checks = [.. AlreadyThereRules.Doubtful(plan.Files, contents.TouchedOf, PlaceNow),
            .. plan.Policy is { } policy ? AlreadyThereRules.Checks(plan.Files, plan.Job, policy, Known, PlaceNow) : []];
        if (checks.Count == 0)
        {
            // Nada entregado de lo que dependa, o el disco no está: vale lo que dice la sesión.
            Sift(plan, (_, _) => true, turn);
            return;
        }
        _checking[plan.Scan] = plan;
        turn.Run(new CheckThere(plan.Scan, checks, plan.Policy?.Tolerance ?? TimeSpan.Zero));
    }

    private void Sift(FilesPlanned plan, Func<TargetId, string, bool> wasThere, Turn turn)
    {
        bool IsThere(TargetId target, string relative) => wasThere(target, relative) && contents.TouchedOf(target)?.IsNow(relative) != true;
        var fresh = AlreadyThereRules.Recheck(plan.Files, contents.TouchedOf, IsThere);
        if (plan.Policy is not { } policy)
        {
            turn.Publish(new PlanSifted(plan.Scan, fresh));   // va a rutas ya decididas: lo repetido no cuenta
            return;
        }
        var outdated = new List<(TargetId Target, TransferId Id)>();
        var files = AlreadyThereRules.Sift(fresh, plan.Job, policy, Known, IsThere, outdated);
        foreach (var group in outdated.GroupBy(o => o.Target))
        {
            List<TransferId> ids = [.. group.Select(o => o.Id).Distinct()];
            turn.Publish(new WorkRemoved(ids));
            turn.Publish(new NoRoomDropped(group.Key, ids));
        }
        turn.Publish(new PlanSifted(plan.Scan, files));
    }
}
