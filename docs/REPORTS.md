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

## Open questions for dad

- The TXFR report: does he still use it, and how does he set it up (screenshots of its Customize tabs, like the others)?
- Account balances: does he print it too, or only read it on screen?
