#!/usr/bin/env bash
# Tests for scripts/prod-backup.sh (spec 046 US4-AS5): what it does in which order, with docker and gcloud as stubs.
# What the two database scripts do is tested for real in db-rehearsal.test.sh.
# Run: bash scripts/tests/prod-backup.test.sh
# shellcheck disable=SC2015 # `check && ok || bad` is the assertion idiom; ok cannot fail
set -uo pipefail

ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
TMP="$(mktemp -d)"
trap 'rm -rf "$TMP"' EXIT
pass=0 fail=0 CASE=""
ok() { pass=$((pass + 1)); }
bad() { fail=$((fail + 1)); echo "not ok - ${CASE}: $*"; sed 's/^/    | /' "$TMP/out" "$TMP/calls"; }

cat >"$TMP/docker" <<'STUB'
#!/usr/bin/env bash
echo "docker $*" >>"$STUB_DIR/calls"
case "$*" in
  *db-backup.sh*) echo "backup from $DATABASE" >>"$STUB_DIR/calls"; [ "${FAIL:-}" != backup ] ;;
  *db-restore.sh*) echo "restore into $DATABASE" >>"$STUB_DIR/calls"; [ "${FAIL:-}" != restore ] ;;
  cp*) echo data >"$3" ;;
esac
STUB
cat >"$TMP/gcloud" <<'STUB'
#!/usr/bin/env bash
echo "gcloud $*" >>"$STUB_DIR/calls"
case "$*" in
  *"secrets versions access"*) echo "Host=db.invalid;Password=s3cret" ;;
  *"storage cp"*) [ "${FAIL:-}" != upload ] ;;
  *"objects describe"*) if [ "${FAIL:-}" = cut ]; then echo 1; else echo 5; fi ;;
esac
STUB
chmod +x "$TMP/docker" "$TMP/gcloud"

run() {
  : >"$TMP/calls"
  env -i PATH="$TMP:$PATH" STUB_DIR="$TMP" PROD_GCP_PROJECT_ID=p1 "$@" bash "$ROOT/scripts/prod-backup.sh" >"$TMP/out" 2>&1
  rc=$?
}
line_of() { grep -nm1 -- "$1" "$TMP/calls" | cut -d: -f1; }

CASE="US4-AS5: backed up, restored and compared, and only then stored"
run REASON=daily
[ "$rc" = 0 ] && ok || bad "exit $rc"
[ "$(line_of '^backup from Host=db.invalid')" -lt "$(line_of '^restore into Host=127.0.0.1;Database=copy')" ] \
  && [ "$(line_of '^restore into')" -lt "$(line_of 'storage cp')" ] && ok || bad "wrong order"
grep -qE 'storage cp .*-daily\.dump .*-daily\.dump\.fingerprint gs://p1-db-backups/' "$TMP/calls" && ok || bad "not both files in the bucket"
grep -q '^docker rm -fv' "$TMP/calls" && ok || bad "the throwaway database stays"

CASE="Production's database is never the one that is restored into"
grep -q '^restore into .*db.invalid' "$TMP/calls" && bad "restored into Production" || ok

CASE="the password isn't in the output or the process list"
grep -q s3cret "$TMP/out" && bad "in the output" || ok
grep -qE '^(docker|gcloud) .*s3cret' "$TMP/calls" && bad "in the process list" || ok

CASE="a backup that fails or doesn't restore isn't stored, and the run fails"
for step in backup restore; do
  run FAIL=$step
  [ "$rc" != 0 ] && ok || bad "$step: exit 0"
  grep -q 'storage cp' "$TMP/calls" && bad "$step: stored" || ok
done

CASE="a backup that isn't stored, or not completely, fails the run"
for step in upload cut; do run FAIL=$step; [ "$rc" != 0 ] && ok || bad "$step: exit 0"; done

echo "production backup tests: ${pass} passed, ${fail} failed"
[ "$fail" -eq 0 ]
