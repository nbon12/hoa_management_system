#!/usr/bin/env sh
# PreToolUse(Bash) hook: route the command through RTK so its output is token-optimized before it
# reaches the model context.
#
# rtk reads the tool payload on stdin and prints a `hookSpecificOutput` JSON rewrite (e.g.
# `git status` -> `rtk git status`). Its output is not trusted as is (spec 022 FR-F8):
# rtk-rewrite-guard.py accepts it only when the new command is the original with `rtk ` wrappers
# inserted and nothing else changed, and re-emits a minimal rewrite with no permission decision.
# Anything else, and any missing piece (rtk not installed, no python3, rtk erroring), means no
# output and exit 0: Claude runs the original command untouched.
RTK="${HOME}/.local/bin/rtk"
[ -x "$RTK" ] || RTK="$(command -v rtk 2>/dev/null || true)"
[ -n "$RTK" ] && [ -x "$RTK" ] || exit 0
command -v python3 >/dev/null 2>&1 || exit 0

TMP="$(mktemp -d 2>/dev/null)" || exit 0
trap 'rm -rf "$TMP"' EXIT
cat > "$TMP/payload.json"
"$RTK" hook claude < "$TMP/payload.json" > "$TMP/rtk.json" 2>/dev/null || exit 0
python3 "$(dirname "$0")/rtk-rewrite-guard.py" "$TMP/payload.json" "$TMP/rtk.json"
exit 0
