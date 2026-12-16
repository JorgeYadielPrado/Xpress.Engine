# Xpress Engine

**Motor de copia multi-destino para .NET**, multiplataforma (Windows, macOS y Linux).

Copia de un origen a muchos destinos a la vez, sin cuellos de botella: lee cada fichero una sola vez
y lo reparte a todos. Su objetivo es que cualquiera pueda crear un copiador escribiendo solo la
interfaz. El motor no tiene interfaz ni sabe qué es un dispositivo: recibe
rutas (o drivers), copia y publica eventos y fotos del estado.

El código está en [`src/Xpress.Engine.Copy`](src/Xpress.Engine.Copy): solo BCL, sin dependencias.

## Ejemplo mínimo

```csharp
using Xpress.Engine.Copy;

await using var engine = CopyEngine.Create();
var job = engine.Copy(@"D:\Series\The Show", to: [@"E:\", @"G:\"]);
var result = await job.Completion;   // copiados, omitidos, fallidos, cancelados
```

No hace falta configurar nada: todo tiene un valor por defecto pensado para PCs modestos.

## Un ejemplo más completo

```csharp
var engine = CopyEngine.Create(new EngineOptions { Memory = new() { SharedRam = 768.MB() } });

var disco = engine.AddTarget(@"E:\");                                                // lectura compartida
var usb   = engine.AddTarget(@"G:\", new TargetConfig { Read = Read.Isolated() });  // lectura propia
usb.Alias = "Ana";                                                                   // la UI enseña «ANA»

// Copy y job.Add encolan y vuelven al instante: recorrer carpetas y copiar va en segundo plano.
var job = engine.Copy([@"D:\Series\The Show", @"F:\Pelis\Estreno.mkv"], [disco, usb],
    new CopyOptions { Structure = Structure.KeepFolder });

usb.Pause(); usb.Resume();            // pausa por destino: los demás siguen
disco.Priority = 10;                  // este destino primero
job.Add(@"D:\Pelis\Otra.mkv");        // añadir a una copia en marcha
job.CancelFile(transferId);           // cancelar un solo fichero

await foreach (var e in engine.Events)   // FileStarted, FileCompleted, FileFailed, JobFinished…
{
}
var foto = engine.GetSnapshot();         // destinos, lectores, velocidad, ETA: para pintar la UI
```

## Conceptos

| Pieza | Qué es |
|---|---|
| `CopyEngine` | La fachada. Se crea con `CopyEngine.Create(options, services)` y se cierra con `await using` |
| `Target` | Un destino: una ruta raíz o un `ITargetDriver`. Se pausa, se prioriza, se cancela y tiene su alias |
| `CopyJob` | Una tirada: lo que se pidió copiar a unos destinos. Tiene su `Completion` y admite `Add` en marcha |
| Transferencia | Un fichero hacia un destino, con su `Id`. Es lo que se reintenta, se cancela o se cuenta |
| Lector | Uno por volumen de origen, temporal: aparece al llegar trabajo de ese disco y se va al acabarlo |
| `ITargetDriver` | Cómo se escribe en un destino. El de serie es el sistema de ficheros; otro puede ser un teléfono |
| Eventos y foto | `engine.Events` cuenta lo que pasa; `engine.GetSnapshot()` da el estado de todo en un momento |

## Cómo copia

- **Lectura compartida.** El lector de cada disco de origen lee un fichero una vez y reparte cada
  trozo, sin copiar bytes, a todos los destinos compartidos. Nunca hay dos lecturas a la vez del
  mismo volumen: el disco de origen no salta de un sitio a otro.
- **Lectura aislada.** Un destino aislado (memorias USB, teléfonos) lee el origen por su cuenta, con
  su propio lector y escritor y su propio trozo (`Read.Isolated(chunk)`). Así uno lento nunca frena
  a los demás.
- **Ficheros pequeños directos.** Los de 1 MB o menos no pasan por el lector: cada disco
  compartido los copia él mismo, enteros y en orden (`SmallFileCopy.Direct`, por defecto). Así no
  ocupan RAM ni esperan turno, y va rápido también en discos mecánicos. Con `SmallFileCopy.Shared`
  van por el lector como los grandes.
- **Seguridad.** Todo se escribe en un `.xpart` y se renombra solo cuando está completo y
  verificado: un fichero con su nombre final siempre está entero. Ante la duda, se copia el fichero
  entero.
- **Errores.** Un error de un fichero se reintenta entero (2 veces, tras 1 s y 3 s) o acaba en
  `FileFailed`; nunca tumba el motor ni a los demás destinos. Disco lleno o fichero demasiado grande
  fallan al momento. Si el origen cambia mientras se copia, se copia otra vez.
- **Omitir.** Se salta lo que ya está en el destino con el mismo tamaño y fecha (±100 s).
- **«No caben».** Lo que no cabe en un destino va, en orden, a su lista «No caben» (sin saltarse
  capítulos de una serie) y se vuelve a encolar solo cuando hay sitio.
