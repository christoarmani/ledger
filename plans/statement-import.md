# Card statement import (CSV) — plan

> History: built on 2026-12-06 (core `5a28b78`, Mac `626aef3`, Windows `27e3350` and `d053f60`). Kept as a record;
> `docs/SPEC.md` (Import Statement) is the current description.

Status when written: draft, rescoped by Chris 2026-12-06. Nothing built. Cards only (Amex, Capital One CSV); Navy Federal later.

## Goal
Stop typing card entries. Drop a card's CSV on its account; Ledger adds every charge as a register
entry with the right payee and category. Bank names are linked to Chris's own payees once and
remembered. Payments on the statement are skipped (handled at Reconcile).

## What the files contain (samples in private/)
| | American Express | Capital One |
|---|---|---|
| Header | `Date,Description,Amount` | `Transaction Date,Posted Date,Card No.,Description,Category,Debit,Credit` |
| Date | MM/DD/YYYY | YYYY-MM-DD (use Transaction Date) |
| Charge / payment | one Amount: charge +, payment/credit − | Debit = charge, Credit = payment/credit |
| Description | 20-char merchant glued to city + state | clean ("FIGMA") |

Recognised by the header line.

## Flow
1. Drop the CSV on the card (or File > Import Statement…).
2. **Payments skipped**: "MOBILE PAYMENT - THANK YOU", "CAPITAL ONE AUTOPAY PYMT". Other credits
   (refunds) are kept as refunds.
3. **Already imported skipped**: same date, amount and bank name as an earlier import, so overlapping
   files don't double up.
4. Each line gets a payee:
   - **Known**: bank name has a saved link → payee filled in (e.g. `SHOP SMALLTOWN MI` → Corner Shop).
   - **Suggested**: no link yet, but a payee's name is in the bank name
     (`AplPay PADDLE.NET* XYZTOWN NY` → Paddle). Chris confirms.
   - **New**: nothing fits. Chris picks a payee from his list or types a new one.
   Confirming saves the link, so next time it's Known.
5. Category: if the payee has always used one category, it's filled in. If the payee has used more than
   one (e.g. Amazon), the category is left blank and flagged for Chris to fill (Chris, 2026-12-06).
   Editable in the window either way.
6. **Add** puts them all in the register as uncleared entries; Reconcile then ticks against the statement.

The window: one list, Known lines ready, lines needing an answer on top. Payee box = the register's
suggestion field. Add stays off until every line has a payee and a category.

## Steps
1. Core: read the two CSV layouts → {date, bank name, amount, is_payment}. Tests with made-up rows.
2. Core: tidy bank names for links/suggestions (drop AplPay / TST* / DD * / SQ *, trailing state, padding;
   keep the original for display). Link key = tidied name.
3. Core: payee links table (bank name → payee) + import history (for skip-duplicates). File version bump.
4. Core: suggestion = payee whose name appears in the tidied bank name (case-insensitive, longest wins).
5. Mac: Import Statement window (above). Category from the payee's last entry.
6. Manage > Payees: show / remove a payee's bank names.
7. Windows after the Mac half is approved (same core).

## Decided
- One bank name → one payee (SHOP SMALLTOWN MI has only ever been Corner Shop). Still changeable per line.
