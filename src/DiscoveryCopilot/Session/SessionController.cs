using System.Text.Json;
using DiscoveryCopilot.Ai;
using DiscoveryCopilot.Audio;

namespace DiscoveryCopilot.Session;

public sealed class Consent
{
    public bool Recording { get; set; }
    public bool ExternalAi { get; set; }
    public string Note { get; set; } = "";
    public DateTime ConfirmedAt { get; set; }
}

public enum Phase { Ready, Recording, Paused, Stopping, Stopped }

public sealed record SourceSet(ICaptureSource Mic, ICaptureSource Incoming, string Note);

public sealed class RunOptions
{
    public string Mode { get; set; } = "live";            // live | synthetic | replay
    public bool MockAi { get; set; }                       // offline rule-based questions + mock transcription
    public Func<SourceSet>? SourceFactory { get; set; }    // null in replay mode
    public string? ReplayFile { get; set; }
    public double ReplaySpeed { get; set; } = 1.0;
    public string SessionLabel { get; set; } = "";
    /// <summary>Tests/evaluation: inject a generator (used only after external-AI consent).</summary>
    public Func<BudgetGuard, IQuestionGenerator>? GeneratorFactory { get; set; }
    /// <summary>Evaluation: simulated session clock in seconds (replaces wall-clock elapsed time).</summary>
    public Func<double>? Clock { get; set; }
    /// <summary>Evaluation/tests: use only the fictional sample context (never the real research files).</summary>
    public bool SampleContextOnly { get; set; }
    public string? ModeOverride { get; set; }
    public string? SensitivityOverride { get; set; }
    public string? DisplayOverride { get; set; }
}

