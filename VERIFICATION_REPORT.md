# Verification report

Consolidation run: **14 Dec 2026, from 15:35 IST**, on the build box (Linux, .NET SDK 8.0.428). Only offline modes were run: **no API key was present, no paid calls were made, no real recordings or client data were used.** Total spend during consolidation: $0.00.

The Windows laptop (live audio) was offline during consolidation, so nothing was run there. Historical laptop results are quoted with dates and are marked as such.

## 1. Source recovered
Latest source: the build-box working copy (`/workspace/DiscoveryCopilot`, last code change 4 Dec 2026 per the worklog; file timestamps on the box read 11 Dec 2026, when the folder was copied), which contains the 4 Dec recording-after-consent fix (`DashboardServer.cs` returns JSON 401/400 and logs `Consent/start failed`; `index.html`/`classic.html` keep the consent dialog open on error). The same fix was deployed to and verified on the laptop on 4 Dec 2026 (docs/WORKLOG_record_fix.md).

## 2. Build
```
$ dotnet build src/DiscoveryCopilot -f net8.0 -c Release
  warning CS0067: The event 'SyntheticCapture.Failed' is never used
  1 Warning(s)  0 Error(s)
$ dotnet build src/DiscoveryCopilot -f net8.0-windows -c Release     (EnableWindowsTargeting; compiles, cannot run on Linux)
  1 Warning(s)  0 Error(s)
```

## 3. Self-test (offline unit and integration checks)
```
$ dotnet …/net8.0/DiscoveryCopilot.dll selftest
146 passed, 0 failed          (exit 0)
```
The original working copy reports **147**. The one extra check ("context: real session context file loads with register + section 10") only runs when the private client context file is present; it is intentionally absent from this repository.

## 4. Synthetic pipeline smoke test
```
$ … synthetic --headless --seconds 8
Incoming-audio capture: SIMULATED audio sources (synthetic tones) - not a hardware test
Session started … | AI: mock (offline, no paid calls)
Exported to: sessions/20261214_153552_synthetic_cie_synth          (exit 0)
```
This exercises recorder, VAD, mixing and export with synthetic tones. **It is not an audio-hardware test.**

## 5. Mode evaluation on a fictional conversation (`evaluate`, mock engine)
| Metric | after-call only | quiet on-request | adaptive (calm) | classic | adaptive, shadow |
|---|---|---|---|---|---|
| Background reads | 0 | 2 | 11 | 12 | 11 |
| Prompts shown | 0 | 2 | 1 | 6 | 0 |
| Silences | 0 | 0 | 10 | 6 | 11 |
| Words shown | 0 | 33 | 13 | 73 | 0 |
Exit 0; files regenerated in `tests/eval/`. These numbers come from **rules standing in for the model**; they test the gate and the plumbing, not the quality of suggestions.

## 6. Dashboard API tests (replay server, mock engine, fictional sample context)
| Test | Result |
|---|---|
| `tests/token_auth_test.sh` (auth, CSRF, consent 401 JSON, downloads, range, path traversal, ZIP) | **21 PASS, 0 FAIL, exit 0** (second run). First run: 6 FAIL because I had not created the `sessions/20990101_000000_dltest` fixture the script header requires. Not a code defect. |
| `tests/conversation_api_test.sh … stop` (feedback, prefs, modes, mute, cue events, account, SSE reconnect, ZIP contains cues.csv) | **31 PASS, 0 FAIL, exit 0** (consent with `externalAi:true`; engine was the offline mock). First run: 1 FAIL ("after_call: New question refused") because I had posted consent with `externalAi:false`, so the server correctly answered "AI suggestions are off" first. Not a code defect. |

## 7. Replay demo (headless)
`replay samples/eval_conversation_02.json --sample-context --headless --speed 30`, exit 0. Output kept in `demo/sample_output_20261214/`. At 30× speed only 3 background reads happened (1 cue shown); the interactive demo at speed 2 is the one to record (DEMO.md).

