using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using DiscoveryCopilot;
using DiscoveryCopilot.Session;
using QRCoder;

namespace DiscoveryCopilot.Web;

/// <summary>
/// Lightweight local dashboard server (Kestrel minimal API + Server-Sent Events).
/// - Binds only to loopback and private LAN IPv4 addresses (never 0.0.0.0 / public).
/// - Rejects requests from non-private remote addresses.
/// - Requires an unpredictable per-run token (?t=TOKEN, X-DC-Token header, or HttpOnly SameSite=Lax cookie).
/// - The OpenAI key is never served to the browser.
/// </summary>
public sealed class DashboardServer
{
    readonly AppConfig _cfg; readonly SessionController _s;
    readonly List<Channel<string>> _clients = new();
    readonly object _g = new();
    public string Token { get; } = Base64Url(RandomNumberGenerator.GetBytes(24));
    public List<string> Urls { get; } = new();
    WebApplication? _app;

    public DashboardServer(AppConfig cfg, SessionController s)
    {
        _cfg = cfg; _s = s;
        _s.Event += (type, payload) => Broadcast(type, payload);
    }

    string SessionsRoot => Path.Combine(_cfg.Root, "sessions");
    /// <summary>Name of the session currently recording/paused (not downloadable until stopped), else null.</summary>
    string? ActiveSessionName() => _s.SessionDir != null && _s.Phase is Phase.Recording or Phase.Paused or Phase.Stopping ? Path.GetFileName(_s.SessionDir) : null;

