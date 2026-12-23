using Xpress.Engine.Copy.Next;
using Xpress.Engine.Explorer.Copies;
using Xpress.Engine.Explorer.Devices;

namespace Xpress.Engine.Explorer.Views;

/// <summary>Junta lo que hay en el aparato con lo que se está copiando en él. Puro.</summary>
internal static class ListingRules
{
    /// <summary>Una carpeta: lo que tiene, y lo que aún no ha llegado.</summary>
    public static IEnumerable<Entry> Merge(string folder, IReadOnlyList<Item> items, CopiesIn copies, ViewOptions options, bool fromMemory)
    {
        var entries = Files(items, copies.Files, options.Hidden, fromMemory).ToDictionary(e => e.Path, Paths.Comparer);
        foreach (var inside in copies.Folders)
        {
            var path = Path.Combine(folder, inside.Name);
            entries[path] = (entries.GetValueOrDefault(path) ?? new Entry(path, true, 0, null)) with { Pending = inside.Pending, Failed = inside.Failed };
        }
        var words = NameRules.Words(options.Filter);
        return entries.Values.Where(e => NameRules.Matches(e.Name, words));
    }

    /// <summary>Cada cosa con el estado de su copia, y después lo que va hacia ahí y aún no está.</summary>
    /// <param name="fromMemory">Sin mirar el disco: si el motor dice que lo dejó ahí, está, aunque aún no se haya apuntado.</param>
    public static IEnumerable<Entry> Files(IEnumerable<Item> items, IReadOnlyList<CopyAt> copies, bool hidden, bool fromMemory)
    {
        var byPath = new Dictionary<string, CopyAt>(Paths.Comparer);
        foreach (var copy in copies) byPath[copy.Path] = copy;
        var seen = new HashSet<string>(Paths.Comparer);
        foreach (var item in items)
        {
            if (item.IsHidden && !hidden || Path.GetFileName(item.Path).Equals(Paths.SessionMarker, StringComparison.OrdinalIgnoreCase)) continue;
            var entry = new Entry(item.Path, item.IsFolder, item.Length, item.LastWriteUtc, item.IsHidden);
            if (!item.IsFolder && Paths.IsEngineFile(item.Path))
            {
                // El parcial de una copia viva se ve como su fichero.
                if (byPath.TryGetValue(FileOf(item.Path), out var own) && own.IsLive) continue;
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
            if ((copy.IsLive || fromMemory && copy.State == EntryState.Delivered) && !seen.Contains(copy.Path)) yield return new Entry(copy.Path, false, copy.Length, null, State: copy.State, Progress: copy.Progress);
    }

    /// <summary>El fichero de un parcial: «a.mkv» de «a.mkv.0a1b2c3d.xpart».</summary>
    private static string FileOf(string part) => Path.ChangeExtension(part[..^Paths.PartExtension.Length], null);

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
        if (sorted is not null) return [.. sorted.ThenBy(e => e.Name, NaturalOrder.Instance)];
        return [.. options.Descending ? folders.ThenByDescending(e => e.Name, NaturalOrder.Instance) : folders.ThenBy(e => e.Name, NaturalOrder.Instance)];
    }

    private static IOrderedEnumerable<Entry> By<T>(IOrderedEnumerable<Entry> entries, Func<Entry, T> key, bool descending) =>
        descending ? entries.ThenByDescending(key) : entries.ThenBy(key);
}
