using System.ComponentModel.DataAnnotations;

namespace Xpress.Engine.Host.Models;

// Las respuestas de la API con nombre: el documento OpenAPI las describe y la interfaz genera sus
// tipos de él. El JSON es el mismo que daban los objetos anónimos de antes (mismos nombres, mismo
// orden); lo null no se escribe (WhenWritingNull).

/// <summary>Un error de un destino ocupado (409): un celular terminando un fichero. Se podrá al acabarlo.</summary>
internal sealed record BusyError(string Error, string Code, bool Busy, string File);

/// <summary>Una ruta: el fichero exportado, la carpeta del registro…</summary>
internal sealed record PathResult(string Path);

/// <summary>La dirección que se abrió en el navegador.</summary>
internal sealed record UrlResult(string Url);

/// <summary>Una tirada que empezó: su trabajo en el engine.</summary>
internal sealed record JobStarted(long JobId);

/// <summary>El destino que se activó a mano.</summary>
internal sealed record TargetAdded(int Id);

// ───── Salud y foto ─────

/// <summary>Memoria real del proceso (lo que ve el sistema).</summary>
internal sealed record ProcessMemoryView(long WorkingSet, long PrivateBytes, long GcHeap, long Committed);

/// <summary>Salud de los servicios de fondo del engine.</summary>
internal sealed record EngineHealthView(
    [property: AllowedValues("Healthy", "Degraded", "Recovering", "Stopped")] string State,
    string? Component, string? Reason, int Faults);

/// <summary><c>/api/health</c>: el engine sigue vivo y cómo va su memoria.</summary>
internal sealed record HealthView(bool Ok, EngineHealthView? Engine, HealthMemoryView Memory);

/// <summary>La memoria en <c>/api/health</c>: la contabilidad del engine y la del proceso.</summary>
internal sealed record HealthMemoryView(
    [property: AllowedValues("bounded", "throughput")] string Mode,
    [property: AllowedValues("managed", "native")] string BlockMemory,
    long NativeLive, long SharedRamInUse, long SharedRamCapacity, long SharedRamRetained, bool SharedRamAuto,
    ProcessMemoryView Process);

/// <summary>La foto del estado para pintar la interfaz (<c>/api/snapshot</c>).</summary>
internal sealed record SnapshotView(
    List<TargetView> Targets,
    List<ReaderView> Readers,
    long SharedRamInUse,
    long SharedRamCapacity,
    long SharedRamRetained,
    bool SharedRamAuto,
    [property: AllowedValues("bounded", "throughput")] string MemoryMode,
    [property: AllowedValues("basic", "balanced", "advanced")] string MemoryPreset,
    ProcessMemoryView Process,
    EngineHealthView? Health,
    long SystemRamTotal,
    long? SystemRamAvailable,
    bool Paused,
    long SessionBytes,
    int SessionFiles,
    double SessionPercent,
    DateTime StartedAt);

/// <summary>Un lector activo: un volumen de origen que se está leyendo.</summary>
internal sealed record ReaderView(
    Guid Id,
    string Root,
    string Name,
    string? Previous,
    int Reading,
    int Parallel,
    bool Paused,
    List<ReaderHelperView> Helpers,
    bool IsIsolated,
    int? TargetId,
    string? File,
    long FileLength,
    long FileRead,
    long BytesRead,
    int FilesRead,
    long BytesTotal,
    int FilesTotal,
    double Speed,
    [property: AllowedValues("reading", "waitingFreeRam", "waitingWriters", "waitingPaused", "finished", "paused", "idle")] string State,
    IReadOnlyList<int> TargetIds,
    List<int> SourceOfTargetIds);

/// <summary>Otro disco con la misma información que ayuda a un lector.</summary>
internal sealed record ReaderHelperView(string Name, string Folder, string Volume, int Reading, int FilesRead, long BytesRead, double Speed);

/// <summary>Un destino borrando en segundo plano: cuántos ficheros de cuántos y cuántos borrados esperan.</summary>
internal sealed record DeletingView(int Files, int Total, int Queued);

/// <summary>Cómo va el indexado del explorador de un destino.</summary>
internal sealed record TargetIndexView(
    [property: AllowedValues("off", "root", "two", "full")] string Depth,
    int Folders, int Pending, bool Complete, long DiskReads);

