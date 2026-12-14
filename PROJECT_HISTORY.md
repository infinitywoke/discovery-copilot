# Project history

Times are IST (UTC+5:30). Sources: the development worklogs and test notes in this repository, and the owner's project conversation with the AI assistant.

## Origin
The project began during a consulting engagement in which the owner, who runs an AI-native digital agency, held discovery calls with the owner of a small agricultural business. The goal was a tool that helps the interviewer *listen and understand* (identify gaps, capture context, surface requirements and turn needs into actionable specifications) without turning a human conversation into an interrogation. Client-specific material is excluded from this repository.

## Timeline
| Date | Event |
|---|---|
| 27 Nov 2026 (morning) | **v0.1 brief** (task "CS-1"): local Windows app; record mic and WhatsApp Desktop audio on separate tracks; near-real-time transcription; one suggested question at a time on a phone dashboard; consent before any capture; recording-only mode when AI is not authorised; key from env var / OS credential store only; LAN-only dashboard with a token; `store:false`; recording independent of AI failures; local storage only. Owner chose OpenAI cloud models over local Whisper. |
| 27 Nov 10:13 | **Milestone A passed**: two-track capture (laptop mic + earbuds as headphones), confirmed by the owner listening to the mix |
| 27 Nov ~10:15–10:22 | QR/token bug on Android found and fixed; **Milestone C passed** (phone dashboard) |
| 27 Nov 10:22–10:35 | First live paid test: transcription worked; suggestions held back (only the owner spoke); far-end track silent due to an earbud mic switch. Fixed: mic selection, loopback following, standby question, manual trigger. Session cap raised from $3 to **$5**; post-call downloads added at the owner's request |
| 27 Nov 10:37–10:53 | Private session-context integration (coverage register); paid replay on fictional data PASS (est. $0.0058) |
| 27 Nov 13:41–14:20 | **"Conversation Intelligence" redesign** (task "CS-2") from the owner's brief: phases, six capabilities, intelligent silence, provenance, Before/During/After, feedback taps, Mirror, no inference of psychological traits. Audit-first; classic dashboard kept |
| 27 Nov evening | Round 2 after the owner's private research pack: cross-chunk context, already-answered memory, acknowledgement ≠ agreement, reflection cues, next decision. Live-help modes (after-call / quiet / adaptive / classic), Shadow, Mute, cue log (`cues.csv`) |
| 27 Nov | Real-model mode evaluation on fictional data: Adaptive calm 0 shown / 11 silences; Classic 12 shown / 188 words; Quiet 2 shown. Calm retuned (clarifications required when understanding is blocked) |
| 27 Nov ~20:20–20:46 | Follow-up-call support (`PriorCallSummary`) built from the owner's private first-call material (an ~84-minute first call). Box tests passed |
| 4 Dec 2026 | Owner reported that recording did not start after consent. Root cause: a 401/400 API response was swallowed by the dashboard and the consent dialog closed anyway. Fixed and **verified on the laptop** (11:10, 14.7 s two-track test, recording-only). Expired API key found and replaced by the owner (verified with a free model-list check). Regular-call capture via Windows Phone Link investigated; not completed |
| 14 Dec 2026 | **Consolidation** for portfolio use: privacy redaction, offline re-verification, documentation (this repository) |

Whether the app was used during a real client call after 4 Dec is not established from the records available to the consolidation.

## Contributions
| Who | Contribution |
|---|---|
| **Ashwin Kini** (owner) | Problem definition, goals and requirements (both briefs), consent/privacy/security rules, research direction and research pack, product decisions (models, caps, modes, defaults), acceptance criteria, all real-hardware and real-call testing, feedback that drove each fix |
| **AI assistant (Grok Bot)** | Generated the source code, tests, evaluation harness and most documentation under the owner's direction; ran box-side builds and tests; deployed to and tested on the owner's laptop via remote execution when the owner allowed it; this consolidation |
| Third-party | NAudio, QRCoder and .NET libraries (MIT); OpenAI models via API |

The project has one human contributor. No other developers, reviewers or users were involved.
