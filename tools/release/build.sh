#!/usr/bin/env bash
# Builds a released game into dist/: a folder that runs by itself, and for Windows an installer and a zip.
#   tools/release/build.sh [windows|linux]        (default: windows)
# Needs: .NET SDK, Godot 4.8 .NET with its export templates (GODOT=<executable>, default "godot"),
# zip, and for the installer NSIS 3 (makensis). docs/STATUS.md, "Зібрана гра", tells more.
set -euo pipefail
export LC_ALL=C.UTF-8 # makensis crashes in the plain C locale
cd "$(dirname "$0")/../.."
target=${1:-windows}
godot=${GODOT:-godot}
version=$(sed -n 's/^config\/version="\(.*\)"$/\1/p' game/project.godot)
case $target in
  windows) preset=Windows; exe=MedievalSettlement.exe ;;
  linux) preset=Linux; exe=MedievalSettlement.x86_64 ;;
  *) echo "unknown target: $target" >&2; exit 2 ;;
esac
out="$PWD/dist/$target/Medieval Settlement"
rm -rf "$out"
mkdir -p "$out"

echo "== Medieval Settlement $version for $target"
dotnet build MedievalSettlement.sln --nologo -v quiet
"$godot" --headless --path game --import
"$godot" --headless --path game --export-release "$preset" "$out/$exe"
# Godot may end with 0 though the export failed.
[ -s "$out/$exe" ] && [ -s "$out/${exe%.*}.pck" ] || { echo "the export failed" >&2; exit 1; }
[ -n "$(find "$out" -name MedievalSettlement.dll)" ] || { echo "the C# part is missing" >&2; exit 1; }

# The game reads its data beside the executable (game/src/Bridge/DataPaths.cs).
cp -r data "$out/data"
cp -r tools/release/licenses "$out/licenses"
cp data/sounds/SOURCES.md "$out/licenses/sounds.md"

cd "dist/$target"
if [ "$target" = windows ]; then
  sed "s/{version}/$version/" ../../tools/release/readme.txt | sed 's/$/\r/' > "$out/README.txt"
  makensis -V2 -INPUTCHARSET UTF8 -DVERSION="$version" -DSOURCE="$out" -DOUTPUT="$PWD/MedievalSettlement-$version-setup.exe" ../../tools/release/installer.nsi
  rm -f "MedievalSettlement-$version-windows.zip"
  zip -qr "MedievalSettlement-$version-windows.zip" "Medieval Settlement"
  sha256sum MedievalSettlement-"$version"-* > SHA256.txt
fi
ls -la
