import { useState } from 'react';
import { api, ApiError, formatBytes, formatTime, formatWhen, type SavedSession, type Session } from './api';
import { Confirm } from './Confirm';
import { Icon } from './icons';
import { nameOf } from './paths';

const nameIn = (d: Session['devices'][number]) => d.name ?? nameOf(d.root);
const plural = (n: number, one: string, many: string) => `${n} ${n === 1 ? one : many}`;

/** «2 dispositivos, 37 ficheros (4.2 GB)». */
function sessionSummary(s: Session) {
  return `${plural(s.devices.length, 'dispositivo', 'dispositivos')}, ${plural(s.files, 'fichero', 'ficheros')} (${formatBytes(s.bytes)})`;
}

/** Nombre propuesto: la fecha y los dispositivos, sin caracteres que no valen en un nombre de fichero. */
function defaultName(s: Session) {
  const d = new Date(s.savedAt);
  const pad = (n: number) => String(n).padStart(2, '0');
  const date = `${pad(d.getDate())}-${pad(d.getMonth() + 1)}-${d.getFullYear()} ${formatTime(d).replace(':', '.')}`;
  return `${date} ${s.devices.map(nameIn).join(', ')}`.replace(/[\\/:*?"<>|]/g, '').replace(/\s+/g, ' ').trim().slice(0, 80);
}

/**
 * La copia que quedó sin terminar la vez anterior (se fue la luz, se apagó el equipo o se cerró la
 * app copiando). Se pregunta sin bloquear: continuar, guardarla con un nombre para más tarde o descartarla.
 */
export function RecoveryBar({ recovery, onDone, fail }: {
  recovery: Session;
  onDone: () => void;
  fail: (e: unknown) => void;
}) {
  const [saving, setSaving] = useState(false);
  const [name, setName] = useState(() => defaultName(recovery));
  const [ask, setAsk] = useState<'discard' | 'replace' | null>(null);
  const [busy, setBusy] = useState(false);

  const run = (action: () => Promise<unknown>) => {
    setBusy(true);
    action().then(onDone).catch(fail).finally(() => setBusy(false));
  };
  const save = (replace = false) => {
    setBusy(true);
    api.saveUnfinished(name, replace)
      .then(onDone)
      .catch(e => { if (e instanceof ApiError && e.status === 409) setAsk('replace'); else fail(e); })
      .finally(() => setBusy(false));
  };
  const names = recovery.devices.map(d => `${nameIn(d)}: ${plural(d.files, 'fichero', 'ficheros')}`).join('\n');

  return (
    <div className="recovery" role="status">
      <Icon name="alert" size={15} />
      {saving ? <>
        <input autoCorrect="off" autoCapitalize="off" autoComplete="off" spellCheck={false} className="txtin rname" autoFocus value={name} maxLength={80} aria-label="Nombre de la sesión"
          onChange={e => setName(e.target.value)}
          onKeyDown={e => { if (e.key === 'Enter' && name.trim()) save(); if (e.key === 'Escape') setSaving(false); }} />
        <span className="grow" />
        <button className="dbtn" onClick={() => setSaving(false)}>Volver</button>
        <button className="dbtn primary" disabled={busy || !name.trim()} onClick={() => save()}>Guardar</button>
      </> : <>
        <span className="rtext" data-tip={names}>
          <b>Copia sin terminar del {formatWhen(recovery.savedAt)}</b> <span>{sessionSummary(recovery)}</span>
        </span>
        <span className="grow" />
        <button className="dbtn" disabled={busy} onClick={() => setAsk('discard')}>Descartar</button>
        <button className="dbtn" disabled={busy} onClick={() => setSaving(true)}>Guardar para después</button>
        <button className="dbtn primary" disabled={busy} data-tip="Cada dispositivo sigue en cuanto se conecta"
          onClick={() => run(api.continueUnfinished)}>Continuar</button>
      </>}
      {ask === 'discard' && (
        <Confirm text="¿Descartar la copia sin terminar?"
          detail={`No se copiará lo que faltaba (${sessionSummary(recovery)}). Lo que ya se copió se queda en los dispositivos.`}
          yes="Descartar" onYes={() => { setAsk(null); run(api.discardUnfinished); }} onNo={() => setAsk(null)} />
      )}
      {ask === 'replace' && (
        <Confirm text={`Ya hay una sesión guardada como «${name.trim()}»`} detail="Si la reemplazas, esa se pierde."
          yes="Reemplazar" onYes={() => { setAsk(null); save(true); }} onNo={() => setAsk(null)} />
      )}
    </div>
  );
}

/** Las sesiones guardadas con nombre: se cargan para continuarlas o se borran. */
export function SavedSessions({ sessions, onChange, fail }: {
  sessions: SavedSession[];
  onChange: () => void;
  fail: (e: unknown) => void;
}) {
  const [remove, setRemove] = useState<SavedSession | null>(null);
  if (sessions.length === 0) return null;
  return (
    <>
      <h2>Sesiones guardadas</h2>
      <div className="devlist sessions">
        {sessions.map(({ name, session: s }) => (
          <div className="dev" key={name}>
            <Icon name="save" size={16} />
            <div className="dinfo">
              <span>{name}</span>
              <small>{formatWhen(s.savedAt)} · {sessionSummary(s)} · {s.devices.map(nameIn).join(', ')}</small>
            </div>
            <button className="ib danger" data-tip="Borrar" aria-label={`Borrar ${name}`} onClick={() => setRemove({ name, session: s })}><Icon name="trash" size={14} /></button>
            <button className="dbtn" data-tip="Continuar esta sesión: cada dispositivo sigue en cuanto se conecta"
              onClick={() => api.continueSession(name).then(onChange).catch(fail)}>Cargar</button>
          </div>
        ))}
      </div>
      {remove && (
        <Confirm text={`¿Borrar la sesión «${remove.name}»?`} detail={`Ya no se podrá cargar (${sessionSummary(remove.session)}).`}
          yes="Borrar" onYes={() => { const n = remove.name; setRemove(null); api.deleteSession(n).then(onChange).catch(fail); }}
          onNo={() => setRemove(null)} />
      )}
    </>
  );
}
