using System.Text.Json;
using System.Text.Json.Serialization;

namespace DiscoveryCopilot;

public sealed class TokenPrice
{
    public double Input { get; set; }
    public double CachedInput { get; set; }
    public double CacheWrite { get; set; }
    public double Output { get; set; }
}

public sealed class PricingConfig
{
    public Dictionary<string, double> TranscriptionPerMinute { get; set; } = new();
    public Dictionary<string, TokenPrice> PerMillionTokens { get; set; } = new();
}

public sealed class AudioConfig
{
    /// <summary>Case-insensitive substring of the mic's Windows name, e.g. "Realtek" or "OnePlus Buds 3 Hands-Free". Empty = Windows default (MicRole).</summary>
    public string MicDevice { get; set; } = "";
    public string MicDeviceId { get; set; } = "";
    public string MicRole { get; set; } = "Communications";
    /// <summary>Process = WhatsApp-only process loopback (Win10 2004+/Win11); Device = whole render device loopback.</summary>
    public string LoopbackMode { get; set; } = "Process";
    public string[] TargetProcessNames { get; set; } = ["WhatsApp", "WhatsApp.Root"];
    /// <summary>Substring of the output device name for DEVICE loopback (fallback only). Empty = follow the device WhatsApp/Windows is actually using.</summary>
    public string RenderDevice { get; set; } = "";
    public string RenderDeviceId { get; set; } = "";
    public string RenderRole { get; set; } = "Communications";
    public double VadThresholdDb { get; set; } = -45;
    public int VadHangoverMs { get; set; } = 700;
    public int MaxSegmentSeconds { get; set; } = 15;
}

public sealed class AppConfig
{
    public int Port { get; set; } = 8765;
    public bool BindLanOnly { get; set; } = true;
    public string TranscriptionModel { get; set; } = "gpt-live-transcribe";
    public string TranscriptionDelay { get; set; } = "low";
    public string[] TranscriptionLanguages { get; set; } = ["en"];
    public string QuestionModel { get; set; } = "gpt-6-luna";
    public string QuestionModelHigh { get; set; } = "gpt-6.2-sol";
    public string ReasoningEffort { get; set; } = "low";
    /// <summary>Send prompt_cache_key so the static context prefix is cached across requests in a session.</summary>
    public bool PromptCacheKey { get; set; } = true;
    public int MaxOutputTokens { get; set; } = 4000;
    public double SessionCostCapUsd { get; set; } = 5.0;
    public int SessionMaxMinutes { get; set; } = 120;
    public double DevTestCapUsd { get; set; } = 0.25;
    public int MaxAutoSuggestionsPerMinute { get; set; } = 2;
    public int MinWordsForAutoSuggestion { get; set; } = 20;
    /// <summary>"adaptive" (listening-first, default), "quiet" (cues only on request), "after_call" (no live help) or "classic" (objective-first, pre-redesign).</summary>
    public string SuggestionMode { get; set; } = "adaptive";
    /// <summary>calm (default) | balanced | active. Learned feedback adjusts on top of this.</summary>
    public string SuggestionSensitivity { get; set; } = "calm";
    /// <summary>"live" (default) or "shadow" (guidance computed and logged, never shown live).</summary>
    public string PromptDisplay { get; set; } = "live";
    public int MaxHttpRetries { get; set; } = 2;
    public int MaxRealtimeReconnects { get; set; } = 6;
    public PricingConfig Pricing { get; set; } = new();
    public AudioConfig Audio { get; set; } = new();

    [JsonIgnore] public string Root { get; set; } = "";

    static readonly JsonSerializerOptions Opts = new() { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    /// <summary>Loads appsettings.json (next to the exe) then overlays config.local.json at the project root, if present.</summary>
    public static AppConfig Load()
    {
        var root = Paths.FindRoot();
        AppConfig cfg = new();
        foreach (var file in new[] { Path.Combine(AppContext.BaseDirectory, "appsettings.json"), Path.Combine(root, "config.local.json") })
        {
            if (!File.Exists(file)) continue;
            using var doc = JsonDocument.Parse(File.ReadAllText(file), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            var el = doc.RootElement.TryGetProperty("Copilot", out var c) ? c : doc.RootElement;
            cfg = Merge(cfg, el);
        }
        cfg.Root = root;
        return cfg;
    }

    static AppConfig Merge(AppConfig baseCfg, JsonElement overlay)
    {
        // Simple deep merge: serialize base, overlay properties recursively, deserialize.
        var baseNode = System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize(baseCfg))!.AsObject();
        var over = System.Text.Json.Nodes.JsonNode.Parse(overlay.GetRawText())!.AsObject();
        MergeInto(baseNode, over);
        return baseNode.Deserialize<AppConfig>(Opts)!;
    }

    static void MergeInto(System.Text.Json.Nodes.JsonObject target, System.Text.Json.Nodes.JsonObject src)
    {
        foreach (var kv in src.ToList())
        {
            var match = target.FirstOrDefault(t => string.Equals(t.Key, kv.Key, StringComparison.OrdinalIgnoreCase));
            var key = match.Key ?? kv.Key;
            if (kv.Value is System.Text.Json.Nodes.JsonObject so && target[key] is System.Text.Json.Nodes.JsonObject to)
                MergeInto(to, so);
            else
                target[key] = kv.Value?.DeepClone();
        }
    }
}

public static class Paths
{
    /// <summary>Project root = folder containing START.bat (walk up from exe); falls back to current dir.</summary>
    public static string FindRoot()
    {
        var env = Environment.GetEnvironmentVariable("DC_ROOT");
        if (!string.IsNullOrWhiteSpace(env) && Directory.Exists(env)) return Path.GetFullPath(env);
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var d = new DirectoryInfo(start);
            while (d != null)
            {
                if (File.Exists(Path.Combine(d.FullName, "START.bat"))) return d.FullName;
                d = d.Parent;
            }
        }
        return Directory.GetCurrentDirectory();
    }
}

public static class Log
{
    static readonly object Gate = new();
    static string? _file;
    public static void SetFile(string path) { _file = path; }

    public static void Info(string msg) => Write("INFO", msg);
    public static void Warn(string msg) => Write("WARN", msg);
    public static void Error(string msg) => Write("ERR ", msg);

    static void Write(string level, string msg)
    {
        msg = Secrets.Scrub(msg);
        var line = $"{DateTime.Now:HH:mm:ss} {level} {msg}";
        lock (Gate)
        {
            Console.WriteLine(line);
            if (_file != null) { try { File.AppendAllText(_file, line + Environment.NewLine); } catch { } }
        }
    }
}
