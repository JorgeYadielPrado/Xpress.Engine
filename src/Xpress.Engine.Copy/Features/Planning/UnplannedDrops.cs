using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Jobs;
using Xpress.Engine.Copy.Features.Session;
using Xpress.Engine.Copy.Features.Transfers;

namespace Xpress.Engine.Copy.Features.Planning;

/// <summary>
/// Lo tirado que aún no está entero en la cola: espera a recorrerse, se recorre o se mira si cabe. Se apunta en la sesión tal como se
/// tiró; si no, una caída en ese rato lo perdería sin que nadie lo supiera.
/// </summary>
internal sealed class UnplannedDrops
{
    // Por tirada, cada recorrido suyo.
    private readonly Dictionary<JobId, SortedDictionary<long, IFact>> _waiting = [];

    public void Register(Routes routes)
    {
        routes.Fact<ScanOpened>((f, _) =>
        {
            if (!_waiting.TryGetValue(f.Job, out var drops))
            {
                _waiting[f.Job] = drops = [];
            }

            drops[f.Scan] = f.Drop;
        });
        routes.Fact<FilesTaken>((f, _) =>
        {
            if (f.Last && _waiting.TryGetValue(f.Job, out var drops) && drops.Remove(f.Scan) && drops.Count == 0)
            {
                _waiting.Remove(f.Job);
            }
        });
        routes.Fact<JobCancelled>((f, _) => _waiting.Remove(f.Job));
        routes.Fact<JobEnded>((f, _) => _waiting.Remove(f.Id));
        routes.Fact<TargetCancelled>((f, _) =>
        {
            foreach (var drops in _waiting.Values)
            {
                foreach (var (scan, drop) in drops.ToList())
                {
                    if (Without(drop, f.Target) is { } left)
                    {
                        drops[scan] = left;
                    }
                    else
                    {
                        drops.Remove(scan);
                    }
                }
            }
        });
        routes.Fact<Collecting>((f, _) =>
        {
            foreach (var drop in _waiting.OrderBy(w => w.Key.Value).SelectMany(w => w.Value.Values))
            {
                if (drop is PathsToPlan paths)
                {
                    f.Draft.Drops.Add(new DraftDrop(paths.Paths, [.. paths.Targets.Distinct().Select(t => (t, paths.Options.StructureFor(t)))], paths.Options));
                }
                else if (drop is FixedToPlan files)
                {
                    Collect(files, f.Draft);
                }
            }
        });
    }

    /// <summary>Lo tirado, sin ese destino. Null si no iba a ningún otro.</summary>
    private static IFact? Without(IFact drop, TargetId target)
    {
        switch (drop)
        {
            case PathsToPlan paths:
                List<TargetId> left = [.. paths.Targets.Where(t => t != target)];
                return left.Count == 0 ? null : paths with { Targets = left };
            case FixedToPlan files:
                List<TargetId> others = [.. files.Targets.Where(t => t != target)];
                return others.Count == 0 ? null : files with { Targets = others };
            default:
                return drop;
        }
    }

    /// <summary>De estos ya se sabe a dónde van: son pendientes como los demás.</summary>
    private static void Collect(FixedToPlan drop, SessionDraft draft)
    {
        foreach (var target in drop.Targets.Distinct())
        {
            draft.Of(target).Pending.AddRange(drop.Files.Where(file => file.Only?.Contains(target) != false)
                .Select(file => new SavedFile(file.Source, file.Relative, file.Known?.Length ?? 0, file.Known?.LastWriteUtc, file.Known?.Volume)));
        }
    }
}
