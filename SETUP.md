# Discovery Copilot v0.1 – Setup (Windows 10 2004+/11)

## 1. Install once
1. .NET 8 SDK: `winget install Microsoft.DotNet.SDK.8`
2. WhatsApp Desktop (Microsoft Store), linked to your phone.
3. OpenAI key, kept out of chat. Use **either**:
   - `setx OPENAI_API_KEY "sk-..."` in PowerShell, then open a **new** terminal; or
   - `START.bat store-key` (hidden prompt, saved in Windows Credential Manager as `DiscoveryCopilot/OPENAI_API_KEY`).
4. Copy this folder to `C:\Projects\DiscoveryCopilot`.

## 2. Check
```
START.bat selftest        offline logic checks (free)
START.bat config-test     key present? models available? (free: GET /v1/models only)
START.bat config-test --realtime --paid-smoke   opens a transcription session (no audio) + 1 tiny Responses call (< $0.001; dev cap $0.25)
START.bat probe           Windows build, mics/outputs, WhatsApp process, earbuds setups A/B
```

## 3. Milestone A – audio feasibility (needs a consenting test participant on a real WhatsApp call)
```
START.bat feasibility --setup both --seconds 30
```
- **Setup A**: OnePlus Buds 3 mic (Hands-Free/HFP) + buds output. Windows switches the buds to Hands-Free mode, so the
  call sounds like a phone call both ways (8–16 kHz speech audio).
- **Setup B**: laptop Realtek mic + buds **Headphones** (A2DP stereo). In WhatsApp, open Settings > Calls and set
  Microphone = laptop mic and Speaker = Headphones (OnePlus Buds 3). If anything opens the buds mic, Windows switches
  to Hands-Free and the Headphones endpoint goes silent.
- Incoming audio: on this laptop, WhatsApp process loopback returned silence in the real call test, so the app automatically falls back within about 5 s to device loopback on the endpoint WhatsApp is using (logged). **Mute other apps' audio during calls.** Run `START.bat sessions` during a call to see which process and device is playing the audio.
- Design: incoming audio is captured with **WhatsApp process loopback**: only WhatsApp audio is captured, on whatever output
  device it uses. If that's unavailable, the app falls back to device loopback that **follows the endpoint WhatsApp is
  actively using**, which handles the HFP/A2DP switch. In that fallback all apps on that output are captured, so mute
  other audio.
- All inputs (48 kHz, 44.1 kHz, 16/8 kHz HFP) are resampled to 24 kHz mono PCM16, the transcription format.
- **Pass = you listen to `sessions/feasibility_*/audio/mixed.wav` and hear both voices clearly.** Level checks alone are not a pass.

Manual overrides work on any command: `--mic "Realtek"`, `--render "Headphones"`, `--loopback device`, `--setup a|b`.
To make them permanent, put them in `config.local.json` (git-ignored), for example:
```json
{ "Audio": { "MicDevice": "Realtek", "LoopbackMode": "Process" }, "SessionCostCapUsd": 5.0 }
```

## 4. Interview
1. Fill `context/client_summary.md` (keep confirmed facts and hypotheses separate), plus `session_objectives.md` and `keywords.txt`.
2. Start WhatsApp, then run `START.bat`. The dashboard opens on the laptop. On the phone, scan the console QR code (or the
   one under "Status details"). The phone must be on the same Wi-Fi. When Windows Firewall asks, allow **Private networks only**.
3. Press **Start** and confirm consent. Recording consent is required. Leave external-AI consent unticked for
   recording-only mode (nothing leaves the laptop).
4. **Stop & save** (or Ctrl+C in the console) writes `sessions/<timestamp>_live/`: `audio/mic.wav`, `audio/incoming.wav`,
   `audio/mixed.wav`, `transcript.md/.jsonl`, `questions.jsonl`, `requirements.md`, `summary.md` and `session.json`.

Free rehearsal: `START.bat replay` (synthetic interview, offline rule-based questions). `START.bat replay --ai` uses the real
question model on the same synthetic text, at roughly $0.0005 per suggestion with gpt-6-luna.

