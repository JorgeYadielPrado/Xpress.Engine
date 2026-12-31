namespace Xpress.Engine.Copy;

/// <summary>El motor en un instante, para pintar una interfaz.</summary>
/// <param name="Readers">Los discos de origen con algo por leer, o con algún ajuste.</param>
/// <param name="RamInUse">Bytes leídos que esperan a escribirse.</param>
/// <param name="RamCapacity">El techo de esa memoria.</param>
/// <param name="SystemFreeRam">La RAM libre del equipo, si se sabe: se mira cada segundo.</param>
/// <param name="Health">Si alguna pieza del propio motor ha fallado.</param>
internal sealed record EngineSnapshot(IReadOnlyList<TargetSnapshot> Targets, IReadOnlyList<ReaderSnapshot> Readers, bool IsPaused, long RamInUse, long RamCapacity, long? SystemFreeRam, EngineHealth Health);

/// <summary>Los fallos de las piezas del propio motor (no los de los ficheros). Con ellos sigue copiando: son algo que arreglar en él.</summary>
/// <param name="Faults">Cuántos desde que se creó.</param>
/// <param name="Last">El último, tal como lo dijo el sistema.</param>
/// <param name="At">Cuándo fue.</param>
internal sealed record EngineHealth(int Faults, string? Last, DateTimeOffset? At)
{
    public static EngineHealth Fine { get; } = new(0, null, null);
}

/// <summary>La RAM de un destino.</summary>
/// <param name="InUse">Bytes leídos que esperan a escribirse en él.</param>
/// <param name="Limit">Hasta dónde puede llegar.</param>
internal sealed record RamInfo(long InUse, long Limit)
{
    public static RamInfo None { get; } = new(0, 0);
}

/// <summary>Lo que hay y habrá en un destino. Dice lo que hay en el dispositivo, no lo que se copió.</summary>
/// <param name="FilesDone">Ficheros de la sesión que están en él.</param>
/// <param name="FilesTotal">Esos y los que faltan. Una ruta cuenta una vez.</param>
/// <param name="FilesReplacing">De los que faltan, los que van a reemplazar a uno que ya está.</param>
/// <param name="BytesReplacing">Lo que ocupan los que se van a reemplazar: están, pero su trabajo falta.</param>
internal sealed record FileCounts(int FilesDone, long BytesDone, int FilesTotal, long BytesTotal, int FilesReplacing, long BytesReplacing)
{
    public static FileCounts None { get; } = new(0, 0, 0, 0, 0, 0);

    public FileCounts Plus(FileCounts x) => new(FilesDone + x.FilesDone, BytesDone + x.BytesDone, FilesTotal + x.FilesTotal, BytesTotal + x.BytesTotal, FilesReplacing + x.FilesReplacing, BytesReplacing + x.BytesReplacing);

    public FileCounts Minus(FileCounts x) => new(FilesDone - x.FilesDone, BytesDone - x.BytesDone, FilesTotal - x.FilesTotal, BytesTotal - x.BytesTotal, FilesReplacing - x.FilesReplacing, BytesReplacing - x.BytesReplacing);

    /// <summary>Lo que falta por copiar.</summary>
    public long BytesPending => BytesTotal - BytesDone + BytesReplacing;
}

/// <summary>Cómo acabaron los ficheros de un destino en la sesión.</summary>
/// <param name="CancelledNow">Bytes cancelados desde la última tirada: mientras los haya, su % no llega a 100.</param>
/// <param name="Recopied">Copiados otra vez a una ruta que ya se había entregado.</param>
internal sealed record EndingCounts(int Skipped, int Cancelled, int Recopied, long CancelledNow)
{
    public static EndingCounts None { get; } = new(0, 0, 0, 0);
}

/// <summary>El espacio de un destino.</summary>
/// <param name="Free">Bytes libres sin contar lo que está a medias, si se sabe.</param>
/// <param name="NoRoomFiles">Ficheros que esperan sitio.</param>
internal sealed record RoomInfo(long? Free, int NoRoomFiles, long NoRoomBytes);

/// <summary>La velocidad de un destino.</summary>
/// <param name="Average">Bytes por segundo en la sesión, sin contar pausas ni ratos sin trabajo. 0 hasta tener un segundo.</param>
/// <param name="Current">Lo de los últimos tres segundos. 0 si no escribe nada.</param>
/// <param name="Working">El tiempo que lleva trabajando en la sesión.</param>
internal sealed record SpeedInfo(double Average, double Current, TimeSpan Working)
{
    public static SpeedInfo None { get; } = new(0, 0, TimeSpan.Zero);
}

/// <summary>Un fichero que se está copiando.</summary>
internal sealed record RunningFile(TransferId Id, string DestinationPath, long Written, long Length);

