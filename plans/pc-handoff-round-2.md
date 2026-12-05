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

## 2. Decisions (section 4 of the plan, N1 to N24), 2026-12-05

Built on the Mac and in the core on branch `claude/r2-decisions-92195f` (on top of `claude/nice-raman-45ef26`). These are
the Windows halves. One commit per step. Pull and rebuild first: the bindings change (see "Core changes" below).

### Core changes the Windows app gets for free (check, don't build)

- **N3** `RunDueSchedules` now clears the undo history: entering scheduled entries is never offered for Undo, and Undo
  can't go back past it. Ctrl+Z after launch with nothing else done does nothing.
- **N2** Reconcile on a credit card: the core makes the interest entry a charge named "Interest Charged" (it was money in).
- **N7** `Search` now finds what the register filter finds (category, part of a Chk #, part of an amount as shown) and
  ignores accented capitals ("CAFÉ" finds "Café").
- **N10** `LedgerFile.Create` on an existing path says "Choose a name that isn’t used yet." (Windows' picker never offers an
  existing file, so this shows only by accident.)
- **N14** The core's messages use curly apostrophes (’). Nothing asserts them on Windows; `EntriesTests` checks the Windows
  app's own text, which is unchanged.
- **N23** `CoreVersion()` is now 0.4.0 (the middle number is the file version). Settings > About shows it.

### Steps

| # | Where | Change | Check on the PC |
|---|---|---|---|
| N1-W | `windows/Ledger/SplitEditor.cs:35` | For an entry that is already split, the total follows the lines: set `_total = null` when `row.KeptSplits` is not null (line 49 already reads it). Done is then allowed whatever the lines add up to, and the entry takes their total. | Open a split entry, change one line's amount, Done: the entry's amount changes. A new entry with an amount typed still needs the lines to add up. |
| N2-W | `windows/Ledger/ReconcileStart.cs:65` | On a credit card account the row says "Interest charged (optional)" instead of "Interest earned (optional)". | Reconcile a credit card with 2.50 interest: the label says charged, the entry is −2.50, the Difference is 0 when the statement agrees. |
| N5-W | `windows/Ledger/AccountView.xaml.cs:354` (`PayeeDone`) | Use the core's rule: `_file.PayeeDefaults(typed)` (now ignores capitals, accents too), then `LedgerCoreMethods.PayeeFill(match, AccountId, hasAmount, hasCategory)` with `hasAmount` = a payment or deposit typed or the boxes disabled (split), `hasCategory` = the Category box not empty. Fill the amount from `AmountCents` and the box from `CategoryId` or `TransferAccountId`. The comment about the box's own capitals can go. | Type "shell oil" for a memorized "SHELL OIL": name, amount and category fill. Type a category first, then the payee: the category stays. |
| N6-W | `windows/Ledger/MainWindow.xaml.cs:541` (`ShowNetWorth`) | `var cents = _file!.NetWorth();` (new core call). Closed accounts never count, shown or not. Update the doc comment. | View > Show Closed Accounts on, a closed account with money: Net Worth doesn't change when it is shown, or after jumping to it. |
| N9-W | `windows/Ledger/SettingsView.xaml.cs:132-139`, `MainWindow.xaml.cs:554-557` | `BackupStatus` has `Problem` (the one sentence: "Backup not set up", the error, "No backup for N days", "Not backed up yet"), `LastSuccessTimeText` ("1:05 PM") and `KeptNote` ("The last 30 backups are kept"). Show `Problem` where the app builds its own sentence (sidebar and Settings), `KeptNote` instead of "The last 30 are kept", and add the time: "Last automatic backup 12/4/2026 at 1:05 PM". | Fresh file: the sidebar and Settings both say "Backup not set up". Set a folder: Settings shows the date and time. Point the folder at an unplugged drive: both show "Backup folder not reachable". |
| N18-W | `windows/Ledger/EditRow.xaml(.cs)` (`ClrButton`, `SplitButton`), `AccountView.xaml(.cs)` (`FilterBox`, `TransferButton`, Reconcile, New Entry, `List_ContextRequested`) | Approved by Chris (2026-12-05). `KeyboardAccelerator`s, shown in each control's tooltip: in the edit row, **Ctrl+S** opens Split… and **Ctrl+K** steps Clr (Uncleared → Cleared → Uncleared; a reconciled entry asks first, as the Clr button does). In the account page: **Ctrl+N** New Entry, **Ctrl+F** puts the cursor in the filter box, **Ctrl+T** Transfer Money… (off when the button is), **Ctrl+R** Reconcile, **Ctrl+Shift+V** Void/Unvoid the selected row, and the **Delete** key on a selected row runs the row menu's Delete (with the same question or undo notice as the menu). Add the keys to the row menu's items too (`KeyboardAcceleratorTextOverride`). | Each key once with an entry open and once with a row selected. Delete while typing in a field deletes text, not the entry. Ctrl+Z still undoes. |

Not for Windows: N4 (Mac ⌘Z), N8 (left as platform differences), N10's panel (Mac only), N11 to N16 (Mac looks), N17, N19 to N24.

## 3. Done on the PC (2026-12-05, branch `win/round2-and-dashboard`)

Every step above, one commit each. Notes:

- **R2-W5**: `Prefs.Save` itself skips a failed save and returns false, so no caller can be stopped by it.
- **R2-W8**: Velopack 1.2.161's `GithubSource` reads `releases?per_page=10&page=1` only. The release job now also fills a
  fixed `win-feed` release, and the app reads it with `SimpleWebSource`. Check with the first tag after merging: the
  `win-feed` release has the package and `releases.win.json`. Copies already installed find that release the old way.
- **R2-W10**: helpers in `windows/Ledger/Shared.cs` (`RowMenus`, `WindowPlacer`, `Updater`, and `Keys` for N18).
- **N18-W**: Ctrl+N goes to the register's new row (there is no New Entry button on Windows).
- **Dashboard** (`windows/Ledger/DashboardView.cs`, rules in `windows/LedgerKit/Dashboard.cs`): the Windows artboards of
  the "Ledger Dashboard Home" design, with the Mac's cards, periods and file keys (`dashboard.accounts.<card>`). The
  empty states' "Import transactions" button says "Import from Quicken…", since on Windows it makes a new file.
