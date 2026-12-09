// web-video <page url>
// Opens the page in a headless Microsoft Edge (a fresh, empty profile, deleted afterwards),
// starts its videos (muted), and watches the page's network requests, in its frames too, over
// the DevTools protocol. Prints, in the shape `yt-dlp -J` prints, the best one it saw: an HLS
// master playlist, else a DASH manifest, else any HLS playlist, else the largest file a <video>
// loaded, with the headers it needs (the page as Referer, the browser's User-Agent, its cookies).
// HAOYONG_WEB_VIDEO_DEBUG=1 writes what it sees to stderr.
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using WebVideo;

Console.OutputEncoding = new UTF8Encoding(false);
Cdp.DebugLog = Program.Debug;
if (args is not [var page] || !Uri.TryCreate(page, UriKind.Absolute, out var pageUri) || pageUri.Scheme is not ("http" or "https"))
    return Program.Fail("usage: web-video <web page address>");
try { return await new Finder(pageUri).RunAsync(); }
catch (Exception e) when (e is CdpException or TimeoutException or System.Net.WebSockets.WebSocketException or IOException)
{
    Program.Debug(e.ToString());
    return Program.Fail("The browser stopped answering while looking into the page: ", e.Message);
}

internal static partial class Program
{
    public static readonly bool Debugging = Environment.GetEnvironmentVariable("HAOYONG_WEB_VIDEO_DEBUG") == "1";
    public static void Debug(string line) { if (Debugging) Console.Error.WriteLine("web-video: " + line); }
    /// <summary>The message (in the player's language, see Text) on stderr, where the player reads it.</summary>
    public static int Fail(string message, string detail = "") { Console.Error.WriteLine("ERROR: " + Text.T(message) + detail); return 1; }
}

/// <summary>A media request the page made.</summary>
internal sealed record Seen(string Url, string Kind, string? Mime, long Length, string? Referer, string Session, string RequestId)
{
    /// <summary>Lower is better: an HLS master playlist (every quality), a DASH manifest, an HLS playlist, a file.</summary>
    public int Rank => Kind switch { "hls-master" => 0, "dash" => 1, "hls" => 2, "video" => 3, _ => 4 };
}

internal sealed class Finder(Uri page)
{
    private const int LookSeconds = 25;        // at most, from the page starting to load
    private const int SettleMilliseconds = 2000; // after the first find, for a better one (a master playlist)

    private readonly Dictionary<string, (string Url, string Type, string? Referer)> _requests = new();
    private readonly List<Seen> _seen = new();
    private readonly HashSet<string> _sessions = new();
    private readonly object _lock = new();
    private string _pageSession = "";
    private string _agent = "";
    private volatile bool _loaded;
    private Cdp _cdp = null!;

