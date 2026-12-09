// Finding the browser and its DevTools address; shared with the Bilibili plugin (its sign-in window).
using System.Diagnostics;
using Microsoft.Win32;

namespace WebVideo;

internal static class Browsers
{
    /// <summary>Microsoft Edge (it comes with Windows), else Chrome.</summary>
    public static string? Find()
    {
        foreach (var name in new[] { "msedge.exe", "chrome.exe" })
            foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
                if (hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\" + name)?.GetValue(null) is string path && File.Exists(path.Trim('"')))
                    return path.Trim('"');
        string[] known =
        [
            @"%ProgramFiles(x86)%\Microsoft\Edge\Application\msedge.exe", @"%ProgramFiles%\Microsoft\Edge\Application\msedge.exe",
            @"%ProgramFiles%\Google\Chrome\Application\chrome.exe", @"%LocalAppData%\Google\Chrome\Application\chrome.exe",
        ];
        return known.Select(Environment.ExpandEnvironmentVariables).FirstOrDefault(File.Exists);
    }

    /// <summary>The browser's own User-Agent as a window would send it (headless ones say "Headless", which some sites refuse).</summary>
    public static string UserAgent(string browser)
    {
        var version = FileVersionInfo.GetVersionInfo(browser).ProductVersion ?? "131.0.0.0";
        var major = version.Split('.')[0];
        var edge = Path.GetFileName(browser).Equals("msedge.exe", StringComparison.OrdinalIgnoreCase);
        return $"Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/{major}.0.0.0 Safari/537.36" + (edge ? $" Edg/{version}" : "");
    }

    /// <summary>The browser's DevTools address, from the DevToolsActivePort file it writes in its profile.</summary>
    public static async Task<Uri?> DevToolsAddress(string profile, Process process, TimeSpan wait)
    {
        var file = Path.Combine(profile, "DevToolsActivePort");
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < wait && !process.HasExited)
        {
            try
            {
                if (File.Exists(file) && File.ReadAllLines(file) is [var port, var path, ..] && int.TryParse(port, out _))
                    return new Uri($"ws://127.0.0.1:{port}{path}");
            }
            catch (IOException) { }
            await Task.Delay(100);
        }
        return null;
    }
}
