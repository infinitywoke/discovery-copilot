# Implementation status (14 Dec 2026)

Legend
- **Verified**: observed working, with the evidence named. "Offline" means with the rule-based mock engine, no model.
- **Verified (historical)**: observed during development on the date given; raw evidence is on the owner's laptop and was **not** re-run during consolidation.
- **Implemented, untested**: code exists, but no recorded run shows it working in the setting that matters.
- **Proposed**: discussed, not built.

## Platform and capture
| Capability | Status | Evidence |
|---|---|---|
| Build, cross-platform target (`net8.0`) | Verified | VERIFICATION_REPORT §2, 14 Dec 2026 |
| Build, Windows target (`net8.0-windows`) compiles on Linux | Verified (compile only) | §2; it cannot run on Linux |
| Two-track recording (laptop mic + WhatsApp Desktop far end) | Verified (historical) | 27 Nov 2026 setup B, owner listened to `mixed.wav` (TEST_RESULTS.md "Milestone A") |
| Recording starts after consent; errors surfaced (4 Dec fix) | Verified (historical) | 4 Dec 2026 11:10 IST, laptop: consent 200, 14.7 s WAVs on both tracks (docs/WORKLOG_record_fix.md). Box API test of the 401 JSON path re-run 14 Dec |
| Device-loopback fallback when process loopback is silent | Verified (historical) | same 4 Dec test, switched after ~5 s |
| Regular cellular calls via Windows Phone Link | **Untested** | Phone Link Calls was never set up successfully; see LIMITATIONS |
| Recording-only mode (no external AI) | Verified (historical) | 4 Dec test used `externalAi:false`; box API test 14 Dec |
| Phone dashboard over LAN with token | Verified (historical) | 27 Nov 2026 10:22 IST, Android (Milestone C); token tests re-run 14 Dec |
| Session spend/time caps | Verified offline | selftest cost/cap checks; never hit in a real call |
| Crash recovery of incomplete sessions | Verified offline | selftest |

## The intelligence questions from the consolidation brief (§2)
| Capability | What exists | Status |
|---|---|---|
| Contextual understanding | Each read gets: optional preparation context (as hypotheses), objectives, prior-call summary, the thread timeline so far (last 12 entries), recent transcript. | Prompt assembly verified offline (selftest). Model quality: 2 paid replays on fictional data, 27 Nov 2026. Not evaluated on real calls. |
| Adaptive question generation | Modes, sensitivity, phases, cue kinds (`listening, let_continue, connection, follow_up, clarification, revisit_thread, reflection, objective_question, wrap_up`), significance gate, rate limits, personal feedback learning. | Gate logic verified offline (selftest, `evaluate`). Real model on fictional data (27 Nov, historical): Adaptive calm showed **0** cues in 11 reads; Classic showed 12 (188 words); Quiet showed 2. Calm was then retuned; the **real-model rerun of the retuned calm mode was never done**. |
| Identification of missing information | `outstanding_uncertainty`, coverage register statuses, "Open questions" / "Open gaps" in the account and requirements file. | Verified offline (demo output). Real model: coverage updates applied in the 27 Nov paid replay (core 3/17). |
| Explicit requirements | `confirmed_requirements` only for requirements the client explicitly stated; deduplicated knowledge store. | Verified offline (selftest dedupe; mock extraction is crude, see DEMO). Real-model extraction quality not measured. |
| Implicit requirements | **Deliberately not inferred as facts.** The model may list interpretations with a basis; they are shown under "Interpretations and hypotheses (not facts)". | Separation verified offline; usefulness unmeasured. |
| Ambiguity detection and clarification | `clarification` cue kind with a lower threshold; prompt requires a clarification when an ambiguity or contradiction would change what is heard next. | Mock rule shows a clarification at 02:44 in the fictional call (verified offline). Real model on ambiguity: untested. |
| Context preservation across conversations | `PriorCallSummary` (follow-up calls): seeds answered topics, threads for later, cached prompt prefix; personal feedback profile across sessions. | Loading and seeding verified offline (selftest). Use in a real follow-up call: **not confirmed** from available records. |
| Recognition of contradictions | Coverage status `conflicted`; prompt instruction above. No dedicated contradiction detector. | Implemented, untested. |
| Progressive knowledge accumulation | Knowledge store, coverage updates that never regress from answered to unknown, threads timeline. | Verified offline (selftest). |
| Business needs → structured requirements | `requirements.md`, offline account, optional AI account with report spec. | Offline outputs verified (demo). **AI account: untested** (paid). |
| Requirement completeness | Coverage "core X/Y" count against a register. | Implemented; a heuristic, not a validated completeness measure. |
| When more questioning is needed | `should_ask` / significance gate; silence by default; closing trigger prioritises unresolved core topics. | Behaviour on one fictional call verified offline; real-model calibration unresolved (see above). |
| Preservation of interviewee autonomy | Consent gate; cues are private notes, never scripts; no speaking on the user's behalf; acknowledgement ≠ agreement; Mirror uses counts only; no inference of emotions, honesty, personality, financial capacity or motives. | Rules present in prompts and code (selftest checks the no-inference rule is in both prompts). Effect on real participants **not studied**. |

## Experience
| Capability | Status |
|---|---|
| Calm Prepare → Converse → Understand dashboard, 412 px phone layout, reduced motion, high contrast | Verified offline (headless screenshots, docs/screenshots, 27 Nov) |
| Feedback taps (rushed, too many, lost thread, …) stored separately from evidence | Verified offline (API test 14 Dec) |
| Shadow display, Mute, cue lifecycle (shown/viewed/dismissed/asked) | Verified offline. "Viewed" is an approximation (rendered while the page is visible), not eye tracking |
| Classic v0.1 dashboard retained | Verified (served, API test) |

## Proposed, not built
Local/on-device transcription and reasoning; multi-language transcription beyond configuration; multi-interviewer or team use; participant-facing view; structured export to a requirements tool; formal evaluation with participants; macOS/Linux live capture.
