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
cp -r ModInfo.xml Attrition.dll settings.xml skills.xml README.md CHANGELOG.md Config "$STAGE/Attrition/"
mkdir -p dist
rm -f "dist/Attrition-$VERSION.zip"
(cd "$STAGE" && zip -qr "$ROOT/dist/Attrition-$VERSION.zip" Attrition)
rm -rf "$STAGE"
echo "dist/Attrition-$VERSION.zip"
