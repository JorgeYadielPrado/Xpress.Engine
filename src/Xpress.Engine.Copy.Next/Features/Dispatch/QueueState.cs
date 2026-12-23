namespace Xpress.Engine.Copy.Next.Features.Dispatch;

/// <summary>Una transferencia que espera un fichero, y su destino.</summary>
internal readonly record struct Member(TransferId Id, TargetId Target);

/// <summary>Un fichero de origen en espera y los destinos que lo esperan.</summary>
internal sealed class SourceEntry(string path, long length, TransferId first, DateTime lastWriteUtc = default, long from = 0)
{
    /// <summary>Desde qué byte se lee: quien ya tiene una parte lo espera aparte.</summary>
    public long From { get; } = from;

    public string Path { get; } = path;
    public long Length { get; } = length;
    public DateTime LastWriteUtc { get; } = lastWriteUtc;

    /// <summary>La primera transferencia que la trajo: su sitio en el orden de llegada.</summary>
    public TransferId First { get; } = first;
    public List<Member> Members { get; } = [];

    /// <summary>
    /// Cuántos destinos llegaron a esperarlo a la vez. No baja cuando empiezan ni sube si uno vuelve a la cola: así el orden
    /// no cambia.
    /// </summary>
    public int Fanout { get; private set; }

    /// <summary>En qué orden se pidió copiarlo primero; 0 si no se pidió.</summary>
    public long FirstOrder { get; set; }

    public void Join(TransferId id, TargetId target)
    {
        Members.Add(new Member(id, target));
        Fanout = Math.Max(Fanout, Members.Count);
    }
}

/// <summary>
/// La cola de un volumen de origen, agrupada por fichero. Cada destino tiene lo suyo en su orden (lo pedido primero y
/// luego por llegada): encontrar lo siguiente de uno no recorre lo de los demás, así que lo que espera un destino
/// parado nunca tapa a otro.
/// </summary>
internal sealed class VolumeQueue
{
    private static readonly Comparer<SourceEntry> Order = Comparer<SourceEntry>.Create((a, b) => Place(a).CompareTo(Place(b)));

    private readonly Dictionary<(string Path, long From), SourceEntry> _byPath = new(PathAndFrom.Instance);
    private readonly Dictionary<TargetId, SortedSet<SourceEntry>> _byTarget = [];

    public bool IsEmpty => _byPath.Count == 0;

    /// <summary>Entra en la cola, o vuelve a ella, en su sitio del orden de llegada.</summary>
    public SourceEntry Join(TransferInfo info, DateTime lastWriteUtc, long from = 0)
    {
        if (!_byPath.TryGetValue((info.SourcePath, from), out var entry))
            _byPath[(info.SourcePath, from)] = entry = new SourceEntry(info.SourcePath, info.Length, info.Id, lastWriteUtc, from);
        entry.Join(info.Id, info.TargetId);
        if (!_byTarget.TryGetValue(info.TargetId, out var his)) _byTarget[info.TargetId] = his = new SortedSet<SourceEntry>(Order);
        his.Add(entry);
        return entry;
    }

    public void Leave(SourceEntry entry, TransferId id)
    {
        var member = entry.Members.Find(m => m.Id == id);
        if (!entry.Members.Remove(member)) return;
        if (!entry.Members.Exists(m => m.Target == member.Target)) _byTarget[member.Target].Remove(entry);
        if (entry.Members.Count == 0) _byPath.Remove((entry.Path, entry.From));
    }

    /// <summary>Si algún destino de los que esperan algo aquí es así.</summary>
    public bool Any(Func<TargetId, bool> isSo) => _byTarget.Any(t => t.Value.Count > 0 && isSo(t.Key));

    /// <summary>Lo primero que espera un destino aquí.</summary>
    public IEnumerable<SourceEntry> FirstOf(TargetId target, int count) => _byTarget.TryGetValue(target, out var his) ? his.Take(count) : [];

    /// <summary>Pasa la entrada delante de todo, detrás de lo pedido primero antes que ella.</summary>
    public void MoveFirst(SourceEntry entry, long order)
    {
        if (entry.FirstOrder != 0 && entry.FirstOrder <= order) return;
        var targets = entry.Members.Select(m => m.Target).Distinct().ToList();
        foreach (var target in targets) _byTarget[target].Remove(entry);
        entry.FirstOrder = order;
        foreach (var target in targets) _byTarget[target].Add(entry);
    }

    private static (long, long, long) Place(SourceEntry entry) => (PickRules.FirstKey(entry.FirstOrder), entry.First.Value, entry.From);

    private sealed class PathAndFrom : IEqualityComparer<(string Path, long From)>
    {
        public static PathAndFrom Instance { get; } = new();

        public bool Equals((string Path, long From) a, (string Path, long From) b) => a.From == b.From && Paths.Comparer.Equals(a.Path, b.Path);

        public int GetHashCode((string Path, long From) key) => HashCode.Combine(Paths.Comparer.GetHashCode(key.Path), key.From);
    }
}

/// <summary>Lo que copia un destino aislado por su cuenta, por volumen de origen y en el mismo orden.</summary>
internal sealed class OwnQueue
{
    private readonly Dictionary<string, SortedSet<(long First, long Id)>> _byVolume = new(Paths.Comparer);

    /// <param name="first">En qué orden se pidió copiarlo primero; 0 si no se pidió.</param>
    public void Add(string volume, TransferId id, long first)
    {
        if (!_byVolume.TryGetValue(volume, out var waiting)) _byVolume[volume] = waiting = [];
        waiting.Add((PickRules.FirstKey(first), id.Value));
    }

    public bool Contains(string volume, TransferId id, long first) =>
        _byVolume.TryGetValue(volume, out var waiting) && waiting.Contains((PickRules.FirstKey(first), id.Value));

    /// <summary>Contesta si estaba.</summary>
    public bool Remove(string volume, TransferId id, long first) =>
        _byVolume.TryGetValue(volume, out var waiting) && waiting.Remove((PickRules.FirstKey(first), id.Value));

    /// <summary>Lo siguiente que copiar, de los volúmenes que se pueden leer.</summary>
    public TransferId? Next(Func<string, bool> canRead)
    {
        (long, long Id)? next = null;
        foreach (var (volume, waiting) in _byVolume)
            if (waiting.Count > 0 && canRead(volume) && (next is not { } best || waiting.Min.CompareTo(best) < 0)) next = waiting.Min;
        return next is { } found ? new TransferId(found.Id) : null;
    }
}
