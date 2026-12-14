# Architecture

One .NET 8 process on the interviewer's laptop. No database, no cloud backend, no accounts. Everything is stored as files under `sessions/<timestamp>_<mode>[_label]/`.

```
 laptop mic ──► NAudio WASAPI capture ─┐                       ┌─► sessions/…/audio/mic.wav, incoming.wav, mixed.wav
 far-end audio (WhatsApp process       ├─► Recorder (24 kHz) ──┤
 loopback → device loopback fallback) ─┘        │              └─► (always on; independent of AI)
                                                ▼ VAD segments (only with external-AI consent)
                                    RealtimeTranscriber (OpenAI realtime WS) ─► transcript.jsonl/.md  (EVIDENCE)
                                                │
                                                ▼  trigger rules (words, pauses, rate limit, manual tap, closing)
                         QuestionEngine / Adaptive layer (Responses API, store:false, strict JSON schema)
                                                │  guidance_kind, significance, thread, coverage updates,
                                                │  new information, requirements, next decision
                                                ▼
                         Significance gate (mode × sensitivity × feedback learning × phase × rate) ─► at most 1 cue
                                                │                                       or silence ("Listening…")
                                                ▼
         ConversationState (phase, current thread, threads for later, knowledge with provenance, coverage)  (INTERPRETATION)
                                                │
               Kestrel dashboard: SSE stream + token-protected JSON API ─► phone / laptop browser (wwwroot/index.html)
                                                │
                                   Stop & save ─► Exporter + Account: summary.md, requirements.md, conversation_account.md,
                                                  conversation_state.json, cues.csv, questions.jsonl, downloads ZIP
```

## Components (src/DiscoveryCopilot)
| Folder / file | Role |
|---|---|
| `Audio/` | `WindowsCapture.cs`, `ProcessLoopbackCapture.cs` (Windows-only, `WINDOWS_AUDIO`), `Recorder.cs` (resample, mix, limiter, WAV), `Vad.cs`, `CaptureSource.cs` (incl. synthetic sources for tests) |
| `Ai/` | `OpenAiClient.cs` (Responses API), `Transcriber.cs` (realtime WS + mock), `QuestionEngine.cs` (prompts, schema, mock engine), `Adaptive.cs` (listening-first rules, cue kinds, gate), `SessionContext.cs` (optional private brief + coverage register), `PriorCallSummary.cs` (follow-up calls), `Budget.cs` (cost estimate + caps) |
| `Session/` | `SessionController.cs` (lifecycle, consent, triggers), `Conversation.cs` (state, threads, phases), `Models.cs` (knowledge store, provenance), `Account.cs` (offline after-call account + Mirror), `CueLog.cs`, `Exporter.cs`, `Recovery.cs` (incomplete sessions) |
| `Web/` | `DashboardServer.cs` (Kestrel, token + CSRF auth, LAN-only binding, SSE), `SessionDownloads.cs` |
| `Tools/` | `SelfTest.cs`, `Evaluate.cs`, `Probe.cs`, `Feasibility.cs`, `ConfigTest.cs`, `SummarizeContext.cs` |
| `wwwroot/` | `index.html` (calm Prepare → Converse → Understand view), `classic.html` (original v0.1 dashboard, kept) |

## The six "capabilities" from the redesign brief
They are **roles expressed in prompts and code paths**, not separate agents or classes:
- **Listener**: VAD + transcription + "listening" as the default output.
- **Explorer**: `let_continue`, `connection`, `revisit_thread`, threads for later.
- **Context Architect**: knowledge store where each statement carries a source (`client_stated` / `interviewer_stated` / `implied`); preparation notes are always labelled hypotheses; commitments are kept only with a verified verbatim quote; coverage register; prior-call summary. (The brief's five-way provenance, known / said / inferred / needs verification / agreed, is approximated by these labels and the account's sections; it is not implemented as five explicit tags.)
- **Navigator**: phases, significance gate, objective questions held during open exploration, `next_decision`.
- **Commercial Strategist**: background only; budget/price talk is tracked, commitments need a verbatim action quote.
- **Mirror**: observable counts and timings only (talk share, turns, question turns, long stretches, possible interruptions).

## Key decisions (and why)
| Decision | Reason |
|---|---|
| Native .NET + NAudio, no Electron | Separate mic and per-process loopback tracks, low resource use, single exe |
| SSE + vanilla HTML | Phone dashboard with no build step; reconnect gets a full snapshot |
| Files, not a database | Inspectable evidence; easy deletion; no server |
| Cloud models (OpenAI) for transcription + reasoning, not local Whisper | Owner's choice on 27 Nov 2026 for latency/quality; a local path is a roadmap item (sovereignty) |
| `store:false`, strict schema, static prompt prefix for caching | Data minimisation, parseable output, cost |
| Silence as a first-class output; one cue max | Reduce cognitive load and interrogation feel |
| Evidence never overwritten by interpretation | Transcript/audio written only by recorder and transcriber; interpretation goes to separate files |
| Recording independent of AI | A failed API must not lose the conversation |

## Build targets
`net8.0-windows` (defines `WINDOWS_AUDIO`): the real app. `net8.0`: cross-platform build for tests, replay, evaluate and synthetic audio; `run` prints that live capture needs Windows.
