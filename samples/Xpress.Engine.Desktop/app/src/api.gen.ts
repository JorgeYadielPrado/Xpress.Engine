// GENERADO por scripts/api-types.mjs desde docs/site/openapi.json: no se edita a mano.
// Para cambiarlo se cambia el servidor (Xpress.Engine.Host), se pasa OpenApiTests y se ejecuta
// «npm run api:types».

/** Usar un dispositivo como destino a mano, por su raíz. */
export interface AddTargetRequest {
  root: string;
}

/** Una entrada del explorador, con lo que espera su turno sobre ella. */
export interface BrowseEntryView {
  name: string;
  path: string;
  isFolder: boolean;
  length: number;
  modified?: string | null;
  state: 'none' | 'delivered' | 'copying' | 'queued' | 'failed' | 'partial';
  progress: number;
  pending: number;
  failed: number;
  items?: number | null;
  size?: number | null;
  skipped?: boolean | null;
  edit?: 'create' | 'rename' | 'delete' | null;
  newName?: string | null;
}

/** Un error de un destino ocupado (409): un celular terminando un fichero. Se podrá al acabarlo. */
export interface BusyError {
  error: string;
  code: string;
  busy: boolean;
  file: string;
}

/** Cuántos se cancelaron. */
export interface CancelledCount {
  cancelled: number;
}

/** Cuántos de «No caben» se quitaron. */
export interface ClearedCount {
  cleared: number;
}

/** Clonar la lista de un destino en otros. */
export interface CloneRequest {
  fromId: number;
  toIds?: number[] | null;
}

/**
 * Una tirada. Explorer: soltado en el explorador (en Folder, o
 * en la raíz si no viene): como un explorador, o con la estructura de la categoría si el ajuste lo pide.
 * Move: mover en vez de copiar; `delete` borra el origen y `recycle` lo
 * manda a la papelera, cuando todos los destinos lo tienen completo.
 */
export interface CopyRequest {
  paths?: string[] | null;
  targetIds?: number[] | null;
  onlyFiles?: boolean | null;
  mode?: string | null;
  folder?: string | null;
  explorer?: boolean | null;
  move?: string | null;
}

/** El fichero que se escribe ahora en un destino: su nombre (sin carpeta) y cuánto lleva. */
export interface CurrentFile {
  name: string;
  percent: number;
}

export interface DayDevice {
  session: string;
  name: string;
  kind: string;
  root: string;
  start: string;
  end: string;
  files: number;
  bytes: number;
  recopies: number;
  errors: number;
  speed: number;
  items: DayFile[];
  deleted: number;
  deletedBytes: number;
}

export interface DayFile {
  path: string;
  size: number;
  at: string;
  isRecopy: boolean;
  failed: boolean;
  reason?: string | null;
  /** Borrado del dispositivo (no copiado). */
  deleted: boolean;
}

export interface DayTotals {
  devices: number;
  files: number;
  bytes: number;
  recopies: number;
  errors: number;
  /** Ficheros borrados del dispositivo y lo que ocupaban. */
  deleted: number;
  deletedBytes: number;
}

export interface DayView {
  date: string;
  totals: DayTotals;
  devices: DayDevice[];
}

/** Si había un borrado que cancelar. */
export interface DeleteCancelled {
  cancelled: boolean;
}

/** Un fichero que no se pudo borrar y por qué. */
export interface DeleteFailure {
  path: string;
  reason: string;
}

/** Cómo acabó un borrado, o que sigue en segundo plano (`running`). */
export interface DeleteResultView {
  files: number;
  bytes: number;
  cancelled?: boolean | null;
  running: boolean;
  queued: number;
  failed: DeleteFailure[];
}

/** Un destino borrando en segundo plano: cuántos ficheros de cuántos y cuántos borrados esperan. */
export interface DeletingView {
  files: number;
  total: number;
  queued: number;
}

