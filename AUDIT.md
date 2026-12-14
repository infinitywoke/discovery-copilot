# AUDIT – Discovery Copilot before the conversation-intelligence redesign (2026-11-27)

## What the app actually is
- **Stack:** .NET 8 console app (`net8.0-windows` for live audio, `net8.0` for box tests). NAudio WASAPI capture, with a custom
  process-loopback COM path, a loopback source that follows the active endpoint, and a hybrid incoming source. Kestrel minimal
  API with Server-Sent Events. One static page, `wwwroot/index.html`, written in vanilla JS.
- **There is no** Node, React, database or SQLite. Sessions are plain files under `sessions/<stamp>_<mode>/`.
  The redesign keeps it that way. It adds no dependencies, no packages and no build tooling.
- **AI:** Realtime transcription (`gpt-live-transcribe`) and the Responses API (`gpt-6-luna`). Requests use a strict JSON schema
  and `store:false`. The instruction prefix is cacheable (`prompt_cache_key`). AI starts only after consent. Recording is fully
  independent of AI.

## How it behaved (objective-first)
- Every background read (at most 2 per minute, after 20 new words or 60 words mid-turn) returned a `primary_question`. The prompt
  required "ALWAYS fill primary_question", so the big card **always showed a coverage question**, either "ask now" or
  "standby". The system's main question was "which register topic is still unknown?", not "what is happening in this
  conversation?".
- Header pills showed phase, elapsed time, estimated cost against the cap, AI status and connection. Two level meters were
  always visible. The screen also carried the transcript, the downloads card and the coverage details.
- Nothing modelled stories, tangents, connections or silence as a good outcome. There was no feedback loop. The post-call
  output was a structured professional report (`summary.md` + `requirements.md`), which reads like minutes.

## Retained (unchanged behaviour)
| Area | Notes |
|---|---|
| Recording pipeline | Separate mic/incoming/mixed WAVs; 2 s flushes; recording continues if transcription or reasoning fails; the pinned Realtek mic (`config.local.json`); hybrid/following loopback; the Bluetooth-mic warning |
| Consent gate | No capture or AI before consent; recording-only mode; `consent.json` per session |
| Security | Token auth (header / `?t=` / Lax HttpOnly cookie), CSRF header on POST, LAN-only binding, key from env/Credential Manager, key and token never logged |
| Limits | $5 session cap, 120-minute cap, ≤2 automatic reads per minute, `store:false`, prompt caching, the 5 s throttle on manual requests |
| Session context v2.0 | Static prefix, section 0 weighted highest, 33-topic coverage register, CLOSING trigger, section-10 report at export |
| Downloads | `/api/sessions`, file and ZIP endpoints, path safety, the past-sessions list |
| Exports | `transcript.md/.jsonl`, `questions.jsonl`, `requirements.md`, `summary.md`, `session.json`; existing session folders are untouched |
| Old UI | Kept, unchanged, as `/classic.html` (works against the same session) |
| Objective-first engine | Kept as `SuggestionMode: "classic"` for comparison, fallback and evaluation |

## Simplified (moved off the default screen; not deleted)
| Was | Now |
|---|---|
| Header pills for cost, AI, model, levels | One quiet status line: recording dot, time, "Transcribing" / "Recording only" / "AI stopped (cap)", connection. Cost, levels and devices are under *More → Audio and status* |
| Always-visible level meters | Replaced by a truthful alert that appears **only** when something is wrong (no audio from the other side for 20 s, budget stop, AI read failing) |
| Coverage register line under the question | *More → Structured analysis*, together with the standby objective question, requirements, statements and gaps |
| Big "New question", "Asked", "Pause suggestions", "Wrap-up" buttons | Still there, under *More* (New question / Wrap-up / Pause prompts); Asked/Dismiss sit only on a shown prompt |
| Live transcript card | Collapsed under *More → Transcript* |

## Changed
| Area | Change |
|---|---|
| Suggestion logic | New default `SuggestionMode: "adaptive"`. The same single request per read now also returns: conversation phase (A/B/C), the current thread in natural language, novelty, guidance kind (`listening`, `let_continue`, `connection`, `follow_up`, `clarification`, `revisit_thread`, `objective_question`, `wrap_up`), significance, threads for later, stories, and explicit commitments. **Silence (`listening`) is a first-class output** |
| Selection | A server-side gate (`Adaptive.Decide`) shows at most one prompt, and only if significance meets the sensitivity threshold (calm = high only, balanced = medium+, active = low+; clarifications get one step of leeway) **and** enough time has passed since the last prompt (calm 90 s, balanced 45 s, active 20 s). Objective questions are held in phase A. Manual "New question" always returns one; Wrap-up always returns the closing question |
| Call frequency | Adaptive/calm reads after 2× the classic word threshold (40 words), balanced after 1.5×. Same rate limiter and caps, so it never spends more than classic |
| Background register | Still updated on every read (coverage, requirements, statements) and visible on demand |
| Commitments | Kept only if their quote appears verbatim in the original transcript; otherwise discarded and counted |
| Feedback | New. Six taps (rushed, interesting moment, wanted to explore, too many suggestions, lost the thread, flowed naturally), saved to `feedback.jsonl` per session and `profile/feedback_history.jsonl`. A tap changes the current session at once and the defaults for later sessions (see `docs/EXPERIENCE.md`) |
| After | New offline **account of the conversation** (`conversation_account.md`, free, always written at export), plus an on-demand AI account (`conversation_account.ai.md`, one paid call with its estimated cost shown first). Interpretation is saved separately in `conversation_state.json` |
| Crash recovery | New. At startup, interview sessions that never reached export (and have not been touched for 2 minutes) get a rebuilt `transcript.md/.jsonl`, `questions.jsonl`, WAV headers repaired, and `RECOVERED.md`. Live logs are never modified or deleted |
| Replay clock | Replay now uses the conversation's own timeline as session time, so prompt timestamps match transcript timestamps |
| Tools | `evaluate` command (classic vs adaptive, simulated clock); `replay --sample-context` (fictional context only) |

## Removed
- Nothing. No endpoint, file format, config key or session data was removed.

## Round 2 additions (2026-11-27 evening, after the private research pack)
- **Added:**
  - four live-help modes (after-call only / quiet on-request / adaptive calm / classic);
  - a Shadow display;
  - Mute;
  - the cue lifecycle (topic/time/replace expiry, viewed≈/dismissed/asked events);
  - the `cues.csv` cue log in the template format;
  - a Cues tab and an account section;
  - a 4-mode `evaluate`;
  - a reflection cue kind, `next_decision`, cross-chunk thread memory, the "already answered" rule, "acknowledgement ≠ commitment" (code + prompt) and "never speak on his behalf".
- **Retained:** all previous modes and screens (classic remains selectable), capture and recording code (untouched), consent, token auth, caps, `store:false`.
- **Removed:** nothing. The old "Prompt style" toggle became the four-way *Live help* selector.
