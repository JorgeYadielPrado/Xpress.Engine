using Xpress.Engine.Copy.Next.Core;
using Xpress.Engine.Copy.Next.Features.Changes;
using Xpress.Engine.Copy.Next.Features.Connection;
using Xpress.Engine.Copy.Next.Features.Jobs;
using Xpress.Engine.Copy.Next.Features.Planning;
using Xpress.Engine.Copy.Next.Features.Progress;
using Xpress.Engine.Copy.Next.Features.Readers;
using Xpress.Engine.Copy.Next.Features.Session;
using Xpress.Engine.Copy.Next.Features.Targets;
using Xpress.Engine.Copy.Next.Features.Transfers;
using Xpress.Engine.Copy.Next.Features.WorkList;

namespace Xpress.Engine.Copy.Next.Features.NoRoom;

/// <summary>
/// «No caben» (plan §3.3): sabe el espacio de cada destino y corta en orden lo que no cabe de cada lote que entra
/// (<see cref="NoRoomRules"/>). Lo cortado espera en la lista de su destino, que no es un fallo, y vuelve a
/// planificarse a mano o solo, cuando cabe el primero.
/// </summary>
internal sealed class NoRoomFeature(EngineTimings timings, JobIds ids)
{
    private readonly Dictionary<TargetId, TargetSpace> _targets = [];
    private readonly HashSet<TargetId> _cut = [];
    private long _cutScan = -1;
    private int _entering;   // lotes planificados que aún no han entrado
    private bool _scheduled;

    public void Register(Routes routes)
    {
        routes.Fact<TargetRegistered>((f, turn) =>
        {
            var target = _targets[f.Id] = new TargetSpace(f.Root, f.Config.AutoRequeueNoRoom);
            if (f.Online) Look(f.Id, target, turn);
        });
        routes.Fact<PhotoTaken>((f, _) =>
        {
            foreach (var (id, target) in _targets) f.Draft.Of(id).Room = target.ToInfo();
        });
        routes.Fact<TargetRetired>((f, _) => _targets.Remove(f.Id));
        routes.Fact<TargetWentOffline>((f, _) => On(f.Target, t => t.Online = false));
        routes.Fact<TargetCameBack>((f, turn) => On(f.Target, t =>
        {
            t.Online = true;
            t.Root = f.NewRoot;
            Look(f.Target, t, turn);
        }));
        routes.Fact<SessionRenewed>((f, _) => On(f.Target, t => t.Clear()));

        routes.Fact<FilesPlanned>((_, _) => _entering++);
        routes.Fact<RoomWanted>(OnWanted);
        routes.Fact<CutDue>(OnCut);
        routes.Fact<ChangeEnded>((f, turn) => On(f.Target, t => Look(f.Target, t, turn)));        // pudo dejar sitio
        routes.Command<FreeMeasured>(OnMeasured);
        routes.Fact<FilesTaken>(OnTaken);
        routes.Command<MeasureDue>(OnDue);

        routes.Fact<TransfersQueued>((f, _) =>
        {
            foreach (var queued in f.Transfers) On(queued.Transfer.TargetId, t =>
            {
                t.Queued(queued.Transfer.Id, queued.Relative, queued.Transfer.Length);
                t.RemovePath(queued.Relative);   // ya va hacia ahí: deja de esperar sitio
            });
        });
        routes.Fact<TransferStarted>((f, _) => On(f.Transfer.TargetId, t => t.Started(f.Transfer.Id)));
        routes.Fact<AttemptFailed>((f, _) => On(f.Transfer.TargetId, t => t.Stopped(f.Transfer.Id)));
        routes.Fact<TransferRequeued>((f, _) => On(f.Transfer.TargetId, t =>
        {
            t.Stopped(f.Transfer.Id);
            t.Resized(f.Transfer.Id, f.Transfer.Length);
        }));
        routes.Fact<TransferEnded>(OnEnded);
        routes.Fact<WorkRemoved>((f, _) =>
        {
            foreach (var target in _targets.Values)
                foreach (var id in f.Ids) target.Remove(id);
        });

        routes.Fact<Collecting>((f, _) =>
        {
            foreach (var (id, target) in _targets) f.Draft.Of(id).NoRoom = target.ToSave();
        });
        routes.Fact<CollectingReads>((f, _) =>
            f.Draft.AddLater(_targets.Values.SelectMany(t => t.Entries).Select(e => new WantedFile(e.Source, e.Length, null))));
        routes.Fact<SourceSwitched>((f, _) =>
        {
            foreach (var entry in _targets.Values.SelectMany(t => t.Entries))
                if (f.Files.TryGetValue(entry.Source, out var there)) entry.Source = there.FullPath;
        });
        routes.Request<GetNoRoom, IReadOnlyList<NoRoomItem>>((r, _) => _targets.TryGetValue(r.Target, out var t)
            ? [.. t.Listed.Select(e => new NoRoomItem(e.Id, e.Relative, e.Source, e.Length))] : []);
        routes.Request<RequeueNoRoom, bool>((r, turn) => _targets.TryGetValue(r.Target, out var t) && Requeue(r.Target, t, r.Job, auto: false, turn));
        routes.Request<ClearNoRoom, int>(OnClear);
    }

    private void On(TargetId id, Action<TargetSpace> change)
    {
        if (_targets.TryGetValue(id, out var target)) change(target);
    }

