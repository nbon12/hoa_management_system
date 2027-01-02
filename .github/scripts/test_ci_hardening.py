"""Self-tests for the 021-E CI assertion scripts: each one must fail on the insecure shape it guards."""
import importlib.util
import pathlib

HERE = pathlib.Path(__file__).parent
SHA = "3d3c42e5aac5ba805825da76410c181273ba90b1"
DIGEST = "sha256:" + "a" * 64


def load(name):
    spec = importlib.util.spec_from_file_location(name.replace("-", "_"), HERE / f"{name}.py")
    mod = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(mod)
    return mod


pinned = load("assert-actions-pinned")
scoping = load("assert-secret-scoping")
container = load("assert-container-hardening")


def write(tmp_path, name, text):
    p = tmp_path / name
    p.write_text(text)
    return str(p)


# US3 scenario 1: every action reference is pinned to an immutable commit digest.
def test_actions_tag_ref_fails(tmp_path):
    f = write(tmp_path, "w.yml", "jobs:\n  a:\n    steps:\n      - uses: actions/checkout@v7\n")
    assert pinned.main([f]) == 1


def test_actions_sha_and_local_refs_pass(tmp_path):
    f = write(tmp_path, "w.yml", f"jobs:\n  a:\n    steps:\n      - uses: actions/checkout@{SHA} # v7\n      - uses: ./.github/actions/x\n")
    assert pinned.main([f]) == 0


# US2 scenario 1: the plan job has no access to write-capable operator secrets.
def test_plan_with_job_level_secret_fails(tmp_path):
    f = write(tmp_path, "infra-plan.yml", "jobs:\n  plan:\n    env:\n      TF_VAR_neon_api_key: ${{ secrets.NEON_API_KEY }}\n    steps: []\n")
    assert scoping.main([f]) == 1


def test_plan_with_operator_secrets_anywhere_fails(tmp_path):
    f = write(tmp_path, "infra-plan.yml", "jobs:\n  plan:\n    steps:\n      - run: tofu plan\n        env:\n          TF_VAR_operator_secrets: ${{ secrets.TF_VAR_OPERATOR_SECRETS }}\n")
    assert scoping.main([f]) == 1


# US2 scenario 2: dependency-install and e2e steps do not have infrastructure secrets in their env.
def test_npm_ci_step_with_secret_fails(tmp_path):
    f = write(tmp_path, "pr-env.yml", "jobs:\n  e:\n    steps:\n      - run: npm ci\n        env:\n          CLOUDFLARE_API_TOKEN: ${{ secrets.CLOUDFLARE_API_TOKEN }}\n")
    assert scoping.main([f]) == 1


def test_npx_step_with_secret_fails(tmp_path):
    f = write(tmp_path, "pr-env.yml", "jobs:\n  e:\n    steps:\n      - run: npx wrangler pages deploy dist\n        env:\n          CLOUDFLARE_API_TOKEN: ${{ secrets.CLOUDFLARE_API_TOKEN }}\n")
    assert scoping.main([f]) == 1


def test_tojson_secrets_at_job_level_fails(tmp_path):
    f = write(tmp_path, "pr-env.yml", "jobs:\n  e:\n    env:\n      ALL: ${{ toJSON(secrets) }}\n    steps: []\n")
    assert scoping.main([f]) == 1


def test_bracket_secret_at_job_level_fails(tmp_path):
    f = write(tmp_path, "pr-env.yml", "jobs:\n  e:\n    env:\n      K: ${{ secrets['NEON_API_KEY'] }}\n    steps: []\n")
    assert scoping.main([f]) == 1


def test_inline_secret_in_npm_run_step_fails(tmp_path):
    f = write(tmp_path, "pr-env.yml", "jobs:\n  e:\n    steps:\n      - run: TOKEN=${{ secrets.CLOUDFLARE_API_TOKEN }} npm run build\n")
    assert scoping.main([f]) == 1


def test_node_script_step_with_secret_fails(tmp_path):
    f = write(tmp_path, "pr-env.yml", "jobs:\n  e:\n    steps:\n      - run: node scripts/x.mjs\n        env:\n          T: ${{ secrets.STRIPE_SECRET_KEY_TEST }}\n")
    assert scoping.main([f]) == 1


