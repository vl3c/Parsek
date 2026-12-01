#!/bin/bash
# Job-started hook of the PC's self-hosted runners (label `parsek-pc`): refuse
# any job that is not from a branch of vl3c/Parsek itself. A fork's
# pull_request run executes the fork's own workflow file, which can name the
# PC's label directly, so this hook (not the workflow) is the boundary.
#
# Installed root-owned as /usr/local/lib/parsek-ci/guard-fork-jobs.sh and named
# by ACTIONS_RUNNER_HOOK_JOB_STARTED in the runner units' drop-in
# (scripts/ci-runner-hardening.conf), so job code cannot edit either.
set -u
repo="${GITHUB_REPOSITORY:-}"
if [ "$repo" != "vl3c/Parsek" ]; then echo "parsek-pc guard: refusing job for repository '$repo'"; exit 1; fi
case "${GITHUB_EVENT_NAME:-}" in
  pull_request|pull_request_target|pull_request_review|pull_request_review_comment)
    head=$(jq -r '.pull_request.head.repo.full_name // ""' "$GITHUB_EVENT_PATH")
    if [ "$head" != "vl3c/Parsek" ]; then echo "parsek-pc guard: refusing pull request from '$head'"; exit 1; fi ;;
  push|workflow_dispatch|merge_group) ;;
  *) echo "parsek-pc guard: refusing event '${GITHUB_EVENT_NAME:-}'"; exit 1 ;;
esac
echo "parsek-pc guard: ok (${GITHUB_EVENT_NAME} from ${repo})"
