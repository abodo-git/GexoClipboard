# M1: the capture core

11 Dec 2026. The first slice of the native core: everything that decides what a
copy is and whether it may be kept, with the Windows clipboard behind it.

## What is in the tree

| Path | What it is |
| --- | --- |
| `core/src/common/capture_policy.*` | The exclusion decision. Takes the four flags and the source program, returns capture or the reason to skip. No clipboard access, so it is tested exhaustively |
| `core/src/common/dropfiles.*` | `CF_HDROP` parsing: the `DROPFILES` header and the double-null-terminated wide path list |
| `core/src/common/html_format.*` | `HTML Format` header parsing, fragment extraction, rebuilding a well-formed buffer, and HTML to plain text for search |
| `core/src/common/capture_model.*` | Item kinds, the size caps, preview building, the content hash, the duplicate decision |
| `core/src/common/sha256.*` | SHA-256, the content identity behind the `UNIQUE` hash column |
| `core/src/common/ignore_list.*` | The per-application ignore list, with remote-desktop and virtual-machine consoles on it by default |
| `core/src/common/utf.*` | UTF-16 and UTF-8 conversion, tolerant of broken input |
| `core/src/win/clipboard_reader.*` | Opens the clipboard with a bounded retry, reads the flags first, then the payload |
| `core/src/win/clipboard_listener.*` | The message-only window and `AddClipboardFormatListener` on its own thread |
| `core/src/win/capture_worker.*` | Quiet-period coalescing, sequence-number dedupe, own-write suppression, the burst rule |
| `core/src/win/clipboard_writer.*` | Text, HTML and file lists onto the clipboard; used by the harness now, by paste-back at M3 |
| `core/tools/gxclip_probe.cpp` | The console harness: capture once, watch, copy text or files or HTML, selftest |

## Tests

`gxclip_tests` runs on Linux and on Windows: 186 checks, 0 failures on Linux at
this commit. The suite that matters is the exclusion matrix in
`core/tests/test_capture_policy.cpp`: all 16 combinations of the four flags must
skip, each `DWORD` value is checked, and the flag must win over an unknown
source program.

The Windows-only checks are the ones that need a real clipboard:
`gxclip_probe selftest` writes text, an Arabic string and a file list, reads them
back through the same reader the product uses, and reports the result. It exits
77 when the session has no clipboard, so a headless CI runner reports a skip.

## Measured

| What | Result |
| --- | --- |
| Portable checks | 186 checks, 0 failures (Linux, g++ 11.4) |
| Build | `cmake -S core -B build && cmake --build build`, about 8 s on one core |

Nothing about clipboard latency or memory is measured yet: that needs a real
Windows session, which is M2 and M4 work on his machine.

## What M1 does not do

- No database. The probe keeps one item in memory to demonstrate the burst rule.
- No UI, no tray, no hotkey. Those are M4, behind the shell decision.
- The probe's ignore-list selftest reports rather than fails when the source
  program cannot be resolved, which happens when a program sets the clipboard
  and exits before the read.
