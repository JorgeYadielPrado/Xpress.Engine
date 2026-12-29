using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Admission;
using Xpress.Engine.Copy.Features.Connection;
using Xpress.Engine.Copy.Features.Failures;
using Xpress.Engine.Copy.Features.Pipeline;
using Xpress.Engine.Copy.Features.Readers;
using Xpress.Engine.Copy.Features.Session;
using Xpress.Engine.Copy.Features.Watchdog;
using Xpress.Engine.Copy.Features.WorkList;

namespace Xpress.Engine.Copy.Features.Transfers;

/// <summary>
/// El ciclo de vida de cada fichero hacia cada destino: nace de la planificación, entra en cola y
/// termina de una sola forma (<see cref="TransferEnded"/>). No decide quién copia ni cuándo: eso es de
/// <c>Dispatch</c>, que reacciona a <see cref="TransfersQueued"/>.
/// </summary>
internal sealed class TransfersFeature(TargetRegistry targets)
{
    private readonly TransfersState _state = new();

    public void Register(Routes routes)
    {
        routes.Fact<FilesAdmitted>(OnAdmitted);
        routes.Fact<TargetCameBack>(OnCameBack);
        routes.Command<WriteFinished>((done, turn) => End(done.Id, Ending.Completed, null, null, turn));
        routes.Command<WriteFailed>(OnWriteFailed);
        routes.Command<WritePaused>(OnPaused);
        routes.Fact<TransferStarted>((f, _) =>
        {
            if (_state.Open.TryGetValue(f.Transfer.Id, out var open))
            {
                open.Stage = Stage.Running;   // si tenía un parcial, lo toma quien lo sigue
                open.IsSwitched = false;   // desde aquí se lee del que tenga ahora
            }
        });
        routes.Fact<TargetWentOffline>((f, turn) =>
        {
            // Se fue con el parcial: al volver, desde el principio.
            foreach (var open in _state.Open.Values.Where(t => t.Stage == Stage.Kept && t.Info.TargetId == f.Target))
            {
                open.Stage = Stage.Queued;
                turn.Run(new DropKept(open.Info.Id));
                turn.Publish(new TransferRequeued(open.Info));
            }
        });
        routes.Request<CancelTransfer, bool>((c, turn) => _state.Open.TryGetValue(c.Id, out var open) && !open.IsCancelled && Cancel([c.Id], turn) > 0);
        routes.Fact<WorkRemoved>((f, turn) => Cancel(f.Ids, turn));
        routes.Command<CancelTarget>((c, turn) =>
        {
            turn.Publish(new TargetCancelled(c.Target));
            _ = Cancel(_state.Open.Values.Where(t => t.Info.TargetId == c.Target).Select(t => t.Info.Id).ToList(), turn);
        });
        routes.Request<CancelVolume, int>((r, turn) => Cancel([.. ReadFrom(r.Volume).Select(t => t.Info.Id)], turn));
        routes.Request<SwitchSource, (int, long)>(OnSwitch);
        routes.Fact<CollectingReads>((f, _) =>
            f.Draft.Open.AddRange(ReadFrom(f.Draft.Volume).Select(t => new WantedFile(t.Info.SourcePath, t.Info.Length, t.LastWriteUtc))));
        routes.Command<CancelJob>((c, turn) =>
        {
            _state.CancelledJobs.Add(c.Job);
            turn.Publish(new JobCancelled(c.Job));
            _ = Cancel(_state.Open.Values.Where(t => t.Info.JobId == c.Job).Select(t => t.Info.Id).ToList(), turn);
        });
        routes.Request<GetOpen, IReadOnlyList<(string, string)>>((r, _) => [.. _state.Open.Values
            .Where(t => t.Info.TargetId == r.Target && !t.IsCancelled).Select(t => (t.Relative, t.Info.SourcePath))]);
        routes.Request<CloseTransfers, int>(OnClose);
        routes.Fact<TargetRestored>(OnRestored);
        routes.Fact<Collecting>((f, _) =>
        {
            foreach (var t in _state.Open.Values.Where(t => !t.IsCancelled).OrderBy(t => t.Info.Id.Value))
            {
                f.Draft.Of(t.Info.TargetId).Pending.Add(new SavedFile(t.Info.SourcePath, t.Relative, t.Info.Length, t.LastWriteUtc, t.Volume));
            }
        });
        routes.Fact<GaveUp>((f, turn) => End(f.Id, Ending.Failed, f.Code, f.Detail, turn));
        routes.Fact<RetryReady>((f, turn) =>
        {
            if (_state.Open.TryGetValue(f.Id, out var open) && !open.IsRunning)
            {
                turn.Run(new LookAtSource(f.Id, open.Info.SourcePath, open.Volume));
            }
        });
        routes.Command<SourceLooked>(OnSourceLooked);
        routes.Fact<TakingStock>((f, _) =>
        {
            foreach (var (id, open) in _state.Open)
            {
                f.Stock.Open.Add(new StockItem(id, open.Info.TargetId, open.IsRunning));
            }

            foreach (var parked in _state.Parked.Values)
            {
                f.Stock.Waits(parked.Transfer.Id);   // a que se corte el que ocupa su ruta
            }
        });
        routes.Fact<StuckFound>(OnStuck);
        routes.Fact<TargetHung>((f, turn) =>
        {
            foreach (var (id, open) in _state.Open.Where(o => o.Value.Info.TargetId == f.Target).ToList())
            {
                if (!open.IsRunning)
                {
                    End(id, Ending.Failed, ReasonCode.TargetHung, null, turn);
                }
                else if (open.CutFor(CutReason.Hung))
                {
                    turn.Run(new StopTransfer(id));
                }
            }
        });
        routes.Command<SourceIsNow>((c, turn) => Resize(c.Id, c.Length, turn));
    }

