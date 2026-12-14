using System.Text.RegularExpressions;
using DiscoveryCopilot.Session;

namespace DiscoveryCopilot.Ai;

/// <summary>
/// Follow-up briefing from an earlier authorised call with the same person. Loaded from
/// context/prior_call_summary.md (never in --sample-context / fictional eval). Seed tables at the
/// end of that file fill the coverage register, already-answered topics and threads for later.
/// </summary>
public sealed class PriorCallSummary
{
    public static PriorCallSummary Empty { get; } = new();
    public string Text { get; private set; } = "";
    public string? FilePath { get; private set; }
    public bool Loaded => Text.Length > 0;
    public List<CoverageUpdate> Coverage { get; } = new();
    public List<ThreadNote> Threads { get; } = new();
    public List<string> AnsweredTopics { get; } = new();
    /// <summary>~4 characters per token; estimate only, for cost reporting.</summary>
    public int EstimatedTokens => Prompts.EstimateTokens(Text);

    public static PriorCallSummary Load(string root)
    {
        var p = Path.Combine(root, "context", "prior_call_summary.md");
        return File.Exists(p) ? Parse(File.ReadAllText(p), p) : Empty;
    }

    public static PriorCallSummary Parse(string text, string? path = null)
    {
        var c = new PriorCallSummary
        {
            Text = (text ?? "").Replace("\r\n", "\n").Trim(),
            FilePath = path
        };
        if (c.Text.Length == 0) return c;

        var cov = Section(c.Text, @"Coverage seed");
        foreach (Match m in Regex.Matches(cov, @"^\|\s*([A-Z]\d{2})\s*\|\s*([a-z_]+)\s*\|\s*(.*?)\s*\|\s*(.*?)\s*\|\s*$", RegexOptions.Multiline))
        {
            var status = m.Groups[2].Value.Trim();
            if (!SessionContext.Statuses.Contains(status) || status == "unknown") continue;
            var ev = m.Groups[4].Value.Trim();
            c.Coverage.Add(new CoverageUpdate
            {
                TopicId = m.Groups[1].Value,
                Status = status,
                Answer = m.Groups[3].Value.Trim(),
                Evidence = ev is "" or "—" or "-" ? new() : new List<string> { ev }
            });
        }

        foreach (var line in Section(c.Text, @"Threads for later \(seed\)").Split('\n'))
        {
            var t = line.Trim();
            if (!t.StartsWith("- ")) continue;
            var parts = t[2..].Split('|');
            if (parts.Length < 1 || parts[0].Trim().Length == 0) continue;
            c.Threads.Add(new ThreadNote
            {
                Title = parts[0].Trim(),
                Note = parts.Length > 1 ? parts[1].Trim() : "",
                Evidence = parts.Length > 2 ? parts[2].Trim() : ""
            });
        }

        var topics = Section(c.Text, @"Topics already answered \(seed\)");
        foreach (var tok in topics.Split(new[] { ',', '\n', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var id = tok.Trim().TrimStart('-').Trim();
            if (Topics.All.Contains(id)) c.AnsweredTopics.Add(id);
        }
        return c;
    }

    static string Section(string text, string heading)
    {
        var m = Regex.Match(text, @"^##[^\n]*" + heading + @"[^\n]*\n(.*?)(?=^## |\z)", RegexOptions.Multiline | RegexOptions.Singleline | RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value : "";
    }
}