/// <summary>Un destino en un instante. Lo que se calcula sale de sus partes: no hay dos cuentas de lo mismo.</summary>
/// <param name="Read">Cómo lee: con los demás, o por su cuenta.</param>
/// <param name="Priority">Con más, su lector lo atiende antes.</param>
/// <param name="PausesAtNextFile">Se pausó entre ficheros (<see cref="PauseAt.NextFile"/>).</param>
/// <param name="IsSlow">Lleva un rato sin contestar a una escritura (<see cref="TargetSlow"/>).</param>
/// <param name="Labels">Lo que el cliente anotó de él (<see cref="CopyTarget.SetLabels"/>).</param>
/// <param name="Session">Su sesión: la de su marca y la que lleva el historial.</param>
/// <param name="Uuid">Qué aparato es: lo lleva escrito y no cambia nunca. Null, no lo lleva (un celular, uno que no deja escribir).</param>
internal sealed record TargetSnapshot(
    TargetId Id,
    string Root,
    string? Alias,
    bool IsConnected,
    bool IsPaused,
    FileCounts Files,
    int FilesFailed,
    EndingCounts Endings,
    RoomInfo Room,
    SpeedInfo Speed,
    IReadOnlyList<RunningFile> Running,
    RamInfo Ram,
    ReadMode Read = ReadMode.Shared,
    int Priority = 0,
    bool PausesAtNextFile = false,
    bool IsSlow = false,
    IReadOnlyDictionary<string, string>? Labels = null,
    Guid Session = default,
    Guid? Uuid = null)
{
    /// <summary>Pausado, pero aún acaba el fichero que tenía.</summary>
    public bool IsPausing => PausesAtNextFile && Running.Count > 0;

    /// <summary>Le queda algo por copiar: en curso, en cola, esperando un reintento o recopiando.</summary>
    public bool HasWork => Running.Count > 0 || Files.FilesTotal > Files.FilesDone || Files.FilesReplacing > 0;

    private long Writing => Running.Sum(r => Math.Min(r.Written, r.Length));

    /// <summary>Lo que se ve avanzar: lo que está (lo que se va a reemplazar cuenta como por copiar) y lo escrito de lo que está en curso.</summary>
    public long ProgressDone => Files.BytesDone - Files.BytesReplacing + Writing;

    public long ProgressTotal => Files.BytesTotal + Endings.CancelledNow;

    /// <summary>
    /// Para la barra. Con algo por terminar no llega a 100: el último fichero puede estar escrito entero y aún
    /// asegurándose en el disco.
    /// </summary>
    public double Percent
    {
        get
        {
            var open = HasWork;
            if (ProgressTotal <= 0)
            {
                return open ? 0 : 100;
            }

            var percent = 100.0 * ProgressDone / ProgressTotal;
            return open ? Math.Min(percent, 99.9) : percent;
        }
    }

    /// <summary>Lo que falta por escribir en él.</summary>
    public long BytesRemaining => Math.Max(0, Files.BytesPending - Writing);

    /// <summary>Lo que le queda a la velocidad media, si se sabe.</summary>
    public TimeSpan? Eta => BytesRemaining > 0 && Speed.Average > 0 ? TimeSpan.FromSeconds(BytesRemaining / Speed.Average) : null;

    /// <summary>El libre de ahora, si se sabe: lo escrito de lo que está en curso ya ocupa.</summary>
    public long? FreeNow => Room.Free is { } free ? Math.Max(0, free - Writing) : null;

    /// <summary>El libre que tendrá al terminar, si se sabe. No se mueve mientras copia: lo que se escribe ya estaba descontado.</summary>
    public long? FreeAfter => Room.Free - Files.BytesPending;
}

/// <summary>Cómo va una tirada, en todos sus destinos: cada fichero cuenta una vez por destino.</summary>
/// <param name="Files">Los planificados hasta ahora: crece mientras no esté <paramref name="IsPlanned"/>.</param>
/// <param name="Bytes">Lo que ocupan.</param>
/// <param name="FilesSettled">Los que ya acabaron, de la forma que sea.</param>
/// <param name="Writing">Lo escrito de los que están en curso.</param>
/// <param name="IsPlanned">Ya se sabe todo lo que tiene.</param>
internal sealed record JobProgress(int Files, long Bytes, int FilesSettled, long BytesSettled, long Writing, bool IsPlanned, bool IsFinished)
{
    /// <summary>Para la barra: lo resuelto y lo escrito a medias. Solo llega a 100 al terminar.</summary>
    public double Percent => IsFinished ? 100
        : Math.Min(99.9, Bytes > 0 ? 100.0 * (BytesSettled + Writing) / Bytes : Files > 0 ? 100.0 * FilesSettled / Files : 0);
}
