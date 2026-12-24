using System.Text;

namespace Xpress.Engine.Index.Names;

/// <summary>Lo leído de una carpeta, antes de pasarlo al índice de una vez.</summary>
internal sealed class NameBatch
{
    private byte[] _names = new byte[16 * 1024];
    private byte[] _folded = new byte[16 * 1024];
    private int _used;

    public List<Item> Items { get; } = [];

    /// <param name="At">Dónde empiezan sus dos nombres: van a la par.</param>
    public readonly record struct Item(int At, ushort Length, ushort FoldedLength, EntryKind Kind, long Bytes, long Modified);

    public int NamesLength => Items.Sum(i => i.Length);

    public ReadOnlySpan<byte> Name(in Item item) => _names.AsSpan(item.At, item.Length);

    public ReadOnlySpan<byte> Folded(in Item item) => _folded.AsSpan(item.At, item.FoldedLength);

    public string Text(in Item item) => Encoding.UTF8.GetString(Name(item));

    public void Clear()
    {
        Items.Clear();
        _used = 0;
    }

    /// <param name="modified">En tics de UTC.</param>
    public void Add(ReadOnlySpan<byte> name, bool isFolder, long bytes, long modified)
    {
        if (_used + name.Length > _names.Length)
        {
            var size = Math.Max(_names.Length * 2, _used + name.Length);
            Array.Resize(ref _names, size);
            Array.Resize(ref _folded, size);
        }
        name.CopyTo(_names.AsSpan(_used));
        var folded = NameFold.Into(name, _folded.AsSpan(_used, name.Length));
        var kind = isFolder ? EntryKind.Folder : EntryKinds.Of(_folded.AsSpan(_used, folded));
        Items.Add(new Item(_used, (ushort)name.Length, (ushort)folded, kind, isFolder ? 0 : bytes, modified));
        _used += name.Length;
    }

    public void Add(string name, bool isFolder, long bytes, long modified) => Add(Encoding.UTF8.GetBytes(name), isFolder, bytes, modified);
}
