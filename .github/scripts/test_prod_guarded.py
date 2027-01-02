"""Self-tests for assert-prod-guarded.py (spec 046 US1-AS1), and the order of a promotion's steps (US2-AS4 to AS9)."""
import copy
import importlib.util
import os
import pathlib
import re
import subprocess

import pytest
import yaml

HERE = pathlib.Path(__file__).parent
WORKFLOWS = HERE.parent / "workflows"
spec = importlib.util.spec_from_file_location("assert_prod_guarded", HERE / "assert-prod-guarded.py")
guarded = importlib.util.module_from_spec(spec)
spec.loader.exec_module(guarded)

GOOD = {
    "on": {"schedule": [{"cron": "1 1 * * *"}], "workflow_dispatch": {}},
    "permissions": {"contents": "read"},
    "jobs": {
        "gate": {
            "outputs": {"go": "${{ steps.decide.outputs.go }}"},
            "steps": [{"id": "decide", "run": "scripts/prod-promote-decide.sh"}],
        },
        "promote": {
            "needs": ["gate"],
            "if": "needs.gate.outputs.go == 'true'",
            "environment": "prod",
            "steps": [{"run": "x", "env": {"K": "${{ secrets.PROD_K }}"}}],
        },
    },
}


def errors(tmp_path, doc):
    f = tmp_path / "w.yml"
    f.write_text(yaml.safe_dump(doc))
    return guarded.check(f)


def test_the_repository_is_guarded():
    assert guarded.main([str(p) for p in sorted(WORKFLOWS.glob("*.y*ml"))]) == 0


def test_the_two_production_workflows_are_seen_as_such():
    prod = {
        f.name for f in WORKFLOWS.glob("*.y*ml")
        if any(guarded.reaches_prod(j) for j in yaml.safe_load(f.read_text())["jobs"].values())
    }
    assert prod == {"prod-promote.yml", "prod-backup.yml"}


def test_a_guarded_workflow_passes(tmp_path):
    assert errors(tmp_path, GOOD) == []


def mutate(change):
    doc = copy.deepcopy(GOOD)
    change(doc, doc["jobs"]["gate"], doc["jobs"]["promote"])
    return doc


@pytest.mark.parametrize("change", [
    lambda d, g, p: d["on"].update(push={"branches": ["main"]}),
    lambda d, g, p: d["on"].update(pull_request={}),
    lambda d, g, p: d["on"].update(workflow_run={"workflows": ["CI"]}),
    lambda d, g, p: d["on"].update(workflow_call={}),
    lambda d, g, p: p.pop("needs"),
    lambda d, g, p: p.pop("if"),
    lambda d, g, p: p.update({"if": "always() || needs.gate.outputs.go == 'true'"}),
    lambda d, g, p: p.update({"if": "needs.gate.outputs.go == 'true' || needs.x.outputs.y == 'z'"}),
    lambda d, g, p: p.pop("environment"),
    lambda d, g, p: p.update(environment="Prod"),
    lambda d, g, p: p.update(environment={"name": "${{ inputs.where }}"}),
    lambda d, g, p: d["jobs"].pop("gate"),
    lambda d, g, p: g.update(environment="prod"),
    lambda d, g, p: g.update(steps=[{"run": "echo go=true"}]),
    lambda d, g, p: g["steps"].append({"run": "x", "env": {"K": "${{ secrets['PROD_K'] }}"}}),
    lambda d, g, p: g.update(permissions={"id-token": "write"}),
    lambda d, g, p: g.update(outputs={"go": "true"}),
    lambda d, g, p: d.pop("permissions"),
    lambda d, g, p: d.update(permissions={"id-token": "write"}),
    lambda d, g, p: d.update(env={"K": "${{ secrets.PROD_K }}"}),
])
def test_each_way_around_the_gate_fails(tmp_path, change):
    assert errors(tmp_path, mutate(change))


@pytest.mark.parametrize("step", [
    {"run": "tofu apply", "working-directory": "infra/environments/prod"},
    {"run": "x", "env": {"K": "${{ secrets.PROD_NEON_API_KEY }}"}},
    {"run": "gh workflow run prod-promote.yml"},
])
def test_a_merge_that_reaches_production_fails(tmp_path, step):
    assert errors(tmp_path, {"on": {"push": {"branches": ["main"]}}, "jobs": {"a": {"steps": [step]}}})


