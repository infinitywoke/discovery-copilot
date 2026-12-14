#!/usr/bin/env bash
# Pre-publication scan: secrets, private IPs, private client terms.
# Usage: tools/privacy_scan.sh [terms_file]
# terms_file: one regex per line with client-specific names/places. Keep it OUTSIDE the repository.
set -u
cd "$(dirname "$0")/.."
TERMS=${1:-${PRIVACY_TERMS_FILE:-}}
rc=0
hit(){ echo "HIT [$1]"; echo "$2" | head -20; rc=1; }
G(){ grep -rnIE --exclude-dir=.git --exclude-dir=bin --exclude-dir=obj --exclude=privacy_scan.sh "$@" . ; }
out=$(G 'sk-(proj-)?[A-Za-z0-9_-]{16,}' | grep -v 'sk-proj-abcdefghijklmnop123'); [ -n "$out" ] && hit "OpenAI-style key" "$out"
out=$(G 'OPENAI_API_KEY *= *[^ <"$%]+' ); [ -n "$out" ] && hit "key assignment" "$out"
out=$(G '(ghp_|github_pat_|AKIA|xox[bp]-)[A-Za-z0-9_]{10,}'); [ -n "$out" ] && hit "other token" "$out"
out=$(G '\b192\.168\.[0-9]+\.[0-9]+\b'); [ -n "$out" ] && hit "192.168 LAN IP" "$out"
out=$(G 'C:\\Users\\[A-Za-z]'); [ -n "$out" ] && hit "user profile path" "$out"
out=$(find . -type f \( -iname '*.wav' -o -iname '*.mp3' -o -iname '*.m4a' -o -name 'config.local.json' -o -name '.env' \) -not -path './.git/*'); [ -n "$out" ] && hit "private file types" "$out"
for d in context/research sessions profile; do [ -d "$d" ] && [ -n "$(ls -A $d 2>/dev/null)" ] && hit "private folder present" "$d"; done
for f in context/client_summary.md context/prior_call_summary.md context/session_objectives.md context/keywords.txt; do [ -e "$f" ] && hit "private context file" "$f"; done
if [ -n "$TERMS" ] && [ -f "$TERMS" ]; then
  while IFS= read -r t; do [ -z "$t" ] && continue; case "$t" in \#*) continue;; esac
    out=$(G -i "$t"); [ -n "$out" ] && hit "private term" "$(echo "$out" | sed -E "s/$t/<TERM>/Ig")"
  done < "$TERMS"
  echo "private terms checked: $(grep -cvE '^(#|$)' "$TERMS")"
else echo "NOTE: no private terms file given; only generic checks ran"; fi
[ $rc -eq 0 ] && echo "privacy scan: CLEAN" || echo "privacy scan: HITS FOUND"
exit $rc
