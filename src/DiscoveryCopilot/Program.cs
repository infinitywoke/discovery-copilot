using DiscoveryCopilot;
using DiscoveryCopilot.Audio;
using DiscoveryCopilot.Session;
using DiscoveryCopilot.Tools;
using DiscoveryCopilot.Web;

Console.OutputEncoding = System.Text.Encoding.UTF8;
var cfg = AppConfig.Load();
string? Opt0(string name) { var i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
// Device overrides (all commands): --mic "Realtek" --render "Headphones" --loopback process|device --setup a|b
if (Opt0("--mic") is { } micSel) cfg.Audio.MicDevice = micSel;
if (Opt0("--render") is { } renSel) cfg.Audio.RenderDevice = renSel;
if (Opt0("--loopback") is { } lbSel) cfg.Audio.LoopbackMode = lbSel.Equals("device", StringComparison.OrdinalIgnoreCase) ? "Device" : "Process";
var setupSel = Opt0("--setup");
if (setupSel is "a" or "b" or "A" or "B") Console.WriteLine(Feasibility.ApplySetup(cfg.Audio, setupSel));
var cmd = args.Length > 0 && !args[0].StartsWith("--") ? args[0].ToLowerInvariant() : "run";
string? Opt(string name) { var i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
bool Flag(string name) => args.Contains(name);

switch (cmd)
{
    case "help": case "-h": case "--help":
        Console.WriteLine("""
Discovery Copilot v0.1

  run                         Live interview: record mic + WhatsApp audio, dashboard, (optional) AI. Default.
  sessions                    Live audio sessions on every output (pid, exe, active, peak) - run DURING a call to see who plays WhatsApp audio.
  probe                       Windows/audio/WhatsApp environment report (devices, sessions, process loopback support).
  feasibility [--seconds N] [--setup a|b|both]
                              Milestone A test: record N s (default 30) of mic + incoming audio, report levels per track.
                              --setup a: buds mic (Hands-Free) + buds output; b: laptop Realtek mic + buds Headphones;
                              both: run A then B and print a comparison. --device-loopback: skip WhatsApp process loopback.
  replay [file] [--speed X] [--ai] [--headless] [--sample-context]
                              Replay a synthetic conversation through the intelligence engine + dashboard.
                              Default is the free offline mock engine; --ai uses the real Responses API (paid, small).
  synthetic [--seconds N]     Pipeline smoke test with SIMULATED audio + mock AI (no paid calls, no hardware).
  config-test [--realtime] [--paid-smoke]
                              Checks the API key is present (never printed) and models are available (free GET /v1/models).
                              --realtime: open + configure a transcription session, send no audio.
                              --paid-smoke: one tiny Responses call (est. < $0.001), capped by DevTestCapUsd.
  summarize-context [--yes]   Draft context/client_summary.draft.md from context/research/* (one small paid call).
  store-key                   Save the API key in Windows Credential Manager (hidden input).
  evaluate [file] [--ai] [--sensitivity calm|balanced|active] [--cap USD] [--mode after_call|quiet|adaptive|classic]
                              Classic vs adaptive suggestions on a FICTIONAL conversation (simulated clock).
                              Free mock by default; --ai = paid, fictional sample context only, cap per mode (default $0.04, max $0.05).
                              --mode runs only that live-help mode (use to rerun adaptive-calm without the other modes).
  selftest                    Offline unit checks (resampler, mixer, VAD, limiter, cost, parsing, auth helpers).

Options: --label NAME (session folder suffix), --port N,
         --mic "<name part>"  --render "<name part>"  --loopback process|device  --setup a|b  (override config for any command)
""");
        return 0;
    case "probe": return Probe.Run(cfg);
    case "sessions":
#if WINDOWS_AUDIO
        return DiscoveryCopilot.Audio.AudioSessions.Print(cfg.Audio.TargetProcessNames);
#else
        Console.WriteLine("Windows only."); return 2;
#endif
    case "feasibility":
    {
        if (Flag("--device-loopback")) cfg.Audio.LoopbackMode = "Device";
        var secs = int.TryParse(Opt("--seconds"), out var fs) ? fs : 30;
        var setups = setupSel?.ToLowerInvariant() == "both" ? new[] { "a", "b" } : new[] { setupSel ?? "custom" };
        return Feasibility.RunCompare(cfg, secs, setups, Flag("--synthetic"));
    }
    case "config-test": return await ConfigTest.RunAsync(cfg, Flag("--realtime"), Flag("--paid-smoke"));
    case "store-key": return Secrets.StoreKeyInteractive();
    case "selftest": return await SelfTest.RunAsync(cfg);
    case "summarize-context": return await SummarizeContext.RunAsync(cfg, Flag("--yes"));
    case "evaluate":
    {
        var f = args.Length > 1 && !args[1].StartsWith("--") ? args[1] : Path.Combine(cfg.Root, "samples", "eval_conversation_02.json");
        var cap = double.TryParse(Opt("--cap"), System.Globalization.CultureInfo.InvariantCulture, out var c) ? Math.Min(c, 0.05) : 0.04;
        return await Evaluate.RunAsync(cfg, f, Flag("--ai"), Opt("--sensitivity") ?? "calm", cap, Opt("--mode"));
    }
}

if (int.TryParse(Opt("--port"), out var port)) cfg.Port = port;
var opt = new RunOptions { SessionLabel = Opt("--label") ?? "" };
switch (cmd)
{
    case "run":
#if WINDOWS_AUDIO
        opt.Mode = "live";
        opt.SourceFactory = () =>
        {
            var mic = NAudioCaptureSource.Microphone(cfg.Audio);
            var inc = WindowsAudio.CreateIncoming(cfg.Audio, out var note);
            return new SourceSet(mic, inc, note);
        };
        break;
#else
        Console.WriteLine("Live audio capture needs the Windows build (net8.0-windows). Use `synthetic` or `replay` on this OS.");
        return 2;
#endif
    case "synthetic":
        opt.Mode = "synthetic"; opt.MockAi = true;
        opt.SourceFactory = () => new SourceSet(
            new SyntheticCapture("mic", 48000, 220, 2.0, 3.0, 0),
            new SyntheticCapture("incoming", 44100, 440, 1.5, 3.5, 2.5, gappy: true),
            "SIMULATED audio sources (synthetic tones) - not a hardware test");
        break;
    case "replay":
        opt.Mode = "replay";
        opt.MockAi = !Flag("--ai");
        opt.ReplayFile = args.Length > 1 && !args[1].StartsWith("--") ? args[1] : Path.Combine(cfg.Root, "samples", "synthetic_interview_01.json");
        opt.SampleContextOnly = Flag("--sample-context");   // fictional sample context only (demos, screenshots)
        opt.ReplaySpeed = double.TryParse(Opt("--speed"), System.Globalization.CultureInfo.InvariantCulture, out var sp) ? sp : 1.0;
        break;
    default:
        Console.WriteLine($"Unknown command '{cmd}'. Try `help`.");
        return 2;
}

using var session = new SessionController(cfg, opt);
Console.WriteLine($"Discovery Copilot v0.1 | mode: {session.Mode} | project root: {cfg.Root}");
Console.WriteLine($"Models: transcription={cfg.TranscriptionModel}, questions={cfg.QuestionModel} (high: {cfg.QuestionModelHigh}) | caps: ${cfg.SessionCostCapUsd:0.00} / {cfg.SessionMaxMinutes} min");
Console.WriteLine(string.IsNullOrWhiteSpace(session.ClientSummary) ? "WARNING: no client context found (context/client_summary.md)." : $"Client context loaded ({session.ClientSummary.Length} chars).");
if (session.PriorCall.Loaded)
{
    var tok = session.PriorCall.EstimatedTokens;
    var model = cfg.QuestionModel;
    var price = cfg.Pricing.PerMillionTokens.TryGetValue(model, out var tp) ? tp : new TokenPrice { Input = 0.10, CachedInput = 0.01, CacheWrite = 0.125, Output = 0.50 };
    double Per(double usdPerM) => tok * usdPerM / 1_000_000.0;
    Console.WriteLine($"Building on call 1: prior-call summary loaded ({session.PriorCall.Text.Length} chars, ~{tok} tokens). Incremental cost per read on {model} (estimate): ${Per(price.Input):0.0000} uncached / ${Per(price.CacheWrite):0.0000} cache-write (first) / ${Per(price.CachedInput):0.0000} cached.");
}

if (Flag("--headless"))
{
    // Non-interactive run for tests: consent given on the command line, run, then export.
    var consent = new Consent { Recording = true, ExternalAi = !Flag("--no-ai"), Note = "headless test run (synthetic data, no real participants)" };
    var err = session.Start(consent);
    if (err != null) { Console.WriteLine(err); return 1; }
    session.Event += (t, p) =>
    {
        if (t == "segment" && p is TranscriptSegment seg) Console.WriteLine($"  [{seg.StartSec,6:0.0}s] {seg.Speaker}: {seg.Text}");
        if (t == "suggestion" && p is Suggestion s) Console.WriteLine($"  >> SUGGESTION #{s.Id} ({s.Trigger}, {s.Topic}, ask={s.ShouldAsk}): {s.PrimaryQuestion} | follow-up: {s.FollowUpQuestion} | ${s.CostUsd:0.0000}");
    };
    var secs = int.TryParse(Opt("--seconds"), out var hs) ? hs : 20;
    var until = DateTime.Now.AddSeconds(secs);
    while (DateTime.Now < until && !(opt.Mode == "replay" && session.ReplayDone)) await Task.Delay(200);
    if (opt.Mode == "replay") await session.GenerateAsync("manual");
    var dir = await session.StopAndExportAsync();
    Console.WriteLine("Exported to: " + dir);
    return 0;
}

foreach (var r in Recovery.RecoverAll(cfg.Root)) Console.WriteLine("Recovered an incomplete earlier session (nothing deleted): " + r);
var server = new DashboardServer(cfg, session);
try { await server.StartAsync(); }
catch (Exception ex) { Console.WriteLine($"Could not start dashboard on port {cfg.Port}: {ex.Message}. Try --port 8766."); return 1; }
server.PrintAccessInfo();
if (OperatingSystem.IsWindows() && !Flag("--no-browser"))
{
    try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(server.Urls[0]) { UseShellExecute = true }); } catch { }
}
Console.WriteLine("Open the dashboard, confirm consent, then press Start. Press Ctrl+C here to stop & export.");

var done = new TaskCompletionSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; done.TrySetResult(); };
AppDomain.CurrentDomain.ProcessExit += (_, _) => { try { session.StopAndExportAsync().Wait(8000); } catch { } };
await done.Task;
Console.WriteLine("Stopping and exporting...");
var outDir = await session.StopAndExportAsync();
if (outDir != null) Console.WriteLine("Session saved to: " + outDir);
await server.StopAsync();
return 0;
