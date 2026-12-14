using System.Runtime.InteropServices;
using DiscoveryCopilot.Web;
#if WINDOWS_AUDIO
using NAudio.CoreAudioApi;
using DiscoveryCopilot.Audio;
#endif

namespace DiscoveryCopilot.Tools;

public static class Probe
{
    public static int Run(AppConfig cfg)
    {
        Console.WriteLine("=== Discovery Copilot environment probe ===");
        Console.WriteLine($"OS          : {RuntimeInformation.OSDescription} (build {Environment.OSVersion.Version.Build}) {RuntimeInformation.OSArchitecture}");
        Console.WriteLine($".NET runtime: {RuntimeInformation.FrameworkDescription}");
        Console.WriteLine($"Project root: {cfg.Root}");
        var (key, src) = Secrets.GetApiKey();
        Console.WriteLine($"API key     : {(key == null ? "NOT FOUND (set OPENAI_API_KEY or run store-key)" : $"present (source: {src}; value not shown)")}");
        Console.WriteLine($"LAN IPv4    : {string.Join(", ", DashboardServer.LanAddresses().Select(a => a.ToString())) switch { "" => "(none - connect Wi-Fi)", var s => s }}");
#if WINDOWS_AUDIO
        Console.WriteLine($"Process loopback (per-app capture): {(WindowsAudio.ProcessLoopbackLikelySupported ? "likely supported" : "NOT supported - will use device loopback")}");
        using var en = new MMDeviceEnumerator();
        void Dump(DataFlow flow)
        {
            string Def(Role r) { try { return en.GetDefaultAudioEndpoint(flow, r).ID; } catch { return ""; } }
            var dCon = Def(Role.Console); var dCom = Def(Role.Communications);
            Console.WriteLine();
            Console.WriteLine(flow == DataFlow.Capture ? "--- Capture devices (microphones) ---" : "--- Render devices (speakers/earphones) ---");
            foreach (var d in en.EnumerateAudioEndPoints(flow, DeviceState.Active))
            {
                var tags = new List<string>(); if (d.ID == dCon) tags.Add("DEFAULT"); if (d.ID == dCom) tags.Add("DEFAULT-COMMS");
                string fmt = ""; try { var mf = d.AudioClient.MixFormat; fmt = $"{mf.SampleRate} Hz {mf.Channels} ch"; } catch { }
                Console.WriteLine($"  {(tags.Count > 0 ? "[" + string.Join(",", tags) + "] " : "")}{d.FriendlyName}  ({fmt})");
                Console.WriteLine($"      id: {d.ID}");
                if (flow == DataFlow.Render)
                {
                    try
                    {
                        var sessions = d.AudioSessionManager.Sessions;
                        for (int i = 0; i < sessions.Count; i++)
                        {
                            var s = sessions[i]; string pname = "?";
                            try { pname = System.Diagnostics.Process.GetProcessById((int)s.GetProcessID).ProcessName; } catch { }
                            if (s.IsSystemSoundsSession) continue;
                            Console.WriteLine($"      session: {pname} (pid {s.GetProcessID}) state={s.State}");
                        }
                    }
                    catch { }
                }
            }
        }
        try { Dump(DataFlow.Capture); Dump(DataFlow.Render); } catch (Exception ex) { Console.WriteLine("Device enumeration failed: " + ex.Message); }
        Console.WriteLine();
        Console.WriteLine("--- WhatsApp ---");
        var procs = WindowsAudio.FindTargetProcesses(cfg.Audio.TargetProcessNames);
        if (procs.Count == 0) Console.WriteLine("  No WhatsApp process running (start WhatsApp Desktop before `feasibility`/`run`).");
        foreach (var p in procs) { string path = ""; try { path = p.MainModule?.FileName ?? ""; } catch { } Console.WriteLine($"  {p.ProcessName} pid {p.Id} {path}"); }
        var root = WindowsAudio.PickRootProcess(procs);
        if (root != null) Console.WriteLine($"  Process-loopback target would be: {root.ProcessName} pid {root.Id} (+ child processes)");
        var pkgs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages");
        if (Directory.Exists(pkgs))
            foreach (var d in Directory.GetDirectories(pkgs, "*WhatsApp*")) Console.WriteLine($"  Store package data: {Path.GetFileName(d)}");
        Console.WriteLine();
        Console.WriteLine("--- Earbuds / setup check ---");
        try
        {
            var caps = en.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active).Select(d => d.FriendlyName).ToList();
            var rens = en.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active).Select(d => d.FriendlyName).ToList();
            string? Find(List<string> l, params string[] keys) => l.FirstOrDefault(n => keys.All(k => n.Contains(k, StringComparison.OrdinalIgnoreCase)));
            var budsMic = Find(caps, "Hands-Free") ?? Find(caps, "Headset");
            var budsHfpOut = Find(rens, "Hands-Free") ?? Find(rens, "Headset");
            var budsA2dp = Find(rens, "Headphones");
            var laptopMic = Find(caps, "Realtek") ?? Find(caps, "Microphone Array");
            Console.WriteLine($"  Setup A (buds mic HFP + buds output): mic={budsMic ?? "NOT FOUND"}, output={budsHfpOut ?? "NOT FOUND"}  -> {(budsMic != null && budsHfpOut != null ? "available" : "not available")}");
            Console.WriteLine("      Quality: Bluetooth Hands-Free = speech-band audio both ways (8/16 kHz). Fine for transcription; lower fidelity recording.");
            Console.WriteLine("      Test: DiscoveryCopilot feasibility --setup a");
            Console.WriteLine($"  Setup B (laptop mic + buds A2DP Headphones): mic={laptopMic ?? "NOT FOUND"}, output={budsA2dp ?? "NOT FOUND"}  -> {(laptopMic != null && budsA2dp != null ? "available" : "not available")}");
            Console.WriteLine("      Requires WhatsApp Settings > Calls: Microphone = laptop mic, Speaker = Headphones (OnePlus Buds 3); if anything opens the buds mic, Windows flips to Hands-Free and A2DP goes silent.");
            Console.WriteLine("      Test: DiscoveryCopilot feasibility --setup b      Compare both: feasibility --setup both");
            Console.WriteLine("  Incoming audio uses WhatsApp process loopback (independent of output device). If that is unavailable, device loopback FOLLOWS the endpoint WhatsApp is actively using (handles the HFP/A2DP switch).");
        }
        catch (Exception ex) { Console.WriteLine("  setup check failed: " + ex.Message); }
        Console.WriteLine();
        Console.WriteLine("Tip: during a WhatsApp call, the render 'session' list above shows which output device WhatsApp is using.");
#else
        Console.WriteLine("Audio device probing is only available in the Windows build.");
#endif
        return 0;
    }
}
