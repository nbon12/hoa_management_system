#!/usr/bin/env python3
"""021-E FR-E8/FR-E9 / T008: container images are non-root and digest-pinned; compose binds to loopback.

Dockerfiles (default: every tracked Dockerfile outside node_modules):
  * every external `FROM` is pinned with `@sha256:<64 hex>` (a `FROM <earlier stage>` is fine);
  * the final stage declares a `USER` that is not root/0.
Compose files (default: docker-compose.yaml/.yml at the repo root):
  * every `image:` is digest-pinned;
  * every published port binds to 127.0.0.1 (management/data services must not listen on all interfaces).
"""
import pathlib
import re
import sys

import yaml

FROM = re.compile(r"^\s*FROM\s+(?:--platform=\S+\s+)?(\S+)(?:\s+AS\s+(\S+))?", re.I)
USER = re.compile(r"^\s*USER\s+(\S+)", re.I)
DIGEST = re.compile(r"@sha256:[0-9a-f]{64}$")


def check_dockerfile(path: pathlib.Path):
    errs, stages, final_user = [], set(), None
    for n, line in enumerate(path.read_text(encoding="utf-8").splitlines(), 1):
        m = FROM.match(line)
        if m:
            image, alias = m.group(1), m.group(2)
            if image.lower() not in stages and image != "scratch" and not DIGEST.search(image):
                errs.append((n, f"base image '{image}' is not digest-pinned (@sha256:...)"))
            if alias:
                stages.add(alias.lower())
            final_user = None  # USER resets per stage; only the final stage's counts
            continue
        u = USER.match(line)
        if u:
            final_user = u.group(1).split(":")[0]
    if final_user is None or final_user in ("root", "0"):
        errs.append((0, "final stage does not switch to a non-root USER"))
    return errs


def check_compose(path: pathlib.Path):
    errs = []
    doc = yaml.safe_load(path.read_text(encoding="utf-8")) or {}
    for name, svc in (doc.get("services") or {}).items():
        image = svc.get("image")
        if image and not DIGEST.search(image):
            errs.append((0, f"service '{name}' image '{image}' is not digest-pinned"))
        for p in svc.get("ports") or []:
            spec = str(p.get("published", "")) if isinstance(p, dict) else str(p)
            host_ip = p.get("host_ip") if isinstance(p, dict) else (spec.split(":")[0] if spec.count(":") >= 2 else None)
            if host_ip != "127.0.0.1":
                errs.append((0, f"service '{name}' port '{spec}' is not bound to 127.0.0.1"))
    return errs


def default_files(root: pathlib.Path):
    dockerfiles = sorted(p for p in root.rglob("Dockerfile") if "node_modules" not in p.parts and ".git" not in p.parts)
    compose = [p for p in (root / "docker-compose.yaml", root / "docker-compose.yml") if p.exists()]
    return dockerfiles + compose


def main(argv):
    files = [pathlib.Path(a) for a in argv] or default_files(pathlib.Path.cwd())
    failed = False
    for f in files:
        errs = check_compose(f) if f.name.startswith("docker-compose") else check_dockerfile(f)
        for n, e in errs:
            failed = True
            loc = f",line={n}" if n else ""
            print(f"::error file={f}{loc}::{e} (021-E FR-E8/E9)")
    if not failed:
        print(f"OK: {len(files)} container file(s) are non-root, digest-pinned and loopback-bound.")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
