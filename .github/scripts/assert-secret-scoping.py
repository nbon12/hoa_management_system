#!/usr/bin/env python3
"""021-E FR-E3/FR-E4 / T007: secrets reach only the steps that need them.

For each guarded workflow (default: the infra-plan and per-PR environment workflows):
  * no workflow-level or job-level `env:` value may reference `secrets.*`;
  * infra-plan.yml must never pass the operator-secret set (`secrets.TF_VAR_OPERATOR_SECRETS`) or the
    alert webhook secret anywhere: its plan uses placeholders (FR-E3);
  * no `run:` step that executes package code (`npm ci/i/install/run/exec/test`, `npx`, yarn, pnpm, `node`)
    may reference a secret in its env or inline in the script (FR-E4). Any form of the secrets context
    counts: `secrets.NAME`, `secrets['NAME']`, `toJSON(secrets)`;
  * a job that runs package code is untrusted as a whole (US2 scenario 2): an install script can write
    $GITHUB_ENV/$GITHUB_PATH or read anything the job's later steps hold. So that job may not have
    `id-token: write` (its own or inherited from the workflow), may not use a cloud-auth action, may not
    read Secret Manager (`gcloud secrets`), and no step in it may reference a secret in env, with or run;
  * the automated guards that replace a required-reviewer gate (US2 scenario 3, constitution §14): no
    guarded workflow triggers on `pull_request_target`, and in a `pull_request` workflow every job that
    can mint an OIDC token runs only for same-repo PRs (the head-repo guard in its own `if`, or a `needs`
    on a job that has it), so a fork PR never reaches cloud credentials.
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
    ".github/workflows/prod-promote.yml",
    ".github/workflows/prod-backup.yml",
]
# Any use of the secrets context: secrets.NAME, secrets['NAME'], toJSON(secrets), ...
SECRET_ANY = re.compile(r"\bsecrets\b(?:\s*\.\s*([A-Za-z0-9_]+)|\s*\[\s*['\"]([A-Za-z0-9_]+)['\"]\s*\])?")
# Identifiers stored as secrets for tidiness, not credentials: they grant nothing on their own.
NOT_CREDENTIALS = {"GCP_PROJECT_ID"}
PR_CODE = re.compile(r"\bnpm\s+(ci|i|install|run|exec|test)\b|\bnpx\b|\byarn\b|\bpnpm\b|\bnode\s")
# Actions that give a job cloud credentials (WIF): never in a job that runs package code.
CLOUD_AUTH_USES = ("google-github-actions/auth@", "./.github/actions/pr-env-tofu-init")
CLOUD_SECRET_READ = re.compile(r"\bgcloud\s+(secrets|auth)\b")
PLAN_FORBIDDEN = ("secrets.TF_VAR_OPERATOR_SECRETS", "secrets.DEPLOY_ALERT_WEBHOOK_URL")


# Actions that install npm packages when they run. They need their own token, but never a cloud identity.
PACKAGE_ACTIONS = ("cloudflare/wrangler-action@",)


def check_package_action_job(job_id, job, workflow_perms):
    """046: a job that lets an action install packages can't sign in to the cloud account."""
    steps = job.get("steps") or []
    if not any((st.get("uses") or "").startswith(PACKAGE_ACTIONS) for st in steps):
        return []
    errs = []
    if grants_id_token(job["permissions"] if "permissions" in job else workflow_perms):
        errs.append(f"job '{job_id}' installs an action's packages but can mint an OIDC token (id-token: write)")
    if any((st.get("uses") or "").startswith(CLOUD_AUTH_USES) for st in steps):
        errs.append(f"job '{job_id}' installs an action's packages but signs in to the cloud")
    return errs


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


def grants_id_token(perms):
    if perms == "write-all":
        return True
    return isinstance(perms, dict) and perms.get("id-token") == "write"


