#!/bin/bash
# Phase 10: builds the iPhone / iPad client. Runs on a Mac with Xcode, the .NET 10 SDK and `dotnet workload install ios`
# (.NET for iOS 26.4, which asks for Xcode 26.4). With another Xcode the version check is skipped: fine for the simulator
# (tested with Xcode 27.3 on an iOS 26.3 simulator), but a phone on iOS 27 opens no app linked with the iOS 27 SDK
# unless it starts through UIScene, which SDL 2 does not: for phones use Xcode 26.4.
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
check=()
if [ "$xcode" != "Xcode 26.4" ]; then
  echo "Note: $xcode is chosen, .NET for iOS asks for Xcode 26.4: building without that check."
  [ "$kind" = device ] && echo "Note: phones on iOS 27 will not open this build (no UIScene); use Xcode 26.4 for them."
  check=("-p:ValidateXcodeVersion=false")
fi
# Always from the start, like Android's: the incremental build kept an app manifest from an older Info.plist, and once an
# AOT module out of date with its dependencies, which crashed the app at start ("Failed to load AOT module").
rm -rf "ClientIOS/bin/Release/net10.0-ios26.4/$rid" "ClientIOS/obj/Release/net10.0-ios26.4/$rid"
dotnet build ClientIOS -c Release -nologo -v q "-p:PhoneRid=$rid" "-p:ApplicationId=$bundle" ${sign[@]+"${sign[@]}"} ${check[@]+"${check[@]}"}
app="ClientIOS/bin/Release/net10.0-ios26.4/$rid/ZirconIOS.app"
[ -d "$app" ] || { echo "No app at $app"; exit 1; }
mkdir -p "$out"
cp "$app/ZirconIOS.dll" "$out/"
echo "Built $app"
if [ "$kind" = simulator ]; then
  echo "Start it: xcrun simctl boot 'iPhone 17'; open -a Simulator; xcrun simctl install booted '$app'; xcrun simctl launch booted $bundle"
  echo "Game files: copy Data, Map, Sound into \$(xcrun simctl get_app_container booted $bundle data)/Documents (cp -c clones them for free)."
  echo "To skip the start screen with the saved server: SIMCTL_CHILD_ZIRCON_AUTOPLAY=1 xcrun simctl launch booted $bundle"
else
  echo "Install it: xcrun devicectl list devices; xcrun devicectl device install app --device <id> '$app'"
fi
