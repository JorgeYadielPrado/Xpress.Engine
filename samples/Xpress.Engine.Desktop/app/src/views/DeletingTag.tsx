import { api, type Target } from '../api';
import { Icon } from '../icons';

/** «Borrando 34 de 120» con su botón para cancelar, mientras el destino borra. */
export function DeletingTag({ t, onError }: { t: Target; onError?: (e: Error) => void }) {
  const d = t.deleting;
  if (!d) return null;
  return (
    <span className="deltag" role="status">
      Borrando {d.files.toLocaleString('es')} de {d.total.toLocaleString('es')}{d.queued > 0 ? ` (+${d.queued} en cola)` : ''}
      <button className="ib stopdel" aria-label="Cancelar el borrado" onClick={e => { e.stopPropagation(); api.cancelOperations(d.operations).catch(err => onError?.(err)); }}
        onDoubleClick={e => e.stopPropagation()} data-tip="Para el borrado: lo ya borrado se queda borrado"><Icon name="x" size={12} /></button>
    </span>
  );
}
