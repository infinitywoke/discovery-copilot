namespace DiscoveryCopilot.Audio;

public static class PcmUtil
{
    public const int TargetRate = 24000;

    /// <summary>Interleaved float frames -> mono float (average of channels).</summary>
    public static float[] Downmix(ReadOnlySpan<float> interleaved, int channels)
    {
        if (channels <= 1) return interleaved.ToArray();
        int frames = interleaved.Length / channels;
        var mono = new float[frames];
        for (int f = 0; f < frames; f++)
        {
            float s = 0;
            for (int c = 0; c < channels; c++) s += interleaved[f * channels + c];
            mono[f] = s / channels;
        }
        return mono;
    }

    /// <summary>Converts raw bytes to interleaved float given the sample format.</summary>
    public static float[] BytesToFloat(byte[] buf, int bytes, int bitsPerSample, bool isFloat)
    {
        if (isFloat && bitsPerSample == 32)
        {
            var r = new float[bytes / 4];
            Buffer.BlockCopy(buf, 0, r, 0, r.Length * 4);
            return r;
        }
        switch (bitsPerSample)
        {
            case 16:
            {
                var r = new float[bytes / 2];
                for (int i = 0; i < r.Length; i++) r[i] = BitConverter.ToInt16(buf, i * 2) / 32768f;
                return r;
            }
            case 24:
            {
                var r = new float[bytes / 3];
                for (int i = 0; i < r.Length; i++)
                {
                    int v = (buf[i * 3] << 8) | (buf[i * 3 + 1] << 16) | (buf[i * 3 + 2] << 24);
                    r[i] = (v >> 8) / 8388608f;
                }
                return r;
            }
            case 32:
            {
                var r = new float[bytes / 4];
                for (int i = 0; i < r.Length; i++) r[i] = BitConverter.ToInt32(buf, i * 4) / 2147483648f;
                return r;
            }
            default: throw new NotSupportedException($"Unsupported bits per sample: {bitsPerSample}");
        }
    }

    public static byte[] FloatToPcm16(ReadOnlySpan<float> samples)
    {
        var b = new byte[samples.Length * 2];
        for (int i = 0; i < samples.Length; i++)
        {
            var v = Math.Clamp(samples[i], -1f, 1f);
            short s = (short)Math.Round(v * 32767f);
            b[i * 2] = (byte)(s & 0xff);
            b[i * 2 + 1] = (byte)((s >> 8) & 0xff);
        }
        return b;
    }

    public static double Rms(ReadOnlySpan<float> s)
    {
        if (s.Length == 0) return 0;
        double sum = 0;
        foreach (var v in s) sum += v * v;
        return Math.Sqrt(sum / s.Length);
    }

    public static double Peak(ReadOnlySpan<float> s)
    {
        double p = 0;
        foreach (var v in s) { var a = Math.Abs(v); if (a > p) p = a; }
        return p;
    }

    public static double ToDb(double lin) => lin <= 1e-9 ? -120 : 20 * Math.Log10(lin);
}

/// <summary>Streaming linear-interpolation resampler (mono). Adequate for speech at 24 kHz; keeps state across chunks.</summary>
public sealed class StreamingResampler
{
    readonly double _step;  // input samples per output sample
    double _next;           // absolute input position of the next output sample
    long _consumed;         // absolute index of the first sample of the current chunk
    float _last;            // sample at index _consumed-1
    public int InRate { get; }
    public int OutRate { get; }

    public StreamingResampler(int inRate, int outRate) { InRate = inRate; OutRate = outRate; _step = (double)inRate / outRate; }

    public float[] Process(ReadOnlySpan<float> input)
    {
        if (InRate == OutRate) return input.ToArray();
        int n = input.Length;
        if (n == 0) return [];
        var output = new List<float>((int)(n / _step) + 2);
        long lastIdx = _consumed + n - 1;
        double pos = _next;
        while (pos <= lastIdx)
        {
            long i = (long)Math.Floor(pos);
            double frac = pos - i;
            if (frac > 0 && i + 1 > lastIdx) break;      // need the next chunk
            float a = i < _consumed ? _last : input[(int)(i - _consumed)];
            float b = frac > 0 ? input[(int)(i + 1 - _consumed)] : a;
            output.Add((float)(a + (b - a) * frac));
            pos += _step;
        }
        _next = pos;
        _consumed += n;
        _last = input[n - 1];
        return output.ToArray();
    }
}
