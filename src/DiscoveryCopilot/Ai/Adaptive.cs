using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DiscoveryCopilot.Session;

namespace DiscoveryCopilot.Ai;

public enum Sensitivity { Calm, Balanced, Active }

/// <summary>Adaptive (listening-first) layer: prompt rules, schema additions, parsing, and the significance gate.</summary>
public static class Adaptive
{
    public static Sensitivity ParseSensitivity(string? s) => (s ?? "").Trim().ToLowerInvariant() switch
    {
        "active" => Sensitivity.Active, "balanced" => Sensitivity.Balanced, _ => Sensitivity.Calm
    };
    public static string Name(Sensitivity s) => s.ToString().ToLowerInvariant();

    public static readonly string[] Kinds = ["listening", "let_continue", "connection", "follow_up", "clarification", "revisit_thread", "reflection", "objective_question", "wrap_up"];
    public static readonly string[] Sig = ["none", "low", "medium", "high"];

    public const string Rules = """

# ADAPTIVE MODE (listening-first). These rules decide what the interviewer sees; they take precedence over "suggest a question" above.
The interviewer wants to be present in a human conversation. Most of the time the right output is SILENCE: guidance_kind="listening", significance="none", guidance_text="".
Fill the background fields above as usual (primary_question is a quiet standby objective question shown only on request; coverage stays in a background register).
- phase: A = open exploration (let the client tell their story; do not steer to the objectives), B = emerging understanding (patterns, connections, tensions appear), C = focused exploration (now gaps and commercial items may be raised). Move forward only when the conversation does; early calls are almost always A.
- current_thread: ONE plain sentence on what is being talked about right now (the subject, not the person's feelings), e.g. "How the first centre in Tumakuru started with borrowed classrooms."
- novelty: how much genuinely new information the recent turns added (none|low|medium|high).
- guidance_kind / guidance_text / significance: at most one gentle prompt, written like a margin note (<= 18 words):
  - let_continue: the client is telling a rich story - e.g. "Interesting story. Let him continue."
  - connection: the client links back to something said earlier - name both (with mm:ss of the earlier moment).
  - follow_up: "Possible follow-up: ..." one short open question that deepens the CURRENT thread.
  - clarification: something is genuinely ambiguous or contradictory and understanding depends on it - "Clarify: ...".
  - reflection: a brief acknowledgement or reflect-back idea instead of a question, e.g. "Reflect back: the stall was about conversation, not just sales."
  - revisit_thread: only when the current thread has clearly ended and a parked thread fits naturally.
  - objective_question: an objective/coverage question - only in phase C, or if the client raises the topic.
  - wrap_up: only for the CLOSING trigger.
  significance = usefulness vs the cost of distracting him. Silence is still the default, especially mid-story, while he is speaking, or right after he asked a question (listening/none).
  BUT if recent turns contain a genuine ambiguity or contradiction and misunderstanding it would change what you hear next, you MUST set guidance_kind="clarification", significance="high" (or "medium" if minor), and a short "Clarify: ..." text. Do not choose listening in that case, even in phase A or early in the call.
  A follow-up with significance="high" is also appropriate when a thread has just clearly ended and one short open question would deepen it. Do not emit follow-ups or objective questions while the person is still explaining.
  Use "high" sparingly: needed clarifications, a striking connection, or that natural pause after a story.
- threads_for_later: NEW interesting threads mentioned in passing but not explored (title <= 6 words, note <= 18 words, evidence mm:ss). Max 2. Never repeat a thread already listed in "Threads for later". resolved_threads: titles from that list now explored.
- stories: notable stories or discoveries in the recent turns (summary <= 25 words, evidence mm:ss). Max 2, only new ones.
- commitments: ONLY explicit agreements both sides accepted (e.g. "I'll send the outline by Monday" - "Yes, please"), each with an exact quote copied from the transcript. Ideas, maybes, "could", "might", "would love to", interest, budgets or proposals are NOT commitments. Usually empty.
- Cues are private notes TO the interviewer. Never speak on his behalf: no scripts addressed to the other person, no promises, prices, dates or offers phrased as if he agreed to them.
- Already answered: before proposing any question, check the coverage register, the client statements, any PRIOR CALL SUMMARY, and the conversation so far. Never suggest a question the client has already answered, even in other words. Respect topics the client corrected, deferred or declined.
- Follow-up calls: if a PRIOR CALL SUMMARY is present, treat its "what was said" section and coverage seed as already answered. Do not re-ask those items. Threads listed there start as threads for later. Open by listening; this is a continuation, not a first meeting. Facts in the summary supersede conflicting identity hypotheses in the research summary or live session context. Interpretations in the summary remain interpretations.
- Acknowledgement is not consent or commitment: "okay", "sure", "hmm", "right", "sounds interesting" acknowledge; they do not agree to anything.
- next_decision: in <= 15 words, the next decision the interviewer may face (e.g. "whether to stay on the origin story or ask about ordering"); "" if none.
- Never infer emotions, motives, honesty, personality, financial capacity or hidden intentions from voice or wording. Describe what was said, not what someone is like.
- Follow the interviewer preferences given in the input (learned from his own feedback) when choosing how often and what kind of prompt to give.
""";

