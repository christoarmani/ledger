# PC handoff, round 7 (2026-12-24)

Four more reports: Transactions, Summary, Comparison and Net Worth (branch `mac/reports-more`; what they show: docs/REPORTS.md,
section 4). They are built on the Mac. Nothing in `windows/` was changed or built this round.

**The first two reports (Itemized Categories, Account Balances) were never built on a PC either.** Their Windows code was
written on a Mac with no .NET. Do W7-1 and W7-2 before anything else, or errors of both rounds get mixed up. One commit per step.

## 0. First: build what is there

```
git pull
dotnet build windows/Ledger.slnx     # gen-bindings.ps1 rebuilds the core and regenerates the bindings
dotnet test windows/Ledger.Tests
cargo test --workspace --locked      # the core's own tests, on Windows
```

| # | Where | What | Check |
|---|---|---|---|
| W7-1 | `ReportsWindow.cs`, `ReportPrinter.cs`, `LedgerKit/Reports.cs`, `Ledger.Tests/ReportsTests.cs` | Make the first two reports build. | The nine steps in docs/REPORTS.md, "Windows: to check on the PC". |
| W7-2 | The bindings | Only a rebuild. The file format is the same and no existing call changed. | The new calls and types below are in `ledger_core.cs`. |

New calls on `LedgerFile`. Dates are "YYYY-MM-DD"; an empty `accounts` means every account. Names as `uniffi-bindgen-cs` should write them (check the generated file):

| Call | Returns |
|---|---|
| `AllDates(today)` | `ReportColumn`: From and To for All Dates |
| `TransactionsReport(by, from, to, accounts)` | `TransactionsReport` |
| `SummaryReport(by, interval, from, to, accounts)` | `ReportTable` |
| `ComparisonReport(by, compare, today, accounts)` | `ReportTable` |
| `NetWorthReport(interval, from, to, accounts)` | `ReportTable` |

| Type | Values or fields |
|---|---|
| `TransactionsBy` | Account, Category, Payee, Month |
| `SummaryBy` | Category, Payee |
| `ReportInterval` | Total, Month, Quarter, Year (no Total on Net Worth) |
| `ReportCompare` | MonthToLastMonth, YearToDateToLastYear, LastYearToYearBefore |
| `TransactionsReport` | TotalCents, Groups |
| `TransactionGroup` | Name, TotalCents, Lines |
| `TransactionLine` | TxnId, Date, Account, Payee, Category, Memo, AmountCents |
| `ReportTable` | Columns, Rows, ChartCents (one per column, without Total; empty for a Comparison) |
| `ReportColumn` | From, To, Label ("Dec 2026", "Q4 2026", "2026", "Amount", "Total"; empty for a Comparison) |
| `ReportTableRow` | Kind, Name, FullName ("Auto:Fuel"), Depth (0, 1, 2, …), Cents (one per column; empty on a Heading), Change (Comparison only, null on a Heading) |
| `ReportTableRowKind` | Heading, Entry, Subtotal, Total |
| `ReportChange` | Cents, Percent ("41.7%", "-37.8%", "–") |

Everything is worked out in the core: don't add up, sort or compare in C#. The names were picked so they don't clash with LedgerKit's `ReportRow` and `ReportRowKind`.

## 1. The four pages

Mac: `mac/Ledger/ReportTables.swift` (pages, table, chart, print) and `Reports.swift` (Dates menu, `runPrint`).

