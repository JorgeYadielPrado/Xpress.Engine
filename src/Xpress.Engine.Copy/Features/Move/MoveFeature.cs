using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Admission;
using Xpress.Engine.Copy.Features.Jobs;
using Xpress.Engine.Copy.Features.Session;
using Xpress.Engine.Copy.Features.Transfers;

namespace Xpress.Engine.Copy.Features.Move;

/// <summary>
/// Mover: lleva por cada origen a qué destinos va, y lo quita cuando todos lo tienen y
/// nadie más lo va a leer (<see cref="MoveRules"/>). Primero se comprueba y se asegura en el disco; justo
/// antes de quitarlo se vuelve a decidir, por si alguien empezó a leerlo. Ante la duda, se queda.
/// </summary>
internal sealed class MoveFeature(ITargetPlaces places, ITargetWork work)
{
    private readonly Dictionary<JobId, MoveJob> _jobs = [];
    private readonly Dictionary<long, MoveEntry> _entries = [];
    private readonly Dictionary<string, MoveEntry> _bySource = new(Paths.Comparer);

    // Cuántas copias abiertas leen cada origen.
    private readonly Dictionary<string, int> _readers = new(Paths.Comparer);

    // Orígenes que esperan a que acabe otra copia hacia su misma ruta, por esa ruta.
    private readonly Dictionary<string, List<MoveEntry>> _behind = new(Paths.Comparer);

    // Lo del lote que se está admitiendo: no se decide hasta que esté todo atendido.
    private readonly HashSet<MoveEntry> _admitting = [];
    private long _lastEntry;

    public void Register(Routes routes)
    {
        routes.Fact<PathsToPlan>((f, _) => Open(f.Id, f.Options));
        routes.Fact<FixedToPlan>((f, _) => Open(f.Id, f.Options));
        routes.Fact<FilesAdmitted>(OnAdmitted);
        routes.Fact<TransfersQueued>((f, _) =>
        {
            foreach (var queued in f.Transfers)
            {
                Reads(queued.Transfer.SourcePath, 1);
            }
        });
        routes.Fact<SourceSwitched>(OnSwitched);
        routes.Fact<TransferEnded>(OnEnded);
        routes.Fact<FilesTaken>(OnTaken);
        routes.Fact<TargetCancelled>((f, turn) =>
        {
            foreach (var entry in _entries.Values.Where(e => e.Legs.Exists(l => l.Target == f.Target)).ToList())
            {
                entry.Legs.RemoveAll(l => l.Target == f.Target);   // deja de contar
                Evaluate(entry, turn);
            }
        });
        routes.Command<MovedVerified>(OnVerified);
        routes.Command<SourceRemovalDone>(OnRemoved);
        routes.Fact<JobRanOut>((f, turn) =>
        {
            if (!_jobs.TryGetValue(f.Id, out var job))
            {
                return;
            }

            job.RanOut = true;
            Settle(f.Id, job, turn, f.Closing);
        });
        routes.Command<RestoreMoves>(OnRestore);
        routes.Fact<Collecting>((f, _) =>
        {
            foreach (var e in _entries.Values)
            {
                f.Draft.Moves.Add(new DraftMove(e.Path, e.Length, e.LastWriteUtc, e.Volume, e.Drop, e.Options,
                    [.. e.Legs.Select(l => (l.Target, l.Relative, l.State == LegState.Done))]));
            }
        });
        routes.Fact<JobEnded>((f, _) => _jobs.Remove(f.Id));
    }

    private void Open(JobId id, CopyOptions options)
    {
        if (options.Move is not { } move)
        {
            return;
        }

        if (_jobs.TryGetValue(id, out var job))
        {
            job.RanOut = false;   // se le añadió algo
        }
        else
        {
            _jobs[id] = new MoveJob(move);
        }
    }

    private static string Key(TargetId target, string relative) => $"{target.Value}|{relative}";

    /// <summary>Apunta a dónde va cada origen, antes de que ninguna de sus copias empiece ni termine.</summary>
    private void OnAdmitted(FilesAdmitted plan, Turn turn)
    {
        if (!_jobs.TryGetValue(plan.Job, out var job) || job.Restored)
        {
            return;
        }

        foreach (var file in plan.Files)
        {
            var source = file.Source;
            if (!_bySource.TryGetValue(source.FullPath, out var entry) || entry.Busy)
            {
                entry = new MoveEntry(++_lastEntry, source.FullPath, job.Options)
                {
                    Length = source.Length,
                    LastWriteUtc = source.LastWriteUtc,
                    Volume = source.Volume,
                    Drop = source.Drop,
                };
                _entries[entry.Id] = _bySource[entry.Path] = entry;
            }
            if (!entry.Jobs.Contains(plan.Job))
            {
                entry.Jobs.Add(plan.Job);
            }

            job.Sources.Add(entry.Path);
            entry.Legs.RemoveAll(l => l.Target == file.Target && Paths.Comparer.Equals(l.Relative, file.Relative));
            entry.Legs.Add(new MoveLeg(file.Target, file.Relative));
            _admitting.Add(entry);
            entry.Settled = false;
        }
    }

