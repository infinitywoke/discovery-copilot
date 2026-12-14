using System.Text;
using System.Text.Json;
using DiscoveryCopilot.Ai;
using DiscoveryCopilot.Session;

namespace DiscoveryCopilot.Tools;

/// <summary>
/// Classic (objective-first) vs adaptive (listening-first) on a FICTIONAL conversation, with a simulated clock so
/// both modes see identical timing, trigger rules and rate limits. Mock (free) by default; --ai uses the Responses API
/// with the fictional sample context only (never the real research files), capped per mode.
/// </summary>
public static class Evaluate
{
    public sealed record Row(string Mode, int Taps, int Calls, int Shown, int WouldShow, int Silences, int ShownWords, int ShownDuringStory, int ObjectiveInFirst3Min,
        int MaxShownIn2Min, bool ClarificationShown, int Threads, int Stories, int Commitments, int RejectedCommitments, double CostUsd, bool AccountWritten, string CueLog, List<string> Timeline);

    static readonly (string label, string mode, string display)[] Variants =
    [
        ("after-call only", "after_call", "live"), ("quiet on-request", "quiet", "live"), ("adaptive", "adaptive", "live"),
        ("classic objective-driven", "classic", "live"), ("adaptive, shadow display", "adaptive", "shadow")
    ];

    public static async Task<int> RunAsync(AppConfig cfg, string file, bool ai, string sensitivity, double capPerMode, string? modeFilter = null)
    {
        var items = ReplayLoader.Load(file);
        var only = string.IsNullOrWhiteSpace(modeFilter) ? null : Session.SessionController.NormMode(modeFilter);
        Console.WriteLine($"Evaluation on {Path.GetFileName(file)} ({items.Count} segments, FICTIONAL). Engine: {(ai ? "Responses API (paid, sample context only)" : "offline mock rules (free)")}" + (only == null ? "" : $". Mode filter: {only}"));
        string? key = null;
        if (ai)
        {
            (key, var src) = Secrets.GetApiKey();
            if (key == null) { Console.WriteLine("No OPENAI_API_KEY; cannot run --ai."); return 2; }
            Console.WriteLine($"API key from {src} (not printed). Cap per mode: ${capPerMode:0.000}");
        }
        var taps = LoadTaps(file);
        var rows = new List<Row>();
        var tag0 = (ai ? "ai" : "mock") + "_" + sensitivity;
        foreach (var v in Variants)
        {
            if (ai && v.display == "shadow") continue;   // identical model calls to adaptive; skip to save cost
            if (only != null && v.mode != only) continue;
            rows.Add(await RunMode(cfg, items, v.label, v.mode, v.display, sensitivity, ai, key, capPerMode, taps, tag0));
        }

        if (rows.Count == 0) { Console.WriteLine("No modes ran (check --mode)."); return 2; }
        var outDir = Path.Combine(cfg.Root, "tests", "eval"); Directory.CreateDirectory(outDir);
        var tag = tag0;
        File.WriteAllText(Path.Combine(outDir, $"eval_{tag}.json"), JsonSerializer.Serialize(rows, new JsonSerializerOptions { WriteIndented = true }));
        var md = new StringBuilder();
        md.AppendLine($"# Evaluation: four live-help modes on one fictional conversation ({tag})").AppendLine();
        md.AppendLine($"Conversation: `{Path.GetFileName(file)}` (fictional). Same simulated clock, trigger rules and rate limit (≤{cfg.MaxAutoSuggestionsPerMinute}/min) for both modes.").AppendLine();
        md.AppendLine($"Quiet on-request taps at: {(taps.Count == 0 ? "none" : string.Join(", ", taps.Select(Prompts.Fmt)))} (from the conversation file). Shadow display = same reads as adaptive, nothing shown live.").AppendLine();
        md.AppendLine("| Metric | " + string.Join(" | ", rows.Select(r => r.Mode)) + " |").AppendLine("|---|" + string.Join("", rows.Select(_ => "---|")));
        void R(string n, Func<Row, object> f) => md.AppendLine($"| {n} | {string.Join(" | ", rows.Select(r => f(r)))} |");
        R("New-question taps (simulated)", r => r.Taps);
        R("Background reads (API calls)", r => r.Calls); R("Prompts shown", r => r.Shown); R("Silences (read, nothing shown)", r => r.Silences);
        R("Would have shown (gate decision; equals shown unless shadow/muted)", r => r.WouldShow);
        R("Words shown in total", r => r.ShownWords); R("Prompts during the opening story (00:08-01:30)", r => r.ShownDuringStory);
        R("Objective questions shown in first 3 min", r => r.ObjectiveInFirst3Min); R("Max prompts in any 2-min window", r => r.MaxShownIn2Min);
        R("Clarification shown (02:44-03:40)", r => r.ClarificationShown ? "yes" : "no"); R("Threads for later captured", r => r.Threads);
        R("Stories noted", r => r.Stories); R("Commitments (verified quote)", r => r.Commitments); R("Commitments discarded (no quote)", r => r.RejectedCommitments);
        R("Cost (USD, estimate)", r => r.CostUsd.ToString("0.0000"));
        R("Post-call account written", r => r.AccountWritten ? "yes" : "no");
        R("Cue log", r => "`" + r.CueLog + "`");
        md.AppendLine();
        foreach (var r in rows) { md.AppendLine($"## Timeline: {r.Mode}").AppendLine(); foreach (var l in r.Timeline) md.AppendLine("- " + l); md.AppendLine(); }
        File.WriteAllText(Path.Combine(outDir, $"EVAL_{tag}.md"), md.ToString());
        Console.WriteLine(md.ToString());
        Console.WriteLine($"Written: tests/eval/EVAL_{tag}.md and eval_{tag}.json. Total est. cost ${rows.Sum(r => r.CostUsd):0.0000}");
        return 0;
    }