## 8. Not run during consolidation (and why)
| Item | Why | Best available evidence |
|---|---|---|
| Live capture, `probe`, `feasibility` | Windows-only; laptop offline | 27 Nov and 4 Dec 2026 laptop runs (TEST_RESULTS.md, docs/WORKLOG_record_fix.md) |
| `config-test`, any `--ai` run, paid evaluation, AI account | No key on the box; the brief allowed skipping paid runs | Paid replay 27 Nov 2026 10:51 IST, est. $0.0058, PASS (TEST_RESULTS.md). Real-model mode evaluation 27 Nov 2026 (reported in the project conversation; raw files on the laptop): Adaptive calm 0 shown / 11 silences, Classic 12 shown / 188 words, Quiet 2 shown |
| Real-model rerun of retuned Adaptive calm | Never done (laptop offline at the time; still pending) | none |
| `tests/paid_eval.ps1`, `paid_verify.ps1`, `tools/inspect-env.ps1` | PowerShell + key + Windows | historical |
| `tests/screenshots.sh` | Needs headless Chromium; screenshots from 27 Nov kept | docs/screenshots (fictional data) |

## 9. Changes made during consolidation
No functional changes. All edits are privacy redactions:
| File | Change |
|---|---|
| `Ai/QuestionEngine.cs` | Prompt now addresses "the interviewer" instead of the owner by name; a client-specific example (two named opportunities) replaced with a generic one |
| `Session/SessionController.cs` | Transcription hint no longer names a regional language and accent; now "names and places may be non-English" |
| `Ai/Transcriber.cs` | Test-only keyword list: real names → `Sam Sample`, `Example Co` |
| `Tools/SelfTest.cs` | Test fixtures: real names → `Sam Sample`; a client topic name → `Product line`; one private-range test IP changed to another private range |
| `Ai/SessionContext.cs`, `SETUP.md`, `TEST_RESULTS.md`, `docs/WORKLOG_*.md` | Client file names, client topic groups, LAN IPs, a user-profile path and a device ID redacted |
| Excluded from the tree | `context/` (client brief, prior-call summary, objectives, keywords, research pack, first-call transcript), `profile/`, `sessions/`, `config.local.json`, `bin/`, `obj/` |
| Added | Documentation set, `demo/`, `.env.example`, `config.example.json`, `context/README.md`, `tools/privacy_scan.sh`, `DEPENDENCIES.md` |
Builds, self-test (15:35 IST) and API tests were run **after** the code redactions. The last fixture edit (`Product line`) was made at 15:45 IST; both targets were rebuilt (0 errors, 1 warning) and the self-test re-run: **146 passed, 0 failed** (exit 0). The API tests do not touch that file.

## 10. Privacy and secret scan (final tree)
Run on 14 Dec 2026 ~15:45 IST after the last edit, with a 26-entry private term list (client and people names, places, organisations, device IDs) kept outside the repository:
```
$ tools/privacy_scan.sh <private_terms.txt>
private terms checked: 26
privacy scan: CLEAN          (exit 0)
```
The first scan run found two kinds of hits, both fixed before this result: (1) a too-broad term that matched the ordinary word "revenue" (the term was tightened to a whole word); (2) a client topic name left in a self-test fixture (renamed). The generic checks cover OpenAI/GitHub/AWS/Slack token shapes, key assignments, 192.168.x.x addresses, Windows user-profile paths, audio files, `config.local.json`, `.env`, and the private `context/`, `sessions/` and `profile/` folders. One deliberate fake key (`sk-proj-abcdefghijklmnop123`) in the self-test, used to check log scrubbing, is allow-listed.

Screenshots (`docs/screenshots/`) were generated from the fictional sample conversation by `tests/screenshots.sh`; two were opened and checked visually during consolidation; text inside images is not covered by the grep scan.
