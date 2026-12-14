# TEST_RESULTS – Discovery Copilot v0.1

Test environment: Grok Bot's Linux build box (Debian 13, .NET SDK 8.0.428), 2026-11-27, Asia/Calcutta time.
Laptop: Windows 11 (build 26300), deployed to `C:\Projects\DiscoveryCopilot` on 2026-11-27 at about 09:50 IST. **No WhatsApp call and no paid API calls have been made yet.**

## PASSED (on the build box)
| Test | Evidence |
|---|---|
| Compiles: `net8.0-windows` (real WASAPI/NAudio/process-loopback code) and `net8.0` (cross-platform test build) | `dotnet build -c Release`: 0 errors |
| `selftest`: 39/39 offline checks | output below |
| Replay mode, offline mock engine: 18-segment synthetic interview, auto-suggestions rate-limited, manual refresh, export | `replay --headless`: transcript.md/jsonl, questions.jsonl, requirements.md, summary.md, session.json written |
| Synthetic-audio pipeline: simulated sources → aligned 24 kHz tracks → voice detection → mock transcription → export | `synthetic --headless` |
| Feasibility command flow, including `--setup both` comparison table (SIMULATED sources only) | `feasibility --synthetic --setup both` |
| Dashboard server: no or wrong token → 401; token → 302 + HttpOnly SameSite=Strict cookie; POST without CSRF header → 400; start without recording consent refused; start with consent OK; SSE snapshot/status/segment/partial events; pair-QR SVG; stop → export | curl session against `synthetic --port 8799` |
| Mobile dashboard renders, 412 px wide (question, follow-up, reason, meters, live transcript, controls, cost, AI status) | headless Chromium screenshot during replay |

Self-test output:
```
=== Discovery Copilot self-test (offline, no paid calls) ===
PASS  resampler 48000->24000 length  (got 48000, expected 48000)
PASS  resampler 48000->24000 preserves 1 kHz tone  (zero crossings 3999, expected ~4000)
PASS  resampler 44100->24000 length  (got 48000, expected 48000)
PASS  resampler 44100->24000 preserves 1 kHz tone  (zero crossings 3999, expected ~4000)
PASS  resampler 16000->24000 length  (got 47999, expected 48000)
PASS  resampler 16000->24000 preserves 1 kHz tone  (zero crossings 3999, expected ~4000)
PASS  resampler 8000->24000 length  (got 47997, expected 48000)
PASS  resampler 8000->24000 preserves 1 kHz tone  (zero crossings 3999, expected ~4000)
PASS  PCM16 round trip
PASS  stereo downmix
PASS  VAD: two segments committed  (2)
PASS  VAD: speaker heuristic (client then me)  (Client,Me)
PASS  VAD: silence not sent (cost saving)  (sent 4.46s of 6.5s)
PASS  VAD: segment timing  (start 0.72s (pre-roll 0.3s))
PASS  recorder: 3 WAV tracks written
PASS  recorder: tracks aligned (equal length)  (3.560/3.560/3.560s)
PASS  recorder: pause excluded from file  (3.56s recorded of ~4.0s wall (0.5s paused))
PASS  recorder: both tracks contain signal
PASS  recorder: frames emitted  (178)
PASS  recorder: gappy loopback reported healthy  (ok)
PASS  rate limiter: max 2 auto requests/min
PASS  cost: gpt-6-luna 1000 in / 200 out  ($0.000225 (uncached input at cache-write rate $0.125/M, output $0.50/M))
PASS  cost: gpt-6.2-sol with cache  ($0.003300)
PASS  cost: transcription 60 s = $0.017
PASS  budget: can spend under cap
PASS  budget: cap stops paid AI  (session cost cap $3.00 reached)
PASS  budget: 120 min of continuous transcription fits under default session cap  ($2.04 < $5.00)
PASS  schema: strict-compatible (all props required, no extra props)
PASS  summary schema: strict-compatible
PASS  request: store=false, json_schema strict
PASS  responses: parse output_text + usage
PASS  responses: parse suggestion fields
PASS  knowledge: dedupes requirements
PASS  realtime: session.update transcription shape
PASS  secrets: key scrubbed from messages
PASS  network guard: private vs public IPs
PASS  mock engine: produces a question on synthetic data  (Who is the primary audience for this, and what do they need from it?)
PASS  mock engine: holds back while my question is unanswered  (Your last question has not been answered yet - let the client speak.)
PASS  prompt: research summary capped (not resent in full)  (8593 chars)

39 passed, 0 failed
```

