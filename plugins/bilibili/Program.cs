// Bilibili link resolver for Haoyong Video (a community-style plugin, windows/docs/plugins.md).
//
//   bilibili-resolver <link>
//
// Prints what to play as the JSON `yt-dlp -J` prints: the best video and audio streams with the
// headers they need, title, length and picture. Bilibili hands each stream out on a main address
// and a few backups on other mirrors, each signed for its mirror; outside mainland China some
// mirrors refuse every request (403), so each address is tried and the first that answers is
// used. yt-dlp passes on only the main one, which is why its links failed about half the time.
// Also prints the danmaku (bullet comments) address under "danmaku", for players that show them.
//
// Signed in (bilibili-resolver --sign-in, SignIn.cs), it sends the account's cookies and Bilibili
// offers what the account may watch; without, up to 480p or 720p, depending on the video.

using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace BilibiliResolver;

internal static partial class Program
{
    internal const string UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";
    private const int MaxHeight = 2160;

    private static readonly CookieContainer Cookies = new();
    private static readonly HttpClient Http = new(new HttpClientHandler { CookieContainer = Cookies, AutomaticDecompression = DecompressionMethods.All })
    {
        Timeout = TimeSpan.FromSeconds(15),
    };

    private static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        Http.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
        Http.DefaultRequestHeaders.Referrer = new Uri("https://www.bilibili.com/");
        if (args is ["--sign-in"]) return await SignIn.RunAsync();
        if (args is ["--feed", var feed, ..] && args.Length <= 3)
        {
            SignIn.LoadInto(Cookies);
            await GetBuvid();
            return await Feeds.RunAsync(Http, feed, args.Length == 3 ? args[2] : "");
        }
        if (args is ["--live-danmaku", var room])
        {
            SignIn.LoadInto(Cookies);
            return await LiveDanmaku(room);
        }
        if (args.Length != 1) return Fail("usage: bilibili-resolver <link> | --sign-in | --feed <popular|live|following> [cursor] | --live-danmaku <live room link>");
        SignIn.LoadInto(Cookies);
        try
        {
            var json = await Resolve(args[0]);
            Console.Out.Write(json);
            return 0;
        }
        catch (ResolveException e) { return Fail(e.Message); }
        catch (HttpRequestException e) { return Fail("Bilibili didn't answer: " + e.Message); }
        catch (TaskCanceledException) { return Fail("Bilibili didn't answer in time"); }
    }

    internal static int Fail(string message)
    {
        Console.Error.WriteLine("ERROR: " + message);
        return 1;
    }

    private sealed class ResolveException(string message) : Exception(message);

    // ---- the link ----------------------------------------------------------------------------

    [GeneratedRegex(@"\b(BV[0-9A-Za-z]{10})\b")] private static partial Regex BvPattern();
    [GeneratedRegex(@"\bav(\d+)\b", RegexOptions.IgnoreCase)] private static partial Regex AvPattern();
    [GeneratedRegex(@"[?&]p=(\d+)")] private static partial Regex PagePattern();

    private static async Task<string> Resolve(string link)
    {
        if (!Uri.TryCreate(link, UriKind.Absolute, out var uri)) throw new ResolveException("not a link: " + link);
        // b23.tv short links: where they lead.
        if (uri.Host.EndsWith("b23.tv", StringComparison.OrdinalIgnoreCase))
        {
            using var r = await Http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead);
            uri = r.RequestMessage?.RequestUri ?? uri;
        }
        if (uri.Host.Equals("live.bilibili.com", StringComparison.OrdinalIgnoreCase)) return await ResolveLive(uri);
        var text = uri.ToString();
        if (text.Contains("/bangumi/", StringComparison.OrdinalIgnoreCase))
            throw new ResolveException("Bilibili series and films (bangumi) aren't supported, only videos (bilibili.com/video/…)");
        var bv = BvPattern().Match(text);
        var av = AvPattern().Match(uri.AbsolutePath);
        if (!bv.Success && !av.Success) throw new ResolveException("no video in this link (expected bilibili.com/video/BV…)");
        var page = PagePattern().Match(uri.Query) is { Success: true } p ? int.Parse(p.Groups[1].Value) : 1;

        await GetBuvid();
        var idQuery = bv.Success ? "bvid=" + bv.Groups[1].Value : "aid=" + av.Groups[1].Value;
        var view = Data(await GetJson("https://api.bilibili.com/x/web-interface/view?" + idQuery));
        var bvid = view["bvid"]?.GetValue<string>() ?? bv.Groups[1].Value;
        var pages = view["pages"]?.AsArray() ?? [];
        if (pages.Count == 0) throw new ResolveException("this video has no parts to play");
        var part = pages[Math.Clamp(page, 1, pages.Count) - 1]!;
        var cid = part["cid"]!.GetValue<long>();
        var title = view["title"]?.GetValue<string>() ?? bvid;
        if (pages.Count > 1 && part["part"]?.GetValue<string>() is { Length: > 0 } partName) title += " - " + partName;
        var duration = part["duration"]?.GetValue<double>() ?? view["duration"]?.GetValue<double>() ?? 0;
        var picture = view["pic"]?.GetValue<string>()?.Replace("http://", "https://");
        var pageUrl = $"https://www.bilibili.com/video/{bvid}" + (page > 1 ? $"?p={page}" : "");

        var play = Data(await GetJson("https://api.bilibili.com/x/player/wbi/playurl?" + await Signed(new()
        {
            ["bvid"] = bvid, ["cid"] = cid.ToString(), ["qn"] = "127", ["fnval"] = "4048", ["fnver"] = "0", ["fourk"] = "1",
        })));

        var headers = new Dictionary<string, string> { ["User-Agent"] = UserAgent, ["Referer"] = pageUrl };
        var formats = new List<JsonObject>();
        if (play["dash"] is JsonObject dash)
        {
            var video = await FirstReachable(Videos(dash), headers) ?? throw new ResolveException("none of Bilibili's mirrors would send the video");
            formats.Add(Format(video, headers, isVideo: true));
            if (await FirstReachable(Audios(dash), headers) is { } audio) formats.Add(Format(audio, headers, isVideo: false));
        }
        else if (play["durl"]?.AsArray() is { Count: > 0 } durl)
        {
            // Old videos: one file with both.
            var single = new Stream("durl", Addresses(durl[0]!), null, null, 0, 0, 0, 0);
            var url = await Reachable(single, headers) ?? throw new ResolveException("none of Bilibili's mirrors would send the video");
            return Output(title, duration, picture, pageUrl, headers, cid, [], url);
        }
        else throw new ResolveException("Bilibili offered nothing to play for this video");
        return Output(title, duration, picture, pageUrl, headers, cid, formats, null);
    }

    // ---- live rooms (live.bilibili.com/<room>) ------------------------------------------------

    [GeneratedRegex(@"^/(?:h5/)?(\d+)")] private static partial Regex RoomPattern();

    /// <summary>A live room broadcasting now: its FLV stream (H.264), else its HLS streams, from
    /// the first mirror that answers. FLV first: one connection that sends ~10 s at once and then
    /// keeps up. Bilibili's live HLS has 1-second pieces, each a request of its own; far from
    /// China (measured from North America: ~0.6 s a piece plus ~0.5 s for the playlist) they
    /// arrived slower than they play, and the room kept stopping to buffer.</summary>
    private static async Task<string> ResolveLive(Uri uri)
    {
        if (RoomPattern().Match(uri.AbsolutePath) is not { Success: true } m) throw new ResolveException("no live room in this link (expected live.bilibili.com/<room>)");
        await GetBuvid();
        var init = Data(await GetJson("https://api.live.bilibili.com/room/v1/Room/room_init?id=" + m.Groups[1].Value));
        var room = init["room_id"]?.GetValue<long>() ?? long.Parse(m.Groups[1].Value);
        if (init["live_status"]?.GetValue<int>() != 1) throw new ResolveException(WebVideo.Text.T("This live room isn't broadcasting now."));
        var info = Data(await GetJson($"https://api.live.bilibili.com/room/v1/Room/get_info?room_id={room}"));
        var title = info["title"]?.GetValue<string>() is { Length: > 0 } t ? t : $"live.bilibili.com/{room}";
        var cover = (info["user_cover"]?.GetValue<string>() ?? info["keyframe"]?.GetValue<string>())?.Replace("http://", "https://");

        var play = Data(await GetJson($"https://api.live.bilibili.com/xlive/web-room/v2/index/getRoomPlayInfo?room_id={room}&protocol=0,1&format=0,1,2&codec=0,1&qn=10000&platform=web&ptype=8"));
        var headers = new Dictionary<string, string> { ["User-Agent"] = UserAgent, ["Referer"] = "https://live.bilibili.com/" };
        var candidates = new List<(int Rank, List<string> Urls)>();
        foreach (var s in play["playurl_info"]?["playurl"]?["stream"]?.AsArray() ?? [])
            foreach (var f in s?["format"]?.AsArray() ?? [])
                foreach (var c in f?["codec"]?.AsArray() ?? [])
                {
                    var protocol = s!["protocol_name"]?.GetValue<string>();
                    var format = f!["format_name"]?.GetValue<string>();
                    var codec = c!["codec_name"]?.GetValue<string>();
                    var kind = (protocol, format) switch { ("http_stream", "flv") => 0, ("http_hls", "fmp4") => 1, ("http_hls", "ts") => 2, _ => -1 };
                    var path = c["base_url"]?.GetValue<string>();
                    if (path is null || kind < 0) continue;
                    var rank = kind + (codec == "avc" ? 0 : 10); // H.264 before HEVC
                    var urls = (c["url_info"]?.AsArray() ?? []).Where(u => u is not null)
                        .Select(u => u!["host"]?.GetValue<string>() + path + u["extra"]?.GetValue<string>())
                        .Where(u => u.StartsWith("https://", StringComparison.Ordinal) || u.StartsWith("http://", StringComparison.Ordinal)).ToList();
                    if (urls.Count > 0) candidates.Add((rank, urls));
                }
        foreach (var (_, urls) in candidates.OrderBy(x => x.Rank).Take(3))
        {
            if (await Reachable(new Stream("live", urls, null, null, 0, 0, 0, 0), headers) is not { } url) continue;
            var o = new JsonObject
            {
                ["extractor"] = "bilibili:live", ["title"] = title, ["is_live"] = true, ["url"] = url,
                ["webpage_url"] = $"https://live.bilibili.com/{room}", ["http_headers"] = Headers(headers),
            };
            if (cover is { Length: > 0 }) o["thumbnail"] = cover;
            return o.ToJsonString(new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        }
        throw new ResolveException(candidates.Count == 0 ? "Bilibili offered no stream for this live room" : "none of Bilibili's mirrors would send the live stream");
    }

    // ---- streams -----------------------------------------------------------------------------

    private sealed record Stream(string Id, List<string> Urls, string? VideoCodec, string? AudioCodec, int Width, int Height, double Fps, long Bandwidth)
    {
        public string? ChosenUrl { get; set; }
    }

    private static List<string> Addresses(JsonNode s)
    {
        var list = new List<string>();
        foreach (var key in new[] { "baseUrl", "base_url", "url" })
            if (s[key]?.GetValue<string>() is { Length: > 0 } u && !list.Contains(u)) list.Add(u);
        foreach (var key in new[] { "backupUrl", "backup_url" })
            if (s[key] is JsonArray backups)
                foreach (var b in backups)
                    if (b?.GetValue<string>() is { Length: > 0 } u && !list.Contains(u)) list.Add(u);
        return list.OrderBy(Akamai).ToList(); // stable: Bilibili's order otherwise
    }

    /// <summary>Tallest first (up to 4K); at the same height H.264, then HEVC, then AV1 (the
    /// player decodes all three; H.264 works on every PC).</summary>
    private static IEnumerable<Stream> Videos(JsonObject dash) =>
        (dash["video"]?.AsArray() ?? [])
            .Where(v => v is not null)
            .Select(v => new Stream(
                v!["id"]?.ToString() ?? "v", Addresses(v), v["codecs"]?.GetValue<string>() ?? "", "none",
                v["width"]?.GetValue<int>() ?? 0, v["height"]?.GetValue<int>() ?? 0,
                double.TryParse(v["frameRate"]?.GetValue<string>() ?? v["frame_rate"]?.GetValue<string>(), System.Globalization.CultureInfo.InvariantCulture, out var f) ? f : 0,
                v["bandwidth"]?.GetValue<long>() ?? 0))
            .Where(v => v.Height <= MaxHeight && v.Urls.Count > 0)
            .OrderByDescending(v => v.Height)
            .ThenBy(v => v.VideoCodec!.StartsWith("avc") ? 0 : v.VideoCodec.StartsWith("hev") || v.VideoCodec.StartsWith("hvc") ? 1 : 2)
            .ThenByDescending(v => v.Bandwidth);

    /// <summary>Best first: lossless (FLAC) and Dolby when offered (they need sign-in), then by bit rate.</summary>
    private static IEnumerable<Stream> Audios(JsonObject dash)
    {
        var premium = new List<JsonNode>();
        if (dash["flac"]?["audio"] is JsonObject flac) premium.Add(flac);
        if (dash["dolby"]?["audio"] is JsonArray dolby) premium.AddRange(dolby.OfType<JsonNode>());
        var regular = (dash["audio"]?.AsArray() ?? []).OfType<JsonNode>();
        static Stream Of(JsonNode a) => new(a["id"]?.ToString() ?? "a", Addresses(a), "none", a["codecs"]?.GetValue<string>() ?? "",
            0, 0, 0, a["bandwidth"]?.GetValue<long>() ?? 0);
        return premium.Select(Of).OrderByDescending(s => s.Bandwidth)
            .Concat(regular.Select(Of).OrderByDescending(s => s.Bandwidth))
            .Where(s => s.Urls.Count > 0);
    }

    /// <summary>The first stream (best first) with an address that answers; at most a few tried.</summary>
    private static async Task<Stream?> FirstReachable(IEnumerable<Stream> streams, Dictionary<string, string> headers)
    {
        foreach (var s in streams.Take(4))
            if (await Reachable(s, headers) is { } url) { s.ChosenUrl = url; return s; }
        return null;
    }

    /// <summary>All of a stream's addresses asked at once for their first byte; the earliest in
    /// Bilibili's order that sends it wins.</summary>
    private static async Task<string?> Reachable(Stream s, Dictionary<string, string> headers)
    {
        var probes = s.Urls.Select(async url =>
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(0, 0);
                request.Headers.Referrer = new Uri(headers["Referer"]);
                using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel.Token);
                return response.IsSuccessStatusCode;
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return false; }
        }).ToList();
        var answers = await Task.WhenAll(probes);
        if (Environment.GetEnvironmentVariable("BILIBILI_RESOLVER_DEBUG") is { Length: > 0 })
            for (var i = 0; i < answers.Length; i++)
                Console.Error.WriteLine($"probe {s.Id} {new Uri(s.Urls[i]).Host}: {(answers[i] ? "answers" : "refused")}");
        for (var i = 0; i < answers.Length; i++)
            if (answers[i]) return s.Urls[i];
        return null;
    }

    /// <summary>Bilibili's Akamai mirror answers browsers and curl but refuses ffmpeg (403; its
    /// bot screening goes by how the connection looks), so players built on ffmpeg or mpv fail
    /// on it. Its addresses go last: used only when no other mirror answers.</summary>
    private static bool Akamai(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Host.Contains("akamai", StringComparison.OrdinalIgnoreCase);

    private static JsonObject Format(Stream s, Dictionary<string, string> headers, bool isVideo)
    {
        var f = new JsonObject
        {
            ["format_id"] = s.Id, ["url"] = s.ChosenUrl, ["protocol"] = "https",
            ["vcodec"] = isVideo ? s.VideoCodec : "none", ["acodec"] = isVideo ? "none" : s.AudioCodec,
            ["http_headers"] = Headers(headers),
        };
        if (isVideo) { f["width"] = s.Width; f["height"] = s.Height; if (s.Fps > 0) f["fps"] = s.Fps; }
        if (s.Bandwidth > 0) f["tbr"] = Math.Round(s.Bandwidth / 1000.0, 1);
        return f;
    }

    private static JsonObject Headers(Dictionary<string, string> h)
    {
        var o = new JsonObject();
        foreach (var (k, v) in h) o[k] = v;
        return o;
    }

    private static string Output(string title, double duration, string? picture, string pageUrl, Dictionary<string, string> headers,
        long cid, List<JsonObject> formats, string? singleUrl)
    {
        var o = new JsonObject
        {
            ["extractor"] = "bilibili", ["title"] = title, ["duration"] = duration, ["webpage_url"] = pageUrl,
            ["http_headers"] = Headers(headers),
            // Bullet comments (XML, Bilibili's format), for players that draw them.
            ["danmaku"] = new JsonArray(new JsonObject { ["url"] = $"https://comment.bilibili.com/{cid}.xml", ["format"] = "bilibili-xml" }),
        };
        if (picture is not null) o["thumbnail"] = picture;
        if (singleUrl is not null) o["url"] = singleUrl;
        else o["requested_formats"] = new JsonArray(formats.Cast<JsonNode>().ToArray());
        return o.ToJsonString(new JsonSerializerOptions { WriteIndented = false, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    }

    // ---- the API -----------------------------------------------------------------------------

    private static async Task<JsonNode> GetJson(string url)
    {
        var text = await Http.GetStringAsync(url);
        return JsonNode.Parse(text) ?? throw new ResolveException("Bilibili answered with nothing");
    }

    /// <summary>The answer's "data", or Bilibili's own reason it refused (region, removed, …).</summary>
    private static JsonObject Data(JsonNode answer)
    {
        var code = answer["code"]?.GetValue<int>() ?? -1;
        if (code != 0)
        {
            var message = answer["message"]?.GetValue<string>() ?? "error";
            throw new ResolveException(code switch
            {
                -404 or 62002 or 62004 => $"this video doesn't exist or isn't public (Bilibili: {message})",
                -10403 or 6002003 => $"this video can't be watched from your region (Bilibili: {message})",
                -352 or -412 => $"Bilibili turned the request away; try again later (Bilibili: {message})",
                _ => $"Bilibili: {message} ({code})",
            });
        }
        return answer["data"] as JsonObject ?? throw new ResolveException("Bilibili answered without data");
    }

    /// <summary>The browser ID cookie (buvid3) Bilibili expects; without it some answers are refused.</summary>
    private static async Task GetBuvid()
    {
        try
        {
            var d = (await GetJson("https://api.bilibili.com/x/frontend/finger/spi"))["data"];
            var site = new Uri("https://bilibili.com");
            if (d?["b_3"]?.GetValue<string>() is { Length: > 0 } b3) Cookies.Add(site, new Cookie("buvid3", b3, "/", ".bilibili.com"));
            if (d?["b_4"]?.GetValue<string>() is { Length: > 0 } b4) Cookies.Add(site, new Cookie("buvid4", b4, "/", ".bilibili.com"));
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException) { }
    }

    // WBI signing (the playurl API wants it): two keys from /nav mixed by a fixed table, then
    // w_rid = MD5(sorted query + mixed key).
    private static readonly int[] MixinTable =
    [
        46, 47, 18, 2, 53, 8, 23, 32, 15, 50, 10, 31, 58, 3, 45, 35, 27, 43, 5, 49, 33, 9, 42, 19, 29, 28, 14, 39, 12, 38, 41, 13,
        37, 48, 7, 16, 24, 55, 40, 61, 26, 17, 0, 1, 60, 51, 30, 4, 22, 25, 54, 21, 56, 59, 6, 63, 57, 62, 11, 36, 20, 34, 44, 52,
    ];

    private static async Task<string> Signed(SortedDictionary<string, string> query)
    {
        // /nav answers code -101 (not signed in) but still carries the keys.
        var nav = await GetJson("https://api.bilibili.com/x/web-interface/nav");
        var img = nav["data"]?["wbi_img"];
        static string Key(string? url) => url is null ? "" : Path.GetFileNameWithoutExtension(new Uri(url).AbsolutePath);
        var raw = Key(img?["img_url"]?.GetValue<string>()) + Key(img?["sub_url"]?.GetValue<string>());
        if (raw.Length < 64) throw new ResolveException("Bilibili didn't send its signing keys");
        var mixin = new string(MixinTable.Select(i => raw[i]).ToArray())[..32];
        query["wts"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
        var text = string.Join("&", query.Select(kv => Uri.EscapeDataString(kv.Key) + "=" + Uri.EscapeDataString(new string(kv.Value.Where(c => !"!'()*".Contains(c)).ToArray()))));
        var rid = Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(text + mixin)));
        return text + "&w_rid=" + rid;
    }
}
