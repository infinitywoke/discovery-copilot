#if WINDOWS_AUDIO
using System.Diagnostics;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace DiscoveryCopilot.Audio;

/// <summary>Wraps NAudio WASAPI capture (microphone) or WASAPI device loopback (everything played on a render device).</summary>
public sealed class NAudioCaptureSource : ICaptureSource
{
    readonly IWaveIn _cap;
    readonly int _channels, _bits, _rate; readonly bool _float;
    public string Name { get; }
    public string Description { get; }
    public event Action<float[], int>? Samples;
    public event Action<string>? Failed;

    NAudioCaptureSource(string name, string desc, IWaveIn cap)
    {
        Name = name; Description = desc; _cap = cap;
        var wf = cap.WaveFormat;
        _channels = wf.Channels; _bits = wf.BitsPerSample; _rate = wf.SampleRate;
        _float = wf.Encoding == WaveFormatEncoding.IeeeFloat ||
                 (wf is WaveFormatExtensible ext && ext.SubFormat == NAudio.Dmo.AudioMediaSubtypes.MEDIASUBTYPE_IEEE_FLOAT);
        cap.DataAvailable += (_, e) =>
        {
            if (e.BytesRecorded <= 0) return;
            try
            {
                var f = PcmUtil.BytesToFloat(e.Buffer, e.BytesRecorded, _bits, _float);
                Samples?.Invoke(PcmUtil.Downmix(f, _channels), _rate);
            }
            catch (Exception ex) { Failed?.Invoke(ex.Message); }
        };
        cap.RecordingStopped += (_, e) => { if (e.Exception != null) Failed?.Invoke(e.Exception.Message); };
    }

    public static NAudioCaptureSource Microphone(AudioConfig a)
    {
        var dev = DeviceFinder.Resolve(DataFlow.Capture, a.MicDevice, a.MicDeviceId, a.MicRole);
        var cap = new WasapiCapture(dev, true, 20);
        if (System.Text.RegularExpressions.Regex.IsMatch(dev.FriendlyName, "Hands-Free|Headset|Buds|AirPods", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            Log.Warn($"Mic is a Bluetooth headset ({dev.FriendlyName}): opening it switches the buds to Hands-Free (narrowband) and the A2DP 'Headphones' output goes silent. Verified setup B uses the laptop mic: set Audio.MicDevice = \"Microphone Array\" in config.local.json.");
        return new NAudioCaptureSource("mic", $"Mic: {dev.FriendlyName} [{cap.WaveFormat.SampleRate} Hz, {cap.WaveFormat.Channels} ch]", cap);
    }

    public static NAudioCaptureSource DeviceLoopback(MMDevice dev)
    {
        var cap = new WasapiLoopbackCapture(dev);
        return new NAudioCaptureSource("incoming", $"Device loopback (ALL apps on this output): {dev.FriendlyName} [{cap.WaveFormat.SampleRate} Hz]", cap);
    }

    public static Role ParseRole(string role) => role?.ToLowerInvariant() switch
    {
        "console" => Role.Console, "multimedia" => Role.Multimedia, _ => Role.Communications
    };

    public void Start() => _cap.StartRecording();
    public void Stop() { try { _cap.StopRecording(); } catch { } }
    public void Dispose() { try { _cap.Dispose(); } catch { } }
}

public static class WindowsAudio
{
    /// <summary>Process loopback (per-application capture) needs Windows 10 build 20348+ per docs; works on Win11 and recent Win10 builds in practice (19041+).</summary>
    public static bool ProcessLoopbackLikelySupported => Environment.OSVersion.Version.Build >= 19041;

    public static List<Process> FindTargetProcesses(IEnumerable<string> names)
    {
        var list = new List<Process>();
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                if (names.Any(n => p.ProcessName.Equals(n, StringComparison.OrdinalIgnoreCase) || p.ProcessName.StartsWith(n, StringComparison.OrdinalIgnoreCase)))
                    list.Add(p);
            }
            catch { }
        }
        return list;
    }

    /// <summary>
    /// Picks the root WhatsApp process (the one whose parent is not another WhatsApp process) so that
    /// INCLUDE_TARGET_PROCESS_TREE also covers child/WebView2 processes.
    /// </summary>
    public static Process? PickRootProcess(List<Process> procs)
    {
        if (procs.Count == 0) return null;
        var ids = procs.Select(p => p.Id).ToHashSet();
        foreach (var p in procs.OrderBy(p => { try { return p.StartTime; } catch { return DateTime.MaxValue; } }))
        {
            var parent = ParentPid(p.Id);
            if (parent == null || !ids.Contains(parent.Value)) return p;
        }
        return procs[0];
    }