/** Un dispositivo montado que se puede usar como destino. */
export interface Device {
  /** Identificador estable del volumen (para recordar el tipo elegido a mano). */
  id: string;
  /** Nombre para enseñar: la etiqueta del volumen o, sin ella, el de su tipo. */
  name: string;
  /** Raíz montada. */
  root: string;
  /** Capacidad. */
  totalBytes: number;
  /** Espacio libre. */
  freeBytes: number;
  /** Sistema de ficheros (NTFS, APFS, exFAT…). */
  format: string;
  /** El disco del propio equipo: se lista, pero nunca se activa solo (suele ser el origen). */
  isSystem: boolean;
  /** El destino del engine que lo usa, si está activado. */
  targetId?: number | null;
  /** Tipo efectivo, como en el Copier: boot, hdd, external, memory, cell, network. */
  kind: 'boot' | 'hdd' | 'external' | 'memory' | 'cell' | 'network';
  /** El tipo que detectó el sistema; distinto de Kind si se cambió a mano. */
  detectedKind: 'boot' | 'hdd' | 'external' | 'memory' | 'cell' | 'network';
  /** Conexión del disco: USB, SATA, NVMe, SAS, RAID... */
  bus: string;
  /** Modelo del dispositivo, si se sabe. */
  model?: string | null;
  /** Sale en Destinos y recibe copias. Oculto: ni se activa solo ni se le tira nada. */
  visible: boolean;
  /** Desde el explorador se puede borrar en él. */
  canDelete: boolean;
  /** Cuánto indexa: off, root, two o full (lo elegido para este dispositivo o su categoría). */
  indexDepth: 'off' | 'root' | 'two' | 'full';
  /** Profundidad de su categoría: lo que se aplica al encender la casilla sin override. */
  indexCategory: 'off' | 'root' | 'two' | 'full';
  index?: DeviceIndexState | null;
  /** Alias que le puso el usuario; si lo tiene, se enseña en lugar de Name. */
  alias?: string | null;
}

/** Alias de un dispositivo (Pepe, Ana…); null o vacío lo quita. */
export interface DeviceAliasRequest {
  id: string;
  alias?: string | null;
}

/** Dejar o no borrar desde el explorador en esos dispositivos. */
export interface DeviceDeleteRequest {
  ids?: string[] | null;
  allowed: boolean;
}

/** Profundidad de indexado de esos dispositivos (null: la de su categoría). */
export interface DeviceIndexRequest {
  ids?: string[] | null;
  depth?: string | null;
}

/** Progreso del indexado de un dispositivo. */
export interface DeviceIndexState {
  depth: 'off' | 'root' | 'two' | 'full';
  folders: number;
  pending: number;
  complete: boolean;
  reads: number;
}

/** Cambiar el tipo de un dispositivo (null: el detectado). */
export interface DeviceKindRequest {
  id: string;
  kind?: string | null;
}

/** Mostrar u ocultar dispositivos. */
export interface DeviceVisibleRequest {
  ids?: string[] | null;
  visible: boolean;
}

/** Crear carpeta o renombrar: la ruta que tiene (o tendrá) y si aún espera su turno. */
export interface EditResult {
  path?: string | null;
  pending?: boolean | null;
}

/** Salud de los servicios de fondo del engine. */
export interface EngineHealthView {
  state: 'Healthy' | 'Degraded' | 'Recovering' | 'Stopped';
  component?: string | null;
  reason?: string | null;
  faults: number;
}

/** Abrir el explorador: si para la copia mientras está abierto (un celular). */
export interface ExploreOpened {
  pausesCopy: boolean;
}

/** Carpeta nueva, renombrar y borrar desde el explorador. */
export interface ExplorerRequest {
  path?: string | null;
  name?: string | null;
  paths?: string[] | null;
}

/**
 * Copiar con un favorito. De origen: a TargetIds (sin ellos, a los destinos activos,
 * como al soltar). De destino: Paths a ese dispositivo o carpeta.
 */
export interface FavoriteCopyRequest {
  targetIds?: number[] | null;
  paths?: string[] | null;
}

/**
 * Guardar un favorito. De origen: Paths. De destino: TargetId (el
 * destino activo cuyo dispositivo se guarda) o DeviceId, y Folder
 * si es una carpeta suya (relativa a su raíz).
 */
export interface FavoriteRequest {
  kind?: 'source' | 'target';
  paths?: string[] | null;
  targetId?: number | null;
  deviceId?: string | null;
  folder?: string | null;
  name?: string | null;
}

/** Renombrar un favorito o cambiarlo de sitio (Index: su nueva posición). */
export interface FavoriteUpdate {
  name?: string | null;
  index?: number | null;
}

