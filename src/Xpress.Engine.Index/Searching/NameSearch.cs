using System.Buffers;
using System.Text;
using Xpress.Engine.Index.Names;

namespace Xpress.Engine.Index.Searching;

/// <summary>
/// Busca en los nombres de un sitio. Todas las letras van seguidas y buscar unos bytes ahí lo hace el procesador de treinta en treinta: repasar dos
/// millones de nombres no necesita más índice que ese.
/// </summary>
internal sealed class NameSearch(SearchWords words, IndexQuery query, int most)
{
    private readonly Ordering _ordering = new(query.Order, query.Descending);

    /// <summary>Cuántos hay, y los primeros, sin ordenar entre ellos.</summary>
    public (int Total, List<Match> Matches) Run(NameStore store)
    {
        lock (store.Sync)
        {
            var marks = ArrayPool<byte>.Shared.Rent(store.Count + 1);
            try
            {
                Array.Clear(marks, 0, store.Count);
                for (var i = 0; i < words.Words.Length; i++)
                {
                    Mark(store, words.Words[i], (byte)(1 << i), marks);
                }

                for (var i = 0; i < words.Patterns.Length; i++)
                {
                    Mark(store, words.Patterns[i], (byte)(1 << (words.Words.Length + i)), marks);
                }

                return Take(store, marks);
            }
            finally { ArrayPool<byte>.Shared.Return(marks); }
        }
    }

    /// <summary>Apunta en cada nombre si lleva una palabra.</summary>
    private static void Mark(NameStore store, ReadOnlySpan<byte> word, byte bit, byte[] marks)
    {
        var letters = store.FoldedNames.AsSpan(0, store.FoldedAt[store.Count]);
        var (at, id) = (0, 0);
        while (letters[at..].IndexOf(word) is >= 0 and var next)
        {
            id = EntryAt(store, at + next, id);
            marks[id] |= bit;
            at = store.FoldedAt[id + 1];
        }
    }

    /// <summary>Apunta los que casan. Solo se miran enteros los que llevan su trozo más largo.</summary>
    private static void Mark(NameStore store, NamePattern pattern, byte bit, byte[] marks)
    {
        var letters = store.FoldedNames.AsSpan(0, store.FoldedAt[store.Count]);
        var id = 0;
        while (id < store.Count && letters[store.FoldedAt[id]..].IndexOf(pattern.Piece) is >= 0 and var next)
        {
            id = EntryAt(store, store.FoldedAt[id] + next, id);
            if (pattern.Matches(store.Folded(id)))
            {
                marks[id] |= bit;
            }

            id++;
        }
    }

    /// <summary>De quién es una letra. Se busca a saltos desde el último: casi siempre está cerca.</summary>
    private static int EntryAt(NameStore store, int letter, int from)
    {
        var step = 1;
        while (from + step < store.Count && store.FoldedAt[from + step] <= letter)
        {
            step *= 2;
        }

        var (low, high) = (from + step / 2, Math.Min(from + step, store.Count) - 1);
        while (low < high)
        {
            var middle = (low + high + 1) / 2;
            if (store.FoldedAt[middle] <= letter)
            {
                low = middle;
            }
            else
            {
                high = middle - 1;
            }
        }
        return low;
    }

    /// <summary>Una carpeta va siempre antes que lo de dentro: con una pasada, cada nombre sabe también las palabras de sus carpetas.</summary>
    private (int, List<Match>) Take(NameStore store, byte[] marks)
    {
        var best = new PriorityQueue<int, int>(Comparer<int>.Create((x, y) => _ordering.Compare(At(store, words, y), At(store, words, x))));
        var total = 0;
        for (var id = 0; id < store.Count; id++)
        {
            var own = marks[id];
            var parent = store.Parents[id];
            if (parent != NameStore.Root)
            {
                marks[id] |= marks[parent];
            }

            if ((own == 0 && !query.InPath) || marks[id] != words.All || !store.IsHere(id) || !IsWanted(store, id))
            {
                continue;
            }

            total++;
            if (best.Count < most)
            {
                best.Enqueue(id, id);
            }
            else
            {
                best.EnqueueDequeue(id, id);
            }
        }
        return (total, [.. best.UnorderedItems.Select(i => Out(store, i.Element))]);
    }

    private bool IsWanted(NameStore store, int id)
    {
        var (kind, length) = (store.KindOf(id), store.Lengths[id]);
        if (query.Kind is { } wanted && kind != wanted)
        {
            return false;
        }

        if (query.MinLength is null && query.MaxLength is null)
        {
            return true;
        }

        return kind != EntryKind.Folder && length >= (query.MinLength ?? 0) && length <= (query.MaxLength ?? long.MaxValue);
    }

    private static Sortable At(NameStore store, SearchWords words, int id) =>
        new(words.RankOf(store.Folded(id)), store.KindOf(id), store.Folded(id), store.Lengths[id], store.Times[id]);

    private Match Out(NameStore store, int id) =>
        new(words.RankOf(store.Folded(id)), store.KindOf(id), store.Folded(id).ToArray(), Encoding.UTF8.GetString(store.Name(id)), store.PathOf(id), store.Lengths[id], store.Times[id]);
}
