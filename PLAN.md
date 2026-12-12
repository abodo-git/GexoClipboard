# GexoClipboard: detailed plan

جيسكو كليب بورد

A Windows program that keeps a history of what he copies, text, copied file paths and images, and puts any of it back on the clipboard in one keystroke: it runs all the time, sits in the tray, opens from a global hotkey, and searches tens of thousands of entries instantly.

This document is the plan. It records the decisions taken, the shape of the program, the parts to build, the order to build them in, and the tests for each part.

---

## 1. Status and decisions

**Decided with him on 11 Dec 2026:**

| Topic | Decision |
| --- | --- |
| Stack | C#, .NET, WPF. Windows only. One language, one toolchain, no interop boundary of our own |
| Content | Text, copied file paths, and images |
| Image encoding | Lossless WebP, but per picture the smaller of WebP and PNG is what gets stored, and the row records which |
| Capture trigger | `AddClipboardFormatListener` and `WM_CLIPBOARDUPDATE`, no polling |
| Duplicate suppression | The clipboard sequence number, so one copy is processed once, plus a content hash so the same copy twice is one entry |
| Formats read | `CF_UNICODETEXT`, `CF_HDROP` for file paths, `HTML Format`, `UniformResourceLocatorW`, and `CF_DIB`/`CF_DIBV5`/`PNG` for images |
| Storage | SQLite with an FTS5 index for search. Images on disk as files keyed by content hash, thumbnails in the database |
| Retention | Unlimited by default, and nothing is ever deleted automatically unless he turns a cleanup rule on himself. Cleanup he runs by hand always shows what will go first |
| Summon | A configurable global hotkey, default `Ctrl+Shift+Alt+V`, registered with `RegisterHotKey`, plus a tray icon |
| Paste back | Copy only. The item goes on the clipboard and he pastes it. No `SendInput`, no auto-paste, nothing touching the foreground application |
| Safety | Respect the Windows flag password managers set on their copies, and offer a per-application ignore list. Section 3. Not optional |
| Repository | Public, on `abodo-git`, named `GexoClipboard`. Created as `GexoClip` on 11 Dec 2026, renamed on 12 Dec; GitHub keeps redirects from the old name |
| Name in Arabic | جيسكو كليب بورد, and that is how it is written in anything user-facing in Arabic |
| Release | No release and no packaged artifact without his explicit approval. Compiling and running tests freely |

**The rename went all the way through.** The repository, the solution, the four projects, the namespaces, the assembly names and the store folder (`%LOCALAPPDATA%\GexoClipboard`) all say GexoClipboard, so nothing in the tree still carries the old word. It was mechanical, one pass over the file names and one over the text, and the suite is what proves it: CI builds and tests the renamed tree on every commit.

**Why the default is not `Win+V`.** He asked for a shortcut that is easy to reach and does not collide with anything, and the obvious candidates are all taken. Windows owns `Win+V` for its own clipboard history, so `RegisterHotKey` fails on it with `ERROR_HOTKEY_ALREADY_REGISTERED` and cannot be made to work without a low-level keyboard hook. `Win+Shift+V` is what Windows uses to cycle notifications, the same conflict PowerToys hit when it defaulted its Advanced Paste feature to it. `Ctrl+Shift+V` is paste-as-plain-text in Chrome, Edge, Teams, Slack, Word and most editors, and a global registration takes it from all of them at once. `Alt+C` is easier to press but takes a menu key from every application that uses one. So the default is `Ctrl+Shift+Alt+V`, which nothing common uses, and the binding is configurable. Section 9.2.

**Why the C++ core from the first draft is gone.** M1 was built as a C++17 library behind a C ABI, because that layer had to serve a Flutter shell and a C#/WPF shell at once, and a C ABI is the only thing both can call. With the stack decided as C# only, that boundary buys nothing and costs a DLL to deploy, a marshalling layer for every string and byte array, a second toolchain in CI, and a class of bugs that exists only across the boundary. The logic ported to C# with its tests; the C++ tree was deleted rather than left beside the C# one, because two implementations of the exclusion rules are exactly how a password ends up in the database through the copy nobody updated.

---

## 2. What the product does

1. **Keeps what he copies.** Every text copy, every copied file path and every copied image lands in a local store, with the time and the program it came from.
2. **Finds it fast.** One keystroke opens a search box. Typing narrows the list as he types; the newest is already selected.
3. **Puts it back.** Enter puts the chosen item on the clipboard, ready to paste where he was working.
4. **Stays out of the way.** Tray icon, start with Windows, a few tens of megabytes of memory, no window unless he asks for one.

What makes it worth having over Windows' own `Win+V`: it keeps the history after a reboot, it searches, it keeps copied file paths and images, it can be pinned, and it opens from one shortcut wherever he is.

---

## 3. Security and privacy: the exclusion flag

**This section is a requirement, not a preference.**

When a password manager copies a password to the clipboard, it also sets a flag on that copy. Windows documents three clipboard formats for this, and a fourth is an older convention that password managers still use:

| Format | Meaning |
| --- | --- |
| `ExcludeClipboardContentFromMonitorProcessing` | Any data under this format: keep the whole copy out of history and sync |
| `CanIncludeInClipboardHistory` | A `DWORD`; `0` means do not keep this copy in history |
| `CanUploadToCloudClipboard` | A `DWORD`; `0` means do not sync this copy |
| `Clipboard Viewer Ignore` | Undocumented convention used by KeePass and others; any clipboard viewer should skip the copy |

Windows' own clipboard history honours the first three. CopyQ, AceText and other managers check all four. KeePass sets them by default; 1Password, Bitwarden and KeePassXC set at least some of them, and the exact set varies by version.

