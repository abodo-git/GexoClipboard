# The 72-hour soak, in two commands

The plan asks for 72 hours running, 20,000 copies including 500 images, no handle growth, no
memory growth past the budget, a clean `PRAGMA integrity_check` and no orphan files. That runs
on his machine, in one window he can leave alone.

## Before

Use the store he actually uses, so the soak measures the real thing. Close the app first: the
probe and the app must not both hold the database.

## The two commands

```
cd <folder with gxcbprobe.exe>
.\gxcbprobe.exe soak --minutes 4320 --store "%LOCALAPPDATA%\GexoClipboard" --report "%USERPROFILE%\Desktop\gexo-soak.txt"
```

That copies a new item every couple of hundred milliseconds, one in twenty of them a picture,
for 72 hours, and appends a line to the report every ten minutes: the time, how many copies it
has done, the handle count, the working set, the row count and the integrity result. It exits 0
if the last phase grew handles by no more than twelve, the integrity check is `ok` and no orphan
file appeared; it exits 1 and says which of those failed.

Then, with the app started again so the report reflects the app and not the probe:

```
.\GexoClipboard.exe --diagnostics --out "%USERPROFILE%\Desktop\gexo-after.txt"
```

## What to look at

- `gexo-soak.txt`: the handle column should flatten, not climb. A straight line across 72 hours
  is a leak, whatever the totals say.
- `working_set_mb` in the report and in `gexo-after.txt`: the budget is 80 MB with the palette
  closed.
- `integrity=ok` and `orphan_files=0` in both.
- If it crashes, the report keeps what it had up to the last ten-minute line, which is the point
  of the file rather than the console.

Both files are counters only. They never contain anything he copied, so they are safe to send.
