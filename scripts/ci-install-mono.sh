#!/bin/bash
# Install mono-devel (mono, the net472 targeting pack, ikdasm) on a CI runner
# for the C# jobs of .github/workflows/tests.yml. A runner that already has
# mono and ikdasm (the self-hosted PC runner) returns at once.
#
# apt calls are bounded and retried: a stalled mirror fetch otherwise hangs
# silently until the job timeout (it killed the first two runs at 20 min with
# zero output).
# Same shell options as the inline `run:` step this replaced (bash -e).
set -e

# ikdasm (mono-devel) disassembles Parsek.dll for the semantic
# architecture graph; a runner image with mono but without mono-devel still
# installs it.
if command -v mono >/dev/null && command -v ikdasm >/dev/null; then
  echo "mono already present: $(mono --version | head -1)"
  exit 0
fi
# The runner's mirror list starts at azure.archive.ubuntu.com, then
# archive.ubuntu.com and security.ubuntu.com. When a host does not
# resolve, apt waits 20 s per file on it and reaches the next mirror
# only after its retries, which outlasts the job. So drop the hosts
# that do not resolve before the first apt call, and when no Ubuntu
# host resolves use an independent full mirror; apt still verifies
# every package against the image's own keyring.
MIRRORS=/etc/apt/apt-mirrors.txt
if [ -f "$MIRRORS" ]; then
  for host in azure.archive.ubuntu.com archive.ubuntu.com security.ubuntu.com; do
    if ! timeout 10 getent hosts "$host" >/dev/null 2>&1; then
      echo "$host does not resolve; dropping it from the apt mirror list"
      sudo sed -i "\\|//$host/|d" "$MIRRORS"
    fi
  done
  if ! grep -q '[^[:space:]]' "$MIRRORS"; then
    echo "no Ubuntu mirror resolves; using mirrors.edge.kernel.org"
    echo 'https://mirrors.edge.kernel.org/ubuntu/' | sudo tee "$MIRRORS" >/dev/null
  fi
  cat "$MIRRORS"
fi
for i in 1 2 3; do
  sudo timeout 120 apt-get update -o Acquire::Retries=3 -o Acquire::http::Timeout=15 && break
  echo "apt-get update attempt $i stalled or failed; retrying"
  sleep 10
done
install_mono() {
  sudo timeout "$1" apt-get install -y -o Acquire::Retries="$2" -o Acquire::http::Timeout=15 mono-devel
}
# A healthy install takes well under a minute. A mirror that resolves
# can still stall, so the first attempt is short, and a failure drops
# the default mirror before the retries.
if ! install_mono 90 0; then
  echo "apt-get install stalled or failed on the default mirror; dropping it from the mirror list"
  if [ -f "$MIRRORS" ]; then
    sudo sed -i '/azure\.archive\.ubuntu\.com/d' "$MIRRORS"
    grep -q '[^[:space:]]' "$MIRRORS" || echo 'https://mirrors.edge.kernel.org/ubuntu/' | sudo tee "$MIRRORS" >/dev/null
    cat "$MIRRORS"
  fi
  sudo timeout 120 apt-get update -o Acquire::Retries=1 -o Acquire::http::Timeout=15 || echo "apt-get update on the remaining mirrors failed; trying the install anyway"
  for i in 1 2; do
    install_mono 300 1 && break
    echo "apt-get install fallback attempt $i stalled or failed; retrying"
    sleep 10
  done
fi
command -v mono >/dev/null || { echo "::error::mono install failed after retries"; exit 1; }
command -v ikdasm >/dev/null || { echo "::error::ikdasm (mono-devel) missing after install"; exit 1; }
