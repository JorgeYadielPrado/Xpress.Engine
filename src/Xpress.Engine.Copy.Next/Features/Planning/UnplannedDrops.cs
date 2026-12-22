using Xpress.Engine.Copy.Next.Core;
using Xpress.Engine.Copy.Next.Features.Jobs;
using Xpress.Engine.Copy.Next.Features.Session;
using Xpress.Engine.Copy.Next.Features.Transfers;

namespace Xpress.Engine.Copy.Next.Features.Planning;

/// <summary>
/// Lo tirado que aún no está entero en la cola: espera a recorrerse, se recorre o se mira si cabe. Se apunta en la sesión tal como se
/// tiró; si no, una caída en ese rato lo perdería sin que nadie lo supiera.
/// </summary>
internal sealed class UnplannedDrops
{
    // Por tirada, en el orden en que se pidió: así acaban también.
    private readonly Dictionary<JobId, Queue<IFact>> _waiting = [];

    public void Register(Routes routes)
    {
        routes.Fact<PathsToPlan>((f, _) => Add(f.Id, f));
        routes.Fact<FixedToPlan>((f, _) => Add(f.Id, f));
        routes.Fact<FilesTaken>((f, _) =>
        {
            if (f.Last && _waiting.TryGetValue(f.Job, out var drops) && drops.TryDequeue(out var _) && drops.Count == 0) _waiting.Remove(f.Job);
        });
        routes.Fact<JobCancelled>((f, _) => _waiting.Remove(f.Job));
        routes.Fact<JobEnded>((f, _) => _waiting.Remove(f.Id));
        routes.Fact<Collecting>((f, _) =>
        {
            foreach (var drop in _waiting.OrderBy(w => w.Key.Value).SelectMany(w => w.Value))
            {
                if (drop is PathsToPlan paths) f.Draft.Drops.Add(new DraftDrop(paths.Paths, [.. paths.Targets.Distinct().Select(t => (t, paths.Options.StructureFor(t)))], paths.Options));
                else if (drop is FixedToPlan files) Collect(files, f.Draft);
            }
        });
    }

    private void Add(JobId job, IFact drop)
    {
        if (!_waiting.TryGetValue(job, out var drops)) _waiting[job] = drops = new Queue<IFact>();
        drops.Enqueue(drop);
    }

    /// <summary>De estos ya se sabe a dónde van: son pendientes como los demás.</summary>
    private static void Collect(FixedToPlan drop, SessionDraft draft)
    {
        foreach (var target in drop.Targets.Distinct())
            draft.Of(target).Pending.AddRange(drop.Files.Where(file => file.Only?.Contains(target) != false)
                .Select(file => new SavedFile(file.Source, file.Relative, file.Known?.Length ?? 0, file.Known?.LastWriteUtc, file.Known?.Volume)));
    }
}
