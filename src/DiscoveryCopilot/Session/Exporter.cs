using System.Text;
using System.Text.Json;
using DiscoveryCopilot.Ai;

namespace DiscoveryCopilot.Session;

/// <summary>Writes the end-of-session package. Everything stays in the local session directory.</summary>
public static class Exporter
{
    public static async Task<string> ExportAsync(SessionController s, IQuestionGenerator? gen, string model)
    {
        var dir = s.SessionDir!;
        Directory.CreateDirectory(dir);
        var pretty = new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        List<TranscriptSegment> tr; List<Suggestion> sg;
        lock (s.Transcript) tr = s.Transcript.ToList();
        lock (s.Suggestions) sg = s.Suggestions.ToList();

        // transcript
        await File.WriteAllLinesAsync(Path.Combine(dir, "transcript.jsonl"), tr.Select(t => JsonSerializer.Serialize(t, SessionController.Json)));
        var md = new StringBuilder();
        md.AppendLine($"# Transcript - {Path.GetFileName(dir)}").AppendLine();
        md.AppendLine("> Transcribed from ONE mixed audio stream (mic + incoming). Speaker labels marked (est.) are heuristic guesses from local track energy, not diarization. Verify against audio/mic.wav and audio/incoming.wav.").AppendLine();
        foreach (var t in tr) md.AppendLine($"**[{Prompts.Fmt(t.StartSec)}] {t.Speaker}:** {t.Text}  ").AppendLine();
        await File.WriteAllTextAsync(Path.Combine(dir, "transcript.md"), md.ToString());

        // questions
        await File.WriteAllLinesAsync(Path.Combine(dir, "questions.jsonl"), sg.Select(q => JsonSerializer.Serialize(q, SessionController.Json)));

        // requirements
        var (req, st, answered, gaps) = s.Knowledge.Snapshot();
        var rq = new StringBuilder();
        rq.AppendLine("# Extracted requirements & client statements").AppendLine();
        rq.AppendLine("> Machine-extracted during the call. Review against the recording before relying on any item.").AppendLine();
        rq.AppendLine("## Requirements stated by the client");
        if (req.Count == 0) rq.AppendLine("- (none captured)"); foreach (var r in req) rq.AppendLine("- " + r);
        rq.AppendLine().AppendLine("## Statements / new information");
        if (st.Count == 0) rq.AppendLine("- (none captured)"); foreach (var x in st) rq.AppendLine($"- {x.Statement} _[{x.Source}]_");
        rq.AppendLine().AppendLine("## Topics covered").AppendLine(answered.Count == 0 ? "- (none)" : string.Join("\n", answered.Select(a => "- " + Topics.Label(a))));
        rq.AppendLine().AppendLine("## Open gaps at end of call");
        if (gaps.Count == 0) rq.AppendLine("- (none recorded)"); foreach (var g in gaps) rq.AppendLine("- " + g);
        var notCovered = Topics.All.Where(t => t != "other" && !answered.Contains(t)).Select(Topics.Label).ToList();
        rq.AppendLine().AppendLine("## Discovery checklist topics not covered").AppendLine(notCovered.Count == 0 ? "- (all covered)" : string.Join("\n", notCovered.Select(a => "- " + a)));
        var cov = s.Knowledge.CoverageSnapshot();
        if (cov.Count > 0)
        {
            var (ca, capp) = s.Knowledge.CoreCoverage();
            rq.AppendLine().AppendLine($"## Discovery coverage register (core answered {ca}/{capp}; source: {Path.GetFileName(s.SessionCtx.FilePath)})");
            rq.AppendLine("| ID | Topic | Priority | Status | Answer (client-reported unless noted) | Evidence |").AppendLine("|---|---|---|---|---|---|");
            foreach (var e in cov) rq.AppendLine($"| {e.Id} | {e.Topic} | {e.Priority} | {e.Status} | {e.Answer.Replace("|", "/").Replace("\n", " ")} | {string.Join(", ", e.Evidence)} |");
            var dd = cov.Where(e => e.Status is "deferred" or "declined" or "conflicted").ToList();
            if (dd.Count > 0) rq.AppendLine().AppendLine("Deferred / declined / conflicted: " + string.Join(", ", dd.Select(e => $"{e.Id} ({e.Status})")));
        }
        await File.WriteAllTextAsync(Path.Combine(dir, "requirements.md"), rq.ToString());

        // conversation layer (interpretation, separate from evidence) + offline account (free, always)
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir, "conversation_state.json"), JsonSerializer.Serialize(s.Conv.View(), pretty));
            await File.WriteAllTextAsync(Path.Combine(dir, "conversation_account.md"), Account.BuildOffline(s, tr, sg));
            await File.WriteAllTextAsync(Path.Combine(dir, "cues.csv"), CueLog.Build(Path.GetFileName(dir), sg, tr), new UTF8Encoding(true));
        }
        catch (Exception ex) { Log.Warn("Offline account failed: " + ex.Message); }

        // summary (AI if consented & within budget; otherwise local)
        var sum = new StringBuilder();
        sum.AppendLine($"# Interview summary - {Path.GetFileName(dir)}").AppendLine();
        sum.AppendLine($"- Mode: {s.Mode}");
        sum.AppendLine($"- Started: {s.StartedAt:yyyy-MM-dd HH:mm} (local time)  |  Recorded duration: {s.Elapsed:hh\\:mm\\:ss}");
        sum.AppendLine($"- Consent: recording={s.Consent?.Recording}, external AI={s.Consent?.ExternalAi} (confirmed {s.Consent?.ConfirmedAt:HH:mm:ss}) {s.Consent?.Note}");
        sum.AppendLine($"- Estimated API cost: ${s.Budget.TotalUsd:0.0000} (transcription ${s.Budget.TranscriptionUsd:0.0000}, reasoning ${s.Budget.ReasoningUsd:0.0000}; {s.Budget.Requests} requests). Estimate only - check the OpenAI usage dashboard for billed amounts.");
        if (s.Budget.StopReason != null) sum.AppendLine($"- Paid AI stopped: {s.Budget.StopReason}");
        sum.AppendLine($"- Suggestions generated: {sg.Count}; marked asked: {sg.Count(x => x.Status == "asked")}").AppendLine();
        string aiPart;
        if (gen != null && tr.Count > 0)
        {
            try
            {
                var state = $"## Client research summary (hypotheses)\n{Prompts.Cap(s.ClientSummary, 6000)}\n\n## Extracted requirements\n{string.Join("\n", req.Select(r => "- " + r))}\n\n## Statements\n{string.Join("\n", st.Select(x => "- " + x.Statement))}\n\n## Coverage register at end of call\n{string.Join("\n", cov.Select(e => $"- {e.Id} {e.Topic} [{e.Priority}]: {e.Status}{(e.Answer.Length > 0 ? " - " + e.Answer : "")}{(e.Evidence.Count > 0 ? " (" + string.Join(", ", e.Evidence) + ")" : "")}"))}\n\n## Session metadata\n- Session dir: {dir}\n- Consent: recording={s.Consent?.Recording}, external AI={s.Consent?.ExternalAi}\n- Duration: {s.Elapsed:hh\\:mm\\:ss}; speaker labels are estimates (single mixed stream)";
                var full = string.Join("\n", tr.Select(t => $"[{Prompts.Fmt(t.StartSec)}] {t.Speaker}: {t.Text}"));
                aiPart = await gen.SummarizeAsync(state, full, model, CancellationToken.None);
            }
            catch (Exception ex) { aiPart = $"## Summary\n(AI summary not generated: {Secrets.Scrub(ex.Message)})\n"; }
        }
        else aiPart = "## Summary\n(No AI summary: recording-only mode or empty transcript.)\n";
        sum.AppendLine(aiPart);
        sum.AppendLine("## Files");
        if (Directory.Exists(Path.Combine(dir, "audio"))) sum.AppendLine("- audio/mic.wav - your microphone (24 kHz mono)").AppendLine("- audio/incoming.wav - call audio from WhatsApp/loopback (24 kHz mono)").AppendLine("- audio/mixed.wav - both voices mixed (this is what was transcribed)");
        sum.AppendLine("- transcript.md / transcript.jsonl (original evidence), questions.jsonl, requirements.md, session.json");
        sum.AppendLine("- conversation_account.md (offline account), conversation_state.json (interpretation), cues.csv (cue log for review), feedback.jsonl (your taps, if any)");
        await File.WriteAllTextAsync(Path.Combine(dir, "summary.md"), sum.ToString());

        await File.WriteAllTextAsync(Path.Combine(dir, "session.json"), JsonSerializer.Serialize(new
        {
            status = s.Status(),
            budget = new { s.Budget.TotalUsd, s.Budget.TranscriptionUsd, s.Budget.ReasoningUsd, s.Budget.TranscribedSeconds, s.Budget.InputTokens, s.Budget.CachedTokens, s.Budget.OutputTokens, s.Budget.Requests, s.Budget.StopReason }
        }, pretty));
        return dir;
    }
}
