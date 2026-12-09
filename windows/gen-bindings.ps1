# Builds ledger_core.dll and regenerates the C# bindings into LedgerKit\Generated.
# Run by LedgerKit.csproj before every build; files are only rewritten when they change.
# -Arch is the chip the app is built for (x64 or ARM64), passed down by Ledger.csproj; empty means this PC's chip.
param([string]$Arch)
if (-not $Arch) { $Arch = $env:PROCESSOR_ARCHITECTURE }
$ErrorActionPreference = "Stop"
$target = if ($Arch -eq "ARM64") { "aarch64-pc-windows-msvc" } else { "x86_64-pc-windows-msvc" }
$root = Resolve-Path "$PSScriptRoot\.."
$kit = "$PSScriptRoot\LedgerKit"

function Copy-IfChanged($from, $to) {
    if (-not (Test-Path $to) -or (Get-FileHash $from).Hash -ne (Get-FileHash $to).Hash) { Copy-Item $from $to -Force }
}

# Built for another chip than this PC's, Rust needs that chip's standard library first.
if ((rustup target list --installed) -notcontains $target) { throw "Building for $Arch needs Rust's $target target. Install it with: rustup target add $target" }
cargo build -p ledger_core --release --locked --target $target --manifest-path "$root\Cargo.toml" --quiet
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
$dll = "$root\target\$target\release\ledger_core.dll"

if (-not (Get-Command uniffi-bindgen-cs -ErrorAction SilentlyContinue)) {
    cargo install --locked uniffi-bindgen-cs --git https://github.com/NordSecurity/uniffi-bindgen-cs --rev fc32e9bbf91ee66b0b92241f575cbce1bf5e3151 # v0.12.0+v0.32.0
}
$tmp = Join-Path ([IO.Path]::GetTempPath()) "ledger-bindgen"
uniffi-bindgen-cs --library $dll --out-dir $tmp 2>&1 | Where-Object { $_ -notmatch "CSharpier" }
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

New-Item -ItemType Directory -Force "$kit\Generated", "$kit\native" | Out-Null
Copy-IfChanged "$tmp\ledger_core.cs" "$kit\Generated\ledger_core.cs"
Copy-IfChanged $dll "$kit\native\ledger_core.dll"
