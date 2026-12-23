import { useEffect, useState } from 'react';
import { api, formatBytes, formatSpeed, maxReaderWorkers, type Device, type Reader, type ReaderState, type Target } from './api';
import { Confirm } from './Confirm';
import { NowFile } from './FileRing';
import { Icon } from './icons';
import { deviceName, volumeName } from './model';
import { nameOf as fileName } from './paths';
import { HelpChoices, SwitchChoices } from './ReaderMenus';
import { useReaderActions } from './useReaderActions';

/**
 * Estado del lector en una pill de ancho fijo: siglas y color por estado, texto completo en el
 * tooltip. Con el texto entero, la velocidad y el % se salían de la fila y quedaban recortados.
 */
const readerState: Record<ReaderState, { short: string; label: string; color: string }> = {
  reading: { short: 'L', label: 'Leyendo', color: 'var(--ok)' },
  waitingWriters: { short: 'ESC', label: 'Esperando a que escriban', color: 'var(--warn)' },
  waitingTargets: { short: 'II', label: 'Sus destinos están en pausa o no están', color: 'var(--warn)' },
  finished: { short: 'FIN', label: 'Leído, terminan de escribir', color: 'var(--info)' },
  paused: { short: 'II', label: 'Lector en pausa', color: 'var(--warn)' },
  away: { short: '—', label: 'Su disco no está: espera a que vuelva', color: 'var(--bad)' },
};

