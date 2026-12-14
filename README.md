# Discovery Copilot

*Research framing (provisional): **cognitive-inquiry-engine**, an adaptive-inquiry layer that helps one person understand another person's needs without taking over the conversation.*

Discovery Copilot is a local, consent-first, real-time **interview copilot** for business discovery conversations. It runs on the interviewer's Windows laptop. It records both sides of a call on separate tracks, transcribes them, and (only if every participant agreed to external AI processing) suggests **at most one** short, optional cue at a time on a phone-friendly dashboard. Most of the time it deliberately shows nothing ("Listening…"). After the call it writes an account that keeps **what was said** (verbatim, timestamped evidence) apart from **interpretation, hypotheses, open questions and genuinely agreed commitments**.

> Design principle: *"Structured behind the scenes. Human in the interaction."*

It was developed in November–December 2026 during a consulting engagement with a small agricultural business, to support real discovery calls between a digital-agency owner and a prospective client. No client material is included in this repository (see [PRIVACY.md](PRIVACY.md)).

## Status (14 Dec 2026), in one paragraph
Working prototype, single user, Windows-only for live audio. Recording of both call sides was verified on real hardware (27 Nov and 4 Dec 2026). The intelligence layer is verified **offline** (rule-based mock engine, 146 self-test checks, API tests) and in a **small number of paid runs on fictional data**. Its usefulness in real conversations has **not** been evaluated with participants. See [IMPLEMENTATION_STATUS.md](IMPLEMENTATION_STATUS.md) and [VERIFICATION_REPORT.md](VERIFICATION_REPORT.md).

## What it does
| Area | What exists |
|---|---|
| Capture | Laptop mic + far-end audio (per-process WASAPI loopback for WhatsApp Desktop, falling back to the output device) → `mic.wav`, `incoming.wav`, `mixed.wav`. Recording never depends on the AI. |
| Consent | Nothing starts until the interviewer confirms recording consent; external AI processing is a separate checkbox. **Recording-only mode** if AI is not authorised. |
| Transcription | OpenAI realtime transcription (WebSocket), optional. |
| Live guidance | Responses API (`store:false`), strict JSON schema. Four modes: *After-call only*, *Quiet on request*, *Adaptive calm* (default), *Objective-driven (classic)*; sensitivity calm/balanced/active; *Shadow* (log cues, show none); *Mute*. |
| Conversation state | Phases (open exploration → emerging understanding → focused → reflection), current thread, threads for later, coverage register, knowledge store with provenance. |
| After the call | Offline account (evidence vs interpretation vs open questions vs verified commitments), requirements list, cue log (`cues.csv`) for human review, downloads (WAV/transcript/ZIP). Optional AI account (paid). |
| Safety rails | Spend cap ($5) and time cap (120 min) per session, LAN-only dashboard with random token + CSRF header, key only from env var / Windows Credential Manager, no inference of emotions, honesty, personality, financial capacity or motives. |

## Quick start
Live calls need Windows 10 2004+/11 and the .NET 8 SDK. The offline demo, tests and replay also run on Linux/macOS with .NET 8.

```bash
# any OS: build the cross-platform target and run the offline checks (no key, no network, no cost)
dotnet build src/DiscoveryCopilot/DiscoveryCopilot.csproj -c Release -f net8.0
dotnet src/DiscoveryCopilot/bin/Release/net8.0/DiscoveryCopilot.dll selftest
dotnet src/DiscoveryCopilot/bin/Release/net8.0/DiscoveryCopilot.dll evaluate          # 5 live-help modes on a fictional call
dotnet src/DiscoveryCopilot/bin/Release/net8.0/DiscoveryCopilot.dll replay samples/eval_conversation_02.json --sample-context --speed 2 --no-browser
```

```bat
:: Windows laptop, live use
setx OPENAI_API_KEY "<your key>"   :: in your own terminal; or: START.bat store-key
START.bat probe                    :: audio environment report
START.bat                          :: live interview; dashboard opens, phone QR in the console
```
Full instructions: [SETUP.md](SETUP.md). Demo script: [DEMO.md](DEMO.md).

## Documents
- [ARCHITECTURE.md](ARCHITECTURE.md): components, data flow, decisions
- [IMPLEMENTATION_STATUS.md](IMPLEMENTATION_STATUS.md): verified vs implemented-untested vs proposed
- [VERIFICATION_REPORT.md](VERIFICATION_REPORT.md): commands actually run, outputs, dates, privacy scan
- [DEMO.md](DEMO.md): synthetic demo and a 2-minute recording walkthrough
- [RESEARCH.md](RESEARCH.md): research possibilities, related work, testable hypotheses
- [PROJECT_HISTORY.md](PROJECT_HISTORY.md): timeline and contributions
- [PRIVACY.md](PRIVACY.md), [LIMITATIONS.md](LIMITATIONS.md), [ROADMAP.md](ROADMAP.md), [DEPENDENCIES.md](DEPENDENCIES.md)
- Historical working notes from development (kept as evidence, lightly redacted): [AUDIT.md](AUDIT.md), [TEST_RESULTS.md](TEST_RESULTS.md), [docs/](docs/)

## Who built it
**Ashwin Kini** defined the problem, goals, requirements, consent and privacy rules, research direction and acceptance criteria, made the product decisions, and tested on his own hardware and real calls. **The source code and most documentation were generated by an AI assistant (Grok Bot) working under his direction**, including this consolidation. See [PROJECT_HISTORY.md](PROJECT_HISTORY.md#contributions).

## License
**No license has been chosen yet.** Until one is added, all rights are reserved by the copyright holder(s). Ownership questions arising from the consulting engagement are still open. Third-party dependencies are MIT-licensed (see [DEPENDENCIES.md](DEPENDENCIES.md)).
