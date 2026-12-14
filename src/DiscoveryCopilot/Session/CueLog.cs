using System.Text;
using DiscoveryCopilot.Ai;

namespace DiscoveryCopilot.Session;

/// <summary>
/// Per-session cue log in the research pack's Cue Evaluation Template format (one row per background read, including silences),
/// for two-reviewer labelling. Reviewer label is always left blank.
/// </summary>
public static class CueLog
{
    public const string Header = "Call ID,Time,Topic,Evidence available at time,Cue ID,Cue text,Mode,Shown/viewed/dismissed,Actual response,Reviewer label,Rationale,Uncertainty,Next decision";

    public static string Build(string callId, IReadOnlyList<Suggestion> sg, IReadOnlyList<TranscriptSegment> tr)
    {
        var sb = new StringBuilder(Header).Append("\r\n");
        foreach (var s in sg)
        {
            var seen = tr.Where(t => t.Seq <= s.AtSeq).ToList();
            var last = seen.LastOrDefault();
            var evidence = seen.Count == 0 ? "no transcript yet"
                : $"transcript 00:00-{Prompts.Fmt(last!.StartSec)} ({seen.Count} segments); last [{Prompts.Fmt(last.StartSec)}] {last.Speaker}: {Cut(last.Text, 140)}";
            var next = tr.Where(t => t.Seq > s.AtSeq).Take(2).Select(t => $"[{Prompts.Fmt(t.StartSec)}] {t.Speaker}: {t.Text}").ToList();
            var cueText = s.Display.Text.Length > 0 ? s.Display.Text
                : s.Mode == "adaptive" ? (s.GuidanceText.Length > 0 ? s.GuidanceText : "(silence: Listening…)")
                : s.PrimaryQuestion.Length > 0 ? s.PrimaryQuestion : "(silence)";
            var unc = s.Mode == "adaptive"
                ? $"significance {Or(s.Significance)}; novelty {Or(s.Novelty)}; speaker labels are estimates"
                : $"should_ask={s.ShouldAsk.ToString().ToLowerInvariant()}; speaker labels are estimates";
            var row = new[]
            {
                callId, Prompts.Fmt(s.AtSessionSec), s.CurrentThread.Length > 0 ? s.CurrentThread : Topics.Label(s.Topic),
                evidence, "C" + s.Id, cueText, s.ModeLabel + (s.Trigger != "auto" ? $" ({s.Trigger})" : ""), Status(s),
                next.Count == 0 ? "(end of transcript)" : Cut(string.Join(" / ", next), 300), "",
                $"model: {Or(s.Reason)}; gate: {Or(s.Display.Reason)}" + (s.GuidanceKind.Length > 0 ? $"; kind {s.GuidanceKind}" : ""),
                unc, s.NextDecision
            };
            sb.Append(string.Join(",", row.Select(Q))).Append("\r\n");
        }
        return sb.ToString();
    }

    public static string Status(Suggestion s)
    {
        var d = s.Display;
        if (d.Suppressed == "shadow") return "shadow: not shown (would have shown)";
        if (d.Suppressed == "muted") return "muted: not shown (would have shown)";
        if (!d.Shown) return "not shown: " + Or(d.Reason);
        var parts = new List<string> { "shown" };
        foreach (var e in s.Events)
            switch (e.Event)
            {
                case "viewed": parts.Add("viewed (approx., >=2 s visible)"); break;
                case "dismissed": parts.Add("dismissed"); break;
                case "asked": parts.Add("marked asked"); break;
                case "expired": parts.Add("expired: " + e.Note); break;
            }
        return string.Join("; ", parts.Distinct());
    }

    static string Or(string s) => string.IsNullOrWhiteSpace(s) ? "-" : s;
    static string Cut(string s, int n) => s.Length <= n ? s : s[..n] + "…";
    static string Q(string? v)
    {
        v ??= "";
        v = v.Replace("\r", " ").Replace("\n", " ");
        // neutralise spreadsheet formula injection from transcript text
        if (v.Length > 0 && "=+-@".Contains(v[0])) v = "'" + v;
        return v.IndexOfAny([',', '"']) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
    }
}
