#!/usr/bin/env bash
# The steps of a promotion on Cloud Run (spec 046 FR-007 to FR-010, FR-013). The workflow prod-promote.yml calls
# them in this order:
#
#   allowed    the switch is still on, and the gate ran in this attempt; the first step of each job
#   config     every setting is there; names the ones that aren't, and never shows a value
#   status     state=go|live|older|rejected for SHA, and first=true while the placeholder has the traffic
#   reset      makes the version with the traffic the service's newest again, if the last promotion left another one
#   image      copies the scanned image, by its DIGEST, to Production's registry
#   candidate  starts the version without traffic, waits for its health, and checks that it is Production
#   traffic    sends traffic to it; previous=the way back, and url and revision for the watch
#   watch      WATCH_MINUTES (15) of URL and REVISION: health and server errors; exit 1 if either is bad
#   rollback   sends traffic back to PREVIOUS. With REJECT=true this commit isn't tried again; marked=false if
#              that couldn't be recorded
#   admin      spec 030's setup step for ADMIN_EMAIL; nothing if there is an administrator or a
#              pending invitation
#   finish     marks the version as live
#
# What is live, and what was rejected, is kept in the service itself, as the traffic tags "live" and "rejected".
# Env: SHA, GCP_REGION, PROD_GCP_PROJECT_ID, and a signed-in gcloud. "status" also needs REPO and GH_TOKEN. Output goes to GITHUB_OUTPUT as well.
set -euo pipefail

MODE="${1:-}"
SERVICE=nekohoa-api-prod
JOB=nekohoa-admin-setup-prod
here="$(cd "$(dirname "$0")" && pwd)"
POLL="${POLL_SECONDS:-5}"

output() { echo "$1" | tee -a "${GITHUB_OUTPUT:-/dev/null}"; }
# A reason is for the ops log too, so it names no person, no value and no address.
fail() { echo "::error::$1" >&2; echo "reason=$1" >>"${GITHUB_OUTPUT:-/dev/null}"; exit 1; }
need() { local v; for v in "$@"; do [ -n "${!v:-}" ] || fail "${v} is required for '${MODE}'."; done; }

run_gcloud() { gcloud run "$@" --region "$GCP_REGION" --project "$PROD_GCP_PROJECT_ID" --quiet; }
service() { run_gcloud services describe "$SERVICE" --format=json; }
# revision_of TAG, and the revision with the traffic. image_of REVISION: its tag is the commit.
revision_of() { service | jq -r --arg t "$1" '[.status.traffic[]? | select(.tag == $t) | .revisionName][0] // empty'; }
serving_revision() { service | jq -re '[.status.traffic[]? | select((.percent // 0) > 0)] | max_by(.percent) | .revisionName'; }
image_of() { run_gcloud revisions describe "$1" --format='value(spec.containers[0].image)' | grep .; }
# commit_in IMAGE: its tag. An image that someone deployed by digest has none, and then nobody can say what it is.
commit_in() {
  [[ "$1" =~ /images-prod/nekohoa-api:([0-9a-f]{40})$ ]] || fail "A version in Production has an image without a commit, so it can't be compared."
  echo "${BASH_REMATCH[1]}"
}
# relation_to COMMIT: ahead, identical, behind or diverged, for SHA.
relation_to() { gh api "repos/${REPO}/compare/$1...${SHA}" --jq .status; }
# A call that the way back depends on gets three tries.
insist() { local i; for i in 1 2 3; do if "$@"; then return 0; fi; [ "$i" = 3 ] || sleep "$POLL"; done; return 1; }
image() { echo "${GCP_REGION}-docker.pkg.dev/${PROD_GCP_PROJECT_ID}/images-prod/nekohoa-api:${SHA}"; }

