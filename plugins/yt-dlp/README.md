# yt-dlp (YouTube)

Opens YouTube links with [yt-dlp](https://github.com/yt-dlp/yt-dlp) and
[Deno](https://github.com/denoland/deno). Both programs are packaged unchanged, as their projects
released them; `LICENSES.txt` names their licences. Packaged by Haoyong; `plugin.json` and
`build.ps1` are under the MIT License. Not affiliated with YouTube.

## Test links

- https://www.youtube.com/watch?v=jNQXAC9IVRw
- https://youtu.be/jNQXAC9IVRw
- https://www.youtube.com/watch?v=aqz-KE-bpKQ

## Build

`./build.ps1` downloads the two programs from their official releases, checks their SHA-256 and
writes the plugin folder to `out/`.
