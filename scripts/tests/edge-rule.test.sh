#!/usr/bin/env bash
# Tests for scripts/edge-rule.sh (spec 046 US5, spec 014 FR-002a). curl is a stub that keeps a zone's ruleset in a
# file and answers as Cloudflare does.
# Run: bash scripts/tests/edge-rule.test.sh
# shellcheck disable=SC2015 # `check && ok || bad` is the assertion idiom; ok cannot fail
set -uo pipefail

ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
TMP="$(mktemp -d)"
trap 'rm -rf "$TMP"' EXIT
pass=0 fail=0 CASE=""
ok() { pass=$((pass + 1)); }
bad() { fail=$((fail + 1)); echo "not ok - ${CASE}: $*"; sed 's/^/    | /' "$TMP/out"; }

cat >"$TMP/curl" <<'STUB'
#!/usr/bin/env bash
printf '%s\n' "$*" >>"$STUB_DIR/args"
method="" out="" body="" url="" auth=""
while [ $# -gt 0 ]; do
  case "$1" in
    -X) method="$2"; shift ;; -o) out="$2"; shift ;; --data-binary) body="${2#@}"; shift ;;
    -H) case "$2" in @*) auth="$(cat "${2#@}")" ;; esac; shift ;;
    -w | --max-time | --retry) shift ;; https://*) url="$1" ;;
  esac
  shift
done
[ "$auth" = "Authorization: Bearer t0ken" ] || { printf 400; exit 0; }
echo "$method ${url#*/v4}" >>"$STUB_DIR/calls"
zone=/zones/zone1/rulesets entry=phases/http_request_late_transform/entrypoint db="$STUB_DIR/ruleset"
[ "$method" = GET ] && [ -n "${READ_STATUS:-}" ] && { printf '%s' "$READ_STATUS"; exit 0; }
[ "$method" != GET ] && [ -n "${WRITE_STATUS:-}" ] && { printf '%s' "$WRITE_STATUS"; exit 0; }
edit() { jq --slurpfile b "$body" "$@" "$db" >"$db.new" && mv "$db.new" "$db"; printf 200; }
case "$method ${url#*/v4}" in
  "GET $zone/$entry") [ -f "$db" ] || { printf 404; exit 0; }; jq '{result: .}' "$db" >"$out"; printf 200 ;;
  # Another environment gets there first, between the read and the write.
  "POST $zone") [ -z "${RACE:-}" ] || cp "$STUB_DIR/others" "$db"
    if [ -f "$db" ]; then printf 400; else jq 'select(.kind == "zone" and .phase == "http_request_late_transform")
      | {id: "rs1", rules: [.rules[] + {id: "new"}]}' "$body" >"$db"; printf 200; fi ;;
  "POST $zone/rs1/rules") edit '.rules = (.rules // []) + [$b[0] + {id: "new"}]' ;;
  "PATCH $zone/rs1/rules/"*) edit --arg id "${url##*/}" '.rules |= map(if .id == $id then $b[0] + {id: $id} else . end)' ;;
  *) printf 405 ;;
esac
STUB
chmod +x "$TMP/curl"

# run ENV HOST SECRET [VAR=value ...]
run() {
  local input
  input="$(jq -n --arg e "$1" --arg h "$2" --arg s "$3" '{env: $e, host: $h, header: "X-Edge-Auth", secret: $s}')"
  shift 3
  : >"$TMP/calls"; : >"$TMP/args"
  env -i PATH="$TMP:$PATH" STUB_DIR="$TMP" CLOUDFLARE_API_TOKEN=t0ken CLOUDFLARE_ZONE_ID=zone1 "$@" \
    bash "$ROOT/scripts/edge-rule.sh" <<<"$input" >"$TMP/out" 2>&1
  echo $? >"$TMP/rc"
}
exit_is() { [ "$(cat "$TMP/rc")" = "$1" ] && ok || bad "exit $(cat "$TMP/rc"), expected $1"; }
says() { grep -qF -- "$1" "$TMP/out" && ok || bad "output lacks '$1'"; }
writes() { [ "$(grep -vc '^GET' "$TMP/calls")" = "$1" ] && ok || bad "expected $1 write(s): $(cat "$TMP/calls")"; }
# rule_is REF EXPRESSION SECRET
rule_is() {
  jq -e --arg r "$1" --arg e "$2" --arg s "$3" '[.rules[] | select(.ref == $r)] | length == 1 and .[0].expression == $e
    and .[0].action == "rewrite" and .[0].enabled and .[0].action_parameters == {headers: {"X-Edge-Auth": {operation: "set", value: $s}}}' \
    "$TMP/ruleset" >/dev/null && ok || bad "rule $1 isn't as expected: $(cat "$TMP/ruleset")"
}

