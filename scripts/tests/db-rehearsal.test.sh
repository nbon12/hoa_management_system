#!/usr/bin/env bash
# The restore rehearsal (spec 046 US4): the application fills a database, scripts/db-backup.sh backs it up,
# scripts/db-restore.sh restores it into an empty one, and the API starts as Production on the result.
# Needs Docker, and the API built into API_DIR (default: HOAManagementCompany/bin/Release/net9.0).
# Run: dotnet build -c Release && bash scripts/tests/db-rehearsal.test.sh
# shellcheck disable=SC2015 # `check && ok || bad` is the assertion idiom; ok cannot fail
set -uo pipefail

ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
API_DIR="${API_DIR:-$ROOT/HOAManagementCompany/bin/Release/net9.0}"
TMP="$(mktemp -d)"
BOX="rehearsal-$$" FILES="rehearsal-files-$$" API_PID=""
# shellcheck disable=SC2329 # called by the trap
cleanup() { [ -z "$API_PID" ] || kill "$API_PID" 2>/dev/null; docker rm -fv "$BOX" "$FILES" >/dev/null 2>&1; rm -rf "$TMP"; }
trap cleanup EXIT
pass=0 fail=0 CASE=""
ok() { pass=$((pass + 1)); }
bad() { fail=$((fail + 1)); echo "not ok - ${CASE}: $*"; tail -20 "$TMP/out" | sed 's/^/    | /'; }
die() { CASE="set-up"; bad "$*"; exit 1; }

[ -f "$API_DIR/HOAManagementCompany.dll" ] || { echo "Build the API first: dotnet build -c Release"; exit 1; }
image="$(grep -o 'postgres:17@sha256:[0-9a-f]*' "$ROOT/docker-compose.yaml")"
storage="$(grep -o 'pgsty/minio:[^ ]*' "$ROOT/docker-compose.yaml")"
: >"$TMP/out"
# --init: without it PostgreSQL is process 1, takes over what a failed script leaves behind, and restarts.
docker run -d --init --name "$BOX" -p 127.0.0.1::5432 -e POSTGRES_HOST_AUTH_METHOD=trust -v "$ROOT/scripts:/scripts:ro" "$image" >/dev/null || die "no PostgreSQL"
docker run -d --name "$FILES" -p 127.0.0.1::9000 -e MINIO_ROOT_USER=minioadmin -e MINIO_ROOT_PASSWORD=minioadmin "$storage" server /data >/dev/null || die "no MinIO"
port="$(docker port "$BOX" 5432 | head -1 | cut -d: -f2)"
files="$(docker port "$FILES" 9000 | head -1 | cut -d: -f2)"
for _ in $(seq 1 60); do docker exec "$BOX" pg_isready -q -h 127.0.0.1 -U postgres && break; sleep 1; done

sql() { docker exec "$BOX" psql -XqAt -v ON_ERROR_STOP=1 -h 127.0.0.1 -U postgres -d "$1" -c "$2"; }
# tool DATABASE SCRIPT FILE [VAR=value]: runs a script with PostgreSQL 17's tools. Sets $rc.
tool() {
  local args=(-e "DATABASE=Host=127.0.0.1;Database=$1;Username=postgres")
  [ -z "${4:-}" ] || args+=(-e "$4")
  docker exec "${args[@]}" "$BOX" bash "/scripts/$2" "$3" >"$TMP/out" 2>&1
  rc=$?
}
new_database() { sql postgres "CREATE DATABASE $1" >/dev/null || die "no database $1"; }
# api ENVIRONMENT DATABASE [ARGUMENT ...]
api() {
  local environment="$1" database="$2"; shift 2
  # Started from its own folder, so that it reads that build's settings files.
  (cd "$API_DIR" && exec env ASPNETCORE_ENVIRONMENT="$environment" ASPNETCORE_URLS="http://127.0.0.1:0" \
    ConnectionStrings__DefaultConnection="Host=127.0.0.1;Port=$port;Database=$database;Username=postgres" \
    Jwt__Secret="rehearsal-only-key-that-is-long-enough" Jobs__SchedulerSharedSecret=rehearsal \
    Storage__ServiceUrl="http://127.0.0.1:$files" Storage__AccessKey=minioadmin Storage__SecretKey=minioadmin Storage__ForcePathStyle=true \
    Stripe__SecretKey=sk_test_placeholder Stripe__PublishableKey=pk_test_placeholder Stripe__WebhookSigningSecret=whsec_placeholder \
    dotnet HOAManagementCompany.dll "$@")
}

