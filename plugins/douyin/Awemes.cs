// Douyin's video records ("aweme") and live room records, as its pages receive them, into what
// the player reads: a list item, and the `yt-dlp -J`-shaped output for playing.
using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Douyin;

internal static partial class Awemes
{
    public const string VideoReferer = "https://www.douyin.com/";
    public const string LiveReferer = "https://live.douyin.com/";

    public static string? Id(JsonNode a) => Str(a, "aweme_id");

    /// <summary>A photo album (images, maybe music), not a video.</summary>
    public static bool IsAlbum(JsonNode a) =>
        a["images"] is JsonArray { Count: > 0 } || (Long(a, "aweme_type") is 2 or 68 or 150);

    public static bool IsAd(JsonNode a) => a["is_ads"] is JsonValue ads && ads.TryGetValue<bool>(out var isAd) && isAd || a["raw_ad_data"] is JsonValue { } v && v.ToString().Length > 2;

    /// <summary>A list row for a video (null for albums, ads and posts without a stream).</summary>
    public static JsonObject? Item(JsonNode a)
    {
        if (Id(a) is not { } id || IsAlbum(a) || IsAd(a) || Best(a) is null) return null;
        var o = new JsonObject { ["title"] = Title(a, id), ["url"] = Links.Video(id), ["live"] = false };
        if ((Picture(a["video"]?["cover"]) ?? Picture(a["video"]?["origin_cover"])) is { } picture) o["thumbnail"] = picture;
        if (Str(a["author"], "nickname") is { } by) o["by"] = by;
        if (Str(a["author"], "sec_uid") is { } uploader && Links.IsSecUid(uploader))
        {
            o["by_feed"] = UserFeed + uploader; // "More from …"
            if (Program.AppFeatures.Contains("actions"))
                o["actions"] = new JsonArray((JsonNode)new JsonObject { ["title"] = Words.T("Uploader's page on Douyin"), ["open"] = Links.User(uploader) });
        }
        if (Seconds(a) is { } d) o["duration"] = d;
        if (Long(a["statistics"], "digg_count") is var likes and > 0) o["detail"] = Words.Likes(likes);
        return o;
    }

    /// <summary>The list of a person's videos: "user:" and their sec_uid.</summary>
    public const string UserFeed = "user:";

    /// <summary>A list row for a person (someone followed): choosing it shows their videos.</summary>
    public static JsonObject? Person(JsonNode u)
    {
        if (Str(u, "sec_uid") is not { } secUid || !Links.IsSecUid(secUid)) return null;
        var name = Str(u, "nickname") ?? Str(u, "unique_id") ?? secUid;
        var o = new JsonObject { ["title"] = name, ["url"] = Links.User(secUid), ["feed"] = UserFeed + secUid };
        if ((Picture(u["avatar_thumb"]) ?? Picture(u["avatar_medium"]) ?? Picture(u["avatar_larger"])) is { } picture) o["thumbnail"] = picture;
        var detail = new List<string>();
        if (Long(u, "live_status") == 1 || Long(u, "room_id") > 0 && Long(u, "live_status") != 0) detail.Add(Words.T("Live now"));
        if (Long(u, "follower_count") is var fans and > 0) detail.Add(Words.Followers(fans));
        if (Long(u, "aweme_count") is var videos and > 0) detail.Add(Words.Videos(videos));
        if (detail.Count > 0) o["detail"] = string.Join(" · ", detail);
        return o;
    }

