# Register prototype findings (2026-12-01)

Throwaway. A stock SwiftUI `List` with a hand-built two-line row (fixed column widths, approved by Chris
2026-12-01), filled with invented history from 2012 to today. Run: `mac/RegisterPrototype/run.sh 30000`
(`SCROLLTO=1` turns on the jump to the bottom). Measured in a release build on Chris's Apple-chip Mac.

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
