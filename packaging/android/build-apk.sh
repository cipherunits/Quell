#!/usr/bin/env bash
set -euo pipefail

VERSION="${1:-1.0.0}"
PROJECT_PATH="${2:-Quell.Android/Quell.Android.csproj}"
DIST_DIR="${3:-dist/android}"
RID="${4:-android-arm64}"

mkdir -p "$DIST_DIR"
DIST_DIR="$(cd "$DIST_DIR" && pwd)"

echo "Building Android APK Package (v$VERSION, RID=$RID)..."
echo "Project path: $PROJECT_PATH"
echo "Target dist dir: $DIST_DIR"

LOG_FILE="android-publish.log"
rm -f "$LOG_FILE"

if ! dotnet publish "$PROJECT_PATH" \
  -c Release \
  -r "$RID" \
  -p:IsAndroidApp=true \
  -p:AndroidPackageFormat=apk \
  -p:ApplicationVersion=1 \
  -p:ApplicationDisplayVersion="$VERSION" \
  > "$LOG_FILE" 2>&1; then
  cat "$LOG_FILE"
  LAST_ERRORS=$(grep -iE "error|fatal|exception|NETSDK" "$LOG_FILE" | tail -n 15 | tr '\n' ' ')
  echo "::error::Android publish failed: $LAST_ERRORS"
  exit 1
fi

cat "$LOG_FILE"

APK_FILE=$(find "Quell.Android/bin/Release" -type f -name "*-Signed.apk" 2>/dev/null | head -n 1 || true)
if [ -z "$APK_FILE" ]; then
  APK_FILE=$(find "Quell.Android/bin/Release" -type f -name "*.apk" 2>/dev/null | head -n 1 || true)
fi

if [ -n "$APK_FILE" ] && [ -f "$APK_FILE" ]; then
  OUTPUT_NAME="Quell-$VERSION-android.apk"
  cp "$APK_FILE" "$DIST_DIR/$OUTPUT_NAME"
  echo "Android APK created successfully at: $DIST_DIR/$OUTPUT_NAME"
else
  echo "::error::APK file not found in Quell.Android/bin/Release"
  find "Quell.Android/bin" -type f || true
  exit 1
fi
