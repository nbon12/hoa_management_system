#!/usr/bin/env bash
# 021-E (US4 scenario 3): the branch name is PR-controlled. It arrives as data (env RAW_BRANCH, never
# `${{ }}`-interpolated into a shell line), must match a safe pattern, and only then is printed for use
# as a scanner argument. Exit 1 on anything else.
set -euo pipefail
re='^[A-Za-z0-9._/-]{1,200}$'
if ! [[ "${RAW_BRANCH:-}" =~ $re ]]; then
  echo "::error::Branch name contains characters outside [A-Za-z0-9._/-]; refusing to pass it to the scanner." >&2
  exit 1
fi
printf '%s\n' "$RAW_BRANCH"
