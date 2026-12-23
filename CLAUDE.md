# Xpress Engine: reglas para agentes

Solución `Xpress.Engine`: los motores de Xpress Suite, limpios y multiplataforma. Hoy tiene el de
copia (`src/Xpress.Engine.Copy`); después vendrá el del Converter (`Xpress.Engine.Convert`).
Alrededor, lo que todo cliente necesita y el engine no hace por principio: dispositivos
(`Xpress.Engine.Devices`) y el puente HTTP/pipe para interfaces no .NET (`Xpress.Engine.Host`,
con su ejecutable `xpress-engine-server`). Las muestras (`samples/Xpress.Engine.Desktop`) son una
interfaz que podrá servir a los dos motores.

## Motor de copia (`Xpress.Engine.Copy`)

> **Reconstrucción en curso (desde el 20-12-2026).** `Xpress.Engine.Copy` está **congelado**: solo
> arreglos graves, y cada uno añade su escenario al arnés de `tests/Xpress.Engine.Copy.Next.Tests/Oracle`
> para que el motor nuevo lo herede. Lo nuevo se hace en `src/Xpress.Engine.Copy.Next` siguiendo
> `docs/refactor-engine-copy/plan-motor-nuevo.md`; no se copia código del motor viejo. Sus reglas de
> diseño las vigila `ArchitectureTests`.

Motor de copia multi-destino, extraído del Copier de Xpress Suite. Su objetivo: que cualquiera
pueda crear un copiador escribiendo solo su interfaz, con la potencia de Xpress y sin cuellos
de botella.

- Diseño completo: `docs/diseno-engine.html`.
- Estudio del motor original: `docs/historia/estudio-copier.html`.
- Plan aprobado: `docs/historia/plan-engine.md`.

Léelos antes de cambiar el comportamiento del engine.

Toda comunicación con el usuario es en español. Los nombres de código van en inglés; los
comentarios, en español.

**Textos e idioma (sin excepciones):** todo texto que pueda ver un usuario (excepciones, razones,
notas del registro, errores HTTP, informes, consola) sale de los recursos por su clave o código, en
el motor y en todas sus librerías: `Texts` + `MessageCode`/`ReasonCode` en el motor,
`DeviceTexts` en Devices, `HostTexts` en Host y Server (idioma del ajuste `Language`,
`ServerCulture`). Nunca un literal, tampoco en español «porque la app es en español». Cada texto
nuevo va en `Strings.resx` (inglés) y `Strings.es.resx` con los mismos marcadores. Solo el volcado
de diagnóstico para desarrolladores (`DebugState`, `ToString`, nombres de hilo) va en inglés fijo.
Lo vigila `tests/Xpress.Engine.Host.Tests/LocalizationTests.cs` sobre todo `src/`.
Todo error HTTP lleva además un código fijo (`{ error, code }`, `HostError`: la clave del texto o el
código del engine); la interfaz decide por `code`, nunca buscando palabras en `error`.

## Estructura

