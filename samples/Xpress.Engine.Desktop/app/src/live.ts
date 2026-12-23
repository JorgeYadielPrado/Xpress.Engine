import { useEffect, useMemo, useState } from 'react';
import { BASE, type LiveNews, type Snapshot, type Target } from './api';
import { samePath } from './paths';

/** Una línea del registro. */
export interface FeedItem { seq: number; at: string; level: 'ok' | 'bad' | 'warn' | 'mute' | 'acc'; text: string }

/** El color de cada cosa que cuenta el motor; lo que no está, va en gris. */
const levels: Record<string, FeedItem['level']> = {
  FileCompleted: 'ok', TargetReconnected: 'ok',
  FileFailed: 'bad', ItemFailed: 'bad',
  FileRetrying: 'warn', FileRequeued: 'warn', FilesNoRoom: 'warn', SourceKept: 'warn', TargetDisconnected: 'warn', TargetSlow: 'warn',
  SourceAvailability: 'warn', PauseExpired: 'warn', ReconnectAmbiguous: 'warn', DuplicateIdentity: 'warn', HelperStopped: 'warn',
  NoRoomRequeued: 'acc', FailedRequeued: 'acc', FileMoved: 'acc', SessionFound: 'acc', EngineRecovered: 'acc', ReaderSwitched: 'acc', JobFinished: 'acc',
};

const folderListeners = new Set<(folders: string[]) => void>();
/** Avisa de las carpetas que cambian, de las que se pidieron con `api.watch`. */
export function onFoldersChanged(listener: (folders: string[]) => void): () => void {
  folderListeners.add(listener);
  return () => { folderListeners.delete(listener); };
}

let seq = 0;

/** El canal en vivo: la foto entera al abrirlo y, después, solo lo que cambia. Si se corta, se abre otra vez. */
export function useLive(): { snapshot?: Snapshot; feed: FeedItem[]; online: boolean } {
  const [snapshot, setSnapshot] = useState<Snapshot>();
  const [feed, setFeed] = useState<FeedItem[]>([]);
  const [online, setOnline] = useState(true);
  useEffect(() => {
    let channel: EventSource | undefined;
    let timer: number | undefined;
    const open = () => {
      channel = new EventSource(`${BASE}/live`);
      channel.onmessage = message => {
        const news = JSON.parse(message.data as string) as LiveNews;
        setOnline(true);
        if (news.snapshot) setSnapshot(news.snapshot);
        if (news.happened.length > 0) {
          const items = news.happened.map(h => ({ seq: ++seq, at: h.at, level: levels[h.kind] ?? 'mute', text: h.text }));
          setFeed(before => [...items.reverse(), ...before].slice(0, 300));
        }
        if (news.changedFolders.length > 0) folderListeners.forEach(tell => tell(news.changedFolders));
      };
      channel.onerror = () => {
        channel?.close();
        setOnline(false);
        timer = window.setTimeout(open, 1000);
      };
    };
    open();
    return () => { channel?.close(); clearTimeout(timer); };
  }, []);
  return { snapshot, feed, online };
}

const busy = (t: Target) => t.state === 'copy' || t.state === 'queued' || t.state === 'paused';

/** Los destinos que se enseñan, con su dispositivo y lo que se borra en ellos. Uno oculto, solo con trabajo. */
export function useTargets(snapshot?: Snapshot): Target[] {
  return useMemo(() => (snapshot?.targets ?? []).map((t): Target => {
    const root = t.root.replace(/[\\/]+$/, '');
    const deletes = snapshot!.operations.filter(o => (o.kind === 'delete' || o.kind === 'recycle' || o.kind === 'remove')
      && o.paths.some(p => samePath(p, root) || p.startsWith(`${root}/`) || p.startsWith(`${root}\\`)));
    const now = deletes.find(o => o.state === 'running') ?? deletes[0];
    return {
      ...t,
      device: snapshot!.devices.find(d => d.target === t.id),
      deleting: now && { files: now.files, total: now.total, queued: deletes.length - 1, operations: deletes.map(o => o.id) },
    };
  }).filter(t => t.device?.visible !== false || busy(t)), [snapshot]);
}
