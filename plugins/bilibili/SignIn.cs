// bilibili-resolver --sign-in  (Settings › Plugins › Sign In…, windows/docs/plugins.md)
//
// Opens Bilibili's sign-in page in a Microsoft Edge window of its own (a new, empty profile,
// deleted afterwards): the person signs in there (QR code, password, SMS), as on the site. Once
// Bilibili has set its sign-in cookie (SESSDATA), the window closes and the bilibili.com cookies
// are kept in the plugin's data folder (HAOYONG_PLUGIN_DATA, from the player), with account.json
// naming the account. Resolving sends them, so Bilibili offers what the account may watch
// (1080p and up; 4K and HDR for members). Sign Out in Settings deletes the folder.
using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using WebVideo;
using static WebVideo.Text;

namespace BilibiliResolver;

internal static class SignIn
{
    private const string LoginPage = "https://passport.bilibili.com/login";
    private const string CookieFile = "cookies.json", AccountFile = "account.json";

    /// <summary>A sign-in is kept (its cookies are in the data folder).</summary>
    public static bool IsSignedIn => DataFolder is { } d && File.Exists(Path.Combine(d, CookieFile));

    private static string? DataFolder => Environment.GetEnvironmentVariable("HAOYONG_PLUGIN_DATA") is { Length: > 0 } d ? d : null;

