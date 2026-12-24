namespace Xpress.Engine.Convert.Media;

/// <summary>El mismo idioma se escribe de muchas formas: «es», «spa», «lat», «es-419».</summary>
internal static class Languages
{
    private static readonly string[][] _same =
    [
        ["es", "spa", "lat", "esl", "cas"], ["en", "eng"], ["pt", "por", "pob"], ["fr", "fre", "fra"], ["it", "ita"], ["de", "ger", "deu"],
        ["ja", "jpn"], ["ko", "kor"], ["zh", "chi", "zho"], ["ru", "rus"], ["ar", "ara"], ["tr", "tur"], ["hi", "hin"],
    ];

    public static bool AreSame(string? one, string? other) => one is not null && other is not null && KeyOf(one) == KeyOf(other);

    /// <summary>En qué puesto de los preferidos está; el último si no está.</summary>
    public static int Rank(string? language, IReadOnlyList<string>? wanted)
    {
        for (var at = 0; at < (wanted?.Count ?? 0); at++)
        {
            if (AreSame(language, wanted![at]))
            {
                return at;
            }
        }

        return int.MaxValue;
    }

    private static string KeyOf(string language)
    {
        var word = language.Split('-', '_')[0].Trim().ToLowerInvariant();
        return _same.FirstOrDefault(names => names.Contains(word))?[0] ?? word;
    }
}
