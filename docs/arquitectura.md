# Arquitectura

Cómo están hechos los motores de `src/` y por qué. Si vas a cambiar algo, empieza por aquí; las reglas que no se rompen están en
[`CLAUDE.md`](../CLAUDE.md).

## Los cinco proyectos

| Proyecto | Qué hace | Conoce a |
|---|---|---|
| `Xpress.Engine.Copy` | Copia de unos orígenes a muchos destinos a la vez. Solo la BCL | nadie |
| `Xpress.Engine.Observer` | Avisa de lo que cambia en unas carpetas o en un disco, lo haga quien lo haga. Solo la BCL | nadie |
| `Xpress.Engine.Explorer` | Explorador de archivos sin interfaz, con varios paneles. Copia con el motor, por su API | `Copy`, `Observer` |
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
- **Pequeños** (hasta 1 MB, en discos): cada disco los copia él mismo, enteros. Escribir varios a la vez en un disco mecánico es más lento.
- **Memoria:** antes de empezar, cada lectura reserva su RAM del techo. En `Bounded`, un fichero que no cabe entero va al paso de su destino más
  lento; en `Throughput`, los rápidos se adelantan. Lo que no se usa vuelve al sistema cada 5 s copiando y a los 2 s sin copiar.
- **Una sola cosa pesada por disco:** para borrar o mover en un destino, su escritura espera en el mismo byte y luego sigue. No se ve ni corta nada.
- **Pausa a mano:** espera en su byte. Solo se corta si otros necesitan su RAM o su lector.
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
| `AutoRequeueNoRoom` | sí | Lo que no cupo vuelve solo cuando hay sitio |
| `SessionMarker` | sí | Dejar la marca oculta `.xpress-session` |
| **Memoria** | | |
| `Preset` · `Mode` · `Blocks` | `Advanced` · `Bounded` · `Managed` | |
| `ProcessRam` + `ExtraRam` | 512 MB + 256 MB | Por destino compartido |
| `KeepFreeRam` | 1 GB | Lo que la copia nunca ocupa |
| `SharedRam` | la del equipo − `KeepFreeRam` | Techo total |
| `LimitRam` | no | Usar siempre el tope por destino |

## Explorador, observador y dispositivos

- **Explorador:** `Views/` (mirar, buscar, medir), `Changes/` (crear, renombrar, borrar), `Copies/` (pegar, quitar tirando), `Tools/` (comparar,
  repetidos, sumas, renombrar en grupo), `Devices/` (cada tipo de sitio) y `Contract/`. En modo virtual, mirar sale de la memoria: no toca el
  dispositivo. Lo largo es una operación que se sigue y se cancela.
- **Observador:** junta los avisos del sistema y los entrega por lotes.
- **Dispositivos:** `Detection/`, `Phones/`, `Network/` y `Platforms/`. Se pregunta a cada volumen con plazo: uno colgado no frena la lista.

## El servidor

Vertical: `Modules/Copy/Features/<Función>/`, un fichero por ruta. Todo contesta con el mismo `Result` y lo que pasa se avisa por un canal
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
