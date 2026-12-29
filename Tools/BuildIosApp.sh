#!/bin/bash
# Phase 10: builds the iPhone / iPad client. Runs on a Mac with Xcode, the .NET 10 SDK and `dotnet workload install ios`.
#
#   Tools/BuildIosApp.sh simulator              for the simulator (no Apple account needed)
#   Tools/BuildIosApp.sh device "TEAMID"        for a phone, signed with that team's development profile
#
# A phone needs a signing profile for org.zircon.client (or set BUNDLE_ID): in Xcode make an empty iOS app with that bundle
# identifier, choose your team and run it once on the phone. A free account's profile lasts 7 days.
# artifacts/ios/ZirconIOS.dll is the client's version file: with PatchPlatformFolders ios=<artifacts/ios> on the server
# it is let in, and phones update their game files from /patch/ios/.
set -euo pipefail
cd "$(dirname "$0")/.."
kind="${1:-simulator}"; team="${2:-}"; bundle="${BUNDLE_ID:-org.zircon.client}"
case "$kind" in
  simulator) rid="iossimulator-arm64"; [ "$(uname -m)" = "x86_64" ] && rid="iossimulator-x64"; sign=() ;;
  device) rid="ios-arm64"
    [ -n "$team" ] || { echo "Give your Apple team id: Tools/BuildIosApp.sh device TEAMID"; exit 1; }
    sign=("-p:CodesignKey=Apple Development" "-p:CodesignTeamId=$team") ;;
  *) echo "simulator or device?"; exit 1 ;;
esac
dotnet build ClientIOS -c Release -nologo -v q "-p:PhoneRid=$rid" "-p:ApplicationId=$bundle" ${sign[@]+"${sign[@]}"}
app="ClientIOS/bin/Release/net10.0-ios/$rid/ZirconIOS.app"
[ -d "$app" ] || { echo "No app at $app"; exit 1; }
mkdir -p artifacts/ios
if [ "$kind" = device ]; then cp "$app/ZirconIOS.dll" artifacts/ios/; fi
echo "Built $app"
if [ "$kind" = simulator ]; then
  echo "Start it: xcrun simctl boot 'iPhone 16'; open -a Simulator; xcrun simctl install booted '$app'; xcrun simctl launch booted $bundle"
else
  echo "Install it: xcrun devicectl list devices; xcrun devicectl device install app --device <id> '$app'"
fi