| Carpeta | Qué es |
|---|---|
| `src/Xpress.Engine.Copy` | El engine (`net10.0` y `net11.0`), sin dependencias externas: solo BCL. Su `AGENTS.md` es la guía para quien lo usa (va en el paquete) |
| `src/Xpress.Engine.Copy.Next` | **El motor nuevo en construcción** (`docs/refactor-engine-copy/plan-motor-nuevo.md`): coordinador único, features en `Features/<X>/` que reaccionan a hechos; lo de cada sistema, solo en `Platforms/<Sistema>/`. En la raíz solo están la entrada (`CopyEngine`) y quien la monta (`Composition`); lo que usa la app, en `Api/`, y quien atiende lo que pide, en `Requests/`. En el corte (F13) sustituye a `Xpress.Engine.Copy` |
| `src/Xpress.Engine.Explorer` | **En construcción** (`docs/refactor-engine-copy/plan-explorador.md`): explorador de archivos sin interfaz, con varios paneles; copia con el motor nuevo, solo por su API. El motor no sabe que existe |
| `src/Xpress.Engine.Observer` | **En construcción**: avisa de lo que cambia en unas carpetas o en un disco entero, lo haga quien lo haga. No conoce ni el motor ni el explorador; solo la BCL |
| `src/Xpress.Engine.Devices` | Dispositivos para cualquier app .NET: detección (tipo, bus, identidad) por sistema detrás de `IDeviceProvider`, el auto-enganche `DeviceAttacher` y los celulares por MTP (Windows) con su driver `MtpTargetDriver` |
| `src/Xpress.Engine.Platform` | Lo de cada sistema que el núcleo no lleva: la papelera (`RecycleBin.Default`) para mover y el pipe de la shell (`CopyPipe`) |
| `src/Xpress.Engine.Host` | Librería ASP.NET para UIs no .NET: endpoints (`app.MapXpressEngine()`), DTO, ajustes, «Hoy», sesiones guardadas y pipe (`services.AddXpressEngine()`); lo público son solo sus puntos de entrada, el resto es interno. Su contrato HTTP: `docs/site/openapi.json` (`OpenApiTests`) |
| `src/Xpress.Engine.Server` | Ejecutable fino `xpress-engine-server` sobre el Host: puerto, proceso padre, pipe y modo demo |
| `src/Xpress.Engine.Server.Next` | **En construcción** (`docs/refactor-engine-copy/api-nueva.md`): la API HTTP nueva, sobre el motor nuevo. Un módulo por parte grande (hoy `Modules/Copy/`) y, dentro, vertical: una carpeta por función en `Features/` y un fichero por ruta, que resuelve lo suyo; ninguna función usa otra, ni un módulo a otro, y `Shared/` no sabe de ninguno (`ServerArchitectureTests`). En el corte sustituye a `Server` y a `Host` |
| `tests/Xpress.Engine.Copy.Tests` | Tests de integración, xunit v3, con carpetas temporales reales; `Recipes/` son los casos típicos de una app (documentación que compila) |
| `tests/Xpress.Engine.Copy.Next.Tests` | Núcleo, arquitectura, puerta de rendimiento y el arnés diferencial (`Oracle/`): cada escenario corre en el motor viejo y en el nuevo; inventario en `docs/refactor-engine-copy/oraculo.md` |
| `tests/Xpress.Engine.Explorer.Tests` | El explorador, con el del motor viejo como oráculo |
| `tests/Xpress.Engine.Observer.Tests` | El observador, en carpetas temporales de verdad |
| `tests/Xpress.Engine.Server.Next.Tests` | La API nueva por HTTP, copiando ficheros de verdad, y su contrato (`openapi.json`) |
| `tests/Xpress.Engine.Devices.Tests` | Auto-enganche y vigilancia con un proveedor falso (sin discos reales) |
| `tests/Xpress.Engine.Platform.Tests` | La papelera de Linux en carpetas temporales y el pipe de la shell |
| `tests/Xpress.Engine.Host.Tests` | El host en Kestrel con ajustes temporales y dispositivos falsos |
| `samples/Xpress.Engine.Desktop` | Solo la UI de Tauri; arranca `xpress-engine-server` |
| `samples/Xpress.Engine.Quickstart` | App de consola mínima: copiar a varios destinos con barra de progreso |
| `docs/` | Diseño, rendimiento y planes; índice y glosario en `docs/README.md`; lo histórico en `docs/historia/` |
| `api/` | La API pública de cada librería, un miembro por línea (`PublicApiTests`) |

Dentro del engine, una carpeta por área (mapa completo en `docs/arquitectura.md`):
- `CopyEngine.cs` en la raíz es la fachada; cada área tiene su parcial `<Área>/CopyEngine.<Área>.cs`.
- Los servicios con estado propio (`MemoryManager`, `ReconnectMonitor`, `ExplorerService`,
  `TelemetryService`…) reciben sus dependencias por constructor e interfaces, nunca el engine entero.
