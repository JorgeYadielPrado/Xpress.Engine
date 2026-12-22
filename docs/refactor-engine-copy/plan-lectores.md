# F11c — Los lectores

Hecho el 22-12-2026. Se piden al motor con `engine.Reader(volumen)`; el volumen es el de `EngineSnapshot.Readers`.

| Qué ve la persona | Cómo se pide | Dueño |
|---|---|---|
| **Pausar un origen**: no empieza a leer más de ese disco; los demás siguen | `Pause`, `Resume` | Readers |
| **Cancelar un origen**: se cancela lo que falta por leer de ese disco | `CancelAsync` | Transfers |
| **Varios ficheros a la vez** del mismo disco, de 1 (por defecto) a 5 | `SetParallel` | Readers |
| **Ayudar**: otro disco con lo mismo lee parte | `AddHelperAsync`, `RemoveHelperAsync` | Readers |
| **Cambiar de origen**: lo pendiente se lee de otro disco con lo mismo | `SwitchToAsync` | Transfers |

## Quién decide qué

- **Readers** guarda lo que se pidió de cada disco y qué tiene cada ayudante. No decide qué se lee.
- **Dispatch** decide qué se lee y cuándo. Se partió en dos: `TargetTurns` (cada destino que copia por su cuenta) y
  `ReaderTurns` (cada lector). Un disco que ayuda es otro lector de la misma cola.
- **Transfers** es el dueño del origen de cada copia: al cambiarlo publica un solo aviso, `SourceSwitched`. Dispatch
  cambia de cola; Failures suelta lo que esperaba al disco caído; Move, Retry y NoRoom cambian lo suyo.

## Las reglas

- Un disco nunca tiene más lecturas compartidas a la vez de las que se pidieron. Sin pedir nada, una.
- Primero cada disco lo suyo; ayudar, con lo que le quede.
- Una lectura de más (de un ayudante, o la segunda del mismo disco) solo es para destinos que no tienen nada que
  escribir. Con un solo destino, o si todos reciben los mismos ficheros a la vez, ayudar no acelera nada.
- Un ayudante solo lee lo que tiene igual: mismo nombre, tamaño y fecha (±2 s). Los pequeños que copia cada destino y
  lo de un destino aislado no pasan por él.
- Si un ayudante no puede leer un fichero, lo lee el original sin gastar un intento. A los tres fallos seguidos deja de
  ayudar y se avisa (`HelperStopped`).
- Cambiar de origen comprueba antes que está todo. Si falta algo, no cambia nada y dice qué falta. Con `ignoreDates`
  vale una copia con otra fecha.
- Si se estaba moviendo, no se borra ni el origen viejo ni el nuevo.

Las diferencias con el motor viejo y las pruebas están en [oraculo.md](oraculo.md).
