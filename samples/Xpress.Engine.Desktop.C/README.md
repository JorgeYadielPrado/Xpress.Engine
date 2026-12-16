# Xpress Copy — edición C

Interfaz de escritorio en **C puro** para el motor de copia, como muestra de que
el motor no exige ni Node ni Rust: la UI pesa ~2 MB y el motor viaja como
**librería nativa** (NativeAOT), sin .NET instalado en la máquina donde corre.

| Pieza | Qué es |
|---|---|
| `ui/main.c` | La interfaz: barra lateral de discos, explorador de carpetas, destinos, copia con progreso, pausa/cancelación y registro del motor. Toolkit **Nuklear** (un header, `ui/vendor/`) sobre **SDL2** |
| `ui/motor.h` | La conexión: carga `motor.dll`/`libmotor.so` y expone punteros a función. Llamar el motor es llamar una DLL de C |
| `motor/` | Proyecto C# (`PublishAot`) que envuelve `Xpress.Engine.Copy` en funciones `[UnmanagedCallersOnly]`. Con `dotnet publish` sale la librería nativa |
| `build.bat` / `build.sh` | Compilan la UI con gcc (MSYS2 UCRT64 en Windows) |
| `.github/workflows/desktop-c.yml` | Compila el motor nativo para `win-x64`, `linux-x64` y `osx-arm64`; la DLL sale en **Artifacts** |

## Compilar en Windows con MSYS2 (UCRT64)

1. **SDL2**, una sola vez: abrir la terminal *MSYS2 UCRT64* y ejecutar
   `pacman -S mingw-w64-ucrt-x86_64-SDL2`
2. **El motor nativo**: bajarlo de la acción **«Desktop C · motor nativo»**
   (Artifacts → `motor-native-win-x64`) o compilarlo localmente con el SDK de
   .NET 11 (necesita MSVC, por eso la vía cómoda es la acción):
   `dotnet publish motor/Xpress.Engine.Bindings.C.csproj -c Release -r win-x64`
3. **La interfaz**: doble clic en `build.bat` (o `build.bat` desde cmd). Sale
   `ui\out\XpressCopy.exe` y deja `motor.dll` al lado.
4. `ui\out\XpressCopy.exe` — la ventana abre con el motor cargado.

En Linux/Mac: `./build.sh` (pide `libsdl2-dev` / `brew install sdl2`).

## Cómo se comunica la UI con el motor

Sin HTTP ni procesos: la UI llama funciones de la DLL directamente
(`LoadLibrary`/`dlopen` + punteros a función). El motor emite JSON simple por
buffers UTF-8 que la UI parsea (`Xpress_Drives`, `Xpress_List`, `Xpress_Copy`,
`Xpress_Progress`, `Xpress_Log`…). El contrato completo está en
`motor/NativeBindings.cs` y `ui/motor.h` — añadir una función nueva son tres
líneas: una en C#, una en `motor.h` y su uso en `main.c`.

## Qué cubre y qué no (frente a la app Tauri)

Cubre el flujo esencial: elegir origen, explorar, elegir ficheros, añadir
destinos, copiar a varios con progreso real del motor, pausar, reanudar,
cancelar y leer el registro. La app Tauri tiene además ajustes, sesiones,
explorador virtual de celulares, favoritos, Telegram y más: esto es una base
ligera para crecer, no un reemplazo completo. El motor es exactamente el mismo
para las dos.
