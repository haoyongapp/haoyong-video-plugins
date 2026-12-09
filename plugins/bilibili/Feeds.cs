// bilibili-resolver --feed <popular|live|following> [cursor]   (the sidebar's Discover tab, windows/docs/plugins.md)
//
// Prints one page of a Bilibili list as {"items": [...], "next": "…"}:
//   popular    Bilibili's popular videos (热门)
//   live       live rooms broadcasting now, most watched first (直播)
//   following  the signed-in account's followed rooms that are live, then its followed
//              uploaders' new videos (我的关注); needs sign-in (--sign-in)
// The cursor is the "next" of the page before (a page number, or the feed's own offset).
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BilibiliResolver;

internal static class Feeds
{
    private const int PageSize = 20;
    private static readonly string Language = Environment.GetEnvironmentVariable("HAOYONG_LANGUAGE") ?? "en";

    public static async Task<int> RunAsync(HttpClient http, string feed, string cursor)
    {
        try
        {
            var (items, next) = feed switch
            {
                "popular" => await Popular(http, PageOf(cursor)),
                "live" => await Live(http, PageOf(cursor)),
                "following" => await Following(http, cursor),
                _ => throw new FeedException("no such list: " + feed),
            };
            var o = new JsonObject { ["items"] = new JsonArray(items.Cast<JsonNode>().ToArray()) };
            if (next is not null) o["next"] = next;
            Console.Out.Write(o.ToJsonString(new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
            return 0;
        }
        catch (FeedException e) { return Program.Fail(e.Message); }
        catch (HttpRequestException e) { return Program.Fail("Bilibili didn't answer: " + e.Message); }
        catch (TaskCanceledException) { return Program.Fail("Bilibili didn't answer in time"); }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException) { return Program.Fail("Bilibili's answer has changed: " + e.Message); }
    }

    private sealed class FeedException(string message) : Exception(message);

    private static int PageOf(string cursor) => int.TryParse(cursor, out var n) && n > 0 ? n : 1;

    // ---- the lists ---------------------------------------------------------------------------

    private static async Task<(List<JsonObject>, string?)> Popular(HttpClient http, int page)
    {
        var data = Data(await Get(http, $"https://api.bilibili.com/x/web-interface/popular?ps={PageSize}&pn={page}"));
        var items = new List<JsonObject>();
        foreach (var v in data["list"]?.AsArray() ?? [])
        {
            if (v?["bvid"]?.GetValue<string>() is not { Length: > 0 } bvid) continue;
            items.Add(Item(v["title"]?.GetValue<string>(), $"https://www.bilibili.com/video/{bvid}", Picture(v["pic"]?.GetValue<string>()),
                v["owner"]?["name"]?.GetValue<string>(), v["duration"]?.GetValue<double>(), live: false,
                v["stat"]?["view"]?.GetValue<long>() is { } views ? Views(views) : null));
        }
        var more = data["no_more"]?.GetValue<bool>() == false && items.Count > 0;
        return (items, more ? (page + 1).ToString(CultureInfo.InvariantCulture) : null);
    }

    private static async Task<(List<JsonObject>, string?)> Live(HttpClient http, int page)
    {
        var answer = await Get(http, $"https://api.live.bilibili.com/room/v1/area/getRoomList?platform=web&parent_area_id=0&page={page}&page_size={PageSize}&sort_type=online");
        Check(answer);
        var items = new List<JsonObject>();
        foreach (var r in answer["data"]?.AsArray() ?? [])
        {
            if (r?["roomid"]?.GetValue<long>() is not { } room) continue;
            items.Add(Item(r["title"]?.GetValue<string>(), $"https://live.bilibili.com/{room}",
                Picture(Str(r, "user_cover") ?? Str(r, "cover") ?? Str(r, "system_cover")),
                r["uname"]?.GetValue<string>(), null, live: true,
                r["online"]?.GetValue<long>() is { } online and > 0 ? Watching(online) : null));
        }
        return (items, items.Count >= PageSize ? (page + 1).ToString(CultureInfo.InvariantCulture) : null);
    }

    /// <summary>First page: followed rooms that are live, then videos; later pages: videos (the
    /// cursor is the feed's offset).</summary>
    private static async Task<(List<JsonObject>, string?)> Following(HttpClient http, string cursor)
    {
        if (!SignIn.IsSignedIn) throw new FeedException(Text("Sign in to Bilibili to see who you follow (Settings › Plugins › Sign In…)."));
        var items = new List<JsonObject>();
        if (cursor.Length == 0)
        {
            var rooms = await Get(http, "https://api.live.bilibili.com/xlive/web-ucenter/v1/xfetter/GetWebList?page=1&page_size=20");
            Check(rooms);
            foreach (var r in rooms["data"]?["rooms"]?.AsArray() ?? rooms["data"]?["list"]?.AsArray() ?? [])
            {
                if (r?["room_id"]?.GetValue<long>() is not { } room) continue;
                items.Add(Item(Str(r, "title"), $"https://live.bilibili.com/{room}",
                    Picture(Str(r, "cover_from_user") ?? Str(r, "keyframe") ?? Str(r, "cover") ?? Str(r, "face")),
                    Str(r, "uname"), null, live: true, null));
            }
        }
        var query = "https://api.bilibili.com/x/polymer/web-dynamic/v1/feed/all?type=video&timezone_offset=-480"
            + (cursor.Length > 0 ? "&offset=" + Uri.EscapeDataString(cursor) : "");
        var data = Data(await Get(http, query));
        foreach (var d in data["items"]?.AsArray() ?? [])
        {
            var modules = d?["modules"];
            var archive = modules?["module_dynamic"]?["major"]?["archive"];
            if (archive?["bvid"]?.GetValue<string>() is not { Length: > 0 } bvid) continue;
            items.Add(Item(Str(archive, "title"), $"https://www.bilibili.com/video/{bvid}", Picture(Str(archive, "cover")),
                Str(modules?["module_author"], "name"), Seconds(Str(archive, "duration_text")), live: false,
                Str(modules?["module_author"], "pub_time")));
        }
        var next = data["has_more"]?.GetValue<bool>() == true ? Str(data, "offset") : null;
        return (items, next);
    }

    // ---- items -------------------------------------------------------------------------------

    private static JsonObject Item(string? title, string url, string? picture, string? by, double? duration, bool live, string? detail)
    {
        var o = new JsonObject { ["title"] = Plain(title) ?? url, ["url"] = url, ["live"] = live };
        if (picture is not null) o["thumbnail"] = picture;
        if (Plain(by) is { } b) o["by"] = b;
        if (duration is > 0) o["duration"] = duration;
        if (detail is { Length: > 0 }) o["detail"] = detail;
        return o;
    }

    /// <summary>Bilibili's titles carry search highlights (&lt;em class="keyword"&gt;) and entities.</summary>
    private static string? Plain(string? text) =>
        text is null ? null : System.Net.WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Replace(text, "<[^>]+>", "")).Trim();

