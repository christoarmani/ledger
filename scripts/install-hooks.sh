#!/bin/sh
# Run once after cloning.
cd "$(git rev-parse --show-toplevel)" && cp scripts/pre-commit .git/hooks/pre-commit && chmod +x .git/hooks/pre-commit && echo "Hook installed."
