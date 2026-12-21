# ClipGoblin — Agent Guide

Guidance for coding agents (and humans) working on this repository.

## Project Context

ClipGoblin is a small, fast desktop app to manage NVIDIA and AMD Instant Replays:
browse and clean up recordings, cut clips from them and upload clips to
YouTube. It is a .NET 10 Avalonia app using MVVM, published as a Native AOT
single executable.

- **Platforms:** Windows first (NVIDIA and AMD Instant Replay are Windows-only);
  keep code cross-platform-capable via Avalonia and `OperatingSystem` guards.
- **Goal:** ship ready to use for end users (installer, auto-update, signed).

### Roadmap

| Phase | Content | Status |
|-------|---------|--------|
| 0 | Skeleton, AOT build, libmpv video spike | done |
| 1 | Library: scan, thumbnails, games, search/sort, rename, delete | done |
| 2 | Player: timeline, volume, audio tracks, shortcuts | done |
| 3 | Clip editor: in/out marks, lossless and NVENC export, presets | done |
| 4 | YouTube upload: OAuth (loopback), resumable upload, queue | done |
| 5 | UI/UX round: review the whole app from the target group's view | done, user tests open |
| 6 | Polish and release: installer, code signing, folder watcher | in progress |

Open points from finished phases:

- **Phase 4:** YouTube stays hidden unless the build has a Google OAuth
  client (git-ignored `youtube-client.local.props` or
  `CLIPGOBLIN_YOUTUBE_CLIENT_ID`/`_SECRET`). The real end-to-end upload
  works. The OAuth app is "In production" since 2026-11-29 but not yet
  verified: users see Google's "unverified app" warning (at most 100
  users), and until the YouTube API audit has passed, YouTube forces
  every upload to private, whatever the user chose. The material for both
  reviews is in [design/google-verification.md](design/google-verification.md).
- **Tags:** built-in tags (Replay, Highlight, Clip, On YouTube) are set
  automatically; the user can add or remove any tag on a recording and
  recolour built-in tags, but never delete them (`Core/Tags`). Next: tags
  of the user's own, which plug into `TagService.All` and the same UI.
- **"On YouTube" tag:** set from a local history of ClipGoblin's uploads,
  checked against the channel with the `youtube.readonly` scope (added to
  the consent screen in test mode). The Google review must cover that
  scope too: justify it and show the channel check in the demo video.

UI/UX round (phase 5), once all main features exist:

- **Target group:** PC gamers with an NVIDIA or AMD card who record with Instant
  Replay. They are not video editors and want to get from "that was a
  great moment" to a shared clip in under a minute; many recordings pile
  up and eat disk space.
- **Personas and journeys:** write short personas, then walk the key
  journeys end to end: first start (finding the replays), finding a
  moment, cutting a clip, uploading it, cleaning up old recordings.
- **Review:** usability heuristics (feedback, wording, consistency, error
  prevention and recovery), discoverability of features and shortcuts,
  empty, loading and error states, first-run experience, keyboard and
  mouse paths, accessibility (contrast, scaling, screen readers) and
  layout from small windows to 4K.
- **Validation:** screenshots of every screen, and ideally a few real
  gamers trying the journeys while thinking aloud.
- **Result:** a prioritised list of findings, fixed in small commits.

Release details for phase 6:

- **Done:** Velopack `Setup.exe` (per-user install, Start menu entry,
  uninstaller) with auto-update from GitHub Releases, plus a portable zip,
  built by `release.yml` from a version tag with the YouTube client from
  the repository secrets; the replay folder watcher