    /// <summary>What to play for a video, as `yt-dlp -J` prints it, with when its addresses expire.</summary>
    public static JsonObject? Output(JsonNode a, string agent)
    {
        if (Id(a) is not { } id || Best(a) is not { } best) return null;
        var o = new JsonObject
        {
            ["extractor"] = "douyin", ["id"] = id, ["title"] = Title(a, id), ["webpage_url"] = Links.Video(id),
            ["url"] = best.Urls[0], ["ext"] = "mp4", ["protocol"] = "https",
            ["urls"] = new JsonArray(best.Urls.Select(u => (JsonNode)u).ToArray()), // the mirrors, tried in turn (not part of yt-dlp's)
            ["http_headers"] = new JsonObject { ["User-Agent"] = agent, ["Referer"] = VideoReferer },
            ["expires"] = best.Expires,
        };
        if (best.Width > 0) { o["width"] = best.Width; o["height"] = best.Height; }
        if (Seconds(a) is { } d) o["duration"] = d;
        if ((Picture(a["video"]?["origin_cover"]) ?? Picture(a["video"]?["cover"])) is { } picture) o["thumbnail"] = picture;
        if (Str(a["author"], "nickname") is { } by) o["uploader"] = by;
        return o;
    }

    private const int MaxShortSide = 1080;

    private sealed record Stream(List<string> Urls, int Width, int Height, bool Hevc, long BitRate, long Expires);

    /// <summary>The tallest stream up to 1080p (H.264 before HEVC at the same height; every PC decodes H.264),
    /// from the video's offered bit rates (MP4s with sound), else its play address.</summary>
    private static Stream? Best(JsonNode a)
    {
        var video = a["video"];
        if (video is null) return null;
        var streams = new List<Stream>();
        foreach (var b in video["bit_rate"]?.AsArray() ?? [])
        {
            if (b is null) continue;
            var format = Str(b, "format");
            if (format is not (null or "mp4")) continue; // "dash": video only
            var play = b["play_addr"];
            var urls = Urls(play);
            if (urls.Count == 0) continue;
            streams.Add(new Stream(urls, Int(play, "width"), Int(play, "height"), Long(b, "is_h265") == 1,
                Long(b, "bit_rate"), Expiry(urls)));
        }
        if (streams.Count == 0 && Urls(video["play_addr"]) is { Count: > 0 } plain)
            streams.Add(new Stream(plain, Int(video, "width"), Int(video, "height"), false, 0, Expiry(plain)));
        // Up to 1080p (short side): 4K files are several times larger, and flicking through videos
        // from far away has to start each at once.
        return streams.OrderBy(s => Math.Min(s.Width, s.Height) > MaxShortSide ? 1 : 0).ThenByDescending(s => Math.Min(s.Width, s.Height)).ThenBy(s => s.Hevc).ThenByDescending(s => s.BitRate).FirstOrDefault();
    }

    private static List<string> Urls(JsonNode? play) =>
        (play?["url_list"]?.AsArray() ?? []).Select(u => u?.GetValue<string>()).OfType<string>()
            .Where(u => u.StartsWith("https://", StringComparison.Ordinal) || u.StartsWith("http://", StringComparison.Ordinal))
            .Select(u => u.Replace("http://", "https://", StringComparison.Ordinal)).Distinct().ToList();

    [GeneratedRegex(@"^/[0-9a-f]{32}/([0-9a-f]{8})/")] private static partial Regex ExpiryPath();
    [GeneratedRegex(@"[?&](?:x-expires|expire)=(\d{10})")] private static partial Regex ExpiryQuery();

    /// <summary>When the addresses stop working: their CDN's expiry (a hex time in the path, or
    /// x-expires); 2 hours from now when they don't say.</summary>
    private static long Expiry(List<string> urls)
    {
        long soonest = long.MaxValue;
        foreach (var u in urls)
        {
            var uri = new Uri(u);
            if (ExpiryPath().Match(uri.AbsolutePath) is { Success: true } p) soonest = Math.Min(soonest, long.Parse(p.Groups[1].Value, NumberStyles.HexNumber));
            else if (ExpiryQuery().Match(uri.Query) is { Success: true } q) soonest = Math.Min(soonest, long.Parse(q.Groups[1].Value));
        }
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return soonest == long.MaxValue || soonest < now || soonest > now + 7 * 86400 ? now + 7200 : soonest;
    }

