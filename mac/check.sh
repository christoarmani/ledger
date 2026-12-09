#!/bin/sh
# Checks the app's plain logic (suggestions, look-alike payees, dates, the register's rules, synced folders, account order,
# the Dashboard's periods and money axis, date keys, the card sign, schedule renames)
# without Xcode's build.
# The register's rules run on the real core, built first for this Mac.
set -e
cd "$(dirname "$0")"
ARCHS=$(uname -m) ./build-core.sh
out=$(mktemp -d); trap 'rm -rf "$out"' EXIT
swiftc -swift-version 6 -target "$(uname -m)-apple-macos15.0" -o "$out/checks" -I Generated -L Generated -lledger_core \
  Generated/ledger_core.swift Ledger/Format.swift Ledger/SuggestField.swift Ledger/RegisterState.swift Ledger/AppModel.swift Checks/main.swift
"$out/checks"
"$out/checks" -AppleLocale de_DE
"$out/checks" -AppleLocale th_TH@calendar=buddhist
