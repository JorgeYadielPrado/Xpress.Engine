// Los tipos de lo que responde el servidor salen de su contrato (el openapi.json de Xpress.Engine.Server.Next) en
// api.gen.ts, generado con «npm run api:types». Aquí solo se les dan los nombres que usa la app.
import type * as Api from './api.gen';
import { joinPath, relativeTo } from './paths';

/** La API local del motor. */
export const BASE = 'http://127.0.0.1:5199/v1/copy';

export type DeviceKind = Api.DeviceKind;
export type DeviceBus = Api.DeviceBus;
export type Device = Api.DeviceView;
export type StructureMode = Exclude<Api.StructureMode, null>;
/** Cuánto se lee por adelantado de un dispositivo: nada, la raíz, dos niveles o todo. */
export type Ahead = Api.Ahead;

/** Todo con valor: los ajustes llegan siempre enteros; en el contrato son opcionales porque se pueden mandar a trozos. */
type Whole<T> = T extends readonly unknown[] ? T : T extends object ? { [K in keyof T]-?: Whole<T[K]> } : T;
/** Lo que cambia, por grupos. Un null vuelve al valor de serie. */
type Change<T> = T extends readonly unknown[] ? T : T extends object ? { [K in keyof T]?: Change<T[K]> | null } : T;
export type AppSettings = Whole<Api.CopySettings>;
export type SettingsChange = Change<AppSettings>;
export type MemoryPreset = Api.MemoryPreset;
export type MemoryMode = Api.MemoryMode;
export type MemoryPresets = Api.ListMemoryPresetsResponse;
export type BlockMemory = Api.BlockMemory;
export type RepeatedFiles = Api.RepeatedFiles;
/** Cómo se quita el origen al mover: borrado o a la papelera. */
export type MoveRemoval = NonNullable<AppSettings['general']['moveRemoval']>;

export type CopyMode = Api.CopyMode;
/** Lo que hace una tirada: copiar en uno de sus modos, mover o quitar lo tirado (de la lista y del dispositivo). */
export type DropMode = CopyMode | 'move' | 'remove';
/** Una tirada: qué, a dónde y cómo. La misma para hacerla que para ver antes qué haría. */
export type Drop = Api.CopyRequest;
export type SyncPreview = Api.PreviewCopyPlan;
/** Lo que quitaría de un destino una tirada con Ctrl (quitar tirando). */
export type RemovePreview = Api.PreviewRemovalPlan;

export type Share = Api.ShareView;
/** La página para los clientes: solo lectura, en su propio puerto, apagada de fábrica. */
export type ClientPage = Api.ClientPageView;

export type Snapshot = Api.SnapshotView;
export type LiveNews = Api.WatchLiveResponse;
export type TargetState = Api.TargetState;
/** Un destino con lo que la app junta de la foto: su dispositivo y lo que se borra en él. */
export interface Target extends Api.TargetView {
  /** El conectado; no está si se fue o si es una carpeta añadida a mano. */
  device?: Device;
  deleting?: { files: number; total: number; queued: number; operations: number[] };
}
/** La lectura de un disco de origen. */
export type Reader = Api.SnapshotViewReader;
export type ReaderHelper = Api.SnapshotViewHelper;
export type ReaderState = Api.ReaderState;
export type SwitchReaderResult = Api.SwitchReaderResponse;
export type OperationOutcome = Api.OperationViewOutcome;
export type Session = Api.SessionView;
export type SavedSession = Api.ListSessionsNamed;

/** Un fichero o una carpeta del explorador. `path`, dentro del destino. */
export type Entry = Api.EntryView;
export type FolderListing = Api.ListFolderResponse;
export type SearchResult = Api.FoundView;
/** Un fichero de la lista de trabajo de un destino. */
export type WorkItem = Api.ListWorkItem;
export type WorkState = Api.WorkState;
/** Lo hecho en un día. */
export type DayView = Api.DaySummary;
export type DayDevice = Api.DaySummaryDevice;
/** Algo que se copia a menudo (con `paths`) o a dónde (con `device`). Copiar con él nunca borra. */
export type Favorite = Api.FavoriteView;
/** Una tirada reciente, tal como se pidió. */
export type Recent = Api.ListRecentResponse;

/** Ficheros que lee a la vez un lector, como mucho. */
export const maxReaderWorkers = 5;

/** El texto solo se enseña; para decidir se usa `code`, fijo en cualquier idioma. */
export class ApiError extends Error {
  readonly status: number;
  readonly code?: string;
  constructor(message: string, status: number, code?: string) { super(message); this.status = status; this.code = code; }
}

/** Todo contesta igual: { ok, data } o { ok, error }. */
interface Answer<T> { ok: boolean; data?: T; error?: Api.Error }

