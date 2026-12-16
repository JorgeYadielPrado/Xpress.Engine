// Los tipos de lo que responde el servidor salen de su contrato (docs/site/openapi.json) en
// api.gen.ts, generado con «npm run api:types». Aquí solo se les dan los nombres que usa la app.
import type * as Api from './api.gen';

// Cliente de la API local del engine (proceso .NET en 127.0.0.1:5199).
const BASE = 'http://127.0.0.1:5199/api';
// El publicador de Telegram de la demo es otro proceso .NET (xpress-copy-telegram, 127.0.0.1:5201):
// no forma parte del motor y solo existe en esta app.
const TELEGRAM_BASE = 'http://127.0.0.1:5201/api';

/** Tipo de dispositivo, como en el Copier (lo decide la app, no el engine). */
export type DeviceKind = Api.Device['kind'];
/** Modos de estructura, los del Copier. */
export type StructureMode = Api.SettingsView['diskStructure'];
/** Modos de indexado del explorador: no, solo la raíz, dos niveles o todo. */
export type IndexDepthMode = Api.Device['indexDepth'];

export type AppSettings = Api.SettingsView;
/** Nivel de memoria que define el engine. */
export type MemoryPreset = Api.MemoryPresetView['id'];
export type MemoryPresetInfo = Api.MemoryPresetView;
export type MemoryInfo = Api.MemoryInfoView;
export type BlockMemory = Api.SettingsView['blockMemory'];
/** Cómo se quita el origen al mover: borrado o a la papelera. */
export type MoveRemoval = Api.SettingsView['moveRemoval'];

/** Copiar, o dejar el destino igual que lo tirado. */
export type CopyMode = 'copy' | 'differences' | 'mirror' | 'sync';
/** Lo que hace una tirada: copiar en uno de sus modos, mover o quitar lo tirado (de la lista y del dispositivo). */
export type DropMode = CopyMode | 'move' | 'remove';
export type SyncPreview = Api.SyncPreview;
/** Lo que quitaría de un destino una tirada con Ctrl (quitar tirando). */
export type RemovePreview = Api.RemovePreview;

export type Device = Api.Device;
export type DeviceIndexView = Api.DeviceIndexState;
/** Una carpeta de red registrada (\\servidor\\recurso o una carpeta montada). */
export type NetworkShare = Api.NetworkShareStatus;
/** Lo que otro equipo copia (o acaba de copiar) a un disco de este. */
export type NetworkIncoming = Api.NetworkIncoming;
/** La app en otros equipos de la red. */
export type NetworkStatus = Api.NetworkStatus;
/** La página en vivo para los clientes: solo lectura, en su propio puerto (5202), apagada de fábrica. */
export type LiveStatus = Api.LiveStatus;

export type Snapshot = Api.SnapshotView;
export type TargetView = Api.TargetView;
export type TargetState = Api.TargetView['state'];
/** Un lector: el compartido de un volumen de origen, o el propio de un destino aislado. */
export type ReaderView = Api.ReaderView;
export type ReaderState = Api.ReaderView['state'];
export type ReaderHelperView = Api.ReaderHelperView;
export type ReaderHelperResult = Api.ReaderHelperResult;
/** Cambiar lector: si no se cambió, por qué y qué falta en el nuevo. */
export type SwitchReaderResult = Api.SwitchReaderView;
export type ProcessMemoryView = Api.ProcessMemoryView;
export type EngineMemoryView = Api.HealthMemoryView;
export type EngineHealthView = Api.EngineHealthView;
export type FeedItem = Api.FeedItem;
export type SessionView = Api.SessionView;

/** Estado de un fichero del destino para el engine en esta sesión. */
export type EntryState = Api.BrowseEntryView['state'];
export type BrowseEntry = Api.BrowseEntryView;
export type FolderListing = Api.FolderListingView;
export type SearchResult = Api.SearchView;
/** Un fichero de la lista de trabajo de un destino (GET /api/targets/{id}/work). */
export type WorkItem = Api.WorkItemView;
export type WorkState = Api.WorkItemView['state'];
/** Lo hecho hoy (GET /api/today). Fechas en UTC. */
export type DayView = Api.DayView;
export type DayDevice = Api.DayDevice;
/** Algo que se copia a menudo (de origen) o a dónde (de destino). Copiar con él nunca borra. */
export type Favorite = Api.FavoriteView;
/** Una tirada reciente, tal como se pidió. */
export type Recent = Api.RecentView;

