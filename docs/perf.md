# Measured numbers

Every figure here comes from a CI run, not from an estimate. The store suite
builds the corpus, measures, and prints the lines; the run that produced them is
named with each table.

## M2: the palette's data path at 100,000 text entries and 5,000 images

Corpus: 100,000 text rows (about 200 characters each) and 5,000 image rows, each
with an 8 KB picture file and a 2 KB thumbnail. Store size: database 90 MB,
images folder 40 MB.

| What | Ubuntu runner | Windows runner | Budget in the plan |
| --- | --- | --- | --- |
| Palette first page (50 rows with thumbnails) | 0.2 ms median, 0.2 ms worst | 0.2 ms median, 0.3 ms worst | under 100 ms to first paint |
| Search, a term matching thousands of rows, p95 | 3.3 ms | 5.2 ms | under 30 ms |
| Search, two-character fallback | 3.2 ms | 5.1 ms | not budgeted, must stay usable |
| Corpus build (one transaction, one index rebuild) | 5.1 s | 34.2 s | not budgeted |

Run: [48875181357](https://github.com/abodo-git/GexoClipboard/actions/runs/48875181357),
commit `8131dd7`, Ubuntu and Windows runners, both green.

Re-measured on the renamed tree, commit `3968953`
([run 48895795328](https://github.com/abodo-git/GexoClipboard/actions/runs/48895795328)):
first page 0.2 ms on Ubuntu and 0.4 ms on Windows, search p95 4.7 ms and 7.4 ms.
The spread between runs is the runner, not the query: the same code measured
3.3 and 5.2 ms an hour earlier on the same two images.

### The number that changed the design

The first measurement of the same corpus gave **search p95 124.9 ms** ([run
48874897430](https://github.com/abodo-git/GexoClipboard/actions/runs/48874897430), the commit before `8131dd7`). The cause was the query, not SQLite:
the full-text match set was ordered unbounded by `pinned DESC, created_at DESC`,
so thousands of matches were sorted for every keystroke.

The fix is in `ItemStore.Search`: the candidate set is the newest 1,000 matches
plus any pinned match, and only that set is ordered. 124.9 ms became 3.3 ms, and
an old pinned entry is still found because pinned matches are added separately.

Two things this table does not cover yet, and they are the reason the palette
target is not signed off:

- **First paint** here is the data path: query plus row materialisation with the
  thumbnails attached. WPF layout and drawing are not built yet (M4), so the real
  first-paint number does not exist.
- **Capture latency** (copy to row visible) needs the Windows clipboard layer
  (M3), so it is not measured.

## M1: the core rules

| What | Result |
| --- | --- |
| Core tests | 46 tests, 0 failures on Ubuntu and Windows |
| Store tests | 34 tests, 0 failures on Ubuntu and Windows |
| Build | `dotnet build GexoClipboard.sln -c Release`, clean on both |
