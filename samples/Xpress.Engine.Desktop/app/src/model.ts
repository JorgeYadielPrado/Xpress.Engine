import { formatBytes, type AppSettings, type Device, type DeviceBus, type DeviceKind, type StructureMode, type TargetState, type Target } from './api';
import type { IconName } from './icons';
import { nameOf, samePath } from './paths';

export const stateLabel: Record<TargetState, string> = {
  copy: 'Copiando', off: 'Desconectado', done: 'Terminado', errors: 'Con errores', paused: 'En pausa', queued: 'En cola', idle: 'Libre',
  cancelled: 'Cancelado',
};

export const stateColor: Record<TargetState, string> = {
  copy: 'var(--accent)', off: 'var(--bad)', done: 'var(--ok)', errors: 'var(--bad)', paused: 'var(--warn)', queued: 'var(--info)', idle: 'var(--mute)',
  cancelled: 'var(--mute)',
};

/** Contadores de arriba (como el Converter): siempre en el mismo sitio, aunque estén a 0. */
export const counters: { state: TargetState; icon: IconName }[] = [
  { state: 'copy', icon: 'copying' },
  { state: 'queued', icon: 'clock' },
  { state: 'paused', icon: 'pause' },
  { state: 'off', icon: 'unplug' },
  { state: 'done', icon: 'check' },
  { state: 'errors', icon: 'alert' },
  { state: 'cancelled', icon: 'x' },
];

export type ViewKind = 'detailed' | 'compact';

/** Lo que se enseña de un destino: su alias, con la letra de su unidad si la tiene («ANA (E:)»), o su nombre. */
export function deviceName(t: { name: string; alias: string | null; root: string }): string {
  if (!t.alias) return t.name;
  const letter = /^[a-z]:/i.exec(t.root)?.[0];
  return letter ? `${t.alias} (${letter})` : t.alias;
}

const busNames: Record<DeviceBus, string> = {
  unknown: '', usb: 'USB', sata: 'SATA', nvme: 'NVMe', sas: 'SAS', raid: 'RAID', scsi: 'SCSI', ata: 'ATA', sdCard: 'Tarjeta SD',
  thunderbolt: 'Thunderbolt', fireWire: 'FireWire', appleFabric: 'Interno', spaces: 'Espacios de almacenamiento', virtual: 'Virtual', network: 'Red',
};
export const busName = (bus: DeviceBus) => busNames[bus];

export const kinds: { kind: DeviceKind; icon: IconName; label: string }[] = [
  { kind: 'boot', icon: 'boot', label: 'Discos de arranque' },
  { kind: 'internal', icon: 'hdd', label: 'Discos internos' },
  { kind: 'external', icon: 'disk', label: 'Discos externos' },
  { kind: 'memory', icon: 'usb', label: 'Memorias' },
  { kind: 'phone', icon: 'phone', label: 'Celulares y tablets' },
  { kind: 'network', icon: 'net', label: 'Red' },
];
const kindSingular: Record<DeviceKind, string> = {
  boot: 'Disco de arranque', internal: 'Disco interno', external: 'Disco externo', memory: 'Memoria', phone: 'Celular', network: 'Red',
};
export const kindName = (k: DeviceKind) => kindSingular[k];

/** «Disco interno · SATA · NTFS», y si el tipo se cambió a mano, cuál se había detectado. */
export const deviceDescription = (d: { kind: DeviceKind; detectedKind: DeviceKind; bus: DeviceBus; format: string }) =>
  [kindName(d.kind) + (d.kind !== d.detectedKind ? ` (detectado: ${kindName(d.detectedKind).toLowerCase()})` : ''), busName(d.bus), d.format]
    .filter(Boolean).join(' · ');

export const kindIcon = (k: DeviceKind): IconName => kinds.find(x => x.kind === k)?.icon ?? 'disk';
export const kindLabel = (k: DeviceKind) => kinds.find(x => x.kind === k)?.label ?? '';

export const deviceIcon = (t: Target): IconName =>
  t.kind ? kindIcon(t.kind) : t.isIsolated ? 'usb' : 'disk';

/**
 * Filtro múltiple: se ve lo que cumpla CUALQUIERA de lo marcado
 * (tipos, estados, Lectores, Escritores). Nada marcado = todos.
 */
