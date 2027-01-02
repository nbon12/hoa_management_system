#!/usr/bin/env bash
# Tests for scripts/prod-deploy.sh (spec 046 US2-AS5 to US2-AS9, US3-AS3, US3-AS4). gcloud is a stub that keeps a Cloud
# Run service in a file and changes it as Cloud Run does; curl and docker are stubs too.
# Run: bash scripts/tests/prod-deploy.test.sh
# shellcheck disable=SC2015 # `check && ok || bad` is the assertion idiom; ok cannot fail
set -uo pipefail

ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
TMP="$(mktemp -d)"
trap 'rm -rf "$TMP"' EXIT
pass=0 fail=0 CASE=""
ok() { pass=$((pass + 1)); }
bad() { fail=$((fail + 1)); echo "not ok - ${CASE}: $*"; sed 's/^/    | /' "$TMP/out"; }

cat >"$TMP/gcloud" <<'STUB'
#!/usr/bin/env bash
echo "$*" >>"$STUB_DIR/calls"
db="$STUB_DIR/service"
edit() { jq "$@" "$db" >"$db.new" && mv "$db.new" "$db"; }
value() { local want="$1" last=""; shift; for a in "$@"; do [ "$last" = "$want" ] && { echo "$a"; return; }; last="$a"; done; }
tag() { edit --arg t "$1" --arg r "$2" '.status.traffic = ([.status.traffic[] | select(.tag != $t)] + [{tag: $t, revisionName: $r, url: "https://\($t).invalid"}])'; }
case "$*" in
  "run services describe"*) [ -z "${NO_SERVICE:-}" ] || exit 1; jq 'del(.images)' "$db" ;;
  "run revisions describe"*) [ -z "${NO_REVISION:-}" ] || exit 1; jq -r --arg r "$4" '.images[$r]' "$db" ;;
  "run deploy"*) image="$(value --image "$@")"
    edit --arg i "$image" '.images["rev-new"] = $i | .spec.template.spec.containers[0].image = $i'
    case "$*" in *"--tag candidate"*) tag candidate rev-new ;; esac ;;
  "run services update-traffic"*)
    case "$*" in
      *"--to-tags candidate=100"*) edit '(.status.traffic[] | select(.tag == "candidate") | .revisionName) as $r
        | .status.traffic = ([.status.traffic[] | select(.tag) | del(.percent)] + [{revisionName: $r, percent: 100}])' ;;
      *--to-revisions*) r="$(value --to-revisions "$@")"
        edit --arg r "${r%=100}" '.status.traffic = ([.status.traffic[] | select(.tag) | del(.percent)] + [{revisionName: $r, percent: 100}])' ;;
      *--update-tags*) t="$(value --update-tags "$@")"; tag "${t%%=*}" "${t#*=}" ;;
    esac ;;
  "logging read"*) [ -z "${BLIND:-}" ] || exit 1; printf '%s' "${STATUSES:-}" | tr ' ' '\n' ;;
  "run jobs execute"*) echo "Invitation sent to someone"; [ -z "${SETUP_FAILS:-}" ] ;;
  "auth print-access-token"*) echo tok ;;
esac
STUB
cat >"$TMP/curl" <<'STUB'
#!/usr/bin/env bash
url="${*: -1}"
echo "curl $url" >>"$STUB_DIR/calls"
n="$(grep -c "^curl .*/health" "$STUB_DIR/calls")"
case "$url" in
  */health) if [ "$n" -gt "${HEALTHY_FOR:-999}" ] || [ "$n" -le "${HEALTHY_AFTER:-0}" ]; then printf 503; else printf 200; fi ;;
  */auth/me) printf 401 ;;
  */swagger/*) printf '%s' "${SWAGGER:-404}" ;;
  *) printf 404 ;;
esac
STUB
# The commits in order: OLDER, OLD, NEW.
cat >"$TMP/gh" <<'STUB'
#!/usr/bin/env bash
range="${2##*/compare/}"; live="${range%%...*}" sha="${range##*...}"
if [ "$live" = "$sha" ]; then echo identical; elif [[ "$sha" > "$live" ]]; then echo ahead; else echo behind; fi
STUB
cat >"$TMP/docker" <<'STUB'
#!/usr/bin/env bash
echo "docker $*" >>"$STUB_DIR/calls"
case "$*" in
  login*) cat >/dev/null ;;
  *inspect*) echo "{\"digest\":\"sha256:${COPY:-aaa}\"}" ;;