    public static int? ParentPid(int pid)
    {
        try
        {
            using var h = Process.GetProcessById(pid);
            var pbi = new PROCESS_BASIC_INFORMATION();
            int status = NtQueryInformationProcess(h.Handle, 0, ref pbi, System.Runtime.InteropServices.Marshal.SizeOf(pbi), out _);
            return status == 0 ? (int)pbi.InheritedFromUniqueProcessId : null;
        }
        catch { return null; }
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct PROCESS_BASIC_INFORMATION { public IntPtr Reserved1; public IntPtr PebBaseAddress; public IntPtr Reserved2_0; public IntPtr Reserved2_1; public IntPtr UniqueProcessId; public IntPtr InheritedFromUniqueProcessId; }
    [System.Runtime.InteropServices.DllImport("ntdll.dll")]
    static extern int NtQueryInformationProcess(IntPtr h, int cls, ref PROCESS_BASIC_INFORMATION pbi, int len, out int retLen);

    /// <summary>
    /// Creates the incoming-audio source per config. Process mode = Hybrid: WhatsApp process loopback AND device loopback
    /// (following the endpoint WhatsApp uses) run together; the device feed is used until process loopback proves it
    /// carries signal. If process loopback stays silent for >5 s while the endpoint has signal, it is dropped (logged).
    /// Reason: real call test 2026-11-27 got pure silence from process loopback on WhatsApp.Root while its session played audio.
    /// </summary>
    public static ICaptureSource CreateIncoming(AudioConfig a, out string note)
    {
        if (a.LoopbackMode.Equals("Process", StringComparison.OrdinalIgnoreCase))
        {
            var (pid, how) = FindAudioPid(a.TargetProcessNames);
            if (pid == null) note = $"No running process matching [{string.Join(", ", a.TargetProcessNames)}] - start WhatsApp Desktop first. Using device loopback.";
            else if (!ProcessLoopbackLikelySupported) note = $"Windows build {Environment.OSVersion.Version.Build} is too old for process loopback. Using device loopback.";
            else
            {
                note = $"Hybrid: process loopback on pid {pid} ({how}) + device loopback fallback; auto-selects whichever carries the call audio.";
                return new HybridIncomingSource(a, pid.Value, how);
            }
        }
        else note = "Device loopback selected in config.";
        var follow = new FollowingLoopbackSource(a);
        note += " " + follow.Description;
        return follow;
    }

    /// <summary>Session-based discovery: the pid owning an ACTIVE render session that belongs to WhatsApp (highest peak wins); else the WhatsApp root process.</summary>
    public static (int? pid, string how) FindAudioPid(string[] names)
    {
        var best = AudioSessions.List().Where(s => s.MatchesTarget(names) && s.Active && s.Pid > 0 && !s.Exe.Equals("audiodg", StringComparison.OrdinalIgnoreCase))
                                       .OrderByDescending(s => s.Peak).FirstOrDefault();
        if (best != null) return (best.Pid, $"{best.Exe} owns an active render session on '{best.Device}'");
        var root = PickRootProcess(FindTargetProcesses(names));
        return root == null ? (null, "") : (root.Id, $"{root.ProcessName} root process (no active audio session yet)");
    }
}

public sealed record AudioSessionInfo(string Device, int Pid, string Exe, int? ParentPid, bool Active, double Peak, double DevicePeak, string Identifier)
{
    public bool MatchesTarget(string[] names) =>
        names.Any(n => Identifier.Contains(n, StringComparison.OrdinalIgnoreCase)) || (Pid > 4 && DeviceFinder.BelongsTo(Pid, names));
}

public static class AudioSessions
{
    public static List<AudioSessionInfo> List()
    {
        var list = new List<AudioSessionInfo>();
        using var en = new MMDeviceEnumerator();
        foreach (var d in en.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            try
            {
                double devPeak = d.AudioMeterInformation.MasterPeakValue;
                var ss = d.AudioSessionManager.Sessions;
                for (int i = 0; i < ss.Count; i++)
                {
                    var s = ss[i];
                    int pid = (int)s.GetProcessID; string exe = "?";
                    try { exe = pid == 0 ? "Idle/system" : System.Diagnostics.Process.GetProcessById(pid).ProcessName; } catch { }
                    list.Add(new AudioSessionInfo(d.FriendlyName, pid, exe, pid > 4 ? WindowsAudio.ParentPid(pid) : null,
                        s.State == NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateActive,
                        s.AudioMeterInformation.MasterPeakValue, devPeak, s.GetSessionIdentifier ?? ""));
                }
            }
            catch { }
        }
        return list;
    }

