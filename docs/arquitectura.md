# Arquitectura

Cómo están hechos los motores de `src/` y por qué. Si vas a cambiar algo, empieza por aquí; las reglas que no se rompen están en
[`CLAUDE.md`](../CLAUDE.md).

## Los siete proyectos

| Proyecto | Qué hace | Conoce a |
|---|---|---|
| `Xpress.Engine.Copy` | Copia de unos orígenes a muchos destinos a la vez. Solo la BCL | nadie |
| `Xpress.Engine.Observer` | Avisa de lo que cambia en unas carpetas o en un disco, lo haga quien lo haga. Solo la BCL | nadie |
| `Xpress.Engine.Explorer` | Explorador de archivos sin interfaz, con varios paneles. Copia con el motor, por su API | `Copy`, `Observer` |
| `Xpress.Engine.Index` | Los nombres de discos enteros en memoria: buscar al momento, estén conectados o no. Solo la BCL | `Observer` |
| `Xpress.Engine.Convert` | Convierte vídeo y audio con FFmpeg, en procesos aparte. Solo la BCL | nadie |
| `Xpress.Engine.Devices` | Qué dispositivos hay (tipo, bus, identidad), los celulares por MTP y las carpetas de red | `Copy` |
| `Xpress.Engine.Server` | El ejecutable `xpress-engine-server`: la API HTTP, **la única puerta** | todos |

El motor de copia no sabe que existen los demás. La app (`samples/Xpress.Engine.Desktop`) es solo la interfaz: habla con el servidor.

## El motor de copia

### Un coordinador, sin candados

Todo el estado del motor tiene un único dueño, el coordinador (`Core/Coordinator.cs`), que atiende los mensajes **de uno en uno**. Por eso las
features no llevan candados y nunca se bloquean entre ellas.

```
 app ──▶ comando ─┐                    ┌─▶ hechos ──▶ reacciones de otras features (mismo turno)
                  ├─▶  coordinador  ───┤
 trabajadores ────┘   (un turno por    ├─▶ efectos ─▶ trabajadores (leer, escribir, mirar el disco)
   (contestan con     mensaje)         └─▶ esperas ─▶ turn.After (un solo temporizador)
    otro comando)
```

| Palabra | Qué es |
|---|---|
| **Comando** | Algo que se pide. Lo atiende una sola feature |
| **Hecho** | Algo que ya pasó. Pueden reaccionar varias, en el orden en que se apuntaron en `Composition` |
| **Efecto** | Trabajo de disco. Lo hace un trabajador fuera del coordinador y con plazo, y **siempre contesta** |
| **Turno** (`Turn`) | Lo que una feature puede hacer al atender un mensaje: publicar hechos, pedir efectos y programar esperas |

Una feature no usa otra: publica hechos y reacciona a los de las demás. Lo vigila `ArchitectureTests`.

### Carpetas

| Carpeta | Qué hay |
|---|---|
| raíz | `CopyEngine.cs`, la entrada, y `Composition.cs`, el único sitio que conoce todas las features |
| `Api/` | Lo que maneja quien usa el motor: `CopyTarget`, `CopyJob`, `CopyReader`, `EngineMemory`… |
| `Requests/` | Quien atiende lo que se pide desde fuera antes de que llegue al coordinador |
| `Contract/` | Opciones, eventos, foto, razones, ids y las interfaces que se enchufan |
| `Core/` | Coordinador, mensajes, turnos, esperas y tareas de fondo |
| `Model/` | Lo que un destino sabe de sí mismo: qué tiene, qué espera, cuánto le cabe |
| `Features/` | Una carpeta por función: sus mensajes, su estado, sus reglas puras y su trabajador |
| `Devices/` | Cómo se lee y se escribe en cada aparato (disco, driver) detrás de `IDevice` |
| `Platforms/` | Lo de cada sistema, solo aquí. `Platform.Current` se pregunta una vez, en `Composition` |
| `Resources/` | Los textos, en inglés y español |