new_database source
api Development source --seed >"$TMP/out" 2>&1 || die "the application couldn't fill the database"
for table in Communities Properties AspNetUsers LedgerEntries; do
  [ "$(sql source "SELECT count(*) > 0 FROM \"$table\"")" = t ] || die "no rows in $table"
done

CASE="US4-AS1: every table of the restored copy matches the backup"
tool source db-backup.sh /tmp/one.dump; [ "$rc" = 0 ] && ok || bad "the backup failed"
new_database copy
tool copy db-restore.sh /tmp/one.dump; [ "$rc" = 0 ] && ok || bad "the restore failed"
grep -q "every table matches" "$TMP/out" && ok || bad "nothing was compared"
# A comparison of its own, so that the scripts aren't their own judge.
dump() { docker exec "$BOX" pg_dump -h 127.0.0.1 -U postgres --no-owner --schema=public --restrict-key=rehearsal "$2" "$1" 2>"$TMP/dump-warnings" | sort; }
# PostgreSQL prints the same index condition with its casts in other places after a restore.
plain() { sed -E 's/::(text|character varying)//g; s/[()]|\[\]//g'; }
dump source --data-only >"$TMP/source.sql"; dump copy --data-only >"$TMP/copy.sql"
[ "$(wc -l <"$TMP/source.sql")" -gt 300 ] && cmp -s "$TMP/source.sql" "$TMP/copy.sql" && ok || bad "the rows differ ($(wc -l <"$TMP/source.sql") lines, $(diff "$TMP/source.sql" "$TMP/copy.sql" | grep -c "^[<>]") differ)"
dump source --schema-only | plain >"$TMP/source.sql"; dump copy --schema-only | plain >"$TMP/copy.sql"
grep -q 'CREATE TABLE' "$TMP/source.sql" && cmp -s "$TMP/source.sql" "$TMP/copy.sql" && ok || bad "the tables, indexes or rules differ"

CASE="FR-020: the logs show no data and no counts"
grep -qE 'Communities|[0-9]' "$TMP/out" && bad "the output has a table's name or a number" || ok

CASE="US4-AS1: the API starts as Production on the restored copy, and its people can sign in"
# start ENVIRONMENT DATABASE: starts the API in the background and sets $url.
start() {
  [ -z "$API_PID" ] || { kill "$API_PID"; wait "$API_PID" 2>/dev/null; }
  api "$1" "$2" >"$TMP/api.log" 2>&1 &
  API_PID=$!
  url=""
  for _ in $(seq 1 60); do
    url="$(grep -om1 'http://127.0.0.1:[0-9]*' "$TMP/api.log")" && curl -sf -o /dev/null "$url/health" && break
    kill -0 "$API_PID" 2>/dev/null || break
    sleep 1
  done
  cp "$TMP/api.log" "$TMP/out"
}
start Production copy
[ "$(curl -s -o /dev/null -w '%{http_code}' "$url/health")" = 200 ] && ok || bad "the API isn't healthy"
status="$(curl -s -o /dev/null -w '%{http_code}' -H 'Content-Type: application/json' \
  -d '{"email":"resident@nekohoa.dev","password":"Password1!"}' "$url/api/v1/auth/login")"
[ "$status" = 200 ] && ok || bad "sign-in answered $status"

CASE="US2-AS7: the promotion's check accepts Production and refuses a development environment"
bash "$ROOT/scripts/prod-smoke.sh" "$url" >"$TMP/out" 2>&1 && ok || bad "refused Production"
start Development source
bash "$ROOT/scripts/prod-smoke.sh" "$url" >"$TMP/out" 2>&1 && bad "accepted Development" || ok
[ "$(grep -c '^ok: ' "$TMP/out")" = 2 ] && [ "$(grep -c '::error::' "$TMP/out")" = 3 ] && ok || bad "not for the documentation and the two test tools"

CASE="US4-AS2: a write during the backup isn't in it, and doesn't spoil the comparison"
count="$(sql source 'SELECT count(*) FROM "ManagementCompanies"')"
tool source db-backup.sh /tmp/two.dump \
  DB_BACKUP_AFTER_SNAPSHOT="psql -Xq -v ON_ERROR_STOP=1 -c \"UPDATE \\\"ManagementCompanies\\\" SET \\\"Name\\\" = 'Written during the backup'\""
