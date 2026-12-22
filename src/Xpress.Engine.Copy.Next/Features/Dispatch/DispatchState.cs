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

    /// <summary>Lo suyo en espera (solo destinos aislados).</summary>
    public OwnQueue Own { get; } = new();

    /// <summary>Su prioridad: con más, el lector lo atiende antes.</summary>
    public int Priority { get; set; }

    /// <summary>Puede empezar ficheros nuevos (no está en pausa).</summary>
    public bool CanStart { get; set; } = true;

    /// <summary>Copiando un fichero por su cuenta (directa o aislada): no empieza otro.</summary>
    public bool Busy { get; set; }

    /// <summary>Está en una lectura en curso: no entra en otra hasta que acabe.</summary>
    public bool InRead { get; set; }

    /// <summary>Carriles recibidos de lecturas compartidas que aún no terminó de escribir.</summary>
    public int Lanes { get; set; }

    /// <summary>Bytes de esos carriles: con su RAM llena (<see cref="MemoryProfile.CapOf"/>), no entra en más lecturas.</summary>
    public long LaneBytes { get; set; }

    /// <summary>No tiene nada entre manos ni leyéndose para él.</summary>
    public bool IsFree => CanStart && !Busy && !InRead && Lanes == 0;
}

/// <summary>Una lectura compartida. Su RAM vuelve cuando el lector acabó y todos sus carriles también.</summary>
/// <param name="disk">El disco del que lee.</param>
internal sealed class ActiveRead(long id, string disk, int budget, IReadOnlyList<TargetId> targets)
{
    public long Id { get; } = id;
    public string Disk { get; } = disk;
    public int Budget { get; } = budget;
    public IReadOnlyList<TargetId> Targets { get; } = targets;
    public int OpenLanes { get; set; } = targets.Count;
    public bool ReadDone { get; set; }
}

/// <summary>Todo lo del reparto.</summary>
internal sealed class DispatchState(MemoryProfile memory)
{
    public MemoryProfile Memory { get; set; } = memory;

    /// <summary>La RAM libre del sistema, si se sabe.</summary>
    public long? FreeRam { get; set; }

    public Dictionary<TargetId, TargetSlot> Targets { get; } = [];
    public Dictionary<string, VolumeQueue> Volumes { get; } = new(Paths.Comparer);

    /// <summary>Lo que espera o se está copiando: por id.</summary>
    public Dictionary<TransferId, Waiting> Transfers { get; } = [];

    /// <summary>Las que ya empezaron a copiarse (las demás esperan en una cola).</summary>
    public HashSet<TransferId> Running { get; } = [];

    /// <summary>Lo pedido copiar primero, con el orden en que se pidió.</summary>
    public Dictionary<TransferId, long> Firsts { get; } = [];

    /// <summary>Las lecturas en curso, por su id.</summary>
    public Dictionary<long, ActiveRead> Reads { get; } = [];

    /// <summary>La lectura de cada carril aún abierto.</summary>
    public Dictionary<TransferId, ActiveRead> LaneReads { get; } = [];

    /// <summary>Trozos del techo de RAM reservados por las lecturas que aún no la devolvieron.</summary>
    public int Reserved { get; set; }

    // Dónde espera cada transferencia compartida o directa (su entrada en la cola de su volumen).
    private readonly Dictionary<TransferId, SourceEntry> _entries = [];

    /// <summary>A la cola que le toca, en su sitio del orden de llegada.</summary>
    public void Enqueue(Waiting waiting)
    {
        var id = waiting.Info.Id;
        var first = Firsts.GetValueOrDefault(id);
        if (waiting.Route == Route.Isolated)
        {
            Targets[waiting.Info.TargetId].Own.Add(waiting.Volume, id, first);
            return;
        }
        if (!Volumes.TryGetValue(waiting.Volume, out var volume)) Volumes[waiting.Volume] = volume = new VolumeQueue();
        var entry = _entries[id] = volume.Join(waiting.Info);
        if (first != 0) volume.MoveFirst(entry, first);
    }

    /// <summary>Delante de lo suyo. Si espera un reintento, lo estará cuando vuelva a su cola.</summary>
    public void MoveFirst(Waiting waiting, long order)
    {
        var id = waiting.Info.Id;
        if (waiting.Route == Route.Isolated)
        {
            var own = Targets[waiting.Info.TargetId].Own;
            if (own.Remove(waiting.Volume, id, Firsts.GetValueOrDefault(id))) own.Add(waiting.Volume, id, order);
        }
        else if (_entries.TryGetValue(id, out var entry)) Volumes[waiting.Volume].MoveFirst(entry, order);
        Firsts[id] = order;
    }

    /// <summary>Fuera de su cola. Contesta si esperaba en ella.</summary>
    public bool Dequeue(Waiting waiting)
    {
        var id = waiting.Info.Id;
        if (waiting.Route == Route.Isolated) return Targets[waiting.Info.TargetId].Own.Remove(waiting.Volume, id, Firsts.GetValueOrDefault(id));
        if (!_entries.Remove(id, out var entry)) return false;
        Volumes[waiting.Volume].Leave(entry, id);
        return true;
    }
}
