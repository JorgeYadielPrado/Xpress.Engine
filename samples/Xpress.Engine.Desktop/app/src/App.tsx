import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { api, formatBytes, type AppSettings, type CopyMode, type Drop, type DropMode, type Favorite, type MoveRemoval, type OperationOutcome, type Recent, type RemovePreview, type SavedSession, type Session, type SettingsChange, type Snapshot, type SyncPreview } from './api';
import { useLive, useTargets } from './live';
import { Sidebar, type Page } from './Sidebar';
import { CopySheet, RenameFavorite } from './FavoriteSheet';
import { favoriteSource, isPlace, recentLine, recentName, recentProblem, recentSource, type CopySource } from './favoriteText';
import { Icon } from './icons';
import { Confirm } from './Confirm';
import { FilterSelect } from './FilterSelect';
import { SortSelect } from './SortSelect';
import { StructureButtons } from './StructureButtons';
import { ModeButton } from './ModeButton';
import { DropChoice, type DropAsk } from './DropChoice';
import { CloneButton } from './CloneButton';
import { ViewButton } from './ViewButton';
import { Tooltip } from './Tooltip';
import { defaultSort, deviceName, groupOf, isEmptyFilter, matches, moveInOrder, noFilter, orderKey, sortTargets, structureOf, type DeviceFilter, type DeviceSort, type ViewKind, type ViewProps } from './model';
import { CompactList } from './views/CompactList';
import { ConfigView } from './views/ConfigView';
import { DetailedList } from './views/DetailedList';
import { LogView } from './views/LogView';
import { ClientPageView } from './views/ClientPageView';
import { SettingsView } from './views/SettingsView';
import { AliasDialog } from './AliasDialog';
import { KindMenuItems } from './KindMenu';
import { ReaderButtons } from './ReaderButtons';
import { ReaderList } from './ReaderList';
import { isMac, isWindows, modifiersNow, type Keys } from './platform';

const altName = isMac ? '⌥' : 'Alt';
// Quitar tirando: ⌘ en Mac (Control+clic es el menú contextual allí), Ctrl en Windows.
const removeName = isMac ? '⌘' : 'Ctrl';
const removeKey = (k: Keys) => (isMac ? k.meta : k.ctrl);
import { RecoveryBar } from './Recovery';
import { TodayView } from './views/TodayView';
import { ExplorerView } from './views/ExplorerView';
import { samePath } from './paths';
import { useMarquee } from './useMarquee';
import { Marquee } from './Marquee';

type Action = 'pause' | 'resume' | 'cancel' | 'priority' | 'priorityDown' | 'unpriority' | 'retry';

/** Los ajustes con lo cambiado puesto, para verlo al instante. Lo que vuelve a su valor de serie lo dirá el servidor. */
function merged<T extends object>(now: T, change: object): T {
  const next = { ...now } as Record<string, unknown>;
  for (const [key, value] of Object.entries(change)) {
    if (value === null && key !== 'sharedRam') continue;
    next[key] = value !== null && typeof value === 'object' && !Array.isArray(value) ? merged(next[key] as object, value) : value;
  }
  return next as T;
}

function usePoll<T>(load: () => Promise<T>, ms: number): T | undefined {
  const [value, setValue] = useState<T>();
  useEffect(() => {
    let alive = true;
    // La siguiente petición sale cuando llega la respuesta (nunca dos a la vez): si el servidor tarda,
    // la UI no amontona peticiones que luego llegan todas juntas.
    let timer: number | undefined;
    const tick = async () => {
      try { const v = await load(); if (alive) setValue(v); }
      catch { /* sin servidor aún: la siguiente vez */ }
      if (alive) timer = window.setTimeout(tick, ms);
    };
    void tick();
    return () => { alive = false; clearTimeout(timer); };
  }, [load, ms]);
  return value;
}

