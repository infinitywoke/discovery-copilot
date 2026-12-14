using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using DiscoveryCopilot.Audio;

namespace DiscoveryCopilot.Ai;

public interface ITranscriber : IDisposable
{
    string Status { get; }
    event Action<string, string>? Delta;                       // itemId, text
    event Action<string, string, SpeechSegment?>? Completed;    // itemId, transcript, segment (timing + speaker estimate)
    event Action<string>? StatusChanged;
    void Start();
    void SendAudio(byte[] pcm16);
    void Commit(SpeechSegment seg);
    void Stop();
}

/// <summary>No-cost stand-in used with synthetic audio: turns each VAD segment into a placeholder line.</summary>
public sealed class MockTranscriber : ITranscriber
{
    int _n;
    public string Status { get; private set; } = "mock (no API)";
    public event Action<string, string>? Delta;
    public event Action<string, string, SpeechSegment?>? Completed;
    public event Action<string>? StatusChanged;
    public void Start() { StatusChanged?.Invoke(Status); }
    public void SendAudio(byte[] pcm16) { }
    public void Commit(SpeechSegment seg)
    {
        var id = $"mock_{++_n}";
        var text = $"[simulated speech segment {(seg.End - seg.Start).TotalSeconds:0.0}s - no transcription in mock mode]";
        Delta?.Invoke(id, text);
        Completed?.Invoke(id, text, seg);
    }
    public void Stop() { }
    public void Dispose() { }
}

/// <summary>
/// OpenAI Realtime transcription over WebSocket (server-side only; the API key never reaches the browser).
/// Per docs (developers.openai.com/api/docs/guides/realtime-transcription, fetched 2026-11-27):
///   wss://api.openai.com/v1/realtime?intent=transcription, Authorization: Bearer KEY,
///   session.update {type:"transcription", audio.input.format audio/pcm 24000, transcription.model, turn_detection:null},
///   input_audio_buffer.append / input_audio_buffer.commit (client-side VAD), events ...transcription.delta / .completed / .failed.
/// Failures never affect local recording. Reconnects are bounded.
/// </summary>
public sealed class RealtimeTranscriber : ITranscriber
{
    const string Url = "wss://api.openai.com/v1/realtime?intent=transcription";
    readonly AppConfig _cfg; readonly BudgetGuard _budget; readonly string _apiKey;
    readonly string _prompt; readonly string[] _keywords;
    readonly Channel<string> _out = Channel.CreateBounded<string>(new BoundedChannelOptions(2000) { FullMode = BoundedChannelFullMode.DropOldest });
    readonly Queue<SpeechSegment> _pendingCommits = new();
    readonly Dictionary<string, SpeechSegment> _itemSeg = new();
    readonly object _g = new();
    CancellationTokenSource _cts = new();
    Task? _loop;
    volatile bool _connected;
    int _bytesSinceCommit;
    int _reconnects;
    public string Status { get; private set; } = "idle";
    public event Action<string, string>? Delta;
    public event Action<string, string, SpeechSegment?>? Completed;
    public event Action<string>? StatusChanged;

    public RealtimeTranscriber(AppConfig cfg, BudgetGuard budget, string apiKey, string prompt, IEnumerable<string> keywords)
    {
        _cfg = cfg; _budget = budget; _apiKey = apiKey;
        _prompt = prompt.Length > 900 ? prompt[..900] : prompt;
        _keywords = keywords.Select(k => k.Replace("<", "").Replace(">", "").Replace("\r", " ").Replace("\n", " ").Trim())
                            .Where(k => k.Length > 0).Distinct().Take(40).ToArray();
    }

    void SetStatus(string s) { Status = s; StatusChanged?.Invoke(s); }

    public void Start() { _loop = Task.Run(() => RunAsync(_cts.Token)); }

