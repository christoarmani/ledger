# Bindings (plan step 1)

The bindings surface is `core/src/ffi.rs` (`LedgerFile` and most plain functions), plus the plain functions marked
`#[uniffi::export]` where their rules live: `text.rs` (money, dates, suggestions, look-alike payees), `payees.rs` (`payee_fill`) and
`schedules.rs` (`schedule_catch_up_count`, `schedule_due_from`). UniFFI is pinned to **0.32.0** because the C# generator,
NordSecurity `uniffi-bindgen-cs` **v0.12.0+v0.32.0**, supports exactly that version. Upgrade both together.

## Mac (Swift) — verified 2026-12-01

- Apple-chip Mac, Rust 1.100.1 (rustup), Swift from Xcode.
- Swift bindings come from the workspace's own generator, `tools/uniffi-bindgen`.
- Ran: `spikes/swift/run.sh` (built the core, regenerated the bindings, ran the spike). `spikes/` was deleted on
  2026-12-04 once both apps existed; it is in git history before then.

Output (step 1 lines, then the step 10 scenario):
```
core_version: 0.1.0
balance cents: -114548
caught NotFound id: 42
memo set: a memo | memo empty: nil
rows: 50000 last payee: Payee 49999 in 42.2 ms
reconcile difference: 0
schedule entries: 1
second open: AlreadyOpen
balance Checking: 25000
balance Savings: 25000
unmatched transfers: 0
```

Notes from the Mac:
- The error type is `LedgerError` across the bindings (Swift already has a type called `Error`).
- No parameter or field may be named `void` (it breaks the generated C header); the field is `is_void`.
- Dates cross as `"YYYY-MM-DD"` strings (a UniFFI custom type over `chrono::NaiveDate`).

## Windows (C#) — verified 2026-12-01

- Windows 11 Pro, AMD Ryzen 7 7800X3D (x64, `x86_64-pc-windows-msvc`).
- Rust 1.100.1 (rustup, MSVC), Visual Studio 2022 Build Tools with the C++ workload, .NET SDK 8.0.428, all installed with winget. (The apps now target .NET 10: `net10.0`.)
- C# bindings from NordSecurity `uniffi-bindgen-cs` **v0.12.0+v0.32.0** (`cargo install --git ... --tag`).
- Ran: `powershell -ExecutionPolicy Bypass -File spikes\csharp\run.ps1` (built `ledger_core.dll`, regenerated
  the bindings into `spikes\csharp\gen\`, ran the console app). Deleted with `spikes/` on 2026-12-04.

Output, identical to the Mac's eleven lines (timing differs):
```
core_version: 0.1.0
balance cents: -114548
caught NotFound id: 42
memo set: a memo | memo empty: nil
rows: 50000 last payee: Payee 49999 in 20.8 ms
reconcile difference: 0
schedule entries: 1
second open: AlreadyOpen
balance Checking: 25000
balance Savings: 25000
unmatched transfers: 0
```
The 50,000-row list took 14–21 ms across runs. `cargo test --workspace` also passed on this PC (48 tests then, restore included; 90 on 2026-12-04, 96 after round 2).

Notes from Windows (useful for the WinUI app):
- Generated records use PascalCase properties (`Cents`, `Memo`, `DifferenceCents`), but error-variant fields keep
  the Rust name (the spike's `SpikeException.NotFound.id`).
- `Vec<T>` crosses as `T[]`, not `List<T>`. `NaiveDate` is `using NaiveDate = String`.
- Generated types are `internal`, so the generated file must be compiled into the app project itself.
- The generator only writes `gen\ledger_core.cs`; SDK projects compile it from there, so it must not also be copied
  next to the project (that duplicated every type). The project needs `ImplicitUsings` and `AllowUnsafeBlocks`.
- The generator tries to format with CSharpier and warns if it isn't installed; that's harmless.
