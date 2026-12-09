# Submitting a plugin

[简体中文](CONTRIBUTING.zh-CN.md)

## How it goes

1. Fork this repository and add your plugin in `plugins/<id>/` (copy `plugins/_template`).
2. Test it in the player: Settings › Plugins › Developer mode, then Install from File….
3. Open a pull request. Fill in the checklist.
4. A maintainer builds it, installs it and opens the test links you gave. If it works with the
   current player, it is signed and its `.zip` is published on the
   [Plugins page](https://video.haoyong.app/en/plugins/).

Every new version goes through the same steps. There is no promised review time, and a
submission can be declined.

## What goes in `plugins/<id>/`

- `plugin.json`: see below.
- The program's source, and a `build.ps1` that produces the finished plugin folder in `out/`.
- `README.md`: what the plugin opens, and three or more public links to test it with.
- `LICENSE`: an open-source licence (MIT, Apache-2.0, BSD or GPL).

Source only. No compiled programs in the pull request. If your plugin needs someone else's
program (yt-dlp, for example), `build.ps1` downloads it from that project's official release and
checks its SHA-256.

## `plugin.json`

```json
{
  "id": "example",
  "name": "Example",
  "version": "0.1.0",
  "author": "your name or GitHub handle",
  "description": "Opens example.com videos. Not affiliated with example.com.",
  "homepage": "https://github.com/haoyongapp/haoyong-video-plugins/tree/main/plugins/example",
  "resolver": {
    "sites": ["example.com"],
    "command": "example-resolver.exe",
    "args": ["{url}"],
    "timeout": 30
  }
}
```

- `id`: lowercase letters, digits, `.`, `_`, `-`. It is also the folder's name.
- `author`: you. Don't use a website's or a company's name as if the plugin were theirs.
- `sites`: host names; each also matches its subdomains. No wildcards.
- `command`: an `.exe` in the plugin's folder. It runs there, without a window.
- `args`: `{url}` is the link, `{dir}` the plugin's folder.
- `timeout`: seconds, 5 to 300.

## What the program prints

The player runs the program with the link. On success the program exits with code 0 and prints
JSON to stdout, in the shape `yt-dlp -J` prints. The player reads:

- `url` for one stream, or `requested_formats` for separate video and audio.
- `http_headers`: sent with every request.
- `title`, `duration`, `thumbnail` or `thumbnails`.
- `subtitles` or `requested_subtitles`: `vtt`, `srt` or `ass`.
- `is_live`: `true` for a live broadcast.

On failure it exits with another code and prints `ERROR: <what went wrong>` to stderr; the
player shows that line. `HAOYONG_LANGUAGE` holds the player's language, so the message can be in
it.

A plugin may hand over only addresses on the web (`http`, `https`; for video and sound also
`rtmp` and `rtsp`). Files and servers on the PC or its local network are dropped.

## Not accepted

- Plugins that get around DRM or a paywall, or that play what the person's account may not watch.
- Plugins for websites whose main content is adult material.
- Programs that send out anything about the person or the PC, show ads, mine, or download and
  run more code after installing.
- Programs that read or change the person's files outside the plugin's own data folder.
- Hidden or obfuscated source.

A plugin that signs in keeps what it needs in its own data folder (`HAOYONG_PLUGIN_DATA`) and
sends it only to the website it signs in to.

## What signing means

The signature says the plugin was built from the source in this repository and works with the
player. It is not a safety audit. People who install your plugin do so at their own risk, and
you answer for what your plugin does.