- **Open:** the first release (tag only with the maintainer's go), the
  Google API audit (see phase 4), code signing: the SignPath Foundation
  did not approve the application for now (November 2026), so releases
  ship unsigned and SmartScreen warns on first start. The application
  material stays in
  [design/signpath-application.md](design/signpath-application.md) for
  a later attempt
- Optionally Microsoft Store (MSIX) and winget

## Tech Stack

- **.NET 10** / C# 14, central package management (`Directory.Packages.props`)
- **Avalonia 12** with compiled bindings (`x:DataType` everywhere)
- **CommunityToolkit.Mvvm 8.4** — `[ObservableProperty]` partial properties,
  `[RelayCommand]`
- **libmpv** (LGPL build) for playback, rendered into an `OpenGlControlBase`
  through the mpv render API (ANGLE / D3D11 on Windows). A headless mpv
  instance also probes files and writes thumbnails, so ffmpeg is not shipped
  separately: it is linked into libmpv
- **SQLite** (`Microsoft.Data.Sqlite`) for the media-info cache, later tags
  and favorites; settings as JSON via a source-generated serializer
- **xUnit v3** on the Microsoft Testing Platform (see `global.json`)
- **Native AOT** publish; every shipped project is `IsAotCompatible`

## Layout

```
src/
  ClipGoblin.App/        Avalonia UI
    Controls/            MpvVideoView (mpv → OpenGL framebuffer)
    Resources/           UI texts: <Area>Strings.resx (English) and
                         <Area>Strings.de.resx (German), Texts helper
    Services/            AppServices (composition), MediaLoader, dialogs,
                         IUiDispatcher, Format
    ViewModels/          MainWindow, Library, Player, Recording, GameGroup
    Views/               MainWindow, LibraryView, PlayerView, MessageDialog
    App.axaml(.cs)       Composition root: services and view models wired by hand
  ClipGoblin.Core/       No UI. Replay folder detection, file name parser,
                         library scanner, SQLite database, settings,
                         platform file actions (Recycle Bin, reveal, rename)
  ClipGoblin.Media/      No UI. libmpv interop + MpvPlayer/MpvGlRenderer,
                         MpvMediaTools (headless probe and thumbnails)
tests/ClipGoblin.Tests/  xUnit v3 tests for Core and Media
tools/                   fetch-deps.ps1 (libmpv), publish.ps1 (AOT),
                         update-screenshot.ps1 (website screenshot)
assets/icon/             App icon: SVG masters (full, small, 16 px); render.ps1
                         regenerates the PNG, ICO and favicon copies
assets/mascot/           Goofy mascot for README, website and social preview
```

Dependencies point inwards: App → Media → Core. Core and Media never
reference Avalonia.

## Commands

```powershell
./tools/fetch-deps.ps1                     # once: libmpv into deps/ (git-ignored)
dotnet build                               # must stay at 0 warnings
dotnet test
dotnet run --project src/ClipGoblin.App
dotnet format --verify-no-changes
./tools/publish.ps1                        # Native AOT build into publish/win-x64/
./tools/update-screenshot.ps1              # website screenshot from the AOT build
```

Debugging playback: set `CLIPGOBLIN_MPV_LOG=<file>` for mpv's verbose log.
Debugging the app's decisions (e.g. what the YouTube channel check got and why
a recording keeps or loses "On YouTube"): set `CLIPGOBLIN_LOG=<file>`. It is
off by default because the log can hold YouTube data.
Testing with other files: `ClipGoblin.exe --folder <path>` uses that folder
for one session without changing the saved settings.
App data (database, thumbnails, settings) lives in `%LOCALAPPDATA%\ClipGoblin`;
`--data <path>` uses another folder for it, so tests leave the user's settings,
upload list and upload history alone.

## Coding Standards

Follow the Microsoft C# coding conventions and identifier naming rules.
`.editorconfig` encodes the checkable parts and `EnforceCodeStyleInBuild`
turns violations into build warnings. **Readable code beats clever code.**

- `var` only when the type is apparent from the right side (`new Foo()`);
  never for `foreach` loop variables
- Always braces; one statement and one declaration per line
- Comments on their own line, as full sentences (capital letter, period);
  explain *why*, not *what*
- Naming: `_camelCase` private fields, `s_camelCase` private static fields,
  PascalCase constants; descriptive names, no abbreviations like `p`, `r`, `m`
- Catch specific exceptions (`catch (Exception e) when (e is ...)`), never bare
- Prefer small named methods over dense one-liners and stacked ternaries
- File-scoped namespaces, `sealed` classes where possible

### Texts and languages

ClipGoblin speaks English and German; [design/i18n.md](design/i18n.md) has
the details, the German style guide and the glossary.

