# FFmpeg third-party notice

The Windows workflow downloads the FFmpeg Essentials build from:

- https://www.gyan.dev/ffmpeg/builds/
- Build archive: `ffmpeg-release-essentials.zip`

FFmpeg is a separate third-party project. Its license depends on the exact build configuration and enabled libraries. The Essentials build may include GPL components such as libx264. Review the included license files in the upstream archive and the following resources before redistributing the portable archive publicly:

- https://ffmpeg.org/legal.html
- https://ffmpeg.org/license.html
- https://github.com/GyanD/codexffmpeg

The FFmpeg executables and their adjacent runtime DLL dependencies are bundled under `tools/` as separate command-line programs; the application invokes them as child processes and does not link to FFmpeg libraries.
