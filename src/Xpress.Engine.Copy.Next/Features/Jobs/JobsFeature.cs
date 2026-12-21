using Xpress.Engine.Copy.Next.Core;
using Xpress.Engine.Copy.Next.Features.Move;
using Xpress.Engine.Copy.Next.Features.Planning;
using Xpress.Engine.Copy.Next.Features.Transfers;

namespace Xpress.Engine.Copy.Next.Features.Jobs;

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
        routes.Fact<FilesPlanned>(OnFilesPlanned);
        routes.Fact<TransferEnded>(OnEnded);
        routes.Fact<PlanFinished>(OnPlanned);
        routes.Fact<MovesSettled>((f, turn) =>
        {
            // Si se le añadió algo mientras tanto, sigue viva: volverá a quedarse sin nada.
            if (_jobs.TryGetValue(f.Job, out var job) && job.CanFinish) Finish(f.Job, job.Result with { SourcesRemoved = f.Removed, SourcesKept = f.Kept }, turn);
        });
    }

    private void OnStart(StartJob command, Turn turn)
    {
        _jobs[command.Id] = new JobState { Targets = command.Targets, Options = command.Options, Planning = 1 };
        turn.Publish(new PathsToPlan(command.Id, command.Paths, command.Targets, command.Options));
    }

    private bool OnAdd(AddToJob command, Turn turn)
    {
        if (!_jobs.TryGetValue(command.Id, out var job)) return false;
        job.Planning++;
        turn.Publish(new PathsToPlan(command.Id, command.Paths, job.Targets, job.Options));
        return true;
    }

    // Se cuenta al planificar, no al encolar: PlanFinished sale en el mismo turno que FilesPlanned y
    // antes que los hechos que este provoca (FIFO); si se contara al encolar, la tirada terminaría vacía.
    private void OnFilesPlanned(FilesPlanned fact, Turn turn)
    {
        if (_jobs.TryGetValue(fact.Job, out var job)) job.Open += fact.Files.Count;
    }

    private void OnEnded(TransferEnded fact, Turn turn)
    {
        if (!_jobs.TryGetValue(fact.Transfer.JobId, out var job)) return;
        job.Open--;
        switch (fact.Ending)
        {
            case Ending.Completed: job.Completed++; break;
            case Ending.Skipped: job.Skipped++; break;
            case Ending.Failed: job.Failed++; break;
            case Ending.Cancelled: job.Cancelled++; break;
            case Ending.NoRoom: job.NoRoom++; break;
        }
        TryFinish(fact.Transfer.JobId, job, turn);
    }

    private void OnPlanned(PlanFinished fact, Turn turn)
    {
        if (!_jobs.TryGetValue(fact.JobId, out var job)) return;
        job.Planning--;
        job.Failed += fact.Failures.Count;   // lo que no se pudo ni recorrer
        TryFinish(fact.JobId, job, turn);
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
        if (!job.CanFinish) return;
        if (job.Options.Move is null) Finish(id, job.Result, turn);
        else turn.Publish(new JobRanOut(id, closing));
    }

    private void Finish(JobId id, JobResult result, Turn turn)
    {
        _jobs.Remove(id);
        turn.Publish(new JobEnded(id, result));
    }
}
