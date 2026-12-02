# Builds the core for this PC's chip, generates C# bindings, runs the spike.
$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot
$target = if ($env:PROCESSOR_ARCHITECTURE -eq "ARM64") { "aarch64-pc-windows-msvc" } else { "x86_64-pc-windows-msvc" }
rustup target add $target
Push-Location ../..
cargo build -p ledger_core --release --target $target
Pop-Location
cargo install uniffi-bindgen-cs --git https://github.com/NordSecurity/uniffi-bindgen-cs --tag v0.12.0+v0.32.0
uniffi-bindgen-cs --library ../../target/$target/release/ledger_core.dll --out-dir gen
Copy-Item ../../target/$target/release/ledger_core.dll .
dotnet run -c Release
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