/// <summary>El dispositivo de un destino, si se conoce.</summary>
internal sealed record TargetDeviceView(
    string Id, string Name, string? Alias, string Format, long FreeBytes, long TotalBytes,
    [property: AllowedValues("boot", "hdd", "external", "memory", "cell", "network")] string Kind,
    [property: AllowedValues("boot", "hdd", "external", "memory", "cell", "network")] string DetectedKind,
    string Bus);

// ───── Ajustes ─────

/// <summary>Los ajustes de la app (<c>/api/settings</c>).</summary>
internal sealed record SettingsView(
    [property: AllowedValues("preserve", "keepFolder", "onlyFiles", "customFolder", "noStructure", "topFolder")] string DiskStructure,
    [property: AllowedValues("preserve", "keepFolder", "onlyFiles", "customFolder", "noStructure", "topFolder")] string MemoryStructure,
    [property: AllowedValues("preserve", "keepFolder", "onlyFiles", "customFolder", "noStructure", "topFolder")] string CellStructure,
    string CustomFolder,
    bool AddDateToCustomFolder,
    string CustomFolderToday,
    bool UnbufferedInternal,
    bool UnbufferedNetwork,
    bool UnbufferedExternal,
    bool UnbufferedMemory,
    bool LimitRam,
    int ProcessRamMb,
    int ExtraRamMb,
    int FreeRamGb,
    int SharedRamMb,
    [property: AllowedValues("bounded", "throughput")] string MemoryMode,
    [property: AllowedValues("basic", "balanced", "advanced")] string MemoryPreset,
    MemoryInfoView Memory,
    [property: AllowedValues("off", "root", "two", "full")] string IndexDisk,
    [property: AllowedValues("off", "root", "two", "full")] string IndexMemory,
    [property: AllowedValues("off", "root", "two", "full")] string IndexCell,
    bool VirtualDisk,
    bool VirtualMemory,
    bool VirtualCell,
    bool HideSkipDisk,
    bool HideSkipMemory,
    bool HideSkipCell,
    List<string> IndexDiskSkip,
    List<string> IndexMemorySkip,
    List<string> IndexCellSkip,
    IReadOnlyList<string> IndexDiskSkipDefault,
    IReadOnlyList<string> IndexMemorySkipDefault,
    IReadOnlyList<string> IndexCellSkipDefault,
    bool ExplorerStructureDisk,
    bool ExplorerStructureMemory,
    bool ExplorerStructureCell,
    [property: AllowedValues("delete", "recycle")] string MoveRemoval,
    string Language,
    bool AutoMount,
    bool CopyEmptyFiles,
    int SharedChunkMb,
    [property: AllowedValues("managed", "native")] string BlockMemory,
    int SessionValidityHours,
    bool WatchFolders,
    bool RecordOutsideDeletes,
    bool RecordOutsideCopies,
    [property: AllowedValues("direct", "shared")] string SmallFiles,
    int SmallFileLimitKb,
    bool VerifySize,
    bool AutoRequeueNoRoom,
    [property: AllowedValues("now", "file")] string MtpPause,
    bool CopyRestartRequired);

/// <summary>Los niveles de memoria y su reparto para este equipo.</summary>
internal sealed record MemoryInfoView(
    [property: AllowedValues("basic", "balanced", "advanced")] string Preset,
    [property: AllowedValues("basic", "balanced", "advanced")] string Recommended,
    long SystemRamTotal,
    bool RestartRequired,
    List<MemoryPresetView> Presets);

/// <summary>Un nivel de memoria. Avanzado no impone valores: los suyos van a null.</summary>
internal sealed record MemoryPresetView(
    [property: AllowedValues("basic", "balanced", "advanced")] string Id,
    string Label,
    int TargetPcRamGb,
    int NominalSharedRamMb,
    [property: AllowedValues("bounded", "throughput", null)] string? Mode,
    int? SharedRamMb,
    int? ProcessRamMb,
    int? ExtraRamMb,
    int? FreeRamGb,
    bool? LimitRam);

// ───── Tiradas y quitar ─────

/// <summary>Lo que haría una tirada en un destino, sin tocar nada.</summary>
internal sealed record SyncPreview(
    int TargetId, string Name, string? Refused, IReadOnlyList<string> Scopes, IEnumerable<SyncFile> Delete,
    int DeleteCount, long DeleteBytes, int MoveCount, int CopyCount, long CopyBytes);

