using Xpress.Engine.Copy.Next.Core;
using Xpress.Engine.Copy.Next.Features.Changes;
using Xpress.Engine.Copy.Next.Features.Connection;
using Xpress.Engine.Copy.Next.Features.Failures;
using Xpress.Engine.Copy.Next.Features.Jobs;
using Xpress.Engine.Copy.Next.Features.Planning;
using Xpress.Engine.Copy.Next.Features.Session;
using Xpress.Engine.Copy.Next.Features.AlreadyThere;
using Xpress.Engine.Copy.Next.Features.Sync;
using Xpress.Engine.Copy.Next.Features.Targets;
using Xpress.Engine.Copy.Next.Features.Transfers;
using Xpress.Engine.Copy.Next.Features.WorkList;

namespace Xpress.Engine.Copy.Next.Features.NoRoom;

/// <summary>
/// «No caben» (plan §3.3): cada lote planificado pasa por aquí antes de encolarse. Se mide el espacio de
/// sus destinos y se corta en orden lo que no cabe (<see cref="NoRoomRules"/>), que espera en la lista de
/// cada destino: no es un fallo. Los lotes se admiten de uno en uno y en su orden, con lo anterior ya
/// contado. Lo que espera vuelve a planificarse a mano o solo, cuando cabe el primero.
/// </summary>
internal sealed class NoRoomFeature(EngineTimings timings, JobIds ids)
{
    private readonly Dictionary<TargetId, TargetSpace> _targets = [];
    private readonly Queue<HeldPlan> _held = [];
    private readonly Dictionary<long, HeldPlan> _measuring = [];
    private readonly HashSet<TargetId> _cut = [];
    private long _cutScan = -1;
    private JobId? _admitting;
    private long _lastTicket;
    private bool _scheduled;

    public void Register(Routes routes)
    {
        routes.Fact<TargetRegistered>((f, _) => _targets[f.Id] = new TargetSpace(f.Root, f.Config.AutoRequeueNoRoom));
        routes.Fact<TargetRetired>((f, _) => _targets.Remove(f.Id));
        routes.Fact<TargetWentOffline>((f, _) => On(f.Target, t => t.Online = false));
        routes.Fact<TargetCameBack>((f, turn) => On(f.Target, t =>
        {
            t.Online = true;
            t.Root = f.NewRoot;
            Look(f.Target, t, turn);
        }));
        routes.Fact<SessionRenewed>((f, _) => On(f.Target, t => t.Clear()));

        routes.Fact<FilesPlanned>(OnPlanned);
        routes.Fact<PlanSynced>(OnSynced);
        routes.Fact<ChangeEnded>((f, turn) => On(f.Target, t => Look(f.Target, t, turn)));        // pudo dejar sitio
        routes.Fact<PlanSifted>((f, turn) =>
        {
            if (!_held.TryPeek(out var held) || held.Plan.Scan != f.Scan || !held.Sifting) return;
            held.Plan = held.Plan with { Files = f.Files };
            held.Sifted = true;
            AdmitNext(turn);
        });
        routes.Request<GetSyncViews, IReadOnlyList<SyncView>>((r, _) => Views(r.Targets));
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
        routes.Request<GetNoRoom, IReadOnlyList<NoRoomItem>>((r, _) => _targets.TryGetValue(r.Target, out var t)
            ? [.. t.Listed.Select(e => new NoRoomItem(e.Id, e.Relative, e.Source, e.Length))] : []);
        routes.Request<RequeueNoRoom, bool>((r, turn) => _targets.TryGetValue(r.Target, out var t) && Requeue(r.Target, t, r.Job, auto: false, turn));
        routes.Request<ClearNoRoom, int>(OnClear);
    }

    private void On(TargetId id, Action<TargetSpace> change)
    {
        if (_targets.TryGetValue(id, out var target)) change(target);
    }

    // ───────── admitir lo planificado ─────────

    private void OnPlanned(FilesPlanned plan, Turn turn)
    {
        var held = new HeldPlan(plan);
        _held.Enqueue(held);
        if (plan.Sync is null) Measure(held, turn);   // si no, se mide después de borrar
        AdmitNext(turn);
    }

    private void Measure(HeldPlan held, Turn turn)
    {
        List<FreeLook> looks = [.. held.Plan.Files.Where(f => f.Skip is null).Select(f => f.Target).Distinct()
            .Where(id => _targets.TryGetValue(id, out var t) && t.Online)
            .Select(id => new FreeLook(id, _targets[id].Root, _targets[id].Epoch))];
        if (looks.Count == 0)
        {
            held.Measured = true;
            return;
        }
        _measuring[++_lastTicket] = held;
        turn.Run(new MeasureFree(_lastTicket, looks));
    }

    /// <summary>En los destinos de una tirada ya se borró y se movió: queda lo que falta por copiar.</summary>
    private void OnSynced(PlanSynced synced, Turn turn)
    {
        if (!_held.TryPeek(out var held) || held.Plan.Scan != synced.Scan) return;
        held.Plan = held.Plan with { Files = synced.Files };
        Measure(held, turn);
        AdmitNext(turn);
    }

