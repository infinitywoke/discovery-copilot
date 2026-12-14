using System.Diagnostics;
using NAudio.Wave;

namespace DiscoveryCopilot.Audio;

public sealed class TrackStatus
{
    public string Name { get; set; } = "";
    public string Source { get; set; } = "";
    public double LevelDb { get; set; } = -120;
    public double PeakDb { get; set; } = -120;
    public double SecondsSinceData { get; set; } = -1;
    public string Health { get; set; } = "not started";
    public string? Error { get; set; }
    public long Underruns { get; set; }
    public long Overruns { get; set; }
}

/// <summary>
/// Records two independent sources (mic + incoming/loopback) to separate local WAV tracks, plus a mixed track,
/// all aligned on one wall-clock timeline at 24 kHz mono PCM16. Also emits mixed frames for transcription.
/// Recording never depends on any network/API component.
/// </summary>
public sealed class Recorder : IDisposable
{
    const int FrameSamples = PcmUtil.TargetRate / 50;          // 20 ms
    const int LatencySamples = PcmUtil.TargetRate / 4;          // 250 ms jitter buffer
    const int MaxBacklogSamples = PcmUtil.TargetRate;           // >1 s backlog => trim (clock drift / stall)

    sealed class Lane
    {
        public ICaptureSource Src = null!;
        public StreamingResampler? Rs;
        public readonly Queue<float[]> Q = new();
        public int Head;          // read offset into Q.Peek()
        public long Count;        // total samples queued
        public long LastDataTicks;
        public double LevelLin, PeakLin;
        public string? Error;
        public long Underruns, Overruns;
        public bool EverData;
    }

    readonly Lane _mic = new(), _rem = new();
    readonly object _gate = new();
    readonly string _dir;
    WaveFileWriter? _wMic, _wRem, _wMix;
    Thread? _thread;
    volatile bool _running, _paused;
    readonly Stopwatch _clock = new();
    long _written;               // samples processed on the timeline (incl. paused)
    long _recordedSamples;       // samples written to files (excl. paused)

    public event Action<float[], float[], float[]>? Frame; // mixed, mic, remote (24k mono), only while not paused
    public bool IsRunning => _running;
    public bool IsPaused => _paused;
    public TimeSpan Recorded => TimeSpan.FromSeconds(_recordedSamples / (double)PcmUtil.TargetRate);
    public string Directory => _dir;
    public string MicPath => Path.Combine(_dir, "mic.wav");
    public string RemotePath => Path.Combine(_dir, "incoming.wav");
    public string MixedPath => Path.Combine(_dir, "mixed.wav");

    public Recorder(ICaptureSource mic, ICaptureSource remote, string outputDir)
    {
        _mic.Src = mic; _rem.Src = remote; _dir = outputDir;
        mic.Samples += (s, r) => OnSamples(_mic, s, r);
        remote.Samples += (s, r) => OnSamples(_rem, s, r);
        mic.Failed += e => { _mic.Error = e; Log.Error($"Mic capture failed: {e}"); };
        remote.Failed += e => { _rem.Error = e; Log.Error($"Incoming-audio capture failed: {e}"); };
    }

    void OnSamples(Lane l, float[] mono, int rate)
    {
        if (l.Rs == null || l.Rs.InRate != rate) l.Rs = new StreamingResampler(rate, PcmUtil.TargetRate);
        var r = l.Rs.Process(mono);
        lock (_gate)
        {
            l.Q.Enqueue(r); l.Count += r.Length;
            l.LastDataTicks = _clock.ElapsedTicks; l.EverData = true;
        }
    }