/// <summary>Lo que se quitaría de un destino, sin tocar nada.</summary>
internal sealed record RemovePreview(
    int TargetId, string Name, string? Refused, int RemoveCount, long RemoveBytes, int DifferentCount,
    IEnumerable<string> Different, int Missing, int InWork);

/// <summary>Cuántos destinos empezaron a quitar.</summary>
internal sealed record RemovalStarted(int Started);

// ───── Explorador ─────

/// <summary>Abrir el explorador: si para la copia mientras está abierto (un celular).</summary>
internal sealed record ExploreOpened(bool PausesCopy);

/// <summary>Una carpeta de un destino con el estado de cada fichero.</summary>
internal sealed record FolderListingView(
    long Version, bool Watching, bool FromCache, DateTime? AsOf, string Folder, long Free, long Total, int HiddenCount,
    IEnumerable<BrowseEntryView> Entries);

/// <summary>Una entrada del explorador, con lo que espera su turno sobre ella.</summary>
internal sealed record BrowseEntryView(
    string Name, string Path, bool IsFolder, long Length, DateTime? Modified,
    [property: AllowedValues("none", "delivered", "copying", "queued", "failed", "partial")] string State,
    double Progress, int Pending, int Failed, int? Items, long? Size, bool? Skipped,
    [property: AllowedValues("create", "rename", "delete", null)] string? Edit,
    string? NewName);

/// <summary>¿Cambió la carpeta desde la versión que tiene la interfaz?</summary>
internal sealed record FolderChanged(long Version, bool Changed, bool Watching);

/// <summary>Lo encontrado al buscar por nombre.</summary>
internal sealed record SearchView(bool Truncated, IEnumerable<BrowseEntryView> Entries);

/// <summary>Crear carpeta o renombrar: la ruta que tiene (o tendrá) y si aún espera su turno.</summary>
internal sealed record EditResult(string? Path, bool? Pending = null);

/// <summary>Dejar de indexar una carpeta (o volver a hacerlo) en los dispositivos de su tipo.</summary>
internal sealed record IndexSkipResult(string Kind, int Count, bool Hidden);

/// <summary>Si había un borrado que cancelar.</summary>
internal sealed record DeleteCancelled(bool Cancelled);

/// <summary>Cómo acabó un borrado, o que sigue en segundo plano (<c>running</c>).</summary>
internal sealed record DeleteResultView(int Files, long Bytes, bool? Cancelled, bool Running, int Queued, IEnumerable<DeleteFailure> Failed);

/// <summary>Un fichero que no se pudo borrar y por qué.</summary>
internal sealed record DeleteFailure(string Path, string Reason);

// ───── Lista de trabajo y lectores ─────

/// <summary>Un fichero de la lista de trabajo de un destino.</summary>
internal sealed record WorkItemView(
    long Id, string Path, long Length,
    [property: AllowedValues("queued", "copying", "done", "failed", "noroom", "cancelled")] string State,
    long Written, bool First, string? Reason);

/// <summary>Cuántos se cancelaron.</summary>
internal sealed record CancelledCount(int Cancelled);

/// <summary>Cuántos se quitaron de la lista.</summary>
internal sealed record RemovedCount(int Removed);

/// <summary>Cuántos entregados se olvidaron.</summary>
internal sealed record ForgottenCount(int Forgotten);

/// <summary>Cuántos de «No caben» se encolaron otra vez y su trabajo.</summary>
internal sealed record RequeuedCount(int Requeued, long? JobId);

/// <summary>Cuántos de «No caben» se quitaron.</summary>
internal sealed record ClearedCount(int Cleared);

/// <summary>Cuántos pasan a copiarse primero.</summary>
internal sealed record FirstCount(int First);

/// <summary>Cuántos ficheros lee a la vez el lector.</summary>
internal sealed record ReaderParallel(int Parallel);

/// <summary>Cambiar de lector: qué pasó al otro disco y lo que no está en él.</summary>
internal sealed record SwitchReaderView(
    bool Switched, string? Error, string? FromFolder, string ToFolder, int Files, long Bytes,
    List<string> Missing, int MissingCount);