export default function App() {
  const { snapshot, feed, online } = useLive();
  const targets = useTargets(snapshot);
  const devices = useMemo(() => snapshot?.devices ?? [], [snapshot]);
  // Favoritos y recientes: cambiar el contador los pide en el acto (tras añadir, copiar o quitar).
  const [favTick, setFavTick] = useState(0);
  const reloadFavorites = useCallback(() => setFavTick(n => n + 1), []);
  const loadFavorites = useCallback(() => { void favTick; return api.favorites(); }, [favTick]);
  const loadRecents = useCallback(() => { void favTick; return api.recent(); }, [favTick]);
  const favorites = usePoll<Favorite[]>(loadFavorites, 3000);
  const recents = usePoll<Recent[]>(loadRecents, 3000);
  // Copiar un favorito de origen (la ventanita de destinos), su menú, renombrarlo y el menú de una reciente.
  const [copySheet, setCopySheet] = useState<CopySource | null>(null);
  const [favMenu, setFavMenu] = useState<{ favorite: Favorite; x: number; y: number } | null>(null);
  const [renaming, setRenaming] = useState<Favorite | null>(null);
  const [recentMenu, setRecentMenu] = useState<{ recent: Recent; x: number; y: number } | null>(null);
  // Siempre se abre en Destinos, no donde se dejó.
  const [page, setPage] = useState<Page>('targets');
  // Claves de cuando se recordaba dónde se cerró: ya no se usan.
  useEffect(() => { for (const k of ['page', 'explore', 'configTab']) localStorage.removeItem(k); }, []);
  const [view, setView] = useState<ViewKind>(() => localStorage.getItem('view') === 'compact' ? 'compact' : 'detailed');
  const [selection, setSelection] = useState<number[]>([]);
  // Lector elegido: uno a la vez. Los botones de lector actúan sobre él.
  const [pickedReader, setReaderSel] = useState<string | null>(null);
  const [anchor, setAnchor] = useState<number>();
  const [filter, setFilter] = useState<DeviceFilter>(() => {
    try { return { ...noFilter, ...JSON.parse(localStorage.getItem('filter') ?? '{}') }; } catch { return noFilter; }
  });
  const [sort, setSort] = useState<DeviceSort>(() => {
    try { return { ...defaultSort, ...JSON.parse(localStorage.getItem('sort') ?? '{}') }; } catch { return defaultSort; }
  });
  // Orden manual: claves de dispositivo (también de los que no están conectados ahora, para que vuelvan a su sitio).
  const [manual, setManual] = useState<string[]>(() => {
    try { const v = JSON.parse(localStorage.getItem('manualOrder') ?? '[]'); return Array.isArray(v) ? v : []; } catch { return []; }
  });
  const [query, setQuery] = useState('');
  const [searching, setSearching] = useState(false);
  const [settings, setSettings] = useState<AppSettings>();
  const [restartRequired, setRestartRequired] = useState(false);
  // «Ficheros» forzado en la próxima tirada. También vale tener Alt pulsada al soltar.
  const [onlyNext, setOnlyNext] = useState(false);
  const [mode, setMode] = useState<DropMode>('copy');
  const [cloneOpen, setCloneOpen] = useState(false);
  const [aliasFor, setAliasFor] = useState<{ id: string; name: string; alias?: string | null } | null>(null);
  const modeRef = useRef<DropMode>('copy');
  // Quitar tirando (⌘ en Mac, Ctrl en Windows, al soltar): lo que se quitaría, para confirmar.
  // Empezar otra sesión en un dispositivo: se confirma (lo copiado antes deja de contar).
  const [newSessionFor, setNewSessionFor] = useState<{ id: number; name: string } | null>(null);
  const [removeAsk, setRemoveAsk] = useState<{ drop: Drop; plans: RemovePreview[] } | null>(null);
  // Lo soltado con el botón derecho, esperando a que se elija qué hacer.
  const [dropAsk, setDropAsk] = useState<DropAsk | null>(null);
  const closeDropAsk = useCallback(() => setDropAsk(null), []);
  const [syncAsk, setSyncAsk] = useState<{ drop: Drop; mode: CopyMode; plans: SyncPreview[] } | null>(null);
  const onlyNextRef = useRef(false);
  const altRef = useRef(false);
  const [menu, setMenu] = useState<{ x: number; y: number } | null>(null);
  const [seenBad, setSeenBad] = useState(0);
  // `fav`: el favorito de destino bajo el cursor; `favZone`: la zona de favoritos (soltar ahí lo añade).
  const [drag, setDrag] = useState<{ over?: number; folder?: string; remove?: boolean; fav?: string; favZone?: boolean } | null>(null);
  const [error, setError] = useState<string>();
  const [ask, setAsk] = useState<{ ids: number[] } | null>(null);
  const [recovery, setRecovery] = useState<Session>();
  // Explorador interno abierto (sustituye a la lista): el destino y la carpeta. Al abrir la app, cerrado:
  // se empieza en la lista de Destinos. Con la raíz: el mismo número puede ser otro dispositivo.
  const [explore, setExplore] = useState<{ id: number; root: string; path: string } | null>(null);
  const exploreRef = useRef(explore);
  // En Dispositivos, lo que se suelta no se copia: son carpetas de red que se registran.
  const pageRef = useRef(page);
  pageRef.current = page;
  const [sessions, setSessions] = useState<SavedSession[]>([]);
  // Los ajustes se piden hasta conseguirlos: al arrancar, el servidor puede no estar listo todavía.
  useEffect(() => {
    let alive = true;
    let timer: number | undefined;
    const load = () => api.settings()
      .then(s => { if (alive) { setSettings(s.settings); setRestartRequired(s.restartRequired); } })
      .catch(() => { if (alive) timer = window.setTimeout(load, 1000); });
    void load();
    return () => { alive = false; clearTimeout(timer); };
  }, []);
  // La copia sin terminar de la vez anterior, también hasta conseguir respuesta del servidor. Mientras
  // la haya, se vuelve a preguntar: al reconocer sus discos, el servidor la continúa solo y deja de
  // haberla, y la barra se va (si no, se quedaba con datos viejos y sus botones ya no valían).
  useEffect(() => {
    let alive = true;
    let timer: number | undefined;
    const load = () => api.sessions()
      .then(({ unfinished: r }) => {
        if (!alive) return;
        setRecovery(prev => (r && prev && prev.savedAt === r.savedAt ? prev : r ?? undefined));
        if (r) timer = window.setTimeout(load, 1500);
      })
      .catch(() => { if (alive) timer = window.setTimeout(load, 1000); });
    void load();
    return () => { alive = false; clearTimeout(timer); };
  }, []);
  const loadSessions = useCallback(() => { api.sessions().then(s => setSessions(s.saved)).catch(() => { /* sin servidor aún */ }); }, []);
  useEffect(loadSessions, [loadSessions]);
  const afterRecovery = () => { setRecovery(undefined); loadSessions(); };
  useEffect(() => { onlyNextRef.current = onlyNext; }, [onlyNext]);
  useEffect(() => { modeRef.current = mode; }, [mode]);
  useEffect(() => {
    const keys = (e: KeyboardEvent) => { altRef.current = e.altKey; };
    const reset = () => { altRef.current = false; };
    window.addEventListener('keydown', keys);
    window.addEventListener('keyup', keys);
    window.addEventListener('blur', reset);
    return () => { window.removeEventListener('keydown', keys); window.removeEventListener('keyup', keys); window.removeEventListener('blur', reset); };
  }, []);
  useEffect(() => { localStorage.setItem('view', view); }, [view]);
  useEffect(() => { localStorage.setItem('filter', JSON.stringify(filter)); }, [filter]);
  useEffect(() => { localStorage.setItem('sort', JSON.stringify(sort)); }, [sort]);
  useEffect(() => { localStorage.setItem('manualOrder', JSON.stringify(manual)); }, [manual]);
  useEffect(() => { exploreRef.current = explore; }, [explore]);

  const fail = useCallback((e: unknown) => {
    setError(e instanceof Error ? e.message : String(e));
    setTimeout(() => setError(undefined), 4000);
  }, []);

  const readers = useMemo(() => snapshot?.readers ?? [], [snapshot]);
  // Siempre hay un lector seleccionado (si hay alguno): el elegido o, si no, el primero. Va aparte de los destinos.
  const readerSel = readers.find(r => r.id === pickedReader)?.id ?? readers[0]?.id ?? null;
  // Destinos que además son origen de una lectura: los marca el filtro «Lectores».
  const reading = useMemo(() => new Set(targets.filter(t => readers.some(r => samePath(r.volume, t.root))).map(t => t.id)), [readers, targets]);
  const sorted = useMemo(() => sortTargets(targets, sort, manual), [targets, sort, manual]);
  const visible = sorted.filter(t =>
    matches(t, filter, reading) && (!query || deviceName(t).toLowerCase().includes(query.toLowerCase())));

  // Coloca `ids` antes (o después) del destino `to` en el orden manual.
  const reorder = (ids: number[], to: number, after: boolean) => {
    const keyOf = (id: number) => { const t = targets.find(x => x.id === id); return t ? orderKey(t) : undefined; };
    const target = keyOf(to);
    const moving = ids.map(keyOf).filter((k): k is string => k != null);
    if (target == null || moving.length === 0) return;
    // Los que aún no tienen sitio guardado van al final, como se ven.
    const full = [...manual, ...sorted.map(orderKey).filter(k => !manual.includes(k))];
    setManual(moveInOrder(full, moving, target, after));
  };
  // Alt+↑/↓ y el menú: un paso arriba o abajo, o a un extremo, entre los que se ven.
  const nudge = (ids: number[], where: 'up' | 'down' | 'first' | 'last') => {
    const order = visible.map(t => t.id);
    const at = ids.map(id => order.indexOf(id)).filter(i => i >= 0);
    if (at.length === 0) return;
    const others = order.filter(id => !ids.includes(id));
    if (others.length === 0) return;
    if (where === 'first') reorder(ids, others[0], false);
    else if (where === 'last') reorder(ids, others[others.length - 1], true);
    else if (where === 'up') { const i = Math.min(...at); if (i > 0) reorder(ids, order[i - 1], false); }
    else { const j = Math.max(...at); if (j < order.length - 1) reorder(ids, order[j + 1], true); }
  };
  const nudgeRef = useRef(nudge);
  const sortRef = useRef(sort);
  useEffect(() => { nudgeRef.current = nudge; sortRef.current = sort; });
  const changeSort = (s: DeviceSort) => {
    // La primera vez en manual se parte del orden que se está viendo.
    if (s.key === 'manual' && manual.length === 0) setManual(sortTargets(targets, sort, []).map(orderKey));
    setSort(s);
  };
  const chosen = targets.filter(t => selection.includes(t.id));
  // Si ese destino ya no está (cancelado, o tras reiniciar), se ve la lista.
  const explored = explore ? targets.find(t => t.id === explore.id && t.root === explore.root) : undefined;
  const explorePath = useCallback((path: string) => setExplore(e => (e ? { ...e, path } : e)), []);
  const closeExplorer = useCallback(() => setExplore(null), []);

  // Clic: uno solo. Cmd/Ctrl+clic: añade o quita. Mayús+clic: el rango desde el último.
  const select = (id: number, e: React.MouseEvent | React.KeyboardEvent) => {
    if (e.metaKey || e.ctrlKey) {
      setSelection(s => s.includes(id) ? s.filter(x => x !== id) : [...s, id]);
      setAnchor(id);
    } else if (e.shiftKey && anchor != null) {
      const ids = visible.map(t => t.id);
      const [a, b] = [ids.indexOf(anchor), ids.indexOf(id)].sort((x, y) => x - y);
      setSelection(a < 0 ? [id] : ids.slice(a, b + 1));
    } else {
      setSelection([id]);
      setAnchor(id);
    }
  };

  // Seleccionar arrastrando un rectángulo sobre la lista de destinos.
  const listRef = useRef<HTMLElement>(null);
  const marquee = useMarquee<number>({
    container: listRef,
    selector: '[data-id]',
    keyOf: el => Number(el.getAttribute('data-id')),
    current: () => selectionRef.current,
    onSelect: ids => setSelection(prev => (prev.length === ids.length && prev.every((x, i) => x === ids[i]) ? prev : ids)),
  });

  // Orden manual: con Alt (⌥) pulsada, arrastrar un destino lo coloca (con los seleccionados, si es uno de ellos).
  // Sin Alt, arrastrar es el rectángulo de selección de siempre. Ctrl no vale: ⌘/Ctrl+clic suma a la
  // selección, y en macOS Ctrl+clic es el clic derecho.
  const startReorder = (e: React.MouseEvent) => {
    const list = listRef.current;
    if (sort.key !== 'manual' || !list || e.button !== 0 || !e.altKey || e.metaKey || e.ctrlKey || e.shiftKey) return false;
    const target = e.target as Element;
    if (target.closest('input, textarea, select, button, a, [role="menu"], .menu')) return false;
    const row = target.closest('[data-id]');
    if (!row || !list.contains(row)) return false;
    const id = Number(row.getAttribute('data-id'));
    const ids = selectionRef.current.includes(id) ? selectionRef.current : [id];
    const start = { x: e.clientX, y: e.clientY };
    let dragging = false;
    let mark: Element | null = null;
    let after = false;
    const unmark = () => { mark?.removeAttribute('data-insert'); mark = null; };
    const onMove = (m: MouseEvent) => {
      if (!dragging) {
        if (Math.hypot(m.clientX - start.x, m.clientY - start.y) < 5) return;
        dragging = true;
        list.classList.add('reordering');
        ids.forEach(i => list.querySelector(`[data-id="${i}"]`)?.setAttribute('data-moving', ''));
      }
      // Cerca del borde, la lista se desplaza sola.
      const frame = list.getBoundingClientRect();
      if (m.clientY < frame.top + 28) list.scrollTop -= 10;
      else if (m.clientY > frame.bottom - 28) list.scrollTop += 10;
      const over = document.elementFromPoint(m.clientX, m.clientY)?.closest('[data-id]');
      if (!over || !list.contains(over)) return;
      const r = over.getBoundingClientRect();
      after = m.clientY > r.top + r.height / 2;
      if (mark !== over) unmark();
      mark = over;
      over.setAttribute('data-insert', after ? 'after' : 'before');
    };
    const onUp = () => {
      window.removeEventListener('mousemove', onMove);
      const to = mark ? Number(mark.getAttribute('data-id')) : undefined;
      unmark();
      list.classList.remove('reordering');
      list.querySelectorAll('[data-moving]').forEach(x => x.removeAttribute('data-moving'));
      if (!dragging) return;
      // El clic que sigue al soltar no es una selección.
      window.addEventListener('click', ev => ev.stopPropagation(), { capture: true, once: true });
      if (to != null) reorder(ids, to, after);
    };
    window.addEventListener('mousemove', onMove);
    window.addEventListener('mouseup', onUp, { once: true });
    return true;
  };

  const visibleRef = useRef(visible);
  const targetsRef = useRef(targets);
  const selectionRef = useRef(selection);
  useEffect(() => { visibleRef.current = visible; targetsRef.current = targets; selectionRef.current = selection; });
  // Cómo quita el origen «Mover» (Configuración › General); la tirada lo lee al soltar.
  const moveRemovalRef = useRef<MoveRemoval>('recycle');
  moveRemovalRef.current = settings?.general.moveRemoval ?? 'recycle';

  // Inicio: desde cualquier otra página vuelve a Destinos. En Destinos no hace nada, así
  // el explorador y las listas siguen usando Inicio para ir al principio.
  useEffect(() => {
    if (page === 'targets') return;
    const onKey = (e: KeyboardEvent) => {
      if (e.key !== 'Home' || e.metaKey || e.ctrlKey || e.altKey || e.shiftKey) return;
      const el = e.target as HTMLElement;
      if (['INPUT', 'TEXTAREA', 'SELECT'].includes(el.tagName) || el.isContentEditable) return;
      e.preventDefault();
      setSelection([]); setPage('targets');
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [page]);

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      // En un campo de texto, las teclas son del campo (también Ctrl+A y Escape).
      const el = e.target as HTMLElement;
      if (['INPUT', 'TEXTAREA', 'SELECT'].includes(el.tagName) || el.isContentEditable) return;
      if (exploreRef.current && targetsRef.current.some(t => t.id === exploreRef.current?.id)) return;   // el explorador tiene su propio teclado
      if (e.key === 'Escape') { setSelection([]); setMenu(null); setFavMenu(null); setRecentMenu(null); }
      if (e.altKey && (e.key === 'ArrowUp' || e.key === 'ArrowDown') && sortRef.current.key === 'manual' && selectionRef.current.length > 0) {
        e.preventDefault();
        nudgeRef.current(selectionRef.current, e.key === 'ArrowUp' ? 'up' : 'down');
      }
      if ((e.metaKey || e.ctrlKey) && e.key.toLowerCase() === 'a') { e.preventDefault(); setSelection(visibleRef.current.map(t => t.id)); }
    };
    const close = () => { setMenu(null); setFavMenu(null); setRecentMenu(null); };
    window.addEventListener('keydown', onKey);
    window.addEventListener('click', close);
    return () => { window.removeEventListener('keydown', onKey); window.removeEventListener('click', close); };
  }, []);

  // A qué destinos va una tirada: los seleccionados o, sin selección, el que está debajo. Nunca a todos
  // sin pedirlo: sin selección y fuera de un destino, no se tira nada.
  const dropTargets = (over: number | undefined, sel: number[]) =>
    sel.length > 0 ? sel : over == null ? undefined : [over];
  const noTargets = () => new Error('Selecciona los destinos o suelta encima de uno: sin selección no se tira a todos.');

  useEffect(() => {
    if (!('__TAURI_INTERNALS__' in window)) return;
    let unlisten: (() => void) | undefined;
    let cancelled = false;
    // Dónde está el cursor en la página. Tauri lo da en píxeles físicos en Windows, pero en macOS (wry)
    // ya viene en puntos: dividir ahí por la escala lo dejaba a la mitad y no acertaba con la fila.
    const ratio = isWindows ? window.devicePixelRatio || 1 : 1;
    const elementAt = (x: number, y: number) => document.elementFromPoint(x / ratio, y / ratio);
    const itemAt = (x: number, y: number) => {
      const id = elementAt(x, y)?.closest('[data-id]')?.getAttribute('data-id');
      return id ? Number(id) : undefined;
    };
    // En la barra lateral: un favorito de destino (soltar copia ahí) o la zona de favoritos (soltar los añade).
    const favAt = (x: number, y: number) => elementAt(x, y)?.closest('[data-fav]')?.getAttribute('data-fav') ?? undefined;
    const favZoneAt = (x: number, y: number) => !!elementAt(x, y)?.closest('[data-fav-zone]');
    // En el explorador, la carpeta de la lista que está debajo del cursor (como en el Finder).
    const folderAt = (x: number, y: number) =>
      elementAt(x, y)?.closest('[data-folder]')?.getAttribute('data-folder') ?? undefined;
    // Las teclas pulsadas, preguntadas al sistema: al arrastrar desde fuera la página no las recibe.
    // Durante el arrastre se pregunta como mucho cada 150 ms (para pintar «quitar» en rojo).
    // El botón derecho se anota mientras se arrastra: al soltar ya está suelto y no se puede preguntar.
    let lastAsk = 0;
    let removing = false;
    let rightDrag = false;
    const askKeys = (now: boolean) => {
      if (!now && performance.now() - lastAsk < 150) return;
      lastAsk = performance.now();
      void modifiersNow().then(k => {
        removing = removeKey(k);
        if (k.right) rightDrag = true;
        setDrag(d => (d && !!d.remove !== removing ? { ...d, remove: removing } : d));
      });
    };
    // Hace una tirada: `at`, lo que había bajo el cursor al soltar; `m` y `only`, cómo (la próxima
    // tirada, o lo elegido en la ventanita del botón derecho). Los dos valen para una sola tirada.
    const drop = (paths: string[], keys: Keys, at: { over?: number; folder?: string }, m: DropMode, only: boolean, remove = false) => {
      const done = () => {
        if (modeRef.current !== 'copy') setMode('copy');
        if (onlyNextRef.current) setOnlyNext(false);
      };
      const into = exploreRef.current;
      const inExplorer = !!into && targetsRef.current.some(t => t.id === into.id && t.root === into.root);
      // ⌘/Ctrl al soltar (o «Quitar lo tirado» en el menú del botón derecho): quitar del dispositivo lo que se tira (solo lo que es el mismo fichero), siempre confirmado.
      const taking = remove || m === 'remove' || removeKey(keys);
      const ids = inExplorer ? [into!.id] : dropTargets(at.over, selectionRef.current);
      if (!ids) { fail(noTargets()); return; }
      // En el explorador: dentro de la carpeta de la lista que estaba debajo o, si no, de la abierta.
      const what: Drop = { paths, targets: ids, onlyFiles: only, ...(inExplorer ? { into: at.folder ?? into!.path } : {}) };
      if (taking) api.removePreview(what).then(plans => setRemoveAsk({ drop: what, plans })).catch(fail);
      else if (m === 'copy') api.copy(what).catch(fail);
      // Mover: el origen se quita (papelera o borrado, según Configuración) cuando todos los destinos lo tienen completo.
      else if (m === 'move') api.copy({ ...what, move: moveRemovalRef.current }).catch(fail);
      else askSync({ ...what, mode: m }, fail, setSyncAsk);
      done();
    };
    import('@tauri-apps/api/webview').then(async ({ getCurrentWebview }) => {
      const off = await getCurrentWebview().onDragDropEvent(async event => {
        const p = event.payload;
        // Sobre la barra lateral manda la barra, en cualquier página.
        if (p.type === 'enter' || p.type === 'over') {
          const fav = favAt(p.position.x, p.position.y);
          const favZone = !fav && favZoneAt(p.position.x, p.position.y);
          if (fav || favZone) { setDrag(d => (d && d.fav === fav && !!d.favZone === favZone ? d : { fav, favZone })); return; }
        }
        if (p.type === 'drop') {
          const fav = favAt(p.position.x, p.position.y);
          if (fav) { setDrag(null); api.copyFavorite(fav, { paths: p.paths }).then(reloadFavorites).catch(fail); return; }
          if (favZoneAt(p.position.x, p.position.y)) {
            setDrag(null);
            api.addFavorite({ paths: p.paths }).then(reloadFavorites).catch(fail);
            return;
          }
        }
        if (pageRef.current === 'settings') {
          window.dispatchEvent(new CustomEvent(p.type === 'drop' ? 'xpress:share-drop' : 'xpress:share-drag',
            { detail: p.type === 'drop' ? p.paths : p.type !== 'leave' }));
          return;
        }
        if (p.type === 'enter' || p.type === 'over') {
          const over = itemAt(p.position.x, p.position.y);
          const folder = exploreRef.current ? folderAt(p.position.x, p.position.y) : undefined;
          setDrag(d => (d && d.over === over && d.folder === folder ? d : { over, folder, remove: removing }));
          askKeys(p.type === 'enter');
        }
        else if (p.type === 'leave') { setDrag(null); removing = false; rightDrag = false; }
        else if (p.type === 'drop') {
          setDrag(null);
          removing = false;
          const keys = await modifiersNow();
          const right = keys.right || rightDrag;
          rightDrag = false;
          // Lo que hay bajo el cursor se mira ya: la ventanita de después lo taparía.
          const at = { over: itemAt(p.position.x, p.position.y), folder: exploreRef.current ? folderAt(p.position.x, p.position.y) : undefined };
          // Con el botón derecho (sin la tecla de quitar), se elige qué hacer con esta tirada antes de hacerlo.
          if (right && !removeKey(keys)) {
            setDropAsk({
              x: p.position.x / ratio, y: p.position.y / ratio, count: p.paths.length,
              mode: modeRef.current, only: onlyNextRef.current,
              run: (mode, only, remove) => drop(p.paths, keys, at, mode, only, remove),
            });
            return;
          }
          drop(p.paths, keys, at, modeRef.current, onlyNextRef.current || keys.alt || altRef.current);
        }
      });
      if (cancelled) off(); else unlisten = off;
    });
    return () => { cancelled = true; unlisten?.(); };
  }, [fail, reloadFavorites]);

  const run = (ids: number[], action: Action) =>
    Promise.all(ids.map(id => {
      const priority = targets.find(t => t.id === id)?.priority ?? 0;
      return action === 'priority' ? api.setPriority(id, priority + 1)
        : action === 'priorityDown' ? api.setPriority(id, priority - 1)
        : action === 'unpriority' ? api.setPriority(id, 0)
        : api.targetAction(id, action);
    })).catch(fail);

  const act = (ids: number[], action: Action) => {
    setMenu(null);
    if (action === 'cancel') { setAsk({ ids }); return; }   // cancelar se confirma antes
    void run(ids, action);
  };

  const saveSettings = (change: SettingsChange) => {
    if (settings) setSettings(merged(settings, change));   // se ve al instante
    api.saveSettings(change).then(s => { setSettings(s.settings); setRestartRequired(s.restartRequired); }).catch(fail);
  };

  const dropIds = drag ? dropTargets(drag.over, selection) : undefined;
  const dropFolder = drag?.folder ?? explore?.path;
  const dropLabel = !drag ? '' : explored ? `Soltar: en ${dropFolder ? dropFolder.split(/[\\/]/).pop() : deviceName(explored)}`
    : dropIds == null ? 'Selecciona destinos o suelta encima de uno'
    : dropIds.length === 1 ? `Soltar: solo a ${(n => n ? deviceName(n) : '')(targets.find(t => t.id === dropIds[0]))}`
    : `Soltar: a los ${dropIds.length} seleccionados`;
  const dropFavorite = drag?.fav ? favorites?.find(f => f.id === drag.fav) : undefined;
  const dropText = dropFavorite ? `Soltar: copiar a ${dropFavorite.name}`
    : drag?.favZone ? 'Soltar: añadir a favoritos'
    : onlyNext ? `${dropLabel} · solo ficheros` : dropLabel;
  const badCount = feed.filter(f => f.level === 'bad').length;
  const newBad = page === 'log' ? 0 : Math.max(0, badCount - seenBad);
  const goTo = (p: Page) => { if (p === 'targets') { setSelection([]); } setPage(p); if (p === 'log') { setSeenBad(badCount); loadSessions(); } };
  const allPaused = chosen.length > 0 && chosen.every(t => t.isPaused);
  const paused = snapshot?.isPaused ?? false;
  const maxPriority = 5;
  // Los botones del pie actúan sobre lo seleccionado; dentro del explorador, sobre ese dispositivo.
  const footSelection = page === 'targets' && explored ? [explored.id] : selection;
  const footChosen = targets.filter(t => footSelection.includes(t.id));
  const canRaise = footChosen.some(t => t.priority < maxPriority);
  const scope = footChosen.length === 0 ? 'todo' : footChosen.length === 1 ? deviceName(footChosen[0]) : `${footChosen.length} seleccionados`;

  const openTarget = (id: number) => { const t = targets.find(x => x.id === id); if (t) api.open(t.root).catch(fail); };
  const viewProps: ViewProps = {
    targets: visible, selection, dropIds,
    structureFor: t => {
      if (!settings) return undefined;
      const c = groupOf(t.kind);
      const s = structureOf(settings.structure[c.key]);
      return { icon: s.icon, label: s.label, category: c.label };
    },
    onSelect: select,
    onExplore: id => {
      const t = targets.find(x => x.id === id);
      if (t) { setMenu(null); setExplore({ id, root: t.root, path: '' }); }
    },
    onReveal: id => openTarget(id),
    onMenu: (id, e) => {
      e.preventDefault();
      e.stopPropagation();
      if (!selection.includes(id)) { setSelection([id]); setAnchor(id); }
      setMenu({ x: Math.min(e.clientX, window.innerWidth - 190), y: Math.max(4, Math.min(e.clientY, window.innerHeight - 340)) });
    },
  };

  // Clic en un favorito: de origen, la ventanita para elegir destinos; de destino, abrirlo en el explorador.
  const openFavorite = (f: Favorite) => {
    if (!isPlace(f)) {
      if (!f.isAvailable) { fail(new Error(`Ya no existe: ${f.missing.join(', ')}`)); return; }
      setCopySheet(favoriteSource(f));
      return;
    }
    const t = f.target != null ? targets.find(x => x.id === f.target) : undefined;
    if (!t) { fail(new Error(`${f.name} no está conectado.`)); return; }
    setPage('targets');
    setExplore({ id: t.id, root: t.root, path: f.folder ?? '' });
  };
  const nameOfTarget = (id: number) => { const t = targets.find(x => x.id === id); return t ? deviceName(t) : `#${id}`; };
  /** Lo que no se pudo de algo que se hizo por detrás. */
  const told = (done?: OperationOutcome) => {
    if (done?.failed.length) fail(new Error(done.failed.length === 1 ? `${done.failed[0].path}: ${done.failed[0].reason}` : `${done.failed.length} sin quitar: ${done.failed[0].reason}`));
  };
  const addFavorite = (body: Parameters<typeof api.addFavorite>[0]) => api.addFavorite(body).then(reloadFavorites).catch(fail);
  // Repetir una reciente: las mismas rutas a los mismos dispositivos que sigan conectados, como se tiró.
  const repeatRecent = (r: Recent) => {
    if (r.targets.length === 0) { fail(new Error('Ninguno de sus destinos está conectado.')); return; }
    const { paths, onlyFiles, mode, structure, customFolder, into } = r.drop;
    const drop: Drop = { paths, targets: r.targets, onlyFiles, mode, structure, customFolder, into };
    if (mode === 'copy') api.copy(drop).then(reloadFavorites).catch(fail);
    else askSync(drop, fail, setSyncAsk, reloadFavorites);
  };

  return (
    <div className="window">
      <Sidebar page={page} goTo={goTo} online={online} newBad={newBad}
        favorites={favorites ?? []} recents={recents ?? []}
        onFavorite={openFavorite}
        onFavoriteMenu={(favorite, x, y) => setFavMenu({ favorite, x: Math.min(x, window.innerWidth - 220), y: Math.min(y, window.innerHeight - 160) })}
        onRecent={(recent, x, y) => setRecentMenu({ recent, x: Math.min(x, window.innerWidth - 240), y: Math.min(y, window.innerHeight - 160) })}
        dropFav={drag?.fav ?? null} dropZone={!!drag} />

      <div className={`main${drag?.remove || (drag && mode === 'remove') ? ' removing' : ''}`}>
        {(drag?.remove || (drag && mode === 'remove')) && <div className="removehint"><Icon name="trash" size={13} />Soltar para quitarlo de la lista y del dispositivo (lo que es el mismo fichero)</div>}
        <div className="rslot">{recovery && <RecoveryBar recovery={recovery} onDone={afterRecovery} fail={fail} />}</div>
        {page === 'targets' && explore && explored && (
          <ExplorerView target={explored} path={explore.path} onPath={explorePath} onBack={closeExplorer} fail={fail} dropping={!!drag} dropFolder={drag?.folder}
            onFavorite={f => void addFavorite('paths' in f ? f : { device: explored.device?.id, folder: f.folder })}
            canDelete={explored.device?.canDelete ?? true}
            device={<DetailedList {...viewProps} targets={[explored]} dropIds={undefined} onExplore={closeExplorer} />} />
        )}
        {page === 'targets' && !(explore && explored) && <>
          <header className="counters">
            <FilterSelect targets={targets} readers={readers.length} reading={reading} value={filter} onChange={setFilter} />
            <SortSelect value={sort} onChange={changeSort} />
            {/* Abierta, la búsqueda ocupa todo el hueco hasta el filtro. */}
            {!(searching || query) && <span className="grow" />}
            {searching || query
              ? <div className="search open"><Icon name="search" size={13} />
                  <input autoCorrect="off" autoCapitalize="off" autoComplete="off" spellCheck={false} autoFocus placeholder="Buscar" value={query} onChange={e => setQuery(e.target.value)}
                    onBlur={() => setSearching(false)} onKeyDown={e => e.key === 'Escape' && (setQuery(''), setSearching(false))} aria-label="Buscar destino" />
                  {query && <button className="clear" aria-label="Borrar la búsqueda" data-tip="Borrar la búsqueda" onMouseDown={e => e.preventDefault()}
                    onClick={() => { setQuery(''); setSearching(false); }}><Icon name="x" size={13} /></button>}</div>
              : <button className="ib" data-tip="Buscar" aria-label="Buscar" onClick={() => setSearching(true)}><Icon name="search" size={15} /></button>}
            <ModeButton value={mode} onChange={setMode} />
            <button className={`ib only${onlyNext ? ' on' : ''}`} aria-pressed={onlyNext} aria-label="Solo ficheros en la próxima tirada"
              data-tip={onlyNext ? 'La próxima tirada irá suelta (solo ficheros)' : `Solo ficheros en la próxima tirada\n(también con ${altName} pulsada al soltar)\n${removeName} al soltar: quitar del dispositivo lo tirado`}
              data-tip-end="" onClick={() => setOnlyNext(o => !o)}><Icon name="file" size={15} /></button>
            <ViewButton value={view} onChange={setView} />
          </header>

          <main className="list" ref={listRef} onMouseDown={e => { if (!startReorder(e)) marquee.onMouseDown(e); }} onClick={e => e.target === e.currentTarget && setSelection([])}>
            <Marquee box={marquee.box} />
            {(isEmptyFilter(filter) || filter.readers) && <ReaderList readers={readers} targets={targets} devices={devices} selected={readerSel} onSelect={setReaderSel} fail={fail} />}
            {(isEmptyFilter(filter) || filter.readers) && readers.length > 0 && visible.length > 0 && (
              <div className="lhead"><Icon name="devices" size={12} />Destinos<span>{visible.length}</span></div>
            )}
            {view === 'detailed' && <DetailedList {...viewProps} />}
            {view === 'compact' && <CompactList {...viewProps} />}
            {targets.length > 0 && visible.length === 0 && !query && (
              <div className="blank"><Icon name="filter" size={22} />
                <b>Ningún destino con este filtro</b>
                <button className="link" style={{ pointerEvents: 'auto' }} onClick={() => setFilter(noFilter)}>Quitar filtro</button>
              </div>
            )}
            {targets.length === 0 && (
              <div className="blank"><Icon name="drag" size={22} />
                <b>Conecta una memoria o un disco</b>
                <span>Aparece aquí solo. Después arrastra ficheros o carpetas desde el Finder.</span>
              </div>
            )}
          </main>
        </>}
        {page === 'today' && <TodayView />}
        {page === 'log' && <main className="list"><LogView feed={feed} sessions={sessions} onSessionsChange={loadSessions} fail={fail} /></main>}
        {page === 'config' && <main className="list"><ConfigView settings={settings} restartRequired={restartRequired} onSave={saveSettings} snapshot={snapshot} /></main>}
        {page === 'settings' && <main className="list"><SettingsView devices={devices} fail={fail} /></main>}
        {page === 'clients' && <main className="list"><ClientPageView fail={fail} /></main>}

        <footer className="actions">
          <div className="meters">
            <MachineMeter snapshot={snapshot} />
            <CopyMeter snapshot={snapshot} auto={settings?.memory.preset === 'advanced' && settings.memory.sharedRam == null} />
          </div>
          <div className="arow">
            {/* Los mismos iconos siempre: con selección actúan solo sobre ella; sin selección, pausar y continuar van a todos. */}
            {/* Pausa general: un solo botón, cambia de icono. Pausar solo lo seleccionado va en el clic derecho. */}
            <button className={`ib${paused ? ' paused' : ''}`} aria-pressed={paused} aria-label={paused ? 'Continuar todo' : 'Pausar todo'}
              data-tip={paused ? 'Continuar todo\n(los pausados a mano siguen en pausa)' : 'Pausar todo el trabajo'} data-tip-up=""
              onClick={() => { (paused ? api.resume() : api.pause()).catch(fail); }}><Icon name={paused ? 'play' : 'pause'} size={15} /></button>
            <button className="ib" disabled={!canRaise} data-tip={!footChosen.length ? 'Subir prioridad (selecciona antes)' : !canRaise ? `Prioridad al máximo (${maxPriority})` : `Subir prioridad: ${scope}\nSu lector lo atiende antes (clic derecho para bajarla o quitarla)`} data-tip-up=""
              aria-label="Subir prioridad" onClick={() => act(footChosen.filter(t => t.priority < maxPriority).map(t => t.id), 'priority')}><Icon name="up" size={15} /></button>
            <button className="ib danger" disabled={!footChosen.length} data-tip={footChosen.length ? `Cancelar lo pendiente: ${scope}` : 'Cancelar (selecciona antes)'} data-tip-up=""
              aria-label="Cancelar" onClick={() => act(footSelection, 'cancel')}><Icon name="x" size={15} /></button>
            <CloneButton targets={targets} selection={footSelection} open={cloneOpen} onOpen={setCloneOpen}
              onClone={from => api.clone(from, footSelection).catch(fail)} />
            <span className="asep" />
            <ReaderButtons reader={readers.find(r => r.id === readerSel)} devices={devices} fail={fail} />
            <span className="grow" />
            <StructureButtons settings={settings} onChange={(key, mode) => saveSettings({ structure: { [key]: mode } })} />
          </div>
        </footer>
      </div>

      {menu && chosen.length > 0 && (
        <div className="menu" style={{ left: menu.x, top: menu.y }} role="menu" onClick={e => e.stopPropagation()}>
          <button role="menuitem" onClick={() => act(selection, allPaused ? 'resume' : 'pause')}><Icon name={allPaused ? 'play' : 'pause'} size={13} />{allPaused ? 'Continuar' : 'Pausar'}</button>
          {chosen.some(t => t.priority < maxPriority) && <button role="menuitem" onClick={() => act(chosen.filter(t => t.priority < maxPriority).map(t => t.id), 'priority')}><Icon name="up" size={13} />Subir prioridad</button>}
          {chosen.some(t => t.priority > 0) && <>
            <button role="menuitem" onClick={() => act(chosen.filter(t => t.priority > 0).map(t => t.id), 'priorityDown')}><Icon name="down" size={13} />Bajar prioridad</button>
            <button role="menuitem" onClick={() => act(chosen.filter(t => t.priority > 0).map(t => t.id), 'unpriority')}><Icon name="x" size={13} />Quitar prioridad</button>
          </>}
          {sort.key === 'manual' && visible.length > chosen.length && <>
            <button role="menuitem" onClick={() => { nudge(selection, 'first'); setMenu(null); }}><Icon name="up" size={13} />Mover al principio</button>
            <button role="menuitem" onClick={() => { nudge(selection, 'last'); setMenu(null); }}><Icon name="down" size={13} />Mover al final</button>
          </>}
          {chosen.length === 1 && <button role="menuitem"
            onClick={() => { openTarget(chosen[0].id); setMenu(null); }}><Icon name="folder" size={13} />Abrir carpeta</button>}
          {chosen.length === 1 && chosen[0].device && <button role="menuitem" data-tip="Para soltarle cosas desde la barra lateral"
            onClick={() => { void addFavorite({ device: chosen[0].device!.id }); setMenu(null); }}><Icon name="star" size={13} />Añadir a favoritos</button>}
          {chosen.length === 1 && chosen[0].device && <button role="menuitem" onClick={() => { setAliasFor(chosen[0].device!); setMenu(null); }}>
            <Icon name="edit" size={13} />{chosen[0].alias ? 'Cambiar alias…' : 'Poner alias…'}</button>}
          {chosen.length === 1 && chosen[0].device && <><hr /><KindMenuItems device={chosen[0].device} onDone={() => setMenu(null)} fail={fail} /></>}
          <button role="menuitem"
            onClick={() => { setMenu(null); setCloneOpen(true); }}><Icon name="clone" size={13} />Clonar lista desde…</button>
          {chosen.some(t => t.files.failed > 0) && <button role="menuitem" onClick={() => act(chosen.filter(t => t.files.failed > 0).map(t => t.id), 'retry')}><Icon name="retry" size={13} />Copiar ficheros con errores</button>}
          {chosen.length === 1 && <button role="menuitem" data-tip="Lo copiado antes deja de contar (los ficheros siguen en el dispositivo)"
            onClick={() => { setNewSessionFor({ id: chosen[0].id, name: deviceName(chosen[0]) }); setMenu(null); }}><Icon name="retry" size={13} />Empezar sesión nueva</button>}
          <hr />
          <button role="menuitem" className="danger" onClick={() => act(selection, 'cancel')}><Icon name="x" size={13} />Cancelar{chosen.length > 1 ? ` (${chosen.length})` : ''}</button>
        </div>
      )}

      {newSessionFor && (
        <Confirm text={`¿Empezar una sesión nueva en ${newSessionFor.name}?`}
          detail="Lo copiado en la sesión anterior deja de contar en sus contadores y estadísticas. Los ficheros siguen en el dispositivo."
          yes="Empezar sesión nueva"
          onYes={() => { api.targetAction(newSessionFor.id, 'new-session').catch(fail); setNewSessionFor(null); }}
          onNo={() => setNewSessionFor(null)} />
      )}

      {aliasFor && <AliasDialog device={aliasFor} onDone={() => setAliasFor(null)} fail={fail} />}

      {copySheet && <CopySheet source={copySheet} targets={targets} selection={selection}
        onDone={() => { setCopySheet(null); reloadFavorites(); }} fail={fail} />}
      {renaming && <RenameFavorite favorite={renaming} onDone={() => { setRenaming(null); reloadFavorites(); }} fail={fail} />}
      {favMenu && (
        <div className="menu" style={{ left: favMenu.x, top: favMenu.y }} role="menu" onClick={e => e.stopPropagation()} onMouseLeave={() => undefined}>
          <div className="menu-title">{favMenu.favorite.name}</div>
          {!isPlace(favMenu.favorite)
            ? <button role="menuitem" disabled={!favMenu.favorite.isAvailable} onClick={() => { setFavMenu(null); openFavorite(favMenu.favorite); }}><Icon name="modeCopy" size={13} />Copiar a…</button>
            : <button role="menuitem" disabled={!favMenu.favorite.isAvailable} onClick={() => { setFavMenu(null); openFavorite(favMenu.favorite); }}><Icon name="folder" size={13} />Abrir</button>}
          {(favorites?.length ?? 0) > 1 && <>
            <button role="menuitem" onClick={() => { const f = favMenu.favorite; setFavMenu(null); api.updateFavorite(f.id, { index: 0 }).then(reloadFavorites).catch(fail); }}><Icon name="up" size={13} />Mover arriba del todo</button>
            <button role="menuitem" onClick={() => { const f = favMenu.favorite; setFavMenu(null); api.updateFavorite(f.id, { index: 9999 }).then(reloadFavorites).catch(fail); }}><Icon name="down" size={13} />Mover abajo del todo</button>
          </>}
          <button role="menuitem" onClick={() => { setRenaming(favMenu.favorite); setFavMenu(null); }}><Icon name="edit" size={13} />Renombrar…</button>
          <hr />
          <button role="menuitem" className="danger" onClick={() => { const f = favMenu.favorite; setFavMenu(null); api.deleteFavorite(f.id).then(reloadFavorites).catch(fail); }}><Icon name="x" size={13} />Quitar de favoritos</button>
        </div>
      )}
      {recentMenu && (() => {
        const r = recentMenu.recent;
        const { paths, onlyFiles } = r.drop;
        const to = r.targets.length;
        const close = () => setRecentMenu(null);
        return (
          <div className="menu" style={{ left: recentMenu.x, top: recentMenu.y }} role="menu" onClick={e => e.stopPropagation()}>
            <div className="menu-title">{recentName(r)} {recentLine(r)}</div>
            <div className="menu-note">
              {paths.slice(0, 3).map(path => <span key={path}>{path}</span>)}
              {paths.length > 3 && <span>y {paths.length - 3} más</span>}
              {recentProblem(r) && <span className="warn">{recentProblem(r)}</span>}
            </div>
            <button role="menuitem" disabled={r.drop.moved || !r.isAvailable || to === 0}
              onClick={() => { close(); repeatRecent(r); }}><Icon name="retry" size={13} />Repetir{to > 0 && to < r.drop.targets.length ? ` (${to} de ${r.drop.targets.length} conectados)` : ''}</button>
            {selection.length > 0 && <button role="menuitem" disabled={!r.isAvailable}
              onClick={() => { close(); api.copy({ paths, targets: selection, onlyFiles }).then(reloadFavorites).catch(fail); }}>
              <Icon name="modeCopy" size={13} />Copiar a {selection.length === 1 ? (n => n ? deviceName(n) : 'el seleccionado')(targets.find(t => t.id === selection[0])) : `los ${selection.length} seleccionados`}</button>}
            <button role="menuitem" disabled={!r.isAvailable}
              onClick={() => { close(); setCopySheet(recentSource(r)); }}><Icon name="modeCopy" size={13} />Copiar a…</button>
            <button role="menuitem" disabled={!r.isAvailable} onClick={() => { close(); void addFavorite({ paths }); }}><Icon name="folderStar" size={13} />Guardar como favorito</button>
            <hr />
            <button role="menuitem" onClick={() => { close(); api.deleteRecent(r.drop.id).then(reloadFavorites).catch(fail); }}><Icon name="x" size={13} />Quitar de Recientes</button>
          </div>
        );
      })()}

      {drag && (
        <div className="overlay">
          <div><Icon name="drag" size={15} />{dropText}</div>
        </div>
      )}
      {error && <div className="banner" role="alert">{error}</div>}
      {removeAsk && (() => {
        const plans = removeAsk.plans;
        const total = plans.filter(x => !x.refused).reduce((n, x) => n + x.files + x.inWork, 0);
        const lines = plans.map(x => x.refused
          ? `${nameOfTarget(x.target)}: no se toca. ${x.refused}`
          : [`${nameOfTarget(x.target)}: se quitan ${x.files} fichero${x.files === 1 ? '' : 's'} (${formatBytes(x.bytes)})`,
            x.inWork > 0 ? `${x.inWork} sale${x.inWork === 1 ? '' : 'n'} de la lista de trabajo` : '',
            x.different.length > 0 ? `${x.different.length} distinto${x.different.length === 1 ? '' : 's'} se deja${x.different.length === 1 ? '' : 'n'}` : '',
            x.missing > 0 ? `${x.missing} no está${x.missing === 1 ? '' : 'n'}` : ''].filter(Boolean).join(', '));
        const different = plans.flatMap(x => x.different.map(d => `${nameOfTarget(x.target)}: ${d}`));
        const done = () => setRemoveAsk(null);
        return total === 0 ? (
          <Confirm info text="No hay nada que quitar" yes="Entendido"
            detail={`${lines.join('\n')}\nSolo se quita un fichero si es el mismo que se tira (mismo tamaño y fecha).`}
            list={different.length > 0 ? different : undefined} onYes={done} onNo={done} />
        ) : (
          <Confirm
            text={`¿Quitar lo tirado de la lista y del dispositivo? (${total} fichero${total === 1 ? '' : 's'})`}
            detail={`${lines.join('\n')}\nDe la lista sale todo lo tirado, se esté copiando o no. Del dispositivo, solo lo que es el mismo fichero que se tira; lo distinto se deja. Las carpetas que se queden vacías, también se quitan. No se puede deshacer.`}
            list={different.length > 0 ? different : undefined}
            yes="Quitar"
            onYes={() => { api.remove(removeAsk.drop).then(told).catch(fail); done(); }}
            onNo={done} />
        );
      })()}

      {dropAsk && <DropChoice ask={dropAsk} onClose={closeDropAsk} />}
      {syncAsk && (() => {
        const verb = { copy: 'Copiar', differences: 'Eliminar diferencias', mirror: 'Espejo', sync: 'Sincronizar' }[syncAsk.mode];
        const lines = syncAsk.plans.map(x => x.refused
          ? `${nameOfTarget(x.target)}: no se toca. ${x.reason ?? ''}`
          : [`${nameOfTarget(x.target)}: se borrarán ${x.delete.length} fichero${x.delete.length === 1 ? '' : 's'} (${formatBytes(bytes(x.delete))})`,
            x.move.length > 0 ? `se moverán ${x.move.length}` : '',
            syncAsk.mode !== 'differences' ? `se copiarán ${x.copy.length} (${formatBytes(bytes(x.copy))})` : ''].filter(Boolean).join(', '));
        const go = syncAsk.plans.some(x => !x.refused);
        const done = () => setSyncAsk(null);
        return (
          <Confirm
            text={`${verb}: ¿borrar lo que no está en lo tirado?`}
            detail={`${lines.join('\n')}\nSolo dentro de la carpeta de lo tirado. Borrar no se puede deshacer.`}
            yes={go ? 'Hacer' : 'Entendido'}
            onYes={() => { if (go) api.copy(syncAsk.drop).catch(fail); done(); }}
            onNo={done} />
        );
      })()}

      {ask && (() => {
        const names = targets.filter(t => ask.ids.includes(t.id)).map(deviceName);
        return (
          <Confirm
            text={ask.ids.length === 1 ? `¿Cancelar lo pendiente de ${names[0] ?? 'este destino'}?` : `¿Cancelar lo pendiente de ${ask.ids.length} destinos?`}
            detail={`Lo que ya se copió se queda en el dispositivo; lo que falta no se copiará.${ask.ids.length > 1 ? ` (${names.join(', ')})` : ''}`}
            yes="Cancelar la copia"
            onYes={() => { void run(ask.ids, 'cancel'); setAsk(null); }}
            onNo={() => setAsk(null)} />
        );
      })()}
      <Tooltip />
    </div>
  );
}

