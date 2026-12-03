#!/bin/sh
# Checks the app's plain logic (suggestions, look-alike payees, dates) without Xcode.
set -e
cd "$(dirname "$0")"
out=$(mktemp -d); trap 'rm -rf "$out"' EXIT
swiftc -o "$out/checks" Ledger/Format.swift Ledger/Matching.swift Checks/main.swift
"$out/checks"
"$out/checks" -AppleLocale de_DE
"$out/checks" -AppleLocale th_TH@calendar=buddhist
