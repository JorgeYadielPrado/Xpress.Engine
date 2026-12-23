import { api, type Favorite, type Recent, type SyncPreview } from './api';
import type { IconName } from './icons';
import { nameOf } from './paths';

/** Guarda un sitio al que se copia; si no, algo que se copia. */
export const isPlace = (f: Favorite) => f.device != null;

/** Icono de un favorito: carpeta con estrella si es de origen; disco o carpeta si es de destino. */
export const favoriteIcon = (f: Favorite): IconName => (!isPlace(f) ? 'folderStar' : f.folder ? 'folder' : 'disk');

/** Lo que dice el tooltip de un favorito. */
export function favoriteTip(f: Favorite): string {
  if (!isPlace(f)) {
    const lines = [f.name, ...f.paths];
    if (f.missing.length > 0) lines.push(`Ya no existe: ${f.missing.join(', ')}`);
    else lines.push('Clic: copiar a los destinos que elijas (nunca borra)');
    return lines.join('\n');
  }
  return [f.name, f.isAvailable ? 'Suelta aquí lo que quieras copiarle · clic: abrirlo' : 'No está conectado'].join('\n');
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

/** Lo tirado, para enseñarlo: su nombre, o el primero y cuántos más. */
export const recentName = ({ drop }: Recent) => drop.paths.length === 1 ? nameOf(drop.paths[0]) : `${nameOf(drop.paths[0])} y ${drop.paths.length - 1} más`;

/** Lo que dice el tooltip de una tirada reciente. */
export function recentTip(r: Recent): string {
  const to = r.drop.targets.map(t => t.name).join(', ') || 'sin destinos';
  const how = { copy: '', differences: ' · eliminar diferencias', mirror: ' · espejo', sync: ' · sincronizar' }[r.drop.mode];
  return [`${recentName(r)}${how}${r.drop.moved ? ' · movido' : ''}`, `A ${to}`, when(r.drop.at), ...r.drop.paths].join('\n');
}

/** A dónde y cómo fue, en una línea: «→ USB, SSD · espejo». */
export function recentLine(r: Recent): string {
  const to = r.drop.targets.map(t => t.name).join(', ') || 'sin destinos';
  const how = { copy: '', differences: ' · eliminar diferencias', mirror: ' · espejo', sync: ' · sincronizar' }[r.drop.mode];
  return `→ ${to}${how}${r.drop.moved ? ' · movido' : ''}`;
}

/** Por qué no se puede repetir tal cual, o null si se puede. */
export function recentProblem(r: Recent): string | null {
  if (r.drop.moved) return 'Se movió: el origen ya no está';
  if (!r.isAvailable) return 'El origen ya no está';
  if (r.targets.length === 0) return 'Ninguno de sus destinos está conectado';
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
  preview: targets => api.copyPreview({ paths: f.paths, targets }),
  copy: targets => api.copyFavorite(f.id, { targets }),
});

/** Una tirada reciente, para la ventanita: copiar sus rutas (nunca borra, sea cual fuera su modo). */
export const recentSource = (r: Recent): CopySource => {
  const { paths, onlyFiles } = r.drop;
  return {
    key: `recent-${r.drop.id}`, name: recentName(r), paths,
    preview: targets => api.copyPreview({ paths, targets, onlyFiles }),
    copy: targets => api.copy({ paths, targets, onlyFiles }),
  };
};
