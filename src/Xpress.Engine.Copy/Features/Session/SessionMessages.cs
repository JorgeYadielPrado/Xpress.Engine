using Xpress.Engine.Copy.Core;

namespace Xpress.Engine.Copy.Features.Session;

/// <summary>
/// Recoger la sesión entera. En un mismo turno, para que nada cambie de sitio a mitad: si no, un fichero que
/// pasa de «No caben» a la cola podría no salir en ninguna.
/// </summary>
/// <param name="ToSave">Para guardarla ya: lo de hasta ahora deja de estar pendiente de guardar.</param>
/// <param name="Closing">Es la última: el motor se cierra, y lo que se corte después no cambia lo guardado.</param>
internal sealed record CollectSession(bool ToSave = false, bool Closing = false) : IRequest<SessionDraft>;

/// <summary>Cada feature apunta en <paramref name="Draft"/> lo suyo.</summary>
internal sealed record Collecting(SessionDraft Draft) : IFact;

/// <summary>Le toca guardar (lo entrega el temporizador central).</summary>
internal sealed record SaveDue : ICommand;

/// <summary>Recoger y guardar la sesión (E/S: su trabajador).</summary>
internal sealed record SaveSession : IEffect;

/// <summary>Se intentó guardar.</summary>
/// <param name="Took">Lo que costó: con sesiones enormes se guarda más espaciado.</param>
internal sealed record SessionSaved(bool Saved, TimeSpan Took) : ICommand;

/// <summary>Un destino de una sesión guardada, y dónde está ahora (null: no está).</summary>
internal sealed record FoundTarget(SavedTarget Saved, string? Root, MarkerSeen Seen = default);

/// <summary>Da de alta los destinos de una sesión guardada, con lo que tenían. Contesta sus ids, en el mismo orden.</summary>
internal sealed record RestoreTargets(IReadOnlyList<FoundTarget> Targets) : IRequest<IReadOnlyList<TargetId>>;

/// <summary>Un destino vuelve de una sesión guardada: lo que tenía entregado, fallido y sin sitio.</summary>
internal sealed record TargetRestored(TargetId Target, SavedTarget Saved) : IFact;

/// <summary>Las raíces de los destinos conectados que aún no tienen nada (puede ser el disco de una sesión guardada).</summary>
internal sealed record GetEmptyRoots : IRequest<IReadOnlyList<(string Root, DeviceIdentity Identity)>>;

/// <summary>Un origen que se movía y a qué destinos (ya con su id) le falta o le falló.</summary>
/// <param name="Lost">Algún destino suyo no se puede seguir: el origen se queda.</param>
internal sealed record RestoredMove(SavedMove Saved, IReadOnlyList<(TargetId Target, string Path, bool Done)> Legs, bool Lost);

/// <summary>Seguir moviendo lo de una sesión guardada, en la tirada <paramref name="Job"/>.</summary>
internal sealed record RestoreMoves(JobId Job, IReadOnlyList<RestoredMove> Moves) : ICommand;

/// <summary>Lo que se va recogiendo de una sesión. Solo vive durante el turno que la recoge y quien la guarda.</summary>
internal sealed class SessionDraft
{
    private readonly Dictionary<TargetId, DraftTarget> _targets = [];

    public List<DraftMove> Moves { get; } = [];
    public List<DraftDrop> Drops { get; } = [];

    public DraftTarget Of(TargetId id)
    {
        if (!_targets.TryGetValue(id, out var target))
        {
            _targets[id] = target = new DraftTarget();
        }

        return target;
    }

    /// <summary>La sesión, o null si no hay nada que recordar.</summary>
    public SavedSession? Build(DateTimeOffset now)
    {
        var moves = Moves.Select(m => new SavedMove(m.Source, m.Length, m.LastWriteUtc, m.Volume, m.Drop, m.Options,
            [.. m.Legs.Where(l => _targets.ContainsKey(l.Target)).Select(l => new SavedLeg(_targets[l.Target].Session, l.Path, l.Done))])).ToList();
        var drops = Drops.Select(d => new SavedDrop(d.Paths,
            [.. d.Targets.Where(t => _targets.ContainsKey(t.Target)).Select(t => new SavedDropTarget(_targets[t.Target].Session, t.Structure))], d.Options)).ToList();
        var wanted = Moves.SelectMany(m => m.Legs).Select(l => l.Target).Concat(Drops.SelectMany(d => d.Targets).Select(t => t.Target)).ToHashSet();
        var targets = _targets.OrderBy(t => t.Key.Value)
            .Where(t => t.Value is { Root: not null } d && (d.HasFiles || wanted.Contains(t.Key)))
            .Select(t => t.Value.Build()).ToList();
        return targets.Count == 0 ? null : new SavedSession(now, targets, moves, drops);
    }
}

/// <summary>Un origen que se mueve, mientras se recoge.</summary>
internal sealed record DraftMove(string Source, long Length, DateTime LastWriteUtc, string Volume, string? Drop, MoveOptions Options, IReadOnlyList<(TargetId Target, string Path, bool Done)> Legs);

/// <summary>Algo tirado que aún no está entero en la cola, mientras se recoge.</summary>
internal sealed record DraftDrop(IReadOnlyList<string> Paths, IReadOnlyList<(TargetId Target, Structure Structure)> Targets, CopyOptions Options);

/// <summary>Un destino, mientras se recoge.</summary>
internal sealed class DraftTarget
{
    public Guid Session { get; set; }
    public string? Root { get; set; }
    public TargetConfig Config { get; set; } = new();
    public DeviceData Device { get; set; } = DeviceData.Unknown;
    public string? Alias { get; set; }
    public IReadOnlyDictionary<string, string>? Labels { get; set; }
    public bool HadMarker { get; set; }
    public Guid? Uuid { get; set; }
    public IReadOnlyList<SavedFile> Delivered { get; set; } = [];
    public List<SavedFile> Pending { get; } = [];

    /// <summary>Las rutas en el orden que puso el usuario; null, el de llegada.</summary>
    public IReadOnlyList<string>? Order { get; set; }
    public IReadOnlyList<SavedFile> Failed { get; set; } = [];
    public IReadOnlyList<SavedFile> NoRoom { get; set; } = [];
    public IReadOnlyList<string> CopiedAndGone { get; set; } = [];

    public bool HasFiles => Delivered.Count + Pending.Count + Failed.Count + NoRoom.Count > 0;

    private IEnumerable<SavedFile> InOrder()
    {
        if (Order is null)
        {
            return Pending;
        }

        var places = new Dictionary<string, int>(Paths.Comparer);
        for (var i = 0; i < Order.Count; i++)
        {
            places[Order[i]] = i;
        }

        return Pending.OrderBy(f => places.GetValueOrDefault(f.Path, int.MaxValue));
    }

    public SavedTarget Build() => new(Session, Root!, Config, Device.Identity.Values, Alias, HadMarker, Delivered,
        [.. InOrder().DistinctBy(f => f.Path, Paths.Comparer)],   // lo que vuelve a planificarse sale también de su lista de antes
        Failed, NoRoom, CopiedAndGone, Device.Kind, Labels, Uuid);
}
