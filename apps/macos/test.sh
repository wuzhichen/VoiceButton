#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")"
bash build.sh
xcrun swiftc -swift-version 5 -D VECTOR_TESTS -target arm64-apple-macosx13.0 \
  main.swift AXMetadata.swift IconArt.swift VoiceKeys.swift VoiceDetect.swift VoiceSettings.swift Permissions.swift \
  Tests/GestureVectors.swift Tests/OfflineLab.swift -o build/vector-tests
build/vector-tests --check ../../shared/tests/GestureVectors.json
if [[ "${1:-}" == "--offline-lab" ]]; then
  # A separate accessory test host, without the app's identifier, settings or HID hooks.
  host="$PWD/build/VoiceButtonFixture.app"
  mkdir -p "$host/Contents/MacOS"
  cp build/vector-tests "$host/Contents/MacOS/Fixture"
  plist="$host/Contents/Info.plist"
  plutil -create xml1 "$plist"
  plutil -insert CFBundleIdentifier -string local.voicebutton.tests.fixture "$plist"
  plutil -insert CFBundleExecutable -string Fixture "$plist"
  plutil -insert CFBundlePackageType -string APPL "$plist"
  plutil -insert LSUIElement -bool YES "$plist"
  codesign -f -s - "$host"
  build/vector-tests --check --offline-lab "$host"
fi
