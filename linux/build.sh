#!/bin/bash
# Builds the Linux app and packs it as bin/RomCon-x86_64.AppImage.
#
# Needs the .NET 10 SDK (set DOTNET to its dotnet if it isn't on the PATH), curl, and an x86-64 Linux to run
# appimagetool on. appimagetool and the AppImage runtime are downloaded into build/ the first time.
set -euo pipefail

here="$(cd "$(dirname "$0")" && pwd)"
cd "$here"

dotnet="${DOTNET:-dotnet}"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 AVALONIA_TELEMETRY_OPTOUT=1

version="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' RomCon.csproj | head -1)"
appdir="build/AppDir"
lib="$appdir/usr/lib/romcon"
out="bin/RomCon-x86_64.AppImage"

echo "Building RomCon $version"
rm -rf "$appdir"
mkdir -p "$lib" bin

# Self-contained, so the AppImage runs without .NET installed. The build's own files go under build/, apart from a
# build on Windows of the same folder.
"$dotnet" publish RomCon.csproj -c Release -r linux-x64 --self-contained \
    --artifacts-path build/artifacts -o "$lib" -p:UseAppHost=true

# Small X libraries some systems leave out, used only where the system has none (see Program.UseBundledLibraries):
# libICE and libSM, without which Avalonia won't start, and libXtst for typing on X11. Taken from this machine, or
# from its distribution's packages if it doesn't have them installed.
fallback="$lib/fallback"
mkdir -p "$fallback"
libs="libICE.so.6 libSM.so.6 libXtst.so.6"
for so in $libs; do
    path="$(/sbin/ldconfig -p 2>/dev/null | awk -v n="$so" '$1 == n && /x86-64/ { print $NF; exit }')"
    [ -n "$path" ] && cp -L "$path" "$fallback/$so"
done
missing=""
for so in $libs; do [ -f "$fallback/$so" ] || missing="$missing $so"; done
if [ -n "$missing" ] && command -v apt-get >/dev/null && command -v dpkg >/dev/null; then
    debs="$(mktemp -d)"
    (cd "$debs" && apt-get download libice6 libsm6 libxtst6 >/dev/null && for d in *.deb; do dpkg -x "$d" root; done)
    for so in $missing; do
        found="$(find "$debs/root" -name "$so*" -type f | head -1)"
        [ -n "$found" ] && cp -L "$found" "$fallback/$so"
    done
    rm -rf "$debs"
fi
for so in $libs; do [ -f "$fallback/$so" ] || echo "Warning: couldn't bundle $so." >&2; done

# AppRun starts RomCon from inside the mounted AppImage.
cat > "$appdir/AppRun" <<'EOF'
#!/bin/sh
here="$(dirname "$(readlink -f "$0")")"
exec "$here/usr/lib/romcon/RomCon" "$@"
EOF
chmod +x "$appdir/AppRun"

cat > "$appdir/romcon.desktop" <<EOF
[Desktop Entry]
Type=Application
Name=RomCon
GenericName=Phone remote control
Comment=Control this PC from your Android phone
Exec=RomCon
Icon=romcon
Terminal=false
Categories=Utility;Network;RemoteAccess;
Keywords=remote;phone;android;trackpad;mouse;keyboard;media;
StartupWMClass=romcon
X-AppImage-Version=$version
EOF

install -Dm644 assets/romcon.png "$appdir/romcon.png"
ln -sf romcon.png "$appdir/.DirIcon"
install -Dm644 assets/romcon.png "$appdir/usr/share/icons/hicolor/256x256/apps/romcon.png"
install -Dm644 assets/romcon.svg "$appdir/usr/share/icons/hicolor/scalable/apps/romcon.svg"
install -Dm644 "$appdir/romcon.desktop" "$appdir/usr/share/applications/romcon.desktop"
install -Dm644 ../LICENSE "$appdir/usr/share/doc/romcon/LICENSE" 2>/dev/null || true
install -Dm644 assets/fonts/Selawik-LICENSE.txt "$appdir/usr/share/doc/romcon/Selawik-LICENSE.txt"
install -Dm644 assets/fonts/CascadiaCode-LICENSE.txt "$appdir/usr/share/doc/romcon/CascadiaMono-LICENSE.txt"

# appimagetool and the runtime it puts at the front of the AppImage.
fetch() {
    local url="$1" file="$2"
    [ -s "$file" ] && return 0
    echo "Downloading $(basename "$file")"
    # Resumed if the connection drops part way.
    for _ in 1 2 3 4 5 6 7 8 9 10; do
        curl -fsSL -C - -o "$file.part" "$url" && break
        sleep 1
    done
    mv "$file.part" "$file"
    chmod +x "$file"
}
tool="${APPIMAGETOOL:-build/appimagetool-x86_64.AppImage}"
runtime="${APPIMAGE_RUNTIME:-build/runtime-x86_64}"
fetch https://github.com/AppImage/appimagetool/releases/download/continuous/appimagetool-x86_64.AppImage "$tool"
fetch https://github.com/AppImage/type2-runtime/releases/download/continuous/runtime-x86_64 "$runtime"

rm -f "$out"
# Extracted rather than mounted, so it also works where FUSE isn't available (containers, WSL).
ARCH=x86_64 VERSION="$version" APPIMAGE_EXTRACT_AND_RUN=1 "$tool" --no-appstream --runtime-file "$runtime" "$appdir" "$out"
echo "Built $out"