CASE="US5-AS2: the first rule in a zone is for this environment's API and no other host"
run dev api-dev.example.com devsecret
exit_is 0; writes 1; rule_is edge_auth_dev '(http.host eq "api-dev.example.com")' devsecret
[ "$(jq '.rules | length' "$TMP/ruleset")" = 1 ] && ok || bad "more than one rule"

CASE="US5-AS1: adding Production's leaves Dev's as it is"
before="$(jq -c '.rules[] | select(.ref == "edge_auth_dev")' "$TMP/ruleset")"
run prod api.example.com prodsecret
exit_is 0; writes 1; rule_is edge_auth_prod '(http.host eq "api.example.com")' prodsecret
same_dev() { [ "$(jq -c '.rules[] | select(.ref == "edge_auth_dev")' "$TMP/ruleset")" = "$before" ] && ok || bad "Dev's rule changed"; }
same_dev

CASE="US5-AS1: changing Production's leaves Dev's as it is"
jq '.rules |= map(if .ref == "edge_auth_prod" then .id = "prod1" else . end)' "$TMP/ruleset" >"$TMP/r" && mv "$TMP/r" "$TMP/ruleset"
run prod api.example.com rotated
exit_is 0; writes 1; rule_is edge_auth_prod '(http.host eq "api.example.com")' rotated; same_dev
grep -q 'PATCH .*/rules/prod1$' "$TMP/calls" && ok || bad "didn't change the rule in place"

CASE="US5-AS1: a rule that is already right isn't written"
run prod api.example.com rotated
exit_is 0; writes 0; says "already right"; same_dev

CASE="a ruleset without rules gets one"
echo '{"id": "rs1"}' >"$TMP/ruleset"
run dev api-dev.example.com devsecret
exit_is 0; rule_is edge_auth_dev '(http.host eq "api-dev.example.com")' devsecret

CASE="US5-AS1: two environments that add the zone's first rule at the same time both keep theirs"
jq -n '{id: "rs1", rules: [{id: "p1", ref: "edge_auth_prod", expression: "(http.host eq \"api.example.com\")"}]}' >"$TMP/others"
rm "$TMP/ruleset"
run dev api-dev.example.com devsecret RACE=1
exit_is 0; rule_is edge_auth_dev '(http.host eq "api-dev.example.com")' devsecret
jq -e '.rules[] | select(.ref == "edge_auth_prod" and .id == "p1")' "$TMP/ruleset" >/dev/null && ok || bad "the other rule is gone"

CASE="a zone without rules and a token that can't add one"
rm "$TMP/ruleset"
run dev api-dev.example.com s WRITE_STATUS=403; exit_is 0; says "::warning::"
run dev api-dev.example.com s WRITE_STATUS=500; exit_is 1
run dev api-dev.example.com devsecret

CASE="US5-AS3: a token that may not manage the rules is a warning"
for status in 401 403; do run dev api-dev.example.com s READ_STATUS=$status; exit_is 0; writes 0; says "::warning::"; done

CASE="an outage, or a token that can only read, is an error"
run dev api-dev.example.com s READ_STATUS=503; exit_is 1; writes 0
run dev api-dev.example.com s WRITE_STATUS=403; exit_is 1; says "::error::Cloudflare answered 403"

CASE="an environment without a domain needs no rule"
run prod "" s; exit_is 0; [ -s "$TMP/calls" ] && bad "called Cloudflare" || ok

CASE="an incomplete input is refused"
run prod api.example.com ""; exit_is 2

CASE="neither the token nor the secret is in the process list or the output"
run prod api.example.com t0psecret
grep -qE 't0ken|t0psecret' "$TMP/args" "$TMP/out" && bad "leaked" || ok

echo "edge rule tests: ${pass} passed, ${fail} failed"
[ "$fail" -eq 0 ]
