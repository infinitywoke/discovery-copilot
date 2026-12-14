using System.Text.Json;
using System.Text.RegularExpressions;
using DiscoveryCopilot.Ai;

namespace DiscoveryCopilot.Session;

public sealed class ThreadItem
{
    public int Id { get; set; }
    public string Title { get; set; } = "";
    public string Note { get; set; } = "";
    public string Evidence { get; set; } = "";
    public string Status { get; set; } = "open";   // open | explored | dismissed
    public double AtSec { get; set; }
}

public sealed class ThreadChange { public double AtSec { get; set; } public string Thread { get; set; } = ""; public string Phase { get; set; } = ""; }

/// <summary>
/// Running interpretation of the conversation (phase, current thread, parked threads, stories, commitments).
/// This is AI/rule INTERPRETATION. It is stored separately (conversation_state.json) and never modifies the transcript.
/// </summary>
public sealed class ConversationState
{
    readonly object _g = new();
    int _tid;
    public string Phase { get; private set; } = "A";
    public string CurrentThread { get; private set; } = "";
    public List<ThreadItem> Threads { get; } = new();
    public List<StoryNote> Stories { get; } = new();
    public List<CommitmentNote> Commitments { get; } = new();          // verified against the transcript
    public List<CommitmentNote> RejectedCommitments { get; } = new();  // proposed by the model but no verbatim quote found
    public List<ThreadChange> Timeline { get; } = new();

    /// <summary>Returns true if the current thread changed (used to expire a visible cue).</summary>
    public bool Absorb(Suggestion s, double atSec, IReadOnlyList<TranscriptSegment> transcript)
    {
        if (s.Mode != "adaptive") return false;
        bool changed = false;
        lock (_g)
        {
            if (s.ConvPhase is "A" or "B" or "C" && PhaseRank(s.ConvPhase) >= PhaseRank(Phase)) Phase = s.ConvPhase; // phases only move forward
            if (s.CurrentThread.Trim().Length > 0 && !Similar(s.CurrentThread, CurrentThread))
            {
                CurrentThread = s.CurrentThread.Trim();
                changed = Timeline.Count > 0;
                Timeline.Add(new ThreadChange { AtSec = atSec, Thread = CurrentThread, Phase = Phase });
            }
            else if (s.CurrentThread.Trim().Length > 0) CurrentThread = s.CurrentThread.Trim();
            foreach (var t in s.NewThreads.Where(t => t.Title.Trim().Length > 0))
                if (!Threads.Any(x => Similar(x.Title, t.Title)))
                    Threads.Add(new ThreadItem { Id = ++_tid, Title = t.Title.Trim(), Note = t.Note.Trim(), Evidence = t.Evidence, AtSec = atSec });
            foreach (var r in s.ResolvedThreads)
                foreach (var x in Threads.Where(x => x.Status == "open" && Similar(x.Title, r))) x.Status = "explored";
            foreach (var st in s.Stories.Where(x => x.Summary.Trim().Length > 0))
                if (!Stories.Any(x => Similar(x.Summary, st.Summary))) Stories.Add(st);
            var hay = Norm(string.Join(" ", transcript.Select(t => t.Text)));
            foreach (var c in s.Commitments)
            {
                var q = Norm(c.Quote);
                // verbatim quote AND an explicit action statement; an acknowledgement alone ("okay", "sure") is not consent or commitment
                c.Verified = q.Length >= 12 && hay.Contains(q) && IsActionStatement(q);
                var list = c.Verified ? Commitments : RejectedCommitments;
                if (!list.Any(x => Norm(x.Quote) == q)) list.Add(c);
            }
        }
        return changed;
    }

    static readonly Regex Action = new(@"\b(i'll|i will|we'll|we will|i shall|we shall|let's|let us|agreed|we agree|i agree|i'm going to|we're going to|will send|will share|will pay|will sign)\b", RegexOptions.Compiled);
    public static bool IsActionStatement(string normQuote) => Action.IsMatch(normQuote);

    /// <summary>Park threads carried forward from a prior call. AtSec is 0 (not a time in this session).</summary>
    public void SeedThreads(IEnumerable<ThreadNote> notes)
    {
        lock (_g)
        {
            foreach (var t in notes)
            {
                var title = (t.Title ?? "").Trim();
                if (title.Length == 0 || Threads.Any(x => Similar(x.Title, title))) continue;
                Threads.Add(new ThreadItem { Id = ++_tid, Title = title, Note = (t.Note ?? "").Trim(), Evidence = (t.Evidence ?? "").Trim(), AtSec = 0, Status = "open" });
            }
        }
    }

    public bool SetThreadStatus(int id, string status)
    {
        if (status is not ("open" or "explored" or "dismissed")) return false;
        lock (_g) { var t = Threads.FirstOrDefault(x => x.Id == id); if (t == null) return false; t.Status = status; return true; }
    }

    public object View()
    {
        lock (_g) return new
        {
            phase = Phase, currentThread = CurrentThread,
            threads = Threads.ToList(), stories = Stories.ToList(), commitments = Commitments.ToList(),
            unverifiedCommitments = RejectedCommitments.Count, timeline = Timeline.TakeLast(30).ToList()
        };
    }

