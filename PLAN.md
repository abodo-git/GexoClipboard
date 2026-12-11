# GexoClip: detailed plan

A Windows program that keeps a history of what he copies, text and copied file paths, and puts any of it back on the clipboard in a keystroke: it runs all the time, sits in the tray, opens from a global hotkey, and searches tens of thousands of entries instantly.

This document is the plan. No application code exists yet. It records the decisions taken, the five decisions still open, the parts to build, the order to build them in, and the tests for each part.

---

## 1. Status and open items

**Decided (11 Dec 2026), technical direction already given:**

| Topic | Decision |
| --- | --- |
| Capture trigger | `AddClipboardFormatListener` and `WM_CLIPBOARDUPDATE`, no polling |
| Duplicate suppression | The clipboard sequence number, so one copy is processed once |
| Formats read | `CF_UNICODETEXT`, `CF_HDROP` for copied file paths, the HTML and URL formats. Images only if he asks |
| Storage | SQLite with an FTS5 index, so search stays fast at tens of thousands of entries |
| Summon | A global hotkey through `RegisterHotKey` |
| Presence | Tray icon, start with Windows |
| Paste back | Writing the item back to the clipboard is straightforward. Auto-pasting into the foreground app needs `SendInput` and reaches into other applications |
| Safety | Respect the Windows flag password managers set on their copies, and offer a per-application ignore list. Section 3. This is not optional |
| Repository | Public from creation, on `abodo-git`, named `GexoClip` |
| Release | No release and no packaged artifact without his explicit approval. Compiling and running tests freely |

**The five decisions that are his, recorded here rather than guessed:**

