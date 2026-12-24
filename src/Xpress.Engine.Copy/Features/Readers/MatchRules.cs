namespace Xpress.Engine.Copy.Features.Readers;

/// <summary>Qué carpeta de un disco puede tener lo mismo que otra. Puro: solo rutas.</summary>
internal static class MatchRules
{
    /// <summary>La carpeta que tiene todas las rutas y las de encima, hasta la raíz de su disco.</summary>
    public static IReadOnlyList<string> Above(IReadOnlyList<string> paths, string volume)
    {
        var root = Path.TrimEndingDirectorySeparator(volume);
        var common = Path.GetDirectoryName(paths[0]);
        foreach (var path in paths.Skip(1))
        {
            while (common is not null && !Paths.IsUnder(common, path))
            {
                common = Path.GetDirectoryName(common);
            }
        }

        var above = new List<string>();
        for (var folder = common; folder is not null; folder = Path.GetDirectoryName(folder))
        {
            above.Add(folder);
            if (Paths.Comparer.Equals(Path.TrimEndingDirectorySeparator(folder), root))
            {
                break;
            }
        }
        return above;
    }

    /// <summary>
    /// Un disco ayudaba con <paramref name="helped"/> y su original se cambia según <paramref name="switched"/>: la
    /// pareja con el original nuevo. Null si no tienen nada que ver.
    /// </summary>
    public static FolderPair? Follow(FolderPair helped, FolderPair switched) =>
        Paths.Comparer.Equals(helped.From, switched.From) ? new FolderPair(switched.To, helped.To)
        : helped.Map(switched.From) is { } inside ? new FolderPair(switched.To, inside)
        : switched.Map(helped.From) is { } moved ? new FolderPair(moved, helped.To)
        : null;

    /// <summary>
    /// Las parejas que probar, de la más clara a la menos: la carpeta elegida tal cual (<c>D:\Series</c> es
    /// <c>G:\Series</c>); una de dentro con el mismo nombre (<c>G:\Copias\Series</c>), y una de dentro con otro.
    /// </summary>
    /// <param name="above">Lo de <see cref="Above"/>.</param>
    /// <param name="chosen">La carpeta elegida en el otro disco.</param>
    /// <param name="inside">Las que tiene dentro.</param>
    public static IEnumerable<FolderPair> Candidates(IReadOnlyList<string> above, string chosen, IReadOnlyList<string> inside)
    {
        foreach (var from in above)
        {
            yield return new FolderPair(from, chosen);
        }

        foreach (var to in inside)
        {
            foreach (var from in above)
            {
                if (Paths.Comparer.Equals(Path.GetFileName(from), Path.GetFileName(to)))
                {
                    yield return new FolderPair(from, to);
                }
            }
        }

        foreach (var to in inside)
        {
            yield return new FolderPair(above[0], to);
        }
    }
}