def test_a_merge_may_apply_dev(tmp_path):
    step = {"run": "tofu apply", "working-directory": "infra/environments/dev"}
    assert errors(tmp_path, {"on": {"push": {}}, "jobs": {"a": {"steps": [step]}}}) == []


# --- What each step does is tested in scripts/tests/. This is the order that connects them. ---

def promotion():
    return yaml.safe_load((WORKFLOWS / "prod-promote.yml").read_text())["jobs"]


def position(steps, needle):
    found = [i for i, s in enumerate(steps) if needle in f"{s.get('run', '')} {s.get('uses', '')}"]
    assert found, needle
    return found[0]


def test_the_steps_are_in_order():
    steps = promotion()["promote"]["steps"]
    order = [position(steps, n) for n in (
        "prod-deploy.sh config", "google-github-actions/auth@", "prod-deploy.sh status", "prod-deploy.sh reset", "tofu apply",
        "prod-deploy.sh image", "prod-backup.sh", "prod-deploy.sh candidate", "prod-deploy.sh traffic",
        "prod-deploy.sh watch", "prod-deploy.sh rollback")]
    assert order == sorted(order)
    finish = promotion()["finish"]["steps"]
    assert position(finish, "prod-deploy.sh admin") < position(finish, "prod-deploy.sh finish")


def test_the_web_app_waits_for_the_api_and_the_mark_for_both():
    jobs = promotion()
    assert "promote" in jobs["web"]["needs"] and "web" in jobs["finish"]["needs"]
    for name in ("web", "finish"):
        assert jobs[name]["if"] == "needs.gate.outputs.go == 'true' && needs.promote.outputs.state == 'go'"
    assert position(jobs["web"]["steps"], "cloudflare/wrangler-action@")


def test_every_production_job_first_asks_whether_it_is_still_allowed():
    jobs = promotion()
    for name in ("promote", "web", "finish"):
        steps = jobs[name]["steps"]
        asks = position(steps, "prod-deploy.sh allowed")
        assert all("actions/checkout@" in s.get("uses", "") for s in steps[:asks])
        assert steps[asks]["env"] == {"PROD_OPS_AUTOMATED": "${{ vars.PROD_OPS_AUTOMATED }}",
                                      "GATE_ATTEMPT": "${{ needs.gate.outputs.attempt }}"}


def test_the_plan_passes_the_gate_before_exactly_that_plan_is_applied():
    steps = promotion()["promote"]["steps"]
    run = steps[position(steps, "tofu apply")]["run"]
    assert "set -euo pipefail" in run
    assert run.index('-out="$plan"') < run.index("prod-promotion-gate.sh\" plan") < run.index("exit 1") < run.index("tofu apply")
    assert run.rstrip().endswith('tofu apply -input=false -lock-timeout=10m "$plan"')


def test_a_commit_that_is_live_or_was_rejected_changes_nothing():
    steps = promotion()["promote"]["steps"]
    for s in steps[position(steps, "prod-deploy.sh status") + 1:]:
        cond = s["if"]
        assert cond.startswith("steps.status.outputs.state == 'go'") or cond.startswith("always() && steps.")


def test_only_a_bad_watch_rejects_a_commit_and_anything_but_a_good_one_goes_back():
    steps = promotion()["promote"]["steps"]
    back = steps[position(steps, "prod-deploy.sh rollback")]
    assert back["if"] == "always() && steps.traffic.outputs.previous != '' && steps.watch.outcome != 'success'"
    assert back["env"]["REJECT"] == "${{ steps.watch.outcome == 'failure' }}"


def test_the_watch_looks_at_what_got_the_traffic():
    """US2-AS9: without these two values the watch of a good version fails, and the commit is rejected."""
    steps = promotion()["promote"]["steps"]
    assert steps[position(steps, "prod-deploy.sh traffic")]["id"] == "traffic"
    watch = steps[position(steps, "prod-deploy.sh watch")]
    assert watch["id"] == "watch"
    assert watch["env"]["URL"] == "${{ steps.traffic.outputs.url }}"
    assert watch["env"]["REVISION"] == "${{ steps.traffic.outputs.revision }}"


