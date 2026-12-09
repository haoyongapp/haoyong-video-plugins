// Douyin's addresses: which video or live room a link is.
using System.Text.RegularExpressions;

namespace Douyin;

internal static partial class Links
{
    public const string Home = "https://www.douyin.com/";
    public const string Recommended = "https://www.douyin.com/?recommend=1&from_nav=1";
    public const string Following = "https://www.douyin.com/follow?from_nav=1";
    public const string LiveHome = "https://live.douyin.com/";

    public static string Video(string id) => "https://www.douyin.com/video/" + id;
    public static string Room(string webRid) => "https://live.douyin.com/" + webRid;
    public static string User(string secUid) => "https://www.douyin.com/user/" + secUid;
    public static string Search(string words) => "https://www.douyin.com/search/" + Uri.EscapeDataString(words) + "?type=video";
    /// <summary>The signed-in person's own page (who they follow is opened from it).</summary>
    public const string Self = "https://www.douyin.com/user/self";

    [GeneratedRegex(@"^[A-Za-z0-9_-]{8,120}$")] private static partial Regex SecUidPattern();

    /// <summary>A person's id as their page's address has it (sec_uid: "MS4wLjABAAAA…").</summary>
    public static bool IsSecUid(string? s) => s is not null && SecUidPattern().IsMatch(s);

    public static bool IsDouyinHost(string host) =>
        host.Equals("douyin.com", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".douyin.com", StringComparison.OrdinalIgnoreCase)
        || host.Equals("iesdouyin.com", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".iesdouyin.com", StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"/(?:video|note|slides|share/video|share/note|share/slides)/(\d{8,})")] private static partial Regex PathId();
    [GeneratedRegex(@"[?&](?:modal_id|aweme_id|vid)=(\d{8,})")] private static partial Regex QueryId();
    [GeneratedRegex(@"^/(\d{4,})/?$")] private static partial Regex RoomPath();

    /// <summary>The video (aweme) id in a link: /video/&lt;id&gt;, /note/&lt;id&gt;, ?modal_id=&lt;id&gt;, iesdouyin.com/share/video/&lt;id&gt;.</summary>
    public static string? VideoId(Uri uri) =>
        PathId().Match(uri.AbsolutePath) is { Success: true } p ? p.Groups[1].Value
        : QueryId().Match(uri.Query) is { Success: true } q ? q.Groups[1].Value
        : null;

    /// <summary>live.douyin.com/&lt;room&gt; (the room's web id).</summary>
    public static string? RoomId(Uri uri) =>
        uri.Host.Equals("live.douyin.com", StringComparison.OrdinalIgnoreCase) && RoomPath().Match(uri.AbsolutePath) is { Success: true } m ? m.Groups[1].Value : null;

    /// <summary>A short link (v.douyin.com/…): where it leads.</summary>
    public static async Task<Uri> FollowShortAsync(Uri uri, string agent)
    {
        if (!uri.Host.Equals("v.douyin.com", StringComparison.OrdinalIgnoreCase)) return uri;
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd(agent);
        for (var hop = 0; hop < 5; hop++)
        {
            using var r = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead);
            if (r.Headers.Location is not { } next) break;
            uri = next.IsAbsoluteUri ? next : new Uri(uri, next);
            if (!uri.Host.Equals("v.douyin.com", StringComparison.OrdinalIgnoreCase)) break;
        }
        return uri;
    }
}
