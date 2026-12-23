#!/bin/zsh
# El instalador de Xpress Engine Demo para Windows (x64), hecho en el Mac. Lleva .NET dentro.
# Hace falta, una vez:
#   brew install llvm lld makensis && cargo install cargo-xwin && rustup target add x86_64-pc-windows-msvc
# Resultado: app/src-tauri/target/x86_64-pc-windows-msvc/release/bundle/nsis/
set -euo pipefail
cd "$(dirname "$0")"

triple=x86_64-pc-windows-msvc
export PATH="$(brew --prefix llvm)/bin:$PATH"   # llvm-rc y clang-cl
export XWIN_ARCH=x86_64
export LC_ALL=en_US.UTF-8                       # sin él, makensis se cae

echo "── Servidor del engine (win-x64)"
out="$(mktemp -d)"
dotnet publish ../../src/Xpress.Engine.Server.Next -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o "$out" -v q -nologo
mkdir -p app/src-tauri/binaries
cp "$out/Xpress.Engine.Server.Next.exe" "app/src-tauri/binaries/xpress-engine-server-$triple.exe"
rm -rf "${out:?}"

echo "── App ($triple)"
cd app
[[ -d node_modules ]] || npm ci --silent
npx tauri build --target "$triple" --runner cargo-xwin --bundles nsis

echo "── Listo:"
ls -1 "src-tauri/target/$triple/release/bundle/nsis/"*.exe
