# Motor de copia nuevo: crítica a fondo y plan por fases

## 0. Contexto

`Xpress.Engine.Copy` funciona, pero no es mantenible. Se pidió revisar con ojo crítico el estudio
`docs/refactor-engine-copy/rehacer-motor-copy-arquitectura-solid.md` (3.400 líneas) y el propio
motor (que escribí yo), y armar un plan por fases para un motor que haga **lo mismo que hoy**, con
responsabilidades y features separadas, y con los flujos vistos como los vive el usuario.

Decisiones ya tomadas:
- No se quitan features del motor ni se crean proyectos por cada cosa: se separan **dentro**.
- **Motor nuevo en un proyecto nuevo**, no una transformación del actual (justificado en §4.1).
  El actual es solo el **oráculo**: sus 390 tests y la app.
- `src/Xpress.Engine.Copier` (lo que empezó el agente con el estudio) **no se usa** (ver §2.9).
- La API pública y el HTTP se rediseñan **después** del interior.

Estado: plan aprobado el 20 de diciembre de 2026. Sustituye como guía a
`rehacer-motor-copy-arquitectura-solid.md`, que queda solo como antecedente criticado en §2.

## Veredicto en cinco líneas

1. El motor actual no tiene arquitectura: tiene **un objeto dios** (`CopyEngine`, 170 métodos en
   19 parciales) y **tres bolsas de estado** (`Target`, `TargetWork`, `CopyJob`) que toca todo el mundo.
2. La coordinación es **manual**: quien cambia algo tiene que acordarse de avisar a 6–12 sitios.
3. El estudio diagnostica bien pero **receta lo mismo con otro nombre**: el mismo estado global, el
   mismo candado y los mismos 13 pasos al terminar un fichero, ahora detrás de ~30 interfaces.
4. Lo que de verdad simplifica es cambiar el **modelo de ejecución**: un único dueño del estado que
   recibe comandos y publica hechos, y features que reaccionan a hechos sin llamarse entre sí.
5. Se construye **por features verticales**, cada una probada contra los mismos escenarios que el
   motor viejo (oráculo diferencial), no por capas horizontales que no copian un byte hasta el final.

---

## 1. Crítica del motor actual (mi código)

### 1.1. Un objeto dios que además se implementa a sí mismo como interfaz

- `CopyEngine` = **170 métodos** en 19 parciales (`Core/`, `Planning/`, `Reading/`, `Jobs/`…).
- Implementa `ICopyEngine` (16 miembros), `IReconnectHost`, `ITelemetryHost` y, por el explorador,
  `IExplorerHost` (16). Son interfaces «a la medida de quien me llama»: no abstraen nada, solo
  esconden que todo vuelve al mismo objeto.
- Los «servicios» (`SharedReader`, `IsolatedWorker`, `Target`, `CopyJob`) guardan `_engine` y le
  llaman: los lectores usan **25 métodos distintos** de `CopyEngine` y cogen `_engine.Sync` 14 veces.
  No hay dirección de dependencias: todo depende de todo.

### 1.2. Los modelos son a la vez entidad, fachada y bolsa

| Tipo | Qué mezcla | Consecuencia |
|---|---|---|
| `Target` (`Targets/Target.cs`) | API pública (`Pause`, `Cancel`, `Reconnect`, `ResetSession`), referencia al motor, `Offline` (un `CancellationTokenSource` mutable), velocidad, marca, ajustes del índice del explorador, pausa | Un objeto público mutable que la UI puede tener en la mano mientras el motor lo cambia por dentro |
| `TargetWork` (`Targets/TargetWork.cs`) | **~35 campos de 8 features**: fallidos, «No caben», orden, muestreo de libre, restos, entregas, escrituras en vuelo, borrados del explorador, recopias, cancelados, cola compartida, cadena `SharedTail`, escritor aislado, en curso | Cuatro mecanismos de sincronización distintos en la misma clase (`lock`, `Interlocked`, `Volatile`, `TaskCompletionSource`) según el campo |
| `CopyJob` | API pública + contador `Open` que se sube y baja a mano desde 7 sitios + fuentes de mover | Si un camino olvida `Open--`, la tirada no termina nunca |
| `Transfer` | Setter de `State` con efecto (`Job.Track`); 6 banderas (`IsRecopy`, `Returning`, `Tracked`, `BusyNoted`, `Writing`, `RemovedFromWork`…) | El estado real es una combinación de banderas, no un estado |

### 1.3. Coordinación manual: «acuérdate de avisar»

Recuento en `src/Xpress.Engine.Copy`:

| Llamada que hay que acordarse de hacer | Sitios | Si se olvida… |
|---|---|---|
| `Kick()` (despertar a lectores) | 25 | La copia se queda parada sin error |
| `_journal.MarkDirty()` | 18 | Tras un apagón se pierde progreso |
| `Job.TryFinish` | 11 | `Completion` no termina nunca |
| `_hub.Publish` | 33 | La UI no se entera |
| `Open--` / `Count(t, ±1)` | 7 / 10+ | Los contadores no cuadran |

El caso más claro es terminar un fichero: `OnCompleted` (`Core/CopyEngine.Lifecycle.cs:53`) hace
**12 cosas** bajo el candado (estado, entregas, fallidos anteriores, tirada, muestra, olvidar,
liberar origen y mover, diario, historial, evento, índice del explorador, «No caben», restos).
Y hay **seis caminos de cierre casi iguales** (`OnCompleted`, `OnCancelled`, `FailForGood`,
`CompleteAlreadyThere`, `Skip`, `NoRoom`) que repiten la misma lista con pequeñas diferencias.
Cada feature nueva que añadí (explorador, «No caben», recopias) añadió una línea en cada uno.