## LAPTOP RESULTS (Windows 11 build 26300, 2026-11-27, ~09:45–09:55 IST)
| Test | Result |
|---|---|
| .NET 8 SDK 8.0.428 installed via winget (silent) | PASS |
| `START.bat selftest`: builds `net8.0-windows` (0 errors, 1 harmless warning), 39/39 checks | PASS |
| `probe` | PASS (ran). Findings: OS 10.0.26300, per-app loopback likely supported; mic **Microphone Array (Realtek(R) Audio)** 48 kHz (default + default-comms); output **Speaker / Headphone (Realtek(R) Audio)** 48 kHz (default + default-comms); LAN IPv4 <private LAN IP>; API key NOT set; **WhatsApp not running / not installed**. The OnePlus Buds 3 are paired, but all three audio endpoints (Headphones / Headset / Headset Hands-Free) were **not connected** at test time, so setups A and B were reported as "not available". |
| Loopback sanity check: `feasibility --setup b --seconds 10` while a 440 Hz test tone played through the default output (Realtek speakers) | **PASS (signal level check only)**. No WhatsApp process was running, so it correctly fell back to device loopback following the active output (Realtek). Incoming track: 100% of seconds above -50 dBFS, ~-20 dBFS RMS, nearly all energy in the 440 Hz band, so the tone was captured. Mic track (Realtek array): real room sound (-57 to -35 dBFS), **not** acoustic bleed from the tone (440 Hz band -57 dB vs -37 dB total). mic.wav, incoming.wav and mixed.wav are all exactly 11.18 s (aligned). Underruns at startup: mic 5, incoming 4 (negligible). |

What this does NOT prove: WhatsApp per-app capture, earbud capture (A/B), or a real call with two voices. Nobody has listened to the files yet.