| # | Where | What | Check |
|---|---|---|---|
| W7-3 | `ReportsWindow.cs` (constants, `_nav.MenuItems`, `Show`); `MainWindow.xaml:51`, `MainWindow.xaml.cs:954` | Four more pages after Balances, in this order, in the window's sidebar and in the Reports menu: Transactions, Summary, Comparison, Net Worth. | Each menu item opens the one Reports window at its page. |
| W7-4 | `CategoryReportPage` (`_period`), `LedgerKit/Reports.cs`, `Prefs` | The Dates menu gets All Dates and Custom after Last 12 Months, on every page with a Dates menu. Not in `Period`: the Dashboard's menus stay as they are. All Dates asks `AllDates(today)`. Custom shows two date boxes beside the menu (`DateButton.Beside`, as As of has); both dates are kept in Prefs, shared by all reports, start as January 1 and today, and are swapped when picked the wrong way around. Title "Auto · All Dates"; with Custom just "Auto". Empty text: "Nothing in Auto for any date." / "… for these dates." | Itemized Categories still starts on Last Year and prints as before. |
| W7-5 | `ReportsWindow.cs` | Move `CategoryReportPage`'s Dates and Accounts menus to where all pages can use them. Each page remembers its own choices in Prefs, but not the accounts. | Change a page's menus, restart Ledger: they are kept; Accounts says All accounts. |
| W7-6 | New `TransactionsReportPage` | Menus: Dates (starts on Year to Date), Accounts, Group by ("By Account", "By Category", "By Payee", "By Month"). Columns Date, Account, Payee, Category, Memo, Amount, without the one it is grouped by. Group name, its lines, "Total <group>", at the end "Total". Use a virtualized list (`ListView`): `Show` puts every row in a `StackPanel` now, which is slow for thousands of lines. | All Dates by payee on a big file opens quickly and scrolls well. |
| W7-7 | New `SummaryReportPage`, and a shared page for a `ReportTable` | Menus: Dates (Year to Date), Accounts, Rows ("By Category", "By Payee"), Columns ("Total Only", "By Month", "By Quarter", "By Year"). Name column plus one per `Columns`, headed by `Label`. Names are indented by `Depth`; every kind but Entry is semibold. Amounts above 0 are green when Show Deposits in Green is on. Wide tables scroll sideways; if it is easy in XAML, keep the name column in place (the Mac's table can't). More than 241 columns: "Too many columns", "Choose fewer dates, or quarters or years as the columns." Check the column count before the "no entries" message: past 241 the core sends the columns with no rows. | By Month over a year: 12 columns and Total. |
| W7-8 | The same page | With period columns, a bar chart titled Expenses above the table: `ChartCents`, orange, labeled by `Label`, at most 12 labels. Use the Dashboard's `Plot` (`DashboardView.cs:407`) and its Expense color. | The bars match the Total Expenses row. |
| W7-9 | New `ComparisonReportPage` | Menus: Compare ("This Month vs. Last Month", "Year to Date vs. Last Year", "Last Year vs. Year Before"), Accounts, Rows. No Dates menu. Column headings are the dates ("11/1/2026 – 11/30/2026"), then Difference and %. Both are green when `Change.Cents` is above 0, red below, plain at 0; don't go by the sign of the percent. | Less spending: green Difference, minus percent. |
| W7-10 | New `NetWorthReportPage` | Menus: Dates (Year to Date), Accounts, Columns (By Month, the start value, By Quarter, By Year). Columns are headed by `To`. Balances below 0 are red, nothing is green. Line chart titled Net Worth above it, as on the Dashboard; none when there is only one column. | The last column equals Balances for that date. |

## 2. Print and CSV

| # | Where | What | Check |
|---|---|---|---|
| W7-11 | `ReportPrinter.cs` (`Orientation = Portrait`) | Take the orientation as a parameter. Landscape at the start for Summary with period columns and for Net Worth; portrait for the rest. The dialog must offer Orientation. | Change it in the dialog: the pages are made again. |
| W7-12 | `ReportLayout.Pages`, `LedgerKit/Reports.cs` | Wide tables: as many columns as fit, the rest on the next pages with the name column and all rows repeated. Each column is as wide as its widest text. If everything fits once the names are cut to no less than 120 points (160 px), cut them (with …) and keep one page. Otherwise all columns get the same width. Mac: `printTable`. Put the column split in LedgerKit and test it. | By Year over ten years: landscape in 2 pages, portrait in 3 on the Mac, "Page 1 of 2" and so on. |
| W7-13 | `ReportLayout` | Transactions: Date, then the text columns sharing the room equally, then Amount. A group's name and "Total <group>" run across the columns. Titles: "Transactions by Payee · Year to Date", "Category Summary by Month · …", "Payee Comparison · Last Year vs. Year Before" (accounts only in the line under it), "Net Worth by Year · …". The footer uses the title without the dates. | No amount is cut, no row is split over two pages. |
| W7-14 | The pages' CSV | Transactions: Date, Account, Payee, Category, Memo, Amount, one row per line, no totals. The others: the table with `FullName`, heading rows with empty cells, percent without "%" (else `WriteCsv` puts an apostrophe before a minus) and empty for "–". | Opens in Excel with numbers as numbers. |

## 3. Check on the PC

With a test copy, never dad's real file. Best is one with several years, subcategories, a card, a closed account and a split.

1. Steps 1 to 9 in docs/REPORTS.md for the first two reports.
2. Reports menu: six items, all off with no file open.
3. Open each of the four pages and change every menu once. The list follows each time.
4. Pick Custom and type two dates, then swap them: the same report.
5. Tick one account, two accounts, All accounts again, on each page.
6. Last Year, one category with subcategories: its row in Summary, its group totals in Transactions by Category added up, and its total in Categories are the same number.
7. Net Worth's last column equals Balances' overall total for that date (with empty closed accounts).
8. Summary by category and by payee: the same Total Income, Total Expenses and Total.
9. Print each report to Microsoft Print to PDF: title, dates line and headings on every page, footer and "Page X of Y" on every page, no row cut, no amount cut. Summary by Year over All Dates: the names are repeated on page 2.
10. Export each to CSV and open it in Excel.
11. Dark mode and light mode; the printout is black on white in both. Text Size Large.
12. The Dashboard's period menus are the same as before (no All Dates, no Custom).
