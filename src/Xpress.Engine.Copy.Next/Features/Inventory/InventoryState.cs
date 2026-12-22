namespace Xpress.Engine.Copy.Next.Features.Inventory;

/// <summary>
/// Lo que hay y va a haber en un destino según la sesión, por ruta. Los totales salen de lo que cada ruta aporta
/// (<see cref="Share"/>), que se resta antes de cambiarla y se suma después: una ruta nunca cuenta dos veces y una foto
/// no recorre nada.
/// </summary>
internal sealed class TargetInventory
{
    private readonly Dictionary<string, (long Length, string Source, DateTime? LastWriteUtc, long Version)> _delivered = new(Paths.Comparer);

    // Las rutas que se copiaron alguna vez en la sesión, sigan ahí o no: una ruta no se entrega dos veces.
    private readonly HashSet<string> _copied = new(Paths.Comparer);

    // Lo que va hacia cada ruta y aún no ha llegado.
    private readonly Dictionary<string, (TransferId Id, long Length)> _pending = new(Paths.Comparer);

    private long _version;

    /// <summary>Lo que hay y lo que habrá.</summary>
    public FileCounts Counts { get; private set; } = FileCounts.None;

    public long Bytes => Counts.BytesDone;

    public int Files => Counts.FilesDone;

    /// <summary>Lo que aporta una ruta: está, falta, o está y se va a reemplazar.</summary>
    private FileCounts Share(string relative)
    {
        var here = _delivered.TryGetValue(relative, out var there);
        var coming = _pending.TryGetValue(relative, out var next);
        if (!here && !coming) return FileCounts.None;
        return new FileCounts(here ? 1 : 0, there.Length, 1, coming ? next.Length : there.Length, here && coming ? 1 : 0, here && coming ? there.Length : 0);
    }

    private void Change(string relative, Action change)
    {
        var before = Share(relative);
        change();
        var after = Share(relative);
        var now = Counts;
        Counts = new FileCounts(now.FilesDone + after.FilesDone - before.FilesDone, now.BytesDone + after.BytesDone - before.BytesDone,
            now.FilesTotal + after.FilesTotal - before.FilesTotal, now.BytesTotal + after.BytesTotal - before.BytesTotal,
            now.FilesReplacing + after.FilesReplacing - before.FilesReplacing, now.BytesReplacing + after.BytesReplacing - before.BytesReplacing);
    }

    /// <summary>Un fichero va hacia esa ruta. Si su origen cambia de tamaño, se corrige al llegar.</summary>
    public void Expect(string relative, TransferId id, long length) => Change(relative, () => _pending[relative] = (id, length));

    /// <summary>Ya no va: llegó, falló o se canceló.</summary>
    public void Settle(string relative, TransferId id)
    {
        if (_pending.TryGetValue(relative, out var next) && next.Id == id) Change(relative, () => _pending.Remove(relative));
    }

    public IReadOnlyList<string> Delivered() => [.. _delivered.Keys.Order(Paths.Comparer)];

    /// <summary>Lo entregado, con el origen del que salió.</summary>
    public IEnumerable<(string Relative, string Source)> Sources() => _delivered.Select(d => (d.Key, d.Value.Source));

    public IReadOnlyList<SavedFile> ToSave() => [.. _delivered.Select(d => new SavedFile(d.Value.Source, d.Key, d.Value.Length, d.Value.LastWriteUtc))];

    /// <summary>Ya no está en el destino: deja de contar.</summary>
    private void Forget(string relative) => Change(relative, () => _delivered.Remove(relative));

    /// <summary>Se copió hacia esa ruta. Contesta si es la primera vez en la sesión.</summary>
    public bool FirstCopy(string relative) => _copied.Add(relative);

    /// <summary>Lo que se copió y ya no está: al seguir la sesión, volver a copiarlo no es una entrega nueva.</summary>
    public IReadOnlyList<string> CopiedAndGone() => [.. _copied.Where(c => !_delivered.ContainsKey(c))];

    /// <summary>Lo entregado en esas rutas o dentro de ellas (null: todo).</summary>
    public IReadOnlyList<Present> At(IReadOnlyList<string>? items)
    {
        var wanted = items?.ToHashSet(Paths.Comparer);
        return [.. _delivered.Where(d => wanted is null || Paths.IsAt(wanted.Contains, d.Key)).Select(d => new Present(d.Key, d.Value.Version))];
    }

    /// <summary>
    /// Lo que se vio en el disco. Primero sale todo y luego entra lo movido: dos ficheros pueden haberse cambiado
    /// el nombre entre ellos.
    /// </summary>
    public (IReadOnlyList<SyncFile> Gone, IReadOnlyList<SyncMove> Moved) Report(IReadOnlyList<Present> gone, IReadOnlyList<(Present What, string To)> moved)
    {
        var left = gone.Where(IsStill).Select(g => new SyncFile(g.Relative, _delivered[g.Relative].Length)).ToList();
        var renamed = moved.Where(m => IsStill(m.What)).Select(m => (m.What.Relative, m.To, Entry: _delivered[m.What.Relative])).ToList();
        foreach (var file in left) Forget(file.Path);
        foreach (var move in renamed) Forget(move.Relative);
        foreach (var move in renamed.Where(m => _copied.Contains(m.Relative))) _copied.Add(move.To);   // es el mismo, en otra ruta
        foreach (var move in renamed) Deliver(move.To, move.Entry.Length, move.Entry.Source, move.Entry.LastWriteUtc);
        return (left, [.. renamed.Select(m => new SyncMove(m.Relative, m.To, m.Entry.Length))]);
    }

    /// <summary>Lo que el propio motor quitó o movió, por su ruta de antes.</summary>
    public (IReadOnlyList<SyncFile> Gone, IReadOnlyList<SyncMove> Moved) Report(IEnumerable<string> gone, IEnumerable<SyncMove> moved) =>
        Report([.. gone.Where(_delivered.ContainsKey).Select(Entry)], [.. moved.Where(m => _delivered.ContainsKey(m.From)).Select(m => (Entry(m.From), m.To))]);

    private Present Entry(string relative) => new(relative, _delivered[relative].Version);

    private bool IsStill(Present file) => _delivered.TryGetValue(file.Relative, out var now) && now.Version == file.Version;

    /// <summary>La ruta está en el destino con este tamaño. Devuelve si ya estaba (una recopia).</summary>
    public bool Deliver(string relative, long length, string source, DateTime? lastWriteUtc = null)
    {
        var again = _delivered.ContainsKey(relative);
        Change(relative, () =>
        {
            _delivered.Remove(relative);   // con el nombre como se escribe ahora
            _delivered[relative] = (length, source, lastWriteUtc, ++_version);
        });
        return again;
    }
}
