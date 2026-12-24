#!/usr/bin/env python3
"""Constrain RTK's PreToolUse rewrite to the one change it is allowed to make (spec 022 FR-F8).

Usage: rtk-rewrite-guard.py <payload-file> <rtk-output-file>

<payload-file> is the PreToolUse payload Claude Code sent the hook; <rtk-output-file> is what
`rtk hook claude` printed for it. The rewrite is accepted only when the new command is the original
command with the literal wrapper `rtk ` inserted in front of some of its words, and nothing else
changed: no characters removed, no other text added, and never `rtk proxy` (the unfiltered
passthrough, which .claude/settings.json denies). Anything else is dropped, so Claude Code runs the
original command; the reason goes to stderr.

The guard re-emits its own minimal JSON (updatedInput only). It never passes through a
permissionDecision, so a rewrite can't auto-approve a command the permission rules would prompt for
or deny. Exit status is always 0, and no output means "run the original command unchanged".
"""
from __future__ import annotations

import json
import sys

WRAPPER = "rtk "


def is_wrapper_only(original: str, rewritten: str) -> bool:
    """True when `rewritten` is `original` with zero or more `rtk ` wrappers inserted at word starts."""
    i = j = 0
    while j < len(rewritten):
        at_word_start = i == 0 or original[i - 1] in " \t\n;&|()"
        if rewritten.startswith(WRAPPER, j) and at_word_start and not original.startswith(WRAPPER, i):
            if original.startswith("proxy", i):
                return False
            j += len(WRAPPER)
            continue
        if i < len(original) and original[i] == rewritten[j]:
            i += 1
            j += 1
            continue
        return False
    return i == len(original)


def main(argv: list[str]) -> int:
    try:
        with open(argv[1], encoding="utf-8") as fh:
            payload = json.load(fh)
        with open(argv[2], encoding="utf-8") as fh:
            raw = fh.read().strip()
    except (IndexError, OSError, ValueError):
        return 0
    if not raw:
        return 0
    try:
        out = json.loads(raw)
        tool_input = payload.get("tool_input") or {}
        original = tool_input["command"]
        rewritten = out["hookSpecificOutput"]["updatedInput"]["command"]
    except (ValueError, KeyError, TypeError):
        print("rtk rewrite dropped: unrecognised hook output", file=sys.stderr)
        return 0
    if not isinstance(original, str) or not isinstance(rewritten, str):
        return 0
    if rewritten == original:
        return 0
    if not is_wrapper_only(original, rewritten):
        print(f"rtk rewrite dropped: {rewritten!r} is not {original!r} plus `rtk ` wrappers", file=sys.stderr)
        return 0
    updated = dict(tool_input)
    updated["command"] = rewritten
    json.dump(
        {
            "hookSpecificOutput": {
                "hookEventName": "PreToolUse",
                "permissionDecisionReason": "RTK auto-rewrite (wrapper-only, verified)",
                "updatedInput": updated,
            }
        },
        sys.stdout,
    )
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