esac
STUB
chmod +x "$TMP/gcloud" "$TMP/curl" "$TMP/docker" "$TMP/gh"

OLD="$(printf 'a%.0s' {1..40})" NEW="$(printf 'b%.0s' {1..40})"
# A service on which OLD is live.
reset() {
  jq -n --arg o "r1-docker.pkg.dev/p1/images-prod/nekohoa-api:$OLD" '{spec: {template: {spec: {containers: [{image: $o}]}}}, status: {url: "https://api.invalid", traffic: [{revisionName: "rev-old", percent: 100},
    {tag: "live", revisionName: "rev-old", url: "https://live.invalid"}]}, images: {"rev-old": $o}}' >"$TMP/service"
}
# deploy MODE [VAR=value ...]
deploy() {
  local mode="$1"; shift
  : >"$TMP/calls"; : >"$TMP/output"
  env -i PATH="$TMP:$PATH" STUB_DIR="$TMP" GITHUB_OUTPUT="$TMP/output" GCP_REGION=r1 PROD_GCP_PROJECT_ID=p1 SHA="$NEW" REPO=o/r \
    POLL_SECONDS=0 WATCH_SECONDS=0 "$@" bash "$ROOT/scripts/prod-deploy.sh" "$mode" >"$TMP/out" 2>&1
  rc=$?
}
passes() { [ "$rc" = 0 ] && ok || bad "exit $rc"; }
fails() { [ "$rc" = 1 ] && grep -q "::error::.*$1" "$TMP/out" && ok || bad "exit $rc, expected a failure about '$1'"; }
gives() { grep -qx "$1" "$TMP/output" && ok || bad "no output $1: $(cat "$TMP/output")"; }
serving() { [ "$(jq -r '.status.traffic[] | select(.percent == 100) | .revisionName' "$TMP/service")" = "$1" ] && ok || bad "$1 doesn't have the traffic: $(jq -c .status.traffic "$TMP/service")"; }
changed() { grep -qE 'update-traffic|run deploy|jobs' "$TMP/calls"; }

CASE="US1-AS2: a job stops if the switch was turned off, or if the gate's answer is from an earlier attempt"
deploy allowed PROD_OPS_AUTOMATED=on GATE_ATTEMPT=2 GITHUB_RUN_ATTEMPT=2; passes
deploy allowed PROD_OPS_AUTOMATED=off GATE_ATTEMPT=2 GITHUB_RUN_ATTEMPT=2; [ "$rc" = 1 ] && ok || bad "exit $rc"
deploy allowed PROD_OPS_AUTOMATED=on GATE_ATTEMPT=1 GITHUB_RUN_ATTEMPT=2; fails "Re-run all jobs"

CASE="US2-AS6: what is missing is named, before anything is called"
ALL=(PROD_GCP_WIF_PROVIDER=x PROD_GCP_DEPLOY_SERVICE_ACCOUNT=x PROD_NEON_API_KEY=x PROD_CLOUDFLARE_API_TOKEN=x
  PROD_CLOUDFLARE_ACCOUNT_ID=x PROD_CLOUDFLARE_ZONE_ID=x PROD_STRIPE_PUBLISHABLE_KEY=pk_live_x)
