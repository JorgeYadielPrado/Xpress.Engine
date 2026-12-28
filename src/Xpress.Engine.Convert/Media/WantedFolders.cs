using System.Globalization;

namespace Xpress.Engine.Convert.Media;

/// <summary>Las carpetas que se quieren, por su nombre: pasa lo que lleve alguno en su ruta. Sin ninguna, pasa todo.</summary>
internal sealed class WantedFolders(IReadOnlyList<string>? names)
{
    private readonly string[] _names = [.. (names ?? []).Select(name => Plain(name.Trim())).Where(name => name.Length > 0)];

    public bool Has(string path) => _names.Length == 0 || _names.Any(Plain(path).Contains);

    /// <summary>Da igual con mayúsculas o con tildes, también las que van sueltas detrás de su letra, como las guarda un Mac.</summary>
    private static string Plain(string text) => string.Concat(text
        .Where(letter => CharUnicodeInfo.GetUnicodeCategory(letter) != UnicodeCategory.NonSpacingMark)
        .Select(char.ToLowerInvariant)
        .Select(Bare));

    /// <summary>A mano: con «InvariantGlobalization», «Normalize» no separa ninguna tilde.</summary>
    private static char Bare(char letter) => letter switch
    {
        'á' or 'à' or 'â' or 'ã' or 'ä' or 'å' => 'a',
        'é' or 'è' or 'ê' or 'ë' => 'e',
        'í' or 'ì' or 'î' or 'ï' => 'i',
        'ó' or 'ò' or 'ô' or 'õ' or 'ö' => 'o',
        'ú' or 'ù' or 'û' or 'ü' => 'u',
        'ý' or 'ÿ' => 'y',
        'ñ' => 'n',
        'ç' => 'c',
        _ => letter,
    };
}
