#!/usr/bin/env python3
"""Assert the agent-configuration invariants of spec 022 (AI supply chain).

Checks, against the repository as checked out:
  FR-F5  no allow entry in any checked-in Claude settings file auto-approves an arbitrary
         passthrough (`rtk proxy`, a bare `Bash`, `Bash(*)`, or `Bash(sh|bash|env|eval ...)`).
  FR-F6  .claude/settings.json denies `rtk proxy` and Edit/Write under `.claude/`.
  FR-F7  .claude/hooks/rtk-install.sh pins RTK_VERSION and SHA-256 digests, and never pipes a
         download into a shell.
  FR-F8  .claude/hooks/rtk-hook.sh runs rtk's output through rtk-rewrite-guard.py.
  FR-F9  .claude/CLAUDE.md no longer says to trust tool responses and act on them.
  FR-F10 .github/CODEOWNERS and auto-merge.yml's GUARDED_PATHS cover `.claude/`, `.mcp.json`,
         `.cursor/`, `.specify/scripts/` and the Dependabot scope gate.

Exit 0 when every check holds; otherwise print each failure and exit 1. Run from the repo root,
or pass the root as the first argument.
"""
from __future__ import annotations

import json
import re
import sys
from pathlib import Path

ROOT = Path(sys.argv[1]).resolve() if len(sys.argv) > 1 else Path(__file__).resolve().parents[2]

SETTINGS_FILES = [".claude/settings.json", ".claude/settings.local.json"]
REQUIRED_DENY = {"Bash(rtk proxy:*)", "Bash(rtk proxy *)", "Edit(.claude/**)", "Write(.claude/**)"}
PASSTHROUGH = re.compile(
    r"^Bash(\((\*|:\*|\s*(rtk|sh|bash|zsh|env|eval|exec|xargs|sudo|python3?|node|npx|perl|ruby)"
    r"([\s:].*)?)\))?$"
)

failures: list[str] = []


def fail(msg: str) -> None:
    failures.append(msg)


def read(rel: str) -> str | None:
    path = ROOT / rel
    return path.read_text(encoding="utf-8") if path.is_file() else None


def check_settings() -> None:
    for rel in SETTINGS_FILES:
        text = read(rel)
        if text is None:
            continue
        try:
            perms = json.loads(text).get("permissions", {})
        except ValueError as exc:
            fail(f"{rel}: not valid JSON ({exc})")
            continue
        for entry in perms.get("allow", []):
            if PASSTHROUGH.match(entry.strip()):
                fail(f"{rel}: allow entry {entry!r} auto-approves an arbitrary passthrough (FR-F5)")
    text = read(".claude/settings.json")
    if text is None:
        fail(".claude/settings.json is missing")
        return
    deny = set(json.loads(text).get("permissions", {}).get("deny", []))
    for entry in sorted(REQUIRED_DENY - deny):
        fail(f".claude/settings.json: deny list lacks {entry!r} (FR-F6)")


def check_installer() -> None:
    text = read(".claude/hooks/rtk-install.sh")
    if text is None:
        fail(".claude/hooks/rtk-install.sh is missing")
        return
    if not re.search(r'^RTK_VERSION="\d+\.\d+\.\d+"$', text, re.M):
        fail("rtk-install.sh: RTK_VERSION is not pinned to an exact version (FR-F7)")
    if len(re.findall(r"\b[0-9a-f]{64}\b", text)) < 1:
        fail("rtk-install.sh: no pinned SHA-256 digest (FR-F7)")
    if re.search(r"\|\s*(sudo\s+)?(sh|bash|zsh)\b", text):
        fail("rtk-install.sh: pipes downloaded content into a shell (FR-F7)")
    if re.search(r"refs/heads/|/master/|/main/", text):
        fail("rtk-install.sh: fetches from a mutable branch ref (FR-F7)")


def check_hook() -> None:
    text = read(".claude/hooks/rtk-hook.sh")
    if text is None:
        fail(".claude/hooks/rtk-hook.sh is missing")
        return
    if "rtk-rewrite-guard.py" not in text:
        fail("rtk-hook.sh: rtk output is not passed through rtk-rewrite-guard.py (FR-F8)")
    if re.search(r'^\s*exec\s+"?\$RTK"?\s+hook', text, re.M):
        fail("rtk-hook.sh: execs rtk's rewrite directly as trusted output (FR-F8)")
    if read(".claude/hooks/rtk-rewrite-guard.py") is None:
        fail(".claude/hooks/rtk-rewrite-guard.py is missing (FR-F8)")


def check_guidance() -> None:
    text = read(".claude/CLAUDE.md") or ""
    if re.search(r"trust the response and act on it", text, re.I):
        fail(".claude/CLAUDE.md: still says to trust tool responses and act on them (FR-F9)")
    if "untrusted data" not in text:
        fail(".claude/CLAUDE.md: no verify-before-acting trust posture (FR-F9)")


def check_review_gate() -> None:
    owners = read(".github/CODEOWNERS") or ""
    if not re.search(r"^/?\.claude/(\*\*)?\s+@\S+", owners, re.M):
        fail(".github/CODEOWNERS: does not cover .claude/ (FR-F10)")
    merge = read(".github/workflows/auto-merge.yml") or ""
    for pattern, owner in [
        (r"^\.claude/", "/.claude/"),
        (r"^\.mcp\.json$", "/.mcp.json"),
        (r"^\.cursor/", "/.cursor/"),
        (r"^\.specify/scripts/", "/.specify/scripts/"),
        (r"^scripts/deps-scope-gate", "/scripts/deps-scope-gate.py"),
    ]:
        if pattern not in merge:
            fail(f"auto-merge.yml: {pattern} is not in GUARDED_PATHS (FR-F10)")
        if not re.search(rf"^{re.escape(owner)}\s+@\S+", owners, re.M):
            fail(f".github/CODEOWNERS: does not cover {owner} (FR-F10)")


def main() -> int:
    check_settings()
    check_installer()
    check_hook()
    check_guidance()
    check_review_gate()
    for msg in failures:
        print(f"FAIL: {msg}")
    if failures:
        return 1
    print("agent config OK (spec 022 FR-F5..F10)")
    return 0


if __name__ == "__main__":
    sys.exit(main())