export interface DeviceFilter { kinds: DeviceKind[]; states: TargetState[]; readers?: boolean; writers?: boolean }
export const noFilter: DeviceFilter = { kinds: [], states: [], readers: false, writers: false };
export const isEmptyFilter = (f: DeviceFilter) => f.kinds.length === 0 && f.states.length === 0 && !f.readers && !f.writers;
/** Escritor: tiene trabajo sin terminar. */
export const isWriter = (t: Target) => t.files.done + t.files.failed + t.files.skipped < t.files.total;
export const matches = (t: Target, f: DeviceFilter, reading: ReadonlySet<number> = new Set()) =>
  isEmptyFilter(f)
  || (t.kind != null && f.kinds.includes(t.kind))
  || f.states.includes(t.state)
  || (!!f.readers && reading.has(t.id))
  || (!!f.writers && isWriter(t));

/**
 * Tooltips de un destino: tabla «Etiqueta\tValor» con un título, como los de la memoria. Solo
 * aparecen las filas que dicen algo (nada de «0 con error»).
 */
const table = (title: string, rows: [string, string | number | false | null | undefined][]) =>
  [title, ...rows.filter(([, v]) => v !== false && v != null && v !== '' && v !== 0).map(([k, v]) => `${k}\t${v}`)].join('\n');

/** Ficheros y tamaño: lo que hay en el dispositivo y lo que pasó en la sesión. */
export const deliveredTip = (t: Target) => table('En el dispositivo', [
  ['Ficheros', `${t.files.done} de ${t.files.total}`],
  ['Tamaño', `${formatBytes(t.files.bytesDone)} de ${formatBytes(t.files.bytesTotal)}`],
  ['Recopiados', t.files.recopied],
  ['Ya estaban', t.files.skipped],
  ['Con error', t.files.failed],
  ['Cancelados', t.files.cancelled],
]);

/**
 * El libre que se enseña: mientras le queda trabajo, el que tendrá al terminar (lo que importa para
 * saber cuánto margen queda); sin trabajo, el real.
 */
export function shownFree(t: Target): { bytes: number; after: boolean } | null {
  if (t.bytesLeft > 0 && t.freeAfter != null) return { bytes: Math.max(0, t.freeAfter), after: true };
  const free = targetFree(t);
  return free != null ? { bytes: free, after: false } : null;
}

/** El libre de ahora de un destino: el que sabe el motor o, si aún no, el que da el sistema. */
export const targetFree = (t: Target): number | null => t.free ?? t.device?.freeBytes ?? null;

/** Espacio de un destino, con el libre del engine. */
export const targetSpace = (t: Target) => t.device ? { freeBytes: targetFree(t) ?? t.device.freeBytes, totalBytes: t.device.totalBytes } : null;

/** Espacio del dispositivo. */
export const spaceTip = (d: { freeBytes: number; totalBytes: number }) => table('Espacio', [
  ['Ocupado', formatBytes(d.totalBytes - d.freeBytes)],
  ['Libre', formatBytes(d.freeBytes)],
  ['Total', formatBytes(d.totalBytes)],
]);

/** RAM del destino: lo leído que espera a escribirse aquí. */
export const ramTip = (t: Target) => table('RAM del destino', [
  ['Esperando a escribirse', formatBytes(t.ram.inUse)],
  ['Tope', formatBytes(t.ram.limit)],
  ['Estado', t.ram.limit > 0 && t.ram.inUse >= 0.95 * t.ram.limit && 'Lleno: el destino es el lento'],
]);

/** El fichero que se escribe ahora en un destino. */
export function currentFile(t: Target): { name: string; percent: number } | null {
  const file = t.copying[0];
  return file ? { name: nameOf(file.path), percent: file.length > 0 ? (100 * file.written) / file.length : 100 } : null;
}

/** Lo que pasa ahora en el destino, en una línea corta. */
export function nowText(t: Target): string {
  const current = currentFile(t);
  if (t.state === 'off') return 'Desconectado: su trabajo espera';
  // Pausado entre ficheros: termina el que tenía y para.
  if (t.state === 'paused') return t.isPausing && current ? `En pausa al terminar «${current.name}»` : 'En pausa';
  if (current) return current.name;
  if (t.state === 'queued') {
    const n = t.files.total - t.files.done;
    return n > 0 ? `En cola: ${n} ${n === 1 ? 'fichero' : 'ficheros'}` : 'En cola';
  }
  if (t.state === 'cancelled') {
    const n = t.files.cancelled;
    return `Cancelado · ${n} ${n === 1 ? 'fichero cancelado' : 'ficheros cancelados'}${t.files.done ? ` · ${t.files.done} copiados` : ''}`;
  }
  if (t.state === 'errors') return `${t.files.failed} ${t.files.failed === 1 ? 'fichero sin copiar' : 'ficheros sin copiar'}`;
  return '';
}

