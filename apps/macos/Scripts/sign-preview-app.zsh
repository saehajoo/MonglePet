#!/bin/zsh
# Local integrity seal only. Never use this on a Developer ID archive.
set -euo pipefail
app=${1:?expected a staged Preview app}
framework="$app/Contents/Frameworks/Sparkle.framework"
helpers="$framework/Versions/Current"
details=$(codesign -dvv "$app" 2>&1 || true)
if [[ "$details" == *"Authority="* ]]; then
    print -u2 "Refusing to replace a distribution signature."
    exit 1
fi
for helper in "$helpers"/XPCServices/*.xpc "$helpers/Autoupdate" "$helpers/Updater.app"; do
    codesign --force --sign - --preserve-metadata=entitlements,flags "$helper"
done
codesign --force --sign - "$framework"
codesign --force --sign - "$app"
codesign --verify --deep --strict --all-architectures --verbose=2 "$app"
