#!/usr/bin/env bash
# Checks that an API is Production's before it gets traffic (spec 046 FR-009): it needs a sign-in, and it has no API
# documentation and no test tools. It only reads, and it creates nothing.
#
#   scripts/prod-smoke.sh https://candidate---nekohoa-api-prod-….run.app
set -euo pipefail

url="${1:?usage: prod-smoke.sh URL}"
failed=0
# expect STATUS METHOD PATH WHAT
expect() {
  local status
  status="$(curl -sS --retry 3 --max-time 30 -o /dev/null -w '%{http_code}' -X "$2" "${url%/}$3")" || status="no answer"
  if [ "$status" = "$1" ]; then echo "ok: $4"; else echo "::error::$4: expected $1 and got ${status} from $2 $3"; failed=1; fi
}
expect 200 GET /health "It is healthy"
expect 401 GET /api/v1/auth/me "It asks for a sign-in"
expect 404 GET /swagger/v1/swagger.json "It has no API documentation"
expect 404 GET /api/v1/e2e/auth-codes "It doesn't hand out emailed codes"
expect 404 DELETE /api/v1/e2e/cleanup "It has no test clean-up"
exit "$failed"
