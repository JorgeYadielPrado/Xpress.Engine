namespace Xpress.Engine.Copy.Next.Features.Dispatch;

/// <summary>Cómo se copia una transferencia (lo decide la configuración de su destino).</summary>
internal enum Route
{
    /// <summary>Pequeña: la copia su destino entero (<see cref="SmallFileCopy.Direct"/>).</summary>
    Direct,

    /// <summary>Por el lector compartido del volumen de origen, con los demás destinos.</summary>
    Shared,

    /// <summary>Por el lector y escritor propios de su destino (<see cref="ReadMode.Isolated"/>).</summary>
    Isolated,
}

/// <summary>Una transferencia que espera a copiarse o se está copiando, con el volumen de su origen.</summary>
internal sealed record Waiting(TransferInfo Info, Route Route, string Volume);

/// <summary>Un destino, visto por el reparto.</summary>
internal sealed class TargetSlot(string root, TargetConfig config)
{
    public string Root { get; set; } = root;
    public TargetConfig Config { get; } = config;

    /// <summary>Lo suyo propio en espera (solo destinos aislados), en orden de llegada.</summary>
    public LinkedList<TransferId> Own { get; } = new();

    /// <summary>Su prioridad: con más, el lector lo atiende antes.</summary>
    public int Priority { get; set; }

    /// <summary>Puede empezar ficheros nuevos (no está en pausa).</summary>
    public bool CanStart { get; set; } = true;

    /// <summary>Copiando un fichero por su cuenta (directa o aislada): no empieza otro.</summary>
    public bool Busy { get; set; }

    /// <summary>Está en la lectura en curso de algún lector: no entra en otra hasta que acabe.</summary>
    public bool InRead { get; set; }

    /// <summary>Carriles recibidos de lecturas compartidas que aún no terminó de escribir.</summary>
    public int Lanes { get; set; }

    /// <summary>Bytes de esos carriles: con su RAM llena (<see cref="MemoryProfile.CapOf"/>), no entra en más lecturas.</summary>
    public long LaneBytes { get; set; }

}

/// <summary>Una lectura compartida con RAM reservada: la devuelve cuando el lector acabó y todos sus carriles también.</summary>
internal sealed class ActiveRead(int budget, int lanes)
{
    public int Budget { get; } = budget;
    public int OpenLanes { get; set; } = lanes;
    public bool ReadDone { get; set; }
}

/// <summary>Un fichero de origen en espera y los destinos que lo esperan.</summary>
internal sealed class SourceEntry(string path, long length, TransferId first)
{
    public string Path { get; } = path;
    public long Length { get; } = length;

    /// <summary>La primera transferencia que la trajo: su sitio en el orden de llegada.</summary>
    public TransferId First { get; } = first;
    public List<TransferId> Members { get; } = [];

    /// <summary>A cuántos destinos va (los que llegaron a esperarlo, aunque ya hayan empezado).</summary>
    public int Fanout { get; set; }

    /// <summary>En qué orden se pidió copiarlo primero; 0 si no se pidió.</summary>
    public long FirstOrder { get; set; }

    public void Join(TransferId id)
    {
        Members.Add(id);
        Fanout++;
    }
}

/// <summary>
/// La cola de un volumen de origen, agrupada por fichero y en orden de llegada: elegir el siguiente no
/// recorre cada transferencia, solo las primeras entradas.
/// </summary>
internal sealed class VolumeQueue
{
    private readonly LinkedList<SourceEntry> _entries = new();
    private readonly Dictionary<string, LinkedListNode<SourceEntry>> _byPath = new(Paths.Comparer);

    /// <summary>El lector de este volumen está leyendo (nunca hay dos lecturas a la vez del mismo volumen).</summary>
    public bool Reading { get; set; }

    /// <summary>Los destinos de la lectura en curso.</summary>
    public List<TargetId> ReadingFor { get; } = [];

    /// <summary>La lectura en curso.</summary>
    public ActiveRead? Current { get; set; }

    public int Count => _entries.Count;

    public LinkedListNode<SourceEntry>? First => _entries.First;

    public SourceEntry Add(string path, long length, TransferId id)
    {
        if (_byPath.TryGetValue(path, out var node)) return node.Value;
        var entry = new SourceEntry(path, length, id);
        _byPath[path] = _entries.AddLast(entry);
        return entry;
    }

    /// <summary>
    /// Vuelve a la cola lo cortado por una pausa, en su sitio del orden de llegada: delante de la primera
    /// entrada que llegó después (mirando solo las primeras: lo cortado estaba al frente).
    /// </summary>
    public SourceEntry Return(string path, long length, TransferId id, int window)
    {
        if (_byPath.TryGetValue(path, out var known)) return known.Value;
        var entry = new SourceEntry(path, length, id);
        var node = _entries.First;
        for (var seen = 0; node is not null && seen < window && (node.Value.FirstOrder != 0 || node.Value.First.Value < id.Value); seen++)
            node = node.Next;
        _byPath[path] = node is null ? _entries.AddLast(entry) : _entries.AddBefore(node, entry);
        return entry;
    }

    /// <summary>Pasa la entrada delante de todo, detrás de lo pedido primero antes que ella.</summary>
    public void MoveFirst(SourceEntry entry, long order)
    {
        if (!_byPath.TryGetValue(entry.Path, out var node) || (entry.FirstOrder != 0 && entry.FirstOrder <= order)) return;
        entry.FirstOrder = order;
        _entries.Remove(node);
        var at = _entries.First;
        while (at is not null && at.Value.FirstOrder != 0 && at.Value.FirstOrder < order) at = at.Next;
        if (at is null) _entries.AddLast(node);
        else _entries.AddBefore(at, node);
    }

    public void RemoveMember(SourceEntry entry, TransferId id)
    {
        entry.Members.Remove(id);
        if (entry.Members.Count == 0 && _byPath.Remove(entry.Path, out var node)) _entries.Remove(node);
    }
}

/// <summary>Todo lo del reparto.</summary>
internal sealed class DispatchState
{
    public Dictionary<TargetId, TargetSlot> Targets { get; } = [];
    public Dictionary<string, VolumeQueue> Volumes { get; } = new(Paths.Comparer);

    /// <summary>Lo que espera o se está copiando: por id.</summary>
    public Dictionary<TransferId, Waiting> Transfers { get; } = [];

    /// <summary>Las que ya empezaron a copiarse (las demás esperan en una cola).</summary>
    public HashSet<TransferId> Running { get; } = [];

    /// <summary>Lo pedido copiar primero que aún espera, con el orden en que se pidió.</summary>
    public Dictionary<TransferId, long> Firsts { get; } = [];

    /// <summary>Trozos del techo de RAM reservados por las lecturas que aún no la devolvieron.</summary>
    public int Reserved { get; set; }

    /// <summary>La lectura de cada carril aún abierto.</summary>
    public Dictionary<TransferId, ActiveRead> LaneReads { get; } = [];

    /// <summary>Dónde espera cada transferencia compartida o directa (su volumen y su entrada).</summary>
    public Dictionary<TransferId, (VolumeQueue Volume, SourceEntry Entry)> Places { get; } = [];

    public VolumeQueue VolumeOf(string volume)
    {
        if (!Volumes.TryGetValue(volume, out var queue)) Volumes[volume] = queue = new VolumeQueue();
        return queue;
    }
}