- Las piezas enchufables están en `Abstractions/` y se pasan con `EngineServices`.
- Namespaces: lo público en `Xpress.Engine.Copy`, lo interno en `Xpress.Engine.Copy.Internal`,
  sea cual sea la carpeta.

## Principios (no negociables)

1. **El engine no sabe qué es un dispositivo.** Nada de WMI, letras de unidad, USB, teléfonos ni
   tipos de disco. Recibe rutas (o drivers) y copia. Detectar, expulsar y formatear son features
   del cliente.
2. **El engine no decide cómo tratar un destino.** Lectura compartida o aislada, modo de
   escritura, verificación y RAM se configuran en `TargetConfig` y `EngineOptions`.
   El engine ejecuta exactamente lo configurado. No mide, no deduce y no cambia nada en silencio.
   Si una configuración es imposible, lanza un error claro al añadirla.
3. **Potente pero fácil por defecto.** Todo tiene un valor por defecto fijo, documentado y
   pensado para PCs modestos. `CopyEngine.Create()` y
   `engine.Copy(origen, to: [destinos])` deben funcionar sin configurar nada. Al añadir un
   ajuste: siempre con valor por defecto, y se actualiza la tabla de "Valores por defecto" de
   `docs/diseno-engine.html`.
4. **La seguridad manda.** Ante cualquier duda, se copia el fichero entero.
   - Se escribe en `.xpart` y se renombra solo cuando está completo y verificado.
   - Un fichero con su nombre final siempre está completo.
   - Excepción configurable: los pequeños en `SmallFileCopy.Direct` (por defecto) no se aseguran en
     el disco uno a uno, como en la suite; con `Shared`, sí. El rendimiento manda: una regla que lo
     frena se convierte en un ajuste, no se impone.
5. **Un solo lector por volumen de origen, y temporal.** El engine lo crea al llegar el primer
   fichero de ese volumen y lo quita al quedarse sin trabajo; no es un dispositivo ni se registra.
   Todas las lecturas compartidas de ese volumen pasan por su lector
   compartido. Ningún escritor compartido lee el origen por su cuenta, salvo los ficheros pequeños
   con `SmallFileCopy.Direct` (por defecto): cada disco compartido copia él mismo los suyos, como
   la suite. Los teléfonos y las memorias aisladas tienen su propio lector y escritor por diseño, y
   nunca usan la copia directa.
6. **Tamaño de trozo.** En modo compartido lo fija `EngineOptions.SharedChunk`, uno para todos los destinos.
   Solo un destino aislado tiene el suyo (`Read.Isolated(chunk)`).
7. **Sin UI dentro del engine.** Ni toasts, ni sonidos, ni ViewModels, ni `Dispatcher`, ni
   estáticos globales ni service locator. El engine solo publica eventos y snapshots.
8. **SOLID es inviolable.** Cada regla tiene un solo dueño: si pide entrar en una segunda pieza, se para y se le
   busca dueño, no se copia. Un hecho se avisa de una sola forma. Lo que una pieza necesita entra por su
   constructor. Se decide antes de escribir y se repasa fichero a fichero antes de enseñarlo; que las pruebas
   pasen no basta. Lo que se pueda vigilar, a `ArchitectureTests`.
9. **Una feature nueva no toca todo el motor.** Lo suyo va en su carpeta, más el contrato, los textos y su línea en
   `Composition`. En otra feature solo se admite que reaccione a un aviso con su propia lógica. Si hay que meter
   en ella lógica de la nueva, el diseño está mal: se para y se consulta con el usuario antes de seguir.

10. **El motor nunca te deja tirado.** Se usa para copiar durante horas sin nadie delante: nunca se cae, nunca se bloquea,
   nunca queda a medias y se recupera de cualquier error, también de uno que nadie previó. Un error falla solo lo suyo; un disco
   colgado no afecta a los demás; toda tirada termina y dice qué no se copió y por qué. En un trabajador, atrapar solo los errores
   de disco no vale: quien pregunta siempre recibe respuesta, y lo inesperado se anota además (`NeverFallsScenarios`).

