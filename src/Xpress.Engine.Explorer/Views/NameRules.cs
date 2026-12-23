using System.Text;

namespace Xpress.Engine.Explorer.Views;

/// <summary>Si un nombre es lo que busca una persona: todas las palabras, sin mayúsculas ni tildes. Puro.</summary>
internal static class NameRules
{
    public static IReadOnlyList<string> Words(string? query) => Fold(query ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Sin palabras, cualquiera.</summary>
    public static bool Matches(string name, IReadOnlyList<string> words)
    {
        if (words.Count == 0) return true;
        var folded = Fold(name);
        return words.All(w => folded.Contains(w, StringComparison.Ordinal));
    }

    /// <summary>A mano y no con las reglas del idioma: el servidor corre sin ellas, y macOS guarda a veces «á» como «a» y su tilde.</summary>
    private static string Fold(string text)
    {
        var folded = new StringBuilder(text.Length);
        foreach (var raw in text)
        {
            if (raw is >= '\u0300' and <= '\u036F') continue;
            folded.Append(char.ToLowerInvariant(raw) switch
            {
                'á' or 'à' or 'ä' or 'â' or 'ã' or 'å' => 'a',
                'é' or 'è' or 'ë' or 'ê' => 'e',
                'í' or 'ì' or 'ï' or 'î' => 'i',
                'ó' or 'ò' or 'ö' or 'ô' or 'õ' => 'o',
                'ú' or 'ù' or 'ü' or 'û' => 'u',
                'ñ' => 'n',
                'ç' => 'c',
                '_' or '.' or '-' => ' ',
                var c => c,
            });
        }
        return folded.ToString();
    }
}