/** Trabajadores de un lector, como mucho. */
export const maxReaderWorkers = 5;

/**
 * Telegram: publicar en un canal cómo va cada dispositivo. Lo lleva el proceso de la demo
 * (xpress-copy-telegram), no el engine; el token nunca vuelve del proceso.
 */
export interface TelegramStatus {
  /** El publicador está en marcha y puede hablar con Telegram. */
  available: boolean;
  enabled: boolean;
  hasToken: boolean;
  /** El @usuario del bot (sin la arroba), si hay token. */
  bot?: string | null;
  /** @canal o el número del chat. */
  chat: string;
  /** Cada cuántos segundos se actualiza el canal. */
  interval: number;
  /** El último error de Telegram, en claro. */
  error?: string | null;
  lastSent?: string | null;
}

/**
 * Error de la API: el texto (en el idioma del servidor) solo se enseña; para decidir se usa
 * `code`, fijo en cualquier idioma (la clave del texto en el servidor, p. ej. `PeerNotResponding`).
 */
export class ApiError extends Error {
  readonly status: number;
  readonly code?: string;
  constructor(message: string, status: number, code?: string) { super(message); this.status = status; this.code = code ?? undefined; }
}

async function callAt<T>(base: string, path: string, init?: RequestInit): Promise<T> {
  const response = await fetch(base + path, {
    ...init,
    headers: init?.body ? { 'content-type': 'application/json' } : undefined,
  });
  if (!response.ok) {
    const body = await response.json().catch(() => null);
    throw new ApiError(body?.error ?? `Error ${response.status}`, response.status, body?.code);
  }
  const text = await response.text();
  return (text ? JSON.parse(text) : undefined) as T;
}

const call = <T,>(path: string, init?: RequestInit): Promise<T> => callAt(BASE, path, init);
const callTelegram = <T,>(path: string, init?: RequestInit): Promise<T> => callAt(TELEGRAM_BASE, path, init);

/**
 * Otro equipo emparejado, manejado desde aquí: lo mismo que la pantalla de Destinos, pedido a su
 * app a través de la nuestra (que reenvía por TLS). Lo que no está aquí no se puede hacer allí.
 */
export const peerApi = (peer: string) => ({
  snapshot: () => call<Snapshot>(`/peers/${peer}/snapshot`),
  pause: () => call<void>(`/peers/${peer}/pause`, { method: 'POST' }),
  resume: () => call<void>(`/peers/${peer}/resume`, { method: 'POST' }),
  targetAction: (id: number, action: 'pause' | 'resume' | 'cancel' | 'priority' | 'unpriority' | 'retry', delta?: number) =>
    call<void>(`/peers/${peer}/targets/${id}/${action}`, { method: 'POST', body: JSON.stringify({ delta: delta ?? 1 }) }),
});

