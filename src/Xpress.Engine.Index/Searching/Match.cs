namespace Xpress.Engine.Index.Searching;

/// <summary>Un nombre encontrado, ya fuera del índice.</summary>
/// <param name="Path">Desde su sitio.</param>
internal sealed record Match(byte Rank, EntryKind Kind, byte[] Folded, string Name, string Path, long Length, long Modified)
{
    public Sortable ForOrder => new(Rank, Kind, Folded, Length, Modified);
}
