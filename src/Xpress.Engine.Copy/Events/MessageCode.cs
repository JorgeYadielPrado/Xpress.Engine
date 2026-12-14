namespace Xpress.Engine.Copy;

/// <summary>
/// Código estable de cada mensaje del engine que no es una razón de evento: errores de validación,
/// excepciones y resultados (<see cref="SourceSwitchResult"/>, <see cref="RemovalPlan"/>…). Su texto
/// está en <c>Resources/Strings*.resx</c> con la misma clave. Una excepción del engine lo lleva:
/// <see cref="EngineErrors.MessageOf"/>. Los valores solo crecen.
/// </summary>
public enum MessageCode
{
    TelemetryIntervalPositive,
    StallTimeoutPositive,
    SharedRamPositive,
    SharedChunkOutOfRange,
    SharedChunkTooBig,
    ProcessRamPositive,
    ExtraRamNegative,
    KeepFreeRamNegative,
    NeedTarget,
    TargetsNotRegistered,
    RetriesNegative,
    RetryDelaysNegative,
    CloneSourceIsTarget,
    CloneOnlyCopy,
    CloneSourceNotRegistered,
    CloneSourceEmpty,
    JobFinished,
    SourceNotFound,
    CustomFolderNeedsName,
    InvalidFolderName,
    TargetNotFound,
    TargetOtherConfig,
    UnbufferedChunkAlignment,
    SharedMaxRamPositive,
    IsolatedChunkOutOfRange,
    IsolatedChunkTooBig,
    SmallFileLimitOutOfRange,
    ReadRequired,
    FolderNotFound,
    OtherTargetBusy,
    SessionHasWork,
    DeviceNotConnected,
    PathOutsideDevice,
    InvalidPath,
    RootUntouchable,
    NameMissing,
    InvalidName,
    FolderGone,
    AlreadyExists,
    PlanOtherTarget,
    BeingCopied,
    SearchMissing,
    ReaderFolderMissing,
    ReaderSameDisk,
    ReaderNothingPending,
    ReaderMissingFiles,
    HelperFolderMissing,
    HelperSameDisk,
    HelperAlreadyHelping,
    HelperHasNothing,
    ComponentEnded,
    PriorityStrategyInvalid,
    BlockOverReleased,
    RamBudgetExceeded,
    UnalignedWrite,
    PipeEmpty,
    PipeInvalidJson,
    PipeNoSources,
    PipeSourceNotFound,
    PipeNoTargets,
    PipeNoDevice,
    PresetBasic,
    PresetBalanced,
    PresetAdvanced,
    MoveOnlyCopy,
    MoveNeedsRecycleBin,
    CloneNoMove,
    /// <summary>El driver del destino no sabe escribir un fichero a trozos.</summary>
    DriverNoChunks,
    /// <summary>El driver del destino no sabe renombrar: no se puede copiar de forma segura.</summary>
    DriverCannotRename,
    /// <summary>El driver del destino no sabe escribir sin caché (<see cref="WriteMode.Unbuffered"/>).</summary>
    DriverNoUnbuffered,
    /// <summary>El destino no es una carpeta de este equipo: explorador, mover, quitar y los modos que borran no están.</summary>
    DriverNoFileSystem,
    /// <summary><see cref="EngineOptions.SpeedSamples"/> tiene que ser al menos 1.</summary>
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
