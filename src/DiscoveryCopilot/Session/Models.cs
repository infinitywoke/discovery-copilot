namespace DiscoveryCopilot.Session;

public sealed class TranscriptSegment
{
    public int Seq { get; set; }
    public string ItemId { get; set; } = "";
    public double StartSec { get; set; }
    public double EndSec { get; set; }
    /// <summary>"Me (est.)", "Client (est.)", "Both/unclear (est.)" or a replay label. Heuristic only.</summary>
    public string Speaker { get; set; } = "Unknown";
    public string Text { get; set; } = "";
    public DateTime WallClock { get; set; } = DateTime.Now;
}

public sealed class NewInfo
{
    public string Statement { get; set; } = "";
    public string Source { get; set; } = "";       // client_stated | interviewer_stated | implied
}

public sealed class Suggestion
{
    public int Id { get; set; }
    public DateTime Created { get; set; } = DateTime.Now;
    public string Trigger { get; set; } = "auto";  // auto | manual | replay
    public string Model { get; set; } = "";
    public bool ShouldAsk { get; set; }
    public string PrimaryQuestion { get; set; } = "";
    public string FollowUpQuestion { get; set; } = "";
    public string Reason { get; set; } = "";
    public string Topic { get; set; } = "";
    public List<NewInfo> NewInformation { get; set; } = new();
    public List<string> ConfirmedRequirements { get; set; } = new();
    public List<string> AnsweredTopics { get; set; } = new();
    public List<string> OutstandingUncertainty { get; set; } = new();
    public List<string> TopicIds { get; set; } = new();
    public List<Ai.CoverageUpdate> CoverageUpdates { get; set; } = new();
    public List<string> UnresolvedCritical { get; set; } = new();
    public double CostUsd { get; set; }
    public string Status { get; set; } = "new";    // new | asked | skipped | dismissed
    public double AtSessionSec { get; set; }

    // ---- adaptive conversation layer (interpretation; never written into the transcript) ----
    /// <summary>"adaptive" or "classic" (objective-first).</summary>
    public string Mode { get; set; } = "classic";
    /// <summary>listening | let_continue | connection | follow_up | clarification | revisit_thread | objective_question | wrap_up</summary>
    public string GuidanceKind { get; set; } = "";
    public string GuidanceText { get; set; } = "";
    /// <summary>Model's judgement of usefulness vs distraction: none | low | medium | high.</summary>
    public string Significance { get; set; } = "";
    public string CurrentThread { get; set; } = "";
    /// <summary>A (open exploration) | B (emerging understanding) | C (focused exploration). D = after the call.</summary>
    public string ConvPhase { get; set; } = "";
    public string Novelty { get; set; } = "";
    public List<ThreadNote> NewThreads { get; set; } = new();
    public List<string> ResolvedThreads { get; set; } = new();
    public List<StoryNote> Stories { get; set; } = new();
    public List<CommitmentNote> Commitments { get; set; } = new();
    /// <summary>What the live screen did with this output (selection by significance + sensitivity).</summary>
    public DisplayDecision Display { get; set; } = new();
    /// <summary>Model's view of the next decision the interviewer may face (adaptive schema only).</summary>
    public string NextDecision { get; set; } = "";
    /// <summary>Mode at the time of the read, e.g. "adaptive-calm", "quiet-on-request", "classic", "+shadow".</summary>
    public string ModeLabel { get; set; } = "";
    /// <summary>Transcript sequence number of the last segment the read could see (evidence available at the time).</summary>
    public int AtSeq { get; set; }
    /// <summary>Cue lifecycle: shown, viewed (approx.), dismissed, asked, expired (topic changed / time / replaced), muted, shadow.</summary>
    public List<CueEvent> Events { get; set; } = new();
}

public sealed class CueEvent { public double AtSec { get; set; } public string Event { get; set; } = ""; public string Note { get; set; } = ""; }

public sealed class ThreadNote { public string Title { get; set; } = ""; public string Note { get; set; } = ""; public string Evidence { get; set; } = ""; }
public sealed class StoryNote { public string Summary { get; set; } = ""; public string Evidence { get; set; } = ""; }
public sealed class CommitmentNote
{
    public string Who { get; set; } = ""; public string What { get; set; } = ""; public string Quote { get; set; } = ""; public string Evidence { get; set; } = "";
    /// <summary>True only if the quote is found verbatim (normalised) in the original transcript.</summary>
    public bool Verified { get; set; }
}
public sealed class DisplayDecision
{
    public bool Shown { get; set; }
    /// <summary>True if the gate would have shown it (also set when Shadow/Mute suppressed it).</summary>
    public bool WouldShow { get; set; }
    /// <summary>"shadow" | "muted" | "" - why a would-show cue was not displayed.</summary>
    public string Suppressed { get; set; } = "";
    public string Kind { get; set; } = "listening";
    public string Text { get; set; } = "";
    public string Reason { get; set; } = "";
}

public static class Topics
{
    public static readonly string[] All =
    [
        "client_identity_and_role", "organisation_mandate", "immediate_requirements", "audience",
        "workload_and_volume", "existing_materials", "deadlines", "decision_makers", "budget",
        "recurring_needs", "success_criteria", "constraints_and_risks", "other"
    ];

