using System.Text.RegularExpressions;
using Xpress.Engine.Copy;
using Xpress.Engine.Explorer.Changes;
using Xpress.Engine.Explorer.Copies;
using Xpress.Engine.Explorer.Devices;

namespace Xpress.Engine.Explorer.Tools;

/// <summary>Cambia muchos nombres: dice antes cómo quedarían, y luego lo hace, también si unos se pasan el nombre a otros.</summary>
internal sealed class BatchRenamer(DeviceTable devices, CopyGuard guard)
{
    /// <summary>Cómo quedaría cada uno, en su orden. No cambia nada.</summary>
    public Task<IReadOnlyList<RenameStep>> PreviewAsync(IReadOnlyList<string> paths, RenameRule rule)
    {
        var rules = new RenameRules(rule);
        return CheckAsync(Requested.Each(paths), (item, i) => Step(rules, item, i));
    }

    /// <summary>Cuáles de esos nombres, puestos a mano o por otro programa, no se puede y por qué. No cambia nada.</summary>
    public Task<IReadOnlyList<RenameStep>> CheckAsync(IReadOnlyList<RenameStep> wanted)
    {
        var names = new Dictionary<string, string>(Paths.Comparer);
        foreach (var step in wanted)
        {
            names[FilePath.Full(step.Path)] = step.NewName.Trim();
        }

        return CheckAsync(Requested.Each([.. names.Keys]), (item, _) => Step(item.Path, names[item.Path]));
    }

    private async Task<IReadOnlyList<RenameStep>> CheckAsync(IReadOnlyList<string> all, Func<Item, int, RenameStep> stepOf)
    {
        var steps = new RenameStep[all.Count];
        for (var i = 0; i < all.Count; i++)
        {
            Requested.NotWholeDisk(devices, all[i]);
            steps[i] = await devices.Of(all[i]).CheckAsync(all[i]).ConfigureAwait(false) is { } item ? stepOf(item, i)
                : new RenameStep(all[i], FilePath.Name(all[i]), Texts.Format(TextKey.FileGone, FilePath.Name(all[i])));
        }
        foreach (var folder in Enumerable.Range(0, steps.Length).GroupBy(i => FilePath.Parent(steps[i].Path)!, Paths.Comparer))
        {
            var there = await devices.Of(folder.Key).ListAsync(folder.Key).ConfigureAwait(false) ?? [];
            MarkTaken(steps, [.. folder], there.Select(i => FilePath.Name(i.Path)));
        }
        return steps;
    }

    private static RenameStep Step(RenameRules rules, Item item, int index)
    {
        try
        {
            return Step(item.Path, rules.NameOf(item, index));
        }
        catch (RegexMatchTimeoutException) { return new RenameStep(item.Path, FilePath.Name(item.Path), Texts.Format(TextKey.InvalidRule)); }
    }

    private static RenameStep Step(string path, string name) => new(path, name, Requested.NameProblem(name));

    /// <summary>Marca los que chocan con otro. Uno que no se puede se queda con su nombre, y eso puede chocar con el de otro: se repite hasta que cuadre.</summary>
    private static void MarkTaken(RenameStep[] steps, IReadOnlyList<int> here, IEnumerable<string> names)
    {
        var there = names.ToHashSet(Paths.Comparer);
        for (var again = true; again;)
        {
            again = false;
            var leaving = here.Where(Leaves).Select(i => FilePath.Name(steps[i].Path)).ToHashSet(Paths.Comparer);
            var taken = new FreeNames(there.Where(n => !leaving.Contains(n)));
            foreach (var i in here.Where(Leaves))
            {
                if (!taken.IsTaken(steps[i].NewName))
                {
                    taken.Take(steps[i].NewName, isFolder: true);
                }
                else
                {
                    steps[i] = steps[i] with { Problem = Texts.Format(TextKey.AlreadyExists, steps[i].NewName) };
                    again = true;
                }
            }
        }

        bool Leaves(int i) => steps[i].Problem is null && !steps[i].IsSame;
    }

    /// <summary>Hace los que se pueden. Los demás se dejan.</summary>
    public Operation Start(IReadOnlyList<RenameStep> steps)
    {
        List<RenameStep> todo = [.. steps.Where(s => s.Problem is null && !s.IsSame).Select(s => new RenameStep(FilePath.Full(s.Path), Requested.Name(s.NewName))).DistinctBy(s => s.Path, Paths.Comparer)];
        foreach (var step in todo)
        {
            Requested.NotWholeDisk(devices, step.Path);
        }

        return new Operation(OperationKind.Rename, [.. todo.Select(s => s.Path)], async (tally, cancel) =>
        {
            tally.Begin();
            tally.Expect(todo.Count);
            // De las carpetas más hondas a las de arriba: si se cambia también la que los contiene, su ruta aún vale.
            foreach (var folder in todo.GroupBy(s => FilePath.Parent(s.Path)!, Paths.Comparer).OrderByDescending(g => g.Key.Length))
            {
                await RenameInAsync(folder.Key, [.. folder], tally, cancel).ConfigureAwait(false);
            }
        });
    }

    private async Task RenameInAsync(string folder, List<RenameStep> steps, Tally tally, CancellationToken cancel)
    {
        var (device, spare) = (devices.Of(folder), FilePath.Join(folder, $"{Guid.NewGuid():N}"));
        try
        {
            await using var permit = await guard.AskAsync([spare, .. steps.Select(s => s.Path), .. steps.Select(s => FilePath.Join(folder, s.NewName))], cancel).ConfigureAwait(false);
            await new RenameRun(device, permit, tally).RunAsync(folder, steps, spare, cancel).ConfigureAwait(false);
        }
        catch (InvalidOperationException e)
        {
            foreach (var step in steps)
            {
                tally.Failed(step.Path, e.Message, files: 1);   // algo de ahí se copia: no se toca nada de esa carpeta
            }
        }
    }
}
