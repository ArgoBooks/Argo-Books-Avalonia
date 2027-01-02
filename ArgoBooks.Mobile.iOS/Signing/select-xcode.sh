#!/usr/bin/env bash
# Switches to the Xcode the installed .NET for iOS was made for; its first two version numbers match Xcode's.
set -euo pipefail

root="${DOTNET_ROOT:-$(dirname "$(readlink -f "$(command -v dotnet)")")}"
pack="$(find "$root/packs" -maxdepth 2 -path '*Microsoft.iOS.Sdk.net10.0_*' -mindepth 2 -type d | sort -V | tail -1)"
[ -n "$pack" ] || { echo "::error::The iOS workload is not installed under $root/packs"; exit 1; }
version="$(basename "$pack")"
wanted="$(echo "$version" | cut -d. -f1-2)"
echo ".NET for iOS $version wants Xcode $wanted"

ls -d /Applications/Xcode*.app
xcode=""
for candidate in "/Applications/Xcode_$wanted.app" /Applications/Xcode_"$wanted".[0-9]*.app /Applications/Xcode_"$wanted"_*.app; do
  if [ -d "$candidate" ]; then
    xcode="$candidate"
    break
  fi
done
[ -n "$xcode" ] || { echo "::error title=No matching Xcode::This runner has no Xcode $wanted for .NET for iOS $version"; exit 1; }
sudo xcode-select -s "$xcode/Contents/Developer"
xcodebuild -version
