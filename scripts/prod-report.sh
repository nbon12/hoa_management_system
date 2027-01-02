#!/usr/bin/env bash
# Says on the ops log how a promotion ended (spec 046 FR-003). The last step of prod-promote.yml.
# Env: SHA, REPO, RUN_URL, GH_TOKEN, RESULT (the job's status so far), ROLLBACK (that step's outcome), ADMIN ("skipped"
# if nobody could be invited), AUDIT_FILE (what the gates wrote).
set -euo pipefail

: "${SHA:?}" "${REPO:?}" "${RUN_URL:?}" "${RESULT:?}"
short="${SHA:0:12}"
if [ "$RESULT" = success ]; then
  key="live-$short" text="**Production is on ${short}** ([commit](https://github.com/${REPO}/commit/${SHA}))."
  [ "${ADMIN:-}" != skipped ] || text+=" Nobody was invited as the first Company Administrator: that takes the secret \`PROD_FIRST_ADMIN_EMAIL\` and the variable \`PROD_SES_FROM_EMAIL\`."
elif [ "${ROLLBACK:-}" = failure ]; then
  key="stuck-$short" text="**Production needs attention.** ${short} went wrong after it got traffic, and the traffic couldn't be sent back to the version before it."
elif [ "${ROLLBACK:-}" = success ]; then
  key="rolled-back-$short" text="**${short} was rolled back.** It went wrong after it got traffic, so Production is on the version before it."
else
  key="failed-$short" text="**${short} isn't live in Production.** The promotion stopped."
fi
if [ "$RESULT" != success ] && [ -s "${AUDIT_FILE:-/dev/null}" ]; then text+=$'\n\n'"$(cat "$AUDIT_FILE")"; fi
printf '%s\n\n[Run](%s)\n' "$text" "$RUN_URL" | tee -a "${GITHUB_STEP_SUMMARY:-/dev/null}" \
  | "$(dirname "$0")/ops-log.sh" promotion "$key"