## Models, costs and limits (from developers.openai.com, fetched 2026-11-27)
| Use | Model | Documented price | Notes |
|---|---|---|---|
| Live transcription | `gpt-live-transcribe` | $0.017 / audio minute | Realtime WS `?intent=transcription`, client-side commits (no server VAD), no speaker labels/timestamps |
| Questions (default) | `gpt-6-luna` | $0.10 in / $0.01 cached / $0.125 cache-write / $0.50 out per 1M tokens | Responses API, structured outputs |
| Questions (high) | `gpt-6.2-sol` | $2 / $0.10 / $2.50 / $10 per 1M | Rejects reasoning effort `none`. The app uses `low` |

- Audio is only streamed while someone is speaking (local voice detection), so a 120-minute call costs less than
  120 × $0.017 = $2.04. Automatic suggestions are limited to 2 per minute and run only after a meaningful turn.
- Caps: $5 estimated per session (app-side estimate, shown on the dashboard as "Session cap"; it is NOT your OpenAI balance, which the app cannot see) and 120 minutes. When either is reached, paid AI stops and **recording continues**.
  Costs shown are estimates. The OpenAI usage dashboard has the billed amounts.

## Speaker identification limits
Transcription runs on ONE mixed stream, and `gpt-live-transcribe` returns no speaker labels. "Me (est.)" and
"Client (est.)" are guesses based on which local track was louder during each turn. They're unreliable when both people
talk at once. The separate `mic.wav` and `incoming.wav` files are the ground truth.

## Privacy and retention
- Recordings and exports stay in `sessions/` on this laptop. Nothing is uploaded automatically. `.gitignore` excludes
  sessions, keys and client context.
- The API key is read on the server side only (from the environment or Credential Manager). It never goes to the browser,
  the logs or disk.
- The dashboard binds only to localhost and private LAN IPs, rejects non-private clients, and needs a random per-run
  token (cookie after the first visit).
- Responses API requests use `store: false`. Per OpenAI's data-controls page (fetched 2026-11-27), API data isn't
  used for training by default. Abuse-monitoring logs can hold prompts and outputs for **up to 30 days**, or longer
  if the law requires it. With `store:false`, `/v1/responses` keeps no application state, apart from documented
  exceptions such as encrypted prompt-cache data that is held for up to 24 hours. `/v1/realtime` keeps no application
  state but is still subject to abuse monitoring. Zero Data Retention needs separate approval from OpenAI.
  **This app does not and cannot guarantee zero retention.**

## Downloading recordings
After **Stop & save**, the dashboard's **Recordings & downloads** card lists that interview's files: the recording with both voices (`mixed.wav`), each separate track, the summary, transcript, requirements and questions. It also offers **Download all (ZIP)**, and you can play the recording in the page. Past sessions are listed underneath. This works on the phone and the laptop, and the links only work with the dashboard's access token. Files also stay in `C:\Projects\DiscoveryCopilot\sessions\<session>\`.

## Audio setup that works (verified 2026-11-27)
Laptop mic plus buds as headphones (setup B). Set WhatsApp > Settings > Calls to Microphone = Microphone Array (Realtek), Speaker = Headphones (OnePlus Buds 3). `config.local.json` pins the app's mic to "Microphone Array". If the dashboard shows "No client audio for 20 s", check those WhatsApp settings.

## Live session context (question engine's primary guide)
Put the authoritative session brief at `context/research/03_Live_Session_Context_<client>.md` (git-ignored; any `*Live_Session_Context*.md` there, or `context/session_context.md`, is picked up; the newest wins). The app:
- sends it as a **stable instruction prefix**, together with `client_summary.md` and `session_objectives.md`, identical on every request so OpenAI prompt caching applies (`prompt_cache_key`). v2.0 is about 11k tokens, roughly $0.002 per request uncached and much less cached on gpt-6-luna. Section 0 (Interview compass) is weighted highest.
- tracks its **coverage register** (A01…G01, plus client-specific topic groups defined in the private context file) with statuses unknown/partial/answered/not_applicable/deferred/declined/conflicted. The dashboard shows "Coverage: core X/Y". "Core when confirmed" topics count only once activated.
- **Wrap-up question** button: asks for a closing question that targets the unresolved B01, B03, D01–D04 and G01.
- On Stop, writes the section-10 post-interview report into `summary.md`, and the coverage register table into `requirements.md`.