case "$MODE" in
  allowed)
    # "Re-run failed jobs" keeps the gate's old answer, so a run from before the switch was turned off would go on.
    need GATE_ATTEMPT GITHUB_RUN_ATTEMPT
    [ "$GATE_ATTEMPT" = "$GITHUB_RUN_ATTEMPT" ] || fail "The gate didn't run again. Use \"Re-run all jobs\"."
    "$here/prod-promotion-gate.sh" switch ;;

  config)
    missing=()
    for v in PROD_GCP_PROJECT_ID PROD_GCP_WIF_PROVIDER PROD_GCP_DEPLOY_SERVICE_ACCOUNT PROD_NEON_API_KEY \
      PROD_CLOUDFLARE_API_TOKEN PROD_CLOUDFLARE_ACCOUNT_ID PROD_CLOUDFLARE_ZONE_ID PROD_TF_VAR_OPERATOR_SECRETS \
      PROD_STRIPE_PUBLISHABLE_KEY GCP_REGION; do
      [ -n "${!v:-}" ] || missing+=("$v")
    done
    [ ${#missing[@]} -eq 0 ] || fail "Production isn't set up: ${missing[*]} $([ ${#missing[@]} -eq 1 ] && echo is || echo are) missing."
    jq -e 'type == "object"' <<<"$PROD_TF_VAR_OPERATOR_SECRETS" >/dev/null 2>&1 || fail "PROD_TF_VAR_OPERATOR_SECRETS isn't a JSON object."
    echo "Every setting is there." ;;

  status)
    need SHA GCP_REGION PROD_GCP_PROJECT_ID REPO
    # Each answer in an assignment of its own: inside a condition a failed call would only look like "no".
    serving="$(serving_revision)"
    serving_image="$(image_of "$serving")"
    live="$(revision_of live)"
    rejected="$(revision_of rejected)"
    bases=()
    case "$serving_image" in
      */images-prod/*) first=false commit="$(commit_in "$serving_image")"; bases+=("serving $commit") ;;
      *) first=true ;; # the placeholder
    esac
    if [ -n "$rejected" ]; then image="$(image_of "$rejected")"; commit="$(commit_in "$image")"; bases+=("rejected $commit"); fi
    if [ -n "$live" ]; then image="$(image_of "$live")"; commit="$(commit_in "$image")"; bases+=("live $commit"); fi
    output "first=$first"
    # Production only moves forward: from what is live, from what has the traffic (if the last promotion stopped
    # before its end) and from what was rolled back, because each of them has changed the tables.
    state=go
    for base in ${bases[@]+"${bases[@]}"}; do
      relation="$(relation_to "${base#* }")"
      case "$relation ${base% *}" in
        ahead* | "identical serving") ;;
        "identical live" | "identical rejected") state="${base% *}"; break ;;
        behind*) state=older; break ;;
        *) fail "${SHA:0:12} doesn't follow the ${base% *} commit (${relation:-no answer})." ;;
      esac
    done
    case "$state" in
      older) echo "::notice::${SHA:0:12} is older than a commit that Production already had." ;;
      rejected) echo "::notice::${SHA:0:12} was rolled back before, so it isn't tried again. A newer commit is." ;;
    esac
    output "state=$state" ;;

  reset)
    need GCP_REGION PROD_GCP_PROJECT_ID
    # OpenTofu starts a new version of whatever image the service had last. If that one can't start, every apply
    # would fail, also the one that brings the fix.
    newest="$(service | jq -r '.spec.template.spec.containers[0].image')"
    serving="$(serving_revision)"
    serving_image="$(image_of "$serving")"
    if [ "$newest" = "$serving_image" ]; then echo "The newest version is the one with the traffic."; exit 0; fi
    run_gcloud deploy "$SERVICE" --image "$serving_image" --platform managed --no-traffic >/dev/null
    echo "The last promotion left another version, so the one with the traffic is the newest again." ;;

  image)
    need SHA DIGEST GCP_REGION PROD_GCP_PROJECT_ID
    gcloud auth print-access-token | docker login -u oauth2accesstoken --password-stdin "https://${GCP_REGION}-docker.pkg.dev" >/dev/null 2>&1 \
      || fail "Couldn't sign in to Production's registry."
    # By digest, because a tag on Docker Hub can be overwritten. A plain copy: by default a single image is wrapped in
    # a new index, which has another digest.
    docker buildx imagetools create --prefer-index=false --tag "$(image)" "docker.io/sakurapatch/nekohoa-api@${DIGEST}" >/dev/null
    copied="$(docker buildx imagetools inspect "$(image)" --format '{{json .Manifest}}' | jq -re .digest)"
    [ "$copied" = "$DIGEST" ] || fail "The copy isn't the image that was scanned."
    echo "Production has the image of ${SHA:0:12}." ;;

  candidate)
    need SHA GCP_REGION PROD_GCP_PROJECT_ID
    run_gcloud deploy "$SERVICE" --image "$(image)" --platform managed --no-traffic --tag candidate
    url="$(service | jq -r '[.status.traffic[]? | select(.tag == "candidate") | .url][0] // empty')"
    [ -n "$url" ] || fail "The new version has no address."
    # Migrations run while it starts, so it gets five minutes.
    for i in $(seq 1 60); do
      [ "$(curl -s --max-time 20 -o /dev/null -w '%{http_code}' "$url/health" || true)" = 200 ] && break
      [ "$i" -lt 60 ] || fail "The new version didn't become healthy, so it gets no traffic."
      sleep "$POLL"
    done
    "$here/prod-smoke.sh" "$url" || fail "The new version isn't a Production version, so it gets no traffic." ;;

  traffic)
    need SHA GCP_REGION PROD_GCP_PROJECT_ID
    # Everything that the watch and the way back need is looked up while nothing has happened yet.
    previous="$(serving_revision)" || fail "No version has traffic now, so there would be no way back."
    previous_image="$(image_of "$previous")"
    if [ "${previous_image##*:}" = "$SHA" ]; then
      # This commit had the traffic before, in a promotion that wasn't finished. The way back is the live one.
      live="$(revision_of live)"
      previous="${live:-$previous}"
    fi
    url="$(service | jq -re .status.url)"
    revision="$(revision_of candidate)"
    [ -n "$revision" ] || fail "There is no new version."
    output "url=$url"
    output "revision=$revision"
    output "previous=$previous" # before the change, so that the way back is known if this stops halfway
    run_gcloud services update-traffic "$SERVICE" --to-tags candidate=100 >/dev/null
    echo "${SHA:0:12} has the traffic." ;;

  watch)
    need GCP_REGION PROD_GCP_PROJECT_ID URL REVISION
    since="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
    minutes="${WATCH_MINUTES:-15}" unhealthy=0 blind=0
    for minute in $(seq 1 "$minutes"); do
      for _ in 1 2; do
        sleep "${WATCH_SECONDS:-30}"
        if [ "$(curl -s --max-time 20 -o /dev/null -w '%{http_code}' "$URL/health" || true)" = 200 ]; then unhealthy=0; else unhealthy=$((unhealthy + 1)); fi
        [ "$unhealthy" -lt 3 ] || fail "Three health checks in a row failed."
      done
      # shellcheck disable=SC2153 # REVISION is from the environment
      if statuses="$(gcloud logging read "resource.type=\"cloud_run_revision\" AND resource.labels.revision_name=\"${REVISION}\" AND httpRequest.status>0 AND timestamp>=\"${since}\"" \
        --project "$PROD_GCP_PROJECT_ID" --limit 5000 --format='value(httpRequest.status)')"; then
        blind=0
        # At least 5 server errors, and at least 5% of the requests.
        awk '$1 >= 500 { bad++ } $1 > 0 { all++ } END { exit !(bad >= 5 && bad * 20 >= all) }' <<<"$statuses" \
          && fail "Too many requests ended in a server error."
      else
        blind=$((blind + 1))
        [ "$blind" -lt 3 ] || fail "The share of server errors can't be read."
      fi
      echo "Minute ${minute} of ${minutes}: fine."
    done ;;

  rollback)
    need GCP_REGION PROD_GCP_PROJECT_ID PREVIOUS
    # The traffic first. Nothing that only matters for later may come before it.
    # shellcheck disable=SC2153 # from the environment
    insist run_gcloud services update-traffic "$SERVICE" --to-revisions "${PREVIOUS}=100" >/dev/null \
      || fail "The traffic couldn't be sent back."
    echo "The version before it has the traffic again."
    if [ "${REJECT:-}" = true ]; then
      if rejected="$(insist revision_of candidate)" && [ -n "$rejected" ] \
        && insist run_gcloud services update-traffic "$SERVICE" --update-tags "rejected=${rejected}" >/dev/null; then
        echo "This commit won't be tried again."
        output "marked=true"
      else
        echo "::warning::This commit couldn't be marked as rejected, so the next promotion tries it again."
        output "marked=false"
      fi
    fi ;;

  admin)
    need SHA GCP_REGION PROD_GCP_PROJECT_ID
    if [ -z "${ADMIN_EMAIL:-}" ] || [ -z "${SES_FROM_EMAIL:-}" ]; then
      echo "::notice::The first Company Administrator isn't invited: that takes PROD_FIRST_ADMIN_EMAIL and PROD_SES_FROM_EMAIL."
      output "admin=skipped"
      exit 0
    fi
    [[ "$ADMIN_EMAIL" != *,* ]] || fail "PROD_FIRST_ADMIN_EMAIL must be one address."
    run_gcloud jobs update "$JOB" --image "$(image)" >/dev/null
    # What it printed is in the execution's own log, because it can name a person and this log is public.
    run_gcloud jobs execute "$JOB" --args="--grant-company-admin,${ADMIN_EMAIL},--keep-invitation" --wait >/dev/null 2>&1 \
      || fail "The setup step for the first Company Administrator failed: see the executions of ${JOB} in Cloud Run."
    output "admin=done" ;;

  finish)
    need SHA GCP_REGION PROD_GCP_PROJECT_ID
    revision="$(revision_of candidate)"
    [ -n "$revision" ] || fail "There is no new version to mark."
    run_gcloud services update-traffic "$SERVICE" --update-tags "live=${revision}" >/dev/null
    echo "${SHA:0:12} is live." ;;

  *) echo "::error::usage: $0 allowed|config|status|reset|image|candidate|traffic|watch|rollback|admin|finish" >&2; exit 2 ;;
esac
