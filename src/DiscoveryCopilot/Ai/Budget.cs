namespace DiscoveryCopilot.Ai;

/// <summary>Estimated (not billed) cost ledger with a hard application-level cap.</summary>
public sealed class BudgetGuard
{
    readonly object _g = new();
    readonly PricingConfig _p;
    public double CapUsd { get; }
    public TimeSpan MaxDuration { get; }
    public double TranscriptionUsd { get; private set; }
    public double ReasoningUsd { get; private set; }
    public double TranscribedSeconds { get; private set; }
    public long InputTokens { get; private set; }
    public long CachedTokens { get; private set; }
    public long OutputTokens { get; private set; }
    public int Requests { get; private set; }
    public double TotalUsd { get { lock (_g) return TranscriptionUsd + ReasoningUsd; } }
    public DateTime StartedUtc { get; private set; } = DateTime.UtcNow;
    public string? StopReason { get; private set; }

    public BudgetGuard(PricingConfig p, double capUsd, int maxMinutes)
    { _p = p; CapUsd = capUsd; MaxDuration = TimeSpan.FromMinutes(maxMinutes); }

    public void Restart() { StartedUtc = DateTime.UtcNow; }

    /// <summary>True when paid requests may still be made.</summary>
    public bool CanSpend(double nextEstimateUsd = 0)
    {
        lock (_g)
        {
            if (StopReason != null) return false;
            if (DateTime.UtcNow - StartedUtc > MaxDuration) { StopReason = $"session time limit ({MaxDuration.TotalMinutes:0} min) reached"; return false; }
            if (TranscriptionUsd + ReasoningUsd + nextEstimateUsd >= CapUsd) { StopReason = $"session cost cap ${CapUsd:0.00} reached"; return false; }
            return true;
        }
    }

    public double TranscriptionRate(string model) => _p.TranscriptionPerMinute.TryGetValue(model, out var r) ? r : 0.017;

    public void AddTranscriptionAudio(string model, double seconds)
    {
        lock (_g) { TranscribedSeconds += seconds; TranscriptionUsd += seconds / 60.0 * TranscriptionRate(model); }
    }

    /// <summary>Conservative estimate: uncached input priced at the cache-WRITE rate when that is higher.</summary>
    public double EstimateTokens(string model, long input, long cached, long output)
    {
        if (!_p.PerMillionTokens.TryGetValue(model, out var t)) t = new TokenPrice { Input = 2, CachedInput = 0.2, CacheWrite = 2.5, Output = 10 }; // unknown model -> pessimistic
        double uncachedRate = Math.Max(t.Input, t.CacheWrite);
        return ((input - cached) * uncachedRate + cached * t.CachedInput + output * t.Output) / 1_000_000.0;
    }

    public double AddTokens(string model, long input, long cached, long output)
    {
        var c = EstimateTokens(model, input, cached, output);
        lock (_g) { ReasoningUsd += c; InputTokens += input; CachedTokens += cached; OutputTokens += output; Requests++; }
        return c;
    }
}

/// <summary>Sliding-window limiter for automatic suggestion requests.</summary>
public sealed class RateLimiter
{
    readonly int _max; readonly TimeSpan _window;
    readonly Queue<DateTime> _hits = new();
    readonly object _g = new();
    public RateLimiter(int maxPerWindow, TimeSpan window) { _max = maxPerWindow; _window = window; }

    public bool TryAcquire(DateTime? nowUtc = null)
    {
        var now = nowUtc ?? DateTime.UtcNow;
        lock (_g)
        {
            while (_hits.Count > 0 && now - _hits.Peek() >= _window) _hits.Dequeue();
            if (_hits.Count >= _max) return false;
            _hits.Enqueue(now);
            return true;
        }
    }

    public TimeSpan WaitTime(DateTime? nowUtc = null)
    {
        var now = nowUtc ?? DateTime.UtcNow;
        lock (_g)
        {
            while (_hits.Count > 0 && now - _hits.Peek() >= _window) _hits.Dequeue();
            return _hits.Count < _max ? TimeSpan.Zero : _window - (now - _hits.Peek());
        }
    }
}
