using System.Globalization;
using System.Text.RegularExpressions;
using Xpress.Engine.Explorer.Devices;

namespace Xpress.Engine.Explorer.Tools;

/// <summary>El nombre que le toca a cada cosa según una regla. Puro.</summary>
internal sealed class RenameRules
{
    // Una expresión mal escrita puede no acabar nunca.
    private static readonly TimeSpan _regexLimit = TimeSpan.FromSeconds(1);
    private static readonly Regex _tokens = new(@"\{(name|n|date|folder)(?::([^}]*))?\}", RegexOptions.CultureInvariant, _regexLimit);

    private readonly RenameRule _rule;
    private readonly Regex? _find;

    /// <exception cref="ArgumentException">La expresión regular o un formato de la plantilla no valen.</exception>
    public RenameRules(RenameRule rule)
    {
        _rule = rule;
        try
        {
            if (rule.Find is { Length: > 0 } find)
            {
                _find = new Regex(rule.IsRegex ? find : Regex.Escape(find), RegexOptions.CultureInvariant | (rule.MatchCase ? 0 : RegexOptions.IgnoreCase), _regexLimit);
            }

            Fill("", new Item("", false, 0, default, false), 0);
        }
        catch (Exception e) when (e is ArgumentException or FormatException)
        {
            throw Texts.Error(m => new ArgumentException(m, e), TextKey.InvalidRule);
        }
    }

    /// <param name="index">Qué lugar ocupa en la lista, desde 0.</param>
    public string NameOf(Item item, int index)
    {
        var name = FilePath.Name(item.Path);
        var extension = ExtensionOf(name, item.IsFolder);
        var stem = name[..^extension.Length];
        if (_find is not null)
        {
            stem = _rule.IsRegex ? _find.Replace(stem, _rule.Replace) : _find.Replace(stem, _ => _rule.Replace);
        }

        stem = Fill(Cased(stem), item, index);
        if (!item.IsFolder && _rule.Extension is { } other)
        {
            extension = other.Trim('.', ' ') is { Length: > 0 } e ? "." + e : "";
        }

        return stem.Trim() is { Length: > 0 } left ? left + extension : "";   // solo con la extensión no es un nombre
    }

    /// <summary>Lo que empieza por punto y no tiene otro no es una extensión: «.gitignore».</summary>
    private static string ExtensionOf(string name, bool isFolder) => isFolder || Path.GetExtension(name) is var extension && extension.Length == name.Length ? "" : extension;

    private string Fill(string name, Item item, int index) => _tokens.Replace(_rule.Template, token =>
    {
        var format = token.Groups[2].Value;
        return token.Groups[1].Value switch
        {
            "n" => (_rule.Start + (long)index * _rule.Step).ToString(format, CultureInfo.InvariantCulture),
            "date" => item.LastWriteUtc.ToLocalTime().ToString(format.Length > 0 ? format : "yyyy-MM-dd", CultureInfo.InvariantCulture),
            "folder" => FilePath.Name(FilePath.Parent(item.Path) ?? ""),
            _ => name,
        };
    });

    private string Cased(string name) => _rule.Case switch
    {
        NameCase.Lower => name.ToLowerInvariant(),
        NameCase.Upper => name.ToUpperInvariant(),
        NameCase.Title => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(name.ToLowerInvariant()),
        NameCase.Sentence when name.Length > 0 => char.ToUpperInvariant(name[0]) + name[1..].ToLowerInvariant(),
        _ => name,
    };
}