# US2 scenario 2, job level: a job that runs package code holds no cloud identity at all.
def test_package_job_with_workflow_id_token_fails(tmp_path):
    f = write(tmp_path, "pr-env.yml", "permissions:\n  id-token: write\njobs:\n  e:\n    steps:\n      - run: npm ci\n")
    assert scoping.main([f]) == 1


def test_package_job_with_own_id_token_fails(tmp_path):
    f = write(tmp_path, "pr-env.yml", "permissions: {}\njobs:\n  e:\n    permissions:\n      id-token: write\n    steps:\n      - run: npm ci\n")
    assert scoping.main([f]) == 1


def test_package_job_with_cloud_auth_step_fails(tmp_path):
    f = write(tmp_path, "pr-env.yml", f"permissions: {{}}\njobs:\n  e:\n    steps:\n      - uses: google-github-actions/auth@{SHA}\n      - run: npm ci\n")
    assert scoping.main([f]) == 1


def test_package_job_reading_secret_manager_fails(tmp_path):
    f = write(tmp_path, "pr-env.yml", "permissions: {}\njobs:\n  e:\n    steps:\n      - run: S=$(gcloud secrets versions access latest --secret=x)\n      - run: npm run e2e\n")
    assert scoping.main([f]) == 1


def test_package_job_secret_in_other_step_fails(tmp_path):
    f = write(tmp_path, "pr-env.yml", "permissions: {}\njobs:\n  e:\n    steps:\n      - run: npm ci\n      - run: tofu apply\n        env:\n          K: ${{ secrets.NEON_API_KEY }}\n")
    assert scoping.main([f]) == 1


def test_split_jobs_pass(tmp_path):
    f = write(tmp_path, "pr-env.yml", (
        "permissions: {}\njobs:\n"
        "  provision:\n    permissions:\n      id-token: write\n    steps:\n"
        f"      - uses: google-github-actions/auth@{SHA}\n      - run: tofu apply\n        env:\n          K: ${{{{ secrets.NEON_API_KEY }}}}\n"
        "  e2e:\n    needs: provision\n    permissions:\n      contents: read\n    steps:\n      - run: npm ci && npm run e2e\n"))
    assert scoping.main([f]) == 0


def test_step_scoped_secret_in_job_without_package_code_passes(tmp_path):
    # A step-scoped secret is fine in a job that runs no package code; the project id is an identifier.
    f = write(tmp_path, "pr-env.yml", "jobs:\n  e:\n    env:\n      IMAGE: x/${{ secrets.GCP_PROJECT_ID }}\n    steps:\n      - run: docker build .\n      - run: tofu apply\n        env:\n          TF_VAR_neon_api_key: ${{ secrets.NEON_API_KEY }}\n")
    assert scoping.main([f]) == 0


# US4 scenario 1: the container runs non-root (and base images are digest-pinned).
def test_dockerfile_without_user_fails(tmp_path):
    f = write(tmp_path, "Dockerfile", f"FROM img:1@{DIGEST}\nCMD x\n")
    assert container.main([f]) == 1


def test_dockerfile_root_user_fails(tmp_path):
    f = write(tmp_path, "Dockerfile", f"FROM img:1@{DIGEST}\nUSER root\n")
    assert container.main([f]) == 1


def test_dockerfile_tag_only_base_fails(tmp_path):
    f = write(tmp_path, "Dockerfile", "FROM img:1\nUSER 1000\n")
    assert container.main([f]) == 1


def test_dockerfile_user_only_in_build_stage_fails(tmp_path):
    f = write(tmp_path, "Dockerfile", f"FROM img:1@{DIGEST} AS build\nUSER 1000\nFROM img:2@{DIGEST}\n")
    assert container.main([f]) == 1


def test_hardened_multistage_dockerfile_passes(tmp_path):
    f = write(tmp_path, "Dockerfile", f"FROM img:1@{DIGEST} AS build\nFROM build AS x\nFROM img:2@{DIGEST}\nUSER $APP_UID\n")
    assert container.main([f]) == 0


# US4 scenario 2: management/data services bind to loopback, not all interfaces.
def test_compose_all_interfaces_fails(tmp_path):
    f = write(tmp_path, "docker-compose.yaml", f'services:\n  db:\n    image: postgres:17@{DIGEST}\n    ports:\n      - "5432:5432"\n')
    assert container.main([f]) == 1


