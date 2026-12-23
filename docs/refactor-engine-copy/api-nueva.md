# La API nueva de `Server`

Del 23-12-2026. No hereda la de `Host`. Se escribe en `src/Xpress.Engine.Server.Next` y en el corte toma el nombre de `Server`.

**Hecho**, en `Modules/Copy/Features/`: `Copies`, `Targets`, `Work`, `NoRoom`, `Pause`, `Readers`, `Live`, `Settings`, `Sessions`, `History`, `Health`, `Devices`, `Explorer`, `Operations`, `Removals`, `Tools`, `Favorites`, `Recent` y `Shares`. El contrato está escrito en
`src/Xpress.Engine.Server.Next/openapi.json`. Lo demás de abajo es la propuesta.

## Qué cambia respecto a la de hoy

| Hoy | Nueva |
|---|---|
| La app pregunta la foto cada 500 ms, y otras pantallas cada 1 a 5 s, aunque no pase nada | El servidor avisa: un solo canal abierto con la foto y los hechos |
| Cinco rutas para cambiar un dispositivo (`kind`, `alias`, `visible`…) | Una: `PATCH /devices/{id}` con lo que cambia |
| Una ruta con la acción por dentro (`/targets/{id}/{action}`) | Una ruta por acción, cada una con su contrato |
| Ajustes: un solo objeto con más de 40 campos | Un grupo por tema |
| Borrar o quitar: cada pantalla sigue lo suyo a su manera | Todo lo largo es una **operación** que se sigue y se cancela igual |
| El explorador cuelga de un destino | Va por ruta: vale también para el origen y para varios paneles |

## Las reglas

1. **Una carpeta por función, un fichero por ruta.** En ese fichero están su ruta, su petición, su respuesta, su validación y su lógica.
2. **Una función no llama a otra.** Lo que necesitan varias tiene un dueño en `Shared/`, y se le pregunta.
3. **La API no decide nada de la copia:** traduce, pide al motor o al explorador y contesta.
4. **Contrato:** todo bajo `/v1`, y lo de copiar bajo `/v1/copy`: el prefijo sale de la carpeta del módulo. Tipos con nombre, nunca objetos anónimos ni los del motor (salvo sus listas de opciones, como `mirror` o `sync`). `openapi.json` sale del código,
   y una prueba falla si cambia sin querer. De él se generan los tipos de la app.
5. **Una sola respuesta para todo**, el `Result`: `{ ok: true, data }`, o `{ ok: true }` si no hay nada que dar, o
   `{ ok: false, error: { code, message } }`. La app mira `ok` y decide por `code`; `message` es el texto traducido.
   Si es un dato de la petición, `error.fields` dice cuál y qué le pasa: `{ "paths": "Falta." }`.
   200 si va bien; 400 petición mal hecha, 404 no existe, 409 ahora no se puede, 500 algo que nadie previó, 503 el dispositivo no está o no contesta.
   La única excepción es el canal `/live`: sus avisos van sin envolver.
6. **Lo que tarda no hace esperar:** contesta con su id, y se sigue por el canal.
7. **Fechas en UTC, tamaños en bytes, tiempos en milisegundos.** El formato lo pone la app.

## Las rutas

Las de abajo van sin su prefijo: `POST /copies` es `POST /v1/copy/copies`.

### Seguir lo que pasa

| Ruta | Qué hace |
|---|---|
| `GET /live` | El canal (Server-Sent Events): primero la foto entera; después, solo si algo cambia, la foto nueva y lo que pasó. Como mucho un aviso cada 400 ms |
| `GET /snapshot` | La foto una vez, para quien no quiera el canal |
| `GET /history/{día}` | El resumen de un día («Hoy») |
| `GET /health` | Si está vivo y sano |

Si el canal se corta, al volver se manda una foto nueva: la pantalla queda bien sin recuperar nada.

### Copiar

