# Reports

From dad's Quicken screenshots and answers, 2026-12-16. Layout: wireframe option A (Chris, 2026-12-16).

## Window (option A)

One Reports window. Sidebar lists the reports. The chosen report fills the right side with a filter bar on top:

- Dates menu (Last year by default; This year, custom range)
- Accounts menu (All accounts by default, or pick some)
- Category menu (one category at a time)
- Print (to PDF) and Export on the right

No Customize sheet: Quicken's five tabs become these menus.

## 1. Year-end itemized categories

- Run at year end, one category at a time (dad picks one category, prints it, picks the next). He wants each category as its own report, not all of them in one, so each starts on a fresh page.
- Settings he uses: Last year, all accounts, one category with all its subcategories, all payees, all transactions (any cleared status, transfers included, subcategories shown).
- Layout: the category row with its grand total, then each subcategory with its total, then one row per entry: Date, Description (payee), Memo, Amount.
- On screen the category and each subcategory fold; they start open, and the paper and the CSV always have every entry (both apps).
- No tags (he doesn't use them; Quicken's "Sort by Tag" can go).
- Output: printed to PDF.

## 2. Account balances

- Like Quicken: balance per account as of a date (today by default), grouped Bank / Cash / Credit Card with a total per group and an overall total.

## Printing (both apps)

- Portrait Letter by default, half-inch margins; Landscape in the print panel or dialog widens the columns to fit (Chris, 2026-12-16, as Quicken for Mac offers). Every page repeats the report's title, its dates/accounts line (or "As of" date)
  and the bold column headings (Date, Description, Memo, Amount; Account, Balance), as Quicken does.
- Every page's footer: "<report> printed from <file name> on <date>" on the left, "Page X of Y" on the right, small text.
- Pages break between whole rows. Each total stays on its category's or subcategory's line; no "Total X" rows in
  Itemized Categories.
- Mac: `printRows` in `mac/Ledger/Reports.swift`, an `NSTextView` subclass that sets its own page breaks
  (`knowsPageRange`/`rectForPage`) and draws the header and footer in `drawPageBorder`. The system print panel's PDF
  button saves the PDF. Debug: `-debugReports YES -debugPrintPDF <path>` runs the same print job saved to that file
  with no panel, and `-debugPrintLandscape YES` turns the paper (checked 2026-12-16: 120 entries → 3 portrait pages or 4
  landscape pages, totals and row count match).
- Windows: `windows/Ledger/ReportsWindow.cs` (window, pages, printed page layout) and `ReportPrinter.cs` (the Windows
  print dialog through `PrintManagerInterop` and `PrintDocument`; Microsoft Print to PDF saves the PDF). Rows, groups,
  footer text and page splits are in `windows/LedgerKit/Reports.cs`, tested in `windows/Ledger.Tests/ReportsTests.cs`.
  The Windows window is opened from the Reports menu (Categories, Balances), like Manage.

## Windows: to check on the PC (not verified on a Mac, 2026-12-16)

The Windows part was written on a Mac with no .NET. Until CI or the PC has built it, it is not verified. On the PC, with a
test copy of a file (not dad's real one):

1. Reports menu → Categories opens one Reports window with Categories and Balances on the left.
2. Dates shows Last year; Accounts shows All accounts; Category says Choose a category and the page explains it.
3. Pick a category with subcategories: its total on its own line, each subcategory with its total, entries below
   (Date, Description, Memo, Amount). Change Dates and Accounts (tick one account, then All accounts again): the list follows.
4. Export as CSV… saves a file that opens in Excel with Subcategory, Date, Description, Memo, Amount.
5. Print… opens the Windows print dialog in portrait with a preview. Choose Microsoft Print to PDF, save, and open the PDF:
   title, dates line and column headings on every page; footer "Itemized Categories printed from <file> on <date>" and
   "Page X of Y" on every page; no row cut in half; amounts not clipped; the totals match the window. Try a category long
   enough for 3+ pages. Then pick another category and print again: the dialog must open a second time.
6. Balances: As of shows today; type another date or use the calendar button and the balances change. Groups Bank /
   Cash / Credit Card with totals and an overall total; closed accounts not listed. Print it to PDF too.
7. Switch to dark mode: the window follows, the printout stays black on white.
8. View → Text Size → Large: the Reports page is rebuilt at the new size.
9. Close the file (or open another): the Reports window closes with it.

## 3. Itemized payees (TXFR) — still to ask dad

SPEC.md lists a third report: itemized payees, checking only, Chk # = TXFR. Dad's screenshots didn't cover it.

## 4. Transactions, Summary, Comparison, Net Worth (Mac 2026-12-24; Windows: plans/pc-handoff-round-7.md)

Quicken for Mac's named reports are these four with different menu settings (plans/reports-more.md). Grouping, totals,
columns, differences and percents come from `core/src/reports.rs`, tested in `core/tests/reports.rs`; the apps draw rows.

For all four:

- Transfers and void entries are left out. A split counts line by line. A line without a category is "Uncategorized", an
  entry without a payee is under "No Payee". No accounts picked means every account, closed ones included.
- Amounts keep their sign: spending is below 0. Money in is green (View > Show Deposits in Green), a balance below 0 is red.
- Each report remembers its own menus; the two Custom dates are shared by all reports, and picked the wrong way around they
  are swapped. The Accounts choice starts at All Accounts each time, as on Itemized Categories.
- Dates menu (Itemized Categories has it too): the Dashboard's periods, then All Dates (the first entry to today, or to the
  last entry when that is later) and Custom.
