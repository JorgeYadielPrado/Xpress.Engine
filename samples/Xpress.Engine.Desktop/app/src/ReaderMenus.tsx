import { formatBytes, type Device, type Reader, type ReaderHelper } from './api';
import { Icon } from './icons';
import { deviceName, kindIcon, volumeName } from './model';
import { samePath } from './paths';

/** Menús de lector que comparten los botones de abajo y el clic derecho de la lista de lectores. */

function DeviceChoice({ device, onPick }: { device: Device; onPick: () => void }) {
  return (
    <button role="menuitem" onClick={onPick}>
      <Icon name={kindIcon(device.kind)} size={14} />
      <span><b>{deviceName(device)}</b><small>{formatBytes(device.totalBytes - device.freeBytes)} ocupados</small></span>
    </button>
  );
}

/** Contenido del menú «Cambiar lector»: los otros discos conectados. */
export function SwitchChoices({ reader, devices, onPick }: {
  reader: Reader; devices: Device[]; onPick: (d: Device) => void;
}) {
  const others = devices.filter(d => !samePath(d.root, reader.volume));
  return <>
    <div className="mhead">{volumeName(devices, reader.volume)}: leer lo pendiente desde…</div>
    {others.length === 0 && <div className="mempty">No hay otro disco conectado.</div>}
    {others.map(d => <DeviceChoice key={d.id} device={d} onPick={() => onPick(d)} />)}
  </>;
}

/** Contenido del menú «Ayudar a lector»: discos que pueden ayudar y los que ya ayudan. */
export function HelpChoices({ reader, devices, onPick, onUnhelp }: {
  reader: Reader; devices: Device[]; onPick: (d: Device) => void; onUnhelp: (h: ReaderHelper) => void;
}) {
  const used = [reader.volume, ...reader.helpers.map(h => h.volume)];
  const others = devices.filter(d => !used.some(u => samePath(u, d.root)));
  return <>
    <div className="mhead">¿Quién ayuda a {volumeName(devices, reader.volume)}?</div>
    {others.length === 0 && <div className="mempty">No hay otro disco conectado.</div>}
    {others.map(d => <DeviceChoice key={d.id} device={d} onPick={() => onPick(d)} />)}
    {reader.helpers.length > 0 && <>
      <div className="mhead">Ayudan ahora</div>
      {reader.helpers.map(h => (
        <button key={h.folder} role="menuitem" onClick={() => onUnhelp(h)}>
          <Icon name="x" size={14} />
          <span><b>Quitar {volumeName(devices, h.volume)}</b></span>
        </button>
      ))}
    </>}
  </>;
}
