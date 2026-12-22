using Xpress.Engine.Copy.Next.Features.Planning;

namespace Xpress.Engine.Copy.Next.Features.NoRoom;

/// <summary>Un fichero que espera sitio.</summary>
internal sealed class NoRoomEntry(TransferId id, string relative, string source, long length)
{
    public TransferId Id { get; } = id;
    public string Relative { get; } = relative;
    public string Source { get; } = source;
    public long Length { get; } = length;

    /// <summary>La tirada que lo está volviendo a planificar (mientras, no sale en la lista).</summary>
    public JobId? Requeuing { get; set; }
}

/// <summary>Un lote planificado que espera a que se mida el espacio de sus destinos.</summary>
internal sealed class HeldPlan(FilesPlanned plan)
{
    public FilesPlanned Plan { get; set; } = plan;

    /// <summary>Antes de medir hay que borrar y mover en sus destinos (<see cref="FilesPlanned.Sync"/>), y ya se pidió.</summary>
    public bool Syncing { get; set; }
    public bool Measured { get; set; }

    /// <summary>Se pidió ver qué está repetido (<see cref="FilesPlanned.Policy"/>).</summary>
    public bool Sifting { get; set; }

    /// <summary>Ya se sabe qué está repetido (o no hay que mirarlo).</summary>
    public bool Sifted { get; set; } = plan.Policy is null;
}

/// <summary>El espacio de un destino y lo que espera sitio en él.</summary>
internal sealed class TargetSpace(string root, bool auto)
{
    private readonly LinkedList<NoRoomEntry> _entries = new();
    private readonly Dictionary<string, LinkedListNode<NoRoomEntry>> _byPath = new(Paths.Comparer);
    private readonly Dictionary<TransferId, LinkedListNode<NoRoomEntry>> _byId = [];
    private readonly Dictionary<TransferId, (string Relative, long Length)> _open = [];
    private readonly HashSet<string> _openPaths = new(Paths.Comparer);
    private readonly HashSet<TransferId> _running = [];

    public string Root { get; set; } = root;
    public bool Auto { get; } = auto;
    public bool Online { get; set; } = true;

    /// <summary>
    /// Bytes libres según la última medida que vale, menos lo escrito entero desde entonces. Null: no se
    /// sabe, y no se corta nada.
    /// </summary>
    public long? Free { get; private set; }

    /// <summary>Lo que falta por escribir de lo que está en cola o copiándose.</summary>
    public long Pending { get; private set; }

    /// <summary>Lo que queda para algo nuevo.</summary>
    public long? Available => Free - Pending;

    /// <summary>Cambia cada vez que empieza o acaba una escritura.</summary>
    public long Epoch { get; private set; }

    public bool Idle => _open.Count == 0;

    /// <summary>Lo que espera sitio, en orden (sin lo que ya se está volviendo a planificar).</summary>
    public IEnumerable<NoRoomEntry> Listed => _entries.Where(e => e.Requeuing is null);

    /// <summary>Todo lo que espera sitio, también lo que se está volviendo a planificar.</summary>
    public IReadOnlyList<SavedFile> ToSave() => [.. _entries.Select(e => new SavedFile(e.Source, e.Relative, e.Length))];

    public bool HasEntries => _entries.Count > 0;

    /// <summary>Hacia dónde va algo en cola o copiándose, ahora (una copia).</summary>
    public IReadOnlySet<string> OpenPaths() => new HashSet<string>(_openPaths, Paths.Comparer);

    public bool IsOpen(string relative) => _openPaths.Contains(relative);

    /// <summary>
    /// Una medida nueva. Si algo empezó o acabó mientras se medía, no vale. Con un parcial abierto el
    /// sistema se queda corto (ya reservó o escribió parte): entonces solo vale si dice más.
    /// </summary>
    public void Measured(long? bytes, long epoch)
    {
        if (bytes is not { } free || epoch != Epoch) return;
        if (_running.Count == 0 || Free is null || free > Free) Free = free;
    }

    public void Queued(TransferId id, string relative, long length)
    {
        _open[id] = (relative, length);
        _openPaths.Add(relative);
        Pending += length;
    }

    /// <summary>Un reintento vuelve con el tamaño que tiene ahora su origen.</summary>
    public void Resized(TransferId id, long length)
    {
        if (!_open.TryGetValue(id, out var open)) return;
        Pending += length - open.Length;
        _open[id] = open with { Length = length };
    }

    public void Started(TransferId id)
    {
        _running.Add(id);
        Epoch++;
    }

    public void Stopped(TransferId id)
    {
        if (_running.Remove(id)) Epoch++;
    }

    public void Closed(TransferId id, bool written)
    {
        Stopped(id);
        if (!_open.Remove(id, out var open)) return;
        _openPaths.Remove(open.Relative);
        Pending -= open.Length;
        if (written) Free -= open.Length;
    }

    /// <summary>Espera sitio. Una ruta sale una vez: manda lo último que se tiró.</summary>
    public void Add(NoRoomEntry entry)
    {
        RemovePath(entry.Relative);
        var node = _entries.AddLast(entry);
        _byPath[entry.Relative] = node;
        _byId[entry.Id] = node;
    }

    public void RemovePath(string relative)
    {
        if (_byPath.TryGetValue(relative, out var node)) Remove(node);
    }

    public void Remove(TransferId id)
    {
        if (_byId.TryGetValue(id, out var node)) Remove(node);
    }

    public void Clear()
    {
        _entries.Clear();
        _byPath.Clear();
        _byId.Clear();
    }

    private void Remove(LinkedListNode<NoRoomEntry> node)
    {
        _entries.Remove(node);
        _byPath.Remove(node.Value.Relative);
        _byId.Remove(node.Value.Id);
    }

    /// <summary>Lo que quedó sin resolver de una tirada que lo volvía a planificar.</summary>
    public List<NoRoomEntry> LeftBy(JobId job) => [.. _entries.Where(e => e.Requeuing == job)];
}