| Ruta | Qué hace |
|---|---|
| `POST /copies` | Tirar rutas a unos destinos: copiar, diferencias, espejo, sincronizar o mover |
| `POST /copies/preview` | Qué haría, sin tocar nada |
| `GET /copies/{id}` · `POST /copies/{id}/paths` · `DELETE /copies/{id}` | Cómo va, añadirle rutas, cancelarla |
| `POST /copies/clone` | Dar a unos destinos lo mismo que tiene otro |
| `DELETE /files/{id}` | Cancelar un solo fichero |
| `POST /pause` · `POST /resume` | Todo |
| `POST /removals/preview` · `POST /removals` | Quitar tirando: qué se quitaría, y quitarlo (operación) |

### Destinos (`/targets`)

Se enseñan los mismos en la lista, en la foto y en la página de los clientes (`ShownTargets`): uno desconectado, solo si le queda trabajo (si
vuelve, sale otra vez con sus contadores); uno oculto, solo mientras trabaja.

| Ruta | Qué hace |
|---|---|
| `GET /` · `POST /` | Los que hay; añadir una carpeta |
| `PATCH /{id}` | Nombre, prioridad, modo de escritura |
| `POST /{id}/pause` · `/resume` · `/cancel` · `/retry` | Pausar, seguir, cancelar, reintentar los fallidos |
| `POST /{id}/reconnect` · `/new-session` · `/refresh` | Decirle dónde está ahora; empezar de cero; mirar otra vez el disco |
| `GET /{id}/work` | Lista de trabajo entera; la app pinta solo las filas que se ven, como la demo |
| `POST /{id}/work/first` · `/move` · `/remove` | Con los ids elegidos: copiarlos primero, cambiarlos de sitio (solo en un aislado), quitarlos (lo que espera o se copia se cancela) |
| `POST /{id}/work/forget` | Quitar lo ya copiado de la lista sin tocar el disco |
| `GET /{id}/no-room` · `POST /{id}/no-room/requeue` · `DELETE /{id}/no-room` | Lo que no cupo |

### Lectores (`/readers`) y dispositivos (`/devices`)

| Ruta | Qué hace |
|---|---|
| `POST /readers/{id}/pause` · `/resume` · `/cancel` · `/switch` | Un disco de origen |
| `PATCH /readers/{id}` | Cuántos ficheros a la vez |
| `POST /readers/{id}/helpers` · `DELETE /readers/{id}/helpers/{ayuda}` | Otro disco que ayuda a leer |
| `GET /devices` · `PATCH /devices?id=…` | Los que hay (también van en la foto) y, si uno no se puede usar, por qué; nombre, tipo, oculto, si deja borrar. Se recuerda para cuando vuelva |
| `GET /shares` · `POST /shares` · `DELETE /shares?path=…` | Carpetas de red: cada una es un dispositivo mientras responde |

### Explorador (`/explorer`)

| Ruta | Qué hace |
|---|---|
| `GET /list?path=…` | Una carpeta, con orden y filtro; `remembered=true` da al instante lo que se recuerda |
| `GET /search` · `GET /flatten` · `POST /measure` | Buscar, ver todo junto, cuánto ocupa |
| `PUT /watched` | Qué carpetas tiene abiertas la app: las que cambian llegan por el canal (`changedFolders`). Se pide antes de leerlas |
| `POST /folders` · `POST /rename` | Crear carpeta, cambiar un nombre. En un celular ocupado espera al fichero en curso; mientras, sale marcado en la lista |
| `POST /skip` | Unas carpetas pasan a saltarse en todos los de su tipo, o vuelven |
| `POST /delete` · `/paste` · `/learn` | Operaciones |
| `POST /open` | Abrir un fichero o una carpeta en este equipo, o enseñarlo en su carpeta |
| `POST /paste/preview` | Qué choca antes de pegar |

### Herramientas (`/tools`)

Se piden, se siguen como una operación y, al acabar, lo que encontraron se pregunta con el mismo id.