    private IReadOnlyList<SyncView> Views(IEnumerable<TargetId> targets) => [.. targets.Where(_targets.ContainsKey)
        .Select(id => new SyncView(id, _targets[id].Root, _targets[id].Online, _targets[id].OpenPaths()))];

    private void OnMeasured(FreeMeasured measured, Turn turn)
    {
        foreach (var (look, bytes) in measured.Free) On(look.Target, t => t.Measured(bytes, look.Epoch));
        if (measured.Ticket is { } ticket && _measuring.Remove(ticket, out var held)) held.Measured = true;
        AdmitNext(turn);
        foreach (var (look, _) in measured.Free) On(look.Target, t => AutoRequeue(look.Target, t, turn));
        Schedule(turn);
    }

    /// <summary>El siguiente lote, si ya se midió y el anterior ya está contado.</summary>
    private void AdmitNext(Turn turn)
    {
        if (_admitting is not null || !_held.TryPeek(out var held)) return;
        if (held is { Plan.Sync: { } sync, Syncing: false })
        {
            held.Syncing = true;   // le toca: todo lo de antes ya está contado, y lo de después espera
            turn.Publish(new SyncDue(held.Plan, Views(sync.Scopes.Keys)));
        }
        if (!held.Measured) return;
        if (!held.Sifting)
        {
            held.Sifting = true;
            turn.Publish(new SiftDue(held.Plan, _targets.Where(t => t.Value.Online).ToDictionary(t => t.Key, t => t.Value.Root)));
        }
        if (!held.Sifted) return;
        _held.Dequeue();
        var plan = held.Plan;
        _admitting = plan.Job;
        if (_cutScan != plan.Scan)
        {
            _cutScan = plan.Scan;
            _cut.Clear();
        }
        var files = NoRoomRules.Admit(plan.Files, id => _targets.GetValueOrDefault(id)?.Available,
            (id, relative) => _targets.TryGetValue(id, out var t) && t.IsOpen(relative), _cut);
        turn.Publish(new FilesAdmitted(plan.Job, files, plan.Scan, plan.Last));
        foreach (var group in files.Where(f => f.Skip == ReasonCode.NoRoom).GroupBy(f => f.Target))
            turn.Publish(new NoRoomCut(plan.Job, group.Key, group.Count(), group.Sum(f => f.Source.Length)));
    }

    private void OnTaken(FilesTaken taken, Turn turn)
    {
        var job = _admitting;
        _admitting = null;
        // Lo que se volvía a planificar y ni se encoló ni sigue sin caber (su origen ya no está): sale.
        if (taken.Last && job is { } done)
        {
            foreach (var (id, target) in _targets)
            {
                var left = target.HasEntries ? target.LeftBy(done) : [];
                if (left.Count == 0) continue;
                foreach (var entry in left) target.Remove(entry.Id);
                turn.Publish(new NoRoomDropped(id, [.. left.Select(e => e.Id)]));
            }
        }
        AdmitNext(turn);
        Schedule(turn);
    }

    private void OnEnded(TransferEnded ended, Turn turn) => On(ended.Transfer.TargetId, t =>
    {
        t.Closed(ended.Transfer.Id, written: ended.Ending == Ending.Completed);
        if (ended.Ending == Ending.NoRoom)
            t.Add(new NoRoomEntry(ended.Transfer.Id, ended.Relative, ended.Transfer.SourcePath, ended.Transfer.Length));
        else if (ended.Ending == Ending.Skipped && ended.Code == ReasonCode.AlreadyThere) t.RemovePath(ended.Relative);
        else if (ended.WasQueued && t.Idle) Look(ended.Transfer.TargetId, t, turn);   // sin trabajo: lo que diga el disco es exacto
    });

    // ───────── volver a planificar ─────────

    /// <summary>Hay algo esperando sitio que entra solo: se mira ya si lo hay.</summary>
    private static void Look(TargetId id, TargetSpace target, Turn turn)
    {
        if (target is { Auto: true, Online: true, HasEntries: true })
            turn.Run(new MeasureFree(null, [new FreeLook(id, target.Root, target.Epoch)]));
    }

    private void Schedule(Turn turn)
    {
        if (_scheduled || !_targets.Values.Any(t => t is { Auto: true, Online: true, HasEntries: true })) return;
        _scheduled = true;
        turn.After(timings.FreeSpaceInterval, new MeasureDue());
    }

    private void OnDue(MeasureDue due, Turn turn)
    {
        _scheduled = false;
        foreach (var (id, target) in _targets) Look(id, target, turn);
    }

    /// <summary>
    /// Si ya cabe el primero, vuelve toda la lista: el plan la corta otra vez en orden. Si no, no se toca.
    /// Con algo aún por admitir, se espera: puede llevarse ese sitio.
    /// </summary>
    private void AutoRequeue(TargetId id, TargetSpace target, Turn turn)
    {
        if (!target.Auto || !target.Online || _admitting is not null || _held.Count > 0) return;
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
