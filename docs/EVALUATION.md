# Evaluation: four live-help modes on one fictional conversation

**Data:** `samples/eval_conversation_02.json`. A fictional 7-minute call with an invented snack-brand founder. It includes:
- a long origin story (00:08–01:26);
- tangents (02:20 and 05:04);
- an ambiguity that needs clarifying (02:44–03:25, ordering channels "then vs now");
- a callback to an earlier moment (04:07–04:22);
- commercial talk (05:20–06:00);
- one explicit agreed commitment (06:00–06:12);
- several non-commitments (a pilot, a sales sheet, a budget guess).

The file also holds `"taps": [86, 320]`: the two moments where the interviewer taps **New question** in *Quiet on-request*
(after the origin story, and just before raising budget). No real recordings, identities or real research context are used
(`SampleContextOnly`).

**Harness:** `DiscoveryCopilot evaluate [--ai] [--sensitivity calm|balanced|active] [--cap 0.05]`. A simulated clock feeds
every mode the same segments, with the same ≤2 reads/minute limiter and each mode's own call policy:

| Mode | Live AI reads | What appears on screen |
|---|---|---|
| **After-call only** | none (saves cost) | nothing; the recording, transcript and account still work |
| **Quiet on-request** | only on a tap | one cue per tap (wider transcript window) |
| **Adaptive calm** (default) | automatic, significance-gated | rarely a short cue |
| **Classic objective-driven** | automatic | the next coverage question, always |
| *(adaptive + Shadow display)* | same as adaptive | nothing; would-show cues logged |

The harness writes:
- `tests/eval/EVAL_<engine>_<sensitivity>.md/.json`;
- one cue log per mode, `tests/eval/cues_<engine>_<sensitivity>_<mode>.csv`. It uses exactly the research template's columns, with the *Reviewer label* left blank for human labelling. *Actual response* holds the next transcript text after each read.

## Result 1: offline mock engine (free, observed on the box 2026-11-27)

**Calm sensitivity** (`tests/eval/EVAL_mock_calm.md`):

| Metric | after-call only | quiet on-request | adaptive calm | classic | adaptive calm + shadow |
|---|---|---|---|---|---|
| New-question taps | 0 | 2 | 0 | 0 | 0 |
| Background reads (API calls) | 0 | 2 | 11 | 12 | 11 |
| Cues shown live | 0 | 2 | 1 | 6 | 0 |
| Would have shown (logged) | 0 | 2 | 1 | 6 | 1 |
| Words shown in total | 0 | 33 | 13 | 73 | 0 |
| Cues during the opening story | 0 | 1* | 0 | 2 | 0 |
| Objective questions in first 3 min | 0 | 1* | 0 | 4 | 0 |
| Max cues in any 2 min | 0 | 1 | 1 | 3 | 0 |
| Clarification at the ambiguous moment | no | no | yes | no | no (logged) |
| Threads / stories / verified commitments | 0/0/0 | 1/1/0 | 1/1/1 | 0/0/0 | 1/1/1 |
| Commitments wrongly recorded | 0 | 0 | 0 | 0 | 0 |
| Post-call account written | yes | yes | yes | yes | yes |
| Est. cost | $0 | $0 | $0 | $0 | $0 |

\* In quiet mode that cue was **requested** by the tap at 01:26, which falls at the end of the story window.

**Balanced sensitivity** (`tests/eval/EVAL_mock_balanced.md`): adaptive showed 4 cues and 39 words: the clarification at
02:44, a *reflection* at 04:07 (new kind), and two connections. Shadow logged the same 4 and showed none. The other modes
were unchanged (quiet 2, classic 6, after-call 0).

**Qualitative judgement** (mine, from the timelines and cues CSVs):
- **Classic** puts checklist questions on screen while the founder is mid-story: four objective questions in the first 3
  minutes, and a burst of 3 within 2 minutes. Naturalness is poor and cognitive load is high.
- **Adaptive calm** stays silent through the story and shows one 13-word clarification where the transcript is genuinely
  ambiguous. Load is low.
- **Quiet on-request** puts the user in control and costs 2 reads instead of 11–12. The mock answers a tap with the
  next objective question, so the cue is checklist-like. With the real model, a tap uses the adaptive schema and the wider window.
- **After-call only** has zero live load and zero live cost, and still produces the full post-call account. The research
  protocol (private pack) treats this as the baseline that live help must beat.
- **Shadow** gives the same reads as adaptive, nothing on screen, and the would-show cue available afterwards in the account
  and the **Cues** tab, for judging against what was actually said next.
- **Caveat:** I wrote the mock rules knowing the script. So this run demonstrates the **modes, gate, lifecycle logging, state
  and account pipeline**. It is **not** evidence of model judgement. Reviewer labels in the CSVs are blank on purpose.

## Result 2: real model (paid, fictional data)
**Not run.** The laptop holds the key and the box has none; the laptop was offline. `tests\paid_eval.ps1` now runs all four
modes with `--ai --cap 0.02` per mode. After-call makes no calls, and the shadow variant is skipped because its calls are
identical to adaptive's. It then runs a short replay and one AI account (skipped if replay spend reaches $0.03). Worst case is
under $0.10, and the expected spend is about $0.03–0.05.

## How to judge the cue logs (recommended)
Follow the research protocol: two reviewers label each row of `cues.csv` (blank *Reviewer label* column) against the
transcript. Count stale or repeated cues, cues shown during an explanation, and any false price, quantity, consent or
commitment; any of the last group blocks client-facing use of the output. If after-call only performs as well,
live help should stay off.
