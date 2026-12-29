# Ledger — Product Spec

A private Quicken replacement for Chris (macOS) and a second user (Windows, later Linux).
Not publicly released. Agreed in a grilling session on 2026-11-27. Revised 2026-11-30 after a gap review.

## Architecture

- **One Rust core** (`core/`) holds every money rule, the file format, QIF import and backups.
- **Three native apps** draw screens only and call the core:
  - macOS: SwiftUI (`mac/`) — via UniFFI Swift bindings
  - Windows: WinUI 3, C# (`windows/`) — via UniFFI C# bindings
  - Linux (later; no `linux/` folder yet): GTK4 + libadwaita, Rust — calls the core directly
- **Data file:** one SQLite file per person on their own machine (for example `Chris.ldg`). Same format on all platforms.
  - Default location: a `Ledger` folder in the user's home folder (not Documents, which is often synced by OneDrive or iCloud). If the chosen folder is inside OneDrive, iCloud Drive or Dropbox, warn that syncing can damage the file.
  - A file can be open only once. A second open (second window, second copy of the app) gets "This file is already open".
  - First run shows three choices: **Import from Quicken**, **Create new file**, **Open existing file**. After that the app reopens the last file.
- **Offline.** No bank connection, no accounts, no login. Only network use: update check on launch (GitHub Releases).
- USD only, US date format (M/D/YYYY by default; see Date format), no file password.
- Money is stored as integer cents. Never floats.

## Build order (milestones)

