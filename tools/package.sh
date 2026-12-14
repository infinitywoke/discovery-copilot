#!/usr/bin/env bash
# Build the laptop deploy ZIP from source. NEVER includes private data:
#   context/ (real client context + the private research pack context/research/pack_v1/), sessions/ (recordings,
#   transcripts), profile/ (personal feedback), build output, credentials, audio.
# Usage: tools/package.sh <out.zip>
set -euo pipefail
cd "$(dirname "$0")/.."
OUT=${1:?usage: tools/package.sh out.zip}
rm -f "$OUT"
find . -type f \
  -not -path './context/*' -not -path './sessions/*' -not -path './profile/*' \
  -not -path '*/bin/*' -not -path '*/obj/*' -not -path './.vs/*' -not -path '*/pack_v1/*' \
  -not -name '*.wav' -not -name '*.mp3' -not -name '*.m4a' -not -name '*.env' -not -name '.env' \
  -not -name 'config.local.json' -not -name '.devspend.json' -not -name '*.pfx' -not -name '*.key' -not -name '*.zip' \
  -not -name '*.user' | sed 's|^\./||' | sort > /tmp/dc_pkg_list.txt
# guard: refuse if anything private slipped in
if grep -Ei '^(context|sessions|profile)/|pack_v1|research/' /tmp/dc_pkg_list.txt; then echo "REFUSED: private path in package list" >&2; exit 1; fi
python3 -c 'import sys,zipfile
with zipfile.ZipFile(sys.argv[1],"w",zipfile.ZIP_DEFLATED) as z:
    [z.write(l.strip()) for l in open("/tmp/dc_pkg_list.txt") if l.strip()]' "$OUT"
echo "$(wc -l < /tmp/dc_pkg_list.txt) files -> $OUT"
