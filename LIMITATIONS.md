# Limitations

**Scope and evidence**
- Single-user prototype, built and tested by one person. No participant study, no user adoption, no scientific validation.
- Intelligence-layer verification is mostly offline (rule-based mock). Real-model runs: two short paid replays and one mode evaluation, all on **fictional** data (27 Nov 2026).
- Adaptive calm with the real model was **too silent** (0 cues in 11 reads); it was retuned, and the retune was never re-run with the model.
- "Coverage core X/Y" is a heuristic count, not a measure of requirement completeness.
- There is no dedicated contradiction detector; contradictions rely on a prompt instruction and a `conflicted` status.
- The mock engine's outputs (in the demo) are generic and sometimes wrong; they demonstrate plumbing, not insight.

**Platform**
- Live capture is Windows-only (WASAPI). Linux/macOS run only tests, replay and evaluate.
- Far-end capture works for audio that plays on the laptop (e.g. WhatsApp Desktop). A cellular call that stays on the phone cannot be captured. Windows Phone Link calling was not set up successfully, so that route is **untested**. Bluetooth earbuds on a call drop to narrowband hands-free audio and break the verified setup.
- Speaker labels are estimates (two tracks, one mixed transcription stream in parts of the pipeline).

**Dependencies and cost**
- Depends on OpenAI cloud models (transcription and reasoning). Model names and prices in `appsettings.json` are as configured on 27 Nov 2026 and may change. Cost figures are estimates, not billed amounts.
- An expired API key (seen 4 Dec 2026) silently degrades to recording-only; the dashboard shows AI status, but there is no proactive key-expiry alert.

**Language and culture**
- Prompts are English. Transcription language is configurable but multilingual and code-switched conversations were not evaluated.

**UX**
- Cue "viewed" is an approximation (rendered while the page is visible).
- Cost caps are per session, estimated client-side.

**Technical debt**
- `SessionController.cs` (≈675 lines) and `QuestionEngine.cs` (≈405) carry many responsibilities.
- Tests are a custom self-test runner and shell scripts, not a standard test framework; no CI.
- `index.html` is a single hand-written file.
- One compiler warning (unused event in a synthetic test source).
- The original `TEST_RESULTS.md` and worklogs are long, dated working notes rather than curated docs.
