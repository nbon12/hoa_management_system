#!/usr/bin/env bash
# Backs up Production's database, proves that the backup can be restored, and only then stores it (spec 046 US4).
#
# Env: PROD_GCP_PROJECT_ID, and a signed-in gcloud. Optional: REASON, a word for the file's name (default "daily").
# The PostgreSQL tools and the throwaway database both run in one container, which is gone afterwards.
# Prints no data, no names and no counts: these logs are public.
set -euo pipefail

: "${PROD_GCP_PROJECT_ID:?}"
here="$(cd "$(dirname "$0")" && pwd)"
# The same image as docker-compose.yaml, so the tools and the server are PostgreSQL 17, like Production.
image="postgres:17@sha256:00bac32e99d4924150fa2a55aa5ae7ef0cea493b04f9484af55219ca20152a57"
name="$(date -u +%Y-%m-%dT%H%M%SZ)-${REASON:-daily}.dump"
bucket="gs://${PROD_GCP_PROJECT_ID}-db-backups"
box="prod-backup-$$"
tmp="$(mktemp -d)"
trap 'docker rm -fv "$box" >/dev/null 2>&1 || true; rm -rf "$tmp"' EXIT

DATABASE="$(gcloud secrets versions access latest --secret=prod-db-connection --project="$PROD_GCP_PROJECT_ID")"
[ -n "$DATABASE" ] || { echo "::error::Production has no database connection." >&2; exit 1; }
export DATABASE

# No port is published, so only this container can reach the copy. --init: without it PostgreSQL is process 1, takes
# over what a failed script leaves behind, and restarts.
docker run -d --init --name "$box" -e POSTGRES_HOST_AUTH_METHOD=trust -v "$here:/scripts:ro" "$image" >/dev/null
for i in $(seq 1 60); do
  # Over TCP: while the image prepares the database, it only answers on the socket.
  docker exec "$box" pg_isready -q -h 127.0.0.1 -U postgres && break
  [ "$i" -lt 60 ] || { echo "::error::The throwaway database didn't start." >&2; exit 1; }
  sleep 1
done

docker exec -e DATABASE "$box" bash /scripts/db-backup.sh "/tmp/$name"
docker exec "$box" createdb -h 127.0.0.1 -U postgres copy
DATABASE="Host=127.0.0.1;Database=copy;Username=postgres" docker exec -e DATABASE "$box" bash /scripts/db-restore.sh "/tmp/$name"

for file in "$name" "$name.fingerprint"; do docker cp "$box:/tmp/$file" "$tmp/$file" >/dev/null; done
gcloud storage cp --no-clobber "$tmp/$name" "$tmp/$name.fingerprint" "$bucket/" --quiet
# The bucket has the last word on whether both are there.
for file in "$name" "$name.fingerprint"; do
  stored="$(gcloud storage objects describe "$bucket/$file" --format='value(size)')"
  [ "$stored" = "$(wc -c <"$tmp/$file" | tr -d ' ')" ] || { echo "::error::${file} isn't stored completely." >&2; exit 1; }
done
echo "Stored ${name}, which was restored and compared first."