    // ───────── lo que va a entrar ─────────

    private void OnWanted(RoomWanted wanted, Turn turn)
    {
        List<FreeLook> looks = [.. wanted.Targets.Where(id => _targets.TryGetValue(id, out var t) && t.Online)
            .Select(id => new FreeLook(id, _targets[id].Root, _targets[id].Epoch))];
        if (looks.Count == 0) turn.Publish(new RoomKnown(wanted.Ticket));
        else turn.Run(new MeasureFree(wanted.Ticket, looks));
    }

    private void OnMeasured(FreeMeasured measured, Turn turn)
    {
        foreach (var (look, bytes) in measured.Free) On(look.Target, t => t.Measured(bytes, look.Epoch));
        if (measured.Ticket is { } ticket) turn.Publish(new RoomKnown(ticket));
        foreach (var (look, _) in measured.Free) On(look.Target, t => AutoRequeue(look.Target, t, turn));
        Schedule(turn);
    }

    private void OnCut(CutDue due, Turn turn)
    {
        var plan = due.Plan;
        if (_cutScan != plan.Scan)
        {
            _cutScan = plan.Scan;
            _cut.Clear();
        }
        var files = NoRoomRules.Admit(plan.Files, id => _targets.GetValueOrDefault(id)?.Available,
            (id, relative) => _targets.TryGetValue(id, out var t) && t.IsOpen(relative), _cut);
        turn.Publish(new PlanCut(plan with { Files = files }));
        foreach (var group in files.Where(f => f.Skip == ReasonCode.NoRoom).GroupBy(f => f.Target))
            turn.Publish(new NoRoomCut(plan.Job, group.Key, group.Count(), group.Sum(f => f.Source.Length)));
    }

    private void OnTaken(FilesTaken taken, Turn turn)
    {
        _entering--;
        // Lo que se volvía a planificar y ni se encoló ni sigue sin caber (su origen ya no está): sale.
        if (taken.Last)
        {
            foreach (var (id, target) in _targets)
            {
                var left = target.HasEntries ? target.LeftBy(taken.Job) : [];
                if (left.Count == 0) continue;
                foreach (var entry in left) target.Remove(entry.Id);
                turn.Publish(new NoRoomDropped(id, [.. left.Select(e => e.Id)]));
            }
        }
        Schedule(turn);
    }

    private void OnEnded(TransferEnded ended, Turn turn) => On(ended.Transfer.TargetId, t =>
    {
        t.Closed(ended.Transfer.Id, written: ended.Ending == Ending.Completed);
        if (ended.Ending == Ending.NoRoom)
            t.Add(new NoRoomEntry(ended.Transfer.Id, ended.Relative, ended.Transfer.SourcePath, ended.Transfer.Length));
        else if (ended.IsAlreadyThere) t.RemovePath(ended.Relative);
        else if (ended.WasQueued && t.Idle) Look(ended.Transfer.TargetId, t, turn);   // sin trabajo: lo que diga el disco es exacto
    });

    // ───────── volver a planificar ─────────

    /// <summary>Se mira el espacio ya: es lo que se enseña, y puede haber sitio para lo que espera.</summary>
    private static void Look(TargetId id, TargetSpace target, Turn turn)
    {
        if (target.Online)
            turn.Run(new MeasureFree(null, [new FreeLook(id, target.Root, target.Epoch)]));
    }

    private void Schedule(Turn turn)
    {
        if (_scheduled || !_targets.Values.Any(t => t.Watched)) return;
        _scheduled = true;
        turn.After(timings.FreeSpaceInterval, new MeasureDue());
    }

    private void OnDue(MeasureDue due, Turn turn)
    {
        _scheduled = false;
        foreach (var (id, target) in _targets.Where(t => t.Value.Watched)) Look(id, target, turn);
        Schedule(turn);
    }

    /// <summary>
    /// Si ya cabe el primero, vuelve toda la lista: el plan la corta otra vez en orden. Si no, no se toca.
    /// Con algo aún por entrar, se espera: puede llevarse ese sitio.
    /// </summary>
    private void AutoRequeue(TargetId id, TargetSpace target, Turn turn)
    {
        if (!target.Auto || !target.Online || _entering > 0) return;
        if (target.Listed.FirstOrDefault() is { } first && target.Available is { } room && first.Length <= room)
            Requeue(id, target, ids.Next(), auto: true, turn);
    }

    private static bool Requeue(TargetId id, TargetSpace target, JobId job, bool auto, Turn turn)
    {
        List<NoRoomEntry> entries = [.. target.Listed];
        if (entries.Count == 0) return false;
        foreach (var entry in entries) entry.Requeuing = job;
        turn.Publish(new FixedToPlan(job, [id], [.. entries.Select(e => new FixedFile(e.Source, e.Relative))], new CopyOptions()));
        turn.Publish(new Requeued(job, id, entries.Count, entries.Sum(e => e.Length), auto));
        return true;
    }

    private int OnClear(ClearNoRoom request, Turn turn)
    {
        if (!_targets.TryGetValue(request.Target, out var target)) return 0;
        List<TransferId> ids = [.. target.Listed.Select(e => e.Id)];
        if (ids.Count == 0) return 0;
        foreach (var id in ids) target.Remove(id);
        turn.Publish(new NoRoomDropped(request.Target, ids));
        return ids.Count;
    }
}
