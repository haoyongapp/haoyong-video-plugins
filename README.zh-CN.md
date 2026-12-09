# 好用视频插件

[好用视频 Windows 版](https://video.haoyong.app/)（1.2 或更高版本）的插件。插件让播放器能打开某个网站的视频链接，并在“发现”页里浏览这个网站的列表。

[English](README.md)

## 谁写的，好用验证什么

这里的插件由各自的作者编写，作者写在每个插件的 `plugin.json` 里。好用在签名前只验证一件事：插件能安装，并且能和当前版本的播放器一起工作。好用不审查插件的程序做了什么。

**安装插件的风险由你自己承担。** 插件会在你的电脑上运行它自己的程序。每个插件的源码都在这个仓库里，安装前你可以自己看，或者请你信任的人看。

插件不是这些网站的官方应用，和这些网站没有关联。使用时请遵守各网站的条款。

## 插件

| 插件 | 能打开 | 作者 | 源码 |
|---|---|---|---|
| YouTube (yt-dlp) | YouTube 链接 | yt-dlp 贡献者；由好用打包 | [plugins/yt-dlp](plugins/yt-dlp) |
| 哔哩哔哩 | bilibili.com 的视频和直播间，带弹幕 | 好用 | [plugins/bilibili](plugins/bilibili) |
| 抖音 | douyin.com 的视频和直播间 | 好用 | [plugins/douyin](plugins/douyin) |
| 网页视频 | 其他插件不负责的网页里的视频 | 好用 | [plugins/web-video](plugins/web-video) |

在[插件页](https://video.haoyong.app/plugins/)下载。

## 安装

1. 从[插件页](https://video.haoyong.app/plugins/)下载插件的 `.zip`。
2. 在好用视频里打开 设置 › 插件，选择“从文件安装…”，选中这个文件。
3. 按 Ctrl+U（打开网址），输入这个网站的视频链接。

## 写一个插件

见 [CONTRIBUTING.zh-CN.md](CONTRIBUTING.zh-CN.md)。

## 报告问题

提一个 issue。如果某个插件有危害行为，请在标题里写明：我们会先下架，再调查。
