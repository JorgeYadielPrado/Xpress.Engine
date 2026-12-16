# Plan: Favoritos (matrices) y sidebar con textos en la app de Tauri

## Context
El usuario copia a menudo lo mismo (un conjunto de carpetas) a varios discos, o a un mismo
destino. Hoy tiene que arrastrarlo cada vez. Quiere:
- **Favoritos** (lo que antes llamamos «matriz»): guardar con clic derecho una o varias carpetas
  como origen, o un destino (disco o carpeta de un disco). Luego, elegir discos y aplicar el favorito
  sin arrastrar: cada disco recibe solo lo que le falta o cambió.
- **Una matriz nunca borra** (decidido): modo `Copy`. El motor ya salta los idénticos
  (`CopyOptions.SkipIdentical = true`, `IdenticalTolerance`), así que **el motor no cambia**.
- **Sidebar como la de macOS, como opción**: un botón cambia entre la `.rail` de solo iconos de
  hoy (por defecto) y una vista con iconos y textos, que solo se aplica a partir de un ancho mínimo
  de ventana. Las dos llevan Favoritos y Recientes.
- Rama `main`, app de Tauri (`samples/Xpress.Engine.Desktop/app`). Lo automático al conectar un
  disco queda para más adelante.

Al aprobarlo, este plan se copia a `docs/plan-favoritos.md` (como los otros planes de `docs/`).

## Modelo
`Favorite` (en el Host, guardado en `favoritos.json` dentro de `Settings.DataDir`, junto a `settings.json`):
- `id`, `name` (editable; por defecto, el nombre de la carpeta o del disco), `kind`: `source` | `target`.
- `source`: `paths[]` (carpetas o ficheros de origen) y, opcionalmente, su estructura/`folder`
  (si no se fija, la del ajuste del tipo de destino, igual que al arrastrar).
- `target`: identidad del dispositivo (la misma clave que usa el auto-enganche/`DeviceCatalog`)
  y `folder` opcional dentro de él. Se resuelve al `targetId` actual cuando está conectado.
- `lastUsed`, `order` (orden arrastrable en la sidebar).

Un solo concepto, porque «en la práctica son lo mismo»: un favorito de origen es la matriz.

## Host (`src/Xpress.Engine.Host`)
1. `Services/Favorites/Favorites.cs`: leer/guardar JSON de forma atómica (escribir en un
   temporal y renombrar), con el mismo patrón que `Services/Sessions/Sessions.cs`.
2. `Endpoints/FavoriteEndpoints.cs`:
   - `GET /favorites`: la lista, cada uno con `available` (orígenes existen / disco conectado).
   - `POST /favorites`, `PATCH /favorites/{id}` (nombre, orden), `DELETE /favorites/{id}`.
   - `POST /favorites/{id}/copy` `{ targetIds? }`: origen → reutiliza la ruta de `POST /copy`
     (`CopyRequestResolver`) con `mode: copy`; sin `targetIds`, los destinos activos, como al
     arrastrar. Para un favorito de destino: `POST /favorites/{id}/copy` `{ paths }`, y copia esas
     rutas a ese disco/carpeta.
   - `POST /favorites/{id}/preview` `{ targetIds }`: cuánto copiaría en cada disco (ficheros y bytes
     que faltan o cambiaron, con la misma regla de idénticos que `CopyEngine.Planning.cs:205`).
     Reutiliza lo de `POST /api/copy/preview` (`CopyEndpoints.cs:36`, `SyncPlanner`) en modo
     `copy`, con la lista de borrados siempre vacía.
3. **Recientes**: `GET /recent?limit=20` sacado de `DayHistory` (`History/History.cs`) / `Today`:
   las últimas tiradas (orígenes, destinos, cuándo, resultado), agrupadas por tirada.
   «Guardar como favorito» desde una reciente = `POST /favorites` con sus `paths`.
4. **Shell**: el pipe (`CopyPipe`, `docs/pipe.md`) acepta `{"favorite":{"sources":[...]}}`, así
   el clic derecho del Finder/Explorador de Windows puede «Añadir a favoritos de Xpress».
   Los errores tienen código fijo, como los de ahora.
5. Textos: todo en `HostTexts` (`Strings.resx` + `Strings.es.resx`); errores `{ error, code }`.
6. `docs/site/openapi.json` + `api.gen.ts` regenerados (`OpenApiTests`).

