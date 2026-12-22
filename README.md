# GexoClipboard

جيسكو كليب بورد

A Windows clipboard history manager: it keeps what you copy, text, copied file paths and images, and puts any of it back on the clipboard in one keystroke. It runs in the tray, opens from a global hotkey, and searches tens of thousands of entries instantly.

**Status: v1.0.1.** [Download the zip from Releases](https://github.com/abodo-git/GexoClipboard/releases/latest):
portable, self-contained, unsigned. The 72-hour soak and the device pass are open known limitations,
listed in the release notes rather than glossed over - they run on a real machine and had not run
when this was tagged. The plan is in [PLAN.md](PLAN.md), and the numbers for each milestone are in
[docs/](docs/).

![The palette](docs/palette.png)

*The palette: the search box, the list with a picture's thumbnail, and the keys along the
bottom.*

## Install

1. Download `GexoClipboard-1.0.1-win-x64.zip` from [Releases](https://github.com/abodo-git/GexoClipboard/releases/latest).
2. Check the download against the hash published beside it:

   ```
   Get-FileHash .\GexoClipboard-1.0.1-win-x64.zip -Algorithm SHA256
   ```

   Compare with the `.sha256` file in the same release. They must match.
3. Unzip it wherever you want the program to live, for example `%LOCALAPPDATA%\GexoClipboard`. That
   is the install: no installer, no administrator rights, nothing written to Program Files. The
   download is about 61 MB and about 141 MB unzipped, nearly all of it the .NET runtime carried
   inside the exe so that nothing has to be installed first.
4. Run `GexoClipboard.exe`. Windows will warn the first time - "Windows protected your PC" -
   because this release is unsigned and there is no certificate behind it. That warning is
   expected. The checksum in step 2 is how you verify what you downloaded: if it matches the
   `.sha256` published beside the zip, the file is the one built from this repository.
5. Press `Ctrl+Shift+Alt+V`. Enter puts the selected entry back on the clipboard.
6. To start with Windows, tick the checkbox in settings, or run `GexoClipboard.exe --autostart on`.

**No .NET runtime is needed.** The exe is self-contained; the .NET 8 desktop runtime does not have
to be installed, which matters on a Windows 10 machine that has never had it.

Your history is not in the folder you unzipped. It lives in `%LOCALAPPDATA%\GexoClipboard`:
`history.db`, `images\` and `settings.json`. Pass `--store <folder>` to put it somewhere else.

To uninstall, run `uninstall.ps1` from the same folder. It stops the app and asks one question, with
the size of the history in front of you: delete the history as well, or keep it. Nothing is deleted
before you answer.

## Shape

- **C#, .NET 8, WPF.** One language, one toolchain, Windows only.
- **Capture**: `AddClipboardFormatListener` and `WM_CLIPBOARDUPDATE`, no polling. The clipboard sequence number stops one copy being processed twice; a content hash makes copying the same thing twice one entry.
- **Formats**: plain text, copied file paths (`CF_HDROP`), the HTML and URL formats, and images (`CF_DIB`, `CF_DIBV5`, `PNG`).
- **Storage**: local SQLite with an FTS5 index for search. Images are files on disk named by the SHA-256 of their bytes, so the same picture is stored once; the database row holds the hash, path, dimensions, size, time, source program and a 256 px thumbnail, never the full image. The palette draws thumbnails and reads the full picture only when you select it.
- **Image encoding**: lossless WebP, but each picture is encoded both ways and the smaller file is kept, because WebP beats PNG on photographs and can lose to it on flat screenshots. The row records which format it stored. Conversion runs off the capture thread, paste-back decodes to PNG, and the setting only ever affects new captures.
- **Image cost, stated up front**: a 1080p screenshot is 300 KB to 2 MB, so fifty a day is 20 to 35 GB a year at unlimited retention. Settings shows the images folder size, the image count and the database size separately.
- **Retention**: unlimited by default, and nothing is ever deleted automatically unless you switch a cleanup rule on yourself. Cleanup by age, by total size, or by content type, with pinned entries always spared, and every cleanup shows the entry count, the bytes and the oldest and newest entry it will remove before it deletes anything.
- **Summon**: a configurable global hotkey, default `Ctrl+Shift+Alt+V`, plus a tray icon. Starts with Windows, no administrator rights.
- **Paste back**: the item goes on the clipboard and you paste it. No auto-paste, no synthesized keystrokes.

## Keeping passwords out of the history

Password managers flag the copies they put on the clipboard so history tools skip them. GexoClipboard checks those flags before it reads any content, and records nothing from a flagged copy: no row, no hash, no image file, no log line. It also has a per-application ignore list, with remote-desktop and virtual-machine consoles on it by default, and a pause switch.

A clipboard manager that ignored those flags would put every password you copy into a plain SQLite file under your user profile, readable by anything running as you, and returned by a search for the site name. Section 3 of the plan treats this as a requirement rather than a feature, and section 8 records what the store still exposes even with the flags honoured.

## The hotkey

Default `Ctrl+Shift+Alt+V`, configurable in settings. Every easier combination is already spoken for: Windows owns `Win+V` for its own clipboard history, `Win+Shift+V` cycles notifications, `Ctrl+Shift+V` is paste-as-plain-text in Chrome, Edge, Teams, Slack and Word, and `Alt+C` takes a menu key from the app you are in.

The hotkey goes through `RegisterHotKey`, which is first come, first served. When the combination is already taken the app says so in settings and in the tray and keeps the previous binding working, rather than going quiet. No keyboard hook, no synthesized keystrokes.

## Building and testing

Needs the .NET 8 SDK.

```
dotnet build GexoClipboard.sln -c Release
dotnet test GexoClipboard.sln
```

`tests/GexoClipboard.Store.Tests` includes a benchmark that builds 100,000 text entries
and 5,000 images and prints the palette and search times; the numbers are in
[docs/perf.md](docs/perf.md).

On Windows, the console probe drives the real clipboard:

```
gxcbprobe selftest                      # write, capture, put it back
gxcbprobe latency --count 10            # copy to row, and an excluded copy
gxcbprobe flags                         # each exclusion format on a real clipboard
gxcbprobe watch --seconds 10            # print each copy as it happens
gxcbprobe paste <id>                    # put a stored item back, then paste it somewhere
```

The core library has no Windows dependency, so its tests run on Linux and Windows; CI does both.

## Using it

Copy things as you normally would. Press `Ctrl+Shift+Alt+V`, or click the tray icon, and the
palette opens with the newest entries first. Type to search, arrows to move, `Enter` puts the
selected entry back on the clipboard and closes the palette, `Esc` closes it and gives focus
back to the window you came from, `Delete` asks before removing an entry and its image file.

Before using it for real, read [docs/first-run-ar.md](docs/first-run-ar.md): what the protection
covers and what it does not, and where pause and clear history are.

## Where the numbers are

| | |
| --- | --- |
| Core rules and their tests | [docs/m1-core.md](docs/m1-core.md) |
| Storage, search, cleanup | [docs/perf.md](docs/perf.md) |
| Capture and paste-back | [docs/m3-capture.md](docs/m3-capture.md) |
| The shell: palette, hotkey, focus | [docs/m4-shell.md](docs/m4-shell.md) |
| The safety audit | [docs/security-tests.md](docs/security-tests.md) |
| Packaging, uninstall, diagnostics | [docs/m6-packaging.md](docs/m6-packaging.md) |
| The 72-hour soak, two commands | [docs/soak-72h.md](docs/soak-72h.md) |
| The device pass, one command | [docs/device-pass.md](docs/device-pass.md) |
| Cutting a release | [docs/release-checklist.md](docs/release-checklist.md) |
| What changed, version by version | [CHANGELOG.md](CHANGELOG.md) |

## Milestones

| | | |
| --- | --- | --- |
| M0 | Plan and repository | done |
| M1 | Core rules in C# with their tests | done |
| M2 | Storage, search, images on disk, cleanup | done, numbers in [docs/perf.md](docs/perf.md) |
| M3 | Paste-back and the console probe | done, numbers in [docs/m3-capture.md](docs/m3-capture.md) |
| M4 | The WPF shell: palette, tray, hotkey, settings | done, numbers in [docs/m4-shell.md](docs/m4-shell.md) |
| M5 | Safety hardening and the audit | audit green, results in [docs/security-tests.md](docs/security-tests.md) |
| M6 | Packaging and v1.0 | released as [v1.0.1](https://github.com/abodo-git/GexoClipboard/releases/tag/v1.0.1): self-contained portable zip, uninstall, diagnostics. Open known limitations: the 72-hour soak and the device pass, both of which run on his machine |
