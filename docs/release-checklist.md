# Release checklist

The release path is `.github/workflows/release.yml`. It does three things, in order, and refuses
to publish if any of them fails: build the portable folder, smoke it from the zip a person
actually downloads, then attach the zip and its hash to a GitHub release.

## Cutting a release

1. **Version.** `src/GexoClipboard.App/GexoClipboard.App.csproj` holds `<Version>`. Bump it, and
   set the same number in `env.VERSION` and `env.ZIP` at the top of `release.yml`. The workflow
   fails if the tag, `env.VERSION` and the exe's own file version disagree, so a forgotten bump
   cannot ship.
2. **Notes.** Write `docs/release-notes-<version>.md`. That file becomes the release body, so it
   is the text a person reads before downloading. Add the same content to `CHANGELOG.md`.
3. **Dry run first.** Actions, Release, *Run workflow* on `main`. That builds and smokes without
   tagging, and publishes nothing. Read the smoke job's output: it prints the zip size, the hash,
   the exe size, the app's own measurement, and the diagnostics counters from a real copy.
4. **Tag.** Only after the dry run is green:

   ```
   git tag -a v1.0.0 -m "GexoClipboard 1.0.0"
   git push origin v1.0.0
   ```

   The tag run repeats the build and the smoke, then creates the release with
   `GexoClipboard-1.0.0-win-x64.zip` and `GexoClipboard-1.0.0-win-x64.zip.sha256` attached.
5. **Verify the asset, not the run.** Download the published zip and check it:

   ```
   curl -L -o gexo.zip https://github.com/abodo-git/GexoClipboard/releases/download/v1.0.0/GexoClipboard-1.0.0-win-x64.zip
   sha256sum gexo.zip
   ```

   The hash must equal both the `.sha256` asset and the `zip_sha256` line printed by the smoke
   job. A green run with an asset nobody downloaded is not verification.

## What the workflow proves, and what it does not

Proven, on every run, from the zip as downloaded:

- The hash beside the zip matches the zip.
- The zip extracts into an empty folder and holds the exe, the README, the release notes and the
  uninstall script.
- The shipped exe arms the hotkey, opens the palette and returns focus, by its own `--measure`,
  with `failures=0`.
- A copy made on that machine is captured by the shipped exe, stored, passes the SQLite integrity
  check, and is counted in its own diagnostics; the exe reports version 1.0.0.
- Start with Windows: on, status, off, status, all exit 0.
- The build is self-contained: single file, no `runtimeconfig.json`, and the exe size is checked
  against a floor a framework-dependent build could not reach.

Not proven here, and not claimed in the notes:

- **The 72-hour soak.** Runs on the owner's machine, `docs/soak-72h.md`. It is what sets the
  long-run handle budget.
- **The device pass.** `docs/device-pass.md`: a real password manager's exclusion flags, and a
  real Windows 10 versus Windows 11 check.
- **Paste-back from the shipped exe by a human hand.** The workflow drives the app's own
  measurement path and the probe's `selftest` covers the clipboard layer, but nobody clicked a
  palette row on a real desktop and pasted. That is part of the device pass.
- **Anything about a machine without .NET installed.** Self-containment is verified from the
  build's shape (single file, no runtimeconfig, size), not by running it on a clean Windows 10
  install.

## If a run fails after the tag

Do not delete and re-push the tag to hide it. Fix the cause on `main`, bump the version, and tag
again; a tag that was pushed is part of the record. If the release was created and an asset is
wrong, delete the release and the tag together, then redo steps 1-5 on the fixed commit.