    public static async Task<int> RunAsync()
    {
        if (DataFolder is not { } data) return Program.Fail("no data folder (HAOYONG_PLUGIN_DATA): sign in from Haoyong Video's Settings › Plugins");
        var browser = Browsers.Find();
        if (browser is null) return Program.Fail(T("Microsoft Edge wasn't found. It is needed to look into web pages (it comes with Windows)."));
        var profile = Path.Combine(Path.GetTempPath(), "haoyong-bilibili-signin-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(profile);
        Process? process = null;
        try
        {
            process = Process.Start(new ProcessStartInfo(browser)
            {
                ArgumentList =
                {
                    "--remote-debugging-port=0", "--user-data-dir=" + profile,
                    "--no-first-run", "--no-default-browser-check", "--disable-extensions", "--disable-sync",
                    "--window-size=560,760", "--app=" + LoginPage,
                },
                UseShellExecute = false,
            });
            if (process is null) return Program.Fail(T("Microsoft Edge didn't start."));
            var socket = await Browsers.DevToolsAddress(profile, process, TimeSpan.FromSeconds(20));
            if (socket is null) return Program.Fail(T("Microsoft Edge didn't open its DevTools connection."));
            List<JsonElement> cookies;
            await using (var cdp = new Cdp())
            {
                await cdp.ConnectAsync(socket, CancellationToken.None);
                var found = await WaitForSignIn(cdp, process);
                if (found is null) return Program.Fail(T("The sign-in window was closed before signing in."));
                cookies = found;
                try { await cdp.Send("Browser.close", timeoutMs: 3000); } catch (Exception e) when (e is CdpException or TimeoutException or System.Net.WebSockets.WebSocketException) { }
            }
            Directory.CreateDirectory(data);
            await File.WriteAllTextAsync(Path.Combine(data, CookieFile), CookiesJson(cookies));
            var name = await AccountName(cookies);
            await File.WriteAllTextAsync(Path.Combine(data, AccountFile), Write(w => { w.WriteStartObject(); w.WriteString("name", name ?? ""); w.WriteEndObject(); }));
            return 0;
        }
        finally
        {
            try { if (process is { HasExited: false }) process.Kill(entireProcessTree: true); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            process?.WaitForExit(3000);
            for (var i = 0; i < 10 && Directory.Exists(profile); i++)
            {
                try { Directory.Delete(profile, recursive: true); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Thread.Sleep(300); }
            }
        }
    }

    /// <summary>The bilibili.com cookies once SESSDATA is set; null when the window was closed first.</summary>
    private static async Task<List<JsonElement>?> WaitForSignIn(Cdp cdp, Process process)
    {
        while (!process.HasExited)
        {
            await Task.Delay(1000);
            JsonElement answer;
            try { answer = await cdp.Send("Storage.getCookies", timeoutMs: 5000); }
            catch (Exception e) when (e is CdpException or TimeoutException or System.Net.WebSockets.WebSocketException or OperationCanceledException) { return null; } // the window closed
            if (!answer.TryGetProperty("cookies", out var all) || all.ValueKind != JsonValueKind.Array) continue;
            var site = all.EnumerateArray().Where(c => (c.Str("domain") ?? "").TrimStart('.').EndsWith("bilibili.com", StringComparison.OrdinalIgnoreCase)).ToList();
            if (site.Any(c => c.Str("name") == "SESSDATA" && (c.Str("value") ?? "").Length > 0))
            {
                await Task.Delay(1500); // the rest of its cookies (bili_jct, DedeUserID) arrive with it
                try { answer = await cdp.Send("Storage.getCookies", timeoutMs: 5000); } catch (Exception e) when (e is CdpException or TimeoutException) { }
                return answer.GetProperty("cookies").EnumerateArray()
                    .Where(c => (c.Str("domain") ?? "").TrimStart('.').EndsWith("bilibili.com", StringComparison.OrdinalIgnoreCase))
                    .Select(c => c.Clone()).ToList();
            }
        }
        return null;
    }

    private static string CookiesJson(List<JsonElement> cookies) => Write(w =>
    {
        w.WriteStartArray();
        foreach (var c in cookies)
        {
            w.WriteStartObject();
            w.WriteString("name", c.Str("name"));
            w.WriteString("value", c.Str("value"));
            w.WriteString("domain", c.Str("domain"));
            w.WriteString("path", c.Str("path") ?? "/");
            w.WriteEndObject();
        }
        w.WriteEndArray();
    });

    /// <summary>The account's name, from Bilibili's own "who am I" (null when it doesn't say).</summary>
    private static async Task<string?> AccountName(List<JsonElement> cookies)
    {
        var jar = new CookieContainer();
        Add(jar, cookies.Select(c => (c.Str("name"), c.Str("value"), c.Str("domain"), c.Str("path"))));
        try
        {
            using var http = new HttpClient(new HttpClientHandler { CookieContainer = jar }) { Timeout = TimeSpan.FromSeconds(10) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd(Program.UserAgent);
            var nav = JsonNode.Parse(await http.GetStringAsync("https://api.bilibili.com/x/web-interface/nav"));
            return nav?["data"]?["uname"]?.GetValue<string>();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException) { return null; }
    }

    /// <summary>Resolving: the kept sign-in's cookies into <paramref name="jar"/> (nothing when not signed in).</summary>
    public static void LoadInto(CookieContainer jar)
    {
        if (DataFolder is not { } data || !File.Exists(Path.Combine(data, CookieFile))) return;
        try
        {
            if (JsonNode.Parse(File.ReadAllText(Path.Combine(data, CookieFile))) is not JsonArray list) return;
            Add(jar, list.Select(c => (c?["name"]?.GetValue<string>(), c?["value"]?.GetValue<string>(), c?["domain"]?.GetValue<string>(), c?["path"]?.GetValue<string>())));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { }
    }

    private static void Add(CookieContainer jar, IEnumerable<(string? Name, string? Value, string? Domain, string? Path)> cookies)
    {
        foreach (var (name, value, domain, path) in cookies)
        {
            if (name is not { Length: > 0 } || value is null || domain is not { Length: > 0 }) continue;
            try { jar.Add(new Cookie(name, value, path ?? "/", domain)); }
            catch (CookieException) { } // a value Bilibili set that .NET won't take: not one the sign-in needs
        }
    }

    private static string Write(Action<Utf8JsonWriter> write)
    {
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer)) write(w);
        return Encoding.UTF8.GetString(buffer.ToArray());
    }
}