1. Core + QIF import (verified against real Quicken exports — both users')
2. Windows app (the second user moves off Quicken)
3. Mac app
4. Linux app
5. Since built: the Dashboard (six summary cards, below) and card statement import from CSV (below). The itemized reports once listed
   here (Account Balances; Year-end Itemized Categories; Itemized Payees filtered to Chk # = TXFR in checking) and PDF statements are not scheduled.

## MVP features

### Conversion
- Quicken → File → Export → QIF (all accounts, categories, memorized payees, all history) → Ledger import.
- Reminders/scheduled items are not in QIF; re-entered by hand.
- Verification screen: each account's imported balance next to a box to type Quicken's balance; Continue works only when all match to the cent. Shows payee and category counts too. Step 2 of 2 asks which accounts are closed (one line each, balance on the right), with Back to step 1. Mac shows both steps in their own window, Windows in one dialog (Chris, 2026-12-04).
- Account types Ledger doesn't support (Quicken asset and liability accounts) are not imported. A transfer to one keeps its `[Account Name]` label and points at a closed placeholder account, the same as a transfer to an account missing from the export. The import report lists them.
- **Switching over:** the file made by the import is the real file from the first day of the side-by-side period. The user enters everything in both apps; at the switch the balances are compared and Quicken is retired. There is no second import. If one is ever needed, schedules and settings are re-entered by hand.

### Accounts
- Types: Checking, Savings, Credit Card, Cash.
- Left sidebar grouped by account type: Spending (checking and cash) / Savings / Credit; right-click → Edit Account… changes its name and type, and Move Accounts… (also in the File menu) changes several at once as one undo step (Chris, 2026-12-02, 2026-12-04); drag to reorder; Tab and Shift-Tab move down and up the list, as the arrow keys do (Chris, 2026-12-05); shows the ending balance (includes post-dated entries) and last reconcile date; closed accounts hideable. Under the accounts, the sidebar shows Net Worth: the ending balances of the accounts listed, added up (credit cards count against it; closed accounts never count, shown or not) (Chris, 2026-12-04, 2026-12-05). Scheduled, Payees and Categories are in a separate Manage window with a fixed list on the left, opened from the Manage menu, and on Windows Settings > Payees also opens Manage > Payees; it closes with the file (Chris, 2026-12-04).

### Register (two-line)
- Line 1: Date · Chk # · Payee · Payment · Clr · Deposit · Balance
- Line 2: Category (or "--Split--") · Memo
- Clr: clicking it opens Uncleared / Cleared / Reconciled with a check on the current one (no confirmation for Reconciled; leaving Reconciled asks first). Mac shows a gray c in a circle for Cleared and a dimmed green check circle for Reconciled; deposits are green (dimmed on reconciled rows). View > Show Deposits in Green (also Settings > Display) turns both green to the row's own color (Chris, 2026-12-04). Windows: Settings > Display has Show deposits in green and Clr column (Letters c and R, or Icons: a gray outlined check for Cleared, a check circle for Reconciled, green with green deposits); both default on, like the Mac (Chris, 2026-12-04).
- Chk # is free text (number, TXFR, EFT, DEP, …); suggests next check number. Only Spending accounts (checking and cash) show Chk #, in the register and in Reconcile; savings and credit registers leave it out, and a number already on one of their entries is kept (Chris, 2026-12-04).
- Void keeps the entry at $0.00 marked VOID.
- Keyboard: Tab / Shift-Tab through Date → Chk # → Payee → Payment → Deposit → Category → Memo. Picking a payee fills memorized amount + category and jumps to the amount it filled (Payment or Deposit), selected so typing replaces it, as the date is (Chris, 2026-12-05). Enter saves the row and opens a new blank one. Esc cancels. Opening another entry, filtering the register, going to another account or page, or closing the window closes the one being edited. All of these ask Save / Don't Save / Cancel first if something was changed (Chris, 2026-12-02). On Windows so do New, Open, Import, Restore, Transfer Money, Reconcile, voiding or deleting another entry, and changing the text size. Cancel leaves everything as it was. Undo asks its own question (see Messages). When the date changes overnight nothing is asked: the register is read again once the entry is done. A new row's date is the date of the last new entry saved (in any account), so a batch of older entries keeps its date; after a restart it starts at today (Chris, 2026-12-02). Only a back-dated or future date sticks: after an entry dated today, new rows follow the calendar, so they start on tomorrow's date after midnight (Chris, 2026-12-04). A payee that was last used for a transfer fills its account ([Savings]) like a category. In date field: + / − one day, T = today. An entry has one amount: typing in Payment empties Deposit and the other way round (Chris, 2026-12-05). In every text box Home and End move the cursor to the start and end (Shift selects), as on Windows; macOS on its own only scrolls (Chris, 2026-12-05).
- Account menu (Mac; N18, Chris 2026-12-05): New Entry ⌘N, Transfer Money… ⌘T, Reconcile… ⌘R, Mark Cleared / Mark Uncleared ⌘K, Void / Unvoid ⇧⌘V and Delete Entry ⌘⌫ (asks first; not while typing), acting on the selected entry, which stays selected after the change. The Delete key deletes the selected payee, category or schedule after the same question as their menus. In Reconcile, Space ticks or unticks the selected entries. VoiceOver reads register amounts as "Payment 12.50", "Deposit 2,500.00" and "Balance 1,527.50". Windows (hand-off N18-W): Ctrl+S Split…, Ctrl+K Clr, Ctrl+N, Ctrl+F, Ctrl+T, Ctrl+R, Ctrl+Shift+V, Delete key.
- Row edits save on Enter (or a Save button on the row). Everything else saves immediately. Edit → Undo reverses the last change. On the Mac it says what it would undo ("Undo Delete Payee") and is greyed when there is nothing; while typing in a field it is plain "Undo" and undoes only the typing, stopping at the field (Chris, 2026-12-05). The Mac has no bar (Chris, 2026-12-04).
- **Reconciled entries are guarded.** Changing the amount, date or account of an R entry, or deleting or voiding it, asks first: "This entry is reconciled. Changing it will change your reconciled balance." Payee, category and memo edits don't ask, unless the category change takes a transfer away from an account where its other side is reconciled (that entry would be deleted).

### Split editor
- Opens when the Category field is set to split. One line per split: Category · Memo · Amount. A line can be a transfer (`[Account Name]`).
- Shows the transaction total and a Remaining amount. Done is allowed only when Remaining is 0.00. For an entry that is already split, the total follows the lines, so changing a line changes the entry's amount (Chris, 2026-12-05). Cancel leaves the transaction as it was.

### Transfers
- Category written as `[Account Name]`. Creates a linked entry in the other account; edits/deletes stay in sync.
- Splits may contain transfer lines.
- Transfer Money dialog: from, to, amount, date, memo. From starts as the account on screen and can be changed, so money can be moved in too (Chris, 2026-12-05); Transfer is off while From and To are the same. Date starts as a new register entry's does (the last new entry or transfer saved, else today), with the same + / − / T keys; From and To start as the last transfer's until Ledger quits (Chris, 2026-12-05). The entry's payee is the account paid ("Capital One" over [Capital One]), as in Quicken (Chris, 2026-12-05). To starts as the account last used from that From account (`transfer.to.<from id>` in the file's settings) (Chris, 2026-12-02).

### Reconcile (prominent, top-level)
1. Details: ending statement date, prior balance, ending balance; optional interest earned and service charge, each a row of category, date and amount (amount on the right, Chris 2026-12-05), interest first, each dated the statement date unless changed, with the category used last time (this account's, else any account's) (Chris, 2026-12-02). On a credit card it is "Interest charged" and is a charge, not money in (Chris, 2026-12-05).
2. Two columns (Payments and Checks / Deposits) with tick boxes, Mark All, Finish Later, Cleared Balance, Statement Ending Balance, Difference. Under each column: how many are ticked of how many ("3 of 12 cleared") and the ticked total. Entries dated after the statement date are left out unless already ticked. Tab and Shift-Tab go from one list to the other, selecting its first entry if none is, so Space can tick it (Chris, 2026-12-05).
3. On Done with a non-zero difference, offer an adjustment entry.
- The statement date starts at one month after the account's last one, on its statement day: a 30th stays the 30th after February, and a month-end stays a month-end (Chris, 2026-12-04). Before the first reconcile it starts at the latest month-end for checking and savings, and today for cash and credit cards (Chris, 2026-12-02).
- Steps 2 and 3 are in a window of their own, one per account, so the register stays open behind it to look things up; closing it is Finish Later, and Reconcile on that account opens it again. Opening another file closes it. Show in Register and Edit… bring the main window forward at the entry, and the reconcile stays open (Chris, 2026-12-06).
- Statement Details… on the ticking page reopens step 1 to correct it; ticks are kept (Chris, 2026-12-02).
- A prior balance that differs from Ledger's reconciled total (an old reconciled entry changed) is asked about on Continue or Save: Add Adjustment adds a reconciled "Opening Balance Adjustment" for the gap, dated the last reconcile, so the Difference covers only this statement; Continue Without leaves it to Done's adjustment, as in Quicken (Chris, 2026-12-04).
- Update Balance: quick adjustment entry, no ticking.
- Credit cards reconcile the same way against the statement balance. Their balances (prior, ending, cleared, difference, Update Balance) are typed and shown as what is owed, without a minus. After Done, if the statement shows money owed, Pay <card> asks which account paid it, when, and how much (the statement balance to start; From is the account last used to pay that card, `transfer.payFrom.<card id>`, else the first checking or cash account); Record Payment finishes the reconcile and adds the payment as a transfer; Cancel leaves the reconcile unfinished, as Finish Later does: the entries stay cleared, not reconciled, until Done and Record Payment (Chris, 2026-12-05, 2026-12-06).

### Scheduled transactions (no reminders)
- Types: Bill, Income, Group (several lines entered together, e.g. 13 monthly transfers on the 4th).
- Entered automatically on the due date. If the app wasn't open, missed ones are entered on next launch. If the app stays open overnight, they are entered when the date changes. Saving a schedule that would enter more than one missed entry at once (resuming a paused one, or a next due date long ago) asks first: **Resume From Today** (the default: skip them, next due becomes the first date from today on the schedule's day) or **Enter All N**, or Cancel. Catch-up at launch doesn't ask (Chris, 2026-12-04), except beyond a year (below). Entering them isn't offered for Undo, and Undo can't go back past it: undone entries would only be entered again at the next launch (Chris, 2026-12-05). At launch or when the date changes, a catch-up that goes back more than a year asks first, since the computer's date may be wrong: **Enter 1,200 scheduled entries?** with Not Now (the default; it asks again next time) and Enter Them (Chris, 2026-12-22).
- No Enter-early / Skip — edit or delete the created entry instead.
- Saving a schedule whose payee was changed, when the old name is still a payee, asks **Rename “Comcst” to “Comcast” everywhere?** (Merge … into … when the new name is another payee): **Rename Everywhere** does what Payees > Merge/Rename does, so entries already made and the payee list follow; **Only This Schedule** (Esc) leaves them. Lines are matched by position, so nothing is asked when lines were added or removed. Entries already made are history: a schedule never changes their amount or date (Chris, 2026-12-06).
- Frequencies: weekly, every 2 weeks, monthly, quarterly, yearly.
- The schedule dialog: Name, Type, Frequency, Next due, Active, and for each line Account, Pay To/Receive From, Category (with the drop-down arrow) and Amount. Type says whether the amount is a payment or a deposit, so it is typed without a sign; a Group line uses a minus for a payment.
- Two tabs: **This Month** (what was entered: Status (Paid or Received), Pay To/Receive From, Account, Type, Method, Date, Payment and Deposit; Payments/Deposits totals, month arrows; the month between them opens a picker with a year's twelve months) and **All** (Name, Pay To/Receive From (a Group with several payees shows how many), Type, Frequency, Next Due, Payment and Deposit; a Group's total goes in one of the two). Dates are right-aligned. The page opens on All. On both, double-click edits the schedule and right-click has Go to Transaction; on All that is the entry it made last (a Group lists its entries) (Chris, 2026-12-02).
- All lists active schedules by next due. Paused ones go in a collapsible **Paused** section at the bottom (a header row with a pause symbol and the count, open by default, open/closed remembered), in secondary text. No Status or Method column: Method only restated Type. Right-click on All: Edit, Go to Transaction, Pause (Resume on a paused one), divider, Delete. Resume asks about missed entries as the dialog does (Chris, 2026-12-04).
- Empty states (the system's empty-state view in place of the table: no column headers or empty rows): no schedules at all → **No Schedules**, "Set up a bill, paycheck or transfer that repeats, and it will be listed here with its next due date.", button **New Schedule…** (same as the toolbar +), and the This Month / All control is hidden. This Month with nothing entered → **Nothing Entered This Month** (another month: **Nothing Entered in January 2027**), "Schedules due later are under All.", button **Show All**; the month arrows stay above it (Chris, 2026-12-04).

### Memorized payees
- Every new payee memorized automatically; last amount updated on each use.
- Autofill matches the payee ignoring capitals (accents too), fills only an entry with no amount yet, and never replaces a category already typed; the rule is in the core for both apps (Chris, 2026-12-05).
- The memorized list is only for autofill. Every transaction keeps its own payee name, so deleting or auto-deleting a memorized payee never changes existing transactions.
- Unsplit payee: remembers amount + category. Split payee: remembers the total amount only (no category, no split).
- Columns: Name, Category, Last Used, Last Amount (Chris, 2026-12-04).
- Empty states: no payees at all → **No Payees**, "Payees are added as you enter transactions.", no button, filter box hidden (Possible Merges stays); a filter that matches nothing → the system's "No Results for …" search view (Chris, 2026-12-04).
- Filter, Edit, Delete, Merge/Rename. Last Used is right-aligned. Double-click edits; right-click → Edit, Merge/Rename or Delete. Merge/Rename has one box that searches the other payees: one of their names (in any capitals) merges into that payee, any other name renames, and the note and button say which. Possible Merges lists payees that look alike (capitals, punctuation, store numbers, one typing slip, extra words); picking a pair opens Merge/Rename filled in and never merges by itself. In Edit, Category has a drop-down arrow (see Categories) (Chris, 2026-12-02).
- Delete Unused Payees… (Settings > Payees): asks which period, 12 / 18 / 24 months, and deletes the payees with no entries in that time, once. Nothing deletes payees in the background. Register entries keep their payee; Undo brings them back (Chris, 2026-12-04).
- No Renaming Rules.

### Categories
- Nested parent:child up to 3 levels. Fields: Name, Type (Income / Expense; transfers shown as `[Account]`), Description, Hidden.
- Category and payee boxes complete while typing, like Quicken: the first name that starts with the text is filled in with the added part selected, and leaving the box in any way (Tab, Enter, the mouse) takes it. Backspace, Delete or Esc goes back to what was typed. The list below also has names that only contain the text; those are taken only when picked, so a new payee "Target" never becomes "Super Target". Leaving a category box, or Enter in it, also takes a subcategory or account that starts with the text (gro → Food:Groceries, sav → [Savings]), except after Esc. Merge/Rename only lists, so a rename can't turn into a merge (Chris, 2026-12-02).
- A category box can be typed in, or its arrow lists everything that is not hidden or closed: in the register, the Reconcile details (no transfers there), Edit payee and the schedule dialog. (Chris, 2026-12-02).
- All-categories list with a filter box and type filter. No Group or Tax Line Item. Columns: Name, Type, Description (no Hide column). Double-click edits; right-click → Edit, Hide (Unhide on a hidden one), divider, Delete (Chris, 2026-12-04).
- A category with subcategories has an arrow that opens and folds them; the outline starts folded, and which are open isn't remembered. Windows: Right and Left on the row do the same (2026-12-29).
- Hidden categories leave the outline and go in a collapsible **Hidden** section at the bottom: a header row with the eye-slash symbol and the count, open by default, open/closed remembered. Hidden rows show the eye-slash symbol, secondary text and their full path (Auto:Old Lease). The type filter and the filter box apply to it too; it's left out when empty. A shown category whose parent is hidden moves to the top level with its full path (Chris, 2026-12-04).
- Edit Category / New Category: Name, (New only: Subcategory of), Type, Description, then a group with a **Hidden** switch and the footer "Left out of category boxes. Entries that use it keep it." (Chris, 2026-12-04).
- Empty states: no categories → **No Categories**, "Categories group your entries so reports can total them.", button **New Category…**, type filter and filter box hidden; Income or Expense tab with none → **No Income Categories** / **No Expense Categories** with **New Category…**; a filter that matches nothing → "No Results for …". If only hidden ones match, the table shows with just the Hidden section (Chris, 2026-12-04).

### Search
- A register filter that matches nothing says "No Results for …", as Payees and Categories do (Windows: under the blank new entry, which stays).
- In-register filter, plus search across all accounts with jump to transaction. Both find the same things: payee, memo, Chk #, category and amount, any part of them, ignoring capitals, accented ones too ("CAFÉ" finds "Café") (Chris, 2026-12-05). The box says Filter Register, or Search All Accounts when searching every account; on Payees and Categories it says Filter Payees / Filter Categories (sentence case on Windows) (Chris, 2026-12-04).

### Backup
- Back Up Now: save dialog. Saving over the open file is refused. Suggested name: `Backup 2026-11-27.ldg`, which the automatic clean-up never deletes.
- Daily automatic: on first launch each day, copy to a chosen folder (e.g. NAS), keep last 30. Name: `Sam 2026-11-27.ldg` for `Sam.ldg`. If the app stays open overnight, the backup also runs when the date changes. A folder that has daily backups of another ledger with the same name is refused, when it is chosen and at each daily backup (Chris, 2026-12-22).
- The bottom of the sidebar shows a warning only when backups need attention: not set up, the last try failed (with the reason, e.g. "Backup folder not reachable"), or 3 days without one. Nothing shows there while backups are working; the date and time of the last one are in the backup settings ("12/4/2026 at 3:42 PM"). Clicking the warning opens the backup settings. (Chris, 2026-12-02) The warning's sentence ("Backup not set up", the reason, "No backup for 4 days", "Not backed up yet"), the time text and "The last 30 backups are kept" come from the core, so both apps say the same in the sidebar and in Settings (Chris, 2026-12-05).
- Restore: pick a backup; current file is copied aside first so the restore can be undone. Each restore makes its own copy and never overwrites an earlier one (`Sam before-restore 2026-11-27 141530.ldg`).

### Export
- File → Export → CSV: all transactions, or one account, for a date range. One row per split line (date, account, Chk #, payee, category, memo, amount, Clr). Opens in Excel or Numbers. This covers tax time until reports exist, and means the data is never locked in.

### Text size
- View → Text Size: Small / Medium / Large. Applies to the register and lists. Remembered per computer.
- Show ending balance (Windows: in Settings): shows or hides the bar under the register. On by default; remembered per computer.
- Show reconciled dates (both apps: the View menu and Settings > Display): shows or hides the last reconcile date under each account in the sidebar. On by default; remembered per computer (Chris, 2026-12-02).

### Date format
- Date format (both apps: Settings > Display only): M/D/YYYY (the default), MM/DD/YYYY or YYYY/MM/DD. Applies everywhere the app shows a date; the CSV export stays M/D/YYYY. Remembered per computer. Changing it with a half-typed entry asks Save / Don't Save / Cancel first (Chris, 2026-12-02); on Windows, going to Settings already asks.
- Date fields take M/D/YYYY, M/D and YYYY/M/D in every format. A two-digit year goes where the chosen format has the year. M/D with no year takes the year that puts it nearest today (on 2 January, 12/30 is last week; in July, 12/31 is last December). A two-digit year is 20YY unless that is more than 10 years ahead, then 19YY (1/4/99 is 1999) (Chris, 2026-12-04). The core does this for both apps.

### Settings (Windows; Chris, 2026-12-03)
One scrolling page of rows like Windows 11 Settings, in five groups:
- **Display:** Appearance (System, Light, Dark; as on the Mac, 2026-12-29), Text size, Date format, Show ending balance under the register, Show deposits in green, Show calendar buttons (off until turned on), Show reconciled dates in the sidebar, Show closed accounts. Text size, Show deposits in green, Show reconciled dates and Show closed accounts are also in the View menu (Date format only in Settings, Chris 2026-12-04), and each shows what the other changed (Chris, 2026-12-03).
- **Payees:** the payee count, which opens Manage > Payees. Delete Unused Payees… sits under it (Chris, 2026-12-04; was Lists, with Categories too).
- **Backup:** Daily automatic backup (with its folder), Back up now, Restore from a backup. The sidebar's backup warning opens the page here.
- **This file:** name and folder with Show in Folder, Export to CSV, Import from Quicken.
- **About:** app and core versions, Check for updates, which shows its result on the row, and Check for updates automatically (on; off, launch doesn't look for one). Help → About Ledger and Check for Updates open the page here. With no file open, they use the bar instead.

### Settings (Mac)
The stock Settings window (Ledger > Settings…, ⌘,): a sidebar of sections on the left and the chosen section's grouped form on the right, 720 × 520, laid out like Relabel and Lumenor. The section last open is remembered per computer. Opening another file shows that file's values.
- **General:** Appearance (System, Light, Dark) and Updates: this build's version with Check for Updates, which shows its result on the row (greyed while an update check is already running), and Check for updates automatically.
- **Display:** Register: Text size, Date format, Show deposits in green. Sidebar: Show reconciled dates, Show closed accounts. All but Date format are also in the View menu.
- **Payees:** the payee count with Open Payees, and Delete Unused Payees….
- **This File:** the file's name and folder, with Show in Finder.
- **Backup:** last backup (date and time) and any warning, Back up every day with its folder, Back Up Now… and Restore….

### Messages (Windows; Chris, 2026-12-03)
- **Inline:** typing mistakes show next to the field, with nothing to dismiss. On the register's edit row the cursor goes to the field.
- **Bar** above the page, closing by itself after 10 seconds (not while the mouse or keyboard is in it): Backed up and Exported, with Show in Folder; deleted entries, payees, categories and schedules, with Undo and no question first. The Undo goes away as soon as anything else changes, because Undo reverses only the latest change. It asks first if it would lose a half-typed entry, and so do Edit → Undo and Ctrl+Z.
- **Dialog:** only for what Undo can't fix or a real choice: the reconciled-entry guard, restore, stop importing, a synced folder, a reconcile difference, Save / Don't Save / Cancel, the replacement for a category in use, input forms, and errors. An error's title says what failed ("Couldn't restore") and the text is the core's message.
- **Unexpected errors** don't close the app: it says “Something went wrong”, one message at a time, and writes the error's type, message and stack to `%LOCALAPPDATA%\Ledger\errors.log`, with nothing from the file or the entry.
- **Capitals:** buttons, menu items, tabs and the titles of dialogs named after them use Title Case (Back Up Now…). Row labels, field labels, column headings and messages use sentence case (Back up now).

### Dashboard
- The first page in the sidebar and the page a file opens on. Six cards in two columns: Spending by Category, Income & Expense,
  Net Worth, Top Spending Payees, Recent Transactions and Uncategorized Transactions. Each card has its own period (Month to Date
  through Last 12 Months; Recent starts at Last 90 Days, the others at Last 12 Months) and an options menu: Export as CSV… (the
  card's figures, written by the core with File → Export's quoting and formula guard), Customize Card… (which accounts it counts:
  all, or the ones ticked, kept in the file) and Hide Card. Customize Dashboard in the toolbar orders the cards by dragging and
  shows hidden ones again. An uncategorized entry's account name goes to the entry in its register.
- Income & Expense draws weekly bars for periods under 3 months and monthly bars for longer ones. Last 7/14/30/60/90 Days round out to whole weeks counted back from today (Last 60 Days = 9 weeks), so no bar is short; Last 6 and 12 Months are whole months ending last month, so the current month never shows as a nearly empty bar. Other periods keep their dates; their first week can be short. More than 7 weeks label every other bar. Net, Total Income and Total Expense add up exactly the bars shown. The other cards keep the period's own dates (Chris, 2026-12-06). Its money axis fits the bars: a small negative bar gets only the room it needs below $0, not a whole step with a "−$5K" label (Chris, 2026-12-06). Pointing at a bar shows its week or month with its income and expense (Chris, 2026-12-07).

### Import Statement (credit cards)
- A card's statement as a CSV file: American Express (`Date`, `Description`, `Amount`) or Capital One (`Transaction Date`, `Debit`,
  `Credit`), recognised by the header line. Any other file, and a line that can't be read (an open quote, a blank amount, a
  two-digit year), is refused with a message naming the line; nothing is added.
- Ways in: drop the CSV on the card's register, File → Import Statement…, the card's toolbar button or its sidebar menu. It opens a
  window of its own for that card.
- Payments on the statement are skipped (they come in at Reconcile); refunds are kept. Lines already imported from an earlier
  statement are skipped too (same date, amount and bank name; two equal charges on one day count as two).
- A line already typed by hand (same amount, at most 3 days apart, one entry per line) says **Already in register** and is left
  out: its checkbox is off. Every line has one, to add it anyway or leave it out (Chris, 2026-12-22; Windows: PC step W6-14).
- Each line shows its status, date, bank name, payee, category and amount. The payee is filled when that bank name has been linked
  before (Known) or a payee's name is in it (Suggested); otherwise Chris picks or types one. The category is filled when the payee
  has always used one. Every ticked line needs both before **Add N Entries**, which adds them as uncleared entries in one undo step and
  links each bank name to its payee for next time. A payee typed in other capitals is the existing one.
- Esc doesn't close the window. Once a payee or category was changed, Cancel asks **Discard this import?** (Discard Import /
  Keep Importing), and the close button is greyed out, as in the Quicken import window (Chris, 2026-12-09). Edit Payee in Manage lists the bank names linked
  to a payee, each with Remove.
