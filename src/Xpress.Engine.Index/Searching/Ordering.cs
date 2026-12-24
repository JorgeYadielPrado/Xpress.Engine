using Xpress.Engine.Index.Names;

namespace Xpress.Engine.Index.Searching;

/// <summary>Lo que decide el orden de lo encontrado, venga del índice o ya sacado de él.</summary>
internal readonly ref struct Sortable(byte rank, EntryKind kind, ReadOnlySpan<byte> folded, long length, long modified)
{
    public readonly byte Rank = rank;
    public readonly EntryKind Kind = kind;
    public readonly ReadOnlySpan<byte> Folded = folded;
    public readonly long Length = length;
    public readonly long Modified = modified;
}

/// <summary>En qué orden sale lo encontrado. A igualdad, por el nombre.</summary>
internal sealed class Ordering(FoundOrder order, bool descending)
{
    public int Compare(in Sortable x, in Sortable y)
    {
        var first = order switch
        {
            FoundOrder.Length => x.Length.CompareTo(y.Length),
            FoundOrder.Modified => x.Modified.CompareTo(y.Modified),
            FoundOrder.Name => NameOrder.Compare(x.Folded, y.Folded),
            _ => ByLikeness(x, y),
        };
        return first != 0 ? descending ? -first : first : NameOrder.Compare(x.Folded, y.Folded);
    }

    private static int ByLikeness(in Sortable x, in Sortable y)
    {
        var byRank = x.Rank.CompareTo(y.Rank);
        return byRank != 0 ? byRank : (y.Kind == EntryKind.Folder).CompareTo(x.Kind == EntryKind.Folder);
    }
}
