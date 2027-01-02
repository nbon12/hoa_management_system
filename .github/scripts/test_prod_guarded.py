"""Self-tests for assert-prod-guarded.py (spec 046 US1-AS1), and the order of a promotion's steps (US2-AS4 to AS9)."""
import copy
import importlib.util
import pathlib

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
        "prod-deploy.sh config", "google-github-actions/auth@", "prod-deploy.sh status", "tofu apply",
        "prod-deploy.sh image", "prod-backup.sh", "prod-deploy.sh candidate", "prod-deploy.sh traffic",
        "prod-deploy.sh watch", "prod-deploy.sh rollback", "cloudflare/wrangler-action@", "prod-deploy.sh admin",
        "prod-deploy.sh finish", "prod-report.sh")]
    assert order == sorted(order)


def test_the_plan_passes_the_gate_before_exactly_that_plan_is_applied():
    steps = promotion()["promote"]["steps"]
    run = steps[position(steps, "tofu apply")]["run"]
    assert "set -euo pipefail" in run
    assert run.index('-out="$plan"') < run.index("prod-promotion-gate.sh\" plan") < run.index("tofu apply")
    assert run.rstrip().endswith('tofu apply -input=false -lock-timeout=10m "$plan"')


def test_a_commit_that_is_live_or_was_rejected_changes_nothing():
    steps = promotion()["promote"]["steps"]
    for s in steps[position(steps, "prod-deploy.sh status") + 1:]:
        cond = s["if"]
        assert cond.startswith("steps.status.outputs.state == 'go'") or cond.startswith("always() && steps.")
    assert "state != 'live'" in steps[-1]["if"] and "state != 'rejected'" in steps[-1]["if"]


def test_only_a_bad_watch_rejects_a_commit_and_anything_but_a_good_one_goes_back():
    steps = promotion()["promote"]["steps"]
    back = steps[position(steps, "prod-deploy.sh rollback")]
    assert back["if"] == "always() && steps.traffic.outputs.previous != '' && steps.watch.outcome != 'success'"
    assert back["env"]["REJECT"] == "${{ steps.watch.outcome == 'failure' }}"


def test_the_web_app_is_the_same_commit_and_built_without_credentials():
    jobs = promotion()
    build, sha = jobs["build-web"], "${{ needs.gate.outputs.sha }}"
    assert build["steps"][0]["with"]["ref"] == sha and jobs["promote"]["env"]["SHA"] == sha
    assert "secrets." not in str(build) and "permissions" not in build