### 1.4. Estados que no existen y tareas sueltas

- «Esperando reintento / dispositivo / origen / turno» no son estados: son `Pending` + «no está en
  cola» + una tarea suelta. Se detecta con `t.State != Pending || t.Queued` repetido por el código.
- **33 `Task.Run`**, **15 `Task.Delay`**. `ProbeThenRetryAsync` sondea cada 200 ms **por cada
  fichero fallido**: 500 ficheros fallidos en un disco que se desenchufa = 500 sondeos del mismo disco.
  Rompe la regla de CLAUDE.md de «nada de sondeo con `Task.Delay`».

### 1.5. La concurrencia es disciplina humana

- **227 `lock`**, 27 ficheros que cogen el candado del núcleo.
- Las reglas (orden de candados, `RunContinuationsAsynchronously`, «decidir dentro, disparar
  fuera») viven en CLAUDE.md y en mi memoria; el compilador no las comprueba y `StressTests` solo
  las pilla a veces (ya hubo cuelgues intermitentes).
- Hay un segundo candado (`_deferSync`) con cadenas de tareas para que el planificador espere a
  los borrados del explorador (`Planning/CopyEngine.Planning.cs:62`): un mecanismo de coordinación
  ad hoc entre dos features.

### 1.6. Las features se llaman por dentro

- Entregar un fichero actualiza el índice del explorador (`Deliver` → `IndexOf(...).FileWritten`).
- Planificar espera a los borrados del explorador.
- El muestreo de espacio libre (telemetría) vive en `TargetWork`, junto al «No caben» que lo usa.
- Reconectar limpia restos, salta lo restaurado y mira «No caben».
Cambiar el explorador obliga a entender la entrega; cambiar la entrega, el explorador.

### 1.7. El invariante más delicado no tiene dueño

«Los contadores dicen lo que hay en el dispositivo» se sostiene con `IsRecopy`, `Returning`,
`CountsAsNew`, `RepeatsOpen`, `RepeatBytesOpen`, `FilesRecopied`, `Deliveries.Plan/Arrive/Complete/
Forget` repartidos en 10+ sitios. `RemainingBytes` recorre `Running` con LINQ bajo el candado.

### 1.8. API pública inmanejable

`api/Xpress.Engine.Copy.txt` = 1.114 líneas; `Target` mutable expuesto; ganchos de prueba públicos.

### 1.9. SOLID, uno a uno

| Principio | Cómo se rompe hoy |
|---|---|
| **S** | `CopyEngine` tiene 15+ razones para cambiar; `TargetWork` tiene 8 |
| **O** | Toda feature nueva edita los 6 caminos de cierre, `Deliver` y la reconexión |
| **L** | `OfflineTargetDriver` y los drivers MTP necesitan comprobaciones de capacidad repartidas (`IsIsolated`, `WritesAtOffset`) en el código que los usa |
| **I** | `ICopyEngine` (16), `IExplorerHost` (16): interfaces anchas hechas a la medida del llamador |
| **D** | Lectores, `Target` y `CopyJob` dependen de la clase concreta `CopyEngine` |

### 1.10. Lo que sí está bien (comportamiento a conservar)

`.xpart` + renombrado, un lector por volumen, destinos aislados, pequeños directos, marca de
sesión, `IoGuard` con plazos, diario y reanudación, «No caben» en orden, contadores de dispositivo,
textos por recursos, y **los 390 tests**, que describen el comportamiento mejor que cualquier
documento.

---

## 2. Crítica del estudio

### 2.1. Diagnóstico correcto, cura equivocada
Identifica bien el objeto dios y el estado compartido (§1), pero su receta conserva el modelo de
ejecución que los produce.

### 2.2. `EngineStore` es `EngineState` con otro nombre
§8.1: mismo candado global, mismas colecciones (`_targets`, `_transfers`, `_activePaths`,
`_sourceUsers`, `_finishedLoops`), `Transfer` y `TargetState` mutables. §10.3 lista **los mismos
13 pasos** al completar un fichero. El acoplamiento central no desaparece: se mueve detrás de
interfaces.

### 2.3. Se contradice con su propio YAGNI
§3.1.6 y §6.7: «un puerto solo con dos implementaciones o un test que lo necesite». §9 define
**~30 puertos con una sola implementación**. `TransferService` y `PlanningService` reciben 12
dependencias cada uno; `ITransferLifecycle` (11 métodos) es el parcial `CopyEngine.Lifecycle`
convertido en interfaz. `IReadingQueue` expone `LiveReaders`/`IsolatedWorkers` (colecciones),
algo que su propia regla §9.1 prohíbe.

### 2.4. Los ciclos siguen ahí
§10.14 necesita `Func<>` perezosos y `transfers.Bind(retries)`. Si hay que atar después de
construir, el grafo tiene ciclos: se esconden en la composición, no se quitan.

### 2.5. Capas horizontales para un problema de features
`Domain/Application/Ports/Infrastructure/Composition/Public`: «No caben» queda en 5 carpetas.
Lo que se cambia en este motor son features; con capas, cada cambio toca todas.

### 2.6. Orden de construcción que no copia un byte hasta el final
§19.3: dominio → estado → puertos → servicios (probados con fakes) → composición → infraestructura
→ host. Los servicios se prueban contra fakes **antes de que exista un driver real**: se prueba que
los fakes cuadran entre sí. El primer fichero copiado llega en la etapa 6; el rendimiento se mide
**en el corte** (§19.5.5), cuando ya no se puede cambiar el diseño.

