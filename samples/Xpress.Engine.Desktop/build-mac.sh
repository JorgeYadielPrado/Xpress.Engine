#!/bin/zsh
# Xpress Engine Demo para macOS: el .app y el .dmg. De momento el servidor .NET va
# framework-dependent: el Mac de pruebas necesita .NET 11 + ASP.NET Core Runtime 11.
#   ./build-mac.sh                  → Apple Silicon (M1, M2…)
#   ./build-mac.sh --intel          → Mac con Intel (necesita: rustup target add x86_64-apple-darwin)
#   ./build-mac.sh --self-contained → lleva el runtime dentro (el cliente no necesita .NET; ~200 MB más)
# Resultado: app/src-tauri/target/<destino>/release/bundle/{macos,dmg}/
set -euo pipefail
cd "$(dirname "$0")"

rid=osx-arm64; triple=aarch64-apple-darwin; self_contained=false
for arg in "$@"; do
  case "$arg" in
    --intel) rid=osx-x64; triple=x86_64-apple-darwin ;;
    --self-contained) self_contained=true ;;
    *) echo "Argumento desconocido: $arg" >&2; exit 1 ;;
  esac
done

echo "── Servidor del engine ($rid, self-contained: $self_contained)"
out="$(mktemp -d)"
dotnet publish ../../src/Xpress.Engine.Server.Next -c Release -r "$rid" --self-contained "$self_contained" -p:PublishSingleFile=true -o "$out" -v q -nologo
mkdir -p app/src-tauri/binaries
cp "$out/Xpress.Engine.Server.Next" "app/src-tauri/binaries/xpress-engine-server-$triple"
rm -rf "${out:?}"

echo "── App ($triple)"
cd app
[[ -d node_modules ]] || npm ci --silent   # sin tocar los de la app en desarrollo
# El servidor solo se mete al construir (en tauri.macos.conf.json, «tauri dev» lo exigiría en cada clon).
npx tauri build --target "$triple" --config '{"bundle":{"externalBin":["binaries/xpress-engine-server"]}}'

echo "── Listo:"
ls -1d "src-tauri/target/$triple/release/bundle/macos/"*.app "src-tauri/target/$triple/release/bundle/dmg/"*.dmg
