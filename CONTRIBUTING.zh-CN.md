# 提交插件

[English](CONTRIBUTING.md)

## 流程

1. Fork 这个仓库，把插件放在 `plugins/<id>/` 里（复制 `plugins/_template`）。
2. 在播放器里测试：设置 › 插件 › 开发者模式，然后“从文件安装…”。
3. 提交 pull request，填好检查清单。
4. 维护者构建、安装，并打开你给的测试链接。能和当前版本的播放器一起工作，就签名，并把 `.zip` 发布到[插件页](https://video.haoyong.app/plugins/)。

每个新版本都走同样的流程。审核时间不作保证，提交也可能被拒绝。

## `plugins/<id>/` 里放什么

- `plugin.json`：见下文。
- 程序的源码，和一个 `build.ps1`，它把完整的插件文件夹生成到 `out/`。
- `README.md`：插件能打开什么，以及至少三个可公开访问的测试链接。
- `LICENSE`：开源许可证（MIT、Apache-2.0、BSD 或 GPL）。

只收源码，pull request 里不要放编译好的程序。如果插件需要别人的程序（比如 yt-dlp），由 `build.ps1` 从那个项目的官方发布页下载，并核对 SHA-256。

## `plugin.json`

```json
{
  "id": "example",
  "name": "Example",
  "version": "0.1.0",
  "author": "你的名字或 GitHub 用户名",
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

- `id`：小写字母、数字、`.`、`_`、`-`，同时也是文件夹名。
- `author`：你自己。不要写成网站或公司的名字，让人以为插件是它们出的。
- `sites`：主机名，子域名也算在内。不能用通配符。
- `command`：插件文件夹里的一个 `.exe`，在这个文件夹里运行，不显示窗口。
- `args`：`{url}` 是链接，`{dir}` 是插件的文件夹。
- `timeout`：秒数，5 到 300。

## 程序输出什么

播放器带着链接运行程序。成功时，程序以退出码 0 结束，并向 stdout 输出 JSON，格式和 `yt-dlp -J` 的输出一样。播放器读取：

- `url`（单个流），或 `requested_formats`（视频和音频分开）。
- `http_headers`：每个请求都会带上。
- `title`、`duration`、`thumbnail` 或 `thumbnails`。
- `subtitles` 或 `requested_subtitles`：`vtt`、`srt` 或 `ass`。
- `is_live`：直播时为 `true`。

失败时，以其他退出码结束，并向 stderr 输出 `ERROR: <出了什么问题>`，播放器会显示这一行。`HAOYONG_LANGUAGE` 是播放器的语言，错误信息可以用这种语言写。

插件只能交回网络上的地址（`http`、`https`；视频和声音还可以是 `rtmp`、`rtsp`）。本机文件和本机或局域网里的服务器会被丢弃。

## 不接受

- 绕过 DRM 或付费墙的插件，或者播放用户账号无权观看的内容的插件。
- 针对以成人内容为主的网站的插件。
- 向外发送用户或电脑信息、显示广告、挖矿，或者安装后再下载并运行其他代码的程序。
- 读取或修改插件自己的数据文件夹以外的用户文件的程序。
- 隐藏或混淆的源码。

需要登录的插件，把登录信息保存在自己的数据文件夹里（`HAOYONG_PLUGIN_DATA`），并且只发给它登录的那个网站。

## 签名的含义

签名表示：插件是从这个仓库里的源码构建的，并且能和播放器一起工作。签名不是安全审查。安装你的插件的人自己承担风险，你对插件的行为负责。
