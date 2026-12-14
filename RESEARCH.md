# Research potential

Everything in this file is a **research possibility**, not a demonstrated capability. What is demonstrated is listed in IMPLEMENTATION_STATUS.md.

## The general idea
A lightweight layer that runs alongside a human conversation and (a) keeps an evidence record separate from interpretation, (b) tracks what is understood, unknown, ambiguous or agreed, and (c) decides, mostly in favour of silence, whether one short prompt would help the human interviewer understand the other person better. The interviewer stays in control and the interviewee is never addressed by the machine.

## Could the architecture generalise?
The domain-specific parts are small: the prompt rules, the coverage register (a list of topics with completion criteria) and the objectives. The capture → evidence → interpretation → gate → account pipeline is domain-neutral. Generalising would need configurable registers per domain, multilingual transcription, a local-model path, and evaluation per domain.

| Possible application | Why it might fit | Main open question |
|---|---|---|
| Small-business digital transformation | Origin use case: owners describe needs informally | Does it improve the resulting specification? |
| Requirements engineering | Elicitation interviews suffer from ambiguity and tacit knowledge | Does it reduce missed or misunderstood requirements? |
| Cross-cultural communication | Clarification cues could catch misunderstanding early | Risk of cultural bias in what counts as "ambiguous"; code-switched speech |
| Human-AI collaboration | Mixed-initiative design with silence as default | Automation bias; over-reliance on cues |
| Collaborative discovery / participatory design | Threads for later, evidence-based accounts that participants can check | Multi-party capture and consent |
| Interdisciplinary research | Surfacing undefined terms and assumptions across fields | Domain registers; jargon |
| Facilitation of gatherings | Parked threads, talk-share Mirror | Group speaker separation; facilitator load |
| Accessible technology development | Structured accounts for people who struggle to follow fast talk | Needs accessibility research and co-design |

## Relevant disciplines
Requirements engineering (elicitation, ambiguity, tacit knowledge); HCI (interruption, attention, mixed-initiative interfaces); cognitive psychology (cognitive load, working memory); conversation analysis and qualitative interviewing (open questions, reflection, turn-taking); CSCW and participatory design; NLP/dialogue systems (clarification-question generation, speech recognition); human factors (automation bias, trust calibration); AI ethics and data governance (consent, sovereignty, data minimisation); intercultural pragmatics.

## Related work and competing technologies (non-exhaustive; verify before citing)
- **Meeting notetakers**: Otter.ai, Fireflies.ai, Fathom, tl;dv, Zoom AI Companion, Microsoft Teams/Copilot recap, Google Meet "take notes for me". Mostly after-the-fact transcripts and summaries; cloud-hosted.
- **Revenue intelligence / sales coaching**: Gong, Chorus (ZoomInfo), Balto, Cogito. Some offer real-time prompts; some infer emotion or sentiment from voice, which this project deliberately refuses to do.
- **Real-time AI call assistants** (various 2024–2026 products) that suggest what to say. This project differs by defaulting to silence, never scripting the user, and separating evidence from interpretation.
- **Requirements elicitation research**: Zowghi & Coulin (2005), survey of elicitation techniques; Davis et al. (2006, RE'06), effectiveness of elicitation techniques; Ferrari, Spoletini & Gnesi (2016, Requirements Engineering journal), ambiguity and tacit knowledge in elicitation interviews; LLM-based elicitation agents and simulations (e.g. "Elicitron", 2024 preprint).
- **Clarification and question asking**: Rao & Daumé III (2018, ACL), "Learning to Ask Good Questions".
- **Interaction design**: Horvitz (1999, CHI), principles of mixed-initiative user interfaces; interruption-management research.
- **Measurement**: NASA-TLX workload (Hart & Staveland, 1988); automation complacency and bias (Parasuraman & Manzey, 2010).

## Testable hypotheses
| # | Hypothesis | How to test | Would be refuted if |
|---|---|---|---|
| H1 | Adaptive calm lowers interviewer workload compared with classic objective-driven prompting, without lowering topic coverage | Within-subject role-play study; NASA-TLX; coverage scored from transcripts by blind raters | Workload equal or higher, or coverage drops meaningfully |
| H2 | Silence-first prompting increases the interviewee's share of talk and the length of their uninterrupted accounts | Compare Mirror metrics across modes on matched conversations | No difference or the reverse |
| H3 | Separating evidence from interpretation reduces false "commitments" and misattributed requirements in follow-up work | Count errors in post-call documents vs recordings, with and without the account | No reduction |
| H4 | Clarification cues reduce misunderstandings that surface later | Post-call verification with the interviewee; count corrected misunderstandings | No reduction, or cues judged intrusive |
| H5 | Interviewees experience copilot-assisted calls as no more interrogative than unassisted ones | Short participant questionnaire after consented calls | Assisted calls rated more interrogative |
| H6 | A local model can make the show-or-stay-silent decision about as well as a cloud model, at acceptable latency on a laptop | Replay labelled conversations through both; agreement with human labels; latency | Large accuracy or latency gap |
| H7 | Performance drops on multilingual / code-switched conversations | Synthetic and consented multilingual replays; transcription WER and cue relevance | No drop (good news) |

## Unanswered questions
What counts as a "good" cue, and who decides (interviewer, interviewee, observer)? How should a participant-facing summary be designed so the interviewee can correct the record? Where is the line between helpful structure and steering? How should consent work for multi-party and cross-border calls?
