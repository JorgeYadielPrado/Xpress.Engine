import { useEffect, useMemo, useState } from 'react';
import { api, formatBytes, type Favorite, type SyncPreview, type Target } from './api';
import type { CopySource } from './favoriteText';
import { Icon } from './icons';
import { deviceName } from './model';

/**
 * Copiar unas rutas (un favorito o una reciente) a los destinos que se elijan. Antes de copiar enseña,
 * por destino, lo que le falta o cambió (lo idéntico no se copia otra vez). Copiar nunca borra.
 */
export function CopySheet({ source, targets, selection, onDone, fail }: {
  source: CopySource;
  /** Los destinos de este equipo. */
  targets: Target[];
  /** Los seleccionados en Destinos: salen ya marcados. Sin selección, todos los conectados. */
  selection: number[];
  onDone: () => void;
  fail: (e: unknown) => void;
}) {
  const connected = useMemo(() => targets.filter(t => t.isConnected), [targets]);
  const [picked, setPicked] = useState<number[]>(() => {
    const chosen = selection.filter(id => connected.some(t => t.id === id));
    return chosen.length > 0 ? chosen : connected.map(t => t.id);
  });
  const [plans, setPlans] = useState<Map<number, SyncPreview>>(new Map());
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    const keys = (e: KeyboardEvent) => { if (e.key === 'Escape') { e.stopImmediatePropagation(); onDone(); } };
    window.addEventListener('keydown', keys, true);
    return () => window.removeEventListener('keydown', keys, true);
  }, [onDone]);

  // La vista previa de todos los conectados de una vez (no cambia al marcar o desmarcar).
  const ids = connected.map(t => t.id).join(',');
  useEffect(() => {
    if (!ids) return;
    let alive = true;
    source.preview(ids.split(',').map(Number))
      .then(list => { if (alive) setPlans(new Map(list.map(p => [p.target, p]))); })
      .catch(e => { if (alive) fail(e); })
      .finally(() => { if (alive) setLoading(false); });
    return () => { alive = false; };
    // oxlint-disable-next-line react-hooks/exhaustive-deps -- `source` cambia en cada render; `key` dice si es otro
  }, [source.key, ids, fail]);

  const toggle = (id: number) => setPicked(p => (p.includes(id) ? p.filter(x => x !== id) : [...p, id]));
  const needing = picked.filter(id => (plans.get(id)?.copy.length ?? 1) > 0 && !plans.get(id)?.refused);
  const status = (t: Target) => {
    const plan = plans.get(t.id);
    if (!plan) return loading ? 'Mirando…' : '';
    if (plan.refused) return plan.reason ?? 'No se puede';
    if (plan.copy.length === 0) return 'Ya lo tiene todo';
    return `Faltan ${plan.copy.length} fichero${plan.copy.length === 1 ? '' : 's'} · ${formatBytes(plan.copy.reduce((n, f) => n + f.length, 0))}`;
  };
  const copy = () => {
    setBusy(true);
    source.copy(needing).then(onDone).catch(fail).finally(() => setBusy(false));
  };

  return (
    <div className="modal" role="presentation" onMouseDown={e => e.target === e.currentTarget && onDone()}>
      <div className="dialog wide fsheet" role="dialog" aria-modal="true" aria-label={`Copiar ${source.name}`}>
        <b><Icon name="folderStar" size={14} /> Copiar «{source.name}» a…</b>
        <p>Cada destino recibe solo lo que le falta o cambió. No se borra nada de lo que ya tienen.</p>
        <ul className="fpaths">{source.paths.map(p => <li key={p}>{p}</li>)}</ul>
        {connected.length === 0
          ? <p className="mute">No hay destinos conectados.</p>
          : (
            <div className="ftargets" role="group" aria-label="Destinos">
              {connected.map(t => {
                const plan = plans.get(t.id);
                const full = plan != null && !plan.refused && plan.copy.length === 0;
                return (
                  <label key={t.id} className={full ? 'full' : plan?.refused ? 'refused' : ''}>
                    <input type="checkbox" checked={picked.includes(t.id)} onChange={() => toggle(t.id)} />
                    <span className="fname">{deviceName(t)}</span>
                    <small>{status(t)}</small>
                  </label>
                );
              })}
            </div>
          )}
        <div className="dbtns">
          <button className="dbtn" onClick={onDone}>Volver</button>
          <button className="dbtn primary" disabled={busy || needing.length === 0} onClick={copy}>
            {needing.length === 0 && picked.length > 0 && !loading ? 'Ya lo tienen todo' : `Copiar${needing.length > 1 ? ` a ${needing.length}` : ''}`}
          </button>
        </div>
      </div>
    </div>
  );
}

/** Renombrar un favorito. */
export function RenameFavorite({ favorite, onDone, fail }: { favorite: Favorite; onDone: () => void; fail: (e: unknown) => void }) {
  const [name, setName] = useState(favorite.name);
  const [busy, setBusy] = useState(false);
  useEffect(() => {
    const keys = (e: KeyboardEvent) => { if (e.key === 'Escape') { e.stopImmediatePropagation(); onDone(); } };
    window.addEventListener('keydown', keys, true);
    return () => window.removeEventListener('keydown', keys, true);
  }, [onDone]);
  const save = () => {
    if (!name.trim() || name.trim() === favorite.name) { onDone(); return; }
    setBusy(true);
    api.updateFavorite(favorite.id, { name: name.trim() }).then(onDone).catch(fail).finally(() => setBusy(false));
  };
  return (
    <div className="modal" role="presentation" onMouseDown={e => e.target === e.currentTarget && onDone()}>
      <div className="dialog" role="dialog" aria-modal="true" aria-label={`Renombrar ${favorite.name}`}>
        <b>Renombrar favorito</b>
        <input autoCorrect="off" autoCapitalize="off" autoComplete="off" spellCheck={false} className="txtin" autoFocus
          value={name} maxLength={60} aria-label="Nombre" onChange={e => setName(e.target.value)}
          onKeyDown={e => { if (e.key === 'Enter' && !busy) save(); }} />
        <div className="dbtns">
          <button className="dbtn" onClick={onDone}>Volver</button>
          <button className="dbtn primary" disabled={busy || !name.trim()} onClick={save}>Guardar</button>
        </div>
      </div>
    </div>
  );
}