### El camino de un fichero

1. **`Planning`** recorre lo tirado, decide dónde cae cada fichero y lo entrega en orden.
2. **`Admission`** lo hace entrar lote a lote: `Sync` mueve y borra lo que toque, `AlreadyThere` aparta lo repetido y `NoRoom` lo que no cabe.
3. **`Transfers`** lo pone en cola. Es la dueña de su ciclo de vida: solo hay un camino para terminar.
4. **`Dispatch`** decide qué se copia ahora: un turno por lector compartido y uno por destino que copia solo.
5. **`Pipeline`** lee y escribe: `.xpart`, comprobar y renombrar.
6. **`Inventory`** apunta lo entregado, **`Jobs`** cierra la tirada y **`Notify`** lo cuenta en eventos.

### Las demás features

| Feature | De qué es dueña |
|---|---|
| `Targets` | Los destinos registrados y quién es cada dispositivo |
| `Connection` | Si cada destino está; una sonda por destino, nunca una por fichero |
| `Marker` | Lo que lleva escrito cada destino: su uuid (`.xpress-device`), que no cambia nunca, y la marca de sesión, con su nota |
| `Pause` | La pausa de cada destino, la general y las paradas de dentro |
| `Changes` | El permiso para que otro (el explorador) toque un destino mientras se copia |
| `Failures`, `Retry` | Qué pasa cuando un intento falla; volver a copiar lo fallido |
| `Move` | Quitar un origen cuando todos sus destinos lo tienen |
| `Readers` | Cómo se lee cada disco de origen y quién le ayuda |
| `Memory` | Los topes de RAM y cuándo se devuelve al sistema |
| `Session`, `History` | Lo que se guarda para retomar; el historial de cada día |
| `Progress`, `WorkList` | La foto y las velocidades; la lista de cada destino |
| `KeepAwake`, `Watchdog` | Que el equipo no se duerma con trabajo; que nada se quede parado sin razón |

### Cómo se copia

- **Lectura compartida** (discos): un lector por volumen de origen lee cada fichero una vez y reparte los trozos, sin copiarlos, a todos los
  destinos. Cada destino escribe los suyos en orden, de uno en uno.
- **Lectura aislada** (memorias y celulares): el destino lee por su cuenta, con su trozo y su RAM. Uno lento no frena a los demás.
- **Desde un celular** (`IDriverSource`): hace una sola cosa a la vez, así que cada fichero se lee una vez para todos, también para los
  aislados, y nunca mientras se escribe en él; ocupado, espera su turno sin frenar lo demás. Solo se copia: no se mueve ni se borra nada de él.
  Si se desconecta no se le espera: lo suyo falla con `SourceDisconnected`.
- **Desde otro equipo:** es un origen más, con su dirección (`computer://id/disco/…`) y solo para leer. El otro da unas rutas y nada más se puede
  leer de él; cada fichero es una sola petición. Un tropiezo de la red sigue por el byte en que iba; si no se llega a él, se le espera como a un
  disco (`DriverAbilities.ComesBack`), sin gastar intentos. Si contesta que ya no deja, lo que queda falla.
- **Pequeños** (hasta 1 MB, en discos): cada disco los copia él mismo, enteros. Escribir varios a la vez en un disco mecánico es más lento.
- **Memoria:** antes de empezar, cada lectura reserva su RAM del techo. En `Bounded`, un fichero que no cabe entero va al paso de su destino más
  lento; en `Throughput`, los rápidos se adelantan. Lo que no se usa vuelve al sistema cada 5 s copiando y a los 2 s sin copiar.
