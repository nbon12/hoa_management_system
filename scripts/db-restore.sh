#!/usr/bin/env bash
# Restores a backup of db-backup.sh into an empty database, and compares every table with what was recorded when
# the backup was taken (spec 046 FR-016, FR-019).
#
#   DATABASE="Host=…;Database=…;Username=…;Password=…" scripts/db-restore.sh IN.dump
#
# Refuses a database that has any table, so it can't overwrite anything. After a failure that database may hold
# part of the backup: drop it, and restore into a new one. Exit 2: refused before anything was written.
# Prints no data, no names and no counts: these logs are public.
set -euo pipefail

in="${1:?usage: db-restore.sh IN.dump}"
: "${DATABASE:?}"
# shellcheck source=scripts/db-lib.sh
. "$(dirname "$0")/db-lib.sh"
use_database "$DATABASE"

[ -s "$in" ] && [ -s "$in.fingerprint" ] || { echo "::error::The backup needs its dump and its fingerprint." >&2; exit 2; }
tables="$(psql -XqAt -v ON_ERROR_STOP=1 -c "SELECT count(*) FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
  WHERE c.relkind IN ('r', 'p', 'v', 'm', 'S', 'f') AND n.nspname NOT IN ('pg_catalog', 'information_schema', 'pg_toast')")"
[ "$tables" = 0 ] || { echo "::error::The database isn't empty, so nothing was restored." >&2; exit 2; }

# An empty database already has the schema "public", which the dump would create again.
list="$(mktemp)"
errors="$(mktemp)"
restored="$(mktemp)"
trap 'rm -f "$list" "$errors" "$restored"' EXIT
pg_restore --list "$in" 2>"$errors" | grep -v ' SCHEMA - public ' >"$list" \
  || { echo "::error::The backup can't be read." >&2; exit 2; }
# pg_restore's messages can quote a row, so only their number is shown.
pg_restore --no-owner --no-privileges --exit-on-error --use-list="$list" --dbname="$PGDATABASE" "$in" 2>"$errors" \
  || { echo "::error::The restore failed ($(wc -l <"$errors" | tr -d ' ') lines of errors, not shown here)." >&2; exit 1; }

psql -XqAt -v ON_ERROR_STOP=1 <<<"$FINGERPRINT_SQL" >"$restored"
if ! cmp -s "$in.fingerprint" "$restored"; then
  echo "::error::The restored database isn't what was backed up: $(diff "$in.fingerprint" "$restored" | grep -c '^[<>]') differences." >&2
  exit 1
fi

# A sequence that is behind its column would hand out a number that is taken. Ahead is normal: the number may belong
# to a row that was added while the backup ran.
behind="$(psql -XqAt -v ON_ERROR_STOP=1 <<'SQL'
SELECT format('SELECT 1 FROM %I.%I s WHERE s.last_value < (SELECT max(%I) FROM %I.%I);', sn.nspname, s.relname, a.attname, tn.nspname, t.relname)
FROM pg_class s
JOIN pg_namespace sn ON sn.oid = s.relnamespace
JOIN pg_depend d ON d.classid = 'pg_class'::regclass AND d.objid = s.oid AND d.deptype IN ('a', 'i') AND d.refobjsubid > 0
JOIN pg_class t ON t.oid = d.refobjid
JOIN pg_namespace tn ON tn.oid = t.relnamespace
JOIN pg_attribute a ON a.attrelid = t.oid AND a.attnum = d.refobjsubid
WHERE s.relkind = 'S' AND sn.nspname = 'public'
\gexec
SQL
)"
[ -z "$behind" ] || { echo "::error::A sequence in the restored database is behind its table." >&2; exit 1; }
echo "Restore complete: every table matches the backup."
