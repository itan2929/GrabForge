# Third-party components

GrabForge's own source is MIT licensed. This does not relicense external components.

## Distributed runtime and test dependencies

- .NET / WPF: https://github.com/dotnet/runtime and https://github.com/dotnet/wpf — MIT; the package's `licenses/` directory retains the chosen .NET distribution's license and third-party notices.
- xUnit / Microsoft.NET.Test.Sdk: development/test dependencies, not included in the application package. See each NuGet package's license.

## Design workflow

Design workflow: [unslop](https://github.com/heydamir/unslop) by Damir Sokolovsky ([@heydamir](https://x.com/heydamir)), [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). Its guidance informed the native WPF redesign; the skill and its reference images are not bundled with the application.

## Tools acquired at the user's request

Tools are stored separately in `tools/` and are not included in the application ZIP.

- yt-dlp official Windows executable: https://github.com/yt-dlp/yt-dlp — consult the upstream LICENSE and bundled third-party notices for the executable distribution (not only source license).
- FFmpeg GPL Windows build: https://github.com/FFmpeg-Builds/FFmpeg-Builds and https://ffmpeg.org/legal.html — the selected static build includes upstream third-party dependencies. Source and build instructions are available upstream.
- Deno: https://github.com/denoland/deno — MIT and bundled third-party notices.

Each installed tool directory records the exact asset URL, SHA-256 and license/source URL in `SOURCE.txt` and installation metadata. Licenses present in downloaded archives are retained.

Do not assume that downloading tools separately removes their licensing requirements if you redistribute those tools yourself.