- **Una sola cosa pesada por disco:** para borrar o mover en un destino, su escritura espera en el mismo byte y luego sigue. No se ve ni corta nada.
- **Pausa a mano:** espera en su byte. Solo se corta si otros necesitan su RAM o su lector.
- **Quién es el que vuelve:** manda su uuid (`.xpress-device`), que se le escribe una vez, vale en cualquier equipo y no cambia; con otro número de volumen, se lo copiaron de otro y no es él. Sin uuid, sus números de serie de volumen y de aparato juntos, o su marca. Si no se deja leer, no se da de alta y se vuelve a intentar: no es lo mismo que no tenerla. Sin marca, un celular
  se reconoce por su número de serie y su almacén; lo demás, por su identidad y ficheros suyos.
- **Nada espera sin plazo:** una operación de disco que no responde se abandona (`IoGuard`) y suelta lo suyo cuando vuelve.

## Valores por defecto

Fijos y pensados para equipos modestos. Están en `Contract/Options.cs`, `TargetConfig.cs` y `Memory.cs`.

| Ajuste | Por defecto | Qué es |
|---|---|---|
| **Motor** | | |
| `SharedChunk` | 7 MB (de 64 KB a 64 MB) | Trozo de la lectura compartida, uno para todos |
| `StallTimeout` | 30 s | Lo que se espera a un disco que no responde |
| `SessionMarkerValidity` | 24 h | Cuánto vale la marca que reconoce a un destino que vuelve |
| `KeepAwake` | sí | El equipo no se duerme mientras hay trabajo |
| `PauseLimit` | sin límite | Cuánto puede durar una pausa |
| **Una copia** | | |
| `Structure` | `NoStructure` | Qué carpetas se crean en el destino |
| `SkipIdentical` | sí, ±100 s | Omitir lo que ya está igual |
| `RepeatTolerance` | ±2 s | Margen de fecha para dar por repetido algo ya tirado |
| `Repeats` | `SkipAcrossDrops` | Qué se hace con lo repetido |
| `Conflicts` | `Replace` | Qué se hace si ya hay otro con ese nombre |
| `CopyEmptyFiles` | no | Copiar los ficheros vacíos |
| `Retries` | 2, tras 1 s y 3 s | Reintentos de un fichero |
| **Un destino** | | |
| `Read` | según el aparato | Disco, compartida; memoria y celular, aislada |
| `IsolatedRead` | trozo de 2 MB, 200 MB de RAM | Lo que lee por delante uno aislado |
| `WriteMode` | `Buffered` | Con la caché del sistema |
| `SmallFiles` | `Direct`, hasta 1 MB | Cómo van los pequeños |
| `KeepNoRoom` | sí | Lo que no cabe espera en su lista. Si no, se descarta |
| `AutoRequeueNoRoom` | sí | Lo que no cupo vuelve solo cuando hay sitio |
| `SessionMarker` | sí | Dejar la marca oculta `.xpress-session` en cuanto se conecta. Lleva la sesión y la nota del cliente (`DeviceNotes`), si puso alguna. También se le deja su uuid en `.xpress-device`. Si trae la de otra copia, esa se conserva hasta que se le copie algo. El alias no se escribe en él ni lo guarda el servidor: lo recuerda quien lo usa, por el uuid |
| **Memoria** | | |
| `Preset` · `Mode` · `Blocks` | `Advanced` · `Bounded` · `Managed` | |
| `ProcessRam` + `ExtraRam` | 512 MB + 256 MB | Por destino compartido |
| `KeepFreeRam` | 1 GB | Lo que la copia nunca ocupa |
| `SharedRam` | la del equipo − `KeepFreeRam` | Techo total |
| `LimitRam` | no | Usar siempre el tope por destino |
| **El índice** | | |
| `Rest` | 2 | Un disco se lee una carpeta cada vez, descansando estas veces lo trabajado |
| `Readers` | 4 | Carpetas que se leen a la vez cuando alguien pide leerlo otra vez |
| `HasTable` | ninguno | De qué discos entregan la tabla desde fuera; en el servidor, los NTFS si arranca con `--ntfs-tables` |
| `TablePatience` | 30 s | Cuánto se espera a que la entreguen antes de leer por carpetas |
| `UpdateEvery` · `SaveEvery` | 2 s · 30 min | Cuánto se juntan los cambios antes de mirarlos y antes de guardarlos. Al irse el disco y al cerrar se guarda siempre |
| `RereadEvery` | 1 h | Donde el sistema no avisa de los cambios (red), cada cuánto se lee entero |
| **Convertir** | | |
| `Parallel` | 2, hasta 8 | Cuántos a la vez |
| `Threads` | 1 | Hilos del procesador con que comprime cada uno; 0, todos. Con más tarda menos, pero el equipo va más cargado |
| `Readers` | 2, hasta 8 | Cuántos se miran a la vez al prepararlos |
| `StallTimeout` | 2 min | Sin avanzar ni gastar procesador, se da por atascado |
| `Format` | `Mp4` | Con `Auto`: H.264 y AAC en MP4, MKV y TS; MPEG-4 y MP3 en AVI; MPEG-2 y MP2 en MPG |
| `Width` · `Height` · `Fit` | los suyos · `Inside` | Nunca se agranda ni se deforma si no se pide |
| `Quality` · `Effort` | 70 · `Balanced` | La misma escala para todos los códecs; 70, donde ya no se nota la diferencia. `Balanced` va al ritmo rápido de cada compresor (`veryfast`, `p3`…); `Best` tarda mucho más |
| `NeverRaise` | sí | No pedir más tasa ni fotogramas de los que trae |
| `Acceleration` | `Auto` | La tarjeta, si de verdad funciona, para comprimir y para leer lo que al procesador le cuesta (HEVC, AV1, VP9); si falla con uno, se repite sin ella |
| Sonido | 160 kbps, 2 canales | Una pista, la del idioma preferido |
| Subtítulos · marca | ninguno | Pegados: letra blanca de 20 con borde negro de 2, sin sombra (`Shadow`) ni caja detrás (`Background`) |

