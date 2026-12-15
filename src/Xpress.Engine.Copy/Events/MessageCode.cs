namespace Xpress.Engine.Copy;

/// <summary>
/// Código estable de cada mensaje del engine que no es una razón de evento: errores de validación,
/// excepciones y resultados (<see cref="SourceSwitchResult"/>, <see cref="RemovalPlan"/>…). Su texto
/// está en <c>Resources/Strings*.resx</c> con la misma clave. Una excepción del engine lo lleva:
/// <see cref="EngineErrors.MessageOf"/>. Los valores solo crecen.
/// </summary>
public enum MessageCode
{
    /// <summary>«TelemetryInterval debe ser positivo.»</summary>
    TelemetryIntervalPositive,
    /// <summary>«StallTimeout tiene que ser positivo.»</summary>
    StallTimeoutPositive,
    /// <summary>«SharedRam debe ser mayor que 0.»</summary>
    SharedRamPositive,
    /// <summary>«SharedChunk está fuera de rango.»</summary>
    SharedChunkOutOfRange,
    /// <summary>«El trozo compartido ({0} bytes) no cabe en SharedRam ({1} bytes).»</summary>
    SharedChunkTooBig,
    /// <summary>«ProcessRam debe ser positivo.»</summary>
    ProcessRamPositive,
    /// <summary>«ExtraRam no puede ser negativo.»</summary>
    ExtraRamNegative,
    /// <summary>«KeepFreeRam no puede ser negativo.»</summary>
    KeepFreeRamNegative,
    /// <summary>«Hace falta al menos un destino.»</summary>
    NeedTarget,
    /// <summary>«Todos los destinos deben estar registrados en este engine.»</summary>
    TargetsNotRegistered,
    /// <summary>«Retries no puede ser negativo.»</summary>
    RetriesNegative,
    /// <summary>«RetryDelays no puede tener valores negativos.»</summary>
    RetryDelaysNegative,
    /// <summary>«El origen del clon no puede ser también destino.»</summary>
    CloneSourceIsTarget,
    /// <summary>«Clonar solo copia: el modo debe ser Copy.»</summary>
    CloneOnlyCopy,
    /// <summary>«El origen debe estar registrado en este engine.»</summary>
    CloneSourceNotRegistered,
    /// <summary>«El origen no tiene ficheros que clonar.»</summary>
    CloneSourceEmpty,
    /// <summary>«El trabajo ya terminó: crea uno nuevo.»</summary>
    JobFinished,
    /// <summary>«No existe el origen '{0}'.»</summary>
    SourceNotFound,
    /// <summary>«La carpeta personalizada necesita un nombre.»</summary>
    CustomFolderNeedsName,
    /// <summary>«Nombre de carpeta no válido: '{0}'.»</summary>
    InvalidFolderName,
    /// <summary>«No existe el destino '{0}'.»</summary>
    TargetNotFound,
    /// <summary>«El destino '{0}' ya existe con otra configuración.»</summary>
    TargetOtherConfig,
    /// <summary>«WriteMode.Unbuffered: el trozo ({0} bytes) tiene que ser múltiplo de {1}.»</summary>
    UnbufferedChunkAlignment,
    /// <summary>«Read.Shared: MaxRam debe ser mayor que 0.»</summary>
    SharedMaxRamPositive,
    /// <summary>«Read.Isolated: el trozo está fuera de rango.»</summary>
    IsolatedChunkOutOfRange,
    /// <summary>«Read.Isolated: el trozo no cabe en su MaxRam.»</summary>
    IsolatedChunkTooBig,
    /// <summary>«SmallFileLimit tiene que ser positivo.»</summary>
    SmallFileLimitOutOfRange,
    /// <summary>«TargetConfig.Read es obligatorio.»</summary>
    ReadRequired,
    /// <summary>«No existe '{0}'.»</summary>
    FolderNotFound,
    /// <summary>«En '{0}' ya hay otro destino con trabajo.»</summary>
    OtherTargetBusy,
    /// <summary>«'{0}' aún tiene trabajo: espera a que termine o cancélalo antes de empezar otra sesión.»</summary>
    SessionHasWork,
    /// <summary>«El dispositivo no está conectado.»</summary>
    DeviceNotConnected,
    /// <summary>«La ruta debe ser dentro del dispositivo.»</summary>
    PathOutsideDevice,
    /// <summary>«Ruta no válida.»</summary>
    InvalidPath,
    /// <summary>«La raíz del dispositivo no se toca.»</summary>
    RootUntouchable,
    /// <summary>«Falta el nombre.»</summary>
    NameMissing,
    /// <summary>«Nombre no válido: «{0}».»</summary>
    InvalidName,
    /// <summary>«La carpeta ya no existe.»</summary>
    FolderGone,
    /// <summary>«Ya existe «{0}».»</summary>
    AlreadyExists,
    /// <summary>«El plan es de otro destino.»</summary>
    PlanOtherTarget,
    /// <summary>«Se está copiando «{0}»: cancélalo antes.»</summary>
    BeingCopied,
    /// <summary>«Falta qué buscar.»</summary>
    SearchMissing,
    /// <summary>«La carpeta del nuevo lector no existe.»</summary>
    ReaderFolderMissing,
    /// <summary>«El nuevo lector está en el mismo disco.»</summary>
    ReaderSameDisk,
    /// <summary>«Este lector no tiene nada pendiente.»</summary>
    ReaderNothingPending,
    /// <summary>«Hay ficheros pendientes que no están en el nuevo lector.»</summary>
    ReaderMissingFiles,
    /// <summary>«La carpeta del ayudante no existe.»</summary>
    HelperFolderMissing,
    /// <summary>«El ayudante está en el mismo disco que el lector.»</summary>
    HelperSameDisk,
    /// <summary>«Ese disco ya ayuda a este lector.»</summary>
    HelperAlreadyHelping,
    /// <summary>«El ayudante no tiene nada de lo pendiente.»</summary>
    HelperHasNothing,
    /// <summary>«{0} terminó sin que el engine se cerrara.»</summary>
    ComponentEnded,
    /// <summary>«La estrategia de prioridad devolvió un candidato que no estaba en la lista.»</summary>
    PriorityStrategyInvalid,
    /// <summary>«Un bloque se liberó más veces de las debidas.»</summary>
    BlockOverReleased,
    /// <summary>«Se piden {0} bytes y el presupuesto es de {1}.»</summary>
    RamBudgetExceeded,
    /// <summary>«Escritura sin caché en una posición no alineada ({0}).»</summary>
    UnalignedWrite,
    /// <summary>«Básico»</summary>
    PresetBasic,
    /// <summary>«Intermedio»</summary>
    PresetBalanced,
    /// <summary>«Avanzado»</summary>
    PresetAdvanced,
    /// <summary>«Mover solo funciona con el modo Copy.»</summary>
    MoveOnlyCopy,
    /// <summary>«Mover a la papelera necesita EngineServices.RecycleBin.»</summary>
    MoveNeedsRecycleBin,
    /// <summary>«Clonar solo copia: no puede mover.»</summary>
    CloneNoMove,
    /// <summary>El driver del destino no sabe escribir un fichero a trozos.</summary>
    DriverNoChunks,
    /// <summary>El driver del destino no sabe renombrar: no se puede copiar de forma segura.</summary>
    DriverCannotRename,
    /// <summary>El driver del destino no sabe escribir sin caché (<see cref="WriteMode.Unbuffered"/>).</summary>
    DriverNoUnbuffered,
    /// <summary>El destino no es una carpeta de este equipo: explorador, mover, quitar y los modos que borran no están.</summary>
    DriverNoFileSystem,
    /// <summary><see cref="TelemetryOptions.SpeedSamples"/> tiene que ser al menos 1.</summary>
    SpeedSamplesPositive,
    /// <summary>Nombre del servicio de telemetría en la salud.</summary>
    HealthTelemetry,
    /// <summary>Nombre del planificador en la salud.</summary>
    HealthPlanner,
    /// <summary>Nombre de la reconexión en la salud.</summary>
    HealthReconnect,
    /// <summary>Nombre del vigilante de dispositivos en la salud.</summary>
    HealthWatcher,
    /// <summary>Nombre de la sonda de dispositivo en la salud.</summary>
    HealthDeviceProbe,
    /// <summary>Nombre del trabajo de fondo en la salud.</summary>
    HealthBackground,
    /// <summary>Una E/S abandonada falló al volver.</summary>
    HealthAbandonedIo,
    /// <summary>Una E/S abandonada no volvió al cerrar.</summary>
    HealthAbandonedIoOnClose,
    /// <summary>La subida al teléfono ya se cerró.</summary>
    PhoneUploadClosed,
    /// <summary>El teléfono solo renombra dentro de la misma carpeta.</summary>
    PhoneRenameSameFolder,
    /// <summary>La raíz del teléfono no se borra.</summary>
    PhoneRootNotDeletable,
    /// <summary>MTP solo escribe a continuación: llegó una escritura fuera de orden ({0}: posición; {1}: lo escrito).</summary>
    PhoneWriteNotSequential,
}