    private IEnumerable<OpenTransfer> ReadFrom(string volume) =>
        _state.Open.Values.Where(t => Paths.Comparer.Equals(t.Volume, volume) && !t.IsCancelled);

    private (int, long) OnSwitch(SwitchSource request, Turn turn)
    {
        // Lo que aún espera a que se corte otro no ha entrado en cola: nadie más lo conoce.
        var parked = _state.Parked.Values.Select(p => p.Transfer.Id).ToHashSet();
        var open = new List<SwitchedTransfer>();
        var (files, bytes) = (0, 0L);
        foreach (var one in ReadFrom(request.From).ToList())
        {
            var before = one.Info.SourcePath;
            if (!request.Files.TryGetValue(before, out var there))
            {
                continue;
            }

            one.Info = one.Info with { SourcePath = there.FullPath, LastWriteUtc = there.LastWriteUtc };
            (one.LastWriteUtc, one.Volume) = (there.LastWriteUtc, there.Volume);
            one.IsSwitched |= one.IsRunning;
            (files, bytes) = (files + 1, bytes + one.Info.Length);
            if (!parked.Contains(one.Info.Id))
            {
                open.Add(new SwitchedTransfer(one.Info, before, one.LastWriteUtc));
            }
        }
        turn.Publish(new SourceSwitched(request.From, request.To, request.Folders, request.Files, open));
        return (files, bytes);
    }

