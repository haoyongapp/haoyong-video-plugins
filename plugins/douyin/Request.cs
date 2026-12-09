// douyin --request: what the app asks, as JSON on the input (feeds.request, windows/docs/plugins.md):
//   { "op": "list" | "search" | "lists" | "run", "list": "…", "path": [ … ], "query": "…", "cursor": "…", … }
// The same answers as the args it replaces (--feed, --search, --lists), knowing where it is asked
// from: a search made in a person's list looks in their videos only.
using System.Text.Json.Nodes;

namespace Douyin;

internal static class Request
{
    public static async Task<int> RunAsync()
    {
        Program.Requested = true;
        JsonNode? request;
        try { request = JsonNode.Parse(await Console.In.ReadToEndAsync()); }
        catch (System.Text.Json.JsonException) { request = null; }
        if (request is not JsonObject r) throw new Failure("no request on the input (it is JSON, from Haoyong Video)");
        string Str(string name) => r[name] is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";
        var path = (r["path"] as JsonArray ?? []).Select(p => p is JsonValue v && v.TryGetValue<string>(out var s) ? s : "").ToList();
        return Str("op") switch
        {
            "list" => await Feeds.RunAsync(Str("list"), Str("cursor")),
            // The list it was made in: the last of the path.
            "search" => await Feeds.SearchAsync(Str("query"), Str("cursor"), path.LastOrDefault() ?? ""),
            "lists" => Feeds.Lists(),
            _ => throw new Failure("no such request: " + Str("op")),
        };
    }
}
