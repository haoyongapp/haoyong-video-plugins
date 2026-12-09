// A Microsoft Edge of the plugin's own (a new profile, deleted afterwards): headless for lists
// and links, a window for signing in. The kept cookies go in before a page loads and come back
// out after, so Douyin sees the same browser each time. Douyin's pages make their own (signed)
// requests; the JSON answers whose address matches Watch are handed to OnJson.
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using WebVideo;

namespace Douyin;

internal sealed class Edge : IAsyncDisposable
{
    private readonly Process _process;
    private readonly string _profile;
    private readonly Dictionary<string, string> _watched = new(); // requestId → path
    private readonly object _lock = new();
    private Cdp _cdp = null!;
    private string _session = "";

    public string UserAgent { get; }

    /// <summary>Which answers to read (by path, e.g. "/aweme/v1/web/tab/feed/").</summary>
    public Func<Uri, bool> Watch { get; set; } = _ => false;

    /// <summary>A watched answer: its path, and its JSON. Called on the receive loop.</summary>
    public event Action<string, JsonNode>? OnJson;
    /// <summary>A binary WebSocket message the page received (a live room's chat comes so).</summary>
    public event Action<byte[]>? OnSocketMessage;
    /// <summary>A WebSocket of the page closed.</summary>
    public event Action? OnSocketClosed;

    /// <summary>A watched request Douyin refused (403: its signature check, not ready yet).</summary>
    public int Refused;

    /// <summary>Douyin showed its "are you a robot" check.</summary>
    public volatile bool Verify;

    private Edge(Process process, string profile, string agent) { _process = process; _profile = profile; UserAgent = agent; }

    public bool Closed => _process.HasExited;

    /// <summary>The window is still open (Edge may keep running after its last window closes).</summary>
    public async Task<bool> HasWindowAsync()
    {
        if (_process.HasExited) return false;
        try
        {
            var all = await _cdp.Send("Target.getTargets", timeoutMs: 5000);
            return all.TryGetProperty("targetInfos", out var infos) && infos.EnumerateArray().Any(t => t.Str("type") == "page");
        }
        catch (Exception e) when (e is CdpException or TimeoutException or System.Net.WebSockets.WebSocketException or ObjectDisposedException) { return false; }
    }

