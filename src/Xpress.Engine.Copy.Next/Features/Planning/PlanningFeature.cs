using Xpress.Engine.Copy.Next.Core;
using Xpress.Engine.Copy.Next.Features.Connection;
using Xpress.Engine.Copy.Next.Features.Jobs;
using Xpress.Engine.Copy.Next.Features.Move;
using Xpress.Engine.Copy.Next.Features.Targets;

namespace Xpress.Engine.Copy.Next.Features.Planning;

/// <summary>
/// Convierte lo tirado en ficheros por destino. El recorrido es E/S y lo hace su trabajador; aquí se
/// decide, en el turno, con lo que trajo.
/// </summary>
internal sealed class PlanningFeature(bool copyEmptyFiles)
{
    private readonly Dictionary<TargetId, string> _roots = [];
    private readonly Dictionary<long, (IReadOnlyList<ScanTarget> Targets, CopyOptions Options)> _scanning = [];
    private long _lastScan;

    // Orígenes que esta sesión movió: si alguien los pide, se le dice que se movieron, no que no existen.
    private readonly HashSet<string> _moved = new(Paths.Comparer);

    public void Register(Routes routes)
    {
        routes.Fact<TargetRegistered>((f, _) => _roots[f.Id] = f.Root);
        routes.Fact<TargetCameBack>((f, _) => _roots[f.Target] = f.NewRoot);
        routes.Fact<SourceGone>((f, _) => _moved.Add(f.Path));
        routes.Fact<PathsToPlan>(OnPathsToPlan);
        routes.Fact<FixedToPlan>(OnFixed);
        routes.Command<SourcesScanned>(OnScanned);
    }

    private void OnPathsToPlan(PathsToPlan job, Turn turn)
    {
        // Un destino que no está registrado no recibe nada (la fachada solo da ids que creó el motor).
        var known = job.Targets.Where(_roots.ContainsKey).Distinct().ToList();
        var targets = known.Select(t => new ScanTarget(t, _roots[t], job.Options.StructureFor(t))).ToList();
        var scan = ++_lastScan;
        var sync = job.Options.Mode != CopyMode.Copy;
        _scanning[scan] = (targets, job.Options);
        turn.Run(new ScanSources(job.Id, scan, job.Paths, targets, job.Options.OnlyFiles, job.Options.SkipIdentical || sync, Strict: sync));
    }

    private void OnFixed(FixedToPlan job, Turn turn)
    {
        List<ScanTarget> targets = [.. job.Targets.Where(_roots.ContainsKey).Distinct().Select(t => new ScanTarget(t, _roots[t], job.Options.StructureFor(t)))];
        var scan = ++_lastScan;
        _scanning[scan] = (targets, job.Options);
        turn.Run(new ScanSources(job.Id, scan, [], targets,
            OnlyFiles: false, job.Options.SkipIdentical, job.Files));
    }

    private void OnScanned(SourcesScanned scan, Turn turn)
    {
        if (!_scanning.TryGetValue(scan.Scan, out var job)) return;
        if (scan.Files.Count > 0 || scan.Last)
            turn.Publish(new FilesPlanned(scan.Job, PlanningRules.Decide(scan.Files, [.. job.Targets.Select(t => t.Id)], job.Options, copyEmptyFiles),
                scan.Scan, scan.Last, PlanningRules.SyncOrderFor(scan.Folders ?? [], scan.Failures.Count > 0, job.Targets, job.Options)));
        if (!scan.Last) return;
        _scanning.Remove(scan.Scan);
        turn.Publish(new PlanFinished(scan.Job, [.. scan.Failures.Select(f =>
            f.Code == ReasonCode.SourceMissing && _moved.Contains(f.Path) ? f with { Code = ReasonCode.SourceMoved } : f)]));
    }
}