## Invariantes que nunca se rompen (los comprueba `StressTests`)

- Nunca hay dos transferencias activas hacia el mismo fichero de destino.
- Un volumen de origen nunca tiene dos lectores vivos ni más lecturas compartidas a la vez de las que se
  pidieron: una, si no se pidió más (las copias directas de pequeños van aparte, una por destino).
- `Copy` y `job.Add` nunca bloquean: encolan y vuelven.
- Lectores y escritores aislados desaparecen al quedarse sin trabajo.
- Un destino pausado nunca frena a los demás.
- Todo trabajo termina (`Completion`), también si se cierra el engine a mitad.
- El engine nunca se queda esperando a la E/S sin plazo (`IoGuard`, `EngineOptions.StallTimeout`):
  abrir, leer, escribir, volcar, sellar, renombrar, la marca y el libre. Lo que no responde se abandona
  y el intento se reintenta solo; mejor fallar un intento que atascarse. Las esperas legítimas (RAM,
  pausa, turno) no tienen plazo. Un intento nuevo nunca escribe en el parcial de uno abandonado.
- Al terminar no queda ningún `.xpart`, la RAM vuelve a 0 y no quedan transferencias activas.
- Todo fichero con su nombre final es idéntico al origen.
- Un destino desconectado nunca gasta reintentos ni pierde su sesión; nunca se reengancha a un
  dispositivo sin certeza (marca de sesión, o identidad con todas las claves comunes iguales más
  ficheros ya completados presentes). Ante la duda, no se reengancha y se avisa.
- El engine nunca crea la raíz de un destino: si no existe, el dispositivo no está.
- Un origen movido solo se borra cuando todos sus destinos lo tienen completo y verificado y nadie
  más lo va a leer; ante la duda, se queda.
- **Los contadores de un destino dicen lo que hay en el dispositivo** (ficheros, bytes, %): lo
  entregado en la sesión que sigue allí más lo pendiente. Si algo entregado se borra (desde la app o
  desde fuera), deja de contar; si vuelve a copiarse, cuenta otra vez, pero **una ruta nunca se cobra
  dos veces en la sesión** (vuelve como recopia). Los contadores cuadran con el disco sea cual sea el
  orden en que lleguen el borrado y la copia. La velocidad media es de sesión: el tiempo en pausa o
  sin trabajo no cuenta, pero tampoco la reinicia.
- El núcleo no lleva código de una sola plataforma (P/Invoke, APIs de Windows): eso va a
  `Xpress.Engine.Copy.Windows`.

Cualquier cambio en el engine pasa la batería completa varias veces seguidas antes de darse por
bueno.

## Reglas de código

- **Buffers:** se fija el contador de referencias de un bloque **antes** de publicarlo
  (`Block.SetReferences`). Todo bloque alquilado se libera exactamente una vez por destino.
  Cualquier camino de error o cancelación debe vaciar los canales y liberar.
- **Candados:** nunca se cancela un token (`Cancel()`), se libera un semáforo (`Release()`) ni
  se completa una tarea sin `RunContinuationsAsynchronously` **con un candado cogido**. Quien
  espera puede continuar en ese mismo hilo; si necesita otro candado, los dos hilos se bloquean
  (ya pasó: cuelgues intermitentes en `StressTests`). Se decide bajo el candado y se dispara
  fuera de él, como en `TargetPause`, `CopyEngine.Kick` y `CopyEngine.CancelAll`. Orden de
  candados: uno propio puede coger el del núcleo dentro, nunca al revés; con el del núcleo cogido
  solo se cogen candados hoja (explorador, índice, pool).
- **Esperas:** pausa con `TargetPause` y esperas con `CancellationToken`; nada de sondeo con
  `Task.Delay` en los bucles de copia. Única excepción: la reserva de RAM libre del sistema
  (`KeepFreeRam`).
- **Asincronía:** nada de `async void`, ni `.Result` / `.Wait()`, ni `Task.Run` envolviendo
  código que ya es asíncrono. Toda tarea lanzada se espera en algún sitio.
