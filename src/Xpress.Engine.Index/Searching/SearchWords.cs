using System.Text;
using Xpress.Engine.Index.Names;

namespace Xpress.Engine.Index.Searching;

/// <summary>Lo escrito, listo para buscar: doblado y por palabras.</summary>
internal sealed class SearchWords
{
    /// <summary>Cada palabra es un bit de un byte; con más, sobran.</summary>
    private const int _most = 8;

    public SearchWords(string text)
    {
        var words = NameFold.Of(text).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Distinct().Take(_most).ToArray();
        var plain = words.Where(word => !NamePattern.Is(word)).ToArray();
        Words = [.. plain.Select(Encoding.UTF8.GetBytes)];
        Patterns = [.. words.Where(NamePattern.Is).Select(word => new NamePattern(word))];
        Phrase = Encoding.UTF8.GetBytes(string.Join(' ', plain));
        All = (byte)((1 << words.Length) - 1);
    }

    /// <summary>Las que basta con que estén en el nombre.</summary>
    public byte[][] Words { get; }

    /// <summary>Las que llevan comodines.</summary>
    public NamePattern[] Patterns { get; }

    public byte[] Phrase { get; }

    /// <summary>Todos los bits: están todas.</summary>
    public byte All { get; }

    /// <summary>Cuánto se parece un nombre a lo escrito: 0 es él mismo, 1 empieza así, 2 todas empiezan palabra y 3, lo demás.</summary>
    public byte RankOf(ReadOnlySpan<byte> folded)
    {
        if (Words.Length == 0)
        {
            return 0;   // solo comodines: todos casan igual
        }

        if (folded.StartsWith(Phrase))
        {
            return folded.Length == Phrase.Length || folded[Phrase.Length..].LastIndexOf((byte)'.') == 0 ? (byte)0 : (byte)1;
        }

        foreach (var word in Words)
        {
            if (!StartsAWord(folded, word))
            {
                return 3;
            }
        }

        return 2;
    }

    private static bool StartsAWord(ReadOnlySpan<byte> name, ReadOnlySpan<byte> word)
    {
        for (var from = 0; name[from..].IndexOf(word) is >= 0 and var at; from += at + 1)
        {
            if (from + at == 0 || !IsLetter(name[from + at - 1]))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Lo que no es ASCII es una letra de otro alfabeto.</summary>
    private static bool IsLetter(byte letter) => letter >= 0x80 || char.IsAsciiLetterOrDigit((char)letter);
}
