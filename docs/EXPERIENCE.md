# Experience architecture: Prepare → Converse → Understand

The copilot should help Ashwin **be present** in the conversation. The intelligence runs in the background; the screen says
little and only when it matters. Original evidence (audio, transcript) is never rewritten by anything generated.

```
              background (every read, ≤2/min, same caps)                      foreground (phone, one hand)
 transcript ─▶ one Responses call ─▶ objective layer: coverage, requirements ─▶ More ▸ Structured analysis (collapsed)
  (evidence,     (strict schema,     conversation layer: phase, current thread,
   unchanged)     store:false)        novelty, threads, stories, commitments ─▶ "Now" line, Threads for later
                                     guidance: kind + significance ──▶ Adaptive.Decide ──▶ ≤1 prompt, or "Listening…"
                                                                       ▲ sensitivity + learned feedback + time since last prompt
```

## 1. Before – Prepare (phase `ready`)
- Shows which session context is loaded and **what you hope to learn** (the objectives, read-only). If `context/prior_call_summary.md` is present, the line reads **Building on call 1**, the coverage register and already-answered memory are seeded from it, and unexplored threads start in *Threads for later*. The summary is part of the cached instruction prefix. Fictional replays do not load it.
- **Live help** sets the mode, also in `appsettings.json` under `SuggestionMode`:
  - **After-call only:** no live help and no live AI reads. Recording, transcript and the post-call account still work.
  - **Quiet on request:** a cue only when you tap *New question*.
  - **Adaptive calm** (default).
  - **Objective-driven (classic):** the old behaviour.
- **Sensitivity** (adaptive only): Calm / Balanced / Active, each with a one-line explanation. It also says what earlier feedback changed.
- **Display** (`PromptDisplay`): *Show cues live*, or **Shadow (log only)**. Shadow computes and logs guidance but the screen only
  ever says "Listening…", even after a tap. The shadow cues are listed after the call for judging against the transcript.
- **Start** sits in the bottom bar → consent sheet (recording consent required; AI consent optional = recording-only).

## 2. During – Converse (phase `recording` / `paused`)
| Element | Behaviour |
|---|---|
| Status line | Recording dot (no animation), elapsed time, "Transcribing" / "Recording only" / "AI stopped (cap)" / "prompts paused", connection. Truthful: driven by `/api/events` status |
| Alerts | Appear only for real problems: no audio from the other side for 20 s, budget stop, AI reads failing ("recording continues") |
| **Now** | The current thread in one plain sentence (interpretation), plus the phase name (Open exploration / Emerging understanding / Focused exploration) and the stories noted |
| Prompt | **At most one**, as a margin note: *Listening note / Connection / Possible follow-up / Clarify / A thread to return to / Question / Wrap-up*. Otherwise an italic "Listening…". It has *Asked* and one-tap *Dismiss*. **Lifecycle:** a cue expires when the thread changes, after 75 s, or when a newer cue replaces it. *Shown / viewed / dismissed / asked / expired* events go to `cue_events.jsonl`. "Viewed" is an **approximation**: the cue was on a visible page for ≥ 2 s. It is not eye tracking |
| Mute cues | One tap. It stops live cues for the rest of the session or until *Unmute*. Reads continue and are logged as "muted: would have shown". An explicit *New question* tap still answers |
| Threads for later | Collapsed list with a count. Each thread can be marked *Explored* or *Not now* |
| How is it going? | Six private feedback taps; each gives a one-line confirmation of what changed |
| More | New question (always returns one), Wrap-up (closing question), Pause prompts; transcript; structured analysis (standby objective question, coverage register, requirements, statements, gaps); audio levels, devices and cost |
| Bottom bar | Pause / Stop & save, reachable with one thumb |

Accessibility: 48 px tap targets; serif reading text at 20–22 px; no motion (`prefers-reduced-motion` honoured, no pulsing
dot); `prefers-contrast` and a *High contrast* toggle; a dark palette via `prefers-color-scheme`; `aria-live` on the status line
and the prompt. No KPI tiles, percentages or numeric confidence on the live screen.

## 3. After – Understand (phase `stopped`)
- **Offline account** (`conversation_account.md`, free, written at export): *How it unfolded* (thread timeline), *Discoveries
  and stories* with verbatim quotes, *Moments you bookmarked*, *What was said (evidence)*, *Interpretations and hypotheses (not
  facts)*, *Threads still open*, *Open questions*, *Commitments genuinely agreed* (verified quotes only), *Mirror* (observable
  counts and timing only), *Your feedback*, and *Next steps* only when something was actually agreed.
