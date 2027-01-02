#!/usr/bin/env bash
# Maintainer task only. The .NET build uses the checked-in offline resources.
set -euo pipefail
out=$(cd "$(dirname "$0")" && pwd)
tmp=$(mktemp -d)
cd "$tmp"
rev=65a3d0e7f77a2faa8b8b18348f9e292b85ac0460
curl -fsSL "https://codeload.github.com/WU6P/VOA/tar.gz/$rev" | tar xz --strip-components=1
cp "$out/point.js" .
# Use the JS host's standard math functions in place of the V8 emulation layer.
echo 'export const {acos,asin,atan,atan2,cos,exp,log,log10,pow,sin,tan}=Math;' >engine/libm.js
npx --yes esbuild@0.25.12 point.js --bundle --global-name=VOA --outfile=voa.js
gzip -n -9c voa.js > "$out/voa.js.gz"
gzip -n -9c data/coeffs.json > "$out/coeffs.json.gz"
jq 'with_entries(select(.key=="samples/sample.23" or .key=="samples/sample.22" or .key=="default/isotrope"))' data/antennas.json > "$out/antennas.json"
# Keep the separate native engine notices when refreshing the port.
sed -n '/^Native forecast engine notices/,$p' "$out/VOA-LICENSE.txt" > native-notices
test -s native-notices
{ cat LICENSE; echo; cat native-notices; } > "$out/VOA-LICENSE.txt"