### 2.7. Pierde su propio oráculo
Dice que la suite actual es el oráculo (§19.4), pero cambia la API a la vez (§15). Los 390 tests
usan la API vieja (`Target`, `AddTarget`, `WorkList`…): para correrlos contra el motor nuevo hay
que reescribirlos todos, y un test reescrito ya no es oráculo de nada.

### 2.8. Alcance que se duplica y fuentes que no existen
- Rehace también el Host en 17 slices (§17) dentro del mismo corte.
- §3 dice que sus restricciones «vienen de `docs/reglas-desarrollo.md`»: **ese fichero no existe**.
- §8.5 rechaza un coordinador por «necesitar vista global», pero un coordinador **único** tiene
  vista global; el argumento solo vale para actores por destino.
- Sus «flujos» (§11) son secuencias internas; no dice qué ve la persona en ninguno.
- 3.400 líneas para rehacer 17.000: el documento reproduce el problema que quiere resolver.

### 2.9. `src/Xpress.Engine.Copier`: se descarta entero
Es el estudio hecho código (4.800 líneas, 83 ficheros) y hereda todo lo anterior: `EngineStore`,
14 puertos, **20 fakes** antes de copiar un byte, `JobService` que ya pide 5 puertos para gestionar
listas, carpetas por capa. No se rescata nada por inercia: si una función pura (orden natural,
planes de sync) acaba igual, se escribe de nuevo contra sus tests.

---

## 3. Diseño propuesto

### 3.1. Principios (pocos y comprobables)

1. **Un solo dueño del estado.** Solo el coordinador cambia estado. Nadie más tiene un `lock`
   sobre estado de copia.
2. **Comandos entran, hechos salen.** Las features no se llaman: reaccionan a hechos.
3. **Reglas puras, E/S en trabajadores.** Las reglas son funciones `(estado, mensaje) → hechos +
   peticiones de E/S`; los trabajadores hacen la E/S y devuelven el resultado como comando.
4. **Un estado explícito por situación.** Nada de «`Pending` pero no en cola».
5. **Interfaces solo en bordes reales**: `ITargetDriver`, `IClock`, `IJournalStore`,
   `IHistorySink`, `IRecycleBin`, `IVolumeResolver`, `IFileFilter`. Nada de «puerto por consumidor».

### 3.2. Las tres clases de código

```
  UI / Host ──comando──► CopyEngine (fachada fina: valida y envía)
                               │
                               ▼
                 ┌──────── COORDINADOR ────────┐   un Channel, un solo lector, sin lock
                 │ aplica el mensaje a cada     │   procesa por lotes (drena N mensajes por turno)
                 │ feature (reglas puras)       │
                 └──────┬──────────────┬────────┘
                    HECHOS          PETICIONES DE E/S
          ┌─────────┼─────────┐            │
   otras features   EventHub   suscriptores │
   (en el mismo     (a la UI)  de E/S:      ▼
    turno: estado)             diario,     TRABAJADORES: lector compartido, escritor aislado,
                               historial,  sonda de dispositivo, verificador de mover,
                               índice      expansor de rutas, guardado del diario
                                               │
                                               └──resultado como COMANDO──► coordinador
```

- **Progreso de bytes** va por `Interlocked` en un contador por transferencia, fuera del coordinador
  (no es un mensaje por bloque).
- **Tiempo**: un único `Scheduler` sobre `IClock` entrega `RetryDue`, `ProbeDue`, `FreeSpaceDue`.
- **Consultas** (foto, lista de trabajo): mensaje con respuesta; la foto se cachea unos ms.
- **Memoria** (`BlockPool`) se queda fuera del coordinador como pieza hoja segura por hilos: está
  en el camino caliente de cada bloque.

### 3.3. Las features y su contrato

