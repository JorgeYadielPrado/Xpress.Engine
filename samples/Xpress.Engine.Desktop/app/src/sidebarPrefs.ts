import { useEffect, useState } from 'react';

/**
 * Ancho mínimo de la ventana para la barra lateral con textos. Por debajo, la barra de iconos de
 * siempre, aunque los textos estén elegidos: en una ventana estrecha le quitarían sitio a la lista.
 */
export const SIDEBAR_TEXT_MIN_WIDTH = 600;
/** Ancho de la barra con textos: entre estos dos, arrastrando su borde. */
export const SIDEBAR_MIN = 160;
export const SIDEBAR_MAX = 300;

const KEY = 'sidebarTexts';
const EVENT = 'xpress:sidebar';

/** Se eligieron los textos (en la barra o en Configuración). Por defecto, no: la barra de iconos. */
export function useSidebarTexts(): [boolean, (on: boolean) => void] {
  const [on, setOn] = useState(() => localStorage.getItem(KEY) === '1');
  useEffect(() => {
    const sync = () => setOn(localStorage.getItem(KEY) === '1');
    window.addEventListener(EVENT, sync);
    return () => window.removeEventListener(EVENT, sync);
  }, []);
  const set = (value: boolean) => {
    if (value) localStorage.setItem(KEY, '1'); else localStorage.removeItem(KEY);
    window.dispatchEvent(new Event(EVENT));
  };
  return [on, set];
}

/** La ventana es lo bastante ancha para los textos. Se mira ya al pintar la primera vez: sin parpadeo. */
export function useWideWindow(): boolean {
  const query = `(min-width: ${SIDEBAR_TEXT_MIN_WIDTH}px)`;
  const [wide, setWide] = useState(() => window.matchMedia(query).matches);
  useEffect(() => {
    const media = window.matchMedia(query);
    const change = () => setWide(media.matches);
    media.addEventListener('change', change);
    return () => media.removeEventListener('change', change);
  }, [query]);
  return wide;
}

/** Ancho elegido de la barra con textos (recordado en este equipo). */
export function savedSidebarWidth(): number {
  const n = Number(localStorage.getItem('sidebarWidth'));
  return Number.isFinite(n) && n >= SIDEBAR_MIN && n <= SIDEBAR_MAX ? n : 200;
}

/** Secciones plegadas de la barra con textos. */
export function savedFolded(): string[] {
  try { const v = JSON.parse(localStorage.getItem('sidebarFolded') ?? '[]'); return Array.isArray(v) ? v : []; } catch { return []; }
}

/** Cuántas tiradas recientes se ven en la barra (las demás, en Hoy). */
export const RECENT_COUNTS = [5, 10, 15, 20] as const;
const RECENT_KEY = 'recentCount';
const RECENT_EVENT = 'xpress:recent-count';
const savedRecentCount = () => {
  const n = Number(localStorage.getItem(RECENT_KEY));
  return (RECENT_COUNTS as readonly number[]).includes(n) ? n : 10;
};

/** Cuántas recientes ver (en Configuración); por defecto, 10. */
export function useRecentCount(): [number, (n: number) => void] {
  const [count, setCount] = useState(savedRecentCount);
  useEffect(() => {
    const sync = () => setCount(savedRecentCount());
    window.addEventListener(RECENT_EVENT, sync);
    return () => window.removeEventListener(RECENT_EVENT, sync);
  }, []);
  const set = (n: number) => { localStorage.setItem(RECENT_KEY, String(n)); window.dispatchEvent(new Event(RECENT_EVENT)); };
  return [count, set];
}
