import { api, type TargetView } from '../api';

/** «Borrando 34 de 120» con su botón para cancelar, mientras el destino borra. */
export function DeletingTag({ t, onError }: { t: TargetView; onError?: (e: Error) => void }) {
  const d = t.deleting;
  if (!d) return null;
  return (
    <span className="deltag" role="status">
      Borrando {d.files.toLocaleString('es')} de {d.total.toLocaleString('es')}{d.queued > 0 ? ` (+${d.queued} en cola)` : ''}
      <button className="link" onClick={e => { e.stopPropagation(); api.cancelDelete(t.id).catch(err => onError?.(err)); }}
        onDoubleClick={e => e.stopPropagation()} data-tip="Para el borrado: lo ya borrado se queda borrado">Cancelar</button>
    </span>
  );
}