| Feature | Estado que posee | Comandos que acepta | Hechos que publica | Escucha | Trabajadores |
|---|---|---|---|---|---|
| **Targets** | destinos: raíz, config, sesión, alias, prioridad, pausa | `AddTarget`, `Pause`, `Resume`, `SetPriority`, `SetWriteMode`, `ResetSession`, `CancelTarget` | `TargetAdded`, `TargetPaused`, `TargetResumed`, `SessionReset` | `TargetDisconnected/Reconnected` | escritor de marca |
| **Planning** | peticiones en planificación | `PlanCopy`, `PlanFixed` (clonar) | `FilesPlanned`, `PlanFailed`, `PlanFinished` | `DeleteStarted/Finished` (espera) | expansor (recorre origen, mira destino, libre) |
| **Transfers** | tabla de transferencias + colas por origen (`TransferQueue`) | `Enqueue`, `TakeNext`, `WriteStarted`, `WriteFinished`, `WriteFailed`, `Cancel` | `TransferQueued`, `TransferStarted`, `TransferEnded(razón)` | `RetryDue`, `TargetReconnected` | — |
| **Pipeline** | qué lectores/escritores viven | `ReaderIdle`, `WorkerIdle` | `ReaderStarted/Stopped` | `TransferQueued`, `TargetResumed` | lector compartido, escritor aislado, `FileWriteSession`, copia directa |
| **Failures** | intentos y motivo de espera por transferencia | `RetryDue`, `SourceBack` | `FileRetrying`, `FileFailed`, `WaitingDevice/Source/Turn` | `WriteFailed` | sonda de origen de red |
| **Connection** | conectado/sondeando por destino, token offline | `ProbeDue`, `ProbeAnswered`, `DeviceAppeared` | `TargetDisconnected`, `TargetReconnected`, `IdentityConflict` | `WaitingDevice` | **una** sonda por destino, lector de marca |
| **Inventory** | por destino: ruta → pendiente/entregado/borrado + agregados | `ForgetDelivered` | `InventoryChanged` | `TransferQueued/Ended`, `FileRemovedOutside` | — |
| **Jobs** | abiertos por tirada, `Completion` | `CancelJob`, `AddPaths` | `JobFinished` | `TransferQueued/Ended`, `PlanFinished` | — |
| **WorkList** | orden del usuario, «copiar primero» | `CopyFirst`, `RemoveFromWork`, `MoveInWork` | `WorkOrderChanged` | `TransferQueued/Ended` | — |
| **Admission** | la cola de lotes planificados | — | `SyncDue`, `RoomWanted`, `SiftDue`, `CutDue`, `FilesAdmitted` | `FilesPlanned`, `PlanSynced`, `RoomKnown`, `PlanSifted`, `PlanCut`, `FilesTaken` | — |
| **AlreadyThere** | lo de la sesión por destino; qué se está tocando por fuera | — | `PlanSifted` | `SiftDue`, `TransferEnded`, `DeliveredChanged` | mira en el disco lo dudoso |
| **Changes** | quién toca cada destino por fuera | `StartChange`, `EndChange` | `ChangeStarted/Ended` | `TransfersQueued/Ended` | — |
| **NoRoom** | lista por destino | `RequeueNoRoom`, `ClearNoRoom` | `NoRoomChanged` | `FilesPlanned` (lo que no cabe), `FreeSpaceChanged`, destino sin trabajo | — |
| **Move** | ledger origen → destinos pendientes | — | `SourceRemoved`, `SourceKept` | `TransferEnded`, `TargetCancelled` | verificador + borrador (papelera) |
| **Sync** | planes y borrados previos | `PlanSync` (consulta), `StartSync`, `Clone` | `PreDeleteDone` | — | lector del árbol del destino, borrador previo |
| **Session** | sucio/limpio | `Restore`, `Shutdown` | `Restored` | todos los hechos (marca sucio) | guardado del diario (con espera agrupada) |
| *Explorador* | — | — | — | — | fuera del motor, en su librería (F15). Lo que afecta a la copia, en F10 |
| **Progress** | velocidad media, libre, salud, ETA | — | `FreeSpaceChanged`, `TargetSlow` | `TransferStarted/Ended` | muestreo de libre |
| **Readers** | control de lectores | `PauseReader`, `CancelReader`, `SetParallel`, `AddHelper`, `SwitchSource` | `ReaderChanged` | — | (los del Pipeline) |
| **History** | — | — | — | `TransferEnded`, `SourceRemoved` | escritor de `IHistorySink` |

Regla: una feature puede usar **comandos y hechos** de otra; nunca su estado ni sus trabajadores.

### 3.4. Antes y después: «se terminó de escribir un fichero»

**Hoy:** el escritor llama a `_engine.OnCompleted(t)`, que bajo el candado hace 12 cosas a mano.

**Nuevo:**
1. `FileWriteSession` renombra el `.xpart` y envía `WriteFinished(id)`.
2. Coordinador → **Transfers**: `Running → Completed`; publica `TransferEnded(id, Completed)`.
3. En el mismo turno reaccionan: **Inventory** (ruta entregada; recopia si ya estaba), **Jobs**
   (un abierto menos; si 0 → `JobFinished`), **WorkList**, **Move** (¿todos lo tienen? → pide
   verificar), **NoRoom** (¿destino sin trabajo? → pide mirar libre), **Pipeline** (siguiente fichero).
4. Fuera: **Session** marca sucio, **History** escribe, (el explorador, fuera, actualiza su índice con los eventos),
   **EventHub** emite `FileCompleted` a la UI.

Los seis caminos de cierre se vuelven **uno**: `TransferEnded(razón)` con
`Completed | Failed | Cancelled | Skipped | NoRoom | AlreadyThere`. Añadir una feature = suscribirse;
no se edita nada existente.

### 3.5. Máquina de estados de una transferencia

```
Planned ─► Queued ─► Running ─► Completed
                 ▲      │
                 │      ├─► WaitingRetry(hasta)  ──RetryDue──────┐
                 │      ├─► WaitingDevice        ──Reconnected───┤
                 │      ├─► WaitingSource        ──SourceBack────┤
                 │      └─► WaitingTurn(ocupado) ──TurnDue───────┤
                 └───────────────────────────────────────────────┘
cualquiera no final ─► Cancelled | Failed | Skipped | NoRoom
```
Tabla de transiciones pura con un test por cada par (estado, mensaje), incluidos los inválidos.

### 3.6. `Inventory`: el invariante con un dueño

Por destino, un mapa `ruta relativa → {Pendiente | Entregado | Borrado, bytes, fecha}` y agregados
que solo él actualiza. «Recopia» = la ruta ya estaba entregada. «Los contadores dicen lo que hay»
deja de ser 10 sumas y restas: es la definición del mapa. Coste O(1) por cambio.

### 3.7. Rendimiento: dónde puede fallar y cómo se mide

- Riesgo: el coordinador como cuello de botella con decenas de miles de ficheros pequeños.
- Mitigación de diseño: lotes por turno, bytes fuera del coordinador, colas agrupadas por origen
  (`TransferQueue`, como hoy), nada O(n²) por turno.
- **Puerta en F0**: prueba comparativa contra el motor actual (50.000 pequeños a 3 destinos; un
  fichero de 20 GB a 3 destinos; lista de trabajo con 50.000 en cola). Si pierde más de un 5 %, plan
  B: las mismas reglas puras ejecutadas bajo un único candado (las features no cambian; solo el
  mecanismo que las llama).

### 3.8. Organización del código