**If GexoClipboard ignored these flags, every password he copies from his password manager would land in the history: in plain text, in a SQLite file under his user profile, readable by anything running as him, kept forever, and returned by a search for the site name.** That is the whole failure mode. A clipboard manager that ignores the flag is a password harvester that happens to be useful.

So:

1. **The check comes before any content is read.** Presence of `ExcludeClipboardContentFromMonitorProcessing` or `Clipboard Viewer Ignore` is checked with `IsClipboardFormatAvailable`; the two `DWORD` formats are read as four bytes each. Only if all four pass does GexoClipboard read the text. The secret is then never copied into GexoClipboard's memory at all.
2. **A skipped copy leaves no trace.** No row, no tombstone, no hash, no counter that names it, nothing in the log beyond a counter that a copy was skipped.
3. **The per-application ignore list is the second line.** Some programs copy secrets without setting any flag: a browser's password field, a bank's page, a remote-desktop session, a virtual machine console. He can add any program to the ignore list, matched on its executable name, and GexoClipboard then records nothing from that program. RDP, VMware and VirtualBox are in the list by default, since they forward a whole other machine's clipboard.
4. **A pause switch.** Tray menu: pause capture for 10 minutes, 1 hour, or until resumed. The tray icon shows the paused state.
5. **Nothing leaves the machine.** No network code in v1 at all. No telemetry, no sync, no crash upload.
6. **A test proves it.** A Windows test program sets each flag, each combination, and each ignore-listed program's clipboard write, then asserts the store gained no row and no file (section 15, M5). This suite is a release gate, not an afterthought.

**Images follow the same rules, and they are easier to get wrong because they leave the database.**

7. **An excluded copy stores no image file either.** The flag check happens before the image is read, so a screenshot or a picture copied from a password manager's window never becomes a file on disk. There is no temporary file, no cache entry and no thumbnail for it.
8. **Deleting an entry deletes its file.** A row deleted from the palette, a row removed by "clear history", and a row removed by a cleanup he runs (section 12) all delete the image file on disk in the same operation, then vacuum the database so the thumbnail does not linger in a free page. Deleting the row alone would leave the picture readable in the images folder forever, which is the same failure as never deleting it.
9. **A startup sweep finds orphans.** Any image file with no row pointing at it is deleted at startup and counted, so a crash between "write the file" and "insert the row" cannot leave a picture behind.
10. **The ignore list covers images.** An ignored program's screenshots and pictures are refused exactly like its text.

Section 8 records what the store still exposes even with all of this working, and what could be done about it.

---

## 4. Goals and non-goals

### v1 goals

- Capture every text copy, every copied file path and every copied image, reliably, in the background.
- Skip flagged copies and ignored programs entirely, text and images alike (section 3).
- Store history locally: SQLite with full-text search for text, content-addressed files for images, thumbnails in the database for the palette.
- One configurable hotkey opens a search palette over whatever he is doing; Enter puts the item back on the clipboard.
- Pin entries, delete entries, clear the whole history, and see how much space it takes.
- Tray icon, start with Windows, single instance, no elevation.
- Settings that persist: hotkey and fallback, ignore list, capture pause, start with Windows.

### Explicit non-goals for v1

- **Auto-paste.** Decided: copy only. No `SendInput`, no foreground-window juggling, no synthesized keystrokes. It is the one part that reaches into other applications and fails silently against elevated windows, and he does not want it.
- **Cloud sync or cross-device history.** It is what makes a clipboard leak dangerous, and it is not asked for.
- **Rich-text fidelity beyond HTML pass-through.** Word and browsers put HTML on the clipboard; GexoClipboard keeps it so a paste into a rich editor keeps formatting, but it does not convert between formats.
- **OCR, image search, translation, per-item encryption, scripting, plugins.**
- **macOS, Linux, phone.** Windows 10 and 11, x64 and arm64.
- **Kernel drivers, input injection and keyboard hooks.** The hotkey uses `RegisterHotKey` and nothing else: no hook sees his keystrokes, no key is synthesized into another application.

---

## 5. Platform and runtime constraints

| Constraint | Detail | Consequence |
| --- | --- | --- |
| No elevation | `AddClipboardFormatListener`, `RegisterHotKey`, the tray and autostart all work as a normal user | No administrator, no UAC prompt. Autostart goes in `HKCU\...\Run` |
| The clipboard is one shared resource | Only one process can have it open at a time; `OpenClipboard` fails while another holds it | Every read retries with a budget and never blocks the UI thread (section 6.4) |
| Clipboard content can be delayed | An app may put a format on the clipboard without rendering the data until someone asks | Reading can force the owner to work, or hang if the owner is busy or dead (section 6.5) |
| Hotkeys are first come, first served | `RegisterHotKey` fails when another program already owns the combination, and the shell owns several: `Win+V` for clipboard history, `Win+Shift+V` for cycling notifications | The default avoids every known reserved combination, and a refused binding is reported instead of failing silently (section 9.2) |
| .NET on Windows | .NET 8 (LTS) desktop runtime; WPF needs `net8.0-windows` and `UseWPF` | One runtime dependency. A self-contained build is a packaging choice, not a v1 requirement |
| SQLite with FTS5 | `Microsoft.Data.Sqlite` bundles SQLite with FTS5 enabled | No native build step, no separate SQLite install |
| Two test surfaces | The core library targets plain `net8.0`, so its tests run on Linux and Windows. The Windows layer needs a real desktop | CI runs the core on both, and the interactive checks run on his machine through the probe |
| Windows 10 and 11 | Both have every API used here | One binary. Test on 10 22H2 and 11 23H2 or later |

---

## 6. Architecture

### 6.1 Shape