    public static void Extend(JsonObject schema)
    {
        JsonObject Str() => new() { ["type"] = "string" };
        JsonObject Enum(params string[] v) => new() { ["type"] = "string", ["enum"] = new JsonArray(v.Select(x => (JsonNode)x).ToArray()) };
        JsonObject Obj(params string[] fields)
        {
            var p = new JsonObject(); foreach (var f in fields) p[f] = Str();
            return new JsonObject { ["type"] = "object", ["additionalProperties"] = false, ["required"] = new JsonArray(fields.Select(x => (JsonNode)x).ToArray()), ["properties"] = p };
        }
        JsonObject Arr(JsonObject items) => new() { ["type"] = "array", ["items"] = items };
        var props = (JsonObject)schema["properties"]!;
        props["phase"] = Enum("A", "B", "C");
        props["current_thread"] = Str();
        props["novelty"] = Enum(Sig);
        props["guidance_kind"] = Enum(Kinds);
        props["guidance_text"] = Str();
        props["significance"] = Enum(Sig);
        props["threads_for_later"] = Arr(Obj("title", "note", "evidence"));
        props["resolved_threads"] = Arr(Str());
        props["stories"] = Arr(Obj("summary", "evidence"));
        props["commitments"] = Arr(Obj("who", "what", "quote", "evidence"));
        props["next_decision"] = Str();
        var req = (JsonArray)schema["required"]!;
        foreach (var f in new[] { "phase", "current_thread", "novelty", "guidance_kind", "guidance_text", "significance", "threads_for_later", "resolved_threads", "stories", "commitments", "next_decision" }) req.Add(f);
    }

    public static void Parse(JsonElement r, Suggestion s)
    {
        string S(string n) => r.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        if (!r.TryGetProperty("guidance_kind", out _)) return;
        s.Mode = "adaptive";
        s.ConvPhase = S("phase"); s.CurrentThread = S("current_thread"); s.Novelty = S("novelty");
        s.GuidanceKind = S("guidance_kind"); s.GuidanceText = S("guidance_text"); s.Significance = S("significance"); s.NextDecision = S("next_decision");
        string P(JsonElement e, string n) => e.TryGetProperty(n, out var v) ? v.GetString() ?? "" : "";
        if (r.TryGetProperty("threads_for_later", out var t)) foreach (var x in t.EnumerateArray()) s.NewThreads.Add(new ThreadNote { Title = P(x, "title"), Note = P(x, "note"), Evidence = P(x, "evidence") });
        if (r.TryGetProperty("resolved_threads", out var rt)) foreach (var x in rt.EnumerateArray()) s.ResolvedThreads.Add(x.GetString() ?? "");
        if (r.TryGetProperty("stories", out var st)) foreach (var x in st.EnumerateArray()) s.Stories.Add(new StoryNote { Summary = P(x, "summary"), Evidence = P(x, "evidence") });
        if (r.TryGetProperty("commitments", out var cm)) foreach (var x in cm.EnumerateArray()) s.Commitments.Add(new CommitmentNote { Who = P(x, "who"), What = P(x, "what"), Quote = P(x, "quote"), Evidence = P(x, "evidence") });
    }

