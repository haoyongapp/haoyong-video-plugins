# Haoyong Video plugins

Plugins for [Haoyong Video for Windows](https://video.haoyong.app/) (1.2 or later). A plugin lets
the player open video links from a website, and browse that website's lists in the Discover tab.

[简体中文](README.zh-CN.md)

## Who makes them, and what Haoyong checks

Plugins here are written by their authors, named in each plugin's `plugin.json`. Haoyong checks
one thing before signing a plugin: that it installs and works with the current version of the
player. Haoyong does not audit what a plugin's program does.

**You install a plugin at your own risk.** A plugin runs its own program on your PC. Every
plugin's source is in this repository, so you can read it, or ask someone you trust to, before
installing.

Plugins are not the websites' own apps and are not affiliated with them. Follow each website's
terms when you use one.

## Plugins

| Plugin | Opens | Author | Source |
|---|---|---|---|
| YouTube (yt-dlp) | YouTube links | yt-dlp contributors; packaged by Haoyong | [plugins/yt-dlp](plugins/yt-dlp) |
| Bilibili | bilibili.com videos and live rooms, with danmaku | Haoyong | [plugins/bilibili](plugins/bilibili) |
| Douyin | douyin.com videos and live rooms | Haoyong | [plugins/douyin](plugins/douyin) |
| Web Video | The video on web pages no other plugin is for | Haoyong | [plugins/web-video](plugins/web-video) |

Download them from the [Plugins page](https://video.haoyong.app/en/plugins/).

## Install

1. Download the plugin's `.zip` from the [Plugins page](https://video.haoyong.app/en/plugins/).
2. In Haoyong Video, open Settings › Plugins, choose Install from File… and pick the file.
3. Press Ctrl+U (Open URL) and enter a video link from that website.

## Write one

See [CONTRIBUTING.md](CONTRIBUTING.md).

## Report a problem

Open an issue. If a plugin does something harmful, say so in the title: it is taken down first
and looked at after.