def test_compose_loopback_passes(tmp_path):
    f = write(tmp_path, "docker-compose.yaml", f'services:\n  db:\n    image: postgres:17@{DIGEST}\n    ports:\n      - "127.0.0.1:5432:5432"\n')
    assert container.main([f]) == 0


def test_repository_files_pass():
    """The checked-in workflows, Dockerfiles and compose file satisfy all three assertions."""
    import os
    root = HERE.parent.parent
    cwd = os.getcwd()
    os.chdir(root)
    try:
        assert pinned.main([]) == 0
        assert scoping.main([]) == 0
        assert container.main([]) == 0
    finally:
        os.chdir(cwd)


# US4 scenario 3: the branch name reaches the scanner as validated data, never a shell fragment.
import subprocess  # noqa: E402

import pytest  # noqa: E402


def run_branch(name):
    return subprocess.run([str(HERE / "safe-branch-name.sh")], env={"RAW_BRANCH": name, "PATH": "/usr/bin:/bin"},
                          capture_output=True, text=True)


@pytest.mark.parametrize("name", ["main", "021-security-hardening-subspec-e", "claude/fix_1.2"])
def test_safe_branch_names_pass_through(name):
    r = run_branch(name)
    assert r.returncode == 0 and r.stdout.strip() == name


@pytest.mark.parametrize("name", ["a;curl evil|sh", "$(id)", "x`id`", "a b", "a\nb", ""])
def test_unsafe_branch_names_are_refused(name):
    r = run_branch(name)
    assert r.returncode == 1 and r.stdout == ""


def test_sonar_step_uses_the_validated_name_only():
    text = (HERE.parent / "workflows" / "test.yml").read_text()
    assert "-Dsonar.branch.name=${{ steps.sonar_branch.outputs.name }}" in text
    assert "-Dsonar.branch.name=${{ github.head_ref" not in text


# US2 scenario 3 (rewritten, constitution §14): automated guards stand in for a reviewer gate.
GUARD = "github.event.pull_request.head.repo.full_name == github.repository"


def test_pull_request_target_fails(tmp_path):
    f = write(tmp_path, "pr-env.yml", "on:\n  pull_request_target: {}\njobs: {}\n")
    assert scoping.main([f]) == 1


def test_privileged_pr_job_without_head_repo_guard_fails(tmp_path):
    f = write(tmp_path, "pr-env.yml", "on:\n  pull_request: {}\npermissions:\n  id-token: write\njobs:\n  plan:\n    steps:\n      - run: tofu plan\n")
    assert scoping.main([f]) == 1


def test_privileged_pr_job_guarded_directly_or_via_needs_passes(tmp_path):
    f = write(tmp_path, "pr-env.yml", (
        "on:\n  pull_request: {}\npermissions: {}\njobs:\n"
        f"  provision:\n    if: {GUARD}\n    permissions:\n      id-token: write\n    steps:\n      - run: tofu apply\n"
        "  cleanup:\n    needs: provision\n    if: failure()\n    permissions:\n      id-token: write\n    steps:\n      - run: tofu destroy\n"))
    assert scoping.main([f]) == 0


# US3 scenario 2: main can't be merged without the required status checks (recorded as code).
bp = load("assert-branch-protection")
EXPECTED_BP = {"branch": "main", "required_status_checks": ["Build & Test", "Spec test verdict"],
               "required_approving_review_count": 0}


def protection(contexts, protected=True, level="non_admins"):
    return {"protected": protected, "protection": {"required_status_checks": {
        "contexts": contexts, "checks": [{"context": c} for c in contexts], "enforcement_level": level}}}


def test_branch_protection_with_all_checks_passes():
    assert bp.check(EXPECTED_BP, protection(["Build & Test", "Spec test verdict", "extra"]), []) == []


def test_unprotected_branch_fails():
    assert bp.check(EXPECTED_BP, {"protected": False}, [])


def test_branch_protection_missing_a_check_fails():
    errs = bp.check(EXPECTED_BP, protection(["Build & Test"]), [])
    assert any("Spec test verdict" in e for e in errs)


def test_branch_protection_not_enforced_fails():
    assert bp.check(EXPECTED_BP, protection(["Build & Test", "Spec test verdict"], level="off"), [])


def test_required_human_review_fails():
    rules = [{"type": "pull_request", "parameters": {"required_approving_review_count": 1}}]
    assert bp.check(EXPECTED_BP, protection(["Build & Test", "Spec test verdict"]), rules)


