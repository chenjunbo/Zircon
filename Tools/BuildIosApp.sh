#!/bin/bash
# Phase 10: builds the iPhone / iPad client. Runs on a Mac with Xcode 26.6 (the iOS 26.5 SDK takes no other), the .NET 10 SDK
# and `dotnet workload install ios`.
#
#   Tools/BuildIosApp.sh simulator              for the simulator (no Apple account needed)
#   Tools/BuildIosApp.sh device ["IDENTITY"]    for a phone; IDENTITY picks one of several certificates, as
#                                               `security find-identity -v -p codesigning` prints it
#
# A phone needs a signing profile for org.zircon.client (or set BUNDLE_ID): in Xcode make an empty iOS app with that bundle
# identifier, choose your team and run it once on the phone. A free account's profile lasts 7 days.
# artifacts/ios/ZirconIOS.dll is the client's version file: with PatchPlatformFolders ios=<artifacts/ios> on the server
# it is let in, and phones update their game files from /patch/ios/. The simulator's file is another one, in
# artifacts/ios-sim: add ios-sim=<artifacts/ios-sim> too, or the server refuses the simulator as a wrong version.
set -euo pipefail
cd "$(dirname "$0")/.."
kind="${1:-simulator}"; identity="${2:-Apple Development}"; bundle="${BUNDLE_ID:-org.zircon.client}"
case "$kind" in
  simulator) out=artifacts/ios-sim; sign=()
    if [ "$(uname -m)" = "x86_64" ]; then rid="iossimulator-x64"; else rid="iossimulator-arm64"; fi ;;
  device) out=artifacts/ios; rid="ios-arm64"; sign=("-p:CodesignKey=$identity") ;;
  *) echo "simulator or device?"; exit 1 ;;
esac
xcode="$(xcodebuild -version | sed -n 1p)"
[ "$xcode" = "Xcode 26.6" ] || echo "Note: $xcode is chosen; the iOS 26.5 SDK asks for Xcode 26.6 (xcode-select picks another one)."
dotnet build ClientIOS -c Release -nologo -v q "-p:PhoneRid=$rid" "-p:ApplicationId=$bundle" ${sign[@]+"${sign[@]}"}
app="ClientIOS/bin/Release/net10.0-ios26.5/$rid/ZirconIOS.app"
[ -d "$app" ] || { echo "No app at $app"; exit 1; }
mkdir -p "$out"
cp "$app/ZirconIOS.dll" "$out/"
echo "Built $app"
if [ "$kind" = simulator ]; then
  echo "Start it: xcrun simctl boot 'iPhone 16'; open -a Simulator; xcrun simctl install booted '$app'; xcrun simctl launch booted $bundle"
else
  echo "Install it: xcrun devicectl list devices; xcrun devicectl device install app --device <id> '$app'"
fi
