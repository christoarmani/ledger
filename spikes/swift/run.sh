#!/bin/sh
# Builds the core, regenerates Swift bindings, runs the spike.
set -e
cd "$(dirname "$0")"
(cd ../.. && cargo build -p ledger_core --release && cargo run -q -p uniffi-bindgen -- generate --library target/release/libledger_core.a --language swift --out-dir spikes/swift/gen)
mkdir -p Sources/ledger_coreFFI
cp gen/ledger_coreFFI.h Sources/ledger_coreFFI/
printf 'module ledger_coreFFI {\n  header "ledger_coreFFI.h"\n  export *\n}\n' > Sources/ledger_coreFFI/module.modulemap
cp gen/ledger_core.swift Sources/Spike/ledger_core.swift
swift run -c release Spike
