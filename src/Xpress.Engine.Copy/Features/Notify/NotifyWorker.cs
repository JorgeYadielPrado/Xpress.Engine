using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Connection;
using Xpress.Engine.Copy.Features.Failures;
using Xpress.Engine.Copy.Features.Inventory;
using Xpress.Engine.Copy.Features.Jobs;
using Xpress.Engine.Copy.Features.Move;
using Xpress.Engine.Copy.Features.NoRoom;
using Xpress.Engine.Copy.Features.Pause;
using Xpress.Engine.Copy.Features.Planning;
using Xpress.Engine.Copy.Features.Progress;
using Xpress.Engine.Copy.Features.Readers;
using Xpress.Engine.Copy.Features.Retry;
using Xpress.Engine.Copy.Features.Sync;
using Xpress.Engine.Copy.Features.Targets;
using Xpress.Engine.Copy.Features.Transfers;
using Xpress.Engine.Copy.Features.Watchdog;

namespace Xpress.Engine.Copy.Features.Notify;

/// <summary>
/// Traduce los hechos a eventos para quien mira (la tirada y el motor), con sus textos en el idioma del
/// motor. Solo observa: corre al cerrar cada lote y no toca el estado de nadie.
/// </summary>
internal sealed class NotifyWorker(ITargetPlaces places, TimeProvider time, Language language, EventHub<CopyEvent> hub)
{
    private readonly Dictionary<JobId, JobSink> _sinks = [];

    public void Register(Routes routes)
    {
        routes.Command<WatchJob>((c, _) => _sinks[c.Job] = c.Sink);
        routes.Command<UnwatchJob>((c, _) => _sinks.Remove(c.Job));
        routes.Observe<TransferStarted>(f =>
        {
            if (f.From == 0)
            {
                Send(f.Transfer.JobId, new FileStarted(Now, f.Transfer));   // si no, solo sigue
            }
        });
        routes.Observe<TransferEnded>(f =>
        {
            // Lo que no cabe se avisa junto (FilesNoRoom): pueden ser miles. Lo de una sesión guardada (sin
            // tirada) ya se avisó cuando pasó.
            // Lo copiado lo dice FileDelivered, que sabe si es una recopia.
            if (f.Ending is not (Ending.NoRoom or Ending.Completed) && f.Transfer.JobId != default)
            {
                Send(f.Transfer.JobId, Map(f));
            }
        });
        routes.Observe<FileDelivered>(f => Send(f.Transfer.JobId, new FileCompleted(Now, f.Transfer, f.IsRecopy)));
        routes.Observe<WaitingForSource>(f => Send(f.Transfer.JobId,
            new FileRequeued(Now, f.Transfer, ReasonCode.SourceUnavailable, Texts.Reason(ReasonCode.SourceUnavailable, null, language.Current))));
        routes.Observe<WaitingForTurn>(f => Send(f.Transfer.JobId,
            new FileRequeued(Now, f.Transfer, ReasonCode.DeviceBusy, Texts.Reason(ReasonCode.DeviceBusy, null, language.Current))));
        // Lo cortado porque su destino se fue vuelve a la cola: se avisa por qué.
        routes.Observe<TransferRequeued>(f =>
        {
            if (!places.IsConnected(f.Transfer.TargetId))
            {
                Disconnected(f.Transfer);
            }
        });
        routes.Observe<TargetWentOffline>(f => hub.Publish(new TargetDisconnected(Now, f.Target, f.Root)));
        routes.Observe<TargetCameBack>(f => hub.Publish(new TargetReconnected(Now, f.Target, f.OldRoot, f.NewRoot, f.How)));
        routes.Observe<SourceGone>(f => Send(f.Job, new SourceRemoved(Now, f.Job, f.Path, f.Recycled)));
        routes.Observe<SourceStays>(f => Send(f.Job, new SourceKept(Now, f.Job, f.Path, f.Code, Texts.Reason(f.Code, f.Detail, language.Current))));
        routes.Observe<TargetSynced>(OnSynced);
        routes.Observe<DeliveredChanged>(f =>
        {
            if (f.By == ChangedBy.Job)
            {
                return;   // lo de una tirada lo cuenta ella, con lo que no era de la sesión
            }

            foreach (var m in f.Moved)
            {
                hub.Publish(new FileMoved(Now, default, f.Target, m.From, m.To, m.Length));
            }

            foreach (var d in f.Gone)
            {
                hub.Publish(new FileDeleted(Now, default, f.Target, d.Path, d.Length));
            }
        });
        routes.Observe<FailedBack>(f => Send(f.Job, new FailedRequeued(Now, f.Job, f.Target, f.Files, f.Auto)));
        routes.Observe<NoRoomCut>(f => Send(f.Job, new FilesNoRoom(Now, f.Job, f.Target, f.Files, f.Bytes)));
        routes.Observe<NoRoomLeftOut>(f => Send(f.Job, new FilesLeftOut(Now, f.Job, f.Target, f.Files, f.Bytes)));
        routes.Observe<Requeued>(f => Send(f.Job, new NoRoomRequeued(Now, f.Job, f.Target, f.Files, f.Bytes, f.Auto)));
        routes.Observe<SessionAdopted>(f => hub.Publish(new SessionFound(Now, f.Id, f.Session, f.MarkedAt)));
        routes.Observe<SessionRenewed>(f => hub.Publish(new SessionReset(Now, f.Target, f.Session)));
        routes.Observe<Ambiguous>(f => hub.Publish(new ReconnectAmbiguous(Now, f.NewTarget, f.Candidates)));
        routes.Observe<Duplicated>(f => hub.Publish(new DuplicateIdentity(Now, f.NewTarget, f.Existing)));
        routes.Observe<Retrying>(f => Send(f.Transfer.JobId,
            new FileRetrying(Now, f.Transfer, f.Attempt, f.Code, Texts.Reason(f.Code, f.Detail, language.Current))));
        routes.Observe<SourceSwitched>(f => hub.Publish(new ReaderSwitched(Now, f.From, f.To, f.Folders.From, f.Folders.To, f.Open.Count, f.Open.Sum(o => o.Transfer.Length))));
        routes.Observe<StuckFound>(f => hub.Publish(new EngineRecovered(Now, f.Target, f.Transfers.Count)));
        routes.Observe<SourceAway>(f =>
        {
            if (!f.Forgotten)
            {
                hub.Publish(new SourceAvailability(Now, f.Volume, f.IsAway));
            }
        });
        routes.Observe<PauseRanOut>(f => hub.Publish(new PauseExpired(Now, f.Target, f.Volume)));
        routes.Observe<TargetSlowed>(f => hub.Publish(new TargetSlow(Now, f.Target, f.IsSlow)));
        routes.Observe<HelperGaveUp>(f => hub.Publish(new HelperStopped(Now, f.Volume, f.Disk)));
        routes.Observe<PlanFinished>(OnPlanned);
        routes.Observe<JobEnded>(OnJobEnded);
    }