export const api = {
  /** Abre la documentación en el navegador del sistema, en la página indicada (la servida por el propio servidor, sin conexión). */
  openDocs: (page = 'index') => call<Api.UrlResult>(`/docs/open?page=${encodeURIComponent(page)}`, { method: 'POST' }),
  health: () => call<Api.HealthView>('/health'),
  devices: () => call<Device[]>('/devices'),
  /** Carpetas de red registradas a mano y si responden. */
  networkShares: () => call<NetworkShare[]>('/network-shares'),
  addNetworkShare: (path: string) =>
    call<NetworkShare[]>('/network-shares', { method: 'POST', body: JSON.stringify({ path }) }),
  removeNetworkShare: (path: string) =>
    call<NetworkShare[]>(`/network-shares?path=${encodeURIComponent(path)}`, { method: 'DELETE' }),
  /** La red: este equipo, los que se ven y los emparejados. */
  network: () => call<NetworkStatus>('/network'),
  live: () => call<LiveStatus>('/live'),
  setLive: (change: { enabled?: boolean; showFiles?: boolean }) =>
    call<LiveStatus>('/live', { method: 'POST', body: JSON.stringify(change) }),
  /** Abre la página en vivo en el navegador de este equipo (la enciende si está apagada). */
  /** Abre la página en vivo en el navegador por esa dirección (o la más a mano); la enciende si hace falta. */
  openLive: (address?: string) => call<LiveStatus>('/live/open', { method: 'POST', body: JSON.stringify({ address: address ?? null }) }),
  telegram: () => callTelegram<TelegramStatus>('/telegram'),
  /** Token vacío lo borra; uno nuevo se comprueba con Telegram antes de guardarlo. */
  setTelegram: (change: { token?: string; chat?: string; enabled?: boolean; interval?: number }) =>
    callTelegram<TelegramStatus>('/telegram', { method: 'POST', body: JSON.stringify(change) }),
  /** Manda un mensaje de prueba al canal. */
  testTelegram: () => callTelegram<TelegramStatus>('/telegram/test', { method: 'POST' }),
  /** Crea un código para que otro equipo se empareje con este. */
  networkCode: () => call<NetworkStatus>('/network/code', { method: 'POST' }),
  /** Busca la app en esa IP y la añade a la lista. */
  networkProbe: (address: string) =>
    call<NetworkStatus>('/network/probe', { method: 'POST', body: JSON.stringify({ address }) }),
  /** Empareja con el equipo de esa IP usando el código que enseña su pantalla. */
  networkPair: (address: string, port: number, code: string) =>
    call<NetworkStatus>('/network/pair', { method: 'POST', body: JSON.stringify({ address, port, code }) }),
  networkUnpair: (id: string) => call<NetworkStatus>(`/network/peers/${id}`, { method: 'DELETE' }),
  snapshot: () => call<Snapshot>('/snapshot'),
  events: (after: number) => call<FeedItem[]>(`/events?after=${after}`),
  /** Guarda en Descargas un .zip con el resumen, el registro, el historial, los ajustes y las sesiones, y lo muestra en el Finder. */
  exportLog: () => call<Api.PathResult>('/log/export', { method: 'POST' }),
  /** Abre la carpeta del registro en el Finder / Explorador, con el fichero de hoy señalado. */
  openLogFolder: () => call<Api.PathResult>('/log/open', { method: 'POST' }),
  /** Muestra u oculta dispositivos (se recuerda). Uno visible se activa como destino. */
  setDevicesVisible: (ids: string[], visible: boolean) =>
    call<Device[]>('/devices/visible', { method: 'POST', body: JSON.stringify({ ids, visible }) }),
  /** Deja o no borrar desde el explorador en esos dispositivos (se recuerda). */
  setDevicesCanDelete: (ids: string[], allowed: boolean) =>
    call<Device[]>('/devices/delete-allowed', { method: 'POST', body: JSON.stringify({ ids, allowed }) }),
  /** Profundidad de indexado de esos dispositivos; null vuelve a la de su categoría. */
  setDevicesIndex: (ids: string[], depth: IndexDepthMode | null) =>
    call<Device[]>('/devices/index', { method: 'POST', body: JSON.stringify({ ids, depth }) }),
  settings: () => call<AppSettings>('/settings'),
  /** Cambia el tipo de un dispositivo; null vuelve al detectado. */
  setDeviceKind: (id: string, kind: DeviceKind | null) =>
    call<Device[]>('/devices/kind', { method: 'POST', body: JSON.stringify({ id, kind }) }),
  /** Pone o quita (null o vacío) el alias de un dispositivo: se muestra en Destinos y en la página en vivo. */
  setDeviceAlias: (id: string, alias: string | null) =>
    call<Device[]>('/devices/alias', { method: 'POST', body: JSON.stringify({ id, alias }) }),
  /** Guarda solo lo que se pasa; devuelve los ajustes completos. */
  saveSettings: (change: Partial<AppSettings>) => call<AppSettings>('/settings', { method: 'POST', body: JSON.stringify(change) }),
  targetAction: (id: number, action: 'pause' | 'resume' | 'cancel' | 'priority' | 'unpriority' | 'open' | 'retry' | 'new-session', delta?: number) =>
    call<void>(`/targets/${id}/${action}`, { method: 'POST', body: JSON.stringify({ delta: delta ?? 1 }) }),
  /** Abre en el Finder / Explorador la raíz, una carpeta del destino, o señala un fichero en la suya. */
  reveal: (id: number, path = '') => call<void>(`/targets/${id}/open`, { method: 'POST', body: JSON.stringify({ path }) }),
  /** Abre un fichero del destino con su aplicación. */
  launch: (id: number, path: string) => call<void>(`/targets/${id}/launch`, { method: 'POST', body: JSON.stringify({ path }) }),
  /** Explorador interno: una carpeta del destino con el estado de cada fichero. */
  browse: (id: number, path: string, all = false) => call<FolderListing>(`/targets/${id}/browse?path=${encodeURIComponent(path)}${all ? '&all=true' : ''}`),
  /** ¿Cambió la carpeta desde esa versión? No lee el disco. */
  changed: (id: number, path: string, since: number) =>
    call<Api.FolderChanged>(`/targets/${id}/changed?path=${encodeURIComponent(path)}&since=${since}`),
  /** Busca por nombre en la carpeta y todo lo de dentro (sin mayúsculas ni tildes). */
  search: (id: number, path: string, q: string, signal?: AbortSignal, all = false) =>
    call<SearchResult>(`/targets/${id}/search?path=${encodeURIComponent(path)}&q=${encodeURIComponent(q)}${all ? '&all=true' : ''}`, { signal }),
  /** Esas carpetas dejan de indexarse (y de verse, si su tipo oculta) en su tipo de dispositivo, o vuelven. */
  indexSkip: (id: number, paths: string[], skip: boolean) =>
    call<Api.IndexSkipResult>(`/targets/${id}/index-skip`, { method: 'POST', body: JSON.stringify({ paths, skip }) }),
  /** Abre el explorador: en un celular, la copia se para entre ficheros mientras está abierto. */
  exploreOpen: (id: number) => call<Api.ExploreOpened>(`/targets/${id}/explore`, { method: 'POST' }),
  /** Cierra el explorador: el celular sigue copiando. Sale aunque se esté cerrando la ventana. */
  exploreClose: (id: number) => call<void>(`/targets/${id}/explore`, { method: 'DELETE', keepalive: true }),
  /** Con pending, espera su turno (el celular termina un fichero) y se ve en la lista. */
  createFolder: (id: number, path: string, name: string) =>
    call<Api.EditResult>(`/targets/${id}/folder`, { method: 'POST', body: JSON.stringify({ path, name }) }),
  rename: (id: number, path: string, name: string) =>
    call<Api.EditResult>(`/targets/${id}/rename`, { method: 'POST', body: JSON.stringify({ path, name }) }),
  work: (id: number) => call<WorkItem[]>(`/targets/${id}/work`),
  cancelWork: (id: number, ids: number[]) =>
    call<Api.CancelledCount>(`/targets/${id}/work/cancel`, { method: 'POST', body: JSON.stringify({ ids }) }),
  removeWork: (id: number, ids: number[]) =>
    call<Api.RemovedCount>(`/targets/${id}/work/remove`, { method: 'POST', body: JSON.stringify({ ids }) }),
  /** Lo copiado que no se puede borrar (dispositivo desconectado): sale de la lista sin tocar el dispositivo. */
  forgetWork: (id: number, paths: string[]) =>
    call<Api.ForgottenCount>(`/targets/${id}/work/forget`, { method: 'POST', body: JSON.stringify({ paths }) }),
  /** «No caben»: encolar otra vez los elegidos (todos si no se pasa ninguno). Lo que siga sin caber vuelve a la lista. */
  requeueNoRoom: (id: number, ids?: number[]) =>
    call<Api.RequeuedCount>(`/targets/${id}/work/requeue`, { method: 'POST', body: JSON.stringify({ ids: ids ?? [] }) }),
  /** Vacía «No caben». */
  clearNoRoom: (id: number) => call<Api.ClearedCount>(`/targets/${id}/work/clear-noroom`, { method: 'POST' }),
  firstWork: (id: number, ids: number[]) =>
    call<Api.FirstCount>(`/targets/${id}/work/first`, { method: 'POST', body: JSON.stringify({ ids }) }),
  /** `keep`: la carpeta abierta en el explorador; las demás que se queden vacías se quitan. */
  /** Cancela el borrado en curso de ese destino y los que esperan: lo ya borrado se queda borrado. */
  cancelDelete: (id: number) => call<Api.DeleteCancelled>(`/targets/${id}/delete/cancel`, { method: 'POST' }),
  deleteEntries: (id: number, paths: string[], keep?: string) =>
    call<Api.DeleteResultView>(`/targets/${id}/delete`, { method: 'POST', body: JSON.stringify({ paths, path: keep }) }),
  pause: () => call<void>('/pause', { method: 'POST' }),
  resume: () => call<void>('/resume', { method: 'POST' }),
  /** Clonar lista: los destinos reciben lo que tiene el origen, en la misma ruta. */
  clone: (fromId: number, toIds: number[]) =>
    call<Api.JobStarted>('/clone', { method: 'POST', body: JSON.stringify({ fromId, toIds }) }),
  /** La copia sin terminar de la vez anterior (apagón, cierre), si la hay. */
  recovery: () => call<SessionView | undefined>('/recovery'),
  continueRecovery: () => call<void>('/recovery/continue', { method: 'POST' }),
  discardRecovery: () => call<void>('/recovery/discard', { method: 'POST' }),
  saveRecovery: (name: string, replace = false) =>
    call<void>('/recovery/save', { method: 'POST', body: JSON.stringify({ name, replace }) }),
  sessions: () => call<SessionView[]>('/sessions'),
  loadSession: (name: string) => call<void>(`/sessions/${encodeURIComponent(name)}/load`, { method: 'POST' }),
  deleteSession: (name: string) => call<void>(`/sessions/${encodeURIComponent(name)}`, { method: 'DELETE' }),
  /** Lo hecho hoy, del historial del engine. */
  favorites: () => call<Favorite[]>('/favorites'),
  addFavorite: (body: { kind: 'source'; paths: string[]; name?: string } | { kind: 'target'; targetId: number; folder?: string; name?: string }) =>
    call<Favorite>('/favorites', { method: 'POST', body: JSON.stringify(body) }),
  updateFavorite: (id: string, change: { name?: string; index?: number }) =>
    call<Favorite>(`/favorites/${encodeURIComponent(id)}`, { method: 'PATCH', body: JSON.stringify(change) }),
  deleteFavorite: (id: string) => call<void>(`/favorites/${encodeURIComponent(id)}`, { method: 'DELETE' }),
  /** De origen: a esos destinos (sin ellos, a los activos). De destino: esas rutas a él. */
  copyFavorite: (id: string, body: { targetIds?: number[]; paths?: string[] }) =>
    call<Api.JobStarted>(`/favorites/${encodeURIComponent(id)}/copy`, { method: 'POST', body: JSON.stringify(body) }),
  previewFavorite: (id: string, targetIds: number[]) =>
    call<SyncPreview[]>(`/favorites/${encodeURIComponent(id)}/preview`, { method: 'POST', body: JSON.stringify({ targetIds }) }),
  recent: (limit = 20) => call<Recent[]>(`/recent?limit=${limit}`),
  deleteRecent: (id: string) => call<void>(`/recent/${encodeURIComponent(id)}`, { method: 'DELETE' }),
  today: () => call<DayView>('/today'),
  /** Guarda el día en un HTML en Descargas y lo muestra en el Finder / Explorador. */
  switchReader: (root: string, to: string) =>
    call<SwitchReaderResult>('/readers/switch', { method: 'POST', body: JSON.stringify({ root, to }) }),
  setReaderWorkers: (root: string, value: number) =>
    call<Api.ReaderParallel>('/readers/parallel', { method: 'POST', body: JSON.stringify({ root, value }) }),
  helpReader: (root: string, folder: string) =>
    call<ReaderHelperResult>('/readers/help', { method: 'POST', body: JSON.stringify({ root, folder }) }),
  unhelpReader: (root: string, folder: string) =>
    call<void>('/readers/unhelp', { method: 'POST', body: JSON.stringify({ root, folder }) }),
  pauseReader: (root: string) => call<void>('/readers/pause', { method: 'POST', body: JSON.stringify({ root }) }),
  resumeReader: (root: string) => call<void>('/readers/resume', { method: 'POST', body: JSON.stringify({ root }) }),
  cancelReader: (root: string) =>
    call<Api.CancelledCount>('/readers/cancel', { method: 'POST', body: JSON.stringify({ root }) }),
  exportToday: () => call<Api.PathResult>('/today/export', { method: 'POST' }),
  /** «explorer»: soltado en el explorador de un destino, en «folder» (vacía: la raíz). */
  copy: (paths: string[], targetIds?: number[], onlyFiles?: boolean, mode: CopyMode = 'copy', folder?: string, explorer?: boolean, move?: MoveRemoval) =>
    call<Api.JobStarted>('/copy', { method: 'POST', body: JSON.stringify({ paths, targetIds, onlyFiles, mode, folder, explorer, move }) }),
  /** Quitar tirando (Ctrl al soltar): lo que se quitaría de cada destino, sin tocar nada. */
  removePreview: (paths: string[], targetIds: number[] | undefined, onlyFiles: boolean, folder?: string, explorer?: boolean) =>
    call<RemovePreview[]>('/remove/preview', { method: 'POST', body: JSON.stringify({ paths, targetIds, onlyFiles, mode: 'copy', folder, explorer }) }),
  /** Quitar tirando: quita de verdad (en segundo plano; el resultado va al registro). */
  remove: (paths: string[], targetIds: number[] | undefined, onlyFiles: boolean, folder?: string, explorer?: boolean) =>
    call<Api.RemovalStarted>('/remove', { method: 'POST', body: JSON.stringify({ paths, targetIds, onlyFiles, mode: 'copy', folder, explorer }) }),
  /** Lo que haría una tirada en cada destino, sin tocar nada. */
  copyPreview: (paths: string[], targetIds: number[] | undefined, onlyFiles: boolean, mode: CopyMode) =>
    call<SyncPreview[]>('/copy/preview', { method: 'POST', body: JSON.stringify({ paths, targetIds, onlyFiles, mode }) }),
};

