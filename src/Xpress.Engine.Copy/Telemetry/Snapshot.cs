namespace Xpress.Engine.Copy;

/// <summary>Foto del engine en un instante, para pintar una interfaz.</summary>
public sealed record EngineSnapshot(
    IReadOnlyList<TargetSnapshot> Targets,
    long SharedRamInUse,
    long SharedRamCapacity,
    IReadOnlyList<ReaderSnapshot> Readers,   // lectores con trabajo ahora
    bool IsPaused = false,                    // pausa general (CopyEngine.Pause)
    EngineHealthInfo? Health = null,          // salud de los servicios de fondo
    long SharedRamRetained = 0);              // búferes libres guardados en el pool

/// <summary>Salud del engine: si algún servicio de fondo falló y se está recuperando.</summary>
public enum EngineHealth
{
    /// <summary>Todo funciona.</summary>
    Healthy,
    /// <summary>Algo falló; el engine sigue vivo y lo está reintentando.</summary>
    Degraded,
    /// <summary>Se está recuperando de un fallo.</summary>
    Recovering,
    /// <summary>El engine se está cerrando.</summary>
    Stopped,
}

/// <summary>
/// Estado de salud para la interfaz y el registro. Un fallo nunca deja el engine mudo: se publica
/// aquí con el componente y el motivo, y desaparece en cuanto ese componente vuelve a responder.
/// </summary>
/// <param name="State">Salud actual.</param>
/// <param name="Component">Servicio que falló (telemetría, reconexión, planificador…), o null.</param>
/// <param name="Reason">Último error, o null.</param>
/// <param name="Faults">Fallos acumulados desde que arrancó el engine.</param>
/// <param name="SinceUtc">Desde cuándo está en este estado.</param>
public sealed record EngineHealthInfo(EngineHealth State, string? Component, string? Reason, int Faults, DateTime SinceUtc);

/// <summary>Estado del indexado de un dispositivo, para la interfaz y el registro.</summary>
/// <param name="Depth">Profundidad configurada.</param>
/// <param name="Folders">Carpetas recordadas ahora.</param>
/// <param name="Pending">Carpetas que faltan por leer en la cola de fondo.</param>
/// <param name="Complete">No queda nada por leer.</param>
/// <param name="DiskReads">Lecturas de carpeta hechas en el disco desde que arrancó el índice.</param>
public sealed record IndexInfo(IndexDepth Depth, int Folders, int Pending, bool Complete, long DiskReads);

/// <summary>Qué hace un lector ahora.</summary>
public enum ReaderState
{
    /// <summary>Leyendo.</summary>
    Reading,
    /// <summary>La RAM libre del sistema está por debajo de la reserva: espera a que suba.</summary>
    WaitingFreeRam,
    /// <summary>Sus destinos tienen ocupada su RAM: espera a que escriban.</summary>
    WaitingWriters,
    /// <summary>Sus destinos están pausados.</summary>
    WaitingPaused,
    /// <summary>Ya leyó todo lo que tenía; sus destinos terminan de escribir.</summary>
    Finished,
    /// <summary>Sin trabajo.</summary>
    Idle,
    /// <summary>Lo pausaron: no empieza a leer ningún fichero nuevo hasta que lo continúen.</summary>
    Paused,
}