/** Lo que cada vista necesita para pintar y para que la selección, el menú y el arrastre funcionen igual en todas. */
export interface ViewProps {
  targets: Target[];
  selection: number[];
  dropIds?: number[];
  onSelect: (id: number, e: React.MouseEvent | React.KeyboardEvent) => void;
  onMenu: (id: number, e: React.MouseEvent) => void;
  /** Doble clic o Enter: el explorador interno. */
  onExplore: (id: number) => void;
  /** Clic en el icono: la carpeta en el Finder / Explorador. */
  onReveal: (id: number) => void;
  /** La estructura que se aplicará a ese destino (según su categoría). */
  structureFor?: (t: Target) => { icon: IconName; label: string; category: string } | undefined;
}

/** Atributos comunes de una fila o ficha: data-id lo usa el arrastre para saber qué hay bajo el ratón. */
export function itemProps(t: Target, p: ViewProps) {
  return {
    'data-id': t.id,
    tabIndex: 0,
    'aria-selected': p.selection.includes(t.id),
    onClick: (e: React.MouseEvent) => p.onSelect(t.id, e),
    onDoubleClick: () => p.onExplore(t.id),
    onContextMenu: (e: React.MouseEvent) => p.onMenu(t.id, e),
    onKeyDown: (e: React.KeyboardEvent) => {
      if (e.key === 'Enter') p.onExplore(t.id);
      if (e.key === ' ') { e.preventDefault(); p.onSelect(t.id, e); }
    },
  };
}

export const itemClass = (t: Target, p: ViewProps, base: string) =>
  `${base}${p.selection.includes(t.id) ? ' sel' : ''}${p.dropIds?.includes(t.id) ? ' drop' : ''}`;

/** Lo que antes era el detalle: va en el tooltip del nombre (una línea por dato). */
export function deviceTip(t: Target): string {
  return [
    table(deviceName(t), [
      ['Dispositivo', t.alias ? t.device?.name : undefined],
      ['Estado', stateLabel[t.state]],
      ['Tipo', t.device && (kindName(t.device.kind) + (t.device.kind !== t.device.detectedKind ? ` (detectado: ${kindName(t.device.detectedKind).toLowerCase()})` : ''))],
      ['Conexión', t.device && busName(t.device.bus)],
      ['Formato', t.device?.format],
      ['Libre', t.device && t.device.totalBytes > 0 && `${formatBytes(targetFree(t) ?? t.device.freeBytes)} de ${formatBytes(t.device.totalBytes)}`],
      ['Libre al terminar', shownFree(t)?.after && formatBytes(shownFree(t)!.bytes)],
      ['Lectura', t.isIsolated ? 'Aislada' : 'Compartida'],
      ['Prioridad', t.priority],
      ['Ruta', t.root],
    ]),
    t.files.bytesTotal > 0 || t.files.total > 0 ? deliveredTip(t) : '',
    'Doble clic: abrir la carpeta',
  ].filter(Boolean).join('\n');
}

/** Modos de estructura (clic avanza, clic derecho retrocede). */
export const structures: { mode: StructureMode; icon: IconName; label: string; hint: string }[] = [
  { mode: 'preserve', icon: 'tree', label: 'Estructura', hint: 'El camino completo desde la raíz del disco de origen' },
  { mode: 'keepFolder', icon: 'folder', label: 'Carpetas', hint: 'Lo que tiras con su organización; un fichero suelto conserva su carpeta' },
  { mode: 'onlyFiles', icon: 'file', label: 'Ficheros', hint: 'Todo suelto en la raíz' },
  { mode: 'customFolder', icon: 'folderStar', label: 'Carpeta personalizada', hint: 'Como Carpetas, dentro de una carpeta con nombre propio' },
  { mode: 'noStructure', icon: 'files', label: 'Sin estructura', hint: 'Carpeta: como Carpetas · fichero: suelto en la raíz' },
  { mode: 'topFolder', icon: 'folderUp', label: 'Carpeta superior', hint: 'Como Carpetas, con la carpeta de encima' },
];
export const structureOf = (m: StructureMode | null) => structures.find(s => s.mode === m) ?? structures[0];

/** Los grupos de dispositivos de los ajustes: cada uno con su estructura y con cómo se mira. */
export const deviceGroups = [
  { key: 'disks', icon: 'disk', label: 'Discos y red' },
  { key: 'memories', icon: 'usb', label: 'Memorias' },
  { key: 'phones', icon: 'phone', label: 'Celulares y tablets' },
] as const;
export type GroupKey = typeof deviceGroups[number]['key'];

/** El grupo de un tipo de dispositivo. */
export const groupOf = (kind?: DeviceKind | null) =>
  deviceGroups.find(g => g.key === (kind === 'memory' ? 'memories' : kind === 'phone' ? 'phones' : 'disks'))!;