    /// <summary>Dynamic (non-cached) input block: state the model should keep, plus learned preferences.</summary>
    public static string StateInput(ConversationState st, SessionTuning tune)
    {
        var sb = new StringBuilder();
        sb.AppendLine("## Conversation state (your previous interpretation; revise freely)");
        sb.AppendLine($"- phase: {(st.Phase.Length > 0 ? st.Phase : "A")}");
        sb.AppendLine($"- current thread: {(st.CurrentThread.Length > 0 ? st.CurrentThread : "(not yet known)")}");
        // cross-chunk memory: the recent transcript window is short, so carry the conversation's path forward
        var tl = st.Timeline.TakeLast(12).ToList();
        sb.AppendLine("## Conversation so far (thread timeline, earlier than the recent transcript)").AppendLine(tl.Count == 0 ? "(start)" : string.Join("\n", tl.Select(x => $"- {Prompts.Fmt(x.AtSec)} {x.Thread}")));
        var open = st.Threads.Where(x => x.Status == "open").Select(x => x.Title).ToList();
        sb.AppendLine("## Threads for later (already listed; do not repeat)").AppendLine(open.Count == 0 ? "(none)" : string.Join("\n", open.Select(x => "- " + x)));
        sb.AppendLine("## Stories already noted").AppendLine(st.Stories.Count == 0 ? "(none)" : string.Join("\n", st.Stories.TakeLast(6).Select(x => "- " + x.Summary)));
        sb.AppendLine($"## Interviewer preferences (from his own feedback)\n- sensitivity: {Name(tune.Sensitivity)}{(tune.Hints.Count > 0 ? "\n" + string.Join("\n", tune.Hints.Select(h => "- " + h)) : "")}");
        sb.AppendLine();
        return sb.ToString();
    }

    static int Rank(string sig) => Math.Max(0, Array.IndexOf(Sig, sig));

    /// <summary>Selection by significance. Returns what (if anything) the live screen shows. Silence is a first-class result.</summary>
    public static DisplayDecision Decide(Suggestion s, string trigger, SessionTuning tune, double nowSec, double? lastShownSec, string? lastShownText)
    {
        if (trigger == "closing")
            return new DisplayDecision { Shown = s.PrimaryQuestion.Length > 0, Kind = "wrap_up", Text = s.PrimaryQuestion, Reason = "wrap-up requested" };
        if (trigger == "manual")
        {
            if (s.GuidanceText.Length > 0 && s.GuidanceKind is not ("listening" or "let_continue" or ""))
                return new DisplayDecision { Shown = true, Kind = s.GuidanceKind, Text = s.GuidanceText, Reason = "requested" };
            return new DisplayDecision { Shown = s.PrimaryQuestion.Length > 0, Kind = "objective_question", Text = s.PrimaryQuestion, Reason = "requested" };
        }
        if (s.Mode != "adaptive")   // classic: objective-first, the standby question is always on screen
            return new DisplayDecision { Shown = s.PrimaryQuestion.Length > 0, Kind = "objective_question", Text = s.PrimaryQuestion, Reason = s.ShouldAsk ? "ask now" : "standby" };

        DisplayDecision Quiet(string why) => new() { Shown = false, Kind = "listening", Text = "", Reason = why };
        var kind = s.GuidanceKind;
        if (kind is "" or "listening" or "wrap_up" || s.GuidanceText.Trim().Length == 0) return Quiet("model chose silence");
        if (kind == "objective_question" && s.ConvPhase is "A" or "") return Quiet("objective question held during open exploration");
        int threshold = tune.Sensitivity switch { Sensitivity.Active => 1, Sensitivity.Balanced => 2, _ => 3 } + tune.ThresholdDelta;
        if (kind == "clarification") threshold -= 1;
        if (kind is "follow_up" or "connection" && tune.ExploreBoost) threshold -= 1;
        if (kind == "revisit_thread" && tune.ThreadBoost) threshold -= 1;
        threshold = Math.Clamp(threshold, 1, 3);
        if (Rank(s.Significance) < threshold) return Quiet($"significance {s.Significance} below {Name(tune.Sensitivity)} threshold");
        var gap = (tune.Sensitivity switch { Sensitivity.Active => 20, Sensitivity.Balanced => 45, _ => 90 }) * tune.GapFactor;
        // A high-significance clarification is allowed inside the usual gap: understanding is blocked.
        bool urgentClarify = kind == "clarification" && Rank(s.Significance) >= 3;
        if (lastShownSec is { } ls && nowSec - ls < gap && !urgentClarify) return Quiet($"only {nowSec - ls:0}s since the last prompt (min {gap:0}s)");
        if (lastShownText != null && string.Equals(lastShownText.Trim(), s.GuidanceText.Trim(), StringComparison.OrdinalIgnoreCase)) return Quiet("same as the last prompt");
        return new DisplayDecision { Shown = true, Kind = kind, Text = s.GuidanceText.Trim(), Reason = $"{s.Significance} significance" };
    }

