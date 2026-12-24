namespace Xpress.Engine.Index.Names;

/// <summary>Qué es un fichero, por su extensión.</summary>
internal static class EntryKinds
{
    private static readonly Dictionary<string, EntryKind>.AlternateLookup<ReadOnlySpan<char>> _known = Table();

    public static EntryKind Of(ReadOnlySpan<byte> folded)
    {
        var dot = folded.LastIndexOf((byte)'.');
        if (dot <= 0 || folded.Length - dot - 1 is 0 or > 5)
        {
            return EntryKind.Other;
        }

        Span<char> extension = stackalloc char[folded.Length - dot - 1];
        for (var i = 0; i < extension.Length; i++)
        {
            extension[i] = (char)folded[dot + 1 + i];
        }

        return _known.TryGetValue(extension, out var kind) ? kind : EntryKind.Other;
    }

    private static Dictionary<string, EntryKind>.AlternateLookup<ReadOnlySpan<char>> Table()
    {
        var table = new Dictionary<string, EntryKind>(StringComparer.Ordinal);
        Add(EntryKind.Video, "3gp avi divx flv m2ts m4v mkv mov mp4 mpeg mpg mts ogv rmvb ts vob webm wmv");
        Add(EntryKind.Audio, "aac aiff alac ape flac m4a mid mp3 ogg opus wav wma");
        Add(EntryKind.Image, "bmp gif heic jpeg jpg png raw svg tif tiff webp");
        return table.GetAlternateLookup<ReadOnlySpan<char>>();

        void Add(EntryKind kind, string extensions)
        {
            foreach (var extension in extensions.Split(' '))
            {
                table[extension] = kind;
            }
        }
    }
}
