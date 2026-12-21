#!/usr/bin/env python3
"""021-E FR-E6 / T006: fail if any third-party `uses:` is not pinned to a 40-character commit SHA.

Scans .github/workflows/*.yml|*.yaml and .github/actions/**/action.yml|yaml (or the paths given as
arguments). Local actions (`./...`) and `docker://` refs are not third-party and are skipped.
"""
import pathlib
import re
import sys

USES = re.compile(r"^\s*-?\s*uses:\s*['\"]?([^'\"\s#]+)")
PINNED = re.compile(r"^[^@\s]+@[0-9a-f]{40}$")


def default_files(root: pathlib.Path):
    gh = root / ".github"
    files = [*gh.glob("workflows/*.yml"), *gh.glob("workflows/*.yaml")]
    files += [*gh.glob("actions/**/action.yml"), *gh.glob("actions/**/action.yaml")]
    return sorted(files)


def violations(path: pathlib.Path):
    for n, line in enumerate(path.read_text(encoding="utf-8").splitlines(), 1):
        m = USES.match(line)
        if not m:
            continue
        ref = m.group(1)
        if ref.startswith("./") or ref.startswith("docker://"):
            continue
        if not PINNED.match(ref):
            yield n, ref


def main(argv):
    files = [pathlib.Path(a) for a in argv] or default_files(pathlib.Path.cwd())
    bad = [(f, n, ref) for f in files for n, ref in violations(f)]
    for f, n, ref in bad:
        print(f"::error file={f},line={n}::action '{ref}' is not pinned to a full commit SHA (021-E FR-E6)")
    if bad:
        return 1
    print(f"OK: every third-party action in {len(files)} file(s) is SHA-pinned.")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
