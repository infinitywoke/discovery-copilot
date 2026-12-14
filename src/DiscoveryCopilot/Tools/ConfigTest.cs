using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DiscoveryCopilot.Ai;

namespace DiscoveryCopilot.Tools;

/// <summary>Credential-free API configuration test. Never prints the key.</summary>
public static class ConfigTest
{
    public static async Task<int> RunAsync(AppConfig cfg, bool realtime, bool paidSmoke)
    {
        Console.WriteLine("=== API configuration test ===");
        var (key, src) = Secrets.GetApiKey();
        if (key == null) { Console.WriteLine("FAIL  API key not found. Set the OPENAI_API_KEY environment variable (setx OPENAI_API_KEY ...) in a NEW terminal, or run `store-key`."); return 1; }
        Console.WriteLine($"OK    API key found (source: {src}, length {key.Length}; value not shown)");
        int fails = 0;
        using var client = new OpenAiClient(key, 0, TimeSpan.FromSeconds(20));
        foreach (var m in new[] { cfg.TranscriptionModel, cfg.QuestionModel, cfg.QuestionModelHigh }.Distinct())
        {
            try
            {
                var (status, msg) = await client.GetModelAsync(m, CancellationToken.None);
                Console.WriteLine($"{(status == 200 ? "OK  " : "FAIL")}  model {m}: HTTP {status} {msg}");
                if (status != 200) fails++;
                if (status == 401) { Console.WriteLine("      401 = key invalid/revoked."); return 1; }
            }
            catch (Exception ex) { Console.WriteLine($"FAIL  model {m}: {Secrets.Scrub(ex.Message)}"); fails++; }
        }

        if (realtime)
        {
            Console.WriteLine("...    opening a Realtime transcription session (no audio sent)");
            try
            {
                using var ws = new ClientWebSocket();
                ws.Options.SetRequestHeader("Authorization", "Bearer " + key);
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                await ws.ConnectAsync(new Uri("wss://api.openai.com/v1/realtime?intent=transcription"), cts.Token);
                var upd = RealtimeTranscriber.BuildSessionUpdateForTest(cfg);
                await ws.SendAsync(Encoding.UTF8.GetBytes(upd), WebSocketMessageType.Text, true, cts.Token);
                var buf = new byte[65536]; string? result = null;
                while (result == null && !cts.IsCancellationRequested)
                {
                    var ms = new MemoryStream(); WebSocketReceiveResult r;
                    do { r = await ws.ReceiveAsync(buf, cts.Token); ms.Write(buf, 0, r.Count); } while (!r.EndOfMessage);
                    if (r.MessageType == WebSocketMessageType.Close) { result = "closed by server: " + r.CloseStatusDescription; break; }
                    using var d = JsonDocument.Parse(ms.ToArray());
                    var t = d.RootElement.GetProperty("type").GetString();
                    if (t == "session.updated") result = "OK";
                    else if (t == "error") result = "error: " + Secrets.Scrub(d.RootElement.GetProperty("error").GetRawText());
                }
                try { await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "test done", CancellationToken.None); } catch { }
                Console.WriteLine($"{(result == "OK" ? "OK  " : "FAIL")}  realtime session.update accepted: {result ?? "timeout"}");
                if (result != "OK") fails++;
            }
            catch (Exception ex) { Console.WriteLine("FAIL  realtime connect: " + Secrets.Scrub(ex.Message)); fails++; }
        }

        if (paidSmoke)
        {
            var ledger = Path.Combine(cfg.Root, ".devspend.json");
            double spent = File.Exists(ledger) ? JsonDocument.Parse(File.ReadAllText(ledger)).RootElement.GetProperty("usd").GetDouble() : 0;
            if (spent >= cfg.DevTestCapUsd) { Console.WriteLine($"SKIP  paid smoke test: dev-test cap ${cfg.DevTestCapUsd} reached (spent est. ${spent:0.0000})."); }
            else
            {
                var budget = new BudgetGuard(cfg.Pricing, cfg.DevTestCapUsd - spent, 10);
                var schema = new JsonObject
                {
                    ["type"] = "object", ["additionalProperties"] = false, ["required"] = new JsonArray("ok"),
                    ["properties"] = new JsonObject { ["ok"] = new JsonObject { ["type"] = "boolean" } }
                };
                var req = OpenAiQuestionGenerator.BuildRequest(cfg.QuestionModel, "Reply with ok=true.", "ping", "ping", schema, cfg.ReasoningEffort, 200);
                try
                {
                    using var c2 = new OpenAiClient(key, 1);
                    var res = await c2.CreateResponseAsync(req, CancellationToken.None);
                    var cost = budget.AddTokens(cfg.QuestionModel, res.InputTokens, res.CachedTokens, res.OutputTokens);
                    File.WriteAllText(ledger, JsonSerializer.Serialize(new { usd = spent + cost }));
                    Console.WriteLine($"OK    Responses API ({cfg.QuestionModel}, store:false, json_schema): '{res.OutputText}' tokens in/out {res.InputTokens}/{res.OutputTokens}, est. ${cost:0.000000} (dev total ${spent + cost:0.0000} of ${cfg.DevTestCapUsd})");
                }
                catch (Exception ex) { Console.WriteLine("FAIL  Responses API: " + Secrets.Scrub(ex.Message)); fails++; }
            }
        }
        Console.WriteLine(fails == 0 ? "RESULT: PASS" : $"RESULT: {fails} check(s) failed");
        return fails == 0 ? 0 : 1;
    }
}
