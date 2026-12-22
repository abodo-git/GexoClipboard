# Changelog

Dates are the day the change landed in the repository. Every number quoted here was measured on
a hosted `windows-latest` runner, in the run named beside it; nothing here was measured on a
person's own machine.

## [1.0.1] - 2026-12-22

Documentation only. No application code changed: the executable is the 1.0.0 build rebuilt at this
version, and the behaviour is identical. Two defects in what the release tells a reader were fixed.

- **One cleanup instruction in the password-manager trial.** `docs/security-tests.md` carried a
  duplicated section, and the older copy still told the tester to "clear history in GexoClipboard"
  after the trial. On a machine with a real store that would delete months of his own entries. The
  duplicate section is removed; the file now has a single trial procedure, which uses a disposable
  store or deletes only the fake row it created.
- **No instruction to override the Windows warning.** The README and the release notes told a reader
  to click **More info**, then **Run anyway**. Both now say that Windows warns because the release
  is unsigned and that the published sha256 is how the download is verified. The unsigned status,
  the repository provenance and the checksum are unchanged.

The known limitations below are unchanged and still true: the 72-hour soak and the device pass have
not been run.

## [1.0.0] - 2026-12-19

The first release. A Windows clipboard history that keeps what you copy and puts any of it back
on the clipboard from a global hotkey.

### Added

- **Capture**: text, copied file paths, HTML and URL formats, and images. `AddClipboardFormatListener`
  and `WM_CLIPBOARDUPDATE`, no polling. The clipboard sequence number stops one copy being handled
  twice; a content hash makes copying the same thing twice one entry.
- **Storage**: local SQLite with an FTS5 index. Images are files named by the SHA-256 of their
  bytes, stored once, with a 256 px thumbnail in the row. Lossless WebP or PNG, whichever came out
  smaller, recorded per row.
- **The palette**: `Ctrl+Shift+Alt+V` opens a search box and a list; arrow keys and Enter put the
  selected entry back on the clipboard. Tray icon as well. `RegisterHotKey` only - no keyboard
  hook, no synthesized keystrokes, and no auto-paste.
- **Settings**: hotkey, retention and cleanup rules, the per-application ignore list, pause,
  Start with Windows, and the size of the store broken out by database, images and thumbnails.
- **Paste-back**: the item goes on the clipboard and you paste it yourself. Focus returns to the
  window you came from.
- **Diagnostics**: `--diagnostics --out <file>` writes counters only - item counts, bytes, schema
  version, integrity result, orphan count, app version, OS, runtime. Never content.

### Safety

- Copies that a password manager flagged are skipped **before any payload is read**: no row, no
  hash, no image file, no log line. The audit that proves it writes a known secret into a real
  store and then searches the store, the log and the diagnostics file for it (14 cases, 0 failures).
- A per-application ignore list, with remote-desktop and virtual-machine consoles on it by default.
- Pause, and a Clear history that previews the count, bytes and oldest and newest entry it will
  remove, then asks. Pinned entries are kept. There is no reset, no maintenance step and no
  scheduled cleanup that deletes anything on its own.
- One deletion happens without a question: the startup sweep removes image files with no row
  behind them, which are crash leftovers. If the database comes up with no rows at all while the
  images folder is not empty - the signature of a lost database - the sweep deletes nothing and
  records that it skipped, and the test for that was watched failing with the guard removed
  (run 49142367639).

### Packaging

- One self-contained executable beside nothing else. No installer, no registry keys, nothing in
  Program Files, no administrator rights, and **no .NET runtime to install**.
- `tools/uninstall.ps1` stops the app and asks one question, with the size of the store in front of
  you: delete the store too, or keep it.
- Shipped as `GexoClipboard-1.0.0-win-x64.zip`: 63,760,303 bytes, 147,202,729 bytes unzipped as a
  single exe, with a sha256 published beside it (run 50470217944).
- Shipped unsigned. Windows warns on first run ("Windows protected your PC") because the exe has no
  signature; the release publishes a sha256 beside the zip, and the README says to verify the
  download against it rather than to override the warning.

### Known limitations, stated rather than glossed

- **The 72-hour soak has not been run.** The instructions are in `docs/soak-72h.md` and it runs on
  the owner's machine. The handle budget in the plan is set from those numbers, not from the
  runner's. Until it runs, the leak evidence is the three-minute soak in CI plus the handle table
  in `docs/m6-packaging.md`.
- **The device pass has not been run.** `docs/device-pass.md` lists it; the parts that need a person
  are a real password manager's exclusion flags and a real Windows 10 versus Windows 11 check.
- **Every performance number came from a hosted runner**, not from a desktop in use. The palette
  numbers are in `docs/m4-shell.md` (run 48910543595) and `docs/perf.md` (50,000 rows, run
  48916777330: 88.2 ms median from hotkey to drawn list).
- No sync, no cloud, no network of any kind. One Windows user profile. No search inside image
  contents. No installer. No automatic paste.
