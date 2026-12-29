using Xpress.Engine.Copy;
using Xpress.Engine.Explorer.Changes;
using Xpress.Engine.Explorer.Devices;

namespace Xpress.Engine.Explorer.Copies;

/// <summary>
/// Quitar tirando: lo contrario de una tirada. Dónde habría caído cada fichero lo dice el motor, con su misma regla; aquí se mira si lo que hay es ese
/// fichero y se quita.
/// </summary>
internal sealed class DropRemover(CopyEngine engine, DeviceTable devices, CopyGuard guard, Deleter deleter)
{
    /// <summary>Qué se quitaría de cada destino. No toca nada.</summary>
    public async Task<IReadOnlyList<RemovalPlan>> PlanAsync(IReadOnlyList<string> paths, IReadOnlyList<CopyTarget> from, CopyOptions options, CancellationToken cancel)
    {
        List<RemovalPlan> plans = [];
        foreach (var places in await engine.Preview.PlacesAsync(paths, from, options, cancel).ConfigureAwait(false))
        {
            cancel.ThrowIfCancellationRequested();
            try
            {
                plans.Add(places.Root is { } root ? await PlanAsync(places, FilePath.Full(root), options.IdenticalTolerance, cancel).ConfigureAwait(false) : Refused(places, Texts.Format(TextKey.NotConnected)));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { plans.Add(Refused(places, e.Message)); }
        }
        return plans;

        static RemovalPlan Refused(DropPlaces places, string why) => new(places.Target.Id, places.Root ?? "", "", [], [], 0, [], [], why);
    }

    private async Task<RemovalPlan> PlanAsync(DropPlaces places, string root, TimeSpan tolerance, CancellationToken cancel)
    {
        List<Entry> same = [], different = [];
        var missing = 0;
        // Dos ficheros de la tirada pueden caer en el mismo sitio («solo ficheros»): basta con que sea uno de ellos.
        foreach (var folder in places.Files.GroupBy(f => FilePath.Join(root, f.Path), Paths.Comparer).GroupBy(f => FilePath.Parent(f.Key)!, Paths.Comparer))
        {
            cancel.ThrowIfCancellationRequested();
            var device = devices.Of(folder.Key);
            var there = (await device.ListAsync(folder.Key).ConfigureAwait(false) ?? []).Where(i => !i.IsFolder)
                .DistinctBy(i => Paths.Fold(i.Path), Paths.Comparer).ToDictionary(i => Paths.Fold(i.Path), Paths.Comparer);
            foreach (var file in folder)
            {
                if (!there.TryGetValue(Paths.Fold(file.Key), out var item))
                {
                    missing++;
                }
                // Tirado desde el propio destino: ese no lo dejó la tirada, es el original.
                else
                {
                    (file.All(f => !Paths.Comparer.Equals(f.Source, file.Key)) && file.Any(f => IsSame(f, item, device.Traits.KeepsDate)) ? same : different)
                    .Add(new Entry(item.Path, false, item.Length, item.LastWriteUtc, item.IsHidden));
                }
            }
        }
        bool IsSame(PlacedFile place, Item item, bool byDate) =>
            byDate ? new Stamp(place.Length, place.LastWriteUtc).IsSame(new Stamp(item.Length, item.LastWriteUtc), tolerance) : place.Length == item.Length;

        var asked = places.Files.Select(f => f.Path).ToHashSet(Paths.Comparer);
        var work = (await places.Target.WorkAsync().ConfigureAwait(false)).Where(w => w.State != WorkState.Done && asked.Contains(w.Path)).Select(w => new PendingCopy(w.Id, FilePath.Join(root, w.Path)));
        return new RemovalPlan(places.Target.Id, root, FilePath.Join(root, places.Folder), same, different, missing, [.. work], [.. places.Unread.Select(u => new ChangeFailure(u.Path, u.Reason))]);
    }

    /// <exception cref="InvalidOperationException">De alguno no se puede quitar nada.</exception>
    public Operation Start(IReadOnlyList<RemovalPlan> plans)
    {
        if (plans.FirstOrDefault(p => p.Problem is not null) is { } refused)
        {
            throw new InvalidOperationException(refused.Problem);
        }

        return new Operation(OperationKind.Remove, [.. plans.Select(p => p.Root)], (tally, cancel) => Task.WhenAll(plans.Select(p => RemoveAsync(p, tally, cancel))));
    }

    private async Task RemoveAsync(RemovalPlan plan, Tally tally, CancellationToken cancel)
    {
        tally.Begin();
        try
        {
            if (plan.InWork.Count > 0)
            {
                await engine.Target(plan.Target).RemoveFromWorkAsync([.. plan.InWork.Select(w => w.Id)]).ConfigureAwait(false);
                // Lo que se copiaba tarda un momento en soltar su parcial.
                await using (await guard.AskAsync([.. plan.InWork.Select(w => w.Path)], cancel, waitForOpen: true).ConfigureAwait(false))
                { }
            }
            // Lo que iba en camino pudo acabar justo antes de cancelarse: también es de la tirada. Lo distinto, no.
            var stays = plan.Different.Select(d => d.Path).ToHashSet(Paths.Comparer);
            List<string> paths = [.. plan.Files.Select(f => f.Path).Concat(plan.InWork.Select(w => w.Path).Where(p => !stays.Contains(p))).Distinct(Paths.Comparer)];
            if (paths.Count > 0)
            {
                await deleter.DeleteAsync(paths, new DeleteOptions { CleanUpTo = plan.Folder }, tally, cancel).ConfigureAwait(false);
            }
        }
        catch (Exception e) when (e is IOException or InvalidOperationException)
        {
            tally.Failed(plan.Root, e.Message, files: 0);   // lo de este destino; lo de los demás sigue
        }
    }
}