    /// <summary>`sessions` command: samples live render sessions a few times and prints peaks.</summary>
    public static int Print(string[] names, int samples = 6)
    {
        using (var en = new MMDeviceEnumerator())
        {
            foreach (var r in new[] { Role.Console, Role.Communications })
            {
                try { Console.WriteLine($"Default render  [{r}]: {en.GetDefaultAudioEndpoint(DataFlow.Render, r).FriendlyName}"); } catch { }
                try { Console.WriteLine($"Default capture [{r}]: {en.GetDefaultAudioEndpoint(DataFlow.Capture, r).FriendlyName}"); } catch { }
            }
        }
        var maxPeak = new Dictionary<string, double>();
        List<AudioSessionInfo> last = new();
        for (int k = 0; k < samples; k++)
        {
            last = AudioSessions.List();
            foreach (var s in last) { var key = s.Device + "|" + s.Pid + "|" + s.Identifier; maxPeak[key] = Math.Max(maxPeak.GetValueOrDefault(key), s.Peak); }
            Thread.Sleep(400);
        }
        Console.WriteLine($"\nLive render sessions (max peak over {samples * 0.4:0.0}s):");
        foreach (var g in last.GroupBy(s => s.Device))
        {
            Console.WriteLine($"== {g.Key}  (device peak now {g.First().DevicePeak:0.000})");
            foreach (var s in g)
            {
                var key = s.Device + "|" + s.Pid + "|" + s.Identifier;
                Console.WriteLine($"   pid {s.Pid,-6} {s.Exe,-16} parent {s.ParentPid?.ToString() ?? "-",-6} {(s.Active ? "ACTIVE  " : "inactive")} peak {maxPeak[key]:0.000}{(s.MatchesTarget(names) ? "  <= WhatsApp" : "")}");
            }
        }
        var (pid, how) = WindowsAudio.FindAudioPid(names);
        Console.WriteLine(pid == null ? "\nNo WhatsApp audio process found." : $"\nProcess-loopback target: pid {pid} - {how}");
        return 0;
    }
}

/// <summary>Runs process loopback and following device loopback together and forwards the one that actually carries the call.</summary>
public sealed class HybridIncomingSource : ICaptureSource
{
    readonly ProcessLoopbackCapture _proc;
    readonly FollowingLoopbackSource _dev;
    readonly object _g = new();
    enum Mode { Undecided, Process, Device }
    volatile Mode _mode = Mode.Undecided;
    readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    double _lastProcActive = -10, _devActiveProcSilent, _bothActive;
    bool _procStarted;
    public string Name => "incoming";
    public string Description => _mode switch
    {
        Mode.Process => "WhatsApp process loopback (verified carrying audio) - " + _proc.Description,
        Mode.Device => "Device loopback fallback (process loopback was silent) - " + _dev.Description,
        _ => "Hybrid (deciding; using device loopback until WhatsApp process loopback proves signal) - " + _dev.Description
    };
    public event Action<float[], int>? Samples;
    public event Action<string>? Failed;

    public HybridIncomingSource(AudioConfig a, int pid, string label)
    {
        _proc = new ProcessLoopbackCapture(pid, label);
        _dev = new FollowingLoopbackSource(a);
        _proc.Samples += (s, r) => OnProc(s, r);
        _dev.Samples += (s, r) => OnDev(s, r);
        _proc.Failed += e => { Log.Warn("Process loopback failed: " + e + " -> device loopback"); _mode = Mode.Device; };
        _dev.Failed += e => Failed?.Invoke(e);
    }

    const double ActiveDb = -55, SilentDb = -70;

    void OnProc(float[] s, int rate)
    {
        var db = PcmUtil.ToDb(PcmUtil.Rms(s));
        lock (_g) if (db > SilentDb) _lastProcActive = _clock.Elapsed.TotalSeconds;
        if (_mode == Mode.Process) Samples?.Invoke(s, rate);
    }

