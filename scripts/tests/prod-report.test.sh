#!/usr/bin/env bash
# Tests for scripts/prod-report.sh (spec 046 US2-AS8, US2-AS9). gh is a stub that keeps the last comment.
# Run: bash scripts/tests/prod-report.test.sh
# shellcheck disable=SC2015 # `check && ok || bad` is the assertion idiom; ok cannot fail
set -uo pipefail

ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
TMP="$(mktemp -d)"
trap 'rm -rf "$TMP"' EXIT
pass=0 fail=0
cat >"$TMP/gh" <<'STUB'
#!/usr/bin/env bash
case "$2" in *labels=ops-log*) echo 1 ;; *comments\?*) echo '[]' ;; *) printf '%s' "${4#body=}" >"$STUB_DIR/comment" ;; esac
STUB
chmod +x "$TMP/gh"

# report VAR=value ...: sets $rc.
report() {
  rm -f "$TMP/comment"
  env -i PATH="$TMP:$PATH" STUB_DIR="$TMP" REPO=o/r RUN_URL=https://run.invalid SHA="$(printf 'b%.0s' {1..40})" GATE=success "$@" \
    bash "$ROOT/scripts/prod-report.sh" >"$TMP/out" 2>&1
  rc=$?
}
# says NAME "EXPECTED" VAR=value ...
says() {
  local name="$1" expected="$2"; shift 2
  report "$@"
  if [ "$rc" = 0 ] && grep -qF "$expected" "$TMP/comment" && { [ "${SHOWS_COMMIT:-}" = no ] || grep -qF bbbbbbbbbbbb "$TMP/comment"; } && grep -qF https://run.invalid "$TMP/comment"; then pass=$((pass + 1))
  else fail=$((fail + 1)); echo "not ok - $name: $(cat "$TMP/comment" "$TMP/out")"; fi
}
# silent NAME VAR=value ...
silent() {
  local name="$1"; shift
  report "$@"
  if [ "$rc" = 0 ] && [ ! -e "$TMP/comment" ]; then pass=$((pass + 1)); else fail=$((fail + 1)); echo "not ok - $name: $(cat "$TMP/out")"; fi
}
says "US2-AS9: success names the commit" "Production is on bbbbbbbbbbbb" PROMOTE=success STATE=go ROLLBACK=skipped WEB=success FINISH=success ADMIN=done
says "nobody invited" "Nobody was invited" PROMOTE=success STATE=go WEB=success FINISH=success ADMIN=skipped
says "a web app that failed" "web app couldn't be deployed" PROMOTE=success STATE=go WEB=failure FINISH=skipped
says "an administrator step that failed" "first administrator failed" PROMOTE=success STATE=go WEB=success FINISH=failure
says "US2-AS8: a rollback" "was rolled back" PROMOTE=failure STATE=go ROLLBACK=success
says "a rollback that couldn't be marked" "tries it again" PROMOTE=failure STATE=go ROLLBACK=success MARKED=false
says "a rollback that failed" "needs attention" PROMOTE=failure STATE=go ROLLBACK=failure
says "a rollback that was cut off" "needs attention" PROMOTE=cancelled STATE=go ROLLBACK=cancelled
says "US2-AS4: a refused plan, with the gate" 'Gate plan' PROMOTE=failure STATE=go ROLLBACK=skipped FAILED=infra REASON="Gate plan: it would delete data"
says "US2-AS6: what is missing" "PROD_X is missing" PROMOTE=failure FAILED=config REASON="Production isn't set up: PROD_X is missing."
says "a build that failed" "couldn't be built" BUILD=failure PROMOTE=skipped
says "a cancelled run" "isn't live" PROMOTE=cancelled ROLLBACK=skipped
SHOWS_COMMIT=no says "a gate that broke" "is broken" GATE=failure SHA= PROMOTE=skipped
silent "US1-AS3: the gate already said why not" REPORTED=true PROMOTE=skipped
silent "US1-AS3: also if it refused" GATE=failure REPORTED=true PROMOTE=skipped
silent "US2-AS5: the commit is already live" PROMOTE=success STATE=live ROLLBACK=skipped
silent "a commit that is older than what is live" PROMOTE=success STATE=older
silent "a commit that was rejected before" PROMOTE=success STATE=rejected ROLLBACK=skipped

# key VAR=value ...: the marker that ops-log.sh compares with the last one.
key() { report "$@"; head -1 "$TMP/comment"; }
same() { if [ "$2" = "$3" ]; then got=same; else got=other; fi; if [ "$got" = "$1" ]; then pass=$((pass + 1)); else fail=$((fail + 1)); echo "not ok - $4: $2 and $3"; fi; }
missing="$(key SHA=1111 PROMOTE=failure FAILED=config REASON=x)"
same same "$missing" "$(key SHA=2222 PROMOTE=failure FAILED=config REASON=x)" "FR-003: one reason is one comment, also for another commit"
same other "$missing" "$(key SHA=1111 PROMOTE=failure FAILED=infra REASON=x)" "FR-003: another reason is a new comment, also for the same commit"
same other "$(key SHA=1111 PROMOTE=success STATE=go WEB=success FINISH=success)" "$(key SHA=2222 PROMOTE=success STATE=go WEB=success FINISH=success)" "a commit that is live is news"

echo "promotion report tests: ${pass} passed, ${fail} failed"
[ "$fail" -eq 0 ]
