// Running a headless Edge on Douyin's pages with the kept cookies.
using System.Diagnostics;
using System.Text.Json.Nodes;

namespace Douyin;

internal static class Pages
{
    /// <summary>Runs <paramref name="work"/> in a headless Edge holding the kept cookies (a first run
    /// visits the home page first: Douyin refuses answers to a browser it has never seen), and keeps
    /// the cookies the browser has afterwards. <paramref name="window"/>: an Edge window the person
    /// sees (for Douyin's robot check, which they do), else headless.</summary>
    public static async Task<T> WithEdgeAsync<T>(Func<Edge, Task<T>> work, bool firstVisit = true, bool window = false)
    {
        var (cookies, stamp) = Store.LoadCookies();
        await using var edge = window ? await Edge.StartAsync(window: true, appUrl: "about:blank") : await Edge.StartAsync();
        await edge.BlockMediaAsync();
        await edge.SetCookiesAsync(Sendable(cookies));
        if (firstVisit && !cookies.Any(c => c?["name"]?.GetValue<string>() == "ttwid"))
        {
            Program.Debug("first visit: the home page");
            await edge.NavigateAsync(Links.Home);
            var clock = Stopwatch.StartNew();
            while (clock.Elapsed < TimeSpan.FromSeconds(10) && !(await edge.CookiesAsync()).Any(c => c?["name"]?.GetValue<string>() == "ttwid"))
                await Task.Delay(500);
            await Task.Delay(1500);
            await edge.DeleteCookiesAsync(ServerRendering); // the visit set them
        }
        try { return await work(edge); }
        finally
        {
            var now = await edge.CookiesAsync();
            if (now.Count > 0) Store.SaveCookies(now, stamp);
        }
    }

    /// <summary>The kept cookies without the two (csrf_session_id, web_sign_token) after which
    /// Douyin builds the For You page's first videos into the page instead of asking for them
    /// (measured 2026-12: with either, no list request; without, one every time). The page sets
    /// them again; they are kept only for the next run to leave out again.</summary>
    /// <summary>Douyin's cookies that make it build the For You page's first videos into the page.</summary>
    public static readonly string[] ServerRendering = ["csrf_session_id", "web_sign_token"];

    private static JsonArray Sendable(JsonArray cookies)
    {
        var list = new JsonArray();
        foreach (var c in cookies)
            if (c?["name"]?.GetValue<string>() is not { } name || !ServerRendering.Contains(name)) list.Add(c!.DeepClone());
        return list;
    }

    /// <summary>Waits for <paramref name="done"/> (checked twice a second) up to <paramref name="limit"/>;
    /// a page whose watched requests Douyin keeps refusing is loaded once more after half of it.</summary>
    public static async Task<bool> WaitAsync(Edge edge, Func<bool> done, TimeSpan limit, string page)
    {
        var clock = Stopwatch.StartNew();
        var reloaded = false;
        while (clock.Elapsed < limit)
        {
            if (done()) return true;
            if (edge.Verify) throw new Failure("Douyin wants to check that you're not a robot. Sign in again (Settings › Plugins › Sign In…) and complete the check in that window.");
            if (!reloaded && clock.Elapsed > limit / 2 && edge.Refused > 0)
            {
                Program.Debug("refused: loading the page again");
                reloaded = true;
                await edge.NavigateAsync(page);
            }
            await Task.Delay(500);
        }
        return done();
    }
}