    private void OnAdmitted(FilesAdmitted plan, Turn turn)
    {
        var queued = new List<QueuedTransfer>(plan.Files.Count);
        var outside = new List<TransferEnded>();   // lo que no cabe va detrás de lo que sí (así se cortó)
        foreach (var file in plan.Files)
        {
            // A su raíz de ahora: si volvió en otra mientras se planificaba, lo planificado va a la nueva.
            var destination = targets.RootOf(file.Target) is { } root ? DevicePath.Join(root, file.Relative) : file.Destination;
            var info = new TransferInfo(_state.NextId(), plan.Job, file.Target, file.Source.FullPath, destination, file.Source.Length, file.Source.LastWriteUtc);
            if (_state.CancelledJobs.Contains(plan.Job))
            {
                turn.Publish(new TransferEnded(info, file.Relative, Ending.Cancelled, null, null, WasQueued: false));
                continue;
            }
            var work = targets.Find(file.Target)?.Work;
            var owner = work?.OwnerOf(file.Relative);
            var skip = file.Skip ?? (owner is not null && !file.Replace ? ReasonCode.AlreadyQueued : null);
            if (skip is { } code)
            {
                var ended = new TransferEnded(info, file.Relative, code == ReasonCode.NoRoom ? Ending.NoRoom : Ending.Skipped, code, file.At, WasQueued: false, file.Source.LastWriteUtc);
                if (code == ReasonCode.NoRoom)
                {
                    outside.Add(ended);
                }
                else
                {
                    turn.Publish(ended);
                }

                continue;
            }
            var next = new QueuedTransfer(info, file.Relative, file.Source.Volume, file.Source.LastWriteUtc, file.Source.Drop);
            var waits = owner is { } before && Displace(before, next, turn);
            _state.Open[info.Id] = new OpenTransfer(info, file.Relative, file.Source.LastWriteUtc, file.Source.Volume);
            work?.Takes(file.Relative, info.Id);
            if (!waits)
            {
                queued.Add(next);
            }
        }
        if (queued.Count > 0)
        {
            turn.Publish(new TransfersQueued(queued));
        }

        foreach (var ended in outside)
        {
            turn.Publish(ended);
        }

        turn.Publish(new FilesTaken(plan.Job, plan.Scan, plan.Last));
    }

    /// <summary>
    /// Otro fichero toma la ruta de <paramref name="owner"/>. Si solo esperaba, sale ya. Si se está copiando, se
    /// corta, y el nuevo entra en cola cuando su parcial ya se quitó: nunca van dos hacia la misma ruta. Contesta
    /// si el nuevo tiene que esperar.
    /// </summary>
    private bool Displace(TransferId owner, QueuedTransfer next, Turn turn)
    {
        if (_state.Open.TryGetValue(owner, out var open) && open.IsRunning)
        {
            if (open.CutFor(CutReason.Replaced))
            {
                turn.Run(new StopTransfer(owner));
            }

            _state.Parked[owner] = next;
            return true;
        }
        // Si él mismo esperaba a que se cortara otro, el nuevo hereda su sitio.
        var behind = _state.Parked.Where(p => p.Value.Transfer.Id == owner).Select(p => (TransferId?)p.Key).FirstOrDefault();
        End(owner, Ending.Skipped, ReasonCode.Replaced, null, turn);
        if (behind is { } running)
        {
            _state.Parked[running] = next;
        }

        return behind is not null;
    }

    /// <summary>Volvió en otra raíz: lo suyo abierto va a la nueva (nada de él se está copiando).</summary>
    private void OnCameBack(TargetCameBack back, Turn turn)
    {
        if (Paths.Comparer.Equals(back.OldRoot, back.NewRoot))
        {
            return;
        }

        foreach (var open in _state.Open.Values.Where(t => t.Info.TargetId == back.Target))
        {
            open.Info = open.Info with { DestinationPath = DevicePath.Moved(back.OldRoot, back.NewRoot, open.Info.DestinationPath) };
        }
    }

