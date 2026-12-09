// Douyin (抖音) for Haoyong Video: a community-style plugin (windows/docs/plugins.md).
//
//   douyin <link>                         a video (douyin.com/video/…, ?modal_id=…, v.douyin.com/…,
//                                         iesdouyin.com/share/video/…) or a live room (live.douyin.com/…)
//   douyin --feed <recommend|following|live> [cursor]   one page of a list (the Discover tab)
//   douyin --sign-in                      a window on douyin.com; the person signs in there
//   douyin --live-danmaku <live room link>  the room's comments, one JSON line each, until stopped
//   douyin --lists                        the lists to offer this app (HAOYONG_APP_FEATURES)
//   douyin --request                      what the app asks, as JSON on the input (Request.cs)
//   douyin --search <words> [cursor] [list]  one page of Douyin's video search (in a person's list: theirs)
//
// Douyin's web API checks a signature (a_bogus) its page scripts compute and change often. This
// plugin doesn't compute it: a headless Microsoft Edge opens Douyin's own pages, which make their
// own requests, and the plugin reads the JSON answers they get (DevTools protocol). So it keeps
// working as long as Douyin's pages ask for the same things, whatever their signing does.
// HAOYONG_DOUYIN_DEBUG=1 writes what it sees to stderr (addresses without their queries).
using System.Text;
using System.Text.Json;
using Douyin;
using WebVideo;

Console.OutputEncoding = new UTF8Encoding(false);
Cdp.DebugLog = Program.Debug;
try
{
    return args switch
    {
        ["--sign-in"] => await SignIn.RunAsync(),
        ["--live-danmaku", var room] => await LiveDanmaku.RunAsync(room),
        ["--lists"] => Feeds.Lists(),
        ["--request"] => await Request.RunAsync(),
        ["--search", var query] => await Feeds.SearchAsync(query, ""),
        ["--search", var query, var cursor] => await Feeds.SearchAsync(query, cursor),
        ["--search", var query, var cursor, var within] => await Feeds.SearchAsync(query, cursor, within),
        ["--feed", var feed] => await Feeds.RunAsync(feed, ""),
        ["--feed", var feed, var cursor] => await Feeds.RunAsync(feed, cursor),
        [var link] when !link.StartsWith("--", StringComparison.Ordinal) => await Resolver.RunAsync(link),
        _ => Program.Fail("usage: douyin <link> | --feed <recommend|following|live> [cursor] | --sign-in | --live-danmaku <live room link> | --lists | --search <words> [cursor] [list]"),
    };
}
catch (Failure e) { return Program.Fail(e.Message, e.Detail, e.OffersSignIn); }
catch (Exception e) when (e is CdpException or TimeoutException or System.Net.WebSockets.WebSocketException or IOException)
{
    Program.Debug(e.ToString());
    return Program.Fail("The browser stopped answering while looking into the page: ", e.Message);
}
catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
{
    return Program.Fail("Douyin didn't answer: ", e.Message);
}

internal static partial class Program
{
    public static readonly bool Debugging = Environment.GetEnvironmentVariable("HAOYONG_DOUYIN_DEBUG") == "1";

    /// <summary>What the app reads beyond the first plugin format (HAOYONG_APP_FEATURES; none before 1.3).</summary>
    public static readonly HashSet<string> AppFeatures = [.. (Environment.GetEnvironmentVariable("HAOYONG_APP_FEATURES") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];

    public static readonly JsonSerializerOptions JsonOptions = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static void Debug(string line) { if (Debugging) Console.Error.WriteLine("douyin: " + line); }

    /// <summary>An address for the debug output: Douyin's API paths, else the host only (stream
    /// addresses carry their signature in the path or query).</summary>
    public static string Where(string url) =>
        !Uri.TryCreate(url, UriKind.Absolute, out var u) ? "?"
          : Links.IsDouyinHost(u.Host) && !u.Host.StartsWith("lf", StringComparison.Ordinal)
          && !u.AbsolutePath.StartsWith("/aweme/v1/play", StringComparison.Ordinal) ? u.Host + u.AbsolutePath
        : u.Host;

    /// <summary>Asked through --request: a failure is also told as {"error": …, "actions": […]}.</summary>
    public static bool Requested;

    /// <summary>The message (in the player's language) on stderr, where the player reads it; asked
    /// through --request, also as the answer, with a Sign In… button when signing in is the way out.</summary>
    public static int Fail(string message, string detail = "", bool offersSignIn = false)
    {
        Console.Error.WriteLine("ERROR: " + Words.T(message) + detail);
        if (Requested)
        {
            var answer = new System.Text.Json.Nodes.JsonObject { ["error"] = Words.T(message) + detail };
            if (offersSignIn)
                answer["actions"] = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject { ["title"] = Words.T("Sign In…"), ["app"] = "sign-in" });
            Console.Out.Write(answer.ToJsonString(JsonOptions));
        }
        return 1;
    }
}

/// <summary>A failure the player shows: an English message (translated by Words), and a detail
/// after it. <see cref="OffersSignIn"/>: signing in (again) is the way out.</summary>
internal sealed class Failure(string message, string detail = "") : Exception(message)
{
    public string Detail { get; } = detail;
    public bool OffersSignIn { get; init; }
}