deploy config "${ALL[@]}" PROD_TF_VAR_OPERATOR_SECRETS='{"jwt-secret":"s3cret"}'; passes
deploy config "${ALL[@]}" PROD_TF_VAR_OPERATOR_SECRETS='{}' PROD_NEON_API_KEY= ; fails "PROD_NEON_API_KEY is missing"
gives "reason=Production isn't set up: PROD_NEON_API_KEY is missing."
deploy config; fails "PROD_GCP_WIF_PROVIDER .*PROD_STRIPE_PUBLISHABLE_KEY are missing"
[ -s "$TMP/calls" ] && bad "called something" || ok
deploy config "${ALL[@]}" PROD_TF_VAR_OPERATOR_SECRETS=s3cret; fails "isn't a JSON object"
grep -q s3cret "$TMP/out" && bad "showed a value" || ok

CASE="US2-AS5: a commit that is already live"
reset; deploy status SHA="$OLD"; passes; gives state=live; changed && bad "changed something" || ok
CASE="a commit that isn't live yet"
deploy status; passes; gives state=go; gives first=false
CASE="Production never goes back to an older commit"
deploy status SHA="$(printf '0%.0s' {1..40})"; passes; gives state=older; changed && bad "changed something" || ok
CASE="nor behind a version that has the traffic but wasn't finished"
reset; deploy candidate SHA="$(printf 'd%.0s' {1..40})"; deploy traffic
deploy status; passes; gives state=older; gives first=false
deploy status SHA="$(printf 'd%.0s' {1..40})"; gives state=go
CASE="US2-AS8: done again, the way back is the live version and not the same commit"
deploy candidate SHA="$(printf 'd%.0s' {1..40})"; deploy traffic SHA="$(printf 'd%.0s' {1..40})"; gives previous=rev-old
CASE="a promotion that can't look up the way back moves no traffic"
reset; deploy candidate; deploy traffic NO_REVISION=1; [ "$rc" != 0 ] && ok || bad "exit 0"; serving rev-old
CASE="the first promotion: a placeholder has the traffic"
reset; jq 'del(.status.traffic[1]) | .images["rev-old"] = "us-docker.pkg.dev/cloudrun/container/hello"' "$TMP/service" >"$TMP/s" && mv "$TMP/s" "$TMP/service"
deploy status; gives state=go; gives first=true
CASE="FR-008: a promotion that stopped after people got in isn't the first one any more"
reset; jq 'del(.status.traffic[1])' "$TMP/service" >"$TMP/s" && mv "$TMP/s" "$TMP/service"
deploy status; gives state=go; gives first=false
CASE="FR-008, FR-010: an image without a commit isn't a placeholder, and stops the promotion"
reset; jq '.images["rev-old"] = "r1-docker.pkg.dev/p1/images-prod/nekohoa-api@sha256:aaa"' "$TMP/service" >"$TMP/s" && mv "$TMP/s" "$TMP/service"
deploy status; fails "image without a commit"; grep -qE 'state=|first=' "$TMP/output" && bad "decided anyway" || ok
CASE="a question that gets no answer stops the promotion"
reset; deploy status NO_REVISION=1; [ "$rc" != 0 ] && ok || bad "exit 0"; grep -q 'state=' "$TMP/output" && bad "decided anyway" || ok

CASE="a broken version that the last promotion left doesn't stop the next one"
reset; deploy reset; passes; changed && bad "changed something" || ok
deploy candidate HEALTHY_FOR=0
deploy reset; passes; serving rev-old
grep -q "run deploy nekohoa-api-prod --image r1-docker.pkg.dev/p1/images-prod/nekohoa-api:$OLD --platform managed --no-traffic" "$TMP/calls" && ok || bad "didn't bring back the old image"

CASE="FR-007: the image is copied by its digest, and has to be the same one"
deploy image DIGEST=sha256:aaa; passes
grep -q "imagetools create .*r1-docker.pkg.dev/p1/images-prod/nekohoa-api:$NEW docker.io/sakurapatch/nekohoa-api@sha256:aaa" "$TMP/calls" && ok || bad "not that image"
deploy image DIGEST=sha256:aaa COPY=bbb; fails "isn't the image that was scanned"
deploy image; fails "DIGEST is required"

