import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { api, ApiError, formatBytes, formatTime, type BrowseEntry, type FolderListing, type SearchResult, type TargetView } from '../api';
import { Icon } from '../icons';
import { Confirm } from '../Confirm';
import { FileRing } from '../FileRing';
import { useMarquee } from '../useMarquee';
import { Marquee } from '../Marquee';
import { deviceIcon, deviceName } from '../model';
import { isWindows, revealTip, systemExplorer } from '../platform';
import { WorkList } from './WorkList';

const newFolderKeys = isWindows ? 'F7 o Ctrl+Mayús+N' : '⇧⌘N';
const deleteKeys = isWindows ? 'Supr' : '⌘⌫';
const backKey = isWindows ? 'Retroceso' : '⌫';

/** Partes de una ruta dentro del destino ('' es la raíz). */
const split = (path: string) => path.split(/[\\/]/).filter(Boolean);
const sep = (path: string) => (path.includes('\\') ? '\\' : '/');
const parentOf = (path: string) => { const parts = split(path); parts.pop(); return parts.join(sep(path)); };
const dateText = (iso?: string | null) => (iso ? `${new Date(iso).toLocaleDateString('es-ES', { day: '2-digit', month: '2-digit', year: '2-digit' })} ${formatTime(iso)}` : '');

type SortKey = 'name' | 'size' | 'date';
interface Sort { key: SortKey; desc: boolean }
const sortKeys: SortKey[] = ['name', 'size', 'date'];
function savedSort(): Sort {
  try {
    const s = JSON.parse(localStorage.getItem('explorerSort') ?? '') as Sort;
    if (sortKeys.includes(s.key)) return { key: s.key, desc: !!s.desc };
  } catch { /* sin guardar */ }
  return { key: 'name', desc: false };
}
const collator = new Intl.Collator('es', { numeric: true, sensitivity: 'base' });
/** Carpetas siempre primero; dentro de cada grupo, por la columna elegida y, a igualdad, por nombre. */
function sortEntries(list: BrowseEntry[], { key, desc }: Sort) {
  const by = (a: BrowseEntry, b: BrowseEntry) =>
    key === 'size' ? (a.isFolder ? (a.size ?? -1) - (b.size ?? -1) : a.length - b.length)
    : key === 'date' ? (a.modified ?? '').localeCompare(b.modified ?? '')
    : 0;
  return [...list].sort((a, b) => {
    if (a.isFolder !== b.isFolder) return a.isFolder ? -1 : 1;
    const c = by(a, b) || collator.compare(a.name, b.name) || collator.compare(a.path, b.path);
    return desc ? -c : c;
  });
}

/** Lo que se sabe de una carpeta sin entrar: elementos y, cuando todo lo de dentro está leído, su tamaño. */
function FolderInfo({ e }: { e: BrowseEntry }) {
  if (e.items == null) return null;
  const items = `${e.items} elemento${e.items === 1 ? '' : 's'}`;
  if (e.size == null) return <span className="mute" data-tip={items}>{e.items} elem.</span>;
  return <span data-tip={`${items} · ${formatBytes(e.size)}`}>{formatBytes(e.size)}</span>;
}

/** Lo que espera su turno sobre una fila (el celular termina un fichero), en palabras. */
const editTip = (e: BrowseEntry) =>
  e.edit === 'create' ? 'Se creará cuando el celular termine el fichero en curso'
  : e.edit === 'rename' ? `Se renombrará a «${e.newName}» cuando el celular termine el fichero en curso`
  : e.edit === 'delete' ? 'Se borrará cuando el celular termine el fichero en curso'
  : '';

/** Hace cuánto, en corto: «hace 12 s», «hace 3 min». */
function ago(iso: string) {
  const s = Math.max(0, Math.round((Date.now() - new Date(iso).getTime()) / 1000));
  return s < 60 ? `hace ${s} s` : s < 3600 ? `hace ${Math.round(s / 60)} min` : `a las ${formatTime(iso)}`;
}

/** El estado de una fila: solo un icono (el texto, en el tooltip), para que la columna sea estrecha. */
function EntryStateTag({ e }: { e: BrowseEntry }) {
  if (e.edit) return <span className="estate mute" data-tip={editTip(e)}><Icon name="clock" size={14} /></span>;
  if (e.isFolder) {
    if (e.failed > 0) return <span className="estate bad" data-tip={`${e.failed} con error`}><Icon name="alert" size={14} /></span>;
    if (e.pending > 0) return <span className="estate acc" data-tip={`${e.pending} pendiente${e.pending === 1 ? '' : 's'}`}><Icon name="clock" size={14} /></span>;
    return null;
  }
  switch (e.state) {
    case 'delivered': return <span className="estate ok" data-tip="Copiado en esta sesión"><Icon name="check" size={14} /></span>;
    case 'copying': return (
      <span className="estate acc" data-tip={`Copiando: ${Math.floor(e.progress * 100)} %`}><FileRing percent={e.progress * 100} label={`Copiando ${e.name}`} /></span>
    );
    case 'queued': return <span className="estate mute" data-tip="En cola"><Icon name="clock" size={14} /></span>;
    case 'failed': return <span className="estate bad" data-tip="Error"><Icon name="alert" size={14} /></span>;
    case 'partial': return <span className="estate warn" data-tip="Copia a medias que no siguió"><Icon name="retry" size={14} /></span>;
    default: return null;
  }
}

