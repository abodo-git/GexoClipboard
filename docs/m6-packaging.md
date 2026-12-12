# M6: packaging, uninstall, diagnostics

**Nothing here is published.** The owner's instruction is that no release and no packaged
artifact is produced without his explicit approval, so this milestone ends with the build ready
and the artifact described to him, not with a download.

## The portable folder

The app publishes as a single executable beside its own store, with no installer, no registry
keys and nothing written to Program Files:

```
dotnet publish src/GexoClipboard.App -c Release -r win-x64 --self-contained false -o publish
```

That produces `GexoClipboard.exe`, and the .NET 8 desktop runtime is required on the machine
(Windows 11 has it; Windows 10 needs the runtime installed once). The store and settings live
under `%LOCALAPPDATA%\GexoClipboard` by default: `history.db`, `history.db-wal`, `images\` and
`settings.json`. Unzipping the folder somewhere and running the exe is the whole install.

Start with Windows is a shortcut in
`%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup` pointing at the exe. It is the one
thing the app cannot do inside its own folder, so the settings window has a checkbox for it, and
turning the checkbox off deletes the same file it created. The same thing from a command line,
for a script or a check: `GexoClipboard.exe --autostart on|off|status`, which prints what it did
and the path. CI runs on, status, off, status, so the shortcut is exercised on every build.

## The uninstall

`tools/uninstall.ps1` stops the running app, then asks one question with the size of the store
in front of him: delete the store as well, or keep it. It deletes nothing before the answer,
`-KeepStore` skips the question, and the default store path is the same one the app uses. It
touches nothing outside the program folder and the store folder it names.

## Diagnostics export

`GexoClipboard.exe --diagnostics --out <file>` writes counters only: item counts by kind, total
and per-part bytes, schema version, the integrity check result, the orphan-file count, app
version, OS and runtime. It never reads the body, preview, files or image columns, and the
safety audit proves it: `gxcbprobe security` writes that report into a store that holds a known
secret and asserts the secret is not in the file.

## The handle question, answered

The three-minute soak grew its handle count in a straight line, which looked like a leak. It
was not. Bisecting it into separate phases, each sampled after a collect (runs 48930458882,
48930846993, 48931206559, 48931568619, 48931942425, 48932312498):

| Phase | Without a collect | After a collect |
| --- | --- | --- |
| 120 copies written, no read | 0 | 0 |
| 240 reads with the payload and the store | +21 (flat from 120 onward) | +21 |
| 120 reads refused by the ignore list (facts only) | 0 | 0 |
| 120 inserts with no clipboard at all | +1 | +1 |
| 30 pictures encoded | +17 | +17 |
| 30 pictures written and read back | +196, about 6.5 each | +16, and flat from 10 pictures on |

The last row is the answer: WPF's imaging stack hands its native objects to the finalizer, so a
count taken without collecting measures the finalizer falling behind, not memory or handles
escaping. Collect, and the picture path settles at +16 and stays there. Nothing in the product
leaks a handle in these paths.

What that means for the soak, in two rules that belong next to this table:

- **A count taken without collecting measures the finalizer falling behind.** Every sample in
  the soak is taken after `GC.Collect`, `WaitForPendingFinalizers`, `GC.Collect`.
- **A threshold is never chosen to make today's run green.** The short soak therefore asserts
  the property that was actually proven: with the finalizer given its chance, the tail of the
  text phase and the tail of the picture phase add nothing (zero new handles over the last
  sixty reads, zero over the last ten pictures), the write and facts phases stay at zero, and
  the store phase stays within one. The absolute budget stays with the long soak, where the
  plan's rule is 20 handles after the first hour, and it gets set from his 72-hour numbers
  rather than from tonight.

## The CI guards, and watching them fail

Four measurement steps once failed silently for hours because a `RuntimeIdentifier` in the app
project moved the built exe into a `win-x64` subfolder and every one of those steps had
`continue-on-error`. The job stayed green while producing nothing, which is worse than a red
build.

Two changes came out of it. The runtime identifier lives on the publish command only, so the exe
is where the steps expect it, and the Windows job now starts with a step that has no
`continue-on-error` and fails outright when the app is not at that path.

That guard was then watched failing, because a guard nobody has seen fail might be checking the
wrong thing. A scratch branch pointed it at `...\win-x64\GexoClipboard.exe`, a pull request
opened the run, and the job went red at that step with:

```
the app is not at .\src\GexoClipboard.App\bin\Release\net8.0-windows\win-x64\GexoClipboard.exe;
listing what is there instead:
##[error]Process completed with exit code 1.
```

Run 48936860036. The pull request was closed and its branch deleted immediately afterwards; main
was never red. The same reasoning applies to the screenshot step, which now fails when the PNG
is smaller than 20 KB, because a blank window compresses to a few kilobytes and that is exactly
how the first attempt at the picture went wrong.

## The soak

`gxcbprobe soak --minutes N` copies through the real clipboard for N minutes, then reports rows
before and after, handle count, working set, `PRAGMA integrity_check` and the orphan-file count,
and fails if integrity is not `ok`, an orphan file appeared, or the handle count grew by more
than 200. CI runs three minutes. **The plan asks for 72 hours; that has not been run.** It runs
on his machine, and until it does, this milestone is not done.
