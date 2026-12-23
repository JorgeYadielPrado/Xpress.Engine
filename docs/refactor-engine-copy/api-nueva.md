# La API nueva de `Server`: propuesta

Escrita el 23-12-2026 para revisarla **antes de escribir código**. No hereda la de `Host`.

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
4. **Contrato:** todo bajo `/v1`. Tipos con nombre, nunca objetos anónimos ni los del motor por dentro. `openapi.json` sale del código,
   y una prueba falla si cambia sin querer. De él se generan los tipos de la app.
5. **Errores, siempre iguales:** `{ code, error, field? }`. La app decide por `code`; `error` es el texto traducido.
   400 petición mal hecha, 404 no existe, 409 ahora no se puede, 503 el dispositivo no está o no contesta.
6. **Lo que tarda no hace esperar:** contesta 202 con su id, y se sigue por el canal.
7. **Fechas en UTC, tamaños en bytes, tiempos en milisegundos.** El formato lo pone la app.

## Las rutas

### Seguir lo que pasa

| Ruta | Qué hace |
|---|---|
| `GET /live` | El canal (Server-Sent Events): `snapshot` cuando algo cambia, como mucho dos por segundo; y cada hecho al momento |
| `GET /snapshot` | La foto una vez, para quien no quiera el canal |
| `GET /history?after=…&limit=…` | Lo entregado, fallado, borrado y movido, en orden y desde donde uno se quedó |
| `GET /history/days/{día}` | El resumen de un día («Hoy») |
| `GET /health` | Si está vivo y sano |

Si el canal se corta, al volver se manda una foto nueva: la pantalla queda bien sin recuperar nada. **Lo que no se puede perder se lee de
`history`**, que está en disco: quien lleve su propio registro guarda hasta dónde leyó y sigue desde ahí, aunque haya estado cerrado.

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

| Ruta | Qué hace |
|---|---|
| `GET /` · `POST /` | Los que hay; añadir una carpeta |
| `PATCH /{id}` | Nombre, prioridad, modo de escritura |
| `POST /{id}/pause` · `/resume` · `/cancel` · `/retry` | Pausar, seguir, cancelar, reintentar los fallidos |
| `POST /{id}/reconnect` · `/new-session` · `/refresh` | Decirle dónde está ahora; empezar de cero; mirar otra vez el disco |
| `GET /{id}/work` | Lista de trabajo, **por páginas** y por estado |
| `POST /{id}/work/cancel` · `/move` · `/remove` | Con los ids elegidos |
| `GET /{id}/no-room` · `POST /{id}/no-room/requeue` · `DELETE /{id}/no-room` | Lo que no cupo |

### Lectores (`/readers`) y dispositivos (`/devices`)

| Ruta | Qué hace |
|---|---|
| `POST /readers/{id}/pause` · `/resume` · `/cancel` · `/switch` | Un disco de origen |
| `PATCH /readers/{id}` | Cuántos ficheros a la vez |
| `POST /readers/{id}/helpers` · `DELETE /readers/{id}/helpers/{ayuda}` | Otro disco que ayuda a leer |
| `GET /devices` · `PATCH /devices/{id}` | Los que hay; nombre, tipo, oculto, si deja borrar, si se lee por adelantado |
| `GET /shares` · `POST /shares` · `DELETE /shares/{id}` | Carpetas de red |

### Explorador (`/explorer`)

| Ruta | Qué hace |
|---|---|
| `GET /list?path=…` | Una carpeta, con orden y filtro; `remembered=true` da al instante lo que se recuerda |
| `GET /search` · `GET /flatten` · `POST /measure` | Buscar, ver todo junto, cuánto ocupa |
| `PUT /watched` | Qué carpetas tiene abiertas la app: sus cambios llegan por el canal |
| `POST /folders` · `POST /rename` | Crear carpeta, cambiar un nombre |
| `POST /delete` · `/paste` · `/learn` | Operaciones |
| `POST /paste/preview` | Qué choca antes de pegar |
| `POST /tools/rename` · `/compare` · `/sync` · `/duplicates` · `/checksums` | Las herramientas, con su `/preview` cuando cambian algo |

### Operaciones (`/operations`)

`GET /`, `GET /{id}`, `DELETE /{id}` (cancelar). Borrar, pegar, quitar, renombrar en grupo, comparar… **todas se siguen igual**: por el canal,
y al acabar dicen qué no se pudo y por qué.

### Lo demás

| Carpeta | Rutas |
|---|---|
| `Settings` | `GET /settings` y `PATCH /settings/{copy, memory, explorer, structure, history, app}` |
| `Sessions` | La copia sin terminar y las guardadas: ver, continuar, guardar, descartar |
| `Favorites` | Favoritos y recientes |
| `Network` | Equipos enlazados: código, enlazar, quitar |
| `ClientPage` | La página para los clientes: encender, apagar, abrir |

Entre dos equipos se habla por `/agent/v1`, en su puerto con TLS, como hoy. Es otro contrato, porque lo usa otro equipo y no la app.

## Las carpetas

```
Xpress.Engine.Server/
  Program.cs            arranque, puertos, cierre
  Copies/               StartCopy.cs  PreviewCopy.cs  GetCopy.cs  AddPaths.cs  CancelCopy.cs  Clone.cs
  Targets/              ListTargets.cs  AddTarget.cs  ChangeTarget.cs  PauseTarget.cs  …
  Live/                 LiveChannel.cs  GetSnapshot.cs
  History/  Readers/  Devices/  Shares/  Explorer/  Operations/  Settings/  Sessions/  Favorites/  Network/  ClientPage/
  Shared/               un dueño por cada cosa que usan varias: errores, ids, nombre de un dispositivo, notas del registro
  Shell/                el pipe de la shell: pide lo mismo que POST /copies
```

Un fichero, por ejemplo `Copies/CancelCopy.cs`:

```csharp
internal static class CancelCopy
{
    public static void Map(RouteGroupBuilder copies) =>
        copies.MapDelete("/{id:long}", Handle).WithName("cancelCopy");

    private static Results<Accepted, NotFound<ApiError>> Handle(long id, RunningCopies running)
    {
        if (running.Find(id) is not { } copy) return Errors.NotFound(ErrorCode.CopyNotFound);
        copy.Cancel();
        return TypedResults.Accepted((string?)null);
    }
}
```

Lo vigilan pruebas: un fichero no pasa de 200 líneas, una función no usa otra, cada ruta tiene nombre, respuesta y errores declarados, y
ningún tipo del motor sale en el contrato.

## Lo que el motor o el explorador tendrían que dar, y hoy no dan

- **Leer el historial desde un punto.** Hoy se lee el fichero de un día entero.
- **La lista de trabajo por páginas.** Hoy se pide entera, y con decenas de miles de ficheros pesa.

## Por decidir

1. **Una clave para entrar.** Hoy cualquier programa del equipo, y en algunas órdenes sin datos (como pausar) también una página web abierta en
   el navegador, puede mandar al servidor. Propuesta: una clave nueva en cada arranque, que el servidor le da a quien lo lanzó.
2. **Orden:** primero lo que la demo usa hoy; las herramientas del explorador, después. Propuesta: sí.