- Export as CSV: the table on screen, with subcategories by their full names ("Auto:Fuel") and the percent as a plain number.
  Transactions exports one row per line with every column, and no totals.

### Transactions

Group by Account, Category, Payee or Month; starts on Year to Date by account. The column it is grouped by is left out. Groups
by name (months in date order), entries oldest first, then "Total <group>"; "Total" at the end. By Category, every
subcategory is a group of its own under its full name.

### Summary

Rows by category or payee; columns Total Only (the start value), Month, Quarter or Year, with a Total column. The first and
last period can be short. Income, Expenses, then Total.

- A category's row is the sum of itself and its subcategories, which are indented below it. The whole tree counts as its top
  level does (income or expense), so a row always equals Itemized Categories' total for the same dates and accounts.
- Uncategorized is one row, under Income or Expenses by the sign of its total over all the dates.
- By payee, each line stays in the block its category is in, so the two blocks have the same totals either way and a payee
  can be in both.
- With period columns, a bar chart of the Expenses total per period is above the table (on screen only).
- More than 241 columns (Total included) are not drawn: "Too Many Columns". The core sends a table past 241 period
  columns without rows, so the apps check the column count before "No Entries".

### Comparison

Its Compare menu sets both periods, so there is no Dates menu: This Month vs. Last Month (all of last month, this month up to
today), Year to Date vs. Last Year (the same days last year), Last Year vs. Year Before. Same rows as Summary.

- Difference is the second period minus the first: above 0 is good for the wallet (green), below 0 is not (red).
- % is how much bigger or smaller the income or the spending got: spending 100 then 150 is a Difference of -50.00 and 50.0%,
  both red. "–" when the first period is 0.

### Net Worth

Columns by Month (the start value), Quarter or Year: the balance at the end of each, the last one on the range's last day.
Assets (Bank, Cash) and Liabilities (Credit Card) with their totals, then Net Worth, with a line chart above.

- A card with a balance in your favor counts under Assets on that date, as on the Dashboard; one that was both is in both, with
  0.00 where it doesn't count.
- A closed account is listed while any column has a balance. The last column is Account Balances' overall total for that
  date as long as closed accounts are empty (Account Balances never lists them).

### Printing them

As above, with these differences. Summary with period columns and Net Worth start in Landscape; the print panel has Paper Size
and Orientation. Columns that don't fit continue on the next pages with the names repeated. The names get shorter first when
that keeps the table on one page.

- Mac: `printTransactions` and `printTable` in `mac/Ledger/ReportTables.swift`, over `runPrint` in `Reports.swift`, which all
  reports share. Debug: `-debugPrintPDF` works on every report, `-debugPrintLandscape NO` gives portrait, `-debugCsv <path>`
  exports with no panel, and a menu is set by its key, e.g. `-reports.page summary -reports.summary.interval "By Year"`.
- The print panel offers Paper Size and Orientation on every report, Itemized Categories and Account Balances included
  (Chris, 2026-12-24).

## Open questions for dad

- The TXFR report: does he still use it, and how does he set it up (screenshots of its Customize tabs, like the others)?
- Account balances: does he print it too, or only read it on screen?