    void OnDev(float[] s, int rate)
    {
        var db = PcmUtil.ToDb(PcmUtil.Rms(s));
        double dur = s.Length / (double)rate;
        if (_mode == Mode.Undecided && db > ActiveDb && _procStarted)
        {
            lock (_g)
            {
                bool procRecent = _clock.Elapsed.TotalSeconds - _lastProcActive < 0.3;
                if (procRecent) _bothActive += dur; else _devActiveProcSilent += dur;
                if (_bothActive > 1.0) { _mode = Mode.Process; Log.Info("Incoming audio: WhatsApp process loopback verified - switching to it (WhatsApp-only capture)."); }
                else if (_devActiveProcSilent > 5.0)
                {
                    _mode = Mode.Device;
                    Log.Warn("Incoming audio: process loopback silent for >5 s while the output device had signal - using DEVICE loopback (captures all apps on that output; mute other audio).");
                    try { _proc.Stop(); } catch { }
                }
            }
        }
        if (_mode != Mode.Process) Samples?.Invoke(s, rate);
    }

    public void Start()
    {
        _dev.Start();
        try { _proc.Start(); _procStarted = true; }
        catch (Exception ex) { Log.Warn("Process loopback could not start (" + ex.Message + ") - device loopback only."); _mode = Mode.Device; }
    }

    public void Stop() { try { _proc.Stop(); } catch { } _dev.Stop(); }
    public void Dispose() { Stop(); _proc.Dispose(); _dev.Dispose(); }
}

/// <summary>Finds audio endpoints by name substring / id / default role.</summary>
public static class DeviceFinder
{
    public static MMDevice Resolve(DataFlow flow, string nameSubstring, string id, string role)
    {
        using var en = new MMDeviceEnumerator();
        if (!string.IsNullOrWhiteSpace(id)) return en.GetDevice(id);
        if (!string.IsNullOrWhiteSpace(nameSubstring))
        {
            var match = en.EnumerateAudioEndPoints(flow, DeviceState.Active)
                .Where(d => d.FriendlyName.Contains(nameSubstring, StringComparison.OrdinalIgnoreCase))
                .OrderBy(d => d.FriendlyName.Length).FirstOrDefault();
            if (match != null) return match;
            var names = string.Join(" | ", en.EnumerateAudioEndPoints(flow, DeviceState.Active).Select(d => d.FriendlyName));
            throw new InvalidOperationException($"No active {(flow == DataFlow.Capture ? "microphone" : "output")} matching '{nameSubstring}'. Available: {names}");
        }
        return en.GetDefaultAudioEndpoint(flow, NAudioCaptureSource.ParseRole(role));
    }

    /// <summary>Render endpoint that currently has an ACTIVE audio session belonging to the target process tree (e.g. WhatsApp), if any.</summary>
    public static MMDevice? DeviceWithActiveSession(IEnumerable<string> processNames)
    {
        var names = processNames.ToArray();
        using var en = new MMDeviceEnumerator();
        foreach (var d in en.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            try
            {
                var ss = d.AudioSessionManager.Sessions;
                for (int i = 0; i < ss.Count; i++)
                {
                    var s = ss[i];
                    if (s.State != NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateActive) continue;
                    if (BelongsTo((int)s.GetProcessID, names)) return d;
                }
            }
            catch { }
        }
        return null;
    }

    /// <summary>True if pid or one of its ancestors (up to 6 levels; covers WebView2 children) matches a target name.</summary>
    public static bool BelongsTo(int pid, string[] names)
    {
        for (int depth = 0; depth < 6 && pid > 4; depth++)
        {
            try
            {
                using var p = System.Diagnostics.Process.GetProcessById(pid);
                if (names.Any(n => p.ProcessName.StartsWith(n, StringComparison.OrdinalIgnoreCase))) return true;
            }
            catch { return false; }
            var parent = WindowsAudio.ParentPid(pid);
            if (parent == null || parent == pid) return false;
            pid = parent.Value;
        }
        return false;
    }
}

/// <summary>
/// Device loopback that FOLLOWS the endpoint actually carrying the call. Needed for Bluetooth buds: when their mic is
/// opened Windows switches to the Hands-Free (HFP) endpoint and the A2DP "Headphones" endpoint goes silent.
/// Every 1.5 s it picks: (1) a fixed RenderDevice if configured, else (2) the endpoint with an active WhatsApp session,
/// else (3) the default render endpoint for RenderRole (Communications). On change it re-opens loopback on that endpoint.
/// Captures ALL apps on that endpoint (mute other audio). Process loopback is preferred when available.
/// </summary>
public sealed class FollowingLoopbackSource : ICaptureSource
{
    readonly AudioConfig _a;
    readonly object _g = new();
    NAudioCaptureSource? _cur; string _curId = "";
    Timer? _timer; volatile bool _running;
    public string Name => "incoming";
    public string Description { get; private set; } = "Device loopback (following active output)";
    public event Action<float[], int>? Samples;
    public event Action<string>? Failed;

