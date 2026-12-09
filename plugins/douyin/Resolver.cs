// douyin <link>: what to play, as `yt-dlp -J` prints it.
//   A video: its tallest MP4 (with sound) and the Referer Douyin's servers want. A video the
//   Discover tab listed lately is played from the addresses kept then (streams.json), checked
//   first; otherwise its page is opened and the plugin reads the video's record the page gets.
//   A live room: its original-quality FLV stream, else the best it offers.
using System.Text.Json.Nodes;
using WebVideo;

namespace Douyin;

internal static class Resolver
{
    public static async Task<int> RunAsync(string link)
    {
        if (!Uri.TryCreate(link, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || !Links.IsDouyinHost(uri.Host))
            throw new Failure("This isn't a link to a Douyin video or live room.");
        var agent = Browsers.Find() is { } browser ? Browsers.UserAgent(browser)
            : throw new Failure("Microsoft Edge wasn't found. It is needed to look into web pages (it comes with Windows).");
        uri = await Links.FollowShortAsync(uri, agent);
        Program.Debug("link " + uri.Host + uri.AbsolutePath);
        if (Links.RoomId(uri) is { } room) return Print(await LiveAsync(room));
        if (Links.VideoId(uri) is not { } id) throw new Failure("This isn't a link to a Douyin video or live room.");

        if (Store.Stream(id) is { } kept && await FirstAnsweringAsync(kept) is { } url)
        {
            Program.Debug("kept from a list: " + Program.Where(url));
            kept["url"] = url;
            return Print(kept);
        }
        var output = await Pages.WithEdgeAsync(edge => VideoAsync(edge, id));
        if (await FirstAnsweringAsync(output) is not { } answering) throw new Failure("None of Douyin's servers would send the video.");
        output["url"] = answering;
        return Print(output);
    }

    private static async Task<JsonObject> VideoAsync(Edge edge, string id)
    {
        JsonNode? found = null;
        var answered = 0;
        edge.Watch = u => u.AbsolutePath.StartsWith("/aweme/v1/web/aweme/detail", StringComparison.Ordinal);
        edge.OnJson += (_, json) =>
        {
            answered++;
            if (json["aweme_detail"] is JsonObject a && Awemes.Id(a) == id) found = a;
        };
        var page = Links.Video(id);
        await edge.NavigateAsync(page);
        // The page asks a few times; two answers without the video: Douyin has none to give.
        await Pages.WaitAsync(edge, () => found is not null || answered >= 2, TimeSpan.FromSeconds(24), page);
        if (found is null) throw new Failure("Douyin didn't send this video. It may have been removed or made private, or need signing in.", answered > 0 ? "" : " (no answer)");
        if (Awemes.IsAlbum(found)) throw new Failure("This Douyin post is a photo album, not a video.");
        var output = Awemes.Output(found, edge.UserAgent) ?? throw new Failure("Douyin didn't send this video. It may have been removed or made private, or need signing in.");
        Store.SaveStreams(new Dictionary<string, JsonObject> { [id] = (JsonObject)output.DeepClone() });
        return output;
    }

    private static Task<JsonObject> LiveAsync(string webRid) => Pages.WithEdgeAsync(async edge =>
    {
        JsonNode? enter = null;
        edge.Watch = u => u.AbsolutePath.StartsWith("/webcast/room/web/enter", StringComparison.Ordinal);
        edge.OnJson += (_, json) => { if (json["data"] is JsonObject d) enter = d; };
        var page = Links.Room(webRid);
        await edge.NavigateAsync(page);
        await Pages.WaitAsync(edge, () => enter is not null, TimeSpan.FromSeconds(20), page);
        if (enter is null) throw new Failure("Douyin didn't send this video. It may have been removed or made private, or need signing in.");
        var room = enter["data"]?.AsArray().FirstOrDefault();
        if (room is null || Awemes.Long(room, "status") != 2) throw new Failure("This Douyin live room isn't broadcasting now.");
        var stream = Awemes.LiveStream(room) ?? throw new Failure("This Douyin live room isn't broadcasting now.");
        Program.Debug("live stream " + Program.Where(stream));
        var by = Awemes.Str(room["owner"], "nickname") ?? Awemes.Str(enter["user"], "nickname");
        var o = new JsonObject
        {
            ["extractor"] = "douyin:live", ["id"] = webRid, ["title"] = Awemes.Str(room, "title") ?? by ?? page, ["is_live"] = true,
            ["url"] = stream, ["webpage_url"] = page,
            ["http_headers"] = new JsonObject { ["User-Agent"] = edge.UserAgent, ["Referer"] = Awemes.LiveReferer },
        };
        if (Awemes.Picture(room["cover"]) is { } picture) o["thumbnail"] = picture;
        if (by is not null) o["uploader"] = by;
        return o;
    });

    /// <summary>The first of the video's addresses (in Douyin's order) that sends its first byte.</summary>
    private static async Task<string?> FirstAnsweringAsync(JsonObject output)
    {
        var urls = (output["urls"]?.AsArray() ?? []).Select(u => u?.GetValue<string>()).OfType<string>().ToList();
        if (urls.Count == 0 && Awemes.Str(output, "url") is { } one) urls.Add(one);
        var headers = output["http_headers"];
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };
        var probes = urls.Select(async url =>
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(0, 0);
                request.Headers.TryAddWithoutValidation("User-Agent", Awemes.Str(headers, "User-Agent"));
                request.Headers.TryAddWithoutValidation("Referer", Awemes.Str(headers, "Referer"));
                using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
                Program.Debug($"probe {(int)response.StatusCode} {Program.Where(url)}");
                return response.IsSuccessStatusCode;
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { Program.Debug("probe failed " + Program.Where(url)); return false; }
        }).ToList();
        var answers = await Task.WhenAll(probes);
        for (var i = 0; i < answers.Length; i++)
            if (answers[i]) return urls[i];
        return null;
    }

    /// <summary>The output, without the plugin's own bookkeeping.</summary>
    private static int Print(JsonObject output)
    {
        output.Remove("urls");
        output.Remove("expires");
        output.Remove("saved");
        Console.Out.Write(output.ToJsonString(Program.JsonOptions));
        return 0;
    }
}
