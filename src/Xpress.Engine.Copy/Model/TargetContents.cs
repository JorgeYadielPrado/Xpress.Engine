namespace Xpress.Engine.Copy;

/// <summary>
/// Lo que hay y va a haber en un destino por esta copia, ruta a ruta. Es la única lista: de ella salen los contadores, lo
/// que se guarda de la sesión y si algo «ya está». Se busca por ruta y por lo que es el fichero (nombre y tamaño),
/// agrupado por la cosa tirada de la que viene: una carpeta con miles iguales no se recorre por cada uno.
/// </summary>
internal sealed class TargetContents
{
    private readonly Dictionary<string, KnownFile> _byPath = new(Paths.Comparer);
    private readonly Dictionary<(string Name, long Length), Dictionary<Throw, List<string>>> _byKind = [];

    // Las rutas que se copiaron alguna vez, sigan ahí o no: una ruta no se entrega dos veces.
    private readonly HashSet<string> _copied = new(Paths.Comparer);
    private long _version;

    /// <summary>
    /// Lo que hay y lo que falta. Se lleva al día al cambiar cada ruta (se resta lo que aportaba y se suma lo que aporta):
    /// una ruta nunca cuenta dos veces y mirarlo no recorre nada.
    /// </summary>
    public FileCounts Counts { get; private set; } = FileCounts.None;

    public KnownFile? At(string relative) => _byPath.GetValueOrDefault(relative);

    /// <summary>Los que son el mismo fichero, sin los que se tiraron con <paramref name="except"/>.</summary>
    public IEnumerable<KnownFile> Same(string relative, long length, DateTime lastWriteUtc, TimeSpan tolerance, Throw? except) =>
        _byKind.TryGetValue(Kind(relative, length), out var groups)
            ? groups.Where(g => g.Key != except).SelectMany(g => g.Value).Select(p => _byPath[p]).Where(f => f.IsSame(relative, length, lastWriteUtc, tolerance)) : [];

    // ───────── lo que va y lo que llega ─────────

    /// <summary>Va hacia esa ruta. Lo que hubiera en ella sigue ahí hasta que llegue.</summary>
    public void Expect(KnownFile file) => Put(file with { State = KnownState.Open, Before = At(file.Relative)?.Here });

    /// <summary>Va hacia esa ruta, pero su origen mide ahora otra cosa.</summary>
    public void Resize(string relative, TransferId id, long length)
    {
        if (At(relative) is { State: KnownState.Open } file && file.Id == id && file.Length != length)
        {
            Put(file with { Length = length });
        }
    }

    /// <summary>Está en el destino: llegó, o ya estaba. Si otro va hacia esa ruta, sigue yendo.</summary>
    public void Deliver(KnownFile file)
    {
        file = file with { State = KnownState.Delivered, Before = null, Version = ++_version };
        var at = At(file.Relative);
        // El mismo fichero, visto otra vez sin saber con qué se tiró: se conserva lo que se sabía.
        if (at is not null && file.Drop is null && Paths.Comparer.Equals(at.Source, file.Source) && (at.Id == file.Id || at.State == KnownState.Delivered))
        {
            file = file with { Job = at.Job, Drop = at.Drop, LastWriteUtc = file.LastWriteUtc ?? at.LastWriteUtc };
        }

        if (at is { State: KnownState.Open } && at.Id != file.Id)
        {
            Set(at with { Before = file });
        }
        else
        {
            Put(file);
        }
    }

    /// <summary>El que iba hacia esa ruta ya no va: vuelve a contar lo que había en ella.</summary>
    public void Drop(string relative, TransferId id)
    {
        if (At(relative) is not { State: KnownState.Open } file || file.Id != id)
        {
            return;
        }

        Take(relative);
        if (file.Before is { } before)
        {
            Add(before);
        }
    }

    /// <summary>Sigue en la lista sin ir en camino: falló o no cabe. Si en su ruta hay algo, manda eso.</summary>
    public void Outside(KnownFile file)
    {
        Drop(file.Relative, file.Id);
        if (At(file.Relative) is null)
        {
            Put(file with { State = KnownState.Outside });
        }
    }

    /// <summary>Se copió hacia esa ruta. Contesta si es la primera vez en la sesión.</summary>
    public bool FirstCopy(string relative) => _copied.Add(relative);

    // ───────── lo que hay ─────────

    public IEnumerable<KnownFile> Delivered => _byPath.Values.Select(f => f.Here).OfType<KnownFile>();

    /// <summary>Lo que se copió y ya no está: al seguir la sesión, volver a copiarlo no es una entrega nueva.</summary>
    public IReadOnlyList<string> CopiedAndGone() => [.. _copied.Where(c => At(c)?.Here is null)];