    /// <summary>
    /// Lo que se movía en una sesión guardada. Se decide cuando la tirada ya encoló lo que falta: hasta entonces
    /// un destino sin su copia solo se sabe pendiente, y así espera.
    /// </summary>
    private void OnRestore(RestoreMoves restore, Turn turn)
    {
        if (restore.Moves.Count == 0)
        {
            return;
        }

        var job = _jobs[restore.Job] = new MoveJob(new MoveOptions()) { Restored = true };
        foreach (var (saved, legs, lost) in restore.Moves)
        {
            job.Sources.Add(saved.Source);
            if (_bySource.ContainsKey(saved.Source))
            {
                continue;   // ya se está moviendo (se cargó dos veces)
            }

            var entry = new MoveEntry(++_lastEntry, saved.Source, saved.Options)
            {
                Length = saved.Length,
                LastWriteUtc = saved.LastWriteUtc,
                Volume = saved.Volume,
                Drop = saved.Drop,
                Settled = true,
            };
            entry.Jobs.Add(restore.Job);
            entry.Legs.AddRange(legs.Select(l => new MoveLeg(l.Target, l.Path) { State = l.Done ? LegState.Done : LegState.Pending }));
            _entries[entry.Id] = _bySource[entry.Path] = entry;
            if (lost)
            {
                Keep(entry, ReasonCode.MoveIncomplete, null, turn);
            }
            else
            {
                Evaluate(entry, turn);
            }
        }
    }

    private void OnTaken(FilesTaken taken, Turn turn)
    {
        if (_admitting.Count == 0)
        {
            return;
        }

        List<MoveEntry> entries = [.. _admitting];
        _admitting.Clear();
        foreach (var entry in entries)
        {
            entry.Settled = true;
            Evaluate(entry, turn);
        }
    }

    private void OnEnded(TransferEnded ended, Turn turn)
    {
        var (info, path) = (ended.Transfer, Key(ended.Transfer.TargetId, ended.Relative));
        if (ended.WasQueued)
        {
            Reads(info.SourcePath, -1);
        }

        if (_bySource.TryGetValue(info.SourcePath, out var entry))
        {
            if (entry.Legs.Find(l => l.Target == info.TargetId && Paths.Comparer.Equals(l.Relative, ended.Relative)) is { } leg)
            {
                Update(leg, ended, entry, path);
            }

            Evaluate(entry, turn);
        }
        // Si otra tomó ya esa ruta, se espera a esa.
        if (ended.WasQueued && !work.IsGoingTo(info.TargetId, ended.Relative) && _behind.Remove(path, out var waiting))
        {
            foreach (var other in waiting)
            {
                Evaluate(other, turn);
            }
        }
    }

    /// <summary>
    /// Unos ficheros se leen ya de otro disco. El origen que se movía se queda si le faltaba alguna copia: saldrá de
    /// otro. Y del nuevo no se quita nada: nadie pidió moverlo.
    /// </summary>
    private void OnSwitched(SourceSwitched switched, Turn turn)
    {
        foreach (var one in switched.Open)
        {
            Reads(one.Before, -1);
            Reads(one.Transfer.SourcePath, 1);
        }
        foreach (var path in switched.Open.Select(s => s.Before).Distinct(Paths.Comparer))
        {
            if (!_bySource.TryGetValue(path, out var entry))
            {
                continue;
            }

            if (entry.Legs.Exists(l => l.State != LegState.Done))
            {
                Keep(entry, ReasonCode.SourceSwitched, null, turn);
            }
            else
            {
                Evaluate(entry, turn);   // ya estaba en todos los suyos: solo esperaba a que nadie lo leyera
            }
        }
    }

    private void Reads(string path, int more)
    {
        var readers = _readers.GetValueOrDefault(path) + more;
        if (readers > 0)
        {
            _readers[path] = readers;
        }
        else
        {
            _readers.Remove(path);
        }
    }