/**
 * Un favorito. De origen (`source`): carpetas o ficheros que se copian a menudo; copiar nunca
 * borra, y cada destino recibe solo lo que le falta o cambió. De destino (`target`): un
 * dispositivo y, si se eligió, una carpeta suya.
 */
export interface FavoriteView {
  /** Su identificador. */
  id: string;
  /** Nombre para enseñar (lo elige el usuario). */
  name: string;
  /** De origen o de destino. */
  kind: 'source' | 'target';
  /** De origen: las rutas que se copian. */
  paths: string[];
  /** De destino: el identificador estable del dispositivo (string Device.Id). */
  deviceId?: string | null;
  /** De destino: la carpeta dentro del dispositivo, o null para el dispositivo entero. */
  folder?: string | null;
  /** Se puede usar ya: las rutas de origen existen, o el dispositivo está conectado. */
  available: boolean;
  /** De origen: las rutas que ya no existen. */
  missing: string[];
  /** De destino: el destino activo de ese dispositivo, si lo está. */
  targetId?: number | null;
  /** La última vez que se copió con él (UTC). */
  lastUsed?: string | null;
}

/** Un evento ya redactado para la interfaz. */
export interface FeedItem {
  seq: number;
  at: string;
  level: 'ok' | 'bad' | 'warn' | 'mute' | 'acc';
  text: string;
}

/** Cuántos pasan a copiarse primero. */
export interface FirstCount {
  first: number;
}

/** ¿Cambió la carpeta desde la versión que tiene la interfaz? */
export interface FolderChanged {
  version: number;
  changed: boolean;
  watching: boolean;
}

/** Una carpeta de un destino con el estado de cada fichero. */
export interface FolderListingView {
  version: number;
  watching: boolean;
  fromCache: boolean;
  asOf?: string | null;
  folder: string;
  free: number;
  total: number;
  hiddenCount: number;
  entries: BrowseEntryView[];
}

/** Cuántos entregados se olvidaron. */
export interface ForgottenCount {
  forgotten: number;
}

/** Un equipo con la app, visto en la red o añadido a mano por su IP. */
export interface FoundPeer {
  id: string;
  name: string;
  address: string;
  port: number;
  manual: boolean;
  seenUtc: string;
}

/** La memoria en `/api/health`: la contabilidad del engine y la del proceso. */
export interface HealthMemoryView {
  mode: 'bounded' | 'throughput';
  blockMemory: 'managed' | 'native';
  nativeLive: number;
  sharedRamInUse: number;
  sharedRamCapacity: number;
  sharedRamRetained: number;
  sharedRamAuto: boolean;
  process: ProcessMemoryView;
}

/** `/api/health`: el engine sigue vivo y cómo va su memoria. */
export interface HealthView {
  ok: boolean;
  engine?: EngineHealthView | null;
  memory: HealthMemoryView;
}

/**
 * Un error para la interfaz: el texto, en el idioma del servidor, para enseñarlo tal cual, y su
 * código fijo, para decidir qué hacer. El código nunca cambia con el idioma: la interfaz compara
 * el código, jamás el texto. Es la clave del texto en `Resources/Strings*.resx` (por ejemplo
 * `PeerNotResponding`), o el MessageCode/ReasonCode si viene del
 * engine. Null solo si el error no es nuestro (el mensaje del sistema, tal cual).
 */
export interface HostError {
  /** El texto, para enseñarlo. */
  error: string;
  /** El código fijo, para decidir. */
  code?: string | null;
}

/** Carpetas del explorador que pasan a no indexarse (`Skip`) o vuelven a indexarse. */
export interface IndexSkipRequest {
  paths: string[];
  skip: boolean;
}

/** Dejar de indexar una carpeta (o volver a hacerlo) en los dispositivos de su tipo. */
export interface IndexSkipResult {
  kind: string;
  count: number;
  hidden: boolean;
}

/** Una tirada que empezó: su trabajo en el engine. */
export interface JobStarted {
  jobId: number;
}

/** Cómo está la página en vivo, para la interfaz local. */
export interface LiveStatus {
  /** Este host puede abrirla (tiene XpressLiveOptions). */
  available: boolean;
  enabled: boolean;
  showFiles: boolean;
  /** Escuchando ahora. */
  running: boolean;
  port: number;
  /** Las IPv4 de este equipo en la red: la URL es `http://ip:puerto/`. */
  addresses: string[];
  /** Por qué no se pudo abrir (puerto ocupado…), o null. */
  error?: string | null;
}

