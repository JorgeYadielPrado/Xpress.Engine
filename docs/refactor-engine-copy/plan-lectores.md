# F11c — Los lectores: propuesta, sin escribir

El plan junta cuatro cosas que cuestan muy distinto. Con la regla de que una feature nueva no toca todo el motor:

| Qué ve la persona | Dueño | Qué toca de lo que ya hay | ¿Cabe en la regla? |
|---|---|---|---|
| **Pausar un origen**: no empieza a leer más de ese disco; los demás siguen | **Readers** (nueva): qué orígenes están parados | Dispatch reacciona a un aviso y no elige de ese volumen, igual que ya hace con un destino en pausa | Sí |
| **Cancelar un origen**: se cancela lo que falta de ese disco | **Readers** | Transfers cancela lo que se le pide; ya sabe hacerlo por fichero y por destino | Sí |
| **Cambiar de origen**: lo pendiente de un disco se lee de otra carpeta con lo mismo | **Readers** comprueba que está todo y es lo mismo; **Transfers** es el dueño de la ruta de origen | Un aviso nuevo («su origen es otro») al que reaccionan Dispatch (cambia de cola) y Move (el origen que se quita es otro) | Sí, con cuidado: Move no puede borrar un origen que no se leyó |
| **Ayudantes** y **varias lecturas a la vez** de un disco | **Dispatch** | Hoy todo descansa en «un volumen, una lectura»: la reserva de RAM, los carriles y el aviso de lectura terminada | **No.** Hay que rehacer cómo reparte Dispatch |

La última, además, está en la lista de CLAUDE.md de lo que no se implementa sin pedirlo (`MaxParallelReads`).

**Propuesta:** F11c hace las tres primeras, en dos commits: pausar y cancelar; después, cambiar. Los ayudantes van
aparte y solo si se piden. Si se piden, primero se parte `DispatchFeature` (333 líneas, la más grande del motor): el
turno de cada lector en una pieza y el de cada destino en otra.

**Oráculo**: `ReaderControlTests` (los tres primeros casos) y `ReaderSwitchTests`. Con los ayudantes, `ReaderHelpTests`
y el cuarto caso de `ReaderControlTests`.