def check_package_code_job(job_id, job, workflow_perms):
    """US2-AS2: a job that runs PR-authored package code holds no cloud identity and no secret."""
    steps = job.get("steps") or []
    if not any(PR_CODE.search(st.get("run") or "") for st in steps):
        return []
    errs = []
    perms = job["permissions"] if "permissions" in job else workflow_perms
    if grants_id_token(perms):
        errs.append(f"job '{job_id}' runs package code but can mint an OIDC token (id-token: write)")
    for k in secret_keys(job.get("env")):
        errs.append(f"job '{job_id}' runs package code and its job env {k} references a secret")
    for i, st in enumerate(steps):
        name = st.get("name") or st.get("uses") or f"step {i}"
        uses = st.get("uses") or ""
        if any(uses.startswith(a) for a in CLOUD_AUTH_USES):
            errs.append(f"job '{job_id}' runs package code but step '{name}' authenticates to the cloud")
        if CLOUD_SECRET_READ.search(st.get("run") or ""):
            errs.append(f"job '{job_id}' runs package code but step '{name}' reads Secret Manager or gcloud auth")
        for k in secret_keys(st.get("env")):
            errs.append(f"job '{job_id}' runs package code but step '{name}' env {k} references a secret")
        for k in secret_keys(st.get("with")):
            errs.append(f"job '{job_id}' runs package code but step '{name}' input {k} references a secret")
        if has_credential(st.get("run")):
            errs.append(f"job '{job_id}' runs package code but step '{name}' has a secret inline in run:")
    return errs


HEAD_REPO_GUARD = "github.event.pull_request.head.repo.full_name == github.repository"
# An `if:` that runs a job even when a needed job was skipped, so it can't borrow that job's guard.
RUNS_DESPITE_SKIPPED_NEEDS = re.compile(r"\balways\s*\(|\bcancelled\s*\(|\.result\s*[!=]=")


def has_head_repo_guard(cond):
    """The guard counts only as a top-level `&&` term: no `||` anywhere and no negation of it."""
    expr = re.sub(r"^\$\{\{|\}\}$", "", str(cond or "").strip()).strip()
    expr = re.sub(r"\s+", " ", expr)
    if "||" in expr:
        return False
    terms = [t.strip() for t in expr.split("&&")]
    return any(t in (HEAD_REPO_GUARD, f"({HEAD_REPO_GUARD})") for t in terms)


def triggers(doc):
    on = doc.get("on", doc.get(True))  # PyYAML reads a bare `on:` key as True
    if isinstance(on, str):
        return {on}
    if isinstance(on, list):
        return set(on)
    return set(on or {})


def check_trust_boundary(doc):
    """US2-AS3: no pull_request_target; privileged PR jobs only for same-repo PRs."""
    errs = []
    on = triggers(doc)
    if "pull_request_target" in on:
        errs.append("triggers on pull_request_target, which hands secrets to fork PRs")
    if "pull_request" not in on:
        return errs
    jobs = doc.get("jobs") or {}

    def guarded(job_id, seen=()):
        job = jobs.get(job_id) or {}
        cond = str(job.get("if", ""))
        if has_head_repo_guard(cond):
            return True
        if RUNS_DESPITE_SKIPPED_NEEDS.search(cond):
            return False  # e.g. `if: always()` runs even when the guarded job was skipped for a fork
        needs = job.get("needs") or []
        needs = [needs] if isinstance(needs, str) else needs
        return any(n not in seen and guarded(n, seen + (job_id,)) for n in needs)

    for job_id, job in jobs.items():
        perms = job["permissions"] if "permissions" in job else doc.get("permissions")
        if grants_id_token(perms) and not guarded(job_id):
            errs.append(f"job '{job_id}' can mint an OIDC token on a pull_request but has no head-repo guard")
    return errs


def check(path: pathlib.Path):
    text = path.read_text(encoding="utf-8")
    doc = yaml.safe_load(text) or {}
    errs = check_trust_boundary(doc)
    for k in secret_keys(doc.get("env")):
        errs.append(f"workflow-level env {k} references a secret")
    for job_id, job in (doc.get("jobs") or {}).items():
        errs += check_package_code_job(job_id, job, doc.get("permissions"))
        errs += check_package_action_job(job_id, job, doc.get("permissions"))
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