- **AI account** (tab): shows the estimated cost first. One `store:false` call writes `conversation_account.ai.md` (narrative,
  discussed, discoveries, connections, facts with timestamps, interpretations with their basis, open questions,
  commitments re-verified against the transcript, opportunities, mirror, next steps if appropriate). It never overwrites the
  offline account or the evidence.
- **Cues** tab: every cue shown, requested or (in shadow/mute) suppressed, with its time, kind, lifecycle status, the
  model's *next decision* and **what was said next**. The offline account has the same list (*Cues during the call* /
  *Shadow cues*). `cues.csv` (research template columns, blank reviewer label, one row per read including silences) is in
  the downloads and the ZIP.
- "How did it go?" feedback taps, and downloads (now also listing the account files). The structured report (`summary.md`,
  `requirements.md`) is still produced as before, separately.

## Adaptive selection (what decides if anything is shown)
1. The model proposes `guidance_kind` + `significance` (none/low/medium/high = usefulness vs. distraction). It is told that
   silence is usually right, and that mid-story or right after a question the answer is `listening`.
2. `Adaptive.Decide` applies: kind `listening` → silent. `objective_question` in phase A → held. Threshold calm 3 / balanced 2 /
   active 1 (+ the learned delta; clarification −1; follow-up/connection −1 if "wanted to explore"; revisit −1 if "lost the
   thread"). Minimum gap since the last shown prompt: calm 90 s / balanced 45 s / active 20 s × the learned factor. A prompt
   identical to the last one is not repeated.
3. Manual "New question" bypasses the gate (one suggestion, guidance if useful, else the objective question). Wrap-up returns the
   closing question.
4. Every read is logged with its decision and reason (`questions.live.jsonl`), so silences can be audited.

## Learning from feedback (personal, separate from evidence)
| Tap | This call | Later calls (from the last 5 sessions with feedback) |
|---|---|---|
| Too many suggestions | threshold +1, gap ×1.5 | if (too many + rushed − wanted to explore) ≥ 2: threshold +1, gap ×1.5, prompt hint "prefer silence" |
| I felt rushed | gap ×1.3 | counts toward the rule above |
| Wanted to explore more | follow-ups/connections get −1 threshold | if ≥ 2 (and more than "too many"): follow-up boost + hint |
| Lost the thread | parked-thread prompts get −1 threshold | if ≥ 2: thread boost + hint to keep `current_thread` crisp |
| Interesting moment | bookmark (timestamp) | listed in the account with the nearest quote |
| Flowed naturally | none | no change (reinforces current defaults) |

## Research-pack points adopted (pack itself is private and not shipped)
- **Cross-chunk context:** each read gets the thread timeline so far (last 12 entries), so earlier topics are kept and not re-asked.
- **Already-answered memory:** the rules tell the model not to ask about what was already answered or deferred. The coverage register still records it.
- **Acknowledgement ≠ consent or commitment:** in both the prompt rule and the code. A commitment quote must be an action statement ("I'll / we will / agreed…"), so "okay", "sounds good" and "makes sense" are discarded.
- **Reflection/acknowledgement cue kind** (`reflection`): reflect their words back instead of asking a new question.
- **Never speak on the user's behalf:** cues are private notes to the interviewer, never scripts that commit him to anything.
- **Next decision:** each read can name the next decision the interviewer faces (≤ 15 words). It is logged in `cues.csv`.

## Guard-rails
- No inference of emotions, motives, honesty, personality, financial capacity or hidden intentions. This is stated in both the
  live and the account prompts. The Mirror uses only counts and timing, and says that speaker labels are estimates.
- Commitments are only explicit mutual agreements with a verbatim quote. Ideas, budgets, "could/might", proposals and pilots are
  not commitments. A quote that cannot be found in the transcript is discarded.
- Research and preparation notes stay hypotheses unless confirmed in the transcript.
- Evidence (audio, `transcript.*`) is written only by the recorder and transcriber. Interpretation goes to
  `conversation_state.json`, `questions*.jsonl` and `conversation_account*.md`; feedback goes to `feedback.jsonl` and
  `profile/`.
