namespace DiscoveryCopilot.Audio;

public enum SpeakerEstimate { Unknown, Me, Client, Both }

public sealed record SpeechSegment(int Index, TimeSpan Start, TimeSpan End, SpeakerEstimate Speaker, double MicEnergy, double RemoteEnergy);

/// <summary>
/// Simple energy VAD on the mixed 24 kHz stream. Decides when audio is worth sending (saves cost) and when to
/// commit a turn (gpt-live-transcribe needs client-side commits; server VAD is not supported for it).
/// Speaker attribution is a HEURISTIC from the separate local tracks (which track had more energy during the
/// segment); the transcription itself is of the mixed stream and carries no speaker labels.
/// </summary>
public sealed class VadSegmenter
{
    readonly double _thresholdLin;
    readonly int _hangoverSamples, _maxSegSamples, _minSegSamples, _prerollSamples;
    readonly Queue<byte[]> _preroll = new();
    int _prerollHeld;
    bool _inSpeech;
    int _silenceRun;
    long _segStartSample, _pos, _segLen;
    double _micE, _remE;
    int _index;

    /// <summary>Audio chunk (PCM16 24k mono) that should be sent to transcription now.</summary>
    public event Action<byte[]>? SendAudio;
    /// <summary>Segment ended: caller should commit the input buffer.</summary>
    public event Action<SpeechSegment>? Commit;
    public event Action? SpeechStarted;

    public bool InSpeech => _inSpeech;

    public VadSegmenter(double thresholdDb = -45, int hangoverMs = 700, int maxSegmentSeconds = 15)
    {
        _thresholdLin = Math.Pow(10, thresholdDb / 20);
        _hangoverSamples = PcmUtil.TargetRate * hangoverMs / 1000;
        _maxSegSamples = PcmUtil.TargetRate * maxSegmentSeconds;
        _minSegSamples = PcmUtil.TargetRate * 3 / 10; // 300 ms
        _prerollSamples = PcmUtil.TargetRate * 3 / 10;
    }

    /// <summary>Feed one mixer frame: mixed samples plus the two aligned source tracks.</summary>
    public void Feed(float[] mixed, float[] mic, float[] remote)
    {
        var rms = PcmUtil.Rms(mixed);
        var pcm = PcmUtil.FloatToPcm16(mixed);
        bool voiced = rms >= _thresholdLin;
        if (!_inSpeech)
        {
            _preroll.Enqueue(pcm); _prerollHeld += mixed.Length;
            while (_prerollHeld - _preroll.Peek().Length / 2 >= _prerollSamples) _prerollHeld -= _preroll.Dequeue().Length / 2;
            if (voiced)
            {
                _inSpeech = true; _silenceRun = 0; _segLen = 0; _micE = 0; _remE = 0;
                _segStartSample = _pos + mixed.Length - _prerollHeld;
                SpeechStarted?.Invoke();
                while (_preroll.Count > 0) { var p = _preroll.Dequeue(); _segLen += p.Length / 2; SendAudio?.Invoke(p); }
                _prerollHeld = 0;
                Accumulate(mic, remote);
            }
        }
        else
        {
            SendAudio?.Invoke(pcm); _segLen += mixed.Length;
            Accumulate(mic, remote);
            _silenceRun = voiced ? 0 : _silenceRun + mixed.Length;
            if (_silenceRun >= _hangoverSamples || _segLen >= _maxSegSamples) EndSegment(_pos + mixed.Length);
        }
        _pos += mixed.Length;
    }

    void Accumulate(float[] mic, float[] remote)
    {
        foreach (var v in mic) _micE += v * v;
        foreach (var v in remote) _remE += v * v;
    }

    void EndSegment(long endSample)
    {
        _inSpeech = false;
        if (_segLen < _minSegSamples) { /* still commit: buffer already has audio */ }
        var spk = Attribute(_micE, _remE);
        Commit?.Invoke(new SpeechSegment(_index++, TimeSpan.FromSeconds(_segStartSample / (double)PcmUtil.TargetRate), TimeSpan.FromSeconds(endSample / (double)PcmUtil.TargetRate), spk, _micE, _remE));
    }

    /// <summary>Force-close an open segment (pause/stop).</summary>
    public void Flush() { if (_inSpeech) EndSegment(_pos); }

    public static SpeakerEstimate Attribute(double micE, double remE)
    {
        if (micE <= 1e-9 && remE <= 1e-9) return SpeakerEstimate.Unknown;
        if (micE > remE * 4) return SpeakerEstimate.Me;
        if (remE > micE * 4) return SpeakerEstimate.Client;
        return SpeakerEstimate.Both;
    }
}