    /// <summary>A small JPEG of the picture (Bilibili scales on request): https, 16:9, 320 wide.</summary>
    private static string? Picture(string? url)
    {
        if (url is not { Length: > 0 }) return null;
        if (url.StartsWith("//", StringComparison.Ordinal)) url = "https:" + url;
        url = url.Replace("http://", "https://", StringComparison.OrdinalIgnoreCase);
        return url.Contains("hdslb.com", StringComparison.OrdinalIgnoreCase) && !url.Contains('@') ? url + "@320w_180h_1c.jpg" : url;
    }

    /// <summary>"12:34" or "1:02:03" in seconds.</summary>
    private static double? Seconds(string? text)
    {
        if (text is null) return null;
        double total = 0;
        foreach (var part in text.Split(':'))
        {
            if (!int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var n)) return null;
            total = total * 60 + n;
        }
        return total > 0 ? total : null;
    }

    private static string? Str(JsonNode? node, string name) =>
        node?[name] is JsonValue v && v.TryGetValue<string>(out var s) && s.Length > 0 ? s : null;

    // ---- the API -----------------------------------------------------------------------------

    private static async Task<JsonNode> Get(HttpClient http, string url) =>
        JsonNode.Parse(await http.GetStringAsync(url)) ?? throw new FeedException("Bilibili answered with nothing");

    private static void Check(JsonNode answer)
    {
        var code = answer["code"]?.GetValue<int>() ?? -1;
        if (code == -101) throw new FeedException(Text("Sign in to Bilibili to see who you follow (Settings › Plugins › Sign In…)."));
        if (code != 0) throw new FeedException($"Bilibili: {Str(answer, "message") ?? Str(answer, "msg") ?? "error"} ({code})");
    }

    private static JsonObject Data(JsonNode answer)
    {
        Check(answer);
        return answer["data"] as JsonObject ?? throw new FeedException("Bilibili answered without data");
    }

    // ---- words in the player's language --------------------------------------------------------

    private static string Views(long n) => Format(Language switch
    {
        "zh-Hans" => "{0}播放", "zh-Hant" => "{0}播放", "ja" => "{0} 回再生", "ko" => "조회수 {0}회",
        "de" => "{0} Aufrufe", "es" => "{0} visualizaciones", "fr" => "{0} vues", "pt" => "{0} visualizações", "ru" => "{0} просмотров",
        _ => "{0} views",
    }, n);

    private static string Watching(long n) => Format(Language switch
    {
        "zh-Hans" => "{0}人看过", "zh-Hant" => "{0}人看過", "ja" => "{0} 人が視聴", "ko" => "{0}명 시청",
        "de" => "{0} schauen zu", "es" => "{0} viendo", "fr" => "{0} spectateurs", "pt" => "{0} assistindo", "ru" => "{0} зрителей",
        _ => "{0} watching",
    }, n);

    private static string Format(string pattern, long n) => string.Format(CultureInfo.InvariantCulture, pattern, Short(n));

    /// <summary>A count the way people of the language say it: 1.2万 / 3.4億 / 5.6만, else 1.2K / 3.4M.</summary>
    private static string Short(long n)
    {
        static string One(double x) => x.ToString(x < 10 ? "0.#" : "0", CultureInfo.InvariantCulture);
        var (ten4, ten8) = Language switch
        {
            "zh-Hans" => ("万", "亿"), "zh-Hant" => ("萬", "億"), "ja" => ("万", "億"), "ko" => ("만", "억"), _ => ((string?)null, (string?)null),
        };
        if (ten4 is not null)
            return n >= 100_000_000 ? One(n / 1e8) + ten8 : n >= 10_000 ? One(n / 1e4) + ten4 : n.ToString(CultureInfo.InvariantCulture);
        return n >= 1_000_000 ? One(n / 1e6) + "M" : n >= 1_000 ? One(n / 1e3) + "K" : n.ToString(CultureInfo.InvariantCulture);
    }

    private static readonly Dictionary<string, Dictionary<string, string>> Texts = new()
    {
        ["Sign in to Bilibili to see who you follow (Settings › Plugins › Sign In…)."] = new()
        {
            ["de"] = "Melde dich bei Bilibili an, um zu sehen, wem du folgst (Einstellungen › Plug-ins › Anmelden…).",
            ["es"] = "Inicia sesión en Bilibili para ver a quién sigues (Configuración › Complementos › Iniciar sesión…).",
            ["fr"] = "Connectez-vous à Bilibili pour voir qui vous suivez (Paramètres › Plug-ins › Se connecter…).",
            ["ja"] = "フォロー中の人を見るには Bilibili にサインインしてください（設定 › プラグイン › サインイン…）。",
            ["ko"] = "팔로우 중인 사람을 보려면 Bilibili에 로그인하세요(설정 › 플러그인 › 로그인…).",
            ["pt"] = "Entre no Bilibili para ver quem você segue (Configurações › Plug-ins › Entrar…).",
            ["ru"] = "Войдите в Bilibili, чтобы видеть, на кого вы подписаны (Параметры › Плагины › Войти…).",
            ["zh-Hans"] = "登录 Bilibili 后才能看到你关注的内容（设置 › 插件 › 登录…）。",
            ["zh-Hant"] = "登入 Bilibili 後才能看到你關注的內容（設定 › 外掛程式 › 登入…）。",
        },
    };

    private static string Text(string english) =>
        Texts.TryGetValue(english, out var t) && t.TryGetValue(Language, out var s) ? s : english;
}
