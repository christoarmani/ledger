# Register prototype findings (2026-12-01)

Throwaway. A stock SwiftUI `List` with a hand-built two-line row (fixed column widths, approved by Chris
2026-12-01), filled with invented history from 2012 to today. The prototype was `mac/RegisterPrototype/` (deleted 2026-12-04; it is in git history before that date): `run.sh 30000`
ran it (the AppKit table is the default; `LIST=1` runs the List version, `SCROLLTO=1` adds its jump to the bottom). Measured in a release build on Chris's Apple-chip Mac.

| Check | Result |
|---|---|
| First screen, list at the top, 6,000 rows | 0.5 s |
| First screen, list at the top, 30,000 rows | 2.8 s, then idle |
| **Open at the bottom** with `.defaultScrollAnchor(.bottom)` | **Ignored by List**: it opens at the oldest entry |
| **Open at the bottom** with `ScrollViewReader.scrollTo(last)` | 300 rows: 42 ms. 6,000 rows: 6 s. **30,000 rows: not finished after 25 s** (100% CPU). Cost grows with the square of the row count; fixed row heights don't help |
| Enter on a selected row opens it for editing, cursor in Date | Works |
| Tab Date → Chk # | Works |
| Enter saves the row and opens a new blank one, cursor in Date | Works |
| Esc cancels the blank row | Works |
| + / − / T in the date field | Not verified (the background test tool can't send those keys) |

Also seen: the Date field clips "10/26/2026" at 84 pt in edit mode; it needs about 90 pt.

**Verdict:** the List passes on focus but fails on opening at the bottom at real-file size. Per SPEC "Mac
register", this goes to Chris before any switch to an AppKit table.

## Round 2: AppKit table (Chris chose this, 2026-12-01)

An `NSTableView` wrapped for SwiftUI (`Table.swift`), fixed 40 pt rows, one column. Each row is still the same
SwiftUI `ReadRow` / `EditRow`, hosted in an `NSHostingView`, so only the scrolling container is AppKit.

| Check | Result |
|---|---|
| Open at the bottom, 6,000 / 30,000 / 100,000 rows | Under 1 ms each; idle afterwards. Seen on screen at 30,000: opens on 12/1/2026 |
| Jump to the middle and back to the bottom | Works |
| Enter on a selected row opens it for editing | Works |
| Tab Date → Chk #, typing replaces the field | Works |
| Enter saves the row and opens a new blank one, cursor in Date | Works (the saved row shows check 9999) |
| Esc cancels the blank row | Works |
| + / − / T in the date field | Not verified (the background test tool can't send those keys) |
| Smoothness of trackpad scrolling | Not measured by tool; worth a feel by Chris |

**Verdict:** the AppKit table passes on speed and focus. The Mac register in Milestone 3 uses it, with SwiftUI rows inside.