    static string Base64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static List<IPAddress> LanAddresses()
    {
        var list = new List<IPAddress>();
        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            var name = (ni.Name + " " + ni.Description).ToLowerInvariant();
            if (name.Contains("vethernet") || name.Contains("virtualbox") || name.Contains("vmware") || name.Contains("hyper-v") || name.Contains("docker") || name.Contains("wsl")) continue;
            foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                if (ua.Address.AddressFamily == AddressFamily.InterNetwork && IsPrivate(ua.Address)) list.Add(ua.Address);
        }
        return list.Distinct().ToList();
    }

    public static bool IsPrivate(IPAddress ip)
    {
        if (IPAddress.IsLoopback(ip)) return true;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (ip.AddressFamily != AddressFamily.InterNetwork) return false;
        var b = ip.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254);
    }

    public async Task StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory, WebRootPath = Path.Combine(AppContext.BaseDirectory, "wwwroot") });
        builder.Logging.ClearProviders();
        var lan = _cfg.BindLanOnly ? LanAddresses() : new List<IPAddress>();
        builder.WebHost.ConfigureKestrel(k =>
        {
            k.Listen(IPAddress.Loopback, _cfg.Port);
            foreach (var ip in lan) k.Listen(ip, _cfg.Port);
            k.Limits.MaxRequestBodySize = 64 * 1024;
        });
        var app = builder.Build();

        // Network guard: only loopback / private LAN clients.
        app.Use(async (ctx, next) =>
        {
            var ip = ctx.Connection.RemoteIpAddress;
            if (ip == null || !IsPrivate(ip)) { ctx.Response.StatusCode = 403; return; }
            ctx.Response.Headers["Cache-Control"] = "no-store";
            ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
            ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
            ctx.Response.Headers["X-Frame-Options"] = "DENY";
            await next();
        });

        // Auth for everything. Token accepted from (1) X-DC-Token header, (2) ?t= query, (3) dc_t cookie.
        // No redirect: a QR scanner opening the URL from another app makes Chrome treat the navigation as cross-site,
        // so a SameSite=Strict cookie set on a redirect was not sent back ("Access token required" on Android, 2026-11-27).
        // The page itself strips ?t= from the address bar and keeps the token in sessionStorage.
        app.Use(async (ctx, next) =>
        {
            var header = ctx.Request.Headers["X-DC-Token"].ToString();
            var query = ctx.Request.Query["t"].ToString();
            var cookie = ctx.Request.Cookies["dc_t"] ?? "";
            bool ok = (header.Length > 0 && FixedEq(header, Token)) || (query.Length > 0 && FixedEq(query, Token)) || (cookie.Length > 0 && FixedEq(cookie, Token));
            if (!ok)
            {
                ctx.Response.StatusCode = 401;
                // API / dashboard JS needs JSON so a failed Start can be shown. HTML is only for a typed browser tab.
                var api = ctx.Request.Path.StartsWithSegments("/api") || ctx.Request.Headers["X-Requested-With"] == "dc";
                if (api)
                {
                    ctx.Response.ContentType = "application/json; charset=utf-8";
                    await ctx.Response.WriteAsync("{\"error\":\"Access token required. Scan the QR code shown in the laptop console, or open the full URL printed there.\"}");
                    return;
                }
                ctx.Response.ContentType = "text/html; charset=utf-8";
                // If this tab already holds the token (e.g. reload after the URL was cleaned), retry with it once.
                await ctx.Response.WriteAsync("<!doctype html><meta name=viewport content='width=device-width,initial-scale=1'><h3>Discovery Copilot</h3><p>Access token required. Scan the QR code shown in the laptop console, or open the full URL printed there.</p>" +
                    "<script>try{var t=sessionStorage.getItem('dc_t');if(t&&!sessionStorage.getItem('dc_retry')){sessionStorage.setItem('dc_retry','1');location.replace('/?t='+encodeURIComponent(t));}}catch(e){}</script>");
                return;
            }
            if (query.Length > 0 && cookie != Token)
                ctx.Response.Cookies.Append("dc_t", Token, new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Lax, Path = "/", MaxAge = TimeSpan.FromHours(12) });
            if (HttpMethods.IsPost(ctx.Request.Method) && ctx.Request.Headers["X-Requested-With"] != "dc")
            {
                ctx.Response.StatusCode = 400;
                ctx.Response.ContentType = "application/json; charset=utf-8";
                await ctx.Response.WriteAsync("{\"error\":\"Missing request header.\"}");
                return;
            }
            await next();
        });

        app.UseDefaultFiles();
        app.UseStaticFiles();

        app.MapGet("/api/state", () => Results.Json(_s.Snapshot(), SessionController.Json));
        app.MapGet("/api/events", async ctx =>
        {
            ctx.Response.Headers["Content-Type"] = "text/event-stream";
            ctx.Response.Headers["X-Accel-Buffering"] = "no";
            var ch = Channel.CreateBounded<string>(new BoundedChannelOptions(500) { FullMode = BoundedChannelFullMode.DropOldest });
            lock (_g) _clients.Add(ch);
            try
            {
                await ctx.Response.WriteAsync($"event: snapshot\ndata: {JsonSerializer.Serialize(_s.Snapshot(), SessionController.Json)}\n\n", ctx.RequestAborted);
                await ctx.Response.Body.FlushAsync(ctx.RequestAborted);
                await foreach (var m in ch.Reader.ReadAllAsync(ctx.RequestAborted))
                {
                    await ctx.Response.WriteAsync(m, ctx.RequestAborted);
                    await ctx.Response.Body.FlushAsync(ctx.RequestAborted);
                }
            }
            catch (OperationCanceledException) { }
            finally { lock (_g) _clients.Remove(ch); }
        });

        app.MapPost("/api/consent", async (HttpContext ctx) =>
        {
            try
            {
                var c = await JsonSerializer.DeserializeAsync<Consent>(ctx.Request.Body, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (c == null) return Results.BadRequest(new { error = "bad body" });
                var err = _s.Start(c);
                return err == null ? Results.Ok(new { ok = true }) : Results.BadRequest(new { error = err });
            }
            catch (Exception ex)
            {
                var m = Secrets.Scrub(ex.Message);
                Log.Error("Consent/start failed: " + m);
                return Results.Json(new { error = "Could not start recording: " + m }, statusCode: 500);
            }
        });
        app.MapPost("/api/recording/pause", () => { _s.Pause(); return Results.Ok(); });
        app.MapPost("/api/recording/resume", () => { _s.Resume(); return Results.Ok(); });
        app.MapPost("/api/recording/stop", async () => Results.Ok(new { exportedTo = await _s.StopAndExportAsync() }));
        app.MapPost("/api/suggestions/refresh", async (HttpContext ctx) =>
        {
            bool closing = false;
            try { using var d = await JsonDocument.ParseAsync(ctx.Request.Body); closing = d.RootElement.TryGetProperty("closing", out var c) && c.ValueKind == JsonValueKind.True; } catch { }
            var e = await _s.GenerateAsync(closing ? "closing" : "manual");
            return e == null ? Results.Ok() : Results.Ok(new { message = e });
        });
        app.MapPost("/api/suggestions/pause", async (HttpContext ctx) =>
        {
            var d = await JsonDocument.ParseAsync(ctx.Request.Body);
            _s.SuggestionsPaused = d.RootElement.GetProperty("paused").GetBoolean();
            Broadcast("status", _s.Status());
            return Results.Ok();
        });
        app.MapPost("/api/model", async (HttpContext ctx) =>
        {
            var d = await JsonDocument.ParseAsync(ctx.Request.Body);
            _s.UseHighModel = d.RootElement.GetProperty("high").GetBoolean();
            Broadcast("status", _s.Status());
            return Results.Ok();
        });
        app.MapPost("/api/suggestion/mark", async (HttpContext ctx) =>
        {
            var d = await JsonDocument.ParseAsync(ctx.Request.Body);
            var st = d.RootElement.GetProperty("status").GetString();
            if (st is not ("asked" or "skipped" or "new" or "dismissed")) return Results.BadRequest();
            _s.MarkSuggestion(d.RootElement.GetProperty("id").GetInt32(), st);
            return Results.Ok();
        });
        // ---- Session downloads (token-protected by the middleware above; path-safe; only files inside sessions/<name>/) ----
        // ---- conversation layer: preferences, feedback taps, threads, after-call account
        app.MapGet("/api/prefs", () => Results.Json(_s.Prefs(), SessionController.Json));
        app.MapPost("/api/prefs", async (HttpContext ctx) =>
        {
            var d = await JsonDocument.ParseAsync(ctx.Request.Body);
            string? G(string n) => d.RootElement.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            var mode = G("mode"); var sens = G("sensitivity"); var disp = G("display");
            if (mode is not (null or "adaptive" or "classic" or "quiet" or "after_call") || sens is not (null or "calm" or "balanced" or "active") || disp is not (null or "live" or "shadow")) return Results.BadRequest();
            _s.SetPrefs(mode, sens, disp);
            return Results.Json(_s.Prefs(), SessionController.Json);
        });
        app.MapPost("/api/feedback", async (HttpContext ctx) =>
        {
            var d = await JsonDocument.ParseAsync(ctx.Request.Body);
            var kind = d.RootElement.TryGetProperty("kind", out var k) ? k.GetString() ?? "" : "";
            var note = d.RootElement.TryGetProperty("note", out var n) ? n.GetString() ?? "" : "";
            if (!Feedback.Kinds.ContainsKey(kind)) return Results.BadRequest(new { message = "unknown kind" });
            return Results.Json(new { message = _s.AddFeedback(kind, note) });
        });
        app.MapPost("/api/cues/{id:int}/event", async (int id, HttpContext ctx) =>
        {
            var d = await JsonDocument.ParseAsync(ctx.Request.Body);
            var ev = d.RootElement.TryGetProperty("event", out var v) ? v.GetString() ?? "" : "";
            return _s.CueEvent(id, ev) ? Results.Ok() : Results.BadRequest();
        });
        app.MapPost("/api/cues/mute", async (HttpContext ctx) =>
        {
            var d = await JsonDocument.ParseAsync(ctx.Request.Body);
            if (!d.RootElement.TryGetProperty("muted", out var v) || v.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return Results.BadRequest();
            _s.SetMuted(v.GetBoolean());
            return Results.Json(new { muted = _s.Muted });
        });
        app.MapPost("/api/threads/{id:int}", async (int id, HttpContext ctx) =>
        {
            var d = await JsonDocument.ParseAsync(ctx.Request.Body);
            var st = d.RootElement.TryGetProperty("status", out var v) ? v.GetString() ?? "" : "";
            return _s.SetThread(id, st) ? Results.Ok() : Results.BadRequest();
        });
        app.MapGet("/api/account", () =>
        {
            string? R(string f) { var p = _s.SessionDir == null ? null : Path.Combine(_s.SessionDir, f); return p != null && File.Exists(p) ? File.ReadAllText(p) : null; }
            return Results.Json(new { info = _s.AccountInfo(), cues = _s.CueView(), offline = R("conversation_account.md"), ai = R("conversation_account.ai.md"), session = _s.SessionDir == null ? null : Path.GetFileName(_s.SessionDir) }, SessionController.Json);
        });
        app.MapPost("/api/account/ai", async () =>
        {
            var err = await _s.GenerateAiAccountAsync();
            return err == null ? Results.Json(new { ok = true }) : Results.Json(new { ok = false, message = err });
        });

        app.MapGet("/api/sessions", () => Results.Json(SessionDownloads.List(SessionsRoot, ActiveSessionName()), SessionController.Json));
        app.MapGet("/api/sessions/{name}/files/{**path}", (string name, string path) =>
        {
            if (name == ActiveSessionName()) return Results.Conflict(new { message = "Session is still recording; stop it first." });
            var f = SessionDownloads.ResolveFile(SessionsRoot, name, path);
            if (f == null) return Results.NotFound();
            return Results.File(f, SessionDownloads.ContentType(f), fileDownloadName: name + "_" + Path.GetFileName(f), enableRangeProcessing: true);
        });
        app.MapGet("/api/sessions/{name}/zip", (string name) =>
        {
            if (name == ActiveSessionName()) return Results.Conflict(new { message = "Session is still recording; stop it first." });
            var zip = SessionDownloads.BuildZip(SessionsRoot, name);
            if (zip == null) return Results.NotFound();
            return Results.Stream(zip, "application/zip", fileDownloadName: name + ".zip");
        });
        app.MapGet("/api/pair-qr.svg", () =>
        {
            var url = Urls.FirstOrDefault(u => !u.Contains("127.0.0.1")) ?? Urls.First();
            using var gen = new QRCodeGenerator();
            using var data = gen.CreateQrCode(url, QRCodeGenerator.ECCLevel.M);
            var svg = new SvgQRCode(data).GetGraphic(6);
            return Results.Text(svg, "image/svg+xml");
        });

        // Periodic status (levels, elapsed, cost) ~2x per second.
        _ = Task.Run(async () =>
        {
            while (true)
            {
                await Task.Delay(500);
                if (_clients.Count > 0) Broadcast("status", _s.Status());
            }
        });

        _app = app;
        await app.StartAsync();
        Urls.Add($"http://127.0.0.1:{_cfg.Port}/?t={Token}");
        foreach (var ip in lan) Urls.Add($"http://{ip}:{_cfg.Port}/?t={Token}");
    }

    static bool FixedEq(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));

    public void Broadcast(string type, object payload)
    {
        string msg;
        try { msg = $"event: {type}\ndata: {JsonSerializer.Serialize(payload, SessionController.Json)}\n\n"; }
        catch { return; }
        lock (_g) foreach (var c in _clients) c.Writer.TryWrite(msg);
    }

    public void PrintAccessInfo()
    {
        Console.WriteLine();
        Console.WriteLine("==================== DASHBOARD ====================");
        Console.WriteLine("Laptop browser : " + Urls[0]);
        var lanUrl = Urls.Skip(1).FirstOrDefault();
        if (lanUrl == null)
        {
            Console.WriteLine("Phone          : no private Wi-Fi/LAN IPv4 address found - connect the laptop to Wi-Fi (same network as the phone).");
        }
        else
        {
            foreach (var u in Urls.Skip(1)) Console.WriteLine("Phone (Wi-Fi)  : " + u);
            Console.WriteLine("Scan with your Android phone camera (same Wi-Fi network):");
            using var gen = new QRCodeGenerator();
            using var data = gen.CreateQrCode(lanUrl, QRCodeGenerator.ECCLevel.L);
            var ascii = new AsciiQRCode(data).GetGraphicSmall(drawQuietZones: true, invert: true);
            Console.WriteLine(ascii);
            Console.WriteLine("(If the phone cannot connect: allow DiscoveryCopilot through Windows Firewall for PRIVATE networks only, and make sure the Wi-Fi profile is 'Private'.)");
        }
        Console.WriteLine("The token in this URL is your session password; it changes every run. Keep it private.");
        Console.WriteLine("===================================================");
    }

    public async Task StopAsync() { if (_app != null) await _app.StopAsync(); }
}
