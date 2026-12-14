# Demonstration (synthetic data only)

Everything here uses **invented** data: `samples/eval_conversation_02.json` is a fictional seven-minute discovery call with "Hill Pantry", a made-up family snack business (people, places, numbers and quotes are all invented). The preparation context is `samples/context/` (fictional). No real recording or client material is involved.

## What is live functionality vs mock-up
| Demo step (from the brief) | What you will actually see | Live / mock |
|---|---|---|
| 1. Initial description of a business | Prepare screen shows the (fictional) objectives; the replay starts with the owner's origin story | **Live app**, replayed transcript instead of live audio |
| 2. Missing context identified | "Open gaps" / "Open questions" in `requirements.md` and the account; coverage under *More* | **Live app**; with the free mock engine the gaps come from keyword rules, so they are generic and partly wrong (e.g. it lists "Client identity & role unknown" although the owner has described the business and their role) |
| 3. Contextual follow-up questions | At most one cue at a time, often none ("Listening…"); *New question* gives one on demand | **Live app**. Mock engine = rule-based, checklist-like questions. Model-written, context-specific questions need `--ai` (paid, key required) |
| 4. New answers incorporated | Current thread, threads for later ("my nephew…" reel tangent at 02:20), statements list | **Live app** (mock threads are the first words of the turn) |
| 5. Ambiguous / conflicting statement clarified | 02:44 **Clarify: is that how it works now, or how it used to work?** after the owner gives a muddled account of order channels; the owner clarifies at 03:25 | **Live app**, mock rule (screenshot `docs/screenshots/04_…png`) |
| 6. Structured requirements summary | After *Stop & save*: account with separate sections (evidence / interpretations / discoveries / open questions / commitments genuinely agreed / Mirror), `requirements.md` | **Live app, offline account**. The richer AI account is paid and **untested** |
| 7. Unresolved questions | "Open questions" and "Threads still open"; only one commitment is kept (the interviewer's verbatim "I'll send you a short outline … by Friday"); the budget guess, pilot idea and "might share our sales sheet" are **not** recorded as commitments | **Live app** |

Real captured output from 14 Dec 2026: `demo/sample_output_20261214/` (console log, transcript, cues, requirements, account).

## Run it
```bash
dotnet build src/DiscoveryCopilot/DiscoveryCopilot.csproj -c Release -f net8.0
dotnet src/DiscoveryCopilot/bin/Release/net8.0/DiscoveryCopilot.dll replay samples/eval_conversation_02.json --sample-context --speed 2 --no-browser
# open the "Laptop browser" URL it prints (contains a one-time token), tick both consent boxes, press Start
```
On Windows: `START.bat replay samples\eval_conversation_02.json --sample-context --speed 2` (opens the browser itself). Use a phone-sized window (about 412 px wide) for the recording. Speed 2 gives a ~3.5-minute replay; you will cut to the moments below.

Headless (no browser), to regenerate the sample output: add `--headless --speed 30 --seconds 60`. At high speed the gate gets fewer reads, so fewer cues appear.

Model-backed variant (optional, paid, fictional data): add `--ai` with `OPENAI_API_KEY` set. Expect well under $0.02 for one replay (27 Nov 2026 paid replay: est. $0.0058). Label any footage of this as "real model, fictional data".

## Two-minute recording walkthrough
| Time | Screen | Say (suggested) |
|---|---|---|
| 0:00–0:15 | README title, then Prepare screen | "Discovery Copilot is a local interview copilot. This demo uses a fictional business and a replayed transcript, with the free offline engine. Nothing leaves the laptop." |
| 0:15–0:30 | Live-help modes and the consent dialog | "Nothing starts without consent. Recording and external AI are separate choices; recording-only is supported. The default mode is Adaptive calm: mostly silent." |
| 0:30–0:50 | Live view during the origin story: "Listening…" | "While the owner tells their story, it deliberately shows nothing. Silence is a designed outcome, not a failure." |
| 0:50–1:10 | 02:20 thread for later, 02:44 **Clarify** cue, then her clarification | "A tangent is parked, not chased. When the description of order channels is ambiguous, one optional clarification appears. I can dismiss it with one tap." |
| 1:10–1:25 | *More*: New question, feedback taps | "If I want a question, I ask for one. I can also tell it 'I felt rushed'; that tunes my future sessions and is stored apart from the evidence." |
| 1:25–1:50 | Stop & save → account | "After the call it separates what was said, with timestamps, from interpretation. Only one commitment is kept, because only one was actually made and the quote is in the transcript. The budget guess and the pilot idea are not commitments." |
| 1:50–2:00 | Open questions / LIMITATIONS.md | "Open questions can be carried into a follow-up call through a prior-call summary file. This offline engine is rule-based; real-model behaviour has only been tested on fictional data so far." |

Do not show: `context/`, `sessions/` from real calls, the console window (it shows the access token and a LAN address), or any real client name.
