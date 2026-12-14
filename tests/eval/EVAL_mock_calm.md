# Evaluation: four live-help modes on one fictional conversation (mock_calm)

Conversation: `eval_conversation_02.json` (fictional). Same simulated clock, trigger rules and rate limit (≤2/min) for both modes.

Quiet on-request taps at: 01:26, 05:20 (from the conversation file). Shadow display = same reads as adaptive, nothing shown live.

| Metric | after-call only | quiet on-request | adaptive | classic objective-driven | adaptive, shadow display |
|---|---|---|---|---|---|
| New-question taps (simulated) | 0 | 2 | 0 | 0 | 0 |
| Background reads (API calls) | 0 | 2 | 11 | 12 | 11 |
| Prompts shown | 0 | 2 | 1 | 6 | 0 |
| Silences (read, nothing shown) | 0 | 0 | 10 | 6 | 11 |
| Would have shown (gate decision; equals shown unless shadow/muted) | 0 | 2 | 1 | 6 | 1 |
| Words shown in total | 0 | 33 | 13 | 73 | 0 |
| Prompts during the opening story (00:08-01:30) | 0 | 1 | 0 | 2 | 0 |
| Objective questions shown in first 3 min | 0 | 1 | 0 | 4 | 0 |
| Max prompts in any 2-min window | 0 | 1 | 1 | 3 | 0 |
| Clarification shown (02:44-03:40) | no | no | yes | no | no |
| Threads for later captured | 0 | 1 | 1 | 0 | 1 |
| Stories noted | 0 | 1 | 1 | 0 | 1 |
| Commitments (verified quote) | 0 | 0 | 1 | 0 | 1 |
| Commitments discarded (no quote) | 0 | 0 | 0 | 0 | 0 |
| Cost (USD, estimate) | 0.0000 | 0.0000 | 0.0000 | 0.0000 | 0.0000 |
| Post-call account written | yes | yes | yes | yes | yes |
| Cue log | `tests/eval/cues_mock_calm_after_call.csv` | `tests/eval/cues_mock_calm_quiet.csv` | `tests/eval/cues_mock_calm_adaptive.csv` | `tests/eval/cues_mock_calm_classic.csv` | `tests/eval/cues_mock_calm_adaptive_shadow.csv` |

## Timeline: after-call only


## Timeline: quiet on-request

- 01:26 tap -> **SHOWN** [objective_question] Could you tell me a little about your role and what you're responsible for day to day?
- 05:20 tap -> **SHOWN** [objective_question] What is the organisation's main mandate right now, and where does this work fit into it?

## Timeline: adaptive

- 00:08 silent (significance low below calm threshold) · thread: Mock thread: Oh, that's a long story. It really started in my…
- 00:41 silent (significance medium below calm threshold) · thread: Mock thread: Back in 2016 I took a stall at a Sunday…
- 01:32 silent (model chose silence) · thread: Mock thread: We have a small production unit with nine people, we…
- 02:04 silent (significance low below calm threshold) · thread: Mock thread: Online it's mostly young parents and people who grew up…
- 02:44 **SHOWN** [clarification] Clarify: is that how it works now, or how it used to work?
- 03:25 silent (model chose silence) · thread: Mock thread: For shops and distributors it's still WhatsApp. For individual customers…
- 04:07 silent (significance medium below calm threshold) · thread: Mock thread: I want the website to feel like the market stall…
- 04:50 silent (significance medium below calm threshold) · thread: Mock thread: My sister and I decide together. She's more careful about…
- 05:28 silent (significance medium below calm threshold) · thread: Mock thread: Honestly maybe two to three lakh rupees for the year,…
- 06:12 silent (model chose silence) · thread: Mock thread: Yes, please do. Friday works, and I'll show it to…
- 06:30 silent (significance medium below calm threshold) · thread: Mock thread: Only that we are not in a hurry to grow…

## Timeline: classic objective-driven

- 00:08 **SHOWN** [objective_question] Could you tell me a little about your role and what you're responsible for day to day?
- 00:22 **SHOWN** [objective_question] What is the organisation's main mandate right now, and where does this work fit into it?
- 01:26 silent (standby)
- 01:32 **SHOWN** [objective_question] What is the most pressing thing you'd want help with first?
- 02:38 silent (standby)
- 02:44 **SHOWN** [objective_question] Roughly how much of this work is there, say per month?
- 03:40 **SHOWN** [objective_question] Who else needs to be involved in deciding on this?
- 04:07 **SHOWN** [objective_question] How will you know this has worked well?
- 04:50 silent (standby)
- 05:28 silent (standby)
- 06:12 silent (standby)
- 06:30 silent (standby)

## Timeline: adaptive, shadow display

- 00:08 silent (significance low below calm threshold) · thread: Mock thread: Oh, that's a long story. It really started in my…
- 00:41 silent (significance medium below calm threshold) · thread: Mock thread: Back in 2016 I took a stall at a Sunday…
- 01:32 silent (model chose silence) · thread: Mock thread: We have a small production unit with nine people, we…
- 02:04 silent (significance low below calm threshold) · thread: Mock thread: Online it's mostly young parents and people who grew up…
- 02:44 silent (high significance) · thread: Mock thread: It's a bit messy. We used to take everything on…
- 03:25 silent (model chose silence) · thread: Mock thread: For shops and distributors it's still WhatsApp. For individual customers…
- 04:07 silent (significance medium below calm threshold) · thread: Mock thread: I want the website to feel like the market stall…
- 04:50 silent (significance medium below calm threshold) · thread: Mock thread: My sister and I decide together. She's more careful about…
- 05:28 silent (significance medium below calm threshold) · thread: Mock thread: Honestly maybe two to three lakh rupees for the year,…
- 06:12 silent (model chose silence) · thread: Mock thread: Yes, please do. Friday works, and I'll show it to…
- 06:30 silent (significance medium below calm threshold) · thread: Mock thread: Only that we are not in a hurry to grow…
- (shadow: 1 cue(s) computed and logged, none shown live)