    // ---- live rooms --------------------------------------------------------------------------

    /// <summary>A list row for a live room (its web id is the address: live.douyin.com/&lt;id&gt;).</summary>
    public static JsonObject? RoomItem(JsonNode room)
    {
        var rid = Str(room["owner"], "web_rid") ?? Str(room, "web_rid");
        if (rid is null) return null;
        var by = Str(room["owner"], "nickname");
        var o = new JsonObject { ["title"] = Str(room, "title") ?? by ?? Links.Room(rid), ["url"] = Links.Room(rid), ["live"] = true };
        if (Picture(room["cover"]) is { } picture) o["thumbnail"] = picture;
        if (by is not null) o["by"] = by;
        var watching = Str(room["room_view_stats"], "display_value") ?? Str(room["stats"], "user_count_str") ?? Str(room, "user_count_str");
        if (watching is { Length: > 0 }) o["detail"] = Words.Watching(watching);
        return o;
    }

    /// <summary>A broadcasting room's stream: the original-quality FLV (one connection, keeps up
    /// from far away), else the best FLV, else HLS.</summary>
    public static string? LiveStream(JsonNode room)
    {
        var s = room["stream_url"];
        if (s is null) return null;
        try
        {
            if (Str(s["live_core_sdk_data"]?["pull_data"], "stream_data") is { } text && JsonNode.Parse(text)?["data"] is JsonObject data)
                foreach (var q in new[] { "origin", "uhd", "hd", "sd" })
                    if (Str(data[q]?["main"], "flv") is { } flv && IsWeb(flv)) return flv;
        }
        catch (System.Text.Json.JsonException) { }
        foreach (var map in new[] { "flv_pull_url", "hls_pull_url_map" })
            foreach (var q in new[] { "FULL_HD1", "HD1", "SD1", "SD2" })
                if (Str(s[map], q) is { } u && IsWeb(u)) return u;
        return Str(s, "hls_pull_url") is { } hls && IsWeb(hls) ? hls : null;
    }

    private static bool IsWeb(string u) => u.StartsWith("https://", StringComparison.Ordinal) || u.StartsWith("http://", StringComparison.Ordinal);

    // ---- bits --------------------------------------------------------------------------------

    private static string Title(JsonNode a, string id)
    {
        var text = (Str(a, "desc") ?? Str(a, "caption") ?? "").ReplaceLineEndings(" ").Trim();
        return text.Length > 0 ? text : "抖音 " + id;
    }

    /// <summary>Milliseconds in Douyin's records.</summary>
    private static double? Seconds(JsonNode a)
    {
        var ms = Long(a["video"], "duration") is var v and > 0 ? v : Long(a, "duration");
        return ms > 0 ? Math.Round(ms / 1000.0, 3) : null;
    }

    /// <summary>A picture's address: a JPEG or PNG when offered (the player prefers them), else the first.</summary>
    public static string? Picture(JsonNode? picture)
    {
        var urls = Urls(picture);
        return urls.FirstOrDefault(u => new Uri(u).AbsolutePath is var p && (p.EndsWith(".jpeg") || p.EndsWith(".jpg") || p.EndsWith(".png"))) ?? urls.FirstOrDefault();
    }

    private static int Int(JsonNode? node, string name) => (int)Long(node, name);

    /// <summary>A number Douyin may send as a number or as text; 0 when missing.</summary>
    public static long Long(JsonNode? node, string name) =>
        node?[name] is not JsonValue v ? 0
        : v.TryGetValue<long>(out var l) ? l
        : v.TryGetValue<double>(out var d) ? (long)d
        : v.TryGetValue<string>(out var s) && long.TryParse(s, out var p) ? p : 0;

    public static string? Str(JsonNode? node, string name) =>
        node?[name] is JsonValue v && v.TryGetValue<string>(out var s) && s.Length > 0 ? s : null;
}