    public void Start()
    {
        System.IO.Directory.CreateDirectory(_dir);
        var fmt = new WaveFormat(PcmUtil.TargetRate, 16, 1);
        _wMic = new WaveFileWriter(MicPath, fmt);
        _wRem = new WaveFileWriter(RemotePath, fmt);
        _wMix = new WaveFileWriter(MixedPath, fmt);
        _clock.Start();
        _running = true;
        // Start capture sources independently: one failing must not stop the other.
        TryStart(_mic); TryStart(_rem);
        _thread = new Thread(MixLoop) { IsBackground = true, Name = "mixer", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    void TryStart(Lane l)
    {
        try { l.Src.Start(); }
        catch (Exception ex) { l.Error = ex.Message; Log.Error($"{l.Src.Name} failed to start: {ex.Message}"); }
    }

    public void Pause() { _paused = true; }
    public void Resume() { _paused = false; }

    void MixLoop()
    {
        var lastFlush = Stopwatch.StartNew();
        var mic = new float[FrameSamples]; var rem = new float[FrameSamples]; var mix = new float[FrameSamples];
        while (_running)
        {
            long due = (long)(_clock.Elapsed.TotalSeconds * PcmUtil.TargetRate) - LatencySamples;
            while (_running && _written + FrameSamples <= due)
            {
                lock (_gate)
                {
                    Pull(_mic, mic); Pull(_rem, rem);
                }
                for (int i = 0; i < FrameSamples; i++)
                {
                    var m = mic[i] + rem[i];
                    mix[i] = m > 1f ? 1f : (m < -1f ? -1f : m);
                }
                Meter(_mic, mic); Meter(_rem, rem);
                _written += FrameSamples;
                if (!_paused)
                {
                    try
                    {
                        _wMic!.WriteSamples(mic, 0, FrameSamples);
                        _wRem!.WriteSamples(rem, 0, FrameSamples);
                        _wMix!.WriteSamples(mix, 0, FrameSamples);
                    }
                    catch (Exception ex) { Log.Error("WAV write failed: " + ex.Message); }
                    _recordedSamples += FrameSamples;
                    try { Frame?.Invoke((float[])mix.Clone(), (float[])mic.Clone(), (float[])rem.Clone()); }
                    catch (Exception ex) { Log.Warn("Frame consumer error (recording continues): " + ex.Message); }
                }
            }
            if (lastFlush.ElapsedMilliseconds > 2000)
            {
                try { _wMic?.Flush(); _wRem?.Flush(); _wMix?.Flush(); } catch { }
                lastFlush.Restart();
            }
            Thread.Sleep(10);
        }
    }

    void Pull(Lane l, float[] dst)
    {
        if (l.Count > MaxBacklogSamples)
        {
            long drop = l.Count - LatencySamples / 2;
            l.Overruns++;
            Skip(l, drop);
        }
        int n = 0;
        while (n < dst.Length && l.Q.Count > 0)
        {
            var head = l.Q.Peek();
            int take = Math.Min(dst.Length - n, head.Length - l.Head);
            Array.Copy(head, l.Head, dst, n, take);
            n += take; l.Head += take; l.Count -= take;
            if (l.Head >= head.Length) { l.Q.Dequeue(); l.Head = 0; }
        }
        if (n < dst.Length)
        {
            if (l.EverData && n > 0) l.Underruns++;
            Array.Clear(dst, n, dst.Length - n); // silence (e.g. loopback delivers nothing while nobody speaks)
        }
    }

    static void Skip(Lane l, long count)
    {
        while (count > 0 && l.Q.Count > 0)
        {
            var head = l.Q.Peek();
            int avail = head.Length - l.Head;
            if (avail <= count) { l.Q.Dequeue(); l.Head = 0; l.Count -= avail; count -= avail; }
            else { l.Head += (int)count; l.Count -= count; count = 0; }
        }
    }

    static void Meter(Lane l, float[] frame)
    {
        var rms = PcmUtil.Rms(frame); var pk = PcmUtil.Peak(frame);
        l.LevelLin = Math.Max(rms, l.LevelLin * 0.93);  // fast attack, slow release
        l.PeakLin = Math.Max(pk, l.PeakLin * 0.97);
    }

    public TrackStatus Status(bool mic)
    {
        var l = mic ? _mic : _rem;
        double since = l.EverData ? (_clock.ElapsedTicks - l.LastDataTicks) / (double)Stopwatch.Frequency : -1;
        string health;
        if (l.Error != null) health = "error";
        else if (!_running) health = "stopped";
        else if (!l.EverData) health = mic ? "no data yet" : "waiting for call audio";
        else if (since > 3) health = mic ? "no data (device?)" : "silent / no playback";
        else if (PcmUtil.ToDb(l.LevelLin) < -55) health = "quiet";
        else health = "ok";
        return new TrackStatus
        {
            Name = mic ? "Microphone (me)" : "Incoming (client)",
            Source = l.Src.Description,
            LevelDb = Math.Round(PcmUtil.ToDb(l.LevelLin), 1),
            PeakDb = Math.Round(PcmUtil.ToDb(l.PeakLin), 1),
            SecondsSinceData = Math.Round(since, 1),
            Health = health, Error = l.Error, Underruns = l.Underruns, Overruns = l.Overruns
        };
    }

    public void Stop()
    {
        if (!_running) return;
        try { _mic.Src.Stop(); } catch { }
        try { _rem.Src.Stop(); } catch { }
        Thread.Sleep(300); // let the jitter buffer drain into the timeline
        _running = false;
        _thread?.Join(2000);
        try { _wMic?.Dispose(); _wRem?.Dispose(); _wMix?.Dispose(); } catch (Exception ex) { Log.Error("Closing WAV files: " + ex.Message); }
        _wMic = _wRem = _wMix = null;
    }

    public void Dispose()
    {
        Stop();
        _mic.Src.Dispose(); _rem.Src.Dispose();
    }
}