/// <summary>
/// Un lector: el compartido de un volumen de origen o el propio de un destino aislado.
/// </summary>
/// <param name="Volume">Volumen de origen que lee.</param>
/// <param name="IsIsolated">Es el lector propio de un destino aislado.</param>
/// <param name="TargetId">El destino aislado dueño de este lector, o null si es compartido.</param>
/// <param name="State">Qué hace ahora: leer o por qué espera.</param>
/// <param name="File">Fichero que lee ahora, o null.</param>
/// <param name="FileLength">Tamaño de ese fichero.</param>
/// <param name="FileRead">Lo leído de ese fichero.</param>
/// <param name="BytesRead">Lo leído en la sesión.</param>
/// <param name="FilesRead">Ficheros leídos enteros en la sesión.</param>
/// <param name="BytesPerSecond">Velocidad de lectura.</param>
/// <param name="TargetIds">Destinos a los que va el fichero actual.</param>
/// <param name="BytesTotal">Lo leído en la sesión más lo que le queda (el fichero actual y su cola).</param>
/// <param name="FilesTotal">Ficheros leídos más los que le quedan, contando el actual.</param>
/// <param name="Id">Identidad del lector: la misma aunque cambie el disco del que lee.</param>
/// <param name="Previous">Volumen del que leía antes de cambiar de lector, o null.</param>
/// <param name="Reading">Ficheros que lee ahora (puede leer varios a la vez).</param>
/// <param name="Parallel">Cuántos ficheros lee a la vez, como mucho (de su disco y de cada ayudante).</param>
/// <param name="Helpers">Discos que le ayudan.</param>
/// <param name="Paused">Lo pausaron (<see cref="CopyEngine.PauseReader"/>): no empieza ficheros nuevos.</param>
public sealed record ReaderSnapshot(
    string Volume,
    bool IsIsolated,
    int? TargetId,
    string? File,
    long FileLength,
    long FileRead,
    long BytesRead,
    int FilesRead,
    double BytesPerSecond,
    ReaderState State,
    IReadOnlyList<int> TargetIds,
    long BytesTotal = 0,
    int FilesTotal = 0,
    Guid Id = default,
    string? Previous = null,
    int Reading = 0,
    int Parallel = 1,
    IReadOnlyList<ReaderHelperInfo>? Helpers = null,
    bool Paused = false);

/// <summary>Un disco que ayuda a un lector.</summary>
/// <param name="Folder">Carpeta del ayudante que corresponde a lo que lee el lector.</param>
/// <param name="Volume">Volumen del ayudante.</param>
/// <param name="FilesRead">Ficheros que leyó él en la sesión.</param>
/// <param name="BytesRead">Lo que leyó él en la sesión.</param>
/// <param name="BytesPerSecond">Su velocidad de lectura.</param>
/// <param name="Reading">Ficheros que lee ahora.</param>
public sealed record ReaderHelperInfo(string Folder, string Volume, int FilesRead, long BytesRead, double BytesPerSecond, int Reading);

/// <summary>
/// Un destino en la foto del engine (<see cref="EngineSnapshot"/>). Los contadores <c>Files*</c> y
/// <c>Bytes*</c> dicen lo que hay en el dispositivo; <c>Progress*</c>, lo que se ve avanzar.
/// </summary>
public sealed record TargetSnapshot
{
    /// <summary>Id del destino (<see cref="Target.Id"/>).</summary>
    public required int Id { get; init; }

    /// <summary>Su raíz ahora.</summary>
    public required string Root { get; init; }

    /// <summary>Lee el origen por su cuenta (<see cref="Read.Isolated"/>).</summary>
    public required bool IsIsolated { get; init; }

    /// <summary>Está en pausa (él solo o por la pausa general).</summary>
    public required bool IsPaused { get; init; }

    /// <summary>Su dispositivo está.</summary>
    public required bool IsConnected { get; init; }

    /// <summary>Su prioridad (<see cref="Target.Priority"/>).</summary>
    public required int Priority { get; init; }

    /// <summary>Bytes entregados que siguen en el dispositivo (estadísticas y cobros).</summary>
    public required long BytesDone { get; init; }

    /// <summary><see cref="BytesDone"/> más lo que falta por copiar.</summary>
    public required long BytesTotal { get; init; }

    /// <summary>Ficheros entregados que siguen en el dispositivo.</summary>
    public required int FilesDone { get; init; }

    /// <summary><see cref="FilesDone"/> más los que faltan por copiar.</summary>
    public required int FilesTotal { get; init; }

    /// <summary>Fallidos en la sesión.</summary>
    public required int FilesFailed { get; init; }

    /// <summary>Omitidos en la sesión.</summary>
    public required int FilesSkipped { get; init; }

    /// <summary>Velocidad media de la sesión, sin pausas ni ratos ociosos; la ETA sale de ella.</summary>
    public required double BytesPerSecond { get; init; }

    /// <summary>Velocidad del momento: la media de las muestras cerradas de la ventana (<see cref="TelemetryOptions.SpeedWindow"/> partida en <see cref="TelemetryOptions.SpeedSamples"/>).</summary>
    public required double CurrentBytesPerSecond { get; init; }

    /// <summary>Lo que le queda, o null si no se sabe.</summary>
    public required TimeSpan? Eta { get; init; }

    /// <summary>Los ficheros en curso.</summary>
    public required IReadOnlyList<RunningFile> Running { get; init; }

