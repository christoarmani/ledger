#!/bin/sh
# Builds the throwaway prototype into a small .app (so it has a bundle id) and opens it.
set -e
cd "$(dirname "$0")"
swift build -c release
APP=.build/RegisterPrototype.app
mkdir -p "$APP/Contents/MacOS"
cp .build/release/RegisterPrototype "$APP/Contents/MacOS/"
cat > "$APP/Contents/Info.plist" <<PL
<?xml version="1.0" encoding="UTF-8"?>
<plist version="1.0"><dict>
<key>CFBundleIdentifier</key><string>com.christoarmani.ledger.registerprototype</string>
<key>CFBundleExecutable</key><string>RegisterPrototype</string>
<key>CFBundleName</key><string>RegisterPrototype</string>
<key>CFBundlePackageType</key><string>APPL</string>
</dict></plist>
PL
"$APP/Contents/MacOS/RegisterPrototype" "${1:-30000}"
