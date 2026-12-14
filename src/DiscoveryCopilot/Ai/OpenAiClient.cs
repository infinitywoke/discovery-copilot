using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DiscoveryCopilot.Ai;

public sealed record ResponsesResult(string? OutputText, string? Refusal, string Status, long InputTokens, long CachedTokens, long OutputTokens, string RawId);

/// <summary>Minimal Responses API client (POST /v1/responses) with bounded retries. Key stays server-side.</summary>
public sealed class OpenAiClient : IDisposable
{
    readonly HttpClient _http;
    readonly int _maxRetries;

    public OpenAiClient(string apiKey, int maxRetries, TimeSpan? timeout = null)
    {
        _http = new HttpClient { BaseAddress = new Uri("https://api.openai.com/v1/"), Timeout = timeout ?? TimeSpan.FromSeconds(60) };
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        _maxRetries = maxRetries;
    }

    public async Task<ResponsesResult> CreateResponseAsync(JsonObject body, CancellationToken ct)
    {
        Exception? last = null;
        for (int attempt = 0; attempt <= _maxRetries; attempt++)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, "responses") { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
                using var resp = await _http.SendAsync(req, ct);
                var text = await resp.Content.ReadAsStringAsync(ct);
                if (resp.IsSuccessStatusCode) return Parse(text);
                var retryable = resp.StatusCode == HttpStatusCode.TooManyRequests || (int)resp.StatusCode >= 500;
                last = new HttpRequestException($"HTTP {(int)resp.StatusCode}: {ErrorMessage(text)}");
                if (!retryable || attempt == _maxRetries) throw last;
                var wait = resp.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(Math.Pow(2, attempt + 1));
                if (wait > TimeSpan.FromSeconds(20)) throw new HttpRequestException($"Rate limited; retry-after {wait.TotalSeconds:0}s exceeds limit. {ErrorMessage(text)}");
                await Task.Delay(wait, ct);
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested)
            {
                last = new TimeoutException("Responses API request timed out");
                if (attempt == _maxRetries) throw last;
            }
            catch (HttpRequestException ex) when (ex.StatusCode == null && attempt < _maxRetries && !ex.Message.StartsWith("HTTP") && !ex.Message.StartsWith("Rate"))
            {
                last = ex; await Task.Delay(TimeSpan.FromSeconds(2 * (attempt + 1)), ct); // network error
            }
        }
        throw last ?? new Exception("Responses API failed");
    }

    public static string ErrorMessage(string body)
    {
        try
        {
            using var d = JsonDocument.Parse(body);
            if (d.RootElement.TryGetProperty("error", out var e) && e.TryGetProperty("message", out var m)) return Secrets.Scrub(m.GetString() ?? "");
        }
        catch { }
        return Secrets.Scrub(body.Length > 300 ? body[..300] : body);
    }

    /// <summary>Parses a Responses API JSON body (output[].content[] output_text / refusal + usage).</summary>
    public static ResponsesResult Parse(string json)
    {
        using var d = JsonDocument.Parse(json);
        var r = d.RootElement;
        string? text = null, refusal = null;
        if (r.TryGetProperty("output", out var output) && output.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in output.EnumerateArray())
            {
                if (!item.TryGetProperty("type", out var t) || t.GetString() != "message") continue;
                if (!item.TryGetProperty("content", out var content)) continue;
                foreach (var c in content.EnumerateArray())
                {
                    var ct = c.TryGetProperty("type", out var ctt) ? ctt.GetString() : null;
                    if (ct == "output_text") text = (text ?? "") + c.GetProperty("text").GetString();
                    else if (ct == "refusal") refusal = c.TryGetProperty("refusal", out var rf) ? rf.GetString() : "refused";
                }
            }
        }
        long inTok = 0, cached = 0, outTok = 0;
        if (r.TryGetProperty("usage", out var u) && u.ValueKind == JsonValueKind.Object)
        {
            if (u.TryGetProperty("input_tokens", out var it)) inTok = it.GetInt64();
            if (u.TryGetProperty("output_tokens", out var ot)) outTok = ot.GetInt64();
            if (u.TryGetProperty("input_tokens_details", out var itd) && itd.TryGetProperty("cached_tokens", out var ctok)) cached = ctok.GetInt64();
        }
        var status = r.TryGetProperty("status", out var s) ? s.GetString() ?? "" : "";
        var id = r.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? "" : "";
        return new ResponsesResult(text, refusal, status, inTok, cached, outTok, id);
    }

    /// <summary>GET /v1/models/{id} - free; used by config-test to check model availability for this key.</summary>
    public async Task<(int status, string message)> GetModelAsync(string id, CancellationToken ct)
    {
        using var resp = await _http.GetAsync("models/" + Uri.EscapeDataString(id), ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        return ((int)resp.StatusCode, resp.IsSuccessStatusCode ? "available" : ErrorMessage(body));
    }

    public void Dispose() => _http.Dispose();
}
