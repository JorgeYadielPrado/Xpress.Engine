namespace Xpress.Engine.Copy.Features.Dispatch;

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
    private static readonly Comparer<SourceEntry> _order = Comparer<SourceEntry>.Create((a, b) => Place(a).CompareTo(Place(b)));

    private readonly Dictionary<(string Path, long From), SourceEntry> _byPath = new(PathAndFrom.Instance);
    private readonly Dictionary<TargetId, SortedSet<SourceEntry>> _byTarget = [];

    public bool IsEmpty => _byPath.Count == 0;

    /// <summary>Cuántos ficheros esperan, cada uno una vez aunque vaya a varios destinos.</summary>
    public int Files => _byPath.Count;

    /// <summary>Lo que falta por leer de ellos.</summary>
    public long Bytes { get; private set; }

    /// <summary>Entra en la cola, o vuelve a ella, en su sitio del orden de llegada.</summary>
    public SourceEntry Join(TransferInfo info, DateTime lastWriteUtc, long from = 0)
    {
        if (!_byPath.TryGetValue((info.SourcePath, from), out var entry))
        {
            _byPath[(info.SourcePath, from)] = entry = new SourceEntry(info.SourcePath, info.Length, info.Id, lastWriteUtc, from);
            Bytes += entry.Length - entry.From;
        }
        entry.Join(info.Id, info.TargetId);
        if (!_byTarget.TryGetValue(info.TargetId, out var his))
        {
            _byTarget[info.TargetId] = his = new SortedSet<SourceEntry>(_order);
        }

        his.Add(entry);
        return entry;
    }

    public void Leave(SourceEntry entry, TransferId id)
    {
        var member = entry.Members.Find(m => m.Id == id);
        if (!entry.Members.Remove(member))
        {
            return;
        }

        if (!entry.Members.Exists(m => m.Target == member.Target))
        {
            _byTarget[member.Target].Remove(entry);
        }

        if (entry.Members.Count == 0 && _byPath.Remove((entry.Path, entry.From)))
        {
            Bytes -= entry.Length - entry.From;
        }
    }

    /// <summary>Si algún destino de los que esperan algo aquí es así.</summary>
    public bool Any(Func<TargetId, bool> isSo) => _byTarget.Any(t => t.Value.Count > 0 && isSo(t.Key));

    /// <summary>Lo primero que espera un destino aquí.</summary>
    public IEnumerable<SourceEntry> FirstOf(TargetId target, int count) => _byTarget.TryGetValue(target, out var his) ? his.Take(count) : [];

    /// <summary>Pasa la entrada delante de todo, detrás de lo pedido primero antes que ella.</summary>
    public void MoveFirst(SourceEntry entry, long order)
    {
        if (entry.FirstOrder != 0 && entry.FirstOrder <= order)
        {
            return;
        }

        var targets = entry.Members.Select(m => m.Target).Distinct().ToList();
        foreach (var target in targets)
        {
            _byTarget[target].Remove(entry);
        }

        entry.FirstOrder = order;
        foreach (var target in targets)
        {
            _byTarget[target].Add(entry);
        }
    }

    private static (long, long, long) Place(SourceEntry entry) => (PickRules.FirstKey(entry.FirstOrder), entry.First.Value, entry.From);

    private sealed class PathAndFrom : IEqualityComparer<(string Path, long From)>
    {
        public static PathAndFrom Instance { get; } = new();

        public bool Equals((string Path, long From) a, (string Path, long From) b) => a.From == b.From && Paths.Comparer.Equals(a.Path, b.Path);

        public int GetHashCode((string Path, long From) key) => HashCode.Combine(Paths.Comparer.GetHashCode(key.Path), key.From);
    }
}

/// <summary>
/// Lo que copia un destino aislado por su cuenta, por volumen de origen. Va en su orden: el de llegada, o el que ponga el usuario.
/// </summary>
internal sealed class OwnQueue
{
    private readonly Dictionary<string, SortedDictionary<(long, long), TransferId>> _byVolume = new(Paths.Comparer);

    // El sitio de cada una, espere o no: si vuelve a la cola, vuelve a él.
    private readonly Dictionary<TransferId, (long First, long Arrival)> _places = [];

    public void Add(string volume, TransferId id)
    {
        if (!_byVolume.TryGetValue(volume, out var waiting))
        {
            _byVolume[volume] = waiting = [];
        }

        waiting[PlaceOf(id)] = id;
    }

    public bool Contains(string volume, TransferId id) => _byVolume.TryGetValue(volume, out var waiting) && waiting.ContainsKey(PlaceOf(id));

    /// <summary>Contesta si estaba.</summary>
    public bool Remove(string volume, TransferId id) => _byVolume.TryGetValue(volume, out var waiting) && waiting.Remove(PlaceOf(id));

    /// <summary>Ya no va a volver.</summary>
    public void Forget(TransferId id) => _places.Remove(id);

    /// <summary>Delante de todo, detrás de lo pedido primero antes que ella.</summary>
    /// <param name="order">En qué orden se pidió.</param>
    public void MoveFirst(string volume, TransferId id, long order) => Move([(volume, id)], _ => (order, id.Value));

    /// <summary>En ese orden. Se reparten entre ellas los sitios que ya tenían: lo que llegue después sigue yendo detrás.</summary>
    public void Reorder(IReadOnlyList<(string Volume, TransferId Id)> order)
    {
        var places = order.Select(o => PlaceOf(o.Id)).Order().ToList();
        Move(order, i => places[i]);
    }

    private void Move(IReadOnlyList<(string Volume, TransferId Id)> moved, Func<int, (long, long)> place)
    {
        var waited = moved.Select(m => Remove(m.Volume, m.Id)).ToList();
        for (var i = 0; i < moved.Count; i++)
        {
            _places[moved[i].Id] = place(i);
        }

        for (var i = 0; i < moved.Count; i++)
        {
            if (waited[i])
            {
                Add(moved[i].Volume, moved[i].Id);
            }
        }
    }

    private (long, long) PlaceOf(TransferId id) => _places.TryGetValue(id, out var place) ? place : (long.MaxValue, id.Value);

    /// <summary>Lo siguiente que copiar, de los volúmenes que se pueden leer.</summary>
    public TransferId? Next(Func<string, bool> canRead)
    {
        KeyValuePair<(long, long), TransferId>? next = null;
        foreach (var (volume, waiting) in _byVolume)
        {
            if (waiting.Count > 0 && canRead(volume) && waiting.First() is var first && (next is not { } best || first.Key.CompareTo(best.Key) < 0))
            {
                next = first;
            }
        }

        return next?.Value;
    }
}