## Explorador, observador y dispositivos

- **Explorador:** `Views/` (mirar, buscar, medir), `Changes/` (crear, renombrar, borrar), `Copies/` (pegar, quitar tirando), `Tools/` (comparar,
  repetidos, sumas, renombrar en grupo), `Devices/` (cada tipo de sitio) y `Contract/`. En modo virtual, mirar sale de la memoria: no toca el
  dispositivo. Lo largo es una operación que se sigue y se cancela.
  Copiar aparte (`Copies/ApartSender`) no pasa por la cola: escribe con la escritura del motor esperando, y no cuenta en nada.
- **Observador:** junta los avisos del sistema y los entrega por lotes.
- **Dispositivos:** `Detection/`, `Phones/`, `Network/` y `Platforms/`. Se pregunta a cada volumen con plazo: uno colgado no frena la lista.

## El índice

- **En memoria:** `Names/NameStore` guarda cada nombre como un número que dice en qué carpeta está, con todas las letras seguidas. Buscar es repasar
  ese bloque: más de un millón de nombres, 132 MB y menos de 50 ms por búsqueda (carpeta de usuario de un Mac M4 Pro, 24-12-2026).
- **Cada sitio se cuida solo** (`Places/Place`), en su propia tarea: enseña lo guardado al arrancar, lo lee otra vez por detrás, escucha los cambios
  con el observador y mira solo las carpetas que cambiaron. Un disco colgado solo se para a sí mismo.
- **Un disco que se va** se sigue buscando, marcado como no conectado, y al volver se reconoce aunque cambie de letra (nombre, formato y tamaño) y se
  lee otra vez. No se escribe nada en él.
- **Un disco que no se deja leer lo dice** (`Reading/DiskFault`, `PlaceInfo.Problem`): a la segunda lectura seguida que falla, o al acabar una con
  carpetas que el disco no dejó leer. Solo cuentan los errores del propio disco, no la falta de permiso ni lo que ya no está. Se quita al leerlo bien o
  si se va. En un disco NTFS leído por su tabla no se recorren carpetas: ahí solo se sabe si falla entero.
