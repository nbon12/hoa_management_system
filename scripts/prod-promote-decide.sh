#!/usr/bin/env bash
# Decides whether there is a commit to promote to Production, and which (spec 046 FR-003 to FR-005). Runs in a job
# that holds no Production credential; nothing else of the promotion runs unless this says so.
#
# Env: REPO, GH_TOKEN, RUN_URL, PROD_OPS_AUTOMATED, PROD_SOAK_ENVIRONMENT (default "staging"),
# PROD_STRIPE_PUBLISHABLE_KEY, and the optional GITHUB_OUTPUT, GITHUB_REF, GITHUB_STEP_SUMMARY.
# Output: go=true|false, sha, digest (of the image that was scanned), and reported=true if it said why not on the ops log. The switch being off is exit 0 with go=false. A refusal is exit 1. Both are on the
# ops log, once per reason.
set -euo pipefail

: "${REPO:?}" "${RUN_URL:?}"
here="$(cd "$(dirname "$0")" && pwd)"
MAX_AGE_DAYS=14
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT
export AUDIT_FILE="$tmp/audit"
: >"$AUDIT_FILE"

output() { echo "$1" | tee -a "${GITHUB_OUTPUT:-/dev/null}"; }
# stop EXIT KEY TEXT
stop() {
  output "go=false"
  output "reported=true"
  printf '%s\n\n[Run](%s)\n' "$3" "$RUN_URL" | "$here/ops-log.sh" promotion "$2"
  exit "$1"
}
refuse() {
  echo "::error::Production promotion refused: $2"
  [ -z "${GITHUB_STEP_SUMMARY:-}" ] || echo "- **Refused:** $2" >>"$GITHUB_STEP_SUMMARY"
  stop 1 "$1" "**Production promotion refused.** $2"
}

# Only exit 1 means "off" or "refused". Anything else is a broken gate, and that fails this script.
rc=0
"$here/prod-promotion-gate.sh" switch || rc=$?
[ "$rc" -le 1 ] || exit "$rc"
if [ "$rc" = 1 ]; then
  stop 0 switch-off "**Production promotion is off.** The repository variable \`PROD_OPS_AUTOMATED\` isn't \`on\`, so nothing was changed. This is said once, not each day."
fi
[ "${GITHUB_REF:-refs/heads/main}" = refs/heads/main ] || refuse not-main "It only runs from \`main\`."

# The web app is built before any job can see Production's secrets, and it needs this one.
[ -n "${PROD_STRIPE_PUBLISHABLE_KEY:-}" ] || refuse not-set-up "Production isn't set up: the variable \`PROD_STRIPE_PUBLISHABLE_KEY\` is missing."

soak="${PROD_SOAK_ENVIRONMENT:-staging}"
case "$soak" in
  staging) deploy_job="Deploy to Staging" ;;
  dev) deploy_job="Deploy to Dev" ;;
  *) refuse soak-environment "\`PROD_SOAK_ENVIRONMENT\` must be \`staging\` or \`dev\`." ;;
esac

now="$(date -u +%s)"
cutoff="$(jq -nr --argjson t "$((now - 24 * 3600))" '$t | todate')"
oldest="$(jq -nr --argjson t "$((now - MAX_AGE_DAYS * 24 * 3600))" '$t | todate')"

# job_of RUN_ID NAME: conclusion and end of a run's job, from its newest attempt. Nothing if it has no such job.
job_of() {
  gh api "repos/${REPO}/actions/runs/$1/jobs?filter=latest&per_page=100" \
    | jq -r --arg n "$2" '[.jobs[] | select(.name == $n and .status == "completed")][0] // empty | "\(.conclusion) \(.completed_at)"'
}

# failures_of RUN_ID NAME: how often a run's job failed after the candidate got there, in any attempt. One that passed
# when it ran again still counts: that is what 24 hours are meant to show.
failures_of() {
  gh api "repos/${REPO}/actions/runs/$1/jobs?filter=all&per_page=100" | jq --arg n "$2" --arg since "$applied" '
    if (.total_count // 0) > 100 then error("more jobs than one answer holds") else . end | [.jobs[]
    | select(.name == $n and .status == "completed" and (.conclusion == "failure" or .conclusion == "timed_out") and .completed_at > $since)] | length'
}

