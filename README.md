<p align="center"><img src="assets/mascot/clipgoblin-mascot-256.png" width="128" alt="ClipGoblin"></p>

# ClipGoblin

A small, fast desktop app that hoards your Instant Replays from NVIDIA or AMD: browse and clean up recordings, cut clips, upload to YouTube.

> Status: **early releases**. Library, player, clip export and YouTube
> upload work; feedback is welcome in the issues.

## Download

Get the Windows installer or the portable zip from the
[releases page](https://github.com/darinkes/ClipGoblin/releases). The
installer is per-user (no admin rights) and updates itself. More on the
[website](https://darinkes.github.io/ClipGoblin/).

The downloads are not code signed yet, so Windows SmartScreen may say
"Windows protected your PC" when you first start them: choose *More info*,
then *Run anyway*. More on
[code signing](https://darinkes.github.io/ClipGoblin/code-signing.html).

## Build

Requirements (Windows): .NET 10 SDK, Visual Studio 2022 with the *Desktop development with C++* workload (for Native AOT).

```powershell
./tools/fetch-deps.ps1          # downloads libmpv (LGPL build, includes ffmpeg) into deps/
dotnet build
dotnet test
./tools/publish.ps1             # Native AOT build into publish/win-x64/
```

Run: `dotnet run --project src/ClipGoblin.App`

## Layout

| Path | What |
|---|---|
| `src/ClipGoblin.App` | Avalonia UI (views, view models, `MpvVideoView` control) |
| `src/ClipGoblin.Core` | Replay folder detection, later library/scanner/database |
| `src/ClipGoblin.Media` | libmpv interop: player, probing, thumbnails, later clip export |
| `tests/ClipGoblin.Tests` | xUnit v3 tests |
| `tools/` | Dependency download and publish scripts |

## Debugging

Set `CLIPGOBLIN_MPV_LOG=C:\path\mpv.log` to get mpv's verbose log.

## License

ClipGoblin is licensed under the [MIT License](LICENSE).

libmpv (with ffmpeg linked in) is bundled as a separate LGPL build; see
`deps/win-x64/LICENSE.libmpv.txt`.
