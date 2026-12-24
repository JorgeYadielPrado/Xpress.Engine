using System.Text;

namespace Xpress.Engine.Index.Searching;

/// <summary>Una palabra con comodines: <c>*</c> es cualquier cosa, también nada, y <c>?</c> una letra. Casa con el nombre entero, no con un trozo.</summary>
internal sealed class NamePattern(string folded)
{
    private const byte _any = (byte)'*';
    private const byte _one = (byte)'?';

    private static readonly char[] _wildcards = ['*', '?'];

    private readonly byte[] _pattern = Encoding.UTF8.GetBytes(folded);

    /// <summary>El trozo más largo sin comodines: todo nombre que case lo lleva. Vacío si solo hay comodines.</summary>
    public byte[] Piece { get; } = Encoding.UTF8.GetBytes(folded.Split(_wildcards).MaxBy(piece => piece.Length)!);

    public static bool Is(string word) => word.AsSpan().ContainsAny(_wildcards);

    /// <summary>De izquierda a derecha; si algo no casa, el último <c>*</c> se queda con una letra más.</summary>
    public bool Matches(ReadOnlySpan<byte> name)
    {
        var (at, letter) = (0, 0);
        var (star, taken) = (-1, 0);
        while (letter < name.Length)
        {
            if (at < _pattern.Length && _pattern[at] == _any)
            {
                (star, taken) = (at++, letter);
            }
            else if (at < _pattern.Length && _pattern[at] == _one)
            {
                (at, letter) = (at + 1, Next(name, letter));
            }
            else if (at < _pattern.Length && _pattern[at] == name[letter])
            {
                (at, letter) = (at + 1, letter + 1);
            }
            else if (star >= 0)
            {
                taken = Next(name, taken);
                (at, letter) = (star + 1, taken);
            }
            else
            {
                return false;
            }
        }

        return _pattern.AsSpan(at).IndexOfAnyExcept(_any) < 0;
    }

    /// <summary>Dónde empieza la letra siguiente: fuera del ASCII, una ocupa varios bytes.</summary>
    private static int Next(ReadOnlySpan<byte> name, int letter)
    {
        do
        {
            letter++;
        }
        while (letter < name.Length && (name[letter] & 0xC0) == 0x80);
        return letter;
    }
}
