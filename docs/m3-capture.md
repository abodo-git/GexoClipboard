# M3: the Windows clipboard layer

12 Dec 2026. The part that touches the real clipboard: the listener, the reader that
checks the exclusion flags before it reads anything, the writer, and the console probe
that measures the numbers the plan asks for.

## What is in the tree

| Path | What it is |
| --- | --- |
| `src/GexoClipboard.Platform/ClipboardReader.cs` | Opens the clipboard with a bounded retry, reads the four flags and the owner, hands the facts to `CaptureService`, and reads the payload only if the answer is capture |
| `src/GexoClipboard.Platform/ClipboardListener.cs` | The message-only window with `AddClipboardFormatListener`, on its own thread, reporting the sequence number and a timestamp |
| `src/GexoClipboard.Platform/ClipboardCapture.cs` | The quiet period, sequence dedupe, own-write suppression, and the timing of every capture |
| `src/GexoClipboard.Platform/ClipboardWriter.cs` | Text, HTML, file lists and images onto the clipboard, returning the sequence number for own-write suppression |
| `src/GexoClipboard.Platform/DibImage.cs` | `CF_DIB` header arithmetic, DIB to PNG through WIC, the 256 px thumbnail, and PNG back to a DIB for paste-back |
| `tools/GexoClipboard.Probe` | The console harness: `selftest`, `latency`, `flags`, `list`, `paste`, `watch` |

## Measured on a real clipboard

The hosted Windows runner does have a working clipboard, so these are real numbers from
run [48898317797](https://github.com/abodo-git/GexoClipboard/actions/runs/48898317797),
commit `6a3b1d0`, on `windows-2025-vs2026`:

| What | Result |
| --- | --- |
| Copy to row, text, through the exclusion checks | median 121.5 ms, p95 135.6 ms (n=10) |
| Copy to row, excluded copy | median 120.8 ms, p95 128.2 ms (n=10) |
| Work inside the capture for a normal copy | 0.65 ms median (read, hash, insert) |
| Work inside the capture for an excluded copy | 0.09 ms median (four flag reads, nothing else) |
| Palette first page after the row exists | 0.2 ms median |

**Read those two wall-clock numbers together with the work column.** Both are floored by
the 120 ms quiet period, which runs before either path decides anything. The exclusion
check is what turns 0.65 ms of work into 0.09 ms, and the payload is never read: the
reader is not even called for the text. If the quiet period is ever shortened, the
wall-clock number moves with it; the work column is the part that shows the flag check
doing its job.

## Real clipboard, real flags

The probe's `flags` command sets each exclusion format on the actual Windows clipboard
the way a password manager does, reads it back through the production reader, and checks
the store:

```
exclude_from_monitor: skipped=True rows_unchanged=True images_folder_empty=True decision=SkipExcludeFlag
can_include_in_history_zero: skipped=True rows_unchanged=True images_folder_empty=True decision=SkipHistoryFlag
can_upload_to_cloud_zero: skipped=True rows_unchanged=True images_folder_empty=True decision=SkipCloudFlag
viewer_ignore: skipped=True rows_unchanged=True images_folder_empty=True decision=SkipViewerIgnore
all_four: skipped=True rows_unchanged=True images_folder_empty=True decision=SkipExcludeFlag
```

`selftest` also writes text with an Arabic string, watches the listener deliver it,
confirms the row, and puts it back on the clipboard (`selftest_stored=True`,
`paste_ok=True`).

## What this does not prove, and where it gets proven

- **That a specific application pastes the item.** The probe proves the round trip
  through the OS clipboard: the bytes go on, the OS holds them, our reader gets them back.
  Whether Word, Photoshop or Telegram accepts them is a different claim, and it needs his
  machine: `gxcbprobe paste <id>`, then paste in the target application.
- **That his password manager sets the flags.** KeePass sets all four by default;
  1Password and Bitwarden vary by version. On his machine: copy a password from his
  manager, then `gxcbprobe watch --seconds 10` and confirm nothing is captured.
- **Anything about DPI, focus or the palette window.** Those are M4.
- **Image capture end to end.** `DibImage` is unit-tested for header arithmetic and the
  PNG round trip, and the probe can paste a stored image, but a real screenshot copied
  from Snipping Tool has not been through it yet.

## Tests

93 tests total: 46 core, 34 store, 13 platform (the platform suite covers DIB header
arithmetic, the PNG to DIB round trip, refusal of unsupported depths and oversized
pictures, and process-name normalisation). All green on the Windows runner; the core and
store suites also run on Linux, which is why the platform projects are Windows-only.
