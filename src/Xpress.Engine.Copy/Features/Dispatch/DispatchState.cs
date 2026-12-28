using Xpress.Engine.Copy.Features.Planning;

namespace Xpress.Engine.Copy.Features.Dispatch;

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
/// <param name="From">Lo que ya está en su parcial: se lee desde ahí.</param>
internal sealed record Waiting(TransferInfo Info, Route Route, string Volume, DateTime LastWriteUtc = default, long From = 0)
{
    /// <summary>Lo que le falta por leer.</summary>
    public long Left => Info.Length - From;
}

/// <summary>Un destino, visto por el reparto.</summary>
internal sealed class TargetSlot(TargetConfig config, Func<bool> canStart)
{
    public TargetConfig Config { get; } = config;

    /// <summary>Lo suyo en espera (solo destinos aislados).</summary>
    public OwnQueue Own { get; } = new();

    /// <summary>Su prioridad: con más, el lector lo atiende antes.</summary>
    public int Priority { get; set; }

    /// <summary>Puede empezar ficheros nuevos (no está en pausa).</summary>
    public bool CanStart => canStart();

    /// <summary>Copiando un fichero por su cuenta (directa o aislada): no empieza otro.</summary>
    public bool Busy { get; set; }

    /// <summary>Parado por la pausa interna desde hace nada: seguirá en un momento.</summary>
    public bool IsBrief { get; set; }

    /// <summary>Está en una lectura en curso: no entra en otra hasta que acabe.</summary>
    public bool InRead { get; set; }

    /// <summary>Carriles recibidos de lecturas compartidas que aún no terminó de escribir.</summary>
    public int Lanes { get; set; }

    /// <summary>
    /// Lo que le queda por escribir de esos carriles: lo que ocupa en RAM. Mientras le quede sitio
    /// (<see cref="MemoryProfile.RamOf"/>) sigue recibiendo ficheros, aunque esté escribiendo.
    /// </summary>
    public long LaneBytes { get; set; }

    /// <summary>
    /// Se le puede leer algo, si además le cabe: ni parado ni en otra lectura. Uno que copia por su cuenta no lee para sí mientras tanto: haría
    /// esperar a los demás de la lectura lo que le quede de su fichero.
    /// </summary>
    public bool CanReceive => CanStart && !InRead && !(Busy && Config.Read == ReadMode.Isolated);

    /// <summary>No tiene nada entre manos ni leyéndose para él.</summary>
    public bool IsFree => CanStart && !Busy && !InRead && Lanes == 0;
}

/// <summary>Un disco de origen, visto por el reparto: cómo se quiere leer.</summary>
internal sealed class ReaderSlot
{
    public bool Paused { get; set; }

    /// <summary>No está: no se le pide nada hasta que vuelva.</summary>
    public bool Away { get; set; }

    /// <summary>Cuántos ficheros a la vez, de él y de cada uno que le ayuda.</summary>
    public int Parallel { get; set; } = 1;

    /// <summary>Los discos que le ayudan y lo que tiene cada uno, por la ruta del original.</summary>
    public Dictionary<string, Dictionary<string, SourceFile>> Helpers { get; } = new(Paths.Comparer);
}

/// <summary>Una lectura compartida. Su RAM vuelve cuando el lector acabó y todos sus carriles también.</summary>
/// <param name="file">El fichero, por la ruta del original, y el volumen en cuya cola estaba.</param>
/// <param name="disk">El disco del que se lee: el mismo, o uno que le ayuda.</param>
internal sealed class ActiveRead(long id, (string Volume, string Path) file, string disk, int budget, IReadOnlyList<TargetId> targets)
{
    public long Id { get; } = id;
    public string Volume { get; } = file.Volume;
    public string Path { get; } = file.Path;
    public string Disk { get; } = disk;
    public bool Helped => !Paths.Comparer.Equals(Volume, Disk);

    /// <summary>Trozos de RAM que aún tiene reservados.</summary>
    public int Budget { get; set; } = budget;
    public IReadOnlyList<TargetId> Targets { get; } = targets;

    /// <summary>Lo que le falta por escribir a cada carril abierto.</summary>
    public Dictionary<TransferId, long> LanesLeft { get; } = [];
    public bool ReadDone { get; set; }
}

/// <summary>Todo lo del reparto.</summary>
internal sealed class DispatchState(ITargetPlaces places, MemoryProfile memory)
{
    /// <summary>Dónde escribe un destino ahora.</summary>
    public string RootOf(TargetId id) => places.RootOf(id)!;

    /// <summary>Cómo escribe un destino ese fichero.</summary>
    public WriteMode WriteOf(TransferInfo info) => Targets[info.TargetId].Config.ModeFor(places.WriteModeOf(info.TargetId), info.Length);

    /// <summary>Puede empezar ficheros: ni parado ni, si es un celular, leyéndose de él.</summary>
    public bool CanStart(TargetId id) => places.CanStart(id) && !(DevicePath.LineOf(RootOf(id)) is { } phone && IsRead(phone));

    /// <summary>Un celular hace una sola cosa a la vez: de uno que está con algo no se empieza a leer.</summary>
    public bool IsLineFree(string volume) => DevicePath.LineOf(volume) is not { } phone
        || !IsRead(phone) && !Targets.Any(t => (t.Value.Busy || t.Value.Lanes > 0) && Paths.Comparer.Equals(DevicePath.LineOf(RootOf(t.Key)), phone));

