#!/bin/sh
# Builds the Rust core for each arch in $ARCHS (default: both), lipos it, and regenerates the Swift bindings
# into mac/Generated/. Called by the Xcode build phase; can also be run by hand.
set -e
[ -f "$HOME/.cargo/env" ] && . "$HOME/.cargo/env"
cd "$(dirname "$0")/.."
OUT=mac/Generated
mkdir -p "$OUT"
libs=""
for arch in ${ARCHS:-arm64 x86_64}; do
  case $arch in arm64) t=aarch64-apple-darwin ;; x86_64) t=x86_64-apple-darwin ;; *) echo "unknown arch $arch"; exit 1 ;; esac
  MACOSX_DEPLOYMENT_TARGET=15.0 cargo build -q --locked -p ledger_core --release --target $t
  libs="$libs target/$t/release/libledger_core.a"
done
lipo -create $libs -output "$OUT/libledger_core.a"
first=$(echo $libs | cut -d' ' -f1)
cargo run -q --locked -p uniffi-bindgen -- generate --library "$first" --language swift --out-dir "$OUT"
printf 'module ledger_coreFFI {\n  header "ledger_coreFFI.h"\n  export *\n}\n' > "$OUT/module.modulemap"
rm -f "$OUT/ledger_coreFFI.modulemap"
