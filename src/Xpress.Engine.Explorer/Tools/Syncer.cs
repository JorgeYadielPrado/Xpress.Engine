using Xpress.Engine.Copy;
using Xpress.Engine.Explorer.Changes;

namespace Xpress.Engine.Explorer.Tools;

/// <summary>Iguala dos carpetas ya comparadas: borra lo que se dijo y el motor copia lo demás, a los dos lados a la vez si hace falta.</summary>
internal sealed class Syncer(Deleter deleter, Paster paster)
{
    public static IReadOnlyList<SyncStep> Plan(Comparison comparison, SyncWay way, bool deleteExtra) =>
        [.. comparison.All.Where(d => d.Kind != DifferenceKind.Same).Select(d => new SyncStep(d, SyncRules.ActionFor(d.Kind, way, deleteExtra)))];

    /// <exception cref="ArgumentException">Se pide borrar o copiar algo que en ese lado no estaba.</exception>
    public Operation Start(Comparison comparison, IReadOnlyList<SyncStep> steps, bool toTrash)
    {
        deleter.CheckTrash(toTrash);
        List<string> gone = [.. PathsOf(SyncAction.DeleteLeft, d => d.Left), .. PathsOf(SyncAction.DeleteRight, d => d.Right)];
        var deletes = gone.Count > 0 ? deleter.Check(gone) : [];
        var copies = Copies(SyncAction.CopyToRight, d => d.Left, comparison.Right).Concat(Copies(SyncAction.CopyToLeft, d => d.Right, comparison.Left)).ToList();
        return new Operation(OperationKind.Sync, [comparison.Left, comparison.Right], async (tally, cancel) =>
        {
            tally.Begin();
            // Primero se borra: lo que llega puede necesitar ese sitio.
            await deleter.DeleteAsync(deletes, new DeleteOptions { ToTrash = toTrash }, tally, cancel).ConfigureAwait(false);
            cancel.ThrowIfCancellationRequested();
            if (copies.Count > 0)
            {
                await paster.CopyEachAsync(copies, new PasteOptions { Existing = Existing.Replace }, tally, cancel).ConfigureAwait(false);
            }
        });

        IEnumerable<string> PathsOf(SyncAction action, Func<Difference, Entry?> side) => steps.Where(s => s.Action == action)
            .Select(s => side(s.Difference)?.Path ?? throw Texts.Error(m => new ArgumentException(m), TextKey.FileGone, s.Difference.Path));

        // Por carpeta a la que van: se mira una vez cada una.
        IEnumerable<(IReadOnlyList<string>, string)> Copies(SyncAction action, Func<Difference, Entry?> side, string to) => PathsOf(action, side)
            .Zip(steps.Where(s => s.Action == action), (path, step) => (path, Folder: FilePath.Parent(FilePath.Join(to, step.Difference.Path))!))
            .GroupBy(p => p.Folder, Paths.Comparer).Select(g => ((IReadOnlyList<string>)[.. g.Select(p => p.path)], g.Key));
    }
}
