#!/usr/bin/env bash
# Decides whether there is a commit to promote to Production, and which (spec 046 FR-003 to FR-005). Runs in a job
# that holds no Production credential; nothing else of the promotion runs unless this says so.
#
# Env: REPO, GH_TOKEN, RUN_URL, PROD_OPS_AUTOMATED, PROD_SOAK_ENVIRONMENT (default "staging"),
# PROD_STRIPE_PUBLISHABLE_KEY, and the optional GITHUB_OUTPUT, GITHUB_REF, GITHUB_STEP_SUMMARY.
# Output: go=true|false, sha, and reported=true if it said why not on the ops log. The switch being off is exit 0 with go=false. A refusal is exit 1. Both are on the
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

# Newest first: the first deployment that succeeded before the cutoff is the candidate, and every failed one on
# the way there counts against it.
sha="" applied="" failures=0 page=1
while [ -z "$sha" ]; do
  gh api "repos/${REPO}/actions/workflows/test.yml/runs?branch=main&event=push&created=%3E%3D${oldest}&per_page=100&page=${page}" >"$tmp/runs"
  [ "$(jq '.workflow_runs | length' "$tmp/runs")" -gt 0 ] || break
  while read -r id head; do
    read -r conclusion ended <<<"$(job_of "$id" "$deploy_job")" || true
    case "${conclusion:-}" in
      success) if [[ ! "$ended" > "$cutoff" ]]; then sha="$head" applied="$ended"; break; fi ;;
      failure | timed_out) failures=$((failures + 1)) ;;
    esac
  done < <(jq -r '.workflow_runs[] | "\(.id) \(.head_sha)"' "$tmp/runs")
  page=$((page + 1))
done
[[ "$sha" =~ ^[0-9a-f]{40}$ ]] || refuse "no-candidate-${soak}" "No commit reached ${soak^} between 24 hours and ${MAX_AGE_DAYS} days ago."

# Changes of that environment's infrastructure count too.
gh api "repos/${REPO}/actions/workflows/infra-apply.yml/runs?branch=main&created=%3E%3D${oldest}&per_page=100" >"$tmp/applies"
while read -r id; do
  read -r conclusion ended <<<"$(job_of "$id" "Apply (${soak})")" || true
  case "${conclusion:-}" in failure | timed_out) if [[ "$ended" > "$applied" ]]; then failures=$((failures + 1)); fi ;; esac
done < <(jq -r '.workflow_runs[] | select(.conclusion != "success") | .id' "$tmp/applies")

SHA="$sha" STAGING_APPLIED_AT="$applied" STAGING_FAILURES_SINCE="$failures" "$here/prod-promotion-gate.sh" soak || rc=$?
[ "$rc" -le 1 ] || exit "$rc"
if [ "$rc" = 1 ]; then
  refuse "soak-${sha:0:12}" "Gate \`soak\`: a deployment to ${soak^}, or a change of its infrastructure, failed after ${sha:0:12} reached it."
fi
output "sha=$sha"
output "go=true"