def test_recorded_checks_are_real_check_names():
    """Every recorded check is the `name:` of a job in some workflow, so the record can't drift into typos."""
    import yaml
    names = set()
    for wf in (HERE.parent / "workflows").glob("*.yml"):
        for job in (yaml.safe_load(wf.read_text()) or {}).get("jobs", {}).values():
            if isinstance(job.get("name"), str):
                names.add(job["name"])
    recorded = __import__("json").loads((HERE.parent / "branch-protection.json").read_text())
    missing = [c for c in recorded["required_status_checks"] if c not in names]
    assert missing == []


def test_scheduler_secret_never_in_env_or_outputs():
    """021-E review: GitHub prints every step's env: in the log, and job outputs can't carry masked
    values, so the per-PR scheduler secret must reach tofu and e2e only through files."""
    import yaml
    wf = yaml.safe_load((HERE.parent / "workflows" / "pr-env.yml").read_text())
    for job_id, job in wf["jobs"].items():
        for out in (job.get("outputs") or {}).values():
            assert "sched" not in out, f"job {job_id} exports the scheduler secret as an output"
        for st in job.get("steps") or []:
            for k, v in (st.get("env") or {}).items():
                if "SCHEDULER" in k.upper():
                    assert "unused-by-destroy" in str(v), f"job {job_id} puts {k} in a step env: block"


# Review of #427: required checks may live in a ruleset instead of classic protection.
def test_ruleset_required_checks_count():
    rules = [{"type": "required_status_checks", "parameters": {"required_status_checks": [
        {"context": "Build & Test"}, {"context": "Spec test verdict"}]}}]
    assert bp.check(EXPECTED_BP, {"protected": False}, rules) == []


def test_ruleset_missing_a_check_fails():
    rules = [{"type": "required_status_checks", "parameters": {"required_status_checks": [{"context": "Build & Test"}]}}]
    errs = bp.check(EXPECTED_BP, {"protected": False}, rules)
    assert any("Spec test verdict" in e for e in errs)


# Review of #427: the fork guard must really restrict the job, and `needs` can't lend it to `always()`.
def test_needs_guard_not_inherited_by_always_job(tmp_path):
    f = write(tmp_path, "pr-env.yml", (
        "on:\n  pull_request: {}\npermissions: {}\njobs:\n"
        f"  provision:\n    if: {GUARD}\n    steps:\n      - run: tofu apply\n"
        "  report:\n    needs: provision\n    if: always()\n    permissions:\n      id-token: write\n    steps:\n      - run: echo hi\n"))
    assert scoping.main([f]) == 1


@pytest.mark.parametrize("cond", [f"!({GUARD})", f"{GUARD} || true", f"true || {GUARD}"])
def test_guard_that_does_not_restrict_fails(tmp_path, cond):
    f = write(tmp_path, "pr-env.yml", (
        "on:\n  pull_request: {}\npermissions: {}\njobs:\n"
        f"  p:\n    if: \"{cond}\"\n    permissions:\n      id-token: write\n    steps:\n      - run: tofu apply\n"))
    assert scoping.main([f]) == 1


def test_guard_as_and_term_passes(tmp_path):
    f = write(tmp_path, "pr-env.yml", (
        "on:\n  pull_request: {}\npermissions: {}\njobs:\n"
        f"  p:\n    if: \"failure() && {GUARD}\"\n    permissions:\n      id-token: write\n    steps:\n      - run: tofu destroy\n"))
    assert scoping.main([f]) == 0


# 046: wrangler-action installs npm packages, so its job holds no cloud identity.
def test_package_action_with_cloud_identity_fails(tmp_path):
    step = f"      - uses: cloudflare/wrangler-action@{SHA}\n"
    bad = write(tmp_path, "a.yml", "jobs:\n  w:\n    permissions:\n      id-token: write\n    steps:\n" + step)
    signs_in = write(tmp_path, "b.yml", f"jobs:\n  w:\n    steps:\n      - uses: google-github-actions/auth@{SHA}\n" + step)
    good = write(tmp_path, "c.yml", "jobs:\n  w:\n    permissions:\n      contents: read\n    steps:\n" + step)
    assert scoping.main([bad]) == 1 and scoping.main([signs_in]) == 1 and scoping.main([good]) == 0