    /// <summary>
    /// Cualquier copia de este origen a esa ruta la deja entregada. Pero solo la tirada que mueve lo da por
    /// perdido: que se cancele otra copia no decide nada.
    /// </summary>
    private void Update(MoveLeg leg, TransferEnded ended, MoveEntry entry, string path)
    {
        if (ended.IsOnTarget)
        {
            leg.State = LegState.Done;
            return;
        }
        if (!entry.Jobs.Contains(ended.Transfer.JobId) || ended.Ending == Ending.Failed)
        {
            return;   // fallido: se puede volver a copiar
        }

        if (ended.Ending == Ending.Skipped && ended.Code == ReasonCode.AlreadyQueued)
        {
            leg.State = LegState.Behind;
            if (!_behind.TryGetValue(path, out var waiting))
            {
                _behind[path] = waiting = [];
            }

            waiting.Add(entry);
            return;
        }
        if (ended is { Ending: Ending.Skipped, Code: ReasonCode.AlreadyOnTarget, Detail: { } at })
        {
            // No se copia ahí porque ya está (o va) en otra ruta de ese destino: es esa la que tiene que estar completa.
            entry.Legs.Remove(leg);
            if (entry.Legs.Exists(l => l.Target == leg.Target && Paths.Comparer.Equals(l.Relative, at)))
            {
                return;
            }

            entry.Legs.Add(new MoveLeg(leg.Target, at) { State = LegState.Behind });
            var there = Key(leg.Target, at);
            if (!_behind.TryGetValue(there, out var others))
            {
                _behind[there] = others = [];
            }

            others.Add(entry);
            return;
        }
        leg.State = LegState.Lost;
        leg.Why = ended.Ending != Ending.Cancelled ? ReasonCode.MoveIncomplete
            : ended.Code == ReasonCode.EngineClosed ? ReasonCode.EngineClosed : ReasonCode.MoveCancelled;
    }

    private MoveDecision Decide(MoveEntry entry) =>
        MoveRules.Decide(entry.Legs, _readers.GetValueOrDefault(entry.Path), work.IsGoingTo);

    private void Evaluate(MoveEntry entry, Turn turn)
    {
        if (!entry.Settled || entry.Busy || !_entries.ContainsKey(entry.Id))
        {
            return;
        }

        var decision = Decide(entry);
        if (decision.Keep is { } why)
        {
            Keep(entry, why, null, turn);
        }
        else if (decision.Remove)
        {
            Busy(entry, true);   // las tiradas no terminan hasta saber si se quitó
            turn.Run(new VerifyMoved(entry.Id, SourceOf(entry)));
        }
    }

    private MovedSource SourceOf(MoveEntry entry) => new(entry.Path, entry.Length, entry.LastWriteUtc, entry.Volume, entry.Drop,
        [.. entry.Legs.Select(l => DevicePath.Join(places.RootOf(l.Target)!, l.Relative))]);

    private void OnVerified(MovedVerified verified, Turn turn)
    {
        if (!_entries.TryGetValue(verified.Entry, out var entry))
        {
            return;
        }

        if (verified.Keep is null && Decide(entry).Remove)
        {
            turn.Run(new RemoveSource(entry.Id, SourceOf(entry), entry.Options));
            return;
        }
        Busy(entry, false);
        if (verified.Keep is { } why)
        {
            Keep(entry, why, null, turn);
        }
        else
        {
            Evaluate(entry, turn);   // alguien empezó a leerlo mientras se comprobaba: se espera
        }

        SettleAll(entry, turn);
    }

    private void OnRemoved(SourceRemovalDone done, Turn turn)
    {
        if (!_entries.TryGetValue(done.Entry, out var entry))
        {
            return;
        }

        Busy(entry, false);
        if (done.Keep is { } why)
        {
            Keep(entry, why, done.Detail, turn);
        }
        else
        {
            foreach (var id in entry.Jobs)
            {
                if (_jobs.TryGetValue(id, out var job))
                {
                    job.Removed++;
                }
            }

            Forget(entry);
            turn.Publish(new SourceGone(entry.Jobs[0], entry.Path, entry.Options.Removal == SourceRemoval.Recycle));
        }
        SettleAll(entry, turn);
    }

    private void Keep(MoveEntry entry, ReasonCode why, string? detail, Turn turn)
    {
        Forget(entry);
        turn.Publish(new SourceStays(entry.Jobs[0], entry.Path, why, detail));
    }

    private void Forget(MoveEntry entry)
    {
        _entries.Remove(entry.Id);
        if (_bySource.TryGetValue(entry.Path, out var latest) && latest == entry)
        {
            _bySource.Remove(entry.Path);
        }
    }

    private void Busy(MoveEntry entry, bool busy)
    {
        entry.Busy = busy;
        foreach (var id in entry.Jobs)
        {
            if (_jobs.TryGetValue(id, out var job))
            {
                job.Busy += busy ? 1 : -1;
            }
        }
    }

    private void SettleAll(MoveEntry entry, Turn turn)
    {
        foreach (var id in entry.Jobs)
        {
            if (_jobs.TryGetValue(id, out var job))
            {
                Settle(id, job, turn, closing: false);
            }
        }
    }

    private static void Settle(JobId id, MoveJob job, Turn turn, bool closing)
    {
        if (!job.RanOut || (job.Busy > 0 && !closing))
        {
            return;
        }

        turn.Publish(new MovesSettled(id, job.Removed, job.Sources.Count - job.Removed));
    }
}