async function call<T = void>(method: string, path: string, body?: unknown, init?: RequestInit): Promise<T> {
  const response = await fetch(BASE + path, {
    ...init, method,
    headers: body === undefined ? undefined : { 'content-type': 'application/json' },
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  const answer = await response.json().catch(() => null) as Answer<T> | null;
  if (!answer?.ok) {
    const fields = Object.values(answer?.error?.fields ?? {}).join(' ');
    throw new ApiError([answer?.error?.message ?? `Error ${response.status}`, fields].filter(Boolean).join(' '), response.status, answer?.error?.code);
  }
  return answer.data as T;
}

const get = <T>(path: string, init?: RequestInit) => call<T>('GET', path, undefined, init);
const post = <T = void>(path: string, body?: unknown) => call<T>('POST', path, body);
const patch = <T = void>(path: string, body: unknown) => call<T>('PATCH', path, body);
const remove = <T = void>(path: string) => call<T>('DELETE', path);
const query = (values: Record<string, string | number | boolean | undefined>) =>
  Object.entries(values).filter(([, v]) => v !== undefined).map(([k, v]) => `${k}=${encodeURIComponent(v!)}`).join('&');

/** Las rutas de lo encontrado, dentro del destino: así las usa la pantalla. */
const inside = (root: string, entries: Entry[]) => entries.map(e => ({ ...e, path: relativeTo(root, e.path) }));

/** Espera a que acabe una operación, dice cómo fue y la quita de la lista. */
async function finish(id: number): Promise<OperationOutcome> {
  for (;;) {
    const operation = await get<Api.OperationView>(`/operations/${id}`);
    if (operation.result) {
      void remove(`/operations/${id}`).catch(() => undefined);
      return operation.result;
    }
    await new Promise(done => setTimeout(done, 400));
  }
}

export const api = {
  pause: () => post('/pause'),
  resume: () => post('/resume'),

  targetAction: (id: number, action: 'pause' | 'resume' | 'cancel' | 'retry' | 'new-session') => post(`/targets/${id}/${action}`),
  setPriority: (id: number, priority: number) => patch(`/targets/${id}`, { priority }),

  setDevice: (id: string, change: Api.UpdateDeviceRequest) => patch(`/devices?${query({ id })}`, change),
  shares: () => get<Share[]>('/shares'),
  addShare: (path: string) => post<Share[]>('/shares', { path }),
  removeShare: (path: string) => remove<Share[]>(`/shares?${query({ path })}`),

  settings: () => get<{ settings: AppSettings; restartRequired: boolean }>('/settings'),
  /** Guarda solo lo que se pasa; devuelve los ajustes completos. */
  saveSettings: (change: SettingsChange) => patch<{ settings: AppSettings; restartRequired: boolean }>('/settings', change),
  memoryPresets: () => get<MemoryPresets>('/settings/memory-presets'),

  clientPage: () => get<ClientPage>('/client-page'),
  /** La abre en el navegador por esa dirección; la enciende si hace falta. */
  openClientPage: (address: string) => post<ClientPage>('/client-page/open', { address }),

  copy: (drop: Drop) => post<Api.CopyStarted>('/copies', drop),
  /** Lo que haría en cada destino, sin tocar nada. */
  copyPreview: (drop: Drop) => post<SyncPreview[]>('/copies/preview', drop),
  /** Los destinos reciben lo que tiene el origen, en la misma ruta. */
  clone: (from: number, targets: number[]) => post<Api.CloneTargetResponse>('/copies/clone', { from, targets }),
  /** Quitar tirando: lo que se quitaría de cada destino, sin tocar nada. */
  removePreview: (drop: Drop) => post<RemovePreview[]>('/removals/preview', drop),
  remove: async (drop: Drop) => {
    const { operation } = await post<Api.StartRemovalResponse>('/removals', drop);
    return operation == null ? undefined : finish(operation);
  },

  /** Abre un fichero o una carpeta de un destino en este equipo. */
  open: (root: string, path = '') => post('/explorer/open', { path: joinPath(root, path) }),
  /** Lo enseña señalado en su carpeta. */
  reveal: (root: string, path: string) => post('/explorer/open', { path: joinPath(root, path), reveal: true }),
  /** Una carpeta de un destino con el estado de cada fichero. */
  browse: async (root: string, path: string, skipped = false): Promise<FolderListing> => {
    const listing = await get<FolderListing>(`/explorer/list?${query({ path: joinPath(root, path), skipped })}`);
    return { ...listing, entries: inside(root, listing.entries) };
  },
  /** Busca por nombre en la carpeta y todo lo de dentro. */
  search: async (root: string, path: string, text: string, signal: AbortSignal, skipped = false): Promise<SearchResult> => {
    const found = await get<SearchResult>(`/explorer/search?${query({ path: joinPath(root, path), text, skipped })}`, { signal });
    return { ...found, entries: inside(root, found.entries) };
  },
  /** Las carpetas que se están enseñando: las que cambien llegan por el canal en vivo. */
  watch: (folders: string[]) => call('PUT', '/explorer/watched', { folders }),
  /** Esas carpetas dejan de leerse por adelantado en los dispositivos de su tipo, o vuelven. */
  skip: (root: string, paths: string[], skip: boolean) => post('/explorer/skip', { paths: paths.map(p => joinPath(root, p)), skip }),
  createFolder: async (root: string, path: string, name: string) =>
    relativeTo(root, (await post<Api.CreateFolderResponse>('/explorer/folders', { parent: joinPath(root, path), name })).path),
  rename: async (root: string, path: string, name: string) =>
    relativeTo(root, (await post<Api.RenamePathResponse>('/explorer/rename', { path: joinPath(root, path), name })).path),
  /** Borra por detrás; contesta cuando acaba. El progreso va en la foto. */
  deleteEntries: async (root: string, paths: string[]) =>
    finish((await post<Api.OperationStarted>('/explorer/delete', { paths: paths.map(p => joinPath(root, p)) })).operation),
  cancelOperations: (ids: number[]) => Promise.all(ids.map(id => remove(`/operations/${id}`))),

  work: (id: number) => get<WorkItem[]>(`/targets/${id}/work`),
  /** Lo que espera o se copia, además, se cancela. */
  removeWork: (id: number, ids: number[]) => post<Api.RemoveWorkResponse>(`/targets/${id}/work/remove`, { ids }),
  /** Lo copiado sale de la lista sin tocar el dispositivo. */
  forgetWork: (id: number, paths: string[]) => post<Api.ForgetWorkResponse>(`/targets/${id}/work/forget`, { paths }),
  firstWork: (id: number, ids: number[]) => post<Api.CopyFirstResponse>(`/targets/${id}/work/first`, { ids }),
  /** «No caben»: encolar otra vez los elegidos (todos si no se pasa ninguno). Lo que siga sin caber vuelve a la lista. */
  requeueNoRoom: (id: number, ids?: number[]) => post<Api.RequeueNoRoomResponse>(`/targets/${id}/no-room/requeue`, { ids }),
  clearNoRoom: (id: number) => remove<Api.ClearNoRoomResponse>(`/targets/${id}/no-room`),

  switchReader: (id: string, folder: string) => post<SwitchReaderResult>(`/readers/${id}/switch`, { folder }),
  setReaderWorkers: (id: string, parallel: number) => patch(`/readers/${id}`, { parallel }),
  helpReader: (id: string, folder: string) => post<Api.AddHelperResponse>(`/readers/${id}/helpers`, { folder }),
  unhelpReader: (id: string, volume: string) => remove<Api.RemoveHelperResponse>(`/readers/${id}/helpers?${query({ volume })}`),
  readerAction: (id: string, action: 'pause' | 'resume' | 'cancel') => post(`/readers/${id}/${action}`),

  /** La copia sin terminar de la vez anterior (apagón, cierre), si la hay, y las guardadas. */
  sessions: () => get<Api.ListSessionsResponse>('/sessions'),
  continueUnfinished: () => post<Api.SessionContinuerContinued>('/unfinished/continue'),
  discardUnfinished: () => remove('/unfinished'),
  saveUnfinished: (name: string, replace = false) => post('/unfinished/save', { name, replace }),
  continueSession: (name: string) => post<Api.SessionContinuerContinued>(`/sessions/${encodeURIComponent(name)}/continue`),
  deleteSession: (name: string) => remove(`/sessions/${encodeURIComponent(name)}`),

  favorites: () => get<Favorite[]>('/favorites'),
  /** Con `paths`, algo que se copia; con `device`, un sitio al que se copia. */
  addFavorite: (favorite: Api.AddFavoriteRequest) => post<Favorite>('/favorites', favorite),
  updateFavorite: (id: string, change: Api.UpdateFavoriteRequest) => patch<Favorite>(`/favorites/${id}`, change),
  deleteFavorite: (id: string) => remove(`/favorites/${id}`),
  /** Copia lo que guarda a esos destinos, o esas rutas al sitio que guarda. */
  copyFavorite: (id: string, body: Api.CopyFavoriteRequest) => post<Api.CopyStarted>(`/favorites/${id}/copy`, body),
  recent: () => get<Recent[]>('/recent'),
  deleteRecent: (id: string) => remove(`/recent/${id}`),

  /** Un día, como «2026-12-23». */
  day: (day: string) => get<DayView>(`/history/${day}`),
};

/**
 * El único formateador de tamaños. Base 1024, como Windows: 10 × 1024³ bytes son «10.0 GB».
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
export const shownSpeed = (t: Target) =>
  t.state === 'copy' ? t.speed.current : t.state === 'paused' ? 0 : t.speed.average;

export const speedTip = (t: Target) =>
  ['Velocidad',
    ...(t.state === 'copy' ? [`Ahora (últimos 3 s)\t${formatSpeed(t.speed.current)}`] : []),
    `Media de la sesión\t${formatSpeed(t.speed.average)}`,
    ...(t.speed.secondsWorking ? [`Tiempo trabajando\t${formatClock(t.speed.secondsWorking)}`] : []),
    ...(t.state === 'copy' && t.secondsLeft != null ? [`Queda\t${formatEta(t.secondsLeft)}`] : []),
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


/** Reloj: 00:20:25. */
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
