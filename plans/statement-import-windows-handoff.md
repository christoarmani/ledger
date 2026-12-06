# PC handoff: card statement import (2026-12-06)

The Windows half of card statement import. The Mac half is in commits `5a28b78` (core) and `626aef3` (Mac), on `main`
and released as **Mac 0.5.0** (`mac-v0.5.0`). One commit per step.

**Urgent: release this as `win-v0.5.0`.** Mac 0.5.0 upgrades a file to version 5 when it opens it, and Windows 0.4.x
then refuses that file ("This file was made by a newer version of Ledger"). A Windows build with the new core fixes
that even before the steps below are done, so step 0 alone is worth a release if the rest takes longer.
From now on Mac and Windows share the middle number (0.<file version>.x); each app bumps its last number on its own.

## 0. First: the core changed (file version 5)

```
git pull
dotnet build windows/Ledger.slnx     # gen-bindings.ps1 rebuilds the core and regenerates the bindings
dotnet test windows/Ledger.Tests
```

**Migration 0005 bumps the file to version 5.** An older Windows build refuses a file the new Mac app has opened, so
ship both apps together. New tables: `payee_links` (bank name → payee) and `statement_imports` (lines already imported).

New calls on the ledger object (all in `core/src/ffi.rs`):

| Call | What it does |
|---|---|
| `PreviewStatement(accountId, path)` | Reads an Amex or Capital One CSV. Returns `Lines` (each with date, bank name, amount, a payee, `Matched` = Known / Suggested / New, a category id or none), `PaymentsSkipped`, `DuplicatesSkipped`. Throws `Invalid` with a readable message for a file it can't read. |
| `PayeeCategory(payee)` | The payee's one category, or none if it has used several or none. Call when the payee on a line changes. |
| `AddStatement(accountId, lines)` | Adds every line uncleared, as one undo step ("Import Statement"). Every line needs a payee and a category. Throws `Invalid` if the lines were imported meanwhile (another window). |
| `PayeeBankNames(payeeId)` / `RemoveBankName(bankName)` | For Edit Payee. |

The amounts come signed as the register stores them: a charge is negative. Show them as the statement does (charge
positive, refund with a minus): show `-amount`.

## 1. Steps (Windows app)

| # | Change | Check on the PC (made-up test files only, never real statements in the repo) |
|---|---|---|
| S-1 | **Import Statement window**, its own window like Reconcile, one per card. Title "Import Statement: <card>", the file name on the right. Columns: Status, Date, Bank Name, Payee (suggest box), Category (suggest box with the pick button), Amount. Status words: "Needs payee" / "Needs category" (orange), "New payee" / "Suggested" (grey). Lines that still need an answer are listed first. Footer: "1 payment skipped, 7 already imported" on the left; Cancel and "Add N Entries" (off until every line has a payee and category) on the right. Changing a line's payee refills its category from `PayeeCategory` unless a category was typed by hand. A payee typed in other capitals uses the existing payee. Empty states: "Can’t Read This File" and "Nothing New to Add". Close it when the file closes. | Import a made-up Capital One CSV: the payment is skipped, the rest listed. Add: entries appear uncleared. Import it again: "Nothing New to Add", "N already imported". |
| S-2 | **Ways in**, all only for credit card accounts: File > Import Statement… (Open dialog, CSV only, title "Choose the Card Statement (CSV)"); a toolbar button left of Transfer Money (Mac uses an import icon); "Import Statement…" in a card's right-click menu in the sidebar (not for closed cards); dropping a .csv on the card's register. The Mac sidebar row can't take a drop because rows drag to reorder; use the register. | Each way opens the window for that card. On Checking none of them show. |
| S-3 | **Edit Payee: Bank Names section.** Lists `PayeeBankNames` with a Remove button each; footer "A statement line with one of these names gets this payee." Removing happens on Save. | Import a line as "Burger Spot", then Edit Burger Spot: its bank name is listed. Remove, Save: the next import shows that line as New. |

Splits: none in the import window. Pick the main category, Add, then split the entry in the register (Chris, 2026-12-06).
