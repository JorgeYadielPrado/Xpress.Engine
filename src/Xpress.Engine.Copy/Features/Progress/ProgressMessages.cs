using Xpress.Engine.Copy.Core;

namespace Xpress.Engine.Copy.Features.Progress;

/// <summary>Cómo está todo ahora. En un mismo turno: las partes de la foto son del mismo instante.</summary>
internal sealed record TakePhoto : IRequest<PhotoDraft>;

/// <summary>Cada feature pone en <paramref name="Draft"/> lo suyo.</summary>
internal sealed record PhotoTaken(PhotoDraft Draft) : IFact;

/// <summary>Le toca tomar una muestra de la velocidad (lo entrega el temporizador central).</summary>
internal sealed record SampleSpeed : ICommand;

/// <summary>Se tomó una muestra: quien mida algo, que apunte la suya.</summary>
internal sealed record SpeedSampled : IFact;

/// <summary>Un destino lleva demasiado sin contestar a una escritura, o volvió a contestar.</summary>
internal sealed record TargetSlowed(TargetId Target, bool IsSlow) : IFact;

/// <summary>La foto mientras se toma. Los destinos los pone su dueño (Targets); el orden es el de alta.</summary>
internal sealed class PhotoDraft
{
    private readonly Dictionary<TargetId, PhotoTarget> _targets = [];
    private readonly Dictionary<string, PhotoReader> _readers = new(Paths.Comparer);

    public bool IsPaused { get; set; }

    /// <summary>La RAM libre del equipo, si se sabe.</summary>
    public long? SystemFreeRam { get; set; }

    public PhotoTarget Of(TargetId id)
    {
        if (!_targets.TryGetValue(id, out var target))
        {
            _targets[id] = target = new PhotoTarget();
        }

        return target;
    }

    public PhotoReader Reader(string volume)
    {
        if (!_readers.TryGetValue(volume, out var reader))
        {
            _readers[volume] = reader = new PhotoReader();
        }

        return reader;
    }

    public EngineSnapshot Build(long ramInUse, long ramCapacity, EngineHealth health) =>
        new([.. _targets.Where(t => t.Value.Root is not null).OrderBy(t => t.Key.Value).Select(t => t.Value.Build(t.Key))],
            [.. _readers.Where(r => r.Value.IsWanted).OrderBy(r => r.Key, Paths.Comparer).Select(r => r.Value.Build(r.Key))], IsPaused, ramInUse, ramCapacity, SystemFreeRam, health);
}

/// <summary>Un destino, mientras se toma la foto.</summary>
internal sealed class PhotoTarget
{
    public string? Root { get; set; }
    public string? Alias { get; set; }
    public bool CarriesAlias { get; set; }
    public Guid Session { get; set; }
    public bool IsConnected { get; set; }
    public bool IsPaused { get; set; }
    public FileCounts Files { get; set; } = FileCounts.None;
    public int FilesFailed { get; set; }
    public EndingCounts Endings { get; set; } = EndingCounts.None;
    public RoomInfo Room { get; set; } = new(null, 0, 0);
    public SpeedInfo Speed { get; set; } = SpeedInfo.None;
    public IReadOnlyList<RunningFile> Running { get; set; } = [];
    public bool IsSlow { get; set; }
    public IReadOnlyDictionary<string, string>? Labels { get; set; }
    public RamInfo Ram { get; set; } = RamInfo.None;
    public ReadMode Read { get; set; }
    public int Priority { get; set; }
    public bool PausesAtNextFile { get; set; }

    public TargetSnapshot Build(TargetId id) => new(id, Root!, Alias, IsConnected, IsPaused, Files, FilesFailed, Endings, Room, Speed, Running, Ram, Read, Priority, PausesAtNextFile, IsSlow, Labels, Session, CarriesAlias);
}

/// <summary>Un disco de origen, mientras se toma la foto.</summary>
internal sealed class PhotoReader
{
    public bool IsPaused { get; set; }
    public bool IsAway { get; set; }
    public int Parallel { get; set; } = 1;
    public IReadOnlyList<ReaderHelper> Helpers { get; set; } = [];
    public int Files { get; set; }
    public long Bytes { get; set; }
    public List<ReadingFile> Reading { get; } = [];
    public Guid Id { get; set; }
    public string? Previous { get; set; }
    public IReadOnlyDictionary<string, ReadTotals> Totals { get; set; } = new Dictionary<string, ReadTotals>();

    /// <summary>Lo que le queda por empezar a leer, cada fichero una vez.</summary>
    public (int Files, long Bytes) Queued { get; set; }

    /// <summary>Y a alguien que lo pueda recibir.</summary>
    public bool CanServe { get; set; }

    /// <summary>Tiene algo que leer, o algún ajuste.</summary>
    public bool IsWanted => Files > 0 || IsPaused || IsAway || Parallel > 1 || Helpers.Count > 0;

    private ReaderState State => IsAway ? ReaderState.Away
        : Reading.Exists(r => !r.Waits) ? ReaderState.Reading   // lo que ya leía lo acaba, aunque se pause
        : IsPaused ? ReaderState.Paused
        : Reading.Count > 0 ? ReaderState.WaitingWriters
        : Queued.Files == 0 ? ReaderState.Finished
        : CanServe ? ReaderState.WaitingWriters : ReaderState.WaitingTargets;

    public ReaderSnapshot Build(string volume) => new(volume, IsPaused, Parallel, Helpers, Files, Bytes, Reading, IsAway)
    {
        Id = Id,
        Previous = Previous,
        Totals = Totals,
        State = State,
        Queued = Queued,
    };
}