```
GexoClipboard.exe  (single WPF process, no elevation, tray, one instance)
  |
  +-- GexoClipboard.App (WPF)            palette window, tray, settings, MVVM view models
  +-- GexoClipboard.Platform             Win32 interop: clipboard, hotkey, tray,
  |                                 process names, autostart, DPI
  +-- GexoClipboard.Core                 no Windows dependency:
                                    exclusion policy, format parsers, hashing,
                                    caps, preview, duplicate rules, queries
  +-- GexoClipboard.Store                SQLite: schema, migrations, FTS, image files
```

`GexoClipboard.Core` has no reference to WPF or Win32, which is what lets its tests run anywhere. `GexoClipboard.Platform` is the only place that calls into `user32.dll`. `GexoClipboard.Store` owns the database and the images folder and nothing else.

### 6.2 One process

There is no service, no IPC and no second process. The app is a tray application that runs from login as the user; a clipboard manager that needs administrator rights would be a bigger security surface than the thing it protects. The capture path is a background thread, the UI is the WPF dispatcher thread, and the store has its own writer thread; nothing else runs.

### 6.3 Why WPF and not WinUI 3, WinForms or Avalonia

- **WinUI 3 / Windows App SDK** is the modern shell, but it needs the Windows App SDK runtime alongside .NET, has a heavier deployment story, and its clipboard and tray stories are no better than WPF's. It also changes more between versions.
- **WinForms** would work and is the smallest to deploy, but the palette wants a virtualised list with custom drawing, themes and DPI handling, which is where WinForms is weakest.
- **Avalonia** would allow other platforms later, which is not a goal now and costs a second UI toolkit to learn and ship.
- **WPF** is in the .NET 8 desktop runtime with no extra dependency, handles DPI and virtualisation well, and the palette is a small custom window. It is the smallest amount of machinery for a Windows-only tray app.

### 6.4 Why the clipboard calls are P/Invoke rather than `System.Windows.Clipboard`

WPF's `Clipboard` class can read and write data objects, but it hides exactly what this program must control: the retry loop around `OpenClipboard`, the raw `HGLOBAL` bytes of `HTML Format` and `CF_DIB`, the `DWORD` values of the exclusion flags, and the sequence number. So `GexoClipboard.Platform` declares the Win32 functions it needs and works on handles and byte arrays. `System.Windows.Media.Imaging` is still used for DIB decoding, PNG encoding and thumbnails, because reimplementing WIC would be silly.

---

## 7. Capture design

### 7.1 The listener

A dedicated thread creates a message-only window (`HWND_MESSAGE`) and calls `AddClipboardFormatListener`. Windows posts `WM_CLIPBOARDUPDATE` to that window on every clipboard change. No polling, no timers, no legacy `SetClipboardViewer` chain.

The message loop only reads the sequence number and enqueues work. It never opens the clipboard, never touches the database, never waits. A message loop that stalls loses updates, because Windows coalesces them.

### 7.2 The sequence number

`GetClipboardSequenceNumber()` increments on every clipboard change, whoever makes it. GexoClipboard keeps the last number it processed and drops an update whose number it has already seen.

The sequence number is not a content identity: copying the same text twice gives two different numbers. That is section 7.6's job.

### 7.3 One entry per copy, not one per update

A single copy can produce several updates: Office writes text, HTML and RTF one after another; some apps empty the clipboard and then fill it. So after an update, the capture thread waits for a quiet period (120 ms with no further update), then reads the clipboard once. Bursts collapse into one read, and one entry.

### 7.4 Opening the clipboard without fighting other programs

```
attempt = 0
while not OpenClipboard(IntPtr.Zero):
    if attempt == 12: give up, count an open_failure, return
    Thread.Sleep(15 + attempt*5)   // total budget about 500 ms
```

Nothing else in GexoClipboard calls `OpenClipboard`. If a program keeps the clipboard open past the budget, the copy is lost and the diagnostics counter records it, because the alternative is a hang.

### 7.5 Reading the content

1. **Exclusion flags first** (section 3). Four checks, no content read.
2. **The source program**: `GetClipboardOwner`, then `GetWindowThreadProcessId`, `OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION)`, `QueryFullProcessImageNameW`. The executable name goes on the row; a full path only when the ignore list needs one. The owner can be null (some apps set the clipboard then exit), in which case the source is unknown and the ignore list cannot match, which is exactly why the flags come first.
3. **`CF_HDROP`**: a `DROPFILES` struct followed by a double-null-terminated list of paths. Parsed into a list; the preview is the first path plus a count.
4. **`HTML Format`**: a header of byte offsets (`StartHTML`, `EndHTML`, `StartFragment`, `EndFragment`) into the same buffer. The fragment between `StartFragment` and `EndFragment` is the real content. GexoClipboard keeps a rebuilt buffer for pasting back and extracts the fragment's text for display and search.
5. **`UniformResourceLocatorW`** (`CFSTR_INETURL`): a URL dragged from a browser's address bar, sometimes without text.
6. **Images**: `CF_DIB` and `CF_DIBV5`, or `PNG` when the source provides it (section 11).
7. **`CF_UNICODETEXT`**: the fallback, and the searchable body for rich copies.

Priority: files beat an image, an image beats HTML, HTML beats a URL, a URL beats plain text. The richest form wins, and each kind keeps the plain text that makes it findable.

Caps, so one pathological copy cannot fill the disk:

| Cap | Value | Behaviour over the cap |
| --- | --- | --- |
| Text body | 1 MB | Store the first 1 MB, mark the row truncated, keep the full length in `size_bytes` |
| File list | 1,000 paths | Store the first 1,000 |
| HTML | 2 MB | Store the fragment and its plain text, drop the raw document |
| Image | 32 MP and 40 MB encoded | Refuse the image, count it, keep the text formats of the same copy if there are any |

### 7.6 Duplicate copies

A SHA-256 over the kind plus the normalised payload identifies the content. The `hash` column is `UNIQUE`. On capture:

