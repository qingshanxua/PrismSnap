#!/usr/bin/env bash
set -euo pipefail

# Package PrismSnap.Mac dotnet publish output into a macOS PrismSnap.app bundle and ZIP archive.
# Usage: ./scripts/package-macos.sh <rid: osx-arm64|osx-x64> <version: e.g. v2.0.0> <out_dir>

RID="${1:?Usage: package-macos.sh <osx-arm64|osx-x64> <version> <out_dir>}"
VERSION="${2:-v2.0.0}"
OUT_DIR="${3:-dist}"

REPO_ROOT="$(cd "$(dirname "$0")/.." && pwd)"
PROJECT="$REPO_ROOT/src/PrismSnap.Mac/PrismSnap.Mac.csproj"
PUBLISH_DIR="$REPO_ROOT/out/publish-$RID"
APP_BUNDLE="$REPO_ROOT/out/bundle-$RID/PrismSnap.app"
ARCH_TAG="macos-arm64"
if [[ "$RID" == "osx-x64" ]]; then
  ARCH_TAG="macos-x64"
fi

rm -rf "$PUBLISH_DIR" "$APP_BUNDLE"
mkdir -p "$OUT_DIR"

dotnet publish "$PROJECT" \
  -c Release \
  -r "$RID" \
  --self-contained true \
  -p:PublishSingleFile=false \
  -p:DebugType=None \
  -o "$PUBLISH_DIR"

mkdir -p "$APP_BUNDLE/Contents/MacOS" "$APP_BUNDLE/Contents/Resources"
cp -R "$PUBLISH_DIR/"* "$APP_BUNDLE/Contents/MacOS/"
chmod +x "$APP_BUNDLE/Contents/MacOS/PrismSnap.Mac"

CLEAN_VER="${VERSION#v}"
cat > "$APP_BUNDLE/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key>
  <string>PrismSnap</string>
  <key>CFBundleDisplayName</key>
  <string>棱镜截图 PrismSnap</string>
  <key>CFBundleIdentifier</key>
  <string>com.qingshanxua.prismsnap</string>
  <key>CFBundleVersion</key>
  <string>${CLEAN_VER}</string>
  <key>CFBundleShortVersionString</key>
  <string>${CLEAN_VER}</string>
  <key>CFBundlePackageType</key>
  <string>APPL</string>
  <key>CFBundleExecutable</key>
  <string>PrismSnap.Mac</string>
  <key>LSMinimumSystemVersion</key>
  <string>12.0</string>
  <key>NSHighResolutionCapable</key>
  <true/>
  <key>NSScreenCaptureUsageDescription</key>
  <string>PrismSnap needs Screen Recording permission to capture screenshots and record your screen.</string>
</dict>
</plist>
PLIST

cp "$REPO_ROOT/LICENSE" "$APP_BUNDLE/Contents/Resources/LICENSE" 2>/dev/null || true
cp "$REPO_ROOT/src/PrismSnap.Windows/NOTICE.txt" "$APP_BUNDLE/Contents/Resources/NOTICE.txt" 2>/dev/null || true

ZIP_NAME="PrismSnap-${VERSION}-${ARCH_TAG}.zip"
ZIP_PATH="$OUT_DIR/$ZIP_NAME"
rm -f "$ZIP_PATH"

(cd "$(dirname "$APP_BUNDLE")" && ditto -c -k --sequesterRsrc --keepParent "PrismSnap.app" "$ZIP_PATH")
shasum -a 256 "$ZIP_PATH"
