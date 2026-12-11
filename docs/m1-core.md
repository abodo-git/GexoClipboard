# M1: the core rules

11 Dec 2026. The part of the program that decides what a copy is and whether it
may be kept. No Windows dependency, so it is tested on Linux and Windows alike.

The first pass was written in C++17 behind a C ABI, because it had to serve a
Flutter shell and a C#/WPF shell at once. When he chose C# only, that boundary
stopped earning its keep: a DLL to deploy, a marshalling layer for every string
and byte array, a second toolchain in CI, and bugs that only exist across the
boundary. The logic moved to C# and the C++ tree was deleted rather than kept
beside it, because two implementations of the exclusion rules is how a password
gets into the store through the copy nobody updated.

## What is in the tree

| Path | What it is |
| --- | --- |
| `src/GexoClipboard.Core/CapturePolicy.cs` | The exclusion decision: the four flags plus the source program in, capture or the reason to skip out |
| `src/GexoClipboard.Core/IgnoreList.cs` | The per-application ignore list, with remote-desktop and virtual-machine consoles by default |
| `src/GexoClipboard.Core/DropFiles.cs` | `CF_HDROP` parsing: the `DROPFILES` header and the double-null-terminated path list, wide or narrow |
| `src/GexoClipboard.Core/HtmlFormat.cs` | `HTML Format` header parsing on bytes, fragment extraction, rebuilding a buffer for paste-back, HTML to plain text |
| `src/GexoClipboard.Core/CapturedItem.cs` | Item kinds, the size caps, preview building, the content hash, the duplicate and burst rules |

## Tests

`tests/GexoClipboard.Core.Tests`, xUnit, run on Ubuntu and Windows in CI.

The suite that matters is `CapturePolicyTests`: all 16 combinations of the four
flags must skip, each `DWORD` value is checked, and a flag must win over an
unknown source program. Around it: `DROPFILES` with one path, many, spaces,
Arabic, a narrow list, a bad offset, a missing final null; `HTML Format` round
trip, byte offsets with multi-byte content before the fragment, a Word-style
header with no fragment markers, broken offsets, tag stripping and entities;
hashing stability and kind sensitivity; the caps and the character-boundary cut.

## Measured

| What | Result |
| --- | --- |
| Core tests | 46 tests, 0 failures, on Ubuntu and on Windows (`dotnet test`, Release) |
| Store tests | 34 tests, 0 failures, on both platforms |
| Build | `dotnet build GexoClipboard.sln -c Release`, clean on both platforms |
| First green CI run | 11 Dec 2026, commit c711790 |

Numbers from later milestones live in [perf.md](perf.md).

## What M1 does not do

- No clipboard access. `GexoClipboard.Platform` starts at M3.
- No storage. `GexoClipboard.Store` is M2.
- No UI, tray or hotkey. M4.
- Images have their rules here (hash of the PNG, caps, dedupe) but nothing
  decodes or writes one yet.