    /// <summary>Ficheros ya entregados que se volvieron a copiar; no suman en <c>Files*</c>/<c>Bytes*</c>.</summary>
    public int FilesRecopied { get; init; }

    /// <summary>Tiempo trabajando en la sesión, sin pausas ni ratos ociosos.</summary>
    public TimeSpan Elapsed { get; init; }

    /// <summary>Lo que se ve avanzar: como <see cref="BytesDone"/>, pero una recopia pendiente vuelve a contar como por copiar. El % sale de aquí.</summary>
    public long ProgressDone { get; init; }

    /// <summary>El total del progreso (ver <see cref="ProgressDone"/>).</summary>
    public long ProgressTotal { get; init; }

    /// <summary>Recopias pendientes o en curso.</summary>
    public int FilesRecopying { get; init; }

    /// <summary>Cancelados en la sesión.</summary>
    public int FilesCancelled { get; init; }

    /// <summary>Cancelados desde la última tirada: mientras haya, el destino está «cancelado» y su % no llega a 100.</summary>
    public int FilesCancelledRecent { get; init; }

    /// <summary>Borrados en la sesión por Diferencias, Espejo o Sincronización.</summary>
    public int FilesDeleted { get; init; }

    /// <summary>Movidos en la sesión por Sincronización.</summary>
    public int FilesMoved { get; init; }

    /// <summary>Lo leído que espera en RAM a escribirse en este destino.</summary>
    public long RamInUse { get; init; }

    /// <summary>El tope de <see cref="RamInUse"/>.</summary>
    public long RamLimit { get; init; }

    /// <summary>El índice del explorador, o null sin índice.</summary>
    public IndexInfo? Index { get; init; }

    /// <summary>Ficheros en la lista «No caben» (<see cref="TargetWorkList.GetNoRoom"/>). No cuentan en <c>Files*</c>: no están ni van a estar en el dispositivo hasta que se re-encolen.</summary>
    public int FilesNoRoom { get; init; }

    /// <summary>Bytes de la lista «No caben».</summary>
    public long BytesNoRoom { get; init; }

    /// <summary>Lo que aún falta por escribir en el dispositivo: lo pendiente y las recopias, menos lo ya escrito de lo que está en curso.</summary>
    public long BytesRemaining { get; init; }

    /// <summary>Su espacio libre ahora (la última vez que se le preguntó, menos lo escrito desde entonces); null si no lo dice.</summary>
    public long? FreeBytes { get; init; }

    /// <summary>El libre que le quedará al terminar su trabajo (<see cref="FreeBytes"/> − <see cref="BytesRemaining"/>); null si no se sabe el libre.</summary>
    public long? FreeAfter { get; init; }

    /// <summary>El alias que le puso el cliente (<see cref="Target.Alias"/>); null sin alias.</summary>
    public string? Alias { get; init; }

    /// <summary>Pausado entre ficheros (<see cref="PauseAt.NextFile"/>) y aún terminando lo que tenía en curso.</summary>
    public bool IsPausing { get; init; }

    /// <summary>
    /// Porcentaje para la barra (de <c>Progress*</c>; si no, de <c>Bytes*</c>). Con algo aún por terminar
    /// nunca llega a 100: el último fichero puede estar escrito entero y aún volcándose y renombrándose.
    /// </summary>
    public double Percent
    {
        get
        {
            var percent = ProgressTotal > 0 ? 100.0 * ProgressDone / ProgressTotal
                : BytesTotal > 0 ? 100.0 * BytesDone / BytesTotal
                : FilesTotal == FilesDone && FilesRecopying == 0 && FilesCancelledRecent == 0 ? 100 : 0;
            var open = FilesDone < FilesTotal || FilesRecopying > 0 || Running.Count > 0;
            return open ? Math.Min(percent, 99.9) : percent;
        }
    }
}

/// <summary>Un fichero en curso hacia un destino.</summary>
/// <param name="TransferId">Id de la transferencia.</param>
/// <param name="Name">Ruta dentro del destino.</param>
/// <param name="BytesWritten">Lo escrito.</param>
/// <param name="Length">Tamaño.</param>
/// <param name="IsWriting">Se está escribiendo; si no, ya está leído y espera su turno en el destino.</param>
public sealed record RunningFile(long TransferId, string Name, long BytesWritten, long Length, bool IsWriting = true);
