using Xpress.Engine.Copy.Next.Core;
using Xpress.Engine.Copy.Next.Features.Admission;
using Xpress.Engine.Copy.Next.Features.Changes;
using Xpress.Engine.Copy.Next.Features.Connection;
using Xpress.Engine.Copy.Next.Features.Inventory;
using Xpress.Engine.Copy.Next.Features.NoRoom;
using Xpress.Engine.Copy.Next.Features.Planning;
using Xpress.Engine.Copy.Next.Features.Session;
using Xpress.Engine.Copy.Next.Features.Targets;
using Xpress.Engine.Copy.Next.Features.Transfers;
using Xpress.Engine.Copy.Next.Features.WorkList;

namespace Xpress.Engine.Copy.Next.Features.AlreadyThere;

/// <summary>
/// Sabe qué ficheros de la sesión hay o van hacia cada destino, y decide con eso cada lote que va a entrar
/// (<see cref="AlreadyThereRules"/>). Lo que ya se entregó se vuelve a mirar en el disco solo si de ello depende algo. Es
/// la única que decide si algo «ya está», también cuando otro toca el destino.
/// </summary>
internal sealed class AlreadyThereFeature
{
    private readonly Dictionary<TargetId, TargetFiles> _targets = [];
    private readonly Dictionary<TargetId, string> _online = [];   // los conectados, con su raíz: en ellos se mira el disco
    private readonly Dictionary<long, FilesPlanned> _checking = [];
    private readonly HashSet<long> _stale = [];   // alguien empezó a tocar algo mientras se miraba

    public void Register(Routes routes)
    {
        routes.Fact<TargetRegistered>((f, _) =>
        {
            _targets[f.Id] = new TargetFiles();
            if (f.Online) _online[f.Id] = f.Root;
        });
        routes.Fact<TargetRetired>((f, _) =>
        {
            _targets.Remove(f.Id);
            _online.Remove(f.Id);
        });
        routes.Fact<TargetWentOffline>((f, _) => _online.Remove(f.Target));
        routes.Fact<TargetCameBack>((f, _) => _online[f.Target] = f.NewRoot);
        routes.Fact<SessionRenewed>((f, _) => _targets[f.Target] = new TargetFiles { Touched = _targets[f.Target].Touched });
        routes.Fact<TargetRestored>((f, _) =>
        {
            foreach (var file in f.Saved.Delivered.Where(d => d.LastWriteUtc is not null))
                _targets[f.Target].Put(new KnownFile(file.Path, file.Source, file.Length, file.LastWriteUtc!.Value, default, null, KnownState.Delivered));
        });
        routes.Fact<DeliveredChanged>((f, _) =>
        {
            if (!_targets.TryGetValue(f.Target, out var files)) return;
            foreach (var gone in f.Gone) files.Forget(gone.Path);
            files.Move(f.Moved);
        });
        routes.Fact<ChangeStarted>((f, _) =>
        {
            Known(f.Target)?.Touched.Begin(f.Items);
            _stale.UnionWith(_checking.Keys);
        });
        routes.Fact<ChangeEnded>((f, _) => Known(f.Target)?.Touched.End(f.Items));
        routes.Fact<FilesAdmitted>((f, _) =>
        {
            foreach (var file in f.Files.Where(x => x.Skip == ReasonCode.AlreadyThere))
                if (_targets.TryGetValue(file.Target, out var files))
                    files.Put(new KnownFile(file.Relative, file.Source.FullPath, file.Source.Length, file.Source.LastWriteUtc, f.Job, file.Source.Drop, KnownState.Delivered));
        });
        routes.Fact<TransfersQueued>((f, _) =>
        {
            foreach (var q in f.Transfers)
                if (_targets.TryGetValue(q.Transfer.TargetId, out var files))
                    files.Put(new KnownFile(q.Relative, q.Transfer.SourcePath, q.Transfer.Length, q.LastWriteUtc, q.Transfer.JobId, q.Drop, KnownState.Open, q.Transfer.Id));
        });
        routes.Fact<TransferEnded>(OnEnded);
        routes.Fact<SiftDue>((f, turn) => OnDue(f.Plan, turn));
        routes.Command<ThereChecked>((c, turn) =>
        {
            if (!_checking.Remove(c.Scan, out var plan)) return;
            if (_stale.Remove(c.Scan)) OnDue(plan, turn);
            else Sift(plan, (target, relative) => c.There.Contains((target, relative)), turn);
        });
        routes.Request<PreviewChecks, IReadOnlyList<ThereCheck>>((r, _) => AlreadyThereRules.Checks(r.Files, default, r.Policy, Known, r.Online));
        routes.Request<PreviewSift, IReadOnlyList<PlannedFile>>((r, _) => AlreadyThereRules.Sift(r.Files, default, r.Policy, Known, (t, p) => r.There.Contains((t, p)), []));
    }

    private TargetFiles? Known(TargetId target) => _targets.GetValueOrDefault(target);

    private void OnEnded(TransferEnded ended, Turn turn)
    {
        var info = ended.Transfer;
        if (Known(info.TargetId) is not { } files) return;
        var at = files.At(ended.Relative);
        if (ended.Ending is Ending.Failed or Ending.NoRoom)
        {
            // Sigue en la lista sin ir en camino. Lo que hubiera entregado en su ruta sigue ahí y manda.
            if (at?.Id == info.Id) files.Drop(ended.Relative, info.Id);
            if (files.At(ended.Relative) is null)
                files.Put(new KnownFile(ended.Relative, info.SourcePath, info.Length, ended.LastWriteUtc ?? default, info.JobId, null, KnownState.Outside, info.Id));
            return;
        }
        if (at is null || at.Id != info.Id || !ended.WasQueued) return;
        // El tamaño, el que se copió: un reintento pudo traer otra versión.
        if (ended.Ending == Ending.Completed) files.Put(at with { State = KnownState.Delivered, Length = info.Length, Before = null });
        else files.Drop(ended.Relative, info.Id);
    }

    private void OnDue(FilesPlanned plan, Turn turn)
    {
        IReadOnlyList<ThereCheck> checks = [.. AlreadyThereRules.Doubtful(plan.Files, Known, _online),
            .. plan.Policy is { } policy ? AlreadyThereRules.Checks(plan.Files, plan.Job, policy, Known, _online) : []];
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
        bool IsThere(TargetId target, string relative) => wasThere(target, relative) && Known(target)?.Touched.IsNow(relative) != true;
        var fresh = AlreadyThereRules.Recheck(plan.Files, Known, IsThere);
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
