#!/usr/bin/env bash
# Tests for scripts/prod-promote-decide.sh (spec 046 US1-AS2, US1-AS3, US2-AS1 to US2-AS3). gh is a stub that answers
# from recorded runs and keeps the ops log in a file.
# Run: bash scripts/tests/prod-promote-decide.test.sh
# shellcheck disable=SC2015 # `check && ok || bad` is the assertion idiom; ok cannot fail
set -uo pipefail

ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
TMP="$(mktemp -d)"
trap 'rm -rf "$TMP"' EXIT
pass=0 fail=0 CASE=""
ok() { pass=$((pass + 1)); }
bad() { fail=$((fail + 1)); echo "not ok - ${CASE}: $*"; sed 's/^/    | /' "$TMP/out"; }

cat >"$TMP/gh" <<'STUB'
#!/usr/bin/env bash
echo "$2" >>"$STUB_DIR/calls"
page="$(grep -o '[?&]page=[0-9]*' <<<"$2" | cut -d= -f2)"
case "$2" in
  */workflows/test.yml/runs*) if [ "$page" = 1 ]; then cat "$STUB_DIR/runs"; else echo '{"workflow_runs":[]}'; fi ;;
  */workflows/infra-apply.yml/runs*) cat "$STUB_DIR/applies" ;;
  */actions/runs/*/artifacts*) id="${2#*/actions/runs/}"; if [ -n "${NO_DIGEST:-}" ]; then echo '{"artifacts":[]}'; else jq -n --argjson id "${id%%/*}" '{artifacts: [{id: 1, created_at: "2026-01-01T00:00:00Z"}, {id: $id, created_at: "2026-01-03T00:00:00Z"}, {id: 2, created_at: "2026-01-02T00:00:00Z"}]}'; fi ;;
  */actions/artifacts/[12]/zip) echo "an older attempt's image" ;;
  */actions/artifacts/*/zip) cat "$STUB_DIR/digest.zip" ;;
  */actions/runs/*/jobs*) id="${2#*/actions/runs/}"; f="$STUB_DIR/jobs-${id%%/*}"
    case "$2" in *filter=all*) jq -s '{jobs: map(.jobs) | add}' "$f" $(ls "$f-earlier" 2>/dev/null) ;; *) cat "$f" ;; esac ;;
  *"issues?labels=ops-log"*) echo 296 ;;
  *"/issues/296/comments?"*) cat "$STUB_DIR/comments" ;;
  *"/issues/296/comments") jq --arg b "${4#body=}" '. + [{user: {login: "github-actions[bot]"}, body: $b}]' "$STUB_DIR/comments" >"$STUB_DIR/c" && mv "$STUB_DIR/c" "$STUB_DIR/comments" ;;
  *) echo "unexpected: $*" >&2; exit 1 ;;
esac
STUB
chmod +x "$TMP/gh"

DIGEST="sha256:$(printf 'd%.0s' {1..64})"
echo "$DIGEST" >"$TMP/image-digest"
zip_digest() { python3 -c 'import sys, zipfile; zipfile.ZipFile(sys.argv[1], "w").write(sys.argv[2], "image-digest")' "$TMP/digest.zip" "$TMP/image-digest"; }
zip_digest
ago() { jq -rn --argjson h "$1" 'now - $h * 3600 | todate'; }
sha_of() { printf '%040d' "$1"; }
reset() { rm -f "$TMP"/jobs-*; echo '{"workflow_runs":[]}' | tee "$TMP/runs" >"$TMP/applies"; echo '[]' >"$TMP/comments"; }
# run_ FILE ID JOB CONCLUSION HOURS_AGO: adds a run. Add them newest first, as GitHub lists them.
run_() {
  jq --argjson id "$2" --arg s "$(sha_of "$2")" --arg c "$4" --arg u "$(ago "$5")" '.workflow_runs += [{id: $id, head_sha: $s, conclusion: $c, updated_at: $u}]' "$TMP/$1" >"$TMP/r" && mv "$TMP/r" "$TMP/$1"
  jq -n --arg n "$3" --arg c "$4" --arg e "$(ago "$5")" '{jobs: [{name: "Build & Test", status: "completed", conclusion: "success", completed_at: $e},
    {name: $n, status: "completed", conclusion: $c, completed_at: $e}]}' >"$TMP/jobs-$2"
}
deployed() { run_ runs "$1" "Deploy to Dev" "$2" "$3"; }
decide() {
  : >"$TMP/output"; : >"$TMP/calls"
  env -i PATH="$TMP:$PATH" STUB_DIR="$TMP" GITHUB_OUTPUT="$TMP/output" REPO=o/r RUN_URL=https://run.invalid/1 "$@" \
    bash "$ROOT/scripts/prod-promote-decide.sh" >"$TMP/out" 2>&1
  rc=$?
}
exit_is() { [ "$rc" = "$1" ] && ok || bad "exit $rc, expected $1"; }
go_is() { grep -qx "go=$1" "$TMP/output" && [ "$(grep -c '^go=' "$TMP/output")" = 1 ] && ok || bad "expected go=$1: $(cat "$TMP/output")"; }
logged() { [ "$(jq length "$TMP/comments")" = "$1" ] && ok || bad "$(jq length "$TMP/comments") comments, expected $1"; }
log_says() { jq -e --arg t "$1" '.[-1].body | contains($t)' "$TMP/comments" >/dev/null && ok || bad "the ops log lacks '$1'"; }
ON=(PROD_OPS_AUTOMATED=on PROD_SOAK_ENVIRONMENT=dev PROD_STRIPE_PUBLISHABLE_KEY=pk_live_x)

CASE="US1-AS2: with the switch off it stops without an error, and looks at no commit"
reset; deployed 1 success 30
for v in "" off ON true; do
  decide PROD_OPS_AUTOMATED="$v" PROD_SOAK_ENVIRONMENT=dev
  exit_is 0; go_is false
  grep -q workflows "$TMP/calls" && bad "looked for a commit" || ok
done
CASE="US1-AS3: and the ops log says so once"
logged 1; log_says "Production promotion is off"

CASE="US2-AS1: of 2, 30 and 50 hours ago, the one from 30 hours ago"
reset; deployed 2 success 2; deployed 30 success 30; deployed 50 success 50
decide "${ON[@]}"; exit_is 0; go_is true; logged 0
grep -qx "sha=$(sha_of 30)" "$TMP/output" && ok || bad "wrong commit: $(cat "$TMP/output")"
grep -q '/actions/runs/30/artifacts' "$TMP/calls" && grep -qx "digest=$DIGEST" "$TMP/output" && ok || bad "not the digest of that commit's image"

CASE="FR-007: without the digest of the scanned image, or with something else in its place, nothing is promoted"
decide "${ON[@]}" NO_DIGEST=1; exit_is 1; go_is false; log_says "digest"
echo "latest" >"$TMP/image-digest"; zip_digest; decide "${ON[@]}"; exit_is 1; go_is false
echo "$DIGEST" >"$TMP/image-digest"; zip_digest; echo '[]' >"$TMP/comments"

CASE="US2-AS2: a failed deployment after that is a refusal that names the gate"
for how in failure timed_out; do
  reset; deployed 2 success 2; deployed 10 $how 10; deployed 30 success 30
  decide "${ON[@]}"; exit_is 1; go_is false; logged 1; log_says "Gate \`soak\`"
done
decide "${ON[@]}"; logged 1

CASE="US2-AS2: so is a failed change of its infrastructure"
reset; deployed 30 success 30; run_ applies 5 "Apply (dev)" failure 5
decide "${ON[@]}"; exit_is 1; go_is false; log_says "Gate \`soak\`"

CASE="US2-AS2: also of a run that started earlier and failed later"
reset; deployed 30 success 30; deployed 31 failure 5
decide "${ON[@]}"; exit_is 1; go_is false; log_says "Gate \`soak\`"

CASE="US2-AS2: also if it passed when it ran again"
reset; deployed 10 failure 10; mv "$TMP/jobs-10" "$TMP/jobs-10-earlier"; reset_runs="$(jq 'del(.workflow_runs[0])' "$TMP/runs")"; echo "$reset_runs" >"$TMP/runs"
deployed 10 success 9; deployed 30 success 30
decide "${ON[@]}"; exit_is 1; go_is false; log_says "Gate \`soak\`"

CASE="a failure before that commit, a cancelled or a skipped deployment doesn't count"
reset; deployed 3 cancelled 3; deployed 4 skipped 4; deployed 30 success 30; deployed 40 failure 40
run_ applies 44 "Apply (dev)" success 44; run_ applies 45 "Apply (dev)" failure 45
decide "${ON[@]}"; exit_is 0; go_is true

CASE="US2-AS2: a commit whose own change of the infrastructure failed isn't promoted"
reset; deployed 30 success 30; run_ applies 31 "Apply (dev)" failure 31; run_ applies 50 "Apply (dev)" success 50
decide "${ON[@]}"; exit_is 1; go_is false; log_says "Gate \`soak\`"

CASE="another environment's infrastructure doesn't count"
reset; deployed 30 success 30; run_ applies 5 "Apply (staging)" failure 5
decide "${ON[@]}"; exit_is 0; go_is true

CASE="US2-AS3: without PROD_SOAK_ENVIRONMENT it looks for Staging, and Dev's deployments don't count"
reset; deployed 30 success 30
decide "${ON[@]}" PROD_SOAK_ENVIRONMENT=; exit_is 1; go_is false; log_says "No commit reached Staging"
CASE="US2-AS3: it takes a commit that did reach Staging"
run_ runs 31 "Deploy to Staging" success 31
decide "${ON[@]}" PROD_SOAK_ENVIRONMENT=; exit_is 0; go_is true
grep -qx "sha=$(sha_of 31)" "$TMP/output" && ok || bad "wrong commit"

CASE="FR-003: nothing old enough isn't an error, and isn't worth a comment"
reset; decide "${ON[@]}"; exit_is 0; go_is false; logged 0
deployed 2 success 2; decide "${ON[@]}"; exit_is 0; go_is false; logged 0
grep -qx reported=true "$TMP/output" && ok || bad "the report would call it broken"

CASE="commits that never reached it, an unknown environment, or another branch is a refusal"
reset; deployed 30 skipped 30
decide "${ON[@]}"; exit_is 1; go_is false; log_says "No commit reached Dev"
decide "${ON[@]}" PROD_SOAK_ENVIRONMENT=prod; exit_is 1; go_is false
deployed 30 success 30
decide "${ON[@]}" GITHUB_REF=refs/heads/other; exit_is 1; go_is false

CASE="US2-AS6: a missing variable is named before anything is built"
decide "${ON[@]}" PROD_STRIPE_PUBLISHABLE_KEY=; exit_is 1; go_is false; log_says 'PROD_STRIPE_PUBLISHABLE_KEY'

CASE="no answer about one run isn't read as no failure"
for id in 10 30; do
  reset; deployed 10 failure 10; deployed 30 success 30; rm "$TMP/jobs-$id"
  decide "${ON[@]}"; [ "$rc" != 0 ] && ok || bad "exit 0"; grep -q 'go=true' "$TMP/output" && bad "went on" || ok
done
reset; deployed 30 success 30; run_ applies 5 "Apply (dev)" failure 5; rm "$TMP/jobs-5"
decide "${ON[@]}"; [ "$rc" != 0 ] && ok || bad "exit 0"; grep -q 'go=true' "$TMP/output" && bad "went on" || ok

CASE="a broken gate is a failure, and not the same as off"
mkdir -p "$TMP/broken"; cp "$ROOT"/scripts/{prod-promote-decide,ops-log}.sh "$TMP/broken/"
printf '#!/bin/sh\nexit 2\n' >"$TMP/broken/prod-promotion-gate.sh"; chmod +x "$TMP/broken/"*.sh
: >"$TMP/output"
env -i PATH="$TMP:$PATH" STUB_DIR="$TMP" GITHUB_OUTPUT="$TMP/output" REPO=o/r RUN_URL=x "${ON[@]}" bash "$TMP/broken/prod-promote-decide.sh" >"$TMP/out" 2>&1
rc=$?; exit_is 2; [ -s "$TMP/output" ] && bad "said something: $(cat "$TMP/output")" || ok

CASE="if GitHub doesn't answer, nothing goes on"
reset; rm "$TMP/runs"
decide "${ON[@]}"; [ "$rc" != 0 ] && ok || bad "exit 0"; grep -q 'go=true' "$TMP/output" && bad "went on" || ok

echo "promotion decision tests: ${pass} passed, ${fail} failed"
[ "$fail" -eq 0 ]
