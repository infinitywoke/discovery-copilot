# Privacy

## Data the app handles
| Data | Where it lives | Leaves the laptop? |
|---|---|---|
| Audio (mic, incoming, mixed WAV) | `sessions/<id>/audio/` | **Never** by design; no upload code exists |
| Transcript, cues, account, requirements | `sessions/<id>/` | Only the **text** needed for AI reads, sent to OpenAI, and only after external-AI consent |
| Live audio for transcription | streamed to OpenAI realtime transcription | Only after external-AI consent; recording-only mode sends nothing |
| Preparation context (`context/`) | local files | Included in AI prompts when AI is enabled |
| Personal feedback profile (`profile/`) | local | No |
| API key | env var `OPENAI_API_KEY` or Windows Credential Manager | Sent only to OpenAI as the Authorization header; scrubbed from logs; never in the frontend |

- Responses API calls use `store:false`. OpenAI's own retention and abuse-monitoring policies still apply to transmitted data; check them before real use.
- The dashboard binds to localhost and private LAN addresses only, needs a random per-run token (URL/QR, then header) and a CSRF header on POSTs.
- The app makes no inference about emotions, honesty, personality, financial capacity or hidden intentions, and the Mirror reports only counts and timings.
- Interpretation never overwrites evidence: audio and transcript are written only by the recorder and transcriber.

## Consent
The interviewer must confirm that all participants agreed to recording, and separately to external AI processing, before anything is captured. The app records this in `consent.json`; it cannot verify that consent was really obtained. Recording laws differ by jurisdiction (one-party vs all-party consent); the user is responsible.

## What is not in this repository
This project began in a real consulting engagement. The following were excluded and must never be committed: client recordings and transcripts, the client briefing and prior-call summary, session objectives and transcription keywords naming real people and places, a private research pack marked internal-only, the personal feedback profile, local config and keys. `.gitignore` blocks these paths. Demonstration data is synthetic. `tools/privacy_scan.sh` checks for keys, private IPs and a private list of client terms kept outside the repository.

## Before any wider use
A data-protection review (e.g. India's DPDP Act 2023 and any law where participants are), a retention/deletion policy, participant-facing notice text, and OpenAI data-processing terms.
