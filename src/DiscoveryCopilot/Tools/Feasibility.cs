using System.Text;
using DiscoveryCopilot.Audio;
#if WINDOWS_AUDIO
using NAudio.CoreAudioApi;
#endif

namespace DiscoveryCopilot.Tools;

/// <summary>
/// Milestone A: record mic + incoming (WhatsApp) audio to separate local tracks for N seconds and report per-track levels.
/// Passing this test still requires a HUMAN to listen to audio/mixed.wav and confirm both voices are present and clear.
/// </summary>
public static class Feasibility
{
    public sealed record Result(string Label, string Mic, string Incoming, double MicActivePct, double IncActivePct, double MicPeakDb, double IncPeakDb, string? Error, string Dir)
    {
        public bool MicOk => Error == null && MicActivePct > 5;
        public bool IncOk => Error == null && IncActivePct > 5;
    }

    /// <summary>Applies a named setup preset. a = buds (HFP) mic + buds output; b = laptop mic (Realtek) + buds Headphones (A2DP).</summary>
    public static string ApplySetup(AudioConfig a, string setup)
    {
        switch (setup.ToLowerInvariant())
        {
            case "a":
                a.MicDevice = string.IsNullOrWhiteSpace(a.MicDevice) ? "Hands-Free" : a.MicDevice;
                return "Setup A: earbuds mic (Bluetooth Hands-Free/HFP) + earbuds output. Expect narrowband/wideband speech quality on BOTH directions.";
            case "b":
                a.MicDevice = string.IsNullOrWhiteSpace(a.MicDevice) ? "Realtek" : a.MicDevice;
                return "Setup B: laptop mic (Realtek array) + earbuds 'Headphones' (A2DP stereo). Set WhatsApp > Settings > Calls: Microphone = laptop mic, Speaker = Headphones (OnePlus Buds 3), otherwise Windows switches the buds to Hands-Free.";
            default: return "Custom setup (config / --mic / --render).";
        }
    }