    private DateTimeOffset Now => time.GetUtcNow();

    private void Disconnected(TransferInfo transfer) => Send(transfer.JobId,
        new FileRequeued(Now, transfer, ReasonCode.TargetDisconnected, Texts.Reason(ReasonCode.TargetDisconnected, null, language.Current)));

    private CopyEvent Map(TransferEnded f) => f.Ending switch
    {
        Ending.Skipped => new FileSkipped(Now, f.Transfer, f.Code ?? ReasonCode.Other, Texts.Reason(f.Code ?? ReasonCode.Other, f.Detail, language.Current)),
        Ending.Failed => new FileFailed(Now, f.Transfer, f.Code ?? ReasonCode.Other, Texts.Reason(f.Code ?? ReasonCode.Other, f.Detail, language.Current)),
        _ => new FileCancelled(Now, f.Transfer),
    };

    private void OnSynced(TargetSynced f)
    {
        var target = f.Outcome.Target;
        foreach (var m in f.Outcome.Moved)
        {
            Send(f.Job, new FileMoved(Now, f.Job, target, m.From, m.To, m.Length));
        }

        foreach (var d in f.Outcome.Deleted)
        {
            Send(f.Job, new FileDeleted(Now, f.Job, target, d.Path, d.Length));
        }

        foreach (var x in f.Outcome.Failed)
        {
            Send(f.Job, new ItemFailed(Now, f.Job, x.Path, x.Code, Texts.Reason(x.Code, x.Detail, language.Current)));
        }

        if (f.Outcome.Refused is { } why)
        {
            Send(f.Job, new ItemFailed(Now, f.Job, f.Root, why, Texts.Reason(why, f.Outcome.Detail, language.Current)));
        }
    }

    private void OnPlanned(PlanFinished f)
    {
        foreach (var failure in f.Failures)
        {
            Send(f.JobId, new ItemFailed(Now, f.JobId, failure.Path, failure.Code, Texts.Reason(failure.Code, failure.Detail, language.Current)));
        }
    }

    private void OnJobEnded(JobEnded f)
    {
        Send(f.Id, new JobFinished(Now, f.Id, f.Result));
        if (_sinks.Remove(f.Id, out var sink))
        {
            sink.Finish(f.Result);
        }
    }

    private void Send(JobId job, CopyEvent e)
    {
        if (_sinks.TryGetValue(job, out var sink))
        {
            sink.Write(e);
        }

        hub.Publish(e);
    }
}
