# GexoClip

A Windows clipboard history manager: it keeps what you copy, text, copied file paths and images, and puts any of it back on the clipboard in one keystroke. It runs in the tray, opens from a global hotkey, and searches tens of thousands of entries instantly.

**Status: core rules and the hotkey experiment.** No application yet. The detailed plan is in [PLAN.md](PLAN.md).

## Shape

- **C#, .NET 8, WPF.** One language, one toolchain, Windows only.
- **Capture**: `AddClipboardFormatListener` and `WM_CLIPBOARDUPDATE`, no polling. The clipboard sequence number stops one copy being processed twice; a content hash makes copying the same thing twice one entry.
- **Formats**: plain text, copied file paths (`CF_HDROP`), the HTML and URL formats, and images (`CF_DIB`, `CF_DIBV5`, `PNG`).
- **Storage**: local SQLite with an FTS5 index for search. Images are files on disk named by their content hash, so the same picture is stored once; the database holds thumbnails, never the full image.
- **Retention**: unlimited. Nothing is deleted automatically.
- **Summon**: a configurable global hotkey, default `Win+V`, plus a tray icon. Starts with Windows, no administrator rights.
- **Paste back**: the item goes on the clipboard and you paste it. No auto-paste, no synthesized keystrokes.

## Keeping passwords out of the history

Password managers flag the copies they put on the clipboard so history tools skip them. GexoClip checks those flags before it reads any content, and records nothing from a flagged copy: no row, no hash, no image file, no log line. It also has a per-application ignore list, with remote-desktop and virtual-machine consoles on it by default, and a pause switch.

A clipboard manager that ignored those flags would put every password you copy into a plain SQLite file under your user profile, readable by anything running as you, and returned by a search for the site name. Section 3 of the plan treats this as a requirement rather than a feature, and section 8 records what the store still exposes even with the flags honoured.

## The `Win+V` question

Windows owns `Win+V` for its own clipboard history, so `RegisterHotKey` cannot take it. The only route is a low-level keyboard hook that swallows the combination before the shell sees it, with Windows' own clipboard history off. That cannot be proven anywhere but on the machine it will run on, so the repository carries one experiment to settle it:

```
powershell -ExecutionPolicy Bypass -File .\tools\hotkey-experiment.ps1
```

It changes nothing, asks two questions, and writes `hotkey-report.txt` with a verdict line: `register_or_hook`, `hook`, or `fallback`. See [docs/hotkey.md](docs/hotkey.md).

## Building and testing

Needs the .NET 8 SDK.

```
dotnet build GexoClip.sln -c Release
dotnet test tests/GexoClip.Core.Tests/GexoClip.Core.Tests.csproj
```

The core library has no Windows dependency, so its tests run on Linux and Windows; CI does both.

## Milestones

| | | |
| --- | --- | --- |
| M0 | Plan and repository | done |
| M1 | Core rules in C# with their tests | done |
| M2 | The hotkey experiment | script ready, awaiting his run |
| M3 | Storage, search, images on disk | next |
| M4 | Paste-back and the console probe | |
| M5 | The WPF shell: palette, tray, hotkey, settings | |
| M6 | Safety hardening and the audit | |
| M7 | Packaging and v1.0 | needs his approval before anything is published |