/** La carpeta personalizada, con la fecha de hoy si se eligió. */
export function customFolderToday({ customFolder, addDate }: AppSettings['structure']): string {
  const now = new Date();
  const two = (n: number) => String(n).padStart(2, '0');
  return addDate ? `${customFolder} (${two(now.getDate())}-${two(now.getMonth() + 1)}-${now.getFullYear()})` : customFolder;
}

/** Se lee algo de él por adelantado: lo elegido para él o, si no, lo de su tipo. */
export const readsAhead = (d: Device) => d.readsAhead ?? (d.ahead != null && d.ahead.depth !== 'off');

/** Cómo se ordenan los destinos. «Manual»: el que deja el usuario arrastrándolos. */
export type SortKey = 'arrival' | 'manual' | 'name' | 'kind' | 'free' | 'capacity' | 'priority';
export interface DeviceSort { key: SortKey; desc: boolean }
export const defaultSort: DeviceSort = { key: 'arrival', desc: false };

export const sortKeys: { key: SortKey; icon: IconName; label: string; directed: boolean }[] = [
  { key: 'arrival', icon: 'clock', label: 'Llegada', directed: true },
  { key: 'manual', icon: 'grip', label: 'Manual', directed: false },
  { key: 'name', icon: 'edit', label: 'Nombre', directed: true },
  { key: 'kind', icon: 'devices', label: 'Tipo', directed: true },
  { key: 'free', icon: 'chart', label: 'Espacio libre', directed: true },
  { key: 'capacity', icon: 'hdd', label: 'Capacidad', directed: true },
  { key: 'priority', icon: 'up', label: 'Prioridad', directed: true },
];

/** Lo que identifica un dispositivo entre conexiones (el número de destino cambia). */
export const orderKey = (t: Target) => t.device?.id ?? t.root;

const kindRank = (t: Target) => {
  const i = kinds.findIndex(k => k.kind === t.kind);
  return i < 0 ? kinds.length : i;
};

/**
 * Ordena los destinos. Empates (y los que no están en el orden manual): por llegada.
 * Manual: según la lista guardada; los nuevos van al final.
 */
export function sortTargets(list: Target[], sort: DeviceSort, manual: readonly string[]): Target[] {
  const byArrival = (a: Target, b: Target) => a.id - b.id;
  if (sort.key === 'manual') {
    const pos = new Map(manual.map((k, i) => [k, i]));
    const at = (t: Target) => pos.get(orderKey(t)) ?? Number.MAX_SAFE_INTEGER;
    return [...list].sort((a, b) => at(a) - at(b) || byArrival(a, b));
  }
  const name = new Intl.Collator('es', { numeric: true, sensitivity: 'base' });
  const compare: (a: Target, b: Target) => number = {
    arrival: byArrival,
    manual: byArrival,
    name: (a: Target, b: Target) => name.compare(deviceName(a), deviceName(b)),
    kind: (a: Target, b: Target) => kindRank(a) - kindRank(b),
    free: (a: Target, b: Target) => (shownFree(a)?.bytes ?? 0) - (shownFree(b)?.bytes ?? 0),
    capacity: (a: Target, b: Target) => (a.device?.totalBytes ?? 0) - (b.device?.totalBytes ?? 0),
    // De más a menos prioridad: lo natural es ver arriba lo que va primero.
    priority: (a: Target, b: Target) => b.priority - a.priority,
  }[sort.key];
  const sign = sort.desc ? -1 : 1;
  return [...list].sort((a, b) => sign * compare(a, b) || byArrival(a, b));
}

/**
 * Mueve `moving` antes (o después) de `to` en el orden manual. `all` es el orden que se ve ahora con
 * todos los destinos (también los que oculta el filtro); devuelve la lista nueva de claves.
 */
export function moveInOrder(all: readonly string[], moving: readonly string[], to: string, after: boolean): string[] {
  if (moving.includes(to)) return [...all];
  const rest = all.filter(k => !moving.includes(k));
  const at = rest.indexOf(to) + (after ? 1 : 0);
  const block = all.filter(k => moving.includes(k));
  return [...rest.slice(0, at), ...block, ...rest.slice(at)];
}

/** Cómo se llama un disco de origen: el de su dispositivo o, si no se conoce, su ruta. */
export const volumeName = (devices: Device[], volume: string): string => {
  // En Mac y Linux el dispositivo del sistema es la carpeta del usuario: su volumen está por encima.
  const device = devices.find(d => samePath(d.root, volume))
    ?? devices.find(d => d.isSystem && (volume === '/' || volume === '/System/Volumes/Data' || d.root.startsWith(`${volume}/`)));
  return device ? deviceName(device) : volume;
};
