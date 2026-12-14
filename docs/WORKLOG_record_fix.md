# Recording-after-consent fix — 4 Dec 2026

## Diagnosis (laptop, ~10:59 IST, local exec allowed)
- No DiscoveryCopilot process; port 8765 idle.
- No session folder from 2026-12-04. Newest live session remains `sessions/20261127_110110_live`.
- `config.local.json` still pins `MicDevice: "Microphone Array"`; SessionCostCapUsd 5.0.
- `Start()` creates the session directory before the recorders, so a missing folder means Start never ran (or failed before CreateDirectory). Recording is not gated on ExternalAi consent.

## Root cause
Dashboard `post()` did `r.json().catch(()=>({}))` and the consent button always hid the modal. A 401 HTML "Access token required" page (stale or missing token after a reopen) or an empty 400 CSRF body became `{}`, no error was shown, and recording never started. This matches "context is fine" (the Prepare page loaded earlier with a valid token) plus no session folder after clicking consent.

## Fix (box, compiled, not yet deployed)
- `DashboardServer.cs`: API 401/400 now return JSON `{error:...}`; `/api/consent` is try/catch and logs `Consent/start failed`.
- `index.html` and `classic.html`: `post()` surfaces network / non-JSON / 401 errors; the consent modal stays open and shows the message unless the response is ok.
- `SessionController.Start`: recorder / SourceFactory failures return a clear error instead of an uncaught 500; the session folder is left in place for diagnosis; Phase stays Ready so a retry can start a new folder.
- `tests/token_auth_test.sh`: asserts `POST /api/consent` without a token is 401 JSON.

## Box verification
- `dotnet build -f net8.0 -c Release` succeeded.
- selftest: 147 passed, 0 failed.
- token_auth_test.sh against a local replay on port 8861: all PASS, including the new consent 401 JSON checks. Authorized consent with `recording:false` correctly returns 400 `"Recording consent from all participants is required to start."`

## Deploy / real WAV test
- Fix zip staged: `/tmp/dc_record_fix.zip` also copied to `%USERPROFILE%\dc_record_fix.zip` (35 KB) while the laptop was still reachable.
- Backup, unpack into `C:\Projects\DiscoveryCopilot`, Windows Release rebuild, and the ~10 s recording-only consent test were **not** done: the laptop became unreachable (ListMachines `connected: false`) immediately after the zip copy. Do not claim WAV growth yet.
- When the laptop is back: confirm no DC process and no session mtime < 2 minutes; zip backup excluding bin/obj/sessions; copy the five files; keep `config.local.json` and `sessions`; build `net8.0-windows` Release; start on a test port, POST `/api/consent` `{recording:true,externalAi:false}`, wait ~10 s with a short system sound so loopback has signal, stop, confirm `mic.wav` and `incoming.wav` both grow.

## Regular (cellular) calls — inventory only, no installs (4 Dec ~10:59 IST)
The app records only the laptop mic and laptop playback. A cellular call that stays on the OnePlus 13 cannot be captured.
Already present: Microsoft Phone Link (`Microsoft.YourPhone` 1.26101.119.0); `PhoneExperienceHost` and `YourPhoneAppProxyHost` running; OnePlus 13 paired (Hands-Free HF Audio + A2DP SNK); OnePlus Buds 3 endpoints present; Microphone Array (Realtek) OK.
Options with no new install:
1. Phone Link Calls (if enabled): far-end audio plays on the PC. Use device loopback, not WhatsApp process loopback. Keep the Realtek mic on setup B. Mute other PC audio.
2. Use the laptop as the phone's Bluetooth headset (already paired). Often switches to HFP (narrowband, same quality issue as buds Hands-Free).
3. Phone on speaker next to the laptop mic: one mixed, poor-quality track, not a proper two-track recording.

## Deploy and real test — 4 Dec 2026, 11:09–11:11 IST
- Laptop idle: no DiscoveryCopilot process; no session mtime under 2 minutes. `config.local.json` unchanged (`MicDevice: Microphone Array`, cap $5).
- Backup: `C:\Projects\DiscoveryCopilot_pre_record_fix_20261204_110927.zip` (1,074,597 bytes; src/tests/docs/wwwroot/context/config, no bin/obj/sessions WAVs).
- Copied the five files from `%USERPROFILE%\dc_record_fix.zip`. config.local.json and sessions timestamps unchanged.
- `dotnet build -f net8.0-windows -c Release` succeeded (1 existing CS0067 warning). Exe mtime 2026-12-04 11:09:43 IST, 151,552 bytes. Built `wwwroot/index.html` 32,718 bytes.

### Recording-only dashboard test (port 8767, `--label recfix_verify`, no AI)
- Unauthenticated `POST /api/consent` with `X-Requested-With: dc`: **401**, `Content-Type: application/json; charset=utf-8`, body `{"error":"Access token required. Scan the QR code shown in the laptop console, or open the full URL printed there."}`
- Authenticated consent `{recording:true,externalAi:false}`: **200** `{"ok":true}`. Session `sessions/20261204_111044_live_recfix_verify`. `consent.json`: Recording true, ExternalAi false, ConfirmedAt 2026-12-04 11:10:44 IST.
- Capture: hybrid WhatsApp process loopback + device fallback. At 11:10:54 IST: process loopback silent >5 s while the output device had signal — switched to device loopback.
- Stopped via `/api/recording/stop` (200, exportedTo that folder). Test process killed; port 8767 not listening.
- WAVs (24 kHz, 16-bit, mono), each **704,686 bytes, 14.68 s**:
  - `mic.wav`: full-file RMS 896, peak 11029; ambient then speaker bleed once the tone played.
  - `incoming.wav`: silent for the first ~4 s (process loopback), then strong tone after fallback (per-second RMS ~16,379, peak 31,423; full-file RMS 12,220).
  - `mixed.wav`: same size/duration.

### Live app
- Test instance stopped. Live instance started: PID **6068**, listening on `http://127.0.0.1:8765/` and `http://<laptop-LAN-IP>:8765/`. Token is only in the laptop console / QR — use a fresh link from that window for consent.
