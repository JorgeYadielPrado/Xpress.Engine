import { useEffect, useState } from 'react';
import type { Favorite, NetworkStatus, Recent } from './api';
import { favoriteIcon, favoriteTip, recentTip, when, recentLine, recentProblem } from './favoriteText';
import { Icon, type IconName } from './icons';
import { savedFolded, savedSidebarWidth, SIDEBAR_MAX, SIDEBAR_MIN, SIDEBAR_TEXT_MIN_WIDTH, useSidebarTexts, useWideWindow, useRecentCount, RECENT_COUNTS } from './sidebarPrefs';

export type Page = 'targets' | 'today' | 'log' | 'settings' | 'network' | 'config';
type Peer = NetworkStatus['peers'][number];

/**
 * Barra lateral: la de iconos (por defecto) o, si se eligió y la ventana es ancha, la de iconos y
 * textos, como la del Finder. Las dos llevan lo mismo: secciones, favoritos y tiradas recientes.
 */
export function Sidebar(p: {
  page: Page;
  onPeerPage: boolean;
  peer: string | null;
  peers: Peer[];
  goTo: (page: Page) => void;
  openPeer: (id: string) => void;
  online: boolean;
  newBad: number;
  onDocs: () => void;
  favorites: Favorite[];
  recents: Recent[];
  onFavorite: (f: Favorite) => void;
  onFavoriteMenu: (f: Favorite, x: number, y: number) => void;
  onRecent: (r: Recent, x: number, y: number) => void;
  /** Mientras se arrastra: el favorito de destino bajo el cursor, o la zona de favoritos (soltar = añadir). */
  dropFav?: string | null;
  dropZone?: boolean;
}) {
  const [wanted, setWanted] = useSidebarTexts();
  const wide = useWideWindow();
  const texts = wanted && wide;
  const [width, setWidth] = useState(savedSidebarWidth);
  const [folded, setFolded] = useState<string[]>(savedFolded);
  const [recentOpen, setRecentOpen] = useState<{ x: number; y: number } | null>(null);
  // La reciente del desplegable cuyo menú está abierto: el desplegable sigue a la vista y ella marcada.
  const [recentPicked, setRecentPicked] = useState<string | null>(null);
  const [recentCount, setRecentCount] = useRecentCount();
  // El menú de cuántas recientes ver (vista con textos).
  const [countMenu, setCountMenu] = useState<{ x: number; y: number } | null>(null);
  const openCount = (x: number, y: number) => setCountMenu({ x: Math.min(x, window.innerWidth - 190), y: Math.min(y, window.innerHeight - 170) });
  useEffect(() => {
    if (!countMenu) return;
    const close = () => setCountMenu(null);
    const keys = (e: KeyboardEvent) => { if (e.key === 'Escape') close(); };
    window.addEventListener('mousedown', close);
    window.addEventListener('keydown', keys);
    return () => { window.removeEventListener('mousedown', close); window.removeEventListener('keydown', keys); };
  }, [countMenu]);

  useEffect(() => {
    if (!recentOpen) return;
    const close = () => { setRecentOpen(null); setRecentPicked(null); };
    const keys = (e: KeyboardEvent) => { if (e.key === 'Escape') close(); };
    window.addEventListener('mousedown', close);
    window.addEventListener('keydown', keys);
    return () => { window.removeEventListener('mousedown', close); window.removeEventListener('keydown', keys); };
  }, [recentOpen]);

  const fold = (id: string) => {
    const next = folded.includes(id) ? folded.filter(x => x !== id) : [...folded, id];
    setFolded(next);
    localStorage.setItem('sidebarFolded', JSON.stringify(next));
  };

  // El borde derecho se arrastra para cambiar el ancho (como en el Finder).
  const startResize = (e: React.MouseEvent) => {
    e.preventDefault();
    const startX = e.clientX;
    const startW = width;
    let last = startW;
    const move = (ev: MouseEvent) => {
      last = Math.min(SIDEBAR_MAX, Math.max(SIDEBAR_MIN, startW + ev.clientX - startX));
      setWidth(last);
    };
    const up = () => {
      localStorage.setItem('sidebarWidth', String(last));
      window.removeEventListener('mousemove', move);
      window.removeEventListener('mouseup', up);
    };
    window.addEventListener('mousemove', move);
    window.addEventListener('mouseup', up);
  };

  const on = (page: Page) => p.page === page && !(page === 'targets' && p.onPeerPage);
  const toggleTip = !wide
    ? `Ensancha la ventana (al menos ${SIDEBAR_TEXT_MIN_WIDTH} px) para ver los textos`
    : texts ? 'Solo iconos' : 'Mostrar textos';
  const toggle = (
    <button className={`stoggle${texts ? ' on' : ''}`} disabled={!wide} aria-pressed={texts} aria-label={toggleTip}
      data-tip={toggleTip} data-tip-right="" onClick={() => setWanted(!wanted)}>
      <Icon name="sidebar" size={16} />{texts && <span>Solo iconos</span>}
    </button>
  );

  // ───── Iconos (por defecto) ─────
  if (!texts) {
    return (
      <nav className="rail" aria-label="Secciones">
        {toggle}
        <button className={on('targets') ? 'on' : ''} data-tip="Destinos" data-tip-right="" aria-label="Destinos" onClick={() => p.goTo('targets')}><Icon name="stack" size={17} /></button>
        {/* Cada equipo emparejado: su página de Destinos, como si se estuviera en él. */}
        {p.peers.map(peer => (
          <button key={peer.id} className={`peer${p.onPeerPage && p.peer === peer.id ? ' on' : ''}${peer.online ? '' : ' away'}`}
            data-tip={peer.online ? peer.name : `${peer.name} · sin conexión`} data-tip-right="" aria-label={`Destinos de ${peer.name}`}
            onClick={() => p.openPeer(peer.id)}><Icon name="computer" size={17} /></button>
        ))}
        <button className={on('today') ? 'on' : ''} data-tip="Hoy" data-tip-right="" aria-label="Hoy" onClick={() => p.goTo('today')}><Icon name="chart" size={17} /></button>
        {/* Solo lo del medio (recientes y favoritos) se desplaza; Destinos y lo de abajo se quedan quietos. */}
        <div className="rmid">
        {p.recents.length > 0 && (
          <button className={recentOpen ? 'on' : ''} data-tip="Recientes" data-tip-right="" aria-label="Recientes"
            onMouseDown={e => e.stopPropagation()}
            onClick={e => { const r = e.currentTarget.getBoundingClientRect(); setRecentOpen(recentOpen ? null : { x: r.right + 6, y: r.top }); }}>
            <Icon name="clock" size={17} />
          </button>
        )}
        {(p.favorites.length > 0 || p.dropZone) && (
          <div className={`rfavs${p.dropZone && !p.dropFav ? ' drop' : ''}`} data-fav-zone="" aria-label="Favoritos">
            {p.favorites.map(f => (
              <button key={f.id} className={`${f.available ? '' : 'away'}${p.dropFav === f.id ? ' drop' : ''}`}
                data-fav={f.kind === 'target' ? f.id : undefined} data-tip={favoriteTip(f)} data-tip-right="" aria-label={f.name}
                onClick={() => p.onFavorite(f)}
                onContextMenu={e => { e.preventDefault(); p.onFavoriteMenu(f, e.clientX, e.clientY); }}>
                <Icon name={favoriteIcon(f)} size={17} />
              </button>
            ))}
            {p.favorites.length === 0 && <span className="rdrop"><Icon name="folderStar" size={17} /></span>}
          </div>
        )}
        </div>
        {!p.online && <span className="offline" data-tip="Sin conexión con el engine" data-tip-right="" />}
        <button className={on('log') ? 'on' : ''} data-tip="Registro" data-tip-right="" aria-label="Registro" onClick={() => p.goTo('log')}>
          <Icon name="history" size={17} />
          {p.newBad > 0 && <span className="badge">{p.newBad}</span>}
        </button>
        <button className={on('settings') ? 'on' : ''} data-tip="Dispositivos" data-tip-right="" aria-label="Dispositivos" onClick={() => p.goTo('settings')}><Icon name="devices" size={17} /></button>
        <button className={on('network') ? 'on' : ''} data-tip="Red" data-tip-right="" aria-label="Red" onClick={() => p.goTo('network')}><Icon name="net" size={17} /></button>
        <button data-tip="Ayuda" data-tip-right="" aria-label="Ayuda" onClick={p.onDocs}><Icon name="book" size={17} /></button>
        <button className={on('config') ? 'on' : ''} data-tip="Configuración" data-tip-right="" aria-label="Configuración" onClick={() => p.goTo('config')}><Icon name="gear" size={17} /></button>
        {recentOpen && (
          <div className="menu rlist" role="menu" style={{ left: recentOpen.x, top: recentOpen.y }} onMouseDown={e => e.stopPropagation()}>
            <div className="menu-title">Recientes</div>
            {/* Sin tooltips: a dónde fue y si se puede repetir se leen en la propia fila. */}
            {p.recents.slice(0, recentCount).map(r => (
              <button key={r.id} role="menuitem" className={`${recentPicked === r.id ? 'on' : ''}${recentProblem(r) ? ' blocked' : ''}`}
                onClick={e => {
                  // El menú de la reciente sale a su lado, como un submenú; el desplegable no se cierra.
                  e.stopPropagation();
                  const at = e.currentTarget.getBoundingClientRect();
                  setRecentPicked(r.id);
                  p.onRecent(r, at.right + 4, at.top - 4);
                }}>
                <Icon name={r.moved ? 'modeMove' : 'files'} size={13} />
                <span className="rtext">
                  <span className="rname"><b>{r.name}</b><small>{when(r.at)}</small></span>
                  <small className="rsub">{recentProblem(r) ?? recentLine(r)}</small>
                </span>
              </button>
            ))}
            <hr />
            {/* Cuántas ver, aquí mismo (también en Configuración › General). */}
            <div className="menu-title">Mostrar</div>
            <div className="seg rcount">
              {RECENT_COUNTS.map(n => (
                <button key={n} className={recentCount === n ? 'on' : ''} aria-pressed={recentCount === n}
                  onClick={e => { e.stopPropagation(); setRecentCount(n); }}>{n}</button>
              ))}
            </div>
            <button role="menuitem" onClick={() => { setRecentOpen(null); p.goTo('today'); }}><Icon name="chart" size={13} />Ver todo en Hoy</button>
          </div>
        )}
      </nav>
    );
  }

  // ───── Iconos y textos (como el Finder) ─────
  const item = (key: string, icon: IconName, label: string, active: boolean, click: () => void, extra?: React.ReactNode, cls = '') => (
    <button key={key} className={`sitem${active ? ' on' : ''}${cls}`} onClick={click} aria-current={active ? 'page' : undefined}>
      <Icon name={icon} size={15} /><span className="slabel">{label}</span>{extra}
    </button>
  );
  const section = (id: string, title: string, children: React.ReactNode, zone = false, extra?: React.ReactNode) => (
    <div className={`ssec${zone && p.dropZone && !p.dropFav ? ' drop' : ''}`} data-fav-zone={zone ? '' : undefined}>
      <div className="shead-row">
        <button className="shead" aria-expanded={!folded.includes(id)} onClick={() => fold(id)}
          onContextMenu={extra ? e => { e.preventDefault(); openCount(e.clientX, e.clientY); } : undefined}>
          {title}<Icon name={folded.includes(id) ? 'chevron' : 'chevronDown'} size={11} />
        </button>
        {extra}
      </div>
      {!folded.includes(id) && children}
    </div>
  );

  return (
    <nav className="side" aria-label="Secciones" style={{ width }}>
      {/* Destinos, los equipos y Hoy se quedan quietos; solo Favoritos y Recientes se desplazan. */}
      <div className="stop">
        {toggle}
        <div className="ssec">
          {item('targets', 'stack', 'Destinos', on('targets'), () => p.goTo('targets'))}
          {p.peers.map(peer => item(`peer-${peer.id}`, 'computer', peer.name, p.onPeerPage && p.peer === peer.id, () => p.openPeer(peer.id),
            peer.online ? undefined : <small>sin conexión</small>, peer.online ? '' : ' away'))}
          {item('today', 'chart', 'Hoy', on('today'), () => p.goTo('today'))}
        </div>
      </div>
      <div className="sscroll">
        {section('favorites', 'Favoritos', <>
          {p.favorites.map(f => (
            <button key={f.id} className={`sitem${f.available ? '' : ' away'}${p.dropFav === f.id ? ' drop' : ''}`}
              data-fav={f.kind === 'target' ? f.id : undefined} data-tip={favoriteTip(f)} data-tip-right=""
              onClick={() => p.onFavorite(f)}
              onContextMenu={e => { e.preventDefault(); p.onFavoriteMenu(f, e.clientX, e.clientY); }}>
              <Icon name={favoriteIcon(f)} size={15} /><span className="slabel">{f.name}</span>
            </button>
          ))}
          {p.favorites.length === 0 && <p className="shint">Clic derecho en una carpeta o un destino › Añadir a favoritos. También puedes soltar carpetas aquí.</p>}
        </>, true)}
        {p.recents.length > 0 && section('recent', 'Recientes', <>
          {p.recents.slice(0, recentCount).map(r => (
            <button key={r.id} className={`sitem${r.available && !r.moved ? '' : ' away'}`} data-tip={recentTip(r)} data-tip-right=""
              // Sin que el clic llegue a la ventana: allí cierra los menús, también el que se acaba de abrir.
              onClick={e => { e.stopPropagation(); p.onRecent(r, e.clientX, e.clientY); }}
              onContextMenu={e => { e.preventDefault(); p.onRecent(r, e.clientX, e.clientY); }}>
              <Icon name={r.moved ? 'modeMove' : 'files'} size={15} /><span className="slabel">{r.name}</span><small>{when(r.at)}</small>
            </button>
          ))}
          {p.recents.length > recentCount && <button className="sitem more" onClick={() => p.goTo('today')}><span className="slabel">Ver todo en Hoy</span></button>}
        </>, false,
          // Cuántas ver: en la cabecera, como el «Mostrar» de las secciones del Finder (o clic derecho en ella).
          <button className={`scount-btn${countMenu ? ' open' : ''}`} aria-haspopup="menu" aria-expanded={!!countMenu}
            aria-label={`Recientes a mostrar: ${recentCount}`} data-tip="Cuántas mostrar" data-tip-right=""
            onMouseDown={e => e.stopPropagation()}
            onClick={e => { const at = e.currentTarget.getBoundingClientRect(); if (countMenu) setCountMenu(null); else openCount(at.left, at.bottom + 4); }}>
            {recentCount}
          </button>)}
      </div>
      <div className="ssec sfoot">
        {!p.online && <p className="soff"><span className="offline" />Sin conexión con el engine</p>}
        {item('log', 'history', 'Registro', on('log'), () => p.goTo('log'), p.newBad > 0 ? <span className="badge">{p.newBad}</span> : undefined)}
        {item('settings', 'devices', 'Dispositivos', on('settings'), () => p.goTo('settings'))}
        {item('network', 'net', 'Red', on('network'), () => p.goTo('network'))}
        {item('docs', 'book', 'Ayuda', false, p.onDocs)}
        {item('config', 'gear', 'Configuración', on('config'), () => p.goTo('config'))}
      </div>
      {countMenu && (
        <div className="menu" role="menu" style={{ left: countMenu.x, top: countMenu.y }} onMouseDown={e => e.stopPropagation()}>
          <div className="menu-title">Recientes a mostrar</div>
          {RECENT_COUNTS.map(n => (
            <button key={n} role="menuitemradio" aria-checked={recentCount === n} onClick={() => { setRecentCount(n); setCountMenu(null); }}>
              <span className="mcheck">{recentCount === n && <Icon name="check" size={12} />}</span>{n}
            </button>
          ))}
        </div>
      )}
      <div className="sresize" role="separator" aria-orientation="vertical" aria-label="Ancho de la barra" onMouseDown={startResize} />
    </nav>
  );
}