def test_each_step_gets_what_its_script_needs():
    """Every variable that a mode of prod-deploy.sh requires is in the env of the step that runs it."""
    script = (HERE.parent.parent / "scripts" / "prod-deploy.sh").read_text()
    needs = {m: set(v.split()) for m, v in re.findall(r"^  (\w+)\)\n(?:    #.*\n)*    need ([A-Z_ ]+)", script, re.M)}
    assert {"status", "image", "watch", "rollback", "finish"} <= set(needs)
    for job in (promotion()[j] for j in ("promote", "web", "finish")):
        for step in job["steps"]:
            for mode in re.findall(r"prod-deploy\.sh (\w+)", step.get("run", "")):
                given = set(job.get("env", {})) | set(step.get("env", {})) | {"GITHUB_RUN_ATTEMPT"}
                assert needs.get(mode, set()) <= given, (mode, needs[mode] - given)


def test_the_web_app_is_the_same_commit_and_built_without_credentials():
    jobs = promotion()
    build, sha = jobs["build-web"], "${{ needs.gate.outputs.sha }}"
    assert build["steps"][0]["with"]["ref"] == sha and jobs["promote"]["env"]["SHA"] == sha
    assert "secrets." not in str(build) and "permissions" not in build


@pytest.mark.parametrize("workflow, needs", [
    ("prod-promote.yml", {"gate", "build-web", "promote", "web", "finish"}), ("prod-backup.yml", {"gate", "backup"})])
def test_the_report_runs_however_the_other_jobs_end(workflow, needs):
    report = yaml.safe_load((WORKFLOWS / workflow).read_text())["jobs"]["report"]
    assert set(report["needs"]) == needs and report["if"].startswith("always()")


@pytest.mark.parametrize("gate_exit, ref, expected_exit, expected_output", [
    (0, "refs/heads/main", 0, "go=true\n"),   # US4-AS6: the switch isn't even asked
    (0, "refs/heads/other", 0, "go=false\n"),
    (1, "refs/heads/main", 0, "go=false\n"),
    (2, "refs/heads/main", 2, ""),            # a broken gate isn't "off"
    (126, "refs/heads/main", 126, ""),
])
def test_the_backup_gate(tmp_path, gate_exit, ref, expected_exit, expected_output):
    step = yaml.safe_load((WORKFLOWS / "prod-backup.yml").read_text())["jobs"]["gate"]["steps"][-1]
    assert list(step["env"]) == ["PROD_BACKUPS"]
    (tmp_path / "scripts").mkdir()
    gate = tmp_path / "scripts" / "prod-promotion-gate.sh"
    gate.write_text(f'#!/bin/sh\n[ "$1" = backups ] && exit {gate_exit}\nexit 99\n')
    gate.chmod(0o755)
    out = tmp_path / "out"
    out.write_text("")
    done = subprocess.run(["bash", "-e", "-c", step["run"]], cwd=tmp_path,
                          env={"PATH": os.environ["PATH"], "GITHUB_OUTPUT": str(out), "GITHUB_REF": ref})
    assert (done.returncode, out.read_text()) == (expected_exit, expected_output)


def test_production_gets_the_digest_that_ci_recorded():
    steps = yaml.safe_load((WORKFLOWS / "test.yml").read_text())["jobs"]["docker-push"]["steps"]
    push = next(s for s in steps if s.get("id") == "push")
    assert push["uses"].startswith("docker/build-push-action@") and push["with"]["push"] is True
    record = steps[steps.index(push) + 1]
    assert record["env"]["DIGEST"] == "${{ steps.push.outputs.digest }}"
    assert steps[steps.index(push) + 2]["with"]["name"] == "image-digest"
    jobs = promotion()
    copy = jobs["promote"]["steps"][position(jobs["promote"]["steps"], "prod-deploy.sh image")]
    assert copy["env"]["DIGEST"] == "${{ needs.gate.outputs.digest }}"


def test_the_report_gets_the_step_that_failed_and_its_reason():
    job = promotion()["promote"]
    said = re.findall(r"steps\.(\w+)\.outcome == 'failure' && '(\w+)'", job["outputs"]["failed"])
    assert all(a == b for a, b in said)
    ids = [s.get("id") for s in job["steps"] if "run" in s]
    assert set(ids) - {"rollback"} <= {a for a, _ in said}
    for s in job["steps"]:  # every script that gives a reason is asked for it
        if "prod-deploy.sh" in s.get("run", "") and s["id"] not in ("rollback", "reset"):
            assert f"steps.{s['id']}.outputs.reason" in job["outputs"]["reason"], s["id"]
    assert "toJSON(steps)" not in str(job)
