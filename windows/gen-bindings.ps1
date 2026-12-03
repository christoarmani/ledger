# Builds ledger_core.dll for this PC's chip and regenerates the C# bindings into LedgerKit\Generated.
# Run by LedgerKit.csproj before every build; files are only rewritten when they change.
param([string]$Arch = $env:PROCESSOR_ARCHITECTURE)
$ErrorActionPreference = "Stop"
$target = if ($Arch -eq "ARM64") { "aarch64-pc-windows-msvc" } else { "x86_64-pc-windows-msvc" }
$root = Resolve-Path "$PSScriptRoot\.."
$kit = "$PSScriptRoot\LedgerKit"

function Copy-IfChanged($from, $to) {
    if (-not (Test-Path $to) -or (Get-FileHash $from).Hash -ne (Get-FileHash $to).Hash) { Copy-Item $from $to -Force }
}

cargo build -p ledger_core --release --target $target --manifest-path "$root\Cargo.toml" --quiet
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
$dll = "$root\target\$target\release\ledger_core.dll"

if (-not (Get-Command uniffi-bindgen-cs -ErrorAction SilentlyContinue)) {
    cargo install uniffi-bindgen-cs --git https://github.com/NordSecurity/uniffi-bindgen-cs --rev fc32e9bbf91ee66b0b92241f575cbce1bf5e3151 # v0.12.0+v0.32.0
}
$tmp = Join-Path ([IO.Path]::GetTempPath()) "ledger-bindgen"
uniffi-bindgen-cs --library $dll --out-dir $tmp 2>&1 | Where-Object { $_ -notmatch "CSharpier" }
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

New-Item -ItemType Directory -Force "$kit\Generated", "$kit\native" | Out-Null
Copy-IfChanged "$tmp\ledger_core.cs" "$kit\Generated\ledger_core.cs"
Copy-IfChanged $dll "$kit\native\ledger_core.dll"
