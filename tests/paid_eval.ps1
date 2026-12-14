# Paid evaluation on FICTIONAL data only (sample context, fictional conversation). Budget: < $0.10 total.
#  1) evaluate --ai: after-call / quiet (2 taps) / adaptive calm / classic, hard cap $0.02 per mode (after-call makes no calls;
#     the shadow variant is skipped with --ai because its model calls equal adaptive's)
#     To rerun only adaptive calm: DiscoveryCopilot evaluate --ai --sensitivity calm --cap 0.02 --mode adaptive
#  2) replay --ai --sample-context, stop, then the on-demand AI account (one call)
# Writes tests\paid_eval.log. Never prints the API key or dashboard token. No audio capture.
$ErrorActionPreference = 'Continue'
$root = Split-Path $PSScriptRoot -Parent; Set-Location $root
$log = Join-Path $PSScriptRoot 'paid_eval.log'; "started $(Get-Date -f HH:mm:ss)" | Out-File $log
function L($m) { $m | Out-File $log -Append }
$exe = (Get-ChildItem src\DiscoveryCopilot\bin\Release -Recurse -Filter DiscoveryCopilot.exe | Select-Object -First 1).FullName
L "== 1) evaluate --ai (calm, 4 modes)"
& $exe evaluate --ai --sensitivity calm --cap 0.02 2>&1 | Out-File $log -Append
L "== 2) replay --ai --sample-context + AI account"
$out = "$env:TEMP\dc_pe.txt"
$err = "$env:TEMP\dc_pe_err.txt"
$p = Start-Process $exe -ArgumentList 'replay','samples\eval_conversation_02.json','--ai','--sample-context','--speed','8','--port','8856','--no-browser' -RedirectStandardOutput $out -RedirectStandardError $err -WindowStyle Hidden -PassThru
# Wait for the dashboard token (bind can take more than 5s).
$tok = ''
for ($i = 0; $i -lt 25 -and -not $tok; $i++) {
  Start-Sleep -Seconds 1
  if (Test-Path $out) {
    $raw = Get-Content $out -Raw -ErrorAction SilentlyContinue
    if ($raw) { $tok = ([regex]'t=([A-Za-z0-9_-]+)').Match($raw).Groups[1].Value }
  }
}
if (-not $tok) {
  L "ERROR: no dashboard token in replay stdout (process may have failed to start)."
  if (Test-Path $err) { L "stderr: $(Get-Content $err -Raw)" }
  Stop-Process $p.Id -ErrorAction SilentlyContinue
  L "done $(Get-Date -f HH:mm:ss)"
  exit 1
}
$u = 'http://127.0.0.1:8856'
$h = @('-H', "X-DC-Token: $tok", '-H', 'X-Requested-With: dc', '-H', 'Content-Type: application/json')
# In PowerShell, a single-quoted '{\"k\":true}' is sent WITH the backslashes, which is invalid JSON.
# That used to make /api/consent fail, so the session never started, stop returned exportedTo=null,
# and /api/account/ai said "Stop the session first". Write a real JSON body instead.
$bodyFile = Join-Path $env:TEMP 'dc_pe_consent.json'
[System.IO.File]::WriteAllText($bodyFile, '{"recording":true,"externalAi":true,"note":"fictional paid eval"}')
$consent = curl.exe -s -w " http:%{http_code}" -X POST @h --data-binary "@$bodyFile" "$u/api/consent"
L ("consent: " + $consent)
if ($consent -notmatch '"ok"\s*:\s*true') {
  L "ERROR: consent did not start the session; skipping replay wait and AI account."
  Stop-Process $p.Id -ErrorAction SilentlyContinue
  L "done $(Get-Date -f HH:mm:ss)"
  exit 1
}
Start-Sleep 58
L ("stop: " + (curl.exe -s -X POST @h -d '{}' "$u/api/recording/stop"))
$st = curl.exe -s -H "X-DC-Token: $tok" "$u/api/state" | ConvertFrom-Json
L "replay cost so far: $($st.status.costUsd); reads: $($st.suggestions.Count); shown: $(($st.suggestions | ? { $_.display.shown }).Count); exportedTo: $($st.status.exportedTo)"
foreach ($s in $st.suggestions) { L ("  $([math]::Round($s.atSessionSec)) s [$($s.guidanceKind)/$($s.significance)] shown=$($s.display.shown) '$($s.display.text)' | thread: $($s.currentThread)") }
if (-not $st.status.exportedTo) {
  L "ERROR: stop did not export a session folder; skipping AI account."
  Stop-Process $p.Id -ErrorAction SilentlyContinue
  L "done $(Get-Date -f HH:mm:ss)"
  exit 1
}
$acc = curl.exe -s -H "X-DC-Token: $tok" "$u/api/account" | ConvertFrom-Json
L "AI account estimate: $($acc.info.estimateUsd)"
if ($st.status.costUsd -lt 0.03) { L ("account: " + (curl.exe -s --max-time 170 -X POST @h -d '{}' "$u/api/account/ai")) } else { L "account skipped (spend guard)" }
$st2 = curl.exe -s -H "X-DC-Token: $tok" "$u/api/state" | ConvertFrom-Json
L "replay+account cost: $($st2.status.costUsd)"
$dir = $st2.status.exportedTo
if ($dir) {
  foreach ($f in 'conversation_account.md','conversation_account.ai.md','conversation_state.json','transcript.md') { L "$f exists: $(Test-Path (Join-Path $dir $f))" }
  $ai = Join-Path $dir 'conversation_account.ai.md'
  if (Test-Path $ai) { L "---- conversation_account.ai.md ----"; Get-Content $ai | Out-File $log -Append }
}
Stop-Process $p.Id -ErrorAction SilentlyContinue
L "done $(Get-Date -f HH:mm:ss)"
