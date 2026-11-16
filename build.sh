#!/bin/sh
# Builds Attrition.dll from Source/ against your copy of 7 Days To Die (Linux).
#   ./build.sh                          find the game automatically
#   ./build.sh "/path/to/7 Days To Die" use this game (or dedicated server) folder
# Needs the .NET SDK (any version 6 or newer): https://dotnet.microsoft.com/download
set -e
cd "$(dirname "$0")"

if ! command -v dotnet >/dev/null 2>&1 || [ -z "$(dotnet --list-sdks 2>/dev/null)" ]; then
    echo "The .NET SDK isn't installed. Install it, then run this again:"
    echo "  Fedora:        sudo dnf install dotnet-sdk-8.0"
    echo "  Ubuntu/Debian: sudo apt install dotnet-sdk-8.0"
    echo "  Arch:          sudo pacman -S dotnet-sdk"
    echo "  Any distro:    curl -sSL https://dot.net/v1/dotnet-install.sh | bash -s -- --channel 8.0"
    echo "                 (then add ~/.dotnet to your PATH)"
    exit 1
fi

is_game() { [ -f "$1/7DaysToDie_Data/Managed/Assembly-CSharp.dll" ] || [ -f "$1/7DaysToDieServer_Data/Managed/Assembly-CSharp.dll" ]; }

GAME="${1:-$ATTRITION_GAME}"
if [ -z "$GAME" ]; then
    # This mod inside the game's Mods folder?
    up="$(cd ../.. 2>/dev/null && pwd)"
    if is_game "$up"; then GAME="$up"; fi
fi
if [ -z "$GAME" ]; then
    # Every Steam library (other drives included), native, Steam's ~/.steam link and Flatpak.
    TMPLIST="$(mktemp)"; trap 'rm -f "$TMPLIST"' EXIT
    for vdf in "$HOME/.local/share/Steam/steamapps/libraryfolders.vdf" \
               "$HOME/.steam/steam/steamapps/libraryfolders.vdf" \
               "$HOME/.var/app/com.valvesoftware.Steam/.local/share/Steam/steamapps/libraryfolders.vdf"; do
        [ -f "$vdf" ] || continue
        { dirname "$(dirname "$vdf")"; sed -n 's/^[[:space:]]*"path"[[:space:]]*"\(.*\)"/\1/p' "$vdf"; } > "$TMPLIST"
        while IFS= read -r lib; do
            for name in "7 Days To Die" "7 Days to Die Dedicated Server"; do
                if [ -z "$GAME" ] && is_game "$lib/steamapps/common/$name"; then GAME="$lib/steamapps/common/$name"; fi
            done
        done < "$TMPLIST"
    done
fi
if [ -z "$GAME" ]; then
    echo "Can't find 7 Days To Die. Run:  ./build.sh \"/path/to/7 Days To Die\""
    exit 1
fi
if ! is_game "$GAME"; then
    echo "'$GAME' doesn't look like 7 Days To Die (no 7DaysToDie_Data/Managed/Assembly-CSharp.dll)."
    exit 1
fi

echo "Building Attrition against: $GAME"
dotnet build Source -c Release -nologo -v q "-p:GamePath=$GAME"
echo
echo "Done: $(pwd)/Attrition.dll"
echo "Restart the game (or server) to load it."
