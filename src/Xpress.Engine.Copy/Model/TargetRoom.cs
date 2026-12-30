namespace Xpress.Engine.Copy;

/// <summary>Un fichero que espera sitio.</summary>
internal sealed class NoRoomEntry(TransferId id, string relative, string source, long length)
{
    public TransferId Id { get; } = id;
    public string Relative { get; } = relative;
    public string Source { get; set; } = source;
    public long Length { get; } = length;

    /// <summary>La tirada que lo está volviendo a planificar (mientras, no sale en la lista).</summary>
    public JobId? Requeuing { get; set; }
}

/// <summary>El sitio que queda en un destino y lo que espera a que lo haya.</summary>
internal sealed class TargetRoom
{
    private readonly LinkedList<NoRoomEntry> _entries = new();
    private readonly Dictionary<string, LinkedListNode<NoRoomEntry>> _byPath = new(Paths.Comparer);
    private readonly Dictionary<TransferId, LinkedListNode<NoRoomEntry>> _byId = [];
    private readonly HashSet<TransferId> _running = [];


    /// <summary>
    /// Bytes libres según la última medida que vale, menos lo escrito entero desde entonces. Null: no se
    /// sabe, y no se corta nada.
    /// </summary>
    public long? Free { get; private set; }

    /// <summary>Cambia cada vez que empieza o acaba una escritura.</summary>
    public long Epoch { get; private set; }

    /// <summary>Lo que espera sitio, en orden (sin lo que ya se está volviendo a planificar).</summary>
    public IEnumerable<NoRoomEntry> Listed => _entries.Where(e => e.Requeuing is null);

    public IEnumerable<NoRoomEntry> Entries => _entries;

    /// <summary>Todo lo que espera sitio, también lo que se está volviendo a planificar.</summary>
    public IReadOnlyList<SavedFile> ToSave() => [.. _entries.Select(e => new SavedFile(e.Source, e.Relative, e.Length))];

    public bool Has(string relative) => _byPath.ContainsKey(relative);

    public bool HasEntries => _entries.Count > 0;

    /// <summary>Bytes de lo que espera sitio.</summary>
    public long EntryBytes { get; private set; }

    public int EntryCount => _entries.Count;

    /// <summary>
    /// Una medida nueva. Si algo empezó o acabó mientras se medía, no vale. Con un parcial abierto el
    /// sistema se queda corto (ya reservó o escribió parte): entonces solo vale si dice más.
    /// </summary>
    public void Measured(long? bytes, long epoch)
    {
        if (bytes is not { } free || epoch != Epoch)
        {
            return;
        }

        if (_running.Count == 0 || Free is null || free > Free)
        {
            Free = free;
        }
    }

    public void Started(TransferId id)
    {
        _running.Add(id);
        Epoch++;
    }

    public void Stopped(TransferId id)
    {
        if (_running.Remove(id))
        {
            Epoch++;
        }
    }

    /// <summary>Se escribió entero: eso ocupa, hasta la próxima medida.</summary>
    public void Written(long bytes) => Free -= bytes;

    /// <summary>Espera sitio. Una ruta sale una vez: manda lo último que se tiró.</summary>
    public void Add(NoRoomEntry entry)
    {
        RemovePath(entry.Relative);
        var node = _entries.AddLast(entry);
        _byPath[entry.Relative] = node;
        _byId[entry.Id] = node;
        EntryBytes += entry.Length;
    }

    public void RemovePath(string relative)
    {
        if (_byPath.TryGetValue(relative, out var node))
        {
            Remove(node);
        }
    }

    public void Remove(TransferId id)
    {
        if (_byId.TryGetValue(id, out var node))
        {
            Remove(node);
        }
    }

    public void Clear()
    {
        _entries.Clear();
        _byPath.Clear();
        _byId.Clear();
        EntryBytes = 0;
    }

    private void Remove(LinkedListNode<NoRoomEntry> node)
    {
        _entries.Remove(node);
        _byPath.Remove(node.Value.Relative);
        _byId.Remove(node.Value.Id);
        EntryBytes -= node.Value.Length;
    }

    /// <summary>Lo que quedó sin resolver de una tirada que lo volvía a planificar.</summary>
    public List<NoRoomEntry> LeftBy(JobId job) => [.. _entries.Where(e => e.Requeuing == job)];
}
