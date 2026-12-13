# M5: the safety audit, and what it found

The audit is one command, so it can be run again on any tree and on his machine:

```
gxcbprobe security --store <folder>
```

It drives a real clipboard and a real store, prints one line per case, and exits 1 if any case
failed. Nothing in it is a mock of the thing being tested: the exclusion flags are set on a
real clipboard by a program the way a password manager sets them, the ignore list is matched
against the real clipboard owner, and the clear-history case searches the files the product
wrote for the text it was told to forget.

**Tree:** commit `766a6de`, CI run [48918478312](https://github.com/abodo-git/GexoClipboard/actions/runs/48918478312),
Windows job on `windows-2025-vs2026`.

## The results

```
text_exclude_from_monitor: PASS skipped=True rows_unchanged=True no_new_image_files=True decision=SkipExcludeFlag
text_can_include_zero:     PASS skipped=True rows_unchanged=True no_new_image_files=True decision=SkipHistoryFlag
text_can_upload_zero:      PASS skipped=True rows_unchanged=True no_new_image_files=True decision=SkipCloudFlag
text_viewer_ignore:        PASS skipped=True rows_unchanged=True no_new_image_files=True decision=SkipViewerIgnore
text_all_four:             PASS skipped=True rows_unchanged=True no_new_image_files=True decision=SkipExcludeFlag
image_all_four:            PASS skipped=True rows_unchanged=True no_new_image_files=True decision=SkipExcludeFlag
clipboard_owner_exe=gxcbprobe.exe ignore_entry=gxcbprobe.exe
ignore_text:               PASS skipped=True rows_unchanged=True no_new_image_files=True decision=SkipIgnoreList
ignore_files:              PASS skipped=True rows_unchanged=True no_new_image_files=True decision=SkipIgnoreList
ignore_html:               PASS skipped=True rows_unchanged=True no_new_image_files=True decision=SkipIgnoreList
ignore_image:              PASS skipped=True rows_unchanged=True no_new_image_files=True decision=SkipIgnoreList
pause:                     PASS captured_while_running=True captured_while_paused=False captured_after_resume=True
clear_history:             PASS rows_before=304 cleared=304 rows_after=0 image_files_before=1 image_files_after=0 db_before=1220608 db_after=106496 secret_in_database=False temp_files_left=0
delete_one_image:          PASS both_files_before=True row_deleted=True deleted_file_gone=True other_file_kept=True
no_secret_on_disk:         PASS no file under the store root holds the secret text
failures=0
```

Thirteen cases, no failures. The six flag cases and the four ignore-list cases each assert the
row count did not move and no image file appeared, not just that the decision was a skip.

## Two defects the audit found, both fixed

**1. Clear history left the cleared text on disk.** The vacuum path ran
`PRAGMA incremental_vacuum`, which frees pages inside the database. It does not rewrite the
file, and it does not touch the write-ahead log, so the secret survived in `history.db-wal`
after "clear history" reported success. That is the exact failure the plan's section 3 exists
to prevent, in the one place where the product itself deletes data. The vacuum now checkpoints
and truncates the log, runs a full `VACUUM`, and truncates again; the case then reads
1,220,608 bytes down to 106,496 with no trace of the secret in either file.

**2. A copy with no owner window could never be caught by the ignore list.** The ignore list
matches on the process that owns the clipboard. A program that opens the clipboard without a
window leaves no owner, so there is nothing to match, and the copy is captured even if the
program is on the list. The audit's writer had exactly that shape and all four ignore cases
failed until it was given a hidden owner window. For the product this is a limitation, not a
bug to fix: the plan already says a program that copies and exits leaves the source unknown.
It is now measured rather than assumed, and the audit prints the owner it saw on every run so
a silent regression cannot pass as a pass.

## The two ways this program can delete history, and what each asks first

1. **Settings, Clear history.** It builds a preview first and shows it in the same dialog that
   asks: how many entries, how much space, how much of it is images, and the oldest and newest
   entry that will go. Nothing is deleted until he answers Yes, and pinned entries are kept.
2. **`gxcbprobe security`**, the audit. It ends by clearing the store it was given, which is
   right for a throwaway store and catastrophic for his. It now refuses to run against a store
   that already holds entries unless `--allow-wipe` is passed, and says where to point it
   instead.

There is no other path that removes rows: no reset command, no maintenance step, no scheduled
cleanup. Automatic deletion of rows only happens if he switches a cleanup rule on himself, and
that path uses the same preview-then-ask dialog.

One thing does delete files without asking, and it is worth naming because it looks like a wipe
if it ever goes wrong: at startup the app removes image files in the images folder that no row
points at, the leftovers a crash can leave behind. It deletes files, never rows, and only files
whose picture has no entry.

It has one guard, and the guard is the point. Crash leftovers appear next to a populated store.
An **empty** store with pictures on disk is what a lost or unreadable database looks like, and in
that state every picture has no row pointing at it, so an unguarded sweep would delete the only
surviving copy of the thing the user cares about. So when the store comes up with no entries and
the images folder is not empty, the sweep does nothing, the settings window says so in a line of
its own, and the diagnostics report records `orphan_sweep=skipped_empty_database_with_images`.
Two tests hold that in place: leftovers beside a real store are removed, and an empty database
with pictures on disk is left alone.

Which is why a backup is the database and the images folder together, never one of them.

## What this does not prove, and who has to prove it

- **KeePass's and 1Password's real writes.** The audit writes the flags the way those programs
  are documented to write them. Whether his KeePass, with his settings, actually sets them is a
  fact about his machine, and it is checked with a throwaway entry in a throwaway store:

  1. In each password manager, create a new entry whose password is exactly
     `TEST-not-a-real-password-1234`. Nothing else, no real account.
  2. Copy that fake password.
  3. Look at what the store took, without touching the store he uses. Either run the trial
     against a disposable store:
     `gxcbprobe list --store %TEMP%\gexo-trial --count 5`, or, if the app is already running on
     his own store, look at the newest rows in the palette and delete just the fake one there
     (select it, Delete, confirm).
  4. Delete the fake entry in the password manager.

  **A trial must never clear his own history.** Clearing is how a test cleans up after itself in
  an empty profile; on his machine it is months of his own entries. If a trial leaves the fake
  row behind, delete that row and nothing else.

  Why the fake entry at all: this test exists because the flag is unverified, and an unverified
  flag means an unflagged copy is captured. Copying a real password to find that out would put
  that password in `history.db` as the price of the test. Never copy a real credential for it,
  and never send a history dump or a sample of what was copied: the answer is the newest row's
  first characters, and the fake entry makes even that harmless.

## What this does not prove, and who has to prove it

- **KeePass's and 1Password's real writes.** The audit writes the flags the way those programs
  are documented to write them. Whether his KeePass, with his settings, actually sets them is
  a fact about his machine, and it is checked with a throwaway entry, never a real credential:

  1. In each password manager, create a new entry whose password is exactly
     `TEST-not-a-real-password-1234`. Nothing else, no real account.
  2. Copy that fake password.
  3. Run `gxcbprobe list --count 1`. If the newest row is the fake string, the flag did not
     work on his machine, and the fake string is what landed in the store.
  4. Delete the fake entry in the password manager, then clear history in GexoClipboard.

  Why it matters: this test exists because the flag is unverified, and an unverified flag means
  an unflagged copy is captured. Copying a real password to find that out would put that
  password in `history.db` as the price of the test. Never copy a real credential for it, and
  never send a history dump or a sample of what was copied: the answer is the newest row's
  first characters, and the fake entry makes even that harmless.
- **Windows 10 and 11 both.** This runner is Server 2025. The clipboard behaviour tested here
  is the same API on all three, but the plan asks for both consumer versions and only his
  machines can say.
- **No secrets in a crash dump.** The product writes no log at all: there is no logger, no
  `Console`, no `Debug.Write`, no `EventLog` call anywhere in Core, Store or Platform, and the
  only console use in the app is the measurement harness attaching to a parent console. A
  crash dump is written by Windows, not by this program, and whether it holds clipboard text is
  a question for a dump taken on his machine.
- **The RDP and VM console ignore entries** are on by default but no remote session exists on
  the runner to test them.
