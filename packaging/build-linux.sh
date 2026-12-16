#!/usr/bin/env bash
set -euo pipefail

PROJECT_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)"
BUILD_DIR="$(mktemp -d)"
APP_DIR="$BUILD_DIR/FreebieClaimer.AppDir"
PUBLISH_DIR="$APP_DIR/usr/lib/freebieclaimer"
OUTPUT_DIR="${OUTPUT_DIR:-$PROJECT_DIR/artifacts/appimage}"
OUTPUT_FILE="$OUTPUT_DIR/FreebieClaimer-x86_64.AppImage"

cleanup() {
    rm -rf -- "$BUILD_DIR"
}
trap cleanup EXIT

if [[ "$(uname -s)" != "Linux" || "$(uname -m)" != "x86_64" ]]; then
    echo "AppImage packaging currently supports Linux x86_64 only." >&2
    exit 1
fi

if ! command -v dotnet >/dev/null 2>&1; then
    echo ".NET 10 SDK is required to build the AppImage." >&2
    exit 1
fi

if ! command -v appimagetool >/dev/null 2>&1; then
    echo "appimagetool is required. Install it from the AppImageKit project." >&2
    exit 1
fi

mkdir -p "$PUBLISH_DIR" "$APP_DIR/usr/share/icons/hicolor/256x256/apps" "$OUTPUT_DIR"

dotnet publish "$PROJECT_DIR/FreebieClaimer.csproj" \
    --configuration Release \
    --runtime linux-x64 \
    --self-contained true \
    --output "$PUBLISH_DIR"

cat > "$APP_DIR/AppRun" <<'EOF'
#!/usr/bin/env sh
APPDIR="$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)"
exec "$APPDIR/usr/lib/freebieclaimer/FreebieClaimer" "$@"
EOF
chmod 755 "$APP_DIR/AppRun"

install -m 644 "$PROJECT_DIR/Assets/app_icon.png" \
    "$APP_DIR/usr/share/icons/hicolor/256x256/apps/freebieclaimer.png"
install -m 644 "$PROJECT_DIR/Assets/app_icon.png" "$APP_DIR/freebieclaimer.png"
install -m 644 "$PROJECT_DIR/Assets/app_icon.png" "$APP_DIR/.DirIcon"
cat > "$APP_DIR/freebieclaimer.desktop" <<'EOF'
[Desktop Entry]
Type=Application
Name=Freebie Claimer
Comment=Find and claim free games from gaming stores
Exec=AppRun
Icon=freebieclaimer
Terminal=false
Categories=Game;
EOF

chmod -R a+rX "$APP_DIR"
ARCH=x86_64 appimagetool "$APP_DIR" "$OUTPUT_FILE"
echo "AppImage created: $OUTPUT_FILE"