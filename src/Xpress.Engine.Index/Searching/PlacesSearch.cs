using Xpress.Engine.Index.Places;

namespace Xpress.Engine.Index.Searching;

/// <summary>Busca en varios sitios a la vez y junta lo encontrado en una sola lista ordenada.</summary>
internal static class PlacesSearch
{
    /// <summary>De más, de cada sitio: el mismo fichero en varios discos sale una vez.</summary>
    private const int _spare = 3;

    public static Found Run(IReadOnlyList<Place> places, IndexQuery query)
    {
        var words = new SearchWords(query.Text);
        var limit = Math.Max(1, query.Limit);
        var wanted = places.Where(p => query.Place is null || p.Saved.Id == query.Place).ToList();
        if (words.All == 0 || wanted.Count == 0)
        {
            return new Found(0, []);
        }

        var search = new NameSearch(words, query, limit * _spare);
        var found = wanted.AsParallel().AsOrdered().Select(p => (Place: p, Result: search.Run(p.Store))).ToList();
        var all = found.SelectMany(f => f.Result.Matches.Select(match => (f.Place, Match: match))).ToList();
        var ordering = new Ordering(query.Order, query.Descending);
        all.Sort((x, y) => ordering.Compare(x.Match.ForOrder, y.Match.ForOrder));
        return new Found(found.Sum(f => f.Result.Total), [.. Together(all).Take(limit)]);
    }

    /// <summary>El mismo fichero (nombre y tamaño) en varios sitios es uno con sus copias. Una carpeta con el mismo nombre es otra carpeta.</summary>
    private static IEnumerable<FoundEntry> Together(List<(Place Place, Match Match)> all) =>
        from one in all
        let match = one.Match
        group one by match.Kind == EntryKind.Folder ? (one.Place.Saved.Id + match.Path, 0L) : (Convert.ToHexString(match.Folded), match.Length) into same
        let first = same.First().Match
        select new FoundEntry(
            first.Name,
            first.Kind,
            first.Length,
            new DateTimeOffset(first.Modified, TimeSpan.Zero),
            [.. same.Select(CopyOf).OrderByDescending(c => c.IsConnected)]);

    private static FoundCopy CopyOf((Place Place, Match Match) one) =>
        new(one.Place.Saved.Id, Path.Combine(one.Place.Saved.Path, one.Match.Path), one.Place.IsConnected);
}
