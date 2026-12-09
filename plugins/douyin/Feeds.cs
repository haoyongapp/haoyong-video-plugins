// douyin --feed <list> [cursor]: one page of a list, as {"items": [...], "next": "…"}.
//   recommend  推荐: the For You videos. Each page opens the page afresh: Douyin recommends anew
//              each time (it knows what this browser was shown), so pages don't repeat.
//   following  关注: new videos of the accounts the signed-in person follows (needs --sign-in).
//   live       直播: live rooms Douyin recommends.
//   people     关注的人: the accounts the signed-in person follows; each is a list of its own:
//   user:<sec_uid>  a person's videos (their page's 作品), newest first.
//   search:<words>  Douyin's video search (douyin --search <words>).
// For all but recommend the cursor is how many items earlier pages held: the page is scrolled
// until it has shown that many and a page more.
using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;

namespace Douyin;

internal static class Feeds
{
    private const int PageSize = 15;
    private const int MaxDepth = 300;

    /// <param name="typed">Words to search a person's videos for (feed is their list): their page's
    /// own search box is opened and they are typed into it.</param>
    public static async Task<int> RunAsync(string feed, string cursor, string? typed = null)
    {
        var (page, watch) = feed switch
        {
            "recommend" => (Links.Recommended, (Func<Uri, bool>)(u => u.AbsolutePath.StartsWith("/aweme/v1/web/tab/feed", StringComparison.Ordinal)
                || u.AbsolutePath.StartsWith("/aweme/v2/web/module/feed", StringComparison.Ordinal)
                // a page Douyin builds itself asks for each next video on its own
                || u.AbsolutePath.StartsWith("/aweme/v1/web/aweme/detail", StringComparison.Ordinal))),
            // Its videos come from follow/feed; the page also asks for its side list of who is followed
            // and their live rooms, which belong to 关注的人 and 直播, not here.
            "following" => (Links.Following, (Func<Uri, bool>)(u => u.AbsolutePath.StartsWith("/aweme/v1/web/follow/feed", StringComparison.Ordinal) || IsProfile(u))),
            "live" => (Links.LiveHome, u => u.AbsolutePath.StartsWith("/webcast/feed", StringComparison.Ordinal)),
            // Who someone follows comes when their 关注 count on their page is clicked.
            "people" => (Links.Self, u => u.AbsolutePath.Contains("/following/list", StringComparison.Ordinal) || IsProfile(u)),
            _ when feed.StartsWith(SearchFeed, StringComparison.Ordinal) && feed.Length > SearchFeed.Length
                => (Links.Search(feed[SearchFeed.Length..]), SearchAnswer),
            _ when feed.StartsWith(Awemes.UserFeed, StringComparison.Ordinal) && Links.IsSecUid(feed[Awemes.UserFeed.Length..])
                => (Links.User(feed[Awemes.UserFeed.Length..]), u => u.AbsolutePath.StartsWith("/aweme/v1/web/aweme/post", StringComparison.Ordinal)),
            _ => throw new Failure("no such list: " + feed),
        };
        if (feed is "following" or "people" && !Store.SignedIn) throw new Failure("Sign in to Douyin to see who you follow (Settings › Plugins › Sign In…).") { OffersSignIn = true };
        var skip = feed == "recommend" ? 0 : int.TryParse(cursor, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? Math.Min(n, MaxDepth) : 0;
        var want = skip + PageSize;

        var opens = feed == "people" ? FollowingScript : null;
        if (typed is not null)
        {
            if (!feed.StartsWith(Awemes.UserFeed, StringComparison.Ordinal)) throw new Failure("no such list: " + feed);
            opens = PersonSearchScript;
            watch = SearchAnswer;
        }
        List<JsonObject> items; bool signedOut = false, empty = false;
        var tried = Stopwatch.StartNew();
        try
        {
            (items, signedOut, empty) = await Pages.WithEdgeAsync(edge => CollectAsync(edge, page, watch, want, opens, typed: typed), firstVisit: false);
            // Now and then the page never asks for its list (measured 2026-12: the same person's
            // page brought 26 videos in 11 s a minute later): once more, in a new browser.
            if (items.Count == 0 && !empty && !signedOut && tried.Elapsed < TimeSpan.FromSeconds(35)) // the app waits 120 s
            {
                Program.Debug("nothing came: once more");
                (items, signedOut, empty) = await Pages.WithEdgeAsync(edge => CollectAsync(edge, page, watch, want, opens, typed: typed), firstVisit: false);
            }
        }
        catch (RobotCheck)
        {
            // Douyin wants its "are you a robot" check done: the page in a window of its own, where
            // the person does it; once the list comes the window closes, and the cookies Douyin set
            // for passing it are kept, so the next lists come without it.
            Program.Debug("robot check: the page in a window");
            (items, signedOut, empty) = await Pages.WithEdgeAsync(edge => CollectAsync(edge, page, watch, want, opens, shown: true, typed: typed), firstVisit: false, window: true);
        }
        if (feed is "following" or "people" && signedOut && items.Count == 0) throw new Failure("Your Douyin sign-in has ended. Sign in again (Settings › Plugins › Sign In…).") { OffersSignIn = true };
        if (items.Count == 0 && empty && typed is not null) { Console.Out.Write("{\"items\": []}"); return 0; } // nothing of theirs has those words
        if (items.Count == 0 && empty && feed.StartsWith(Awemes.UserFeed, StringComparison.Ordinal)) throw new Failure("This person's videos are private or hidden.");
        if (items.Count == 0 && empty && feed == "people") { Console.Out.Write("{\"items\": []}"); return 0; } // follows no one, say
        if (items.Count == 0) throw new Failure("Douyin didn't send the list. Try again in a moment.");

        var shown = items.Skip(skip).ToList();
        string? next = feed == "recommend" ? (int.TryParse(cursor, out var p) ? p + 1 : 2).ToString(CultureInfo.InvariantCulture)
            : shown.Count > 0 && skip + shown.Count < MaxDepth ? (skip + shown.Count).ToString(CultureInfo.InvariantCulture) : null;
        var o = new JsonObject { ["items"] = new JsonArray(shown.Select(i => (JsonNode)i).ToArray()) };
        if (next is not null) o["next"] = next;
        // A person's list: the search box looks in their videos (Request: a search made here is theirs).
        if (Program.Requested && feed.StartsWith(Awemes.UserFeed, StringComparison.Ordinal) && items.Select(i => i["by"]?.GetValue<string>()).FirstOrDefault(b => b is { Length: > 0 }) is { } name)
            o["search"] = new JsonObject { ["hint"] = Words.SearchVideosOf(name) };
        Console.Out.Write(o.ToJsonString(Program.JsonOptions));
        return 0;
    }

    private const string SearchFeed = "search:";

    /// <summary>douyin --search &lt;words&gt; [cursor] [list]: one page of Douyin's video search; with a
    /// person's list (user:&lt;sec_uid&gt;, the one the app shows), their videos only. Any other list
    /// (or "{in}" from an app that doesn't fill it in) searches all of Douyin.</summary>
    public static Task<int> SearchAsync(string query, string cursor, string within = "")
    {
        if (query.Trim() is not { Length: > 0 } words) throw new Failure("no such list: " + query);
        // Not signed in, Douyin answers a search with its robot check every time, and a person's page
        // its search with a sign-in prompt (2026-12).
        if (!Store.SignedIn) throw new Failure("Sign in to Douyin to search (Settings › Plugins › Sign In…).") { OffersSignIn = true };
        if (within.StartsWith(Awemes.UserFeed, StringComparison.Ordinal) && Links.IsSecUid(within[Awemes.UserFeed.Length..]))
            return RunAsync(within, cursor, typed: words);
        return RunAsync(SearchFeed + words, cursor);
    }

    /// <summary>A search's answers (all of Douyin's, or one person's), not its suggestions.</summary>
    private static bool SearchAnswer(Uri u) => u.AbsolutePath.StartsWith("/aweme/", StringComparison.Ordinal)
        && u.AbsolutePath.Contains("/search/", StringComparison.Ordinal) && !u.AbsolutePath.Contains("/sug", StringComparison.Ordinal)
        && !u.AbsolutePath.Contains("/hot/search", StringComparison.Ordinal);

    /// <summary>A person's page's own search ("搜索TA的作品"): where its box is, to click ("x,y");
    /// while the box is folded behind its magnifier, the magnifier is clicked and "" returned.</summary>
    private const string PersonSearchScript = """
        (() => {
          const shown = e => { const r = e.getBoundingClientRect(); return r.width > 0 && r.height > 0 && r.top > 120 ? r : null; };
          const box = [...document.querySelectorAll('input')].find(i => shown(i) && /TA|作品/.test(i.placeholder || ''));
          if (box) { const r = box.getBoundingClientRect(); return Math.round(r.left + r.width / 2) + ',' + Math.round(r.top + r.height / 2); }
          const icon = [...document.querySelectorAll('[data-e2e*="search"], div, span, button')]
            .find(e => shown(e) && e.children.length <= 2 && (/^\s*搜索\s*$/.test(e.textContent || '') || /search/i.test(e.getAttribute('data-e2e') || '')) && !e.closest('header'));
          if (icon) icon.click();
          return '';
        })()
        """;

    /// <summary>douyin --lists: the lists for this app. Those whose items open lists of their own
    /// (关注的人) only for an app that shows such lists; plugin.json's "list" (what older apps
    /// read) leaves them out.</summary>
    public static int Lists()
    {
        var manifest = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "plugin.json")))!;
        var lists = manifest["feeds"]?["list"]?.DeepClone() as JsonArray ?? [];
        if (Program.AppFeatures.Contains("list-items"))
        {
            var at = lists.ToList().FindIndex(l => l?["id"]?.GetValue<string>() == "following");
            lists.Insert(at < 0 ? lists.Count : at + 1, (JsonNode)new JsonObject
            {
                ["id"] = "people", ["signin"] = true,
                ["title"] = new JsonObject
                {
                    ["en"] = "People I Follow", ["de"] = "Gefolgte Personen", ["es"] = "Personas que sigo", ["fr"] = "Personnes suivies",
                    ["ja"] = "フォロー中の人", ["ko"] = "팔로우한 사람", ["pt"] = "Pessoas que sigo", ["ru"] = "Мои подписки",
                    ["zh-Hans"] = "关注的人", ["zh-Hant"] = "關注的人",
                },
            });
        }
        Console.Out.Write(new JsonObject { ["lists"] = lists }.ToJsonString(Program.JsonOptions));
        return 0;
    }

    private static bool IsProfile(Uri u) => u.AbsolutePath.StartsWith("/aweme/v1/web/user/profile/self", StringComparison.Ordinal);

    /// <summary>Where the 关注 count on a person's own page is, to click ("x,y"), or "": the
    /// "关注 123" in the line that also counts 粉丝 and 获赞 (not the sidebar's 关注, the follow feed).</summary>
    private const string FollowingScript = """
        (() => {
          const shown = e => { const r = e.getBoundingClientRect(); return r.width > 0 && r.height > 0 && r.top < 600 ? r : null; };
          const count = /^\s*(关注\s*[\d.,]+\s*[万亿wk]?|[\d.,]+\s*[万亿wk]?\s*关注)\s*$/i;
          const inStats = x => { for (let p = x.parentElement, i = 0; p && i < 5; p = p.parentElement, i++) if (/粉丝/.test(p.textContent) && /获赞/.test(p.textContent)) return true; return false; };
          let e = [...document.querySelectorAll('[data-e2e="user-info-follow"]')].find(shown);
          if (!e) e = [...document.querySelectorAll('div, span, a, p')].filter(x => shown(x) && count.test(x.textContent) && inStats(x))
            .sort((a, b) => a.textContent.length - b.textContent.length)[0];
          if (!e) return '';
          const r = e.getBoundingClientRect();
          return Math.round(r.left + r.width / 2) + ',' + Math.round(r.top + r.height / 2);
        })()
        """;

    /// <summary>The page's items in the order it got them, scrolling for more until it has
    /// <paramref name="want"/>, stops sending them, or time is up. <paramref name="opens"/>: where to
    /// click first for the list to show (see <see cref="Edge.ClickAsync"/>). Empty: an answer came
    /// with nothing in it. <paramref name="shown"/>: the page is in a window the person sees, to do
    /// Douyin's robot check in; it is waited on longer and left alone (no reloading, no keys) until
    /// the list comes. Headless, the check throws <see cref="RobotCheck"/>.</summary>
    private static async Task<(List<JsonObject> Items, bool SignedOut, bool Empty)> CollectAsync(Edge edge, string page, Func<Uri, bool> watch, int want, string? opens = null, bool shown = false, string? typed = null)
    {
        var empty = false;
        var items = new List<JsonObject>();
        var seen = new HashSet<string>();
        var streams = new Dictionary<string, JsonObject>();
        var signedOut = false;
        var lastNew = Stopwatch.StartNew();
        var answers = 0;
        var gate = new object();
        edge.Watch = watch;
        edge.OnJson += (path, json) =>
        {
            lock (gate)
            {
                if (path.StartsWith("/aweme/v1/web/user/profile/self", StringComparison.Ordinal)) { signedOut |= Awemes.Long(json, "status_code") == 8; return; }
                answers++;
                var before = items.Count;
                if (json["aweme_list"] is JsonArray { Count: 0 } || json["followings"] is JsonArray { Count: 0 } || json["aweme_list"] is null && json["followings"] is null && json["data"] is null) empty = true;
                foreach (var u in json["followings"] as JsonArray ?? [])
                {
                    if (u is null || Awemes.Person(u) is not { } person || !seen.Add(person["url"]!.GetValue<string>())) continue;
                    items.Add(person);
                }
                foreach (var a in json["aweme_list"] as JsonArray ?? (json["aweme_detail"] is JsonObject one ? [one.DeepClone()] : []))
                {
                    if (a is null || Awemes.Item(a) is not { } item || !seen.Add(item["url"]!.GetValue<string>())) continue;
                    items.Add(item);
                    if (Awemes.Id(a) is { } id && Awemes.Output(a, edge.UserAgent) is { } output) streams[id] = output;
                }
                foreach (var e in json["data"] as JsonArray ?? [])
                {
                    // A search's results hold each video as aweme_info; the follow feed's, as aweme.
                    if ((e?["aweme_info"] ?? e?["aweme"]) is JsonObject found)
                    {
                        if (Awemes.Item(found) is { } video && seen.Add(video["url"]!.GetValue<string>()))
                        {
                            items.Add(video);
                            if (Awemes.Id(found) is { } fid && Awemes.Output(found, edge.UserAgent) is { } fout) streams[fid] = fout;
                        }
                        continue;
                    }
                    var room = e?["data"] is JsonObject inner ? inner : e;
                    if (room?["owner"] is null || Awemes.RoomItem(room) is not { } item || !seen.Add(item["url"]!.GetValue<string>())) continue;
                    items.Add(item);
                }
                Program.Debug($"{path}: {items.Count - before} new, {items.Count} in all");
                // An answer of a shape not known yet: its names (not its values), to see where the list is.
                if (items.Count == before) Program.Debug("  keys: " + string.Join(",", (json as JsonObject)?.Select(p => p.Key) ?? []) + (json["data"] is JsonArray { Count: > 0 } d && d[0] is JsonObject first ? " / data[0]: " + string.Join(",", first.Select(p => p.Key)) : ""));
                if (items.Count > before) lastNew.Restart();
            }
        };
        await edge.NavigateAsync(page);
        var clock = Stopwatch.StartNew();
        var nextNudge = TimeSpan.FromSeconds(6);
        var reloaded = false;
        var opened = opens is null;
        // The app gives a list 120 s (plugin.json): the headless try, then 90 s for the check.
        var limit = TimeSpan.FromSeconds(shown ? 90 : 45);
        var lookedForWindow = TimeSpan.Zero;
        while (clock.Elapsed < limit)
        {
            await Task.Delay(500);
            int count, answered;
            lock (gate) { count = items.Count; answered = answers; }
            if (count >= want) break;
            if (shown && clock.Elapsed - lookedForWindow > TimeSpan.FromSeconds(1))
            {
                lookedForWindow = clock.Elapsed;
                if (!await edge.HasWindowAsync()) throw new Failure("Douyin's check wasn't done: its window was closed.") { OffersSignIn = true };
            }
            // The check's page can come and go on its own (or over a page that goes on): a moment's grace.
            if (!shown && edge.Verify && count == 0 && clock.Elapsed > TimeSpan.FromSeconds(12)) throw new RobotCheck();
            // the page stopped giving more (a page that sends videos one by one gets longer)
            if (count > 0 && lastNew.Elapsed > TimeSpan.FromSeconds(count < 4 ? 12 : 5)) break;
            var waiting = shown && count == 0; // the person is doing the check: leave the page alone
            if (!waiting && answered == 0 && clock.Elapsed > TimeSpan.FromSeconds(25)) break;
            // Nothing asked for yet: Douyin built the page's videos in (it does after some visits,
            // going by cookies it set). Once more without them.
            if (!opened && clock.Elapsed > TimeSpan.FromSeconds(3))
            {
                opened = await edge.ClickAsync(opens!);
                if (opened && typed is not null) { await Task.Delay(400); await edge.TypeAsync(typed); Program.Debug("typed the search"); }
                Program.Debug(opened ? "opened the list" : "nothing to open the list with yet");
                // A click that left the page (onto a link, not the count): back, and look again.
                if (opened)
                {
                    await Task.Delay(1500);
                    if (await edge.EvaluateAsync("location.pathname") is { } where && !where.StartsWith("/user/", StringComparison.Ordinal))
                    {
                        Program.Debug("the click left the page: back to it");
                        opened = false;
                        await edge.NavigateAsync(page);
                    }
                }
                if (opened) { nextNudge = clock.Elapsed + TimeSpan.FromSeconds(4); lastNew.Restart(); }
                continue;
            }
            if (!waiting && answered == 0 && !reloaded && opens is null && clock.Elapsed > TimeSpan.FromSeconds(9))
            {
                Program.Debug("no list asked for: loading the page again");
                reloaded = true;
                await edge.DeleteCookiesAsync(Pages.ServerRendering);
                await edge.NavigateAsync(page);
                nextNudge = clock.Elapsed + TimeSpan.FromSeconds(6);
            }
            if (!waiting && clock.Elapsed > nextNudge) // also when the page came with its first videos built in and asks for more only when moved on
            {
                nextNudge = clock.Elapsed + TimeSpan.FromSeconds(1.5);
                await edge.NudgeAsync(escape: opens is null);
            }
        }
        if (shown && items.Count == 0) throw new Failure("Douyin's check wasn't done in time. Try again.");
        Program.Debug($"looked {clock.Elapsed.TotalSeconds:F1} s: {items.Count} items, at {await edge.EvaluateAsync("location.host + location.pathname")}");
        await edge.ShotAsync();
        Store.SaveStreams(streams);
        lock (gate) return ([.. items], signedOut, empty && items.Count == 0);
    }
}

/// <summary>Douyin answered a headless Edge with its "are you a robot" check: the list is looked
/// for again in a window the person sees, to do the check in (<see cref="Feeds.RunAsync"/>).</summary>
internal sealed class RobotCheck() : Exception("robot check");