/** Los niveles de memoria y su reparto para este equipo. */
export interface MemoryInfoView {
  preset: 'basic' | 'balanced' | 'advanced';
  recommended: 'basic' | 'balanced' | 'advanced';
  systemRamTotal: number;
  restartRequired: boolean;
  presets: MemoryPresetView[];
}

/** Un nivel de memoria. Avanzado no impone valores: los suyos van a null. */
export interface MemoryPresetView {
  id: 'basic' | 'balanced' | 'advanced';
  label: string;
  targetPcRamGb: number;
  nominalSharedRamMb: number;
  mode?: 'bounded' | 'throughput' | null;
  sharedRamMb?: number | null;
  processRamMb?: number | null;
  extraRamMb?: number | null;
  freeRamGb?: number | null;
  limitRam?: boolean | null;
}

export type MessageCode = number;

export interface NetworkCode {
  code: string;
  expires: string;
}

/** Lo que otro equipo está copiando (o acaba de copiar) a un disco de este. */
export interface NetworkIncoming {
  /** Id del disco de este equipo. */
  device: string;
  /** Su nombre. */
  deviceName: string;
  /** El fichero que llega ahora, o null. */
  file?: string | null;
  /** Lo que ya llegó de ese fichero. */
  fileBytes: number;
  /** Su tamaño. */
  fileLength: number;
  /** Ficheros completos en esta tanda. */
  files: number;
  /** Bytes recibidos en esta tanda. */
  bytes: number;
  /** Está llegando algo ahora. */
  active: boolean;
  /** Lo último que llegó. */
  lastUtc: string;
}

export interface NetworkPeer {
  id: string;
  name: string;
  address: string;
  port: number;
  online: boolean;
  error?: string | null;
  devices: number;
  checkedUtc?: string | null;
  /** El código fijo de string? NetworkPeer.Error (string? HostError.Code): la interfaz decide por él, nunca por el texto. */
  errorCode?: string | null;
  /** Lo que ese equipo está copiando (o acaba de copiar) a los discos de este. */
  incoming: NetworkIncoming[];
}

export interface NetworkSelf {
  id: string;
  name: string;
  port: number;
  addresses: string[];
}

/** Registrar una carpeta de red (`\\servidor\recurso` o una carpeta montada). */
export interface NetworkShareRequest {
  path?: string | null;
}

/** Cómo está una carpeta de red registrada. */
export interface NetworkShareStatus {
  /** La carpeta. */
  path: string;
  /** Respondió en la última revisión. */
  online: boolean;
  /** Cuándo se revisó por última vez; null si aún no. */
  checkedUtc?: string | null;
  /** Por qué no responde, si se sabe. */
  error?: string | null;
}

/** Este equipo y lo que hay alrededor, para la interfaz. */
export interface NetworkStatus {
  enabled: boolean;
  self?: NetworkSelf | null;
  code?: NetworkCode | null;
  found: FoundPeer[];
  peers: NetworkPeer[];
}

/** Una ruta: el fichero exportado, la carpeta del registro… */
export interface PathResult {
  path: string;
}

/** Cuerpo de las acciones de un destino: cuánto sube la prioridad o qué ruta abrir. */
export interface PriorityRequest {
  delta?: number | null;
  path?: string | null;
}

/** Memoria real del proceso (lo que ve el sistema). */
export interface ProcessMemoryView {
  workingSet: number;
  privateBytes: number;
  gcHeap: number;
  committed: number;
}

/** Otra carpeta que ayuda a un lector. */
export interface ReaderHelperRequest {
  root: string;
  folder: string;
}

/** Resultado de añadir un ayudante: cuántos de los pendientes tiene. */
export interface ReaderHelperResult {
  added: boolean;
  errorCode?: MessageCode | null;
  error?: string | null;
  folder?: string | null;
  files: number;
  bytes: number;
}

/** Otro disco con la misma información que ayuda a un lector. */
export interface ReaderHelperView {
  name: string;
  folder: string;
  volume: string;
  reading: number;
  filesRead: number;
  bytesRead: number;
  speed: number;
}

/** Cuántos ficheros lee a la vez el lector. */
export interface ReaderParallel {
  parallel: number;
}

