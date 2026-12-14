# Worklog — second-call prep (2026-11-27)

Started from parent brief. Box source: `/workspace/DiscoveryCopilot`. Laptop deploy: `C:\Projects\DiscoveryCopilot`.

## Plan
1. Write `context/prior_call_summary.md` from the private first-call transcript. Update identity notes in `client_summary.md`.
2. Wire second-call context: seed already-answered memory, coverage register, threads for later; Prepare shows "Building on call 1"; include summary in cached prompt prefix; report token size and per-read cost.
3. Retune Adaptive calm (was silent at all 11 real-model eval reads); keep changes small; avoid classic's flood.
4. Fix `paid_eval.ps1` step 2 (empty consent → exportedTo null, "Stop the session first").
5. Selftest + tests on box, deploy changed files + context to laptop (no running process, keep config.local.json and sessions), laptop selftest, rerun only adaptive-calm paid eval under $0.03. Fictional eval only. No live mic.

Transcript and summary are private: not in packages, git, or docs quotes, except the laptop's context folder.

## Progress
- Read AUDIT.md, docs/EXPERIENCE.md, SETUP.md, client_summary.md, session_objectives.md.

## 2026-11-27 ~20:20 IST — transcript read, plan locked
Read the private first-call transcript (84 min, 3 parts) and the coverage register in the live session context. Will write `context/prior_call_summary.md` with facts vs interpretations separated, coverage/thread seed tables, and exact-quote commitments only. Will update identity notes in `client_summary.md`. Code plan: `PriorCallSummary` loader (skipped when `--sample-context`), seed Knowledge + threads in the SessionController constructor, add the summary to the cached instruction prefix, Prepare shows "Building on call 1". Calm retune is mainly prompt (must-clarify on genuine ambiguity) plus a small gate tweak (high clarifications ignore the 90s gap). Fix `paid_eval.ps1` JSON body (PowerShell single-quoted `\"` was sent literally, so consent never started the session). Evaluate gains `--mode` so the paid rerun can be adaptive-calm only.

## 2026-11-27 20:46 IST — box tests passed, laptop idle, ready to deploy
- Wrote `context/prior_call_summary.md` and updated `client_summary.md` identity notes.
- Seed loader `PriorCallSummary` (skipped under `--sample-context`). Prepare shows "Building on call 1". Summary is in the cached prefix. ~6984 tokens, incremental gpt-6-luna estimate $0.0007 uncached / $0.0009 cache-write / $0.00007 cached per read.
- Calm retune: prompt now requires a clarification when understanding is blocked; high clarifications may appear inside the 90s gap. Mock adaptive calm still shows 1 cue (the 02:44 clarification), not a flood.
- `paid_eval.ps1` step 2: real JSON body via a temp file (the old `\"` escapes were sent literally); waits for the token; aborts if consent/export fails. `evaluate --mode` added.
- Box: selftest 147 passed, 0 failed. token_auth_test and conversation_api_test both 0 exits. Free evaluate restored.
- Laptop connected, no DiscoveryCopilot process, config.local.json and sessions present and will be left alone.