    async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            if (!_budget.CanSpend()) { SetStatus("stopped: " + _budget.StopReason); return; }
            var started = DateTime.UtcNow;
            try
            {
                SetStatus(_reconnects == 0 ? "connecting" : $"reconnecting ({_reconnects}/{_cfg.MaxRealtimeReconnects})");
                using var ws = new ClientWebSocket();
                ws.Options.SetRequestHeader("Authorization", "Bearer " + _apiKey);
                ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
                using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                connectCts.CancelAfter(TimeSpan.FromSeconds(15));
                await ws.ConnectAsync(new Uri(Url), connectCts.Token);
                await SendRaw(ws, SessionUpdateJson(), ct);
                lock (_g) { _pendingCommits.Clear(); _bytesSinceCommit = 0; }
                while (_out.Reader.TryRead(out _)) { } // drop audio queued while offline
                _connected = true;
                SetStatus("connected");
                var recv = ReceiveLoop(ws, ct);
                var send = SendLoop(ws, ct);
                await Task.WhenAny(recv, send);
                _connected = false;
                if (ws.State == WebSocketState.Open) { try { await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None); } catch { } }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex) { Log.Warn("Realtime transcription connection error: " + ex.Message); }
            _connected = false;
            if (ct.IsCancellationRequested) break;
            if (DateTime.UtcNow - started > TimeSpan.FromMinutes(5)) _reconnects = 0; // long healthy session (e.g. server session time limit) => reset
            _reconnects++;
            if (_reconnects > _cfg.MaxRealtimeReconnects) { SetStatus("failed (recording continues locally)"); return; }
            var delay = TimeSpan.FromSeconds(Math.Min(30, Math.Pow(2, _reconnects)));
            SetStatus($"disconnected - retry in {delay.TotalSeconds:0}s");
            try { await Task.Delay(delay, ct); } catch { break; }
        }
        SetStatus("stopped");
    }

    string SessionUpdateJson()
    {
        var transcription = new JsonObject { ["model"] = _cfg.TranscriptionModel };
        if (_cfg.TranscriptionModel == "gpt-live-transcribe")
        {
            if (!string.IsNullOrWhiteSpace(_cfg.TranscriptionDelay)) transcription["delay"] = _cfg.TranscriptionDelay;
            if (_cfg.TranscriptionLanguages.Length > 0) transcription["languages"] = new JsonArray(_cfg.TranscriptionLanguages.Select(l => (JsonNode)l).ToArray());
            if (_keywords.Length > 0) transcription["keywords"] = new JsonArray(_keywords.Select(k => (JsonNode)k).ToArray());
        }
        if (!string.IsNullOrWhiteSpace(_prompt)) transcription["prompt"] = _prompt;
        var msg = new JsonObject
        {
            ["type"] = "session.update",
            ["session"] = new JsonObject
            {
                ["type"] = "transcription",
                ["audio"] = new JsonObject
                {
                    ["input"] = new JsonObject
                    {
                        ["format"] = new JsonObject { ["type"] = "audio/pcm", ["rate"] = 24000 },
                        ["transcription"] = transcription,
                        ["turn_detection"] = null
                    }
                }
            }
        };
        return msg.ToJsonString();
    }

    public static string BuildSessionUpdateForTest(AppConfig cfg) =>
        new RealtimeTranscriber(cfg, new BudgetGuard(cfg.Pricing, 1, 1), "x", "Client discovery interview.", ["Sam Sample", "Example Co"]).SessionUpdateJson();

    async Task SendLoop(ClientWebSocket ws, CancellationToken ct)
    {
        await foreach (var m in _out.Reader.ReadAllAsync(ct))
        {
            if (ws.State != WebSocketState.Open) return;
            await SendRaw(ws, m, ct);
        }
    }

    static Task SendRaw(ClientWebSocket ws, string json, CancellationToken ct) =>
        ws.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, true, ct);

    async Task ReceiveLoop(ClientWebSocket ws, CancellationToken ct)
    {
        var buf = new byte[64 * 1024];
        var sb = new MemoryStream();
        while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            var r = await ws.ReceiveAsync(buf, ct);
            if (r.MessageType == WebSocketMessageType.Close) { Log.Warn($"Realtime closed by server: {r.CloseStatus} {r.CloseStatusDescription}"); return; }
            sb.Write(buf, 0, r.Count);
            if (!r.EndOfMessage) continue;
            var text = Encoding.UTF8.GetString(sb.ToArray()); sb.SetLength(0);
            try { Handle(text); } catch (Exception ex) { Log.Warn("Realtime event parse error: " + ex.Message); }
        }
    }

    void Handle(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var type = root.GetProperty("type").GetString();
        switch (type)
        {
            case "session.updated": SetStatus("connected (session configured)"); break;
            case "input_audio_buffer.committed":
            {
                var id = root.GetProperty("item_id").GetString()!;
                lock (_g) { if (_pendingCommits.Count > 0) _itemSeg[id] = _pendingCommits.Dequeue(); }
                break;
            }
            case "conversation.item.input_audio_transcription.delta":
                Delta?.Invoke(root.GetProperty("item_id").GetString()!, root.TryGetProperty("delta", out var d) ? d.GetString() ?? "" : "");
                break;
            case "conversation.item.input_audio_transcription.completed":
            {
                var id = root.GetProperty("item_id").GetString()!;
                SpeechSegment? seg; lock (_g) { _itemSeg.Remove(id, out seg); }
                Completed?.Invoke(id, root.GetProperty("transcript").GetString() ?? "", seg);
                break;
            }
            case "conversation.item.input_audio_transcription.failed":
                Log.Warn("A transcription item failed: " + Truncate(json, 300));
                break;
            case "error":
                var msg = root.TryGetProperty("error", out var e) && e.TryGetProperty("message", out var m) ? m.GetString() : json;
                Log.Warn("Realtime API error: " + Truncate(msg ?? "", 300));
                if (msg != null && msg.Contains("buffer too small", StringComparison.OrdinalIgnoreCase)) lock (_g) { if (_pendingCommits.Count > 0) _pendingCommits.Dequeue(); }
                break;
        }
    }

    static string Truncate(string s, int n) => s.Length <= n ? s : s[..n] + "...";

    public void SendAudio(byte[] pcm16)
    {
        if (!_connected) return;
        if (!_budget.CanSpend()) { _cts.Cancel(); SetStatus("stopped: " + _budget.StopReason); return; }
        _budget.AddTranscriptionAudio(_cfg.TranscriptionModel, pcm16.Length / 2.0 / PcmUtil.TargetRate);
        lock (_g) _bytesSinceCommit += pcm16.Length;
        _out.Writer.TryWrite(JsonSerializer.Serialize(new { type = "input_audio_buffer.append", audio = Convert.ToBase64String(pcm16) }));
    }

    public void Commit(SpeechSegment seg)
    {
        if (!_connected) return;
        lock (_g)
        {
            if (_bytesSinceCommit < 4800 * 2) { _bytesSinceCommit = 0; _out.Writer.TryWrite("{\"type\":\"input_audio_buffer.clear\"}"); return; } // <200ms: not worth it
            _bytesSinceCommit = 0;
            _pendingCommits.Enqueue(seg);
        }
        _out.Writer.TryWrite("{\"type\":\"input_audio_buffer.commit\"}");
    }

    public void Stop()
    {
        try { _cts.Cancel(); _loop?.Wait(3000); } catch { }
        SetStatus("stopped");
    }

    public void Dispose() => Stop();
}
