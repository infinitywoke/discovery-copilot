using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace DiscoveryCopilot.Ai;

public sealed record CoverageTopic(string Id, string Topic, string Priority, string Criterion)
{
    /// <summary>Unconditionally core ("Core"). "Core when confirmed/applicable" topics become core once activated (status not unknown).</summary>
    public bool Core => Priority.Equals("Core", StringComparison.OrdinalIgnoreCase);
    public bool CoreWhenActive => Priority.StartsWith("Core when", StringComparison.OrdinalIgnoreCase);
}

public sealed class CoverageEntry
{
    public string Id { get; set; } = "";
    public string Topic { get; set; } = "";
    public string Priority { get; set; } = "";
    public string Status { get; set; } = "unknown";
    public string Answer { get; set; } = "";
    public List<string> Evidence { get; set; } = new();
    public double UpdatedSec { get; set; }
}

public sealed class CoverageUpdate
{
    public string TopicId { get; set; } = "";
    public string Status { get; set; } = "";
    public string Answer { get; set; } = "";
    public List<string> Evidence { get; set; } = new();
}

/// <summary>
/// Authoritative live-session context file (e.g. context/research/03_Live_Session_Context_<client>.md). Loaded once per run,
/// placed in the STATIC instruction prefix (prompt-cacheable). Its coverage register table (| A01 | Topic | Core | criterion |)
/// becomes the tracked register; its section 10/11 drive the post-interview report.
/// </summary>
public sealed class SessionContext
{
    public static readonly string[] Statuses = { "unknown", "partial", "answered", "not_applicable", "deferred", "declined", "conflicted" };
    public string Text { get; private set; } = "";
    public string? FilePath { get; private set; }
    public string Hash { get; private set; } = "none";
    public List<CoverageTopic> Register { get; } = new();
    public bool Loaded => Text.Length > 0;

    public static SessionContext Load(string root)
    {
        var c = new SessionContext();
        var ctx = Path.Combine(root, "context");
        var candidates = new List<string> { Path.Combine(ctx, "session_context.md") };
        var research = Path.Combine(ctx, "research");
        if (Directory.Exists(research))
            candidates.AddRange(Directory.GetFiles(research, "*Live_Session_Context*.md").OrderByDescending(File.GetLastWriteTimeUtc));
        var f = candidates.FirstOrDefault(File.Exists);
        if (f != null) c.SetText(File.ReadAllText(f), f);
        return c;
    }

    public static SessionContext FromText(string text) { var c = new SessionContext(); c.SetText(text, null); return c; }

    void SetText(string text, string? path)
    {
        Text = text.Replace("\r\n", "\n").Trim();
        FilePath = path;
        Hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Text)))[..12].ToLowerInvariant();
        foreach (Match m in Regex.Matches(Text, @"^\|\s*([A-Z]\d{2})\s*\|\s*([^|]+?)\s*\|\s*((?:Core|Conditional|Optional)[^|]*?)\s*\|\s*([^|]+?)\s*\|\s*$", RegexOptions.Multiline))
            if (!Register.Any(r => r.Id == m.Groups[1].Value))
                Register.Add(new CoverageTopic(m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value, m.Groups[4].Value));
    }

    /// <summary>Text of a "## N." section up to the next "## " heading (empty if missing).</summary>
    public string Section(int n)
    {
        var m = Regex.Match(Text, $@"^## {n}\.[^\n]*\n(.*?)(?=^## |\z)", RegexOptions.Multiline | RegexOptions.Singleline);
        return m.Success ? m.Value.Trim() : "";
    }
}