    /// <summary>
    /// Lo que un destino de una sesión guardada tenía: se cuenta como cuando pasó, y cada feature se queda con
    /// lo suyo. Va sin tirada (0): nadie lo espera ni se avisa otra vez.
    /// </summary>
    private void OnRestored(TargetRestored restored, Turn turn)
    {
        var saved = restored.Saved;
        foreach (var file in saved.Failed)
        {
            var info = InfoOf(file);
            turn.Publish(new GaveUp(info.Id, file.Code ?? ReasonCode.Other, null, Permanent: true));
            turn.Publish(new TransferEnded(info, file.Path, Ending.Failed, file.Code ?? ReasonCode.Other, null, WasQueued: false));
        }
        foreach (var file in saved.Delivered)
        {
            turn.Publish(new TransferEnded(InfoOf(file), file.Path, Ending.Completed, null, null, WasQueued: false, file.LastWriteUtc));
        }

        foreach (var file in saved.NoRoom)
        {
            turn.Publish(new TransferEnded(InfoOf(file), file.Path, Ending.NoRoom, ReasonCode.NoRoom, null, WasQueued: false));
        }

        TransferInfo InfoOf(SavedFile file) => new(_state.NextId(), default, restored.Target, file.Source, DevicePath.Join(targets.RootOf(restored.Target)!, file.Path), file.Length);
    }

    /// <summary>Su destino está parado y dejó paso. Si mientras tanto se canceló o la sustituyeron, su parcial sobra.</summary>
    private void OnPaused(WritePaused paused, Turn turn)
    {
        var id = paused.Id;
        if (!_state.Open.TryGetValue(id, out var open) || open.Cut != CutReason.None)
        {
            turn.Run(new DropKept(id, Report: true));
            return;
        }
        open.Stage = Stage.Kept;
        turn.Publish(new TransferRequeued(open.Info, paused.Upto));
    }

    private void OnWriteFailed(WriteFailed failed, Turn turn)
    {
        if (!_state.Open.TryGetValue(failed.Id, out var open))
        {
            return;
        }

        if (failed.Cancelled && failed.Code == ReasonCode.EngineClosed)
        {
            End(failed.Id, Ending.Cancelled, failed.Code, null, turn);
        }
        else if (EndIfUnwanted(open, turn))
        {
            return;   // la cancelaron o la sustituyeron mientras se copiaba: termina así, sin reintentos
        }
        else if (!failed.Cancelled)
        {
            open.Stage = Stage.Queued;
            var isSwitched = open.IsSwitched;
            open.IsSwitched = false;
            turn.Publish(new AttemptFailed(open.Info, failed.Code, failed.Detail, failed.Permanent, failed.Network, failed.Device, isSwitched));
        }
        else if (open.Cut == CutReason.Hung)
        {
            End(failed.Id, Ending.Failed, ReasonCode.TargetHung, null, turn);
        }
        else
        {
            Requeue(open, turn);   // la cortó una pausa
        }
    }

    /// <summary>Se corta y vuelve cuando conteste; si no hay quien conteste, vuelve ya (o termina, si es lo que esperaba).</summary>
    private void OnStuck(StuckFound stuck, Turn turn)
    {
        foreach (var id in stuck.Transfers)
        {
            if (!_state.Open.TryGetValue(id, out var open))
            {
                continue;
            }

            if (!stuck.Lost)
            {
                turn.Run(new StopTransfer(id));
            }
            else if (!EndIfUnwanted(open, turn))
            {
                Requeue(open, turn);
            }
        }
    }

    /// <summary>Si nadie la quiere ya (cancelada o sustituida), termina como tal.</summary>
    private bool EndIfUnwanted(OpenTransfer open, Turn turn)
    {
        switch (open.Cut)
        {
            case CutReason.Cancelled:
                End(open.Info.Id, Ending.Cancelled, null, null, turn);
                return true;
            case CutReason.Replaced:
                End(open.Info.Id, Ending.Skipped, ReasonCode.Replaced, null, turn);
                return true;
            default:
                return false;
        }
    }

    private static void Requeue(OpenTransfer open, Turn turn)
    {
        open.Stage = Stage.Queued;
        turn.Publish(new TransferRequeued(open.Info));
    }

