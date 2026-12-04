# Ledger

A private Quicken replacement for a couple of people: a Rust core (`core/`) with native apps for macOS (`mac/`), Windows (`windows/`) and later Linux (planned; there is no `linux/` folder yet). Each person keeps one SQLite `.ldg` file on their own computer. See `docs/SPEC.md` and `plans/ledger-build-plan.md`.

**Real financial data never goes in this repo.** QIF exports, `.ldg` files and backups live only in `private/`, which is gitignored. Tests use invented fixtures.

After cloning, run `scripts/install-hooks.sh` once. It installs a pre-commit hook that refuses `private/` and any `*.qif`, `*.ldg` or `*.qdf` outside `core/tests/fixtures/`.
