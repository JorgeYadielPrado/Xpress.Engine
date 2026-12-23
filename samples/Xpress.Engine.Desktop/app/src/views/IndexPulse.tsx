import type { Target } from '../api';

/** ¿Se está indexando su dispositivo? (al conectarlo, el explorador lee sus carpetas) */
export const isIndexing = (t: Target) => !!t.device?.ahead && t.device.ahead.pending > 0;

/** El tooltip del icono: el suyo y, mientras indexa, cómo va. */
export function iconTip(t: Target, base: string): string {
  if (!isIndexing(t)) return base;
  const i = t.device!.ahead!;
  return `Indexando: ${i.folders} ${i.folders === 1 ? 'carpeta' : 'carpetas'} · ${i.pending} por leer\n${base}`;
}

/**
 * Una onda que sale del centro del icono del dispositivo mientras se indexa. Va dentro del botón del
 * icono y desaparece al terminar. No afecta a la copia.
 */
export function IndexPulse({ t }: { t: Target }) {
  return isIndexing(t) ? <span className="ipulse" aria-hidden="true" /> : null;
}