- **New hash**: insert.
- **Existing hash**: do not insert a second row. Update `last_used_at` and `use_count`, and move it to the top of the list. Copying the same line twice gives one entry that comes back to the front.
- **Within 3 seconds of the same hash**: ignore entirely, so two programs echoing the same text do not shuffle the list.
- **Images**: the same hash means the same picture, so the PNG is already on disk and is not written twice. Section 11.

### 7.7 Our own writes

Putting an item back on the clipboard fires the listener. That is not a copy he made, so GexoClipboard records the sequence number its own write produced and skips it. The hash of what was written is kept as a second guard. A paste-back must never reorder history or create an entry.

### 7.8 What capture must never do

- Read content from a flagged copy.
- Block the listener thread.
- Grow memory without a cap.
- Write anything to a log that contains clipboard content. Logs carry counters and error codes only.

---

## 8. Storage design

### 8.1 Location and pragmas

`%LOCALAPPDATA%\GexoClipboard\`, with `history.db` and an `images\` folder. WAL:

```sql
PRAGMA journal_mode = WAL;
PRAGMA synchronous = NORMAL;
PRAGMA auto_vacuum = INCREMENTAL;   -- set once, at creation
PRAGMA foreign_keys = ON;
```

WAL so a search reads while the capture thread writes. `synchronous = NORMAL` because a lost last-second clipboard entry after a power cut is an acceptable trade for not fsyncing on every copy.

### 8.2 Schema

```sql
CREATE TABLE items (
  id            INTEGER PRIMARY KEY,
  kind          TEXT    NOT NULL CHECK (kind IN ('text','files','html','url','image')),
  hash          BLOB    NOT NULL UNIQUE,      -- sha256 of kind + normalised payload;
                                              --   for images, of the captured PNG bytes
  created_at    INTEGER NOT NULL,             -- unix ms, first capture
  last_used_at  INTEGER,                      -- last paste-back
  use_count     INTEGER NOT NULL DEFAULT 0,
  pinned        INTEGER NOT NULL DEFAULT 0,
  truncated     INTEGER NOT NULL DEFAULT 0,
  size_bytes    INTEGER NOT NULL,             -- of the original copy
  source_exe    TEXT,                         -- lowercased, NULL when unknown
  source_path   TEXT,                         -- only when the ignore list needs it
  preview       TEXT    NOT NULL,             -- 500 chars, what the list shows
  body          TEXT,                         -- text, or the HTML fragment's text
  raw_html      TEXT,                         -- the paste payload, when kind = 'html'
  files         TEXT,                         -- JSON array, when kind = 'files'
  image_path    TEXT,                         -- relative path under images\, when kind = 'image'
  image_format  TEXT,                         -- 'png' or 'webp': whichever came out smaller
  image_width   INTEGER,
  image_height  INTEGER,
  thumb         BLOB                          -- 256 px PNG for the palette, never the full image
);

CREATE INDEX items_recent ON items(pinned DESC, created_at DESC);
CREATE INDEX items_source ON items(source_exe, created_at DESC);

