GexoClipboard 1.0.1 is the first release with two documentation fixes in it: a Windows clipboard
history that keeps what you copy - text, copied file paths and images - and puts any of it back on
the clipboard from one keystroke.

## Changes in 1.0.1

Documentation only. No application code changed; the behaviour is the same as 1.0.0.

- The password-manager trial in `docs/security-tests.md` had a duplicated section, and the older
  copy still told the tester to clear history in the app after the trial - which on a real machine
  would delete the tester's own entries. The duplicate is gone and there is now one procedure: use a
  disposable store, or delete only the fake row the trial created.
- The README and these notes no longer tell you to click through the Windows warning. Windows warns
  because the release is unsigned; the sha256 published beside the zip is how you verify the
  download.

## Install

1. Download `GexoClipboard-1.0.1-win-x64.zip` below.
2. Check it: `Get-FileHash .\GexoClipboard-1.0.1-win-x64.zip -Algorithm SHA256` and compare with
   the `.sha256` file in the same release.
3. Unzip it anywhere you want it to live. Unzipping is the install: no installer, no administrator
   rights, nothing written to Program Files, and no .NET runtime to install. The download is
   about 61 MB; unzipped it is about 141 MB, nearly all of it the .NET runtime carried inside
   the exe so that nothing has to be installed first.
4. Run `GexoClipboard.exe`. Windows will warn the first time - "Windows protected your PC" -
   because this release is unsigned and there is no certificate behind it. That warning is
   expected. The checksum in step 2 is how you verify what you downloaded: if it matches the
   `.sha256` published beside the zip, the file is the one built from this repository.
5. Press `Ctrl+Shift+Alt+V`. Your history is there, and Enter puts the selected entry back on the
   clipboard.
6. To start with Windows, tick the checkbox in settings, or run `GexoClipboard.exe --autostart on`.

Your history lives in `%LOCALAPPDATA%\GexoClipboard` (`history.db`, `images\`, `settings.json`),
not in the folder you unzipped. To uninstall, run `uninstall.ps1` from the same folder: it stops the
app and asks whether to delete the history as well before it deletes anything.

## What it does

- **Capture**: text, copied file paths, HTML and URLs, and images. Event-driven, no polling.
- **Search**: an FTS5 index over the whole history; the palette opens in about 88 ms with 50,000
  entries in it (measured on a hosted runner, run 48916777330).
- **Safety**: copies a password manager flagged are skipped before any content is read - no row, no
  hash, no image, no log line. Plus a per-application ignore list, pause, and a Clear history that
  tells you what it will remove and asks first.
- **No network**: nothing leaves the machine. No account, no sync, no telemetry.

## Known limitations, stated plainly

- **The 72-hour soak has not been run yet.** It runs on the owner's machine from
  `docs/soak-72h.md`, and it is what sets the long-run handle budget. The evidence so far is a
  three-minute soak in CI and the handle measurements in `docs/m6-packaging.md`.
- **The device pass has not been run yet**: a real password manager's exclusion flags, and a real
  Windows 10 versus Windows 11 check (`docs/device-pass.md`).
- **All performance numbers were measured on a hosted Windows runner**, not on a desktop in use.
- Not signed, so Windows warns on first run; the published sha256 is how you verify the download.
- No sync or cloud, one Windows user profile, no search inside pictures, no installer, no automatic
  paste.

## What was checked before publishing

The zip you are downloading was extracted and run on a clean hosted Windows machine before this
release was created: the hash beside the zip matched it, the shipped exe armed
the hotkey, drew the palette and returned focus with `failures=0`, a copy made on that machine was
captured into a store that passed its SQLite integrity check, and the Start with Windows shortcut
went on and off cleanly. What that does not cover is in the limitations above.

Everything in this release is described in [README.md](https://github.com/abodo-git/GexoClipboard/blob/main/README.md),
with the plan in [PLAN.md](https://github.com/abodo-git/GexoClipboard/blob/main/PLAN.md) and the
per-milestone numbers in [docs/](https://github.com/abodo-git/GexoClipboard/tree/main/docs).