/** Cuántos ficheros lee a la vez un lector. */
export interface ReaderParallelRequest {
  root: string;
  value: number;
}

/** Un lector, por la raíz del volumen que lee. */
export interface ReaderRequest {
  root: string;
}

/** Un lector activo: un volumen de origen que se está leyendo. */
export interface ReaderView {
  id: string;
  root: string;
  name: string;
  previous?: string | null;
  reading: number;
  parallel: number;
  paused: boolean;
  helpers: ReaderHelperView[];
  isIsolated: boolean;
  targetId?: number | null;
  file?: string | null;
  fileLength: number;
  fileRead: number;
  bytesRead: number;
  filesRead: number;
  bytesTotal: number;
  filesTotal: number;
  speed: number;
  state: 'reading' | 'waitingFreeRam' | 'waitingWriters' | 'waitingPaused' | 'finished' | 'paused' | 'idle';
  targetIds: number[];
  sourceOfTargetIds: number[];
}

/** Un destino de una tirada reciente. */
export interface RecentTargetView {
  /** El dispositivo (string Device.Id), si se sabe. */
  deviceId?: string | null;
  /** Su nombre cuando se tiró. */
  name: string;
  /** El destino activo de ese dispositivo ahora, si lo está. */
  targetId?: number | null;
}

/** Una tirada reciente, tal como se pidió. */
export interface RecentView {
  /** Su identificador. */
  id: string;
  /** Cuándo (UTC). */
  at: string;
  /** Lo tirado, para enseñarlo (el nombre de lo único tirado, o cuántas cosas). */
  name: string;
  /** Las rutas tiradas. */
  paths: string[];
  /** A qué dispositivos. */
  targets: RecentTargetView[];
  /** copy, differences, mirror o sync. */
  mode: 'copy' | 'differences' | 'mirror' | 'sync';
  /** Con «solo ficheros». */
  onlyFiles: boolean;
  /** Soltado en esa carpeta del explorador. */
  folder?: string | null;
  /** Soltado en el explorador. */
  explorer: boolean;
  /** Fue mover: el origen ya no está, no se puede repetir. */
  moved: boolean;
  /** Las rutas siguen ahí. */
  available: boolean;
}

/** Cuántos destinos empezaron a quitar. */
export interface RemovalStarted {
  started: number;
}

/** Cuántos se quitaron de la lista. */
export interface RemovedCount {
  removed: number;
}

/** Lo que se quitaría de un destino, sin tocar nada. */
export interface RemovePreview {
  targetId: number;
  name: string;
  refused?: string | null;
  removeCount: number;
  removeBytes: number;
  differentCount: number;
  different: string[];
  missing: number;
  inWork: number;
}

/** Cuántos de «No caben» se encolaron otra vez y su trabajo. */
export interface RequeuedCount {
  requeued: number;
  jobId?: number | null;
}

/** Guardar la copia sin terminar con un nombre. */
export interface SaveSessionRequest {
  name?: string | null;
  replace?: boolean | null;
}

/** Lo encontrado al buscar por nombre. */
export interface SearchView {
  truncated: boolean;
  entries: BrowseEntryView[];
}

export interface SessionDeviceView {
  root: string;
  name: string;
  files: number;
  bytes: number;
}

/** Resumen de una sesión sin terminar o guardada, para enseñarla. */
export interface SessionView {
  name?: string | null;
  savedAt: string;
  devices: SessionDeviceView[];
  files: number;
  bytes: number;
}