CREATE VIRTUAL TABLE items_fts USING fts5(
  preview, body,
  content = 'items', content_rowid = 'id',
  tokenize = "unicode61 remove_diacritics 2"
);
```

Plus the three triggers that keep `items_fts` in step on insert, update and delete. `unicode61` indexes Arabic, Latin and the rest without a language-specific stemmer, which matters because his clipboard holds both.

`meta(key TEXT PRIMARY KEY, value TEXT)` holds the schema version, the last sequence number processed, and the highest image sweep generation.

**The database never holds a full image.** For an image row it holds the hash, the relative path, the dimensions, the byte size, the capture time, the source application and a 256 px PNG thumbnail (about 25 to 40 KB). The picture itself is a file on disk. A 3,000-image history is then a few hundred MB of files and a database that still opens in milliseconds, instead of a multi-gigabyte `.db` that has to be copied and vacuumed as one lump. The palette reads the thumbnails, so it opens instantly; the full image is read from disk only when an entry is selected or previewed.

### 8.3 Images on disk

```
images\ab\abcdef0123456789...png      the SHA-256 hex, first two characters as a folder
```

- The name is the content hash, so the same picture copied ten times is one file.
- Written to a temporary name in the same folder, flushed, then renamed into place, so a crash cannot leave a half-written PNG that looks valid.
- The row is inserted after the rename. A file with no row is an orphan and the startup sweep deletes it (section 3, point 9).
- Deleting a row deletes its file in the same operation, then runs the orphan sweep for that hash.
- Because the hash is `UNIQUE`, one file is referenced by exactly one row.

### 8.4 Search

- **Three characters or more**: `items_fts MATCH 'term*'`, ordered by `pinned DESC, created_at DESC`, limited to what the palette shows.
- **One or two characters**: FTS5 cannot do substrings, so a `LIKE '%term%'` over the newest 2,000 rows.
- **Multiple words**: all terms must match, any order.
- **Filters**: kind (text, files, html, url, image), source program, pinned only, date range.
- **Images**: no text search. They are found by kind, source, and time, which is the honest cost of the feature.

### 8.5 Threads

One writer connection on the capture thread, one reader connection on the UI thread, both in WAL mode. No connection crosses a thread. A search that takes 20 ms does not delay a capture, and a capture does not lock a search out.

### 8.6 Migrations

`PRAGMA user_version` numbers the schema. Each migration is a numbered method that runs in a transaction, after copying the database file to `history.db.bak-<version>`. Forward only. A failed migration restores the copy and says so in the tray rather than starting empty.

### 8.7 What is deliberately not stored

- The content of a flagged or ignored copy, in any form, including image files.
- Window titles, which often contain the document or page name and are not needed.
- Full process paths, unless the ignore list is set to match on paths.
- Anything from before GexoClipboard was installed. It starts with the next copy.

---

## 9. Summon, palette and tray

### 9.1 Shape

One process, no window at startup, tray icon, hotkey. The palette is a borderless window on the monitor with the mouse cursor, about 620x420 at 100% DPI, scaled by that monitor's DPI: a search box, a virtualised list (thumbnail, preview, source, time), and a footer with the keys (Enter copy, Del delete, Ctrl+P pin, Esc close).

### 9.2 The hotkey

`RegisterHotKey` registers one combination system-wide: while it is registered, Windows delivers that combination to GexoClipboard instead of to the focused application. That is the whole mechanism. No hook, no input injection, no permission beyond a normal user, and nothing of his typing passes through this program.

**Default: `Ctrl+Shift+Alt+V`.** He asked for a shortcut that is easy to reach and does not collide with anything, and every easier combination is already spoken for:

| Candidate | Why it is not the default |
| --- | --- |
| `Win+V` | Windows owns it for its own clipboard history; `RegisterHotKey` fails with 1409 and only a low-level hook could take it, which this program does not use |
| `Win+Shift+V` | Windows reserves it for cycling notifications, the conflict PowerToys reported when it defaulted its Advanced Paste feature to it |
| `Ctrl+Shift+V` | Paste-as-plain-text in Chrome, Edge, Teams, Slack, Word and most editors; a global registration takes it from all of them at once |
| `Ctrl+Alt+V` | Paste Special in Excel, Word and a few editors |
| `Alt+C` | Easier to press, but it takes a menu key from every application that has one |
| `Ctrl+Shift+Alt+V` | Nothing common uses it. Three modifiers is the price of not breaking anything |

Rules the app enforces:

1. **Configurable.** Stored per user, re-registered when it changes. Any combination of Ctrl, Alt, Shift and Win with a key is accepted.
2. **A Win-key combination is allowed but warned about**, because the shell may already own it; the registration result decides, not a guess.
3. **A refusal is reported, never silent.** `RegisterHotKey` returning false with `ERROR_HOTKEY_ALREADY_REGISTERED` (1409) means another program holds the combination. The settings window names the combination that is taken, the previous binding keeps working, and the tray tooltip always shows the binding that is actually live.
4. **A test box in settings** asks him to press the combination and confirms it armed, which also catches a program that takes it later.
5. **At startup**, a stored binding that cannot be armed falls back to the default with one tray balloon and a line in settings, so the app is never left with no way in.

### 9.3 Tray

`Shell_NotifyIcon` through P/Invoke (no third-party tray library): left click opens the palette, right click gives Open, Pause capture (10 min / 1 hour / until resumed), Settings, Ignore list, Clear history, Quit. The icon changes while capture is paused.

### 9.4 Start with Windows, single instance

Autostart writes `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\GexoClipboard`. No elevation, so no scheduled task. Windows' Startup Apps page can disable it, which is the user's right and is respected. Single instance through a named mutex; a second launch messages the first through a registered window message and exits.

---

## 10. Paste-back

`OpenClipboard`, `EmptyClipboard`, `SetClipboardData` with `GMEM_MOVEABLE` blocks, `CloseClipboard`. Then the palette closes and the item is on the clipboard.

- **Text**: `CF_UNICODETEXT`.
- **HTML**: a rebuilt `HTML Format` buffer with corrected byte offsets, plus the plain text, so Word and browsers paste with formatting.
- **Files**: `CF_HDROP` with a `DROPFILES` header, which is what Explorer, mail clients and editors expect.
- **Images**: the PNG on disk is decoded to a `CF_DIB` and also offered as `PNG`, because some targets only take one or the other.
- **Our own write** is recorded so the listener does not re-capture it (section 7.7).

That is the end of it: he pastes. No `SendInput`, no restoring focus, no key synthesis, no interaction with other applications. The feature cannot fail in a way he would notice, and it cannot be mistaken for a keylogger by a security product.

---

## 11. Images

**Capture reads pixels, not a reference.** The clipboard is read in the same pass that checks the exclusion flags, the bitmap is decoded and encoded once, and the bytes are written to disk before the row is inserted. Nothing points back at the application that copied it, so a picture copied from a program that has since closed is still there tomorrow.

**A file per distinct picture, named from its hash.**

```
images\ab\abcdef0123456789...webp     the picture's content hash, then the extension of the format stored
```

- The name is the picture's content hash, so the same picture copied twice is one file and one row. It is the hash of the captured PNG bytes, which is deterministic: both candidate encodings are deterministic too, so the same picture always produces the same name whichever format wins.
- Written to a temporary name in the same folder, flushed, then renamed into place. The row is inserted after the rename, and a startup sweep deletes any file with no row, so a crash cannot leave a half-written picture that looks valid (section 3, point 9).
- The hash column is `UNIQUE`, so one file is referenced by exactly one row.

**Why files and not blobs in the database.** A database full of blobs grows to gigabytes, becomes slow to open, slow to back up and slow to vacuum, and one corruption takes every picture with it. A deleted blob also lingers in free pages until a vacuum, so "delete" is not really a delete. With files, deleting an entry removes the file, which is a real deletion, and a damaged database costs the index rather than the pictures.

**What the row holds, and nothing else:** hash, relative path, width, height, byte size, capture time, source application, and a 256 px longest-side PNG thumbnail (about 25 to 40 KB). The palette shows thumbnails, so it opens instantly with thousands of rows; the full image is read from disk only when an entry is selected or previewed.

**Paste back.** On Enter the file is read and put on the clipboard as `PNG`, and as `CF_DIB` as well for the targets that only take a bitmap, so it pastes into Word, Photoshop and Telegram unchanged.

**Formats read.** `PNG` when the source provides it, otherwise `CF_DIB`/`CF_DIBV5` (a bitmap with a header; alpha is in `CF_DIBV5`). `JPEG` and `GIF` arrive through `CF_DIB` in practice.

**Search.** Images are not text. They appear in the palette by kind, source program and time, and typing text filters them out.

**Caps.** Refuse images over 32 megapixels or 40 MB encoded, count them, and still capture the text formats of the same copy if there are any.

**Deleting.** Row and file together, in the same operation, then the orphan sweep and an incremental vacuum (section 3, points 8 and 9).

**What it costs, stated plainly.** A 1920x1080 screenshot is 300 KB to 2 MB on disk. Fifty images a day is 20 to 35 GB a year, and unlimited retention (section 12) means nothing prunes that. So the settings window shows the images folder size, the image count and the database size separately, and "delete all images" is its own action next to "clear history".

**Encoding: lossless WebP, but never a bigger file.** He chose lossless WebP. The catch is that the saving is not uniform: WebP usually comes out about a third smaller on photographs, and can come out *larger* than PNG on flat screenshots, because PNG's filters are built for exactly that content. So each picture is encoded both ways and the smaller file is what gets stored, with the row recording which one it is (`image_format`). He can never end up with a larger file than PNG would have given him, and never with a format the row does not name.

- **Off the capture thread.** Reading the clipboard, decoding the bitmap and writing the PNG candidate happen on the capture thread; the WebP encode runs on a background worker. The row is inserted as soon as the PNG file exists, so the entry appears in the palette immediately, and the worker later swaps in the WebP if it is smaller: write the WebP, update the row's path, format and size, delete the PNG. Nothing about that path can block the clipboard, and the listener never waits on a codec.
- **Deletion during the encode** cancels it: the worker checks the row still exists before committing a swap, and the orphan sweep treats a pending temporary file as its own to remove.
- **Paste-back does not change.** The stored file, WebP or PNG, is decoded to a bitmap on selection and put on the clipboard as `PNG` and `CF_DIB`, so Word, Photoshop and Telegram paste it exactly as if it had been a PNG all along.
- **The setting applies to new captures only.** Nothing already stored is re-encoded, rewritten or deleted by turning it on or off; the history he already has stays as it was written.

## 12. Retention and cleanup

**Unlimited by default. Nothing is ever deleted automatically unless he turns a rule on himself.** With no rule configured, the store only grows: the app never decides on its own that something is old enough to go. That is the decision he made, and cleanup is the tool he reaches for, not a policy that runs behind him.

### 12.1 The four ways to clean

| Way | What it does |
| --- | --- |
| By age | Delete entries older than a date, or older than a number of days he picks |
| By total size | Shrink the store to a size he names: oldest first, until it reaches that size |
| By content type | Images only, or text only, so he can reclaim the bulk without losing the words |
| Pinned or favourite entries | Never touched by any of the other three, whatever they say. The count of what was spared is shown in the preview |

### 12.2 Nothing is deleted before he sees what will go

The settings screen builds the plan first and shows three numbers before any confirm button does anything:

1. **How many entries will be removed.**
2. **How many bytes will be freed**, split between the database and the images folder.
3. **The oldest and the newest entry that will be removed**, by preview and by time, so he can see the boundary rather than trust a count.

The plan is recomputed if the store changed between the preview and the confirm, and the confirm button names the action ("delete 1,284 entries, 3.1 GB") rather than saying OK. Cancelling leaves everything as it was.

### 12.3 Deletion is complete, in one operation

The row, the image file and the thumbnail go together, then an incremental vacuum, so nothing lingers in free pages. There is no "hide the row and leave the file" mode: a hidden row whose file is still on disk is the same leak as no delete at all. One path implements delete for every caller (the palette's delete key, "clear history", "delete all images", and any cleanup rule), so there is one implementation and one set of tests for it. A pending WebP encode for a deleted row is cancelled (section 11), and the startup sweep still owns any file that lost its row to a crash (section 3, point 9).

### 12.4 An automatic rule is an option, off until he turns it on

If he wants cleanup to happen without him, it is a stored rule, for example "delete images older than 90 days" or "keep the store under 10 GB", that runs on a schedule he chooses. Rules are off by default, a new rule shows the same preview the first time it would delete anything, and every run is recorded in the settings window with the numbers it removed. A rule that cannot run (the database is busy, the store is smaller than the target) does nothing and says so, rather than retrying in a loop.

### 12.5 What is built regardless

- **Size and count in settings**, split between database and images, so growth is visible rather than a surprise.
- **Pinned items** as a way to keep something findable among tens of thousands, and as what cleanup never touches.
- **Incremental vacuum** after any deletion, so deleted text and thumbnails do not linger in free pages.
- **No hidden state**: every deletion path ends with the file gone, the row gone, and the vacuum run.

## 13. Repository layout

```
GexoClipboard/
  README.md
  PLAN.md
  GexoClipboard.sln
  docs/                     notes and measured numbers
  src/
    GexoClipboard.Core/          no Windows dependency: exclusion policy, parsers,
                            hashing, caps, preview, duplicate rules, queries
    GexoClipboard.Store/         SQLite schema, migrations, FTS, image files
    GexoClipboard.Platform/      Win32: clipboard, hotkey, tray, process names,
                            autostart, DPI
    GexoClipboard.App/           WPF: palette, settings, tray wiring, view models
  tests/
    GexoClipboard.Core.Tests/    xUnit, runs on Linux and Windows
    GexoClipboard.Probe/         console harness: capture, search, paste back, selftest
  .github/workflows/ci.yml