/**
 * El único formateador de tamaños. Base 1024, como Windows y el Copier: 10 × 1024³ bytes son «10.0 GB».
 * El engine solo da bytes; las unidades son cosa de la interfaz.
 */
export function formatBytes(bytes: number): string {
  const units = ['B', 'KB', 'MB', 'GB', 'TB'];
  let value = bytes;
  let unit = 0;
  while (value >= 1024 && unit < units.length - 1) { value /= 1024; unit++; }
  return unit === 0 ? `${bytes} B` : `${value.toFixed(unit >= 3 ? 1 : 0)} ${units[unit]}`;
}

/** Copiando se ve la velocidad del momento (últimos 3 s); si no, la media de la sesión. */
// Copiando, la del momento; en pausa no pasa nada en el dispositivo: 0 (la media sigue en el tooltip).
export const shownSpeed = (t: { state: string; speed: number; currentSpeed: number }) =>
  t.state === 'copy' ? t.currentSpeed : t.state === 'paused' ? 0 : t.speed;

export const speedTip = (t: { state: string; speed: number; currentSpeed: number; elapsedSeconds?: number; etaSeconds?: number | null }) =>
  ['Velocidad',
    ...(t.state === 'copy' ? [`Ahora (últimos 3 s)\t${formatSpeed(t.currentSpeed)}`] : []),
    `Media de la sesión\t${formatSpeed(t.speed)}`,
    ...(t.elapsedSeconds ? [`Tiempo trabajando\t${formatClock(t.elapsedSeconds)}`] : []),
    ...(t.state === 'copy' && t.etaSeconds != null ? [`Queda\t${formatEta(t.etaSeconds)}`] : []),
  ].join('\n');

