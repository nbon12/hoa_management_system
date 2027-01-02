#!/usr/bin/env bash
# Backs up a whole database as of one moment (spec 046 FR-016).
#
#   DATABASE="Host=…;Database=…;Username=…;Password=…" scripts/db-backup.sh OUT.dump
#
# Writes OUT.dump (pg_dump's custom format) and OUT.dump.fingerprint, which has the rows and a checksum of each
# table. Both come from one snapshot, so they agree while people write. db-restore.sh compares a restored copy
# with the fingerprint. Needs psql and pg_dump of the server's major version or newer.
# Prints no data, no names and no counts: these logs are public.
set -euo pipefail

out="${1:?usage: db-backup.sh OUT.dump}"
: "${DATABASE:?}"
# shellcheck source=scripts/db-lib.sh
. "$(dirname "$0")/db-lib.sh"
use_database "$DATABASE"
umask 077

# One session keeps the snapshot open while pg_dump and the fingerprint read from it.
coproc SESSION { psql -XqAt -v ON_ERROR_STOP=1 2>&1; }
# shellcheck disable=SC2153 # set by coproc
session_pid="$SESSION_PID"
exec 3<&"${SESSION[0]}" 4>&"${SESSION[1]}"
echo "SET idle_in_transaction_session_timeout = 0; BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY; SELECT pg_export_snapshot();" >&4
IFS= read -r -t 120 snapshot <&3 || { echo "::error::The database didn't answer." >&2; exit 1; }
[[ "$snapshot" =~ ^[0-9A-F-]+$ ]] || { echo "::error::The database refused the connection or the snapshot. Its message names the server, so it isn't shown." >&2; exit 1; }

# For the tests of a write during a backup, before and after the dump.
if [ -n "${DB_BACKUP_AFTER_SNAPSHOT:-}" ]; then bash -c "$DB_BACKUP_AFTER_SNAPSHOT"; fi

pg_dump --format=custom --no-owner --no-privileges --schema=public --snapshot="$snapshot" --file="$out" 2>"$out.errors" \
  || { echo "::error::The dump failed ($(wc -l <"$out.errors" | tr -d ' ') lines of errors, not shown here)." >&2; exit 1; }
rm -f "$out.errors"
if [ -n "${DB_BACKUP_AFTER_DUMP:-}" ]; then bash -c "$DB_BACKUP_AFTER_DUMP"; fi

printf '%s\n\\echo end-of-fingerprint\n' "$FINGERPRINT_SQL" >&4
: >"$out.fingerprint"
while IFS= read -r -t 600 line <&3; do
  [ "$line" = end-of-fingerprint ] && break
  printf '%s\n' "$line" >>"$out.fingerprint"
done
[ "${line:-}" = end-of-fingerprint ] || { echo "::error::The fingerprint is incomplete." >&2; exit 1; }
printf 'COMMIT;\n\\q\n' >&4
exec 4>&- 3<&-
wait "$session_pid" 2>/dev/null || true

grep -q '^table public\.__EFMigrationsHistory ' "$out.fingerprint" \
  || { echo "::error::This isn't the application's database: it has no migrations." >&2; exit 1; }
if grep -qv '^table ' "$out.fingerprint"; then echo "::error::The fingerprint has an error in it." >&2; exit 1; fi
echo "Backup complete."
