# F12 — Celulares y drivers

**Hecho (22-12-2026).** Cómo quedó y con qué se prueba: `oraculo.md`, «Celulares y destinos con driver». Lo de abajo es la propuesta de partida.

## El problema

Un teléfono (MTP) no es una carpeta: no tiene ruta del sistema, solo escribe en orden y hace una cosa cada vez. Hoy el
motor nuevo da por hecho que un destino es una carpeta, y lo toca directamente desde ocho sitios:

| Quién | Qué hace en el destino |
|---|---|
| Pipeline | crear carpetas, escribir el parcial, asegurarlo, darle su nombre final, quitarlo |
| Connection | si está, si responde, leer y dejar la marca |
| Planning | tamaño y fecha de lo que ya hay |
| AlreadyThere | si lo entregado sigue ahí |
| NoRoom | espacio libre |
| Sync | recorrer, mover y borrar |
| Move | comprobar lo copiado y asegurarlo antes de quitar el origen |
| La fachada | registrar un destino, `RefreshAsync` y seguir una sesión |

Añadir el teléfono con un «si es un teléfono…» en cada uno sería repetir la regla ocho veces.

## La propuesta: dos pasos

**F12a. El disco de un destino tiene un solo dueño.** Una interfaz, `ITargetDriver`, con todo lo que se le puede pedir a
un destino, y una implementación, la del disco, con el código que ya existe. Los ocho sitios le preguntan a ella. Toca
muchos ficheros, pero no añade nada ni cambia lo que hace el motor: las pruebas de hoy tienen que pasar sin tocarlas, y
la velocidad, quedar igual. `ArchitectureTests` vigila que nadie vuelva a tocar el disco de un destino por su cuenta.

**F12b. El teléfono.** Con eso hecho, un teléfono es otra implementación, fuera del motor: ninguna feature cambia. En el
motor entra solo `AddTargetAsync(driver)`, que rechaza lo que un driver no sabe hacer (un teléfono siempre es aislado) con
un error claro. Más el kit para comprobar un driver propio.

## Decidido por lo que ya hay

- La interfaz conserva la forma de la del motor viejo, para que `MtpTargetDriver` (en `Xpress.Engine.Devices`) pase al
  motor nuevo sin rehacerlo.
- Los modos que borran (espejo, sincronizar) solo valen si el driver sabe recorrer y borrar.
- Se prueba con un teléfono de mentira que se comporta como uno de verdad. Con uno real, solo en Windows: queda por
  hacer, como en el motor viejo.

**Oráculo**: `DriverContractTests`, `TargetDriverTests`, `MtpRootTests`, `ExtensibilityTests`. `UnbufferedTests` queda
fuera: CLAUDE.md lo deja para cuando se pida.
