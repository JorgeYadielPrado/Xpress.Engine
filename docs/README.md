# Documentación

Por dónde empezar según lo que quieras hacer, y qué está vigente y qué es historia.

## Usar el motor en tu app

| Documento | Para qué |
|---|---|
| [`../README.md`](../README.md) | Ejemplo mínimo, conceptos y valores por defecto más usados |
| [`site/`](site/index.html) | La guía del motor y de la app, en español e inglés (se sirve en `/docs`) |
| [`../api/`](../api) | La API pública de cada librería, un miembro por línea (la vigila `PublicApiTests`) |
| [`pipe.md`](pipe.md) | Mandar una copia desde la shell por named pipe (`Xpress.Engine.Platform.CopyPipe`) |
| [`../src/Xpress.Engine.Copy/AGENTS.md`](../src/Xpress.Engine.Copy/AGENTS.md) | Guía corta para personas e IA que hacen su app: mapa de la API, reglas, errores típicos (va en el paquete) |
| [`site/llms.txt`](site/llms.txt) | Lo mismo para asistentes de IA, en el formato `llms.txt` |
| [`site/openapi.json`](site/openapi.json) | El contrato HTTP del Host (lo vigila `OpenApiTests`) |
| [`../tests/Xpress.Engine.Copy.Tests/Recipes/`](../tests/Xpress.Engine.Copy.Tests/Recipes/Recipes.cs) | Recetas que compilan: copiar, seguir, mover, espejo, aislar, pausar, retomar |
| [`../samples/Xpress.Engine.Quickstart/`](../samples/Xpress.Engine.Quickstart/Program.cs) | App de consola completa con barra de progreso |

## Entender o cambiar el motor (vigente)

| Documento | Qué cuenta |
|---|---|
| [`arquitectura.md`](arquitectura.md) | Piezas, candados, flujo de una copia, contadores. **Empieza aquí** |
| [`diseno-engine.html`](diseno-engine.html) | El diseño completo y la tabla de **valores por defecto** |
| [`rendimiento.md`](rendimiento.md) | Lo medido con miles de ficheros y por qué el motor es como es |
| [`memoria.md`](memoria.md) | Cómo se reparte y se devuelve la RAM |
| [`diseno-moviles.md`](diseno-moviles.md) | Celulares y tabletas por MTP (M1–M3) |
| [`pendientes.md`](pendientes.md) | Lo que falta y está decidido cómo hacer |
| [`proceso-animado.html`](proceso-animado.html) | El proceso de copia, animado |

## Planes y diseños sin aprobar o sin hacer

No se implementan sin pedirlo.

| Documento | Estado |
|---|---|
| [`plan-aot.md`](plan-aot.md) | Opinión sobre NativeAOT; sin cambios pendientes |
| [`NATIVEAOT-VS-RUST.md`](NATIVEAOT-VS-RUST.md) | El estudio del que sale: seguir en .NET, AOT o Rust |
| [`plan-deshacer.md`](plan-deshacer.md) | Solo diseño |
| [`diseno-agente-remoto.md`](diseno-agente-remoto.md) | Borrador; R1 y R3-lite hechos |
| [`diseno-control-remoto.md`](diseno-control-remoto.md) | Borrador |

## Historia

En [`historia/`](historia): el estudio del Copier original (`estudio-copier.html`,
`estudio-copier-2.md`), el plan con el que nació el motor (`plan-engine.md`) y un plan ya hecho
(`plan-pausa.md`). Sirven para saber por qué algo es así; no describen el
código de hoy.

## Glosario: español ↔ código

Los textos y la documentación van en español; el código, en inglés.

| En español | En el código |
|---|---|
| tirar (rutas a destinos) | `CopyEngine.Copy`, `CopyJob.Add` |
| tirada | `CopyJob` (su id: `JobId`); su progreso, `job.GetProgress()` (`JobProgress`); sus eventos, `job.ReadEventsAsync()` |
| frase de un evento (registro, lector de pantalla) | `engine.Describe(evento)` |
| destino | `Target` (su id: `TargetId`) |
| transferencia (un fichero hacia un destino) | `Transfer` (por fuera, `TransferInfo`; su id: `TransferId`) |
| entrega, entregado (lo que hay en el dispositivo) | `TargetDeliveries`, `DeliveredFile`, `FilesDone`/`BytesDone` |
| recopia (volver a copiar algo ya entregado) | `FilesRecopied`, `FilesRecopying`, `FileCompleted.IsRecopy`, `HistoryEntry.IsRecopy` |
| «No caben» | `NoRoom` (`target.WorkList.GetNoRoom`, `FilesNoRoom`) |
| lector (uno por volumen de origen) | `engine.Readers[volumen]`; por dentro, `SharedReader` y `ReaderRegistry` |
| lectura compartida / aislada | `Read.Shared()` / `Read.Isolated()` (`SharedRead`, `IsolatedRead`) |
| ayudante (otro disco que lee lo mismo) | `engine.Readers[volumen].AddHelper`, `ReaderHelperInfo` |
| memoria (ajustes en marcha) | `engine.Memory` (`EngineMemory`) |
| trozo | chunk (`EngineOptions.SharedChunk`, `Read.Isolated(chunk)`) |
| pequeños (copia directa) | `SmallFileCopy.Direct`, `TargetConfig.SmallFileLimit` |
| parcial | el fichero `.xpart` (`ITargetPart`, `PartFiles`) |
| driver (cómo se escribe en un destino) | `ITargetDriver`; el de serie, `FileSystemTargetDriver` |
| auto-enganche (activar lo que se enchufa) | `engine.AutoAttach()`, `DeviceAttacher<TDevice>` |
| estructura (dónde queda lo tirado) | `Structure`, `StructureMode` |
| Copiar / Diferencias / Espejo / Sincronización | `CopyMode.Copy` / `Differences` / `Mirror` / `Sync` |
| quitar tirando | `PlanRemoval`, `target.Explorer.RemoveDroppedAsync` |
| mover (quitar el origen) | `CopyOptions.Move`, `MoveLedger`, `SourceRemoved`/`SourceKept` |
| papelera | `IRecycleBin`, `RecycleBin.Default` |
| clonar lista | `CopyEngine.Clone` |
| marca de sesión | `.xpress-session` (`SessionMarkerService`, `TargetMarker`) |
| reenganchar (vuelve un destino desconectado) | `ReconnectMonitor`, `TargetReconnected` |
| identidad del dispositivo | `DeviceIdentity` |
| diario (para retomar) | `JournalSession`, `GetJournal`, `Restore` |
| historial del día («Hoy») | `IHistorySink`, `HistoryEntry` |
| lista de trabajo | `target.WorkList` (`WorkItem`, `WorkState`) |
| foto (estado para la interfaz) | `EngineSnapshot`, `TargetSnapshot` |
| explorador, índice | `target.Explorer`; por dentro, `ExplorerService` y `DeviceIndex` |
| atasco (E/S que no responde) | `IoGuard`, `EngineOptions.StallTimeout` |
| pausa general / de un destino | `CopyEngine.Pause` / `Target.Pause` (`TargetPause`, `PauseAt`) |
| celular | teléfono por MTP (`MtpTargetDriver`, `DeviceKind.Phone`) |
| código de razón / de mensaje | `ReasonCode` / `MessageCode` (el texto, en `Strings*.resx`) |
