using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Connection;
using Xpress.Engine.Copy.Features.Failures;
using Xpress.Engine.Copy.Features.Jobs;
using Xpress.Engine.Copy.Features.Progress;
using Xpress.Engine.Copy.Features.Readers;
using Xpress.Engine.Copy.Features.Session;
using Xpress.Engine.Copy.Features.Targets;
using Xpress.Engine.Copy.Features.Transfers;
using Xpress.Engine.Copy.Features.WorkList;

namespace Xpress.Engine.Copy.Features.Retry;

/// <summary>
/// Lo que falló y se puede volver a copiar, por destino: a mano, todo; solo, cuando el destino se fue y
/// volvió, lo que no falló por un error definitivo (seguramente fue por la desconexión), si no se canceló. Va en
/// una tirada nueva, con sus mismas rutas. Sigue en la lista hasta que entra en cola o llega.
/// </summary>
internal sealed class RetryFeature(JobIds ids)
{
    private sealed record Failure(TransferId Id, FixedFile Item, bool Permanent, long Length, ReasonCode? Code);

    private readonly Dictionary<TargetId, Dictionary<string, Failure>> _failed = [];
    private readonly Dictionary<TransferId, bool> _gaveUp = [];

    public void Register(Routes routes)
    {
        routes.Fact<GaveUp>((f, _) => _gaveUp[f.Id] = f.Permanent);
        routes.Fact<TransfersQueued>((f, _) =>
        {
            foreach (var queued in f.Transfers)
            {
                Forget(queued.Transfer.TargetId, queued.Relative);
            }
        });
        routes.Fact<TransferEnded>(OnEnded);
        routes.Fact<WorkRemoved>((f, _) =>
        {
            foreach (var failed in _failed.Values)
            {
                foreach (var path in failed.Where(p => f.Ids.Contains(p.Value.Id)).Select(p => p.Key).ToList())
                {
                    failed.Remove(path);
                }
            }
        });
        routes.Fact<SessionRenewed>((f, _) => _failed.Remove(f.Target));
        // Cancelado: lo que falló sigue en la lista y se puede pedir a mano, pero ya no vuelve solo.
        routes.Fact<TargetCancelled>((f, _) =>
        {
            if (_failed.TryGetValue(f.Target, out var failed))
            {
                foreach (var (path, failure) in failed.ToList())
                {
                    failed[path] = failure with { Permanent = true };
                }
            }
        });
        routes.Fact<TargetCameBack>((f, turn) => Again(f.Target, turn));
        routes.Fact<TargetAnswers>((f, turn) => Again(f.Target, turn));
        routes.Fact<Collecting>((f, _) =>
        {
            foreach (var (id, failed) in _failed)
            {
                // Lo que no falló por un error definitivo se guarda como pendiente: al seguir, se copia.
                var draft = f.Draft.Of(id);
                draft.Pending.AddRange(failed.Values.Where(x => !x.Permanent).Select(x => new SavedFile(x.Item.Source, x.Item.Relative, x.Length)));
                draft.Failed = [.. failed.Values.Where(x => x.Permanent).Select(x => new SavedFile(x.Item.Source, x.Item.Relative, x.Length, Code: x.Code))];
            }
        });
        routes.Fact<CollectingReads>((f, _) =>
            f.Draft.AddLater(_failed.Values.SelectMany(t => t.Values).Select(x => new WantedFile(x.Item.Source, x.Length, null))));
        routes.Fact<SourceSwitched>((f, _) =>
        {
            foreach (var failed in _failed.Values)
            {
                foreach (var (path, failure) in failed.ToList())
                {
                    if (f.Files.TryGetValue(failure.Item.Source, out var there))
                    {
                        failed[path] = failure with { Item = failure.Item with { Source = there.FullPath } };
                    }
                }
            }
        });
        routes.Fact<PhotoTaken>((f, _) =>
        {
            foreach (var (id, failed) in _failed)
            {
                f.Draft.Of(id).FilesFailed = failed.Count;
            }
        });
        routes.Request<RetryFailed, bool>((r, turn) =>
            _failed.TryGetValue(r.Target, out var failed) && failed.Count > 0 && Retry(r.Target, r.Job, auto: false, turn));
    }

    /// <summary>El destino vuelve a servir: lo que falló por él se copia solo.</summary>
    private void Again(TargetId target, Turn turn)
    {
        if (_failed.TryGetValue(target, out var failed) && failed.Values.Any(x => !x.Permanent))
        {
            Retry(target, ids.Next(), auto: true, turn);
        }
    }

    private void Forget(TargetId target, string relative)
    {
        if (_failed.TryGetValue(target, out var failed))
        {
            failed.Remove(relative);
        }
    }

    private void OnEnded(TransferEnded ended, Turn turn)
    {
        var permanent = _gaveUp.Remove(ended.Transfer.Id, out var known) && known;
        var target = ended.Transfer.TargetId;
        if (ended.Ending != Ending.Failed)
        {
            // Ya está, o espera sitio en su propia lista: deja de ser un fallo.
            if (ended.IsOnTarget || ended.Ending == Ending.NoRoom)
            {
                Forget(target, ended.Relative);
            }

            return;
        }
        if (!_failed.TryGetValue(target, out var failed))
        {
            _failed[target] = failed = new(Paths.Comparer);
        }

        failed.Remove(ended.Relative);   // al final: el orden en que fallaron
        failed[ended.Relative] = new Failure(ended.Transfer.Id, new FixedFile(ended.Transfer.SourcePath, ended.Relative), permanent, ended.Transfer.Length, ended.Code);
    }

    private bool Retry(TargetId target, JobId job, bool auto, Turn turn)
    {
        List<FixedFile> files = [.. _failed[target].Values.Where(f => !auto || !f.Permanent).Select(f => f.Item)];
        turn.Publish(new FixedToPlan(job, [target], files, new CopyOptions()));
        turn.Publish(new FailedBack(job, target, files.Count, auto));
        return true;
    }
}
