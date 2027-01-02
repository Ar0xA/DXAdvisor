#!/bin/bash
# Run from the repository root on Apple Silicon after publishing osx-arm64.
set -euo pipefail
app="DX Advisor.app"
bin="$app/Contents/MacOS/DXAdvisor"
plist="$app/Contents/Info.plist"
archive="dist/DXAdvisor-osx-arm64.zip"
test "$(uname -m)" = arm64
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources" dist
cp package/DXAdvisor "$bin"
chmod +x "$bin"
test "$(lipo "$bin" -archs)" = arm64
cp LICENSE readme.md package/VOA-LICENSE.txt "$app/Contents/Resources/"
version=$(dotnet msbuild DXAdvisor.csproj -getProperty:Version)
number=${version%%-*}
cat > "$plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key><string>DX Advisor</string>
  <key>CFBundleDisplayName</key><string>DX Advisor</string>
  <key>CFBundleExecutable</key><string>DXAdvisor</string>
  <key>CFBundleIdentifier</key><string>com.ar0xa.dxadvisor</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleVersion</key><string>$number</string>
  <key>CFBundleShortVersionString</key><string>$number</string>
  <key>NSHighResolutionCapable</key><true/>
</dict>
</plist>
PLIST
plutil -lint "$plist"
codesign --force --sign - "$app"
ditto -c -k --keepParent "$app" "$archive"

# Verify the extracted copy, including the Finder bundle and executable permissions.
testdir=$(mktemp -d)
ditto -x -k "$archive" "$testdir"
codesign --verify --deep --strict "$testdir/$app"
"$testdir/$bin" --self-test
"$testdir/$bin" >"$testdir/launch.log" 2>&1 &
pid=$!
sleep 8
if ! kill -0 "$pid"; then
    cat "$testdir/launch.log"
    exit 1
fi
kill "$pid"
wait "$pid" || true