/**
 * Lo último que se vio de cada carpeta (por destino): al volver a ella se pinta al momento y luego se
 * refresca. Vive fuera del componente para durar al salir y entrar del explorador.
 */
const seen = new Map<string, FolderListing>();
const seenKey = (id: number, root: string, path: string, all = false) => `${id}|${root}|${path}${all ? '|all' : ''}`;
function remember(key: string, listing: FolderListing) {
  seen.delete(key);
  seen.set(key, listing);
  if (seen.size > 300) seen.delete(seen.keys().next().value!);
}

/**
 * Explorador del dispositivo, dentro de la app: ocupa el sitio de la lista. Muestra lo que hay con
 * el estado de cada fichero para el engine, y deja crear carpetas, renombrar y borrar. Lo que se
 * suelta aquí se copia en la carpeta abierta.
 */
/** Une la raíz de un destino y una ruta relativa suya, con el separador de esa raíz. */
const joinPath = (root: string, rel: string) => {
  const sep = root.includes('\\') ? '\\' : '/';
  return `${root.replace(/[\\/]+$/, '')}${sep}${rel.replace(/[\\/]+/g, sep).replace(/^[\\/]+/, '')}`;
};

export function ExplorerView({ target, device, path, onPath, onBack, fail, dropping, dropFolder, canDelete, onFavorite }: {
  target: TargetView;
  /** El destino tal cual se ve en la lista (progreso, velocidad…): arriba, fijo al entrar en carpetas. */
  device: React.ReactNode;
  path: string;
  onPath: (path: string) => void;
  onBack: () => void;
  fail: (e: unknown) => void;
  dropping: boolean;
  /** Soltando encima de una carpeta de la lista: lo soltado va dentro de ella. */
  dropFolder?: string;
  /** El dispositivo deja borrar (se elige en Dispositivos). */
  canDelete: boolean;
  /** Añadir a favoritos: unas carpetas suyas como origen, o una carpeta suya como destino. */
  onFavorite?: (favorite: { kind: 'source'; paths: string[] } | { kind: 'target'; folder?: string }) => void;
}) {
  // Pestañas: explorar el dispositivo o su lista de trabajo (lo que el copiador tiene para él).
  const [tab, setTab] = useState<'explore' | 'work'>('explore');
  // Un celular (MTP) hace una cosa a la vez: mientras se explora, su copia se para entre ficheros y
  // sigue sola al salir. Sus ficheros no se abren desde aquí (sería leer de él).
  const phone = target.root.startsWith('mtp://');
  // ¿Su tipo oculta lo que no se indexa? Para decir bien qué hace el clic derecho.
  const kind = target.device?.kind;
  const [hidesSkipped, setHidesSkipped] = useState(true);
  useEffect(() => {
    api.settings()
      .then(s => setHidesSkipped(kind === 'cell' ? s.hideSkipCell : kind === 'memory' ? s.hideSkipMemory : s.hideSkipDisk))
      .catch(() => { /* se queda con lo de serie */ });
  }, [kind]);
  // Ocupado subiendo un fichero y sin nada visto de esta carpeta: el aviso, y se reintenta solo.
  const [busy, setBusy] = useState<string | null>(null);
  useEffect(() => {
    if (!phone) return;
    const id = target.id;
    api.exploreOpen(id).catch(() => { /* el explorador funciona igual; la copia no se para */ });
    const close = () => { api.exploreClose(id).catch(() => { /* caduca sola en el servidor */ }); };
    window.addEventListener('pagehide', close);
    return () => { window.removeEventListener('pagehide', close); close(); };
  }, [phone, target.id]);
  const [listing, setListing] = useState<FolderListing | undefined>(() => seen.get(seenKey(target.id, target.root, path)));
  // El ojo: enseña un momento las carpetas que no se indexan (no cambia el ajuste ni se guarda).
  const [showAll, setShowAll] = useState(false);
  const [selection, setSelection] = useState<string[]>([]);
  const [anchor, setAnchor] = useState<string>();
  const [renaming, setRenaming] = useState<string | null>(null);
  const editing = useRef<string | null>(null);
  const [askDelete, setAskDelete] = useState(false);
  const [menu, setMenu] = useState<{ x: number; y: number; row: boolean } | null>(null);
  const [sort, setSort] = useState<Sort>(savedSort);
  useEffect(() => localStorage.setItem('explorerSort', JSON.stringify(sort)), [sort]);
  const sortBy = (key: SortKey) => setSort(s => ({ key, desc: s.key === key ? !s.desc : key === 'size' || key === 'date' }));
  // Buscar en el dispositivo: la carpeta abierta y todo lo de dentro, en el engine.
  const [searchOpen, setSearchOpen] = useState(false);
  const [query, setQuery] = useState('');
  const [found, setFound] = useState<SearchResult & { q: string; tick: number }>();
  const [searchTick, setSearchTick] = useState(0);
  const q = query.trim();
  const inSearch = q.length >= 2;
  const searchBusy = inSearch && (found?.q !== q || found.tick !== searchTick);
  const box = useRef<HTMLDivElement>(null);
  const listRef = useRef<HTMLElement>(null);
  const selectionRef = useRef<string[]>([]);
  useEffect(() => { selectionRef.current = selection; });
  // Seleccionar arrastrando un rectángulo, como en el Finder.
  const marquee = useMarquee<string>({
    container: listRef,
    selector: '[data-path]',
    keyOf: el => el.getAttribute('data-path'),
    current: () => selectionRef.current,
    onSelect: paths => setSelection(prev => (prev.length === paths.length && prev.every((x, i) => x === paths[i]) ? prev : paths)),
  });

  // Cambiar de carpeta: se limpia lo de la anterior y, al subir, se señala la carpeta de la que se venía.
  // La fila que hay que mostrar al llegar a la carpeta (la de la que se venía, o el resultado buscado).
  const reveal = useRef<string | null>(null);
  const go = useCallback((to: string, from?: string) => {
    // La misma carpeta (la miga de donde ya estás): no se vacía la lista; solo se deja de buscar.
    if (to === path && !from) {
      setQuery('');
      setSearchOpen(false);
      return;
    }
    reveal.current = from ?? null;
    // Lo que se vio la última vez, al momento (o nada si es la primera); luego se refresca.
    setListing(seen.get(seenKey(target.id, target.root, to, showAll)));
    setQuery('');
    setSearchOpen(false);
    setSelection(from ? [from] : []);
    editing.current = null;   // cambiar de carpeta no renombra lo que se estaba editando
    setRenaming(null);
    onPath(to);
  }, [onPath, path, target.id, target.root, showAll]);
  const load = useCallback(() => {
    if (!target.isConnected) return;
    const key = seenKey(target.id, target.root, path, showAll);
    api.browse(target.id, path, showAll).then(l => { remember(key, l); setListing(l); setBusy(null); }).catch(e => {
      // El celular está subiendo un fichero y esta carpeta no se ha visto aún: se espera.
      if (e instanceof ApiError && e.status === 409) { setBusy(e.message); return; }
      // La carpeta ya no está (la borraron o renombraron fuera): un nivel arriba.
      if (path) go(parentOf(path)); else fail(e);
    });
  }, [target.id, target.root, target.isConnected, path, go, fail, showAll]);

  useEffect(() => { load(); box.current?.focus(); }, [load]);
  // Mientras se mira, se refresca sin recorrer el dispositivo a lo tonto (una memoria lenta lo nota):
  // cada segundo si aquí dentro se está copiando algo (para el %); si no, solo cuando el sistema avisa
  // de un cambio en la carpeta (también los de fuera de la app) o el destino entrega, falla o cancela
  // un fichero. Si el sistema no la puede vigilar, cada 5 s. Buscando, no: los resultados se quedan
  // quietos hasta que cambie lo buscado.
  // En un celular no: cada vistazo le quita el turno a la copia.
  const copyingHere = !phone && !!listing?.entries.some(e => e.state === 'copying');
  // Algo espera su turno o se espera al celular: se mira cada 2 s hasta que pase.
  const waiting = !!busy || !!listing?.entries.some(e => e.edit);
  const watched = useRef({ version: -1, watching: false });
  useEffect(() => { if (listing) watched.current = { version: listing.version, watching: listing.watching }; }, [listing]);
  useEffect(() => {
    if (inSearch) return;
    let tick = 0;
    const id = setInterval(() => {
      tick++;
      if (copyingHere) { load(); return; }
      const w = watched.current;
      if (!w.watching) { if (tick % (waiting ? 2 : 5) === 0) load(); return; }
      api.changed(target.id, path, w.version).then(r => { if (r.changed) load(); }).catch(() => { /* la siguiente vez */ });
    }, 1000);
    return () => clearInterval(id);
  }, [load, inSearch, copyingHere, waiting, target.id, path]);
  const activity = `${target.filesDone}|${target.filesFailed}|${target.filesCancelled}|${target.filesSkipped}|${target.filesTotal}|${target.current?.name ?? ''}`;
  const lastActivity = useRef(activity);
  useEffect(() => {
    if (lastActivity.current === activity) return;
    lastActivity.current = activity;
    if (!inSearch) load();
  }, [activity, inSearch, load]);

  // Se busca 300 ms después de dejar de escribir; lo que ya no hace falta se corta en el servidor.
  useEffect(() => {
    if (!inSearch || !target.isConnected) return;
    const abort = new AbortController();
    const timer = setTimeout(() => {
      api.search(target.id, path, q, abort.signal, showAll)
        .then(r => setFound({ ...r, q, tick: searchTick }))
        .catch(e => { if (!abort.signal.aborted) { setFound({ entries: [], truncated: false, q, tick: searchTick }); fail(e); } });
    }, 300);
    return () => { clearTimeout(timer); abort.abort(); };
  }, [inSearch, q, path, target.id, target.isConnected, searchTick, fail, showAll]);
  // Al llegar a la carpeta, la fila señalada se ve aunque esté más abajo.
  useEffect(() => {
    if (!listing || !reveal.current) return;
    document.querySelector(`[data-path="${CSS.escape(reveal.current)}"]`)?.scrollIntoView({ block: 'center' });
    reveal.current = null;
  }, [listing]);
  /** Un resultado de la búsqueda: abre su carpeta con él señalado. */
  const showInFolder = (e: BrowseEntry) => {
    setAnchor(e.path);
    go(parentOf(e.path), e.path);
    if (parentOf(e.path) === path) load();   // misma carpeta: no cambia la ruta, se recarga a mano
  };
  const refresh = () => { if (inSearch) setSearchTick(t => t + 1); load(); };
  const closeSearch = () => { setQuery(''); setSearchOpen(false); box.current?.focus(); };

  const entries = useMemo(
    () => sortEntries(inSearch ? (found?.q === q ? found.entries : []) : listing?.entries ?? [], sort),
    [inSearch, found, q, listing, sort]);
  const chosen = entries.filter(e => selection.includes(e.path));
  const up = useCallback(() => {
    if (searchOpen || query) { setQuery(''); setSearchOpen(false); return; }
    if (!path) { onBack(); return; }
    go(parentOf(path), path);
  }, [path, go, onBack, searchOpen, query]);

  const open = (e: BrowseEntry) => {
    if (e.edit === 'create' || e.edit === 'delete') return;   // aún no está, o ya se va
    if (e.isFolder) go(e.path);
    else if (!phone && (e.state === 'none' || e.state === 'delivered')) api.launch(target.id, e.path).catch(fail);
  };

  const select = (e: BrowseEntry, ev: React.MouseEvent) => {
    if (ev.metaKey || ev.ctrlKey) {
      setSelection(s => s.includes(e.path) ? s.filter(x => x !== e.path) : [...s, e.path]);
      setAnchor(e.path);
    } else if (ev.shiftKey && anchor) {
      const paths = entries.map(x => x.path);
      const [a, b] = [paths.indexOf(anchor), paths.indexOf(e.path)].sort((x, y) => x - y);
      setSelection(a < 0 ? [e.path] : paths.slice(a, b + 1));
    } else {
      setSelection([e.path]);
      setAnchor(e.path);
    }
  };

  const newFolder = () => {
    setMenu(null);
    const names = new Set(entries.map(e => e.name.toLowerCase()));
    let name = 'Nueva carpeta';
    for (let i = 2; names.has(name.toLowerCase()); i++) name = `Nueva carpeta ${i}`;
    api.createFolder(target.id, path, name)
      .then(r => {
        closeSearch();
        // En el celular puede esperar su turno: se ve en la lista y se renombra cuando exista.
        if (r.path) { setSelection([r.path]); startRename(r.path); }
        load();
      })
      .catch(fail);
  };

  // El nombre nuevo se aplica una sola vez: al pulsar Enter el cuadro desaparece y pierde el foco,
  // y ese segundo aviso (o el de Escape) no debe volver a renombrar.
  const startRename = (p: string) => { editing.current = p; setRenaming(p); };
  const rename = (e: BrowseEntry, name: string) => {
    if (editing.current !== e.path) return;
    editing.current = null;
    setRenaming(null);
    box.current?.focus();
    if (!name.trim() || name.trim() === e.name) return;
    api.rename(target.id, e.path, name.trim())
      .then(r => { if (r.path) setSelection([r.path]); refresh(); })
      .catch(fail);
  };

  const remove = () => {
    setAskDelete(false);
    api.deleteEntries(target.id, selection, path)
      .then(r => {
        setSelection([]);
        // Si tarda, sigue en segundo plano: el progreso sale abajo y el resultado, en el registro.
        if (r.running) return;
        if (r.failed.length) fail(new Error(r.failed.length === 1 ? `${r.failed[0].path}: ${r.failed[0].reason}` : `${r.failed.length} sin borrar: ${r.failed[0].reason}`));
        refresh();
      })
      .catch(fail);
  };

  // Teclado del explorador, como el Copier y el Finder. Va en la ventana, no en el foco: al cerrarse
  // un menú o una confirmación el foco se pierde, y las teclas tienen que seguir funcionando.
  const onKey = (ev: KeyboardEvent) => {
    if (tab !== 'explore') return;   // la lista de trabajo no usa las teclas del explorador
    if (['INPUT', 'TEXTAREA', 'SELECT'].includes((ev.target as HTMLElement).tagName)) return;
    if (askDelete || document.querySelector('.modal')) return;   // la confirmación tiene sus teclas
    const at = entries.findIndex(e => e.path === (selection[selection.length - 1] ?? ''));
    const key = ev.key;
    const mod = ev.metaKey || ev.ctrlKey;
    if ((key === 'Delete' || (ev.metaKey && key === 'Backspace')) && chosen.length && canDelete) { ev.preventDefault(); setAskDelete(true); }
    else if (key === 'Backspace' && !mod) { ev.preventDefault(); up(); }
    // Escape: quita la selección; si no hay, cierra la búsqueda; si tampoco, sale del explorador.
    else if (key === 'Escape') { if (selection.length) setSelection([]); else if (menu) setMenu(null); else if (searchOpen || query) closeSearch(); else onBack(); }
    else if (mod && key.toLowerCase() === 'f') { ev.preventDefault(); setSearchOpen(true); }
    else if (mod && key.toLowerCase() === 'r' && inSearch && chosen.length === 1) { ev.preventDefault(); showInFolder(chosen[0]); }
    else if (key === 'Enter' && chosen.length === 1) open(chosen[0]);
    else if (key === 'ArrowDown' || key === 'ArrowUp') {
      ev.preventDefault();
      const next = entries[Math.max(0, Math.min(entries.length - 1, at + (key === 'ArrowDown' ? 1 : -1)))];
      if (next) { setSelection([next.path]); setAnchor(next.path); document.querySelector(`[data-path="${CSS.escape(next.path)}"]`)?.scrollIntoView({ block: 'nearest' }); }
    }
    else if (mod && key.toLowerCase() === 'a') { ev.preventDefault(); setSelection(entries.map(e => e.path)); }
    else if (key === 'F2' && chosen.length === 1 && !chosen[0].edit) { ev.preventDefault(); startRename(chosen[0].path); }
    // Carpeta nueva: F7 (Copier), ⇧⌘N (Finder) o Ctrl+Mayús+N (Explorador), y también ⌘N / Ctrl+N.
    else if (key === 'F7' || (mod && key.toLowerCase() === 'n')) { ev.preventDefault(); newFolder(); }
  };
  const keyRef = useRef(onKey);
  useEffect(() => { keyRef.current = onKey; });
  useEffect(() => {
    const listen = (ev: KeyboardEvent) => keyRef.current(ev);
    window.addEventListener('keydown', listen);
    return () => window.removeEventListener('keydown', listen);
  }, []);

  // El botón «atrás» del ratón sube un nivel.
  useEffect(() => {
    const back = (e: MouseEvent) => { if (e.button === 3) { e.preventDefault(); up(); } };
    const close = () => setMenu(null);
    window.addEventListener('mouseup', back);
    window.addEventListener('click', close);
    return () => { window.removeEventListener('mouseup', back); window.removeEventListener('click', close); };
  }, [up]);

  const crumbs = split(path);
  const selectedBytes = chosen.reduce((n, e) => n + e.length, 0);
  const menuAt = (ev: React.MouseEvent, row: boolean) => {
    ev.preventDefault();
    ev.stopPropagation();
    setMenu({ x: Math.min(ev.clientX, window.innerWidth - 220), y: Math.max(4, Math.min(ev.clientY, window.innerHeight - 220)), row });
  };

  // Pestañas propias, encima de su barra: cada una tiene sus botones y su lista.
  const tabs = (
    <nav className="etabbar" role="tablist" aria-label="Vista del dispositivo">
      <button role="tab" aria-selected={tab === 'explore'} className={tab === 'explore' ? 'on' : ''} onClick={() => setTab('explore')}><Icon name="folder" size={14} />Explorar</button>
      <button role="tab" aria-selected={tab === 'work'} className={tab === 'work' ? 'on' : ''} onClick={() => setTab('work')}><Icon name="list" size={14} />Lista de trabajo<small className="tabcount">{(target.workCount ?? 0).toLocaleString('es')}</small></button>
    </nav>
  );
  if (tab === 'work') return (
    <div className="explorer" ref={box} tabIndex={-1}>
      <div className="edevice">{device}</div>
      {tabs}
      <WorkList target={target} canDelete={canDelete} onBack={onBack} fail={fail} />
    </div>
  );

  return (
    <div className="explorer" ref={box} tabIndex={-1}>
      <div className="edevice">{device}</div>
      {tabs}
      <header className="counters ehead">
        <button className="ib" data-tip={`${searchOpen || query ? 'Cerrar la búsqueda' : path ? 'Subir un nivel' : 'Volver a los destinos'} (${backKey})`} aria-label="Volver" onClick={up}><Icon name="back" size={15} /></button>
        {/* Abierta, la búsqueda ocupa el sitio de la ruta. */}
        {searchOpen || query ? (
          <div className="search open"><Icon name="search" size={13} />
            <input autoCorrect="off" autoCapitalize="off" autoComplete="off" spellCheck={false} autoFocus placeholder={`Buscar en ${crumbs[crumbs.length - 1] ?? deviceName(target)} y lo de dentro`} value={query} aria-label="Buscar en el dispositivo"
              onChange={e => setQuery(e.target.value)}
              onBlur={() => !query && setSearchOpen(false)}
              onKeyDown={e => { if (e.key === 'Escape') closeSearch(); if (e.key === 'ArrowDown' && entries.length) { e.preventDefault(); e.currentTarget.blur(); setSelection([entries[0].path]); setAnchor(entries[0].path); } }} />
            {query && <button className="clear" aria-label="Borrar la búsqueda" onMouseDown={e => e.preventDefault()} onClick={closeSearch}><Icon name="x" size={13} /></button>}
          </div>
        ) : <>
        <nav className="crumbs" aria-label="Ruta">
          <button onClick={() => go('')} className={`root${crumbs.length ? '' : ' here'}`} aria-current={crumbs.length ? undefined : 'location'} data-tip={`Raíz de ${deviceName(target)}`} aria-label={`Raíz de ${deviceName(target)}`}>
            <Icon name={deviceIcon(target)} size={16} /></button>
          {crumbs.map((c, i) => (
            <span key={i}>
              <Icon name="chevron" size={12} />
              <button className={i === crumbs.length - 1 ? 'here' : ''} aria-current={i === crumbs.length - 1 ? 'location' : undefined} onClick={() => go(crumbs.slice(0, i + 1).join(sep(path)))}>{c}</button>
            </span>
          ))}
        </nav>
        <span className="grow" />
        <button className="ib" data-tip={`Buscar en el dispositivo (${isWindows ? 'Ctrl+F' : '⌘F'})`} aria-label="Buscar en el dispositivo" onClick={() => setSearchOpen(true)} disabled={!target.isConnected}><Icon name="search" size={15} /></button>
        </>}
        {(showAll || (listing?.hiddenCount ?? 0) > 0) && (
          <button className={`ib only${showAll ? ' on' : ''}`} aria-pressed={showAll}
            data-tip={showAll ? 'Ocultar de nuevo las carpetas que no se indexan' : `${listing?.hiddenCount} carpeta${listing?.hiddenCount === 1 ? '' : 's'} oculta${listing?.hiddenCount === 1 ? '' : 's'}: enseñar`}
            aria-label={showAll ? 'Ocultar las carpetas que no se indexan' : 'Enseñar las carpetas ocultas'}
            onClick={() => setShowAll(v => !v)}><Icon name={showAll ? 'eye' : 'eyeOff'} size={15} /></button>
        )}
        {!phone && <button className="ib" data-tip={`Abrir esta carpeta en ${systemExplorer}`} aria-label={revealTip} onClick={() => api.reveal(target.id, path).catch(fail)}><Icon name="folder" size={15} /></button>}
        <button className="ib" data-tip={`Nueva carpeta (${newFolderKeys})`} aria-label="Nueva carpeta" onClick={newFolder} disabled={!target.isConnected}><Icon name="folderPlus" size={15} /></button>
        {canDelete
          ? <button className="ib danger" data-tip={`Eliminar (${deleteKeys})`} aria-label="Eliminar" disabled={!chosen.length} onClick={() => setAskDelete(true)}><Icon name="trash" size={15} /></button>
          : <span className="ib locked" data-tip={'Este dispositivo no deja eliminar.\nSe cambia en Dispositivos.'} aria-label="No deja eliminar"><Icon name="trash" size={15} /></span>}
      </header>

      {/* Siempre en su fila (vacía si no hay aviso): así la lista no pierde la fila que se estira. */}
      <div className="enotes">
      {phone && target.isConnected && (target.exploring || listing?.fromCache) && (
        <div className="enote" role="status">
          <Icon name="clock" size={13} />
          <span>
            {target.exploring && (target.isPausing && target.current
              ? `Copia en pausa mientras exploras: termina «${target.current.name}» y para.`
              : 'Copia en pausa mientras exploras. Sigue sola al salir.')}
            {listing?.fromCache && listing.asOf && ` Mostrando lo último visto (${ago(listing.asOf)}).`}
          </span>
        </div>
      )}
      </div>

      {!target.isConnected ? (
        <main className="list"><div className="blank"><Icon name="unplug" size={22} /><b>Dispositivo desconectado</b>
          <button className="link" style={{ pointerEvents: 'auto' }} onClick={onBack}>Volver a los destinos</button></div></main>
      ) : (
        busy && !listing ? (
        <main className="list"><div className="blank"><Icon name="clock" size={22} /><b>Esperando al celular</b><span>{busy}</span></div></main>
        ) : (
        <main ref={listRef} onMouseDown={marquee.onMouseDown} className="list" onClick={e => e.target === e.currentTarget && setSelection([])} onContextMenu={e => menuAt(e, false)}>
          <Marquee box={marquee.box} />
          <table className="etable" aria-label={`Contenido de ${crumbs[crumbs.length - 1] ?? deviceName(target)}`} aria-multiselectable="true">
            <colgroup><col className="c-num" style={{ width: `calc(${Math.max(2, String(entries.length).length)}ch + 16px)` }} /><col /><col className="c-state" /><col className="c-size" /><col className="c-date" /></colgroup>
            <thead><tr>
              <th className="r num" aria-label="Número de fila">#</th>
              {([['name', 'Nombre', ''], ['state', 'Estado', ''], ['size', 'Tamaño', 'r'], ['date', 'Modificado', 'r']] as const).map(([key, label, cls]) => key === 'state'
                // Estado: solo iconos y sin ordenar; la cabecera, un icono.
                ? <th key={key} className="c" aria-label={label}><span className="sorth" data-tip={label}><Icon name="check" size={12} /></span></th>
                : (
                <th key={key} className={cls} aria-sort={sort.key === key ? (sort.desc ? 'descending' : 'ascending') : 'none'}>
                  <button className={`sorth${sort.key === key ? ' on' : ''}`} onClick={() => sortBy(key)} data-tip={`Ordenar por ${label.toLowerCase()}`}>
                    {label}{sort.key === key && <Icon name={sort.desc ? 'down' : 'up'} size={11} />}
                  </button>
                </th>
              ))}
            </tr></thead>
            <tbody>
              {entries.map((e, i) => (
                <tr key={e.path} data-path={e.path} aria-selected={selection.includes(e.path)}
                  className={`${selection.includes(e.path) ? 'sel' : ''}${dropping && dropFolder === e.path ? ' dropon' : ''}${e.edit ? ' pending' : ''}${e.skipped ? ' skipped' : ''}`}
                  onClick={ev => select(e, ev)} onDoubleClick={() => open(e)}
                  onContextMenu={ev => { if (!selection.includes(e.path)) { setSelection([e.path]); setAnchor(e.path); } menuAt(ev, true); }}>
                  <td className="r num">{i + 1}</td>
                  <td>
                    <div className="ename">
                      {/* Soltar dentro de una carpeta: solo encima de su icono o su nombre (como el Finder);
                          en el resto de la fila se suelta en la carpeta abierta. */}
                      {e.isFolder
                        ? <span className="eicon" data-folder={e.path}><Icon name="folder" size={16} /></span>
                        : <Icon name="file" size={16} />}
                      {renaming === e.path
                        ? <input autoCorrect="off" autoCapitalize="off" autoComplete="off" spellCheck={false} autoFocus defaultValue={e.name} aria-label="Nombre nuevo"
                            onFocus={ev => { const dot = e.isFolder ? -1 : e.name.lastIndexOf('.'); ev.currentTarget.setSelectionRange(0, dot > 0 ? dot : e.name.length); }}
                            onClick={ev => ev.stopPropagation()} onDoubleClick={ev => ev.stopPropagation()}
                            onKeyDown={ev => { ev.stopPropagation(); if (ev.key === 'Enter') rename(e, ev.currentTarget.value); if (ev.key === 'Escape') { editing.current = null; setRenaming(null); box.current?.focus(); } }}
                            onBlur={ev => rename(e, ev.currentTarget.value)} />
                        : <span className={e.state === 'queued' || e.edit ? 'mute' : ''} data-folder={e.isFolder ? e.path : undefined} data-tip={e.edit ? editTip(e) : undefined}>
                            {e.edit === 'rename' ? `${e.name} → ${e.newName}` : e.name}</span>}
                      {inSearch && renaming !== e.path && (
                        <button className="eparent" data-tip={`Ir a su carpeta (${isWindows ? 'Ctrl+R' : '⌘R'})`} aria-label={`Ir a la carpeta de ${e.name}`}
                          onClick={ev => { ev.stopPropagation(); showInFolder(e); }} onDoubleClick={ev => ev.stopPropagation()}>
                          <Icon name="folderUp" size={12} /><span>{parentOf(e.path) || deviceName(target)}</span>
                        </button>
                      )}
                    </div>
                  </td>
                  <td><EntryStateTag e={e} /></td>
                  <td className="r">{e.isFolder ? <FolderInfo e={e} /> : formatBytes(e.length)}</td>
                  <td className="r mute">{dateText(e.modified)}</td>
                </tr>
              ))}
            </tbody>
          </table>
          {inSearch && entries.length === 0 && (
            searchBusy
              ? <div className="blank"><Icon name="search" size={22} /><b>Buscando…</b></div>
              : <div className="blank"><Icon name="search" size={22} /><b>Nada con «{q}»</b><span>Busca en {crumbs[crumbs.length - 1] ?? deviceName(target)} y todas sus carpetas.</span></div>
          )}
          {!inSearch && listing && entries.length === 0 && (
            <div className="blank"><Icon name="folder" size={22} /><b>Carpeta vacía</b><span>Arrastra aquí ficheros o carpetas para copiarlos en ella.</span></div>
          )}
        </main>
        )
      )}

      <div className="efoot">
        {inSearch
          ? <span>{searchBusy ? 'Buscando…' : `${entries.length} resultado${entries.length === 1 ? '' : 's'}${found?.truncated ? ' (hay más: afina la búsqueda)' : ''}`}</span>
          : <span>{entries.length} elemento{entries.length === 1 ? '' : 's'}</span>}
        {chosen.length > 0 && <span>{chosen.length} seleccionado{chosen.length === 1 ? '' : 's'}{selectedBytes > 0 ? ` (${formatBytes(selectedBytes)})` : ''}</span>}
        {target.deleting && (
          <span className="deleting" role="status">
            Borrando {target.deleting.files.toLocaleString('es')} de {target.deleting.total.toLocaleString('es')}…
            {target.deleting.queued > 0 && ` (${target.deleting.queued} más en cola)`}
            <i className="track"><i style={{ width: `${target.deleting.total ? (100 * target.deleting.files) / target.deleting.total : 0}%` }} /></i>
            <button className="ib stopdel" aria-label="Cancelar el borrado" onClick={() => api.cancelDelete(target.id).catch(() => undefined)} data-tip="Para el borrado: lo ya borrado se queda borrado"><Icon name="x" size={13} /></button>
          </span>
        )}
      </div>

      {menu && (
        <div className="menu" style={{ left: menu.x, top: menu.y }} role="menu" onClick={e => e.stopPropagation()}>
          {menu.row && chosen.length === 1 && (chosen[0].isFolder || !phone) && !chosen[0].edit && <button role="menuitem" onClick={() => { setMenu(null); open(chosen[0]); }}><Icon name={chosen[0].isFolder ? 'folder' : 'play'} size={13} />Abrir</button>}
          {menu.row && inSearch && chosen.length === 1 && <button role="menuitem" onClick={() => { setMenu(null); showInFolder(chosen[0]); }}><Icon name="folderUp" size={13} />Ir a su carpeta</button>}
          {menu.row && chosen.length === 1 && !chosen[0].edit && <button role="menuitem" onClick={() => { setMenu(null); startRename(chosen[0].path); }}><Icon name="edit" size={13} />Renombrar</button>}
          {menu.row && !inSearch && chosen.length > 0 && chosen.every(e => e.isFolder && !e.edit) && (() => {
            // Las enseñadas con el ojo vuelven; las demás dejan de indexarse (y de verse).
            const back = chosen.every(e => e.skipped);
            const skip = !chosen.some(e => e.skipped);
            if (!back && !skip) return null;
            return (
              <button role="menuitem" onClick={() => {
                setMenu(null);
                api.indexSkip(target.id, chosen.map(e => e.path), skip).then(() => { setSelection([]); load(); }).catch(fail);
              }}>
                <Icon name={back ? 'eye' : 'eyeOff'} size={13} />
                {back ? 'Indexar y mostrar' : hidesSkipped ? 'No indexar ni mostrar' : 'No indexar'}
              </button>
            );
          })()}
          {onFavorite && (() => {
            // Lo elegido, como origen (se puede copiar a otros discos); la carpeta, como destino.
            const folder = menu.row && chosen.length === 1 && chosen[0].isFolder ? chosen[0].path : menu.row ? undefined : path;
            return <>
              <hr />
              {menu.row && chosen.length > 0 && !phone && <button role="menuitem" data-tip="Para copiarlo a otros destinos cuando quieras" onClick={() => {
                setMenu(null);
                onFavorite({ kind: 'source', paths: chosen.map(e => joinPath(target.root, e.path)) });
              }}><Icon name="folderStar" size={13} />Añadir a favoritos{chosen.length > 1 ? ` (${chosen.length})` : ''}</button>}
              {folder != null && <button role="menuitem" data-tip="Para soltarle cosas desde la barra lateral" onClick={() => {
                setMenu(null);
                onFavorite({ kind: 'target', folder: folder || undefined });
              }}><Icon name="star" size={13} />{folder ? 'Añadir como destino favorito' : 'Añadir el dispositivo a favoritos'}</button>}
              <hr />
            </>;
          })()}
          <button role="menuitem" onClick={newFolder}><Icon name="folderPlus" size={13} />Nueva carpeta</button>
          {!phone && <button role="menuitem" onClick={() => { setMenu(null); api.reveal(target.id, menu.row && chosen.length === 1 ? chosen[0].path : path).catch(fail); }}>
            <Icon name="folder" size={13} />Mostrar en {systemExplorer}</button>}
          {menu.row && chosen.length > 0 && canDelete && <><hr />
            <button role="menuitem" className="danger" onClick={() => { setMenu(null); setAskDelete(true); }}><Icon name="trash" size={13} />Eliminar{chosen.length > 1 ? ` (${chosen.length})` : ''}</button></>}
        </div>
      )}

      {askDelete && canDelete && chosen.length > 0 && (
        <Confirm
          text={chosen.length === 1 ? `¿Eliminar «${chosen[0].name}»?` : `¿Eliminar ${chosen.length} elementos?`}
          detail={`Se borra del dispositivo${chosen.some(e => e.isFolder) ? ' con todo lo que tenga dentro' : ''}${selectedBytes > 0 ? ` (${formatBytes(selectedBytes)}${chosen.some(e => e.isFolder) ? ' más lo de las carpetas' : ''})` : ''}. No se puede deshacer.`}
          yes="Eliminar"
          onYes={remove}
          onNo={() => { setAskDelete(false); box.current?.focus(); }} />
      )}
    </div>
  );
}
