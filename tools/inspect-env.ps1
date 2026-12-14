# Read-only environment report for Discovery Copilot (no changes made).
"=== Windows ===";  Get-ComputerInfo -Property OsName,OsVersion,OsBuildNumber,OsArchitecture | Format-List
"=== Runtimes / tools ==="
foreach ($c in 'dotnet','git','node','python','ffmpeg','code') { $p = Get-Command $c -ErrorAction SilentlyContinue; "{0,-8} {1}" -f $c, ($(if ($p) { $p.Source } else { 'not found' })) }
if (Get-Command dotnet -ErrorAction SilentlyContinue) { dotnet --list-sdks }
"=== Audio endpoints ==="
Get-PnpDevice -Class AudioEndpoint -PresentOnly | Sort-Object Status,FriendlyName | Format-Table Status,FriendlyName -AutoSize
"=== WhatsApp ==="
Get-AppxPackage *WhatsApp* | Select-Object Name,Version,InstallLocation | Format-List
Get-Process | Where-Object { $_.ProcessName -like '*WhatsApp*' } | Select-Object ProcessName,Id | Format-Table
"=== OPENAI_API_KEY present? (value not shown) ==="
"process: {0}  user: {1}" -f [bool]$env:OPENAI_API_KEY, [bool][Environment]::GetEnvironmentVariable('OPENAI_API_KEY','User')
