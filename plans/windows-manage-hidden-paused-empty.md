# Windows: Manage window changes from the Mac (2026-12-04)

> History: this plan is done. Kept as a record; `docs/SPEC.md` is the current description.

The Mac's Manage window (Scheduled, Payees, Categories) got hidden/paused sections, row actions instead of the Hide
column, and empty states. Chris tested and approved them on the Mac. This brings the same behavior to the Windows app.
The rules are in `docs/SPEC.md` (Scheduled transactions, Memorized payees, Categories; all marked 2026-12-04); this
file says what changed and where it lands in `windows/Ledger/`.

Mac reference: `mac/Ledger/Scheduled.swift` and `mac/Ledger/PayeesCategories.swift` on the commit that added this file.
No core (Rust) change: everything uses existing calls (`edit_category` with `hidden`, `edit_schedule` with `active`).

Use stock WinUI controls and Fluent symbols. Anything custom (a hand-built collapsible header, custom styles, fixed
sizes) needs Chris's OK first: say what's custom and the closest stock option. Match the Mac's behavior, not its look.

## 1. Categories (`CategoriesView.xaml` / `.cs`)

- Remove the Hide column (the CheckBox in `CategoryTemplate` and its header). Columns: Name, Type, Description.
- Right-click (and the menu key): **Edit**, **Hide** (**Unhide** on a hidden row), separator, **Delete**. No hover buttons.
  Hide/Unhide calls `EditCategory` with `hidden` flipped, like the old CheckBox's `Hide_Click`.
- Hidden categories leave the main list and go in a **Hidden** section at the bottom of the same list:
  - A header row: chevron, the eye-slash symbol (Segoe Fluent `Hide`, U+ED1A), **Hidden** in semibold and the count in
    secondary text. Clicking it collapses/expands. Open by default; remember open/closed in `Prefs`.
  - Hidden rows: the same eye-slash before the name, secondary text, and the **full path** (`Auto:Old Lease`) since
    they are no longer under their parent.
  - The All / Income / Expense filter and the filter box apply to it too. Leave the section out when it's empty.
  - A shown category whose parent is hidden moves to the top level and shows its full path.
- Edit Category / New Category dialog: the current fields, then a separate group with a **Hidden** toggle switch
  (`ToggleSwitch`) and the footer text "Left out of category boxes. Entries that use it keep it." New Category with
  Hidden on: create, then `EditCategory(... hidden: true)` (the core has no hidden flag on create).

## 2. Scheduled (`ScheduledView.xaml` / `.cs`)

- **All** tab columns: Name, Pay To/Receive From, Type, Frequency, Next Due, Payment, Deposit. Remove **Status** and
  **Method** from All. Method only restated Type (Bill → Payment, Income → Deposit, Group → Transaction); keep the
  data, drop the column. Leave the **This Month** tab's columns as they are (the Mac kept them).
- Active schedules are the list, sorted by next due as now. Paused ones go in a **Paused** section at the bottom,
  built like Categories' Hidden: chevron, pause symbol (Segoe Fluent `Pause`, U+E769), **Paused** + count, open by
  default, remembered; paused rows in secondary text.
- Right-click on All: **Edit**, **Go to Transaction**, **Pause** (**Resume** on a paused row), separator, **Delete**.
  - Pause: `EditSchedule` with `Active = false`.
  - Resume: `Active = true`. If `ScheduleCatchUpCount` > 1, ask the same question as the schedule dialog (Resume From
    Today / Enter All N / Cancel); reuse that dialog's code. After saving, run due schedules and **then** refresh,
    or the entries it entered won't show (a bug the Mac review caught).

## 3. Empty states (all three pages)

Replace the list **and its column header row** with a centered empty-state block: symbol, title, one line, optional
button. No column headers, no empty rows. WinUI has no stock empty-state control, so use a centered `StackPanel`
(`FontIcon` in secondary color, title in `SubtitleTextBlockStyle`, text in `BodyTextBlockStyle` secondary, a
standard `Button`). Show it to Chris before building it if that counts as custom for him. The page title and the
toolbar's + stay.

| Page / case | Symbol | Title | Text | Button |
|---|---|---|---|---|
| Scheduled, no schedules | Calendar (E787) | No Schedules | Set up a bill, paycheck or transfer that repeats, and it will be listed here with its next due date. | New Schedule… |
| Scheduled, This Month, nothing entered | Calendar (E787) | Nothing Entered This Month (other months: Nothing Entered in January 2027) | Schedules due later are under All. | Show All |
| Payees, no payees | People (E716) | No Payees | Payees are added as you enter transactions. | none |
| Payees, filter matches nothing | Search (E721) | No Results for "…" | Check the spelling or try a new search. | none |
| Categories, no categories | Folder (E8B7) | No Categories | Categories group your entries so reports can total them. | New Category… |
| Categories, Income/Expense tab empty | Folder (E8B7) | No Income Categories / No Expense Categories | none | New Category… |
| Categories, filter matches nothing | Search (E721) | No Results for "…" | Check the spelling or try a new search. | none |

Rules:
- Each button runs the same code as the toolbar + (or switches the tab for Show All).
- When nothing exists at all, hide the filter box and the tab control (All/Income/Expense, This Month/All): there's
  nothing to filter. Keep them when the empty state comes from a filter, a type tab or This Month, so you can get back.
  On Payees, Possible Merges stays.
- On This Month, the month arrows stay above the empty state.
- Only hidden categories (or only paused schedules) exist: show the list with just that section, not the empty state.
- Don't show an empty state before the first load finishes, or a full file flashes "No …" on open.

## Accessibility

- Header rows read with their count: "Hidden, 3 categories" / "Paused, 1 schedule" (`AutomationProperties.Name`),
  and expose expanded/collapsed.
- Hidden rows read "<full name>, hidden" so the eye symbol isn't the only cue.

## Testing

Never use Chris's real `.ldg` or a copy. Make a test file from the fixture:
`cargo run --bin ledger-cli -- import core/tests/fixtures/sample.qif <out.ldg> --details <file.txt>`, then hide two
categories (one a parent, so a child moves to the top level) and pause a schedule in the app. For the empty states,
start a new empty file.

Check: each section's header and rows, collapse and remembered state, Hide/Unhide and Pause/Resume (an overdue
schedule asks about missed entries), the Hidden switch in Edit and New, each empty state in the table above with the
filter/tab rules, and Narrator on the headers and hidden rows.