## Second call (prior-call summary)
If `context/prior_call_summary.md` is present, the app treats this as a follow-up. Prepare shows **Building on call 1**. The summary is added to the cached instruction prefix (so it is not re-sent in full as new text on every later read once cached). Already-answered coverage items and topics are seeded so they are not re-asked, and unexplored threads start in *Threads for later*. Fictional replays and `evaluate` use `--sample-context` and do not load this file. The summary is private (git-ignored, not packaged) and should stay only in this project's `context/` folder.

## Calm live view (listening-first prompts, default since 2026-11-27)
- The phone/laptop page now has three views. **Prepare**: context, what you hope to learn, prompt sensitivity. **Converse**:
  the current thread, at most one prompt or "Listening…", threads for later, feedback taps, and everything else under *More*.
  **Understand**: the account of the conversation.
- **Sensitivity:** Calm (default; a prompt only when clearly valuable, at most about one every 90 s), Balanced (about 45 s),
  Active (about 20 s). Set it on Prepare, or in `config.local.json` as `"SuggestionSensitivity": "calm|balanced|active"`.
  `"SuggestionMode": "classic"` restores the old objective-first behaviour (also selectable under *Prompt style*). The old
  page is still at `/classic.html`.
- **During the call:** *More* → **New question** always gives one question. **Wrap-up** gives the closing question (critical
  gaps). **Pause prompts** stops automatic reads; recording and transcription continue.
- **Feedback taps** (*How is it going?* / *How did it go?*) are private. They are saved in `sessions/<s>/feedback.jsonl` and
  `profile/feedback_history.jsonl` (git-ignored) and tune this call and later ones. Delete `profile/` to reset the learning.
- **After Stop & save:** `conversation_account.md` (offline account, free), `conversation_state.json` (interpretation), plus the
  usual files. The *AI account* tab writes `conversation_account.ai.md` with one paid call; its estimated cost is shown first
  (estimated at roughly $0.003 for a 30-minute call at the configured gpt-6-luna prices; not yet observed on a paid run).
- **Crash recovery:** if the app is closed without Stop & save (crash, power loss), the next start rebuilds
  `transcript.md/.jsonl` and `questions.jsonl` from the live logs, repairs the WAV headers and writes `RECOVERED.md`. Nothing is
  deleted; a session touched in the last 2 minutes is left alone.
- **Rehearse for free:** `START.bat replay samples\eval_conversation_02.json --sample-context` (fictional call, mock engine,
  fictional context). Compare modes with `START.bat evaluate` (free) or `evaluate --ai` (paid, fictional data, capped).

## Live-help modes, Shadow, Mute and the cue log (2026-11-27)
- **Mode.** Choose it in *Prepare → Live help*, or set `"SuggestionMode"` in `appsettings.json` to `after_call` | `quiet` | `adaptive` (default) | `classic`.
  - *After-call only* makes **no live AI reads** (zero live cost). Recording, transcription and the post-call account still work.
  - *Quiet* reads only when you tap **New question**.
- **Display.** Set it in Prepare or with `"PromptDisplay": "live" | "shadow"`. Shadow computes and logs cues but only ever shows "Listening…". Afterwards, open *Understand → Cues*.
- **Mute.** Tap *Mute cues* during the call. It lasts for the rest of the session or until *Unmute*. A New question tap still answers.
- **Files per session:**
  - `cues.csv` uses the research template columns, one row per read including silences. *Reviewer label* is left blank.
  - `cue_events.jsonl` holds lifecycle events (shown / viewed≈ / dismissed / asked / expired / shadow / muted).
  - Both are in the downloads ZIP. If a session crashed, recovery rebuilds `cues.csv`, but events after the last read may be missing.
- **Mode comparison on fictional data:** `DiscoveryCopilot evaluate [--sensitivity calm]`, or the paid run `tests\paid_eval.ps1` (≤ $0.02 per mode).
- **The research pack** (`context/research/pack_v1/`) is private. It is git-ignored and excluded by `tools/package.sh`, and must never be copied to shared locations.