# Every run in the window, newest first: id, commit, and when it last changed.
: >"$tmp/runs"
page=1
while :; do
  gh api "repos/${REPO}/actions/workflows/test.yml/runs?branch=main&event=push&created=%3E%3D${oldest}&per_page=100&page=${page}" >"$tmp/page"
  jq -r '.workflow_runs[] | "\(.id) \(.head_sha) \(.updated_at)"' "$tmp/page" >>"$tmp/runs"
  [ "$(jq '.workflow_runs | length' "$tmp/page")" = 100 ] || break
  page=$((page + 1))
done

# The candidate: the newest commit whose deployment succeeded before the cutoff.
sha="" applied="" run=""
while read -r id head _; do
  job="$(job_of "$id" "$deploy_job")" # an assignment of its own, so that no answer stops this script
  read -r conclusion ended <<<"$job"
  if [ "${conclusion:-}" = success ] && [[ ! "$ended" > "$cutoff" ]]; then sha="$head" applied="$ended" run="$id"; break; fi
done <"$tmp/runs"
# Nothing is old enough, for example after two quiet weeks: what is live stays live, and that isn't an error.
if [ -z "$sha" ] && ! awk -v cutoff="$cutoff" '$3 <= cutoff { found = 1 } END { exit !found }' "$tmp/runs"; then
  echo "There is nothing new to promote."
  output "go=false"
  output "reported=true"
  exit 0
fi
[[ "$sha" =~ ^[0-9a-f]{40}$ ]] || refuse "no-candidate-${soak}" "No commit reached ${soak^} between 24 hours and ${MAX_AGE_DAYS} days ago."

# Everything that failed after that counts against it: deployments, also of a run that started earlier or ran again...
failures=0
while read -r id _; do
  count="$(failures_of "$id" "$deploy_job")"
  failures=$((failures + count))
done < <(awk -v since="$applied" '$3 > since' "$tmp/runs")

# ...and changes of that environment's infrastructure. The newest one before it counts too: it starts on the same
# merge and ends long before the deployment, so if it failed, the commit ran on infrastructure that isn't its own.
gh api "repos/${REPO}/actions/workflows/infra-apply.yml/runs?branch=main&created=%3E%3D${oldest}&per_page=100" >"$tmp/page"
before="" before_ended=""
while read -r id; do
  count="$(failures_of "$id" "Apply (${soak})")"
  failures=$((failures + count))
  job="$(job_of "$id" "Apply (${soak})")"
  read -r conclusion ended <<<"$job"
  case "${conclusion:-}" in success | failure | timed_out) ;; *) continue ;; esac
  if [[ ! "$ended" > "$applied" ]] && [[ "$ended" > "$before_ended" ]]; then before="$conclusion" before_ended="$ended"; fi
done < <(jq -r '.workflow_runs[].id' "$tmp/page")
case "$before" in "" | success) ;; *) failures=$((failures + 1)) ;; esac

SHA="$sha" STAGING_APPLIED_AT="$applied" STAGING_FAILURES_SINCE="$failures" "$here/prod-promotion-gate.sh" soak || rc=$?
[ "$rc" -le 1 ] || exit "$rc"
if [ "$rc" = 1 ]; then
  refuse "soak-${soak}" "Gate \`soak\`: a deployment to ${soak^}, or a change of its infrastructure, failed after ${sha:0:12} reached it, or its own change of the infrastructure did."
fi

# The digest that the run recorded when it pushed the scanned image. A tag on Docker Hub can be overwritten; this can't.
# A run that ran again has one per attempt, and the newest image is the one that was deployed.
artifact="$(gh api "repos/${REPO}/actions/runs/${run}/artifacts?name=image-digest&per_page=100" \
  | jq -r '.artifacts | max_by(.created_at) | .id // empty')"
digest=""
if [ -n "$artifact" ]; then
  gh api "repos/${REPO}/actions/artifacts/${artifact}/zip" >"$tmp/digest.zip"
  digest="$(unzip -p "$tmp/digest.zip" image-digest)"
fi
[[ "$digest" =~ ^sha256:[0-9a-f]{64}$ ]] || refuse no-digest "The digest of the scanned image of ${sha:0:12} isn't there, so it can't be told from another one."

output "sha=$sha"
output "digest=$digest"
output "go=true"
