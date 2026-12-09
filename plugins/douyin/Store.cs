// What the plugin keeps in its data folder (HAOYONG_PLUGIN_DATA, from the player; Sign Out deletes it):
//   cookies.json   the Douyin cookies of the plugin's browser (signed in or not), so Douyin sees
//                  the same browser every time (it refuses some answers to a brand-new one)
//   account.json   {"name": "…"} once signed in (Settings shows it)
//   streams.json   the videos of the lists shown lately: their stream addresses, so playing one
//                  from the Discover tab doesn't have to open its page (they expire within a day)
// Only data: nothing here is ever run.
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Douyin;

internal static class Store
{
    private const string CookieFile = "cookies.json", AccountFile = "account.json", StreamFile = "streams.json";
    private const int MaxStreams = 400;

    public static string? Folder => Environment.GetEnvironmentVariable("HAOYONG_PLUGIN_DATA") is { Length: > 0 } d ? d : null;

    /// <summary>Signed in: account.json written by --sign-in, and the sign-in cookie kept.</summary>
    public static bool SignedIn =>
        Folder is { } d && File.Exists(Path.Combine(d, AccountFile)) && LoadCookies().Cookies.Any(c => c?["name"]?.GetValue<string>() is "sessionid" or "sessionid_ss");

    // ---- cookies -----------------------------------------------------------------------------

    /// <summary>The kept cookies, and a stamp of the file they came from (to tell if it changed since).</summary>
    public static (JsonArray Cookies, string Stamp) LoadCookies()
    {
        if (Folder is not { } d) return ([], "");
        var file = Path.Combine(d, CookieFile);
        try
        {
            var stamp = Stamp(file);
            return (JsonNode.Parse(File.ReadAllText(file)) as JsonArray ?? [], stamp);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return ([], Stamp(file)); }
    }

    /// <summary>Keeps <paramref name="cookies"/>, unless the file changed since <paramref name="stamp"/>
    /// (someone signed in or out meanwhile: theirs wins).</summary>
    public static void SaveCookies(JsonArray cookies, string stamp)
    {
        if (Folder is not { } d || cookies.Count == 0) return;
        var file = Path.Combine(d, CookieFile);
        if (Stamp(file) != stamp) return;
        try
        {
            Directory.CreateDirectory(d);
            Write(file, cookies.ToJsonString());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Program.Debug("cookies: " + e.Message); }
    }

    /// <summary>A sign-in's cookies and name (--sign-in).</summary>
    public static void SaveSignIn(JsonArray cookies, string name)
    {
        var d = Folder ?? throw new Failure("no data folder (HAOYONG_PLUGIN_DATA): sign in from Haoyong Video's Settings › Plugins");
        Directory.CreateDirectory(d);
        Write(Path.Combine(d, CookieFile), cookies.ToJsonString());
        Write(Path.Combine(d, AccountFile), new JsonObject { ["name"] = name }.ToJsonString(Program.JsonOptions));
    }

    private static string Stamp(string file)
    {
        var info = new FileInfo(file);
        return info.Exists ? info.LastWriteTimeUtc.Ticks + ":" + info.Length : "";
    }

    // ---- streams of listed videos ------------------------------------------------------------

    /// <summary>Keeps the streams of a list's videos (id → the output for that video).</summary>
    public static void SaveStreams(IReadOnlyDictionary<string, JsonObject> streams)
    {
        if (Folder is not { } d || streams.Count == 0) return;
        try
        {
            Directory.CreateDirectory(d);
            var all = LoadStreams();
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            foreach (var (id, s) in streams) { s["saved"] = now; all[id] = s; }
            var kept = all.Where(kv => Expires(kv.Value) > now).OrderByDescending(kv => kv.Value["saved"]?.GetValue<long>() ?? 0).Take(MaxStreams);
            var o = new JsonObject();
            foreach (var (id, s) in kept) o[id] = s.DeepClone();
            Write(Path.Combine(d, StreamFile), o.ToJsonString(Program.JsonOptions));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Program.Debug("streams: " + e.Message); }
    }

    /// <summary>A listed video's kept output, while its addresses are good for 10 more minutes.</summary>
    public static JsonObject? Stream(string id)
    {
        var all = LoadStreams();
        return all.TryGetValue(id, out var s) && Expires(s) > DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 600 ? s : null;
    }

    private static long Expires(JsonObject s) => s["expires"]?.GetValue<long>() ?? 0;

    private static Dictionary<string, JsonObject> LoadStreams()
    {
        var all = new Dictionary<string, JsonObject>();
        if (Folder is not { } d) return all;
        try
        {
            if (JsonNode.Parse(File.ReadAllText(Path.Combine(d, StreamFile))) is JsonObject o)
                foreach (var (id, s) in o)
                    if (s is JsonObject so) all[id] = (JsonObject)so.DeepClone();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        return all;
    }

    /// <summary>Written whole or not at all (another run may be reading it).</summary>
    private static void Write(string file, string text)
    {
        var temp = file + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        File.WriteAllText(temp, text, new UTF8Encoding(false));
        File.Move(temp, file, overwrite: true);
    }
}
