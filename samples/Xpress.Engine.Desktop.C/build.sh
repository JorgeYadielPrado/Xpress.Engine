#!/bin/sh
# Compila la interfaz en C de Xpress Copy en Linux/Mac.
# Requisitos: gcc/clang, SDL2 de desarrollo (apt: libsdl2-dev; brew: sdl2) y
# libmotor.so/.dylib junto al ejecutable (de la acción de GitHub o de dotnet publish).
set -e
cd "$(dirname "$0")"
mkdir -p ui/out
CC=${CC:-gcc}
$CC ui/main.c -o ui/out/XpressCopy \
    -Iui -Iui/vendor \
    -O2 -Wall \
    $(pkg-config --cflags --libs sdl2 || echo -lSDL2) -lm
echo "Listo: ui/out/XpressCopy"