/** Lo que se puede cambiar de los ajustes (lo que no venga, no se toca). */
export interface SettingsRequest {
  diskStructure?: string | null;
  memoryStructure?: string | null;
  cellStructure?: string | null;
  customFolder?: string | null;
  addDateToCustomFolder?: boolean | null;
  unbufferedInternal?: boolean | null;
  unbufferedNetwork?: boolean | null;
  unbufferedExternal?: boolean | null;
  unbufferedMemory?: boolean | null;
  limitRam?: boolean | null;
  processRamMb?: number | null;
  extraRamMb?: number | null;
  freeRamGb?: number | null;
  sharedRamMb?: number | null;
  memoryMode?: string | null;
  memoryPreset?: string | null;
  indexDisk?: string | null;
  indexMemory?: string | null;
  indexCell?: string | null;
  explorerStructureDisk?: boolean | null;
  explorerStructureMemory?: boolean | null;
  explorerStructureCell?: boolean | null;
  moveRemoval?: string | null;
  copyEmptyFiles?: boolean | null;
  sharedChunkMb?: number | null;
  sessionValidityHours?: number | null;
  watchFolders?: boolean | null;
  recordOutsideDeletes?: boolean | null;
  recordOutsideCopies?: boolean | null;
  smallFiles?: string | null;
  smallFileLimitKb?: number | null;
  verifySize?: boolean | null;
  autoRequeueNoRoom?: boolean | null;
  language?: string | null;
  indexCellSkip?: string[] | null;
  virtualDisk?: boolean | null;
  virtualMemory?: boolean | null;
  virtualCell?: boolean | null;
  hideSkipDisk?: boolean | null;
  hideSkipMemory?: boolean | null;
  hideSkipCell?: boolean | null;
  indexDiskSkip?: string[] | null;
  indexMemorySkip?: string[] | null;
  blockMemory?: string | null;
  autoMount?: boolean | null;
  mtpPause?: string | null;
}

/** Los ajustes de la app (`/api/settings`). */
export interface SettingsView {
  diskStructure: 'preserve' | 'keepFolder' | 'onlyFiles' | 'customFolder' | 'noStructure' | 'topFolder';
  memoryStructure: 'preserve' | 'keepFolder' | 'onlyFiles' | 'customFolder' | 'noStructure' | 'topFolder';
  cellStructure: 'preserve' | 'keepFolder' | 'onlyFiles' | 'customFolder' | 'noStructure' | 'topFolder';
  customFolder: string;
  addDateToCustomFolder: boolean;
  customFolderToday: string;
  unbufferedInternal: boolean;
  unbufferedNetwork: boolean;
  unbufferedExternal: boolean;
  unbufferedMemory: boolean;
  limitRam: boolean;
  processRamMb: number;
  extraRamMb: number;
  freeRamGb: number;
  sharedRamMb: number;
  memoryMode: 'bounded' | 'throughput';
  memoryPreset: 'basic' | 'balanced' | 'advanced';
  memory: MemoryInfoView;
  indexDisk: 'off' | 'root' | 'two' | 'full';
  indexMemory: 'off' | 'root' | 'two' | 'full';
  indexCell: 'off' | 'root' | 'two' | 'full';
  virtualDisk: boolean;
  virtualMemory: boolean;
  virtualCell: boolean;
  hideSkipDisk: boolean;
  hideSkipMemory: boolean;
  hideSkipCell: boolean;
  indexDiskSkip: string[];
  indexMemorySkip: string[];
  indexCellSkip: string[];
  indexDiskSkipDefault: string[];
  indexMemorySkipDefault: string[];
  indexCellSkipDefault: string[];
  explorerStructureDisk: boolean;
  explorerStructureMemory: boolean;
  explorerStructureCell: boolean;
  moveRemoval: 'delete' | 'recycle';
  language: string;
  autoMount: boolean;
  copyEmptyFiles: boolean;
  sharedChunkMb: number;
  blockMemory: 'managed' | 'native';
  sessionValidityHours: number;
  watchFolders: boolean;
  recordOutsideDeletes: boolean;
  recordOutsideCopies: boolean;
  smallFiles: 'direct' | 'shared';
  smallFileLimitKb: number;
  verifySize: boolean;
  autoRequeueNoRoom: boolean;
  mtpPause: 'now' | 'file';
  copyRestartRequired: boolean;
}

/** La foto del estado para pintar la interfaz (`/api/snapshot`). */
export interface SnapshotView {
  targets: TargetView[];
  readers: ReaderView[];
  sharedRamInUse: number;
  sharedRamCapacity: number;
  sharedRamRetained: number;
  sharedRamAuto: boolean;
  memoryMode: 'bounded' | 'throughput';
  memoryPreset: 'basic' | 'balanced' | 'advanced';
  process: ProcessMemoryView;
  health?: EngineHealthView | null;
  systemRamTotal: number;
  systemRamAvailable?: number | null;
  paused: boolean;
  sessionBytes: number;
  sessionFiles: number;
  sessionPercent: number;
  startedAt: string;
}

/** Cambiar de lector: lo pendiente de Root pasa a leerse de To. */
export interface SwitchReaderRequest {
  root: string;
  to: string;
}