## REAL CALL TESTS: setup B (laptop Realtek mic + OnePlus Buds 3 "Headphones"), WhatsApp Desktop 2.2645.101.0, consenting participant
| When (IST) | Test | Result |
|---|---|---|
| 10:06 | `feasibility --setup b --seconds 30`, incoming via WhatsApp **process loopback** (WhatsApp.Root pid 9208 + child processes) | **FAIL (incoming).** Mic was fine: peak -10 dBFS, signal in 73% of seconds. Incoming was -90 dBFS (digital silence) for all 30 s, even though packets arrived. Session `sessions/feasibility_20261127_100557_setup_B`. |
| ~10:08 | Diagnosis: listed live WASAPI render sessions during the call | WhatsApp.Root pid 9208 owns an ACTIVE session on "Headphones (OnePlus Buds 3)" with peaks up to about 0.25. There is also an ACTIVE `audiodg` session on the same endpoint (system voice processing). No msedgewebview2 render session. Conclusion: the call audio plays on the buds endpoint, but process loopback on WhatsApp.Root returns silence on this system. The root cause is not confirmed (likely the audio goes through system communications processing in audiodg). |
| ~10:09 | `feasibility --setup b --loopback device --seconds 10` | Incoming signal present: peak -7.2 dBFS, 80% of seconds active, captured from "Headphones (OnePlus Buds 3)". |
| 10:11 | **After the fix:** `feasibility --setup b --seconds 10` (default config) | **PASS (signal level check).** The app logged that process loopback stayed silent for more than 5 s while the device had signal and switched to device loopback on Headphones (OnePlus Buds 3). Incoming: peak -7.6 dBFS, 70% of seconds active. Mic: peak -15.6 dBFS. Session `sessions/feasibility_20261127_101054_setup_B`. Listening check: see 10:13. |
| 10:13 | Ashwin listened to `sessions/feasibility_20261127_101054_setup_B/audio/mixed.wav` | **PASS — MILESTONE A PASSED.** Ashwin confirmed both voices (his and the participant's) are clear. Setup B (laptop mic + buds Headphones) verified; Setup A (buds-only HFP) not tested (optional). |

**Fix (deployed and rebuilt on the laptop; selftest 39/39):**
- The incoming source is now hybrid. WhatsApp process loopback and device loopback (which follows the endpoint WhatsApp's session is on) run together. The device feed is used until process loopback proves it carries signal: more than 1 s of signal while the device is also active switches to WhatsApp-only capture. If process loopback is silent for more than 5 s while the device has signal, the app switches to device loopback and logs it. Recording keeps running throughout.
- The process-loopback target is found from the WhatsApp process that owns the active render session with the highest peak, not just the root process.
- New `sessions` command lists live render sessions (pid, exe, parent, active, max peak) and the chosen target.
- Caveat: device loopback captures ALL apps playing on the buds, so mute other audio (notifications, music) during interviews.

## DASHBOARD ACCESS (Android, OnePlus 13)
| When (IST) | Test | Result |
|---|---|---|
| ~10:15 | Scanned the console QR code on the phone | **FAIL.** The page loaded at `http://<laptop-LAN-IP>:8765/` (so LAN + firewall OK) but showed "Access token required". |
| 10:17 | Reproduced on the build box: headless Chromium, navigation to `/?t=TOKEN` started from another origin (file:// page, like a QR scanner app) | Reproduced "Access token required". Cause confirmed: `?t=` was exchanged for a `SameSite=Strict` cookie followed by a redirect to `/`; for a cross-site-initiated navigation, Chrome does not send the Strict cookie on the redirect. |
| 10:20 | **After the fix**, same cross-site headless test | **PASS.** The dashboard rendered (replay session, transcript and suggestion visible). |
| 10:21 | `tests/token_auth_test.sh` (curl): no/wrong token -> 401; `/?t=TOKEN` -> 200 with no redirect; cookie `SameSite=Lax; HttpOnly`; API with `X-DC-Token` header only -> 200; API without token -> 401; POST without CSRF header -> 400; SSE with `?t=` -> stream | **PASS 7/7** (+ SSE and QR-svg checks manual PASS). selftest 39/39. |
| 10:22 | Re-test on the Android phone after deploying the fix | **PASS — phone dashboard (Milestone C access) confirmed by Ashwin.** |

Fix: `/?t=TOKEN` now serves the dashboard directly (no redirect) and sets an `HttpOnly; SameSite=Lax` cookie. The page saves the token in `sessionStorage`, strips it from the address bar with `history.replaceState`, and sends it as `X-DC-Token` on API calls and as `?t=` on the SSE stream and QR image, so it works even if the cookie is lost (e.g. scanner webview -> Chrome hand-off). The 401 page retries once with a token already in the tab's `sessionStorage`. Unauthorised requests are still rejected.

## LIVE PAID TEST 1 (10:22–10:27 IST, session `sessions/20261127_102250_live`)
| Check | Result |
|---|---|
| Live transcription on the phone | **PASS** (Realtime transcription worked; ~158 s billed, est. $0.045). |
| Responses API (gpt-6-luna, `text.format` json_schema strict, `reasoning.effort` low, `store:false`) | **PASS**: 3 auto requests at 10:24:43, 10:25:50, 10:27:07, all parsed (est. $0.0017 total), no HTTP errors, SSE `suggestion` events emitted. |
| Suggested question shown | **FAIL**: all 3 responses had `should_ask=false` with an empty `primary_question`, so the card only showed a dimmed "no new question". |
| Incoming (client) track | **FAIL**: `incoming.wav` is digital silence (-inf dB) for the whole session. |

**Root causes**
1. **Audio:** `START.bat` used the default *communications* mic = "Headset (OnePlus Buds 3)" (16 kHz HFP), not the laptop mic verified in setup B. Opening the buds mic switched them to Hands-Free, so the A2DP "Headphones" endpoint went silent. The following loopback picked "the first endpoint with an active WhatsApp session" and stayed on that silent endpoint, so it never switched.
2. **Questions:** with only Ashwin's voice in the transcript (test chatter, no client answers), the model correctly held back every time. The prompt allowed an empty question when holding back, and there was no way to force one.

**Fixes (10:30–10:35 IST)**
- Laptop `config.local.json`: `Audio.MicDevice = "Microphone Array"` (setup B, the verified one). A warning is logged if the mic is a Bluetooth headset.
- Following loopback now keeps the current endpoint only while it carries signal. After about 3 s of silence it switches to the endpoint whose WhatsApp session, or failing that the device meter, is loudest.
- Prompt: `primary_question` is always filled (shown as a dimmed *standby* question when `should_ask=false`). A manual **New question** tap sends `Trigger: MANUAL`, and the model must return `should_ask=true`. Early-call opening questions are allowed.
- Dashboard: shows the standby question and a red "No client audio for 20 s" warning with the WhatsApp settings to check.
- The per-session cap is raised from $3 to **$5** (user request, 10:30) and labelled "Session cap" on the dashboard, so it isn't mistaken for the OpenAI balance.
- **Downloads (user request 10:32):** new "Recordings & downloads" card. After Stop & save it lists that session's files (mixed/mic/incoming WAV, summary, transcript, requirements, questions) plus a **ZIP of the session** and an in-page audio player. Past sessions are listed below. Endpoints: `GET /api/sessions`, `/api/sessions/{name}/files/{path}`, `/api/sessions/{name}/zip`. All are token-protected, path-safe (session-name regex, the full path must stay inside `sessions/<name>/`, extension allow-list, no reparse points), use `Content-Disposition: attachment` with the correct types and range requests (audio seek), and the active recording is excluded.

**Box verification (downloads/cap/question fix):** selftest 52/52 (new: 10 download path-safety/zip checks, cap $5, manual-trigger prompt). `tests/token_auth_test.sh` 19/19 (auth + downloads: 401 without token, `?t` download 200, `audio/wav`, attachment filename, 206 range, `..%2F` and `../` traversal rejected, bad session name 404, ZIP contains only session files). Headless UI screenshot shows "Est. cost $0.000 · Session cap $5.00" and the downloads card.

## LIVE SESSION CONTEXT v2.0 INTEGRATION + PAID VERIFICATION (10:37–10:53 IST)
- `context/research/03_Live_Session_Context_<client>.md` **v2.0** (about 11.3k tokens, 33 register topics incl. client-specific topic groups) is loaded as the static instruction prefix, together with the research summary and objectives. Section 0 is weighted highest; `prompt_cache_key` is set. The schema adds `topic_ids`, `coverage_updates` (statuses unknown/partial/answered/not_applicable/deferred/declined/conflicted, with evidence timestamps) and `unresolved_critical_topics`, while all original fields are kept. The coverage register is tracked across the session and never regresses to unknown; "Core when confirmed" topics count only once activated. A **Wrap-up question** button (CLOSING trigger) was added. At export, section 10/11 drives the `summary.md` report and `requirements.md` gets the coverage table. `client_summary.md` and `session_objectives.md` were re-synced to v2.0 (primary opportunity first, a secondary opportunity as a separate record, neither identity candidate confirmed).
- selftest **62/62** on box and laptop (new: register parsing, section extraction, cache-stable prefix, dynamic input excludes static research, strict schema with register enums, coverage update/regression/activation rules).
- Paid replay run 1 (10:47, `sessions/20261127_104729_replay`, est. $0.0071): auto question OK, but the **manual and closing requests FAILED** with truncated JSON (`Expected end of string`). Fix: `MaxOutputTokens` 2000 → 4000, compact-array limits in the prompt, and a clear error plus diagnostic log line when output is incomplete. The export, the section-10 report and downloads were fine.
- Paid replay run 2 (10:51, `sessions/20261127_105130_replay`, `tests/paid_verify.ps1`, est. **$0.0058**): **PASS.** 3 suggestions pushed over SSE, all `should_ask=true`: auto ("What kind of support were you hoping to explore today?"), manual and closing (a recap of priorities plus scope/approval/budget). Coverage updates applied (core 3/17). Prompt caching works: 26.6k of 43.9k input tokens were cached, and per-request cost fell from $0.0017 to $0.0008. Export, the "Post-interview report" section, the coverage table, `/api/sessions` listing, `summary.md` download (200) and ZIP (200) all passed.
- Note: the synthetic replay is an education-trust conversation, not one about the client's business. The summary correctly reported that the client-specific context was not discussed, and did not import the research as fact.
- Total paid development spend in this round: about $0.014 (plus Ashwin's live test at about $0.047).

## CONVERSATION INTELLIGENCE REDESIGN (13:41–14:20 IST, box only; laptop offline)
See `AUDIT.md`, `docs/EXPERIENCE.md`, `docs/EVALUATION.md`.
### Passed (observed on the build box, Linux, `net8.0`; the `net8.0-windows` target also compiles)
- `selftest` **99/99** (62 existing + 37 new). New checks cover:
  - adaptive and account schemas strict-valid; silence and significance present; the no-emotion/motive rule in both prompts;
    the classic prompt unchanged;
  - the selection gate: calm/balanced thresholds, clarification leeway, `listening` = silence, objective question held in
    phase A, the 90 s calm gap, manual always gives one, closing gives wrap-up, classic shows the standby question; calm reads
    need 2× the words;
  - feedback: earlier "too many/rushed" makes the next session calmer; live tap; per-session file; no history = no change;
  - state: a commitment is kept only with a verbatim quote, a fabricated one is discarded; duplicate threads merge; phase never
    regresses;
  - **AI drop mid-session:** an injected generator fails on read 2; the error is reported, later reads recover (5 reads, status
    ok), and the live transcript log stays complete (31/31 lines);
  - **evidence integrity:** transcript text and `transcript.jsonl` are identical to the input after AI reads and export; the
    offline account has the separated sections; `conversation_state.json` is written; the AI account is refused without a paid
    generator;
  - **crash recovery:** an incomplete session is recovered (transcript rebuilt, truncated last line skipped, WAV header repaired
    0 → 48000 bytes and readable by NAudio), the live log is byte-identical afterwards, a second run is a no-op, and a
    non-interview folder is ignored.
- `tests/token_auth_test.sh` **19/19** against a replay server (unchanged behaviour: auth, cookie, CSRF, downloads, range,
  traversal, ZIP).
- `tests/conversation_api_test.sh` **14/14**: feedback/prefs/threads/account endpoints need the token (401) and the CSRF header
  (400); bad values are rejected (400); AI account refused before Stop; `/classic.html` still served; **dashboard reconnect**:
  a second SSE connection receives a full snapshot (transcript 4 → 7 segments, conversation and prefs included).
- Replay at phone viewport (`tests/screenshots.sh`, mock engine, fictional context): calm stayed silent through the story; at
  balanced, the clarification appeared at 02:44; manual *New question* showed one question; after Stop the offline account
  rendered with a verified commitment ("I'll send you a short outline of options by Friday …", 06:00) and no other
  commitments. Screenshots: `docs/screenshots/01_prepare.png` … `07_after_account_full.png`.
- Offline evaluation (`evaluate`, mock): classic showed 6 prompts / 73 words (2 during the opening story, 4 objective questions in
  the first 3 min); adaptive calm showed 1 prompt / 13 words (a clarification at the ambiguous moment), with 10 silences. Mock
  rules were written by me, so this validates the pipeline, not model judgement.
### Failed
- None open. Found and fixed during the round: the selftest WAV-corruption helper wrote at the wrong header offset (test bug); the
  offline account's timeline added a double full stop after "…"; session names were italicised by the page's markdown renderer
  (underscores); replay prompt timestamps used wall-clock time instead of conversation time (now the replay timeline).
### Untested
| Item | Why / what is needed |
|---|---|
| **Paid evaluation** (classic vs adaptive with `gpt-6-luna`) and the paid **AI account** | Laptop offline all round; the box has no API key by design. Ready: `tests\paid_eval.ps1` (fictional data only, ≤ $0.03 per mode + one replay/account, expected $0.03–0.05) |
| **Deployment of the redesign to the laptop** and `selftest` there | Laptop offline. The package is ready (see the report); back up the current build first |
| Adaptive prompts on a real call (quality, how often it is silent, whether "Now" stays accurate with real transcription) | Ashwin, live call |
| Feedback learning across real sessions | Needs several real sessions with taps |
| Crash recovery on Windows with a really killed process | Simulated on the box only |

## MODES, SHADOW, MUTE, CUE LIFECYCLE AND CUE LOG (19:20–19:45 IST, box only; no deploy, $0 spent)
Built after the private research pack. See `docs/EVALUATION.md` and `docs/ACCEPTANCE.md` (mapped to the brief's 12 criteria).

### Passed (observed on the box; `net8.0` and `net8.0-windows` both build)
- **`selftest` 134/134** (99 existing + 35 new). The new checks cover:
  - mode names normalise; the default stays adaptive calm with the live display;
  - **after-call only:** 0 reads (auto or tap), the transcript continues, the account is written and cues.csv has only its header;
  - **quiet:** 0 automatic reads, and a tap gives exactly one cue;
  - **lifecycle:**
    - a shown event is recorded;
    - viewed is recorded only once and labelled as an approximation;
    - unknown events and ids are rejected;
    - a cue expires on topic change and by time (75 s);
    - one-tap dismiss works;
  - **mute:** an auto cue is suppressed but logged as would-have-shown; viewed is refused for a cue never on screen; an explicit tap still answers; unmute restores cues;
  - **shadow:** nothing is shown (auto or tap); the would-show cue is logged; the account lists the *Shadow cues*; cues.csv marks the rows;
  - prefs switch live;
  - **cues.csv:**
    - the header is exactly the template header;
    - one row per read;
    - 13 fields, including the call id, `C<id>`, a lifecycle status, a blank reviewer label and the next decision;
    - *Actual response* is the next transcript text;
    - CSV quoting is correct and a leading `=` cannot start a formula;
    - a muted row says so;
    - `cue_events.jsonl` is written;
  - acknowledgement quotes ("Okay, sounds good", "Yes, that makes sense") are not commitments, while an action quote is kept;
  - rules for never speaking on his behalf, acknowledgement not being consent, and already-answered items;
  - the schema has `reflection` and `next_decision` and is still strict; `next_decision` is parsed; the mock gives a reflection for "feel like";
  - the earlier thread timeline is carried into the next read (cross-chunk).
- **`tests/token_auth_test.sh` 19/19** (unchanged).
- **`tests/conversation_api_test.sh … stop` 31/31** (14 existing + 17 new). The new checks cover:
  - prefs mode/display validation;
  - quiet+shadow and after_call switching;
  - New question refused in after_call;
  - mute needs the token, validates its body, and mute on/off is reflected in prefs;
  - cue event: unknown id, unknown kind and missing CSRF header are all refused;
  - `/api/account` carries the cue list;
  - after Stop, **the downloads ZIP contains `cues.csv` with the exact template header**.
- **`evaluate`, 4 modes plus shadow** (mock, calm). The numbers below are cues shown / reads / words:

  | Mode | Shown | Reads | Words |
  |---|---|---|---|
  | after-call | 0 | 0 | 0 |
  | quiet | 2 | 2 | 33 (2 taps) |
  | adaptive calm | 1 | 11 | 13 (the clarification) |
  | classic | 6 | 12 | 73 (4 objective questions in the first 3 min) |
  | adaptive+shadow | 0 | 11 | 0 (1 would-show cue logged) |

  The post-call account was written in every mode. There are 10 cue CSVs in `tests/eval/`.
- **Screenshots** (412 px, fictional, mock): `docs/screenshots/01_prepare.png`, `01b_prepare_shadow.png`, `02`–`07` (refreshed), `08_live_muted.png` and `09_after_cues.png`.
- **Packaging:** `tools/package.sh` excludes `context/` (including the private pack), `sessions/`, `profile/`, build output, audio and keys, and refuses to build if a private path appears in the list.

### Failed
- None open. Found and fixed during the round:
  - the API test expected a literal `+` but System.Text.Json escapes it, so the test now checks the fields;
  - the ZIP entries are prefixed with the session folder, so the test path was wrong;
  - after a page reload, a cue that had expired on mute was still displayed, so the client now checks the cue's events.

### Untested
- Real-model behaviour in all four modes (`tests\paid_eval.ps1`, ≤ $0.02 per mode).
- "Viewed" timing on a real phone, including a locked screen.
- Shadow on a real call.
- Deployment to the laptop: **not deployed, by instruction.**

## FAILED
- 10:06 real call: process loopback on WhatsApp returned silence. Mitigated by the automatic device-loopback fallback (above). The root cause is not fixed, so per-app (WhatsApp-only) capture does not work on this laptop yet.
- None other open. Found and fixed during the build: a resampler length test bug (the test overshot its input) and a mock
  test that expected a question while the interviewer's own question was still unanswered (the engine was right to hold back).

## UNTESTED (needs the Windows laptop and/or Ashwin)
| Item | Who / what is needed |
|---|---|
| `probe` with the Buds 3 connected (Headphones / Headset / Hands-Free endpoints active) and WhatsApp running | Ashwin: take the buds out of the case / connect them, install and start WhatsApp |
| Process-loopback activation (raw COM interop: `VAD\Process_Loopback`) on Windows 11 build 26300 | Laptop. Falls back to device loopback that follows the active endpoint if it fails |
| Following device loopback switching between the HFP and A2DP endpoints | Laptop + buds |
| `config-test` (key present, models available), `--realtime`, `--paid-smoke` | Laptop with OPENAI_API_KEY set by Ashwin |
| Live Realtime transcription quality and latency (Indian English, names) | Real call, paid (about $0.017 per speech-minute) |
| Live question quality on a REAL call with client audio (replay verified 10:51); new loudest-endpoint loopback following and the incoming-silence warning | Ashwin: a short WhatsApp test call with setup B (laptop mic + buds Headphones) |
| Budget cap and 120-minute cap with real billing | Unit-tested only; billed cost not verified |
| Behaviour if Wi-Fi drops mid-call (recording continues, transcription reconnects with bounded retries) | Logic implemented, not exercised against the real API |