    public static string Label(string t) => t switch
    {
        "client_identity_and_role" => "Client identity & role",
        "organisation_mandate" => "Organisation & mandate",
        "immediate_requirements" => "Immediate requirements",
        "audience" => "Audience",
        "workload_and_volume" => "Workload & volume",
        "existing_materials" => "Existing materials",
        "deadlines" => "Deadlines",
        "decision_makers" => "Decision-makers",
        "budget" => "Budget",
        "recurring_needs" => "Recurring needs",
        "success_criteria" => "Success criteria",
        "constraints_and_risks" => "Constraints & risks",
        _ => "Other"
    };
}

/// <summary>Running memory of the interview, kept compact for prompts.</summary>
public sealed class Knowledge
{
    readonly object _g = new();
    public List<string> Requirements { get; } = new();
    public List<NewInfo> Statements { get; } = new();
    public HashSet<string> AnsweredTopics { get; } = new();
    public List<string> OpenGaps { get; private set; } = new();
    /// <summary>Coverage register (IDs from the live session context). Status never silently regresses from answered to unknown.</summary>
    public List<Ai.CoverageEntry> Coverage { get; } = new();

    public void InitCoverage(IEnumerable<Ai.CoverageTopic> reg)
    {
        lock (_g) { Coverage.Clear(); foreach (var r in reg) Coverage.Add(new Ai.CoverageEntry { Id = r.Id, Topic = r.Topic, Priority = r.Priority }); }
    }

    /// <summary>Seed the register from a prior-call briefing (call 2+). Does not regress a later status to unknown.</summary>
    public void SeedCoverage(IEnumerable<Ai.CoverageUpdate> updates)
    {
        lock (_g)
        {
            foreach (var u in updates)
            {
                var e = Coverage.FirstOrDefault(x => x.Id == u.TopicId);
                if (e == null || !Ai.SessionContext.Statuses.Contains(u.Status)) continue;
                if (u.Status == "unknown" && e.Status != "unknown") continue;
                e.Status = u.Status;
                if (!string.IsNullOrWhiteSpace(u.Answer)) e.Answer = u.Answer.Trim();
                foreach (var ev in u.Evidence) if (!string.IsNullOrWhiteSpace(ev) && ev != "—" && !e.Evidence.Contains(ev)) e.Evidence.Add(ev);
                e.UpdatedSec = 0;
            }
        }
    }

    public void SeedAnsweredTopics(IEnumerable<string> topics)
    {
        lock (_g) { foreach (var t in topics) if (Topics.All.Contains(t)) AnsweredTopics.Add(t); }
    }

    public List<Ai.CoverageEntry> CoverageSnapshot()
    {
        lock (_g) return Coverage.Select(e => new Ai.CoverageEntry { Id = e.Id, Topic = e.Topic, Priority = e.Priority, Status = e.Status, Answer = e.Answer, Evidence = e.Evidence.ToList(), UpdatedSec = e.UpdatedSec }).ToList();
    }

    /// <summary>"answered / applicable" for core topics (not_applicable excluded), per the session context's coverage rule.</summary>
    public (int answered, int applicable) CoreCoverage()
    {
        lock (_g)
        {
            var core = Coverage.Where(e => e.Status != "not_applicable" &&
                (e.Priority.Equals("Core", StringComparison.OrdinalIgnoreCase) ||
                 (e.Priority.StartsWith("Core when", StringComparison.OrdinalIgnoreCase) && e.Status != "unknown"))).ToList();
            return (core.Count(e => e.Status == "answered"), core.Count);
        }
    }

    public void Absorb(Suggestion s)
    {
        lock (_g)
        {
            foreach (var r in s.ConfirmedRequirements) AddUnique(Requirements, r);
            foreach (var n in s.NewInformation)
                if (!string.IsNullOrWhiteSpace(n.Statement) && !Statements.Any(x => Norm(x.Statement) == Norm(n.Statement))) Statements.Add(n);
            foreach (var t in s.AnsweredTopics) if (Topics.All.Contains(t)) AnsweredTopics.Add(t);
            if (s.OutstandingUncertainty.Count > 0) OpenGaps = s.OutstandingUncertainty.Take(8).ToList();
            foreach (var u in s.CoverageUpdates)
            {
                var e = Coverage.FirstOrDefault(x => x.Id == u.TopicId);
                if (e == null || !Ai.SessionContext.Statuses.Contains(u.Status)) continue;
                if (u.Status == "unknown" && e.Status != "unknown") continue; // never regress to unknown
                e.Status = u.Status;
                if (!string.IsNullOrWhiteSpace(u.Answer)) e.Answer = u.Answer.Trim();
                foreach (var ev in u.Evidence) if (!string.IsNullOrWhiteSpace(ev) && !e.Evidence.Contains(ev)) e.Evidence.Add(ev);
                e.UpdatedSec = s.AtSessionSec;
            }
        }
    }

    public (List<string> req, List<NewInfo> st, List<string> answered, List<string> gaps) Snapshot()
    {
        lock (_g) return (Requirements.ToList(), Statements.ToList(), AnsweredTopics.ToList(), OpenGaps.ToList());
    }

    static string Norm(string s) => new string(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
    static void AddUnique(List<string> l, string v) { if (!string.IsNullOrWhiteSpace(v) && !l.Any(x => Norm(x) == Norm(v))) l.Add(v.Trim()); }
}