    /// <summary>When to spend a background call. Adaptive/calm needs more new talk before re-reading the conversation.</summary>
    public static bool ShouldCall(bool adaptive, Sensitivity sens, int wordsSince, bool clientTurnEnded, int minWords)
    {
        var need = !adaptive ? minWords : sens switch { Sensitivity.Active => minWords, Sensitivity.Balanced => (int)(minWords * 1.5), _ => minWords * 2 };
        if (wordsSince < need) return false;
        if (!clientTurnEnded && wordsSince < need * 3) return false;
        return true;
    }
}

/// <summary>Per-session tuning derived from sensitivity + the interviewer's own feedback (past sessions and live taps).</summary>
public sealed class SessionTuning
{
    public Sensitivity Sensitivity { get; set; } = Sensitivity.Calm;
    public int ThresholdDelta { get; set; }       // +1 = fewer prompts
    public double GapFactor { get; set; } = 1.0;
    public bool ExploreBoost { get; set; }
    public bool ThreadBoost { get; set; }
    public List<string> Hints { get; set; } = new();
    public List<string> Why { get; set; } = new();  // human-readable explanation of adjustments
}

/// <summary>Offline, rule-based adaptive generator for tests/replay. Deliberately simple; NOT representative of model quality.</summary>
public static class MockAdaptive
{
    static readonly HashSet<string> Stop = new(StringComparer.OrdinalIgnoreCase)
    { "about","after","again","because","before","being","could","really","should","there","their","these","those","which","while","would","think","going","things","people","actually","something","started","little","always","maybe","right","where","years","other","pretty","every","still","thing","didn't","doesn't","that's","we're","there's","it's","honestly","basically" };