- Needs file version 5, which older Ledger apps refuse; both apps ship it together.

## Mac register (decided 2026-11-30)
- A hand-built two-line SwiftUI row. Rows are plain text; only the row being edited swaps to fields.
- The rows sit in AppKit's table (`NSTableView`) wrapped for SwiftUI, not a stock SwiftUI List: the prototype's List couldn't open at the bottom (Chris approved the switch 2026-12-01; `docs/REGISTER-PROTOTYPE-FINDINGS.md`).

## Out of scope (MVP)
Reports, PDF import, bank downloads, bill pay, investments, loans, multi-currency, reminders/Enter-early/Skip, renaming rules, category groups/tax lines, file passwords.

## Repo, releases, data safety
- One public GitHub repo (`christoarmani/ledger`), folders `core/ windows/ mac/ docs/ plans/` (`linux/` comes with the Linux app). Commit identity: `christoarmani <christoarmani@users.noreply.github.com>`.
- **No real financial data in git, ever.** QIF exports, `.ldg` files and backups live in `private/` (gitignored). Tests use made-up fixtures.
- Pushing a version tag → GitHub Actions builds installers → GitHub Release. Apps check for updates on launch: Velopack (Windows), Sparkle (Mac). Check for Updates… in the menus checks by hand and says what it found (Windows: Help, shown in Settings → About, Chris, 2026-12-03). Unsigned on Windows ("unknown publisher" accepted).
- Windows development/testing on Chris's Windows PC with Claude Code installed there.
