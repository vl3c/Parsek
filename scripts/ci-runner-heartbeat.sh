#!/bin/bash
# Publish the PC runners' heartbeat for scripts/ci_pick_runner.py.
#
# Runs about once a minute from a systemd timer in the WSL distro that hosts
# the self-hosted runners (scripts/ci-runner-heartbeat.service / .timer). It
# asks GitHub how many `parsek-pc` runners are online and, when at least one
# is, writes the repository variable PC_RUNNER_HEARTBEAT as
# "<unix time> <online> <busy>". It writes nothing otherwise: a heartbeat that
# stops ageing out is what sends CI to the cloud, so a PC that is off, asleep
# or lost its network needs no action.
#
# Runs as root. The token is a fine-grained one limited to the repository
# (Variables read/write, Administration read), kept in a root-only file
# (TOKEN_FILE, mode 600); without that file gh's own login is used. Keep the
# token narrow: the jobs the runners execute run as another user, but a user
# with sudo could still read root's files.
set -euo pipefail

REPO="${PARSEK_REPO:-vl3c/Parsek}"
LABEL="${PARSEK_RUNNER_LABEL:-parsek-pc}"
TOKEN_FILE="${PARSEK_HEARTBEAT_TOKEN_FILE:-/etc/parsek-ci-heartbeat/token}"

if [ -r "$TOKEN_FILE" ]; then
  GH_TOKEN="$(tr -d '\r\n' < "$TOKEN_FILE")"
  export GH_TOKEN
fi

counts="$(gh api "repos/$REPO/actions/runners?per_page=100" --jq "
  [.runners[] | select(any(.labels[]; .name == \"$LABEL\")) | select(.status == \"online\")]
  | \"\(length) \([.[] | select(.busy)] | length)\"")"
online="${counts%% *}"
busy="${counts##* }"

if [ "${online:-0}" -lt 1 ]; then
  echo "no $LABEL runner online; heartbeat not written"
  exit 0
fi

value="$(date +%s) $online $busy"
gh variable set PC_RUNNER_HEARTBEAT --repo "$REPO" --body "$value"
echo "PC_RUNNER_HEARTBEAT=$value"
