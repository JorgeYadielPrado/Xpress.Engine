import { useEffect, useState } from 'react';
import { api, type ClientPage } from '../api';
import { Icon } from '../icons';
import { qrPath } from '../qr';

/**
 * La página de solo lectura en la que los clientes ven desde el móvil cómo va su copia: una dirección por cada red de este equipo.
 * Abrirla la enciende si estaba apagada.
 */
export function ClientPageView({ fail }: { fail: (e: unknown) => void }) {
  const [page, setPage] = useState<ClientPage | null>(null);
  const [copied, setCopied] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [qr, setQr] = useState<string | null>(null);

  useEffect(() => {
    let alive = true;
    const load = () => api.clientPage().then(p => { if (alive) setPage(p); }).catch(() => { /* la siguiente vez */ });
    void load();
    // Las IP cambian si el equipo cambia de wifi.
    const timer = window.setInterval(load, 5000);
    return () => { alive = false; window.clearInterval(timer); };
  }, []);

  if (!page) return null;
  const copy = (text: string) => navigator.clipboard.writeText(text)
    .then(() => { setCopied(text); window.setTimeout(() => setCopied(c => (c === text ? null : c)), 1500); })
    .catch(fail);
  const open = (address: string) => {
    if (busy) return;
    setBusy(true);
    api.openClientPage(address).then(setPage).catch(fail).finally(() => setBusy(false));
  };
  const state = page.running ? { cls: 'ok', label: 'Encendida', tip: `Encendida en el puerto ${page.port}. Si un móvil no la abre, el cortafuegos tiene que dejar pasar ese puerto.` }
    : page.enabled && page.problem ? { cls: 'bad', label: 'No se pudo abrir', tip: page.problem }
      : { cls: 'mute', label: 'Apagada', tip: 'Apagada. «Abrir» la enciende.' };

  return (
    <div className="page wide">
      <h2>Página para clientes <span className={`netdot ${state.cls}`} role="img" aria-label={state.label} data-tip={state.tip}>●</span></h2>
      <p className="mute">Solo lectura: tus clientes ven desde el móvil cómo va su copia, si están en la misma red.</p>
      {page.addresses.length === 0
        ? <p className="mute">Sin red: conecta este equipo a la wifi o al cable.</p>
        : (
          <table className="devtable addrtable">
            <thead><tr><th>Dirección</th></tr></thead>
            <tbody>
              {page.addresses.map(ip => {
                const url = `http://${ip}:${page.port}/`;
                return (
                  <tr key={ip} className="static">
                    <td>
                      <span className="addr">
                        <span className="ip">{url}</span>
                        <button className="ib" aria-label={`Copiar ${url}`} data-tip={copied === url ? 'Copiada' : 'Copiar'} onClick={() => copy(url)}>
                          <Icon name={copied === url ? 'check' : 'files'} size={13} />
                        </button>
                        <button className="ib" aria-label={`Código QR de ${url}`} data-tip="Código QR para abrirla con el móvil" onClick={() => setQr(url)}>
                          <Icon name="qr" size={13} />
                        </button>
                        <button className="ib" disabled={busy} aria-label={`Abrir ${url}`} data-tip="Abrir" onClick={() => open(ip)}>
                          <Icon name="external" size={13} />
                        </button>
                      </span>
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        )}
      {qr && <QrDialog url={qr} on={page.running} onClose={() => setQr(null)} />}
    </div>
  );
}

/** El QR de la página para clientes, para que un cliente la abra apuntando con la cámara del móvil. */
function QrDialog({ url, on, onClose }: { url: string; on: boolean; onClose: () => void }) {
  const { path, size } = qrPath(url);
  useEffect(() => {
    const keys = (e: KeyboardEvent) => { if (e.key === 'Escape') { e.stopImmediatePropagation(); onClose(); } };
    window.addEventListener('keydown', keys, true);
    return () => window.removeEventListener('keydown', keys, true);
  }, [onClose]);
  return (
    <div className="modal" role="presentation" onMouseDown={e => e.target === e.currentTarget && onClose()}>
      <div className="dialog qrdialog" role="dialog" aria-modal="true" aria-label="Código QR de la página para clientes">
        <svg viewBox={`-4 -4 ${size + 8} ${size + 8}`} role="img" aria-label={`Código QR de ${url}`} shapeRendering="crispEdges">
          <rect x={-4} y={-4} width={size + 8} height={size + 8} fill="#fff" />
          <path d={path} fill="#000" />
        </svg>
        <span className="ip">{url}</span>
        {!on && <small className="mute">La página está apagada: «Abrir» la enciende.</small>}
        <div className="dbtns"><button className="dbtn primary" autoFocus onClick={onClose}>Cerrar</button></div>
      </div>
    </div>
  );
}
