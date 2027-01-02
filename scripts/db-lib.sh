# shellcheck shell=bash
# Shared by db-backup.sh and db-restore.sh (spec 046 US4). Source it.

# use_database CONNECTION: points psql, pg_dump and pg_restore at a database, given the .NET keyword string that
# the API uses. The password goes through the environment, never the process list. A pooled Neon host becomes the
# direct one, because a pooler in transaction mode can't keep a snapshot open.
use_database() {
  local pair key value
  unset PGHOST PGPORT PGDATABASE PGUSER PGPASSWORD PGSSLMODE PGCHANNELBINDING
  while IFS= read -r -d ';' pair || [ -n "$pair" ]; do
    key="$(tr '[:upper:]' '[:lower:]' <<<"${pair%%=*}" | tr -d ' ')"
    value="${pair#*=}"
    case "$key" in
      host) PGHOST="${value/-pooler./.}" ;;
      port) PGPORT="$value" ;;
      database) PGDATABASE="$value" ;;
      username) PGUSER="$value" ;;
      password) PGPASSWORD="$value" ;;
      sslmode) PGSSLMODE="$(tr '[:upper:]' '[:lower:]' <<<"$value")" ;;
      channelbinding) PGCHANNELBINDING="$(tr '[:upper:]' '[:lower:]' <<<"$value")" ;;
    esac
  done < <(printf '%s' "$1")
  : "${PGHOST:?the connection has no Host}" "${PGDATABASE:?the connection has no Database}" "${PGUSER:?the connection has no Username}"
  export PGHOST PGPORT="${PGPORT:-5432}" PGDATABASE PGUSER PGPASSWORD="${PGPASSWORD:-}" PGCONNECT_TIMEOUT=60
  [ -z "${PGSSLMODE:-}" ] || export PGSSLMODE
  [ -z "${PGCHANNELBINDING:-}" ] || export PGCHANNELBINDING
  # A row's text depends on these, and the fingerprint is made from that text.
  export PGOPTIONS='-c timezone=UTC -c datestyle=ISO -c intervalstyle=postgres -c extra_float_digits=1 -c bytea_output=hex'
}

# SQL that prints one line per table (rows and a checksum of their content) and one per sequence. \gexec runs each
# statement that the query before it wrote.
# shellcheck disable=SC2034 # used by the scripts that source this
FINGERPRINT_SQL="$(cat <<'SQL'
SELECT format(
  'SELECT %L || count(*) || '' '' || coalesce(md5(string_agg(md5(t::text), '''' ORDER BY md5(t::text) COLLATE "C")), ''-'') FROM %I.%I t;',
  'table ' || n.nspname || '.' || c.relname || ' ', n.nspname, c.relname)
FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
WHERE c.relkind = 'r' AND n.nspname = 'public' ORDER BY c.relname COLLATE "C"
\gexec
SELECT format('SELECT %L || last_value || '' '' || is_called FROM %I.%I;',
  'sequence ' || n.nspname || '.' || c.relname || ' ', n.nspname, c.relname)
FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
WHERE c.relkind = 'S' AND n.nspname = 'public' ORDER BY c.relname COLLATE "C"
\gexec
SQL
)"
