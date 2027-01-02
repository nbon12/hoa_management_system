#!/usr/bin/env bash
# Tests for scripts/edge-rule-permission.sh (spec 014 FR-002). curl is a stub that answers $STATUS.
# Run: bash scripts/tests/edge-rule-permission.test.sh
set -uo pipefail

ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
TMP="$(mktemp -d)"
trap 'rm -rf "$TMP"' EXIT
fail=0

cat >"$TMP/curl" <<'STUB'
#!/usr/bin/env bash
printf '%s\n' "$*" >"$STUB_DIR/args"
cat >"$STUB_DIR/stdin"
[ "$STATUS" = down ] && exit 6
printf '%s' "$STATUS"
STUB
chmod +x "$TMP/curl"

# check STATUS EXPECTED_EXIT EXPECTED_STDOUT
check() {
  local out rc
  out="$(env -i PATH="$TMP:$PATH" STUB_DIR="$TMP" STATUS="$1" CLOUDFLARE_API_TOKEN=s3cret CLOUDFLARE_ZONE_ID=zone1 \
    bash "$ROOT/scripts/edge-rule-permission.sh" 2>"$TMP/err")"
  rc=$?
  if [ "$rc" != "$2" ] || [ "$out" != "$3" ]; then
    fail=1
    echo "not ok - $1: exit $rc, output '$out'; expected exit $2, output '$3'"
  fi
}

check 200 0 "TF_VAR_enable_edge_auth_rule=true"
check 404 0 "TF_VAR_enable_edge_auth_rule=true"
grep -qF "/zones/zone1/rulesets/phases/http_request_late_transform/entrypoint" "$TMP/args" || { fail=1; echo "not ok - wrong address"; }
grep -qxF "Authorization: Bearer s3cret" "$TMP/stdin" || { fail=1; echo "not ok - the token wasn't sent"; }
grep -qF "s3cret" "$TMP/args" && { fail=1; echo "not ok - the token is in the process list"; }
check 403 0 "TF_VAR_enable_edge_auth_rule=false"
grep -qF "::warning::" "$TMP/err" || { fail=1; echo "not ok - 403 gives no warning"; }
check 401 0 "TF_VAR_enable_edge_auth_rule=false"
check 503 1 ""
check down 6 ""

[ "$fail" = 0 ] && echo "ok - edge-rule-permission"
exit "$fail"
