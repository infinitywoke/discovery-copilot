using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DiscoveryCopilot.Ai;
using DiscoveryCopilot.Audio;
using DiscoveryCopilot.Session;
using DiscoveryCopilot.Web;
using NAudio.Wave;

namespace DiscoveryCopilot.Tools;

/// <summary>Offline checks of the logic that can be verified without hardware or paid API calls.</summary>
public static class SelfTest
{
    static int _pass, _fail;
    static void Check(string name, bool ok, string detail = "")
    {
        if (ok) _pass++; else _fail++;
        Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}{(detail.Length > 0 ? "  (" + detail + ")" : "")}");
    }

    public static async Task<int> RunAsync(AppConfig cfg)
    {
        Console.WriteLine("=== Discovery Copilot self-test (offline, no paid calls) ===");
        // 1. Resampler
        foreach (var inRate in new[] { 48000, 44100, 16000, 8000 })
        {
            var rs = new StreamingResampler(inRate, 24000);
            var rnd = new Random(1); int total = 0; long produced = 0; int zc = 0; float prev = 0;
            while (total < inRate * 2)
            {
                int n = Math.Min(rnd.Next(100, 1200), inRate * 2 - total);
                var chunk = new float[n];
                for (int i = 0; i < n; i++) chunk[i] = (float)Math.Sin(2 * Math.PI * 1000 * (total + i) / inRate);
                total += n;
                var o = rs.Process(chunk); produced += o.Length;
                foreach (var v in o) { if ((prev < 0) != (v < 0)) zc++; prev = v; }
            }
            Check($"resampler {inRate}->24000 length", Math.Abs(produced - 48000) <= 3, $"got {produced}, expected 48000");
            Check($"resampler {inRate}->24000 preserves 1 kHz tone", Math.Abs(zc - 4000) <= 10, $"zero crossings {zc}, expected ~4000");
        }
        // 2. Format conversion
        var pcm = PcmUtil.FloatToPcm16([0.5f, -0.5f, 0f, 1f]);
        var back = PcmUtil.BytesToFloat(pcm, pcm.Length, 16, false);
        Check("PCM16 round trip", Math.Abs(back[0] - 0.5f) < 0.001 && Math.Abs(back[1] + 0.5f) < 0.001 && back[3] > 0.999f);
        var mono = PcmUtil.Downmix([1f, 0f, 0.5f, 0.5f], 2);
        Check("stereo downmix", mono.Length == 2 && Math.Abs(mono[0] - 0.5f) < 1e-6 && Math.Abs(mono[1] - 0.5f) < 1e-6);

        // 3. VAD
        {
            var vad = new VadSegmenter(-45, 700, 15);
            int sent = 0; var commits = new List<SpeechSegment>();
            vad.SendAudio += b => sent += b.Length / 2; vad.Commit += commits.Add;
            void Run(double sec, float micAmp, float remAmp)
            {
                int frames = (int)(sec * 50);
                for (int f = 0; f < frames; f++)
                {
                    var m = new float[480]; var r = new float[480]; var x = new float[480];
                    for (int i = 0; i < 480; i++) { m[i] = micAmp * (float)Math.Sin(i * 0.1); r[i] = remAmp * (float)Math.Sin(i * 0.13); x[i] = m[i] + r[i]; }
                    vad.Feed(x, m, r);
                }
            }
            Run(1, 0, 0); Run(1.5, 0, 0.2f); Run(1.5, 0, 0); Run(1.0, 0.2f, 0); Run(1.5, 0, 0);
            Check("VAD: two segments committed", commits.Count == 2, $"{commits.Count}");
            Check("VAD: speaker heuristic (client then me)", commits.Count == 2 && commits[0].Speaker == SpeakerEstimate.Client && commits[1].Speaker == SpeakerEstimate.Me,
                string.Join(",", commits.Select(c => c.Speaker)));
            Check("VAD: silence not sent (cost saving)", sent < 24000 * 4.5, $"sent {sent / 24000.0:0.00}s of 6.5s");
            Check("VAD: segment timing", commits.Count > 0 && Math.Abs(commits[0].Start.TotalSeconds - 0.72) < 0.15, $"start {commits.FirstOrDefault()?.Start.TotalSeconds:0.00}s (pre-roll 0.3s)");
        }

        // 4. Recorder with simulated sources (one gappy like WASAPI loopback)
        {
            var dir = Path.Combine(Path.GetTempPath(), "dc_selftest_" + Guid.NewGuid().ToString("N")[..8]);
            var mic = new SyntheticCapture("mic", 48000, 220, 1.0, 1.0, 0);
            var inc = new SyntheticCapture("incoming", 44100, 440, 1.0, 1.0, 1.0, gappy: true);
            using var rec = new Recorder(mic, inc, dir);
            int frames = 0; rec.Frame += (_, _, _) => Interlocked.Increment(ref frames);
            rec.Start(); await Task.Delay(1500); rec.Pause(); await Task.Delay(500); rec.Resume(); await Task.Delay(2000);
            var st = rec.Status(false);
            rec.Stop();
            double Dur(string p) { using var r = new WaveFileReader(p); return r.TotalTime.TotalSeconds; }
            double Rms(string p) { using var r = new AudioFileReader(p); var b = new float[r.WaveFormat.SampleRate * 10]; int n = r.Read(b, 0, b.Length); return PcmUtil.Rms(b.AsSpan(0, n)); }
            var dm = Dur(rec.MicPath); var di = Dur(rec.RemotePath); var dx = Dur(rec.MixedPath);
            Check("recorder: 3 WAV tracks written", File.Exists(rec.MicPath) && File.Exists(rec.RemotePath) && File.Exists(rec.MixedPath));
            Check("recorder: tracks aligned (equal length)", Math.Abs(dm - di) < 0.001 && Math.Abs(dm - dx) < 0.001, $"{dm:0.000}/{di:0.000}/{dx:0.000}s");
            Check("recorder: pause excluded from file", dm > 2.8 && dm < 3.8, $"{dm:0.00}s recorded of ~4.0s wall (0.5s paused)");
            Check("recorder: both tracks contain signal", Rms(rec.MicPath) > 0.01 && Rms(rec.RemotePath) > 0.01);
            Check("recorder: frames emitted", frames > 100, $"{frames}");
            Check("recorder: gappy loopback reported healthy", st.Health is "ok" or "silent / no playback" or "quiet", st.Health);
            try { Directory.Delete(dir, true); } catch { }
        }

        // 5. Rate limiter
        {
            var rl = new RateLimiter(2, TimeSpan.FromMinutes(1)); var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            bool a = rl.TryAcquire(t0), b = rl.TryAcquire(t0.AddSeconds(10)), c = rl.TryAcquire(t0.AddSeconds(20)), d = rl.TryAcquire(t0.AddSeconds(61));
            Check("rate limiter: max 2 auto requests/min", a && b && !c && d);
        }

        // 6. Budget / cost estimator
        {
            var bg = new BudgetGuard(cfg.Pricing, 3.0, 120);
            var c = bg.EstimateTokens("gpt-6-luna", 1000, 0, 200);
            Check("cost: gpt-6-luna 1000 in / 200 out", Math.Abs(c - 0.000225) < 1e-9, $"${c:0.000000} (uncached input at cache-write rate $0.125/M, output $0.50/M)");
            var c2 = bg.EstimateTokens("gpt-6.2-sol", 1000, 500, 200);
            Check("cost: gpt-6.2-sol with cache", Math.Abs(c2 - (500 * 2.5 + 500 * 0.1 + 200 * 10) / 1e6) < 1e-9, $"${c2:0.000000}");
            bg.AddTranscriptionAudio("gpt-live-transcribe", 60);
            Check("cost: transcription 60 s = $0.017", Math.Abs(bg.TranscriptionUsd - 0.017) < 1e-9);
            Check("budget: can spend under cap", bg.CanSpend());
            bg.AddTranscriptionAudio("gpt-live-transcribe", 60 * 180);
            Check("budget: cap stops paid AI", !bg.CanSpend() && bg.StopReason!.Contains("cap"), bg.StopReason ?? "");
            Check("budget: 120 min of continuous transcription fits under default session cap", 120 * 0.017 < new AppConfig().SessionCostCapUsd, $"${120 * 0.017:0.00} < ${new AppConfig().SessionCostCapUsd:0.00}");
            Check("budget: default session cap is $5", Math.Abs(new AppConfig().SessionCostCapUsd - 5.0) < 1e-9);
        }

        // 6b. Session downloads: path safety
        {
            var root = Path.Combine(Path.GetTempPath(), "dc_dl_" + Guid.NewGuid().ToString("N"));
            var sd = Path.Combine(root, "20261127_102250_live");
            Directory.CreateDirectory(Path.Combine(sd, "audio"));
            File.WriteAllText(Path.Combine(sd, "audio", "mixed.wav"), "RIFF");
            File.WriteAllText(Path.Combine(sd, "summary.md"), "# s");
            File.WriteAllText(Path.Combine(root, "secret.txt"), "x");
            File.WriteAllText(Path.Combine(sd, "evil.exe"), "x");
            try
            {
                Check("downloads: valid file resolves", Web.SessionDownloads.ResolveFile(root, "20261127_102250_live", "audio/mixed.wav") != null);
                Check("downloads: ../ traversal rejected", Web.SessionDownloads.ResolveFile(root, "20261127_102250_live", "../secret.txt") == null);
                Check("downloads: ..\\ traversal rejected", Web.SessionDownloads.ResolveFile(root, "20261127_102250_live", "..\\secret.txt") == null);
                Check("downloads: absolute path rejected", Web.SessionDownloads.ResolveFile(root, "20261127_102250_live", Path.Combine(root, "secret.txt")) == null);
                Check("downloads: bad session name rejected", Web.SessionDownloads.ResolveFile(root, "..", "secret.txt") == null && Web.SessionDownloads.ResolveFile(root, "a/../..", "x.md") == null);
                Check("downloads: disallowed extension rejected", Web.SessionDownloads.ResolveFile(root, "20261127_102250_live", "evil.exe") == null);
                var list = Web.SessionDownloads.List(root, null);
                Check("downloads: list shows session, mixed.wav first", list.Count == 1 && list[0].Files[0].Path == "audio/mixed.wav" && list[0].Files.All(f => f.Path != "evil.exe"));
                Check("downloads: active session excluded from list", Web.SessionDownloads.List(root, "20261127_102250_live").Count == 0);
                using (var z = Web.SessionDownloads.BuildZip(root, "20261127_102250_live")!)
                using (var za = new System.IO.Compression.ZipArchive(z))
                    Check("downloads: zip contains session files only", za.Entries.Count == 2 && za.Entries.All(e => e.FullName.StartsWith("20261127_102250_live/")));
                Check("downloads: content types", Web.SessionDownloads.ContentType("a.wav") == "audio/wav" && Web.SessionDownloads.ContentType("a.md").StartsWith("text/markdown"));
            }
            finally { try { Directory.Delete(root, true); } catch { } }
        }

        // 6c. Live session context: register parsing, cache-stable prefix, coverage tracking
        {
            var txt = "# X\n## 5. Discovery coverage register\n| ID | Topic | Priority | Completion criterion |\n|---|---|---|---|\n| A01 | Identity and role | Core | Name stated |\n| B01 | Immediate need | Core | Deliverable stated |\n| F01 | Event branch | Conditional | Event named |\n## 10. Post-interview deliverables\nWrite registers.\n## 11. End check\nQuick check.\n";
            var sc = SessionContext.FromText(txt);
            Check("context: register parsed (3 topics, core flags)", sc.Register.Count == 3 && sc.Register[0].Core && !sc.Register[2].Core, string.Join(",", sc.Register.Select(r => r.Id)));
            Check("context: section 10 extracted", sc.Section(10).Contains("Write registers") && !sc.Section(10).Contains("Quick check"));
            var i1 = Prompts.BuildInstructions(sc, "summary", "objectives"); var i2 = Prompts.BuildInstructions(sc, "summary", "objectives");
            Check("context: static instruction prefix identical across calls (cacheable) and contains context", i1 == i2 && i1.Contains("LIVE SESSION CONTEXT") && i1.Contains("Immediate need"));
            var input = Prompts.BuildInput(new PromptContext { Instructions = i1, ClientSummary = "SECRET-SUMMARY-MARKER", Coverage = new() { new CoverageEntry { Id = "A01", Topic = "Identity", Status = "partial", Answer = "Sam Sample" }, new CoverageEntry { Id = "B01", Topic = "Need" } } });
            Check("context: dynamic input excludes static research, includes coverage", !input.Contains("SECRET-SUMMARY-MARKER") && input.Contains("A01 Identity: partial") && input.Contains("unknown: B01"));
            var sch = Prompts.Schema(sc);
            Check("context: schema strict-compatible with register enums", StrictOk(sch, out var w3) && sch.ToJsonString().Contains("\"B01\"") && sch.ToJsonString().Contains("coverage_updates"), w3);
            var kn = new Knowledge(); kn.InitCoverage(sc.Register);
            var sug = OpenAiQuestionGenerator.ParseSuggestion("{\"should_ask\":true,\"primary_question\":\"q\",\"follow_up_question\":\"\",\"reason\":\"r\",\"topic\":\"other\",\"new_information\":[],\"confirmed_requirements\":[],\"answered_topics\":[],\"outstanding_uncertainty\":[],\"topic_ids\":[\"B01\"],\"coverage_updates\":[{\"topic_id\":\"A01\",\"status\":\"answered\",\"answer\":\"Sam Sample, trainer\",\"evidence\":[\"01:10\"]},{\"topic_id\":\"Z99\",\"status\":\"answered\",\"answer\":\"x\",\"evidence\":[]}],\"unresolved_critical_topics\":[\"B01\"]}");
            kn.Absorb(sug);
            var cs = kn.CoverageSnapshot();
            Check("coverage: update applied, unknown IDs ignored", cs.First(e => e.Id == "A01").Status == "answered" && cs.Count == 3 && kn.CoreCoverage() == (1, 2));
            kn.Absorb(new Suggestion { CoverageUpdates = { new CoverageUpdate { TopicId = "A01", Status = "unknown" } } });
            var kn2 = new Knowledge(); kn2.InitCoverage(SessionContext.FromText("| A01 | Id | Core | x |\n| N01 | Product line | Core when confirmed | y |\n").Register);
            Check("coverage: 'Core when confirmed' only counts once activated", kn2.CoreCoverage() == (0, 1));
            kn2.Absorb(new Suggestion { CoverageUpdates = { new CoverageUpdate { TopicId = "N01", Status = "partial" } } });
            Check("coverage: activated conditional-core topic joins denominator", kn2.CoreCoverage() == (0, 2));
            Check("coverage: never regresses to unknown", kn.CoverageSnapshot().First(e => e.Id == "A01").Status == "answered");
            var real = SessionContext.Load(cfg.Root);
            if (real.Loaded) Check("context: real session context file loads with register + section 10", real.Register.Count >= 20 && real.Text.Contains("## 0.") && real.Section(10).Length > 200, $"{Path.GetFileName(real.FilePath)}: {real.Register.Count} topics, ~{real.Text.Length / 4} tokens");
        }

        // 7. Structured output schema (strict-mode rules) + parsing
        {
            var schema = Prompts.Schema();
            Check("schema: strict-compatible (all props required, no extra props)", StrictOk(schema, out var why), why);
            Check("summary schema: strict-compatible", StrictOk(Prompts.SummarySchema(), out var why2), why2);
            var req = OpenAiQuestionGenerator.BuildRequest("gpt-6-luna", "i", "x", "discovery_suggestion", schema, "low", 2000);
            Check("request: store=false, json_schema strict", req["store"]!.GetValue<bool>() == false && req["text"]!["format"]!["type"]!.GetValue<string>() == "json_schema" && req["text"]!["format"]!["strict"]!.GetValue<bool>());
            var sample = """{"id":"resp_1","status":"completed","output":[{"type":"reasoning","summary":[]},{"type":"message","role":"assistant","content":[{"type":"output_text","text":"{\"should_ask\":true,\"primary_question\":\"Who is the audience?\",\"follow_up_question\":\"\",\"reason\":\"r\",\"topic\":\"audience\",\"new_information\":[{\"statement\":\"Runs a trust\",\"source\":\"client_stated\"}],\"confirmed_requirements\":[\"Monthly newsletter\"],\"answered_topics\":[\"organisation_mandate\"],\"outstanding_uncertainty\":[\"budget\"]}"}]}],"usage":{"input_tokens":1200,"input_tokens_details":{"cached_tokens":1024},"output_tokens":150}}""";
            var res = OpenAiClient.Parse(sample);
            Check("responses: parse output_text + usage", res.InputTokens == 1200 && res.CachedTokens == 1024 && res.OutputTokens == 150 && res.OutputText != null);
            var s = OpenAiQuestionGenerator.ParseSuggestion(res.OutputText!);
            Check("responses: parse suggestion fields", s.ShouldAsk && s.Topic == "audience" && s.NewInformation.Count == 1 && s.ConfirmedRequirements[0] == "Monthly newsletter");
            var k = new Knowledge(); k.Absorb(s); k.Absorb(s);
            Check("knowledge: dedupes requirements", k.Requirements.Count == 1 && k.Statements.Count == 1);
        }

        // 8. Realtime session.update shape (per docs)
        {
            var j = JsonNode.Parse(RealtimeTranscriber.BuildSessionUpdateForTest(cfg))!;
            var input = j["session"]!["audio"]!["input"]!;
            Check("realtime: session.update transcription shape", j["type"]!.GetValue<string>() == "session.update" && j["session"]!["type"]!.GetValue<string>() == "transcription"
                && input["format"]!["rate"]!.GetValue<int>() == 24000 && input["transcription"]!["model"]!.GetValue<string>() == cfg.TranscriptionModel
                && input.AsObject().ContainsKey("turn_detection") && input["turn_detection"] == null && input["transcription"]!["language"] == null);
        }

        // 9. Security helpers
        Check("secrets: key scrubbed from messages", !Secrets.Scrub("bad key sk-proj-abcdefghijklmnop123").Contains("abcdefghijk"));
        Check("network guard: private vs public IPs",
            DashboardServer.IsPrivate(IPAddress.Parse("172.16.5.20")) && DashboardServer.IsPrivate(IPAddress.Parse("10.0.0.5")) && DashboardServer.IsPrivate(IPAddress.Loopback)
            && !DashboardServer.IsPrivate(IPAddress.Parse("8.8.8.8")) && !DashboardServer.IsPrivate(IPAddress.Parse("172.32.0.1")));

        // 10. Mock engine on synthetic data + prompt size
        {
            var file = Path.Combine(cfg.Root, "samples", "synthetic_interview_01.json");
            if (File.Exists(file))
            {
                var items = ReplayLoader.Load(file);
                var segs = items.Select((x, i) => new TranscriptSegment { Seq = i, StartSec = x.StartSec, Speaker = x.Speaker, Text = x.Text }).ToList();
                var gen = new MockQuestionGenerator();
                var sug = await gen.GenerateAsync(new PromptContext { RecentTranscript = segs.Take(5).ToList() }, "mock", CancellationToken.None);
                Check("mock engine: produces a question on synthetic data", sug.ShouldAsk && sug.PrimaryQuestion.Length > 0, sug.PrimaryQuestion);
                var hold = await gen.GenerateAsync(new PromptContext { RecentTranscript = segs.Take(4).ToList() }, "mock", CancellationToken.None);
                Check("mock engine: holds back while my question is unanswered", !hold.ShouldAsk, hold.Reason);
                var big = new PromptContext { ClientSummary = new string('x', 50000), Objectives = "o", RecentTranscript = segs };
                var input = Prompts.BuildInput(big);
                Check("prompt: manual trigger is marked MANUAL", Prompts.BuildInput(new PromptContext { Trigger = "manual" }).Contains("MANUAL") && !Prompts.BuildInput(new PromptContext()).Contains("MANUAL"));
                Check("prompt: instructions demand a standby question + forced question on manual", Prompts.Instructions.Contains("ALWAYS fill primary_question") && Prompts.Instructions.Contains("MANUAL"));
                Check("prompt: research summary capped (not resent in full)", input.Length < 6000 + 5000 + segs.Sum(s => s.Text.Length) , $"{input.Length} chars");
            }
            else Check("synthetic data present", false, file);
        }

        await ConversationChecks(cfg);

        Console.WriteLine($"\n{_pass} passed, {_fail} failed");
        return _fail == 0 ? 0 : 1;
    }

    sealed class FlakyGen : IQuestionGenerator
    {
        readonly MockQuestionGenerator _m = new(); int _n;
        public string Name => "flaky-test"; public bool IsPaid => false;
        public Task<Suggestion> GenerateAsync(PromptContext ctx, string model, CancellationToken ct)
            => ++_n == 2 ? throw new HttpRequestException("simulated network drop") : _m.GenerateAsync(ctx, model, ct);
        public Task<string> SummarizeAsync(string a, string b, string m, CancellationToken ct) => _m.SummarizeAsync(a, b, m, ct);
    }

    sealed class ScriptGen : IQuestionGenerator
    {
        public readonly Queue<Suggestion> Q = new(); public int Calls;
        public string Name => "script-test"; public bool IsPaid => false;
        public Task<Suggestion> GenerateAsync(PromptContext ctx, string model, CancellationToken ct)
        { Calls++; return Task.FromResult(Q.Count > 0 ? Q.Dequeue() : new Suggestion { Mode = ctx.Adaptive ? "adaptive" : "classic", GuidanceKind = "listening", Significance = "none", PrimaryQuestion = "Who decides?" }); }
        public Task<string> SummarizeAsync(string a, string b, string m, CancellationToken ct) => Task.FromResult("");
    }

    static async Task CueChecks(AppConfig cfg, string tmp)
    {
        Console.WriteLine("--- live-help modes, shadow, mute, cue lifecycle, cues.csv ---");
        Check("modes: names normalise to after_call/quiet/adaptive/classic",
            SessionController.NormMode("after-call") == "after_call" && SessionController.NormMode("Quiet") == "quiet" && SessionController.NormMode("classic") == "classic" && SessionController.NormMode(null) == "adaptive" && SessionController.NormMode("weird") == "adaptive");
        Check("default mode stays adaptive calm, live display", AppConfig.Load() is { } dc && SessionController.NormMode(dc.SuggestionMode) == "adaptive" && dc.PromptDisplay == "live");
        Suggestion Cue(string kind, string sig, string thread, string text, string nd = "") => new() { Mode = "adaptive", GuidanceKind = kind, Significance = sig, ConvPhase = "B", CurrentThread = thread, GuidanceText = text, PrimaryQuestion = "Who decides?", NextDecision = nd };
        double clock = 0; int n = 0;
        (SessionController sc, ScriptGen g) Make(string mode, string display = "live")
        {
            var c = AppConfig.Load(); c.Root = tmp;
            var gen = new ScriptGen();
            var sc = new SessionController(c, new RunOptions { Mode = "eval", SampleContextOnly = true, ModeOverride = mode, SensitivityOverride = "calm", DisplayOverride = display, GeneratorFactory = _ => gen, Clock = () => clock, SessionLabel = "cuetest" + (++n) });
            sc.Start(new Consent { Recording = true, ExternalAi = true });
            return (sc, gen);
        }
        void Say(SessionController sc, double at, string who, string text) { clock = at; sc.AddSegment(new TranscriptSegment { StartSec = at, EndSec = at + 4, Speaker = who, Text = text }); }
        var longTurn = string.Join(" ", Enumerable.Repeat("we bake every morning and pack by noon", 12));

        // after-call only: no live reads at all, account still written
        clock = 0; var (a, ga) = Make("after_call");
        using (a)
        {
            for (int i = 0; i < 6; i++) Say(a, 10 + i * 10, "Client (est.)", longTurn);
            await Task.Delay(100);
            var e = await a.GenerateAsync("manual");
            Check("after-call only: no live reads (auto or tap), recording/transcript continue", ga.Calls == 0 && e != null && e.Contains("After-call") && a.Transcript.Count == 6, $"calls {ga.Calls}");
            await a.StopAndExportAsync();
            Check("after-call only: post-call account + empty cues.csv written", File.Exists(Path.Combine(a.SessionDir!, "conversation_account.md")) && File.ReadAllLines(Path.Combine(a.SessionDir!, "cues.csv")).Length == 1);
        }

        // quiet on-request: no automatic reads; a tap answers
        clock = 0; var (q, gq) = Make("quiet");
        using (q)
        {
            for (int i = 0; i < 6; i++) Say(q, 10 + i * 10, "Client (est.)", longTurn);
            await Task.Delay(100);
            Check("quiet: no automatic reads", gq.Calls == 0, $"calls {gq.Calls}");
            gq.Q.Enqueue(Cue("listening", "none", "Morning bake", ""));
            await q.GenerateAsync("manual");
            Check("quiet: tap gives one cue (falls back to the standby question)", gq.Calls == 1 && q.Suggestions[^1].Display is { Shown: true, Text: "Who decides?" } && q.Suggestions[^1].ModeLabel == "quiet-on-request");
            await q.StopAndExportAsync();
        }

        // adaptive live: lifecycle
        clock = 0; var (l, gl) = Make("adaptive");
        using (l)
        {
            l.SuggestionsPaused = true;
            Say(l, 20, "Client (est.)", "We used to take orders on WhatsApp but now it's a form.");
            gl.Q.Enqueue(Cue("clarification", "high", "Ordering", "Clarify: now or used to?", "whether to probe the order form"));
            await l.GenerateAsync("auto");
            var c1 = l.Suggestions[^1];
            Check("lifecycle: shown event recorded", c1.Display.Shown && c1.Events.Any(e => e.Event == "shown"));
            Check("next_decision carried onto the cue", c1.NextDecision == "whether to probe the order form");
            Check("lifecycle: viewed recorded once, labelled approximate", l.CueEvent(c1.Id, "viewed") && l.CueEvent(c1.Id, "viewed") && c1.Events.Count(e => e.Event == "viewed") == 1 && c1.Events.First(e => e.Event == "viewed").Note.Contains("approximation"));
            Check("lifecycle: unknown event rejected", !l.CueEvent(c1.Id, "liked") && !l.CueEvent(999, "viewed"));
            Say(l, 40, "Client (est.)", "Separately, a hotel asked about gifting boxes.");
            gl.Q.Enqueue(Cue("listening", "none", "Hotel gifting", ""));
            clock = 40; await l.GenerateAsync("auto");
            Check("lifecycle: cue expires when the topic changes", c1.Events.Any(e => e.Event == "expired" && e.Note == "topic changed"));
            Say(l, 200, "Client (est.)", "It's mostly about the hotel now.");
            gl.Q.Enqueue(Cue("follow_up", "high", "Hotel gifting", "Possible follow-up: what would the boxes need?"));
            clock = 200; await l.GenerateAsync("auto");
            var c3 = l.Suggestions[^1];
            gl.Q.Enqueue(Cue("listening", "none", "Hotel gifting", ""));
            clock = 290; await l.GenerateAsync("auto");
            Check("lifecycle: cue expires by time on the same topic", c3.Display.Shown && c3.Events.Any(e => e.Event == "expired" && e.Note.StartsWith("time")));
            gl.Q.Enqueue(Cue("follow_up", "high", "Hotel gifting", "Possible follow-up: how many guests a month?"));
            clock = 400; await l.GenerateAsync("auto");
            var c5 = l.Suggestions[^1];
            Check("lifecycle: one-tap dismiss recorded", l.CueEvent(c5.Id, "dismissed") && c5.Events.Any(e => e.Event == "dismissed") && c5.Status == "dismissed");
            l.SetMuted(true);
            gl.Q.Enqueue(Cue("follow_up", "high", "Pricing", "Possible follow-up: what price point?"));
            clock = 600; await l.GenerateAsync("auto");
            var c6 = l.Suggestions[^1];
            Check("mute: auto cue suppressed but logged as would-have-shown", !c6.Display.Shown && c6.Display.WouldShow && c6.Display.Suppressed == "muted" && c6.Events.Any(e => e.Event == "muted"));
            Check("mute: viewed/dismiss refused for a cue never on screen", !l.CueEvent(c6.Id, "viewed"));
            gl.Q.Enqueue(Cue("listening", "none", "Pricing", ""));
            clock = 700; await l.GenerateAsync("manual");
            Check("mute: an explicit tap still answers", l.Suggestions[^1].Display.Shown);
            l.SetMuted(false);
            gl.Q.Enqueue(Cue("follow_up", "high", "Delivery", "Possible follow-up: who delivers?"));
            clock = 900; await l.GenerateAsync("auto");
            Check("unmute: live cues return", l.Suggestions[^1].Display.Shown && !l.Muted);
            Say(l, 905, "Client (est.)", "=SUM(A1) Our own van, twice a week, \"mostly\", to Mysuru.");
            await l.StopAndExportAsync();
            var csvPath = Path.Combine(l.SessionDir!, "cues.csv");
            var lines = File.Exists(csvPath) ? File.ReadAllLines(csvPath) : [];
            Check("cues.csv: header is exactly the template header", lines.Length > 0 && lines[0].TrimStart('\uFEFF') == "Call ID,Time,Topic,Evidence available at time,Cue ID,Cue text,Mode,Shown/viewed/dismissed,Actual response,Reviewer label,Rationale,Uncertainty,Next decision");
            Check("cues.csv: one row per read, silences included", lines.Length == 1 + l.Suggestions.Count, $"{lines.Length - 1} rows / {l.Suggestions.Count} reads");
            var r1 = ParseCsv(lines.Length > 1 ? lines[1] : "");
            Check("cues.csv: row fields (13) incl. call id, C-id, status, blank reviewer label, next decision",
                r1.Count == 13 && r1[0] == Path.GetFileName(l.SessionDir!) && r1[4] == "C" + c1.Id && r1[7].StartsWith("shown") && r1[7].Contains("viewed (approx") && r1[7].Contains("expired: topic changed") && r1[9] == "" && r1[12] == "whether to probe the order form", string.Join(" | ", r1));
            Check("cues.csv: actual response = next transcript text after the cue", r1.Count == 13 && r1[8].Contains("hotel asked about gifting boxes"));
            var last = ParseCsv(lines[^1]);
            Check("cues.csv: quoting + formula-safe transcript text", last.Count == 13 && !last[8].StartsWith("=") && last[8].Contains("\"mostly\"") && !lines[^1].Contains(",=SUM"), last.Count > 8 ? last[8] : "");
            Check("cues.csv: muted row says so", lines.Any(x => x.Contains("muted: not shown (would have shown)")));
            Check("cue events log written (cue_events.jsonl)", File.Exists(Path.Combine(l.SessionDir!, "cue_events.jsonl")));
        }

        // shadow display: computed + logged, never shown (taps too)
        clock = 0; var (sh, gs) = Make("adaptive", "shadow");
        using (sh)
        {
            sh.SuggestionsPaused = true;
            Say(sh, 20, "Client (est.)", "We used to take orders on WhatsApp but now it's a form.");
            gs.Q.Enqueue(Cue("clarification", "high", "Ordering", "Clarify: now or used to?"));
            await sh.GenerateAsync("auto");
            var s1 = sh.Suggestions[^1];
            gs.Q.Enqueue(Cue("listening", "none", "Ordering", ""));
            clock = 30; await sh.GenerateAsync("manual");
            Check("shadow: nothing shown live (auto or tap), would-show logged", sh.Suggestions.All(x => !x.Display.Shown) && s1.Display is { WouldShow: true, Suppressed: "shadow" } && s1.Events.Any(e => e.Event == "shadow") && sh.ModeLabel.EndsWith("+shadow"));
            await sh.StopAndExportAsync();
            var acct = File.ReadAllText(Path.Combine(sh.SessionDir!, "conversation_account.md"));
            Check("shadow: After view lists the shadow cues against the transcript", acct.Contains("## Shadow cues") && acct.Contains("Clarify: now or used to?") && acct.Contains("shadow: not shown"));
            Check("shadow: cues.csv marks rows as shadow", File.ReadAllText(Path.Combine(sh.SessionDir!, "cues.csv")).Contains("shadow: not shown (would have shown)"));
        }

        // prefs switch mid-session
        clock = 0; var (p, _) = Make("adaptive");
        using (p)
        {
            p.SetPrefs("quiet", null, "shadow");
            Check("prefs: mode + display switch live", p.SuggestionMode == "quiet" && p.Shadow && p.ModeLabel == "quiet-on-request+shadow");
            p.SetPrefs("classic", null, "live");
            Check("prefs: back to classic/live", p.SuggestionMode == "classic" && !p.Shadow && !p.AdaptiveMode);
            await p.StopAndExportAsync();
        }

        // research-pack rules (cheap): acknowledgement != commitment; never speak for the user; reflection kind
        var cs = new ConversationState();
        var tr = new List<TranscriptSegment> { new() { Text = "Okay, sounds good." }, new() { Text = "Yes, that makes sense." }, new() { Text = "We will share the price list on Monday." } };
        cs.Absorb(new Suggestion { Mode = "adaptive", ConvPhase = "B", Commitments = {
            new CommitmentNote { Who = "Client", What = "agreed", Quote = "Okay, sounds good" },
            new CommitmentNote { Who = "Client", What = "agreed", Quote = "Yes, that makes sense" },
            new CommitmentNote { Who = "Client", What = "price list", Quote = "We will share the price list on Monday" } } }, 10, tr);
        Check("acknowledgement is not a commitment (only the action statement kept)", cs.Commitments.Count == 1 && cs.RejectedCommitments.Count == 2);
        Check("rules: never speak on the user's behalf + acknowledgement != consent + already-answered", Adaptive.Rules.Contains("Never speak on his behalf") && Adaptive.Rules.Contains("Acknowledgement is not consent") && Adaptive.Rules.Contains("already answered"));
        var sch = Prompts.Schema(true).ToJsonString();
        Check("schema: reflection kind + next_decision, still strict", sch.Contains("\"reflection\"") && sch.Contains("next_decision") && StrictOk(Prompts.Schema(true), out _));
        var parsed = new Suggestion(); Adaptive.Parse(JsonDocument.Parse("{\"guidance_kind\":\"listening\",\"next_decision\":\"whether to ask about price\"}").RootElement, parsed);
        Check("parse: next_decision read from the model output", parsed.NextDecision == "whether to ask about price");
        var mock = new MockQuestionGenerator();
        var ms = await mock.GenerateAsync(new PromptContext { Adaptive = true, RecentTranscript = { new TranscriptSegment { Speaker = "Client (est.)", Text = "We want the shop to feel like her kitchen." } }, FullTranscript = { new TranscriptSegment { Speaker = "Client (est.)", Text = "We want the shop to feel like her kitchen." } } }, "m", default);
        Check("mock: reflection cue for 'feel like'", ms.GuidanceKind == "reflection", ms.GuidanceKind);
        var st = Adaptive.StateInput(new ConversationState(), new SessionTuning());
        var cs2 = new ConversationState(); cs2.Absorb(new Suggestion { Mode = "adaptive", ConvPhase = "B", CurrentThread = "Origin story" }, 10, new List<TranscriptSegment>()); cs2.Absorb(new Suggestion { Mode = "adaptive", ConvPhase = "B", CurrentThread = "Ordering" }, 80, new List<TranscriptSegment>());
        Check("cross-chunk: earlier thread timeline carried into the next read", Adaptive.StateInput(cs2, new SessionTuning()).Contains("Origin story"));
    }

    static List<string> ParseCsv(string line)
    {
        var r = new List<string>(); var sb = new StringBuilder(); bool q = false;
        for (int i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (q) { if (c == '"') { if (i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; } else q = false; } else sb.Append(c); }
            else if (c == '"') q = true;
            else if (c == ',') { r.Add(sb.ToString()); sb.Clear(); }
            else sb.Append(c);
        }
        r.Add(sb.ToString());
        return r;
    }

    static async Task ConversationChecks(AppConfig cfg)
    {
        Console.WriteLine("--- conversation intelligence (adaptive mode, feedback, account, recovery) ---");
        var sa = Prompts.Schema(true);
        Check("adaptive schema is strict-valid", StrictOk(sa, out var w1), w1);
        Check("adaptive schema has silence (listening) + significance", sa.ToJsonString().Contains("\"listening\"") && sa["properties"]!["significance"] != null);
        Check("account schema is strict-valid", StrictOk(Account.Schema(), out var w2), w2);
        Check("no emotion/motive inference in adaptive + account rules", Adaptive.Rules.Contains("Never infer emotions") && Account.Instructions.Contains("Never infer emotions"));
        Check("classic prompt unchanged when not adaptive", !Prompts.BuildInstructions(SessionContext.FromText(""), "c", "o", false).Contains("ADAPTIVE MODE") && Prompts.BuildInstructions(SessionContext.FromText(""), "c", "o", true).Contains("ADAPTIVE MODE"));

        Suggestion S(string kind, string sig, string phase = "B", string text = "Possible follow-up: what happened next?") => new() { Mode = "adaptive", GuidanceKind = kind, Significance = sig, ConvPhase = phase, GuidanceText = text, PrimaryQuestion = "Who decides?" };
        var calm = new SessionTuning { Sensitivity = Sensitivity.Calm };
        var bal = new SessionTuning { Sensitivity = Sensitivity.Balanced };
        Check("gate calm: high follow-up shown", Adaptive.Decide(S("follow_up", "high"), "auto", calm, 100, null, null).Shown);
        Check("gate calm: medium follow-up silent", !Adaptive.Decide(S("follow_up", "medium"), "auto", calm, 100, null, null).Shown);
        Check("gate balanced: medium follow-up shown", Adaptive.Decide(S("follow_up", "medium"), "auto", bal, 100, null, null).Shown);
        Check("gate calm: medium clarification shown", Adaptive.Decide(S("clarification", "medium"), "auto", calm, 100, null, null).Shown);
        Check("gate: listening is silence", !Adaptive.Decide(S("listening", "high"), "auto", calm, 100, null, null).Shown);
        Check("gate: objective question held in phase A", !Adaptive.Decide(S("objective_question", "high", "A"), "auto", calm, 100, null, null).Shown);
        Check("gate calm: min 90 s between prompts", !Adaptive.Decide(S("follow_up", "high"), "auto", calm, 150, 100, "x").Shown && Adaptive.Decide(S("follow_up", "high"), "auto", calm, 200, 100, "x").Shown);
        Check("gate calm: high clarification can appear inside the 90 s gap", Adaptive.Decide(S("clarification", "high", "B", "Clarify: now or earlier?"), "auto", calm, 150, 100, "x").Shown);
        Check("gate calm: medium clarification still respects the 90 s gap", !Adaptive.Decide(S("clarification", "medium", "B", "Clarify: which one?"), "auto", calm, 150, 100, "x").Shown);
        Check("adaptive rules require a clarification when understanding is blocked", Adaptive.Rules.Contains("you MUST set guidance_kind=\"clarification\"") && Adaptive.Rules.Contains("PRIOR CALL SUMMARY"));
        Check("gate: manual always gives one suggestion", Adaptive.Decide(S("listening", "none", "A", ""), "manual", calm, 100, 99, null) is { Shown: true, Text: "Who decides?" });
        Check("gate: closing gives wrap-up", Adaptive.Decide(S("listening", "none"), "closing", calm, 100, 99, null).Kind == "wrap_up");
        Check("gate: classic shows the standby question", Adaptive.Decide(new Suggestion { PrimaryQuestion = "Q?" }, "auto", calm, 1, null, null).Shown);
        Check("calls: calm needs 2x the words of classic", !Adaptive.ShouldCall(true, Sensitivity.Calm, 30, true, 20) && Adaptive.ShouldCall(false, Sensitivity.Calm, 30, true, 20) && Adaptive.ShouldCall(true, Sensitivity.Calm, 40, true, 20));

        var tmp = Path.Combine(Path.GetTempPath(), "dc_selftest_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmp);
        try
        {
            // feedback -> tuning
            Feedback.Append(tmp, null, new FeedbackEntry { Kind = "too_many", Session = "s1" });
            Feedback.Append(tmp, null, new FeedbackEntry { Kind = "rushed", Session = "s1" });
            var t = Feedback.Derive(tmp, Sensitivity.Calm, "s2");
            Check("feedback: earlier 'too many'/'rushed' -> fewer prompts next session", t.ThresholdDelta == 1 && t.GapFactor > 1 && t.Hints.Count > 0, string.Join("; ", t.Why));
            Check("feedback: stored only in profile/ (not in evidence files)", File.Exists(Feedback.HistoryPath(tmp)) && !Directory.Exists(Path.Combine(tmp, "sessions")));
            var live = new SessionTuning(); Feedback.ApplyLive(live, "too_many");
            Check("feedback: live 'too many' tap calms this session", live.ThresholdDelta == 1 && live.GapFactor > 1);
            Check("feedback: no earlier feedback -> no change", Feedback.Derive(Path.Combine(tmp, "none"), Sensitivity.Calm).ThresholdDelta == 0);

            // conversation state rules
            var cs = new ConversationState();
            var tr = new List<TranscriptSegment> { new() { Text = "I'll send you a short outline of options by Friday." }, new() { Text = "Yes, please do." } };
            var sug = new Suggestion { Mode = "adaptive", ConvPhase = "B", CurrentThread = "Ordering channels", NewThreads = { new ThreadNote { Title = "Hotel gifting boxes" }, new ThreadNote { Title = "hotel gifting boxes enquiry" } },
                Commitments = { new CommitmentNote { Who = "Me", What = "outline", Quote = "I'll send you a short outline of options by Friday" }, new CommitmentNote { Who = "Client", What = "pay deposit", Quote = "we will pay a deposit next week" } } };
            cs.Absorb(sug, 10, tr);
            cs.Absorb(new Suggestion { Mode = "adaptive", ConvPhase = "A" }, 20, tr);
            Check("state: commitment kept only with a verbatim transcript quote", cs.Commitments.Count == 1 && cs.RejectedCommitments.Count == 1);
            Check("state: duplicate threads merged", cs.Threads.Count == 1);
            Check("state: phase never moves backwards", cs.Phase == "B");

            // AI drop mid-session + evidence integrity + offline account
            var c2 = AppConfig.Load(); c2.Root = tmp;
            var opt = new RunOptions { Mode = "eval", SampleContextOnly = true, ModeOverride = "adaptive", GeneratorFactory = _ => new FlakyGen(), Clock = () => 0 };
            double clock = 0; opt.Clock = () => clock;
            using (var sc = new SessionController(c2, opt))
            {
                sc.SuggestionsPaused = true;
                Check("session: starts (eval mode, injected generator)", sc.Start(new Consent { Recording = true, ExternalAi = true }) == null);
                var items = ReplayLoader.Load(Path.Combine(cfg.Root, "samples", "eval_conversation_02.json"));
                int i = 0; string? e2 = null;
                foreach (var it in items)
                {
                    clock = it.StartSec;
                    sc.AddSegment(new TranscriptSegment { StartSec = it.StartSec, EndSec = it.StartSec + 5, Speaker = it.Speaker, Text = it.Text });
                    if (++i % 5 == 0) { var e = await sc.GenerateAsync("auto"); if (i == 10) e2 = e; }
                }
                var origHash = string.Join("|", items.Select(x => x.Text));
                Check("AI drop: failed call reports an error", e2 != null && e2.Contains("simulated"), e2 ?? "");
                Check("AI drop: later calls recover", sc.Suggestions.Count >= 4 && sc.ReasoningStatus == "ok", $"{sc.Suggestions.Count} suggestions, status {sc.ReasoningStatus}");
                Check("AI drop: transcript kept growing (live log complete)", File.ReadAllLines(Path.Combine(sc.SessionDir!, "transcript.live.jsonl")).Length == items.Count);
                Check("feedback: live tap saved per session, separate file", sc.AddFeedback("too_many", "") != "" && File.Exists(Path.Combine(sc.SessionDir!, "feedback.jsonl")));
                await sc.StopAndExportAsync();
                var dir = sc.SessionDir!;
                Check("evidence: transcript text identical after AI + export", string.Join("|", sc.Transcript.Select(x => x.Text)) == origHash);
                var exported = File.ReadAllLines(Path.Combine(dir, "transcript.jsonl")).Select(l => JsonSerializer.Deserialize<TranscriptSegment>(l, SessionController.Json)!.Text);
                Check("evidence: transcript.jsonl matches the original segments", string.Join("|", exported) == origHash);
                var acc = Path.Combine(dir, "conversation_account.md");
                var at = File.Exists(acc) ? File.ReadAllText(acc) : "";
                Check("after: offline account separates evidence / interpretation / commitments", at.Contains("## What was said (evidence)") && at.Contains("## Interpretations and hypotheses (not facts)") && at.Contains("## Commitments genuinely agreed") && at.Contains("## Mirror"));
                Check("after: interpretation saved separately", File.Exists(Path.Combine(dir, "conversation_state.json")));
                Check("after: AI account refuses without paid generator (offline stays)", (await sc.GenerateAiAccountAsync())?.Contains("offline") == true);
            }

            // crash recovery
            var crash = Path.Combine(tmp, "sessions", "20990101_000000_live");
            Directory.CreateDirectory(Path.Combine(crash, "audio"));
            File.WriteAllText(Path.Combine(crash, "consent.json"), "{}");
            var liveLines = "{\"seq\":1,\"startSec\":1,\"speaker\":\"Me (est.)\",\"text\":\"hello\"}\n{\"seq\":2,\"startSec\":4,\"speaker\":\"Client (est.)\",\"text\":\"hi the\n";
            File.WriteAllText(Path.Combine(crash, "transcript.live.jsonl"), liveLines);
            var wav = Path.Combine(crash, "audio", "mixed.wav");
            using (var ww = new WaveFileWriter(wav, new WaveFormat(24000, 16, 1))) ww.Write(new byte[48000], 0, 48000);
            { var bytes = File.ReadAllBytes(wav); var di = System.Text.Encoding.ASCII.GetString(bytes).IndexOf("data"); using var fs = new FileStream(wav, FileMode.Open); fs.Position = 4; fs.Write(new byte[4]); fs.Position = di + 4; fs.Write(new byte[4]); } // crash-like header (sizes zero)
            var other = Path.Combine(tmp, "sessions", "20990101_000001_feasibility"); Directory.CreateDirectory(Path.Combine(other, "audio"));
            Recovery.ForceForTests = true;
            var rec = Recovery.RecoverOne(crash);
            Check("recovery: incomplete session recovered", rec != null && File.Exists(Path.Combine(crash, "RECOVERED.md")) && File.Exists(Path.Combine(crash, "transcript.md")), rec ?? "");
            Check("recovery: live log untouched", File.ReadAllText(Path.Combine(crash, "transcript.live.jsonl")) == liveLines);
            using (var rd = new WaveFileReader(wav)) Check("recovery: WAV header repaired (1 s of audio readable)", rd.Length == 48000, $"{rd.Length} bytes");
            Check("recovery: idempotent, and non-interview folders ignored", Recovery.RecoverOne(crash) == null && Recovery.RecoverOne(other) == null && !File.Exists(Path.Combine(other, "RECOVERED.md")));
            Recovery.ForceForTests = false;
            // prior-call seed (fictional fixture only; never the real transcript)
            var priorRoot = Path.Combine(tmp, "prior_root");
            Directory.CreateDirectory(Path.Combine(priorRoot, "context", "research"));
            File.WriteAllText(Path.Combine(priorRoot, "context", "research", "03_Live_Session_Context_Test.md"),
                "| A01 | Identity and role | Core | name |\n| B01 | Immediate need | Core | first job |\n| D03 | Budget | Core | budget |\n");
            File.WriteAllText(Path.Combine(priorRoot, "context", "prior_call_summary.md"),
                "# Fixture\n\n## Coverage seed (for the copilot)\n| A01 | partial | Name given. | Part 1, 14:36 |\n| B01 | answered | First job is posters. | Part 3, 25:02 |\n| D03 | unknown | — | — |\n\n## Threads for later (seed)\n- School materials | Mentioned, not commissioned. | Part 2, 24:44\n- Online orders | Wanted, not specified. | Part 2, 01:36\n\n## Topics already answered (seed)\nclient_identity_and_role, budget, not_a_real_topic\n");
            var prior = PriorCallSummary.Parse(File.ReadAllText(Path.Combine(priorRoot, "context", "prior_call_summary.md")));
            Check("prior-call: parses coverage (skips unknown) and threads", prior.Coverage.Count == 2 && prior.Coverage.Any(x => x.TopicId == "A01" && x.Status == "partial") && prior.Threads.Count == 2, $"cov={prior.Coverage.Count} threads={prior.Threads.Count}");
            Check("prior-call: answered topics only include known ids", prior.AnsweredTopics.Contains("client_identity_and_role") && prior.AnsweredTopics.Contains("budget") && !prior.AnsweredTopics.Contains("not_a_real_topic"));
            var cPrior = new AppConfig { Root = priorRoot };
            using (var scPrior = new SessionController(cPrior, new RunOptions { Mode = "eval", SampleContextOnly = false, ModeOverride = "adaptive" }))
            {
                var cov = scPrior.Knowledge.CoverageSnapshot();
                Check("prior-call: coverage register seeded", cov.Any(e => e.Id == "A01" && e.Status == "partial" && e.Answer.Contains("Name given")) && cov.Any(e => e.Id == "B01" && e.Status == "answered") && cov.Any(e => e.Id == "D03" && e.Status == "unknown"));
                Check("prior-call: threads for later seeded", scPrior.Conv.Threads.Count == 2 && scPrior.Conv.Threads.Any(x => x.Title == "School materials"));
                Check("prior-call: already-answered memory seeded", scPrior.Knowledge.Snapshot().answered.Contains("client_identity_and_role"));
                var snap = System.Text.Json.JsonSerializer.Serialize(scPrior.Snapshot());
                Check("prior-call: Prepare shows Building on call 1", snap.Contains("Building on call 1") && snap.Contains("\"priorCall\":true"));
                var inst = Prompts.BuildInstructions(scPrior.SessionCtx, "sum", "obj", true, scPrior.PriorCall.Text);
                Check("prior-call: summary is in the cached prefix", inst.Contains("PRIOR CALL SUMMARY") && inst.Contains("Name given") && Prompts.EstimateTokens(scPrior.PriorCall.Text) > 0);
            }
            Check("prior-call: prefix without a summary has no PRIOR CALL block", !Prompts.BuildInstructions(SessionContext.FromText(""), "c", "o", true, "").Contains("# PRIOR CALL SUMMARY"));
            using (var scSample = new SessionController(new AppConfig { Root = priorRoot }, new RunOptions { Mode = "eval", SampleContextOnly = true, ModeOverride = "adaptive" }))
            {
                Check("prior-call: --sample-context does not load the summary", !scSample.PriorCall.Loaded && scSample.Conv.Threads.Count == 0);
                Check("prior-call: sample Prepare is not Building on call 1", !System.Text.Json.JsonSerializer.Serialize(scSample.Snapshot()).Contains("Building on call 1"));
            }

            await CueChecks(cfg, tmp);
        }
        catch (Exception ex) { Check("conversation checks ran without exceptions", false, ex.GetType().Name + ": " + ex.Message); }
        finally { try { Directory.Delete(tmp, true); } catch { } }
    }

    static bool StrictOk(JsonNode node, out string why)
    {
        why = "";
        if (node is JsonObject o)
        {
            if (o["type"]?.GetValue<string>() == "object")
            {
                var props = o["properties"]!.AsObject().Select(p => p.Key).ToHashSet();
                var req = o["required"]!.AsArray().Select(x => x!.GetValue<string>()).ToHashSet();
                if (!props.SetEquals(req)) { why = "required != properties: " + string.Join(",", props.Except(req)); return false; }
                if (o["additionalProperties"]?.GetValue<bool>() != false) { why = "additionalProperties must be false"; return false; }
            }
            foreach (var kv in o) if (kv.Value != null && !StrictOk(kv.Value, out why)) return false;
        }
        else if (node is JsonArray a) foreach (var x in a) if (x != null && !StrictOk(x, out why)) return false;
        return true;
    }
}
