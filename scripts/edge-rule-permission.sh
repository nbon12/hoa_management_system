#!/usr/bin/env bash
# Prints TF_VAR_enable_edge_auth_rule=true if CLOUDFLARE_API_TOKEN may manage the zone's request header
# rules, and =false if it may not (spec 014 FR-002). The infra workflows add the line to GITHUB_ENV.
#
# It asks with a read, so a token with "Transform Rules: Read" gets "true" and the apply then fails on the
# rule. That is meant to be seen: someone set the token up wrong. Everything else in the apply still happens.
#
# Any other answer fails: with "false" after an outage, an apply would try to delete a rule that is in use.
set -euo pipefail

: "${CLOUDFLARE_API_TOKEN:?}" "${CLOUDFLARE_ZONE_ID:?}"

url="https://api.cloudflare.com/client/v4/zones/${CLOUDFLARE_ZONE_ID}/rulesets/phases/http_request_late_transform/entrypoint"
# The token goes in through stdin, so that it isn't in the process list.
status="$(curl -sS --retry 3 --max-time 30 -o /dev/null -w '%{http_code}' -H @- "$url" \
  <<<"Authorization: Bearer ${CLOUDFLARE_API_TOKEN}")"

case "$status" in
  200 | 404) # 404: allowed to look, and there is no rule yet.
    echo "TF_VAR_enable_edge_auth_rule=true"
    ;;
  401 | 403)
    echo "::warning::The Cloudflare token can't manage Transform Rules, so the API can't tell clients apart before they sign in. Steps: specs/010-dev-env-iac-opentofu/CREDENTIALS-RUNBOOK.md" >&2
    echo "TF_VAR_enable_edge_auth_rule=false"
    ;;
  *)
    echo "::error::Cloudflare answered ${status} when asked about the edge rule." >&2
    exit 1
    ;;
esac