## UI Tauri (`samples/Xpress.Engine.Desktop/app/src`)
1. **Sidebar: opción, no cambio impuesto** (`App.tsx:609-628` `nav.rail`, `index.css:56-62`).
   La `.rail` de solo iconos sigue siendo la de **por defecto y queda igual**. Un botón abajo de la
   barra («Mostrar textos» / «Solo iconos», también en Configuración) cambia entre los dos modos,
   recordado en `localStorage`:
   - **Solo iconos** (como hoy): los favoritos aparecen como iconos más (carpeta o disco) con
     su nombre en el `data-tip`. Recientes, un solo botón con reloj que abre su lista en un menú.
   - **Iconos y textos** (estilo macOS): ancho ≈ 200 px y ajustable, fondo `--side`, filas de 28 px
     con icono y texto, la activa con `--accent-soft`, encabezados pequeños que se pliegan:
     *(sin título)* Destinos, equipos, Hoy · **Favoritos** · **Recientes** (5–10 últimas;
     «Mostrar más» → Hoy) · abajo Registro, Dispositivos, Red, Ayuda, Configuración.
   Los mismos datos y las mismas acciones en los dos modos; solo cambia cómo se ven.
   - **Solo con ventana ancha**: la vista con textos solo se usa si la ventana mide al menos
     ≈ 600 px (constante `SIDEBAR_TEXT_MIN_WIDTH`, ajustada al ver la app). Por debajo se ve la
     `.rail` de iconos aunque la opción esté activada, y el botón queda desactivado con su
     motivo en el tooltip. La preferencia no se pierde: al ensanchar la ventana vuelven los
     textos. Se decide con el ancho de la ventana (`matchMedia`/`resize`), sin parpadeo al
     arrancar.
2. **Añadir a favoritos**:
   - Clic derecho en una o varias carpetas del `ExplorerView` (`menuAt`, línea ~380) → «Añadir a
     favoritos». En el explorador de un disco, esas carpetas son origen y pueden copiarse a otros
     discos.
   - Clic derecho en un destino (`model.ts` `onMenu`, la lista de destinos) → «Añadir a favoritos»
     (disco entero) y, en el explorador, «Añadir esta carpeta como destino favorito».
   - Arrastrar carpetas desde el Finder sobre la sección Favoritos.
3. **Usar un favorito**:
   - Origen: clic → hoja «Copiar “X” a…» con los discos conectados (marcados los activos) y la
     vista previa por disco («faltan 1 240 ficheros · 38 GB» / «ya lo tiene todo»). Botón Copiar.
     También se pueden arrastrar destinos de la lista sobre el favorito.
   - Destino: soltar ficheros sobre él copia ahí; clic, abre ese disco en el explorador.
   - Clic derecho: Renombrar, Quitar de favoritos, Mostrar en Finder.
4. **Reciente**: clic → «Repetir» (mismos orígenes a los mismos discos si están) o «Guardar
   como favorito».
5. Componentes nuevos: `Sidebar.tsx`, `FavoriteSheet.tsx`; `api.ts` con las llamadas nuevas.
   Textos de la UI en español, como el resto de la app de muestra; sin la palabra «Copier».

## Lo que no se hace
- Nada en el motor (`Xpress.Engine.Copy`): ni modos nuevos ni borrar.
- Aplicar un favorito solo al conectar un disco (queda para más adelante).
- La app SwiftUI.

## Verificación
- Tests del Host (`tests/Xpress.Engine.Host.Tests`, Kestrel con ajustes temporales y dispositivos
  falsos): crear/renombrar/borrar/listar favoritos y que se mantengan tras reiniciar; `copy` de un
  favorito a 2 destinos falsos y una segunda vez sin que copie nada (todo idéntico); `preview`
  con lo que falta; favorito de destino desconectado → error con `code`; pipe con `favorite`;
  `/recent` desde un historial de prueba.
- `LocalizationTests`, `OpenApiTests`, `PublicApiTests`, `XmlDocTests` en verde.
- Batería completa de CLAUDE.md: `dotnet build Xpress.Engine.slnx`, Copy.Tests (net11 y net10),
  Devices, Host y Platform.
- UI: `npm run build` y oxlint; abrir la app con `run-dev.sh`, añadir un favorito con clic
  derecho, abrir la hoja, ver la vista previa, cambiar de modo la sidebar y achicar la ventana
  por debajo del mínimo (vuelve a iconos) y agrandarla (vuelven los textos). **No se lanzan copias
  de prueba por HTTP contra el servidor real** (engancha discos reales del usuario): la copia se
  prueba en los tests con dispositivos falsos y, en la app, solo si el usuario lo hace.

## Cambios respecto al plan (al hacerlo)
- **Motor, un arreglo pequeño:** `PlanSync` en modo `Copy` decía que se copiaría todo, también lo idéntico, y
  rechazaba la raíz como un espejo. Ahora dice solo lo que de verdad se copiaría y no rechaza la raíz
  (`CopyEngine.PlanCopy`, test en `SyncTests`). Sin él, la vista previa del favorito no servía.
- **Recientes** no salen del historial por fichero (no sabe qué se tiró): se anotan al pedir la tirada
  (ventana, favorito o shell) en `recientes.json`, las 50 últimas.
- **El botón de la barra** («Mostrar textos» / «Solo iconos») va arriba del todo, encima de Destinos.
