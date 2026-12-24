using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Inventory;
using Xpress.Engine.Copy.Features.Jobs;
using Xpress.Engine.Copy.Features.Pause;
using Xpress.Engine.Copy.Features.Targets;
using Xpress.Engine.Copy.Features.Transfers;
using Xpress.Engine.Copy.Features.Watchdog;

namespace Xpress.Engine.Copy.Features.Progress;

/// <summary>
/// Lo que se ve avanzar: la velocidad de cada destino, su tiempo de trabajo y lo que tiene en
/// curso. Y pide la foto del motor, en la que cada feature pone lo suyo. Nadie depende de ella.
/// </summary>
internal sealed class ProgressFeature(IWriteCounts written, TimeSpan slowAfter)
{
    internal static readonly TimeSpan SampleEvery = TimeSpan.FromMilliseconds(500);

    private readonly Dictionary<TargetId, TargetProgress> _targets = [];
    private bool _sampling;

    public void Register(Routes routes)
    {
        routes.Fact<TargetRegistered>((f, _) => _targets[f.Id] = new TargetProgress());
        routes.Fact<TargetRetired>((f, _) => _targets.Remove(f.Id));
        routes.Fact<SessionRenewed>((f, _) =>
        {
            if (_targets.TryGetValue(f.Target, out var target))
            {
                target.Restart();
            }
        });
        routes.Fact<TargetGatesChanged>((f, turn) =>
        {
            foreach (var gate in f.Gates)
            {
                Change(gate.Target, turn, t => (t.CanStart, t.IsHalted) = (gate.CanStart, gate.Halted));
            }
        });
        routes.Fact<TransfersQueued>((f, turn) =>
        {
            foreach (var group in f.Transfers.GroupBy(q => q.Transfer.TargetId))
            {
                Change(group.Key, turn, t =>
                {
                    t.Open += group.Count();
                    t.Endings = t.Endings with { CancelledNow = 0 };   // algo nuevo que hacer: lo cancelado ya no pesa
                });
            }

            if (_sampling)
            {
                return;
            }

            _sampling = true;
            turn.After(SampleEvery, new SampleSpeed());
        });
        routes.Fact<TransferStarted>((f, turn) => Change(f.Transfer.TargetId, turn, t => t.Running[f.Transfer.Id] = f.Transfer));
        routes.Fact<TransferResized>((f, _) =>
        {
            if (_targets.TryGetValue(f.Transfer.TargetId, out var target) && target.Running.ContainsKey(f.Transfer.Id))
            {
                target.Running[f.Transfer.Id] = f.Transfer;
            }
        });
        routes.Fact<AttemptFailed>((f, turn) => Stop(f.Transfer, turn));
        routes.Fact<TransferRequeued>((f, turn) =>
        {
            if (f.From == 0)
            {
                Stop(f.Transfer, turn);   // si no, sigue a medias: lo que se ve no retrocede
            }
        });
        routes.Fact<TransferEnded>(OnEnded);
        routes.Fact<FileDelivered>((f, turn) =>
        {
            if (f.IsRecopy)
            {
                Change(f.Transfer.TargetId, turn, t => t.Endings = t.Endings with { Recopied = t.Endings.Recopied + 1 });
            }
        });
        routes.Command<SampleSpeed>((_, turn) =>
        {
            foreach (var (id, target) in _targets)
            {
                Pass(id, turn);
                var slow = written.AskedAt(id) is { } asked && turn.Now - asked >= slowAfter;
                if (slow == target.IsSlow)
                {
                    continue;
                }

                target.IsSlow = slow;
                turn.Publish(new TargetSlowed(id, slow));
            }
            turn.Publish(new SpeedSampled());
            _sampling = _targets.Values.Any(t => t.Open > 0 || t.IsSlow);
            if (_sampling)
            {
                turn.After(SampleEvery, new SampleSpeed());
            }
        });
        routes.Request<TakePhoto, PhotoDraft>((_, turn) =>
        {
            var draft = new PhotoDraft();
            turn.Publish(new PhotoTaken(draft));
            return draft;
        });
        routes.Fact<TakingStock>((f, _) =>
        {
            foreach (var (id, target) in _targets)
            {
                f.Stock.Targets[id] = (written.Of(id), target.IsHalted || written.AskedAt(id) is not null);
            }
        });
        routes.Fact<JobPhotoTaken>((f, _) =>
            f.Draft.Writing = _targets.Values.SelectMany(t => t.Running.Values).Where(r => r.JobId == f.Id).Sum(r => Math.Min(written.Of(r.Id), r.Length)));
        routes.Fact<PhotoTaken>((f, turn) =>
        {
            foreach (var (id, target) in _targets)
            {
                Pass(id, turn);
                var photo = f.Draft.Of(id);
                (photo.Speed, photo.Endings, photo.IsSlow) = (target.Speed.ToInfo(), target.Endings, target.IsSlow);
                photo.Running = [.. target.Running.Values.Select(r => new RunningFile(r.Id, r.DestinationPath, written.Of(r.Id), r.Length))];
            }
        });
    }

    private void OnEnded(TransferEnded ended, Turn turn)
    {
        Stop(ended.Transfer, turn);
        Change(ended.Transfer.TargetId, turn, t =>
        {
            if (ended.WasQueued)
            {
                t.Open--;
            }

            if (ended.Ending == Ending.Skipped)
            {
                t.Endings = t.Endings with { Skipped = t.Endings.Skipped + 1 };
            }

            if (ended.Ending == Ending.Cancelled)
            {
                t.Endings = t.Endings with { Cancelled = t.Endings.Cancelled + 1, CancelledNow = t.Endings.CancelledNow + ended.Transfer.Length };
            }
        });
    }

    private void Stop(TransferInfo transfer, Turn turn)
    {
        Change(transfer.TargetId, turn, t => t.Running.Remove(transfer.Id));
        written.Forget(transfer.Id);
    }

    /// <summary>El rato hasta ahora cuenta como lo que era antes del cambio.</summary>
    private void Change(TargetId id, Turn turn, Action<TargetProgress> change)
    {
        if (!_targets.TryGetValue(id, out var target))
        {
            return;
        }

        Pass(id, turn);
        change(target);
    }

    private void Pass(TargetId id, Turn turn)
    {
        var target = _targets[id];
        target.Speed.Pass(turn.Now, written.Of(id), target.Works, target.Running.Count > 0);
    }
}