[ "$rc" = 0 ] && ok || bad "the backup failed"
[ "$(sql source "SELECT count(*) FROM \"ManagementCompanies\" WHERE \"Name\" = 'Written during the backup'")" = "$count" ] && ok || bad "the write didn't happen"
new_database during
tool during db-restore.sh /tmp/two.dump; [ "$rc" = 0 ] && ok || bad "the restore failed"
[ "$(sql during "SELECT count(*) FROM \"ManagementCompanies\" WHERE \"Name\" = 'Written during the backup'")" = 0 ] && ok || bad "the backup has the later write"

CASE="US4-AS2: a document uploaded between the dump and the record doesn't spoil the backup"
# The upload takes a number from this sequence, which isn't part of any snapshot.
sequence="$(sql source "SELECT pg_get_serial_sequence('\"HoaDocuments\"', 'ReferenceNumber')")"
number="$(sql source "SELECT last_value FROM $sequence")"
tool source db-backup.sh /tmp/three.dump \
  DB_BACKUP_AFTER_DUMP="psql -Xq -v ON_ERROR_STOP=1 <<<'SELECT nextval(pg_get_serial_sequence(\$\$\"HoaDocuments\"\$\$, \$\$ReferenceNumber\$\$));' >/dev/null"
[ "$rc" = 0 ] && ok || bad "the backup failed"
[ "$(sql source "SELECT last_value FROM $sequence")" -gt "$number" ] && ok || bad "the sequence didn't move"
new_database uploaded
tool uploaded db-restore.sh /tmp/three.dump; [ "$rc" = 0 ] && ok || bad "the restore failed"

CASE="US4-AS3: a sequence that would hand out a number twice fails the restore"
sql uploaded "SELECT setval('$sequence', 1)" >/dev/null
tool uploaded db-backup.sh /tmp/behind.dump
new_database behind
tool behind db-restore.sh /tmp/behind.dump; [ "$rc" = 1 ] && grep -q "is behind its table" "$TMP/out" && ok || bad "exit $rc"

CASE="US4-AS3: a backup that is cut short fails"
docker exec "$BOX" sh -c 'head -c $(($(wc -c </tmp/one.dump) * 9 / 10)) /tmp/one.dump >/tmp/cut.dump; cp /tmp/one.dump.fingerprint /tmp/cut.dump.fingerprint'
new_database cut
tool cut db-restore.sh /tmp/cut.dump; [ "$rc" = 1 ] && grep -q "::error::" "$TMP/out" && ok || bad "exit $rc"

CASE="US4-AS3: a backup that differs from what was recorded fails"
docker exec "$BOX" sh -c 'cp /tmp/two.dump /tmp/other.dump; cp /tmp/one.dump.fingerprint /tmp/other.dump.fingerprint; sed -i "s/^\(table public.Communities [0-9]*\) .*/\1 00000000000000000000000000000000/" /tmp/other.dump.fingerprint'
new_database other
tool other db-restore.sh /tmp/other.dump; [ "$rc" = 1 ] && grep -q "isn't what was backed up" "$TMP/out" && ok || bad "exit $rc"

CASE="US4-AS3: a backup without its fingerprint is refused"
docker exec "$BOX" cp /tmp/one.dump /tmp/alone.dump
new_database alone
tool alone db-restore.sh /tmp/alone.dump; [ "$rc" = 2 ] && ok || bad "exit $rc"

CASE="US4-AS4: a database that holds data is refused and stays as it is"
dump source --data-only >"$TMP/before.sql"
tool source db-restore.sh /tmp/one.dump; [ "$rc" = 2 ] && grep -q "isn't empty" "$TMP/out" && ok || bad "exit $rc"
dump source --data-only | cmp -s "$TMP/before.sql" - && ok || bad "the database changed"

CASE="FR-020: a refused connection doesn't put the server's name in the log"
docker exec -e "DATABASE=Host=127.0.0.1;Database=secretname;Username=secretrole" "$BOX" bash /scripts/db-backup.sh /tmp/none.dump >"$TMP/out" 2>&1
[ $? = 1 ] && grep -q '::error::' "$TMP/out" && ok || bad "no error"
grep -qE '127\.0\.0\.1|secretname|secretrole' "$TMP/out" && bad "the log names it" || ok

CASE="a database that isn't the application's isn't accepted as a backup"
new_database blank
tool blank db-backup.sh /tmp/blank.dump; [ "$rc" = 1 ] && ok || bad "exit $rc"

echo "restore rehearsal: ${pass} passed, ${fail} failed"
[ "$fail" -eq 0 ]
