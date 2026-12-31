using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Jobs;
using Xpress.Engine.Copy.Features.Session;

namespace Xpress.Engine.Copy;

/// <summary>
/// Sigue una sesión guardada. Mira en los discos dónde está ahora cada destino (su marca lo dice, en su ruta de
/// antes o en otra ya registrada) y lo pide al coordinador: destinos, lo que tenían, lo que falta, lo que se
/// movía y lo que faltaba por recorrer. El que no esté espera desconectado, y sigue solo cuando aparezca.
/// </summary>
internal sealed class SessionRestorer(ProbeKit kit, IDevices devices, JobStarter jobs, bool recycles)
{
    /// <summary>La tirada con lo que faltaba y, detrás, una por cada cosa tirada que no se llegó a recorrer.</summary>
    public async Task<IReadOnlyList<CopyJob>> RestoreAsync(SavedSession session)
    {
        var found = await FindAsync(session).ConfigureAwait(false);
        var ids = await kit.Inbox.AskAsync(new RestoreTargets(found)).ConfigureAwait(false);
        var bySession = new Dictionary<Guid, TargetId>();
        for (var i = 0; i < ids.Count; i++)
        {
            bySession[session.Targets[i].Session] = ids[i];
        }

        var job = jobs.Open();
        kit.Inbox.Post(new RestoreMoves(job.Id, [.. session.Moves.Select(m => new RestoredMove(m,
            [.. m.Legs.Where(l => bySession.ContainsKey(l.Session)).Select(l => (bySession[l.Session], l.Path, l.Done))],
            Lost: !m.Legs.All(l => bySession.ContainsKey(l.Session)) || (m.Options.Removal == SourceRemoval.Recycle && !recycles)))]));

        // Un mismo fichero para varios destinos va junto: se lee una vez para todos.
        var pending = session.Targets.SelectMany((t, i) => t.Pending.Select(f => (Target: ids[i], File: f)))
            .GroupBy(p => (p.File.Source, p.File.Path))
            .Select(g =>
            {
                var file = g.First().File;
                return new FixedFile(file.Source, file.Path, [.. g.Select(p => p.Target).Distinct()],
                    new KnownSource(file.Length, file.LastWriteUtc ?? default, file.Volume));
            }).ToList();
        var options = new CopyOptions { Move = session.Moves.Count > 0 ? new MoveOptions() : null };
        kit.Inbox.Post(new StartFixedJob(job.Id, pending, [.. ids.Distinct()], options));
        return [job, .. session.Drops.Select(d => Again(d, bySession)).OfType<CopyJob>()];
    }

    /// <summary>Como si se tirara ahora, con lo que se pidió entonces: lo que ya esté o ya vaya en camino no se repite.</summary>
    private CopyJob? Again(SavedDrop drop, Dictionary<Guid, TargetId> bySession)
    {
        var structures = drop.Targets.Where(t => bySession.ContainsKey(t.Session)).DistinctBy(t => t.Session).ToDictionary(t => bySession[t.Session], t => t.Structure);
        if (structures.Count == 0 || drop.Paths.Count == 0)
        {
            return null;
        }
        // Un origen solo se quita si todos sus destinos se pueden seguir y hay cómo quitarlo.
        var canMove = structures.Count == drop.Targets.Count && (drop.Options.Move?.Removal != SourceRemoval.Recycle || recycles);
        var job = jobs.Open();
        kit.Inbox.Post(new StartJob(job.Id, drop.Paths, [.. structures.Keys],
            drop.Options with { StructureOf = id => structures.GetValueOrDefault(id), Move = canMove ? drop.Options.Move : null }));
        return job;
    }

    /// <summary>Dónde está cada destino. Lo que no contesta a tiempo no está.</summary>
    private async Task<IReadOnlyList<FoundTarget>> FindAsync(SavedSession session)
    {
        var empty = await kit.Inbox.AskAsync(new GetEmptyRoots()).ConfigureAwait(false);
        var looked = await Task.WhenAll(session.Targets.Select(t => t.Root).Concat(empty.Select(e => e.Root)).Distinct(Paths.Comparer).Select(async root =>
            (Root: root, Seen: (await kit.TryAsync(() => devices.At(root).Presence.RootExists(root) ? devices.At(root).Marker.Look(root) : new MarkerSeen(false, null)).ConfigureAwait(false)).Value)))
            .ConfigureAwait(false);
        var found = new List<FoundTarget>();
        foreach (var target in session.Targets)
        {
            var identity = DeviceIdentity.From(target.Identity);
            var root = looked.FirstOrDefault(l => IsIt(l.Seen, IdentityAt(l.Root))).Root;
            // Sin marca nunca, o estropeada: en su ruta, sin la de otro y con ficheros suyos.
            if (root is null && looked.Any(l => Paths.Comparer.Equals(l.Root, target.Root) && l.Seen is { Read: true, Session: null } seen && (!target.HadMarker || seen.Damaged)))
            {
                var there = await kit.TryAsync(() => devices.At(target.Root).HasAny(target.Root, [.. target.Delivered.Select(d => (d.Path, d.Length))])).ConfigureAwait(false);
                if (there.Value)
                {
                    root = target.Root;
                }
            }
            found.Add(new FoundTarget(target, root, looked.FirstOrDefault(l => l.Root == root).Seen));

            // Su uuid o, si uno de los dos no lo tiene, su marca o sus números de serie.
            bool IsIt(MarkerSeen seen, DeviceIdentity its) => seen.Uuid is { } uuid && target.Uuid is { } known
                ? uuid == known && !identity.IsAnotherVolume(its)
                : seen.Session == target.Session || (seen.Read && identity.IsSameDisk(its));
        }
        return found;

        DeviceIdentity IdentityAt(string root) => empty.FirstOrDefault(e => Paths.Comparer.Equals(e.Root, root)).Identity ?? DeviceIdentity.Empty;
    }
}
