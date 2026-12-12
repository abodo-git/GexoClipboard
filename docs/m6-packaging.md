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

## The soak

`gxcbprobe soak --minutes N` copies through the real clipboard for N minutes, then reports rows
before and after, handle count, working set, `PRAGMA integrity_check` and the orphan-file count,
and fails if integrity is not `ok`, an orphan file appeared, or the handle count grew by more
than 200. CI runs three minutes. **The plan asks for 72 hours; that has not been run.** It runs
on his machine, and until it does, this milestone is not done.
