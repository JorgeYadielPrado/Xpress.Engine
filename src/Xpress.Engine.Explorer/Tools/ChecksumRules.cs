using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Xpress.Engine.Explorer.Tools;

/// <summary>Las listas de sumas que se guardan junto a los ficheros (<c>.sha256</c>, <c>.md5</c>), como las escriben los demás programas. Puro.</summary>
internal static class ChecksumRules
{
    private static readonly TimeSpan _limit = TimeSpan.FromSeconds(1);

    // «suma  nombre» o «suma *nombre», y la de BSD y macOS: «SHA256 (nombre) = suma».
    private static readonly Regex _plain = new(@"^\\?([0-9a-fA-F]{32,128})[ \t]+\*?(.+)$", RegexOptions.CultureInvariant, _limit);
    private static readonly Regex _bsd = new(@"^[A-Za-z0-9-]+ \((.+)\) = ([0-9a-fA-F]{32,128})$", RegexOptions.CultureInvariant, _limit);

    public static HashAlgorithmName NameOf(ChecksumKind kind) => kind switch
    {
        ChecksumKind.Md5 => HashAlgorithmName.MD5,
        ChecksumKind.Sha1 => HashAlgorithmName.SHA1,
        ChecksumKind.Sha512 => HashAlgorithmName.SHA512,
        _ => HashAlgorithmName.SHA256,
    };

    /// <summary>La lista para guardar en esa carpeta. Los que no se pudieron leer no salen.</summary>
    public static string ToText(IEnumerable<Checksum> sums, string folder) => string.Concat(sums.Where(s => s.Value is not null)
        .Select(s => $"{s.Value} *{(FilePath.IsIn(folder, s.Path) ? FilePath.Below(folder, s.Path) : s.Path).Replace('\\', '/')}\n"));

    /// <summary>Lo que dice una lista, con las rutas desde su carpeta. Lo que no se entiende se salta: puede llevar comentarios.</summary>
    public static IReadOnlyList<(string Path, string Value, ChecksumKind Kind)> Parse(string text, string folder)
    {
        List<(string, string, ChecksumKind)> sums = [];
        foreach (var line in text.TrimStart('\uFEFF').Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var (name, value) = _bsd.Match(line) is { Success: true } b ? (b.Groups[1].Value, b.Groups[2].Value)
                : _plain.Match(line) is { Success: true } p ? (p.Groups[2].Value, p.Groups[1].Value) : ("", "");
            ChecksumKind? kind = value.Length switch { 32 => ChecksumKind.Md5, 40 => ChecksumKind.Sha1, 64 => ChecksumKind.Sha256, 128 => ChecksumKind.Sha512, _ => null };
            if (kind is { } known)
            {
                sums.Add((FilePath.Full(FilePath.Join(folder, name.Replace('\\', '/').Replace('/', Path.DirectorySeparatorChar))), value.ToLowerInvariant(), known));
            }
        }
        return sums;
    }
}