- **Desconectar es una pausa.** Un destino que se desconecta a mitad conserva su sesión, no gasta
  reintentos y continúa al volver, aunque vuelva por otra ruta. Se reconoce por una marca de sesión
  oculta (`.xpress-session`) o por su identidad (`DeviceIdentity`) con ficheros ya copiados. Ante la
  duda no se reengancha y se avisa. El motor nunca crea la raíz de un destino: si no existe, el
  dispositivo no está.
- **Memoria acotada.** Un tope por destino compartido y otro por aislado, un techo total y una
  reserva de RAM libre para el sistema. Hay tres niveles: `Basic`, `Balanced` y `Advanced`.
- **Pausar** un destino lo para en el mismo byte y sigue desde ahí (`PauseAt.Now`), o termina el
  fichero en curso y no empieza otro (`PauseAt.NextFile`). `TargetConfig.Pause` elige cuál usa por
  defecto: en un teléfono por MTP, terminar el fichero lo deja libre para otros programas.
- **Borrar sin pisarse con la copia.** Borrar desde el explorador pausa por dentro la escritura de ese
  destino, borra y la deja seguir sola; un borrado lento nunca frena las copias a otros destinos.
- **Contadores que dicen la verdad.** Los ficheros, bytes y % de un destino son lo que hay en el
  dispositivo: borrar descuenta y volver a copiar la misma ruta cuenta una sola vez. La velocidad
  media y la ETA no cuentan las pausas.

## Qué más sabe hacer

- **Modos de tirada** (`CopyOptions.Mode`): `Copy`; `Differences`, que borra del destino lo que
  sobra; `Mirror`, que deja el destino igual que el origen; y `Sync`, como `Mirror` pero moviendo
  en vez de recopiar lo que solo cambió de sitio. `PlanRemoval` y `PlanSync` enseñan antes qué
  harían.
- **Mover** (`CopyOptions.Move`): el origen se borra o va a la papelera solo cuando todos sus
  destinos lo tienen completo y verificado.
- **Estructura** (`Structure`): dónde queda lo tirado en cada destino: conservar la carpeta, solo
  los ficheros, una carpeta propia, dentro de una carpeta… Se puede elegir una por destino.
- **Clonar** un destino en otros (`engine.Clone`).
- **Diario** (`GetJournal` y `Restore`): una copia a medias se guarda y se retoma donde quedó.
- **Historial del día:** cada copia y cada borrado, para estadísticas y cobros.
- **Lectores bajo control** (`engine.Readers[volumen]`): pausar un lector, cambiarlo a otro disco con
  los mismos ficheros (`SwitchTo`) o añadirle un disco que le ayude a leer (`AddHelper`).
- **Explorador del destino** (`target.Explorer`): mirar, buscar, vigilar, renombrar y borrar en el
  dispositivo, con el estado de cada fichero para el motor. Lo borrado o copiado desde fuera (otro
  programa) deja de contar o se anota solo.
- **Destinos que no son carpetas** (`ITargetDriver`): su raíz puede ser una dirección, como
  `mtp://serie/almacén/` para un teléfono; `Xpress.Engine.Devices` trae el driver MTP de Windows.
- **Lista de trabajo** (`target.WorkList`): lo que copia, espera, falló o no cabe; cancelar, quitar,
  copiar primero o reintentar.
- **Seguir una tirada** (`job.GetProgress()` y `job.ReadEventsAsync()`): sus ficheros y bytes por
  estado con su %, y sus eventos desde que se creó, sin tener que suscribirse antes de copiar.
- **Frases accesibles** (`engine.Describe(evento)`): cada evento contado en una frase en el idioma
  del motor («foto.jpg copiado a ANA»), lista para un registro, una notificación o un lector de
  pantalla.

## Configuración y valores por defecto

Todo es opcional. Lo más usado:

| Ajuste | Por defecto | Para qué |
|---|---|---|
| `TargetConfig.Read` | `Read.Shared()` | `Read.Isolated()` para que el destino lea por su cuenta |
| `TargetConfig.WriteMode` | `Buffered` | Escritura con la caché del sistema |
| `TargetConfig.Verify` | `Size` | Qué se comprueba antes de renombrar el `.xpart` |
| `TargetConfig.SmallFiles` | `Direct` | Cómo se copian los pequeños (solo discos compartidos) |
| `TargetConfig.SmallFileLimit` | 1 MB | Hasta qué tamaño un fichero es pequeño |
| `TargetConfig.AutoRequeueNoRoom` | `true` | Volver a encolar «No caben» cuando hay sitio |
| `TargetConfig.Pause` | `PauseAt.Now` | Pausar en el momento o al terminar el fichero en curso |
| `EngineOptions.SharedChunk` | 7 MB | Tamaño de trozo de la lectura compartida |
| `EngineOptions.Memory.Mode` | `Bounded` | Cuánto se adelanta el lector a los escritores |
| `EngineOptions.Memory.KeepFreeRam` | 1 GB | RAM que siempre queda libre para el sistema |
| `CopyOptions.Retries` | 2 | Reintentos de un fichero, tras 1 s y 3 s |
| `CopyOptions.SkipIdentical` | `true` | Omitir lo que ya está igual (±100 s) |

