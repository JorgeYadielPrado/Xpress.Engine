using Xpress.Engine.Copy.Next.Core;
using Xpress.Engine.Copy.Next.Features.Jobs;
using Xpress.Engine.Copy.Next.Features.Targets;

namespace Xpress.Engine.Copy.Next.Features.Planning;

/// <summary>
/// Convierte lo tirado en ficheros por destino. El recorrido es E/S y lo hace su trabajador; aquí se
/// decide, en el turno, con lo que trajo.
/// </summary>
internal sealed class PlanningFeature(bool copyEmptyFiles)
{
    private readonly Dictionary<TargetId, string> _roots = [];
    private readonly Dictionary<JobId, (IReadOnlyList<TargetId> Targets, CopyOptions Options)> _scanning = [];

    public void Register(Routes routes)
    {
        routes.Fact<TargetRegistered>((f, _) => _roots[f.Id] = f.Root);
        routes.Fact<JobOpened>(OnJobOpened);
        routes.Command<SourcesScanned>(OnScanned);
    }

    private void OnJobOpened(JobOpened job, Turn turn)
    {
        // Un destino que no está registrado no recibe nada (la fachada solo da ids que creó el motor).
        var known = job.Targets.Where(_roots.ContainsKey).Distinct().ToList();
        var targets = known.Select(t => new ScanTarget(t, _roots[t], job.Options.StructureFor(t))).ToList();
        _scanning[job.Id] = (known, job.Options);
        turn.Run(new ScanSources(job.Id, job.Paths, targets, job.Options.OnlyFiles, job.Options.SkipIdentical));
    }

    private void OnScanned(SourcesScanned scan, Turn turn)
    {
        if (!_scanning.Remove(scan.Job, out var job)) return;   // la tirada ya se cerró
        turn.Publish(new FilesPlanned(scan.Job, PlanningRules.Decide(scan.Files, job.Targets, job.Options, copyEmptyFiles)));
        turn.Publish(new PlanFinished(scan.Job, scan.Failures));
    }
}
