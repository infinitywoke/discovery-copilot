#!/usr/bin/env bash
# Conversation-layer API + reconnect regression test. Usage: tests/conversation_api_test.sh <port> <token> [stop]
# With "stop" as the third argument it also stops the session and checks the downloads ZIP contains cues.csv.
# Run against a replay server (mock AI, fictional data) AFTER consent was posted and while it is recording.
U=http://127.0.0.1:$1; T=$2; f=0
chk(){ [ "$2" = "$3" ] && echo "PASS $1" || { echo "FAIL $1 (got $2, want $3)"; f=1; }; }
H=(-H "X-DC-Token: $T" -H "X-Requested-With: dc" -H "Content-Type: application/json")
code(){ curl -s -o /dev/null -w '%{http_code}' "$@"; }
chk "feedback without token -> 401" $(code -X POST -H "X-Requested-With: dc" -d '{"kind":"rushed"}' $U/api/feedback) 401
chk "feedback without CSRF header -> 400" $(code -X POST -H "X-DC-Token: $T" -d '{"kind":"rushed"}' $U/api/feedback) 400
chk "feedback unknown kind -> 400" $(code -X POST "${H[@]}" -d '{"kind":"angry_client"}' $U/api/feedback) 400
chk "feedback tap -> 200" $(code -X POST "${H[@]}" -d '{"kind":"interesting_moment"}' $U/api/feedback) 200
chk "prefs read" $(code -H "X-DC-Token: $T" $U/api/prefs) 200
chk "prefs invalid sensitivity -> 400" $(code -X POST "${H[@]}" -d '{"sensitivity":"loud"}' $U/api/prefs) 400
chk "prefs set calm" $(curl -s -X POST "${H[@]}" -d '{"sensitivity":"calm"}' $U/api/prefs | grep -c '"sensitivity":"calm"') 1
chk "prefs invalid mode -> 400" $(code -X POST "${H[@]}" -d '{"mode":"chatty"}' $U/api/prefs) 400
chk "prefs invalid display -> 400" $(code -X POST "${H[@]}" -d '{"display":"popup"}' $U/api/prefs) 400
chk "prefs quiet + shadow" $(curl -s -X POST "${H[@]}" -d '{"mode":"quiet","display":"shadow"}' $U/api/prefs | grep -c '"mode":"quiet","display":"shadow"') 1
chk "prefs after_call" $(curl -s -X POST "${H[@]}" -d '{"mode":"after_call","display":"live"}' $U/api/prefs | grep -c '"mode":"after_call"') 1
chk "after_call: New question refused" $(curl -s -X POST "${H[@]}" -d '{}' $U/api/suggestions/refresh | grep -c 'After-call only') 1
chk "prefs back to adaptive live" $(curl -s -X POST "${H[@]}" -d '{"mode":"adaptive","display":"live"}' $U/api/prefs | grep -c '"modeLabel":"adaptive-calm"') 1
chk "mute without token -> 401" $(code -X POST -H "X-Requested-With: dc" -d '{"muted":true}' $U/api/cues/mute) 401
chk "mute invalid body -> 400" $(code -X POST "${H[@]}" -d '{"muted":"yes"}' $U/api/cues/mute) 400
chk "mute on" $(curl -s -X POST "${H[@]}" -d '{"muted":true}' $U/api/cues/mute | grep -c '"muted":true') 1
chk "prefs report muted" $(curl -s -H "X-DC-Token: $T" $U/api/prefs | grep -c '"muted":true') 1
chk "mute off" $(curl -s -X POST "${H[@]}" -d '{"muted":false}' $U/api/cues/mute | grep -c '"muted":false') 1
chk "cue event unknown id -> 400" $(code -X POST "${H[@]}" -d '{"event":"viewed"}' $U/api/cues/9999/event) 400
chk "cue event unknown kind -> 400" $(code -X POST "${H[@]}" -d '{"event":"liked"}' $U/api/cues/1/event) 400
chk "cue event without CSRF header -> 400" $(code -X POST -H "X-DC-Token: $T" -d '{"event":"viewed"}' $U/api/cues/1/event) 400
chk "account carries the cue list" $(curl -s -H "X-DC-Token: $T" $U/api/account | grep -c '"cues":\[') 1
chk "thread status unknown id -> 400" $(code -X POST "${H[@]}" -d '{"status":"explored"}' $U/api/threads/9999) 400
chk "account without token -> 401" $(code $U/api/account) 401
chk "account with token -> 200" $(code -H "X-DC-Token: $T" $U/api/account) 200
chk "AI account before stop is refused" $(curl -s -X POST "${H[@]}" $U/api/account/ai | grep -c '"ok":false') 1
chk "classic dashboard still served" $(code "$U/classic.html?t=$T") 200
# SSE reconnect: two separate connections both start with a full snapshot (transcript + conversation + prefs)
s1=$(timeout 2 curl -s -N -H "X-DC-Token: $T" $U/api/events | sed -n '2p' | sed 's/^data: //' | python3 -c 'import json,sys;d=json.load(sys.stdin);print(len(d["transcript"]), "conversation" in d and "prefs" in d)')
sleep 3
s2=$(timeout 2 curl -s -N -H "X-DC-Token: $T" $U/api/events | sed -n '2p' | sed 's/^data: //' | python3 -c 'import json,sys;d=json.load(sys.stdin);print(len(d["transcript"]), "conversation" in d and "prefs" in d)')
chk "SSE snapshot carries conversation + prefs" "${s1#* }/${s2#* }" "True/True"
chk "SSE reconnect gets the transcript so far (not less)" $([ "${s2%% *}" -ge "${s1%% *}" ] && [ "${s1%% *}" -gt 0 ] && echo ok) ok
echo "(snapshot transcript sizes: first ${s1%% *}, after reconnect ${s2%% *})"
if [ "${3:-}" = "stop" ]; then
  curl -s -X POST "${H[@]}" -d '{}' $U/api/recording/stop >/dev/null; sleep 2
  n=$(curl -s -H "X-DC-Token: $T" $U/api/account | python3 -c 'import json,sys;print(json.load(sys.stdin)["session"])')
  z=$(mktemp); curl -s -H "X-DC-Token: $T" -o $z "$U/api/sessions/$n/zip"
  chk "downloads ZIP contains cues.csv" $(unzip -l $z | grep -c "$n/cues.csv\$") 1
  chk "cues.csv header is the template header" "$(unzip -p $z "$n/cues.csv" | head -1 | tr -d '\r' | sed 's/^\xEF\xBB\xBF//')" "Call ID,Time,Topic,Evidence available at time,Cue ID,Cue text,Mode,Shown/viewed/dismissed,Actual response,Reviewer label,Rationale,Uncertainty,Next decision"
  rm -f $z
fi
exit $f