    private bool IsRead(string phone) => Reads.Values.Any(r => Paths.Comparer.Equals(DevicePath.LineOf(r.Disk), phone));

    /// <summary>Lo que escribe está parado, sin cortar.</summary>
    public bool IsHeld(TargetId id) => places.IsHeld(id);

    /// <summary>Está parado solo un momento, porque alguien lo está tocando.</summary>
    public bool IsTouched(TargetId id) => places.IsTouched(id);

    /// <summary>En un momento podrá empezar.</summary>
    public bool IsAboutToStart(TargetId id) => places.IsAboutToStart(id) || Targets[id].IsBrief;

    public MemoryProfile Memory { get; set; } = memory;

    /// <summary>La RAM libre del sistema, si se sabe.</summary>
    public long? FreeRam { get; set; }

    public Dictionary<TargetId, TargetSlot> Targets { get; } = [];
    /// <summary>Lo que espera a leerse de cada disco. Uno existe mientras le queda algo.</summary>
    public Dictionary<string, VolumeQueue> Volumes { get; } = new(Paths.Comparer);

    /// <summary>Lo que espera o se está copiando: por id.</summary>
    public IReadOnlyDictionary<TransferId, Waiting> Transfers => _transfers;

    /// <summary>Cuánto le falta a cada volumen de <see cref="Transfers"/>. Lo de un aislado no: tiene su propio lector.</summary>
    public Dictionary<string, (int Files, long Bytes)> Load { get; } = new(Paths.Comparer);

    private readonly Dictionary<TransferId, Waiting> _transfers = [];
    private readonly Dictionary<string, ReaderSlot> _readers = new(Paths.Comparer);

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

    public ReaderSlot Reader(string volume)
    {
        if (!_readers.TryGetValue(volume, out var reader))
        {
            _readers[volume] = reader = new ReaderSlot();
        }

        return reader;
    }

    /// <summary>De un disco se puede empezar a leer.</summary>
    public bool CanRead(string volume) => !_readers.TryGetValue(volume, out var reader) || reader is { Paused: false, Away: false };

    /// <summary>Se quiere leer de él, esté o no: otro disco con lo mismo puede ayudar.</summary>
    public bool WantsReading(string volume) => !_readers.TryGetValue(volume, out var reader) || !reader.Paused;

    /// <summary>Una transferencia nueva, o como queda ahora una que ya estaba.</summary>
    public Waiting Put(Waiting waiting)
    {
        Drop(waiting.Info.Id);
        _transfers[waiting.Info.Id] = waiting;
        Count(waiting, 1);
        return waiting;
    }

    public Waiting? Drop(TransferId id)
    {
        if (!_transfers.Remove(id, out var waiting))
        {
            return null;
        }

        Count(waiting, -1);
        return waiting;
    }

    private void Count(Waiting waiting, int sign)
    {
        if (waiting.Route == Route.Isolated)
        {
            return;
        }

        var (files, bytes) = Load.GetValueOrDefault(waiting.Volume);
        if (files + sign == 0)
        {
            Load.Remove(waiting.Volume);
        }
        else
        {
            Load[waiting.Volume] = (files + sign, bytes + sign * waiting.Info.Length);
        }
    }

    /// <summary>A la cola que le toca, en su sitio del orden de llegada.</summary>
    public void Enqueue(Waiting waiting)
    {
        var id = waiting.Info.Id;
        var first = Firsts.GetValueOrDefault(id);
        if (waiting.Route == Route.Isolated)
        {
            Targets[waiting.Info.TargetId].Own.Add(waiting.Volume, id);
            return;
        }
        if (!Volumes.TryGetValue(waiting.Volume, out var volume))
        {
            Volumes[waiting.Volume] = volume = new VolumeQueue();
        }

        var entry = _entries[id] = volume.Join(waiting.Info, waiting.LastWriteUtc, waiting.From);
        if (first != 0)
        {
            volume.MoveFirst(entry, first);
        }
    }

    /// <summary>Delante de lo suyo. Si espera un reintento, lo estará cuando vuelva a su cola.</summary>
    public void MoveFirst(Waiting waiting, long order)
    {
        var id = waiting.Info.Id;
        if (waiting.Route == Route.Isolated)
        {
            Targets[waiting.Info.TargetId].Own.MoveFirst(waiting.Volume, id, order);
        }
        else if (_entries.TryGetValue(id, out var entry))
        {
            Volumes[waiting.Volume].MoveFirst(entry, order);
        }

        Firsts[id] = order;
    }

    /// <summary>Espera en su cola (no en un reintento, ni copiándose).</summary>
    public bool IsQueued(Waiting waiting) => waiting.Route == Route.Isolated
        ? Targets[waiting.Info.TargetId].Own.Contains(waiting.Volume, waiting.Info.Id) : _entries.ContainsKey(waiting.Info.Id);

    /// <summary>Fuera de su cola. Contesta si esperaba en ella.</summary>
    public bool Dequeue(Waiting waiting)
    {
        var id = waiting.Info.Id;
        if (waiting.Route == Route.Isolated)
        {
            return Targets[waiting.Info.TargetId].Own.Remove(waiting.Volume, id);
        }

        if (!_entries.Remove(id, out var entry))
        {
            return false;
        }

        var volume = Volumes[waiting.Volume];
        volume.Leave(entry, id);
        if (volume.IsEmpty)
        {
            Volumes.Remove(waiting.Volume);   // sin nada que leer, ya no hay lector
        }

        return true;
    }
}