/** Cada lector como un escritor más: lo leído y lo que falta, el fichero que lee, velocidad y por qué espera. */
export function ReaderList({ readers, targets, devices, selected, onSelect, fail }: {
  readers: Reader[]; targets: Target[]; devices: Device[]; fail: (e: unknown) => void;
  /** Lector seleccionado (siempre uno si hay lectores): los botones de lector de abajo actúan sobre él. */
  selected: string | null;
  onSelect: (id: string) => void;
}) {
  // Clic derecho: pausar, cambiar, ayudar, trabajadores, ayudantes y cancelar. «page» es el
  // submenú abierto (los mismos de los botones de abajo).
  const [menu, setMenu] = useState<{ id: string; x: number; y: number; page: 'main' | 'switch' | 'help' | 'helpers' } | null>(null);
  const [askCancel, setAskCancel] = useState<Reader | null>(null);
  const actions = useReaderActions(devices, fail);
  useEffect(() => {
    if (!menu) return;
    const close = () => setMenu(null);
    const esc = (e: KeyboardEvent) => { if (e.key === 'Escape') close(); };
    window.addEventListener('mousedown', close);
    window.addEventListener('keydown', esc);
    return () => { window.removeEventListener('mousedown', close); window.removeEventListener('keydown', esc); };
  }, [menu]);

  if (readers.length === 0) return <>{actions.dialogs}</>;
  const open = readers.find(r => r.id === menu?.id);
  const workers = (r: Reader, value: number) => { setMenu(null); api.setReaderWorkers(r.id, value).catch(fail); };
  const togglePause = (r: Reader) => {
    setMenu(null);
    api.readerAction(r.id, r.isPaused ? 'resume' : 'pause').catch(fail);
  };
  const readerName = (r: Reader) => volumeName(devices, r.volume);
  const nameOf = (id: number) => { const t = targets.find(x => x.id === id); return t ? deviceName(t) : `#${id}`; };
  return (
    <div className="rlist" role="listbox" aria-label="Lectores">
      {readers.length > 0 && <div className="lhead"><Icon name="reading" size={12} />Lectores<span>{readers.length}</span></div>}
      {readers.map(r => {
        const st = r.isPaused ? readerState.paused : readerState[r.state];
        const color = st.color;
        const now = r.reading[0];
        const pct = now && now.length > 0 ? (100 * now.read) / now.length : r.state === 'finished' ? 100 : 0;
        const ids = [...new Set(r.reading.flatMap(f => f.targets))];
        const to = ids.length === 1 ? `→ ${nameOf(ids[0])}` : ids.length > 1 ? `→ ${ids.length} destinos` : '';
        const stateTip = [
          `Estado\t${st.label}`,
          now ? `Fichero\t${fileName(now.path)}` : null,
          `Velocidad\t${formatSpeed(r.speed)}`,
        ].filter((line): line is string => line != null).join('\n');
        return (
          <div className={`drow reader-row${selected === r.id ? ' sel' : ''}`} key={r.id} role="option" aria-selected={selected === r.id}
            onMouseDown={e => e.stopPropagation()} onClick={() => onSelect(r.id)}
            onContextMenu={e => {
              e.preventDefault();
              onSelect(r.id);
              setMenu({ id: r.id, x: Math.min(e.clientX, window.innerWidth - 280), y: Math.min(e.clientY, window.innerHeight - 300), page: 'main' });
            }}>
            <span className="dicon" style={{ color }}><Icon name="reading" size={18} /></span>
            <div className="dmain">
              <div className="l1">
                <span className="name" data-tip={r.volume}>{readerName(r)}</span>
                <span className="prio" data-tip={`${r.parallel} trabajador${r.parallel === 1 ? '' : 'es'}: lee hasta ${r.parallel} fichero${r.parallel === 1 ? '' : 's'} a la vez\n(solo los usa si hay destinos esperando)${r.reading.length > 1 ? `\nAhora lee ${r.reading.length}` : ''}\nClic derecho para cambiarlos`}>
                  ×{r.parallel}
                </span>
                {/* Ayudantes: como los trabajadores, un número; al pulsarlo se ven, se quitan o se añade otro. */}
                <button className={`prio helpers${r.helpers.length ? ' on' : ''}`} aria-haspopup="menu"
                  aria-label={`Ayudantes de ${readerName(r)}: ${r.helpers.length}`}
                  data-tip={r.helpers.length
                    ? `${r.helpers.length} disco${r.helpers.length === 1 ? '' : 's'} ayuda${r.helpers.length === 1 ? '' : 'n'} a ${readerName(r)}:\n${r.helpers.map(h => volumeName(devices, h.volume)).join('\n')}\nPulsa para verlos`
                    : `Nadie ayuda a ${readerName(r)}\nPulsa para añadir un ayudante`}
                  onMouseDown={e => e.stopPropagation()}
                  onClick={e => {
                    e.stopPropagation();
                    onSelect(r.id);
                    const b = e.currentTarget.getBoundingClientRect();
                    setMenu({ id: r.id, x: Math.min(b.left, window.innerWidth - 280), y: Math.min(b.bottom + 4, window.innerHeight - 300), page: 'helpers' });
                  }}>
                  <Icon name="help" size={11} />{r.helpers.length}
                </button>
                {/* Sin leer nada, no hay a quién: se dice con palabras qué pasa. */}
                <span className="mute">{to || st.label}</span>
              </div>
              <div className="l2">
                <span data-tip="Lo leído de este disco">{r.filesRead} {r.filesRead === 1 ? 'leído' : 'leídos'} · {formatBytes(r.bytesRead)}</span>
                {r.filesLeft > 0 && <span data-tip="Copias que faltan: cada fichero cuenta una vez por destino">{r.filesLeft} por copiar · {formatBytes(r.bytesLeft)}</span>}
              </div>
            </div>
            <div className="dside">
              <div className="nums">
                <span className="speed" data-tip="Velocidad de lectura">{formatSpeed(r.speed)}</span>
                <span className="rstate" style={{ color }} data-tip={stateTip}>{st.short}</span>
                <b data-tip={now ? fileName(now.path) : undefined}>{now || r.state === 'finished' ? `${Math.floor(pct)}%` : '—'}</b>
              </div>
              {/* Como un escritor: el círculo (nombre, en el tooltip) y la barra son el fichero que lee. */}
              <div className="tline">
                <NowFile current={now ? { name: fileName(now.path), percent: pct } : null} color={color} />
                <div className="track"><i style={{ width: `${pct}%`, background: color }} /></div>
              </div>
            </div>
          </div>
        );
      })}
      {open && menu && menu.page === 'main' && (
        <div className="menu" style={{ left: menu.x, top: menu.y }} role="menu" aria-label={`Lector ${readerName(open)}`} onMouseDown={e => e.stopPropagation()}>
          <button role="menuitem" onClick={() => togglePause(open)}>
            <Icon name={open.isPaused ? 'play' : 'pause'} size={13} />{open.isPaused ? 'Continuar lector' : 'Pausar lector'}
          </button>
          <hr />
          <button role="menuitem" disabled={actions.busy} onClick={() => setMenu({ ...menu, page: 'switch' })}>
            <Icon name="swap" size={13} />Cambiar lector…
          </button>
          <button role="menuitem" onClick={() => setMenu({ ...menu, page: 'help' })}>
            <Icon name="help" size={13} />Ayudar a lector…
          </button>
          <hr />
          <div className="menu-title">Trabajadores de {readerName(open)}</div>
          <div className="seg" role="radiogroup" aria-label={`Trabajadores de ${readerName(open)}`}>
            {Array.from({ length: maxReaderWorkers }, (_, i) => i + 1).map(n => (
              <button key={n} role="radio" aria-checked={open.parallel === n} className={open.parallel === n ? 'on' : ''}
                data-tip={`Leer hasta ${n} fichero${n === 1 ? '' : 's'} a la vez`} onClick={() => workers(open, n)}>{n}</button>
            ))}
          </div>
          {open.helpers.length > 0 && <hr />}
          {open.helpers.map(h => (
            <button key={h.folder} role="menuitem" onClick={() => { setMenu(null); actions.unhelp(open, h); }}>
              <Icon name="x" size={13} />Quitar ayudante {volumeName(devices, h.volume)}
            </button>
          ))}
          <hr />
          <button role="menuitem" className="danger" disabled={open.filesLeft === 0} onClick={() => { setMenu(null); setAskCancel(open); }}>
            <Icon name="x" size={13} />Cancelar lector
          </button>
        </div>
      )}
      {open && menu && menu.page !== 'main' && (
        <div className="mmenu ctx" style={{ left: menu.x, top: menu.y }} role="menu"
          aria-label={menu.page === 'switch' ? 'Cambiar lector' : menu.page === 'helpers' ? 'Ayudantes' : 'Ayudar a lector'} onMouseDown={e => e.stopPropagation()}>
          {menu.page === 'helpers' ? <>
            <div className="mhead">Ayudan a {readerName(open)}</div>
            {open.helpers.length === 0 && <div className="mempty">Nadie le ayuda todavía.</div>}
            {open.helpers.map(h => (
              <div key={h.folder} className="hrow">
                <Icon name="help" size={14} />
                <span><b>{volumeName(devices, h.volume)}</b><small>{h.folder}</small></span>
                <button className="ib" data-tip={`Quitar ${volumeName(devices, h.volume)}`} aria-label={`Quitar ayudante ${volumeName(devices, h.volume)}`} onClick={() => actions.unhelp(open, h)}><Icon name="x" size={13} /></button>
              </div>
            ))}
            <button role="menuitem" onClick={() => setMenu({ ...menu, page: 'help' })}>
              <Icon name="folderPlus" size={14} /><span><b>Añadir ayudante…</b></span>
            </button>
          </>
          : menu.page === 'switch'
            ? <SwitchChoices reader={open} devices={devices} onPick={d => { setMenu(null); actions.switchTo(open, d); }} />
            : <HelpChoices reader={open} devices={devices}
              onPick={d => { setMenu(null); actions.help(open, d); }}
              onUnhelp={h => { setMenu(null); actions.unhelp(open, h); }} />}
        </div>
      )}
      {askCancel && (() => {
        return (
          <Confirm
            text={`Se cancela todo lo que falta por copiar desde ${readerName(askCancel)}`}
            detail="Lo que ya se copió se queda. Lo que se lee de otros discos sigue."
            yes="Cancelar lector"
            onYes={() => { const r = askCancel; setAskCancel(null); api.readerAction(r.id, 'cancel').catch(fail); }}
            onNo={() => setAskCancel(null)} />
        );
      })()}
      {actions.dialogs}
    </div>
  );
}