/** Cambiar de lector: qué pasó al otro disco y lo que no está en él. */
export interface SwitchReaderView {
  switched: boolean;
  error?: string | null;
  fromFolder?: string | null;
  toFolder: string;
  files: number;
  bytes: number;
  missing: string[];
  missingCount: number;
}

/** Un fichero de una vista previa de sincronización (ruta dentro del destino). */
export interface SyncFile {
  path: string;
  length: number;
}

/** Lo que haría una tirada en un destino, sin tocar nada. */
export interface SyncPreview {
  targetId: number;
  name: string;
  refused?: string | null;
  scopes: string[];
  delete: SyncFile[];
  deleteCount: number;
  deleteBytes: number;
  moveCount: number;
  copyCount: number;
  copyBytes: number;
}

/** El destino que se activó a mano. */
export interface TargetAdded {
  id: number;
}

/** El dispositivo de un destino, si se conoce. */
export interface TargetDeviceView {
  id: string;
  name: string;
  alias?: string | null;
  format: string;
  freeBytes: number;
  totalBytes: number;
  kind: 'boot' | 'hdd' | 'external' | 'memory' | 'cell' | 'network';
  detectedKind: 'boot' | 'hdd' | 'external' | 'memory' | 'cell' | 'network';
  bus: string;
}

/** Cómo va el indexado del explorador de un destino. */
export interface TargetIndexView {
  depth: 'off' | 'root' | 'two' | 'full';
  folders: number;
  pending: number;
  complete: boolean;
  diskReads: number;
}

/** Un destino en la foto (`/api/snapshot`). El orden de las propiedades es el del JSON. */
export interface TargetView {
  id: number;
  root: string;
  /** Lo que se enseña: el alias si lo tiene; si no, el nombre del dispositivo. */
  name: string;
  /** El alias (Target.Alias), o null. */
  alias?: string | null;
  /** El nombre del dispositivo, con alias o sin él. */
  deviceName: string;
  /** isolated o shared. */
  mode: 'isolated' | 'shared';
  /** off, cancelled, paused, copy, queued, errors, done o idle. */
  state: 'off' | 'cancelled' | 'paused' | 'copy' | 'queued' | 'errors' | 'done' | 'idle';
  isPaused: boolean;
  /** Pausado entre ficheros y aún terminando el que tiene en curso (luego, en pausa). */
  isPausing: boolean;
  /** En pausa porque se está explorando su celular: sigue solo al cerrar el explorador. */
  exploring: boolean;
  isConnected: boolean;
  workCount: number;
  deleting?: DeletingView | null;
  index?: TargetIndexView | null;
  priority: number;
  bytesDone: number;
  bytesTotal: number;
  percent: number;
  filesDone: number;
  filesTotal: number;
  filesFailed: number;
  /** La lista «No caben»: no cuenta en Files*\/Bytes*. */
  filesNoRoom: number;
  bytesNoRoom: number;
  /** Lo que aún falta por escribir en el dispositivo. */
  bytesRemaining: number;
  /**
   * El libre de ahora según el engine: medido con el destino quieto y, entre muestras, esa medida
   * menos lo escrito. No baila mientras copia; null si el dispositivo no dice su libre.
   */
  freeBytes?: number | null;
  /** El libre que le quedará al terminar su trabajo; null si el dispositivo no dice su libre. */
  freeAfter?: number | null;
  filesSkipped: number;
  filesRecopied: number;
  unbuffered: boolean;
  filesRecopying: number;
  filesCancelled: number;
  filesCancelledRecent: number;
  progressDone: number;
  progressTotal: number;
  elapsedSeconds: number;
  device?: TargetDeviceView | null;
  speed: number;
  currentSpeed: number;
  ramInUse: number;
  ramLimit: number;
  etaSeconds?: number | null;
  current?: CurrentFile | null;
  queued: number;
}

/** La dirección que se abrió en el navegador. */
export interface UrlResult {
  url: string;
}

/** Un fichero de la lista de trabajo de un destino. */
export interface WorkItemView {
  id: number;
  path: string;
  length: number;
  state: 'queued' | 'copying' | 'done' | 'failed' | 'noroom' | 'cancelled';
  written: number;
  first: boolean;
  reason?: string | null;
}

/** Ficheros de la lista de trabajo de un destino, por su id. */
export interface WorkRequest {
  ids: number[];
}
