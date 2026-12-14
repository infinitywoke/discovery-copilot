#!/usr/bin/env bash
# Dashboard token auth regression test (QR-scan bug 2026-11-27). Usage: tests/token_auth_test.sh <port> <token>
U=http://127.0.0.1:$1; T=$2; f=0
chk(){ [ "$2" = "$3" ] && echo "PASS $1" || { echo "FAIL $1 (got $2, want $3)"; f=1; }; }
chk "no token -> 401" $(curl -s -o /dev/null -w '%{http_code}' $U/) 401
chk "wrong token -> 401" $(curl -s -o /dev/null -w '%{http_code}' "$U/?t=wrong") 401
chk "/?t=TOKEN served directly, no redirect" $(curl -s -o /dev/null -w '%{http_code}' "$U/?t=$T") 200
chk "cookie is SameSite=Lax" $(curl -s -D - -o /dev/null "$U/?t=$T" | grep -ic 'samesite=lax') 1
chk "API with X-DC-Token header only" $(curl -s -o /dev/null -w '%{http_code}' -H "X-DC-Token: $T" $U/api/state) 200
chk "API without token -> 401" $(curl -s -o /dev/null -w '%{http_code}' $U/api/state) 401
chk "POST without CSRF header -> 400" $(curl -s -o /dev/null -w '%{http_code}' -X POST -H "X-DC-Token: $T" $U/api/recording/pause) 400
chk "POST /api/consent without token -> 401" $(curl -s -o /dev/null -w '%{http_code}' -X POST -H "X-Requested-With: dc" -H "Content-Type: application/json" -d '{"recording":true}' $U/api/consent) 401
chk "POST /api/consent without token returns JSON error" $(curl -s -X POST -H "X-Requested-With: dc" -H "Content-Type: application/json" -d '{"recording":true}' $U/api/consent | grep -c 'Access token required') 1
# Session downloads (needs sessions/20990101_000000_dltest with audio/mixed.wav + summary.md; created by the caller)
S=20990101_000000_dltest
chk "sessions list without token -> 401" $(curl -s -o /dev/null -w '%{http_code}' $U/api/sessions) 401
chk "sessions list with token" $(curl -s -H "X-DC-Token: $T" $U/api/sessions | grep -c "$S") 1
chk "file download without token -> 401" $(curl -s -o /dev/null -w '%{http_code}' $U/api/sessions/$S/files/audio/mixed.wav) 401
chk "file download with ?t" $(curl -s -o /dev/null -w '%{http_code}' "$U/api/sessions/$S/files/audio/mixed.wav?t=$T") 200
chk "wav content-type" $(curl -s -D - -o /dev/null "$U/api/sessions/$S/files/audio/mixed.wav?t=$T" | grep -ic '^content-type: audio/wav') 1
chk "content-disposition attachment" $(curl -s -D - -o /dev/null "$U/api/sessions/$S/files/audio/mixed.wav?t=$T" | grep -ic "content-disposition: attachment; filename=${S}_mixed.wav") 1
chk "range request (audio seek) -> 206" $(curl -s -o /dev/null -w '%{http_code}' -H 'Range: bytes=0-1' "$U/api/sessions/$S/files/audio/mixed.wav?t=$T") 206
chk "traversal ..%2F -> 404" $(curl -s -o /dev/null -w '%{http_code}' --path-as-is "$U/api/sessions/$S/files/..%2F..%2FSETUP.md?t=$T") 404
chk "traversal ../ -> not 200" $(curl -s -o /dev/null -w '%{http_code}' --path-as-is "$U/api/sessions/$S/files/../../SETUP.md?t=$T" | sed 's/200/BAD/;s/40[0-9]/4xx/') 4xx
chk "bad session name -> 404" $(curl -s -o /dev/null -w '%{http_code}' "$U/api/sessions/..%2F..%2Fsrc/files/x.md?t=$T") 404
chk "zip download" $(curl -s -o /tmp/dl.zip -w '%{http_code}' "$U/api/sessions/$S/zip?t=$T") 200
chk "zip lists session files" $(python3 -c "import zipfile;print(len(zipfile.ZipFile('/tmp/dl.zip').namelist()))") 2
exit $f
