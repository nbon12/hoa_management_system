#!/usr/bin/env python3
"""Decide whether a Dependabot pull request is in the auto-merge scope (spec 022 FR-F1, FR-F3).

The Dependabot routine (.routines/dependabot-merge.md) runs this for every Dependabot PR and does
what it says. The decision uses structured metadata only: the author's login, the head and base
branches, the changed file names and the version strings on changed lines of those files. It never
reads the PR title, body, commit messages, comments, labels set by others, or release notes: that
text is written by whoever publishes the package, so it is data, never instructions.

Usage:
  gh api repos/<owner>/<repo>/pulls/<n> > pr.json
  gh api 'repos/<owner>/<repo>/pulls/<n>/files?per_page=100' > files.json
  gh api 'repos/<owner>/<repo>/pulls/<n>/commits?per_page=100' > commits.json
  python3 scripts/deps-scope-gate.py pr.json files.json commits.json

A file the API lists without a `patch` (a large lockfile) is deferred. The routine can add the patch
itself from `git diff <base.sha> <head.sha> -- <file>` before it runs the gate.

Prints one JSON object: {"decision": "in-scope" | "defer", "reasons": [...], "bump": "patch" |
"minor" | "major" | "unknown", "files": [...], "branch": "deps/...", "changes": [{"file", "line",
"from", "to"}, ...]}. `branch` and `changes` come from the head ref and the diff, never from
text. Exit 0 for in-scope, 3 for defer, 2 on bad input.
"""
from __future__ import annotations

import json
import re
import sys
from pathlib import PurePosixPath

TRUSTED_AUTHOR = "dependabot[bot]"
BASE_BRANCH = "main"
# Dependency manifests and lockfiles the routine may change. Anything else is out of scope,
# including .github/ (Actions bumps touch a guarded path and are the owner's to merge).
ALLOWED_FILES = re.compile(
    r"^(?!\.github/)(.*/)?(package\.json|package-lock\.json|[^/]+\.csproj|"
    r"Directory\.Packages\.props|packages\.lock\.json|global\.json|requirements[^/]*\.txt)$"
)
MAX_FILES = 20
VERSION = re.compile(r"(\d+)\.(\d+)\.(\d+)")
RANK = {"none": 0, "patch": 1, "minor": 2, "major": 3, "unknown": 4}


def bump_of(old: tuple[int, ...], new: tuple[int, ...]) -> str:
    if new < old:
        return "unknown"  # a downgrade is never a routine update
    if new[0] != old[0]:
        return "major"
    if old[0] == 0 and new[1] != old[1]:
        return "major"  # 0.x minor bumps are breaking under semver
    if new[1] != old[1]:
        return "minor"
    if new[2] != old[2]:
        return "patch"
    return "none"


TRUSTED_REGISTRY = "https://registry.npmjs.org/"
RESOLVED = re.compile(r'"resolved"\s*:\s*"([^"]*)"')
# Markers on an added line that a routine version bump never needs: install scripts, packages from
# outside the registry, local links, alternative package indexes.
DANGEROUS = re.compile(
    r'"hasInstallScript"|"link"\s*:\s*true|"(file|link|git\+[a-z]+|github|gitlab|bitbucket):'
    r'|git\+(https?|ssh)://|http://|--(extra-)?index-url|--find-links|--trusted-host'
)
LOCKFILE = re.compile(r"(^|/)(package-lock\.json|packages\.lock\.json)$")
INTEGRITY = re.compile(r'^\s*"(integrity|contentHash)"\s*:')


def hunks(patch: str) -> list[tuple[list[str], list[str]]]:
    out: list[tuple[list[str], list[str]]] = []
    for line in patch.splitlines():
        if line.startswith("@@") or not out:
            out.append(([], []))
            if line.startswith("@@"):
                continue
        if line.startswith("-") and not line.startswith("---"):
            out[-1][0].append(line[1:])
        elif line.startswith("+") and not line.startswith("+++"):
            out[-1][1].append(line[1:])
    return out


def bump_of_patch(patch: str, lockfile: bool, changes: list | None = None) -> str:
    """Worst bump across removed/added line pairs that differ only in their version strings.

    In a manifest every changed line must be such a pair, or the result is "unknown". In a
    lockfile, lines without a counterpart (transitive packages added or dropped) and integrity
    hashes are ignored.
    """
    worst = "none"
    for removed, added in hunks(patch):
        free = list(added)
        for old_line in removed:
            if INTEGRITY.match(old_line):
                continue
            key = VERSION.sub("V", old_line)
            match = next((n for n in free if VERSION.sub("V", n) == key), None)
            if match is None:
                if lockfile:
                    continue
                return "unknown"
            free.remove(match)
            for o, n in zip(VERSION.findall(old_line), VERSION.findall(match)):
                b = bump_of(tuple(map(int, o)), tuple(map(int, n)))
                if changes is not None and o != n:
                    changes.append({"line": match.strip()[:200], "from": ".".join(o), "to": ".".join(n)})
                if RANK[b] > RANK[worst]:
                    worst = b
        leftover = [n for n in free if not INTEGRITY.match(n)]
        if leftover and not lockfile:
            return "unknown"
    return worst


