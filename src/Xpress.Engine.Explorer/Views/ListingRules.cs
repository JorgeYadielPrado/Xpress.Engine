using Xpress.Engine.Copy;
using Xpress.Engine.Explorer.Copies;
using Xpress.Engine.Explorer.Devices;

namespace Xpress.Engine.Explorer.Views;

/// <summary>Junta lo que hay en el aparato con lo que se está copiando en él. Puro.</summary>
internal static class ListingRules
{
    /// <summary>Una carpeta: lo que tiene, y lo que aún no ha llegado.</summary>
    public static IEnumerable<Entry> Merge(string folder, IReadOnlyList<Item> items, CopiesIn copies, ViewOptions options, bool fromMemory)
    {
        var entries = new Dictionary<string, Entry>(items.Count, Paths.Comparer);
        foreach (var entry in Files(items, copies.Files, options.Hidden, fromMemory))
        {
            entries.TryAdd(entry.Path, entry);   // puede llegar un fichero a donde hay una carpeta con su nombre: se ve lo que hay
        }

        foreach (var inside in copies.Folders)
        {
            var path = FilePath.Join(folder, inside.Name);
            entries[path] = (entries.GetValueOrDefault(path) ?? new Entry(path, true, 0, null)) with { Pending = inside.Pending, Failed = inside.Failed };
        }
        var filter = new NameFilter(options.Filter);
        return entries.Values.Where(e => filter.Matches(e.Name));
    }

    /// <summary>Encima, lo que se ha pedido cambiar y aún no está hecho.</summary>
    public static IEnumerable<Entry> Edited(string folder, IReadOnlyList<Entry> entries, IReadOnlyList<OpenEdit> edits)
    {
        if (edits.Count == 0)
        {
            return entries;
        }

        var here = entries.Select(e => e.Path).ToHashSet(Paths.Comparer);
        var coming = edits.Where(e => e.Kind == EntryEdit.Creating && !here.Contains(e.Path) && FilePath.Parent(e.Path) is { } above && Paths.Comparer.Equals(above, folder));
        return entries.Select(Mark).Concat(coming.Select(e => new Entry(e.Path, true, 0, null) { Edit = EntryEdit.Creating }));

        Entry Mark(Entry entry) => edits.FirstOrDefault(e => e.Kind == EntryEdit.Deleting ? FilePath.IsIn(e.Path, entry.Path) : e.Kind == EntryEdit.Renaming && Paths.Comparer.Equals(e.Path, entry.Path))
            is { } edit ? entry with { Edit = edit.Kind, NewName = edit.NewName } : entry;
    }

    /// <summary>Cada cosa con el estado de su copia, y después lo que va hacia ahí y aún no está.</summary>
    /// <param name="fromMemory">Sin mirar el disco: si el motor dice que lo dejó ahí, está, aunque aún no se haya apuntado.</param>
    public static IEnumerable<Entry> Files(IEnumerable<Item> items, IReadOnlyList<CopyAt> copies, bool hidden, bool fromMemory)
    {
        var byPath = new Dictionary<string, CopyAt>(Paths.Comparer);
        foreach (var copy in copies)
        {
            byPath[copy.Path] = copy;
        }

        var seen = new HashSet<string>(Paths.Comparer);
        foreach (var item in items)
        {
            if (item.IsHidden && !hidden || Paths.IsMarker(item.Path))
            {
                continue;
            }

            var entry = new Entry(item.Path, item.IsFolder, item.Length, item.LastWriteUtc, item.IsHidden);
            if (!item.IsFolder && Paths.IsEngineFile(item.Path))
            {
                // El parcial de una copia viva se ve como su fichero.
                if (byPath.TryGetValue(PartNames.FileOf(item.Path), out var own) && own.IsLive)
                {
                    continue;
                }

                yield return entry with { State = EntryState.Partial };
                continue;
            }
            if (item.IsFolder || !byPath.TryGetValue(item.Path, out var copy))
            {
                yield return entry;
                continue;
            }
            seen.Add(item.Path);
            yield return entry with { State = copy.State, Progress = copy.Progress };
        }
        foreach (var copy in byPath.Values)
        {
            if ((copy.IsLive || fromMemory && copy.State == EntryState.Delivered) && !seen.Contains(copy.Path))
            {
                yield return new Entry(copy.Path, false, copy.Length, null, State: copy.State, Progress: copy.Progress);
            }
        }
    }

    public static IReadOnlyList<Entry> Sort(IEnumerable<Entry> entries, ViewOptions options)
    {
        var folders = entries.OrderByDescending(e => e.IsFolder);
        var sorted = options.Sort switch
        {
            SortBy.Size => By(folders, e => e.Size ?? e.Length, options.Descending),
            SortBy.Date => By(folders, e => e.LastWriteUtc ?? DateTime.MaxValue, options.Descending),   // lo que aún no está será lo último en llegar
            SortBy.Kind => By(folders, e => e.IsFolder ? "" : Path.GetExtension(e.Name).ToUpperInvariant(), options.Descending),
            _ => null,
        };
        if (sorted is not null)
        {
            return [.. sorted.ThenBy(e => e.Name, NaturalOrder.Instance)];
        }

        return [.. options.Descending ? folders.ThenByDescending(e => e.Name, NaturalOrder.Instance) : folders.ThenBy(e => e.Name, NaturalOrder.Instance)];
    }

    private static IOrderedEnumerable<Entry> By<T>(IOrderedEnumerable<Entry> entries, Func<Entry, T> key, bool descending) =>
        descending ? entries.ThenByDescending(key) : entries.ThenBy(key);
}
