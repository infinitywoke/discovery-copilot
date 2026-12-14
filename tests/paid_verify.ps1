# One small paid verification (~$0.01): replay --ai, manual + wrap-up question, stop/export (AI summary), downloads.
# Writes results to tests\paid_verify.log. Never prints the API key or dashboard token.
$ErrorActionPreference = 'Continue'
$root = Split-Path $PSScriptRoot -Parent; Set-Location $root
$log = Join-Path $PSScriptRoot 'paid_verify.log'; "started $(Get-Date -f HH:mm:ss)" | Out-File $log
function L($m) { $m | Out-File $log -Append }
$exe = (Get-ChildItem src\DiscoveryCopilot\bin\Release -Recurse -Filter DiscoveryCopilot.exe | Select-Object -First 1).FullName
$out = "$env:TEMP\dc_pv.txt"
$p = Start-Process $exe -ArgumentList 'replay','--ai','--speed','6','--port','8854','--no-browser' -RedirectStandardOutput $out -RedirectStandardError "$env:TEMP\dc_pv_err.txt" -WindowStyle Hidden -PassThru
Start-Sleep 5
$tok = ([regex]'t=([A-Za-z0-9_-]+)').Match((Get-Content $out -Raw)).Groups[1].Value
$u = 'http://127.0.0.1:8854'
$sse = Start-Job { param($t) curl.exe -s -N --max-time 80 "http://127.0.0.1:8854/api/events?t=$t" } -ArgumentList $tok
Start-Sleep 2
$h = @('-H', "X-DC-Token: $tok", '-H', 'X-Requested-With: dc', '-H', 'Content-Type: application/json')
L ("consent: " + (curl.exe -s -X POST @h -d '{\"recording\":true,\"externalAi\":true}' "$u/api/consent"))
Start-Sleep 25
L ("manual: " + (curl.exe -s -X POST @h -d '{}' "$u/api/suggestions/refresh"))
Start-Sleep 8
L ("closing: " + (curl.exe -s -X POST @h -d '{\"closing\":true}' "$u/api/suggestions/refresh"))
Start-Sleep 4
L ("stop: " + (curl.exe -s -X POST @h -d '{}' "$u/api/recording/stop"))
$ev = Receive-Job $sse -Wait
L ("SSE suggestion events: " + ($ev | Select-String '^event: suggestion$').Count)
$i = 0
foreach ($line in $ev) {
  if ($line -match '^event: suggestion$') { $i = 1; continue }
  if ($i -eq 1 -and $line -like 'data:*') { $j = $line.Substring(5) | ConvertFrom-Json; L ("  [$($j.trigger)] ask=$($j.shouldAsk) topics=$($j.topicIds -join ',') q=$($j.primaryQuestion) | cov=$(($j.coverageUpdates | % { $_.topicId + ':' + $_.status }) -join ' ') | `$$($j.costUsd)"); $i = 0 }
}
$st = curl.exe -s -H "X-DC-Token: $tok" "$u/api/state" | ConvertFrom-Json
$b = $st.status
L "cost total: $($b.costUsd) reasoning: $($b.costReasoningUsd) cap: $($b.costCapUsd) reasoning-status: $($b.reasoning) err: $($b.lastError) exported: $($b.exportedTo)"
L "budget: in=$($st.budget.inputTokens) cached=$($st.budget.cachedTokens) out=$($st.budget.outputTokens) requests=$($st.budget.requests)"
$kn = $st.knowledge; L "coverage core: $($kn.coreAnswered)/$($kn.coreApplicable); context: $($kn.contextFile)"
if ($b.exportedTo) {
  $name = Split-Path $b.exportedTo -Leaf
  L ("list has session: " + [bool]((curl.exe -s -H "X-DC-Token: $tok" "$u/api/sessions") -match $name))
  L ("summary.md download: " + (curl.exe -s -o NUL -w '%{http_code}' "$u/api/sessions/$name/files/summary.md?t=$tok"))
  L ("zip: " + (curl.exe -s -o "$env:TEMP\dc_pv.zip" -w '%{http_code} %{size_download}B' "$u/api/sessions/$name/zip?t=$tok"))
  L ("summary has report section: " + [bool](Select-String -Path (Join-Path $b.exportedTo 'summary.md') -Pattern 'Post-interview report' -Quiet))
  L ("requirements has coverage register: " + [bool](Select-String -Path (Join-Path $b.exportedTo 'requirements.md') -Pattern 'coverage register' -Quiet))
  Remove-Item "$env:TEMP\dc_pv.zip" -ErrorAction SilentlyContinue
}
Stop-Process $p.Id -ErrorAction SilentlyContinue
L "done $(Get-Date -f HH:mm:ss)"
