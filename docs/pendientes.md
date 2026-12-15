# Pendientes del motor

## Cancelación en dispositivos lentos (fase 1.4)

Decisión del usuario: **cancelar espera siempre a que la cancelación sea real**. Lo que la app muestra
es lo que hay en el dispositivo: nada de dar por cancelado y seguir escribiendo o borrando por detrás.

Medido en macOS sobre una memoria FAT32 lenta (trozo aislado de 2 MB): cancelar tarda 1,4–3,8 s.
Cerrar y borrar el `.xpart` son milisegundos; la espera es la escritura en curso, que macOS bloquea
mientras dura el volcado periódico (16 MB, cada uno 2,5–3,3 s en esa memoria). Volcar en paralelo a
la escritura no lo evita (la escritura se bloquea igual) y se descartó.

El volcado cada 16 MB se queda fuera de Windows: sin él, el progreso llega al 100 % y espera al final
todo lo pendiente, y cerrar un fichero cancelado grabaría cientos de MB.

En Windows (tamaño final fijado al abrir) el `.xpart` se deja vacío antes de cerrarlo, para que FAT32 no
rellene con ceros el resto: **falta medirlo en Windows**.

## Velocidad de escritura en macOS

Aparcado a propósito: el límite (~1–2 MB/s con `fsync`) está en el camino de escritura de macOS,
no en el disco; en Windows con el mismo bloque se obtienen ~12 MB/s. No bloquea. Se retomará si
molesta en uso real.

## Drivers de destino: lo que aún no pasa por `ITargetDriver`

`ITargetDriver` ya lleva la escritura (`.xpart`, volcado, verificar, fecha, renombrar, abortar), la
sonda, la marca de sesión, el espacio libre, omitir idénticos al planificar (`Stat` en lote, fuera
del candado), la prueba de identidad al reenganchar, los parciales que quedaron y lo restaurado del
diario que ya está completo. Lo demás sigue en el sistema de ficheros y solo está disponible si el
driver declara `FileSystem` (si no, se rechaza con `DriverNoFileSystem`):

- **Índice del explorador** (`Explorer/DeviceIndex*`): el índice de fondo, la vigilancia y los
  borrados y copias hechos fuera. El explorador en sí ya pasa por `ITargetBrowser` (remoto y celular,
  este con caché de lo visto mientras copia); sin índice, la interfaz relee cada 5 s.
- Mover, Diferencias, Espejo, Sincronizar y quitar tirando ya pasan por el driver (`Stat` e
  `ITargetBrowser`). Sincronizar no mueve entre carpetas en un driver (`ITargetBrowser.Move` solo
  renombra dentro de la misma): copia el bueno y borra el viejo.
- **Diario**: guarda la raíz como texto; al restaurar crea drivers de carpeta. Un destino con otro
  driver vuelve cuando el cliente lo registra (`AddTarget(driver)`, por su marca).
- **`Resume.Checkpoint`**: no existe aún en `TargetConfig`. Cuando llegue, exigirá
  `WritesAtOffset` y se rechazará en `AddTarget` igual que `Unbuffered`.

## Teléfono: vigilar cambios con eventos WPD (descartado)

Para enterarse de lo que se borra o copia en el teléfono desde fuera, WPD avisa con eventos, pero solo
con la conexión abierta. Tenerla abierta es justo lo que impide al Explorador de Windows usar el
teléfono («El recurso solicitado ya está en uso»), así que se descarta: la app suelta el teléfono a los
`MtpDeviceProvider.IdleClose` (2 s) sin uso, y lo borrado desde fuera se nota al volver a mirar la carpeta.