```
src/<motor nuevo>/                   dónde y con qué nombre: se decide en F0
├── CopyEngine.cs                    fachada: valida y envía; ≤ 300 líneas, sin lógica
├── CopyTarget.cs                    lo que se le pide a un destino (solo su id: no guarda datos); ≤ 300 líneas
├── CopyJob.cs                       lo que se le pide a una tirada; ≤ 300 líneas
├── Core/                            Coordinator, Scheduler, mensajes base, EventHub, Texts
├── Io/                              ITargetDriver y capacidades, FileSystemTargetDriver, IoGuard, IClock
└── Features/<Feature>/
    ├── <Feature>State.cs            lo que posee
    ├── <Feature>Rules.cs            puro: (estado, mensaje) → hechos + peticiones de E/S
    ├── <Feature>Messages.cs         sus comandos y hechos
    └── <Feature>Worker.cs           su E/S (si tiene)
tests/<motor nuevo>.Tests/
├── Features/<Feature>/              reglas puras: milisegundos, sin disco
└── Scenarios/                       escenarios del oráculo, con discos temporales reales
```

**Test de arquitectura** (reglas que hoy solo están en CLAUDE.md):
- Solo `Core/Coordinator` muta estado; `*Rules` no hacen `await`, E/S ni `lock`.
- `Features/A` solo referencia `Features/B/*Messages`.
- No hay `partial`; ningún fichero > 400 líneas; ninguna clase con más de 5 dependencias.

### 3.9. SOLID en el diseño nuevo

| Principio | Cómo se cumple |
|---|---|
| **S** | Cada feature posee un trozo de estado y una razón para cambiar |
| **O** | Feature nueva = carpeta nueva que se suscribe a hechos; nada existente se edita |
| **L** | Capacidades del driver declaradas y validadas al registrar; el kit `TargetDriverContract` las comprueba |
| **I** | Las features se comunican por mensajes pequeños, no por interfaces anchas |
| **D** | Las reglas dependen de mensajes; la E/S depende de `ITargetDriver`/`IClock`; nadie depende de `CopyEngine` |

---

## 4. Estrategia de construcción

### 4.1. Por qué un motor nuevo y no transformar el actual

Transformar por dentro arrastra los errores: cada paso tendría que convivir con `CopyEngine`,
`TargetWork` y los seis caminos de cierre, y el diseño nuevo acabaría doblándose para encajar con
el viejo (es lo que le pasó al propio motor al crecer). El modelo de ejecución (dueño único,
comandos y hechos) no se puede introducir a trozos sobre un estado que todo el mundo toca con
`lock`: o todo pasa por el coordinador o no sirve. Por eso se construye **un proyecto nuevo**, y el
actual solo da el comportamiento.

Riesgos de esta decisión y cómo se controlan:

| Riesgo | Control |
|---|---|
| Dos motores a la vez; arreglos dos veces | El motor viejo se **congela**: solo arreglos graves, y cada uno añade su escenario al arnés, así el nuevo lo hereda por test |
| «Segundo sistema» que nunca termina o crece | Alcance cerrado: **paridad exacta** con lo que hace hoy; nada nuevo hasta el corte. Cada fase tiene criterio de salida medible |
| Copiar la estructura vieja sin querer | Prohibido copiar código del motor viejo; se lee su comportamiento en sus tests. Test de arquitectura desde F0 |
| Meses sin valor en la app | Cada fase termina con flujos de usuario reales funcionando en el motor nuevo (demo de consola con discos reales); el Host lo usa en el corte |

### 4.2. Cómo se construye

- **Vertical**: cada fase deja **un flujo de usuario funcionando de punta a punta** con discos reales.
- **Oráculo diferencial**: en F0 los escenarios de los 390 tests se escriben contra un arnés de
  pruebas (`IEngineUnderTest`) con dos implementaciones: motor viejo y motor nuevo. El mismo
  escenario corre en los dos y debe dar lo mismo. El arnés solo vive en tests y desaparece en el
  corte (no es una capa de compatibilidad en el producto).
- El motor actual **no se toca** hasta el corte.
- Cada fase: varias pasadas seguidas verdes, y rendimiento medido si la fase toca el camino caliente.

---

## 5. Fases

Formato de cada flujo: **Persona** hace → **ve** → **el motor** (features que intervienen).

### F0 — Cimientos y apuesta medida
- **Decisiones**: nombre del proyecto nuevo (un proyecto y su proyecto de tests, que en el corte
  sustituyen a `Xpress.Engine.Copy`); borrar `src/Xpress.Engine.Copier` y sus tests; congelar el
  motor viejo (§4.1).
- **Se construye**: coordinador, `Scheduler`, `EventHub`, mensajes base, test de arquitectura,
  arnés `IEngineUnderTest` con la implementación del motor viejo.
- **Oráculo**: inventario de los 390 tests asignados a feature y fase (tabla en el documento).
- **Puerta**: prueba de rendimiento del coordinador (§3.7). Si no pasa, se decide plan B aquí.
- **Salida**: el coordinador procesa mensajes falsos a la velocidad exigida; arnés en verde contra
  el motor viejo.

### F1 — Copiar a un disco
**Flujos:**
1. *Copia básica.* Persona enchufa un USB y arrastra «Fotos 2024» → ve la tarjeta del USB con
   «Copiando 1 de 340», barra y velocidad → al terminar, «Completado». En el USB está
   `Fotos 2024/…` con la misma estructura. → **Targets** (alta) → **Planning** (expande en orden
   natural: «Cap 2» antes que «Cap 10») → **Transfers** → **Pipeline** (`.xpart`, verificar tamaño,
   renombrar) → **Inventory**, **Jobs** → **EventHub**.
2. *Mirar a mitad.* Abre el USB en Finder mientras copia → solo ve ficheros completos; el que se
   está escribiendo es un `.xpart` oculto. Ningún fichero con su nombre final está a medias.