```

---

## 14. Milestones, in order

Each milestone ends with something runnable, its tests passing, and a short note in `docs/` recording what was measured.

### M0 Plan and repository — done

This document, the README, the repository.

### M1 Core rules in C# — done at M1 in C++, ported

The exclusion policy, the format parsers, hashing, caps, preview and duplicate rules, with their tests.

**Tests**
- The exclusion matrix: each of the four formats, present and absent, each `DWORD` value, all 16 combinations, the flag winning over an unknown source, and the ignore list.
- `DROPFILES`: one path, many, spaces, Arabic, narrow lists, the 1,000 cap, malformed offsets.
- `HTML Format`: round trip, offsets with multi-byte content before the fragment, no fragment markers, broken offsets, tag stripping and entities.
- Hashing: known vectors, block boundaries, kind sensitivity, file list order.
- Caps: a 1 MB text cut on a character boundary, a 1,200-path list, a preview cut at 500.
**Done when**: every case passes on Linux and Windows.

### M2 Storage, search and images on disk

SQLite schema, migrations, writer and reader threads, FTS5, the image file writer with the two-encode choice, the orphan sweep, the single delete path, the cleanup engine with its preview, and the size reporting.

**Tests**
- Insert, search, delete, pin, migrate from an empty file and from each older version.
- Search in Arabic, English, mixed, prefix, the two-character fallback, kind and source filters, pinned first.
- 50,000 text rows generated: search p95 under 30 ms, insert p95 under 5 ms.
- Images: the same picture twice writes one file and one row; a delete removes both; a killed process between write and insert leaves an orphan that the sweep deletes; a 3,000-image store opens and searches in milliseconds.
- Corruption drill: truncate the file, open, get a clear error, and the backup copy still opens.
- Cleanup: by age, by size target reached oldest-first, by content type; pinned entries survive all three; the preview's count, byte total and oldest/newest boundary match what is actually deleted; a cancel deletes nothing; a store that changed between preview and confirm is re-planned; deleting an image row removes the row, the file and the thumbnail, and leaves no orphan.
**Done when**: the numbers are in `docs/perf.md` and every case passes in CI.

### M3 Paste-back and the probe — done

Writing text, HTML, files and images back to the clipboard, plus the console probe that drives the whole loop without a UI. Numbers and the honest boundaries are in `docs/m3-capture.md`; measured on a real clipboard on the Windows runner: copy to row 121.5 ms median (0.65 ms of work inside the capture), an excluded copy 0.09 ms of work and no payload read, palette first page 0.2 ms.

**Tests**
- Round trip for each kind: capture, search, paste back, read the clipboard in the test and compare bytes.
- HTML offsets are rebuilt correctly and Word or a browser pastes with formatting (manual, his machine).
- An image pasted back is the same picture, byte for byte after decode and re-encode.
- A paste-back is not re-captured.
**Done when**: he can copy something, run one probe command, and get it back on the clipboard.

### M4 The shell

WPF palette, tray, hotkey service with both sources, settings, ignore-list editor, start with Windows, single instance.

**Tests**
- Palette opens on the configured binding from three different apps, including one elevated window, with the result recorded rather than assumed.
- Search narrows as he types, at 50,000 rows, no visible lag.
- Enter copies, Esc closes, focus returns where it was.
- Settings persist across restart; a combination that cannot be armed is reported with the reason and the fallback stays live.
- DPI: 100%, 150%, two monitors with different scaling.
- Arabic search terms and Arabic text render correctly, RTL in the list.
**Built**
- `GexoClipboard.App`, a WPF shell with no third-party UI library: the palette (search box, virtualised list, thumbnails for images, footer with the keys), the tray icon through `Shell_NotifyIcon` with its own popup menu, the hotkey service, the settings window with the hotkey test, the ignore-list editor and the cleanup preview, and single-instance startup.
- The palette opens on the hotkey, on a tray click, or on the second instance's message; Enter copies the selected row back and closes, Esc closes, Delete asks before removing a row and its image file.
- Focus memory: the window that had focus when the palette opened is the one that gets it back when the palette closes.

**Measured** (see [docs/m4-shell.md](docs/m4-shell.md) for the numbers and the tree they came from): hotkey press to rows drawn, the arming result at the default binding, the conflict result when another holder owns a combination, and whether focus came back.

**Done when**: the app is usable end to end without the probe.

### M5 Safety hardening and the audit

The full exclusion behaviour in the shipped binary, including images, the ignore list end to end, the pause switch, clear history with vacuum, and an audit that nothing secret reaches a log or a crash dump.

**Tests**
- The flag test program: each format, each value, each combination, KeePass's default write and 1Password's, asserting zero rows and zero files.
- An ignored program's copies produce no rows and no files, for text, files, HTML and images.
- Pause: nothing is captured while paused; capture resumes on schedule.
- Clear history: row count zero, images folder empty, file smaller, `strings` on the database finds no test secret, no orphan files.
- Delete one image entry: its file is gone, other files untouched.
- Log review: no clipboard content in any log line, at any level.
**Result**: thirteen cases, no failures, in `docs/security-tests.md` (commit `766a6de`, CI run
48918478312). Two defects were found by the audit and fixed: clear history left the cleared
text in the write-ahead log because the vacuum only ran `PRAGMA incremental_vacuum`, and a copy
made without an owner window could never be matched by the ignore list, which is now measured
and printed on every run rather than assumed.

**Done when**: every case passes on Windows 10 and 11 and the results are in `docs/security-tests.md`.
The audit passes on the runner (Server 2025); the Windows 10 and 11 pass, his KeePass and
1Password writes, and the RDP entries need his machines.

### M6 Packaging, hardening, v1.0

Installer or portable folder, uninstall that removes the store or keeps it by choice, diagnostics export with counters only, 72-hour soak, performance budget enforced, README with screenshots.

**No release and no packaged artifact is published without his explicit approval.** M7 ends with the build ready and the artifact shown to him, not published.

**Tests**
- Soak: 72 hours running, 20,000 copies including 500 images, no handle growth, no memory growth past the budget, `PRAGMA integrity_check` clean, no orphan files.
- Install, autostart, uninstall, reinstall with the store kept and with it removed.
- Full regression on both OS versions.
**Done when**: the numbers hold and he approves the release.

**State**: the portable folder publishes as one executable with no installer and no registry,
`tools/uninstall.ps1` asks before it deletes the store, the diagnostics export writes counters
only and the audit proves it holds no clipboard text, start with Windows is a real checkbox
exercised by CI on every build, and `docs/soak-72h.md` is the 72-hour soak as two commands with
a report line every ten minutes. What is not done: the 72-hour soak has not been run, Windows 10
and 11 have not been tried, and nothing is packaged for him or published until he says so.

---

## 15. Test strategy across the whole product

| Level | What it covers | Tooling |
| --- | --- | --- |
| Core unit | Exclusion decisions, format parsing, hashing, caps, preview, duplicate rules, query building | xUnit, run on Linux and Windows in CI |
| Store tests | Schema, migrations, FTS, image files, the orphan sweep, delete paths | xUnit against a temporary database and folder |
| Integration | Capture to store to search to paste back, with no UI | `GexoClipboard.Probe` command sequences in CI and on his machine |
| Safety | The exclusion matrix, the ignore list, and the file-deletion rules, end to end | A dedicated test program (M6), run on Windows 10 and 11 |
| Performance | Capture latency, search latency at 50,000 rows, CPU, memory, store size | `docs/perf.md`, updated every milestone |
| Interactive | Hotkey, tray, focus, paste into real apps, DPI | A written checklist on his machine, since CI has no interactive desktop |

The CI runner has no interactive desktop, so anything that needs a real user session is either driven programmatically or checked on his machine. Every such check ships as one command in the probe so it takes him a minute.

---

## 16. Performance and resource budget

| Metric | Target | Enforced at |
| --- | --- | --- |
| Copy to row visible in the list | under 150 ms p95 | M2 |
| CPU, idle | under 0.3% | M5 |
| CPU while copying 100 items a minute | under 2% | M2 |
| Working set, tray only | under 80 MB | M4 |
| Search at 50,000 rows | under 30 ms p95 | M2 |
| Store per 10,000 text items | 20 to 40 MB | M2 |
| Palette open, at 50,000 rows | under 100 ms to first paint | M4 |
| Handles after 72 hours | no growth beyond 20 over the first hour | M6 |

---

## 17. Risks

| Risk | Impact | Mitigation |
| --- | --- | --- |
| Another program takes the chosen combination | The hotkey stops working and the palette seems gone | The registration result is checked at startup and on every change and reported in the tray and in settings; the previous binding keeps working; the default is restored if nothing arms; the tray icon always opens the palette with a click |
| A password reaches the store because a program copies it without any flag | The exact failure section 3 exists to prevent | Flags first, ignore list on by default for RDP and VM consoles, pause switch, clear history, no network code. Section 8 states the residual exposure plainly |
| Deleting a row but not its image file | A deleted picture stays readable on disk | One delete path that removes both, an orphan sweep at startup, and a test that asserts the file is gone (M3, M6) |
| Unlimited retention with images | The images folder grows without limit | Size shown in settings, "delete all images" separate from "clear history", content hashing so the same picture is stored once |
| A cleanup deletes more history than he expected | He loses entries he wanted | Nothing runs automatically unless he switches a rule on; every cleanup shows the count, the bytes and the oldest and newest entry before it acts; pinned entries are never touched; a new rule previews on its first run; the confirm button names what it will delete |
| Clipboard contention with other managers (Ditto, CopyQ, Windows history) | Lost or doubled entries | Retry budget, coalescing, dedupe by hash. Test with Windows clipboard history on and off |
| Delayed rendering hangs a read | A copy lost, or a stalled thread | Dedicated thread, per-format caps, no read of formats we do not store |
| CI cannot test interactive behaviour | Bugs found late on his machine | Probe commands, a written checklist, the flag test program run on both OS versions |
| Arabic and RTL text in the list | Unreadable entries | Tested from M1 (policy and parsers) and M3 (storage and search), not at the end |
| A public repository exposes the design of a tool that touches his clipboard | Someone reads the plan; that is the point of a public repo | No secrets, no personal paths, no real clipboard samples in the repo or its history. Every commit scanned before push |

**Decisions still his, smaller ones:**

1. **License.** None until he picks one.
2. **Encryption at rest.** v1 keeps the database and the images in the user profile with default ACLs, as section 8 states. SQLCipher would encrypt the database, not the images folder; encrypting images would need DPAPI per file and would break thumbnails. Say the word and it becomes a milestone.
3. **Packaging.** Framework-dependent (needs the .NET 8 desktop runtime) or self-contained (about 150 MB). Not needed until M6.

---

## 18. Glossary

- **Clipboard format**: a named or numbered data type on the clipboard. `CF_UNICODETEXT` is plain text, `CF_HDROP` a file list, `HTML Format` rich text, `CF_DIB` a bitmap. Registered formats are named with `RegisterClipboardFormat`, which is how the exclusion flags work.
- **`AddClipboardFormatListener`**: the documented API that makes Windows post `WM_CLIPBOARDUPDATE` to a window on every clipboard change. Replaces the legacy viewer chain.
- **Sequence number**: `GetClipboardSequenceNumber`, a counter Windows bumps on every clipboard change. It identifies a change, not the content.
- **`DROPFILES`**: the header before a copied file list; it holds the offset to a double-null-terminated array of wide paths.
- **`RegisterHotKey`**: registers a key combination with Windows so it is delivered to one window instead of the focused app. First come, first served: it fails when another program, including the shell, already owns the combination.
- **FTS5**: SQLite's full-text index. Stores tokenised words with positions, so a word search is an index lookup rather than a scan.
- **Content-addressed file**: a file named by the hash of its contents, so identical content is stored once and the name proves what is inside.
- **DPAPI**: Windows' per-user encryption API, the tool if the store is ever encrypted at rest.
