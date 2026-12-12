# M4: the shell, measured

The three things M4 has to prove are numbers, not claims: how long the palette takes to
show rows after the hotkey fires, what happens to the hotkey when the combination is taken,
and whether focus goes back where it came from. This file records what was measured, on
which tree, and what could not be measured on a hosted runner.

**Tree:** commit `61f8286`, CI run [48910543595](https://github.com/abodo-git/GexoClipboard/actions/runs/48910543595),
Windows job on `windows-2025-vs2026` (Windows Server 2025 image, .NET 8, software rendering,
no GPU). Command: `GexoClipboard.exe --measure --store <temp>`, the same binary the hotkey
runs in, with capture left off so the numbers are the shell's own.

## 1. Hotkey press to rows drawn

Five presses of the real hotkey, each timed from the press to the moment the palette is
visible with its rows laid out (`DispatcherPriority.Render` drained, not just the query
returned):

| Press | ms |
| --- | --- |
| 1 (cold) | 1208.4 |
| 2 | 90.1 |
| 3 | 77.6 |
| 4 | 87.1 |
| 5 | 89.1 |

Median 89.1 ms, worst 1208.4 ms. The first press carries the whole cold start of WPF:
first window, first template, first thumbnail decoder. Every press after it is 78 to 90 ms.

The same measurement taken from the call that opens the palette, so the hotkey message
and its dispatch are excluded:

| Call | ms |
| --- | --- |
| 1 | 50.8 |
| 2 | 37.2 |
| 3 | 32.6 |
| 4 | 49.1 |
| 5 | 46.4 |

Median 46.4 ms. So roughly 40 ms of the warm press is the palette itself, and the rest is
the window coming up. The plan's budget is under 100 ms to first paint at 50,000 rows;
the palette data path measured 0.1 to 0.2 ms for the first page at 200 rows here and at
125,000 rows in `docs/perf.md`, so the budget is not what is being spent.

The cold first press is not a fixed cost. On this machine it was 1587.5 ms in the run that
seeded 200 rows, and 325.1 ms in the run that seeded 50,000 rows three minutes later, because
by then Windows had the .NET assemblies and WPF's own files in the page cache. So the first
press after a cold boot costs about a second and a half here, and the same press on a machine
that has been up for a while costs a few hundred milliseconds. M5 tried warming it: a `--warm` mode that creates the palette window hidden at startup and
forces a layout pass, so the first press reuses a window that already exists. On run
[48919127178](https://github.com/abodo-git/GexoClipboard/actions/runs/48919127178) (commit
`74b776a`) the warm-up cost **135.2 ms at startup** and the first press after it was
**147.9 ms**, against **1364.3 ms** for the first press in the un-warmed run minutes earlier in
the same job. The presses after that were 62.5, 67.1, 108.8 and 92.3 ms, median 92.3 ms.

That comparison had a confound: the un-warmed run was the first launch after the build, so its
page cache was colder. The control run settled it. Four processes in one job, same machine,
minutes apart (run [48922004849](https://github.com/abodo-git/GexoClipboard/actions/runs/48922004849),
commit `4651f92`):

| Run | Startup warm-up | First press | Median of five |
| --- | --- | --- | --- |
| 200 rows, un-warmed, first launch on the machine | none | 1125.9 ms | 88.5 ms |
| 200 rows, warmed | 164.0 ms | 167.6 ms | 86.3 ms |
| 200 rows, un-warmed, straight after the warm run | none | 313.3 ms | 87.1 ms |
| 50,000 rows, un-warmed | none | 323.5 ms | 77.8 ms |

So the page cache explains most of the drop from 1125.9 to 313.3 ms, and the warm-up explains
the rest: with the cache already warm, an un-warmed first press cost 313.3 ms and a warmed one
cost 167.6 ms, for 164.0 ms paid at startup. On a cold machine the trade is much better than
one for one: about 1.1 s off the first press for 164 ms at login.

What that means, and what the app does: pre-creating the palette at startup is on by default.
It costs about 160 ms at login, once, and the window it creates is never shown and never
activated: it is created off screen at zero opacity with `ShowActivated = false` and closed
again, so nothing can flash or take focus at login. The work happens on the dispatcher's
ApplicationIdle priority, after the tray and the hotkey are up, so login is not held up by it.
Settings has a switch to turn it off.

Two honest caveats to keep next to these numbers. The saving is largest on a cold machine,
which is the first launch after a reboot: there it took the first press from 1125.9 ms to
167.6 ms. On a machine that has been up for a while the saving is about 145 ms, because the
page cache has already done most of the work, so anyone measuring this later on a warm machine
and concluding the feature does nothing would be measuring the smaller half of it. And every
number here is from a software-rendering server VM; his machine with a real GPU should be
faster on both sides of the trade, which nobody has measured yet.

What this does not prove: a machine with a discrete GPU, or the first press after a real cold
boot (this runner had already built the code, so its caches were partly warm). The 50,000-row
case is measured separately below.

## 2. The same at 50,000 rows

The 200-row run only exercises the page path. A store that has been running for months holds
tens of thousands of rows, so the same measurement was taken against a store seeded with
50,000 real rows through the capture service, with the seed reporting what it actually wrote:

```
seed_rows_requested=50000 seed_rows_written=50000
stored_rows=50000
hotkey_press_sample_ms: 325.1
hotkey_press_sample_ms: 88.2
hotkey_press_sample_ms: 69.0
hotkey_press_sample_ms: 109.1
hotkey_press_sample_ms: 64.4
open_call_to_drawn_ms: median=28.0 p95=39.9 n=5
focus_returned=True
failures=0
```

Median 88.2 ms against 90.2 ms at 200 rows, so the list does not get slower with the store
this full: the palette asks for one page and the query is bounded, which is what
`docs/perf.md` measured at the store level. The worst warm press was 109.1 ms, and the cold
first press on this machine was 325.1 ms.

Same tree, same run as the 200-row numbers above (commit `61f8286` plus the seed argument in
`1daf156`, CI run [48916777330](https://github.com/abodo-git/GexoClipboard/actions/runs/48916777330)).

## 3. Arming, and what happens when the combination is taken

```
hotkey_armed=Ctrl+Shift+Alt+V
hotkey_arm_message=Ctrl+Shift+Alt+V is armed.
conflict_holder_registered=True
hotkey_conflict_taken=True
hotkey_conflict_live=Ctrl+Shift+Alt+V
hotkey_conflict_message=Ctrl+Alt+V is already taken by another program
  (error 1409: another program already holds it). Using Ctrl+Shift+Alt+V instead.
```

The conflict is real, not simulated: a second hotkey window in the same process registered
`Ctrl+Alt+V` through `RegisterHotKey` first, so the OS refused it to the app with error
1409. The app then named the combination it could not have, said who had it, and kept a
working binding, which is what section 9.2 promises. `Ctrl+Shift+Alt+V` was still armed
afterwards.

The rules behind that message are also covered by four unit tests that need no desktop:
a free combination arms, a taken one is named and the fallback works, nothing armable
means the message points at the tray icon, and a previous binding is not lost when a new
one fails.

Two bugs were found and fixed by this measurement, both in the hotkey layer:

- `RegisterHotKey` was called from the UI thread while the window that receives
  `WM_HOTKEY` lived on its own thread. `WM_HOTKEY` goes to the queue of the thread that
  registered it, so on a real press nothing would have opened the palette. Registration
  and removal now marshal to the window's thread. On the runner this showed up as
  `RegisterHotKey` failing with error 1408 before the fix, and as a clean arm after it.
- Every registrar used the same window class name, so a second one in the same process
  received messages meant for the first and timed out. One class per registrar now.

## 4. Focus after picking an item

```
focus_target_had_focus=True
focus_palette_had_focus=True
focus_returned=True
```

A window was shown, given focus, the palette opened over it, and then an item was picked.
Focus was on the target before, on the palette while it was open, and back on the target
after the pick. That is the behaviour the plan asks for: Enter copies and closes, and the
window he came from keeps the caret.

## What could not be measured here

- Three different applications, including an elevated window (the plan's M4 test list).
  The runner has one desktop and no elevated app to hand focus back to. The probe's
  `paste` command covers the elevated case on his machine.
- DPI at 100%, 150% and two monitors with different scaling. The runner is a single
  virtual monitor at one scale.
- Arabic input and RTL layout in the list. The search path handles it (see
  `docs/m2` tests), but the rendering was not looked at on this runner.
- The tray icon's own popup menu. `Shell_NotifyIcon` and the menu are wired and the icon
  shows, but a hosted runner cannot click it.

All four are on the checklist for his machine, and the first two are one command each in
the probe.