    public async Task<int> RunAsync()
    {
        var browser = Browsers.Find();
        if (browser is null) return Program.Fail("Microsoft Edge wasn't found. It is needed to look into web pages (it comes with Windows).");
        _agent = Browsers.UserAgent(browser);
        var profile = Path.Combine(Path.GetTempPath(), "haoyong-web-video-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(profile);
        Process? process = null;
        try
        {
            process = Process.Start(new ProcessStartInfo(browser)
            {
                ArgumentList =
                {
                    "--headless=new", "--remote-debugging-port=0", "--user-data-dir=" + profile,
                    "--no-first-run", "--no-default-browser-check", "--disable-extensions", "--disable-sync",
                    "--mute-audio", "--autoplay-policy=no-user-gesture-required", "--window-size=1280,720",
                    "--user-agent=" + _agent, "about:blank",
                },
                UseShellExecute = false, CreateNoWindow = true,
            });
            if (process is null) return Program.Fail("Microsoft Edge didn't start.");
            var socket = await Browsers.DevToolsAddress(profile, process, TimeSpan.FromSeconds(15));
            if (socket is null) return Program.Fail("Microsoft Edge didn't open its DevTools connection.");
            await using (_cdp = new Cdp())
            {
                await _cdp.ConnectAsync(socket, CancellationToken.None);
                return await LookAsync();
            }
        }
        finally
        {
            try { if (process is { HasExited: false }) process.Kill(entireProcessTree: true); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            process?.WaitForExit(3000);
            for (var i = 0; i < 10 && Directory.Exists(profile); i++)
            {
                try { Directory.Delete(profile, recursive: true); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Thread.Sleep(300); }
            }
        }
    }

    private async Task<int> LookAsync()
    {
        _cdp.Event += OnEvent;
        var target = await _cdp.Send("Target.createTarget", w => w.WriteString("url", "about:blank"));
        var attached = await _cdp.Send("Target.attachToTarget", w => { w.WriteString("targetId", target.Str("targetId")); w.WriteBoolean("flatten", true); });
        _pageSession = attached.Str("sessionId")!;
        await Prepare(_pageSession);
        await _cdp.Send("Page.enable", session: _pageSession);
        var started = Stopwatch.StartNew();
        await _cdp.Send("Page.navigate", w => w.WriteString("url", page.AbsoluteUri), _pageSession, 30000);

        DateTime? firstFind = null;
        var nextPlay = TimeSpan.FromSeconds(1.5);
        while (started.Elapsed < TimeSpan.FromSeconds(LookSeconds))
        {
            await Task.Delay(250);
            lock (_lock)
                if (_seen.Count > 0 && firstFind is null) firstFind = DateTime.UtcNow;
            if (firstFind is { } f && DateTime.UtcNow - f > TimeSpan.FromMilliseconds(SettleMilliseconds)) break;
            // Start the page's videos (muted), in every frame, now and again: many start only when asked.
            if (started.Elapsed > nextPlay && (_loaded || started.Elapsed > TimeSpan.FromSeconds(6)))
            {
                nextPlay = started.Elapsed + TimeSpan.FromSeconds(2.5);
                string[] sessions;
                lock (_lock) sessions = [.. _sessions];
                foreach (var s in sessions) _cdp.Post("Runtime.evaluate", w => { w.WriteString("expression", PlayScript); w.WriteBoolean("userGesture", true); }, s);
            }
        }
        Program.Debug($"looked {started.Elapsed.TotalSeconds:F1} s, {_seen.Count} found");

        var best = await Best();
        if (best is null)
        {
            var drm = await Evaluate(_pageSession, "!!window.__haoyongDrm");
            return Program.Fail(drm == "true" || _protected ? "This page's video is protected (DRM), so it can't be played outside the site."
                : "No video was found on this page. It may need signing in, or start only after something on the page is clicked.");
        }
        return await Print(best);
    }

    /// <summary>Each page, frame and worker: network watched, the DRM marker added, frames inside it attached too.</summary>
    private async Task Prepare(string session)
    {
        lock (_lock) _sessions.Add(session);
        await _cdp.Send("Network.enable", session: session);
        try { await _cdp.Send("Page.addScriptToEvaluateOnNewDocument", w => w.WriteString("source", DrmMarker), session); } catch (CdpException) { } // workers have no Page
        await _cdp.Send("Target.setAutoAttach", w => { w.WriteBoolean("autoAttach", true); w.WriteBoolean("waitForDebuggerOnStart", true); w.WriteBoolean("flatten", true); }, session);
        try { await _cdp.Send("Runtime.runIfWaitingForDebugger", session: session); } catch (CdpException) { }
    }

    private void OnEvent(string method, JsonElement p, string? session)
    {
        switch (method)
        {
            case "Target.attachedToTarget" when p.Str("sessionId") is { } child:
                Program.Debug($"frame {p.Obj("targetInfo").Str("type")} {Short(p.Obj("targetInfo").Str("url"))}");
                _ = Prepare(child).ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                break;
            case "Page.loadEventFired" when session == _pageSession:
                _loaded = true;
                break;
            case "Network.requestWillBeSent":
            {
                var request = p.Obj("request");
                var url = request.Str("url");
                if (url is null || p.Str("requestId") is not { } id) break;
                var referer = request.Obj("headers").Str("Referer") ?? request.Obj("headers").Str("referer") ?? p.Str("documentURL");
                lock (_lock) _requests[session + "|" + id] = (url, p.Str("type") ?? "", referer);
                break;
            }
            case "Network.responseReceived":
            {
                var response = p.Obj("response");
                var url = response.Str("url");
                if (url is null || session is null || p.Str("requestId") is not { } id) break;
                if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) break;
                if ((response.Num("status") ?? 0) >= 400) break;
                var mime = (response.Str("mimeType") ?? "").ToLowerInvariant();
                var type = p.Str("type") ?? "";
                var path = new Uri(url).AbsolutePath.ToLowerInvariant();
                string? kind =
                    mime.Contains("mpegurl") || path.EndsWith(".m3u8") ? "hls"
                    : mime == "application/dash+xml" || path.EndsWith(".mpd") ? "dash"
                    : type == "Media" && (mime.StartsWith("video/") || mime.StartsWith("audio/") || IsVideoPath(path)) ? (mime.StartsWith("audio/") ? "audio" : "video")
                    : null;
                if (kind is null || IsAd(url)) break;
                long length = 0;
                var headers = response.Obj("headers");
                if (headers.ValueKind == JsonValueKind.Object)
                    foreach (var h in headers.EnumerateObject())
                        if (h.Name.Equals("content-range", StringComparison.OrdinalIgnoreCase) && h.Value.GetString() is { } range && range.LastIndexOf('/') is var slash and > 0)
                            long.TryParse(range[(slash + 1)..], out length);
                        else if (h.Name.Equals("content-length", StringComparison.OrdinalIgnoreCase) && length == 0)
                            long.TryParse(h.Value.GetString(), out length);
                string? referer;
                lock (_lock) referer = _requests.TryGetValue(session + "|" + id, out var r) ? r.Referer : null;
                Program.Debug($"saw {kind} {mime} {length} {Short(url)}");
                lock (_lock)
                    if (!_seen.Any(s => s.Url == url)) _seen.Add(new Seen(url, kind, mime, length, referer, session, id));
                break;
            }
        }
    }

    /// <summary>The best find: an HLS playlist is read to tell a master playlist (every quality) from one quality's.</summary>
    private bool _protected;

    private async Task<Seen?> Best()
    {
        List<Seen> seen;
        lock (_lock) seen = [.. _seen];
        var upgraded = new List<Seen>();
        foreach (var s in seen)
        {
            if (s.Kind is not ("hls" or "dash")) { upgraded.Add(s); continue; }
            try
            {
                var body = await _cdp.Send("Network.getResponseBody", w => w.WriteString("requestId", s.RequestId), s.Session, 5000);
                var text = body.Str("body") ?? "";
                if (body.TryGetProperty("base64Encoded", out var b64) && b64.ValueKind == JsonValueKind.True) text = Encoding.UTF8.GetString(Convert.FromBase64String(text));
                // A DASH manifest with ContentProtection (Widevine, PlayReady: Vimeo) is encrypted: the
                // player can't decrypt it, so it's left out (and, with nothing else, the page is "protected").
                if (s.Kind == "dash" && text.Contains("<ContentProtection", StringComparison.Ordinal)) { _protected = true; continue; }
                upgraded.Add(s.Kind == "hls" && text.Contains("#EXT-X-STREAM-INF") ? s with { Kind = "hls-master" } : s);
            }
            catch (Exception e) when (e is CdpException or TimeoutException or FormatException) { upgraded.Add(s); }
        }
        return upgraded.OrderBy(s => s.Rank).ThenByDescending(s => s.Length).FirstOrDefault();
    }

    private async Task<int> Print(Seen best)
    {
        var cookies = new List<string>();
        try
        {
            var all = await _cdp.Send("Network.getCookies", w => { w.WriteStartArray("urls"); w.WriteStringValue(best.Url); w.WriteEndArray(); }, best.Session);
            if (all.TryGetProperty("cookies", out var list) && list.ValueKind == JsonValueKind.Array)
                foreach (var c in list.EnumerateArray())
                    if (c.Str("name") is { } n && c.Str("value") is { } v) cookies.Add($"{n}={v}");
        }
        catch (CdpException) { }
        var title = await Evaluate(_pageSession, "document.title");
        var picture = await Evaluate(_pageSession, "(document.querySelector('meta[property=\"og:image\"],meta[name=\"twitter:image\"]')||{}).content||''");
        var durationText = await Evaluate(_pageSession, "Math.max(0,...[...document.querySelectorAll('video')].map(v=>isFinite(v.duration)?v.duration:0))");
        double.TryParse(durationText, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var duration);
        Program.Debug($"chose {best.Kind} {Short(best.Url)}");

        Console.WriteLine(Json.Text(w =>
        {
            w.WriteStartObject();
            w.WriteString("extractor", "web-video");
            w.WriteString("webpage_url", page.AbsoluteUri);
            if (!string.IsNullOrWhiteSpace(title)) w.WriteString("title", title.Trim());
            w.WriteString("url", best.Url);
            w.WriteString("protocol", best.Kind.StartsWith("hls") ? "m3u8_native" : best.Kind == "dash" ? "http_dash_segments" : "https");
            if (duration > 0 && !best.Kind.StartsWith("hls")) w.WriteNumber("duration", Math.Round(duration, 3));
            if (picture is { Length: > 0 } && Uri.TryCreate(page, picture, out var pic) && pic.Scheme is "http" or "https") w.WriteString("thumbnail", pic.AbsoluteUri);
            w.WriteStartObject("http_headers");
            w.WriteString("User-Agent", _agent);
            w.WriteString("Referer", best.Referer ?? page.AbsoluteUri);
            if (cookies.Count > 0) w.WriteString("Cookie", string.Join("; ", cookies));
            w.WriteEndObject();
            w.WriteEndObject();
        }));
        return 0;
    }

    private async Task<string> Evaluate(string session, string expression)
    {
        try
        {
            var r = await _cdp.Send("Runtime.evaluate", w => { w.WriteString("expression", expression); w.WriteBoolean("returnByValue", true); }, session, 5000);
            var value = r.Obj("result");
            return value.TryGetProperty("value", out var v) ? v.ValueKind == JsonValueKind.String ? v.GetString()! : v.GetRawText() : "";
        }
        catch (Exception e) when (e is CdpException or TimeoutException) { return ""; }
    }

    private static bool IsVideoPath(string path) =>
        path.EndsWith(".mp4") || path.EndsWith(".webm") || path.EndsWith(".m4v") || path.EndsWith(".mov") || path.EndsWith(".ogv") || path.EndsWith(".flv");

    /// <summary>Ad servers' videos (pre-rolls) are never the page's video.</summary>
    private static bool IsAd(string url)
    {
        var host = new Uri(url).Host;
        return host.Contains("doubleclick") || host.Contains("googlesyndication") || host.Contains("imasdk") || host.Contains("adservice")
            || host.Contains("adnxs") || host.Contains("springserve") || host.Contains("spotxchange") || url.Contains("/ads/", StringComparison.OrdinalIgnoreCase);
    }

    private static string Short(string? url) => url is null ? "" : url.Length > 90 ? url[..90] + "…" : url;

    /// <summary>Starts every video and audio element (muted); with none yet, clicks something that looks like a play button.</summary>
    private const string PlayScript = """
        (() => {
          const media = [...document.querySelectorAll('video, audio')];
          for (const m of media) { try { m.muted = true; const p = m.play(); if (p && p.catch) p.catch(() => {}); } catch (e) {} }
          if (!media.length) {
            const b = document.querySelector('[aria-label*="play" i], button[title*="play" i], [class*="play-button" i], [class*="playbutton" i], [class*="vjs-big-play" i], [class*="play" i][role="button"]');
            if (b) b.click();
          }
          return media.length;
        })()
        """;

    /// <summary>Marks a page whose video uses DRM (Widevine, PlayReady): its video can't be played
    /// elsewhere. Only giving a video its keys counts: many players merely ask whether DRM is there.</summary>
    private const string DrmMarker = """
        (() => {
          const P = window.HTMLMediaElement && HTMLMediaElement.prototype;
          const set = P && P.setMediaKeys;
          if (set) P.setMediaKeys = function (keys) { if (keys) window.__haoyongDrm = true; return set.apply(this, arguments); };
        })();
        """;
}