3. *Ya estaba.* Vuelve a copiar lo mismo → ve «340 omitidos (idénticos)» y termina al instante.
   → **Planning** compara tamaño y fecha.
4. *Disco no montado.* Elige un destino cuya carpeta raíz no existe → ve «El dispositivo no está»;
   el motor **nunca** crea la raíz. → **Targets**.
5. *Ficheros vacíos.* Con la opción apagada, los vacíos salen como omitidos con su razón.
**Oráculo**: `CopyTests`, `StructureTests`, `EmptyFileTests`, `ValidateTests`, `Recipes` (copia).
**Salida**: escenarios en verde en ambos motores; un fichero de 20 GB copiado a la misma velocidad.

### F2 — Varios discos a la vez
**Flujos:**
1. *Tres USB.* Persona enchufa 3 USB y copia la misma carpeta a los 3 → ve las 3 tarjetas avanzar;
   el origen se lee **una sola vez**. → **Pipeline** (lector compartido del volumen, un carril por
   destino).
2. *Uno lento.* Uno es USB 2.0 → va a su ritmo y los otros dos **no** se frenan; si se queda muy
   atrás, el lector lo suelta de la lectura compartida y ese disco recupera después.
3. *Memoria aislada.* Marca una memoria como «aislada» → tiene su propio lector y no afecta a los
   demás; al acabar su trabajo, su lector desaparece.
4. *Miles de pequeños.* 30.000 ficheros de 10 KB → cada disco copia los pequeños directamente
   (`SmallFileCopy.Direct`) y la cola no se ralentiza.
5. *Poca RAM.* En modo «PC modesto» la RAM usada no pasa del límite; al terminar vuelve a 0.
   → **Memory**.
6. *Origen en dos discos.* Copia desde dos discos distintos a la vez → un lector por volumen de
   origen, nunca dos sobre el mismo.
**Oráculo**: `SmallFileCopyTests`, `ThrottleTests`, `MemoryModeTests`, `MemoryPresetTests`,
`BlockMemoryTests`, `PickOrderTests`, `SpeedTests`, `StressTests` (invariantes de lectores),
`PerformanceTests`.
**Salida**: invariantes de `StressTests` en verde; rendimiento igual o mejor en las tres medidas.

### F3 — Controlar lo que se copia
**Flujos:**
1. *Añadir mientras copia.* Arrastra otra carpeta al mismo trabajo → se suma al momento, la
   interfaz no se congela. → **Jobs**, **Planning**.
2. *Pausar un disco.* Pausa el disco 2 → ese se para (al terminar el fichero o en el acto, según
   elija); los otros siguen. Reanuda → continúa. → **Targets**, **Pipeline**.
3. *Pausar todo* y reanudar.
4. *Lista de trabajo.* Abre la lista del disco 1 → ve pendientes en su orden, lo entregado de antes
   arriba; pulsa «copiar primero» en un vídeo → es el siguiente; cancela otro → desaparece, y si se
   estaba escribiendo, el parcial se borra **antes** de decir «cancelado». → **WorkList**,
   **Transfers**.
5. *Quitar de la lista* sin que cuente como cancelado en los totales.
6. *Cancelar un disco entero* o *todo el trabajo* → `Completion` termina siempre.
**Oráculo**: `WorkListTests`, `PauseStateTests`, `PauseAllCloneTests`, `JobProgressTests`,
`DeleteCancelTests`, `ListScaleTests`.
**Salida**: lista de 50.000 en cola responde igual que hoy (`ListScaleTests`).

### F4 — Cuando algo falla
**Flujos:**
1. *Error pasajero.* Un fichero da error de lectura → ve «Reintentando (1 de 3)», luego se copia.
   → **Failures** (clasifica, programa `RetryDue` en el `Scheduler`).
2. *Error definitivo.* Disco lleno a mitad o nombre no válido → falla **ya**, sin reintentos, con la
   razón en su idioma; el resto sigue. Aparece en «Fallidos» del disco.
3. *Disco ocupado.* Otro programa usa el disco → «esperando turno», sin gastar intentos.
4. *Disco colgado.* Un disco deja de responder sin desaparecer → la copia **no se congela**: ese
   intento se abandona y se reintenta; los demás discos siguen. → `IoGuard`.
5. *Origen de red caído.* Copia desde una carpeta de red y se cae la wifi → «esperando el origen»,
   sin gastar intentos; vuelve la red → sigue.
6. *Reintentar fallidos* a mano desde la lista.
**Oráculo**: `ResilienceTests`, `HardeningTests`, `StallTests`, `NetworkTests`,
`ProgressAfterFailureTests`.
**Salida**: ningún `Task.Delay` por fichero; un solo temporizador central.

### F5 — Desenchufar y volver a enchufar
**Flujos:**
1. *Tirón.* Desenchufa el disco 2 a mitad → su tarjeta dice «Desconectado»; sus ficheros esperan
   (no cuentan como fallos ni gastan intentos); los demás siguen. → **Connection** (una sonda por
   disco, no por fichero), **Transfers** (`WaitingDevice`).
2. *Vuelve.* Lo enchufa de nuevo, aunque con otra letra o ruta → el motor lo reconoce por su marca
   de sesión y sigue donde iba; el fichero que quedó a medias se repite entero; los `.xpart`
   viejos se limpian.
3. *Impostor.* Enchufa otro disco en el mismo puerto → **no** lo confunde; si hay duda, no se
   engancha y avisa («¿es el mismo disco?»). → **Connection** (marca, o identidad completa más
   ficheros ya entregados presentes).
