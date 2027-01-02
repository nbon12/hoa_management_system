#!/usr/bin/env bash
# Sets one environment's edge rule: Cloudflare adds the edge secret to every request for that environment's API,
# replacing whatever the client sent under that name (spec 014 FR-002a, spec 046 FR-021).
#
# A zone has one ruleset for such rules, shared by every environment in the zone. So this finds the
# environment's own rule by its ref and changes that one rule, never the ruleset. Running it again changes
# nothing. To use it after an apply: tofu output -json edge_rule | scripts/edge-rule.sh
#
# Input (stdin): {"env": "dev", "host": "api.example.com", "header": "X-Edge-Auth", "secret": "..."}
# Env: CLOUDFLARE_API_TOKEN, CLOUDFLARE_ZONE_ID
#
# A token that may not manage the rules gives a warning and exit 0: the environment works without the rule, but
# signed-out callers share one rate limit. Any other unexpected answer is an error.
set -euo pipefail

: "${CLOUDFLARE_API_TOKEN:?}" "${CLOUDFLARE_ZONE_ID:?}"

input="$(cat)"
env_name="$(jq -re '.env | select(length > 0)' <<<"$input")" || { echo "::error::The edge rule needs an environment name." >&2; exit 2; }
host="$(jq -r '.host // ""' <<<"$input")"
if [ -z "$host" ]; then echo "The API of ${env_name} has no domain yet, so it needs no edge rule."; exit 0; fi
jq -e '(.header | length > 0) and (.secret | length > 0)' <<<"$input" >/dev/null \
  || { echo "::error::The edge rule needs a header and a secret." >&2; exit 2; }

zone="https://api.cloudflare.com/client/v4/zones/${CLOUDFLARE_ZONE_ID}/rulesets"
phase="${zone}/phases/http_request_late_transform/entrypoint"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT
# The token and the secret go through files that only this user can read, never through the process list.
chmod 700 "$tmp"
printf 'Authorization: Bearer %s\n' "$CLOUDFLARE_API_TOKEN" >"$tmp/auth"

# call METHOD URL [BODY_FILE]: the answer's status. Its body is in $tmp/answer.
call() {
  local args=(-sS --max-time 30 -o "$tmp/answer" -w '%{http_code}' -X "$1" -H @"$tmp/auth")
  [ "$1" = GET ] && args+=(--retry 3)
  [ -n "${3:-}" ] && args+=(-H 'Content-Type: application/json' --data-binary @"$3")
  curl "${args[@]}" "$2"
}
refused() {
  echo "::warning::The Cloudflare token can't manage Transform Rules, so the API can't tell clients apart before they sign in. Steps: specs/010-dev-env-iac-opentofu/CREDENTIALS-RUNBOOK.md" >&2
  exit 0
}
failed() { echo "::error::Cloudflare answered $1 when $2 the edge rule of ${env_name}." >&2; exit 1; }

ref="edge_auth_${env_name}"
jq --arg ref "$ref" '{
  ref: $ref,
  description: "Edge secret for \(.host)",
  expression: "(http.host eq \"\(.host)\")",
  action: "rewrite",
  enabled: true,
  action_parameters: {headers: {(.header): {operation: "set", value: .secret}}}
}' <<<"$input" >"$tmp/rule"

status="$(call GET "$phase")"
if [ "$status" = 404 ]; then
  # No ruleset in the zone yet. POST creates one only if there is none, unlike a PUT, which would erase the rule of
  # another environment that did the same a moment ago. So if it is refused, look again.
  jq --arg name "Edge rules" '{name: $name, kind: "zone", phase: "http_request_late_transform", rules: [.]}' "$tmp/rule" >"$tmp/body"
  created="$(call POST "$zone" "$tmp/body")"
  case "$created" in 200 | 201) echo "Added the edge rule for ${host}."; exit 0 ;; esac
  status="$(call GET "$phase")"
  if [ "$status" = 404 ]; then
    case "$created" in 401 | 403) refused ;; *) failed "$created" "adding" ;; esac
  fi
fi
case "$status" in
  200) ;;
  401 | 403) refused ;;
  *) failed "$status" "reading" ;;
esac

ruleset="$(jq -re '.result.id' "$tmp/answer")" || failed "without a ruleset id" "reading"
current="$(jq -c --arg ref "$ref" '[.result.rules[]? | select(.ref == $ref)][0] // empty' "$tmp/answer")"
if [ -z "$current" ]; then
  status="$(call POST "${zone}/${ruleset}/rules" "$tmp/rule")"
  done_what=Added
elif jq -e --slurpfile want "$tmp/rule" '. as $have | $want[0] | to_entries | all($have[.key] == .value)' <<<"$current" >/dev/null; then
  echo "The edge rule for ${host} is already right."
  exit 0
else
  status="$(call PATCH "${zone}/${ruleset}/rules/$(jq -r .id <<<"$current")" "$tmp/rule")"
  done_what=Updated
fi
# The token can read the rules, so a refusal here means that someone set it up wrong. That is meant to be seen.
case "$status" in 200 | 201) echo "${done_what} the edge rule for ${host}." ;; *) failed "$status" "changing" ;; esac
