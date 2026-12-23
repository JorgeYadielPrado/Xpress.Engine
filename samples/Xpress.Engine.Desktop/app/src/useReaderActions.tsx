import { useState, type ReactNode } from 'react';
import { api, type Device, type Reader, type ReaderHelper, type SwitchReaderResult } from './api';
import { Confirm } from './Confirm';
import { deviceName, volumeName } from './model';

/**
 * Las acciones de lector que comparten los botones de abajo y el menú contextual de la lista de
 * lectores: cambiar de lector y ayudantes, con sus avisos si el engine dice que no.
 */
export function useReaderActions(devices: Device[], fail: (e: unknown) => void) {
  const nameOf = (r: Reader) => volumeName(devices, r.volume);
  const [busy, setBusy] = useState(false);
  const [refused, setRefused] = useState<{ reader: string; to: string; result: SwitchReaderResult } | null>(null);
  const [helpRefused, setHelpRefused] = useState<string | null>(null);

  const switchTo = (r: Reader, d: Device) => {
    setBusy(true);
    api.switchReader(r.id, d.root)
      .then(result => { if (!result.switched) setRefused({ reader: nameOf(r), to: deviceName(d), result }); })
      .catch(fail)
      .finally(() => setBusy(false));
  };
  const help = (r: Reader, d: Device) => {
    api.helpReader(r.id, d.root)
      .catch(e => setHelpRefused(`${deviceName(d)} no puede ayudar a ${nameOf(r)}: ${e instanceof Error ? e.message : String(e)}`));
  };
  const unhelp = (r: Reader, h: ReaderHelper) => { api.unhelpReader(r.id, h.volume).catch(fail); };

  const dialogs: ReactNode = <>
    {helpRefused && (
      <Confirm info text="No se añadió el ayudante" detail={helpRefused} yes="Entendido"
        onYes={() => setHelpRefused(null)} onNo={() => setHelpRefused(null)} />
    )}
    {refused && (
      <Confirm info
        text="No se cambió el lector"
        detail={`En ${refused.to} faltan ${refused.result.missing.length} de los ficheros pendientes (o tienen otro tamaño). Sigue leyendo de ${refused.reader}.`}
        yes="Entendido"
        onYes={() => setRefused(null)}
        onNo={() => setRefused(null)} />
    )}
  </>;

  return { busy, switchTo, help, unhelp, dialogs };
}
