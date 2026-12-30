using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Failures;
using Xpress.Engine.Copy.Features.Jobs;
using Xpress.Engine.Copy.Features.Move;
using Xpress.Engine.Copy.Features.Transfers;

namespace Xpress.Engine.Copy.Features.Planning;

/// <summary>
/// Convierte lo tirado en ficheros por destino. El recorrido es E/S y lo hace su trabajador; aquí se
/// decide, en el turno, con lo que trajo. Si el disco de algo tirado no está, se espera a que vuelva y se recorre entonces; si es de un celular
/// que está con otra cosa, se vuelve a mirar en un rato. Lo de los demás sigue, y lo tirado después también.
/// </summary>
internal sealed class PlanningFeature(ITargetPlaces places, bool copyEmptyFiles, TimeSpan busyPause)
{
    private readonly Dictionary<long, OpenScan> _scanning = [];
    private long _lastScan;

    // Orígenes que esta sesión movió: si alguien los pide, se le dice que se movieron, no que no existen.
    private readonly HashSet<string> _moved = new(Paths.Comparer);

    // Lo cancelado mientras se recorría: lo que falte ya no se espera.
    private readonly HashSet<JobId> _cancelled = [];

    /// <summary>Un recorrido que no ha acabado.</summary>
    /// <param name="scan">Lo que se recorre, o lo que falta.</param>
    /// <param name="policy">Null: no se mira lo repetido.</param>
    private sealed class OpenScan(ScanSources scan, CopyOptions options, RepeatPolicy? policy)
    {
        public ScanSources Scan { get; set; } = scan;
        public CopyOptions Options { get; } = options;
        public RepeatPolicy? Policy { get; } = policy;

        /// <summary>Alguien decidió ya uno a uno qué se copia y a dónde: también lo vacío.</summary>
        public bool IsPlaced { get; } = scan.Fixed is not null;
        public List<ScanFailure> Failures { get; } = [];

        /// <summary>Los discos que le faltan para seguir.</summary>
        public HashSet<string> Away { get; } = new(Paths.Comparer);

        /// <summary>Un celular está con otra cosa: se le vuelve a preguntar en un rato.</summary>
        public bool IsBusy { get; set; }

        /// <summary>Nadie lo recorre ahora: le falta un aparato.</summary>
        public bool IsWaiting => IsBusy || Away.Count > 0;
    }

    public void Register(Routes routes)
    {
        routes.Fact<SourceGone>((f, _) => _moved.Add(f.Path));
        routes.Fact<PathsToPlan>(OnPathsToPlan);
        routes.Fact<FixedToPlan>(OnFixed);
        routes.Command<SourcesScanned>(OnScanned);
        routes.Fact<SourceAway>((f, turn) =>
        {
            if (f.IsAway || f.Forgotten)
            {
                return;
            }

            foreach (var open in _scanning.Values.Where(o => o.Away.Contains(f.Volume)).ToList())
            {
                StopWaiting(open, turn, back: f.Volume);
                turn.Run(open.Scan);
            }
        });
        routes.Command<ScanAgain>((c, turn) =>
        {
            if (_scanning.TryGetValue(c.Scan, out var open) && open.IsBusy)
            {
                StopWaiting(open, turn);
                turn.Run(open.Scan);
            }
        });
        routes.Fact<JobCancelled>((f, turn) =>
        {
            _cancelled.Add(f.Job);
            foreach (var open in _scanning.Values.Where(o => o.Scan.Job == f.Job && o.IsWaiting).ToList())
            {
                StopWaiting(open, turn);
                Finish(open, [], turn);
            }
        });
        // Lo que se lea desde ahora ya no va a ese destino. Si no va a ninguno, no se espera a nadie.
        routes.Fact<TargetCancelled>((f, turn) =>
        {
            foreach (var open in _scanning.Values.Where(o => o.Scan.Targets.Any(t => t.Id == f.Target)).ToList())
            {
                open.Scan = open.Scan with { Targets = [.. open.Scan.Targets.Where(t => t.Id != f.Target)] };
                if (open.IsWaiting && open.Scan.Targets.Count == 0)
                {
                    StopWaiting(open, turn);
                    Finish(open, [], turn);
                }
            }
        });
        routes.Fact<JobEnded>((f, turn) =>
        {
            _cancelled.Remove(f.Id);
            foreach (var open in _scanning.Values.Where(o => o.Scan.Job == f.Id && o.IsWaiting).ToList())
            {
                StopWaiting(open, turn);
                _scanning.Remove(open.Scan.Scan);
            }
        });
    }

