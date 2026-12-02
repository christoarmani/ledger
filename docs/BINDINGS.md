# Bindings (plan step 1)

The bindings surface is `core/src/ffi.rs` only. UniFFI is pinned to **0.32.0** because the C# generator,
NordSecurity `uniffi-bindgen-cs` **v0.12.0+v0.32.0**, supports exactly that version. Upgrade both together.

## Mac (Swift) — verified 2026-12-01

- Apple-chip Mac, Rust 1.100.1 (rustup), Swift from Xcode.
- Swift bindings come from the workspace's own generator, `tools/uniffi-bindgen`.
- Run: `spikes/swift/run.sh` (builds the core, regenerates the bindings, runs the spike).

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

## Windows (C#) — NOT YET VERIFIED (needs the Windows PC)

1. Install Rust (rustup, MSVC toolchain), Visual Studio Build Tools with the C++ workload, the .NET 8 SDK, git and Claude Code.
2. `git clone https://github.com/christoarmani/ledger.git`, then `sh scripts/install-hooks.sh` (from Git Bash).
3. `powershell -ExecutionPolicy Bypass -File spikes\csharp\run.ps1`
   It picks `x86_64-` or `aarch64-pc-windows-msvc` from `%PROCESSOR_ARCHITECTURE%`, builds `ledger_core.dll`,
   installs `uniffi-bindgen-cs` at the pinned tag, generates the C# file and runs the console app.
4. The output must match the Mac's eleven lines (timing will differ). `Program.cs` was written on the Mac without a
   compiler, so generated names (namespace, `LedgerCoreMethods`, `SpikeException.NotFound`, field casing) may need small fixes.
5. Record the exact versions, chip and timing here. If the C# bindings can't be made to work, stop and tell Chris
   (fallback: hand-written C ABI with JSON strings).