    /// <summary>
    /// Lo que espera termina ya como cancelado. Lo que se está copiando se corta, y termina cuando su
    /// escritura contesta: después de quitar el parcial, nunca antes.
    /// </summary>
    private int Cancel(IReadOnlyList<TransferId> ids, Turn turn)
    {
        var cancelled = 0;
        foreach (var id in ids)
        {
            if (!_state.Open.TryGetValue(id, out var open))
            {
                continue;
            }

            cancelled++;
            if (open.Stage == Stage.Kept)
            {
                // Termina cuando su parcial se haya quitado, y hasta entonces no puede empezar.
                open.Stage = Stage.Queued;
                open.CutFor(CutReason.Cancelled);
                turn.Publish(new TransferWithdrawn(id));
                turn.Run(new DropKept(id, Report: true));
                continue;
            }
            if (!open.IsRunning && !open.IsCancelled)
            {
                End(id, Ending.Cancelled, null, null, turn);
                continue;
            }
            if (open.CutFor(CutReason.Cancelled))
            {
                turn.Run(new StopTransfer(id));
            }
        }
        return cancelled;
    }

    /// <summary>Vuelve a la cola con el tamaño que tiene ahora su origen; si ya no está, falla.</summary>
    private void OnSourceLooked(SourceLooked looked, Turn turn)
    {
        if (!_state.Open.TryGetValue(looked.Id, out var open) || open.IsRunning)
        {
            return;
        }

        // Se miró en el disco de antes y mientras se cambió: lo que diga ya no vale.
        if (looked.Path != open.Info.SourcePath)
        {
            turn.Run(new LookAtSource(looked.Id, open.Info.SourcePath, open.Volume));
            return;
        }

        if (looked.IsAway)
        {
            turn.Publish(new AttemptFailed(open.Info, ReasonCode.SourceUnavailable, null, Permanent: false, Network: true));   // esperará a que vuelva
            return;
        }
        if (looked.Length is not { } length)
        {
            End(looked.Id, Ending.Failed, ReasonCode.SourceMissing, null, turn);
            return;
        }
        Resize(looked.Id, length, turn);
        turn.Publish(new TransferRequeued(open.Info));
    }

    private void Resize(TransferId id, long length, Turn turn)
    {
        if (!_state.Open.TryGetValue(id, out var open) || open.Info.Length == length)
        {
            return;
        }

        var before = open.Info.Length;
        open.Info = open.Info with { Length = length, LastWriteUtc = null };   // cambió, y no se sabe cuándo
        turn.Publish(new TransferResized(open.Info, before));
    }

    private int OnClose(CloseTransfers command, Turn turn)
    {
        var open = _state.Open.Keys.ToList();
        foreach (var id in open)
        {
            End(id, Ending.Cancelled, ReasonCode.EngineClosed, null, turn);
        }

        return open.Count;
    }

    private void End(TransferId id, Ending ending, ReasonCode? code, string? detail, Turn turn)
    {
        if (!_state.Open.Remove(id, out var transfer))
        {
            return;   // ya terminó (p. ej. cancelada al cerrar)
        }
        // Su ruta puede ser ya de quien lo sustituye.
        targets.Find(transfer.Info.TargetId)?.Work.Leaves(transfer.Relative, id);
        if (transfer.Stage == Stage.Kept)
        {
            turn.Run(new DropKept(id));
        }

        var parked = _state.Parked.Where(p => p.Value.Transfer.Id == id).Select(p => (TransferId?)p.Key).FirstOrDefault();
        if (parked is { } running)
        {
            _state.Parked.Remove(running);
        }

        turn.Publish(new TransferEnded(transfer.Info, transfer.Relative, ending, code, detail, WasQueued: parked is null, transfer.LastWriteUtc));
        // Le toca a quien esperaba esta ruta, con la que tenga ahora (y el origen que tenga ahora).
        if (_state.Parked.Remove(id, out var next) && _state.Open.TryGetValue(next.Transfer.Id, out var open))
        {
            turn.Publish(new TransfersQueued([next with { Transfer = open.Info, LastWriteUtc = open.LastWriteUtc, Volume = open.Volume ?? next.Volume }]));
        }
    }
}
