@echo off
rem ============================================================
rem  Compila la interfaz en C de Xpress Copy con MSYS2 UCRT64.
rem  Requisitos (una sola vez):
rem    1. MSYS2 en C:\msys64 (ya lo tienes)
rem    2. En la terminal «MSYS2 UCRT64» de MSYS2, instalar SDL2:
rem         pacman -S mingw-w64-ucrt-x86_64-SDL2
rem    3. Copiar motor.dll (de la acción «Desktop C - motor nativo»
rem       de GitHub Actions) junto a este .bat o en ui\out\
rem  Uso: build.bat          (desde cmd o doble clic)
rem ============================================================
setlocal enabledelayedexpansion

set MSYS=C:\msys64
set GCC=%MSYS%\ucrt64\bin\gcc.exe
if not exist "%GCC%" (
    echo ERROR: no se encontro gcc de UCRT64 en %GCC%
    pause & exit /b 1
)
set PATH=%MSYS%\ucrt64\bin;%PATH%

if not exist out mkdir out
if not exist ui\out mkdir ui\out

echo Compilando la interfaz (gcc UCRT64)...
"%GCC%" ui\main.c -o ui\out\XpressCopy.exe ^
    -Iui -Iui\vendor ^
    -O2 -Wall ^
    -lSDL2 -lm -mwindows
if errorlevel 1 (
    echo ERROR: fallo la compilacion.
    pause & exit /b 1
)

rem La DLL del motor junto al ejecutable: buscar en el propio out, en raiz o en ui\out
if exist motor.dll copy /y motor.dll ui\out\ >nul
if exist ..\..\motor.dll copy /y ..\..\motor.dll ui\out\ >nul
if not exist ui\out\motor.dll (
    echo.
    echo AVISO: falta motor.dll. La ventana abrira pero sin motor.
    echo   Descargalo de GitHub Actions -^> «Desktop C - motor nativo» -^> Artifacts
    echo   (o compila: dotnet publish motor\Xpress.Engine.Bindings.C.csproj -c Release -r win-x64)
    echo   y ponlo en ui\out\ junto a XpressCopy.exe
)

echo.
echo Listo: ui\out\XpressCopy.exe
pause
