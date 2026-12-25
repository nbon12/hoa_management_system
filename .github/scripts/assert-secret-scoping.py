#!/usr/bin/env python3
"""021-E FR-E3/FR-E4 / T007: secrets reach only the steps that need them.

For each guarded workflow (default: the infra-plan and per-PR environment workflows):
  * no workflow-level or job-level `env:` value may reference `secrets.*`;
  * infra-plan.yml must never pass the operator-secret set (`secrets.TF_VAR_OPERATOR_SECRETS`) or the
    alert webhook secret anywhere: its plan uses placeholders (FR-E3);
  * no `run:` step that executes package code (`npm ci/i/install/run/exec/test`, `npx`, yarn, pnpm, `node`)
    may reference a secret in its env or inline in the script (FR-E4). Any form of the secrets context
    counts: `secrets.NAME`, `secrets['NAME']`, `toJSON(secrets)`.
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
# Any use of the secrets context: secrets.NAME, secrets['NAME'], toJSON(secrets), ...
SECRET_ANY = re.compile(r"\bsecrets\b(?:\s*\.\s*([A-Za-z0-9_]+)|\s*\[\s*['\"]([A-Za-z0-9_]+)['\"]\s*\])?")
# Identifiers stored as secrets for tidiness, not credentials: they grant nothing on their own.
NOT_CREDENTIALS = {"GCP_PROJECT_ID"}
PR_CODE = re.compile(r"\bnpm\s+(ci|i|install|run|exec|test)\b|\bnpx\b|\byarn\b|\bpnpm\b|\bnode\s")
PLAN_FORBIDDEN = ("secrets.TF_VAR_OPERATOR_SECRETS", "secrets.DEPLOY_ALERT_WEBHOOK_URL")


def has_credential(value):
    """True if value references any secret other than the NOT_CREDENTIALS identifiers."""
    if not isinstance(value, str):
        return False
    # Only expressions count: a shell word like `gcloud secrets versions access` is not the context.
    expr = " ".join(re.findall(r"\$\{\{(.*?)\}\}", value, re.S))
    for m in SECRET_ANY.finditer(expr):
        name = m.group(1) or m.group(2)
        if name is None or name not in NOT_CREDENTIALS:  # bare `secrets` (e.g. toJSON(secrets)) counts
            return True
    return False


def secret_keys(env):
    return [k for k, v in (env or {}).items() if has_credential(v)]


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
                name = step.get("name", f"step {i}")
                for k in secret_keys(step.get("env")):
                    errs.append(f"job '{job_id}' step '{name}' runs PR-authored package code with secret env {k}")
                if has_credential(run):
                    errs.append(f"job '{job_id}' step '{name}' runs PR-authored package code with a secret inline in run:")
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