export function formatSpeed(bytesPerSecond: number): string {
  return bytesPerSecond > 0 ? `${formatBytes(bytesPerSecond)}/s` : '—';
}

export function formatEta(seconds?: number | null): string {
  if (seconds == null) return '—';
  const h = Math.floor(seconds / 3600);
  const m = Math.floor((seconds % 3600) / 60);
  const s = seconds % 60;
  return h > 0 ? `${h}:${String(m).padStart(2, '0')}:${String(s).padStart(2, '0')}` : `${m}:${String(s).padStart(2, '0')}`;
}


/** Reloj como el Copier: 00:20:25. */
export function formatClock(seconds?: number): string {
  if (seconds == null) return '—';
  const h = Math.floor(seconds / 3600), m = Math.floor((seconds % 3600) / 60), s = seconds % 60;
  return [h, m, s].map(n => String(n).padStart(2, '0')).join(':');
}

/** Hora en 12 h: «2:05 PM» (con segundos: «2:05:09 PM»). */
export function formatTime(value: string | Date, seconds = false): string {
  const d = typeof value === 'string' ? new Date(value) : value;
  const h = d.getHours(), pad = (n: number) => String(n).padStart(2, '0');
  return `${h % 12 || 12}:${pad(d.getMinutes())}${seconds ? `:${pad(d.getSeconds())}` : ''} ${h < 12 ? 'AM' : 'PM'}`;
}

/** Fecha corta y legible: «3 dic, 2:05 PM». */
export function formatWhen(iso: string): string {
  const d = new Date(iso);
  return `${d.toLocaleDateString('es-ES', { day: 'numeric', month: 'short' })}, ${formatTime(d)}`;
}
