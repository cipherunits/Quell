#!/usr/bin/env bash
set -euo pipefail

VERSION="${1:-1.0.0}"
PROJECT_PATH="${2:-Quell.Android/Quell.Android.csproj}"
DIST_DIR="${3:-dist/android}"

mkdir -p "$DIST_DIR"
DIST_DIR="$(cd "$DIST_DIR" && pwd)"

echo "Building Android APK Package (v$VERSION)..."
echo "Project path: $PROJECT_PATH"
echo "Target dist dir: $DIST_DIR"

dotnet restore "$PROJECT_PATH" \
  -p:IsAndroidApp=true

dotnet publish "$PROJECT_PATH" \
  -c Release \
  --no-restore \
  -p:IsAndroidApp=true \
  -p:AndroidPackageFormat=apk \
  -p:ApplicationVersion=1 \
  -p:ApplicationDisplayVersion="$VERSION"

APK_FILE=$(find "Quell.Android/bin/Release" -name "*-Signed.apk" -o -name "*.apk" 2>/dev/null | head -n 1)

if [ -n "$APK_FILE" ] && [ -f "$APK_FILE" ]; then
  OUTPUT_NAME="Quell-$VERSION-android.apk"
  cp "$APK_FILE" "$DIST_DIR/$OUTPUT_NAME"
  echo "Android APK created successfully at: $DIST_DIR/$OUTPUT_NAME"
else
  echo "ERROR: APK file not found in Quell.Android/bin/Release"
  find "Quell.Android/bin" -type f || true
  exit 1
fi