    /// <summary>Starts Edge. <paramref name="window"/>: a window showing <paramref name="appUrl"/> (signing in), else headless.</summary>
    public static async Task<Edge> StartAsync(bool window = false, string? appUrl = null)
    {
        var browser = Browsers.Find() ?? throw new Failure("Microsoft Edge wasn't found. It is needed to look into web pages (it comes with Windows).");
        var agent = Browsers.UserAgent(browser);
        var profile = Path.Combine(Path.GetTempPath(), "haoyong-douyin-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(profile);
        var info = new ProcessStartInfo(browser) { UseShellExecute = false, CreateNoWindow = !window };
        foreach (var a in new[]
        {
            "--remote-debugging-port=0", "--user-data-dir=" + profile, "--no-first-run", "--no-default-browser-check",
            "--disable-extensions", "--disable-sync", "--mute-audio", "--lang=zh-CN", "--accept-lang=zh-CN,zh",
        }) info.ArgumentList.Add(a);
        if (window) { info.ArgumentList.Add("--window-size=1180,820"); info.ArgumentList.Add("--app=" + appUrl); }
        else
        {
            info.ArgumentList.Add("--headless=new");
            info.ArgumentList.Add("--window-size=1280,800");
            info.ArgumentList.Add("--autoplay-policy=no-user-gesture-required");
            info.ArgumentList.Add("--user-agent=" + agent);
            info.ArgumentList.Add("about:blank");
        }
        var process = Process.Start(info) ?? throw new Failure("Microsoft Edge didn't start.");
        var edge = new Edge(process, profile, agent);
        try
        {
            var socket = await Browsers.DevToolsAddress(profile, process, TimeSpan.FromSeconds(20)) ?? throw new Failure("Microsoft Edge didn't open its DevTools connection.");
            edge._cdp = new Cdp();
            await edge._cdp.ConnectAsync(socket, CancellationToken.None);
            edge._cdp.Event += edge.OnEvent;
            await edge.AttachAsync(create: !window);
            return edge;
        }
        catch { await edge.DisposeAsync(); throw; }
    }

    /// <summary>The page: a new one (headless), or the window's.</summary>
    private async Task AttachAsync(bool create)
    {
        string? target = null;
        if (create) target = (await _cdp.Send("Target.createTarget", w => w.WriteString("url", "about:blank"))).Str("targetId");
        else
            for (var i = 0; i < 50 && target is null; i++)
            {
                var all = await _cdp.Send("Target.getTargets");
                if (all.TryGetProperty("targetInfos", out var infos))
                    target = infos.EnumerateArray().FirstOrDefault(t => t.Str("type") == "page").Str("targetId");
                if (target is null) await Task.Delay(100);
            }
        if (target is null) throw new Failure("Microsoft Edge didn't open its DevTools connection.");
        var attached = await _cdp.Send("Target.attachToTarget", w => { w.WriteString("targetId", target); w.WriteBoolean("flatten", true); });
        _session = attached.Str("sessionId")!;
        await PrepareAsync(_session);
        await _cdp.Send("Page.enable", session: _session);
    }

    private static readonly string[] Blocked = ["*douyinvod.com*", "*douyincdn.com*", "*zjcdn.com*", "*.flv*", "*.m3u8*", "*douyinstatic.com*.mp4*"];
    private volatile bool _blocking;

    /// <summary>The page, and each frame and worker it starts (Douyin's pages fetch some lists
    /// from a worker): network watched, and what they start attached too.</summary>
    private async Task PrepareAsync(string session)
    {
        await _cdp.Send("Network.enable", w => { w.WriteNumber("maxTotalBufferSize", 200_000_000); w.WriteNumber("maxResourceBufferSize", 50_000_000); }, session);
        if (_blocking) await BlockAsync(session);
        try { await _cdp.Send("Target.setAutoAttach", w => { w.WriteBoolean("autoAttach", true); w.WriteBoolean("waitForDebuggerOnStart", true); w.WriteBoolean("flatten", true); }, session); }
        catch (CdpException) { }
        try { await _cdp.Send("Runtime.runIfWaitingForDebugger", session: session); } catch (CdpException) { }
    }

    private Task BlockAsync(string session) => _cdp.Send("Network.setBlockedURLs", w =>
    {
        w.WriteStartArray("urls");
        foreach (var u in Blocked) w.WriteStringValue(u);
        w.WriteEndArray();
    }, session);

    /// <summary>Video and live streams aren't fetched (the pages play them; nobody watches).</summary>
    public Task BlockMediaAsync() { _blocking = true; return BlockAsync(_session); }

    /// <summary>Debugging: a picture of the page (HAOYONG_DOUYIN_SHOT names the file).</summary>
    public async Task ShotAsync()
    {
        if (Environment.GetEnvironmentVariable("HAOYONG_DOUYIN_SHOT") is not { Length: > 0 } file) return;
        try { File.WriteAllBytes(file, Convert.FromBase64String((await _cdp.Send("Page.captureScreenshot", w => { w.WriteString("format", "jpeg"); w.WriteNumber("quality", 60); }, _session)).Str("data") ?? "")); }
        catch (Exception x) when (x is CdpException or TimeoutException or IOException or FormatException) { }
    }

    public Task NavigateAsync(string url) => _cdp.Send("Page.navigate", w => w.WriteString("url", url), _session, 30000);

    public async Task<string> EvaluateAsync(string expression)
    {
        try
        {
            var r = await _cdp.Send("Runtime.evaluate", w => { w.WriteString("expression", expression); w.WriteBoolean("returnByValue", true); w.WriteBoolean("awaitPromise", true); }, _session, 8000);
            var value = r.Obj("result");
            return value.TryGetProperty("value", out var v) ? v.ValueKind == JsonValueKind.String ? v.GetString()! : v.GetRawText() : "";
        }
        catch (Exception e) when (e is CdpException or TimeoutException) { return ""; }
    }

    /// <summary>Clicks (as a mouse does) where <paramref name="spotScript"/> says ("x,y"); false when it says "".</summary>
    public async Task<bool> ClickAsync(string spotScript)
    {
        if (await EvaluateAsync(spotScript) is not { Length: > 2 } spot || spot.Split(',') is not [var xs, var ys]
            || !double.TryParse(xs, System.Globalization.CultureInfo.InvariantCulture, out var x) || !double.TryParse(ys, System.Globalization.CultureInfo.InvariantCulture, out var y)) return false;
        foreach (var type in new[] { "mouseMoved", "mousePressed", "mouseReleased" })
            await _cdp.Send("Input.dispatchMouseEvent", w =>
            {
                w.WriteString("type", type); w.WriteNumber("x", x); w.WriteNumber("y", y); w.WriteString("button", type == "mouseMoved" ? "none" : "left"); w.WriteNumber("clickCount", type == "mouseMoved" ? 0 : 1);
            }, _session, 3000);
        return true;
    }

    /// <summary>Types <paramref name="text"/> where the page's focus is, then Enter.</summary>
    public async Task TypeAsync(string text)
    {
        await _cdp.Send("Input.insertText", w => w.WriteString("text", text), _session, 3000);
        await _cdp.Send("Input.dispatchKeyEvent", w => { w.WriteString("type", "keyDown"); w.WriteString("key", "Enter"); w.WriteString("code", "Enter"); w.WriteString("text", "\r"); w.WriteNumber("windowsVirtualKeyCode", 13); }, _session, 3000);
        await _cdp.Send("Input.dispatchKeyEvent", w => { w.WriteString("type", "keyUp"); w.WriteString("key", "Enter"); w.WriteString("code", "Enter"); w.WriteNumber("windowsVirtualKeyCode", 13); }, _session, 3000);
    }

    /// <summary>What a person would do to see more: close a sign-in prompt, the next video (↓),
    /// the wheel over the middle, and the page's longest list scrolled to its end. Without
    /// <paramref name="escape"/>, no Esc (it would close a list that opens over the page).</summary>
    public async Task NudgeAsync(bool escape = true)
    {
        try
        {
            // A visitor gets a sign-in prompt over the video that keeps the keys from it: its ✕.
            if (await ClickAsync(CloseScript))
            {
                Program.Debug("closing the sign-in prompt");
                await Task.Delay(300);
            }
            foreach (var (key, code) in escape ? new[] { ("Escape", 27), ("ArrowDown", 40) } : [("ArrowDown", 40)])
            {
                await _cdp.Send("Input.dispatchKeyEvent", w => { w.WriteString("type", "keyDown"); w.WriteString("key", key); w.WriteString("code", key); w.WriteNumber("windowsVirtualKeyCode", code); }, _session, 3000);
                await _cdp.Send("Input.dispatchKeyEvent", w => { w.WriteString("type", "keyUp"); w.WriteString("key", key); w.WriteString("code", key); w.WriteNumber("windowsVirtualKeyCode", code); }, _session, 3000);
            }
            await _cdp.Send("Input.dispatchMouseEvent", w =>
            {
                w.WriteString("type", "mouseWheel"); w.WriteNumber("x", 640); w.WriteNumber("y", 420); w.WriteNumber("deltaX", 0); w.WriteNumber("deltaY", 900);
            }, _session, 3000);
            await EvaluateAsync(ScrollScript);
        }
        catch (Exception e) when (e is CdpException or TimeoutException) { }
    }

    /// <summary>Where the sign-in prompt's ✕ is ("x,y"), or "": the box holding Douyin's QR
    /// sign-in, and the small thing nearest its top right corner.</summary>
    private const string CloseScript = """
        (() => {
          const label = [...document.querySelectorAll('div, p, span')].find(e => [...e.childNodes].some(n => n.nodeType === 3 && /扫码登录/.test(n.textContent)) && e.getBoundingClientRect().width > 0);
          if (!label) return '';
          const small = [...document.querySelectorAll('svg, button, i, span, div')].map(e => e.getBoundingClientRect())
            .filter(q => q.width >= 8 && q.width <= 48 && q.height >= 8 && q.height <= 48);
          let best = null;
          for (let box = label, up = 0; box && up < 8 && !best; box = box.parentElement, up++) {
            const r = box.getBoundingClientRect();
            if (r.width < 500) continue;
            let bestD = 1e9;
            for (const q of small) {
              const d = Math.hypot(r.right - (q.left + q.right) / 2, (q.top + q.bottom) / 2 - r.top);
              if (d < bestD && d < 90 && q.left > r.left + r.width / 2) { bestD = d; best = q; }
            }
          }
          return best ? Math.round((best.left + best.right) / 2) + ',' + Math.round((best.top + best.bottom) / 2) : '';
        })()
        """;

    private const string ScrollScript = """
        (() => {
          let best = document.scrollingElement, most = 0;
          for (const e of document.querySelectorAll('div, ul, main, section')) {
            const extra = e.scrollHeight - e.clientHeight;
            if (extra > most && e.clientHeight > 200 && getComputedStyle(e).overflowY !== 'visible') { most = extra; best = e; }
          }
          if (best) best.scrollTop = best.scrollHeight;
          window.scrollTo(0, document.body.scrollHeight);
          return most;
        })()
        """;

    // ---- cookies -----------------------------------------------------------------------------

    public async Task SetCookiesAsync(JsonArray cookies)
    {
        if (cookies.Count == 0) return;
        await _cdp.Send("Storage.setCookies", w =>
        {
            w.WriteStartArray("cookies");
            foreach (var c in cookies)
            {
                if (c?["name"]?.GetValue<string>() is not { Length: > 0 } name || c["value"]?.GetValue<string>() is not { } value) continue;
                w.WriteStartObject();
                w.WriteString("name", name);
                w.WriteString("value", value);
                w.WriteString("domain", c["domain"]?.GetValue<string>() ?? ".douyin.com");
                w.WriteString("path", c["path"]?.GetValue<string>() ?? "/");
                if (c["secure"]?.GetValue<bool>() == true) w.WriteBoolean("secure", true);
                if (c["httpOnly"]?.GetValue<bool>() == true) w.WriteBoolean("httpOnly", true);
                if (c["sameSite"]?.GetValue<string>() is { Length: > 0 } same) w.WriteString("sameSite", same);
                if (c["expires"]?.GetValue<double>() is { } expires and > 0) w.WriteNumber("expires", expires);
                w.WriteEndObject();
            }
            w.WriteEndArray();
        });
    }

    /// <summary>Removes the cookies named <paramref name="names"/> from Douyin's sites.</summary>
    public async Task DeleteCookiesAsync(params string[] names)
    {
        foreach (var name in names)
            foreach (var domain in new[] { ".douyin.com", "douyin.com", "www.douyin.com", "live.douyin.com" })
                try { await _cdp.Send("Network.deleteCookies", w => { w.WriteString("name", name); w.WriteString("domain", domain); }, _session, 5000); }
                catch (Exception x) when (x is CdpException or TimeoutException) { }
        if (Program.Debugging) Program.Debug("cookies left of those: " + (await CookiesAsync()).Count(c => names.Contains(c?["name"]?.GetValue<string>())));
    }

    /// <summary>The browser's Douyin cookies.</summary>
    public async Task<JsonArray> CookiesAsync()
    {
        var list = new JsonArray();
        JsonElement answer;
        try { answer = await _cdp.Send("Storage.getCookies", timeoutMs: 5000); }
        catch (Exception e) when (e is CdpException or TimeoutException or System.Net.WebSockets.WebSocketException) { return list; }
        if (!answer.TryGetProperty("cookies", out var all) || all.ValueKind != JsonValueKind.Array) return list;
        foreach (var c in all.EnumerateArray())
        {
            var domain = c.Str("domain") ?? "";
            if (!Links.IsDouyinHost(domain.TrimStart('.'))) continue;
            var o = new JsonObject { ["name"] = c.Str("name"), ["value"] = c.Str("value"), ["domain"] = domain, ["path"] = c.Str("path") ?? "/" };
            if (c.TryGetProperty("secure", out var s) && s.ValueKind == JsonValueKind.True) o["secure"] = true;
            if (c.TryGetProperty("httpOnly", out var h) && h.ValueKind == JsonValueKind.True) o["httpOnly"] = true;
            if (c.Str("sameSite") is { Length: > 0 } same) o["sameSite"] = same;
            if (c.Num("expires") is { } expires and > 0) o["expires"] = expires;
            list.Add((JsonNode)o);
        }
        return list;
    }

    // ---- watching answers --------------------------------------------------------------------

    private void OnEvent(string method, JsonElement p, string? session)
    {
        switch (method)
        {
            case "Target.attachedToTarget" when p.Str("sessionId") is { } child:
                Program.Debug("attached " + p.Obj("targetInfo").Str("type"));
                _ = PrepareAsync(child).ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                break;
            case "Network.requestWillBeSent":
            {
                // Douyin's pages load the check's scripts anyway; it is shown when the check asks
                // its server for a puzzle (captcha/get) or opens as a page or frame.
                var url = p.Obj("request").Str("url") ?? "";
                var asks = url.Contains("/captcha/get", StringComparison.OrdinalIgnoreCase)
                    || p.Str("type") == "Document" && url.Contains("captcha", StringComparison.OrdinalIgnoreCase) && !url.Contains("nocaptcha", StringComparison.OrdinalIgnoreCase);
                if (asks)
                {
                    if (!Verify) Program.Debug("verify check: " + Program.Where(url));
                    Verify = true;
                }
                break;
            }
            case "Network.responseReceived":
            {
                var response = p.Obj("response");
                if (response.Str("url") is not { } url || p.Str("requestId") is not { } id || !Uri.TryCreate(url, UriKind.Absolute, out var uri)) break;
                if (!Watch(uri))
                {
                    if (Program.Debugging && p.Str("type") is not ("Image" or "Script" or "Stylesheet" or "Font" or "Media") && Links.IsDouyinHost(uri.Host)) Program.Debug($"(other {response.Num("status")} {Program.Where(url)})");
                    break;
                }
                var status = response.Num("status") ?? 0;
                Program.Debug($"answer {status} {Program.Where(url)} ({response.Str("mimeType")}, {response.Obj("headers").Str("content-length") ?? response.Obj("headers").Str("Content-Length") ?? "?"} bytes)");
                if (status == 403) Interlocked.Increment(ref Refused);
                // Some answers (a person's videos) come as application/octet-stream, JSON all the same.
                if (status != 200 || (response.Str("mimeType") ?? "") is var mime && !mime.Contains("json") && !mime.Contains("octet-stream")) break;
                lock (_lock) _watched[session + "|" + id] = uri.AbsolutePath;
                break;
            }
            case "Network.webSocketCreated":
                Program.Debug("websocket " + Program.Where(p.Str("url") ?? ""));
                break;
            case "Network.webSocketClosed":
                OnSocketClosed?.Invoke();
                break;
            case "Network.webSocketFrameReceived" when OnSocketMessage is not null:
            {
                var frame = p.Obj("response");
                if (frame.Num("opcode") != 2 || frame.Str("payloadData") is not { } data) break;
                try { OnSocketMessage(Convert.FromBase64String(data)); }
                catch (FormatException) { }
                break;
            }
            case "Network.loadingFinished":
            {
                string? path;
                lock (_lock) { if (p.Str("requestId") is not { } id || !_watched.Remove(session + "|" + id, out path)) break; }
                var requestId = p.Str("requestId")!;
                var from = session;
                _ = Task.Run(async () =>
                {
                    try
                    {
                        var body = await _cdp.Send("Network.getResponseBody", w => w.WriteString("requestId", requestId), from, 15000);
                        var text = body.Str("body") ?? "";
                        if (body.TryGetProperty("base64Encoded", out var b) && b.ValueKind == JsonValueKind.True) text = Encoding.UTF8.GetString(Convert.FromBase64String(text));
                        if (text.Length == 0) { Program.Debug("body " + path + ": empty"); return; }
                        if (JsonNode.Parse(text) is { } json) OnJson?.Invoke(path!, json);
                    }
                    catch (Exception e) when (e is CdpException or TimeoutException or JsonException or FormatException or System.Net.WebSockets.WebSocketException)
                    {
                        Program.Debug("body " + path + ": " + e.Message);
                    }
                });
                break;
            }
        }
    }

    public async Task CloseAsync()
    {
        try { await _cdp.Send("Browser.close", timeoutMs: 3000); }
        catch (Exception e) when (e is CdpException or TimeoutException or System.Net.WebSockets.WebSocketException or ObjectDisposedException) { }
    }

    public async ValueTask DisposeAsync()
    {
        if (_cdp is not null) await _cdp.DisposeAsync();
        try { if (!_process.HasExited) _process.Kill(entireProcessTree: true); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        _process.WaitForExit(3000);
        for (var i = 0; i < 10 && Directory.Exists(_profile); i++)
        {
            try { Directory.Delete(_profile, recursive: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Thread.Sleep(300); }
        }
    }
}
