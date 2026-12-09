# Web Video

By Haoyong. Plays the video of web pages no other plugin is for: it opens the page in Microsoft
Edge, out of sight and with an empty profile, and finds the video the page plays. Not for videos
protected by DRM.

`Cdp.cs`, `Browsers.cs` and `Text.cs` are also compiled into the Bilibili and Douyin plugins.

## Test links

- https://www.w3schools.com/html/html5_video.asp
- https://developer.mozilla.org/en-US/docs/Web/HTML/Reference/Elements/video
- https://test-streams.mux.dev/x36xhzz/x36xhzz.m3u8 (plays as a stream, without the plugin)

## Build

`./build.ps1` writes the plugin folder to `out/`.
