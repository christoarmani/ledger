# QIF format (as parsed by `ledger_core::qif`)

Source: Wikipedia, "Quicken Interchange Format" (https://en.wikipedia.org/wiki/Quicken_Interchange_Format), checked against the layout of Quicken for Windows exports.

A QIF file is plain text, Windows-1252 encoded, CRLF lines. Each line starts with a one-character code. `!` lines are headers; `^` ends a record. The parser (`qif::parse(&[u8]) -> QifFile`) never fails: problems become `warnings`, unknown sections go to `unknown_sections` (records counted), unhandled field codes go to `ignored_fields` keyed `"<header>:<code>"`.

## Headers

| Header | Meaning |
|---|---|
| `!Option:AutoSwitch` | Start of the account list. Nothing depends on it: some exports turn it on again after the list, or never turn it off. |
| `!Clear:AutoSwitch` | End of the account list; no account is selected until the next `!Account`. |
| `!Account` | Account record(s) (`N` name, `T` type, `D` description). The last one read is the account for the next `!Type` section. |
| `!Type:Bank` `!Type:CCard` `!Type:Cash` `!Type:Oth A` `!Type:Oth L` | Transactions for the current account. |
| `!Type:Cat` | Category list. |
| `!Type:Memorized` | Memorized payees. |
| `!Type:Invst`, `!Type:Class`, anything else | Not parsed; records counted in `unknown_sections`. |

Account `T` values: `Bank`, `CCard`, `Cash`, `Oth A`, `Oth L`, `Invst` (also `Port`); anything else is `Unknown`.

## Fields handled

Transactions (`!Type:Bank|CCard|Cash|Oth A|Oth L`):

| Code | Meaning | Handling |
|---|---|---|
| `D` | Date | `11/27'26` apostrophe = 2000+YY; `11/27/26`, `11/ 7/96` slash = 1900+YY; `11/27/2026` 4-digit. Spaces allowed. Bad date: warning, transaction skipped. |
| `T` | Amount | Commas and `-` allowed, max 2 decimals, integer cents. Account's point of view (CCard charges negative). |
| `U` | Amount (duplicate) | `T` wins; warning if they differ. Used only when `T` is missing. |
| `P` | Payee | `**VOID**` prefix stripped and `void = true`. |
| `N` | Check number | Text. |
| `M` | Memo | |
| `C` | Cleared | `*` or `c` → Cleared; `X` or `R` → Reconciled; else None. |
| `L` | Category | `[Name]` = transfer to account Name; `Cat:Sub/Class` → class dropped. `L[Own Account]` is the opening balance. |
| `S` | Split category | Starts a split; same rules as `L`. |
| `E` | Split memo | |
| `$` | Split amount | If splits don't sum to `T`, an uncategorized remainder split is added. |

Categories (`!Type:Cat`): `N` full name (`A:B:C`), `D` description, `I` income, `E` expense.
Memorized (`!Type:Memorized`): `K` kind (`KC` check, `KD` deposit, `KP` payment, `KE` electronic, `KI` invest; stored as the letter after K), `P`, `T`, `L`, `M`, `S`/`E`/`$` (no remainder split added).
Accounts (`!Account`): `N`, `T`, `D`.

## Fields ignored (counted in `ignored_fields`)

- Transactions: `A` address lines, `F` reimbursable flag, `%` split percent, `1`-`7` amortization, `I`/`Q`/`Y`/`O` investment fields, any other code.
- Categories: `T` tax-related, `R` tax schedule, `B` budget, any other code.
- Accounts: `L` credit limit, `/` balance date, `$` balance, any other code.
- Memorized: `A`, `1`-`7` amortization, any other code.

## Fixture `core/tests/fixtures/sample.qif` (invented data)

Windows-1252, CRLF. Expected parse:

| Account | Kind | Txns | Ending balance (cents) |
|---|---|---|---|
| Checking | Bank | 16 | 25294 |
| Rainy Day Savings | Bank | 4 | 80125 |
| Vacation Savings | Bank | 5 | 30000 |
| Visa Card | CCard | 4 | -14347 |
| Wallet | Cash | 2 | 5525 |
| House | Oth A | 2 | 25100000 |
| Brokerage IRA | Invst | 0 | 0 |

Other counts: 15 categories (2 income; `Auto:Fuel:Premium` is 3 deep), 4 memorized (`P`,`C`,`D`,`P`; the last, Split Mart, has 2 splits), `unknown_sections` = {`Type:Class`: 1, `Type:Invst`: 2}, `ignored_fields` = {`Account:L`: 1, `Type:Bank:A`: 2, `Type:Cat:T`: 1}, 1 warning (T/U differ on Café Olé).

Every account opens with `L[Itself]` on 1/1/2026 (Vacation Savings at 0.00).

Transfer pairs (exported from both sides; dates 2026):

| Date | From → To | Amount | Notes |
|---|---|---|---|
| 1/10 | Checking → Rainy Day Savings | 200.00 | one pair |
| 1/15 | Checking → Vacation Savings | 50.00 | three identical pairs |
| 1/20 | Checking split → Rainy Day Savings | 100.00 | split line 1; mirror is a whole txn |
| 1/20 | Checking split → Vacation Savings | 150.00 | split line 2 (memo "Beach trip"); mirror is a whole txn |
| 1/27 | Checking → Visa Card | 150.00 | card payment, + on card |
| 1/28 | Checking → House | 1,000.00 | to the Oth A account |

Unpaired: Checking 1/29/2026 -75.00 `L[Old Brokerage]` (account missing from export).

Other Checking cases: 1/5 payee `Café Olé` (byte 0xE9), T -12.50 / U -12.00; 1/20 split -300.00 (two transfers + Utilities:Electric -50.00); 1/22 Salary +2,500.00 cleared `c`; 1/25 void, chk 1001, payee "Hardware Barn", 0.00; 1/26 split -80.00 with -50 + -20 + remainder -10.00 uncategorized; 1/30 `Auto:Fuel:Premium/Business` (class stripped); 12/31/1999 Bank Fees -5.00 (with two ignored `A` lines); 2/1/2026 Rent -1,234.56.