4. *Reconectar a mano* indicando la nueva ruta.
5. *Empezar de cero* (reiniciar sesión) → solo si no tiene trabajo abierto.
**Oráculo**: `DisconnectTests`, `RealDisconnectTests`, `SessionMarkerTests`, `DeviceNameTests`,
`AliasTests`.

### F6 — No cabe
**Flujos:**
1. *Disco pequeño.* Copia 100 GB a un USB de 64 GB → copia **en orden** hasta donde cabe; desde el
   primero que no cabe, ese y los siguientes van a «No caben» (no se salta capítulos). Los totales
   del disco dicen lo que de verdad tendrá. → **Planning** (corte en orden), **NoRoom**,
   **Inventory**.
2. *Hace sitio.* Borra cosas del USB → con «auto» activado, lo que ahora cabe se encola solo; si no,
   pulsa «Reintentar los que no caben». → **NoRoom** escucha `FreeSpaceChanged`.
3. *Vaciar la lista* «No caben».
**Oráculo**: `NoRoomTests`, `FreeSpaceSamplingTests`.

### F7 — Mover (cortar y pegar)
**Flujos:**
1. *Mover a dos discos.* Elige «Mover» a 2 discos → cada fichero del origen desaparece **solo**
   cuando los dos lo tienen completo y verificado. → **Move** escucha `TransferEnded`.
2. *Algo falla.* Cancela uno de los discos o un fichero falla → ese origen **se queda**; el resumen
   dice cuántos se quitaron y cuántos se quedaron y por qué.
3. *El origen cambió* mientras se copiaba → se queda.
4. *Carpetas vacías* se quitan hasta la carpeta arrastrada, nunca más arriba. Con «papelera», van a
   la papelera.
5. *Vista previa de quitar* («¿qué se borraría?») antes de confirmar.
**Oráculo**: `MoveTests`, `RemoveDroppedTests`.

### F8 — Sincronizar, espejo y clonar
**Flujos:**
1. *Sincronizar con vista previa.* Pulsa «Sincronizar» → ve qué se copia, qué se borra y qué se
   mueve dentro del disco; confirma → primero se borra/mueve, luego se copia. → **Sync**.
2. *Origen incompleto.* Si el origen no se pudo leer entero → **no se borra nada** y se avisa.
3. *Espejo* → el disco queda idéntico al origen.
4. *Clonar.* Elige el disco 1 como modelo y 2 y 3 como copias → reciben lo mismo en las mismas
   rutas, leyendo de los orígenes originales.
5. *Recopias.* Lo ya entregado que vuelve a copiarse no se cobra dos veces en los contadores.
**Oráculo**: `SyncTests`, `RecopyTests`, `PauseAllCloneTests` (clonar).

### F9 — Cerrar, apagón y seguir
**Flujos:**
1. *Cerrar a mitad.* Cierra la app copiando → se cierra en segundos (nunca colgada por un disco).
2. *Volver.* Abre la app → «Hay una copia sin terminar: ¿continuar?» → cada disco vuelve con su
   progreso; lo ya completo **no** se recopia; un disco que no está espera «Desconectado» hasta que
   se enchufe. → **Session** (`Restore`), **Connection**.
3. *Apagón.* Se va la luz → al volver, igual que el punto 2; se pierden como mucho los últimos
   segundos.
4. *Descartar* la sesión pendiente.
5. *Mover pendiente.* Lo que estaba por quitar del origen se vuelve a evaluar al restaurar.
**Oráculo**: `JournalTests`, `PhoneSessionTests`, `StressTests` (cierre a mitad).

### F10 — Que otro toque el disco mientras se copia
**Decidido el 21-12-2026: el explorador no es del motor de copia.** Va en su propia librería (F15) y el motor
no sabe que existe. Aquí solo queda lo que afecta a la copia, venga de un explorador, de la app o del Finder.

**Flujos:**
1. *Apartar una ruta.* La app avisa de que va a borrar, renombrar o mover algo de un destino → el motor dice
   si puede (no, si se está copiando ahí) y lo nuevo para esa zona espera hasta que la app termina.
2. *Contadores honestos.* La app dice qué se borró o cambió de sitio → el contador del disco baja. Si vuelve a
   copiarse, sube otra vez y **no** se cobra dos veces. → **Inventory**.
3. *Soltar en una carpeta concreta* del destino: `Structure.Inside` y `Structure.Within`. Decide dónde cae lo
   copiado, así que es del motor.

**Decidido:** el motor no vigila el disco. Cuando algo cambió por fuera, la app (o la librería del explorador) se lo
pide con `CopyTarget.RefreshAsync` y el motor lo mira él mismo.

**Oráculo**: `DeleteWhileCopyingTests`, `DeleteCancelTests` y lo de contadores de `RecopyTests`.

### F11 — Ver cómo va y controlar los lectores
**Flujos:**
1. *Velocidad y ETA* por disco; la media no se reinicia al pausar ni cuenta el tiempo parado.
   → **Progress**.
2. *Espacio libre real* y aviso si un disco va lento o tiene problemas.
3. *«Hoy»*: lo que copió hoy, por disco. → **History**.
4. *Lectores*: pausa o cancela la lectura de un origen, le añade un ayudante (otra copia del mismo
   material) o cambia el origen a otra carpeta. → **Readers**.
5. Todos los textos en su idioma. → `Texts`, `LocalizationTests`.
**Oráculo**: `TargetSpeedTests`, `HistoryTests`, `ReaderControlTests`, `ReaderHelpTests`,
`ReaderSwitchTests`, `LocalizationTests`.

