namespace Xpress.Engine.Copy.Next.Features.AlreadyThere;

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
        new Stamp(Length, LastWriteUtc).IsSame(new Stamp(length, lastWriteUtc), tolerance)
        && string.Equals(TargetFiles.NameOf(Relative), TargetFiles.NameOf(relative), StringComparison.Ordinal);
}

/// <summary>
/// Los ficheros de la sesión en un destino, por ruta y por lo que son (nombre y tamaño), agrupados por la cosa
/// tirada de la que vienen: una carpeta con miles iguales no se recorre por cada uno de ellos.
/// </summary>
internal sealed class TargetFiles
{
    /// <summary>Lo que otros tocan en ese destino.</summary>
    public TouchedPaths Touched { get; init; } = new();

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

    /// <summary>Lo entregado en esa ruta ya no está. Si otro va hacia ella, sigue yendo.</summary>
    public void Forget(string relative)
    {
        if (At(relative) is not { } file) return;
        if (file.State == KnownState.Delivered) Take(relative);
        else _byPath[file.Relative] = file with { Before = null };
    }

    /// <summary>Lo entregado está en otras rutas. Primero salen todos: dos pueden haberse cambiado el nombre.</summary>
    public void Move(IReadOnlyList<SyncMove> moves)
    {
        var moved = moves.Select(m => (m.To, File: Delivered(m.From))).ToList();
        foreach (var move in moves) Forget(move.From);
        foreach (var (to, file) in moved)
            if (file is not null && At(to) is not { State: KnownState.Open }) Put(file with { Relative = to });
    }

    private KnownFile? Delivered(string relative) => At(relative) is not { } file ? null : file.State == KnownState.Delivered ? file : file.Before;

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

/// <summary>
/// Las rutas que alguien toca por fuera en un destino. Mientras las toca, de lo que haya en ellas no se puede decir
/// que ya está: se omitiría y se borraría justo después. Cuando acaba, se mira en el disco.
/// </summary>
internal sealed class TouchedPaths
{
    private readonly Dictionary<string, int> _now = new(Paths.Comparer);
    private readonly HashSet<string> _ever = new(Paths.Comparer);

    public void Begin(IEnumerable<string> items)
    {
        foreach (var item in items)
        {
            _now[item] = _now.GetValueOrDefault(item) + 1;
            _ever.Add(item);
        }
    }

    public void End(IEnumerable<string> items)
    {
        foreach (var item in items) if (--_now[item] == 0) _now.Remove(item);
    }

    /// <summary>Alguien la está tocando.</summary>
    public bool IsNow(string relative) => _now.Count > 0 && Paths.IsAt(_now.ContainsKey, relative);

    /// <summary>Alguien la tocó en la sesión: lo que se viera antes ahí hay que volver a mirarlo.</summary>
    public bool IsDoubtful(string relative) => _ever.Count > 0 && Paths.IsAt(_ever.Contains, relative);
}