- **Errores:** ningún `catch` vacío. Un error de un fichero se convierte en reintento
  (`FileRetrying`) o en fallo (`FileFailed`). Nunca tumba el engine ni a los demás destinos.
- **Estado compartido:** las colas y los estados de transferencia se tocan solo bajo
  `CopyEngine.Sync` (el candado de `EngineState`), y los contadores de bytes con `Interlocked`.
- **Identidad:** una transferencia se identifica por su `Id`, nunca por un hash de la ruta.
- **API pública:** está escrita en `api/<Ensamblado>.txt` y la vigila `PublicApiTests` (Host.Tests):
  si cambia, el test reescribe el fichero y falla; se revisa el diff y se vuelve a pasar. Todo
  miembro público lleva su `///` (CS1591 es error en Copy, Devices y Platform). Cualquier cambio a
  la API pública actualiza el "Ejemplo mínimo" de `docs/diseno-engine.html` si le afecta.
- **IntelliSense bilingüe:** los `///` van en español y salen en el paquete como `es/<Ensamblado>.xml`;
  el neutro es la traducción inglesa de `docs/xmldoc/en/<Ensamblado>.xml`, mantenida a mano como el
  `Strings.resx` inglés. Todo `///` público nuevo o cambiado lleva su entrada inglesa (mismo id y
  mismas partes); lo vigila `XmlDocTests` (Host.Tests), que lista lo que falta con su texto español.
- **Reglas que vigila el compilador:** `src/Xpress.Engine.Copy/BannedSymbols.txt` prohíbe en el
  motor `.Wait()`, `.Result`, `GetResult()`, `Thread.Sleep` y leer la hora sin `IClock`. Un uso
  legítimo va con `#pragma warning disable RS0030` y su porqué.
- **Escala:** nada bajo `CopyEngine.Sync` crece con el cuadrado de lo que hay en cola. Elegir
  un fichero, la lista de trabajo y la foto se piden cada poco con decenas de miles en cola: un
  recorrido por cada fichero dentro de otro recorrido congela la copia y la UI. Las colas van
  agrupadas por origen (`TransferQueue`); `ListScaleTests` lo vigila (ver `docs/rendimiento.md`).
- **Rendimiento:** antes de declarar una mejora de rendimiento, se mide con un test
  (`PerformanceTests`, `ListScaleTests`) o en la app con una copia real. No se acepta "debería ser
  más rápido".

## Fases

E1 (núcleo) es la fase actual. Quedan para fases posteriores, así que **no se implementan
sin pedirlo**:
- la política de deuda del destino lento (`SlowTargetPolicy.Debt`);
- la reanudación por puntos de control (`Resume.Checkpoint`);
- la escritura sin caché (`Unbuffered`, en un paquete `Xpress.Engine.Copy.Windows`);
- la verificación por hash;
- más allá de copiar al celular por MTP (M2, hecho): su explorador, leer de él y MTP en macOS o Linux
  (`docs/diseno-moviles.md`, M3 en adelante).

## Verificar antes de dar algo por terminado

```bash
dotnet build Xpress.Engine.slnx
```

```bash
dotnet test tests/Xpress.Engine.Copy.Tests
```

```bash
dotnet test tests/Xpress.Engine.Copy.Tests -p:TestTfm=net10.0
```

```bash
dotnet test tests/Xpress.Engine.Devices.Tests && dotnet test tests/Xpress.Engine.Host.Tests && dotnet test tests/Xpress.Engine.Platform.Tests
```

- Los tests usan carpetas temporales reales y comprueban el contenido byte a byte.
- Todo comportamiento nuevo lleva su test: copia, cancelación, pausa, errores, valores por
  defecto.
- Un test que falla no se borra ni se salta para que pase.

## Commits

- Formato: `feat|fix|refactor|test|docs(scope): descripción en español` (máx. 72 caracteres),
  línea en blanco y una lista de puntos con guion.
- Scopes: `engine`, `tests`, `docs`.
- Commit o push solo cuando el usuario lo pida.