    private void OnPathsToPlan(PathsToPlan job, Turn turn)
    {
        // Un destino que no está registrado no recibe nada (la fachada solo da ids que creó el motor).
        var sync = job.Options.Mode != CopyMode.Copy;
        Open(new ScanSources(job.Id, ++_lastScan, job.Paths, TargetsOf(job.Targets, job.Options), job.Options.OnlyFiles, job.Options.SkipIdentical || sync, Strict: sync),
            job.Options, sync ? null : RepeatPolicy.Of(job.Options), job, turn);
    }

    private List<ScanTarget> TargetsOf(IReadOnlyList<TargetId> targets, CopyOptions options) =>
        [.. targets.Distinct().Where(t => places.RootOf(t) is not null).Select(t => new ScanTarget(t, places.RootOf(t)!, options.StructureFor(t), places.IsConnected(t)))];

    private void OnFixed(FixedToPlan job, Turn turn) =>
        Open(new ScanSources(job.Id, ++_lastScan, [], TargetsOf(job.Targets, job.Options), OnlyFiles: false, job.Options.SkipIdentical, job.Files), job.Options, null, job, turn);

    private void Open(ScanSources scan, CopyOptions options, RepeatPolicy? policy, IFact drop, Turn turn)
    {
        _scanning[scan.Scan] = new OpenScan(scan, options, policy);
        turn.Publish(new ScanOpened(scan.Job, scan.Scan, drop));
        turn.Run(scan);
    }

    private void OnScanned(SourcesScanned scan, Turn turn)
    {
        if (!_scanning.TryGetValue(scan.Scan, out var open))
        {
            return;
        }

        var away = scan.Failures.Where(f => f.Away is not null || f.Code == ReasonCode.DeviceBusy).ToList();
        if (away.Count > 0 && open.Scan.Targets.Count > 0 && !_cancelled.Contains(scan.Job))
        {
            Wait(open, scan, away, turn);
            return;
        }
        open.Failures.AddRange(scan.Failures.Where(f => !away.Contains(f)));
        if (scan.Last)
        {
            Finish(open, scan.Files, turn, scan.Folders);
        }
        else if (scan.Files.Count > 0)
        {
            Plan(open, scan.Files, last: false, turn);
        }
    }

    /// <summary>Lo de los discos que están sigue; lo demás se recorre cuando vuelvan, o cuando acaben lo suyo. Si se va a borrar lo que sobra, hay que verlo todo junto.</summary>
    private void Wait(OpenScan open, SourcesScanned scan, List<ScanFailure> away, Turn turn)
    {
        if (!open.Scan.Strict)
        {
            if (scan.Files.Count > 0)
            {
                Plan(open, scan.Files, last: false, turn);
            }

            open.Failures.AddRange(scan.Failures.Except(away));
            var left = away.Select(f => f.Path).ToHashSet(Paths.Comparer);
            open.Scan = open.Scan with { Paths = [.. open.Scan.Paths.Where(left.Contains)], Fixed = open.Scan.Fixed is { } items ? [.. items.Where(f => left.Contains(f.Source))] : null };
        }
        if (away.Any(f => f.Away is null))
        {
            open.IsBusy = true;
            turn.After(busyPause, new ScanAgain(open.Scan.Scan));
        }

        foreach (var volume in away.Select(f => f.Away).OfType<string>().Distinct(Paths.Comparer).ToList())
        {
            open.Away.Add(volume);
            turn.Publish(new SourceWanted(volume, IsWanted: true));
        }
    }

    private void StopWaiting(OpenScan open, Turn turn, string? back = null)
    {
        List<string> away = [.. open.Away];
        open.IsBusy = false;
        open.Away.Clear();
        foreach (var volume in away.Where(v => !Paths.Comparer.Equals(v, back) && !_scanning.Values.Any(o => o.Away.Contains(v))))
        {
            turn.Publish(new SourceWanted(volume, IsWanted: false));
        }
    }

    private void Finish(OpenScan open, IReadOnlyList<ScannedFile> files, Turn turn, IReadOnlyList<ScannedFolder>? folders = null)
    {
        Plan(open, files, last: true, turn, folders);
        _scanning.Remove(open.Scan.Scan);
        turn.Publish(new PlanFinished(open.Scan.Job, [.. open.Failures.Select(f =>
            f.Code == ReasonCode.SourceMissing && _moved.Contains(f.Path) ? f with { Code = ReasonCode.SourceMoved } : f)]));
    }

    private void Plan(OpenScan open, IReadOnlyList<ScannedFile> files, bool last, Turn turn, IReadOnlyList<ScannedFolder>? folders = null) =>
        turn.Publish(new FilesPlanned(open.Scan.Job, PlanningRules.Decide(files, [.. open.Scan.Targets.Select(t => t.Id)], open.Options, copyEmptyFiles || open.IsPlaced),
            open.Scan.Scan, last, PlanningRules.SyncOrderFor(folders ?? [], open.Failures.Count > 0, open.Scan.Targets, open.Options), open.Policy));
}
