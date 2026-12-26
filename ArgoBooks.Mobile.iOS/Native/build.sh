#!/usr/bin/env bash
# Builds the Swift parts of the iPhone app (widgets, share screen, widget bridge) into Native/build, where the app's own build picks them up.
#   bash ArgoBooks.Mobile.iOS/Native/build.sh <version> <build number> [simulator]
# Signed builds set APPLE_TEAM_ID, WIDGETS_PROFILE and SHARE_PROFILE to the provisioning profile names, and KEYCHAIN to the signing keychain.
set -euo pipefail

VERSION="${1:?version, such as 1.0.0}"
BUILD="${2:?build number}"
HERE="$(cd "$(dirname "$0")" && pwd)"
cd "$HERE"

command -v xcodegen >/dev/null || brew install xcodegen
xcodegen generate --spec project.yml --quiet

sdk=iphoneos
[ "${3:-}" = "simulator" ] && sdk=iphonesimulator
signing=(CODE_SIGNING_ALLOWED=NO CODE_SIGNING_REQUIRED=NO)
if [ -n "${WIDGETS_PROFILE:-}" ] && [ "$sdk" = "iphoneos" ]; then
  signing=(DEVELOPMENT_TEAM="$APPLE_TEAM_ID" CODE_SIGN_IDENTITY="Apple Distribution"
    WIDGETS_PROFILE="$WIDGETS_PROFILE" SHARE_PROFILE="$SHARE_PROFILE" OTHER_CODE_SIGN_FLAGS="--keychain $KEYCHAIN")
fi

rm -rf build
for target in ArgoBooksWidgets ArgoBooksShare ArgoBooksBridge; do
  xcodebuild -project ArgoBooksNative.xcodeproj -target "$target" -configuration Release -sdk "$sdk" \
    SYMROOT="$HERE/build" MARKETING_VERSION="$VERSION" CURRENT_PROJECT_VERSION="$BUILD" \
    "${signing[@]}" build | tail -n 20
done
ls -la "build/Release-$sdk"