    static int PhaseRank(string p) => p switch { "A" => 0, "B" => 1, "C" => 2, _ => -1 };
    public static string Norm(string s) => Regex.Replace(Regex.Replace(s.ToLowerInvariant().Replace("’", "'"), @"[^a-z0-9' ]", " "), @"\s+", " ").Trim();
    static bool Similar(string a, string b)
    {
        var wa = Norm(a).Split(' ').Where(w => w.Length > 3).ToHashSet(); var wb = Norm(b).Split(' ').Where(w => w.Length > 3).ToHashSet();
        if (wa.Count == 0 || wb.Count == 0) return Norm(a) == Norm(b);
        return wa.Intersect(wb).Count() / (double)Math.Min(wa.Count, wb.Count) >= 0.6;
    }
}

public sealed class FeedbackEntry
{
    public DateTime At { get; set; } = DateTime.Now;
    public double SessionSec { get; set; }
    public string Kind { get; set; } = "";
    public string Note { get; set; } = "";
    public string Session { get; set; } = "";
}

/// <summary>Personal feedback taps. Stored per session (feedback.jsonl) and in profile/feedback_history.jsonl; never mixed with evidence.</summary>
public static class Feedback
{
    public static readonly Dictionary<string, string> Kinds = new()
    {
        ["rushed"] = "I felt rushed", ["interesting_moment"] = "Interesting moment", ["wanted_explore"] = "Wanted to explore more",
        ["too_many"] = "Too many suggestions", ["lost_thread"] = "Lost the thread", ["flowed_naturally"] = "Flowed naturally"
    };

    public static string HistoryPath(string root) => Path.Combine(root, "profile", "feedback_history.jsonl");

    public static void Append(string root, string? sessionDir, FeedbackEntry e)
    {
        var line = JsonSerializer.Serialize(e, SessionController.Json) + "\n";
        if (sessionDir != null) File.AppendAllText(Path.Combine(sessionDir, "feedback.jsonl"), line);
        Directory.CreateDirectory(Path.Combine(root, "profile"));
        File.AppendAllText(HistoryPath(root), line);
    }

    public static List<FeedbackEntry> Read(string path)
    {
        var list = new List<FeedbackEntry>();
        if (!File.Exists(path)) return list;
        foreach (var l in File.ReadAllLines(path))
            try { if (l.Trim().Length > 0 && JsonSerializer.Deserialize<FeedbackEntry>(l, SessionController.Json) is { } e) list.Add(e); } catch { }
        return list;
    }

    /// <summary>Tuning for a NEW session from feedback given in the last 5 earlier sessions.</summary>
    public static SessionTuning Derive(string root, Sensitivity configured, string? currentSession = null)
    {
        var t = new SessionTuning { Sensitivity = configured };
        var hist = Read(HistoryPath(root)).Where(e => e.Session != currentSession).ToList();
        var recentSessions = hist.Select(e => e.Session).Distinct().TakeLast(5).ToHashSet();
        var h = hist.Where(e => recentSessions.Contains(e.Session)).GroupBy(e => e.Kind).ToDictionary(g => g.Key, g => g.Count());
        int C(string k) => h.TryGetValue(k, out var n) ? n : 0;
        var calmer = C("too_many") + C("rushed");
        if (calmer - C("wanted_explore") >= 2)
        {
            t.ThresholdDelta = 1; t.GapFactor = 1.5;
            t.Hints.Add("He has said prompts felt too frequent or rushed: prefer silence; prompt only when clearly valuable.");
            t.Why.Add($"fewer prompts ({calmer}× too many/rushed in recent sessions)");
        }
        if (C("wanted_explore") >= 2 && C("wanted_explore") > C("too_many"))
        {
            t.ExploreBoost = true;
            t.Hints.Add("He wants to explore more: favour one follow-up that deepens the current thread over new topics.");
            t.Why.Add($"more follow-ups ({C("wanted_explore")}× wanted to explore)");
        }
        if (C("lost_thread") >= 2)
        {
            t.ThreadBoost = true;
            t.Hints.Add("He sometimes loses the thread: keep current_thread crisp and offer a parked thread when one ends.");
            t.Why.Add($"thread support ({C("lost_thread")}× lost the thread)");
        }
        if (t.Why.Count == 0) t.Why.Add(hist.Count == 0 ? "no earlier feedback yet" : "earlier feedback suggests no change");
        return t;
    }

    /// <summary>Immediate, session-only effect of a live tap.</summary>
    public static string ApplyLive(SessionTuning t, string kind)
    {
        switch (kind)
        {
            case "too_many": t.ThresholdDelta = Math.Min(2, t.ThresholdDelta + 1); t.GapFactor = Math.Min(3, t.GapFactor * 1.5); return "Fewer prompts for the rest of this call.";
            case "rushed": t.GapFactor = Math.Min(3, t.GapFactor * 1.3); return "More space between prompts.";
            case "wanted_explore": t.ExploreBoost = true; return "Will favour follow-ups on the current thread.";
            case "lost_thread": t.ThreadBoost = true; return "Will keep the current thread visible and offer parked threads.";
            case "interesting_moment": return "Moment bookmarked.";
            default: return "Noted.";
        }
    }
}
