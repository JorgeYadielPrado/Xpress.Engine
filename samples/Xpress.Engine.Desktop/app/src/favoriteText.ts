import { api, type Favorite, type Recent, type SyncPreview } from './api';
import type { IconName } from './icons';

/** Icono de un favorito: carpeta con estrella si es de origen; disco o carpeta si es de destino. */
export const favoriteIcon = (f: Favorite): IconName => (f.kind === 'source' ? 'folderStar' : f.folder ? 'folder' : 'disk');

/** Lo que dice el tooltip de un favorito. */
export function favoriteTip(f: Favorite): string {
  if (f.kind === 'source') {
    const lines = [f.name, ...f.paths];
    if (f.missing.length > 0) lines.push(`Ya no existe: ${f.missing.join(', ')}`);
    else lines.push('Clic: copiar a los destinos que elijas (nunca borra)');
    return lines.join('\n');
  }
  return [f.name, f.available ? 'Suelta aquí lo que quieras copiarle · clic: abrirlo' : 'No está conectado'].join('\n');
}

/** Cuándo, para leerlo de un vistazo: «hace 5 min», «ayer 18:30»… */
export function when(iso: string): string {
  const at = new Date(iso);
  const minutes = Math.round((Date.now() - at.getTime()) / 60000);
  if (minutes < 1) return 'ahora';
  if (minutes < 60) return `hace ${minutes} min`;
  const time = at.toLocaleTimeString('es', { hour: '2-digit', minute: '2-digit' });
  const days = Math.floor((new Date().setHours(0, 0, 0, 0) - new Date(at).setHours(0, 0, 0, 0)) / 86400000);
  return days === 0 ? time : days === 1 ? `ayer ${time}` : `${at.toLocaleDateString('es', { day: 'numeric', month: 'short' })} ${time}`;
}

/** Lo que dice el tooltip de una tirada reciente. */
export function recentTip(r: Recent): string {
  const to = r.targets.map(t => t.name).join(', ') || 'sin destinos';
  const how = { copy: '', differences: ' · eliminar diferencias', mirror: ' · espejo', sync: ' · sincronizar' }[r.mode];
  return [`${r.name}${how}${r.moved ? ' · movido' : ''}`, `A ${to}`, when(r.at), ...r.paths].join('\n');
}

/** A dónde y cómo fue, en una línea: «→ USB, SSD · espejo». */
export function recentLine(r: Recent): string {
  const to = r.targets.map(t => t.name).join(', ') || 'sin destinos';
  const how = { copy: '', differences: ' · eliminar diferencias', mirror: ' · espejo', sync: ' · sincronizar' }[r.mode];
  return `→ ${to}${how}${r.moved ? ' · movido' : ''}`;
}

/** Por qué no se puede repetir tal cual, o null si se puede. */
export function recentProblem(r: Recent): string | null {
  if (r.moved) return 'Se movió: el origen ya no está';
  if (!r.available) return 'El origen ya no está';
  if (!r.targets.some(t => t.targetId != null)) return 'Ninguno de sus destinos está conectado';
  return null;
}

/** Lo que se copia desde la ventanita: un favorito de origen o una tirada reciente. */
export interface CopySource {
  /** Para distinguir una de otra (la vista previa se pide otra vez si cambia). */
  key: string;
  name: string;
  paths: string[];
  /** Lo que copiaría en cada destino (solo lo que falta o cambió). */
  preview: (targetIds: number[]) => Promise<SyncPreview[]>;
  copy: (targetIds: number[]) => Promise<unknown>;
}

/** Un favorito de origen, para la ventanita. */
export const favoriteSource = (f: Favorite): CopySource => ({
  key: `fav-${f.id}`, name: f.name, paths: f.paths,
  preview: ids => api.previewFavorite(f.id, ids),
  copy: ids => api.copyFavorite(f.id, { targetIds: ids }),
});

/** Una tirada reciente, para la ventanita: copiar sus rutas (nunca borra, sea cual fuera su modo). */
export const recentSource = (r: Recent): CopySource => ({
  key: `recent-${r.id}`, name: r.name, paths: r.paths,
  preview: ids => api.copyPreview(r.paths, ids, r.onlyFiles, 'copy'),
  copy: ids => api.copy(r.paths, ids, r.onlyFiles),
});
