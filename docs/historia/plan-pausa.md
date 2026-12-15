# Plan: unificar el estado de pausa del destino

**Estado:** hecho el 2026-12-13 (`refactor(engine)`): `Core/TargetPause.cs` y `PauseStateTests`.
Único cambio de comportamiento: un destino pausado «entre ficheros» que pasa por una pausa general
vuelve a «entre ficheros» al continuar (antes quedaba pausado «ya»).

## Contexto

Al hacer el explorador del celular (`f10e7c8`), añadir una forma nueva de pausa
(`PauseAt.NextFile`) obligó a tocar los lectores, la telemetría y la foto, no solo `Target`. El
motivo es que el estado de pausa no tiene dueño. Hoy está repartido en cinco sitios, cada uno con su
propia sincronización:

| Pieza | Dónde | Cómo se sincroniza |
|---|---|---|
| Puerta abierta o cerrada (pausa «ya») | `PauseGate` (`Core/PauseGate.cs`) | su candado |
| Pausado por él (no por la pausa general) | `Target._pausedByItself` | `Volatile` |
| Pausado entre ficheros | `Target._holding` | `volatile` |
| Pausa general del motor | `CopyEngine._paused`, que llama a `target.Gate.Pause()` en cada destino | `Volatile` |
| Conectado | `Target._connected` | `volatile` |

Cada consumidor deduce lo que necesita combinando esas piezas a su manera:

| Pregunta real | Quién la hace | Cómo la deduce hoy |
|---|---|---|
| ¿Puede empezar un fichero? | `IsolatedWorker.cs:58`, `SharedReader.Picking.cs:53,163`, `SharedReader.cs:158` | `CanWork` = conectado, puerta abierta y sin `_holding` |
| ¿Debe parar a mitad de fichero? | `IsolatedWorker.cs:117,168`, `SharedReader.Lanes.cs:25,39,78,133`, `SharedReader.Reading.cs:141,187,197` | `Gate.IsPaused`, `Gate.WaitAsync`, `Gate.PausedToken` |
| ¿Cuenta este rato en la velocidad media? | `TelemetryService.cs:154` | `!CanWork && !(IsHolding && Running > 0 && !Gate.IsPaused)` |
| ¿Sondeo un atasco? | `TelemetryService.cs:158` | `CanWork` |
| ¿Qué se enseña? | `CopyEngine.Snapshot.cs:36,50`, `Diagnostics:33`, `Target.IsPaused` / `IsPausing` | `Gate.IsPaused \|\| _holding`, y `_holding && !Gate.IsPaused && Running > 0` |

Problemas que esto ya causó o puede causar:

- **Fuga de la vista pública.** Los lectores compartidos usaban `Target.IsPaused`, que es lo que se
  enseña, cuando querían saber si «la puerta está cerrada». Al cambiar qué significa «pausado» hubo
  que cambiarlos a `Gate.IsPaused`. El siguiente cambio de pausa volvería a tocarlos.
- **Decisiones compuestas que no son atómicas.** `CanWork` y la condición de la telemetría leen tres
  campos sueltos sin candado común. Hoy no se ha visto ningún fallo, pero entre una lectura y otra
  el estado puede cambiar: por ejemplo, la pausa general llega justo mientras termina un `NextFile`.
- **La regla de la pausa general está en dos sitios.** `CopyEngine.Resume` decide qué puertas abrir
  según `IsPausedByItself`, y `Target.Resume` lo decide según `_engine.IsPaused`. Son la misma regla
  escrita dos veces.

## Objetivo

Que **una sola pieza** sea dueña del estado de pausa de un destino y conteste las cuatro preguntas con
nombre propio. Un cambio futuro de pausa (por horario, por batería del celular, por temperatura…)
tocaría solo esa pieza y su test.

**Sin cambio de comportamiento ni de API pública.** `Target.Pause(PauseAt)`, `Resume`, `IsPaused`,
`IsPausing`, `IsPausedByItself` y `CopyEngine.Pause` / `Resume` siguen igual por fuera. Tampoco se
tocan el Host ni la UI.

## Diseño

Una clase interna `TargetPause` en `Core/` que sustituye a `PauseGate` y absorbe a `_pausedByItself`,
`_holding` y la parte de la pausa general que hoy guarda cada destino. `_connected` se queda en
`Target`, porque es otro concepto (desconexión), pero entra en la consulta de «¿puede empezar?».

```csharp
internal sealed class TargetPause
{
    // Entradas (las únicas que cambian el estado). Todas deciden bajo el candado y despiertan fuera.
    public void PauseNow();              // Target.Pause(PauseAt.Now)
    public void PauseAtNextFile();       // Target.Pause(PauseAt.NextFile)
    public bool Resume();                // Target.Resume: true si hay que dar un empujón (Kick)
    public void EnginePaused();          // CopyEngine.Pause
    public bool EngineResumed();         // CopyEngine.Resume: true si se abrió

    // Preguntas (lo único que leen los demás).
    public bool CanStartFile { get; }    // los lectores al elegir y el escritor aislado
    public bool MustStop { get; }        // parar a mitad: lo que hoy es Gate.IsPaused
    public Task WaitAsync(CancellationToken ct);       // esperar a poder seguir a mitad
    public CancellationToken StoppedToken { get; }     // hoy PausedToken: despierta esperas al parar
    public bool CountsAsPaused(bool running);          // telemetría: ¿descuenta este rato?
    public PauseView View(bool running);               // lo que se enseña: None, Pausing, Paused
    public bool ByItself { get; }
}
```

Reglas que la clase concentra (hoy repartidas):

1. **Ahora:** la puerta se cierra, `MustStop` y nada empieza.
2. **Entre ficheros:** la puerta sigue abierta y no empieza nada nuevo. Lo que está en curso termina.
   La vista es `Pausing` mientras haya algo en curso y `Paused` después.
