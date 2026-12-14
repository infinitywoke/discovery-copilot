#!/usr/bin/env bash
# Phone-viewport (412 px) screenshots of the calm live view and the after view, using the FICTIONAL eval
# conversation, the offline mock engine and the fictional sample context (no network, no real data).
# Usage: tests/screenshots.sh [port]   (Linux box; needs dotnet build output + headless Chromium)
set -u
cd "$(dirname "$0")/.."
PORT=${1:-8864}; OUT=docs/screenshots; mkdir -p $OUT
CHROME=${CHROME:-/opt/ungoogled-chromium/chrome}
DLL=src/DiscoveryCopilot/bin/Debug/net8.0/DiscoveryCopilot.dll
LOG=$(mktemp)
nohup dotnet $DLL replay samples/eval_conversation_02.json --sample-context --speed 2 --port $PORT --no-browser > $LOG 2>&1 &
PID=$!; sleep 4
TOK=$(grep -o 't=[A-Za-z0-9_-]*' $LOG | head -1 | cut -c3-)   # never printed
H=(-H "X-DC-Token: $TOK" -H "X-Requested-With: dc" -H "Content-Type: application/json")
U="http://127.0.0.1:$PORT"
shot(){ timeout 15 $CHROME --headless=new --no-sandbox --disable-gpu --hide-scrollbars --window-size=$2 --timeout=3000 --screenshot=$OUT/$1 "$U/?t=$TOK$3" >/dev/null 2>&1; pkill -f ungoogled-chromium; echo "  $OUT/$1"; }
state(){ curl -s -H "X-DC-Token: $TOK" $U/api/state | python3 -c "$1"; }
shot 01_prepare.png 412,1100 ""
curl -s "${H[@]}" -d '{"display":"shadow"}' $U/api/prefs >/dev/null
shot 01b_prepare_shadow.png 412,1100 ""
curl -s "${H[@]}" -d '{"display":"live"}' $U/api/prefs >/dev/null
curl -s "${H[@]}" -d '{"recording":true,"externalAi":true,"note":"fictional replay for screenshots"}' $U/api/consent >/dev/null
sleep 30; shot 02_live_listening.png 412,915 ""            # calm: silence while the story is told
curl -s "${H[@]}" -d '{"sensitivity":"balanced"}' $U/api/prefs >/dev/null
for i in $(seq 1 40); do
  k=$(state 'import json,sys;d=json.load(sys.stdin);s=[x["display"]["kind"] for x in d["suggestions"] if x["display"]["shown"]];print(s[-1] if s else "")')
  [ "$k" = "clarification" ] && break; sleep 2
done
shot 03_live_clarification_balanced.png 412,915 ""
sleep 4; shot 04_live_expanded_threads_feedback_more.png 412,1500 "#expanded"
curl -s "${H[@]}" -d '{"kind":"interesting_moment"}' $U/api/feedback >/dev/null
sleep 6; curl -s "${H[@]}" -d '{}' $U/api/suggestions/refresh >/dev/null; sleep 1
shot 05_live_question_on_request.png 412,915 ""
curl -s "${H[@]}" -d '{"muted":true}' $U/api/cues/mute >/dev/null; sleep 1
shot 08_live_muted.png 412,915 ""
curl -s "${H[@]}" -d '{"muted":false}' $U/api/cues/mute >/dev/null
for i in $(seq 1 90); do d=$(state 'import json,sys;print(json.load(sys.stdin)["status"]["elapsedSec"])'); [ "${d%.*}" -ge 408 ] && break; sleep 2; done
curl -s "${H[@]}" -d '{"kind":"flowed_naturally"}' $U/api/feedback >/dev/null
curl -s "${H[@]}" -d '{}' $U/api/recording/stop >/dev/null; sleep 1
shot 06_after_account.png 412,915 ""
shot 07_after_account_full.png 412,3800 ""
shot 09_after_cues.png 412,2000 "#cues"
kill $PID 2>/dev/null; rm -f $LOG