- **No molesta a la copia:** en cada disco se lee un solo sitio a la vez y, si se está copiando en él, va carpeta a carpeta con esperas
  (`IDiskTraffic`, que contesta el módulo de copiar).
- **No entra** lo oculto, lo del sistema ni los enlaces a carpetas; desde un disco no se pasa a otro montado dentro.
- **Un disco NTFS no se recorre** (`Reading/TableReader`, `Places/Deliveries`): la primera vez se recibe su tabla de nombres y después solo las carpetas
  que apunta su diario de cambios. Leerlos pide permisos de administrador y el servidor no los tiene, así que se los entrega otro programa: el sitio
  dice qué necesita (`needs`) y hasta dónde está al día (`stamp`). Si nadie se lo trae, o el disco no es NTFS, se lee por carpetas.
- **Leer por carpetas** va despacio a propósito, para no poner el disco al 100 %. A toda velocidad, 1,1 millones de nombres cuestan 6,8 s en ese Mac.
  Por hacer: en Linux, avisar cuando un disco tiene más carpetas de las que el sistema deja escuchar.

## Convertir

- **FFmpeg va en sus propios procesos**, con la prioridad más baja; mirar un fichero (ffprobe), con la normal, que es un
  momento y alguien lo espera. Si se cae o se cuelga, falla solo ese fichero. Se le pasa la orden dato a
  dato, sin comillas, y los subtítulos se copian antes con un nombre sencillo y en UTF-8: un nombre raro no la rompe.
- **Un fichero está hecho cuando se ha comprobado.** Se escribe en `<nombre>.xpart`; al acabar se mira que dure lo mismo que el original y tenga su
  imagen y su sonido, y solo entonces se le pone su nombre. El porcentaje nunca decide nada, y de un original cortado se dice y se entrega
  lo que hay, con «ERROR» al final del nombre.
- **La cola** (`Jobs/JobQueue`) se guarda en el disco, asegurada: tras un apagón sigue sola, y lo que iba empieza de cero. Si matan al motor,
  FFmpeg muere con él (en Windows, `Platforms/Windows/WindowsFamily`). Pausar detiene el proceso donde esté y deja su hueco a otro;
  cancelar vuelve cuando ya no queda nada suyo.
- **Lo que se prepara** (`Drafts/`) es una lista del motor, no de la interfaz. Pedir nunca espera: `DraftList` lo apunta, lo deja en un canal y
  `DraftReader` lo mira, de dos en dos (`Readers`). Se puede añadir mientras se mira lo anterior. Se guarda en el disco, y quien la mira recibe
  la lista una vez y luego solo lo que cambia.
- **La tarjeta gráfica** se prueba comprimiendo de verdad una muestra, no por su nombre.
- **Por hacer:** probarlo en Windows con NVIDIA, Intel y AMD.

## El servidor

Vertical: `Modules/<Módulo>/Features/<Función>/`, un fichero por ruta. Todo contesta con el mismo `Result` y lo que pasa se avisa por un canal
abierto. Sus reglas y sus rutas están en [`api.md`](api.md).

`XPRESS_DEMO_MBPS` y `XPRESS_DEMO_READ_MBPS` frenan la escritura y la lectura, para ver la app copiar despacio.

## Pruebas

| Dónde | Qué comprueba |
|---|---|
| `tests/Xpress.Engine.Copy.Tests/Scenarios` | Copias de verdad en carpetas temporales, byte a byte. `ChaosScenarios` mezcla todo; `NeverFallsScenarios`, que nada tumba el motor |
| `…/Features`, `…/Core` | Cada feature con el tiempo a mano |
| `…/Architecture` | Las reglas de este documento |
| `…/Performance` | Cuánto aguanta el coordinador |
| `RealDisconnectScenarios` | Con `XPRESS_REAL_DISCONNECT=1`, un disco de imagen que se arranca a mitad de copia |
| Los demás proyectos de `tests/` | El suyo; `Server.Tests` va por HTTP con dispositivos falsos y vigila el contrato y los textos |
