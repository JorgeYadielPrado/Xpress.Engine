using Xpress.Engine.Copy;
using Xpress.Engine.Explorer.Copies;
using Xpress.Engine.Explorer.Devices;

namespace Xpress.Engine.Explorer.Changes;

/// <summary>
/// Pasa cosas de un panel a otro. Mover dentro de un disco es cambiar de sitio, al momento; todo lo demás lo copia el motor: a varios
/// discos leyendo una vez, sin que uno lento frene a los otros.
/// </summary>
internal sealed class Paster(DeviceTable devices, CopyGuard guard, CopySender sender, ApartSender apart, PastePlanner planner)
{
    public Operation Start(IReadOnlyList<string> paths, IReadOnlyList<string> folders, PasteOptions options)
    {
        var (items, to) = (Requested.Outermost(paths), Requested.Each(folders));
        foreach (var item in items)
        {
            Requested.NotWholeDisk(devices, item);
            if (to.Any(folder => FilePath.IsIn(item, folder)))
            {
                throw Texts.Error(m => new ArgumentException(m), TextKey.InsideItself, FilePath.Name(item));
            }
        }

        if (options.Apart != Apart.No && options.Move)
        {
            throw Texts.Error(m => new ArgumentException(m), TextKey.ApartOnlyCopies);
        }

        return new Operation(options.Apart != Apart.No ? OperationKind.Apart : options.Move ? OperationKind.Move : OperationKind.Copy, items, async (tally, cancel) =>
        {
            if (options.Apart == Apart.No)
            {
                tally.Begin();
            }

            var here = options.Move && to.Count == 1 ? items.Where(i => devices.Of(i) == devices.Of(to[0])).ToHashSet(Paths.Comparer) : [];
            // De dos discos y con el mismo nombre: o los reparte un solo plan, o el segundo mira cuando el primero ya está.
            var both = PastePlanner.Repeated(items);
            both.IntersectWith(items.Where(i => !here.Contains(i)).Select(i => Paths.Fold(FilePath.Name(i))));
            if (options.Existing != Existing.KeepBoth)
            {
                here.RemoveWhere(i => both.Contains(Paths.Fold(FilePath.Name(i))));
            }

            var moving = MoveHereAsync([.. items.Where(here.Contains)], to[0], options, tally, cancel);
            if (both.Count > 0)
            {
                await moving.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }

            await Task.WhenAll(moving, CopyAsync([.. items.Where(i => !here.Contains(i))], to, options, tally, cancel)).ConfigureAwait(false);
        })
        {
            Folders = to,
        };
    }

    /// <summary>Dentro del mismo disco: no se copia nada.</summary>
    private async Task MoveHereAsync(IReadOnlyList<string> items, string folder, PasteOptions options, Tally tally, CancellationToken cancel)
    {
        if (items.Count == 0)
        {
            return;
        }

        var device = devices.Of(folder);
        var plan = await planner.PlanAsync(items, folder, options, whole: true, tally, cancel).ConfigureAwait(false);
        if (plan.Pieces.Count == 0 && plan.EmptyFolders.Count == 0)
        {
            return;
        }

        await using var permit = await guard.AskAsync([.. items, .. plan.Pieces.Select(p => p.To)], cancel).ConfigureAwait(false);
        await device.EnsureFolderAsync(folder).ConfigureAwait(false);
        await CreateEmptyAsync([plan], tally, cancel).ConfigureAwait(false);
        foreach (var (item, to) in plan.Pieces)
        {
            cancel.ThrowIfCancellationRequested();
            try
            {
                await device.MoveAsync(item, to, options.Existing == Existing.Replace && !item.IsFolder).ConfigureAwait(false);
                permit.Renamed(item.Path, to);
                tally.Done(item.Length);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { tally.Failed(item.Path, e.Message, files: 1); }
        }
        await RemoveEmptiedAsync(plan).ConfigureAwait(false);
    }

    private async Task CopyAsync(IReadOnlyList<string> items, IReadOnlyList<string> folders, PasteOptions options, Tally tally, CancellationToken cancel)
    {
        if (items.Count == 0)
        {
            return;
        }

        var plans = await CopyEachAsync([.. folders.Select(f => (items, f))], options, tally, cancel).ConfigureAwait(false);
        cancel.ThrowIfCancellationRequested();
        if (!options.Move)
        {
            return;
        }

        try
        {
            await using (await guard.AskAsync(items, cancel).ConfigureAwait(false))
            {
                await RemoveEmptiedAsync(plans[0]).ConfigureAwait(false);
            }
        }
        catch (InvalidOperationException)
        {
            return;   // se vuelve a copiar algo ahí: las carpetas hacen falta
        }
    }

    /// <summary>Copia unas cosas a unas carpetas y otras a otras, todo en la misma tirada. Contesta lo que decidió para cada carpeta.</summary>
    public async Task<IReadOnlyList<PastePlan>> CopyEachAsync(IReadOnlyList<(IReadOnlyList<string> Items, string Folder)> each, PasteOptions options, Tally tally, CancellationToken cancel)
    {
        List<PastePlan> plans = [];
        foreach (var (items, folder) in each)
        {
            plans.Add(await planner.PlanAsync(items, folder, options, whole: false, tally, cancel).ConfigureAwait(false));
        }

        IReadOnlyList<(Item, string)> pieces = [.. plans.SelectMany(p => p.Pieces)];
        if (options.Apart != Apart.No)
        {
            await apart.SendAsync(pieces, options.Apart, tally, cancel).ConfigureAwait(false);   // las vacías, después: antes de su momento no se toca nada
            await CreateEmptyAsync(plans, tally, cancel).ConfigureAwait(false);
            return plans;
        }

        await CreateEmptyAsync(plans, tally, cancel).ConfigureAwait(false);
        await sender.SendAsync(pieces, options.Move, tally, cancel).ConfigureAwait(false);
        return plans;
    }

    private async Task CreateEmptyAsync(IReadOnlyList<PastePlan> plans, Tally tally, CancellationToken cancel)
    {
        foreach (var empty in plans.SelectMany(p => p.EmptyFolders))
        {
            cancel.ThrowIfCancellationRequested();
            try
            {
                await devices.Of(empty).EnsureFolderAsync(empty).ConfigureAwait(false);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { tally.Failed(empty, e.Message, files: 0); }
        }
    }

    /// <summary>Las carpetas del origen, de las más hondas a las de arriba. La que aún tiene algo, se queda.</summary>
    private async Task RemoveEmptiedAsync(PastePlan plan)
    {
        foreach (var folder in Enumerable.Reverse(plan.SourceFolders))
        {
            try
            {
                await devices.Of(folder.Path).DeleteAsync(folder).ConfigureAwait(false);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
        }
    }
}
