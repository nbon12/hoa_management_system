#!/usr/bin/env python3
"""021-E FR-E3/FR-E4 / T007: secrets reach only the steps that need them.

For each guarded workflow (default: the infra-plan and per-PR environment workflows):
  * no workflow-level or job-level `env:` value may reference `secrets.*`;
  * infra-plan.yml must never pass the operator-secret set (`secrets.TF_VAR_OPERATOR_SECRETS`) or the
    alert webhook secret anywhere: its plan uses placeholders (FR-E3);
  * no `run:` step that executes package code (`npm ci/install/run/exec`, `npx`, yarn, pnpm) may carry
    `secrets.*` in its env (FR-E4): `npx` resolves binaries from the PR-installed node_modules.
"""
import pathlib
import re
import sys

import yaml

GUARDED = [
    ".github/workflows/infra-plan.yml",
    ".github/workflows/pr-env.yml",
    ".github/workflows/pr-env-teardown.yml",
    ".github/workflows/pr-env-sweep.yml",
]
SECRET = re.compile(r"\bsecrets\.([A-Za-z0-9_]+)")
# Identifiers stored as secrets for tidiness, not credentials: they grant nothing on their own.
NOT_CREDENTIALS = {"GCP_PROJECT_ID"}
PR_CODE = re.compile(r"\bnpm (ci|install|run|exec)\b|\bnpx\b|\byarn\b|\bpnpm\b")
PLAN_FORBIDDEN = ("secrets.TF_VAR_OPERATOR_SECRETS", "secrets.DEPLOY_ALERT_WEBHOOK_URL")


def secret_keys(env):
    out = []
    for k, v in (env or {}).items():
        if isinstance(v, str) and any(n not in NOT_CREDENTIALS for n in SECRET.findall(v)):
            out.append(k)
    return out


def check(path: pathlib.Path):
    text = path.read_text(encoding="utf-8")
    doc = yaml.safe_load(text) or {}
    errs = []
    for k in secret_keys(doc.get("env")):
        errs.append(f"workflow-level env {k} references a secret")
    for job_id, job in (doc.get("jobs") or {}).items():
        for k in secret_keys(job.get("env")):
            errs.append(f"job '{job_id}' job-level env {k} references a secret; move it to the step that needs it")
        for i, step in enumerate(job.get("steps") or []):
            run = step.get("run") or ""
            if PR_CODE.search(run):
                for k in secret_keys(step.get("env")):
                    name = step.get("name", f"step {i}")
                    errs.append(f"job '{job_id}' step '{name}' runs PR-authored install/e2e code with secret env {k}")
    if path.name == "infra-plan.yml":
        for needle in PLAN_FORBIDDEN:
            if needle in text:
                errs.append(f"infra-plan must not pass {needle} to a plan of PR-authored config (FR-E3)")
    return errs


def main(argv):
    files = [pathlib.Path(a) for a in argv] or [pathlib.Path(p) for p in GUARDED]
    failed = False
    for f in files:
        for e in check(f):
            failed = True
            print(f"::error file={f}::{e}")
    if not failed:
        print(f"OK: secrets are step-scoped in {len(files)} workflow(s).")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