    /// <summary>
    /// Se miró el disco. Primero sale todo y luego entra lo movido: dos ficheros pueden haberse cambiado el nombre entre
    /// ellos. Lo que se volvió a entregar mientras se miraba (otra versión) no se toca.
    /// </summary>
    public (IReadOnlyList<SyncFile> Gone, IReadOnlyList<SyncMove> Moved) Report(IReadOnlyList<(string Relative, long Version)> gone, IReadOnlyList<(string Relative, long Version, string To)> moved)
    {
        var left = gone.Select(g => Still(g.Relative, g.Version)).OfType<KnownFile>().ToList();
        var renamed = moved.Select(m => (File: Still(m.Relative, m.Version), m.To)).Where(m => m.File is not null).Select(m => (File: m.File!, m.To)).ToList();
        foreach (var file in left)
        {
            Forget(file.Relative);
        }

        foreach (var (file, _) in renamed)
        {
            Forget(file.Relative);
        }

        foreach (var (file, to) in renamed.Where(m => _copied.Contains(m.File.Relative)))
        {
            _copied.Add(to);   // es el mismo, en otra ruta
        }

        foreach (var (file, to) in renamed)
        {
            Deliver(file with { Relative = to });
        }

        return ([.. left.Select(f => new SyncFile(f.Relative, f.Length))], [.. renamed.Select(m => new SyncMove(m.File.Relative, m.To, m.File.Length))]);
    }

    /// <summary>Lo que el propio motor quitó o movió, por su ruta de antes.</summary>
    public (IReadOnlyList<SyncFile> Gone, IReadOnlyList<SyncMove> Moved) Report(IEnumerable<string> gone, IEnumerable<SyncMove> moved) => Report(
        [.. gone.Select(g => At(g)?.Here).OfType<KnownFile>().Select(f => (f.Relative, f.Version))],
        [.. moved.Select(m => (At(m.From)?.Here, m.To)).Where(m => m.Here is not null).Select(m => (m.Here!.Relative, m.Here.Version, m.To))]);

    private KnownFile? Still(string relative, long version) => At(relative)?.Here is { } here && here.Version == version ? here : null;

    private void Forget(string relative)
    {
        if (At(relative) is not { } file)
        {
            return;
        }

        if (file.State == KnownState.Delivered)
        {
            Take(relative);
        }
        else
        {
            Set(file with { Before = null });
        }
    }

    // ───────── la lista ─────────

    private void Put(KnownFile file)
    {
        if (At(file.Relative) is { } old)
        {
            if (old.Relative == file.Relative && old.Thrown == file.Thrown && Kind(old.Relative, old.Length) == Kind(file.Relative, file.Length))
            {
                Set(file);   // solo cambia cómo está: sigue en su sitio
                return;
            }
            Take(file.Relative);
        }
        Add(file);
    }

    private void Add(KnownFile file)
    {
        Set(file);
        var kind = Kind(file.Relative, file.Length);
        if (!_byKind.TryGetValue(kind, out var groups))
        {
            _byKind[kind] = groups = [];
        }

        if (!groups.TryGetValue(file.Thrown, out var paths))
        {
            groups[file.Thrown] = paths = [];
        }

        paths.Add(file.Relative);
    }

    private void Take(string relative)
    {
        if (!_byPath.Remove(relative, out var file))
        {
            return;
        }

        Counts = Counts.Minus(Share(file));
        var kind = Kind(file.Relative, file.Length);
        var groups = _byKind[kind];
        var paths = groups[file.Thrown];
        paths.Remove(file.Relative);
        if (paths.Count == 0)
        {
            groups.Remove(file.Thrown);
        }

        if (groups.Count == 0)
        {
            _byKind.Remove(kind);
        }
    }

    private void Set(KnownFile file)
    {
        if (At(file.Relative) is { } old)
        {
            Counts = Counts.Minus(Share(old));
        }

        _byPath[file.Relative] = file;
        Counts = Counts.Plus(Share(file));
    }

    /// <summary>Lo que aporta una ruta: está, falta, o está y se va a reemplazar.</summary>
    private static FileCounts Share(KnownFile file)
    {
        var (here, coming) = (file.Here, file.State == KnownState.Open);
        if (here is null && !coming)
        {
            return FileCounts.None;
        }

        var there = here?.Length ?? 0;
        return here is not null && coming ? new FileCounts(1, there, 1, file.Length, 1, there)
            : new FileCounts(here is null ? 0 : 1, there, 1, coming ? file.Length : there, 0, 0);
    }

    /// <summary>El nombre para comparar: ni mayúsculas ni la forma de escribir los acentos lo cambian.</summary>
    public static string NameOf(string relative) => Paths.Fold(Path.GetFileName(relative)).ToUpperInvariant();

    private static (string, long) Kind(string relative, long length) => (NameOf(relative), length);
}