La tabla completa, con el porqué de cada valor, está en
[`docs/diseno-engine.html`](docs/diseno-engine.html).

## Se enchufa por interfaces

Lo que cambia de un cliente a otro se pasa en `EngineServices`, sin tocar el motor:

- `ITargetDriver`: escribir en algo que no es una carpeta (por ejemplo, un teléfono).
- `IJournalStore` e `IHistorySink`: dónde se guardan el diario y el historial.
- `IRecycleBin`: la papelera para mover (`Xpress.Engine.Platform` trae la de cada sistema).
- `IPriorityStrategy`, `IFileFilter`, `IVolumeResolver`, `IDeviceProbe` e `IClock`.

## Principios

1. **El motor no sabe qué es un dispositivo.** Nada de letras de unidad, USB ni tipos de disco:
   detectar, expulsar y formatear son cosas del cliente.
2. **El motor no decide en silencio.** Hace exactamente lo configurado; si una configuración es
   imposible, falla al añadirla con un error claro.
3. **Potente pero fácil por defecto.** `CopyEngine.Create()` y `engine.Copy(origen, to: [...])`
   funcionan sin configurar nada.
4. **La seguridad manda,** salvo donde una regla cuesta rendimiento: entonces se vuelve un ajuste.
5. **Sin interfaz dentro del motor:** ni ventanas, ni sonidos, ni estáticos globales. Solo eventos
   y fotos.

Las reglas que nunca se rompen (nunca dos transferencias al mismo fichero, nada de `.xpart` al
terminar, la RAM vuelve a 0, todo trabajo termina…) las vigilan los tests de estrés. Están en
[`CLAUDE.md`](CLAUDE.md).

## Alrededor del motor

El motor no hace estas cosas por principio, pero todo cliente las necesita. Por eso van aparte:

| Proyecto | Qué es |
|---|---|
| [`Xpress.Engine.Devices`](src/Xpress.Engine.Devices) | Detectar dispositivos (tipo, bus, identidad) en cada sistema y engancharlos como destinos |
| [`Xpress.Engine.Platform`](src/Xpress.Engine.Platform) | Lo propio de cada sistema, como la papelera |
| [`Xpress.Engine.Host`](src/Xpress.Engine.Host) | El motor por HTTP y pipe para interfaces que no son .NET |
| [`Xpress.Engine.Server`](src/Xpress.Engine.Server) | El ejecutable `xpress-engine-server` sobre el Host |
| [`samples/Xpress.Engine.Desktop`](samples/Xpress.Engine.Desktop) | Xpress Engine Demo, una app de escritorio (Tauri + React) para probar el motor en copias reales |

La app se instala desde la acción **Build** de GitHub: cada subida a `main` genera los
instaladores de Windows, macOS y Linux en **Artifacts**.

### Requisitos de la app

| | Qué hace falta |
|---|---|
| **Todos** | **.NET 11 Runtime** y **ASP.NET Core Runtime 11** instalados: el servidor del motor va sin el runtime dentro. Sin ellos la ventana abre, pero el motor no arranca |
| **Windows** | 10 u 11 de 64 bits, con WebView2 (ya viene). `.exe` o `.msi`. Los celulares por MTP solo funcionan aquí |
| **macOS** | Apple Silicon o Intel (`.dmg`). La app no está firmada: la primera vez, clic derecho › Abrir |
| **Linux** | x64 con WebKitGTK 4.1 (Ubuntu 22.04 o posterior): `.deb`, `.rpm` o AppImage |
| **Memoria** | Unos 4 GB de RAM bastan con el nivel Básico |

## Compilar y probar

Hace falta .NET 11 (y Node y Rust solo para la app).

```bash
dotnet build Xpress.Engine.slnx
```

```bash
dotnet test tests/Xpress.Engine.Copy.Tests
```

Los tests copian de verdad en carpetas temporales y comprueban el resultado byte a byte. Cualquier
cambio en el motor pasa la batería completa varias veces seguidas antes de darse por bueno.

## Documentación

- [`docs/README.md`](docs/README.md): índice de toda la documentación y glosario español ↔ código.
- [`api/`](api): la API pública de cada librería, un miembro por línea.
- [`docs/arquitectura.md`](docs/arquitectura.md): conceptos, flujo de una copia y por dónde empezar a leer el código.
- [`docs/diseno-engine.html`](docs/diseno-engine.html): el diseño completo, los valores por defecto y las fases.
- [`docs/rendimiento.md`](docs/rendimiento.md): lo medido y por qué el motor es como es.
- [`docs/site`](docs/site/index.html): la guía del motor y de la app, en español e inglés.

## Licencia

Apache License 2.0: ver [`LICENSE`](LICENSE) y [`NOTICE`](NOTICE). Se puede usar, modificar y
distribuir, también en productos cerrados y comerciales, conservando el aviso de copyright y la
licencia.
