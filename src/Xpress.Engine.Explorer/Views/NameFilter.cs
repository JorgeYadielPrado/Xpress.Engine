using System.IO.Enumeration;
using System.Text;

namespace Xpress.Engine.Explorer.Views;

/// <summary>
/// Lo que se escribe para filtrar, buscar o seleccionar por nombre. Unas palabras: las tiene todas, sin mayúsculas ni tildes. Con «*» o «?», un
/// patrón: «*.mkv; *.avi | *muestra*» son los vídeos menos las muestras. Puro.
/// </summary>
internal sealed class NameFilter
{
    private readonly IReadOnlyList<string> _words = [], _in = [], _out = [];

    public NameFilter(string? text)
    {
        text ??= "";
        if (text.AsSpan().ContainsAny('*', '?'))
        {
            var parts = text.Split('|', 2);
            (_in, _out) = (Patterns(parts[0]), Patterns(parts.ElementAtOrDefault(1) ?? ""));
        }
        else
        {
            _words = Fold(text, signs: true).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        }
    }

    /// <summary>No pide nada: vale cualquiera.</summary>
    public bool IsEmpty => _words.Count + _in.Count + _out.Count == 0;

    public bool Matches(string name)
    {
        if (IsEmpty)
        {
            return true;
        }

        if (_words.Count > 0)
        {
            var folded = Fold(name, signs: true);
            return _words.All(w => folded.Contains(w, StringComparison.Ordinal));
        }
        name = Fold(name, signs: false);
        return (_in.Count == 0 || _in.Any(Fits)) && !_out.Any(Fits);

        bool Fits(string pattern) => FileSystemName.MatchesSimpleExpression(pattern, name, ignoreCase: false);
    }

    /// <summary>«*.*» es todo, como en Windows, también lo que no tiene extensión.</summary>
    private static IReadOnlyList<string> Patterns(string text) =>
        [.. text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(p => p == "*.*" ? "*" : Fold(p, signs: false))];

    /// <param name="signs">«_», «.» y «-» separan palabras.</param>
    /// <summary>A mano y no con las reglas del idioma: el servidor corre sin ellas, y macOS guarda a veces «á» como «a» y su tilde.</summary>
    private static string Fold(string text, bool signs)
    {
        var folded = new StringBuilder(text.Length);
        foreach (var raw in text)
        {
            if (raw is >= '\u0300' and <= '\u036F')
            {
                continue;
            }

            folded.Append(char.ToLowerInvariant(raw) switch
            {
                'á' or 'à' or 'ä' or 'â' or 'ã' or 'å' => 'a',
                'é' or 'è' or 'ë' or 'ê' => 'e',
                'í' or 'ì' or 'ï' or 'î' => 'i',
                'ó' or 'ò' or 'ö' or 'ô' or 'õ' => 'o',
                'ú' or 'ù' or 'ü' or 'û' => 'u',
                'ñ' => 'n',
                'ç' => 'c',
                '_' or '.' or '-' when signs => ' ',
                var c => c,
            });
        }
        return folded.ToString();
    }
}
