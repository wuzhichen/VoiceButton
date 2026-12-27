#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")"
bash build.sh
xcrun swiftc -swift-version 5 -D VECTOR_TESTS -target arm64-apple-macosx13.0 \
  main.swift IconArt.swift VoiceKeys.swift VoiceDetect.swift VoiceSettings.swift Permissions.swift \
  Tests/GestureVectors.swift -o build/vector-tests
build/vector-tests --check ../../shared/tests/GestureVectors.json
