namespace Xpress.Engine.Copy.Next.Features.Repeats;

/// <summary>Cómo está en un destino un fichero de la sesión.</summary>
internal enum KnownState
{
    /// <summary>Espera o se copia.</summary>
    Open,

    /// <summary>Entregado, o ya estaba.</summary>
    Delivered,

    /// <summary>En la lista, pero no va en camino: falló o no cabe.</summary>
    Outside,
}

/// <summary>Una cosa tirada en una tirada. Lo de otra es «aparte».</summary>
internal readonly record struct Throw(JobId Job, string Path);

/// <summary>Un fichero de la sesión en un destino.</summary>
internal sealed record KnownFile(string Relative, string Source, long Length, DateTime LastWriteUtc, JobId Job, string? Drop, KnownState State, TransferId Id = default)
{
    /// <summary>Lo que había entregado en esa ruta antes de que este fuera hacia ella: si no llega, sigue siendo lo que hay.</summary>
    public KnownFile? Before { get; init; }

    /// <summary>Con qué se tiró: su tirada y, dentro de ella, la carpeta tirada (o él mismo, si iba suelto).</summary>
    public Throw Thrown => new(Job, Drop ?? Source);

    public bool IsSame(string relative, long length, DateTime lastWriteUtc, TimeSpan tolerance) =>
        Length == length && (LastWriteUtc - lastWriteUtc).Duration() <= tolerance
        && string.Equals(TargetFiles.NameOf(Relative), TargetFiles.NameOf(relative), StringComparison.Ordinal);
}

/// <summary>
/// Los ficheros de la sesión en un destino, por ruta y por lo que son (nombre y tamaño), agrupados por la cosa
/// tirada de la que vienen: una carpeta con miles iguales no se recorre por cada uno de ellos.
/// </summary>
internal sealed class TargetFiles
{
    private readonly Dictionary<string, KnownFile> _byPath = new(Paths.Comparer);
    private readonly Dictionary<(string Name, long Length), Dictionary<Throw, List<string>>> _byKind = [];

    public KnownFile? At(string relative) => _byPath.GetValueOrDefault(relative);

    /// <summary>Los que son el mismo fichero, sin los que se tiraron con <paramref name="except"/>.</summary>
    public IEnumerable<KnownFile> Same(string relative, long length, DateTime lastWriteUtc, TimeSpan tolerance, Throw? except) =>
        _byKind.TryGetValue(Kind(relative, length), out var groups)
            ? groups.Where(g => g.Key != except).SelectMany(g => g.Value).Select(p => _byPath[p]).Where(f => f.IsSame(relative, length, lastWriteUtc, tolerance)) : [];

    public void Put(KnownFile file)
    {
        if (At(file.Relative) is { } old)
        {
            if (file.State == KnownState.Open) file = file with { Before = old.State == KnownState.Delivered ? old : old.Before };
            if (old.Relative == file.Relative && old.Thrown == file.Thrown && Kind(old.Relative, old.Length) == Kind(file.Relative, file.Length))
            {
                _byPath[file.Relative] = file;   // solo cambia cómo está: sigue en su sitio
                return;
            }
            Take(file.Relative);
        }
        Add(file);
    }

    /// <summary>El que iba hacia esa ruta ya no va: vuelve a contar lo que había en ella.</summary>
    public void Drop(string relative, TransferId id)
    {
        if (At(relative) is not { } file || file.Id != id) return;
        Take(relative);
        if (file.Before is { } before) Add(before);
    }

    public void Forget(string relative) => Take(relative);

    private void Add(KnownFile file)
    {
        _byPath[file.Relative] = file;
        var kind = Kind(file.Relative, file.Length);
        if (!_byKind.TryGetValue(kind, out var groups)) _byKind[kind] = groups = [];
        if (!groups.TryGetValue(file.Thrown, out var paths)) groups[file.Thrown] = paths = [];
        paths.Add(file.Relative);
    }

    private void Take(string relative)
    {
        if (!_byPath.Remove(relative, out var file)) return;
        var kind = Kind(file.Relative, file.Length);
        var groups = _byKind[kind];
        var paths = groups[file.Thrown];
        paths.Remove(file.Relative);
        if (paths.Count == 0) groups.Remove(file.Thrown);
        if (groups.Count == 0) _byKind.Remove(kind);
    }

    /// <summary>El nombre para comparar: ni mayúsculas ni la forma de escribir los acentos lo cambian.</summary>
    public static string NameOf(string relative) => Paths.Fold(Path.GetFileName(relative)).ToUpperInvariant();

    private static (string, long) Kind(string relative, long length) => (NameOf(relative), length);
}