**Estado (22-12-2026):** hecha entera: historial (F11a), foto, velocidad y progreso (F11b), lectores (F11c,
[plan-lectores.md](plan-lectores.md)), y las frases de los eventos con el aviso de disco lento (F11d).

### F12 — Celulares (MTP) y drivers de terceros
**Flujos:**
1. *Teléfono.* Conecta el móvil → copia fotos a él como a cualquier disco (aislado, sin copia
   directa); si se bloquea la pantalla y deja de atender, cuenta como desconexión, no como fallo.
2. *Desarrollador.* Escribe un driver propio y lo valida con el kit (`TargetDriverContract`).
**Oráculo**: `DriverContractTests`, `TargetDriverTests`, `MtpRootTests`, `ExtensibilityTests`,
`UnbufferedTests`.

### F13 — Corte
**Va después de la parte mínima de F15** (decidido el 22-12-2026). Qué falta: [plan-corte.md](plan-corte.md).
- El Host pasa al motor nuevo con una fachada equivalente a la que usa hoy (los métodos que
  llama, no los 1.114 miembros).
- `Host.Tests`, `Devices.Tests`, `Platform.Tests` en verde; prueba en la app con copias reales.
- Se borra el motor viejo y el arnés diferencial; el nuevo toma el nombre `Xpress.Engine.Copy`.
- Rendimiento final comparado con la línea base de F0.

### F14 — API pública y HTTP nuevos
- API pequeña: destinos por id y fotos inmutables, sin ganchos de prueba; HTTP rediseñado; `api/`,
  `openapi.json`, docs y app en el mismo paso. Se planifica en detalle al acabar F13.

### F15 — El explorador, en su propia librería
**Lo que la app hace hoy va antes de F13** (decidido el 22-12-2026): [plan-explorador.md](plan-explorador.md).
`Xpress.Engine.Explorer` (nombre provisional): un explorador de archivos completo y sin interfaz. Usa el motor
solo por su API pública, por eso va después de F14; el motor no la referencia nunca.

**Para qué:** además de la muestra, una app aparte y con licencia, como la suite: un explorador al estilo del
Finder o del de Windows, con varios paneles de distintos orígenes a la vez y paso de archivos de uno a otro, y
con toda la copia hecha por nuestro motor (varios destinos, reintentos, verificar, seguir tras un apagón).

**Flujos:**
1. *Navegar y buscar* al instante, desde un índice en memoria; también sin tocar el dispositivo (modo virtual).
2. *Varios paneles*, cada uno en su origen. Pasar algo de uno a otro es una copia o un movimiento del motor.
3. *Crear, renombrar, mover y borrar*, avisando antes al motor (F10) si es un destino suyo.
4. *Quitar tirando*: borra del destino lo que corresponde a lo tirado, con vista previa.
5. *Cambios desde fuera*: la vista se pone al día sola.

Se planifica en detalle al llegar, igual que F14.
**Oráculo**: `ExplorerTests`, `BrowserDriverTests`, `RemoveDroppedTests`, `DeviceNameTests`.

---

## 6. Riesgos

| Riesgo | Cómo se controla |
|---|---|
| El coordinador no da el rendimiento | Puerta medida en F0; plan B con las mismas reglas bajo un candado |
| Diferencias sutiles de comportamiento | Arnés diferencial: mismo escenario en los dos motores |
| Mensajes que crecen sin control (otro dios, ahora de mensajes) | Cada feature declara sus mensajes en su carpeta; test de arquitectura limita referencias |
| Orden de reacciones dentro de un turno | Orden fijo y documentado de suscripción; test que lo fija |
| Explorador con mucha lectura concurrente | Fuera del motor, en su librería (F15): no pasa por el coordinador |
| Fases largas sin valor visible | Cada fase deja flujos de usuario de punta a punta |

## 6 bis. Antes de escribir cada fase

1. Listar las reglas nuevas y poner **un solo dueño** a cada una. Si una regla pide entrar en una segunda feature, se
   para y se le busca dueño; no se copia la comprobación.
2. Un hecho se avisa de una sola forma, y lo publica quien lleva esa cuenta.
3. Lo que una pieza necesita lo recibe por el constructor. Nada de estáticos globales.
4. Al acabar, repasar la lista de ficheros tocados: cada uno tiene que tener su porqué. Lo que se pueda vigilar, a
   `ArchitectureTests` (`SourceRules.Owners`: qué features pueden reaccionar a un hecho).

Salió de F10: «alguien está tocando esta ruta» acabó en tres features, y «ya no está» se avisaba de dos formas.

## 7. Verificación (cada fase)

```bash
dotnet build Xpress.Engine.slnx
dotnet test tests/<tests del motor nuevo>              # y -p:TestTfm=net10.0
dotnet test tests/Xpress.Engine.Copy.Tests             # el motor viejo sigue verde (no se toca)
```
- Escenarios de la fase en verde en **los dos** motores, varias pasadas seguidas.
- `StressTests` portado desde F2 y ampliado en cada fase.
- Rendimiento comparado en F0, F2, F3 y F13.
- Desde F13: `Host.Tests`, `Devices.Tests`, `Platform.Tests` y la app real.

## 8. Ficheros de referencia

- Comportamiento: `src/Xpress.Engine.Copy/Core/CopyEngine.Lifecycle.cs`, `Core/Transfer.cs`,
  `Core/EngineState.cs`, `Targets/TargetWork.cs`, `Delivery/TargetDeliveries.cs`, `Reading/*`,
  `Planning/CopyEngine.Planning.cs`, `docs/diseno-engine.html`.
- Oráculo: `tests/Xpress.Engine.Copy.Tests/*` (390 tests).
- No se usan: `src/Xpress.Engine.Copier`, `tests/Xpress.Engine.Copier.Tests`.
