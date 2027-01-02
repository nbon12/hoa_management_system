#!/usr/bin/env bash
# Tests for scripts/ops-log.sh (spec 046 US1-AS3). gh is a stub that keeps the issue's comments in a file.
# Run: bash scripts/tests/ops-log.test.sh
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
db="$STUB_DIR/comments"
case "$2" in
  *"issues?labels=ops-log"*) [ -n "${NO_ISSUE:-}" ] || echo 296 ;;
  *"/issues/296/comments?"*) page="${2##*page=}"; jq --argjson p "$page" '.[(($p - 1) * 100):($p * 100)]' "$db" ;;
  *"/issues/296/comments") [ -z "${DOWN:-}" ] || exit 1
    jq --arg b "${4#body=}" '. + [{user: {login: "github-actions[bot]"}, body: $b}]' "$db" >"$db.new" && mv "$db.new" "$db" ;;
  *) echo "unexpected: $*" >&2; exit 1 ;;
esac
STUB
chmod +x "$TMP/gh"
echo '[]' >"$TMP/comments"

# log TOPIC KEY TEXT [VAR=value ...]
log() {
  local topic="$1" key="$2" text="$3"; shift 3
  env -i PATH="$TMP:$PATH" STUB_DIR="$TMP" REPO=o/r "$@" bash "$ROOT/scripts/ops-log.sh" "$topic" "$key" <<<"$text" >"$TMP/out" 2>&1
  rc=$?; [ "$rc" = 0 ] && ok || bad "failed"
}
count_is() { [ "$(jq length "$TMP/comments")" = "$1" ] && ok || bad "$(jq length "$TMP/comments") comments, expected $1"; }

CASE="US1-AS3: the same reason each day is one comment"
log promotion switch-off "Off, 1 day"; count_is 1
[ "$(jq -r '.[0].body' "$TMP/comments")" = $'<!-- ops-log:promotion:switch-off -->\nOff, 1 day' ] && ok || bad "wrong text"
log promotion switch-off "Off, 2 days"; log promotion switch-off "Off, 3 days"; count_is 1

CASE="US1-AS3: another reason is a new comment, and so is the first one when it comes back"
log promotion soak "A failure"; count_is 2
log promotion switch-off "Off again"; count_is 3

CASE="topics don't hide each other"
log backup failed "No backup"; count_is 4
log promotion switch-off "Off"; count_is 4

CASE="the last comment counts, also on a later page"
jq '. + [range(150) | {user: {login: "someone"}, body: "talk"}]' "$TMP/comments" >"$TMP/c" && mv "$TMP/c" "$TMP/comments"
log promotion switch-off "Off"; count_is 154

CASE="a marker that someone else wrote doesn't count"
jq '. + [{user: {login: "someone"}, body: "<!-- ops-log:promotion:soak -->"}]' "$TMP/comments" >"$TMP/c" && mv "$TMP/c" "$TMP/comments"
log promotion soak "A failure"; count_is 156

CASE="without an ops log, or if GitHub is down, the run goes on with a warning"
log promotion other x NO_ISSUE=1; grep -q "::warning::" "$TMP/out" && ok || bad "no warning"
log promotion other x DOWN=1; grep -q "::warning::" "$TMP/out" && ok || bad "no warning"
count_is 156

echo "ops log tests: ${pass} passed, ${fail} failed"
[ "$fail" -eq 0 ]
