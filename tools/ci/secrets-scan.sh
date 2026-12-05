#!/usr/bin/env bash
# LH-091: secrets scan. Fails when the repository looks like it carries a real credential.
# Usage: tools/ci/secrets-scan.sh [path]   (default: the repository root)
set -u
ROOT=${1:-$(git rev-parse --show-toplevel 2>/dev/null || pwd)}
cd "$ROOT" || exit 2
status=0

# 1. Well-known credential shapes anywhere outside the docs and the tests.
patterns='AKIA[0-9A-Z]{16}|-----BEGIN [A-Z ]*PRIVATE KEY-----|ghp_[A-Za-z0-9]{30,}|sk_live_[A-Za-z0-9]{20,}|postgres(ql)?://[^:/\s]+:[^@\s]+@'
hits=$(grep -rnEI "$patterns" --include='*.cs' --include='*.json' --include='*.yml' --include='*.yaml' --include='*.sh' --include='*.csproj' --include='*.props' . 2>/dev/null | grep -v '^./tests/' || true)
if [ -n "$hits" ]; then echo "possible credential:"; echo "$hits"; status=1; fi

# 2. An assignment of a long literal to a secret-sounding name in application code.
assign=$(grep -rnEI '(password|passwd|secret|api[_-]?key|token)[[:space:]]*[:=][[:space:]]*"[^"$]{16,}"' \
  --include='*.cs' --include='*.json' --include='*.yml' --include='*.yaml' . 2>/dev/null \
  | grep -v '^./tests/' | grep -v 'PasswordHash' || true)
if [ -n "$assign" ]; then echo "hard-coded secret-like value:"; echo "$assign"; status=1; fi

# 3. A committed environment file.
envs=$(git ls-files 2>/dev/null | grep -E '(^|/)\.env(\.|$)|appsettings\.Production\.json$' || true)
if [ -n "$envs" ]; then echo "environment file committed:"; echo "$envs"; status=1; fi

if [ "$status" -eq 0 ]; then echo "secrets scan: clean"; else echo "secrets scan: FAILED"; fi
exit "$status"
