using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Connection;
using Xpress.Engine.Copy.Features.Inventory;
using Xpress.Engine.Copy.Features.Sync;
using Xpress.Engine.Copy.Features.Targets;
using Xpress.Engine.Copy.Features.Transfers;

namespace Xpress.Engine.Copy.Features.History;

/// <summary>
/// Anota lo que pasó con cada fichero. Solo mira: no cambia nada ni nadie depende de él.
/// </summary>
internal sealed class HistoryWorker(IHistorySink sink, TimeProvider time, Language language)
{
    private sealed record Card(string Root, Guid Session, IReadOnlyDictionary<string, string> Identity, IReadOnlyDictionary<string, string> Labels);

    private static readonly IReadOnlyDictionary<string, string> _none = new Dictionary<string, string>();

    private readonly Dictionary<TargetId, Card> _devices = [];
    private readonly Dictionary<TransferId, DateTimeOffset> _started = [];

    public void Register(Routes routes)
    {
        routes.Observe<TargetRegistered>(f => _devices[f.Id] = new Card(f.Root, f.Session, f.Identity?.Values ?? _none, _none));
        routes.Observe<TargetRetired>(f => _devices.Remove(f.Id));
        routes.Observe<TargetCameBack>(f => On(f.Target, d => d with { Root = f.NewRoot }));
        routes.Observe<SessionRenewed>(f => On(f.Target, d => d with { Session = f.Session }));
        routes.Observe<TargetLabeled>(f => On(f.Target, d => d with { Labels = f.Labels }));

        routes.Observe<TransferStarted>(f =>
        {
            if (f.From == 0)
            {
                _started[f.Transfer.Id] = time.GetUtcNow();
            }
        });
        routes.Observe<TransferEnded>(f =>
        {
            if (f.Ending == Ending.Completed)
            {
                return;   // lo cuenta FileDelivered, que sabe si es una recopia
            }

            _started.Remove(f.Transfer.Id);
            // Sin tirada, viene de una sesión guardada: ya se anotó cuando pasó.
            if (f.Ending != Ending.Failed || f.Transfer.JobId == default)
            {
                return;
            }

            var code = f.Code ?? ReasonCode.Other;
            Note(f.Transfer.TargetId, HistoryEvent.Failed, f.Relative, f.Transfer.SourcePath, f.Transfer.Length,
                e => e with { Reason = Texts.Reason(code, f.Detail, language.Current), Code = code });
        });
        routes.Observe<FileDelivered>(f =>
        {
            var took = _started.Remove(f.Transfer.Id, out var at) ? time.GetUtcNow() - at : TimeSpan.Zero;
            Note(f.Transfer.TargetId, HistoryEvent.Copied, f.Relative, f.Transfer.SourcePath, f.Transfer.Length,
                e => e with { IsRecopy = f.IsRecopy, Ms = Math.Max(0, (long)took.TotalMilliseconds) });
        });
        routes.Observe<TargetSynced>(f => Changed(f.Outcome.Target, f.Outcome.Deleted, f.Outcome.Moved, byOthers: false));
        routes.Observe<DeliveredChanged>(f =>
        {
            if (f.By != ChangedBy.Job)
            {
                Changed(f.Target, f.Gone, f.Moved, f.By == ChangedBy.Others);   // lo de una tirada ya lo contó ella
            }
        });
        routes.Observe<ChangedOutside>(f =>
        {
            Changed(f.Target, f.Gone, [], byOthers: true);
            foreach (var file in f.Arrived)
            {
                Note(f.Target, HistoryEvent.Copied, file.Path, "", file.Length, Because(ReasonCode.CopiedOutside));
            }
        });
    }

    private void On(TargetId id, Func<Card, Card> change)
    {
        if (_devices.TryGetValue(id, out var device))
        {
            _devices[id] = change(device);
        }
    }

    private void Changed(TargetId target, IReadOnlyList<SyncFile> gone, IReadOnlyList<SyncMove> moved, bool byOthers)
    {
        foreach (var file in gone)
        {
            Note(target, HistoryEvent.Deleted, file.Path, "", file.Length, byOthers ? Because(ReasonCode.DeletedOutside) : null);
        }

        foreach (var move in moved)
        {
            Note(target, HistoryEvent.Moved, move.To, move.From, move.Length);
        }
    }

    private Func<HistoryEntry, HistoryEntry> Because(ReasonCode code) => e => e with { Reason = Texts.Reason(code, null, language.Current), Code = code };

    private void Note(TargetId target, HistoryEvent what, string path, string source, long size, Func<HistoryEntry, HistoryEntry>? more = null)
    {
        if (!_devices.TryGetValue(target, out var device))
        {
            return;
        }

        var entry = new HistoryEntry(time.GetUtcNow(), what, device.Session, device.Root, device.Identity, device.Labels, path, source, size);
        sink.Write(more?.Invoke(entry) ?? entry);
    }
}