| Ruta | Qué hace |
|---|---|
| `POST /rename/preview` · `POST /rename` | Cambiar muchos nombres: cómo quedarían, y hacerlo |
| `POST /compare` · `GET /compare/{id}` | Comparar dos carpetas |
| `POST /compare/{id}/preview` · `/compare/{id}/sync` | Igualarlas: qué se haría, y hacerlo |
| `POST /duplicates` · `GET /duplicates/{id}` | Ficheros repetidos |
| `POST /checksums` · `GET /checksums/{id}` · `POST /checksums/check` · `GET /checksums/check/{id}` | Sumas: calcularlas y comprobar una lista guardada |

### Operaciones (`/operations`)

`GET /`, `GET /{id}`, `DELETE /{id}` (cancelar). Borrar, pegar, quitar, renombrar en grupo, comparar… **todas se siguen igual**: mientras duran van en
la foto, y al acabar `GET /{id}` dice qué no se pudo y por qué. `DELETE` sobre una terminada la quita de la lista.

### Lo demás

| Carpeta | Rutas |
|---|---|
| `Settings` | `GET /settings`; `PATCH /settings` con lo que cambia, por grupos: `{ "memory": { "preset": "balanced" } }`. Un `null` vuelve al valor de serie, y contesta si hay que reiniciar para que valga. `GET /settings/memory-presets`: los niveles para este equipo |
| `Sessions` | `GET /sessions`: la copia sin terminar y las guardadas. `POST /unfinished/continue` · `/unfinished/save`, `DELETE /unfinished`; `POST /sessions/{nombre}/continue`, `DELETE /sessions/{nombre}`. Un dispositivo que vuelve sigue solo |
| `Favorites` | `GET` y `POST /favorites`, `PATCH` y `DELETE /favorites/{id}`; `POST /favorites/{id}/copy`: copia lo que guarda, o copia unas rutas al sitio que guarda |
| `Recent` | `GET /recent`, `DELETE /recent/{id}`: las últimas tiradas. Repetir una es pedirla otra vez con `POST /copies` |
| `ClientPage` | `GET` y `PATCH /client-page`, `POST /client-page/open`: la página para los clientes. Se sirve en su propio puerto, donde no hay nada más |

**Más adelante:** enlazar dos equipos de la red para copiar en los discos del otro. Hoy solo lo tiene el servidor viejo.

## Las carpetas

```
Xpress.Engine.Server/
  Program.cs            arranque, puertos, cierre
  ServerApp.cs          monta los módulos, el JSON, el contrato y los errores
  Modules/
    Copy/               todo lo de copiar
      CopyModule.cs     monta lo suyo: el motor, lo que comparten sus funciones y sus errores
      Features/         Copies/  Targets/  Live/  …: un fichero por ruta; en Shell/, el pipe, que pide lo mismo que POST /copies
      Shared/           lo que usan varias de sus funciones: encontrar un destino, cómo se ve, los errores de copiar
  Shared/               la base, que no sabe de ningún módulo: el resultado, encontrar las rutas, el JSON, el contrato
    Errors/             los manejadores globales y los textos
```

Un fichero trae su ruta, su petición, su respuesta y su lógica: por ejemplo, `Modules/Copy/Features/Copies/StartCopy.cs`. Es un `IEndpoint`
y el servidor lo encuentra solo al arrancar: añadir una ruta es añadir su fichero. Lo previsto (no existe ese destino) se devuelve
como `Result`; ninguna ruta atrapa excepciones, y las que haya las contestan los manejadores globales de `Shared/Errors/`.

Lo vigilan pruebas (`ServerArchitectureTests`, `ContractTests`): una ruta por fichero, que contesta con `Result`, menos de 100 líneas, una función no usa otra ni un módulo a otro, cada ruta
tiene nombre y dice qué hace, y el contrato no cambia sin querer.

## Por decidir

1. **Una clave para entrar.** Hoy cualquier programa del equipo, y en algunas órdenes sin datos (como pausar) también una página web abierta en
   el navegador, puede mandar al servidor. Propuesta: una clave nueva en cada arranque, que el servidor le da a quien lo lanzó.
2. **Orden:** primero lo que la demo usa hoy; las herramientas del explorador, después. Propuesta: sí.