CASE="US2-AS7: a version that doesn't become healthy gets no traffic"
reset; deploy candidate HEALTHY_FOR=0; fails "didn't become healthy"; serving rev-old
CASE="US2-AS7: nor does one that answers like a development environment"
reset; deploy candidate SWAGGER=200; fails "isn't a Production version"; serving rev-old
CASE="a good version waits without traffic"
reset; deploy candidate HEALTHY_AFTER=5; passes; serving rev-old

CASE="US2-AS8: it gets traffic, and the version before it is remembered"
deploy traffic; passes; gives previous=rev-old; serving rev-new
WATCH=(URL=https://api.invalid REVISION=rev-new)
gives url=https://api.invalid; gives revision=rev-new
CASE="a quiet 15 minutes"
deploy watch "${WATCH[@]}" STATUSES="200 200 500 500 500 500"; passes
[ "$(grep -c '/health' "$TMP/calls")" = 30 ] && ok || bad "didn't watch for 15 minutes"
grep -q 'revision_name="rev-new"' "$TMP/calls" && ok || bad "looked at another version"
deploy watch "${WATCH[@]}" STATUSES="500 500 500 500 500 $(printf '200 %.0s' {1..200})"; passes
CASE="US2-AS8: too many server errors"
deploy watch "${WATCH[@]}" STATUSES="200 500 502 503 500 500"; fails "server error"
CASE="US2-AS8: it becomes unhealthy"
deploy watch "${WATCH[@]}" HEALTHY_FOR=10; fails "health checks in a row"
CASE="errors that can't be read are as bad as errors"
deploy watch "${WATCH[@]}" BLIND=1; fails "can't be read"
CASE="a question about the service can't spoil the watch of a good version"
deploy watch "${WATCH[@]}" NO_SERVICE=1; passes
CASE="US2-AS8: traffic goes back, and that commit isn't tried again"
deploy rollback PREVIOUS=rev-old REJECT=true; passes; serving rev-old; gives marked=true
deploy status; passes; gives state=rejected
deploy status SHA="$(printf 'c%.0s' {1..40})"; gives state=go
CASE="nor is a commit from before the one that was rolled back"
deploy status SHA="$(printf 'a%.0s' {1..39})b"; passes; gives state=older
CASE="US2-AS8: the traffic goes back even if nothing else can be read"
reset; deploy candidate; deploy traffic; deploy rollback PREVIOUS=rev-old REJECT=true NO_SERVICE=1
passes; serving rev-old; grep -q "::warning::.*tries it again" "$TMP/out" && ok || bad "no warning"
gives marked=false
CASE="a promotion that was cancelled goes back too, and is tried again"
reset; deploy candidate; deploy traffic; deploy rollback PREVIOUS=rev-old; serving rev-old; deploy status; gives state=go

CASE="US2-AS9: the last step makes it live"
reset; deploy candidate; deploy traffic; deploy status; gives state=go
deploy finish; passes; deploy status; gives state=live; serving rev-new

CASE="US3-AS3: the setup step gets the new image and the email, and the log names nobody"
MAIL=(ADMIN_EMAIL=owner@example.com SES_FROM_EMAIL=no-reply@example.com)
deploy admin "${MAIL[@]}"; passes; gives admin=done
grep -q "jobs update nekohoa-admin-setup-prod --image r1-docker.pkg.dev/p1/images-prod/nekohoa-api:$NEW" "$TMP/calls" && ok || bad "another image"
grep -q "jobs execute nekohoa-admin-setup-prod --args=--grant-company-admin,owner@example.com,--keep-invitation --wait" "$TMP/calls" && ok || bad "another command"
grep -qE 'owner@|Invitation' "$TMP/out" && bad "the log names the person" || ok
CASE="a setup step that fails is a failure"
deploy admin "${MAIL[@]}" SETUP_FAILS=1; fails "setup step"
CASE="without an address, or without email, nobody is invited and the output says so"
deploy admin SES_FROM_EMAIL=a@example.com; passes; gives admin=skipped; changed && bad "ran it" || ok
deploy admin ADMIN_EMAIL=owner@example.com; passes; gives admin=skipped

echo "production deployment tests: ${pass} passed, ${fail} failed"
[ "$fail" -eq 0 ]
