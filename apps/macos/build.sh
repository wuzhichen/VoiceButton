#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")"
APP="$PWD/build/VoiceButton.app"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
plutil -lint Info.plist
mkdir -p build/VoiceButton.iconset
xcrun swiftc IconArt.swift MakeIcons.swift -o build/make-icons
build/make-icons
cp build/VoiceButton.icns "$APP/Contents/Resources/VoiceButton.icns"
cp Info.plist "$APP/Contents/Info.plist"
xcrun swiftc -swift-version 5 -O -target arm64-apple-macosx13.0 main.swift AXMetadata.swift IconArt.swift VoiceKeys.swift VoiceDetect.swift VoiceSettings.swift Permissions.swift -o "$APP/Contents/MacOS/VoiceButton"
codesign -f -s - --identifier local.voicebutton.mac "$APP"
codesign --verify --strict --verbose=2 "$APP"
"$APP/Contents/MacOS/VoiceButton" --check