    public static void Fill(PromptContext ctx, Suggestion s)
    {
        s.Mode = "adaptive";
        var rec = ctx.RecentTranscript; var all = ctx.FullTranscript.Count > 0 ? ctx.FullTranscript : rec;
        var last = rec.LastOrDefault();
        s.ConvPhase = ctx.ElapsedMinutes < 6 ? "A" : ctx.ElapsedMinutes < 14 ? "B" : "C";
        s.GuidanceKind = "listening"; s.Significance = "none"; s.GuidanceText = "";
        if (last == null) return;
        bool Client(TranscriptSegment t) => !t.Speaker.StartsWith("Me");
        var lastClient = rec.LastOrDefault(Client);
        if (lastClient != null) s.CurrentThread = "Mock thread: " + string.Join(' ', lastClient.Text.Split(' ').Take(10)) + "…";
        // novelty: share of content words not seen before
        var prevWords = new HashSet<string>(all.Where(t => t.Seq < (lastClient?.Seq ?? 0)).SelectMany(t => Words(t.Text)));
        var lw = lastClient == null ? new List<string>() : Words(lastClient.Text).ToList();
        var nov = lw.Count == 0 ? 0 : lw.Count(w => !prevWords.Contains(w)) / (double)lw.Count;
        s.Novelty = nov > 0.6 ? "high" : nov > 0.35 ? "medium" : nov > 0.1 ? "low" : "none";

        // tangents -> threads for later
        foreach (var t in rec.Where(Client))
        {
            var m = Regex.Match(t.Text, @"(?:by the way|which reminds me|another thing|on a different note|side note|separately),?\s+(.{8,60}?)(?:[.,;]|$)", RegexOptions.IgnoreCase);
            if (m.Success && !ctx.OpenThreads.Any(o => o.Contains(m.Groups[1].Value[..Math.Min(12, m.Groups[1].Value.Length)], StringComparison.OrdinalIgnoreCase)))
                s.NewThreads.Add(new ThreadNote { Title = Cap6(m.Groups[1].Value), Note = "Mentioned in passing (mock rule).", Evidence = Prompts.Fmt(t.StartSec) });
        }
        // explicit commitments: "I'll send/share ... by <day>" followed by an acceptance
        for (int i = 0; i + 1 < rec.Count; i++)
        {
            var a = rec[i]; var b = rec[i + 1];
            var m = Regex.Match(a.Text, @"\bI(?:'ll| will) (send|share|email|forward)\b[^.?!]*\bby (Monday|Tuesday|Wednesday|Thursday|Friday|Saturday|Sunday|tomorrow|next week)\b[^.?!]*", RegexOptions.IgnoreCase);
            if (m.Success && Regex.IsMatch(b.Text, @"^\s*(yes|yeah|sure|great|perfect|that works|please do|sounds good)\b", RegexOptions.IgnoreCase))
                s.Commitments.Add(new CommitmentNote { Who = a.Speaker, What = m.Value.Trim(), Quote = m.Value.Trim(), Evidence = Prompts.Fmt(a.StartSec) });
        }
        if (last.Speaker.StartsWith("Me") && last.Text.TrimEnd().EndsWith("?")) return;      // just asked: listen
        if (lastClient == null) return;

        // extended story: >= 2 consecutive client turns, >= 70 words, narrative markers
        var tail = new List<TranscriptSegment>();
        for (int i = rec.Count - 1; i >= 0 && Client(rec[i]); i--) tail.Insert(0, rec[i]);
        var tailText = string.Join(' ', tail.Select(x => x.Text));
        bool story = tail.Count >= 2 && tailText.Split(' ').Length >= 70 && Regex.IsMatch(tailText, @"\b(when (I|we)|back in|years ago|I remember|the story|that day|one day|first time)\b", RegexOptions.IgnoreCase);
        if (story && !ctx.StoriesNoted.Any(x => x.Contains(Prompts.Fmt(tail[0].StartSec))))
            s.Stories.Add(new StoryNote { Summary = "Story (mock): " + string.Join(' ', tail[0].Text.Split(' ').Take(14)) + "… [" + Prompts.Fmt(tail[0].StartSec) + "]", Evidence = Prompts.Fmt(tail[0].StartSec) });

        var lt = lastClient.Text;
        // clarification: past vs present process ambiguity
        if (Regex.IsMatch(lt, @"\b(used to|earlier|before)\b.*\b(now|these days|currently)\b|\b(now|these days)\b.*\b(used to|earlier)\b", RegexOptions.IgnoreCase))
        { s.GuidanceKind = "clarification"; s.Significance = "high"; s.GuidanceText = "Clarify: is that how it works now, or how it used to work?"; return; }
        if (story) s.NextDecision = "whether to stay with the story or move on";
        if (Regex.IsMatch(lt, @"\bfeel(s)? like\b", RegexOptions.IgnoreCase) && tail.Count >= 1)
        { s.GuidanceKind = "reflection"; s.Significance = "medium"; s.GuidanceText = "Reflect back what they want it to feel like, in their words."; return; }
        if (story) { s.GuidanceKind = "let_continue"; s.Significance = "medium"; s.GuidanceText = "Interesting story. Let them continue."; return; }
        // connection: a distinctive word from >= 90 s ago, not used in between
        foreach (var w in lw.Where(w => w.Length >= 6).Distinct())
        {
            var earlier = all.FirstOrDefault(t => Client(t) && t.Seq < lastClient.Seq && lastClient.StartSec - t.StartSec >= 90 && Words(t.Text).Contains(w));
            if (earlier == null) continue;
            if (all.Any(t => t.Seq > earlier.Seq && t.Seq < lastClient.Seq && Words(t.Text).Contains(w))) continue;
            s.GuidanceKind = "connection"; s.Significance = "medium";
            s.GuidanceText = $"Connection: \"{w}\" also came up at {Prompts.Fmt(earlier.StartSec)}."; return;
        }
        if (Regex.IsMatch(lt, @"\b(budget|price|cost|quote|proposal|lakh|rupees|invoice)\b", RegexOptions.IgnoreCase))
        { s.GuidanceKind = s.ConvPhase == "C" ? "objective_question" : "follow_up"; s.Significance = "low"; s.GuidanceText = s.ConvPhase == "C" ? s.PrimaryQuestion : "Possible follow-up: what would make this worth it for you?"; return; }
        if (s.Novelty == "high" && tail.Count == 1 && lt.Split(' ').Length > 25)
        { s.GuidanceKind = "follow_up"; s.Significance = "low"; s.GuidanceText = "Possible follow-up: can you say a bit more about that?"; }
    }

    static IEnumerable<string> Words(string t) => Regex.Matches(t.ToLowerInvariant(), @"[a-z][a-z']{4,}").Select(m => m.Value).Where(w => !Stop.Contains(w));
    static string Cap6(string t) => string.Join(' ', t.Trim().Split(' ').Take(6));
}