/// <summary>Orchestrates recording, transcription, suggestions, budget and export for one interview session.</summary>
public sealed class SessionController : IDisposable
{
    public static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = false };

    readonly AppConfig _cfg; readonly RunOptions _opt;
    readonly object _g = new();
    readonly SemaphoreSlim _genLock = new(1, 1);
    public BudgetGuard Budget { get; }
    readonly RateLimiter _auto;
    public Knowledge Knowledge { get; } = new();
    public List<TranscriptSegment> Transcript { get; } = new();
    public List<Suggestion> Suggestions { get; } = new();
    public Consent? Consent { get; private set; }
    public Phase Phase { get; private set; } = Phase.Ready;
    public string? SessionDir { get; private set; }
    public string ClientSummary { get; }
    public string Objectives { get; }
    public bool SuggestionsPaused { get; set; }
    public bool UseHighModel { get; set; }
    public string AiStatus { get; private set; } = "off (awaiting consent)";
    public string ReasoningStatus { get; private set; } = "idle";
    public string TranscriptionStatus => _tx?.Status ?? (Consent?.ExternalAi != true ? "off" : _gen == null ? AiStatus : _gen.IsPaid ? "connected (replay: reasoning only)" : "mock (no paid calls)");
    public string CaptureNote { get; private set; } = "";
    public string? LastError { get; private set; }
    public string Mode => _opt.Mode + (_opt.MockAi ? " (mock AI, no paid calls)" : "");
    public DateTime? StartedAt { get; private set; }
    public string? ExportedTo { get; private set; }

    Recorder? _rec; VadSegmenter? _vad; ITranscriber? _tx; IQuestionGenerator? _gen; OpenAiClient? _client;
    string _partial = "";
    int _wordsSinceSuggestion;
    int _seq, _sugId;
    DateTime _lastSuggestionUtc = DateTime.MinValue;
    CancellationTokenSource _cts = new();
    Task? _replayTask;

    public event Action<string, object>? Event;   // (type, payload) -> SSE

    public SessionController(AppConfig cfg, RunOptions opt)
    {
        _cfg = cfg; _opt = opt;
        Budget = new BudgetGuard(cfg.Pricing, cfg.SessionCostCapUsd, cfg.SessionMaxMinutes);
        _auto = new RateLimiter(Math.Max(1, cfg.MaxAutoSuggestionsPerMinute), TimeSpan.FromMinutes(1));
        ClientSummary = ReadContext("client_summary.md", "sample_client_summary.md");
        Objectives = ReadContext("session_objectives.md", "sample_session_objectives.md");
        SessionCtx = opt.SampleContextOnly ? SessionContext.FromText("") : SessionContext.Load(_cfg.Root);
        PriorCall = opt.SampleContextOnly ? PriorCallSummary.Empty : PriorCallSummary.Load(_cfg.Root);
        Prompts.Ctx = SessionCtx;
        Knowledge.InitCoverage(SessionCtx.Register);
        if (PriorCall.Loaded)
        {
            Knowledge.SeedCoverage(PriorCall.Coverage);
            Knowledge.SeedAnsweredTopics(PriorCall.AnsweredTopics);
            Conv.SeedThreads(PriorCall.Threads);
        }
        SuggestionMode = NormMode(opt.ModeOverride ?? cfg.SuggestionMode);
        Shadow = string.Equals(opt.DisplayOverride ?? cfg.PromptDisplay, "shadow", StringComparison.OrdinalIgnoreCase);
        ConfiguredSensitivity = Adaptive.ParseSensitivity(opt.SensitivityOverride ?? cfg.SuggestionSensitivity);
        Tuning = Feedback.Derive(_cfg.Root, ConfiguredSensitivity);
        _instructions = Prompts.BuildInstructions(SessionCtx, ClientSummary, Objectives, AdaptiveMode, PriorCall.Text);
    }

    public SessionContext SessionCtx { get; }
    public PriorCallSummary PriorCall { get; }
    string _instructions;
    /// <summary>after_call | quiet | adaptive | classic. Adaptive (calm) is the default.</summary>
    public string SuggestionMode { get; private set; } = "adaptive";
    /// <summary>Adaptive schema/state (adaptive + quiet); false = classic objective-first (pre-redesign behaviour) or after-call only.</summary>
    public bool AdaptiveMode => SuggestionMode is "adaptive" or "quiet";
    /// <summary>Shadow display: guidance is computed and logged, never shown live.</summary>
    public bool Shadow { get; private set; }
    /// <summary>Mute: live cues suppressed for the rest of the session (until unmuted); reads continue and are logged.</summary>
    public bool Muted { get; private set; }
    public static readonly string[] Modes = ["after_call", "quiet", "adaptive", "classic"];
    public static string NormMode(string? m) => (m ?? "").Trim().ToLowerInvariant().Replace('-', '_') switch
    {
        "classic" or "objective" => "classic", "quiet" or "quiet_on_request" or "on_request" => "quiet",
        "after_call" or "aftercall" or "post_call" or "none" => "after_call", _ => "adaptive"
    };
    public string ModeLabel => SuggestionMode switch
    {
        "adaptive" => "adaptive-" + Adaptive.Name(Tuning.Sensitivity), "quiet" => "quiet-on-request", "after_call" => "after-call-only", _ => "classic"
    } + (Shadow ? "+shadow" : "");
    Suggestion? _activeCue;
    public Sensitivity ConfiguredSensitivity { get; private set; }
    public SessionTuning Tuning { get; private set; }
    public ConversationState Conv { get; } = new();
    double? _lastShownSec; string? _lastShownText;

    public void SetPrefs(string? mode, string? sensitivity, string? display = null)
    {
        lock (_g)
        {
            if (sensitivity != null) { ConfiguredSensitivity = Adaptive.ParseSensitivity(sensitivity); Tuning.Sensitivity = ConfiguredSensitivity; }
            if (mode != null)
            {
                var wasAdaptive = AdaptiveMode;
                SuggestionMode = NormMode(mode);
                if (wasAdaptive != AdaptiveMode) _instructions = Prompts.BuildInstructions(SessionCtx, ClientSummary, Objectives, AdaptiveMode, PriorCall.Text);
            }
            if (display != null) Shadow = display == "shadow";
        }
        Log.Info($"Suggestion prefs: {ModeLabel}");
        if (Shadow || SuggestionMode == "after_call") ExpireActive("display changed");
        Emit("status", Status()); Emit("prefs", Prefs());
    }

    public void SetMuted(bool muted)
    {
        lock (_g) { Muted = muted; }
        if (muted) ExpireActive("muted");
        Log.Info("Live cues " + (muted ? "muted" : "unmuted"));
        Emit("status", Status()); Emit("prefs", Prefs());
    }

    // ---- cue lifecycle ----
    void CueEvt(Suggestion s, string ev, string note = "")
    {
        var e = new CueEvent { AtSec = Math.Round(Elapsed.TotalSeconds, 1), Event = ev, Note = note };
        lock (_g) s.Events.Add(e);
        if (SessionDir != null) { try { File.AppendAllText(Path.Combine(SessionDir, "cue_events.jsonl"), JsonSerializer.Serialize(new { cue = s.Id, e.AtSec, e.Event, e.Note }, Json) + "\n"); } catch { } }
        Emit("cue", new { id = s.Id, @event = ev, note });
    }

    void ExpireActive(string why)
    {
        Suggestion? a; lock (_g) { a = _activeCue; _activeCue = null; }
        if (a != null) CueEvt(a, "expired", why);
    }

    /// <summary>Lifecycle event from the dashboard: viewed (approx.: visible >= 2 s), dismissed, asked.</summary>
    public bool CueEvent(int id, string ev)
    {
        if (ev is not ("viewed" or "dismissed" or "asked")) return false;
        Suggestion? s; lock (_g) s = Suggestions.FirstOrDefault(x => x.Id == id);
        if (s == null) return false;
        if (!s.Display.Shown) return false;   // shadow/muted/silent reads were never on screen
        if (ev == "viewed" && s.Events.Any(e => e.Event == "viewed")) return true;   // once is enough
        if (ev != "viewed") { lock (_g) { s.Status = ev; if (_activeCue == s) _activeCue = null; } Emit("suggestion-status", new { id, status = ev }); }
        CueEvt(s, ev, ev == "viewed" ? "approximation: cue on a visible page for >= 2 s" : "");
        return true;
    }

    public object Prefs() => new
    {
        mode = SuggestionMode, display = Shadow ? "shadow" : "live", muted = Muted, modeLabel = ModeLabel, sensitivity = Adaptive.Name(Tuning.Sensitivity),
        learned = Tuning.Why, thresholdDelta = Tuning.ThresholdDelta, gapFactor = Math.Round(Tuning.GapFactor, 2),
        feedbackKinds = Feedback.Kinds
    };

    public string AddFeedback(string kind, string note)
    {
        if (!Feedback.Kinds.ContainsKey(kind)) return "Unknown feedback kind.";
        var e = new FeedbackEntry { Kind = kind, Note = note.Length > 300 ? note[..300] : note, SessionSec = Math.Round(Elapsed.TotalSeconds), Session = SessionDir == null ? "" : Path.GetFileName(SessionDir) };
        try { Feedback.Append(_cfg.Root, SessionDir, e); } catch (Exception ex) { Log.Warn("Feedback save failed: " + ex.Message); }
        string msg;
        lock (_g) { msg = Phase is Phase.Recording or Phase.Paused ? Feedback.ApplyLive(Tuning, kind) : "Saved for future sessions."; FeedbackLog.Add(e); }
        Emit("prefs", Prefs());
        return msg;
    }
    public List<FeedbackEntry> FeedbackLog { get; } = new();

    public bool SetThread(int id, string status)
    {
        var ok = Conv.SetThreadStatus(id, status);
        if (ok) Emit("conversation", Conv.View());
        return ok;
    }

    string ReadContext(string name, string sample)
    {
        var p = Path.Combine(_cfg.Root, "context", name);
        if (!_opt.SampleContextOnly && File.Exists(p)) return File.ReadAllText(p);
        var s = Path.Combine(_cfg.Root, "samples", "context", sample);
        return File.Exists(s) ? File.ReadAllText(s) : "";
    }

    void Emit(string type, object payload) { try { Event?.Invoke(type, payload); } catch { } }

    // ------------------------------------------------------------------ lifecycle
    public string? Start(Consent consent)
    {
        lock (_g)
        {
            if (Phase != Phase.Ready) return "Session already started.";
            if (!consent.Recording) return "Recording consent from all participants is required to start.";
            consent.ConfirmedAt = DateTime.Now;
            Consent = consent;
            var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            SessionDir = Path.Combine(_cfg.Root, "sessions", $"{stamp}_{_opt.Mode}{(string.IsNullOrWhiteSpace(_opt.SessionLabel) ? "" : "_" + Slug(_opt.SessionLabel))}");
            Directory.CreateDirectory(SessionDir);
            Log.SetFile(Path.Combine(SessionDir, "session.log"));
            File.WriteAllText(Path.Combine(SessionDir, "consent.json"), JsonSerializer.Serialize(consent, new JsonSerializerOptions { WriteIndented = true }));
            Budget.Restart();
            StartedAt = DateTime.Now;
            var sens = Tuning.Sensitivity;
            Tuning = Feedback.Derive(_cfg.Root, sens, Path.GetFileName(SessionDir));
            Log.Info($"Suggestions: {ModeLabel}; learned: {string.Join("; ", Tuning.Why)}");

            // AI wiring (only after consent; nothing leaves the machine before this point)
            if (consent.ExternalAi)
            {
                if (_opt.GeneratorFactory != null) { _gen = _opt.GeneratorFactory(Budget); AiStatus = $"injected ({_gen.Name})"; }
                else if (_opt.MockAi) { _gen = new MockQuestionGenerator(); AiStatus = "mock (offline, no paid calls)"; }
                else
                {
                    var (key, src) = Secrets.GetApiKey();
                    if (key == null) { AiStatus = "no API key - recording-only"; LastError = "OPENAI_API_KEY not found; continuing in recording-only mode."; }
                    else
                    {
                        _client = new OpenAiClient(key, _cfg.MaxHttpRetries);
                        _gen = new OpenAiQuestionGenerator(_client, _cfg, Budget);
                        AiStatus = $"enabled (key from {src})";
                        if (_opt.Mode != "replay")
                        {
                            _tx = new RealtimeTranscriber(_cfg, Budget, key, "Business discovery call between a digital agency owner and a prospective client; names and places may be non-English.", Keywords());
                        }
                    }
                }
                if (_opt.MockAi && _opt.Mode != "replay") _tx = new MockTranscriber();
            }
            else AiStatus = "recording-only (no external AI consent)";

            if (_tx != null)
            {
                _tx.Delta += (id, d) => { _partial += d; if (_partial.Length > 400) _partial = _partial[^400..]; Emit("partial", new { text = _partial }); };
                _tx.Completed += OnTranscriptCompleted;
                _tx.StatusChanged += s => Emit("status", Status());
                _tx.Start();
            }

            if (_opt.Mode == "replay")
            {
                _replayTask = Task.Run(() => RunReplay(_cts.Token));
            }
            else if (_opt.Mode != "eval")
            {
                try
                {
                    if (_opt.SourceFactory == null) throw new InvalidOperationException("No audio source is configured for this run.");
                    var set = _opt.SourceFactory();
                    CaptureNote = set.Note;
                    Log.Info("Incoming-audio capture: " + set.Note);
                    _rec = new Recorder(set.Mic, set.Incoming, Path.Combine(SessionDir, "audio"));
                    _vad = new VadSegmenter(_cfg.Audio.VadThresholdDb, _cfg.Audio.VadHangoverMs, _cfg.Audio.MaxSegmentSeconds);
                    _vad.SendAudio += pcm => _tx?.SendAudio(pcm);
                    _vad.Commit += seg => _tx?.Commit(seg);
                    _rec.Frame += (mix, mic, rem) => _vad.Feed(mix, mic, rem);
                    _rec.Start();
                }
                catch (Exception ex)
                {
                    var m = Secrets.Scrub(ex.Message);
                    LastError = "Could not start the recorders: " + m;
                    Log.Error(LastError);
                    // Session folder and consent are already written so the failure can be diagnosed.
                    return LastError;
                }
            }
            Phase = Phase.Recording;
        }
        Log.Info($"Session started: {SessionDir} | AI: {AiStatus}");
        Emit("status", Status());
        return null;
    }

    static string FirstLine(string s) { var l = s.Split('\n').FirstOrDefault(x => x.Trim().Length > 0 && !x.StartsWith('#')) ?? ""; return l.Length > 300 ? l[..300] : l; }
    static string Slug(string s) => new string(s.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray()).Trim('_');

    IEnumerable<string> Keywords()
    {
        var p = Path.Combine(_cfg.Root, "context", "keywords.txt");
        if (!File.Exists(p)) p = Path.Combine(_cfg.Root, "samples", "context", "sample_keywords.txt");
        return File.Exists(p) ? File.ReadAllLines(p).Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#')) : [];
    }

    public void Pause()
    {
        lock (_g)
        {
            if (Phase != Phase.Recording) return;
            _vad?.Flush();
            _rec?.Pause();
            Phase = Phase.Paused;
        }
        Emit("status", Status());
    }

    public void Resume()
    {
        lock (_g) { if (Phase != Phase.Paused) return; _rec?.Resume(); Phase = Phase.Recording; }
        Emit("status", Status());
    }

    public async Task<string?> StopAndExportAsync()
    {
        lock (_g)
        {
            if (Phase is Phase.Stopped or Phase.Stopping or Phase.Ready) return ExportedTo;
            Phase = Phase.Stopping;
        }
        Emit("status", Status());
        _vad?.Flush();
        await Task.Delay(_tx is RealtimeTranscriber ? 3000 : 100); // give the last committed turn a moment to come back
        _cts.Cancel();
        try { _replayTask?.Wait(2000); } catch { }
        _rec?.Stop();
        _tx?.Stop();
        try { ExportedTo = await Exporter.ExportAsync(this, _gen, CurrentModel); }
        catch (Exception ex) { LastError = "Export error: " + ex.Message; Log.Error(LastError); }
        Phase = Phase.Stopped;
        Emit("status", Status());
        Log.Info("Session exported to " + ExportedTo);
        return ExportedTo;
    }

    public string CurrentModel => UseHighModel ? _cfg.QuestionModelHigh : _cfg.QuestionModel;

    // ------------------------------------------------------------------ transcript
    void OnTranscriptCompleted(string itemId, string text, SpeechSegment? seg)
    {
        _partial = "";
        if (string.IsNullOrWhiteSpace(text)) return;
        var spk = seg?.Speaker switch
        {
            SpeakerEstimate.Me => "Me (est.)", SpeakerEstimate.Client => "Client (est.)", SpeakerEstimate.Both => "Both/unclear (est.)", _ => "Unknown"
        };
        AddSegment(new TranscriptSegment
        {
            ItemId = itemId, Text = text.Trim(), Speaker = spk,
            StartSec = seg?.Start.TotalSeconds ?? Elapsed.TotalSeconds, EndSec = seg?.End.TotalSeconds ?? Elapsed.TotalSeconds
        });
    }

    public void AddSegment(TranscriptSegment t)
    {
        lock (_g)
        {
            t.Seq = ++_seq; t.WallClock = DateTime.Now;
            Transcript.Add(t);
            _wordsSinceSuggestion += t.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        }
        if (SessionDir != null) { try { File.AppendAllText(Path.Combine(SessionDir, "transcript.live.jsonl"), JsonSerializer.Serialize(t, Json) + "\n"); } catch { } }
        Emit("segment", t);
        MaybeAutoSuggest(t);
    }

    void MaybeAutoSuggest(TranscriptSegment last)
    {
        if (SuggestionsPaused || _gen == null || Phase != Phase.Recording) return;
        if (SuggestionMode is "after_call" or "quiet") return;   // no automatic live reads (saves cost); quiet = on request only
        bool clientTurnEnded = !last.Speaker.StartsWith("Me");
        if (!Adaptive.ShouldCall(AdaptiveMode, Tuning.Sensitivity, _wordsSinceSuggestion, clientTurnEnded, _cfg.MinWordsForAutoSuggestion)) return;
        if (!_auto.TryAcquire()) { ReasoningStatus = $"rate-limited (next in {_auto.WaitTime().TotalSeconds:0}s)"; Emit("status", Status()); return; }
        _ = GenerateAsync("auto");
    }

    public async Task<string?> GenerateAsync(string trigger)
    {
        if (_gen == null) return "AI suggestions are off (no external-AI consent or no API key).";
        if (SuggestionMode == "after_call") return "After-call only: no live help in this mode. The account is written after Stop & save.";
        if (Phase is Phase.Stopped or Phase.Stopping) return "Session stopped.";
        if (_gen.IsPaid && !Budget.CanSpend()) { ReasoningStatus = "stopped: " + Budget.StopReason; Emit("status", Status()); return ReasoningStatus; }
        if (_opt.Clock == null && trigger is "manual" or "closing" && (DateTime.UtcNow - _lastSuggestionUtc).TotalSeconds < 5) return "Please wait a few seconds between refreshes.";
        if (!await _genLock.WaitAsync(0)) return "A suggestion is already being generated.";
        try
        {
            _lastSuggestionUtc = DateTime.UtcNow;
            ReasoningStatus = "thinking"; Emit("status", Status());
            var ctx = BuildContext();
            ctx.Trigger = trigger;
            ctx.Instructions = _instructions;
            ctx.Coverage = Knowledge.CoverageSnapshot();
            ctx.Adaptive = AdaptiveMode;
            if (AdaptiveMode)
            {
                ctx.StateBlock = Adaptive.StateInput(Conv, Tuning);
                lock (_g) ctx.FullTranscript = Transcript.ToList();
                ctx.OpenThreads = Conv.Threads.Where(t => t.Status == "open").Select(t => t.Title).ToList();
                ctx.StoriesNoted = Conv.Stories.Select(t => t.Summary).ToList();
            }
            var model = CurrentModel;
            Suggestion s;
            using (var cts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token)) { cts.CancelAfter(TimeSpan.FromSeconds(90)); s = await _gen.GenerateAsync(ctx, model, cts.Token); }
            List<TranscriptSegment> trSnap;
            lock (_g)
            {
                s.Id = ++_sugId; s.Trigger = trigger; s.AtSessionSec = Elapsed.TotalSeconds;
                if (!AdaptiveMode) s.Mode = "classic";
                s.ModeLabel = ModeLabel;
                s.AtSeq = Transcript.Count == 0 ? 0 : Transcript[^1].Seq;
                var d = Adaptive.Decide(s, trigger, Tuning, s.AtSessionSec, _lastShownSec, _lastShownText);
                d.WouldShow = d.Shown;
                if (d.Shown && Shadow) { d.Shown = false; d.Suppressed = "shadow"; }
                else if (d.Shown && Muted && trigger != "manual") {   // an explicit tap is a request, so it still answers while muted
                 d.Shown = false; d.Suppressed = "muted"; }
                // shadow keeps realistic pacing (as if shown); mute does not
                if (d.Shown || d.Suppressed == "shadow") { _lastShownSec = s.AtSessionSec; _lastShownText = d.Text; }
                s.Display = d;
                Suggestions.Add(s);
                _wordsSinceSuggestion = 0;
                trSnap = Transcript.ToList();
            }
            Knowledge.Absorb(s);
            var threadChanged = Conv.Absorb(s, s.AtSessionSec, trSnap);
            // cue lifecycle: a visible cue expires when the topic moves on, after 75 s, or when replaced
            Suggestion? act; lock (_g) act = _activeCue;
            if (act != null)
            {
                if (threadChanged) ExpireActive("topic changed");
                else if (s.AtSessionSec - act.AtSessionSec > 75) ExpireActive("time (75 s)");
                else if (s.Display.Shown) ExpireActive("replaced");
            }
            if (s.Display.Shown) { lock (_g) _activeCue = s; CueEvt(s, "shown"); }
            else if (s.Display.Suppressed.Length > 0) CueEvt(s, s.Display.Suppressed, "would have shown: " + s.Display.Text);
            if (SessionDir != null) { try { File.AppendAllText(Path.Combine(SessionDir, "questions.live.jsonl"), JsonSerializer.Serialize(s, Json) + "\n"); } catch { } }
            ReasoningStatus = "ok"; LastError = null;
            Emit("suggestion", s);
            Emit("knowledge", KnowledgeView());
            Emit("conversation", Conv.View());
            Emit("status", Status());
            return null;
        }
        catch (BudgetExceededException ex) { ReasoningStatus = "stopped: " + ex.Message; Emit("status", Status()); return ReasoningStatus; }
        catch (Exception ex)
        {
            ReasoningStatus = "error (will retry on next turn)"; LastError = Secrets.Scrub(ex.Message);
            Log.Warn("Suggestion failed: " + LastError);
            Emit("status", Status());
            return LastError;
        }
        finally { _genLock.Release(); }
    }

    PromptContext BuildContext()
    {
        var (req, st, answered, gaps) = Knowledge.Snapshot();
        List<TranscriptSegment> recent;
        lock (_g)
        {
            // last ~2500 chars of transcript, at most 14 segments (quiet mode reads rarely: widen to ~6000 chars / 30 segments)
            recent = new();
            int chars = 0, maxSeg = SuggestionMode == "quiet" ? 30 : 14, maxChars = SuggestionMode == "quiet" ? 6000 : 2500;
            for (int i = Transcript.Count - 1; i >= 0 && recent.Count < maxSeg; i--)
            {
                chars += Transcript[i].Text.Length;
                if (chars > maxChars && recent.Count > 0) break;
                recent.Insert(0, Transcript[i]);
            }
        }
        List<string> prev; lock (_g) prev = Suggestions.Where(s => s.PrimaryQuestion.Length > 0).Select(s => s.PrimaryQuestion + (s.Status == "asked" ? " [asked]" : "")).ToList();
        return new PromptContext
        {
            ClientSummary = ClientSummary, Objectives = Objectives, RecentTranscript = recent, PreviousQuestions = prev,
            AnsweredTopics = answered, OpenGaps = gaps, Requirements = req, Statements = st, ElapsedMinutes = Elapsed.TotalMinutes
        };
    }

    public void MarkSuggestion(int id, string status)
    {
        if (status is "asked" or "dismissed" && CueEvent(id, status)) return;
        lock (_g) { var s = Suggestions.FirstOrDefault(x => x.Id == id); if (s != null) s.Status = status; }
        Emit("suggestion-status", new { id, status });
    }

    // ------------------------------------------------------------------ replay
    async Task RunReplay(CancellationToken ct)
    {
        try
        {
            var items = ReplayLoader.Load(_opt.ReplayFile!);
            Log.Info($"Replaying {items.Count} synthetic segments at {_opt.ReplaySpeed}x");
            double prev = 0;
            foreach (var it in items)
            {
                var wait = Math.Max(0, (it.StartSec - prev) / Math.Max(0.1, _opt.ReplaySpeed));
                prev = it.StartSec;
                await Task.Delay(TimeSpan.FromSeconds(wait), ct);
                while (Phase == Phase.Paused) await Task.Delay(200, ct);
                _replayPos = it.StartSec;
                AddSegment(new TranscriptSegment { StartSec = it.StartSec, EndSec = it.StartSec + Math.Max(2, it.Text.Length / 15.0), Speaker = it.Speaker, Text = it.Text, ItemId = "replay" });
            }
            Log.Info("Replay finished.");
            Emit("status", Status());
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { LastError = "Replay error: " + ex.Message; Log.Error(LastError); }
    }

    double _replayPos;   // replay: session time = position in the synthetic conversation (keeps prompts aligned with transcript timestamps)
    public bool ReplayDone => _replayTask?.IsCompleted ?? false;

    // ------------------------------------------------------------------ views
    public TimeSpan Elapsed => _opt.Clock != null ? TimeSpan.FromSeconds(_opt.Clock()) : _opt.Mode == "replay" ? TimeSpan.FromSeconds(_replayPos) : _rec != null ? _rec.Recorded : (StartedAt.HasValue ? DateTime.Now - StartedAt.Value : TimeSpan.Zero);

    public object Status() => new
    {
        phase = Phase.ToString().ToLowerInvariant(),
        mode = Mode,
        recording = Phase == Phase.Recording,
        elapsedSec = Math.Round(Elapsed.TotalSeconds),
        maxMinutes = _cfg.SessionMaxMinutes,
        mic = _rec?.Status(true),
        incoming = _rec?.Status(false),
        captureNote = CaptureNote,
        aiStatus = AiStatus,
        transcription = TranscriptionStatus,
        reasoning = ReasoningStatus,
        suggestionsPaused = SuggestionsPaused,
        model = _gen == null ? "none" : (_gen.IsPaid ? CurrentModel : "mock"),
        highModel = UseHighModel,
        costUsd = Math.Round(Budget.TotalUsd, 4),
        costCapUsd = Budget.CapUsd,
        costTranscriptionUsd = Math.Round(Budget.TranscriptionUsd, 4),
        costReasoningUsd = Math.Round(Budget.ReasoningUsd, 4),
        budgetStop = Budget.StopReason,
        consent = Consent,
        lastError = LastError,
        exportedTo = ExportedTo,
        sessionDir = SessionDir,
        suggestionMode = SuggestionMode, modeLabel = ModeLabel, shadow = Shadow, muted = Muted,
        sensitivity = Adaptive.Name(Tuning.Sensitivity)
    };

    // ------------------------------------------------------------------ after: conversation account
    /// <summary>Cue review list for the After view: every read with its lifecycle status and the next thing said.</summary>
    public object CueView()
    {
        List<Suggestion> sg; List<TranscriptSegment> tr;
        lock (_g) { sg = Suggestions.ToList(); tr = Transcript.ToList(); }
        return sg.Select(x =>
        {
            var nx = tr.FirstOrDefault(t => t.Seq > x.AtSeq);
            return new
            {
                id = x.Id, at = x.AtSessionSec, mode = x.ModeLabel, trigger = x.Trigger, kind = x.Display.Kind.Length > 0 ? x.Display.Kind : x.GuidanceKind,
                text = x.Display.Text.Length > 0 ? x.Display.Text : x.GuidanceText, shown = x.Display.Shown, wouldShow = x.Display.WouldShow, suppressed = x.Display.Suppressed,
                status = CueLog.Status(x), next = nx == null ? "" : $"[{Prompts.Fmt(nx.StartSec)}] {nx.Speaker}: {nx.Text}", nextDecision = x.NextDecision
            };
        }).ToList();
    }

    public object AccountInfo()
    {
        string? P(string f) => SessionDir != null && File.Exists(Path.Combine(SessionDir, f)) ? f : null;
        return new { offline = P("conversation_account.md"), ai = P("conversation_account.ai.md"), estimateUsd = Math.Round(EstimateAccountUsd(), 4), aiAvailable = _gen?.IsPaid == true };
    }

    public double EstimateAccountUsd()
    {
        if (_gen?.IsPaid != true) return 0;
        int chars; lock (_g) chars = Transcript.Sum(t => t.Text.Length + 20);
        chars = Math.Min(chars, 60000) + Account.Instructions.Length + 4000;
        return Budget.EstimateTokens(CurrentModel, chars / 4, 0, 3500);
    }

    /// <summary>On-demand paid account of the conversation (after Stop). Separate file; never overwrites evidence or the offline account.</summary>
    public async Task<string?> GenerateAiAccountAsync()
    {
        if (Phase != Phase.Stopped || SessionDir == null) return "Stop the session first.";
        if (_gen is not OpenAiQuestionGenerator og) return "AI account needs external-AI consent and an API key (the offline account is already saved).";
        if (!Budget.CanSpend(EstimateAccountUsd())) return "Budget stop: " + (Budget.StopReason ?? "session cap reached");
        if (!await _genLock.WaitAsync(0)) return "Busy, try again in a moment.";
        try
        {
            var (json, cost) = await og.AccountAsync(Account.BuildInput(this), CurrentModel, CancellationToken.None);
            List<TranscriptSegment> tr; lock (_g) tr = Transcript.ToList();
            var md = Account.ToMarkdown(json, tr, CurrentModel, cost);
            await File.WriteAllTextAsync(Path.Combine(SessionDir, "conversation_account.ai.json"), json);
            await File.WriteAllTextAsync(Path.Combine(SessionDir, "conversation_account.ai.md"), md);
            Emit("status", Status()); Emit("account", AccountInfo());
            return null;
        }
        catch (Exception ex) { var m = Secrets.Scrub(ex.Message); Log.Warn("AI account failed: " + m); return "AI account failed: " + m; }
        finally { _genLock.Release(); }
    }

    public object KnowledgeView()
    {
        var (req, st, answered, gaps) = Knowledge.Snapshot();
        var (ca, capp) = Knowledge.CoreCoverage();
        return new { requirements = req, statements = st, answeredTopics = answered.Select(Topics.Label), gaps,
                     coverage = Knowledge.CoverageSnapshot(), coreAnswered = ca, coreApplicable = capp,
                     contextFile = SessionCtx.FilePath == null ? null : Path.GetFileName(SessionCtx.FilePath) };
    }

    public object Prep()
    {
        return new
        {
            objectives = Prompts.Cap(Objectives, 1500),
            contextFile = SessionCtx.FilePath == null ? null : Path.GetFileName(SessionCtx.FilePath),
            priorCall = PriorCall.Loaded,
            priorCallLabel = PriorCall.Loaded ? "Building on call 1" : null,
            priorCallTokens = PriorCall.EstimatedTokens
        };
    }

    public object Snapshot()
    {
        lock (_g)
            return new
            {
                status = Status(),
                transcript = Transcript.TakeLast(200).ToList(),
                suggestions = Suggestions.TakeLast(20).ToList(),
                knowledge = KnowledgeView(),
                conversation = Conv.View(),
                prefs = Prefs(),
                feedback = FeedbackLog.ToList(),
                account = AccountInfo(),
                prep = Prep(),
                partial = _partial
            };
    }

    public void Dispose()
    {
        try { _cts.Cancel(); } catch { }
        _rec?.Dispose(); _tx?.Dispose(); _client?.Dispose();
    }
}

public sealed record ReplayItem(double StartSec, string Speaker, string Text);

public static class ReplayLoader
{
    /// <summary>Synthetic conversation JSON: { "segments": [ { "t": 0, "speaker": "Me", "text": "..." } ] }</summary>
    public static List<ReplayItem> Load(string path)
    {
        using var d = JsonDocument.Parse(File.ReadAllText(path));
        var list = new List<ReplayItem>();
        foreach (var s in d.RootElement.GetProperty("segments").EnumerateArray())
            list.Add(new ReplayItem(s.GetProperty("t").GetDouble(), s.GetProperty("speaker").GetString() ?? "Unknown", s.GetProperty("text").GetString() ?? ""));
        return list.OrderBy(x => x.StartSec).ToList();
    }
}