def supply_chain_issues(f: dict) -> list[str]:
    """Problems on the added lines of one file, manifest or lockfile alike."""
    issues: list[str] = []
    name = f.get("filename", "")
    for line in (f.get("patch") or "").splitlines():
        if not line.startswith("+") or line.startswith("+++"):
            continue
        m = RESOLVED.search(line)
        if m and not m.group(1).startswith(TRUSTED_REGISTRY):
            issues.append(f"{name}: resolves a package from outside {TRUSTED_REGISTRY}")
        if DANGEROUS.search(line):
            issues.append(f"{name}: adds an install script, link or non-registry source")
    return sorted(set(issues))


def commit_issues(commits: list[dict]) -> list[str]:
    if not commits:
        return ["no commits listed for the head branch"]
    for c in commits:
        author = (c.get("author") or {}).get("login")
        verified = (((c.get("commit") or {}).get("verification")) or {}).get("verified")
        if author != TRUSTED_AUTHOR or verified is not True:
            return [f"commit {str(c.get('sha', ''))[:7]} is not a verified commit by {TRUSTED_AUTHOR}"]
    return []


def decide(pr: dict, files: list[dict], commits: list[dict]) -> dict:
    reasons: list[str] = []
    reasons += commit_issues(commits)
    if (pr.get("user") or {}).get("login") != TRUSTED_AUTHOR:
        reasons.append(f"author is not {TRUSTED_AUTHOR}")
    if not str((pr.get("head") or {}).get("ref", "")).startswith("dependabot/"):
        reasons.append("head branch is not a dependabot/ branch")
    head_repo = ((pr.get("head") or {}).get("repo") or {}).get("full_name")
    base_repo = ((pr.get("base") or {}).get("repo") or {}).get("full_name")
    if head_repo is None or head_repo != base_repo:
        reasons.append("head branch is not in this repository")
    if (pr.get("base") or {}).get("ref") != BASE_BRANCH:
        reasons.append(f"base is not {BASE_BRANCH}")
    if pr.get("state") != "open":
        reasons.append("PR is not open")

    names = [f.get("filename", "") for f in files]
    if not names:
        reasons.append("no changed files")
    if len(names) > MAX_FILES:
        reasons.append(f"more than {MAX_FILES} files changed")
    for name in names:
        if not ALLOWED_FILES.match(name) or ".." in PurePosixPath(name).parts:
            reasons.append(f"changes a file outside dependency manifests: {name}")
    for f in files:
        if f.get("status", "modified") != "modified":
            reasons.append(f"file {f.get('filename', '')} is {f.get('status')}, not modified")
        prev = f.get("previous_filename")
        if prev and (not ALLOWED_FILES.match(prev) or ".." in PurePosixPath(prev).parts):
            reasons.append(f"renames a file from outside dependency manifests: {prev}")

    # Manifests say what was asked for; lockfiles are judged only when no manifest changed.
    manifests = [f for f in files if not LOCKFILE.search(f.get("filename", ""))]
    judged = manifests or files
    for f in files:
        if "patch" not in f:
            reasons.append(f"no diff for {f.get('filename', '')}; it can't be checked")
        reasons += supply_chain_issues(f)

    worst = "none"
    changes: list[dict] = []
    for f in judged:
        lock = bool(LOCKFILE.search(f.get("filename", "")))
        found: list[dict] = []
        b = "unknown" if "patch" not in f else bump_of_patch(f["patch"], lock, found)
        changes += [{"file": f.get("filename", ""), **c} for c in found]
        if RANK[b] > RANK[worst]:
            worst = b
    if worst == "none":
        worst = "unknown"  # no version change found at all
    if worst in ("major", "unknown"):
        reasons.append(f"update type is {worst}; only patch and minor are in scope")

    return {
        "decision": "defer" if reasons else "in-scope",
        "reasons": reasons,
        "bump": worst,
        "files": names,
        # What the routine may name its branch and PR after: the head ref and the changed lines.
        "branch": "deps/" + str((pr.get("head") or {}).get("ref", "")).removeprefix("dependabot/"),
        "changes": changes,
    }


def main(argv: list[str]) -> int:
    try:
        with open(argv[1], encoding="utf-8") as fh:
            pr = json.load(fh)
        with open(argv[2], encoding="utf-8") as fh:
            files = json.load(fh)
        with open(argv[3], encoding="utf-8") as fh:
            commits = json.load(fh)
        if not isinstance(pr, dict) or not isinstance(files, list) or not isinstance(commits, list):
            raise ValueError("expected a PR object, a files list and a commits list")
    except (IndexError, OSError, ValueError) as exc:
        print(json.dumps({"decision": "defer", "reasons": [f"bad input: {exc}"]}))
        return 2
    result = decide(pr, files, commits)
    print(json.dumps(result))
    return 0 if result["decision"] == "in-scope" else 3


if __name__ == "__main__":
    sys.exit(main(sys.argv))
