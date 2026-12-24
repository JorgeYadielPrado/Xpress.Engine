using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Admission;
using Xpress.Engine.Copy.Features.Move;
using Xpress.Engine.Copy.Features.Planning;
using Xpress.Engine.Copy.Features.Sync;
using Xpress.Engine.Copy.Features.Transfers;

namespace Xpress.Engine.Copy.Features.Jobs;

/// <summary>
/// Las tiradas: cuánto les falta y cuándo terminan. Una tirada termina cuando se planificó todo (también lo añadido) y no
/// le queda nada abierto; entonces publica <see cref="JobEnded"/> una sola vez.
/// </summary>
internal sealed class JobsFeature
{
    private readonly Dictionary<JobId, JobState> _jobs = [];

    public void Register(Routes routes)
    {
        routes.Command<StartJob>(OnStart);
        routes.Command<StartFixedJob>((c, turn) => turn.Publish(new FixedToPlan(c.Id, c.Targets, c.Files, c.Options)));
        routes.Request<AddToJob, bool>(OnAdd);
        routes.Fact<FixedToPlan>((f, _) => _jobs[f.Id] = new JobState { Targets = f.Targets, Options = f.Options, Planning = 1 });
        routes.Request<CloseJobs, int>(OnClose);
        routes.Request<GetJobProgress, JobDraft?>((r, turn) =>
        {
            if (!_jobs.TryGetValue(r.Id, out var job))
            {
                return null;
            }

            var draft = new JobDraft(job.Files, job.Bytes, job.Files - job.Open, job.BytesSettled, job.Planning == 0);
            turn.Publish(new JobPhotoTaken(r.Id, draft));
            return draft;
        });
        routes.Fact<FilesAdmitted>(OnAdmitted);
        routes.Fact<FilesTaken>(OnTaken);
        routes.Fact<TransferResized>((f, _) =>
        {
            if (_jobs.TryGetValue(f.Transfer.JobId, out var job))
            {
                job.Resize(f.Transfer.Length - f.Before);
            }
        });
        routes.Fact<TransferEnded>(OnEnded);
        routes.Fact<PlanFinished>((f, _) => Fail(f.JobId, f.Failures.Count));   // lo que no se pudo ni recorrer
        routes.Fact<TargetSynced>((f, _) => Fail(f.Job, f.Outcome.Failed.Count + (f.Outcome.Refused is null ? 0 : 1)));
        routes.Fact<MovesSettled>((f, turn) =>
        {
            // Si se le añadió algo mientras tanto, sigue viva: volverá a quedarse sin nada.
            if (_jobs.TryGetValue(f.Job, out var job) && job.CanFinish)
            {
                Finish(f.Job, job.Result with { SourcesRemoved = f.Removed, SourcesKept = f.Kept }, turn);
            }
        });
    }

    private void OnStart(StartJob command, Turn turn)
    {
        _jobs[command.Id] = new JobState { Targets = command.Targets, Options = command.Options, Planning = 1 };
        turn.Publish(new PathsToPlan(command.Id, command.Paths, command.Targets, command.Options));
    }

    private bool OnAdd(AddToJob command, Turn turn)
    {
        if (!_jobs.TryGetValue(command.Id, out var job))
        {
            return false;
        }

        job.Planning++;
        turn.Publish(new PathsToPlan(command.Id, command.Paths, job.Targets, job.Options));
        return true;
    }

    // Se cuenta lo admitido, y un recorrido acaba cuando se atendió su último lote: lo que cada fichero
    // provoca (encolarse, omitirse) sale antes que FilesTaken, así la tirada nunca termina a medio encolar.
    private void OnAdmitted(FilesAdmitted fact, Turn turn)
    {
        if (_jobs.TryGetValue(fact.Job, out var job))
        {
            job.Admit(fact.Files.Count, fact.Files.Sum(f => f.Source.Length));
        }
    }

    private void OnTaken(FilesTaken fact, Turn turn)
    {
        if (!fact.Last || !_jobs.TryGetValue(fact.Job, out var job))
        {
            return;
        }

        job.Planning--;
        TryFinish(fact.Job, job, turn);
    }

    private void Fail(JobId id, int count)
    {
        if (_jobs.TryGetValue(id, out var job))
        {
            job.Failed += count;
        }
    }

    private void OnEnded(TransferEnded fact, Turn turn)
    {
        if (!_jobs.TryGetValue(fact.Transfer.JobId, out var job))
        {
            return;
        }

        job.Settle(fact.Transfer.Length);
        switch (fact.Ending)
        {
            case Ending.Completed:
                job.Completed++;
                break;
            case Ending.Skipped:
                job.Skipped++;
                break;
            case Ending.Failed:
                job.Failed++;
                break;
            case Ending.Cancelled:
                job.Cancelled++;
                break;
            case Ending.NoRoom:
                job.NoRoom++;
                break;
        }
        TryFinish(fact.Transfer.JobId, job, turn);
    }

    /// <summary>Al cerrar: lo que no se llegó a planificar no se planificará; toda tirada termina ya.</summary>
    private int OnClose(CloseJobs command, Turn turn)
    {
        var open = _jobs.ToList();
        foreach (var (id, job) in open)
        {
            job.Planning = 0;
            job.Cancelled += job.Open;
            job.Open = 0;
            TryFinish(id, job, turn, closing: true);
        }
        return open.Count;
    }

    private void TryFinish(JobId id, JobState job, Turn turn, bool closing = false)
    {
        if (!job.CanFinish)
        {
            return;
        }

        if (job.Options.Move is null)
        {
            Finish(id, job.Result, turn);
        }
        else
        {
            turn.Publish(new JobRanOut(id, closing));
        }
    }

    private void Finish(JobId id, JobResult result, Turn turn)
    {
        _jobs.Remove(id);
        turn.Publish(new JobEnded(id, result));
    }
}
