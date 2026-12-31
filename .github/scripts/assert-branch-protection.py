#!/usr/bin/env python3
"""021-E FR-E7 / US3 scenario 2 / T016: main can't be merged without the required status checks.

Compares the live protection of the default branch with `.github/branch-protection.json`:
  * the branch is protected and every check listed there is a required status check;
  * no human review is required (FR-E7a, status-checks-only: an automated actor may merge on green).

Usage: assert-branch-protection.py [--branch-json FILE --rules-json FILE]
With no files it reads the live setting through `gh api` (any token with read access works:
`repos/{repo}/branches/{branch}` and `repos/{repo}/rules/branches/{branch}` need no admin scope).
"""
import json
import os
import pathlib
import subprocess
import sys

HERE = pathlib.Path(__file__).resolve().parent
EXPECTED = HERE.parent / "branch-protection.json"


def gh(path):
    out = subprocess.run(["gh", "api", path], check=True, capture_output=True, text=True).stdout
    return json.loads(out)


def check(expected, branch, rules):
    errs = []
    if not branch.get("protected"):
        errs.append(f"branch '{expected['branch']}' is not protected")
    prot = (branch.get("protection") or {}).get("required_status_checks") or {}
    live = set(prot.get("contexts") or []) | {c.get("context") for c in prot.get("checks") or []}
    for name in expected["required_status_checks"]:
        if name not in live:
            errs.append(f"required status check '{name}' is missing from the live protection")
    if prot.get("enforcement_level") in (None, "off"):
        errs.append("required status checks are not enforced")
    for rule in rules or []:
        if rule.get("type") == "pull_request":
            count = (rule.get("parameters") or {}).get("required_approving_review_count", 0)
            if count != expected["required_approving_review_count"]:
                errs.append(f"a ruleset requires {count} approving review(s); FR-E7a is status-checks-only")
    return errs


def main(argv):
    expected = json.loads(EXPECTED.read_text())
    if argv:
        args = dict(zip(argv[::2], argv[1::2]))
        branch = json.loads(pathlib.Path(args["--branch-json"]).read_text())
        rules = json.loads(pathlib.Path(args["--rules-json"]).read_text())
    else:
        repo = os.environ.get("GITHUB_REPOSITORY") or "nbon12/hoa_management_system"
        branch = gh(f"repos/{repo}/branches/{expected['branch']}")
        rules = gh(f"repos/{repo}/rules/branches/{expected['branch']}")
    errs = check(expected, branch, rules)
    for e in errs:
        print(f"::error file=.github/branch-protection.json::{e} (021-E FR-E7)")
    if not errs:
        print(f"OK: '{expected['branch']}' requires all {len(expected['required_status_checks'])} recorded checks and no review.")
    return 1 if errs else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
