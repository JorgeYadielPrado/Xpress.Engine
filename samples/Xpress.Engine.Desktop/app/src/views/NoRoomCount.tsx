import { formatBytes, type Target } from '../api';

/**
 * «63 no caben», en amarillo, junto a los ficheros, el espacio y el tiempo: hay ficheros de este
 * destino que no cupieron en su espacio libre. Están en su lista de trabajo y entran solos cuando hay
 * sitio. Nada si no hay ninguno.
 */
export function NoRoomCount({ t }: { t: Target }) {
  if (!t.files.noRoom) return null;
  const files = `${t.files.noRoom} fichero${t.files.noRoom === 1 ? '' : 's'}`;
  return (
    <span className="nroom" data-tip={`${files} (${formatBytes(t.files.bytesNoRoom)}) no caben en el espacio libre\nEstán en su lista de trabajo, en «No caben»\nEntran solos cuando haya sitio`}>
      {t.files.noRoom} no caben
    </span>
  );
}
