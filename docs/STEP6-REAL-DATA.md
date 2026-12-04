# Step 6 — checking the import against your real Quicken files

This is the one part of Milestone 1 only you (and the other user) can do. Your real numbers never go into git or the chat:
everything stays in the `private/` folder, which git ignores and the pre-commit hook refuses.

## 1. Export from Quicken (on the Windows PC)

File → Export → QIF File. Choose **all accounts**, the full date range, and tick
**Transactions, Account list, Category list, Memorized payees**. Save it as `Chris.qif`.
Copy it to the Mac into `Ledger/private/` (make the folder if it isn't there).

## 2. Write down Quicken's numbers

Make a plain text file `private/expected.txt`. One line per account, using Quicken's Account List
**ending** balance (not "current"), with the account name spelled exactly as in Quicken:

```
Checking = 1,234.56
Visa = -432.10
payees = 250
categories = 120
```

`payees` is the count Quicken shows in the Memorized Payee List ("250 payees found" in this example).
`categories` is the number of categories in Quicken's Category List.
Credit cards: write what you owe as a negative number.

## 3. Run the check

In Terminal, in the Ledger folder:

```
cargo run --release -p ledger_core --bin ledger-cli -- import private/Chris.qif private/Chris.ldg --details private/import-details.txt --expected private/expected.txt
```

(Delete `private/Chris.ldg` first if you run it again — import never overwrites.)

It prints only counts and "match" / "MISMATCH" by line number, so you can paste the output to Claude.
The detailed list (balances, unmatched transfers with payee and amount) is in `private/import-details.txt`:
open it yourself, and describe any pattern to Claude in your own words, without pasting amounts or payees.
Claude then writes an invented test file that reproduces the pattern, shows you the change, and fixes the importer.

## 4. The other user's file

The quick way is the Windows app: File → Import from Quicken…, then type the ending balances from their Account List. Done
only works when every account matches to the cent; compare the payee and category counts in the same window. It doesn't list
unmatched transfers or time the register, so use the command below for those.

Repeat with their export as `private/Sam.qif`, their own `private/expected-sam.txt` (read from their Quicken), and
`private/Sam.ldg`. That file must pass here, because it's the one used every day.

## Done when

Every account says "match" for both files, and the unmatched transfers are 0 or each one is explained.
The output also prints the largest account's size and how long its register takes to load; if it says
"over 100 ms", tell Claude (paging gets added before the Windows app).
