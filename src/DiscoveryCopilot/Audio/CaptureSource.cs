namespace DiscoveryCopilot.Audio;

public enum TrackHealth { NotStarted, Ok, Silent, NoData, Error }

/// <summary>An audio input producing mono float samples at its native rate.</summary>
public interface ICaptureSource : IDisposable
{
    string Name { get; }
    string Description { get; }
    /// <summary>(mono samples, sample rate)</summary>
    event Action<float[], int>? Samples;
    event Action<string>? Failed;
    void Start();
    void Stop();
}

/// <summary>
/// SIMULATED audio for tests on non-Windows machines and for pipeline smoke tests.
/// Produces bursts of tone ("speech") alternating with silence. Never treat results from this as real audio verification.
/// </summary>
public sealed class SyntheticCapture : ICaptureSource
{
    readonly int _rate; readonly double _freq; readonly double _onSec, _offSec, _phaseOffsetSec; readonly bool _gappy;
    Thread? _t; volatile bool _run;
    public string Name { get; }
    public string Description => $"SYNTHETIC {_freq:0}Hz bursts {_onSec}s on/{_offSec}s off (simulated, not real audio)";
    public event Action<float[], int>? Samples;
    public event Action<string>? Failed;

    /// <param name="gappy">Simulates WASAPI loopback behaviour: delivers NO packets while silent.</param>
    public SyntheticCapture(string name, int rate, double freq, double onSec, double offSec, double phaseOffsetSec, bool gappy = false)
    { Name = name; _rate = rate; _freq = freq; _onSec = onSec; _offSec = offSec; _phaseOffsetSec = phaseOffsetSec; _gappy = gappy; }

    public void Start()
    {
        _run = true;
        _t = new Thread(() =>
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            long produced = 0; int chunk = _rate / 100; // 10ms
            var rnd = new Random(42);
            while (_run)
            {
                long due = (long)(sw.Elapsed.TotalSeconds * _rate);
                while (produced + chunk <= due)
                {
                    var buf = new float[chunk];
                    double t0 = (double)produced / _rate + _phaseOffsetSec;
                    double cyc = _onSec + _offSec;
                    bool on = (t0 % cyc) < _onSec;
                    for (int i = 0; i < chunk; i++)
                    {
                        double t = (double)(produced + i) / _rate;
                        buf[i] = on ? (float)(0.25 * Math.Sin(2 * Math.PI * _freq * t) * (0.6 + 0.4 * Math.Sin(2 * Math.PI * 3 * t))) : (float)((rnd.NextDouble() - 0.5) * 0.0005);
                    }
                    produced += chunk;
                    if (_gappy && !on) continue;
                    Samples?.Invoke(buf, _rate);
                }
                Thread.Sleep(5);
            }
        }) { IsBackground = true, Name = "synthetic-" + Name };
        _t.Start();
    }

    public void Stop() { _run = false; _t?.Join(500); }
    public void Dispose() => Stop();
}
