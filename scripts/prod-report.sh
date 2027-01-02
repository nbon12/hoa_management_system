#!/usr/bin/env bash
# Says on the ops log how a promotion ended (spec 046 FR-003). The last job of prod-promote.yml.
# Env: REPO, RUN_URL, GH_TOKEN, and from the jobs before it: GATE, PROMOTE and FINISH (their results), REPORTED ("true" if the
# gate already said why there is no promotion), SHA, STATE (see prod-deploy.sh status), REFUSAL (why the plan was
# refused), ROLLBACK (that step's outcome), MARKED
# ("false" if the commit that was rolled back couldn't be marked) and ADMIN ("skipped" if nobody could be invited).
set -euo pipefail

: "${REPO:?}" "${RUN_URL:?}" "${GATE:?}"
short="${SHA:0:12}"
if [ "${REPORTED:-}" = true ]; then echo "The gate already reported."; exit 0; fi
if [ "$GATE" != success ]; then
  key="gate-broken" text="**The Production promotion is broken.** The job that decides whether to promote didn't finish, so nothing was changed."
elif [ "${PROMOTE:-}" = success ]; then
  case "${STATE:-}" in
    live | older | rejected) echo "Nothing new to promote."; exit 0 ;;
  esac
  if [ "${FINISH:-}" != success ]; then
    key="unfinished-$short" text="**The promotion of ${short} isn't finished.** The API is on it, but the web app or the first administrator isn't done. The next promotion does it again."
  else
    key="live-$short" text="**Production is on ${short}** ([commit](https://github.com/${REPO}/commit/${SHA}))."
    [ "${ADMIN:-}" != skipped ] || text+=" Nobody was invited as the first Company Administrator: that takes the secret \`PROD_FIRST_ADMIN_EMAIL\` and the variable \`PROD_SES_FROM_EMAIL\`."
  fi
elif [ "${ROLLBACK:-}" = success ]; then
  key="rolled-back-$short" text="**${short} was rolled back.** It went wrong after it got traffic, so Production is on the version before it."
  [ "${MARKED:-}" != false ] || text+=" It couldn't be marked as rejected, so the next promotion tries it again, unless a newer commit is ready or \`PROD_OPS_AUTOMATED\` is turned off."
elif [ -n "${ROLLBACK:-}" ] && [ "$ROLLBACK" != skipped ]; then
  key="stuck-$short" text="**Production needs attention.** ${short} went wrong after it got traffic, and the traffic couldn't be sent back to the version before it."
else
  key="failed-$short" text="**${short} isn't live in Production.** The promotion stopped. ${REFUSAL:-}"
fi
printf '%s\n\n[Run](%s)\n' "$text" "$RUN_URL" | tee -a "${GITHUB_STEP_SUMMARY:-/dev/null}" \
  | "$(dirname "$0")/ops-log.sh" promotion "$key"
