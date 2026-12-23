# F13 — El corte: qué falta

> **Hecho el 23-12-2026.** El último commit con el motor viejo, `Host` (con los equipos enlazados), `Platform` y `Quickstart` es `9d3e2e7`.

Escrito el 22-12-2026, mirando todo lo que la app (`Xpress.Engine.Host`) le pide hoy al motor viejo. **Decidido ese día: la opción A,
el explorador antes del corte** ([plan-explorador.md](plan-explorador.md)).

## La copia está

Copiar, mover, espejo, clonar, pausar, cancelar, lista de trabajo, no cabe, sesión, memoria, lectores, foto, historial, celulares y
discos de otro equipo: el motor nuevo tiene todo lo que la app usa. Lo último que faltaba era quitar algo de lo entregado con el disco
desenchufado (`ForgetDeliveredAsync`).

## Lo que no es de la copia, y la app usa

| Qué | Dónde está hoy | Quién lo usa |
|---|---|---|
| Explorador: ver, buscar, crear, renombrar, borrar, modo virtual, cambios desde fuera | `src/Xpress.Engine.Copy/Explorer` (unas 3.000 líneas) | `ExplorerEndpoints`, `DeleteService`, ajustes, la foto |
| Quitar tirando, con vista previa | `Planning/CopyEngine.Remove.cs` | `RemoveEndpoints` |

El plan pone el explorador en su librería (F15) **después** del corte, y el corte borra el motor viejo. Así la app se quedaría sin
explorador entre medias: el orden no puede ser ese.

## La decisión

- **A (elegida). El explorador, antes del corte.** Se adelanta F15 en su parte mínima: lo que la app hace hoy, sin varios paneles ni
  nada nuevo. En el viejo ya habla con el motor por una sola interfaz (`IExplorerHost`, 13 métodos), y el nuevo tiene lo que hace falta
  para casi todos: `ChangeAsync` para tocar el disco mientras copia, `RefreshAsync`, `ForgetDeliveredAsync` y `WorkAsync`.
- **B. La app con los dos motores.** Copia el nuevo y explora el viejo. Se corta antes, pero dos piezas llevarían la cuenta de lo mismo
  (qué hay en cada disco), que es justo lo que se quiso quitar.
- **C. Cortar sin explorador** y añadirlo después. La app pierde algo que se usa.

## Lo demás del corte

0. **`Devices`, ordenado en carpetas y revisado (hecho el 23-12-2026).** Detectar, enganchar, celulares, red y lo de cada sistema, por separado.
   Del repaso: un disco o un programa del sistema colgado ya no frena la lista, y un error en un dispositivo ya no impide enganchar a los demás.
   Se quitó lo que nadie usaba (`DeviceWatcher`, la política de serie, los avisos por `await foreach`). Comparado con la suite: el tipo se decide
   igual (memoria: extraíble o menos de 64 GB). Le faltan expulsar, formatear y saber el puerto USB. Traído de la suite: en
   Windows **salen los discos sin letra** (raíz `\\?\Volume{…}\`), con su espacio; no las particiones de arranque ni de
   recuperación. El motor nuevo copia en ellos; el viejo no sabe, así que `Host` los esconde hasta el corte.
   Queda partir `MtpPhone` y su driver al pasarlos al contrato nuevo.
1. `Devices`, `Platform` y `Host` pasan a la API nueva. En la nueva casi todo es asíncrono y los destinos van por id.
2. `MtpTargetDriver` y `RemoteTargetDriver` pasan al contrato nuevo de driver. Hoy se prueban con un puente (`OldDriver`), que se borra.
3. Las sesiones guardadas del viejo no se leen: se corta sin trabajo pendiente.

## Antes de cortar, a mano

- Windows: un disco sin letra: que salga con su nombre y su espacio, copiar en él con subcarpetas, y que no salgan las particiones ocultas.
- Windows: copia larga con varias memorias, que no se duerma (`powercfg /requests`), tirar del cable y volver.
- Un celular de verdad en Windows.
- Discos mecánicos: que la pausa mientras se borra se note y no estorbe.

## La API se rediseña (dicho por el usuario el 23-12-2026)

La HTTP de hoy no se hereda. La nueva, como pidió:

- **Minimal API.**
- **Vertical slices:** cada función en su carpeta, con su ruta, su petición, su respuesta, su validación y su lógica.
- **Un contrato bien definido.**

Diseño y lo hecho: [api-nueva.md](../../api.md). Propuesta de orden, sin decidir: hacerla antes de pasar la
demo, para cambiar la demo una sola vez.

## Menos proyectos (decidido con el usuario el 23-12-2026)

**La API de `Server` es la única puerta**, también para quien programe en .NET: nadie mete el motor ni la API dentro de su app.

Orden: `Devices` (carpetas y repaso), agrupar lo pequeño, diseño de la API y enseñárselo, `Server` nuevo, pasar la demo, y al final borrar `Host`
y el motor viejo, cuando el usuario los haya probado.

De 9 proyectos en `src` a 5, antes de pasar la app al motor nuevo. Cada uno, con sus pruebas al lado (de 7 a 5).

| Hoy | Líneas | Propuesta |
|---|---|---|
| `Copy` y `Copy.Next` | 16.982 y 16.708 | Uno: el nuevo toma el nombre cuando el usuario dé por bueno el corte |
| `Copy.Testing` | 234 | **Hecho:** fuera de `src`, a las pruebas del motor viejo. El nuevo tiene ya el suyo en sus pruebas |
| `Platform` | 450 | Desaparece con el `Server` nuevo: la papelera, al explorador; el pipe de la shell, al servidor. No antes: es del motor viejo y de `Host`, y habría que tocarlo dos veces |
| `Host` y `Server` | 7.795 y 203 | Uno, `Server`, al hacer la API nueva |
| `Devices` | 3.565 | Se queda, ordenado en carpetas y revisado |
| `Explorer` | 4.468 | Se queda |
| `Observer` | 257 | Se queda aparte: será la base del servicio en segundo plano |

También, hecho: `NATIVEAOT-VS-RUST.md`, a `docs/`, y borrados los restos de `samples/Xpress.Engine.Copy.Tui`.
