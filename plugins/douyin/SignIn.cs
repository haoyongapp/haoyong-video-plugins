// douyin --sign-in  (Settings › Plugins › Sign In…, windows/docs/plugins.md)
//
// Opens douyin.com in a Microsoft Edge window of its own (a new, empty profile, deleted
// afterwards). Douyin asks a visitor to sign in there (QR code with the Douyin app, or a code by
// text message); the person does it themselves, and any "are you a robot" check too. Once Douyin
// has set its sign-in cookie (sessionid), the window closes; the douyin.com cookies are kept in
// the data folder (HAOYONG_PLUGIN_DATA) with account.json naming the account. Lists and links
// then open Douyin's pages with them. Sign Out in Settings deletes the folder.
using System.Diagnostics;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Douyin;

internal static partial class SignIn
{
    public static async Task<int> RunAsync()
    {
        if (Store.Folder is null) throw new Failure("no data folder (HAOYONG_PLUGIN_DATA): sign in from Haoyong Video's Settings › Plugins");
        await using var edge = await Edge.StartAsync(window: true, appUrl: Links.Recommended);
        string? name = null;
        var notSignedIn = false;
        edge.Watch = u => u.AbsolutePath.StartsWith("/aweme/v1/web/user/profile/self", StringComparison.Ordinal);
        edge.OnJson += (_, json) =>
        {
            if (Awemes.Str(json["user"], "nickname") is { } n) name = n;
            else if (Awemes.Long(json, "status_code") == 8) notSignedIn = true;
        };

        // Douyin sets its sign-in cookie (sessionid) before it is done: a new device is asked for a
        // code by text message, or a check, after it. So: the cookie, and then a few quiet seconds
        // with nothing on the page asking for a code or a check; the page is never left meanwhile.
        JsonArray cookies;
        var quiet = 0;
        var withCookie = 0; // seconds: a page that keeps such words up (not a dialog) doesn't hold it open for ever
        while (true)
        {
            await Task.Delay(1000);
            if (!await edge.HasWindowAsync()) throw new Failure("The sign-in window was closed before signing in.");
            cookies = await edge.CookiesAsync();
            var cookie = cookies.Any(c => c?["name"]?.GetValue<string>() is "sessionid" or "sessionid_ss" && c["value"]?.GetValue<string>() is { Length: > 0 });
            withCookie = cookie ? withCookie + 1 : 0;
            var asking = cookie && withCookie < 120 && await edge.EvaluateAsync(AskingScript) == "1";
            quiet = cookie && !asking ? quiet + 1 : 0;
            if (asking) Program.Debug("signing in: the page asks for a code or a check");
            if (quiet < 4) continue;

            // The account's name: from Douyin's own "who am I", which its pages ask once signed in;
            // else from the person's page, which also says whether the sign-in took.
            if (name is null)
            {
                notSignedIn = false;
                await edge.NavigateAsync("https://www.douyin.com/user/self");
                var clock = Stopwatch.StartNew();
                while (name is null && !notSignedIn && clock.Elapsed < TimeSpan.FromSeconds(12)) await Task.Delay(300);
                if (name is null && !notSignedIn && TitleName().Match(await edge.EvaluateAsync("document.title")) is { Success: true } m) name = m.Groups[1].Value;
                if (notSignedIn)
                {
                    Program.Debug("signing in: not yet");
                    await edge.NavigateAsync(Links.Recommended);
                    quiet = 0;
                    continue;
                }
            }
            break;
        }
        Program.Debug("signed in");
        cookies = await edge.CookiesAsync();
        Store.SaveSignIn(cookies, name ?? "");
        await edge.CloseAsync();
        return 0;
    }

    /// <summary>"1" while the page shows something asking for a code (text message) or a check
    /// (a field or line naming one, or a check's frame), else "".</summary>
    private const string AskingScript = """
        (() => {
          const shown = e => { const r = e.getBoundingClientRect(); return r.width > 0 && r.height > 0; };
          const asks = /验证码|安全验证|身份验证|验证身份|短信验证|手机验证|请完成验证|拖动|滑块/;
          for (const i of document.querySelectorAll('input')) if (shown(i) && asks.test(i.placeholder || '')) return '1';
          for (const e of document.querySelectorAll('div, span, p, button, h1, h2, h3, label'))
            if (e.children.length <= 2 && shown(e) && asks.test(e.textContent || '') && (e.textContent || '').length < 60) return '1';
          for (const f of document.querySelectorAll('iframe')) {
            const r = f.getBoundingClientRect();
            if (r.width > 150 && r.height > 150 && /verify|captcha|rmc\.bytedance|verifycenter/i.test(f.src || '')) return '1';
          }
          return '';
        })()
        """;

    /// <summary>A profile page's title: "&lt;name&gt;的抖音 - 抖音".</summary>
    [GeneratedRegex(@"^(.+?)的抖音")] private static partial Regex TitleName();
}
