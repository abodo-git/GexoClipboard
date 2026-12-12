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
thing the app cannot set for itself without writing outside its own folder, so the settings
window offers to create it and the uninstall says where it is.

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

What that means for the soak: every sample is now taken after `GC.Collect`,
`WaitForPendingFinalizers`, `GC.Collect`, and the verdict uses those numbers, so the long run
cannot fail on the finalizer. The text path still shows a one-time +21, which is the runtime
allocating what it needs; the pass rule allows 12 per phase, so a short soak will keep flagging
that as a fail until the rule is set from the 72-hour numbers rather than guessed. That is
deliberate: a green soak has to mean something.

## The soak

`gxcbprobe soak --minutes N` copies through the real clipboard for N minutes, then reports rows
before and after, handle count, working set, `PRAGMA integrity_check` and the orphan-file count,
and fails if integrity is not `ok`, an orphan file appeared, or the handle count grew by more
than 200. CI runs three minutes. **The plan asks for 72 hours; that has not been run.** It runs
on his machine, and until it does, this milestone is not done.
