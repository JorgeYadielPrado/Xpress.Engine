using System.Text;

namespace Xpress.Engine.Index.Names;

/// <summary>
/// Minúsculas y sin tildes: «Canción» y «cancion» son lo mismo. Con una tabla propia: el servidor no lleva los datos de idiomas del sistema y ahí
/// <see cref="string.Normalize()"/> no hace nada.
/// </summary>
internal static class NameFold
{
    private static readonly Dictionary<char, char> _plain = ReadLetters();

    /// <summary>Escribe un nombre doblado y dice cuánto ocupa: nunca más que el original.</summary>
    public static int Into(ReadOnlySpan<byte> name, Span<byte> folded)
    {
        if (Ascii.IsValid(name))
        {
            Ascii.ToLower(name, folded, out var written);
            return written;
        }
        var bytes = Encoding.UTF8.GetBytes(Of(Encoding.UTF8.GetString(name)));
        var length = Math.Min(bytes.Length, folded.Length);
        bytes.AsSpan(0, length).CopyTo(folded);
        return length;
    }

    public static string Of(string text)
    {
        var folded = new StringBuilder(text.Length);
        foreach (var letter in text)
        {
            if (letter is < '\u0300' or > '\u036F')
            {
                folded.Append(_plain.TryGetValue(letter, out var plain) ? plain : char.ToLowerInvariant(letter));   // macOS escribe la tilde aparte
            }
        }

        return folded.ToString();
    }

    /// <summary>Cada línea: la letra sola y, detrás, todas las que valen por ella.</summary>
    private static Dictionary<char, char> ReadLetters()
    {
        using var reader = new StreamReader(typeof(NameFold).Assembly.GetManifestResourceStream("letters.txt")!);
        var plain = new Dictionary<char, char>();
        while (reader.ReadLine() is { Length: > 0 } line)
        {
            foreach (var letter in line.AsSpan(1))
            {
                plain[letter] = line[0];
            }
        }

        return plain;
    }
}
