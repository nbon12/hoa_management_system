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
echo "- **Prod gate plan refused:** it would replace a database" >"$TMP/audit"

# says NAME "EXPECTED" VAR=value ...
says() {
  local name="$1" expected="$2"; shift 2
  rm -f "$TMP/comment"
  env -i PATH="$TMP:$PATH" STUB_DIR="$TMP" REPO=o/r RUN_URL=https://run.invalid SHA="$(printf 'b%.0s' {1..40})" AUDIT_FILE="$TMP/audit" "$@" \
    bash "$ROOT/scripts/prod-report.sh" >"$TMP/out" 2>&1
  if grep -qF "$expected" "$TMP/comment" && grep -qF bbbbbbbbbbbb "$TMP/comment" && grep -qF https://run.invalid "$TMP/comment"; then pass=$((pass + 1))
  else fail=$((fail + 1)); echo "not ok - $name: $(cat "$TMP/comment" "$TMP/out")"; fi
}
says "US2-AS9: success names the commit" "Production is on bbbbbbbbbbbb" RESULT=success ROLLBACK=skipped ADMIN=done
says "nobody invited" "Nobody was invited" RESULT=success ADMIN=skipped
says "US2-AS8: a rollback" "was rolled back" RESULT=failure ROLLBACK=success
says "a rollback that failed" "needs attention" RESULT=failure ROLLBACK=failure
says "US2-AS4: a stop, with what the gate said" "it would replace a database" RESULT=failure ROLLBACK=skipped
says "a cancelled run" "isn't live" RESULT=cancelled ROLLBACK=skipped

echo "promotion report tests: ${pass} passed, ${fail} failed"
[ "$fail" -eq 0 ]