3. **Pausa general:** cierra la puerta de todos. Al continuar, cada destino vuelve a lo que tenía
   (pausado por él, entre ficheros o en marcha). La regla vive aquí, una sola vez.
4. **Telemetría:** descuenta el rato si no puede empezar ni está terminando un fichero entre ficheros.
   Sigue el invariante «el tiempo en pausa o sin trabajo no cuenta, pero tampoco la reinicia».
5. **Candados:** como en `PauseGate`, se decide bajo el candado y se cancela o completa fuera.
   `RunContinuationsAsynchronously` en todas las `TaskCompletionSource`. Es un candado **hoja**: no
   coge el del núcleo ni ningún otro.

`Target` queda como fachada: `Pause`, `Resume`, `IsPaused`, `IsPausing` e `IsPausedByItself` delegan
en `TargetPause`. `CanWork` pasa a ser `_connected && Pause.CanStartFile`.

## Pasos

1. **Test primero: la tabla de estados.** Crear `tests/Xpress.Engine.Copy.Tests/PauseStateTests.cs`,
   sin copiar ficheros, solo la clase. Cubre cada combinación de ahora, entre ficheros, pausa
   general, continuar el destino y continuar la general, con y sin algo en curso, y comprueba las
   cinco preguntas. Se escribe contra el comportamiento de hoy, para que la refactorización no
   cambie nada.
2. **`TargetPause`** en `Core/TargetPause.cs`, a partir del código de `PauseGate`, y `PauseGate.cs`
   se borra.
3. **`Target.cs`:** delega en `TargetPause` y quita `_pausedByItself`, `_holding` y `Gate`.
4. **`CopyEngine.cs`:** `Pause` y `Resume` llaman a `EnginePaused` y `EngineResumed`. Desaparece el
   filtro `Where(t => !t.IsPausedByItself)`.
5. **Lectores**
   - `IsolatedWorker`, en sus 3 sitios: `CanStartFile`, `WaitAsync`.
   - `SharedReader.Picking` y `SharedReader`, en 3 sitios: `CanStartFile`.
   - `SharedReader.Lanes` y `SharedReader.Reading`, en 7 sitios: `MustStop`, `StoppedToken`.
6. **Telemetría y foto**
   - `TelemetryService`: `CountsAsPaused(running)` y `CanStartFile` para la sonda.
   - `CopyEngine.Snapshot` y `Diagnostics`: `View(running)`.
7. **Docs**
   - `docs/arquitectura.md`: tabla de carpetas y tabla de candados, con `TargetPause` como hoja.
   - CLAUDE.md: en «Candados», cambiar `PauseGate` por `TargetPause` como ejemplo de «se decide bajo
     el candado y se dispara fuera de él».

En total son unos 10 ficheros del motor, entre 150 y 250 líneas cambiadas casi todas mecánicas, y un
fichero de test nuevo.

## Verificación

- `dotnet build Xpress.Engine.slnx`
- `dotnet test tests/Xpress.Engine.Copy.Tests` **cinco veces seguidas**, con `StressTests` incluidos.
  El riesgo está en la concurrencia: los cuelgues intermitentes que ya pasaron con `PauseGate` salen
  ahí.
- Tests de Devices, Host y Platform.
- Los que usan la pausa (18 ficheros de tests del motor) no se tocan. Si alguno hay que cambiarlo, es
  que cambió el comportamiento y hay que parar y revisarlo.
- `PerformanceTests` antes y después: elegir fichero es camino caliente (`CanStartFile` se pregunta
  por cada candidato). No debe empeorar.

## Riesgos

- **Cuelgues por despertar bajo candado.** Se evitan con la misma regla de `PauseGate` y se detectan
  con `StressTests`.
- **Que `CanStartFile` sea más caro que el `CanWork` actual.** Tiene que quedarse en una lectura
  `volatile` de un estado precalculado, sin candado, porque se llama dentro de `CopyEngine.Sync` por
  cada fichero candidato (ver `docs/rendimiento.md`).

---

## Otros puntos flacos vistos (no son parte de este plan)

Anotados al hacer el explorador del celular. Hay que estudiarlos antes de decidir si se arreglan.

1. **Un dato de la foto cruza cinco capas a mano.** Pasa por `Target`, `TargetSnapshot`,
   `CopyEngine.Snapshot`, `TargetView` en el Host, `SnapshotBuilder` y `api.ts`. `IsPausing` ocupó
   seis ficheros por un booleano. Separar la foto del motor de la vista del Host está bien, porque el
   motor no expone su estado interno. Lo caro es copiar campo a campo. Opciones:
   - agrupar en `TargetSnapshot` sub-records por tema (pausa, progreso, espacio) que el Host pase tal cual;
   - generar `TargetView` desde la foto.
2. **`ITargetBrowser` nació con un solo caso delante** (un disco remoto que siempre contesta). El
   celular trajo el «ocupado» y se resolvió con un método por defecto (`Browse`) sin romper a nadie.
   Antes del siguiente driver (MTP en macOS/Linux, agente remoto R4) conviene revisar el contrato
   entero:
   - cancelación (`CancellationToken`);
   - plazos;
   - operaciones en lote;
   - borrar una carpeta de una vez en vez de fichero a fichero (hoy `ExplorerService.DeleteWith` borra
     uno a uno, caro en MTP).
3. **La cola de acciones del explorador vive en el Host** (`DeleteService.EditAsync`). Cualquier otro
   cliente del motor (TUI, otra UI .NET) que explore un celular tendría que rehacerla. Habría que ver
   si «encolar y enseñar lo pendiente» es del motor (`ExplorerService`) o del cliente.
