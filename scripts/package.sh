#!/bin/sh
# Builds Attrition.dll and packs a player-ready zip: dist/Attrition-<version>.zip
# The zip contains a single "Attrition" folder to drop into "7 Days To Die/Mods".
set -e
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
VERSION=$(sed -n 's/.*<Version value="\([^"]*\)".*/\1/p' ModInfo.xml)
dotnet build Source -c Release -nologo -v q
STAGE="$(mktemp -d)"
mkdir -p "$STAGE/Attrition"
cp -r ModInfo.xml Attrition.dll settings.xml skills.xml camp_upgrades.xml README.md CHANGELOG.md Config Models Costumes UIAtlases build.sh build.cmd build.ps1 "$STAGE/Attrition/"
# Source too, so anyone can rebuild the DLL against their own game version (build.cmd / build.sh).
mkdir -p "$STAGE/Attrition/Source"
cp Source/*.cs Source/Attrition.csproj "$STAGE/Attrition/Source/"
chmod +x "$STAGE/Attrition/build.sh"
mkdir -p dist
rm -f "dist/Attrition-$VERSION.zip"
(cd "$STAGE" && zip -qr "$ROOT/dist/Attrition-$VERSION.zip" Attrition)
rm -rf "$STAGE"
echo "dist/Attrition-$VERSION.zip"
