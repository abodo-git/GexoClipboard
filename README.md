# GexoClip

A Windows clipboard history manager: it keeps what you copy, text and copied file paths, and puts any of it back on the clipboard in one keystroke. It runs in the tray, opens from a global hotkey, and searches tens of thousands of entries instantly.

**Status: planning.** No application code yet. The detailed plan is in [PLAN.md](PLAN.md).

## Planned shape

- **Capture**: `AddClipboardFormatListener` and `WM_CLIPBOARDUPDATE`, no polling. The clipboard sequence number stops one copy being processed twice.
- **Formats**: plain text, copied file paths (`CF_HDROP`), the HTML and URL formats. Images only if he asks for them.
- **Storage**: local SQLite with an FTS5 index, so search stays fast at 50,000 entries.
- **Summon**: a global hotkey through `RegisterHotKey`, plus a tray icon. Starts with Windows, no administrator rights.
- **Paste back**: writing an item back to the clipboard. Auto-pasting into the app you came from needs `SendInput` and touches other applications, so it is a decision, not a default.
- **Core**: C++17 behind a C ABI, so the shell can be Flutter or C#/WPF. The shell is the one open stack decision.
- **Platforms**: Windows 10 and 11, x64.

## Keeping passwords out of the history

Password managers flag the copies they put on the clipboard so history tools skip them. GexoClip checks those flags before it reads any content, and records nothing from a flagged copy: no row, no hash, no log line. It also has a per-application ignore list, with remote-desktop and virtual-machine consoles on it by default, and a pause switch.

A clipboard manager that ignored those flags would put every password you copy into a plain SQLite file under your user profile, readable by anything running as you, and returned by a search for the site name. Section 3 of the plan treats this as a requirement rather than a feature, and section 8 records what the database still exposes even with the flags honoured.

## Decisions still open

1. Flutter or native Windows (C#/WPF) for the shell.
2. Text and file paths only, or images too.
3. Unlimited retention or a cap.
4. Whether `Ctrl+Shift+V` is an acceptable hotkey. Registering it globally takes paste-as-plain-text away from browsers and editors.
5. Copy-only, or auto-paste into the previous app.

## Repository layout

```
core/    native core: capture, storage, search, paste back
ui/      the shell, added once the stack decision is made
docs/    notes and measured numbers
```

## Building and testing

```
cmake -S core -B build -DCMAKE_BUILD_TYPE=Release
cmake --build build -j
./build/gxclip_tests          # portable: parsing, the exclusion policy, hashing, caps
```

On Windows use `-A x64` and run `build\Release\gxclip_tests.exe`. The console
harness needs a real desktop:

```
gxclip_probe.exe selftest                      # write, read back, report
gxclip_probe.exe capture-once                  # print what is on the clipboard now
gxclip_probe.exe watch --seconds 20            # print each copy as it happens
gxclip_probe.exe watch --ignore keepass.exe    # with a program ignored
```

CI builds and runs the portable tests on Linux and Windows, and runs the
clipboard harness on Windows, skipping it when the runner has no desktop.

## Milestones

M0 (plan and repository) and M1 (capture core) are done. See
[docs/m1-capture.md](docs/m1-capture.md) for what M1 covers and what it measured.
