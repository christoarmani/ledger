# Ledger

A private Quicken replacement for a couple of people: a Rust core (`core/`) with native apps for macOS (`mac/`), Windows (`windows/`) and later Linux (planned; there is no `linux/` folder yet). Each person keeps one SQLite `.ldg` file on their own computer. See `docs/SPEC.md` and `plans/ledger-build-plan.md`.

**Real financial data never goes in this repo.** QIF exports, `.ldg` files and backups live only in `private/`, which is gitignored. Tests use invented fixtures.

After cloning, run `scripts/install-hooks.sh` once. It installs a pre-commit hook (`scripts/pre-commit`) that refuses anything under `private/`, any `*.qif`, `*.qdf`, `*.qfx`, `*.ofx`, `*.csv` or `*.restore-tmp`, `.ldg` files with their journals and partial copies, and `import-details.txt`. The only exception is `*.qif` directly in `core/tests/fixtures/`.

## Building

- Core: `cargo test --workspace` and `cargo clippy --workspace --all-targets -- -D warnings`.
- Mac: `mac/build-core.sh`, then open `mac/Ledger.xcodeproj` in Xcode (or `xcodebuild -project mac/Ledger.xcodeproj -scheme Ledger build`). `mac/check.sh` runs the Mac checks.
- Windows: `dotnet build windows/Ledger.slnx` (the build runs `windows/gen-bindings.ps1`, which builds the core and regenerates the bindings), then `dotnet test windows/Ledger.Tests`.
