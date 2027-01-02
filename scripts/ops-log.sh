#!/usr/bin/env bash
# Comments on the ops log, the newest open issue labelled ops-log (spec 046 FR-003).
#
#   REPO=owner/name GH_TOKEN=… scripts/ops-log.sh TOPIC KEY <<<"text"
#
# KEY says what happened, in a few words without numbers that change each day. If the last comment on TOPIC by the
# workflows has the same KEY, nothing is added, so a daily run that stops for the same reason says so once.
# A comment that can't be made is a warning: the run itself already has the result.
set -euo pipefail

topic="${1:?usage: ops-log.sh TOPIC KEY}" key="${2:?usage: ops-log.sh TOPIC KEY}"
: "${REPO:?}"
body="$(cat)"
marker="<!-- ops-log:${topic}:${key} -->"

warn() { echo "::warning::$1"; exit 0; }
issue="$(gh api "repos/${REPO}/issues?labels=ops-log&state=open&per_page=1" --jq '.[0].number // empty')" || warn "Couldn't look for the ops log."
[ -n "$issue" ] || warn "There is no open issue labelled ops-log."

# Only the workflows' own comments count: anyone could write a marker.
last="" page=1
while :; do
  batch="$(gh api "repos/${REPO}/issues/${issue}/comments?per_page=100&page=${page}")" || warn "Couldn't read the ops log."
  found="$(jq -r --arg t "<!-- ops-log:${topic}:" '[.[] | select(.user.login == "github-actions[bot]") | .body
    | split("\n")[] | select(startswith($t))] | last // empty' <<<"$batch")"
  [ -z "$found" ] || last="$found"
  [ "$(jq length <<<"$batch")" = 100 ] || break
  page=$((page + 1))
done
if [ "$last" = "$marker" ]; then echo "The ops log already says so."; exit 0; fi

gh api "repos/${REPO}/issues/${issue}/comments" -f body="${marker}
${body}" --jq .html_url || warn "Couldn't comment on ops log issue #${issue}."
