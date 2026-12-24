namespace Xpress.Engine.Copy;

/// <summary>Dónde está cada destino y si se puede contar con él: lo que casi todos necesitan preguntar.</summary>
internal interface ITargetPlaces
{
    /// <summary>Su raíz, esté o no conectado. Null si ese destino no existe (o se retiró).</summary>
    public string? RootOf(TargetId id);

    public bool IsConnected(TargetId id);

    /// <summary>Se le puede dar un fichero nuevo.</summary>
    public bool CanStart(TargetId id);

    /// <summary>Cómo se escribe en él.</summary>
    public WriteMode WriteModeOf(TargetId id);

    /// <summary>Lo que se escribe en él está parado, sin cortar.</summary>
    public bool IsHeld(TargetId id);

    /// <summary>Alguien borra o renombra en él: es un momento, y su fichero no se corta por nada.</summary>
    public bool IsTouched(TargetId id);

    /// <summary>Solo lo para la pausa interna: sin ella podría empezar.</summary>
    public bool IsBrieflyStopped(TargetId id);

    /// <summary>Solo le falta que se acabe de escribir su marca: en un momento podrá empezar.</summary>
    public bool IsAboutToStart(TargetId id);
}

/// <summary>Qué va hacia cada destino.</summary>
internal interface ITargetWork
{
    /// <summary>Las rutas (relativas) hacia las que va algo, en cola o copiándose.</summary>
    public IReadOnlyCollection<string> GoingTo(TargetId id);

    public bool IsGoingTo(TargetId id, string relative);
}

/// <summary>Qué tiene cada destino por esta copia. Lo apunta <c>Inventory</c>; los demás solo preguntan.</summary>
internal interface ITargetContents
{
    public TargetContents? ContentsOf(TargetId id);

    /// <summary>Lo que otros tocan en él.</summary>
    public TouchedPaths? TouchedOf(TargetId id);
}

/// <summary>Los destinos que hay en el motor. Un aparato es uno de ellos, y siempre el mismo.</summary>
internal sealed class TargetRegistry : ITargetPlaces, ITargetWork, ITargetContents
{
    private readonly Dictionary<TargetId, Target> _targets = [];
    private int _lastId;

    public IReadOnlyDictionary<TargetId, Target> All => _targets;

    public Target? Find(TargetId id) => _targets.GetValueOrDefault(id);

    public Target Add(IDevice device, TargetConfig config, Guid session, bool connected = true)
    {
        var target = new Target(new TargetId(++_lastId), device, config, session, connected);
        _targets[target.Id] = target;
        return target;
    }

    public void Remove(TargetId id) => _targets.Remove(id);

    public string? RootOf(TargetId id) => Find(id)?.Device.Root;

    public bool IsConnected(TargetId id) => Find(id) is { IsConnected: true };

    public bool CanStart(TargetId id) => Find(id) is { Gate.CanStartFile: true };

    public WriteMode WriteModeOf(TargetId id) => Find(id)?.WriteMode ?? WriteMode.Buffered;

    public bool IsHeld(TargetId id) => Find(id) is { Gate.MustHold: true };

    public bool IsTouched(TargetId id) => Find(id) is { Gate.Changing: > 0 };

    public bool IsBrieflyStopped(TargetId id) => Find(id) is { Gate: { Changing: > 0 } gate } && (gate with { Changing = 0 }).CanStartFile;

    public bool IsAboutToStart(TargetId id) => Find(id) is { Mark.IsWriting: true } target && (target.Gate with { Unmarked = false }).CanStartFile;

    public IReadOnlyCollection<string> GoingTo(TargetId id) => Find(id)?.Work.GoingTo ?? [];

    public bool IsGoingTo(TargetId id, string relative) => Find(id)?.Work.OwnerOf(relative) is not null;

    public TargetContents? ContentsOf(TargetId id) => Find(id)?.Contents;

    public TouchedPaths? TouchedOf(TargetId id) => Find(id)?.Touched;
}
