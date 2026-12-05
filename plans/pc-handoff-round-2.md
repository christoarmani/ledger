# PC handoff, round 2 (2026-12-04)

For the session on the Windows PC. Steps come from `Ledger-review-plan-2026-12-04.md` (R2-W1 to R2-W11). Line numbers
are from branch `claude/nice-raman-45ef26` and may have moved. One commit per step.

## 0. First: the core changed

```
git pull
dotnet build windows/Ledger.slnx     # gen-bindings.ps1 rebuilds the core and regenerates the bindings
dotnet test windows/Ledger.Tests
```

What changed underneath the Windows app:

- **Removed exports** (R2-40): `CheckConsistency`, `ClearedBalance`, `PayeesAlike`. Nothing in the Windows app called them;
  `Ledger.Tests/PayeeMatchTests.cs` already lost its `PayeesAlike` test. If the build fails on one, remove the caller.
- **Amount text** (R2-1): `12,50`, `1,2,3` and `(-5)` are now refused instead of read wrongly. Fields that parse amounts show
  their usual "not an amount" message.
- **Split transfers** (R2-2): swapping two split lines' amounts asks the reconciled question when a transfer side is reconciled.
- **Merge payee** (R2-4): the kept payee takes the newer Last used, amount and category.
- **CSV export** (R2-10): the core refuses From after To with "The From date is after the To date.", the same words as the
  Windows dialog's own check (`MainWindow.xaml.cs:374`). That check can stay (it answers before the save dialog) or go.
- **Speed** (R2-20, R2-21): Delete Unused Payees and Mark All are much faster on big files. Nothing to change.
- **Rust pinned** (R2-32): `rust-toolchain.toml` asks for 1.100.1 with the `x86_64-pc-windows-msvc` target; rustup fetches it
  on the first build.
- **Release** (R2-31): `windows-release.yml` now builds read-only and publishes from a separate job; `gen-bindings.ps1`
  installs the generator with `--locked`. Check with a manual "Windows release" run (dry run) after the push.

## 1. Steps

| # | Where | Fix | Check on the PC |
|---|---|---|---|
| R2-W1 | `windows/Ledger/Dialogs.cs:95` | In `Closed`, `_bars.Keys.First()` throws when the last window closes. Use `FirstOrDefault()` and only set `_resize` when a bar is left. | First read `%LOCALAPPDATA%\Ledger\errors.log` for "Sequence contains no elements". Then close the app, reopen: the window comes back where it was, and the log gets no new line. |
| R2-W2 | `MainWindow.xaml.cs:244` (NewFile), `:322` (OpenFile), `:290` (Import); `Dialogs.cs:15` | Return at the top of each handler when `Dialog.IsOpen` (as `Undo_Click` already does). | Open a dialog in Manage, then use File > New / Open / Import in the main window: nothing happens; close the dialog and they work. Later dialogs aren't silently cancelled. |
| R2-W3 | `MainWindow.xaml.cs:829-835` | Call `BringToFront()` (line 178) before `Dialogs.Confirm` in `Undo_Click`. | Type half an entry, focus Manage, press Ctrl+Z: the main window comes forward with the question. |
| R2-W4 | `MainWindow.xaml.cs:81-94`, `:699` | The minute tick's `Refresh()` rebuilds the page with focus; pass the "no focus" form (as `reloadView: false` does) and don't activate the window. | With Manage in front and the cursor in a Manage field, wait past a minute boundary after a change: the cursor stays and Manage stays in front. |
| R2-W5 | `windows/LedgerKit/Prefs.cs:46-51` | Write to `path + ".tmp"` then `File.Move(tmp, path, overwrite: true)`; catch `IOException`/`UnauthorizedAccessException` at the callers that save while opening a file, so a failed save can't stop the open. | Make `%LOCALAPPDATA%\Ledger\prefs.json` read-only, open a file: it opens. Remove read-only, prefs save as before. |
| R2-W6 | `windows/LedgerKit/SyncedFolders.cs:17-31` | Add Google Drive (`%USERPROFILE%\Google Drive`, `My Drive`, and the `G:\My Drive` stream drive) and Box (`%USERPROFILE%\Box`). Wrap `DropboxPaths` reading and `Normalize` in try/catch so a bad `info.json` path is skipped. | Make a file under `%USERPROFILE%\Box\`: New shows the synced-folder warning. Put a path with `<` in Dropbox's `info.json`: New and Open still work. |
| R2-W7 | `windows/Ledger/ScheduleEditor.cs:201`, `ScheduledView.xaml.cs:304` | `ScheduleCatchUpCount` counts entries, so a Group with 2 lines due once looks like 2. Ask only when `count > (ulong)input.Lines.Count` (the Mac's `missedEntries` in `mac/Ledger/Format.swift`). | New Group schedule with 2 lines, due today: Save asks nothing. Due 3 months ago monthly: it asks. |
| R2-W8 | `MainWindow.xaml.cs:1018`, `windows-release.yml` | Check in Velopack's source how `GithubSource` lists releases. If it reads only the newest page, publish the feed to a fixed `win-feed` release (like the Mac's `mac-appcast`) and point the app at it. | Note what Velopack does in the commit. If changed: a dry run of the release, then an installed copy finds the next update. |
| R2-W9 | `windows/LedgerKit/ErrorLog.cs:42` | Add `\\\\[^\s]*` (UNC paths) to the regex, and drop text after "panicked at" for Rust panics. | Unit test: a message with `\\nas\share\Sam.ldg` and a panic line comes out with neither. |
| R2-W10 | several | Next check number from `NextCheckNumber` (core, `ffi.rs:115`); drop the duplicate backup pre-check; one helper each for "which row", "menu at pointer" and window placement; updates code out of `MainWindow`; fix the stale Clr comment. No visible change. | `dotnet test`, then click through New Entry (check no.), Back Up Now, row menus and a window reopen. |
| R2-W11 | `windows/Ledger.Tests` | Tests for R2-W7's question, the Google Drive/Box roots, a prefs save that fails, and account reorder. | `dotnet test` passes. |