const bytes = (files: { length: number }[]) => files.reduce((n, f) => n + f.length, 0);

/** Los modos que borran se confirman con lo que se hará; si no hay nada que borrar, van directos. */
function askSync(drop: Drop, fail: (e: unknown) => void, ask: (x: { drop: Drop; mode: CopyMode; plans: SyncPreview[] }) => void, then?: () => void) {
  api.copyPreview(drop).then(plans => {
    if (plans.some(x => x.delete.length > 0 || x.refused)) ask({ drop, mode: drop.mode ?? 'copy', plans });
    else return api.copy(drop).then(then);
  }).catch(fail);
}

/** Cuánta de la RAM reservada para la copia está en uso. */
function Meter({ label, used, color, tip }: { label: string; used: number; color: string; tip: string }) {
  return (
    <div className="overall" data-tip={tip} data-tip-up="" role="meter" aria-label={label}
      aria-valuemin={0} aria-valuemax={100} aria-valuenow={Math.round(used)}>
      <i style={{ width: `${used}%`, background: color }} />
    </div>
  );
}

const percentOf = (part: number, all: number) => all > 0 ? Math.min(100, (part / all) * 100) : 0;

/** La mitad izquierda del pie: lo ocupado de la RAM del equipo. */
function MachineMeter({ snapshot }: { snapshot?: Snapshot }) {
  const { total = 0, free } = snapshot?.machine ?? {};
  const used = free != null ? percentOf(total - free, total) : 0;
  const tip = ['RAM del sistema', `Total\t${formatBytes(total)}`,
    ...(free != null ? [`Libre\t${formatBytes(free)}`, `En uso\t${formatBytes(total - free)} (${Math.round(used)}%)`] : [])].join('\n');
  return <Meter label="RAM del sistema en uso" used={used} tip={snapshot ? tip : ''}
    color={free == null ? 'var(--mute)' : used > 90 ? 'var(--bad)' : used > 75 ? 'var(--warn)' : 'var(--ok)'} />;
}

/** La mitad derecha del pie: cuánto del techo de la copia está en uso. */
function CopyMeter({ snapshot, auto }: { snapshot?: Snapshot; auto: boolean }) {
  const { ramInUse = 0, ramCapacity = 0, machine } = snapshot ?? {};
  const used = percentOf(ramInUse, ramCapacity);
  const tip = [auto ? 'Techo de la copia (automático)' : 'Techo de la copia', `Reservado\t${formatBytes(ramCapacity)}`,
    `En uso\t${formatBytes(ramInUse)} (${Math.round(used)}%)`, `Proceso\t${formatBytes(machine?.process ?? 0)}`].join('\n');
  return <Meter label="RAM reservada para la copia" used={used} tip={snapshot ? tip : ''} color="var(--accent)" />;
}
