# ClipGoblin — Claude Code

@AGENTS.md

## Claude-specific

### Skills

Load the matching dotnet-agent-kit skill before working in its area:

- `desktop-mvvm` — Avalonia 12 + CommunityToolkit.Mvvm (read
  `references/avalonia.md` for Avalonia 12 API changes)
- `native-aot` — anything touching reflection, JSON, P/Invoke or publishing
- `modern-csharp` — C# 14 idioms (within the conventions above)
- `testing` / `tdd` — xUnit v3 tests
- `verify` — before committing a feature: build, tests, vulnerable
  packages, format, diff review
- `ci-cd` — GitHub Actions workflows

### Workflow

- Commit on your own in small, reviewable commits using the message style
  above (write the message to a file and use `git commit -F`). Pushing or
  creating releases still needs the maintainer's go-ahead.
- Verify UI changes in the running app (screenshots), including the AOT build.
- Never delete or rename the user's real recordings while testing; cancel
  dialogs or use a temporary folder.
