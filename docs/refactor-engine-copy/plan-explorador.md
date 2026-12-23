# F15 adelantada — El explorador, en su librería (`Xpress.Engine.Explorer`)

**Decidido por el usuario el 22-12-2026:**

- El explorador va **antes del corte**.
- Hace **lo que hace un explorador de archivos**, y además lo particular de la app.
- Sirve para **pantalla partida y varios paneles**, como RustyFiles, Total Commander o Directory Opus: herramientas para manejar archivos,
  con nuestro motor detrás como ventaja.
- **Lo que pasa fuera de la app no es suyo.** Notar lo que otro programa borra, copia o renombra será otra librería o servicio que observe,
  más adelante. Hasta entonces se ve al volver a leer.

## La idea

Tres cosas distintas, que en el viejo eran una (`Target.Explorer`):

| Cosa | En la mesa | Cuántas hay |
|---|---|---|
| `Device` | El disco, la memoria, el celular | Uno por aparato, por muchos paneles que lo miren |
| `Panel` | Media pantalla, una pestaña | Los que quiera la interfaz. Solo sabe dónde está y por dónde ha pasado |
| `CopyView` | Lo que el motor está copiando | Una. Se ve encima de cualquier carpeta, sin abrirla de forma especial |

De ahí salen las decisiones:

1. **Las rutas son siempre completas.** Dos paneles hablan de lo mismo aunque miren discos distintos, y pegar de uno a otro es dar dos rutas.
2. **Un disco colgado se pregunta una vez**, no una por panel. Su cola de cambios también será una: un disco hace una cosa pesada cada vez.
3. **El motor es una ventaja, no un requisito para mirar.** Si una carpeta es de un destino, se ve cómo va su copia; si no, es una carpeta.
4. **La interfaz no está aquí**: miniaturas, atajos, qué está seleccionado, abrir con un programa.

La app de hoy trabaja con rutas dentro de un destino: las une y las comprueba el Host, que es quien recibe peticiones de fuera.

## Qué trae

| Grupo | Qué | Paso |
|---|---|---|
| Mirar | Carpetas de cualquier disco, ordenar, ocultos, filtro rápido, buscar, atrás / adelante / subir, varios paneles | 1, hecho |
| Cambiar | Carpeta nueva, renombrar, borrar (a la papelera o del todo) en segundo plano y cancelable | 2 |
| Pasar de un panel a otro | Copiar, cortar y pegar, duplicar; al instante dentro del mismo disco; si ya existe: reemplazar, saltar, guardar los dos | 3 |
| Saber | Propiedades y tamaño de carpetas, memoria de lo visto, índice por adelantado, modo virtual, carpetas que se saltan | 4 |
| Herramientas | Renombrar muchos con una regla y vista previa; comparar los dos paneles y dejarlos iguales; seleccionar por patrón; todo lo de dentro en una lista; duplicados; sumas de comprobación | 5 |
| De la app | Quitar tirando, con vista previa | 6 |
| Celular | Lo mismo por MTP; lo pendiente se ve y espera su turno | 7 |
| Escala | Carpetas de decenas de miles, copiando a la vez, contra el viejo | 8 |

**Lo que el motor añade y los demás no tienen:** pegar en varios discos a la vez leyendo una sola, seguir tras un apagón o un desenchufe,
borrar mientras se copia sin cortar un fichero, y saber qué falta sin salir del panel.

**Para más adelante, si se pide:** entrar en un zip, partir y unir, FTP o nube, etiquetas, y deshacer (`docs/plan-deshacer.md`).

## Cómo se reparte

| Carpeta | Qué |
|---|---|
| raíz | `FileExplorer`, la entrada (recibe y pasa), `Panel` y `FilePath` |
| `Contract/` | Lo que se da y se recibe |
| `Views/` | Mirar: juntar lo del disco con lo de la copia, ordenar, buscar |
| `Copies/` | Lo único que habla con el motor |
| `Devices/` | Lo único que toca un disco; cada clase de aparato, la suya |

Lo vigila `ExplorerArchitectureTests`: solo la API del motor, el disco solo en `Devices/`, ficheros cortos.

## Lo que se ha añadido al motor

- `CopyTarget.WorkInAsync(carpeta)`: su lista de trabajo en una carpeta, resumida. Traer la entera en cada vistazo no vale con miles en cola.
- `CopyEngine.VolumeOf(ruta)`: en qué disco está. Ya lo sabía; ahora se le puede preguntar.
- Falta, para el paso 6: dónde caería cada fichero de una tirada (la regla ya tiene dueño, Planning).

**Oráculo**: `ExplorerTests`, `BrowserDriverTests`, `RemoveDroppedTests`, `DeleteWhileCopyingTests`, `DeleteCancelTests`, `DeviceNameTests`, lo
del explorador de `MtpTargetDriverTests` y `PhoneExplorerTests`. Mismo escenario en los dos cuando el viejo también lo hace.
