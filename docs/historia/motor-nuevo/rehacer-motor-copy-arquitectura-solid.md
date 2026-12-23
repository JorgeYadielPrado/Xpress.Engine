# `Xpress.Engine.Copy`: diseño completo y guía de construcción

> **Qué es este documento.** La especificación completa del motor de copia que se va a construir:
> arquitectura, módulos, contratos, estado, flujos, estructura de ficheros, API pública y HTTP
> objetivo, pruebas y orden de construcción. No es una lista de cambios incrementales ni un parche
> sobre el código actual: es el plano de un motor nuevo, con una API y un contrato HTTP diseñados
> desde cero. El código actual solo se usa como oráculo de garantías, comportamiento observable y
> rendimiento.
>
> **Fecha:** 19 de diciembre de 2026.
> **Ámbito:** `src/Xpress.Engine.Copy` y sus pruebas.
> **Estado:** especificación para revisar y aprobar antes de escribir código.

---

## Índice

1. [Resumen ejecutivo](#1-resumen-ejecutivo)
2. [Objetivo y no objetivos](#2-objetivo-y-no-objetivos)
3. [Restricciones duras y criterios de aceptación](#3-restricciones-duras-y-criterios-de-aceptación)
4. [Modelo mental y glosario](#4-modelo-mental-y-glosario)
5. [Garantías e invariantes que no se pueden perder](#5-garantías-e-invariantes-que-no-se-pueden-perder)
6. [Principios de diseño: SOLID aplicado](#6-principios-de-diseño-solid-aplicado)
7. [Arquitectura de alto nivel](#7-arquitectura-de-alto-nivel)
8. [Estado y concurrencia](#8-estado-y-concurrencia)
9. [Contratos: puertos estrechos](#9-contratos-puertos-estrechos)
10. [Módulos en detalle](#10-módulos-en-detalle)
11. [Flujos principales](#11-flujos-principales)
12. [Errores, reintentos y desconexión](#12-errores-reintentos-y-desconexión)
13. [Memoria](#13-memoria)
14. [Drivers y extensibilidad](#14-drivers-y-extensibilidad)
15. [API pública objetivo](#15-api-pública-objetivo)
16. [Estructura del motor que se va a construir](#16-estructura-del-motor-que-se-va-a-construir)
17. [API HTTP expuesta: vertical slice y Minimal API](#17-api-http-expuesta-vertical-slice-y-minimal-api)
18. [Pruebas y puertas de calidad](#18-pruebas-y-puertas-de-calidad)
19. [Guía de construcción y corte](#19-guía-de-construcción-y-corte)
20. [Riesgos y alternativas](#20-riesgos-y-alternativas)
21. [Checklist de revisión](#21-checklist-de-revisión)
22. [Apéndices](#22-apéndices)

---

## 1. Resumen ejecutivo

El motor actual funciona y tiene garantías muy valiosas, pero su interior ha crecido alrededor de
una clase `CopyEngine` con 19 parciales, un estado compartido (`EngineState`) que se pasa de mano
en mano y varios servicios que conocen la fachada concreta. Eso hace que cada cambio pequeño
obligue a leer medio motor.

La propuesta es **rehacer el interior con seis ideas sencillas**:

1. **Una regla de dependencias clara:** dominio → aplicación → infraestructura/composición. El
   dominio no sabe de discos, ni de locks, ni de eventos. La aplicación no sabe de `CopyEngine`.
2. **Un único dueño del estado mutable:** `EngineStore`. Nadie más expone listas, diccionarios ni
   el candado. Los módulos piden operaciones con intención (`AddTransfer`, `SetActive`,
   `UseSource`), no colecciones.
3. **Puertos estrechos por consumidor:** cada módulo declara la interfaz mínima que necesita
   (`ITransferLifecycle`, `IReadingQueue`, `IMovePort`, `ITelemetryQueries`…). Nada de interfaces
   gigantes con `Lock` y colecciones dentro.
4. **Decisiones puras y efectos separados:** planificar, decidir un movimiento, clasificar un
   fallo o calcular un reintento son funciones sin E/S. Los servicios hacen la E/S, aplican la
   decisión y publican eventos.
5. **Un solo pipeline de escritura:** lector compartido y escritor aislado comparten la misma
   secuencia `abrir origen → marcar sesión → medir libre → abrir .xpart → escribir → verificar →
   renombrar → completar`. Hoy está duplicada; mañana no.
6. **Una raíz de composición explícita:** `EngineComposition` construye todo, lo cablea y posee el
   cierre ordenado. `CopyEngine` queda como fachada delgada que delega.

El resultado esperado: menos código duplicado, módulos que se pueden leer y probar por separado,
grafo de dependencias acíclico y verificado por tests, **una API pública nueva y coherente**, y las
mismas garantías observables.

Lo que **no** se arrastra: la forma de la API pública actual (`api/*.txt`), las interfaces dios, los
ganchos de prueba públicos, los tipos mutables (`Target`) ni las rutas HTTP heredadas. Lo que **sí**
se conserva como oráculo: el comportamiento observable, el formato del `.xpart`, el diario y la
reanudación de sesiones, los eventos y textos localizados, las dependencias (solo BCL), los targets
`net10.0;net11.0` y el rendimiento. El formato del diario y el protocolo `.xpart` son contratos de
datos, no una excusa para conservar decisiones de diseño del código actual.

### 1.1. Mapa de piezas: qué es cada una y por qué existe

Cada pieza del diseño responde a un problema concreto. Si una pieza no se puede explicar en una
frase («qué es» y «para qué»), no debería estar en el diseño. Esta tabla es el mapa de bolsillo; el
detalle de cada módulo está en §10 y el de lo que rodea al motor (drivers, API pública, host y
servidor) en §14, §15 y §17.

| Pieza | Qué es | Por qué existe | Qué pasaría sin ella |
|---|---|---|---|
| `Domain` | Reglas y decisiones puras: estados, comandos, política de fallos, planners y comparadores. | Concentra las reglas en funciones sin E/S para probarlas en milisegundos. | Las reglas quedarían mezcladas con locks y discos; cada cambio obligaría a probar medio motor. |
| `State` (`EngineStore`) | Único dueño del estado mutable y de su candado; primitivas con intención. | Una sola verdad y una sola cerradura evitan carreras, estados a medias y deadlocks. | Cada servicio tendría su candado y sus colecciones: inconsistencias y bugs imposibles de reproducir. |
| `Transfers` | Ciclo de vida de una transferencia: empezar, progresar, completar, fallar, cancelar, reintentar. | Aplica la máquina de estados y los contadores una sola vez, de forma atómica. | Cada flujo duplicaría transiciones y los contadores dejarían de cuadrar. |
| `Reading` | Lectores compartidos, escritores aislados, colas y `FileWriteSession`. | Lee cada fichero una vez, lo reparte entre destinos y comparte la secuencia crítica `.xpart`. | Copias más lentas, dos escritores pisándose en el mismo destino y lógica de escritura duplicada. |
| `Planning` | Convierte peticiones y rutas en transferencias, planes de sync y borrados previos. | Decide antes de tocar disco: orden estable, omisiones y «no caben» sin efectos a medias. | Se empezaría a copiar para descubrir sobre la marcha qué falta o qué sobra. |
| `Moving` | Ledger de movimientos y borrado verificado del origen. | Garantiza que un origen solo se quita si todos sus destinos lo tienen completo y no cambió. | Riesgo de pérdida de datos al mover o borrar. |
| `Devices` | Identidad, sesión y ciclo de vida del dispositivo: alta, marcas, desconexión y reconexión. | Reconoce el destino aunque cambie de letra o se desconecte, y conserva su trabajo. | Destinos duplicados o trabajo perdido al desenchufar. |
| `Explorer` | Índice del destino y operaciones de mirar, buscar, crear, renombrar y borrar. | Permite navegar y ordenar archivos sin tocar lo que se está copiando y con candado hoja. | Navegar bloquearía las copias o podría borrar algo en uso. |
| `Journal` | Guardado y restauración de la sesión. | Permite reanudar tras cerrar o caerse sin recopiar lo ya completo; un fallo al guardar no para la copia. | Se perdería el progreso y se repetiría trabajo. |
| `Telemetry` y `Snapshot` | Velocidades, espacio libre, RAM, salud, ETA y foto coherente para la interfaz. | Observa el motor sin frenarlo y sin leer estado inconsistente. | La UI iría a ciegas o competiría por el candado del núcleo. |
| `Jobs` | `CopyJob`, lista de trabajo, cancelar, copiar primero y quitar. | Da al usuario orden y control sobre lo que se está copiando. | No habría forma de cancelar, priorizar ni ver qué falta. |
| `NoRoom` | Lista de «no caben», re-encolado, vaciado y auto-reencolado. | No pierde ficheros cuando el destino se llena y los reintenta cuando aparece sitio. | Fallos silenciosos o reintentos en bucle. |
| `Events` y `Diagnostics` | Hub de eventos, formateador y contadores internos. | Notifica cambios y permite diagnosticar sin exponer el estado mutable. | Consumidores consultando colecciones internas y sin observabilidad. |
| `Ports` | Interfaces estrechas por consumidor y por infraestructura. | Aísla casos de uso de implementaciones y permite fakes sin discos ni hilos. | Acoplamiento a clases concretas y tests lentos y frágiles. |
| `Infrastructure` | Adaptadores de exterior: drivers de destino, diario, historial, E/S, memoria y reloj. | Todo lo que toca el sistema operativo vive detrás de un puerto. | E/S y detalles del SO repartidos por las reglas de negocio. |
| `Composition` | `EngineComposition`, `EngineBuilder`, `TargetFactory`. | Único sitio que construye, cablea, arranca y cierra en orden. | Service locator, ciclos de construcción y apagados a medias. |
| `Public` | `CopyEngine`, interfaces de capacidad, peticiones inmutables y handles `CopyJob`/`TargetExplorer`. | Contrato pequeño y estable para consumidores en proceso. | Se expondría el interior mutable y se congelaría la arquitectura actual. |
| `Host` (`Xpress.Engine.Host`) | Slice HTTP, DTOs, traducción de errores y OpenAPI. | Lleva el motor a UI, web, tests y agentes sin meter HTTP dentro del motor. | Cada consumidor reinventaría el transporte o el motor acabaría acoplado a Kestrel. |
| `Server` (`Xpress.Engine.Server`) | Proceso anfitrión: opciones, Kestrel en loopback, puerto de agentes, arranque y parada. | Separa «qué se expone» (host) de «cómo se arranca» (proceso). | La librería HTTP tendría responsabilidades de proceso o el servidor tendría lógica de negocio. |

#### Si quiero hacer X, ¿qué pieza uso?

| Quiero… | Uso… | Quién hace el trabajo real |
|---|---|---|
| Copiar ficheros o carpetas a uno o varios destinos | `CopyEngine.Jobs.Copy(CopyRequest)` | `Jobs` → `Planning` → `Transfers` → `Reading` |
| Clonar un destino en otros | `IJobCommands.Clone(CloneRequest)` | `Jobs` → `Planning`/`SyncPlanner` |
| Quitar o mover el origen tras verificar copias | `IJobCommands.Remove(RemovalRequest)` | `Jobs` → `Planning` → `Moving` |
| Ver antes qué se copiaría, sincronizaría o borraría | `IJobCommands.PlanSync` / `PlanRemoval` | `Planning`/`SyncPlanner`/`RemovalPlanner` (solo lectura) |
| Seguir el avance o esperar a que un trabajo termine | `CopyJob.Completion`, `GetProgress()`, `ReadEvents()`; `CopyEngine.Events` | `Jobs` + `Events` |
| Ver, cancelar, reordenar o quitar trabajo de un destino | `IWorkQueue` | `Jobs` + `Transfers` |
| Añadir o listar destinos; pausar, reanudar, reconectar o reiniciar sesión | `ITargetCatalog` / `ITargetControl` | `Devices` + `State` + `Journal` |
| Explorar, buscar, crear, renombrar o borrar dentro de un destino | `IExplorerService.Open` → `TargetExplorer` | `Explorer` |
| Ver velocidad, espacio libre, ETA, salud o una foto del motor | `ITelemetry` | `Telemetry` + `Snapshot` |
| Recuperar la sesión tras cerrar o reiniciar | `ISessionControl` / diario automático | `Journal` |
| Ajustar memoria o lectores | `IMemoryControl` / `IReaderControl` | `Infrastructure` de memoria + `Reading` |
| Diagnosticar un problema | `IEngineDiagnostics` + eventos | `Diagnostics` + `Events` |
| Exponer todo por HTTP a una UI, web, test o agente | Slice del host (`MapHost`) | `Host` (traduce) y el motor (ejecuta) |
| Arrancar el servicio HTTP | `Xpress.Engine.Server` | `Server` |
| Soportar un tipo de destino nuevo | Implementar las interfaces de capacidad de `ITargetDriver` y registrar con `ITargetCatalog.Add` | `Infrastructure` |

Cada pieza existe porque resuelve un problema concreto; si no se explica cuál, no debería estar en
el diseño.

---

## 2. Objetivo y no objetivos

### 2.1. Objetivo

- **Legibilidad:** que un desarrollador nuevo pueda entender un módulo sin leer los otros doce.
- **Extensibilidad:** añadir un driver, un modo de copia o una política sin tocar el núcleo.
- **Testabilidad:** probar planificación, movimiento, reintentos y estado sin discos ni hilos.
- **Mantenibilidad:** un cambio en un área no obliga a recompilar mentalmente todo el motor.
- **Claridad para consumidores:** una API pública pequeña, inmutable y orientada a capacidades, y un
  contrato HTTP explícito, en lugar de una fachada dios con objetos mutables y rutas heredadas.
- **Conservar garantías:** seguridad, corrección, observabilidad y rendimiento mandan sobre la
  elegancia. Las garantías de §5 y los benchmarks son el criterio de verdad.

### 2.2. No objetivos

- Añadir funcionalidad de producto que hoy no exista: se rehace lo que ya hay, con mejores bordes.
- Conservar la API pública actual, sus `api/*.txt`, sus nombres de tipos, sus interfaces de host ni
  sus ganchos de prueba. Su forma se diseña de nuevo en §15.
- Conservar las rutas HTTP actuales ni sus DTOs de modelo: el contrato HTTP objetivo se define en §17.
- Cambiar el formato `.xpart`, el formato del diario o la semántica de reanudación.
- Introducir dependencias externas, contenedores de DI o mediadores genéricos.
- Reescribir por reescribir: si una pieza actual es correcta y simple, se puede reimplementar con un
  nombre limpio y su responsabilidad acotada; no se copia su estructura por inercia.

---

## 3. Restricciones duras y criterios de aceptación

Estas restricciones vienen de `docs/reglas-desarrollo.md` y no se negocian.

### 3.1. Restricciones duras

1. **Seguridad y corrección.** Ante duda, se conserva la garantía. Ninguna implementación puede
   hacer que un fichero con su nombre final quede incompleto, que se borre un origen antes de tiempo
   o que dos copias escriban la misma ruta.
2. **Rotura controlada, no compatibilidad.** La API pública y el contrato HTTP se diseñan de nuevo
   según §15 y §17. No hay capa de compatibilidad ni tipos «de transición»: los consumidores del
   repositorio se actualizan en el mismo corte. `api/*.txt` deja de ser una puerta de calidad y solo
   sirve como inventario histórico de lo que existía.
3. **Rendimiento.** Sin regresión medible en benchmarks ni en pruebas de escala. La E/S nunca se
   queda esperando a un disco colgado; un destino lento no frena a los demás.
4. **Solo BCL.** Nada de paquetes nuevos. `net10.0;net11.0`.
5. **Construcción verificable.** El motor nuevo se construye en una rama limpia y cada etapa deja
   build, tests y API objetivo en verde. No se publica ni se sustituye el motor actual hasta el
   corte final.
6. **Sin abstracciones preventivas.** Un puerto se crea cuando hay un consumidor real y una
   variación real, no «por si acaso».
7. **Sin nuevos parciales de funcionalidad.** Los parciales actuales se eliminan; el código nuevo
   se organiza por módulos.

### 3.2. Criterios de aceptación globales

- `dotnet build Xpress.Engine.slnx` sin warnings nuevos.
- Toda la suite objetivo en verde, incluida la de `net10.0`; los tests de caracterización de §5
  siguen pasando o se migran contra los puertos nuevos sin debilitar la aserción.
- `PublicSurfaceTests` en verde: la API pública coincide exactamente con el diseño de §15.
- `HttpContractTests` y `OpenApiTests` en verde contra el contrato objetivo de §17.
- Benchmarks dentro del umbral acordado (por ejemplo, ±5 % en throughput y latencia).
- Tests de arquitectura en verde: sin referencias prohibidas, grafo acíclico, raíz pequeña, sin
  clases `partial`.
- Tests de localización en verde: ningún texto de usuario literal en `src`.
- Tests de contrato de drivers en verde.

---

## 4. Modelo mental y glosario

El motor copia **ficheros** desde uno o varios **orígenes** hacia uno o varios **destinos**. No
bloquea: encola y reparte. Un **trabajo** (tirada) agrupa rutas y destinos. Cada fichero hacia
cada destino es una **transferencia**.

```
CopyEngine (fachada y capacidades)
   │
   ├── CopyJob  ──►  muchas Transfer  ──►  TargetState  ──►  TargetSnapshot
   │                                        │
   │                                        ├── TargetWork (contadores, cola, fallidos, no caben)
   │                                        ├── TargetLane (pausa, turno de escritura, borrado)
   │                                        └── IWorkQueue / TargetExplorer (handles públicos)
   │
   ├── SharedReader (por volumen de origen)  ──►  ReaderLane por destino
   ├── IsolatedWorker (por destino aislado)
   ├── Planner / Sync / Removal
   ├── MoveLedger
   ├── SessionJournal
   ├── ExplorerService + DeviceIndex
   ├── TelemetryService + Snapshot
   └── ReconnectMonitor + SessionMarkerService
```

| Término | En código | Qué es |
|---|---|---|
| Motor | `CopyEngine` | Fachada pública y punto de entrada. |
| Tirada / trabajo | `CopyJob` | Rutas tiradas hacia unos destinos; se puede ampliar mientras copia. |
| Destino | `TargetId` / `TargetSnapshot` (`TargetState` es el estado interno) | Un dispositivo registrado con su sesión, su raíz y su configuración. |
| Transferencia | `Transfer` | Un fichero hacia un destino. Su estado solo cambia por comandos. |
| Lector compartido | `SharedReader` | Lee un volumen una vez y reparte bloques a varios destinos. |
| Escritor aislado | `IsolatedWorker` | Destino con lector propio (USB lento, MTP…). |
| Carril | `ReaderLane` / `TargetLane` | Cola de bloques de un destino y su turno de escritura. |
| Sesión | `TargetSnapshot.SessionId` | Identidad de la sesión de un destino; va en la marca del dispositivo. |
| Marca | `TargetMarker` | Fichero de sesión en el dispositivo; se escribe antes de copiar. |
| Diario | `JournalSession` | Foto de lo pendiente y entregado para sobrevivir a un apagón. |
| Movimiento | `MoveLedger` | Decide cuándo se puede borrar un origen porque todos lo tienen. |
| No caben | `NoRoomList` | Lo que no cupo en el espacio libre; se re-encola solo o a mano. |
| Índice | `DeviceIndex` | Memoria de lo que hay en un destino para el explorador. |

---

## 5. Garantías e invariantes que no se pueden perder

Cada garantía debe tener un mecanismo claro y al menos un test que la proteja.

| # | Garantía | Dónde se protege | Test |
|---|---|---|---|
| G1 | Un fichero con su nombre final está completo e idéntico al origen. Se escribe como `.xpart` y se renombra al final. | `FileWriteSession` + `ITargetStore.Seal` | Integración + contrato de driver |
| G2 | Nunca hay dos copias vivas hacia la misma ruta de destino. | `EngineStore.ActivePaths` | `ActiveDestinationCount`, estrés |
| G3 | Un destino lento, pausado o desconectado no frena a los demás. | Lectores por volumen + carriles + `Offline` | Pruebas de pausa/desconexión |
| G4 | Un destino desconectado es una pausa: conserva su sesión y su trabajo; al volver, continúa. | `DeviceService` + `TargetMarker` + diario | Reconnect tests |
| G5 | Un origen movido se borra solo cuando todos sus destinos lo tienen completo y nadie más lo va a leer. | `MoveLedger.Decide` + `SourceUsers` | Move tests |
| G6 | Todo trabajo termina (`Completion`), también si el motor se cierra a mitad. | `CopyJob.TryFinish` + cierre ordenado | Dispose tests |
| G7 | El motor nunca crea la raíz de un destino. Si no existe, el dispositivo no está. | `AddTarget` + `RootExists` | AddTarget tests |
| G8 | Antes de escribir en un dispositivo se deja su marca de sesión (si está configurada). | `SessionMarkerService.Ensure` | Marker tests |
| G9 | Los errores definitivos fallan ya; los de dispositivo desaparecido esperan sin gastar reintentos; los de dispositivo ocupado esperan su turno. | `FailurePolicy` + `TransferService` | Retry tests |
| G10 | «No caben» corta en orden: desde el primero que no cabe, ese y los siguientes. No se salta capítulos. | `CopyPlanner.Decide` | NoRoom tests |
| G11 | Lo entregado se cuenta una sola vez por ruta; una recopia no se cobra dos veces. | `TargetLedger` | Ledger tests |
| G12 | El diario guarda lo pendiente y lo entregado; al restaurar, lo que ya está completo no se vuelve a copiar. | `JournalService` | Restore tests |
| G13 | El explorador nunca toca lo que se está copiando ni la raíz del destino, ni sale de ella. | `ExplorerService` + `IExplorerService` | Explorer tests |
| G14 | Ningún texto de usuario se escribe literal en `src`; todo sale de `Texts`/`MessageCode`. | `Texts` + `LocalizationTests` | Localización |
| G15 | El cierre es ordenado: no quedan hilos, lectores, escritores ni marcas pendientes. | `EngineComposition.DisposeAsync` | Dispose/stress |
| G16 | La E/S siempre tiene plazo; un disco colgado no bloquea el motor. | `IoGuard` + `ReasonIOException(Stalled)` | Timeout tests |
| G17 | Los eventos de un trabajo se pueden leer desde su creación; los del motor, desde la suscripción. | `EventHub` | Event tests |

---

## 6. Principios de diseño: SOLID aplicado

### 6.1. Regla de dependencias

```
┌──────────────────────────────────────────────────────────────┐
│  Public (fachada, DTOs, opciones, eventos)                   │
│  depende de Application (puertos) y de nada más              │
└──────────────────────────────┬───────────────────────────────┘
                               │
┌──────────────────────────────▼───────────────────────────────┐
│  Composition (raíz de composición)                           │
│  conoce Application + Infrastructure + Public                │
└──────────────────────────────┬───────────────────────────────┘
                               │
┌──────────────────────────────▼───────────────────────────────┐
│  Application (casos de uso, orquestación, estado)            │
│  depende de Domain y de Ports                                │
└──────────────────────────────┬───────────────────────────────┘
                               │
┌──────────────────────────────▼───────────────────────────────┐
│  Domain (modelo, estado, políticas, decisiones)              │
│  no depende de nada                                           │
└──────────────────────────────────────────────────────────────┘

Infrastructure (drivers, diario, historial, reloj, E/S, memoria)
depende de Domain y de Ports; nunca de Application ni de Public.
```

Reglas concretas:

- El **dominio** no referencia `System.IO`, `CopyEngine`, `TargetState`, `CopyJob`, locks ni
  eventos.
- La **aplicación** no referencia `CopyEngine` ni `EngineComposition`; implementa interfaces de
  capacidad y usa el modelo y los puertos.
- La **infraestructura** no referencia servicios de aplicación; implementa puertos.
- La **composición** es el único sitio que conoce clases concretas de todas las capas.
- La **fachada pública** no contiene lógica; delega en las capacidades de aplicación.

### 6.2. SRP — una razón para cambiar

Cada módulo tiene un verbo claro:

| Módulo | Verbo | No hace |
|---|---|---|
| `TransferService` | Cambiar el estado de una transferencia | Leer discos, planificar, mover |
| `ReadingService` | Decidir quién lee y repartir bloques | Decidir el estado final de la transferencia |
| `PlanningService` | Convertir rutas en transferencias | Escribir ficheros |
| `MoveService` | Decidir y ejecutar el borrado del origen | Copiar |
| `DeviceService` | Sesiones, marcas, desconexión/reconexión | Copiar |
| `ExplorerService` | Índice y operaciones del explorador | Copiar |
| `JournalService` | Guardar/restaurar la sesión | Copiar |
| `TelemetryService` | Velocidades, RAM, libre, salud | Copiar |
| `NoRoomService` | Lista «No caben» y re-encolado | Planificar todo |
| `JobService` | Lista de trabajo y comandos del trabajo | Copiar |
| `EventFormatter` | Frases localizadas de eventos | Nada más |

Anti-ejemplo: un `CopyEngine` que sabe de todo. Es lo que queremos dejar atrás.

### 6.3. OCP — abierto a extensión, cerrado a modificación

Los puntos de variación reales son pocos y ya existen:

- Driver de destino (`ITargetDriver` y sus capacidades).
- Reloj (`IClock`).
- Resolución de volúmenes (`IVolumeResolver`).
- Filtro de ficheros (`IFileFilter`).
- Prioridad de lectura (`IPriorityStrategy`).
- Papelera (`IRecycleBin`).
- Historial (`IHistorySink`).
- Almacén del diario (`IJournalStore`).
- Sonda de dispositivo (`IDeviceProbe`).

No se inventan estrategias para todo. Un `enum` con un `switch` sigue siendo mejor que tres
clases y una fábrica cuando no hay variación real.

### 6.4. LSP — los drivers son sustituibles

Un driver debe cumplir el contrato completo, no solo la parte que usa un test. Para eso:

- `TargetDriverContract` (ya existe en `Testing`) prueba cualquier implementación.
- Las capacidades (`WritesInChunks`, `Renames`, `Unbuffered`, `SetsDate`, `WritesAtOffset`,
  `FileSystem`) se declaran y se respetan; lo que no se puede hacer se rechaza al registrar.
- Un driver que no puede escribir a offset (MTP) no se trata como uno que sí: el carril y el
  borrado lo saben.

### 6.5. ISP — puertos pequeños, no interfaces dios

Mal:

```csharp
internal interface IEngineHost
{
    Lock Sync { get; }
    IReadOnlyCollection<Target> RegisteredTargets { get; }
    IReadOnlyCollection<ReaderStats> ReaderStats { get; }
    void MarkDisconnected(Target target);
    void FreeSampled(Target target, long free);
    // ... 30 miembros más
}
```

Bien:

```csharp
internal interface IReconnectCommands
{
    void MarkDisconnected(Target target);
    void Reattach(Target target, ITargetDriver driver, ReconnectHow how);
    void AfterReattach(Target target);
}

internal interface ITelemetryCommands
{
    void MarkDisconnected(Target target);
    void FreeSampled(Target target, long free);
}

internal interface ITargetQueries
{
    IReadOnlyList<Target> Snapshot();
    bool IsRegistered(Target target);
}
```

Cada consumidor declara lo que usa. Los tests pueden falsear una interfaz de tres métodos sin
construir medio motor.

### 6.6. DIP — depende de abstracciones

La aplicación depende de puertos; la infraestructura los implementa; la composición los cablea.
No hay `new FileSystemTargetDriver()` dentro de un servicio. No hay service locator.

### 6.7. Otros principios prácticos

- **KISS:** si una función cabe en 30 líneas y se entiende, no se parte en cinco clases.
- **YAGNI:** no se crea un puerto hasta que hay dos implementaciones o un test que lo necesite.
- **Fallar pronto:** validar opciones y configuración antes de abrir hilos o ficheros.
- **Errores como datos:** `ReasonCode` + `Reason`; las excepciones se reservan para lo inesperado.
- **Sin E/S bajo el candado:** ni `await`, ni llamadas a drivers, ni publicación de eventos.
- **Propiedad explícita:** cada dato mutable tiene un dueño; nadie más lo escribe.
- **DTOs inmutables:** las fotos (`EngineSnapshot`, `TargetSnapshot`, `JobProgress`…) son `record`
  con `init`; no exponen listas mutables.
- **Composición sobre herencia:** no hay jerarquías de motores; hay servicios pequeños.
- **Un solo camino para cambiar el estado:** comandos/transacciones, no setters sueltos.

---

## 7. Arquitectura de alto nivel

### 7.1. Capas y proyectos

Para no complicar el build, se propone **un solo proyecto** `Xpress.Engine.Copy` con carpetas por
capa y tests de arquitectura que verifiquen las reglas. Si el equipo crece o se quiere aislamiento
físico, se pueden separar `Xpress.Engine.Copy.Domain` y `Xpress.Engine.Copy.Application` como
proyectos internos con `InternalsVisibleTo`, sin cambiar la API pública.

```
src/Xpress.Engine.Copy/
├── Public/          # fachada y contratos públicos
├── Domain/          # modelo puro, estados, políticas, decisiones
├── Application/     # servicios de caso de uso y estado
├── Ports/           # interfaces de consumidor e infraestructura
├── Infrastructure/  # adaptadores: drivers, diario, historial, E/S, memoria
└── Composition/     # raíz de composición y cierre
```

### 7.2. Módulos

| Módulo | Responsabilidad | Estado que posee | Depende de |
|---|---|---|---|
| `Domain` | Modelo, estados, comandos, políticas, decisiones puras | Nada mutable compartido | Nada |
| `State` | `EngineStore`: único candado y estado mutable | Targets, transfers, rutas activas, usuarios de origen, bucles, contadores | Domain |
| `Transfers` | Ciclo de vida de una transferencia y comandos de reintento | — | State, Domain, puertos |
| `Reading` | Lectores compartidos, escritores aislados, colas, kick | `ReaderRegistry`, workers | Transfers, State, puertos |
| `Planning` | Expandir, sincronizar, decidir y encolar | Cola de planes, requeues | State, Transfers, Reading, Move, NoRoom, puertos |
| `Moving` | Ledger de movimiento y borrado verificado del origen | `MoveLedger` | State, Domain, puertos |
| `Devices` | Destinos, sesiones, marcas, desconexión/reconexión | `SessionMarkerService`, estado de dispositivo | State, Move, Reading, Explorer, puertos |
| `Explorer` | Índice y operaciones del explorador | `ExplorerService` (candado hoja) | State (solo consultas), puertos |
| `Journal` | Guardar y restaurar la sesión | `SessionJournal` (candado hoja) | State, Planning, Transfers, Devices, puertos |
| `Telemetry` | Velocidades, libre, RAM, salud, foto | `TelemetryService`, `SnapshotService` | State, Reading, puertos |
| `Jobs` | `CopyJob`, lista de trabajo, cancelar, copiar primero | Estado del job | State, Transfers, puertos |
| `NoRoom` | «No caben»: ver, re-encolar, vaciar, auto | `NoRoomList` (en `TargetWork`) | State, Planning, puertos |
| `Events` | `EventHub`, `EventFormatter` | Hub | Domain, puertos |
| `Diagnostics` | Contadores y volcado de estado | — | State, Reading, puertos |
| `Composition` | Construir, cablear, arrancar y cerrar | Todo | Todos |
| `Public` | `CopyEngine`, interfaces de capacidad, DTOs inmutables, handles de trabajo/explorador | — | Ports (implementaciones) y DTOs |

### 7.3. Reglas de dependencia verificables

El test de arquitectura debe fallar si:

- Un fichero de `Application`, `Domain`, `Ports` o `Infrastructure` menciona `CopyEngine`.
- Un fichero fuera de `State` menciona `EngineStore` como clase concreta (debe usar un puerto) o
  menciona `Lock`/`EngineState`/colecciones compartidas.
- Un módulo de aplicación referencia la clase concreta de otro módulo (solo su puerto).
- Un puerto expone `Lock`, `List<>`, `Dictionary<>` o `ConcurrentDictionary<>`.
- El grafo de dependencias declarado entre módulos tiene un ciclo.
- `CopyEngine.cs` supera el tamaño acordado (por ejemplo, 400 líneas) o vuelve a ser `partial`.
- Hay textos de usuario literales en `src`.
- Aparece en `Public/` un tipo mutable de estado, una interfaz dios (`I*Engine`), una interfaz
  `I*Host` heredada o un gancho de prueba; `PublicSurfaceTests` es la puerta.

---

## 8. Estado y concurrencia

### 8.1. `EngineStore`: un dueño, un candado

Todo el estado mutable compartido vive en `EngineStore`. Nadie más expone colecciones ni el
candado. El store no conoce reglas de negocio: solo guarda, protege y ofrece primitivas con
intención.

```csharp
internal sealed class EngineStore : IEngineState
{
    private readonly Lock _sync = new();
    private readonly List<Target> _targets = [];
    private readonly Dictionary<long, Transfer> _transfers = [];
    private readonly ConcurrentDictionary<string, Transfer> _activePaths = new(Planner.PathComparer);
    private readonly Dictionary<string, HashSet<Transfer>> _sourceUsers = new(Planner.PathComparer);
    private readonly List<Task> _finishedLoops = [];
    private long _transferIds;
    private long _jobIds;
    private int _targetIds;

    public T Read<T>(Func<IEngineReader, T> read)
    {
        lock (_sync) return read(new Reader(this));
    }

    public T Write<T>(Func<IEngineTransaction, T> write)
    {
        lock (_sync) return write(new Transaction(this));
    }

    public void Write(Action<IEngineTransaction> write)
    {
        lock (_sync) write(new Transaction(this));
    }

    public long NextTransferId() => Interlocked.Increment(ref _transferIds);
    public long NextJobId() => Interlocked.Increment(ref _jobIds);
    public int NextTargetId() { lock (_sync) return ++_targetIds; }
}
```

`IEngineReader` e `IEngineTransaction` son **puertos de estado**, no colecciones:

```csharp
internal interface IEngineReader
{
    IReadOnlyList<Target> Targets();
    bool IsRegistered(Target target);
    Transfer? FindTransfer(long id);
    IReadOnlyList<Transfer> TransfersOf(Target target);
    bool IsActive(string destinationPath);
    bool AnySourceUser(string source, Func<Transfer, bool> predicate);
    IReadOnlyList<Task> FinishedLoops();
}

internal interface IEngineTransaction : IEngineReader
{
    void AddTarget(Target target);
    void RemoveTarget(Target target);
    void AddTransfer(Transfer transfer);
    void RemoveTransfer(Transfer transfer);
    void SetActive(Transfer transfer);
    void RemoveActive(Transfer transfer);
    void UseSource(Transfer transfer);
    void ReleaseSource(Transfer transfer);
    void AddFinishedLoop(Task loop);
    void ClearFinishedLoops();
}
```

Ventajas:

- Una sola cerradura, un solo orden, fácil de razonar.
- Las operaciones multi-paso (completar una transferencia toca contadores, ledger, rutas activas,
  usuarios de origen, journal y job) son atómicas sin repartir el candado.
- Los tests pueden usar un `FakeEngineState` que implemente los mismos puertos.

### 8.2. Reglas de candado

1. **Nunca E/S, `await`, llamadas a drivers ni publicación de eventos con el candado cogido.**
   Se calcula dentro, se actúa fuera.
2. **Orden total:** candado de servicio (diario, marca) → candado del núcleo → candados hoja
   (índice del explorador, memoria, carril). Nunca al revés.
3. **El índice del explorador es hoja:** con su candado no se coge el del núcleo. Por eso
   `HasLiveAt` se responde sin el candado del núcleo (usa `ActivePaths` concurrente). Si no, se
   produce un interbloqueo con `Deliver → FileWritten`.
4. **El diario guarda con su candado y pide la foto al núcleo dentro.** Nunca al revés.
5. **La marca de sesión tiene su candado por destino.** Nunca coge el del núcleo dentro.
6. **Los carriles (`TargetLane`, `TargetPause`, `TargetLedger`) no cogen el candado del núcleo.**
7. **Las lecturas calientes no bloquean:** `ActivePaths` es concurrente; las fotos se copian bajo
   candado y el estado del índice se lee fuera.

### 8.3. Cancelación

- `CancellationTokenSource` por transferencia (`Transfer.Cts`).
- `CancellationTokenSource` por destino desconectado (`TargetState.Offline`), renovado al reconectar.
- `CancellationTokenSource` de cierre del motor (`_shutdown`).
- Los workers enlazan los tres tokens con `CreateLinkedTokenSource`.
- Cancelar se dispara **fuera** del candado; marcar `Cancelling` se hace dentro.
- `Transfer.Ended` se completa cuando la transferencia deja de existir para el motor (terminó,
  falló del todo o se canceló y soltó su parcial). Sirve para esperar a que una cancelación sea
  real antes de borrar.

### 8.4. Cierre ordenado

`EngineComposition.DisposeAsync` conserva la secuencia actual:

1. Guardar el diario con `closing: true`.
2. Cancelar el cierre (`_shutdown`).
3. Completar el canal de planes.
4. `Explorer.DisposeAll()`.
5. Esperar al planificador.
6. Drenar planes pendientes y cerrarlos como `PlanDropped`.
7. Esperar a reintentos (`RetryService.DrainAsync`).
8. Drenar lectores y escritores (`FinishedLoops`).
9. Esperar telemetría y vigilancia.
10. Drenar trabajo de fondo con `min(StallTimeout, AbandonedOnClose)`.
11. Cancelar las transferencias restantes (`OnCancelled`).
12. `Ram.ReleaseIdle()`.
13. Cerrar historial, completar hub, liberar `_shutdown`.

Cada paso tiene su test. El cierre no puede quedarse esperando a un disco colgado.

### 8.5. ¿Por qué no actores?

Un actor por destino (o por transferencia) sería elegante, pero:

- Las decisiones de mover necesitan una vista global (quién más lee ese origen, qué destinos lo
  tienen).
- Las rutas activas y los usuarios de origen son invariantes entre destinos.
- Añade latencia y complejidad de mensajería para un motor que ya está limitado por E/S.
- El candado único, sin E/S dentro, tiene contención baja y es mucho más fácil de depurar.

Se puede revisar en el futuro para destinos aislados, pero no es la apuesta inicial.

---

## 9. Contratos: puertos estrechos

### 9.1. Convenciones

- Un puerto por **consumidor**, no por entidad.
- Nombres con verbo: `ITransferLifecycle`, `IReadingQueue`, `IMovePort`, `ITelemetryQueries`.
- Sin `Lock`, sin colecciones mutables, sin `CopyEngine`, sin `EngineStore` concreto.
- Los métodos que cambian estado se llaman desde dentro de una transacción o son comandos
  explícitos; los que solo leen no bloquean si pueden.
- Los eventos se publican **después** de aplicar el estado, fuera del candado.
- Los puertos de infraestructura reciben `CancellationToken` y no lanzan por flujo esperado.

### 9.2. Puertos de aplicación

#### Transferencias

```csharp
internal interface ITransferLifecycle
{
    void MarkRunning(Transfer transfer);
    void OnStarted(Transfer transfer);
    SourceFile RefreshSource(Transfer transfer);
    void OnProgress(Transfer transfer, int bytes);
    void OnCompleted(Transfer transfer);
    void OnCancelled(Transfer transfer);
    void Requeue(Transfer transfer, ReasonCode reason);
    void OnAttemptFailed(Transfer transfer, Exception error);
    void CompleteAlreadyThere(Transfer transfer, bool finish = true);
    void Skip(Transfer transfer, ReasonCode reason);
    void NoRoom(Transfer transfer);
}

internal interface IRetryCommands
{
    void RetryDue(Transfer transfer);
    void CancelWaitingRetry(Transfer transfer);
    void OnProbeDeviceGone(Transfer transfer);
    bool BeginSourceWait(Transfer transfer);
    bool SourceWaitStillPending(Transfer transfer);
    void OnSourceReturned(Transfer transfer);
    void CompleteProbe(Transfer transfer, Exception error, TimeSpan delay);
}
```

#### Lectura

```csharp
internal interface IReadingQueue
{
    void Enqueue(Transfer transfer);
    void Dequeue(Transfer transfer);
    void Kick();
    void ReaderFinished(SharedReader reader);
    void IsolatedFinished(Target target, IsolatedWorker worker);
    ReaderStats StatsFor(string volume, int? targetId);
    IReadOnlyCollection<SharedReader> LiveReaders { get; }
    IReadOnlyCollection<IsolatedWorker> IsolatedWorkers { get; }
}

internal interface IReaderControl
{
    bool PauseReader(string volume);
    bool ResumeReader(string volume);
    int CancelReader(string volume);
    int SetReaderParallel(string volume, int parallel);
    SourceSwitchResult SwitchSource(string volume, string toFolder);
    ReaderHelperResult AddReaderHelper(string volume, string folder);
    bool RemoveReaderHelper(string volume, string folder);
}
```

#### Movimiento

```csharp
internal interface IMovePort
{
    void SourceReleased(Transfer transfer);
    void DropTarget(Target target);
}
```

#### Dispositivos

```csharp
internal interface IDeviceCommands
{
    void MarkDisconnected(Target target);
    void CleanLeftovers(Target target);
}

internal interface ILeftoverSink
{
    void NoteLeftover(Transfer transfer, ITargetPart part, bool deleted);
    void NoteLeftover(Transfer transfer, string partial);
}
```

#### Reintentos

```csharp
internal interface IRetryScheduler
{
    void RequeueAfter(Transfer transfer, TimeSpan delay);
    void ProbeThenRetry(Transfer transfer, Exception error);
}
```

#### «No caben»

```csharp
internal interface INoRoomPort
{
    void RoomMayHaveFreed(Target target);
}
```

#### Trabajos

```csharp
internal interface IJobCommands
{
    void Enqueue(CopyJob job, IEnumerable<string> paths,
        IReadOnlyList<(string Source, string Relative)>? fixedItems = null);
    void CancelTransfer(long transferId);
    void CancelJob(CopyJob job);
}
```

#### Explorador

```csharp
internal interface IExplorerQueries
{
    IReadOnlyList<Target> TargetsSnapshot();
    bool IsRegistered(Target target);
    ExplorerView ViewUnder(Target target, string prefix);
    bool IsBusy(Target target, string full);
    bool IsDeleting(Target target);
    bool IsWriting(Target target);
    bool HasLiveAt(Target target, string full);
}

internal interface IExplorerCommands
{
    T WhileDeleting<T>(Target target, IReadOnlyList<string> items, Func<T> work);
    void Deleted(Target target, IReadOnlyList<(string Rel, long Length)> deleted);
    void Missing(Target target, IReadOnlyList<string> rels);
    void DeletedOutside(Target target, IReadOnlyList<(string Rel, long Length)> gone, ISet<string> back);
    void CopiedOutside(Target target, IReadOnlyList<(string Rel, long Length)> arrived);
    void Renamed(Target target, string oldRel, string newRel);
}
```

#### Telemetría y foto

```csharp
internal interface ITelemetryQueries
{
    IReadOnlyList<Target> TargetsSnapshot();
    IReadOnlyList<ReaderStats> ReaderStatsSnapshot();
}

internal interface ITelemetryCommands
{
    void MarkDisconnected(Target target);
    void FreeSampled(Target target, long free);
}

internal interface ISnapshotSource
{
    EngineSnapshot CreateSnapshot();
}
```

#### Diario

```csharp
internal interface IJournalQueries
{
    JournalSession? CreateSession();
}

internal interface IJournalCommands
{
    void MarkDirty();
    void SaveIfDue();
    void SaveClosing();
}
```

#### Eventos e historial

```csharp
internal interface IEventPublisher
{
    void Publish(CopyEvent copyEvent);
}

internal interface IHistoryWriter
{
    void File(Transfer transfer, HistoryEvent kind, Reason? reason = null);
    void Device(Target target, HistoryEvent kind, string relative, string? from, long length, Reason? reason = null);
}
```

### 9.3. Puertos de infraestructura

| Puerto | Implementación por defecto | Uso |
|---|---|---|
| `IClock` | `SystemClock` | Hora del motor. |
| `IVolumeResolver` | `MountVolumeResolver` | Volumen de cada ruta. |
| `IDeviceProbe` | `FileSystemDeviceProbe` | ¿Está el dispositivo? |
| `IFileFilter` | `DefaultFileFilter` | Qué se recorre. |
| `IPriorityStrategy` | `XpressPriority` | Qué fichero se lee antes. |
| `IRecycleBin` | `PlatformRecycleBin` | Mover a la papelera. |
| `IHistorySink` | `FileHistorySink` | Historial del día. |
| `IJournalStore` | `FileJournalStore` | Guardar el diario. |
| `IIoThrottle` | `NoThrottle` | Límite de E/S. |
| `IEngineIo` | `EngineIo` | Puntos de observación de E/S. |
| `IMemoryBudget` | `MemoryManager` | RAM compartida y por destino. |
| `IMarkerService` | `SessionMarkerService` | Marca de sesión. |
| `IIoGuard` | `IoGuard` | Plazos de E/S. |

### 9.4. Eventos

- `EventHub` es el único bus. No hay mediador genérico.
- Los eventos son `record` inmutables y llevan códigos (`ReasonCode`, `MessageCode`), no textos.
- `EventFormatter` traduce evento → frase con `Texts`; no decide nada.
- Un evento se publica **después** de que el estado sea consistente, fuera del candado.
- El canal de un trabajo se abre al crearlo; el del motor, al suscribirse.

---

## 10. Módulos en detalle

### 10.1. `Domain`

- **Contiene:** `TransferState`, `TransferFlow`, comandos (`StartTransfer`, `CompleteTransfer`,
  `SkipTransfer`, `FailTransfer`, `CancelTransfer`, `RequeueTransfer`, `HoldTransfer`,
  `RetryTransfer`), `FailurePolicy`, `FailureDisposition`, `MoveDecision`, `Reason`, `ReasonCode`,
  `SourceFile`, `TargetPaths`, `PartFiles`, `SessionMarker`, `NaturalComparer`, `StructureResolver`,
  `SyncPlanner` (decisión), `RemovalPlanner` (decisión).
- **No contiene:** `System.IO`, `TargetState`, `CopyJob`, `CopyEngine`, locks, eventos, `Texts`.

**Por qué:** es la parte más valiosa y la más fácil de probar. Un cambio de regla se prueba con
un test de milisegundos, sin discos.

**Ejemplo:** `TransferFlow.Apply(state, command)` es una función pura que devuelve el nuevo estado
y los hechos de dominio. `FailurePolicy.Classify(error, connected, rootExists)` es una función
pura que devuelve `Permanent`, `Transient`, `DeviceGone` o `DeviceBusy`.

### 10.2. `State`

**Contiene:** `EngineStore`, `IEngineState`, `IEngineReader`, `IEngineTransaction`, contadores.

**Responsabilidad:** poseer y proteger el estado mutable; ofrecer primitivas con intención.

**No contiene:** reglas de negocio, E/S, eventos.

**Pruebas:** concurrencia (varios hilos leyendo/escribiendo), atomicidad de transacciones,
snapshots consistentes.

### 10.3. `Transfers`

**Contiene:** `TransferService` (implementa `ITransferLifecycle` y `IRetryCommands`),
`TransferMath` (cálculo de bytes restantes), helpers de entrega/fallo/omisión.

**Responsabilidad:** el ciclo de vida de una transferencia: empezar, progresar, completar,
cancelar, reencolar, fallar, reintentar.

**Depende de:** `IEngineState`, `IReadingQueue`, `IMovePort`, `IEventPublisher`, `IHistoryWriter`,
`IJournalCommands`, `INoRoomPort`, `IRetryScheduler`, `IClock`, `IIoGuard`, `Texts`.

**Invariantes:**
- Todo cambio de estado pasa por `Transfer.Apply` (máquina de estados).
- Completar toca: `LeaveRunning`, `Apply(CompleteTransfer)`, `Deliver`, `ForgetFailed`,
  `Job.Open--`, `Ledger.Sample`, `Forget`, `Finished`, journal, history, event, job finish.
- Cancelar: si está en curso, `LeaveRunning`; si está en cola, `Dequeue`; `Apply(CancelTransfer)`;
  `Count(-1)`; ledger; `Job.Open--`; `Forget`; `Finished`; journal; event; job finish; target idle.
- Fallar: clasificar; si es definitivo, `Count(-1)` y `FailForGood`; si el dispositivo se fue,
  `WaitForDevice`; si está ocupado, `HoldTransfer` + `RequeueAfter`; si es transitorio,
  `HoldTransfer` + `ProbeThenRetry`.
- `Finished` libera el origen y evalúa el movimiento.

**Pruebas:** transiciones, contadores, recopias, cancelación, fallos, reintentos, no-room.

### 10.4. `Reading`

**Contiene:** `ReadingService` (implementa `IReadingQueue` e `IReaderControl`),
`ReaderRegistry`, `SharedReader`, `ReaderLane`, `IsolatedWorker`, `TransferQueue`,
`ReaderStats`, `ReaderHelper`, `FileWriteSession` (pipeline común).

**Responsabilidad:** decidir quién lee, repartir bloques, escribir en los destinos y avisar al
ciclo de vida.

**Depende de:** `IEngineState` (consultas y transacciones), `ITransferLifecycle`, `ILeftoverSink`,
`IMemoryBudget`, `IIoGuard`, `IMarkerService`, `IFreeSpaceProbe`, `IEventPublisher`, `Texts`.

**Invariantes:**
- Un lector por volumen; nunca dos vivos para el mismo volumen.
- Un destino nunca recibe dos lecturas a la vez.
- Un destino escribe sus ficheros de uno en uno (turno del carril).
- Un fichero se lee una vez y se reparte por referencia a todos los destinos compartidos.
- Un destino aislado lee por su cuenta y no frena al lector compartido.
- Pausa: el lector compartido suelta el carril si se llena; el aislado se queda en el mismo byte.
- Al pausar/desconectar, el parcial se aborta y se anota como leftover.

**Simplificación clave:** `FileWriteSession` unifica el bucle de escritura:

```csharp
internal sealed class FileWriteSession
{
    public static async Task RunAsync(
        Transfer transfer,
        IBlockSource source,          // SharedReader (canal) o IsolatedWorker (lectura propia)
        IWriteTarget target,          // abre .xpart, escribe, sella, renombra
        ITransferLifecycle lifecycle,
        IIoGuard guard,
        IMarkerService markers,
        IFreeSpaceProbe freeSpace,
        CancellationToken token);
}
```

Así el lector compartido y el aislado no duplican la secuencia crítica.

**Pruebas:** reparto, carriles, pausa, cancelación, RAM, ficheros pequeños directos, MTP,
desconexión, errores de lectura/escritura.

### 10.5. `Planning`

**Contiene:** `PlanningService` (cola de planes, planner loop, requeues por carril),
`CopyPlanner` (decisión pura), `SyncService`, `RemovalService`, `PlanRequest`, `DeviceLook`.

**Responsabilidad:** convertir rutas en transferencias y decidir qué se omite, qué no cabe y qué
se borra/mueve antes de copiar.

**Depende de:** `IEngineState`, `ITransferLifecycle`, `IReadingQueue`, `IMovePort`, `INoRoomPort`,
`IEventPublisher`, `IHistoryWriter`, `IJournalCommands`, `IVolumeResolver`, `IFileFilter`,
`IIoGuard`, `Texts`.

**Separación decisión/efecto:**

```csharp
internal sealed record PlanInput(
    CopyJob Job,
    IReadOnlyList<SourceFile> Files,
    IReadOnlyDictionary<Target, TargetLook> Looks,
    IReadOnlyDictionary<Target, SyncWork?> Sync,
    CopyOptions Options,
    MoveContext? Move);

internal sealed record PlanDecision(
    IReadOnlyList<TransferPlan> Transfers,
    IReadOnlyList<SkippedFile> Skipped,
    IReadOnlyList<NoRoomFile> NoRoom,
    IReadOnlyList<ItemFailure> Failures);

internal static class CopyPlanner
{
    public static PlanDecision Decide(PlanInput input);
}
```

`PlanningService` hace la E/S (expandir, `FreeSpace`, `Stat`), construye `PlanInput`, llama a
`CopyPlanner.Decide` y aplica `PlanDecision` dentro de una transacción. Así la decisión se prueba
sin discos y el efecto es una secuencia de primitivas del store.

**Invariantes:**
- Orden natural de ficheros.
- Corte en orden para «No caben».
- Nunca dos transferencias activas a la misma ruta.
- Lo idéntico se omite si `SkipIdentical` o el modo no es `Copy`.
- Lo vacío se omite si `!CopyEmptyFiles`.
- La marca de sesión nunca se copia.
- Sincronizar/Espejo: primero borrar/mover, después copiar; si el origen no se pudo recorrer,
  no se borra nada.
- Al mover, se apunta cada leg y se espera la copia que ya va hacia esa ruta.

**Pruebas:** decisiones puras con tablas de casos; integración con destinos falsos.

### 10.6. `Moving`

**Contiene:** `MoveService`, `MoveLedger`, `MoveEntry`, `MoveLeg`, `MoveDecision`,
`MoveVerifier`.

**Responsabilidad:** decidir cuándo un origen se puede borrar y ejecutarlo con verificación.

**Depende de:** `IEngineState`, `IMovePort` (lo implementa), `IBackgroundWork`,
`IRecycleBin`, `IIoGuard`, `IEventPublisher`, `Texts`.

**Invariantes:**
- Un origen se quita solo si todos sus destinos (salvo los cancelados enteros) lo tienen completo.
- Nadie más lo va a leer (`SourceUsers`).
- Antes de quitarlo se comprueba que el origen no cambió (tamaño y fecha) y que cada destino lo
  tiene completo (carpeta: `IsIdentical`; driver: `Stat` y capacidades).
- Ante cualquier duda, se queda.
- Se asegura en disco la carpeta de destino antes de quitar (pequeños copiados enteros).
- Se quitan carpetas vacías solo hasta la carpeta tirada, nunca la raíz del volumen.

**Pruebas:** ledger puro, verificación con drivers falsos, cancelación de destino, recopia,
origen cambiado, papelera.

### 10.7. `Devices`

**Contiene:** `DeviceService` (AddTarget, validar, normalizar, reattach, reset session,
reconnect manual, free sampled, skip restored done, leftovers), `SessionMarkerService`,
`ReconnectMonitor`, `TargetMarker`.

**Responsabilidad:** identidad y ciclo de vida del dispositivo, no del fichero.

**Depende de:** `IEngineState`, `ITargetFactory`, `IMovePort`, `IReadingQueue`, `IExplorerService`,
`IJournalCommands`, `IEventPublisher`, `IClock`, `IDeviceProbe`, `Texts`.

**Invariantes:**
- La raíz del destino debe existir; nunca se crea.
- La marca de sesión manda para reconocer un dispositivo.
- Sin marca, solo se reconoce por identidad y evidencia de ficheros completados.
- Al desconectar: sesión viva, trabajo espera, E/S se corta, fallos transitorios se reencolan.
- Al reconectar: se reubican las rutas, se renueva `Offline`, se limpian leftovers, se despierta.
- `ResetSession` se niega si hay trabajo abierto.

**Pruebas:** AddTarget (marca, identidad, duplicados, otra config), reconnect, reset, leftovers.

### 10.8. `Explorer`

**Contiene:** `ExplorerService`, `DeviceIndex`, `FolderWatch`, `TargetExplorer` (handle público),
`ExplorerPaths`, `DriverTree`, `FolderTree`.

**Responsabilidad:** memoria de lo que hay en cada destino y operaciones de mirar, buscar, crear,
renombrar y borrar.

**Depende de:** `IExplorerQueries`, `IExplorerCommands`, `IEngineIo`, `IClock`, `Texts`,
`CancellationToken` de cierre.

**Invariantes:**
- Nunca toca lo que se está copiando ni la raíz.
- Nunca sale de la raíz del destino.
- Su candado es hoja: dentro no se coge el del núcleo.
- El índice se lee fuera del candado del núcleo.
- Un borrado cierra la puerta a nuevas escrituras mientras dura.

**Pruebas:** índice, browse/search, rename/delete, watchers, fuera de la raíz, dispositivo
desconectado.

### 10.9. `Journal`

**Contiene:** `JournalService` (GetJournal, Restore, RestoreMoves, SkipRestoredDone),
`SessionJournal` (guardado con candado hoja), `JournalSession`, `JournalTarget`, `JournalFile`,
`JournalMove`, `JournalConfig`.

**Responsabilidad:** persistir y restaurar la sesión.

**Depende de:** `IEngineState`, `IPlanningQueue`, `ITransferLifecycle`, `IDeviceCommands`,
`INoRoomPort`, `IJournalStore`, `IClock`, `IEventPublisher`, `Texts`.

**Invariantes:**
- La foto se toma bajo el candado del núcleo; el guardado, fuera.
- El diario nunca lanza: un fallo de guardado no para la copia.
- Al restaurar, cada destino vuelve con su sesión y espera desconectado si su dispositivo no está.
- Lo que ya está completo en el dispositivo no se vuelve a copiar.
- Un destino que ya no está en el diario deja el origen donde está.

**Pruebas:** snapshot, restore, movimientos, destinos perdidos, ficheros ya completos.

### 10.10. `Telemetry` y `Snapshot`

**Contiene:** `TelemetryService`, `FreeSpaceTracker`, `SnapshotService`, `TargetSpeed`,
`SpeedWindow`.

**Responsabilidad:** el pulso del motor y la foto para la interfaz.

**Depende de:** `ITelemetryQueries`, `ITelemetryCommands`, `IMemoryBudget`, `IJournalCommands`,
`IHealthMonitor`, `IBackgroundWork`, `IEngineIo`, `IClock`, `Texts`.

**Invariantes:**
- Un tick malo se registra en salud y el siguiente sigue.
- El libre se pregunta fuera del candado; quieto es exacto; escribiendo solo cuenta si sube.
- La ETA sale de la media, no de la instantánea.
- La foto copia bajo candado y lee el índice fuera.

**Pruebas:** velocidades, libre, ETA, RAM, salud, foto.

### 10.11. `Jobs`

**Contiene:** `CopyJob` (fachada pública), `JobService` (lista de trabajo, cancelar, copiar
primero, quitar), `WorkOrder`, `TargetWork`, `TargetLedger`, `NoRoomList`.

**Responsabilidad:** el estado del trabajo y la lista de trabajo del destino.

**Depende de:** `IEngineState`, `ITransferLifecycle`, `IReadingQueue`, `IMovePort`,
`INoRoomPort`, `IJournalCommands`, `IEventPublisher`.

**Invariantes:**
- La lista va en orden de llegada o el que el usuario movió; copiarse no lo cambia de sitio.
- Lo entregado de una sesión anterior va delante, en orden de copia.
- Cancelar saca de la lista; los contadores de sesión sí lo cuentan.
- Quitar de la lista no cambia los contadores de sesión.
- Copiar primero: aislado al principio de su cola; compartido, el lector lo elige antes.

**Pruebas:** GetWork, WorkCount, CancelFile, Remove, CopyFirst, contadores.

### 10.12. `NoRoom`

**Contiene:** `NoRoomService`, `NoRoomEntry`, `NoRoomItem`.

**Responsabilidad:** ver, re-encolar, vaciar y auto-reencolar «No caben».

**Depende de:** `IEngineState`, `IPlanningQueue` (para re-encolar ficheros fijos),
`IJournalCommands`, `IBackgroundWork`, `IEventPublisher`, `ITransferMath`.

**Invariantes:**
- Re-encolar usa las mismas rutas y el mismo orden.
- Lo que siga sin caber vuelve a la lista.
- Auto-reencolar solo si `AutoRequeueNoRoom` y hay algo.
- Los avisos seguidos se agrupan: una comprobación y, como mucho, otra después.
- No bloquea; se puede llamar con el candado del núcleo cogido (el trabajo va a background).

**Pruebas:** get/requeue/clear, auto, agrupación, fallo al encolar.

### 10.13. `Events` y `Diagnostics`

- `EventHub`: canales por suscriptor y por trabajo; completa al cerrar.
- `EventFormatter`: `Describe(CopyEvent)` y `Describe(Exception)`.
- `EngineDiagnostics`: contadores internos (`ActiveTransferCount`, `ActiveDestinationCount`,
  `ActiveReaderCount`, `ActiveIsolatedWriterCount`, `MaxReadsByVolume`, `DebugState`).

No contienen lógica de copia.

### 10.14. `Composition`

**Contiene:** `EngineComposition`, `EngineBuilder` (etapa 5), `TargetFactory`.

**Responsabilidad:** construir hojas, store, servicios, cablear puertos, arrancar bucles, exponer
fachadas y cerrar en orden.

**Regla:** es el único sitio con `new` de clases concretas y el único que conoce el orden de
construcción. No hay service locator.

Orden de construcción (sin ciclos):

```
options/services → validar
  → Clock, Io, Guard, Background, Health, Texts
  → EngineStore
  → MemoryManager, EventHub, History, Journal store
  → TargetFactory (sin lectura/transferencias)
  → NoRoomService
  → ExplorerService
  → MoveService
  → DeviceService (con lazy de lectura/transferencias)
  → ReadingService (con lazy de ITransferLifecycle)
  → TransferService
  → RetryService
  → transfers.Bind(retries)
  → JobService
  → PlanningService
  → RemovalService
  → JournalService
  → SyncService
  → SnapshotService, Diagnostics, FreeSpaceTracker, EventFormatter
  → cablear TargetFactory
  → arrancar telemetría, planner, reconnect, retries
```

Los `Func<>` perezosos solo existen donde hay un ciclo real de construcción (TargetFactory antes
de Reading/Transfers). Se documenta y se limita a la composición.

### 10.15. `Public` (fachada)

`CopyEngine` queda como clase **no partial**, de unas 300–400 líneas:

- Campos: `EngineComposition _composition`.
- `Create`, `Options`, `Culture`, `Events`, `Subscribe`, `Targets`, `Jobs`, `Readers`, `Work`,
  `Explorer`, `Telemetry`, `Sessions`, `Memory`, `Diagnostics`, `Describe`, `DisposeAsync`.
- Cada propiedad de capacidad devuelve una interfaz estrecha (`ITargets`, `IJobCommands`,
  `IReaderControl`, `IWorkQueue`, `IExplorerService`, `ITelemetry`, `ISessionControl`,
  `IMemoryStatus`, `IEngineDiagnostics`) implementada por el servicio correspondiente. No
  implementa `ICopyEngine` ni interfaces de host: esas interfaces desaparecen con la API vieja.
- No expone ganchos internos de prueba (`Hub`, `Ram`, `Timings`, `WriteLocked`…). Los tests usan
  `InternalsVisibleTo` o fakes de los puertos; la superficie pública solo tiene lo que necesita un
  consumidor real.
- No tiene lógica de copia: solo valida el borde y delega.

`Target` (mutable) desaparece: los destinos se identifican con `TargetId` y se leen como
`TargetSnapshot` inmutables. `CopyJob`, `TargetExplorer` y los DTOs de petición/plan son objetos
sellados; no guardan `CopyEngine`, sino el contexto mínimo de puertos que necesitan
(`IJobCommands`, `IExplorerService`, etc.).

---

## 11. Flujos principales

### 11.1. Copiar (`Copy`)

1. La fachada `CopyEngine` valida el borde y `Copy(request)` en `JobService` traduce la petición a
   un job y a sus destinos.
2. Crea el `CopyJob` con su canal de eventos.
3. `IPlanningQueue.Enqueue(job, paths)`; vuelve al instante.
4. `PlanningService` lee la petición y expande las rutas (E/S fuera del candado).
5. Construye `PlanInput`: ficheros, estructura por destino, libre, stats, trabajo de sync.
6. `CopyPlanner.Decide` decide transferencias, omisiones, «no caben» y fallos.
7. Dentro de una transacción: crea transferencias, cuenta, marca rutas activas, apunta usuarios
   de origen, encola.
8. Fuera del candado: publica eventos, marca el diario sucio, hace `Kick`.
9. El lector o el escritor aislado toma el relevo.

### 11.2. Lectura compartida y escritura

1. `SharedReader` elige el siguiente fichero (prioridad, «copiar primero», destinos listos).
2. Bajo candado: `Dequeue`, `MarkRunning`, reserva el destino.
3. Fuera: abre el origen, refresca tamaño/fecha, crea un `ReaderLane` por destino.
4. Cada carril espera su turno, asegura la marca, mide el libre, abre `.xpart`, escribe bloques,
   verifica el tamaño, sella y renombra.
5. Al completar: `OnCompleted` actualiza estado, ledger, contadores, journal, historial y evento.
6. El lector sigue con el siguiente fichero sin esperar a que los destinos terminen de escribir.

### 11.3. Destino aislado

1. `IsolatedWorker` toma el primer pendiente cuando el destino puede trabajar.
2. Lee el origen por su cuenta, con su presupuesto de RAM.
3. Escribe en su carril, con la misma secuencia crítica que el compartido.
4. Al quedarse sin trabajo, se retira y suelta su RAM.

### 11.4. Fallo y reintento

1. El worker captura la excepción, aborta el parcial y anota leftover.
2. Llama a `OnAttemptFailed`.
3. `FailurePolicy` clasifica:
   - **Permanent:** falla ya, con razón.
   - **DeviceGone:** marca el destino desconectado, reencola sin gastar intento.
   - **DeviceBusy:** `HoldTransfer` y `RequeueAfter(BusyPause)`.
   - **Transient:** `HoldTransfer` y `ProbeThenRetry`.
4. La sonda comprueba el dispositivo con plazo; si no responde, espera; si responde, cuenta el
   intento y reintenta o falla.
5. Si el error es de red, también se comprueba el origen; si no responde, espera sin gastar
   intento.

### 11.5. Desconexión y reconexión

1. La telemetría o la reconexión detectan que el dispositivo no responde.
2. `MarkDisconnected`: marca desconectado, publica evento, cancela `Offline` fuera del candado,
   reencola fallos transitorios.
3. El trabajo del destino espera; su sesión sigue viva.
4. La reconexión sondea la ruta; si la marca coincide (o hay identidad y evidencia), `Reattach`.
5. `Reattach`: reubica rutas de destino, cambia driver, renueva `Offline`, marca conectado,
   publica evento, reencola fallos.
6. `AfterReattach`: limpia leftovers, salta lo restaurado ya completo, mira «No caben», `Kick`.

### 11.6. Mover

1. Al terminar una transferencia, `MoveService.SourceReleased` actualiza el ledger.
2. `MoveLedger.Decide` mira: todos los destinos completos, nadie más lee el origen.
3. Si se puede quitar, se lanza la verificación en background.
4. La verificación comprueba que el origen no cambió y que cada destino lo tiene completo.
5. Antes de borrar, se vuelve a decidir bajo candado (por si alguien empezó a leerlo).
6. Se borra (o se mueve a la papelera); se publica `SourceRemoved` o `SourceKept`.
7. Si se quitan carpetas vacías, solo hasta la carpeta tirada.

### 11.7. Restaurar

1. `Restore(session)` lee las marcas de los drivers (fuera del candado).
2. Empareja destinos por sesión; los que ya están, se reutilizan; los que no, se crean.
3. Lo que ya está completo en el dispositivo se da por copiado.
4. Lo pendiente se restaura como transferencia y se encola; lo fallido y «no caben» se restauran
   en sus listas.
5. Se restauran los movimientos y se evalúan.
6. `Kick`; el trabajo sigue.

### 11.8. Cierre

Ver §8.4. La secuencia es parte del contrato y tiene tests.

---

## 12. Errores, reintentos y desconexión

### 12.1. Taxonomía

- **Definitivo:** disco lleno, fichero demasiado grande, ruta inválida, permisos. Falla ya.
- **Transitorio:** error de E/S, red caída, dispositivo ocupado. Reintenta o espera.
- **Dispositivo desaparecido:** la raíz ya no está. Espera a que vuelva, sin gastar intentos.
- **Dispositivo ocupado:** otro proceso lo usa. Espera su turno, sin gastar intentos.
- **Origen no disponible:** la carpeta de red no responde. Espera sin gastar intento.
- **Cancelado:** el usuario o el cierre. No es fallo.

### 12.2. Clasificación

`FailurePolicy.Classify(error, connected, rootExists)` devuelve:

```csharp
internal enum FailureDisposition
{
    Permanent,
    Transient,
    DeviceGone,
    DeviceBusy,
}
```

Reglas:
- Si el dispositivo no está o su raíz no existe: `DeviceGone`.
- Si el error es de dispositivo ocupado (`DeviceBusy`): `DeviceBusy`.
- Si es un error de red o E/S recuperable: `Transient`.
- Si es definitivo: `Permanent`.

### 12.3. Presupuesto de reintentos

- `CopyOptions.Retries` (por fichero).
- `CopyOptions.RetryDelays` (espera entre intentos).
- `EngineTimings.NetworkProbeWindow`, `DeviceProbeWindow`, `ProbeTimeout`, `ProbeBackoff`,
  `SourceWaitLimit`.
- El intento se cuenta al completar la sonda, no al fallar, para no gastar intentos por un
  dispositivo que se fue.

### 12.4. «No caben»

- Se decide al planificar, con el libre del destino y lo que queda por escribir.
- Corte en orden: desde el primero que no cabe, ese y los siguientes.
- No es un fallo ni cuenta en los contadores del destino.
- Se re-encola a mano o solo (`AutoRequeueNoRoom`), con las mismas rutas y orden.
- Lo que siga sin caber vuelve a la lista.

---

## 13. Memoria

### 13.1. Modos

- **Bounded:** cada destino tiene una cola acotada por fichero. Si el fichero cabe en la RAM libre
  y no se limita la RAM, se encola entero; si no, la cola baja a `ProcessRam + ExtraRam` y el
  lector espera al destino más lento. RAM predecible.
- **Throughput:** la cola no tiene tope; el lector no espera a nadie; solo limita la RAM
  compartida. Los rápidos se adelantan.

### 13.2. Presupuestos

- `MemoryManager` posee el presupuesto compartido, los topes por destino aislado, la reserva del
  sistema y la devolución de búferes.
- Cada bloque tiene contador de referencias; se libera en `finally`.
- `ReleaseIdle` devuelve búferes guardados; la telemetría lo hace cuando no hay trabajo.
- Un destino aislado tiene su propio `RamBudget`; su pool se limpia al terminar el worker.

### 13.3. Reglas

- Nunca se retiene RAM esperando a un destino pausado: el carril se suelta.
- Nunca se reserva RAM sin un `finally` que la libere.
- La foto de RAM se toma bajo candado; el pool se lee con sus contadores.
- Un bloque se entrega por referencia; cada carril libera su referencia.

---

## 14. Drivers y extensibilidad

### 14.1. Contrato objetivo del driver

El contrato de driver se diseña de nuevo, separando capacidades pequeñas. El motor consume solo la
capacidad que necesita cada colaborador; el registro de un destino pide un `ITargetDriver` que las
compone todas, sin adaptadores de compatibilidad:

```csharp
public interface ITargetDriver :
    ITargetProbe, ITargetStore, ITargetSpace, ITargetMarkers, ITargetBrowser
{
    string Root { get; }
    TargetDriverCapabilities Capabilities { get; }
}

public interface ITargetProbe
{
    bool RootExists();
    bool Responds();
}

public interface ITargetStore
{
    IReadOnlyList<TargetFileStat?> Stat(IReadOnlyList<string> paths);
    ITargetPart OpenWrite(string relative, long length);
    void Rename(string from, string to);
    void Delete(string relative);
    void DeletePart(string relative);
    void CreateFolder(string relative);
}

public interface ITargetSpace
{
    long? FreeSpace();
}

public interface ITargetMarkers
{
    bool TryReadMarker(out Guid? session);
    DateTime? MarkerWrittenUtc();
    void WriteMarker(Guid session);
    void DeleteMarker();
}

public interface ITargetBrowser
{
    BrowseEntry? Entry(string relative);
    IReadOnlyList<BrowseEntry> List(string relative);
}
```

`ITargetDriver` no se «hereda por compatibilidad»: es el punto de entrada que se registra en
`ITargets.Add(TargetRegistration)`, y cada consumidor interno recibe únicamente la interfaz pequeña
que usa. `FileSystemTargetDriver` implementa el conjunto directamente; si una implementación no
soporta una capacidad, lo declara en `TargetDriverCapabilities` y falla de forma explícita, no con
un método silenciosamente vacío.

### 14.2. Capacidades

- `WritesInChunks`, `Renames`, `Unbuffered`, `SetsDate`, `WritesAtOffset`, `FileSystem`.
- Al registrar, se valida que la configuración sea posible con las capacidades.
- Un driver que no puede escribir a offset no se trata como uno que sí.
- Un driver que no pone fecha se verifica por tamaño, no por fecha.

### 14.3. Contrato

`Testing.TargetDriverContract` prueba cualquier driver: raíz, stat, escribir, renombrar, borrar,
marca, libre, errores y cada capacidad declarada. Un driver nuevo debe pasarlo antes de integrarse.
El contrato es del diseño nuevo: no hay adaptadores para conservar firmas anteriores.

### 14.4. Otros puntos de extensión

- `IClock` para tests deterministas.
- `IVolumeResolver` para volúmenes montados.
- `IFileFilter` para qué se recorre.
- `IPriorityStrategy` para el orden de lectura.
- `IRecycleBin` para la papelera.
- `IHistorySink` para el historial.
- `IJournalStore` para el diario.
- `IIoThrottle` para limitar E/S.

No se añaden más sin una necesidad real.

---

## 15. API pública objetivo

La API pública se diseña **desde cero** para el motor nuevo. No se conserva la forma de la API
anterior ni se añaden capas de compatibilidad: los consumidores del repositorio (host, servidor,
`Devices`, `Platform`, tests) se actualizan al nuevo contrato en el mismo corte. Las referencias a
`api/*.txt` en este documento son solo inventario de lo que existía; el snapshot no es una puerta de
calidad.

### 15.1. Principios

1. **Namespace único para lo público.** Todos los tipos públicos viven en `Xpress.Engine.Copy`; lo
   interno vive en `Xpress.Engine.Copy.Internal`. La carpeta `Public/` se usa para organizar el
   código fuente, no para trocear namespaces.
2. **La fachada es fina y sin interfaz dios.** `CopyEngine` es una clase `sealed` que expone
   capacidades pequeñas como propiedades (`ITargetCatalog`, `IJobCommands`, `IReaderControl`,
   `IWorkQueue`, `IExplorerService`, `ITelemetry`, `ISessionControl`, `IMemoryControl`,
   `IEngineDiagnostics`). No existe `ICopyEngine` ni interfaces `I*Host`.
3. **Estado inmutable hacia fuera.** Los destinos se identifican con `TargetId` y se leen como
   `TargetSnapshot` inmutables. `Target` mutable desaparece; no se exponen listas, diccionarios ni
   el candado interno.
4. **Peticiones inmutables y explícitas.** `CopyRequest`, `CloneRequest`, `RemovalRequest` y
   `SyncRequest` son `sealed record`; los destinos se pasan por `TargetId`, no por objetos vivos.
5. **Sin ganchos de prueba en lo público.** `Hub`, `Ram`, `Timings`, `WriteLocked` y similares
   desaparecen de la API. Los tests acceden a lo interno por `InternalsVisibleTo` o usan fakes de
   los puertos.
6. **Sin promesas de compatibilidad.** No hay `[Obsolete]` preventivos, adaptadores «de transición»
   ni sinónimos heredados. Si un nombre no encaja con la responsabilidad, no se incluye.

### 15.2. Fachada `CopyEngine`

```csharp
namespace Xpress.Engine.Copy;

public sealed class CopyEngine : IAsyncDisposable
{
    public static CopyEngine Create(EngineOptions? options = null, EngineServices? services = null);

    public EngineOptions Options { get; }
    public CultureInfo Culture { get; set; }

    public ITargetCatalog Targets { get; }
    public ITargetControl TargetCommands { get; }
    public IJobCommands Jobs { get; }
    public IReaderControl Readers { get; }
    public IWorkQueue Work { get; }
    public IExplorerService Explorer { get; }
    public ITelemetry Telemetry { get; }
    public ISessionControl Sessions { get; }
    public IMemoryControl Memory { get; }
    public IEngineDiagnostics Diagnostics { get; }

    public IAsyncEnumerable<CopyEvent> Events { get; }
    public IDisposable Subscribe(Action<CopyEvent> handler);

    public string Describe(Exception error);
    public string Describe(CopyEvent e);

    public ValueTask DisposeAsync();
}
```

`CopyEngine` solo valida argumentos de borde, resuelve valores por defecto y delega en la
composición. Cada propiedad de capacidad devuelve una interfaz implementada por el servicio de su
módulo; ningún consumidor necesita el resto del motor.

### 15.3. Destinos e identidad

```csharp
public readonly record struct TargetId(int Value);
public readonly record struct JobId(long Value);

public enum TargetConnection { Connected, Disconnected, Paused }

public sealed record TargetRegistration(
    ITargetDriver Driver,
    TargetConfig? Config = null,
    DeviceIdentity? Identity = null);

public sealed record TargetSnapshot(
    TargetId Id,
    string Root,
    string? Alias,
    DeviceIdentity Identity,
    TargetConnection Connection,
    Guid? SessionId,
    WriteMode WriteMode,
    int Priority,
    TargetCounters Counters,
    NoRoomSnapshot NoRoom);
```

`TargetCounters`, `NoRoomSnapshot` y el resto de fotos son `sealed record` inmutables. `TargetId`
es un valor estable durante la vida del proceso; nunca se reutiliza tras un corte. `DeliveredFile`
sigue representando una entrega confirmada y se consulta por destino, no desde un objeto mutable.

### 15.4. Capacidades

```csharp
public interface ITargetCatalog
{
    IReadOnlyList<TargetSnapshot> List();
    TargetSnapshot? Get(TargetId id);
    TargetId Add(TargetRegistration registration);
}

public interface ITargetControl
{
    bool IsPaused { get; }

    void Pause(TargetId id, PauseAt? at = null);
    void Resume(TargetId id);
    void Reconnect(TargetId id, string? newRoot = null);
    void Cancel(TargetId id);
    Guid ResetSession(TargetId id);

    void SetAlias(TargetId id, string? alias);
    void SetPriority(TargetId id, int priority);
    void SetWriteMode(TargetId id, WriteMode mode);
    void SetLabels(TargetId id, IReadOnlyDictionary<string, string> labels);
    void SetDefaultPause(TargetId id, PauseAt pause);

    void PauseAll();
    void ResumeAll();

    IReadOnlyList<DeliveredFile> Delivered(TargetId id);
    int ForgetDelivered(TargetId id, IReadOnlyList<string> paths);
}

public interface IJobCommands
{
    CopyJob Copy(CopyRequest request);
    CopyJob Clone(CloneRequest request);
    CopyJob Remove(RemovalRequest request);
    IReadOnlyList<SyncPlan> PlanSync(SyncRequest request);
    IReadOnlyList<RemovalPlan> PlanRemoval(RemovalRequest request);
}

public interface IReaderControl
{
    IReadOnlyList<ReaderSnapshot> List();
    SourceSwitchResult SwitchSource(string volume, string toFolder);
    int SetParallel(string volume, int parallel);
    ReaderHelperResult AddHelper(string volume, string folder);
    bool RemoveHelper(string volume, string folder);
    bool Pause(string volume);
    bool Resume(string volume);
    int Cancel(string volume);
}

public interface IWorkQueue
{
    IReadOnlyList<WorkItem> List(TargetId target);
    IReadOnlyList<NoRoomItem> NoRoom(TargetId target);

    bool Cancel(TargetId target, long transferId);
    int Remove(TargetId target, IReadOnlyList<long> transferIds);
    bool CopyFirst(TargetId target, long transferId);
    void RetryFailed(TargetId target);

    CopyJob? RequeueNoRoom(TargetId target, IReadOnlyList<long>? ids = null);
    int ClearNoRoom(TargetId target);
}

public interface IExplorerService
{
    TargetExplorer Open(TargetId target, ExplorerOptions? options = null);
}

public interface ITelemetry
{
    EngineSnapshot Snapshot();
    EngineHealthInfo Health();
}

public interface ISessionControl
{
    JournalSession? GetJournal();
    CopyJob? Restore(JournalSession session, CopyOptions? options = null);
}

public interface IMemoryControl
{
    MemorySnapshot Snapshot();
    MemoryProfile Profile { get; }
    MemoryPreset Preset { get; }

    void Apply(MemoryProfile profile);
    void SetMode(MemoryMode mode);
    void SetLimitRam(bool limit);
    void SetProcessRam(long bytes);
    void SetExtraRam(long bytes);
    void SetKeepFreeRam(long bytes);
}

public interface IEngineDiagnostics
{
    string Dump();
    IReadOnlyDictionary<string, long> Counters();
}
```

Cada interfaz agrupa un caso de uso o una familia de comandos de un mismo recurso; ninguna mezcla
estado mutable, E/S y consultas de otro módulo. Si una capacidad crece sin control, se parte en dos
interfaces y se añade la propiedad correspondiente en `CopyEngine`; no se engorda la existente.

### 15.5. Peticiones, planes y handles

```csharp
public sealed record CopyRequest(
    IReadOnlyList<string> Paths,
    IReadOnlyList<TargetId> Targets,
    CopyOptions? Options = null);

public sealed record CloneRequest(
    TargetId Source,
    IReadOnlyList<TargetId> Destinations,
    CopyOptions? Options = null);

public sealed record RemovalRequest(
    IReadOnlyList<string> Paths,
    IReadOnlyList<TargetId> Targets,
    CopyOptions? Options = null);

public sealed record SyncRequest(
    IReadOnlyList<string> Paths,
    IReadOnlyList<TargetId> Targets,
    CopyOptions? Options = null);

public sealed class CopyJob
{
    public JobId Id { get; }
    public CopyOptions Options { get; }
    public IReadOnlyList<TargetId> Targets { get; }

    public Task<JobResult> Completion { get; }
    public Task WhenPlanned { get; }
    public IAsyncEnumerable<CopyEvent> ReadEvents(CancellationToken cancellationToken = default);

    public JobProgress GetProgress();
    public IReadOnlyList<TransferInfo> GetTransfers();

    public void Add(string path);
    public void Add(IEnumerable<string> paths);
    public void Cancel();
    public void CancelFile(long transferId);
}

public sealed class TargetExplorer : IAsyncDisposable
{
    public TargetId Target { get; }
    public IndexInfo? Index { get; }
    public bool IsVirtual { get; }

    public FolderListing Browse(string folder = "", bool showSkipped = false);
    public SearchResult Search(
        string query,
        string folder = "",
        int limit = 500,
        bool showSkipped = false,
        CancellationToken cancellationToken = default);
    public FolderWatch Watch(string folder = "");

    public string CreateFolder(string folder, string name);
    public string Rename(string path, string newName);
    public Task<DeleteResult> Delete(
        IReadOnlyList<string> paths,
        IProgress<DeleteProgress>? progress = null,
        string? keep = null,
        CancellationToken cancellationToken = default);
    public Task<DeleteResult> RemoveDropped(
        RemovalPlan plan,
        IProgress<DeleteProgress>? progress = null,
        CancellationToken cancellationToken = default);

    public void SetIndexDepth(IndexDepth depth);
    public void SetIndexSkip(IReadOnlyList<string> folders);
    public void SetVirtual(bool on);
    public void SetHideIndexSkip(bool on);

    public ValueTask DisposeAsync();
}
```

`CopyJob` y `TargetExplorer` son handles sellados que delegan en los servicios; no guardan
`CopyEngine`. `CloneRequest` conserva la semántica: cada destino recibe lo que tiene `Source` en la
misma ruta relativa y se lee de los orígenes originales.

### 15.6. Contratos de datos y contratos externos

- **DTOs inmutables:** `CopyEvent` y sus derivados, `EngineSnapshot`, `TargetSnapshot`,
  `ReaderSnapshot`, `JobProgress`, `TransferInfo`, `WorkItem`, `NoRoomItem`, `BrowseEntry`,
  `FolderListing`, `SearchResult`, `DeleteProgress`, `DeleteResult`, `JournalSession`,
  `HistoryEntry`, `DeliveredFile`, `EngineHealthInfo`, `MemorySnapshot` son `sealed record` (o
  `record struct`) con colecciones expuestas como `IReadOnlyList<>`/`IReadOnlyDictionary<>`.
- **Opciones:** `EngineOptions`, `CopyOptions`, `CopyMode`, `TargetConfig`, `MoveOptions`,
  `MemoryProfile`, `MemoryPreset`, `ExplorerOptions` son inmutables. Los valores por defecto se
  aplican en la fábrica `CopyEngine.Create` o en la validación de la petición, nunca mutando el
  objeto recibido.
- **Contratos de extensión:** `IClock`, `IDeviceProbe`, `IFileFilter`, `IHistorySink`,
  `IIoThrottle`, `IJournalStore`, `IPriorityStrategy`, `IRecycleBin`, `IVolumeResolver` y las
  capacidades de driver (§14.1) viven en `Public/Contracts/`. Todos son puertos pequeños; no hay
  interfaces que mezclen E/S, estado y eventos.
- **Eventos y códigos:** `CopyEvent` mantiene los hechos de dominio (`FileCompleted`, `FileFailed`,
  `FileCancelled`, `FileDeleted`, `DuplicateIdentity`, etc.) y los códigos
  `MessageCode`/`ReasonCode` se conservan como vocabulario observable. Los textos se formatean con
  `CopyEngine.Describe(evento/error)` usando la cultura actual.
- **Errores:** los métodos síncronos lanzan `ArgumentException`, `ArgumentOutOfRangeException`,
  `InvalidOperationException` o errores de dominio tipados cuando la petición no es válida; las
  operaciones asíncronas respetan `CancellationToken` y no convierten cancelación de cliente en
  error genérico. Ningún método devuelve `null` para IDs inexistentes salvo que el contrato lo diga
  (`Get`, `GetJournal`, `Restore`).

### 15.7. Qué desaparece de la API

| Desaparece | Sustituto objetivo |
|---|---|
| `ICopyEngine` | `CopyEngine` con propiedades de capacidad (§15.2) |
| `IExplorerHost`, `IReconnectHost`, `ITelemetryHost` | Se eliminan; las capacidades públicas cubren esos casos |
| `Target` mutable (`Pause`, `Resume`, `Priority`, `WorkList`, `Explorer`…) | `TargetId` + `TargetSnapshot` + `ITargetControl` / `IWorkQueue` / `IExplorerService` |
| `TargetWorkList` | `IWorkQueue` |
| `EngineReaders` / `ReaderControl` | `IReaderControl` |
| `EngineMemory` | `IMemoryControl` |
| `CopyEngine.AddTarget(string/driver)` | `ITargetCatalog.Add(TargetRegistration)` |
| `CopyEngine.Copy(string, targets)` / `Clone(Target, …)` | `IJobCommands.Copy(CopyRequest)` / `Clone(CloneRequest)` con `TargetId` |
| `CopyEngine.GetSnapshot` / `GetJournal` / `Restore` | `ITelemetry.Snapshot()` / `ISessionControl.GetJournal()` / `Restore(...)` |
| `Target.GetDelivered` / `ForgetDelivered` | `ITargetControl.Delivered` / `ForgetDelivered` |
| `CopyEngine.Events` + `SubscribeEvents` | `CopyEngine.Events` + `Subscribe(Action<CopyEvent>)` |
| Ganchos internos (`Hub`, `Ram`, `Timings`, `WriteLocked`…) | `InternalsVisibleTo` y fakes de puertos |

No se escriben adaptadores que emulen los tipos anteriores. El host y los proyectos consumidores se
actualizan contra esta superficie en el corte (§19.5).

---

## 16. Estructura del motor que se va a construir

Esta sección es la **estructura objetivo definitiva**: qué carpetas hay, qué fichero existe en cada
una, qué tipo contiene y de qué depende. Al terminar la construcción no debe quedar ningún
fichero del motor actual sin destino conocido.

### 16.1. Decisiones de organización

1. **Un solo proyecto.** `Xpress.Engine.Copy` con carpetas por capa y tests de arquitectura que
   verifican las reglas. Si algún día hace falta aislamiento físico, se pueden separar
   `Xpress.Engine.Copy.Domain` y `Xpress.Engine.Copy.Application` como proyectos internos sin tocar
   la API pública.
2. **Dos namespaces, no más.** `Xpress.Engine.Copy` para lo público y `Xpress.Engine.Copy.Internal`
   para todo lo demás. La **carpeta** dice qué hace un tipo; el **namespace** dice si es API. Al
   diseñar la API nueva no hay que conservar namespaces ni nombres heredados: se eligen los que
   describen la responsabilidad actual.
3. **La visibilidad es ortogonal a la capa.** Un driver público
   (`FileSystemTargetDriver`) vive en `Infrastructure/Drivers/` pero conserva el namespace público.
   Un tipo interno que solo usa la composición vive en `Composition/` con namespace interno.
4. **Un tipo principal por fichero.** El nombre del fichero es el nombre del tipo. Las familias de
   DTOs inmutables (eventos, fotos, peticiones/planes) pueden compartir fichero si son un contrato
   único.
5. **Cero clases `partial`.** Los parciales actuales se sustituyen por servicios o colaboradores
   (§16.6). Un tipo grande se parte por responsabilidad, no por comodidad de edición.
6. **La raíz de composición es el único sitio con `new` de servicios concretos.** Ningún servicio
   construye a otro: recibe su puerto por constructor.
7. **Sin estado estático mutable.** Solo constantes y funciones puras estáticas. Nada de
   `ServiceLocator`, `Current`, `Instance` ni singletons.
8. **Tamaños guía.** Fachada `CopyEngine` ≤ 400 líneas; servicio típico ≤ 300; fichero ≤ 500.
   Si se pasa, es señal de que hay que extraer un colaborador.
9. **Recursos en `Resources/`.** `Strings.resx` y `Strings.es.resx` se quedan donde están porque la
   ruta afecta a la generación de recursos y a los tests de localización.
10. **La superficie pública es exactamente la de §15.** `PublicSurfaceTests` hace cumplir que no
    aparece un tipo o miembro público no previsto, que no hay estado mutable expuesto, ni interfaces
    dios, ni ganchos de prueba. `api/*.txt` no se actualiza ni se usa como contrato.

### 16.2. Árbol completo de `src`

```
src/Xpress.Engine.Copy/
├── Xpress.Engine.Copy.csproj          # net10.0;net11.0, solo BCL, InternalsVisibleTo tests
├── BannedSymbols.txt                  # reglas que vigila el compilador
├── AGENTS.md                          # guía para quien consume el motor
│
├── Public/                            # API pública (namespace Xpress.Engine.Copy)
│   ├── CopyEngine.cs                  # fachada delgada; no partial; ≤ 400 líneas
│   ├── DeviceIdentity.cs              # identidad estable de un dispositivo
│   ├── FolderWatch.cs                 # observación de carpetas para el explorador
│   ├── PauseAt.cs                     # punto de pausa (enum público)
│   ├── Capabilities/                  # capacidades estrechas que expone CopyEngine
│   │   ├── ITargetCatalog.cs
│   │   ├── ITargetControl.cs
│   │   ├── IJobCommands.cs
│   │   ├── IReaderControl.cs
│   │   ├── IWorkQueue.cs
│   │   ├── IExplorerService.cs
│   │   ├── ITelemetry.cs
│   │   ├── ISessionControl.cs
│   │   ├── IMemoryControl.cs
│   │   └── IEngineDiagnostics.cs
│   ├── Targets/
│   │   ├── TargetId.cs                # TargetId y JobId
│   │   ├── TargetRegistration.cs      # petición de alta de destino
│   │   ├── TargetSnapshot.cs          # TargetSnapshot, TargetConnection, TargetCounters, NoRoomSnapshot
│   │   └── DeliveredFile.cs
│   ├── Jobs/
│   │   ├── CopyJob.cs                 # handle de trabajo; no guarda CopyEngine
│   │   ├── JobProgress.cs             # JobProgress y JobResult
│   │   ├── JobSnapshot.cs
│   │   ├── Requests.cs                # CopyRequest, CloneRequest, RemovalRequest, SyncRequest
│   │   └── Plans.cs                   # SyncPlan, RemovalPlan, SyncFile
│   ├── Contracts/                     # contratos públicos de extensión
│   │   ├── IClock.cs
│   │   ├── IDeviceProbe.cs
│   │   ├── IFileFilter.cs
│   │   ├── IHistorySink.cs
│   │   ├── IIoThrottle.cs
│   │   ├── IJournalStore.cs
│   │   ├── IPriorityStrategy.cs
│   │   ├── IRecycleBin.cs
│   │   ├── ITargetDriver.cs           # compone las capacidades de abajo
│   │   ├── ITargetProbe.cs
│   │   ├── ITargetStore.cs
│   │   ├── ITargetSpace.cs
│   │   ├── ITargetMarkers.cs
│   │   ├── ITargetBrowser.cs
│   │   ├── ITargetPart.cs
│   │   ├── TargetDriverTypes.cs       # TargetFileStat, TargetDriverCapabilities
│   │   └── IVolumeResolver.cs
│   ├── Options/
│   │   ├── CopyOptions.cs             # CopyOptions, CopyMode, Structure
│   │   ├── EngineOptions.cs           # EngineOptions, MemoryOptions, ExplorerOptions…
│   │   ├── MemoryPreset.cs            # MemoryPreset, MemoryProfile, MemoryPresets
│   │   ├── MoveOptions.cs             # MoveOptions, SourceRemoval
│   │   └── TargetConfig.cs            # TargetConfig, ReadStrategy, WriteMode, VerifyMode…
│   ├── Events/
│   │   ├── CopyEvent.cs               # CopyEvent y todos los records de evento
│   │   ├── EngineErrors.cs            # mensajes de error públicos
│   │   ├── MessageCode.cs
│   │   └── ReasonCode.cs
│   ├── Snapshots/
│   │   ├── EngineSnapshot.cs          # EngineSnapshot, ReaderSnapshot, TransferInfo, EngineHealthInfo, MemorySnapshot
│   │   └── WorkItem.cs                # WorkItem, WorkState, NoRoomItem
│   ├── Explorer/
│   │   ├── ExplorerDtos.cs            # BrowseEntry, FolderListing, SearchResult, DeleteResult…
│   │   └── TargetExplorer.cs          # handle del explorador de un destino
│   ├── Reading/
│   │   ├── ReadCandidate.cs           # candidato de lectura para IPriorityStrategy
│   │   └── ReaderControlResults.cs    # SourceSwitchResult, ReaderHelperResult, ReaderHelperRequest
│   ├── History/
│   │   └── History.cs                 # HistoryEvent, HistoryEntry, DayHistory
│   └── Journal/
│       └── JournalSession.cs          # JournalSession, JournalTarget, JournalFile, JournalMove…
│
├── Domain/                            # modelo y decisiones puras (namespace Internal)
│   ├── Transfers/
│   │   ├── TransferState.cs           # Pending, Running, Completed, Skipped, Failed, Cancelled
│   │   ├── TransferFlow.cs            # máquina de estados pura
│   │   ├── TransferCommand.cs         # Start, Progress, Complete, Cancel, Skip, Fail, Requeue…
│   │   └── TransferDomainEvent.cs     # hechos de dominio que devuelve la máquina
│   ├── Failures/
│   │   ├── FailureDisposition.cs      # Permanent, Transient, DeviceGone, DeviceBusy
│   │   ├── FailurePolicy.cs           # clasificación pura del fallo
│   │   └── ErrorClassifier.cs         # códigos de error de Windows, Linux y macOS
│   ├── Moving/
│   │   ├── MoveTarget.cs              # valor: sesión, raíz y ruta relativa
│   │   └── MoveVerdict.cs             # Wait / Keep / Remove, sin Target ni Transfer
│   ├── Planning/
│   │   ├── CopyPlanner.cs             # decisión pura de qué copiar, omitir y no cabe
│   │   ├── RemovalPlanner.cs          # decisión pura de qué borrar/mover antes de copiar
│   │   └── SyncPlanner.cs             # decisión pura de sincronización/espejo
│   └── Paths/
│       ├── TargetPaths.cs             # composición de rutas de destino
│       ├── PartFiles.cs               # extensión .xpart y rutas de parciales
│       ├── StructureResolver.cs       # estructura plana/espejo/relativa
│       ├── NaturalComparer.cs         # orden natural de ficheros
│       ├── PlannerPaths.cs            # comparador y helpers puros de rutas
│       └── SessionMarkerName.cs       # nombre y detección de la marca de sesión
│
├── Application/                       # casos de uso y estado (namespace Internal)
│   ├── Configuration/
│   │   └── EngineTimings.cs           # tiempos internos derivados de EngineOptions
│   ├── State/
│   │   ├── EngineStore.cs             # único dueño del estado y del candado
│   │   ├── IEngineState.cs            # fachada del store para servicios
│   │   ├── IEngineReader.cs           # lectura dentro de transacción
│   │   ├── IEngineTransaction.cs      # escritura con intención
│   │   ├── Transfer.cs                # entidad mutable de una transferencia
│   │   ├── TargetState.cs             # estado mutable de un destino
│   │   └── MemoryFacade.cs            # implementa IMemoryControl sobre el estado
│   ├── Transfers/
│   │   ├── TransferService.cs         # ciclo de vida (ITransferLifecycle)
│   │   ├── TransferMath.cs            # bytes restantes, progreso, ETA de una transferencia
│   │   └── RetryService.cs            # reintentos y sondas (IRetryCommands/IRetryScheduler)
│   ├── Reading/
│   │   ├── ReadingService.cs          # quién lee y reparto (IReadingQueue)
│   │   ├── ReaderRegistry.cs          # lectores vivos por volumen
│   │   ├── SharedReader.cs            # lector compartido por volumen
│   │   ├── ReaderPicker.cs            # elige el siguiente fichero del lector
│   │   ├── ReaderLane.cs              # carril de escritura de un destino
│   │   ├── IsolatedWorker.cs          # lector/escritor de un destino aislado
│   │   ├── FileWriteSession.cs        # pipeline único de escritura y renombrado
│   │   ├── DirectCopy.cs              # copia directa para ficheros pequeños
│   │   ├── TransferQueue.cs           # cola de transferencias del lector
│   │   ├── ReaderStats.cs             # estadísticas de un lector
│   │   ├── ReaderHelper.cs            # lector auxiliar de una carpeta
│   │   ├── TargetLane.cs              # turno de planificación por destino
│   │   ├── TargetPause.cs             # pausa de un destino
│   │   └── Volumes.cs                 # agrupación por volumen
│   ├── Planning/
│   │   ├── PlanningService.cs         # expansión, decisión y encolado (IPlanningQueue)
│   │   ├── SyncService.cs             # aplicación de la decisión de sincronización
│   │   ├── RemovalService.cs          # aplicación de la decisión de borrado previo
│   │   └── TargetTree.cs              # árbol de destino (carpeta o driver)
│   ├── Moving/
│   │   ├── MoveService.cs             # decide y ejecuta el borrado del origen (IMovePort)
│   │   ├── MoveLedger.cs              # ledger de lo entregado por destino
│   │   ├── MoveEntry.cs               # estado de un origen en movimiento
│   │   ├── MoveLeg.cs                 # una pata destino del movimiento
│   │   └── MoveVerifier.cs            # verificación previa al borrado
│   ├── Devices/
│   │   ├── DeviceService.cs           # desconexión, reconexión, leftovers, reset
│   │   ├── TargetService.cs           # AddTarget, validación, normalización
│   │   ├── ReconnectMonitor.cs        # sondeo de dispositivos desconectados
│   │   ├── SessionMarkerService.cs    # asegura y lee la marca de sesión
│   │   └── TargetMarker.cs            # estado de marca por destino
│   ├── Explorer/
│   │   ├── ExplorerService.cs         # implementa IExplorerService y coordina
│   │   ├── ExplorerBrowser.cs         # browse, search, listados
│   │   ├── ExplorerEditor.cs          # crear, renombrar, borrar
│   │   ├── DeviceIndex.cs             # índice en memoria de un destino
│   │   ├── IndexCrawler.cs            # recorrido y revalidación del índice
│   │   ├── IndexChanges.cs            # aplicación de hechos al índice
│   │   ├── IndexWatcher.cs            # observación de cambios
│   │   ├── IndexOutside.cs            # cambios hechos fuera del motor
│   │   ├── ExplorerPaths.cs           # normalización de rutas del explorador
│   │   └── AppleDoubleOrphans.cs      # restos ._ de macOS
│   ├── Journal/
│   │   ├── JournalService.cs          # guardar y restaurar la sesión
│   │   └── SessionJournal.cs          # guardado periódico con candado hoja
│   ├── Telemetry/
│   │   ├── TelemetryService.cs        # pulso, salud y libre
│   │   ├── FreeSpaceTracker.cs        # muestreo de espacio libre
│   │   ├── SnapshotService.cs         # foto para la interfaz
│   │   ├── TargetSpeed.cs             # velocidad por destino
│   │   ├── SpeedSamples.cs            # muestras de velocidad
│   │   └── SpeedWindow.cs             # ventana deslizante
│   ├── Jobs/
│   │   ├── JobService.cs              # lista de trabajo y comandos (IJobCommands)
│   │   ├── JobState.cs                # estado mutable de un trabajo
│   │   ├── TargetWork.cs              # contadores, cola, fallidos y no caben
│   │   ├── TargetLedger.cs            # contabilidad de entregado por destino
│   │   ├── TargetDeliveries.cs        # entregas de la sesión anterior
│   │   ├── WorkOrder.cs               # orden manual de la lista
│   │   ├── NoRoomList.cs              # lista «No caben»
│   │   └── DeviceNameComparer.cs      # comparación de nombres de dispositivo
│   ├── NoRoom/
│   │   └── NoRoomService.cs           # ver, re-encolar, vaciar y auto-reencolar
│   ├── Events/
│   │   ├── EventHub.cs                # canales de eventos
│   │   └── EventFormatter.cs          # evento → frase localizada
│   └── Diagnostics/
│       └── EngineDiagnostics.cs       # contadores internos y volcado de estado
│
├── Ports/                             # interfaces internas (namespace Internal)
│   ├── Application/                   # puertos entre servicios
│   │   ├── ITransferLifecycle.cs
│   │   ├── IRetryCommands.cs
│   │   ├── IRetryScheduler.cs
│   │   ├── IReadingQueue.cs
│   │   ├── IReaderControl.cs
│   │   ├── IMovePort.cs
│   │   ├── IDeviceCommands.cs
│   │   ├── ILeftoverSink.cs
│   │   ├── INoRoomPort.cs
│   │   ├── IJobCommands.cs
│   │   ├── IExplorerQueries.cs
│   │   ├── IExplorerCommands.cs
│   │   ├── ITelemetryQueries.cs
│   │   ├── ITelemetryCommands.cs
│   │   ├── ISnapshotSource.cs
│   │   ├── IJournalQueries.cs
│   │   ├── IJournalCommands.cs
│   │   ├── IEventPublisher.cs
│   │   ├── IHistoryWriter.cs
│   │   ├── IPlanningQueue.cs
│   │   ├── IBackgroundWork.cs
│   │   └── IHealthMonitor.cs
│   ├── Infrastructure/                # puertos hacia fuera
│   │   ├── IIoGuard.cs
│   │   ├── IMemoryBudget.cs
│   │   ├── IMarkerService.cs
│   │   ├── IFreeSpaceProbe.cs
│   │   ├── IEngineIo.cs
│   │   └── ITexts.cs
│
├── Infrastructure/                    # adaptadores (namespace Internal salvo API pública)
│   ├── Drivers/
│   │   ├── FileSystemTargetDriver.cs  # ITargetDriver completo sobre sistema de ficheros
│   │   ├── FileSystemBrowser.cs       # colaborador interno para ITargetBrowser
│   │   └── OfflineTargetDriver.cs     # driver que falla mientras no hay dispositivo
│   ├── Clock/
│   │   └── SystemClock.cs
│   ├── Devices/
│   │   └── FileSystemDeviceProbe.cs
│   ├── Files/
│   │   ├── HiddenAndSystemFilter.cs
│   │   └── XpressPriority.cs
│   ├── Volumes/
│   │   └── MountVolumeResolver.cs
│   ├── History/
│   │   ├── FileHistorySink.cs
│   │   └── HistoryLog.cs
│   ├── Journal/
│   │   └── FileJournalStore.cs
│   ├── Io/
│   │   ├── IoGuard.cs                 # plazos de E/S
│   │   ├── EngineIo.cs                # NoEngineIo, ThrottledIo
│   │   ├── Sync.cs                    # volcado a disco
│   │   └── Unbuffered.cs              # E/S sin caché y búfer alineado
│   ├── Memory/
│   │   ├── MemoryManager.cs
│   │   ├── RamBudget.cs
│   │   ├── Block.cs
│   │   ├── BlockPool.cs
│   │   ├── MemoryProbe.cs
│   │   └── NativeBuffer.cs
│   ├── Health/
│   │   ├── BackgroundWork.cs
│   │   └── HealthMonitor.cs
│   └── Texts/
│       └── Texts.cs                   # textos localizados y ReasonIOException
│
├── Resources/
│   ├── Strings.resx
│   └── Strings.es.resx
│
└── Composition/                       # raíz de composición (namespace Internal salvo EngineServices)
    ├── EngineComposition.cs           # construye, arranca y cierra en orden
    ├── EngineBuilder.cs               # composición declarativa por módulos
    ├── TargetFactory.cs               # crea TargetState + driver + servicios
    ├── EngineServices.cs              # API pública de servicios externos
    └── ResolvedServices.cs            # servicios resueltos y validados
```

### 16.3. Fichas por módulo

| Módulo | Estado que posee | Depende de | Expone |
|---|---|---|---|
| `Public` | Nada; implementaciones delgadas de capacidad y handles | `Composition`, `Application`, DTOs | `CopyEngine`, interfaces de capacidad, `CopyJob`, `TargetExplorer`, DTOs y opciones |
| `Composition` | Todo el cableado y el cierre | Todos | `EngineComposition`, `EngineBuilder`, `EngineServices` |
| `Domain` | Nada mutable | Nada | Estados, comandos, políticas, decisiones, rutas |
| `State` | `EngineStore`: targets, transfers, rutas activas, usuarios de origen, bucles, contadores | `Domain` | `IEngineState`, `IEngineReader`, `IEngineTransaction` |
| `Transfers` | — | `State`, `Domain`, `IReadingQueue`, `IMovePort`, `INoRoomPort`, `IRetryScheduler`, `IEventPublisher`, `IHistoryWriter`, `IJournalCommands`, `IClock`, `IIoGuard` | `ITransferLifecycle`, `IRetryCommands` |
| `Reading` | `ReaderRegistry`, lectores y workers vivos | `State`, `ITransferLifecycle`, `ILeftoverSink`, `IMemoryBudget`, `IIoGuard`, `IMarkerService`, `IFreeSpaceProbe`, `IEventPublisher` | `IReadingQueue`, `IReaderControl` |
| `Planning` | Cola de planes y requeues | `State`, `ITransferLifecycle`, `IReadingQueue`, `IMovePort`, `INoRoomPort`, `IEventPublisher`, `IHistoryWriter`, `IJournalCommands`, `IVolumeResolver`, `IFileFilter`, `IIoGuard` | `IPlanningQueue` |
| `Moving` | `MoveLedger` | `State`, `IBackgroundWork`, `IRecycleBin`, `IIoGuard`, `IEventPublisher` | `IMovePort` |
| `Devices` | `SessionMarkerService`, `TargetMarker`, estado de reconexión | `State`, `ITargetFactory`, `IMovePort`, `IReadingQueue`, `IExplorerQueries`, `IJournalCommands`, `IEventPublisher`, `IClock`, `IDeviceProbe` | `IDeviceCommands` |
| `Explorer` | `ExplorerService`, `DeviceIndex`, `FolderWatch` | `State` (solo consultas), `IEngineIo`, `IClock` | `IExplorerService`, `IExplorerQueries`, `IExplorerCommands` |
| `Journal` | `SessionJournal` (candado hoja) | `State`, `IPlanningQueue`, `ITransferLifecycle`, `IDeviceCommands`, `INoRoomPort`, `IJournalStore`, `IClock`, `IEventPublisher` | `IJournalQueries`, `IJournalCommands` |
| `Telemetry` | `TelemetryService`, `FreeSpaceTracker`, `TargetSpeed` | `State`, `IReadingQueue`, `IMemoryBudget`, `IJournalCommands`, `IHealthMonitor`, `IBackgroundWork`, `IEngineIo`, `IClock` | `ITelemetryQueries`, `ITelemetryCommands`, `ISnapshotSource` |
| `Jobs` | `JobState`, `TargetWork`, `TargetLedger`, `NoRoomList` | `State`, `ITransferLifecycle`, `IReadingQueue`, `IMovePort`, `INoRoomPort`, `IJournalCommands`, `IEventPublisher` | `IJobCommands` |
| `NoRoom` | — | `State`, `IPlanningQueue`, `IJournalCommands`, `IBackgroundWork`, `IEventPublisher`, `ITransferMath` | `INoRoomPort` |
| `Events` | `EventHub` | `Domain`, puertos | `IEventPublisher`, `EventFormatter` |
| `Diagnostics` | Contadores | `State`, `IReadingQueue` | `EngineDiagnostics` |
| `Infrastructure` | Adaptadores y pools | `Domain`, puertos, contratos públicos | Implementaciones de puertos y contratos |
| `Ports` | Nada | `Domain` y DTOs públicos | Interfaces |

### 16.4. Reglas de dependencia entre módulos

Aristas permitidas (y ninguna más):

```
Public ─────────────► Composition
Public ─────────────► Ports.Application, Ports.Infrastructure (solo contratos que consume)
Public ─────────────► DTOs públicos (Events, Snapshots, Options, Explorer, Journal)
Composition ────────► todo
Application ────────► State, Domain, Ports, DTOs públicos, interfaces de capacidad públicas
State ──────────────► Domain, Ports.Infrastructure
Infrastructure ─────► Domain, Ports.Infrastructure, contratos públicos
Ports ──────────────► Domain, DTOs públicos
Domain ─────────────► nada
```

Prohibiciones que el test de arquitectura debe hacer cumplir:

- `Domain` no referencia `System.IO`, `System.Threading`, `CopyEngine`, `CopyJob`,
  `TargetExplorer`, `Texts`, `EventHub` ni `IClock`.
- `Application` no referencia `CopyEngine` ni `EngineComposition` (la raíz concreta). Puede
  implementar las interfaces de capacidad públicas y devolver DTOs/handles inmutables; trabaja con
  `TargetState`, `JobState` y DTOs, nunca con objetos mutables públicos.
- `Infrastructure` no referencia servicios de `Application`; solo implementa puertos y contratos.
- `Public` no contiene reglas de negocio ni E/S: solo delega y valida el borde.
- `Ports` no expone `Lock`, `SemaphoreSlim`, `List<>`, `Dictionary<>`,
  `ConcurrentDictionary<>`, `Task` de larga vida ni clases concretas de otro módulo.
- Ningún módulo de `Application` referencia la clase concreta de otro módulo: solo su puerto.
- `Composition` es el único sitio que hace `new` de servicios concretos y conoce el orden.
- El grafo declarado arriba no tiene ciclos.

### 16.5. Qué desaparece

| Desaparece | Motivo | Sustituto |
|---|---|---|
| Los 19 parciales de `CopyEngine` | Fachada dios | `CopyEngine` + servicios por área |
| `ICopyEngine`, `Target`, `TargetWorkList`, `EngineReaders`, `EngineMemory` | API dios y estado mutable | Capacidades estrechas + `TargetId`/`TargetSnapshot` + handles |
| `IExplorerHost`, `IReconnectHost`, `ITelemetryHost` | Interfaces internas filtradas a la API | Desaparecen; las capacidades públicas cubren esos casos |
| Ganchos públicos de test (`Hub`, `Ram`, `Timings`, `WriteLocked`) | Pruebas acopladas a la fachada | `InternalsVisibleTo` y fakes de puertos |
| `Core/EngineState` y su `Lock` público | Estado compartido sin dueño | `EngineStore` con transacciones |
| `CopyEngine` dentro de las fachadas de destino, trabajo, lectores, retry, telemetría y reconexión | Acoplamiento circular | Puertos y handles sin referencia al motor |
| `partial class SharedReader` (4 ficheros) | Lógica mezclada | `SharedReader` + `ReaderPicker` + `ReaderLane` + `FileWriteSession` |
| `partial class DeviceIndex` (5 ficheros) | Lógica mezclada | `DeviceIndex` + `IndexCrawler` + `IndexChanges` + `IndexWatcher` + `IndexOutside` |
| `partial class ExplorerService` (3 ficheros) | Lógica mezclada | `ExplorerService` + `ExplorerBrowser` + `ExplorerEditor` |
| `partial class FileSystemTargetDriver` (2 ficheros) | Lógica mezclada | `FileSystemTargetDriver` + `FileSystemBrowser` (composición, no partial) |
| `partial static class Sync` y `Unbuffered` | Comodidad de edición | Clases estáticas completas en `Infrastructure/Io` |
| `Core/`, `Delivery/`, `Writing/`, `Abstractions/` | Carpetas por accidente histórico | Carpetas por capa y módulo |
| `Ports/Compatibility/` y `TargetDriverAdapter` | Adaptadores para conservar la API vieja | Desaparecen; la API nueva nace estrecha |
| Pipeline de escritura duplicado | Dos copias de la secuencia crítica | `FileWriteSession` |
| `ReaderRegistry(Lock coreSync, …)` | Candado filtrado | `ReaderRegistry(IEngineState, …)` |

### 16.6. Descomposición de los parciales actuales

| Actual | Nuevo | Cómo se reparte |
|---|---|---|
| `CopyEngine.cs` + `Core/*.cs` + `Devices/CopyEngine.*` + `Targets/CopyEngine.*` + `Jobs/CopyEngine.*` + `Journal/CopyEngine.*` + `Planning/CopyEngine.*` + `Reading/CopyEngine.*` + `Telemetry/CopyEngine.*` + `Explorer/CopyEngine.*` + `Events/CopyEngine.*` + `Diagnostics/CopyEngine.*` + `Memory/CopyEngine.*` | `Public/CopyEngine.cs` + servicios | La fachada solo delega. Cada parcial se convierte en el servicio de su área (§16.7). |
| `SharedReader.cs`, `SharedReader.Picking.cs`, `SharedReader.Lanes.cs`, `SharedReader.Reading.cs` | `SharedReader`, `ReaderPicker`, `ReaderLane`, `FileWriteSession` | `SharedReader` orquesta; `ReaderPicker` elige; `ReaderLane` escribe su destino; `FileWriteSession` hace la secuencia crítica. |
| `DeviceIndex.cs`, `.Reading.cs`, `.Changes.cs`, `.Watch.cs`, `.Outside.cs` | `DeviceIndex`, `IndexCrawler`, `IndexChanges`, `IndexWatcher`, `IndexOutside` | El índice guarda y consulta; el crawler recorre; changes aplica hechos; watcher observa; outside reconcilia. |
| `ExplorerService.cs`, `.Browse.cs`, `.Edit.cs` | `ExplorerService`, `ExplorerBrowser`, `ExplorerEditor` | Servicio = fachada y coordinación; browser = lectura; editor = escritura. |
| `FileSystemTargetDriver.cs`, `.Browser.cs` | `FileSystemTargetDriver`, `FileSystemBrowser` | Driver = escritura/renombrado; browser = listado/stat del explorador. |
| `Sync.cs`, `Unbuffered.cs` | `Infrastructure/Io/Sync.cs`, `Infrastructure/Io/Unbuffered.cs` | Clases completas, sin `partial`. |

### 16.7. Mapa exhaustivo del código actual al nuevo

#### `Abstractions/`

| Actual | Nuevo |
|---|---|
| `EngineServices.cs` | `Composition/EngineServices.cs` |
| `EngineTimings.cs` | `Application/Configuration/EngineTimings.cs` |
| `IClock.cs` | `Public/Contracts/IClock.cs` + `Infrastructure/Clock/SystemClock.cs` |
| `ICopyEngine.cs` | Desaparece; `CopyEngine` expone interfaces de capacidad (`Public/Capabilities/*`) |
| `IDeviceProbe.cs` | `Public/Contracts/IDeviceProbe.cs` + `Infrastructure/Devices/FileSystemDeviceProbe.cs` |
| `IEngineIo.cs` | `Ports/Infrastructure/IEngineIo.cs` + `Infrastructure/Io/EngineIo.cs` |
| `IFileFilter.cs` | `Public/Contracts/IFileFilter.cs` + `Infrastructure/Files/HiddenAndSystemFilter.cs` |
| `IHistorySink.cs` | `Public/Contracts/IHistorySink.cs` |
| `IIoThrottle.cs` | `Public/Contracts/IIoThrottle.cs` |
| `IJournalStore.cs` | `Public/Contracts/IJournalStore.cs` + `Infrastructure/Journal/FileJournalStore.cs` |
| `IPriorityStrategy.cs` | `Public/Contracts/IPriorityStrategy.cs` + `Public/Reading/ReadCandidate.cs` + `Infrastructure/Files/XpressPriority.cs` |
| `IRecycleBin.cs` | `Public/Contracts/IRecycleBin.cs` |
| `ITargetBrowser.cs` | `Public/Contracts/ITargetBrowser.cs` + `Public/Explorer/ExplorerDtos.cs` |
| `ITargetDriver.cs` | `Public/Contracts/ITargetDriver.cs` + `ITargetProbe.cs` + `ITargetStore.cs` + `ITargetSpace.cs` + `ITargetMarkers.cs` + `TargetDriverTypes.cs` |
| `IVolumeResolver.cs` | `Public/Contracts/IVolumeResolver.cs` + `Infrastructure/Volumes/MountVolumeResolver.cs` |
| `ResolvedServices.cs` | `Composition/ResolvedServices.cs` |

#### `Configuration/`

| Actual | Nuevo |
|---|---|
| `CopyOptions.cs` | `Public/Options/CopyOptions.cs` |
| `EngineOptions.cs` | `Public/Options/EngineOptions.cs` |
| `MemoryPreset.cs` | `Public/Options/MemoryPreset.cs` |
| `MoveOptions.cs` | `Public/Options/MoveOptions.cs` |
| `TargetConfig.cs` | `Public/Options/TargetConfig.cs` |

#### `Core/`

| Actual | Nuevo |
|---|---|
| `CopyEngine.Lifecycle.cs` | `Application/Transfers/TransferService.cs` + `TransferMath.cs` |
| `CopyEngine.Queue.cs` | `Application/Reading/ReadingService.cs` |
| `EngineState.cs` | `Application/State/EngineStore.cs` + `IEngineState.cs` + `IEngineReader.cs` + `IEngineTransaction.cs` |
| `Errors.cs` | `Domain/Failures/ErrorClassifier.cs` |
| `FailurePolicy.cs` | `Domain/Failures/FailurePolicy.cs` + `FailureDisposition.cs` |
| `RetryService.cs` | `Application/Transfers/RetryService.cs` |
| `TargetLane.cs` | `Application/Reading/TargetLane.cs` |
| `TargetPause.cs` | `Application/Reading/TargetPause.cs` |
| `Transfer.cs` | `Application/State/Transfer.cs` |
| `TransferFlow.cs` | `Domain/Transfers/TransferFlow.cs` + `TransferCommand.cs` + `TransferDomainEvent.cs` |

#### `Delivery/`

| Actual | Nuevo |
|---|---|
| `DeviceNameComparer.cs` | `Application/Jobs/DeviceNameComparer.cs` |
| `TargetDeliveries.cs` | `Application/Jobs/TargetDeliveries.cs` |
| `TargetLedger.cs` | `Application/Jobs/TargetLedger.cs` |

#### `Devices/`

| Actual | Nuevo |
|---|---|
| `CopyEngine.Devices.cs` | `Application/Devices/DeviceService.cs` |
| `IReconnectHost.cs` | Desaparece; la reconexión se expone en `Public/Capabilities/ITargetControl.cs` |
| `ReconnectMonitor.cs` | `Application/Devices/ReconnectMonitor.cs` |
| `SessionMarker.cs` | `Domain/Paths/SessionMarkerName.cs` (nombre/detección) + `Application/Devices/SessionMarkerService.cs` (E/S) |
| `SessionMarkerService.cs` | `Application/Devices/SessionMarkerService.cs` |
| `TargetMarker.cs` | `Application/Devices/TargetMarker.cs` |

#### `Diagnostics/`

| Actual | Nuevo |
|---|---|
| `CopyEngine.Diagnostics.cs` | `Application/Diagnostics/EngineDiagnostics.cs` |

#### `Events/`

| Actual | Nuevo |
|---|---|
| `CopyEngine.Describe.cs` | `Application/Events/EventFormatter.cs` |
| `EngineErrors.cs` | `Public/Events/EngineErrors.cs` |
| `EventHub.cs` | `Application/Events/EventHub.cs` |
| `Events.cs` | `Public/Events/CopyEvent.cs` |
| `MessageCode.cs` | `Public/Events/MessageCode.cs` |
| `ReasonCode.cs` | `Public/Events/ReasonCode.cs` |

#### `Explorer/`

| Actual | Nuevo |
|---|---|
| `AppleDoubleOrphans.cs` | `Application/Explorer/AppleDoubleOrphans.cs` |
| `CopyEngine.Explorer.cs` | `Application/Explorer/ExplorerService.cs` (implementa `IExplorerService`) |
| `DeviceIndex.cs` | `Application/Explorer/DeviceIndex.cs` |
| `DeviceIndex.Reading.cs` | `Application/Explorer/IndexCrawler.cs` |
| `DeviceIndex.Changes.cs` | `Application/Explorer/IndexChanges.cs` |
| `DeviceIndex.Watch.cs` | `Application/Explorer/IndexWatcher.cs` |
| `DeviceIndex.Outside.cs` | `Application/Explorer/IndexOutside.cs` |
| `Explorer.cs` | `Public/Explorer/ExplorerDtos.cs` |
| `ExplorerPaths.cs` | `Application/Explorer/ExplorerPaths.cs` |
| `ExplorerService.cs` | `Application/Explorer/ExplorerService.cs` |
| `ExplorerService.Browse.cs` | `Application/Explorer/ExplorerBrowser.cs` |
| `ExplorerService.Edit.cs` | `Application/Explorer/ExplorerEditor.cs` |
| `FolderWatch.cs` | `Public/FolderWatch.cs` |
| `IExplorerHost.cs` | Desaparece; `Public/Capabilities/IExplorerService.cs` + `Public/Explorer/TargetExplorer.cs` |
| `TargetExplorer.cs` | `Public/Explorer/TargetExplorer.cs` |

#### `Health/`

| Actual | Nuevo |
|---|---|
| `BackgroundWork.cs` | `Infrastructure/Health/BackgroundWork.cs` |
| `HealthMonitor.cs` | `Infrastructure/Health/HealthMonitor.cs` |
| `IoGuard.cs` | `Infrastructure/Io/IoGuard.cs` |

#### `History/`

| Actual | Nuevo |
|---|---|
| `FileHistorySink.cs` | `Infrastructure/History/FileHistorySink.cs` |
| `History.cs` | `Public/History/History.cs` |
| `HistoryLog.cs` | `Infrastructure/History/HistoryLog.cs` |

#### `Jobs/`

| Actual | Nuevo |
|---|---|
| `CopyEngine.Move.cs` | `Application/Moving/MoveService.cs` |
| `CopyEngine.WorkList.cs` | `Application/Jobs/JobService.cs` |
| `CopyJob.cs` | `Public/Jobs/CopyJob.cs` + `Application/Jobs/JobState.cs` |
| `JobProgress.cs` | `Public/Jobs/JobProgress.cs` |
| `MoveLedger.cs` | `Application/Moving/MoveLedger.cs` + `MoveEntry.cs` + `MoveLeg.cs`; `MoveVerdict`/`MoveTarget` a `Domain/Moving` |
| `WorkList.cs` | `Public/Snapshots/WorkItem.cs` |

#### `Journal/`

| Actual | Nuevo |
|---|---|
| `CopyEngine.Journal.cs` | `Application/Journal/JournalService.cs` |
| `Journal.cs` | `Public/Journal/JournalSession.cs` |
| `SessionJournal.cs` | `Application/Journal/SessionJournal.cs` |

#### `Memory/`

| Actual | Nuevo |
|---|---|
| `Block.cs` | `Infrastructure/Memory/Block.cs` |
| `BlockPool.cs` | `Infrastructure/Memory/BlockPool.cs` |
| `CopyEngine.Memory.cs` | `Application/State/MemoryFacade.cs` (implementa `IMemoryControl`) |
| `EngineMemory.cs` | `Public/Capabilities/IMemoryControl.cs` |
| `MemoryManager.cs` | `Infrastructure/Memory/MemoryManager.cs` |
| `MemoryProbe.cs` | `Infrastructure/Memory/MemoryProbe.cs` |
| `NativeBuffer.cs` | `Infrastructure/Memory/NativeBuffer.cs` |
| `RamBudget.cs` | `Infrastructure/Memory/RamBudget.cs` |

#### `Planning/`

| Actual | Nuevo |
|---|---|
| `CopyEngine.Planning.cs` | `Application/Planning/PlanningService.cs` |
| `CopyEngine.Remove.cs` | `Application/Planning/RemovalService.cs` + `Domain/Planning/RemovalPlanner.cs` |
| `CopyEngine.Sync.cs` | `Application/Planning/SyncService.cs` + `Domain/Planning/SyncPlanner.cs` |
| `NaturalComparer.cs` | `Domain/Paths/NaturalComparer.cs` |
| `Planner.cs` | `Domain/Planning/CopyPlanner.cs` + `Domain/Paths/PlannerPaths.cs` |
| `StructureResolver.cs` | `Domain/Paths/StructureResolver.cs` |
| `SyncPlanner.cs` | `Domain/Planning/SyncPlanner.cs` |
| `TargetTree.cs` | `Application/Planning/TargetTree.cs` |

#### `Reading/`

| Actual | Nuevo |
|---|---|
| `CopyEngine.Readers.cs` | `Application/Reading/ReadingService.cs` (control, implementa `IReaderControl`) + `Public/Reading/ReaderControlResults.cs` |
| `EngineReaders.cs` | `Public/Capabilities/IReaderControl.cs` |
| `IsolatedWorker.cs` | `Application/Reading/IsolatedWorker.cs` |
| `ReaderRegistry.cs` | `Application/Reading/ReaderRegistry.cs` |
| `ReaderStats.cs` | `Application/Reading/ReaderStats.cs` + `ReaderHelper.cs` |
| `SharedReader.cs` | `Application/Reading/SharedReader.cs` |
| `SharedReader.Picking.cs` | `Application/Reading/ReaderPicker.cs` |
| `SharedReader.Lanes.cs` | `Application/Reading/ReaderLane.cs` |
| `SharedReader.Reading.cs` | `Application/Reading/FileWriteSession.cs` |
| `TransferQueue.cs` | `Application/Reading/TransferQueue.cs` |
| `Volumes.cs` | `Application/Reading/Volumes.cs` |

#### `Resources/`

| Actual | Nuevo |
|---|---|
| `Strings.resx` | `Resources/Strings.resx` (sin cambios) |
| `Strings.es.resx` | `Resources/Strings.es.resx` (sin cambios) |
| `Texts.cs` | `Infrastructure/Texts/Texts.cs` |

#### `Targets/`

| Actual | Nuevo |
|---|---|
| `CopyEngine.NoRoom.cs` | `Application/NoRoom/NoRoomService.cs` |
| `CopyEngine.Targets.cs` | `Application/Devices/TargetService.cs` |
| `DeviceIdentity.cs` | `Public/DeviceIdentity.cs` |
| `NoRoomList.cs` | `Application/Jobs/NoRoomList.cs` |
| `OfflineTargetDriver.cs` | `Infrastructure/Drivers/OfflineTargetDriver.cs` |
| `PauseAt.cs` | `Public/PauseAt.cs` |
| `Target.cs` | `Public/Targets/TargetId.cs` + `TargetRegistration.cs` + `TargetSnapshot.cs`; estado en `Application/State/TargetState.cs` |
| `TargetPaths.cs` | `Domain/Paths/TargetPaths.cs` |
| `TargetWork.cs` | `Application/Jobs/TargetWork.cs` |
| `TargetWorkList.cs` | `Public/Capabilities/IWorkQueue.cs` |
| `WorkOrder.cs` | `Application/Jobs/WorkOrder.cs` |

#### `Telemetry/`

| Actual | Nuevo |
|---|---|
| `CopyEngine.FreeSpace.cs` | `Application/Telemetry/FreeSpaceTracker.cs` |
| `CopyEngine.Snapshot.cs` | `Application/Telemetry/SnapshotService.cs` |
| `ITelemetryHost.cs` | Desaparece; `Public/Capabilities/ITelemetry.cs` |
| `Snapshot.cs` | `Public/Snapshots/EngineSnapshot.cs` + `Public/Targets/TargetSnapshot.cs` |
| `SpeedSamples.cs` | `Application/Telemetry/SpeedSamples.cs` |
| `SpeedWindow.cs` | `Application/Telemetry/SpeedWindow.cs` |
| `TargetSpeed.cs` | `Application/Telemetry/TargetSpeed.cs` |
| `TelemetryService.cs` | `Application/Telemetry/TelemetryService.cs` |

#### `Writing/`

| Actual | Nuevo |
|---|---|
| `DirectCopy.cs` | `Application/Reading/DirectCopy.cs` |
| `FileSystemTargetDriver.cs` | `Infrastructure/Drivers/FileSystemTargetDriver.cs` |
| `FileSystemTargetDriver.Browser.cs` | `Infrastructure/Drivers/FileSystemBrowser.cs` |
| `PartFiles.cs` | `Domain/Paths/PartFiles.cs` |
| `Sync.cs` | `Infrastructure/Io/Sync.cs` |
| `Unbuffered.cs` | `Infrastructure/Io/Unbuffered.cs` |

#### Raíz del proyecto

| Actual | Nuevo |
|---|---|
| `CopyEngine.cs` | `Public/CopyEngine.cs` (solo fachada) |
| `Xpress.Engine.Copy.csproj` | Sin cambios |
| `BannedSymbols.txt` | Sin cambios |
| `AGENTS.md` | Sin cambios |

### 16.8. Ficheros nuevos que no existen hoy

| Nuevo fichero | Para qué |
|---|---|
| `Application/State/IEngineState.cs`, `IEngineReader.cs`, `IEngineTransaction.cs` | Contratos del store con intención |
| `Application/State/TargetState.cs` | Estado mutable del destino, separado de `TargetSnapshot` |
| `Application/Jobs/JobState.cs` | Estado mutable del trabajo, separado de la fachada `CopyJob` |
| `Application/Reading/FileWriteSession.cs` | Pipeline único de escritura, sellado y renombrado |
| `Application/Moving/MoveVerifier.cs` | Verificación antes de borrar el origen |
| `Application/Events/EventFormatter.cs` | Formateo localizado de eventos |
| `Application/Configuration/EngineTimings.cs` | Tiempos internos derivados de opciones |
| `Composition/EngineComposition.cs` | Raíz de composición y cierre ordenado |
| `Composition/EngineBuilder.cs` | Composición declarativa por módulos (etapa 5) |
| `Composition/TargetFactory.cs` | Creación de destinos y sus servicios |
| `Public/Capabilities/*.cs` | Interfaces de capacidad de §15.4 implementadas por los servicios |
| `Public/Targets/TargetId.cs`, `TargetRegistration.cs`, `TargetSnapshot.cs`, `DeliveredFile.cs` | Identidad, alta y fotos inmutables de destino |
| `Public/Jobs/CopyJob.cs`, `JobSnapshot.cs`, `Requests.cs`, `Plans.cs` | Handle de trabajo, peticiones y planes inmutables |
| `Public/Explorer/TargetExplorer.cs` | Handle sellado del explorador |
| `Public/Contracts/ITargetProbe.cs`, `ITargetStore.cs`, `ITargetSpace.cs`, `ITargetMarkers.cs`, `ITargetPart.cs`, `TargetDriverTypes.cs` | Capacidades pequeñas del contrato de driver |
| `Ports/Application/*.cs` | Puertos entre servicios |
| `Ports/Infrastructure/*.cs` | Puertos hacia adaptadores |
| `Domain/Moving/MoveVerdict.cs`, `MoveTarget.cs` | Decisión de movimiento sin referencias a `TargetState`/`Transfer` |
| `Domain/Failures/ErrorClassifier.cs` | Clasificación de códigos de error por plataforma |
| `Domain/Planning/CopyPlanner.cs`, `RemovalPlanner.cs` | Decisiones puras de planificación |
| `Domain/Paths/SessionMarkerName.cs`, `PlannerPaths.cs` | Nombre de marca y helpers puros de rutas |
| `Application/Explorer/IndexCrawler.cs`, `IndexChanges.cs`, `IndexWatcher.cs`, `IndexOutside.cs` | Descomposición de `DeviceIndex` |
| `Application/Explorer/ExplorerBrowser.cs`, `ExplorerEditor.cs` | Descomposición de `ExplorerService` |

### 16.9. Estructura de las pruebas

La suite actual se usa como oráculo de comportamiento, pero los tests que dependen de la forma
vieja de la API (o de sus ganchos internos) se reescriben contra los puertos y contratos nuevos sin
debilitar la aserción. Los nombres de los tests de comportamiento se conservan cuando siga teniendo
sentido, para que el histórico de fallos siga siendo útil.

```
tests/Xpress.Engine.Copy.Tests/
├── Architecture/
│   ├── ArchitectureTests.cs           # reglas de §16.4 y §18.3
│   ├── ModuleRulesTests.cs            # grafo acíclico y aristas permitidas
│   └── PortsTests.cs                  # puertos sin locks ni colecciones
├── Domain/
│   ├── TransferFlowTests.cs
│   ├── FailurePolicyTests.cs
│   ├── CopyPlannerTests.cs
│   ├── SyncPlannerTests.cs
│   ├── RemovalPlannerTests.cs
│   ├── MoveVerdictTests.cs
│   └── PathsTests.cs
├── Application/
│   ├── State/EngineStoreTests.cs
│   ├── Transfers/TransferServiceTests.cs, RetryServiceTests.cs
│   ├── Reading/SharedReaderTests.cs, IsolatedWorkerTests.cs, FileWriteSessionTests.cs, ReaderControlTests.cs
│   ├── Planning/PlanningServiceTests.cs, SyncServiceTests.cs, RemovalServiceTests.cs
│   ├── Moving/MoveServiceTests.cs, MoveLedgerTests.cs
│   ├── Devices/DeviceServiceTests.cs, ReconnectMonitorTests.cs, SessionMarkerTests.cs
│   ├── Explorer/ExplorerServiceTests.cs, DeviceIndexTests.cs
│   ├── Journal/JournalServiceTests.cs, SessionJournalTests.cs
│   ├── Telemetry/TelemetryServiceTests.cs, SnapshotServiceTests.cs
│   ├── Jobs/JobServiceTests.cs, TargetLedgerTests.cs, WorkListTests.cs
│   └── NoRoom/NoRoomServiceTests.cs
├── Infrastructure/
│   ├── Drivers/DriverContractTests.cs, FileSystemDriverTests.cs, FakeMtpDriver.cs
│   ├── Journal/FileJournalStoreTests.cs
│   ├── History/HistoryTests.cs
│   ├── Io/IoGuardTests.cs, ThrottleTests.cs
│   └── Memory/MemoryTests.cs, BlockMemoryTests.cs
├── Integration/
│   ├── CopyTests.cs, MoveTests.cs, SyncTests.cs, NoRoomTests.cs, RecopyTests.cs
│   ├── DisconnectTests.cs, RealDisconnectTests.cs, PhoneSessionTests.cs, NetworkTests.cs
│   ├── PauseStateTests.cs, PauseAllCloneTests.cs, DeleteWhileCopyingTests.cs, DeleteCancelTests.cs
│   ├── JournalTests.cs, StressTests.cs, PerformanceTests.cs, StallTests.cs
│   └── Recipes/Recipes.cs
├── Public/
│   ├── PublicSurfaceTests.cs          # superficie pública exacta de §15: sin estado mutable, sin I*Host
│   ├── LocalizationTests.cs
│   ├── FacadeTests.cs
│   └── ValidateTests.cs
├── Fakes/
│   ├── FakeClock.cs, FakeEngineState.cs, FakeEventPublisher.cs, FakeHistory.cs
│   ├── FakeJournalStore.cs, FakeMarkerService.cs, FakeMemory.cs, FakeIoGuard.cs
│   └── EventLog.cs, TestFiles.cs
└── Xpress.Engine.Copy.Tests.csproj
```

La pirámide resultante: muchas pruebas de `Domain` (milisegundos), muchas de `Application` con
fakes (sin disco), las de `Infrastructure` contra el contrato del driver, y pocas de `Integration`
con disco temporal. `Architecture`, `PublicSurface` y `Localization` se ejecutan siempre.

### 16.10. Reglas exactas que verifica el test de arquitectura

1. Ningún fichero fuera de `Public/` menciona `CopyEngine` ni `EngineComposition`.
2. Ningún fichero fuera de `Application/State/` menciona `EngineStore`; los demás usan
   `IEngineState`, `IEngineReader` o `IEngineTransaction`.
3. Ningún fichero de `Ports/` ni de `Domain/` menciona `Lock`, `SemaphoreSlim`,
   `ConcurrentDictionary`, `List<>` ni `Dictionary<>` en su superficie pública.
4. `Domain/` no contiene `using System.IO`, `using System.Threading`, ni referencias a `CopyEngine`,
   `CopyJob`, `TargetExplorer`, `Texts` o `EventHub`.
5. `Application/` no contiene `new CopyEngine`, `new EngineComposition` ni referencias a
   `EngineComposition`.
6. `Infrastructure/` no contiene referencias a `Application` (solo a `Ports`, `Domain` y contratos
   públicos).
7. `Composition/` es el único sitio con `new` de servicios concretos de `Application`.
8. El grafo de §16.4 es acíclico; el test lo reconstruye a partir de un manifiesto de módulos.
9. `CopyEngine.cs` no es `partial`, no supera 400 líneas y no contiene lógica de copia
   (no hay bucles de E/S, ni `File.`, ni `Directory.`).
10. No existe ninguna clase `partial` en `src`.
11. `PublicSurfaceTests`: no existe ningún tipo público fuera de §15; no hay tipos mutables de
    estado (`Target`), interfaces dios (`ICopyEngine`), interfaces `I*Host` ni ganchos de prueba
    (`Hub`, `Ram`, `Timings`, `WriteLocked`); todas las peticiones, planes y fotos son `sealed
    record` (o `record struct`) y las colecciones públicas son de solo lectura.
12. No hay textos de usuario literales en `src`; todo pasa por `Texts`/`MessageCode`.
13. Cada módulo de `Application` tiene su carpeta y su ficha en este documento.
14. No hay ficheros huérfanos: todo `.cs` de `src` pertenece a una carpeta de §16.2.

### 16.11. Orden de construcción del árbol

El orden de creación de carpetas y ficheros sigue las etapas de §19.3. No es un orden de parches:
es el orden en que se construyen las capas para que cada una se pueda probar sola.

| Etapa | Carpetas que se crean | Contenido |
|---|---|---|
| 1. Dominio | `Domain/` | Estados, comandos, políticas, decisiones y rutas puras |
| 2. Estado | `Application/State/`, `Application/Configuration/` | `EngineStore`, contratos de estado, `EngineTimings` |
| 3. Puertos | `Ports/` | Puertos de aplicación e infraestructura |
| 4. Servicios | `Application/*/` | Transferencias, lectura, planificación, movimiento, dispositivos, explorador, diario, telemetría, trabajos, no caben, eventos, diagnósticos |
| 5. Composición y fachada | `Composition/`, `Public/` | `EngineComposition`, `EngineBuilder`, `TargetFactory`, fachada delgada |
| 6. Infraestructura | `Infrastructure/*/`, `Resources/` | Drivers, E/S, memoria, reloj, historial, diario, textos |
| 7. Host HTTP | `src/Xpress.Engine.Host/` (fuera del motor) | Slices, contratos, host y composición web (§17) |
| 8. Corte | — | Verificación completa y sustitución del motor |

Al terminar la etapa 6 el árbol del motor debe ser exactamente el de §16.2. La etapa 7 construye el
host con la estructura de §17.2. La etapa 8 no crea ficheros: verifica, mide y sustituye.

---

## 17. API HTTP expuesta: vertical slice y Minimal API

La API que expone el motor por HTTP vive en `src/Xpress.Engine.Host` (librería) y se arranca desde
`src/Xpress.Engine.Server` (proceso). El contrato HTTP se diseña de nuevo en esta sección: no se
congela el snapshot `api/Xpress.Engine.Host.txt` ni se heredan rutas, DTOs o namespaces del host
actual. La capa HTTP **debe** seguir **vertical slice** y **Minimal API**: cada caso de uso es una
rebanada autocontenida y se registra con `MapGet/MapPost/MapDelete`, sin controladores ni capas
horizontales.

### ¿Por qué existe la API HTTP y para qué sirve?

El motor (`Xpress.Engine.Copy`) es una **biblioteca en proceso**: se instancia dentro de la
aplicación que lo usa y ofrece sus capacidades como objetos C# (`CopyEngine`, `CopyJob`,
`TargetExplorer`). Eso es exactamente lo que necesitan el escritorio, los tests y una integración
embebida: llamadas directas, sin serializar y a máxima velocidad.

La **API HTTP no forma parte del motor**. Es un **adaptador de transporte** delgado que vive en
`Xpress.Engine.Host` y traduce peticiones HTTP a llamadas de la API pública. Existe porque hay
consumidores que no pueden o no quieren cargar el motor en su mismo proceso:

- una interfaz web, un panel o un teléfono que corre en otro proceso;
- la aplicación de escritorio cuando separa UI y motor, o se conecta a un motor ya arrancado;
- tests de integración y herramientas que necesitan inspeccionar o accionar un motor real;
- otro dispositivo o agente que habla con `/agent/v1/*`.

En una frase: **HTTP convierte las capacidades del motor en recursos y operaciones que cualquiera
puede usar por red, sin saber C# ni compartir memoria.** Las reglas de copia, las garantías, los
locks, los reintentos y la sesión siguen viviendo solo en el motor; la capa HTTP valida forma,
traduce DTOs, mapea errores y devuelve JSON. Si mañana aparece otro transporte (gRPC, IPC, CLI), se
añade otro adaptador y el motor no se toca.

**Tres piezas, tres responsabilidades:**

| Pieza | Qué es | Por qué está separada |
|---|---|---|
| `Xpress.Engine.Copy` | Motor y API pública en proceso. | No sabe de HTTP ni de Kestrel; se prueba sin red. |
| `Xpress.Engine.Host` | Librería HTTP: slices, DTOs, errores y OpenAPI. | Se monta en cualquier host ASP.NET Core (servidor real o tests con Kestrel) sin arrastrar el proceso. |
| `Xpress.Engine.Server` | Proceso ejecutable. | Resuelve solo lo del proceso: opciones, Kestrel en loopback, puerto de agentes, arranque, parada y `ShellPipe`. |

**¿Por qué vertical slice y Minimal API?** Cada caso de uso (empezar una copia, previsualizar,
pausar un destino, listar el trabajo) es una slice autocontenida con su ruta, petición, respuesta,
validación, manejador y metadatos OpenAPI. Así se lee un caso de uso de arriba abajo, se prueba por
separado y se cambia sin tocar los demás. Minimal API evita el andamiaje de MVC —controladores,
filtros, enrutado por atributos— que no aporta nada a un contrato pequeño y explícito; el
resultado es una lista corta y verificable de rutas (§17.4), vigilada por tests, sin rutas comodín
ni alias heredados.

### 17.1. Reglas de la capa HTTP

1. **Una slice = un caso de uso.** Carpetas por capacidad (`Slices/Copy`, `Slices/Explorer`,
   `Slices/Agent`…) y, dentro, un fichero por caso de uso (`StartCopy.cs`, `PreviewCopy.cs`…). La
   slice contiene ruta, petición, respuesta, validación, manejador y metadatos OpenAPI.
2. **Minimal API, sin MVC.** Solo `MapGet/MapPost/MapPut/MapPatch/MapDelete`, `RouteGroupBuilder`,
   `TypedResults` y filtros de endpoint. Prohibido `ControllerBase`, `[ApiController]`,
   `AddControllers`, `IActionResult` en slices nuevos y filtros MVC.
3. **Sin capas horizontales nuevas.** No hay `Endpoints/`, `Models/` ni `Services/` como cajones por
   tipo. Lo compartido por dos o más slices va a `Contracts/` o `Shared/`; lo específico, dentro de
   su slice.
4. **Las slices no se llaman entre sí.** Comparten contratos y servicios de `Shared/`, pero una
   slice nunca invoca el manejador de otra. Si dos slices comparten una regla, la regla sube a
   `Shared/`.
5. **Dependencias por parámetro del manejador**, no `app.ServiceProvider.GetRequiredService<T>()`
   dentro del handler. El contenedor de Minimal API ya inyecta servicios por parámetro.
6. **El host solo usa la API pública** de `Xpress.Engine.Copy`, `Xpress.Engine.Devices` y
   `Xpress.Engine.Platform`. No conoce clases internas del motor.
7. **Contrato objetivo de §17.4, no herencia.** Las rutas, DTOs, códigos y errores son los definidos
   en esta sección. No se conserva un endpoint «por compatibilidad» ni un alias de una ruta vieja.
8. **Contratos inmutables y validados en el borde.** `sealed record` para peticiones y respuestas;
   la validación de forma (tipos, longitudes, ids) ocurre en la slice antes de tocar el motor.
9. **Errores con una sola forma.** `{ error, code }` (`HostError`) para 400/404/409, `BusyError`
   con `{ error, code, busy, file }` para 409 de destino ocupado, 404 sin cuerpo para recurso
   inexistente y 499 si el cliente cancela. Traducción centralizada en `Shared/TargetLookup` y
   `Shared/EndpointMetadata`.
10. **OpenAPI por endpoint.** Todo endpoint declara `.WithName("...")` único, `.WithTags(...)`,
    `.Produces<T>()`, `.Fails(...)`/`.TargetFails()`/`.Done()`; el documento lo genera `HostOpenApi`
    y lo vigila `OpenApiTests` contra el catálogo de §17.4.
11. **Async solo para E/S** con `CancellationToken`; prohibido `.Result`, `.Wait()` y trabajo
    bloqueante en el hilo de petición. Las operaciones largas se lanzan en segundo plano y se
    representan como un job o una operación consultable (por ejemplo un borrado con progreso en
    `DeleteJob`).
12. **Textos localizados** vía `HostTexts`/resx; prohibidos los literales de usuario en `src`.
13. **Recursos y verbos coherentes.** Colecciones en plural (`/api/targets`, `/api/favorites`),
    subrecursos con identificador (`/api/targets/{id}/work`), mutaciones con `POST/PATCH/PUT/DELETE`
    y acciones de transición explícitas (`/pause`, `/resume`, `/reconnect`). Prohibido un
    `/{action}` comodín que despache un `switch`.

### 17.2. Estructura de carpetas objetivo del host

```
src/Xpress.Engine.Host/
├── Xpress.Engine.Host.csproj          # sin cambios de dependencias
├── HostEndpoints.cs                   # clase pública HostEndpoints.MapHost; solo agrupa y llama
├── GlobalUsings.cs
├── Contracts/                         # DTOs compartidos por 2+ slices o por la API pública
│   ├── HostError.cs                   # HostError, BusyError
│   ├── Device.cs                      # Device y DeviceIndexState
│   ├── FeedItem.cs
│   ├── Responses.cs                   # PathResult, UrlResult, JobStarted, TargetAdded…
│   └── TargetRequests.cs              # PriorityRequest, ExplorerRequest, IndexSkipRequest, WorkRequest
├── Hosting/                           # composición del proceso HTTP (no son slices)
│   ├── ServiceRegistration.cs         # AddXpressEngine + XpressEngineHostOptions
│   ├── EngineStartup.cs               # StartEngineAsync / StopEngineOnShutdown
│   ├── HostOpenApi.cs
│   ├── HostTasks.cs
│   ├── ServerCulture.cs
│   ├── ShellPipe.cs
│   ├── HistoryTee.cs
│   └── HostGroups.cs                  # creación de RouteGroupBuilder por recurso y filtros comunes
├── Shared/                            # código usado por varias slices
│   ├── TargetLookup.cs
│   ├── TargetActions.cs               # acciones de destino compartidas con /agent
│   ├── EndpointMetadata.cs            # Fails, TargetFails, Done, NoTarget
│   ├── Devices/                       # DeviceCatalog, DeviceScanner, AutoAttach, IndexDepths, WriteModeFallback
│   ├── Feed/EventFeed.cs
│   ├── Platform/                      # ServerInfo, ServerPaths, DesktopShell
│   ├── Settings/                      # Settings sin parciales: Store + secciones por clase
│   ├── Text/Format.cs
│   └── HostErrors.cs                  # traducción de excepciones del motor a HostError
├── Slices/
│   ├── Health/GetHealth.cs
│   ├── Snapshot/GetSnapshot.cs, GetEvents.cs
│   ├── Settings/GetSettings.cs, UpdateSettings.cs
│   ├── Devices/                       # ListDevices, SetDeviceKind, SetDeviceAlias, SetDeviceVisible…
│   ├── Targets/AddTarget.cs, GetTargets.cs, GetTarget.cs, UpdateTarget.cs,
│   │            PauseTarget.cs, ResumeTarget.cs, ReconnectTarget.cs, CancelTarget.cs,
│   │            ResetTargetSession.cs, Delivered.cs, PauseAll.cs, ResumeAll.cs
│   ├── Copy/                          # StartCopy, PreviewCopy, CloneTargets, JobRegistry, CopyRequestResolver
│   ├── Remove/PreviewRemove.cs, StartRemove.cs
│   ├── Work/                          # GetWork, CancelWork, RemoveWork, ForgetWork, RequeueWork…
│   ├── Readers/                       # SwitchReader, SetReaderParallel, AddReaderHelper…
│   ├── Explorer/                      # OpenExplorer, Browse, Search, CreateFolder, RenameEntry, DeleteEntries…
│   ├── Favorites/                     # ListFavorites, AddFavorite, CopyFavorite, ListRecent, DeleteRecent…
│   ├── Sessions/                      # GetRecovery, ContinueRecovery, ListSessions, LoadSession…
│   ├── Today/GetToday.cs, ExportToday.cs
│   ├── Live/                          # GetLive, SetLive, OpenLive + LiveServer/LiveState
│   ├── Network/                       # GetNetwork, GetPairingCode, ProbePeer, PairPeer, Shares…
│   ├── Agent/                         # /agent/*: Hello, Pair, Devices, FileSystem/*, Snapshot, Targets
│   ├── Logs/ExportLogs.cs, OpenLog.cs
│   └── Docs/ServeDocs.cs, OpenDocs.cs
├── Resources/
│   ├── HostTexts.cs
│   ├── Strings.resx
│   └── Strings.es.resx
└── Embedded/                          # recursos embebidos actuales (docs/site, live/index.html)
```

`src/Xpress.Engine.Server/` es el proceso: `Program.cs` sigue siendo la raíz de composición
(`WebApplication.CreateSlimBuilder`, Kestrel local + puerto de agentes, `AddXpressEngine`,
`StartEngineAsync`, `MapHost`, `ShellPipe`, `ParentWatch`). No contiene slices ni lógica HTTP
propia.

### 17.3. Convenciones de Minimal API

```csharp
namespace Xpress.Engine.Host.Slices.Targets;

internal static class AddTarget
{
    public static RouteGroupBuilder MapAddTarget(this RouteGroupBuilder group)
    {
        group.MapPost("/", (
                AddTargetRequest request,
                CopyEngine engine,
                DeviceCatalog devices,
                EventFeed feed,
                CancellationToken ct) =>
            {
                // 1. validar el borde
                // 2. llamar a la API pública del motor: engine.Targets.Add(...)
                // 3. devolver un resultado tipado del contrato objetivo (§17.4)
                return TypedResults.Created($"/api/targets/{id.Value}", new TargetAdded(id));
            })
            .WithName("AddTarget")
            .WithTags("Targets")
            .Produces<TargetAdded>(StatusCodes.Status201Created)
            .Fails(StatusCodes.Status400BadRequest);
        return group;
    }
}
```

- **Grupos por recurso:** `var targets = app.MapGroup("/api/targets").WithTags("Targets");` y las
  slices de destino cuelgan de ese grupo; los filtros comunes (resolver `{id:int}` y traducir
  errores) se registran una vez en `HostGroups`.
- **Rutas explícitas, sin `{action}`:** cada acción de destino es su propio endpoint
  (`/pause`, `/resume`, `/reconnect`, `/session/reset`); no se despacha por un parámetro comodín.
  Las rutas del catálogo §17.4 son la única fuente de verdad.
- **Resultados:** `TypedResults.Ok`, `TypedResults.Created`, `TypedResults.BadRequest`,
  `TypedResults.NotFound`, `TypedResults.NoContent`; los helpers de `Shared/EndpointMetadata`
  añaden solo metadatos OpenAPI.
- **Inyección:** los servicios del host y los públicos del motor entran como parámetros del
  manejador; si una slice crece, se agrupa en un objeto `Handler` de la propia slice, no en un
  servicio horizontal.
- **Cancelación:** el `CancellationToken` se propaga al motor y a la E/S; una cancelación de
  cliente no se convierte en 500.
- **OpenAPI:** `WithName` único por endpoint; el documento que genera `HostOpenApi` y el catálogo de
  §17.4 son la puerta de calidad (`OpenApiTests` + `HttpContractTests`).

### 17.4. Catálogo de slices y contrato HTTP objetivo

| Slice | Rutas objetivo |
|---|---|
| `Health` | `GET /api/health` |
| `Snapshot` | `GET /api/snapshot`, `GET /api/events` (SSE) |
| `Diagnostics` | `GET /api/diagnostics`, `POST /api/diagnostics/export` |
| `Settings` | `GET /api/settings`, `PUT /api/settings` |
| `Devices` | `GET /api/devices`, `PATCH /api/devices/{kind}` (`alias`, `visible`, `deleteAllowed`, `indexDepth`) |
| `Targets` | `GET /api/targets`, `POST /api/targets`, `GET /api/targets/{id}`, `PATCH /api/targets/{id}` (`alias`, `priority`, `writeMode`, `labels`, `defaultPause`), `POST /api/targets/{id}/{pause,resume,reconnect,cancel,session/reset}`, `GET /api/targets/{id}/delivered`, `DELETE /api/targets/{id}/delivered`, `POST /api/targets/pause-all`, `POST /api/targets/resume-all` |
| `Copy` | `POST /api/copies`, `POST /api/copies/preview`; `POST /api/clones`; `POST /api/removals`, `POST /api/removals/preview`; `POST /api/sync/preview` |
| `Work` | `GET /api/targets/{id}/work`, `GET /api/targets/{id}/work/no-room`, `POST /api/targets/{id}/work/{transferId}/cancel`, `POST /api/targets/{id}/work/{transferId}/first`, `POST /api/targets/{id}/work/remove` (body con ids), `POST /api/targets/{id}/work/retry-failed`, `POST /api/targets/{id}/work/no-room/requeue`, `DELETE /api/targets/{id}/work/no-room` |
| `Readers` | `GET /api/readers`, `POST /api/readers/source-switch`, `PUT /api/readers/parallel` (`volume`, `parallel`), `POST /api/readers/helpers`, `DELETE /api/readers/helpers` (`volume`, `folder`), `POST /api/readers/{pause,resume,cancel}` (`volume`) |
| `Explorer` | `POST /api/targets/{id}/explorer` (abrir), `DELETE /api/targets/{id}/explorer` (cerrar), `GET /api/targets/{id}/explorer/entries?path=`, `GET …/changes?path=&since=`, `GET …/search?q=&path=`, `POST …/folders`, `POST …/entries/rename`, `POST …/index-skip`, `POST …/index-depth`, `POST …/virtual`, `DELETE …/entries`, `POST …/deletes/cancel` |
| `Favorites` | `GET/POST /api/favorites`, `PATCH/DELETE /api/favorites/{id}`, `POST /api/favorites/{id}/copy`, `POST /api/favorites/{id}/preview`, `GET /api/recent`, `DELETE /api/recent/{id}` |
| `Sessions` | `GET /api/journal`, `POST /api/journal/restore`, `GET /api/sessions`, `POST /api/sessions/{name}/load`, `DELETE /api/sessions/{name}` |
| `Today` | `GET /api/today`, `POST /api/today/export` |
| `Live` | `GET/PUT /api/live`, `POST /api/live/open` |
| `Network` | `GET /api/network`, `GET /api/network/pairing-code`, `POST /api/network/probes`, `POST /api/network/pairs`, `DELETE /api/network/peers/{id}`, `GET/POST /api/network/shares`, `DELETE /api/network/shares/{id}` |
| `Agent` | Protocolo versionado `/agent/v1/*`: `/agent/v1/hello`, `/agent/v1/pair`, `/agent/v1/devices`, `/agent/v1/fs/*`, `/agent/v1/snapshot`, `/agent/v1/targets` |
| `Logs` | `POST /api/logs/export`, `POST /api/logs/open` |
| `Docs` | `GET /docs`, `GET /docs/{**path}`, `POST /api/docs/open` |

Reglas del catálogo:

- Las acciones de recurso son segmentos explícitos (`/pause`, `/resume`, `/reconnect`); no existe
  `/api/targets/{id}/{action}`. Los endpoints con llaves repetidas de la tabla (`{pause,resume,…}`)
  son abreviaturas de documentación: cada una es una slice independiente con su ruta literal.
- Las consultas al explorador usan la sesión abierta por target; abrir dos veces devuelve la misma
  sesión (`TargetExplorer` es un handle idempotente del servicio).
- `POST /api/copies/preview` y `POST /api/sync/preview` devuelven los planes de §15 (`SyncPlan`);
  `POST /api/removals/preview` devuelve `RemovalPlan`. Ninguno modifica estado.
- El protocolo `/agent/v1/*` es el único contrato versionado en la URL; el resto de `/api` sigue
  las rutas del catálogo. Un cambio incompatible en el protocolo de agentes sube a `/agent/v2/*`.
- Los DTOs HTTP de petición/respuesta viven en la slice o en `Contracts/`; no se reutilizan como
  DTOs del motor. La traducción entre ambos ocurre en la slice.

### 17.5. Mapa del host actual a las slices

#### Endpoints

| Actual | Nuevo |
|---|---|
| `Endpoints/XpressEngineEndpoints.cs` | `HostEndpoints.cs` (`HostEndpoints.MapHost`; solo agrupa) |
| `Endpoints/Contract.cs` | `Shared/EndpointMetadata.cs` |
| `Endpoints/TargetLookup.cs` | `Shared/TargetLookup.cs` |
| `Endpoints/TargetActions.cs` | `Shared/TargetActions.cs` |
| `Endpoints/CopyEndpoints.cs` | `Slices/Copy/StartCopy.cs`, `PreviewCopy.cs`, `CloneTargets.cs` |
| `Endpoints/DevicesEndpoints.cs` | `Slices/Devices/ListDevices.cs`, `SetDeviceKind.cs`, `SetDeviceAlias.cs`, `SetDeviceVisible.cs`, `SetDeviceDeleteAllowed.cs`, `SetDeviceIndexDepth.cs` |
| `Endpoints/DocsEndpoints.cs` | `Slices/Docs/ServeDocs.cs`, `OpenDocs.cs` |
| `Endpoints/ExplorerEndpoints.cs` | `Slices/Explorer/OpenExplorer.cs`, `CloseExplorer.cs`, `Browse.cs`, `FolderChanged.cs`, `Search.cs`, `CreateFolder.cs`, `RenameEntry.cs`, `SkipInIndex.cs`, `DeleteEntries.cs`, `CancelDelete.cs` |
| `Endpoints/FavoriteEndpoints.cs` | `Slices/Favorites/ListFavorites.cs`, `AddFavorite.cs`, `UpdateFavorite.cs`, `DeleteFavorite.cs`, `CopyFavorite.cs`, `PreviewFavorite.cs`, `ListRecent.cs`, `DeleteRecent.cs` |
| `Endpoints/HealthEndpoints.cs` | `Slices/Health/GetHealth.cs` |
| `Endpoints/LiveEndpoints.cs` | `Slices/Live/GetLive.cs`, `SetLive.cs`, `OpenLive.cs` |
| `Endpoints/NetworkEndpoints.cs` | `Slices/Network/GetNetwork.cs`, `GetPairingCode.cs`, `ProbePeer.cs`, `PairPeer.cs`, `RemovePeer.cs` + `Slices/Agent/*` |
| `Endpoints/NetworkSharesEndpoints.cs` | `Slices/Network/ListShares.cs`, `AddShare.cs`, `RemoveShare.cs` |
| `Endpoints/PeerScreenEndpoints.cs` | `Slices/Agent/Targets.cs`, `Slices/Agent/Snapshot.cs` |
| `Endpoints/ReadersEndpoints.cs` | `Slices/Readers/SwitchReader.cs`, `SetReaderParallel.cs`, `AddReaderHelper.cs`, `RemoveReaderHelper.cs`, `PauseReader.cs`, `ResumeReader.cs`, `CancelReader.cs` |
| `Endpoints/RemoveEndpoints.cs` | `Slices/Remove/PreviewRemove.cs`, `StartRemove.cs` |
| `Endpoints/SessionsEndpoints.cs` | `Slices/Sessions/GetRecovery.cs`, `ContinueRecovery.cs`, `DiscardRecovery.cs`, `SaveRecovery.cs`, `ListSessions.cs`, `LoadSession.cs`, `DeleteSession.cs` |
| `Endpoints/SettingsEndpoints.cs` | `Slices/Settings/GetSettings.cs`, `UpdateSettings.cs` |
| `Endpoints/SnapshotEndpoints.cs` | `Slices/Snapshot/GetSnapshot.cs`, `GetEvents.cs`; `Slices/Logs/ExportLogs.cs`, `OpenLog.cs` |
| `Endpoints/TargetsEndpoints.cs` | `Slices/Targets/AddTarget.cs`, `GetTargets.cs`, `GetTarget.cs`, `UpdateTarget.cs`, `PauseTarget.cs`, `ResumeTarget.cs`, `ReconnectTarget.cs`, `CancelTarget.cs`, `ResetTargetSession.cs`, `Delivered.cs`, `PauseAll.cs`, `ResumeAll.cs` |
| `Endpoints/TodayEndpoints.cs` | `Slices/Today/GetToday.cs`, `ExportToday.cs` |
| `Endpoints/WorkEndpoints.cs` | `Slices/Work/GetWork.cs`, `CancelWork.cs`, `RemoveWork.cs`, `ForgetWork.cs`, `RequeueWork.cs`, `ClearNoRoom.cs`, `FirstWork.cs` |

#### Modelos

| Actual | Nuevo |
|---|---|
| `Models/CopyRequests.cs` | `Slices/Copy/Contracts.cs` |
| `Models/DayView.cs` | `Slices/Today/DayView.cs` |
| `Models/Device.cs` | `Contracts/Device.cs` (público del host; namespace `Xpress.Engine.Host.Contracts`) |
| `Models/DeviceRequests.cs` | `Slices/Devices/Requests.cs` |
| `Models/FavoriteModels.cs` | `Slices/Favorites/Models.cs` |
| `Models/FeedItem.cs` | `Contracts/FeedItem.cs` |
| `Models/HostError.cs` | `Contracts/HostError.cs` (público del host; namespace `Xpress.Engine.Host.Contracts`) |
| `Models/ReaderRequests.cs` | `Slices/Readers/Requests.cs` |
| `Models/Responses.cs` | `Contracts/Responses.cs` |
| `Models/SessionRequests.cs` | `Slices/Sessions/Requests.cs` |
| `Models/SessionView.cs` | `Slices/Sessions/SessionView.cs` |
| `Models/SettingsRequest.cs` | `Slices/Settings/Request.cs` |
| `Models/TargetRequests.cs` | `Contracts/TargetRequests.cs` (peticiones compartidas por Targets, Explorer, Work y Readers) |
| `Models/TargetView.cs` | `Slices/Snapshot/TargetView.cs` |

#### Servicios

| Actual | Nuevo |
|---|---|
| `Services/Copy/CopyRequestResolver.cs`, `EngineExtensions.cs`, `JobRegistry.cs` | `Slices/Copy/` (propios de las slices de copia) |
| `Services/Devices/AutoAttach.cs`, `DeviceCatalog.cs`, `DeviceScanner.cs`, `IndexDepths.cs`, `WriteModeFallback.cs` | `Shared/Devices/` |
| `Services/Explorer/DeleteJob.cs`, `DeleteService.cs`, `ExplorerSessions.cs`, `FolderWatches.cs`, `TargetPaths.cs` | `Slices/Explorer/` |
| `Services/Favorites/FavoriteService.cs`, `Favorites.cs`, `Recents.cs` | `Slices/Favorites/` |
| `Services/Feed/EventFeed.cs` | `Shared/Feed/EventFeed.cs` |
| `Services/Feed/LogExporter.cs` | `Slices/Logs/LogExporter.cs` |
| `Services/Live/LiveServer.cs`, `LiveState.cs`, `XpressLiveOptions.cs` | `Slices/Live/` (`XpressLiveOptions` en `Contracts/` si lo consume otro proyecto) |
| `Services/Network/*` | `Slices/Network/` (`XpressNetworkOptions` en `Contracts/` si lo consume otro proyecto) |
| `Services/Platform/DesktopShell.cs`, `ServerInfo.cs`, `ServerPaths.cs` | `Shared/Platform/` |
| `Services/Sessions/SessionFinder.cs`, `SessionRestorer.cs`, `Sessions.cs` | `Slices/Sessions/` |
| `Services/Settings/Settings*.cs` (7 parciales) | `Shared/Settings/` sin parciales: `SettingsStore` + clases de sección |
| `Services/Snapshot/EngineStatus.cs`, `SnapshotBuilder.cs`, `TargetStates.cs` | `Slices/Snapshot/` |
| `Services/Text/Format.cs` | `Shared/Text/Format.cs` |
| `Services/Today/Today.cs`, `TodayReport.cs` | `Slices/Today/` |
| `Hosting/EngineStartup.cs`, `HistoryTee.cs`, `HostOpenApi.cs`, `HostTasks.cs`, `ServerCulture.cs`, `ServiceRegistration.cs`, `ShellPipe.cs` | `Hosting/` (misma responsabilidad, sin herencia de namespaces) |
| `Resources/HostTexts.cs`, `Strings*.resx` | `Resources/` |

### 17.6. Servidor

`src/Xpress.Engine.Server/` contiene `Program.cs`, `ServerOptions.cs`, `DemoMode.cs` y
`ParentWatch.cs`. Se reescribe solo su cableado para la API nueva: es la raíz de composición del
proceso (Kestrel en loopback, puerto de agentes, `AddXpressEngine`, `MapHost`, `ShellPipe`). No se
le añaden slices ni lógica de negocio; si crece, se extrae a `Xpress.Engine.Host/Hosting/`.

### 17.7. Pruebas y reglas de arquitectura del host

- **Pruebas HTTP por slice** en `tests/Xpress.Engine.Host.Tests/Slices/<Slice>Tests.cs`, usando el
  arnés Kestrel real de `HostTests` y `HttpClient`; sin mocks del pipeline. Los tests actuales
  (`HostTests`, `FavoriteTests`, `PhoneExplorerTests`, `NetworkTests`, `LiveTests`, `SessionsTests`)
  se usan como oráculo de comportamiento y se actualizan a las rutas y DTOs del contrato objetivo;
  `OpenApiTests`, `LocalizationTests` y `HttpContractTests` se ejecutan siempre.
- **Reglas del test de arquitectura del host:**
  1. Ningún fichero usa `ControllerBase`, `AddControllers`, `ApiController` ni `IActionResult` en
     slices.
  2. Las slices no referencian otras slices; solo `Shared/`, `Contracts/` y la API pública del
     motor.
  3. No hay `ServiceProvider.GetRequiredService` dentro de manejadores.
  4. No existen carpetas horizontales `Endpoints/` ni `Models/`; `HostEndpoints.cs` es la única
     entrada de mapa y los DTOs viven en su slice o en `Contracts/`.
  5. Cada endpoint tiene `WithName` único, `Produces` y está cubierto por `OpenApiTests`.
  6. `HttpContractTests` verifica método, ruta, códigos y forma del JSON contra el catálogo de
     §17.4; no existe un snapshot de API anterior como puerta.
  7. No hay textos de usuario literales fuera de `Resources/`.
  8. No hay rutas comodín `/{action}` ni alias de rutas viejas; cada acción es una slice y una ruta
     explícita.
- **Prohibiciones:** controladores MVC, `MediatR`, FastEndpoints, filtros MVC, repositorios
  genéricos y DTOs de slice compartidos por conveniencia.

---

## 18. Pruebas y puertas de calidad

### 18.1. Pirámide

1. **Dominio (muchas, rápidas):** estado, políticas, decisiones, rutas, contadores.
2. **Aplicación (muchas, sin disco):** servicios con puertos falsos; transacciones; eventos.
3. **Infraestructura (medias):** drivers contra `TargetDriverContract`; diario; historial; E/S.
4. **Integración (pocas, con disco temporal):** copiar, mover, restaurar, desconectar, pausar,
   cancelar, cerrar.
5. **Estrés (pocas, lentas):** miles de ficheros, varios destinos, RAM, reconexión.
6. **Arquitectura (siempre):** reglas de dependencia, tamaño de la raíz, puertos sin locks.
7. **Superficie pública (siempre):** `PublicSurfaceTests` contra la API objetivo de §15 (tipos
   previstos, sin mutables, sin `I*Host`, sin ganchos de prueba).
8. **Contrato HTTP (siempre):** `HttpContractTests` + `OpenApiTests` contra §17.4.
9. **Localización (siempre):** ningún texto literal.

### 18.2. Fakes

- `FakeClock`, `FakeIoGuard`, `FakeMemory`, `FakeMarkerService`, `FakeEventPublisher`,
  `FakeHistory`, `FakeJournalStore`, `FakeTargetDriver`.
- `FakeEngineState` implementa `IEngineState` en memoria para probar servicios sin concurrencia.
- Los fakes viven en `tests/.../Fakes`, no en `src`.

### 18.3. Puertas

- Build sin warnings nuevos.
- Tests en verde en `net11.0` y `net10.0`.
- `PublicSurfaceTests` en verde contra §15; `api/*.txt` no se compara ni se actualiza.
- Benchmarks: throughput, latencia de planificación, allocations; ±5 % frente a la línea base
  medida con los benchmarks actuales.
- Test de arquitectura: sin `CopyEngine` en servicios, sin `EngineState`, sin `Lock` en puertos,
  grafo acíclico, raíz ≤ 400 líneas, sin parciales.
- `HttpContractTests` y `OpenApiTests` en verde contra §17.4.
- Test de localización.
- Test de contrato de driver.
- Test de cierre: no quedan tareas.

### 18.4. Tests que ya existen y hay que conservar

- `Copy` (579 tests) como oráculo de comportamiento; los que acceden a internals viejos (`Hub`,
  `Sync`, `lock (engine.Sync)`, `Ram`, `Timings`, etc.) se migran a los puertos y fakes nuevos sin
  perder la aserción.
- `Host`, `Devices`, `Telegram`, `Platform` como oráculo de comportamiento; las pruebas HTTP se
  reescriben contra el contrato objetivo de §17.4.
- `ArchitectureTests` se reescribe para las reglas de §16.10 y §17.7.
- `PublicApiTests` se retira y se sustituye por `PublicSurfaceTests` (§15, §16.10).
- `Recipes` se actualizan a la API nueva y compilan/ejecutan.

---

## 19. Guía de construcción y corte

### 19.1. Principio: se construye el motor nuevo, no se parchea el actual

Esta guía no describe una sucesión de cambios incrementales sobre el código actual. Describe cómo
construir el motor especificado en §7–§17 en una rama limpia y cómo sustituir el actual en un único
corte verificado. El motor actual se usa como **oráculo de comportamiento**: su suite de tests
válida como especificación observable, sus benchmarks, sus textos y las garantías de §5. Su API
pública, sus snapshots `api/` y su estructura interna no son base ni contrato.

Por qué construir de nuevo y no parchear:

- El código actual mezcla 19 parciales, estado compartido y fachadas; parchearlo obliga a mantener
  dos arquitecturas a la vez y a revisar cada cambio dos veces.
- Las garantías son sutiles; un cambio incremental puede dejar una ventana de comportamiento
  inconsistente.
- La suite actual y los benchmarks son una red suficiente para un corte único; los tests que
  dependen de internals viejos se migran a los puertos nuevos sin bajar la exigencia.
- El motor nuevo se construye y prueba sin tocar el que está en producción, y el corte actualiza
  host, consumers y tests a la API nueva de una vez.

Se conserva del actual: comportamiento observable, formato `.xpart`, diario y reanudación de
sesiones, eventos, textos, dependencias, targets y rendimiento. No se conserva: la API pública
(`api/*.txt`), las rutas HTTP, los nombres de tipos ni la estructura interna. La API pública y el
contrato HTTP objetivo son los de §15 y §17.

### 19.2. Qué significa hacerlo bien

1. **Primero el contrato, después la implementación.** Cada módulo nace de su ficha (§16.3) y de
   sus puertos (§9); no se escribe un servicio antes de saber quién lo consume y por qué puerto.
2. **Primero el test, después el código.** Cada garantía de §5 tiene un test que se ve fallar sin el
   servicio que la cumple.
3. **Sin E/S en el dominio.** Si una decisión necesita un disco, no es dominio: es aplicación.
4. **Sin estado compartido fuera del store.** Si un servicio necesita un dato mutable, lo pide a
   `EngineStore` con una operación con intención.
5. **Sin interfaces dios.** Un puerto por consumidor y solo con los métodos que ese consumidor usa.
6. **Sin `new` de servicios fuera de la composición.** `EngineComposition` es el único que conoce
   clases concretas.
7. **Sin textos literales.** Todo pasa por `Texts`/`MessageCode` (motor) y `HostTexts`/resx (host).
8. **Sin sorpresas.** El cierre, los plazos, la cancelación y la reconexión se diseñan junto al
   módulo, no se añaden después.
9. **Sin atajos por rendimiento.** Primero se mide; se optimiza con evidencia y se vuelve a medir.
10. **Una decisión, un sitio.** Si una regla se repite en dos capas, falta un puerto o un servicio.

### 19.3. Orden de construcción

No es un orden de parches: es el orden en que se construyen las capas para que cada una se pueda
probar sola. Cada etapa termina con build, tests y superficie pública objetivos en verde. **No hay
entregas parciales al usuario ni al motor actual**: el motor nuevo no se publica hasta el corte de
§19.5.

#### Resumen del orden

| # | Etapa | Entregable verificable | Puerta de salida |
|---|---|---|---|
| 0 | Preparación | Rama, solución vacía, proyectos de test y línea base | Build y suite actual registrados; benchmarks base guardados |
| 1 | Dominio puro | `Domain/` completo | Tests de dominio en verde; sin E/S, hilos ni textos |
| 2 | Estado | `EngineStore` y contratos de estado | Concurrencia, transacciones y fotos consistentes |
| 3 | Puertos | Puertos de aplicación e infraestructura + fakes | Grafo acíclico; ningún puerto expone locks ni colecciones |
| 4 | Servicios | Servicios en orden de dependencias | Cada servicio probado con fakes, sin disco |
| 5 | Composición y fachada | `EngineComposition` y `CopyEngine` | `PublicSurfaceTests` contra §15 |
| 6 | Infraestructura | Drivers y adaptadores reales | `TargetDriverContract`, diario, historial y E/S |
| 7 | Host HTTP | Slices, `MapHost` y servidor | `HttpContractTests` + `OpenApiTests` |
| 8 | Corte | Sustitución y consumidores actualizados | Verificación completa de §19.5 |

Regla de avance: **una etapa no empieza hasta que la anterior está en verde**. Si una etapa no se
puede probar sola, falta un puerto o una decisión de diseño; se corrige antes de seguir, no se
arrastra.

#### Etapa 0 — Preparación y línea base

- Se construye: rama `rebuild/engine-copy` desde `main`; solución con los proyectos de motor, host,
  servidor y tests; proyectos de arquitectura, superficie pública y contrato HTTP vacíos pero
  ejecutables.
- Se mide: build actual, suite completa en `net11.0` y `net10.0`, benchmarks de throughput, latencia
  de planificación y allocations. Los resultados se guardan como línea base del corte.
- Pruebas: la suite actual compila y pasa sin cambios; los benchmarks producen números comparables.
- Criterio: existe una foto del comportamiento actual y un sitio limpio donde construir sin tocar
  el motor en producción.

#### Etapa 1 — Dominio puro

- Se construye: `Domain/` completo (estados, comandos, `TransferFlow`, `FailurePolicy`,
  `ErrorClassifier`, `MoveVerdict`, planificadores, rutas, `SessionMarkerName`).
- Pruebas: tablas de transiciones y decisiones; sin discos, hilos, reloj ni textos.
- Criterio: `Domain` no referencia `System.IO`, `System.Threading`, fachadas ni `Texts`.

#### Etapa 2 — Estado

- Se construye: `EngineStore`, `IEngineState`/`IEngineReader`/`IEngineTransaction`, `Transfer`,
  `TargetState`, `JobState`, `EngineTimings`.
- Pruebas: concurrencia, atomicidad de transacciones y fotos consistentes.
- Criterio: un solo dueño del estado; ningún `Lock` fuera del store.

#### Etapa 3 — Puertos

- Se construye: `Ports/Application`, `Ports/Infrastructure` y sus fakes.
- Pruebas: compilación de fakes; puertos sin locks ni colecciones; interfaces pequeñas por
  consumidor.
- Criterio: cada consumidor tiene su puerto estrecho; el grafo de §16.4 no tiene ciclos.

#### Etapa 4 — Servicios

- Se construye en orden de dependencias: Events y Diagnostics → Jobs → NoRoom → Moving → Devices →
  Explorer → Reading → Transfers → Planning → Journal → Telemetry.
- Pruebas: cada servicio con fakes, sin disco; contratos de lectura, movimiento y diario.
- Criterio: ningún servicio referencia fachadas públicas ni clases concretas de otro módulo.

#### Etapa 5 — Composición y fachada

- Se construye: `EngineComposition`, `EngineBuilder`, `TargetFactory`, `EngineServices`,
  `ResolvedServices`, `Public/*` y las interfaces de capacidad de §15.4.
- Pruebas: composición, orden de cierre, delegación de capacidades, `PublicSurfaceTests` y
  localización.
- Criterio: `CopyEngine` ≤ 400 líneas, sin `partial`, sin lógica, sin ganchos de prueba públicos;
  la superficie pública coincide exactamente con §15.

#### Etapa 6 — Infraestructura

- Se construye: drivers directos (sin adaptador), reloj, sonda, filtros, volúmenes, historial,
  almacén del diario, `IoGuard`, `EngineIo`, `Sync`, `Unbuffered`, memoria, salud, textos y
  recursos.
- Pruebas: contrato de driver, diario, historial, plazos de E/S y memoria.
- Criterio: todos los puertos implementados; `Infrastructure` no referencia `Application`.

#### Etapa 7 — Host HTTP

- Se construye el host con la estructura de §17: `HostEndpoints.MapHost` como entrada pública,
  `Slices/*`, `Contracts/*`, `Shared/*` y `Hosting/*`; `Xpress.Engine.Server` solo cablea el
  proceso con `MapHost`.
- Pruebas: una prueba HTTP por slice, `HttpContractTests`, OpenAPI y localización.
- Criterio: Minimal API sin controladores, slices autocontenidos, rutas explícitas de §17.4 y
  DTOs inmutables; sin rutas heredadas ni `api/Xpress.Engine.Host.txt` como puerta.

#### Orden interno de las slices del host

Dentro de la Etapa 7, cada slice se construye de arriba abajo según de qué dependa, con su prueba
HTTP y su entrada OpenAPI en el mismo commit:

1. `Health` y `Snapshot`: no dependen de nada y permiten arrancar el host y comprobarlo.
2. `Targets` y `Devices`: dan de alta los destinos que todo lo demás necesita.
3. `Copy`, `Work` y `Readers`: el flujo principal de copia y su control.
4. `Explorer`, `Sessions` y `Favorites`: consulta y reutilización del trabajo.
5. `Today`, `Live`, `Network` y `Agent`: vistas agregadas, estado en vivo y comunicación externa.
6. `Docs` y `Logs`: utilidades de soporte.
7. `Settings` y `Diagnostics`: ajustes y observabilidad transversal (se pueden adelantar cuando una
   slice previa los necesite, sin cambiar el orden de dependencias).

Ninguna slice invoca a otra: si dos necesitan la misma regla, sube a `Shared/` antes de duplicarla.

#### Etapa 8 — Corte

- Verificación completa de §19.5, sustitución del motor y del host, y conservación de la rama
  anterior como respaldo. Sin push.

### 19.4. Disciplina de trabajo

- Rama `rebuild/engine-copy` desde `main`; no se toca `main` ni el motor actual hasta el corte.
- Los tests actuales son el oráculo: no se borran ni se debilitan para que pasen. Si el comportamiento
  difiere, decide el test.
- Cada etapa son commits pequeños; build y tests en verde en cada commit; sin mezclar
  funcionalidades nuevas.
- Revisión por módulo (ficha de §16.3 + puertos + tests), no por diff gigante.
- Si una garantía no se puede cumplir, se para y se actualiza esta especificación con un ADR; no se
  improvisa.
- La API pública y el contrato HTTP no se negocian a mitad de obra: si hace falta cambiar §15 o
  §17, se actualiza el diseño, se actualizan `PublicSurfaceTests`/`HttpContractTests` y se revisa
  explícitamente; no se cuela un tipo o una ruta «por conveniencia».

### 19.5. Corte y verificación

1. `dotnet build Xpress.Engine.slnx` sin warnings.
2. Suite completa en `net11.0` y `net10.0`.
3. `PublicSurfaceTests` en verde contra §15; `HttpContractTests` y `OpenApiTests` en verde contra
   §17.4.
4. Tests de arquitectura y localización en verde.
5. Benchmarks dentro de ±5 % de la línea base.
6. Estrés, desconexión, pausa, cancelación y `DisposeAsync` en verde.
7. Documento OpenAPI generado equivalente al catálogo de §17.4 y sin rutas heredadas.
8. Consumers del repositorio (`Host`, `Server`, `Devices`, `Platform`, `Copy.Testing`, tests)
   compilan contra la API nueva.
9. Sustitución en la rama y rama anterior conservada como respaldo.
10. Sin push hasta aprobación del usuario.

### 19.6. Definición de terminado

- [ ] El árbol de `src/` es exactamente el de §16.2 (motor) y §17.2 (host).
- [ ] Cada garantía de §5 tiene tests y todos pasan.
- [ ] No queda ninguna clase `partial` en `src`.
- [ ] `PublicSurfaceTests` y `HttpContractTests` en verde; `api/*.txt` no es puerta ni se actualiza.
- [ ] El host sigue §17 (vertical slice + Minimal API + rutas explícitas).
- [ ] Documentación actualizada (`README`, `AGENTS`, arquitectura) con la API y rutas nuevas.
- [ ] Benchmarks finales registrados frente a la línea base.

---

## 20. Riesgos y alternativas

| Riesgo | Impacto | Mitigación |
|---|---|---|
| Deriva de comportamiento | Alto | Tests de caracterización, tabla de garantías, benchmarks. |
| Contención del candado único | Medio | Nada de E/S bajo candado; medir; snapshots; rutas calientes lock-free. |
| Sobre-abstracción | Medio | Puertos solo con consumidor real; YAGNI; revisión. |
| API objetivo confusa o inestable | Medio | `PublicSurfaceTests`; interfaces de capacidad; revisión de §15 antes de codificar. |
| Coste de migrar consumidores | Medio | Los consumidores están en el repo; se actualizan en el mismo corte; sin capa de compatibilidad. |
| Ciclos de dependencia | Medio | Puertos + composición; test de grafo. |
| Regresión de rendimiento | Alto | Benchmarks por etapa; perfiles; pooling. |
| Cierre incompleto | Alto | Secuencia de cierre con tests; drenaje con plazos. |
| Pérdida de garantías | Muy alto | Tabla de garantías con test; revisión de seguridad. |
| Construcción en paralelo sin corte claro | Alto | Rama aparte, suite oráculo y un único corte verificado. |
| Divergencia del host HTTP | Medio | Slices + Minimal API + `HttpContractTests`/`OpenApiTests` contra §17.4; pruebas HTTP por slice. |
| Complejidad de drivers | Medio | Capacidades pequeñas; contrato; sin adaptadores. |

### Alternativas descartadas

- **Actores por destino:** buena concurrencia, pero complica las invariantes globales y la
  depuración. Se puede revisar para aislados.
- **Contenedor de DI:** no aporta; la composición explícita es más clara y no añade dependencias.
- **Repositorios genéricos:** el estado no es una base de datos; un store con intención es más
  simple.
- **Mediador de eventos:** el `EventHub` ya cubre el caso; un mediador añadiría indirección.
- **Parchear el código actual:** rechazado; mantiene dos arquitecturas a la vez y hace imposible revisar las garantías de una vez. Se construye el motor nuevo en una rama limpia con la suite actual como oráculo.
- **Conservar la API pública y las rutas HTTP actuales:** rechazado; perpetúa tipos mutables, interfaces dios y rutas heredadas. La API y el contrato HTTP se diseñan en §15 y §17 y se actualizan los consumidores en el corte.

---

## 21. Checklist de revisión

Antes de dar el motor por terminado:

- [ ] Cada módulo tiene una sola razón para cambiar.
- [ ] Ningún módulo de aplicación referencia `CopyEngine` ni `EngineState`.
- [ ] Ningún puerto expone `Lock`, colecciones mutables ni clases concretas de otro módulo.
- [ ] Todo cambio de estado pasa por una transacción o un comando.
- [ ] No hay E/S, `await` ni eventos bajo el candado.
- [ ] El orden de candados está documentado y se respeta.
- [ ] Cada garantía de §5 tiene test.
- [ ] La superficie pública coincide con §15 (`PublicSurfaceTests`); sin `ICopyEngine`, `Target`
      mutable, `I*Host` ni ganchos de prueba.
- [ ] El host cumple §17 (`HttpContractTests` + `OpenApiTests`), sin `/{action}` ni rutas viejas.
- [ ] `api/*.txt` no se usa como puerta ni se actualiza.
- [ ] Tests en `net11.0` y `net10.0`.
- [ ] Benchmark dentro del umbral.
- [ ] Test de arquitectura en verde.
- [ ] Test de localización en verde.
- [ ] Cierre sin tareas pendientes.
- [ ] Documentación actualizada.

---

## 22. Apéndices

### A. Esqueleto de la raíz de composición

```csharp
internal sealed class EngineComposition : IAsyncDisposable
{
    private readonly EngineOptions _options;
    private readonly CancellationTokenSource _shutdown = new();
    private readonly EngineStore _store = new();
    private readonly EventHub _hub;
    private readonly SessionJournal _journal;
    private readonly BackgroundWork _background;
    private readonly HealthMonitor _health;
    private readonly MemoryManager _memory;
    private readonly ExplorerService _explorer;
    private readonly ReadingService _reading;
    private readonly TransferService _transfers;
    private readonly MoveService _moves;
    private readonly DeviceService _devices;
    private readonly PlanningService _planning;
    private readonly JournalService _journalService;
    private readonly TelemetryService _telemetry;
    private readonly SnapshotService _snapshots;
    private readonly RetryService _retries;
    private readonly Task _telemetryLoop;
    private readonly Task _plannerLoop;
    private readonly Task _reconnectLoop;

    public EngineComposition(EngineOptions options, ResolvedServices services)
    {
        // 1. Validar antes de abrir nada.
        // 2. Crear hojas: clock, io, guard, background, health, texts.
        // 3. Crear store, memoria, hub, historial, diario.
        // 4. Crear fábrica de destinos.
        // 5. Crear servicios en orden, cableando puertos.
        // 6. Arrancar bucles supervisados.
    }

    public ValueTask DisposeAsync()
    {
        // Secuencia de §8.4, en orden, con plazos.
    }
}
```

### B. Esqueleto de `EngineStore`

```csharp
internal sealed class EngineStore : IEngineState
{
    private readonly Lock _sync = new();
    private readonly List<Target> _targets = [];
    private readonly Dictionary<long, Transfer> _transfers = [];
    private readonly ConcurrentDictionary<string, Transfer> _activePaths = new(Planner.PathComparer);
    private readonly Dictionary<string, HashSet<Transfer>> _sourceUsers = new(Planner.PathComparer);
    private readonly List<Task> _finishedLoops = [];

    public T Read<T>(Func<IEngineReader, T> read) { lock (_sync) return read(new Reader(this)); }
    public T Write<T>(Func<IEngineTransaction, T> write) { lock (_sync) return write(new Transaction(this)); }
    public void Write(Action<IEngineTransaction> write) { lock (_sync) write(new Transaction(this)); }
}
```

### C. Esqueleto de `TransferService`

```csharp
internal sealed class TransferService(
    IEngineState state,
    IReadingQueue reading,
    IMovePort moves,
    INoRoomPort noRoom,
    IRetryScheduler retries,
    IEventPublisher events,
    IHistoryWriter history,
    IJournalCommands journal,
    IClock clock,
    Texts texts) : ITransferLifecycle, IRetryCommands
{
    public void OnCompleted(Transfer transfer)
    {
        bool idle;
        state.Write(tx =>
        {
            LeaveRunning(tx, transfer, completed: true);
            transfer.Apply(new CompleteTransfer(transfer.Id));
            Deliver(tx, transfer);
            ForgetFailed(tx, transfer);
            transfer.Job.Open--;
            transfer.Target.Work.Ledger.Sample(RelativeOf(transfer), transfer.File.Length);
            Forget(tx, transfer);
            moves.SourceReleased(transfer);
            journal.MarkDirty();
            history.File(transfer, HistoryEvent.Copied);
            events.Publish(new FileCompleted(transfer.Info, transfer.IsRecopy));
            idle = !transfer.Target.Work.HasOpenWork;
            if (idle) transfer.Target.Work.FreeStale = true;
            if (!idle) transfer.Job.TryFinish(events);
        });
        if (idle) noRoom.RoomMayHaveFreed(transfer.Target);
        if (!idle) return;
        reading.Kick();
    }
}
```

### D. Mapa del código actual al nuevo

| Actual | Nuevo |
|---|---|
| `CopyEngine.cs` | `Public/CopyEngine.cs` (fachada) + `Composition/EngineComposition.cs` |
| `Core/EngineState.cs` | `Application/State/EngineStore.cs` |
| `Core/CopyEngine.Lifecycle.cs` | `Application/Transfers/TransferService.cs` |
| `Core/CopyEngine.Queue.cs` | `Application/Reading/ReadingService.cs` |
| `Core/RetryService.cs` | `Application/Transfers/RetryService.cs` (con `IRetryScheduler`/`IRetryCommands`) |
| `Devices/CopyEngine.Devices.cs` | `Application/Devices/DeviceService.cs` |
| `Devices/ReconnectMonitor.cs` | `Application/Devices/ReconnectMonitor.cs` |
| `Devices/SessionMarkerService.cs` | `Application/Devices/SessionMarkerService.cs` |
| `Targets/CopyEngine.Targets.cs` | `Application/Devices/TargetService.cs` |
| `Targets/CopyEngine.NoRoom.cs` | `Application/NoRoom/NoRoomService.cs` |
| `Targets/Target.cs` | `Public/Targets/TargetId.cs` + `TargetSnapshot.cs` + `ITargetControl`/`IWorkQueue`/`IExplorerService` |
| `Jobs/CopyEngine.Move.cs` | `Application/Moving/MoveService.cs` |
| `Jobs/CopyEngine.WorkList.cs` | `Application/Jobs/JobService.cs` |
| `Jobs/MoveLedger.cs` | `Application/Moving/MoveLedger.cs` |
| `Jobs/CopyJob.cs` | `Public/Jobs/CopyJob.cs` + `Application/Jobs/JobState.cs` |
| `Journal/CopyEngine.Journal.cs` | `Application/Journal/JournalService.cs` |
| `Journal/SessionJournal.cs` | `Application/Journal/SessionJournal.cs` |
| `Planning/CopyEngine.Planning.cs` | `Application/Planning/PlanningService.cs` + `Domain/Planning/CopyPlanner.cs` |
| `Planning/CopyEngine.Sync.cs` | `Application/Planning/SyncService.cs` + `Domain/Planning/SyncPlanner.cs` |
| `Planning/CopyEngine.Remove.cs` | `Application/Planning/RemovalService.cs` + `Domain/Planning/RemovalPlanner.cs` |
| `Reading/CopyEngine.Readers.cs` | `Application/Reading/ReadingService.cs` (implementa `IReaderControl`) |
| `Reading/SharedReader*.cs` | `Application/Reading/SharedReader.cs` + `FileWriteSession.cs` |
| `Reading/IsolatedWorker.cs` | `Application/Reading/IsolatedWorker.cs` |
| `Reading/EngineReaders.cs` | `Public/Capabilities/IReaderControl.cs` |
| `Reading/ReaderRegistry.cs` | `Application/Reading/ReaderRegistry.cs` |
| `Writing/DirectCopy.cs` | `Application/Reading/FileWriteSession.cs` (modo directo) |
| `Telemetry/CopyEngine.Snapshot.cs` | `Application/Telemetry/SnapshotService.cs` |
| `Telemetry/CopyEngine.FreeSpace.cs` | `Application/Telemetry/FreeSpaceTracker.cs` |
| `Telemetry/TelemetryService.cs` | `Application/Telemetry/TelemetryService.cs` |
| `Explorer/CopyEngine.Explorer.cs` | `Application/Explorer/ExplorerService.cs` (implementa `IExplorerService`) |
| `Explorer/ExplorerService.cs` | `Application/Explorer/ExplorerService.cs` |
| `Explorer/TargetExplorer.cs` | `Public/Explorer/TargetExplorer.cs` (handle) |
| `Events/CopyEngine.Describe.cs` | `Application/Events/EventFormatter.cs` |
| `Diagnostics/CopyEngine.Diagnostics.cs` | `Application/Diagnostics/EngineDiagnostics.cs` |
| `Memory/CopyEngine.Memory.cs` | `Application/State/MemoryFacade.cs` (implementa `IMemoryControl`) |
| `Memory/EngineMemory.cs` | `Public/Capabilities/IMemoryControl.cs` |
| `Abstractions/*` | `Public/Contracts/*` (contratos públicos) o `Ports/Infrastructure/*` (puertos internos) |

### E. Glosario español ↔ código

| Español | Código |
|---|---|
| Motor | `CopyEngine` + interfaces de capacidad |
| Tirada / trabajo | `CopyJob` / `JobId` |
| Destino | `TargetId` / `TargetSnapshot` (estado interno: `TargetState`) |
| Transferencia | `Transfer` |
| Lector compartido | `SharedReader` |
| Escritor aislado | `IsolatedWorker` |
| Carril | `ReaderLane`, `TargetLane` |
| Sesión | `TargetSnapshot.SessionId` |
| Marca | `TargetMarker` |
| Diario | `JournalSession` |
| Movimiento | `MoveLedger` |
| No caben | `NoRoomList` |
| Índice | `DeviceIndex` |
| Entrega | `DeliveredFile` |
| Recopia | `IsRecopy` |
| Devolución | `Returning` |
| Reposo | `IsQuiet` |
| Libre | `FreeBytes`, `FreeAfter` |
| Salud | `EngineHealthInfo` |
| Foto | `EngineSnapshot` |
| Evento | `CopyEvent` |
| Razón | `Reason`, `ReasonCode` |
| Código de mensaje | `MessageCode` |

### F. Ejemplo de uso de la API objetivo

```csharp
await using var engine = CopyEngine.Create();

engine.Culture = CultureInfo.GetCultureInfo("es-ES");

var origen = new FileSystemTargetDriver("/Volumes/Telefono/DCIM");
var destino = new FileSystemTargetDriver("/Volumes/Backup/Fotos");

var phone = engine.Targets.Add(new TargetRegistration(origen));
var backup = engine.Targets.Add(new TargetRegistration(destino));

using var subscription = engine.Subscribe(e => Console.WriteLine(engine.Describe(e)));

var job = engine.Jobs.Copy(new CopyRequest(
    Paths: ["/Volumes/Telefono/DCIM/2026"],
    Targets: [backup],
    Options: new CopyOptions { Mode = CopyMode.Copy }));

await job.WhenPlanned;
var progress = job.GetProgress();
var result = await job.Completion;

var snapshot = engine.Telemetry.Snapshot();
var explorer = engine.Explorer.Open(phone);
var listing = explorer.Browse("2026");
```

El host HTTP usa exactamente estas capacidades: `engine.Targets`, `engine.Jobs`, `engine.Work`,
`engine.Explorer`, etc. No necesita `ICopyEngine` ni acceder a tipos `Internal`.

---

## Cierre

Este documento propone **rehacer el interior y diseñar de nuevo los bordes**: una API pública
pequeña y orientada a capacidades (§15), un contrato HTTP explícito con vertical slice y Minimal
API (§17), y un motor con un estado con dueño, puertos pequeños, decisiones puras, un pipeline de
escritura y una composición explícita. No se arrastran tipos mutables, interfaces dios, rutas
heredadas ni snapshots de compatibilidad; lo que se conserva como oráculo es lo que el motor
garantiza (§5) y su rendimiento.

Si se respeta la tabla de garantías, la superficie pública objetivo y las puertas de calidad, el
motor queda más simple, más testeable y más fácil de extender. El siguiente paso es construir el
motor nuevo en una rama limpia, en el orden de §19.3, usando la suite actual como oráculo y
sustituirlo en un único corte verificado (§19.5). No se toca el motor en producción hasta que el
corte pase todas las puertas de §18.3.