- Never hard-code text the user sees. Add it to the area's `*Strings.resx`
  and `*Strings.de.resx` and use `{x:Static res:LibraryStrings.Key}` in AXAML
  or `LibraryStrings.Key` in code; `Texts.Format` and `Texts.ForCount` fill in
  values and counts.
- Write the German, don't translate it: "du", short, natural for German
  gamers, keeping the English terms they use (Clip, Upload, Tags…).
- Check new texts in both languages in the app (`--data` on a folder whose
  `settings.json` has `"Language": "de"`), at the real widths.

### MVVM rules

- View models are UI-agnostic: no `Window`, `Dispatcher` or dialogs; use
  `IDialogService` and `IUiDispatcher`. (Exception: `RecordingViewModel`
  holds an Avalonia `Bitmap` thumbnail.)
- Code-behind only for view concerns (`InitializeComponent`, focus, gestures)
- `[ObservableProperty]` on partial properties; async commands return `Task`
- Mutate bound collections on the UI thread only

### Native AOT rules

- No reflection: `LibraryImport` for P/Invoke, source-generated JSON and regex,
  compiled bindings only (no `{ReflectionBinding}`)
- After UI changes, smoke-test the AOT build (`./tools/publish.ps1`), not
  just `dotnet run`
- After bigger UI changes (layout, colours, anything visible in the library),
  also refresh the website screenshot with `./tools/update-screenshot.ps1`
  and look at it before committing: it is published as is

## Commit Messages

Match the maintainer's style:

- Subject: imperative, no `feat:`-style prefix, no trailing period, short
- Blank line, then a body **hard-wrapped at 72 characters** — prose that
  explains why and the context, not a list of edited files
- Trivial changes: subject only
- Small, reviewable commits; each one should build on its own

## Gotchas

- **mpv video track dropped:** with `vo=libmpv`, loading a file before a
  render context exists makes mpv disable video. `MpvPlayer` queues `Load()`
  until a renderer is attached — keep it that way.
- **Render context lifetime:** `MpvGlRenderer` must be disposed (with the GL
  context current) before `MpvPlayer`.
- **AOT link fails with "vswhere.exe not found":** the ILCompiler needs
  `vswhere` on PATH; `tools/publish.ps1` handles it.
- **Tests:** the Recycle Bin test is opt-in (`CLIPGOBLIN_TEST_RECYCLE=1`)
  because it really fills the user's bin.
- **NVIDIA replay folder:** read from
  `HKCU\Software\NVIDIA Corporation\Global\ShadowPlay\NVSPCAPS\DefaultPathW`
  (REG_BINARY, UTF-16, null-terminated); undocumented, so the user setting wins.
- **AMD ReLive folder:** read from `HKCU\Software\AMD\DVR\CaptureFileOutput`
  (REG_SZ, e.g. `…\Videos\Radeon ReLive`), checked after NVIDIA. AMD saves
  into `<folder>\<Game>\<Game>_replay_YYYY.MM.DD-HH.MM.mp4`; "Radeon
  ReLive" and "NVIDIA" are skipped as game folders when the root is higher up.
  Manual recordings drop `_replay_` (`<Game>_YYYY.MM.DD-HH.MM.mp4`); desktop
  recordings use the game name `unknown`, in the file and the folder, and
  land in "Other recordings". AMD's `replay_cache` working folder (buffer
  pieces written every second) is ignored by the scanner and the watcher.
- **Avalonia 12:** `TextBox.PlaceholderText` (not `Watermark`),
  `TopLevel.GetTopLevel(control)` for platform services.
- **Slow lists from styles:** no `ContainerQuery` and no `:is(Control).x`
  selectors where they reach the library's cards or rows. Avalonia then
  watches every element of every item, and with a hundred recordings a
  filter or sort froze the window for seconds. Name the control type
  (`TextBlock.x`) and set width classes from code-behind instead. Measure
  with 100+ recordings (`--folder` on a real library, `--data` on a temp
  folder) after list changes; `dotnet-trace` finds such hot spots.
- **Velopack package ID is `ClipGoblin.App`:** Setup installs into
  `%LOCALAPPDATA%\<packId>` and uninstall deletes that folder, so it must
  not be `ClipGoblin` (the data folder). Never change it after the first
  release; installed copies find their updates by it.
