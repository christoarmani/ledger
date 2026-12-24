# More reports (the Quicken for Mac set)

Plan of 2026-12-24. Dad approved the Reports window (Categories, Balances), so the rest can go in.
References: Chris's Quicken for Mac samples in `~/Documents/Reports/Private/Cleaned` (PDFs, Numbers files, screenshots).
They hold real amounts: read them for layout only, never copy a figure, payee or account name into the repo.

Branch `mac/reports-more` (worktree `.claude/worktrees/reports-more`) = local main + `mac/reports`. Nothing is pushed.

## What gets added

Quicken for Mac has about twenty named reports, but they are four reports with different menu settings.
Ledger gets those four, in the Reports window's sidebar below Categories and Balances:

| New report | Its own menus | Quicken reports it covers |
|---|---|---|
| **Transactions** | Group by: Account, Category, Payee, Month | Transactions by Account / Category / Payee / Month, This Month, Last Month, Category Summary (the long one with entries) |
| **Summary** | Rows: Category, Payee. Columns: Total only, Month, Quarter, Year | Cash Flow, Category Summary by Year, Payee Summary by Year, Spending Over Time |
| **Comparison** | Rows: Category, Payee. Compare: This month vs last month, Year to date vs the same days last year, Last year vs the year before | Cash Flow Comparison, Category / Payee Comparison by Month / Year |
| **Net Worth** | Columns: Month, Quarter, Year | Net Worth by Year, Net Worth Over Time |

All four use the filter bar that is there already (Dates, Accounts, Print, Export CSV). Categories and Balances stay as dad approved them.

### Rules for all four

- Transfers between accounts are left out (decided 2026-12-16). Void entries are left out.
- A split counts line by line, each under its own category.
- A line with no category shows as "Uncategorized", so the totals add up to what the accounts show.
- Dates menu gets Quicken's list: Month to Date, Quarter to Date, Year to Date, Last Month, Last Quarter, Last Year,
  Last 30 Days, Last 12 Months, All Dates, Custom. Categories keeps "Last Year" as its start value; Net Worth and Summary
  start on Year to Date.
- Amounts follow the app's money format and its red/green rule. Printouts stay black on white.
- Print and Export CSV on every report, with the page title, dates line, repeated headings and footer of `docs/REPORTS.md`.

### Transactions

- One row per line: Date, then Account, Payee, Category (the one it is grouped by is left out, as Quicken does), Memo, Amount.
- A heading row per group, entries by date below it, then "Total <group>". Groups by name; months in date order. A grand total at the end.

### Summary

- Two blocks, Income and Expenses, each with its total, then Total (income minus expenses). With Rows = Payee the same two blocks, by payee.
- A category with subcategories shows its own row with the sum, and its subcategories indented below it.
- Columns = Total only: one amount column. Month / Quarter / Year: one column per period in the date range, plus Total.
- With period columns, a bar chart of the Expenses total per period sits above the table (Quicken's Spending Over Time), Swift Charts as on the Dashboard.
- Whether a category is income or expense: use the category's own type if the file has one; otherwise by the sign of its total over the whole range.

### Comparison

- Same rows as Summary. Columns: first period, second period, Difference, %.
- % is the change from the first period; "–" when the first period is 0.
- Difference is green when it is good for the wallet (more income, less spending), red otherwise.

### Net Worth

- Rows: accounts grouped Bank / Cash under Assets and Credit Card under Liabilities, each group with its total, then Net Worth.
  Same grouping rule as Balances (and the Dashboard's rule for a card with money in its favor).
- Columns: the balance at the end of each period in the date range; the last column is the range's end date.
- A line chart of Net Worth per period above the table (Quicken's Net Worth Over Time).
- Closed accounts are listed while any column has a balance other than 0.

### Wide tables on paper

A Summary by year over ten years does not fit one page. The printout turns to Landscape by default for a table with period
columns; columns that still do not fit continue on the following pages with the first (name) column repeated.

## How it is built

1. **Core** (`core/src/reports.rs`, tests in `core/tests/reports.rs`, exported in `ffi.rs`): all grouping, totals, period
   lists, differences and percentages are worked out in the core, so the Mac and Windows apps only draw rows.
   Three calls: transactions (group by), summary (rows, list of periods; Comparison is a summary with two periods plus
   difference and %), net worth (list of dates). One helper turns a date range and an interval into periods.
   No change to the file format. If one seems needed, stop and ask.
2. **Mac** (`mac/Ledger/Reports.swift`, split into more files if it grows past ~700 lines): four pages added to `ReportPage`,
   reusing `ReportsView`'s filter bar, `printRows` and `saveCsv`. Stock SwiftUI only (Table/List, Picker menus, Swift Charts).
3. **Docs**: `docs/REPORTS.md` gets a section per report. `plans/pc-handoff-round-7.md` lists what the Windows app needs
   (the note for the PC).
4. **Check**: `cargo test` in `core`; the Mac app built as a test copy (bundle id `com.christoarmani.ledger.audit`,
   Sparkle off) opened on a copy of the demo file in a scratch folder; every report seen on screen in light and dark,
   every menu changed once, each printed to a debug PDF and exported to CSV; totals cross-checked between reports
   (Summary's category total = Transactions by Category's group total = Categories' total for the same dates).

## Not in this round (ideas for Chris to pick from)

- **Saved reports**: keep a setup under its own name in the sidebar ("Taxes 2026", "Utilities by year"), like Quicken's Save.
- **Click a number to see its entries**: clicking an amount in Summary or Comparison opens Transactions filtered to it.
- **Reconciliation report**: after Reconcile, a printable page of what cleared and what is still open. Quicken for Windows has it; dad may miss it.
- **Uncategorized entries**: a short list of entries with no category, to clean up before year end.
- **Category and Payee filters** on the four new reports (pick some, not all), as Quicken's Edit sheet has.
- Dad's TXFR payees report: still waiting for his answer.