| # | Decision | What it changes | Where |
| --- | --- | --- | --- |
| 1 | Flutter or native Windows (C#/WPF) | The shell only. The capture and storage core is native C++ behind a C ABI, so it serves either (section 5.3). Flutter keeps a phone or another OS possible later; C#/WPF is one language, the most native shell, and Windows-only | 5.3, 10 |
| 2 | Text and file paths only, or images too | Images need a DIB to PNG encode, thumbnails, far more storage, and they cannot be searched by text. Section 11 | 11 |
| 3 | Unlimited retention or a cap | Database size over months, and how much history he can scroll. The policy engine is built either way; the default is the open part. Section 12 | 12 |
| 4 | Whether `Ctrl+Shift+V` is an acceptable hotkey | Registering a global hotkey takes that combination from every application, and `Ctrl+Shift+V` is paste-as-plain-text in most browsers and editors. Section 10.2 has the options | 10.2 |
| 5 | Copy-only, or auto-paste into the previous app | Auto-paste needs `SendInput`, foreground-window juggling, and it silently fails against elevated applications. Section 9 | 9 |

**Also open, smaller:**

- Repository license. None is added until he picks one.
- Encryption at rest. Section 8 explains what the database exposes without it.

---

## 2. What the product does

1. **Keeps what he copies.** Every text copy and every copied file path lands in a local database, with the time and the program it came from.
2. **Finds it fast.** One keystroke opens a search box. Typing narrows the list as he types; the newest is already selected.
3. **Puts it back.** Enter puts the chosen item on the clipboard, ready to paste where he was working.
4. **Stays out of the way.** Tray icon, start with Windows, a few megabytes of memory, no window unless he asks for one.

What makes it worth having over Windows' own `Win+V`: it keeps the history after a reboot, it searches, it keeps copied file paths, it can be pinned, and it can paste into the app he came from.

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

**If GexoClip ignored these flags, every password he copies from his password manager would land in the history: in plain text, in a SQLite file under his user profile, readable by anything running as him, kept forever, and returned by a search for the site name.** That is the whole failure mode. A clipboard manager that ignores the flag is a password harvester that happens to be useful.

So:

1. **The check comes before any content is read.** Presence of `ExcludeClipboardContentFromMonitorProcessing` or `Clipboard Viewer Ignore` is checked with `IsClipboardFormatAvailable`; the two `DWORD` formats are read as four bytes each. Only if all four pass does GexoClip read the text. The secret is then never copied into GexoClip's memory at all.
2. **A skipped copy leaves no trace.** No row, no tombstone, no hash, no counter that names it, nothing in the log beyond a counter that a copy was skipped.
3. **The per-application ignore list is the second line.** Some programs copy secrets without setting any flag: a browser's password field, a bank's page, a remote-desktop session, a virtual machine console. He can add any program to the ignore list, matched on its executable name, and GexoClip then records nothing from that program. RDP, VMware and VirtualBox are in the list by default, since they forward a whole other machine's clipboard.
4. **A pause switch.** Tray menu: pause capture for 10 minutes, 1 hour, or until resumed. The tray icon shows the paused state.
5. **Nothing leaves the machine.** No network code in v1 at all. No telemetry, no sync, no crash upload.
6. **A test proves it.** A Windows test program sets each flag, each combination, and each ignore-listed program's clipboard write, then asserts the database gained no row (section 15, M5). This suite is a release gate, not an afterthought.

Section 8 records what the database still exposes even with all of this working, and what could be done about it.

---

## 4. Goals and non-goals

### v1 goals

- Capture every text copy and every copied file path, reliably, in the background.
- Skip flagged copies and ignored programs entirely (section 3).
- Store history locally in SQLite with full-text search that answers in well under a second at 50,000 entries.
- One global hotkey opens a search palette over whatever he is doing; Enter puts the item back on the clipboard.
- Pin entries, delete entries, clear the whole history.
- Tray icon, start with Windows, single instance, no elevation.
- Settings that persist: hotkey, ignore list, retention, capture pause, start with Windows.

### Explicit non-goals for v1

- **Cloud sync or cross-device history.** It is what makes a clipboard leak dangerous, and it is not asked for.
- **Auto-paste, unless decision 5 says yes.** Copy-only is the default until he chooses.
- **Images, unless decision 2 says yes.** Section 11 covers what it would take.
- **Rich-text fidelity beyond HTML pass-through.** Word and browsers put HTML on the clipboard; GexoClip keeps it so a paste into a rich editor keeps formatting, but it does not convert between formats.
- **OCR, translation, encryption of individual items, scripting, plugins.**
- **macOS, Linux, phone.** Windows 10 and 11, x64.
- **Kernel drivers, hooks that intercept keystrokes system-wide.** The one exception is `RegisterHotKey`, which is a documented, per-combination registration, not a keyboard hook.

---

## 5. Platform and runtime constraints

| Constraint | Detail | Consequence |
| --- | --- | --- |
| No elevation | `AddClipboardFormatListener`, `RegisterHotKey`, `SendInput`, tray and autostart all work as a normal user | Unlike GexoNet, no administrator, no Task Scheduler, no UAC prompt. Autostart goes in `HKCU\...\Run` |
| The clipboard is one shared resource | Only one process can have it open at a time; `OpenClipboard` fails while another holds it | Every read retries with a budget and never blocks a UI thread (section 6.4) |
| Clipboard content can be delayed | An app may put a format on the clipboard without rendering the data until someone asks | Reading can force the owner to work, or hang if the owner is busy or dead (section 6.5) |
| UIPI | A normal process cannot `SendInput` into an elevated window | Auto-paste silently fails against admin windows (section 9.3) |
| Windows 10 and 11 | Both have every API used here | One binary. Test on 10 22H2 and 11 23H2 or later |
| Two toolchains if Flutter wins | Flutter SDK plus Visual Studio C++ workload | The core builds and tests on Linux; the shell needs Windows (section 15) |
| No local Windows machine for me | Builds and tests run in CI on `windows-latest`, and the interactive checks run on his machine | Every milestone that touches the clipboard ships a probe tool he can run in one command |

---

## 6. Capture design

### 6.1 The listener

A dedicated thread creates a message-only window (`HWND_MESSAGE`) and calls `AddClipboardFormatListener`. Windows posts `WM_CLIPBOARDUPDATE` to that window on every clipboard change. No polling, no timers, no `SetClipboardViewer` chain (the legacy mechanism, which breaks when another viewer misbehaves).

The message loop only reads the sequence number and enqueues work. It never opens the clipboard, never touches the database, never waits. A message loop that stalls loses updates, because Windows coalesces them.

### 6.2 The sequence number

`GetClipboardSequenceNumber()` increments on every clipboard change, whoever makes it. GexoClip keeps the last number it processed and drops an update whose number it has already seen. That handles the cases where the same change is signalled twice, and it lets the capture thread know whether the clipboard moved again while it was working.

The sequence number is not a content identity: copying the same text twice gives two different numbers. That is section 6.6's job.

### 6.3 One entry per copy, not one per update

A single copy can produce several updates: Office writes text, HTML and RTF one after another; some apps empty the clipboard and then fill it. So after an update, the capture thread waits for a quiet period (120 ms, no further update) and then reads the clipboard once. Bursts collapse into one read, and one entry.

### 6.4 Opening the clipboard without fighting other programs

```
attempt = 0
while not OpenClipboard(NULL):
    if attempt == 12: give up, count an open_failure, return
    sleep(15 + attempt*5 ms)   # total budget about 500 ms
```

Nothing else in GexoClip calls `OpenClipboard`. If a program keeps the clipboard open past the budget, the copy is lost and the diagnostics counter records it, because the alternative is a hang.

### 6.5 Reading the content

Order matters, both for cost and for what the entry becomes.

1. **Exclusion flags first** (section 3). Four checks, no content read.
2. **The source program**: `GetClipboardOwner`, then `GetWindowThreadProcessId`, `OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION)`, `QueryFullProcessImageNameW`. The executable name goes on the row; a full path only when the ignore list needs one. The owner can be `NULL` (some apps set the clipboard then exit), in which case the source is unknown and the ignore list cannot match, which is exactly why the flags come first.
3. **`CF_HDROP`**: a `DROPFILES` struct followed by a double-null-terminated list of paths. Parsed into a JSON array; the preview is the first path plus a count.
4. **`CF_UNICODETEXT`**: the body and the searchable preview.
5. **`HTML Format`**: a header of byte offsets (`StartHTML`, `EndHTML`, `StartFragment`, `EndFragment`) into the same buffer. The fragment between `StartFragment` and `EndFragment` is the real content; the whole document is a full page of styling. GexoClip keeps the raw buffer for pasting back and extracts the fragment text for display and search.
6. **`UniformResourceLocatorW`** (`CFSTR_INETURL`): a URL dragged from a browser's address bar arrives in this format, sometimes without text.
7. **Images**: only if decision 2 says yes (section 11).

Caps, so one pathological copy cannot fill the disk:

| Cap | Value | Behaviour over the cap |
| --- | --- | --- |
| Text body | 1 MB | Store the first 1 MB, mark the row truncated, keep the full length in `size_bytes` |
| File list | 1,000 paths | Store the first 1,000 |
| HTML | 2 MB | Store the fragment and the plain text, drop the raw document |
| Image (if enabled) | 8 MB PNG | Skip and count |

### 6.6 Duplicate copies

A SHA-256 over the kind plus the normalised payload identifies the content. The `hash` column is `UNIQUE`. On capture:

- **New hash**: insert.
- **Existing hash**: do not insert a second row. Update `last_used_at` and `use_count`, and move it to the top of the list. Copying the same line twice gives one entry that comes back to the front, which is what he wants when he is pasting one value repeatedly.
- **Within 3 seconds of the same hash**: ignore entirely, so two programs echoing the same text do not shuffle the list.

### 6.7 Our own writes

Putting an item back on the clipboard fires the listener. That is not a copy he made, so GexoClip records the sequence number its own write produced (`GetClipboardSequenceNumber` right after `SetClipboardData`) and skips it. The hash of what was written is kept as a second guard for the case where another program touches the clipboard in between. A paste-back must never reorder history or create an entry.

### 6.8 What capture must never do

- Read content from a flagged copy.
- Block the listener thread.
- Grow memory without a cap.
- Write anything to a log that contains clipboard content. Logs carry counters and error codes only.

---

## 7. Storage design

### 7.1 Location and pragmas

`%LOCALAPPDATA%\GexoClip\history.db`, one file, with WAL:

```sql
PRAGMA journal_mode = WAL;
PRAGMA synchronous = NORMAL;
PRAGMA auto_vacuum = INCREMENTAL;   -- set once, at creation
PRAGMA foreign_keys = ON;
```

WAL so a search reads while the capture thread writes. `synchronous = NORMAL` because a lost last-second clipboard entry after a power cut is an acceptable trade for not fsyncing on every copy.

### 7.2 Schema

```sql
CREATE TABLE items (
  id            INTEGER PRIMARY KEY,
  kind          TEXT    NOT NULL CHECK (kind IN ('text','files','html','url','image')),
  hash          BLOB    NOT NULL UNIQUE,      -- sha256 of kind + normalised payload
  created_at    INTEGER NOT NULL,             -- unix ms, first capture
  last_used_at  INTEGER,                      -- last paste-back
  use_count     INTEGER NOT NULL DEFAULT 0,
  pinned        INTEGER NOT NULL DEFAULT 0,
  truncated     INTEGER NOT NULL DEFAULT 0,
  size_bytes    INTEGER NOT NULL,
  source_exe    TEXT,                         -- lowercased, NULL when unknown
  source_path   TEXT,                         -- only when the ignore list needs it
  preview       TEXT    NOT NULL,             -- 500 chars, what the list shows
  body          TEXT,                         -- text, or the HTML fragment
  raw_html      TEXT,                         -- the paste payload, when kind = 'html'
  files         TEXT,                         -- JSON array, when kind = 'files'
  image_png     BLOB                          -- only if decision 2 says yes
);

CREATE INDEX items_recent ON items(pinned DESC, created_at DESC);
CREATE INDEX items_source ON items(source_exe, created_at DESC);

CREATE VIRTUAL TABLE items_fts USING fts5(
  preview, body,
  content = 'items', content_rowid = 'id',
  tokenize = "unicode61 remove_diacritics 2"
);
```

Plus the three triggers that keep `items_fts` in step on insert, update and delete. `unicode61` indexes Arabic, Latin and the rest without a language-specific stemmer, which matters because his clipboard holds both Arabic and English.

`meta(key TEXT PRIMARY KEY, value TEXT)` holds the schema version and the last sequence number processed, so a restart does not re-read the clipboard it already has.

### 7.3 Search

- **Three characters or more**: `items_fts MATCH 'term*'`, ordered by `pinned DESC, created_at DESC`, limited to what the palette shows.
- **One or two characters**: FTS5 cannot do substrings, so a `LIKE '%term%'` over the newest 2,000 rows. Cheap, and the case is rare.
- **Multiple words**: all terms must match, any order.
- **Filters**: kind (text, files, html, url), source program, pinned only, date range.

### 7.4 Threads

One writer connection on the capture thread, one reader connection on the UI thread, both in WAL mode. No connection crosses a thread. A search that takes 20 ms does not delay a capture, and a capture does not lock a search out.

### 7.5 Migrations

`PRAGMA user_version` numbers the schema. Each migration is a numbered function that runs in a transaction, after copying the database file to `history.db.bak-<version>`. Forward only. A failed migration restores the copy and tells him in the tray rather than starting empty.

### 7.6 What is deliberately not stored

- The clipboard content of a flagged or ignored copy, ever, in any form.
- Window titles, which often contain the document or page name and are not needed.
- Full process paths, unless the ignore list is set to match on paths.
- Anything from before GexoClip was installed. It starts with the next copy.

## 8. What the database still exposes, and the options

Even with the flags honoured and the ignore list set, the database is a plain SQLite file holding his clipboard text:

| Reader | Can read it? |
| --- | --- |
| Anything running as his user account | Yes. A malicious program, a backup agent, a sync client, a support session |
| Another administrator, or SYSTEM | Yes |
| Someone with the disk offline | Yes, unless BitLocker is on |

The user-profile ACL keeps other standard users out. It does not stop code running as him, which is the realistic threat.

Options, in order of cost:

1. **v1 default: accept it**, and say so plainly in the README. Mitigations already in place are the flags, the ignore list, the pause switch, and a "clear history" that overwrites the file (`VACUUM` after delete, so deleted text does not linger in free pages).
2. **SQLCipher**, the encrypted SQLite build. It encrypts the whole file including the FTS index, so search keeps working. The key is 32 random bytes wrapped with DPAPI (per user, per machine) and stored beside the database, so it protects a stolen disk or a copied file, not a program running as him. Costs a build dependency.
3. **Per-item encryption without SQLCipher**: DPAPI-encrypt the body. Breaks full-text search over encrypted text, so it is only viable for old items that have aged out of the hot set.

Recommendation: ship v1 as option 1, with option 2 as a milestone if he wants it. This is not one of the five decisions because it does not block the build; it is recorded so the trade is visible.

---

## 9. Paste-back design

### 9.1 Putting an item on the clipboard

`OpenClipboard`, `EmptyClipboard`, `SetClipboardData` with `GMEM_MOVEABLE` blocks, `CloseClipboard`. Text goes as `CF_UNICODETEXT`; an HTML item also carries a rebuilt `HTML Format` buffer with corrected byte offsets, so Word and browsers paste with formatting; a files item goes as `CF_HDROP` with a `DROPFILES` header, which is what Explorer and mail clients expect.

One thing to get right: the item being pasted must not itself be re-captured (section 6.7), and the clipboard must be left owned by the window that set it (`SetClipboardData` with `NULL` owner is fine; the data survives the process).

### 9.2 Copy-only mode (the default until decision 5)

Enter closes the palette and the item is on the clipboard. He pastes with `Ctrl+V` wherever he is. This is the whole feature, it has no side effects on other applications, and it cannot fail in a way he would notice.

### 9.3 Auto-paste mode (if he chooses it)

The palette remembers the foreground window before it appears (`GetForegroundWindow`), and after Enter:

1. Put the item on the clipboard.
2. `SetForegroundWindow(previous)`, retried once after 30 ms. Windows grants the foreground change to the process that received the last input, which is GexoClip, because the hotkey was that input, so this normally succeeds.
3. Wait 40 ms, then `SendInput` with `Ctrl` down, `V` down, `V` up, `Ctrl` up.
4. Optionally restore the clipboard to what it was before, after a short delay. Off by default: restoring can race the target app's own paste.

Where it fails, and why the plan says so up front:

- **Elevated target windows** (Task Manager, an admin console, an installer): UIPI blocks `SendInput` from a normal process. Nothing happens, silently. GexoClip can detect the target's integrity level and fall back to copy-only with a tray message.
- **Full-screen games and some remote sessions** ignore synthesized input.
- **Security software** may flag a program that synthesizes keystrokes. A clipboard manager that types into other applications is exactly the shape of a keylogger's output stage, so this needs a code-signing certificate more than most projects.
- **`Ctrl+V` is not universal**: terminals often use `Ctrl+Shift+V`, some apps `Shift+Insert`. A per-application paste-keystroke override would be needed, which is a settings surface of its own.

---

## 10. Summon, palette and tray

### 10.1 Shape

One process, no window at startup, tray icon, hotkey. The palette is a borderless window, positioned on the monitor with the mouse cursor, sized about 620x420 at 100% DPI and scaled by the monitor's DPI. It holds a search box, a virtualised list, and a footer with the keys (Enter paste, Ctrl+Enter copy only, Del delete, Ctrl+P pin, Esc close).

`WS_EX_TOOLWINDOW` keeps it out of Alt+Tab. `WS_EX_NOACTIVATE` would keep focus where it was, but then he could not type into the search box, so the palette activates and section 9.3 restores the previous window when auto-paste is on.

### 10.2 The hotkey (decision 4)

`RegisterHotKey` registers a combination system-wide: while it is registered, Windows delivers that combination to GexoClip instead of to the focused application. That is the point, and it is also the problem with `Ctrl+Shift+V`.

| Candidate | Collides with | Verdict |
| --- | --- | --- |
| `Ctrl+Shift+V` | Paste-as-plain-text in Chrome, Edge, Firefox, Word, Slack, VS Code and most editors. A global registration takes it from all of them at once | Only if he accepts losing plain-text paste everywhere |
| `Win+V` | Windows' own clipboard history, which owns the combination while that feature is on; registration fails | No |
| `Ctrl+Alt+V` | Paste Special in Excel, Word and some editors | Workable, small loss |
| `Ctrl+Shift+Alt+V` | Nothing common | Safe, awkward to press |
| `Win+Shift+V` | Rarely used; Windows may reserve it on newer builds | Test on his machine before committing |

Whatever he picks, the settings window offers the alternatives, and a failed registration is reported in the palette and the tray with the reason rather than failing silently. The hotkey is stored per user and re-registered when it changes.

### 10.3 Tray

`Shell_NotifyIcon` with a fixed GUID: left click opens the palette, right click gives Open, Pause capture (10 min / 1 hour / until resumed), Settings, Ignore list, Clear history, Quit. The icon changes while capture is paused.

### 10.4 Start with Windows, single instance

Autostart writes `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\GexoClip`. No elevation, so no scheduled task. Windows' own Startup Apps page can disable it, which is the user's right and is respected. Single instance through a named mutex (`Local\GexoClip`); a second launch messages the first through a registered window message and exits.

---

## 11. Images (decision 2)

If he wants images:

- Formats: `CF_DIB` and `CF_DIBV5`, plus `PNG` when the source app provides it. A `DIB` is converted to PNG on capture so the database does not carry 30 MB bitmaps.
- The list shows a 96 px thumbnail; the item is stored as PNG up to the 8 MB cap.
- Search cannot look inside an image. They are findable by time, source program and kind only, which is the honest cost of the feature.
- Storage grows fast: a screenshot is 1-3 MB, so 1,000 screenshots is 1-3 GB. Retention (decision 3) matters much more with images on.
- Extra work: a `CF_DIB` to PNG encoder (WIC does it), thumbnails, and a paste path that puts the PNG back as both `PNG` and `CF_DIB`.

Estimated cost: one milestone (M6), roughly a third of the work of the text path.

---

## 12. Retention (decision 3)

The policy engine is built in M2 regardless; the default is the open part.

| Mode | Behaviour |
| --- | --- |
| Unlimited | Nothing is deleted. At 2 KB per text item, 50,000 items is about 100 MB plus the FTS index |
| Count cap | Keep the newest N (default 10,000), delete the rest oldest-first |
| Age cap | Delete items older than N days (default 90) |

Rules that apply to every mode: pinned items are never deleted; deletion runs on the writer thread in batches of 500 so it never stalls capture; `PRAGMA incremental_vacuum` runs afterwards so freed pages return to the filesystem; the palette shows the current size and count in settings.

---

## 13. Repository layout (target)

```
GexoClip/
  README.md
  PLAN.md
  docs/                 architecture notes, measured numbers, decision records
  core/                 native core: capture, storage, search, paste-back
    include/gexoclip_core.h
    src/common/         portable: DROPFILES parsing, HTML fragment parsing,
                        dedupe hashing, retention policy, query building
    src/win/            the Windows layer: listener, clipboard read/write,
                        process name, tray, hotkey, autostart
    src/store/          SQLite: schema, migrations, writer, reader
    src/api/            the C ABI
    tests/              portable tests, run on Linux and Windows
    tools/              gxclip_probe: capture/store/search/paste from a console
    CMakeLists.txt
  ui/                   the shell, added at M4 in whichever stack decision 1 picks
  .github/workflows/    Linux and Windows CI
```

The core has no UI dependency. That is what lets M1 to M3 land before decision 1 is answered.

---

## 14. Milestones, in order

Each milestone ends with something runnable, its tests passing, and a short note in `docs/` recording what was measured.

### M0 Plan and repository

This document, the README, the repository. No code.
**Done when**: the repo holds the plan and he has seen it.

### M1 Capture core

The portable parsers and policy, the Windows listener, the read pipeline with the exclusion checks, dedupe, and a console probe that prints what it captured.

**Tests**
- `DROPFILES` parsing: single path, many paths, spaces, non-ASCII paths, empty list.
- `HTML Format` header parsing: valid buffer, offsets out of range, no fragment, UTF-8 multi-byte content.
- **The exclusion matrix**: for each of the four formats, present and absent, and each `DWORD` value, the decision function must return skip or capture as section 3 says. A table-driven test, no clipboard needed.
- Ignore-list matching: exact exe name, case differences, path mode, unknown source.
- Dedupe: same content twice gives one row; different content with the same length gives two.
- Own-write suppression: a paste-back produces no new row and does not reorder.
- On Windows CI: a helper copies text, a file path list, HTML and a URL, and the probe reports four rows with the right kinds.
**Done when**: every test above passes on Linux (portable) and Windows (CI), and the probe captures a real copy on his machine.

### M2 Storage, search and retention

SQLite schema, migrations, writer and reader threads, FTS5 index, the search queries, the retention engine, and the duplicate and pin logic.

**Tests**
- Insert, search, delete, pin, migrate from version 0.
- Search: Arabic and English, mixed, prefix, two-character fallback, kind and source filters, pinned first.
- Generated data: 50,000 rows with realistic text. Search p95 under 30 ms, insert p95 under 5 ms.
- Retention: count cap, age cap, pinned exempt, vacuum leaves the file smaller.
- Corruption drill: truncate the file, open, get a clear error instead of a crash, and the backup copy still opens.
**Done when**: the numbers are in `docs/perf.md` and every case above passes in CI.

### M3 Paste-back and the C ABI

Writing text, HTML and files back to the clipboard; the C ABI the shell will call; the probe grows commands to search and paste, so the whole loop works from a console before any UI exists.

**Tests**
- Round trip: capture, search, paste back, read the clipboard from the test and compare bytes.
- HTML offsets are rebuilt correctly and Word or a browser pastes with formatting (manual, his machine).
- A paste-back is not re-captured.
- ABI: version check, null and oversized arguments rejected, no crash on malformed JSON.
**Done when**: he can copy something, run one probe command, and get it back on the clipboard.

### M4 Shell (depends on decision 1)

Tray, hotkey, palette window, list with search, keyboard handling, settings window, ignore-list editor, start with Windows, single instance. Flutter over the C ABI, or C#/WPF over P/Invoke.

**Tests**
- Palette opens on the hotkey from three different apps, including one elevated window.
- Search narrows as he types, at 50,000 rows, no visible lag.
- Enter pastes, Esc closes, focus returns where it was.
- Settings persist across restart; a bad hotkey is reported, not swallowed.
- DPI: 100%, 150%, two monitors with different scaling.
- Arabic search terms and Arabic clipboard text render correctly, RTL in the list.
**Done when**: the app is usable end to end without the probe.

### M5 Safety hardening and the audit

The full exclusion behaviour in the shipped binary, the ignore list end to end, the pause switch, clear-history with vacuum, and an audit that nothing secret reaches a log or a crash dump.

**Tests**
- The Windows flag test program: each format, each value, each combination, plus KeePass's default write and 1Password's, asserting zero rows.
- An ignore-listed program's copies produce zero rows, including file lists and HTML.
- Pause: nothing is captured while paused, capture resumes on schedule.
- Clear history: row count zero, file smaller, `strings` on the database finds no test secret.
- Log review: no clipboard content in any log line, at any level.
**Done when**: every case passes on Windows 10 and 11 and the results are in `docs/security-tests.md`.

### M6 Images (only if decision 2 says yes)

`CF_DIB` capture, PNG encode through WIC, thumbnails, paste back, storage accounting.
**Tests**: capture a screenshot, a copied image from a browser, and a 1x1 bitmap; round trip each; cap enforcement; the list renders thumbnails at every DPI.
**Done when**: an image copied anywhere comes back as an image.

### M7 Packaging, hardening, v1.0

Installer or portable folder, uninstall that removes the database or keeps it by choice, diagnostics export with counters only, 72-hour soak, performance budget enforced, README with screenshots.

**No release and no packaged artifact is published without his explicit approval.** M7 ends with the build ready and the artifact shown to him, not published.

**Tests**
- Soak: 72 hours running, 20,000 copies, no handle growth, no memory growth past the budget, `PRAGMA integrity_check` clean.
- Install, autostart, uninstall, reinstall with the database kept and with it removed.
- Full regression on both OS versions.
**Done when**: the numbers hold and he approves the release.

---

## 15. Test strategy across the whole product

| Level | What it covers | Tooling |
| --- | --- | --- |
| Portable unit | Format parsing, exclusion decisions, dedupe, retention, query building | A C++ test binary, run on Linux and Windows in CI |
| Windows unit | Clipboard read and write against a real clipboard, process-name lookup | The same binary plus a helper, `windows-latest` |
| Integration | Capture to database to search to paste back, with no UI | `gxclip_probe` command sequences in CI and on his machine |
| Safety | The exclusion matrix and the ignore list, end to end | A dedicated test program (M5), run on Windows 10 and 11 |
| Performance | Capture latency, search latency at 50,000 rows, CPU, memory, database size | `docs/perf.md`, updated every milestone |
| Interactive | Hotkey, tray, focus return, paste into real apps | A written checklist he or I run on his machine, since CI has no interactive desktop |

The CI runner has no interactive desktop, so anything that needs a real user session is either driven programmatically or checked on his machine. Every such check ships as one command in the probe so it takes him a minute, not an afternoon.

---

## 16. Performance and resource budget

| Metric | Target | Enforced at |
| --- | --- | --- |
| Copy to row visible in the list | under 150 ms p95 | M2 |
| CPU, idle | under 0.3% | M4 |
| CPU while copying 100 items a minute | under 2% | M2 |
| Working set, tray only | under 40 MB (core), under 150 MB with the shell | M4 |
| Search at 50,000 rows | under 30 ms p95 | M2 |
| Database per 10,000 text items | 20 to 40 MB | M2 |
| Cold start to hotkey working | under 2 s | M4 |
| Handles after 72 hours | no growth beyond 20 over the first hour | M7 |

---

## 17. Risks and decisions still open

| Risk | Impact | Mitigation |
| --- | --- | --- |
| A password reaches the database because a program copies it without any flag | The exact failure section 3 exists to prevent | Flags first, ignore list on by default for RDP and VM consoles, pause switch, clear history, no network code. Section 8 states the residual exposure plainly |
| The user picks `Ctrl+Shift+V` and loses plain-text paste in browsers | A daily papercut he blames on GexoClip | Section 10.2's table shown before the choice, easy change in settings, failed registration reported |
| Auto-paste fails against elevated apps and games | Feature looks broken | Detect and fall back to copy-only with a message; ship copy-only as the default |
| Security software flags `SendInput` | Install blocked or the app quarantined | Only in auto-paste mode; code signing before any public release |
| Clipboard contention with other managers (Ditto, CopyQ, Windows history) | Lost or doubled entries | Retry budget, coalescing, dedupe by hash. Test with Windows clipboard history on |
| Delayed rendering hangs a read | A copy lost, or a stalled thread | Dedicated thread, per-format caps, no read of formats we do not store |
| Large database over months | Slow search, big backups | FTS5, retention engine, incremental vacuum, size shown in settings |
| CI cannot test interactive clipboard behaviour | Bugs found late on his machine | Probe commands, a written checklist, and the flag test program run on both OS versions |
| Arabic and RTL text in the list | Unreadable entries | Tested from M2 (storage and search) and M4 (rendering), not at the end |
| Public repository exposes the design of a tool that touches his clipboard | Someone reads the plan; that is the point of a public repo | No secrets, no personal paths, no real clipboard samples in the repo or its history. Every commit scanned before push |

**The five decisions are in section 1.** Two smaller ones:

1. **License.** None until he picks one.
2. **Encryption at rest.** v1 plain SQLite under the user profile (section 8), SQLCipher as a later milestone if he wants it.

---

## 18. Glossary

- **Clipboard format**: a named or numbered data type on the clipboard. `CF_UNICODETEXT` is plain text, `CF_HDROP` a file list, `HTML Format` rich text from a browser or Word. Registered formats are named with `RegisterClipboardFormat`, which is how the exclusion flags work.
- **`AddClipboardFormatListener`**: the documented API that makes Windows post `WM_CLIPBOARDUPDATE` to a window on every clipboard change. Replaces the legacy viewer chain.
- **Sequence number**: `GetClipboardSequenceNumber`, a counter Windows bumps on every clipboard change. It identifies a change, not the content.
- **`DROPFILES`**: the header before a copied file list; it holds the offset to a double-null-terminated array of wide paths.
- **`RegisterHotKey`**: registers a key combination with Windows so it is delivered to one window instead of the focused app. System-wide and exclusive.
- **`SendInput`**: synthesizes keyboard or mouse input for the foreground window. Subject to UIPI: a normal process cannot drive an elevated window.
- **UIPI**: User Interface Privilege Isolation, the rule that stops a lower-integrity process from sending input to a higher one.
- **FTS5**: SQLite's full-text index. Stores tokenised words with positions, so a word search is an index lookup rather than a scan.
- **DPAPI**: Windows' per-user encryption API, used if the database is ever encrypted at rest.
