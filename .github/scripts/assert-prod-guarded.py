#!/usr/bin/env python3
"""Spec 046 FR-001, US1-AS1: a merge starts nothing that can reach Production.

A job counts as a Production job if it runs in the GitHub Environment `prod` (or in one that is only known at run
time), or mentions a PROD_* secret, or applies infra/environments/prod. In every workflow:
  * a Production job is in the Environment `prod`, by that literal name: the cloud account accepts nothing else;
  * its workflow starts only on a schedule or by hand, so no push, merge, pull request or other workflow starts it;
  * it needs the job `gate`, and runs only if the gate said go;
  * the gate asks scripts/prod-promote-decide.sh or scripts/prod-promotion-gate.sh, and has no Environment, no PROD_*
    secret and no cloud sign-in of its own;
  * no workflow-level env holds a PROD_* secret, and nothing that a merge starts dispatches these workflows.
"""
import json
import pathlib
import re
import sys

import yaml

PROD_SECRET = re.compile(r"\bsecrets\b\s*(?:\.\s*PROD_|\[\s*['\"]PROD_)", re.I)
ALL_SECRETS = re.compile(r"toJSON\(\s*secrets\s*\)|\bsecrets\s*\[\s*[^'\"\s]", re.I)
GATES = re.compile(r"scripts/prod-promote-decide\.sh|scripts/prod-promotion-gate\.sh (switch|backups)\b")
APPLY = re.compile(r"\btofu\s+(?:-\S+\s+)*(apply|destroy|import|state)\b")
CONDITION = "needs.gate.outputs.go == 'true'"
# More conditions may be added with &&, which can only make it stricter.
CONDITION_RE = re.compile(re.escape(CONDITION) + r"(?: && needs\.[\w-]+\.outputs\.\w+ == '\w+')*")
ALLOWED_TRIGGERS = {"schedule", "workflow_dispatch"}
DISPATCH = re.compile(r"workflow run\b.*\bprod-|workflows/prod-[\w-]+\.ya?ml/dispatches")


def triggers(doc):
    on = doc.get("on", doc.get(True))  # PyYAML reads a bare `on:` key as True
    return {on} if isinstance(on, str) else set(on or {})


def environment(job):
    env = job.get("environment")
    return env.get("name") if isinstance(env, dict) else env


def reaches_prod(job):
    name, text = str(environment(job) or ""), json.dumps(job)
    return bool(
        name.casefold() == "prod" or "${{" in name or PROD_SECRET.search(text)
        or ("environments/prod" in text and APPLY.search(text))
    )


def check_gate(job):
    if not job:
        return ["there is no job 'gate'"]
    errs, text = [], json.dumps(job)
    perms = job.get("permissions")
    if environment(job) or PROD_SECRET.search(text) or ALL_SECRETS.search(text):
        errs.append("the gate has an Environment or a secret of Production")
    if perms == "write-all" or (isinstance(perms, dict) and "id-token" in perms):
        errs.append("the gate can sign in to a cloud account")
    if not any(GATES.search(str(s.get("run", ""))) for s in job.get("steps") or []):
        errs.append("the gate asks none of the gate scripts")
    if not re.fullmatch(r"\$\{\{ steps\.\w+\.outputs\.go \}\}", str((job.get("outputs") or {}).get("go", ""))):
        errs.append("the gate's output 'go' isn't a step's")
    if job.get("continue-on-error"):
        errs.append("the gate goes on after an error")
    return errs


def check(path):
    doc = yaml.safe_load(path.read_text(encoding="utf-8")) or {}
    jobs, on = doc.get("jobs") or {}, triggers(doc)
    errs = []
    if PROD_SECRET.search(json.dumps(doc.get("env"))):
        errs.append("a workflow-level env has a secret of Production")
    if on - ALLOWED_TRIGGERS and DISPATCH.search(json.dumps(jobs)):
        errs.append("it can be started by a merge and starts a Production workflow")
    prod = {k: j for k, j in jobs.items() if reaches_prod(j)}
    for name, job in prod.items():
        if environment(job) != "prod":
            errs.append(f"job '{name}' must name the Environment 'prod' literally")
        needs = job.get("needs") or []
        if "gate" not in ([needs] if isinstance(needs, str) else needs):
            errs.append(f"job '{name}' doesn't need the gate")
        if not CONDITION_RE.fullmatch(str(job.get("if", "")).strip()):
            errs.append(f"job '{name}' must have this condition, and at most more of them with &&: {CONDITION}")
    if prod:
        if extra := on - ALLOWED_TRIGGERS:
            errs.append(f"a workflow with a Production job starts on {', '.join(sorted(map(str, extra)))}")
        errs += check_gate(jobs.get("gate"))
        perms = doc.get("permissions")
        if perms is None or perms == "write-all" or (isinstance(perms, dict) and "id-token" in perms):
            errs.append("the workflow's own permissions must be there, without id-token")
    return errs


def main(argv):
    files = [pathlib.Path(a) for a in argv] or sorted(
        p for p in pathlib.Path(".github/workflows").iterdir() if p.suffix in (".yml", ".yaml"))
    failed = False
    for f in files:
        for e in check(f):
            failed = True
            print(f"::error file={f}::{e}")
    if not failed:
        print(f"OK: nothing that a merge starts reaches Production, in {len(files)} workflow(s).")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