    public static int RunCompare(AppConfig cfg, int seconds, string[] setups, bool synthetic)
    {
        var results = new List<Result>();
        foreach (var su in setups)
        {
            var c = AppConfig.Load(); c.Audio.MicDevice = cfg.Audio.MicDevice; c.Audio.RenderDevice = cfg.Audio.RenderDevice; c.Audio.LoopbackMode = cfg.Audio.LoopbackMode;
            if (setups.Length > 1) c.Audio.MicDevice = ""; // presets pick their own mic when comparing
            var desc = ApplySetup(c.Audio, su);
            Console.WriteLine($"\n######## {desc}");
            if (results.Count > 0) { Console.WriteLine("Switch WhatsApp's mic/speaker for this setup if needed. Starting in 10 s..."); Thread.Sleep(10000); }
            results.Add(RunOne(c, seconds, synthetic, "setup " + su.ToUpperInvariant()));
        }
        if (results.Count > 1)
        {
            var sb = new StringBuilder("# Setup comparison\n\n| Setup | Mic | Incoming | Mic signal | Incoming signal |\n|---|---|---|---|---|\n");
            foreach (var r in results) sb.AppendLine($"| {r.Label} | {r.Mic} | {r.Incoming} | {(r.MicOk ? "YES" : "no")} ({r.MicActivePct:0}%, peak {r.MicPeakDb:0} dB) | {(r.IncOk ? "YES" : "no")} ({r.IncActivePct:0}%, peak {r.IncPeakDb:0} dB) |");
            sb.AppendLine("\nSignal = automatic level check only. Listen to each setup's audio/mixed.wav to decide which actually works.");
            var path = Path.Combine(cfg.Root, "sessions", $"feasibility_compare_{DateTime.Now:yyyyMMdd_HHmmss}.md");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, sb.ToString());
            Console.WriteLine("\n" + sb + "\nSaved: " + path);
        }
        return results.All(r => r.Error == null) ? 0 : 1;
    }

    public static Result RunOne(AppConfig cfg, int seconds, bool synthetic, string label)
    {
        ICaptureSource mic, inc; string note;
        if (synthetic)
        {
            mic = new SyntheticCapture("mic", 48000, 220, 2, 3, 0);
            inc = new SyntheticCapture("incoming", 44100, 440, 1.5, 3.5, 2.5, gappy: true);
            note = "SIMULATED sources - this does NOT verify real audio capture";
        }
        else
        {
#if WINDOWS_AUDIO
            try { mic = NAudioCaptureSource.Microphone(cfg.Audio); }
            catch (Exception ex) { Console.WriteLine("Cannot open microphone: " + ex.Message); return new Result(label, "-", "-", 0, 0, -120, -120, ex.Message, ""); }
            inc = WindowsAudio.CreateIncoming(cfg.Audio, out note);
#else
            Console.WriteLine("Real capture requires the Windows build. Use --synthetic for a simulated dry run.");
            return new Result(label, "-", "-", 0, 0, -120, -120, "not Windows", "");
#endif
        }
        var dir = Path.Combine(cfg.Root, "sessions", $"feasibility_{DateTime.Now:yyyyMMdd_HHmmss}_{label.Replace(' ', '_')}");
        Console.WriteLine($"Milestone A feasibility test - {seconds}s");
        Console.WriteLine("  Mic     : " + mic.Description);
        Console.WriteLine("  Incoming: " + inc.Description);
        Console.WriteLine("  Note    : " + note);
        Console.WriteLine("  (All inputs are resampled to 24 kHz mono PCM16 = the transcription format.)");
        Console.WriteLine("Speak, and have the other participant speak, during the recording.\n");
        Console.WriteLine(" sec | mic dBFS | incoming dBFS | mic health        | incoming health");
        using var rec = new Recorder(mic, inc, Path.Combine(dir, "audio"));
        var micSec = new List<double>(); var incSec = new List<double>();
        double micAcc = 0, incAcc = 0; int n = 0;
        double micPeak = 0, incPeak = 0;
        rec.Frame += (mix, m, r) =>
        {
            lock (micSec)
            {
                foreach (var v in m) micAcc += v * v;
                foreach (var v in r) incAcc += v * v;
                micPeak = Math.Max(micPeak, PcmUtil.Peak(m)); incPeak = Math.Max(incPeak, PcmUtil.Peak(r));
                n += m.Length;
                if (n >= PcmUtil.TargetRate) { micSec.Add(PcmUtil.ToDb(Math.Sqrt(micAcc / n))); incSec.Add(PcmUtil.ToDb(Math.Sqrt(incAcc / n))); micAcc = incAcc = 0; n = 0; }
            }
        };
        rec.Start();
        int printed = 0;
        var end = DateTime.Now.AddSeconds(seconds + 0.4);
        while (DateTime.Now < end)
        {
            Thread.Sleep(250);
            lock (micSec)
                while (printed < micSec.Count)
                {
                    var ms = rec.Status(true); var isx = rec.Status(false);
                    Console.WriteLine($"{printed + 1,4} | {Bar(micSec[printed])} | {Bar(incSec[printed])}      | {ms.Health,-17} | {isx.Health}");
                    printed++;
                }
        }
        var micStatus = rec.Status(true); var incStatus = rec.Status(false);
        rec.Stop();

        const double active = -50;
        double micActive = micSec.Count == 0 ? 0 : micSec.Count(x => x > active) * 100.0 / micSec.Count;
        double incActive = incSec.Count == 0 ? 0 : incSec.Count(x => x > active) * 100.0 / incSec.Count;
        var sb = new StringBuilder();
        sb.AppendLine($"# Feasibility report - {DateTime.Now:yyyy-MM-dd HH:mm}");
        sb.AppendLine($"- Setup: {label}");
        sb.AppendLine($"- Duration: {seconds}s; mode: {(synthetic ? "SIMULATED" : "real hardware")}");
        sb.AppendLine($"- Mic source: {mic.Description}");
        sb.AppendLine($"- Incoming source: {inc.Description}");
        sb.AppendLine($"- Capture note: {note}");
        sb.AppendLine($"- Mic: peak {PcmUtil.ToDb(micPeak):0.0} dBFS, seconds with signal > {active} dBFS: {micActive:0}%  {(micStatus.Error != null ? "ERROR: " + micStatus.Error : "")}");
        sb.AppendLine($"- Incoming: peak {PcmUtil.ToDb(incPeak):0.0} dBFS, seconds with signal > {active} dBFS: {incActive:0}%  {(incStatus.Error != null ? "ERROR: " + incStatus.Error : "")}");
        sb.AppendLine($"- Underruns/overruns: mic {micStatus.Underruns}/{micStatus.Overruns}, incoming {incStatus.Underruns}/{incStatus.Overruns}");
        sb.AppendLine();
        sb.AppendLine($"Automatic signal check: mic {(micActive > 5 ? "SIGNAL DETECTED" : "NO SIGNAL")}, incoming {(incActive > 5 ? "SIGNAL DETECTED" : "NO SIGNAL")}.");
        sb.AppendLine("This is NOT a pass by itself. Listen to audio/mixed.wav (and mic.wav / incoming.wav) and confirm both voices are clear, then record the result in TEST_RESULTS.md.");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "feasibility_report.md"), sb.ToString());
        Console.WriteLine();
        Console.WriteLine(sb.ToString());
        Console.WriteLine("Files: " + Path.Combine(dir, "audio"));
        var err = micStatus.Error ?? incStatus.Error;
        return new Result(label, mic.Description, inc.Description, micActive, incActive, PcmUtil.ToDb(micPeak), PcmUtil.ToDb(incPeak), err, dir);
    }

    static string Bar(double db)
    {
        var v = Math.Max(-90, db);
        int len = (int)Math.Round((v + 90) / 10); // 0..9
        return $"{v,6:0.0} {new string('#', len),-9}";
    }
}