    public FollowingLoopbackSource(AudioConfig a) { _a = a; }

    int _curSilentChecks;

    static float DevPeak(MMDevice d) { try { return d.AudioMeterInformation.MasterPeakValue; } catch { return 0; } }

    /// <summary>Peak of the loudest ACTIVE target-process (WhatsApp) session on this endpoint; -1 if none.</summary>
    float TargetSessionPeak(MMDevice d)
    {
        float best = -1;
        try
        {
            var ss = d.AudioSessionManager.Sessions;
            for (int i = 0; i < ss.Count; i++)
            {
                var x = ss[i];
                if (x.State != NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateActive) continue;
                if (!DeviceFinder.BelongsTo((int)x.GetProcessID, _a.TargetProcessNames)) continue;
                float pk = 0; try { pk = x.AudioMeterInformation.MasterPeakValue; } catch { }
                best = Math.Max(best, pk);
            }
        }
        catch { }
        return best;
    }

    /// <summary>
    /// Pick the endpoint that is ACTUALLY carrying sound. Live test 2026-11-27 10:22: WhatsApp had active sessions on
    /// several endpoints; the old "first endpoint with an active session" stuck on the silent A2DP "Headphones" endpoint
    /// after the buds switched to Hands-Free, so the incoming track was pure silence. Now: keep the current endpoint while
    /// it has signal; after ~3 s of silence switch to the endpoint whose WhatsApp session (else device meter) is loudest.
    /// </summary>
    MMDevice PickTarget()
    {
        if (!string.IsNullOrWhiteSpace(_a.RenderDevice) || !string.IsNullOrWhiteSpace(_a.RenderDeviceId))
            return DeviceFinder.Resolve(DataFlow.Render, _a.RenderDevice, _a.RenderDeviceId, _a.RenderRole);
        const float Sig = 0.001f; // ~ -60 dBFS
        using var en = new MMDeviceEnumerator();
        var all = en.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active).ToList();
        var cur = all.FirstOrDefault(d => d.ID == _curId);
        if (cur != null)
        {
            if (DevPeak(cur) > Sig) { _curSilentChecks = 0; return cur; }
            if (++_curSilentChecks < 2) return cur;
        }
        var scored = all.Select(d => (d, wa: TargetSessionPeak(d), dev: DevPeak(d))).ToList();
        var loud = scored.Where(x => x.wa > Sig).OrderByDescending(x => x.wa).Select(x => x.d).FirstOrDefault()
                ?? scored.Where(x => x.wa >= 0 && x.dev > Sig).OrderByDescending(x => x.dev).Select(x => x.d).FirstOrDefault()
                ?? (cur == null ? null : scored.Where(x => x.dev > Sig && x.d.ID != cur.ID).OrderByDescending(x => x.dev).Select(x => x.d).FirstOrDefault());
        if (loud != null) return loud;
        if (cur != null) return cur;
        return scored.Where(x => x.wa >= 0).Select(x => x.d).FirstOrDefault()
               ?? DeviceFinder.Resolve(DataFlow.Render, "", "", _a.RenderRole);
    }

    void Check()
    {
        if (!_running) return;
        lock (_g)
        {
            try
            {
                var dev = PickTarget();
                if (dev.ID == _curId) return;
                var old = _cur;
                var next = NAudioCaptureSource.DeviceLoopback(dev);
                next.Samples += (s, r) => Samples?.Invoke(s, r);
                next.Failed += e => Failed?.Invoke(e);
                next.Start();
                _cur = next; _curId = dev.ID; _curSilentChecks = 0;
                Description = "Device loopback following active output -> " + next.Description;
                if (old != null) { Log.Info("Incoming audio switched to: " + dev.FriendlyName); try { old.Stop(); old.Dispose(); } catch { } }
            }
            catch (Exception ex) { Log.Warn("Loopback follow check failed: " + ex.Message); }
        }
    }

    public void Start()
    {
        _running = true;
        Check();
        if (_cur == null) throw new InvalidOperationException("Could not open any output device for loopback.");
        _timer = new Timer(_ => Check(), null, 1500, 1500);
    }

    public void Stop()
    {
        _running = false; _timer?.Dispose();
        lock (_g) { try { _cur?.Stop(); } catch { } }
    }

    public void Dispose() { Stop(); lock (_g) _cur?.Dispose(); }
}
#endif