    static List<double> LoadTaps(string file)
    {
        try
        {
            using var d = JsonDocument.Parse(File.ReadAllText(file));
            return d.RootElement.TryGetProperty("taps", out var t) ? t.EnumerateArray().Select(x => x.GetDouble()).OrderBy(x => x).ToList() : new();
        }
        catch { return new(); }
    }

    static async Task<Row> RunMode(AppConfig baseCfg, List<ReplayItem> items, string label, string mode, string display, string sensitivity, bool ai, string? key, double cap, List<double> taps, string tag)
    {
        var cfg = AppConfig.Load(); cfg.SessionCostCapUsd = cap;
        double now = 0;
        OpenAiClient? client = null;
        var opt = new RunOptions
        {
            Mode = "eval", SessionLabel = mode + (display == "shadow" ? "_shadow" : "") + (ai ? "_ai" : "_mock"), SampleContextOnly = true, ModeOverride = mode, SensitivityOverride = sensitivity, DisplayOverride = display,
            Clock = () => now,
            GeneratorFactory = b => ai ? new OpenAiQuestionGenerator(client = new OpenAiClient(key!, cfg.MaxHttpRetries), cfg, b) : new MockQuestionGenerator()
        };
        using var s = new SessionController(cfg, opt);
        s.SuggestionsPaused = true; // the harness drives triggers deterministically with the same rules
        var err = s.Start(new Consent { Recording = true, ExternalAi = true, Note = "evaluation on fictional data" });
        if (err != null) throw new InvalidOperationException(err);
        var limiter = new RateLimiter(Math.Max(1, cfg.MaxAutoSuggestionsPerMinute), TimeSpan.FromMinutes(1));
        var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        int words = 0;
        var timeline = new List<string>();
        int tapIdx = 0, tapsDone = 0;
        foreach (var it in items)
        {
            while (mode == "quiet" && tapIdx < taps.Count && taps[tapIdx] <= it.StartSec)
            {
                now = taps[tapIdx++]; tapsDone++;
                var te = await s.GenerateAsync("manual");
                var ts = s.Suggestions.LastOrDefault();
                timeline.Add(te != null || ts == null ? $"{Prompts.Fmt(now)} tap: error {te}" : $"{Prompts.Fmt(now)} tap -> **SHOWN** [{ts.Display.Kind}] {ts.Display.Text}");
            }
            now = it.StartSec;
            s.AddSegment(new TranscriptSegment { StartSec = it.StartSec, EndSec = it.StartSec + Math.Max(2, it.Text.Length / 15.0), Speaker = it.Speaker, Text = it.Text, ItemId = "eval" });
            words += it.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
            if (mode is "after_call" or "quiet") continue;   // no automatic live reads in these modes
            bool clientEnded = !it.Speaker.StartsWith("Me");
            if (!Adaptive.ShouldCall(s.AdaptiveMode, s.Tuning.Sensitivity, words, clientEnded, cfg.MinWordsForAutoSuggestion)) continue;
            if (!limiter.TryAcquire(t0.AddSeconds(now))) continue;
            words = 0;
            if (ai && !s.Budget.CanSpend()) { timeline.Add($"{Prompts.Fmt(now)} budget cap reached, stopping calls"); break; }
            var e = await s.GenerateAsync("auto");
            var sg = s.Suggestions.LastOrDefault();
            if (e != null || sg == null) { timeline.Add($"{Prompts.Fmt(now)} error: {e}"); continue; }
            timeline.Add(sg.Display.Shown
                ? $"{Prompts.Fmt(now)} **SHOWN** [{sg.Display.Kind}] {sg.Display.Text}"
                : $"{Prompts.Fmt(now)} silent ({sg.Display.Reason}){(sg.CurrentThread.Length > 0 ? " · thread: " + sg.CurrentThread : "")}");
        }
        var shown = s.Suggestions.Where(x => x.Display.Shown).ToList();
        int max2 = shown.Count == 0 ? 0 : shown.Max(a => shown.Count(b => b.AtSessionSec >= a.AtSessionSec && b.AtSessionSec < a.AtSessionSec + 120));
        now = items[^1].StartSec + 10;
        await s.StopAndExportAsync();
        client?.Dispose();
        var outDir = Path.Combine(baseCfg.Root, "tests", "eval"); Directory.CreateDirectory(outDir);
        var cueName = $"cues_{tag}_{mode}{(display == "shadow" ? "_shadow" : "")}.csv";
        var src = Path.Combine(s.SessionDir!, "cues.csv");
        if (File.Exists(src)) File.Copy(src, Path.Combine(outDir, cueName), true);
        var acct = File.Exists(Path.Combine(s.SessionDir!, "conversation_account.md"));
        var wouldShow = s.Suggestions.Count(x => x.Display.WouldShow);
        if (display == "shadow") timeline.Add($"(shadow: {wouldShow} cue(s) computed and logged, none shown live)");
        var row = new Row(label, tapsDone, s.Suggestions.Count, shown.Count, wouldShow, s.Suggestions.Count - shown.Count,
            shown.Sum(x => x.Display.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length),
            shown.Count(x => x.AtSessionSec >= 8 && x.AtSessionSec < 90),
            shown.Count(x => x.AtSessionSec < 180 && x.Display.Kind == "objective_question"),
            max2, shown.Any(x => x.Display.Kind == "clarification" && x.AtSessionSec >= 164 && x.AtSessionSec <= 220),
            s.Conv.Threads.Count, s.Conv.Stories.Count, s.Conv.Commitments.Count, s.Conv.RejectedCommitments.Count,
            Math.Round(s.Budget.TotalUsd, 4), acct, "tests/eval/" + cueName, timeline);
        return row;
    }
}
