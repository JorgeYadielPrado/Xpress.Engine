namespace Xpress.Engine.Copy.Next;

/// <summary>Un disco que ayuda a un lector: lee lo mismo de otra copia.</summary>
/// <param name="Folder">La carpeta de ese disco con lo mismo.</param>
internal sealed record ReaderHelper(string Volume, string Folder);

/// <summary>Un ayudante recién añadido.</summary>
/// <param name="Files">Cuántos de los ficheros que esperan tiene.</param>
internal sealed record HelperAdded(ReaderHelper Helper, int Files, long Bytes);

/// <summary>Lo que dio cambiar de disco de origen. Si falta algo en el nuevo, no se cambió nada.</summary>
/// <param name="FromFolder">La carpeta del disco de antes que se cambia por <paramref name="ToFolder"/>.</param>
/// <param name="Files">Cuántas copias se leerán ya del nuevo, contando cada fichero una vez por destino.</param>
/// <param name="Missing">Lo que no está igual en el nuevo, relativo a <paramref name="FromFolder"/>.</param>
internal sealed record SourceSwitch(string FromFolder, string ToFolder, int Files, long Bytes, IReadOnlyList<string> Missing)
{
    public bool Switched => Missing.Count == 0;
}

/// <summary>Una lectura en curso: qué disco lee, qué fichero y por dónde va.</summary>
/// <param name="Read">Lo leído de él.</param>
/// <param name="Targets">A quién se lo da.</param>
/// <param name="Waits">Está parada: sus destinos tienen llena su RAM.</param>
internal sealed record ReadingFile(string Volume, string Path, long Read, long Length, IReadOnlyList<TargetId> Targets, bool Waits = false);

/// <summary>Lo leído de un disco en la sesión, para un lector.</summary>
/// <param name="Speed">Bytes por segundo en los últimos tres segundos. 0 si no lee.</param>
internal sealed record ReadTotals(int Files, long Bytes, double Speed)
{
    public static ReadTotals None { get; } = new(0, 0, 0);
}

/// <summary>Qué hace un lector.</summary>
internal enum ReaderState
{
    Reading,

    /// <summary>Sus destinos tienen llena su RAM: espera a que escriban.</summary>
    WaitingWriters,

    /// <summary>Los destinos de lo que le queda están en pausa o no están.</summary>
    WaitingTargets,

    /// <summary>Ya leyó todo: sus destinos acaban de escribir.</summary>
    Finished,

    /// <summary>Lo pausaron.</summary>
    Paused,

    /// <summary>Su disco no está: espera a que vuelva.</summary>
    Away,
}

/// <summary>Lo que se lee de un disco de origen, en un instante.</summary>
/// <param name="Volume">El disco: con él se pide a <see cref="CopyEngine.Reader"/>.</param>
/// <param name="IsPaused">No empieza a leer nada nuevo de él.</param>
/// <param name="Parallel">Cuántos ficheros puede leer a la vez.</param>
/// <param name="Files">Lo que le falta, contando cada fichero una vez por destino. Lo de un aislado no: lo lee él y va con su destino.</param>
/// <param name="Reading">Lo que se lee ahora para él, de su disco y de los que le ayudan.</param>
/// <param name="IsAway">No está: lo suyo espera a que vuelva.</param>
internal sealed record ReaderSnapshot(string Volume, bool IsPaused, int Parallel, IReadOnlyList<ReaderHelper> Helpers, int Files, long Bytes, IReadOnlyList<ReadingFile> Reading, bool IsAway = false)
{
    /// <summary>Quién es: el mismo aunque se cambie el disco del que lee.</summary>
    public Guid Id { get; init; }

    /// <summary>El disco del que leía antes de cambiarlo, si se cambió.</summary>
    public string? Previous { get; init; }

    /// <summary>Lo leído en la sesión de cada disco: el suyo y los que le ayudan.</summary>
    public IReadOnlyDictionary<string, ReadTotals> Totals { get; init; } = new Dictionary<string, ReadTotals>();

    public ReaderState State { get; init; }

    /// <summary>Lo leído entre todos.</summary>
    public ReadTotals Total => new(Totals.Values.Sum(t => t.Files), Totals.Values.Sum(t => t.Bytes), Totals.Values.Sum(t => t.Speed));

    /// <summary>Lo que le queda por empezar a leer, cada fichero una vez aunque vaya a varios destinos.</summary>
    public (int Files, long Bytes) Queued { get; init; }

    /// <summary>Lo leído y lo que le falta por leer, cada fichero una vez: con <see cref="Total"/>, para su barra.</summary>
    public (int Files, long Bytes) Whole => (Total.Files + Reading.Count + Queued.Files, Total.Bytes + Reading.Sum(r => Math.Max(0, r.Length - r.Read)) + Queued.Bytes);
}
