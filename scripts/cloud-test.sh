#!/bin/bash
# Build Parsek + Parsek.Tests and run the full xUnit suite on Linux (cloud
# agent VMs, or any Linux box with dotnet-sdk-8.0 + mono + the ksp-refs clone).
#
# Why not `dotnet test`: Ubuntu's apt-built .NET SDK omits testhost.net472.exe,
# so net472 test execution goes through mono + the xunit console runner instead.
# Test filtering uses xunit console syntax, e.g.:
#   scripts/cloud-test.sh -class Parsek.Tests.RewindLoggingTests
#   scripts/cloud-test.sh -method "*.InjectAllRecordings"
# Extra args are passed straight to xunit.console.exe.
# CLOUD_TEST_BUILD_ONLY=1 stops after the build (CI's compiled-IL job needs the
# DLLs, not the xUnit run, which another job does).
# CLOUD_TEST_NO_BUILD=1 runs the DLLs the last build left (CI's second
# measurement of a test over the time budget, scripts/ci_test_timings.py --recheck).
# CLOUD_TEST_SHARDS=N (N > 1) runs the suite as N xunit.console processes at
# once, each a disjoint set of test classes (PARSEK_TEST_SHARD=i/N, read by
# Source/Parsek.Tests/TestShardFramework.cs), then proves with
# scripts/ci_test_shards.py that every discovered test case was in exactly one
# shard. `-xml FILE` then receives all shards' results merged into one file
# (the per-shard files sit beside it as FILE.shard<i>.xml); other result
# formats (-xmlv1, -html, -nunit, -junit) are refused while sharded.
# CLOUD_TEST_PART=P/M (with CLOUD_TEST_SHARDS=N) makes this run one of M that
# share the suite, each on a machine of its own: it runs the N shards
# (P-1)*N+1 to P*N of M*N and checks those. That the M runs together missed no
# test is for the caller to prove from the discovery reports, which sit beside
# the results as FILE.shard<i>.report.txt (scripts/ci_test_parts.py).
set -euo pipefail

REPO_ROOT="$(cd "$(dirname "$0")/.." && pwd)"
KSPDIR="${KSPDIR:-/workspace/ksp-refs}"
export KSPDIR

if [ ! -f "$KSPDIR/KSP_x64_Data/Managed/Assembly-CSharp.dll" ]; then
  echo "ERROR: KSP reference DLLs not found at KSPDIR=$KSPDIR" >&2
  echo "Clone the private repo first (attach vl3c/ksp-refs to the session):" >&2
  echo "  git clone --depth 1 https://github.com/vl3c/ksp-refs $KSPDIR" >&2
  exit 2
fi

OUT="$REPO_ROOT/Source/Parsek.Tests/bin/Debug/net472"
if [ "${CLOUD_TEST_NO_BUILD:-}" = "1" ]; then
  if [ ! -f "$OUT/Parsek.Tests.dll" ]; then
    echo "ERROR: CLOUD_TEST_NO_BUILD=1 but there is no built test DLL in $OUT" >&2
    exit 2
  fi
  echo "== CLOUD_TEST_NO_BUILD=1: running the DLLs already in $OUT"
else
  echo "== Restoring + building (KSPDIR=$KSPDIR)"
  # PARSEK_BUILD_LOCK (set on the PC's CI runners) names a file that lets one
  # build run at a time: the build is the memory peak of a job. A lock that
  # stays taken for 10 minutes is not waited for any longer.
  if [ -n "${PARSEK_BUILD_LOCK:-}" ]; then
    exec 9>"$PARSEK_BUILD_LOCK"
    flock -w 600 9 || echo "== build lock still taken after 10 minutes; building anyway"
  fi
  dotnet build "$REPO_ROOT/Source/Parsek.Tests/Parsek.Tests.csproj" -p:SkipKspDeploy=true -v:q -nologo 9>&-
  exec 9>&-
fi

# The Tests csproj copies only 5 referenced DLLs (CoreModule, IMGUIModule,
# ParticleSystemModule, Assembly-CSharp, 0Harmony). Mono resolves field types eagerly where .NET
# Framework is lazy, so types like ParsekFlight need the remaining KSP-install
# DLLs (ToolbarControl, ClickThroughBlocker, other UnityEngine modules) present
# at runtime too. Copy the full reference set into the test output.
cp -n "$KSPDIR/KSP_x64_Data/Managed/"*.dll "$OUT/" 2>/dev/null || true
find "$KSPDIR/GameData" -name "*.dll" -exec cp -n {} "$OUT/" \; 2>/dev/null || true

if [ "${CLOUD_TEST_BUILD_ONLY:-}" = "1" ]; then
  echo "== CLOUD_TEST_BUILD_ONLY=1: built, not running xUnit"
  exit 0
fi

# `|| true`: when the package dir doesn't exist yet, find exits non-zero and
# set -e -o pipefail would abort here, skipping the fetch fallback below.
RUNNER="$(find "$HOME/.nuget/packages/xunit.runner.console" -name xunit.console.exe -path "*net472*" 2>/dev/null | head -1 || true)"
if [ -z "$RUNNER" ]; then
  echo "xunit console runner not cached; fetching..."
  TMP="$(mktemp -d)"
  ( cd "$TMP" && dotnet new classlib -o prefetch --framework netstandard2.0 >/dev/null \
    && cd prefetch && dotnet add package xunit.runner.console --version 2.4.2 >/dev/null )
  RUNNER="$(find "$HOME/.nuget/packages/xunit.runner.console" -name xunit.console.exe -path "*net472*" | head -1 || true)"
fi
if [ -z "$RUNNER" ]; then
  echo "ERROR: xunit.runner.console 2.4.2 (net472) could not be located or fetched" >&2
  exit 2
fi

# The runner starts from the test output folder with -noappdomain. By default it
# runs the tests in a second AppDomain, and under mono every one of the 39,000
# discovered cases then crosses the domain boundary: 43 to 49 s for a 32-test
# class against 2.4 s without it (-noshadow alone saves about 5 s). The runner has to
# sit beside the tests because without the second domain
# AppDomain.BaseDirectory is the runner's own folder, and the tests climb from
# it to the repo root.
cp -f "$(dirname "$RUNNER")"/xunit* "$OUT/"
RUNNER="$OUT/xunit.console.exe"

echo "== Running tests under mono ($RUNNER)"
# -parallel none: the suite has [Collection("Sequential")] classes sharing
# static state; serial execution keeps mono runs deterministic. The whole
# suite takes tens of minutes this way; scripts/ci_test_timings.py over an
# `-xml` results file names the tests and classes the time goes to.
#
# A temp folder of its own for the run, deleted on exit: tests leave files in the
# temp folder (and xunit left a ~60 MB shadow copy there while it ran them in a
# second AppDomain), and on the PC's CI runners /tmp is memory counted against
# the runner's limit, so 30 runs of leftovers starved the compiler
# (todo CI-RUNNER-TMP-FILLS-MEMORY). In a CI job
# it sits under RUNNER_TEMP, which is on disk and which the runner empties at
# every job, so a killed job's leftovers go too. No `exec`: the trap needs the
# shell to outlive mono.
#
# Mono's default nursery is 4 MB, and with it the collector is the largest
# single cost of this suite and the process grows past the 6 GB at which the
# PC's CI runners are throttled (scripts/ci-runner-hardening.conf). Measured on
# the whole suite, serial, 4 cores: default 1004 s wall and a 7.3 GB peak;
# nursery-size=64m 551 s and 5.9 GB; with soft-heap-limit=3g added 662 s and
# 5.2 GB. The limit is soft: past it mono collects more often and never refuses
# an allocation. A caller's own MONO_GC_PARAMS wins.
CALLER_MONO_GC_PARAMS="${MONO_GC_PARAMS:-}"
export MONO_GC_PARAMS="${MONO_GC_PARAMS:-nursery-size=64m,soft-heap-limit=3g}"
SHARD_GC_PARAMS="nursery-size=64m,soft-heap-limit=1536m"
# The sharded run (CLOUD_TEST_SHARDS=N > 1). Each shard gets its own folder in
# the run's temp folder: its TMPDIR (so a test's temp files never meet another
# process's), its discovery report, its results and
# its exit code. The classes that write a fixed path outside the temp folder
# (the dev-save injectors) are pinned to shard 1 by TestShardFramework.cs, which
# balances the rest by the measured class times in scripts/test-shard-weights.txt.
#
# Memory: every shard is a whole mono process, and what a shard holds grows
# with the tests it runs. Measured 2026-12-22 on 4 cores: two shards peak at
# 1.4 + 2.0 GB (3.1 GB together, 178 s) and three at 1.1 + 1.7 + 1.2 GB (3.8 GB,
# 116 s). Before the fixture sweeps got cheaper it was 6.7 and 7.1 GB. The
# shards keep the 64 MB nursery and a 1536m limit. Walls and the CI
# choice of N in docs/dev/todo-and-known-bugs.md (TEST-SUITE-SLOW-FIXTURE-SWEEPS)
# and .github/workflows/tests.yml. A caller's own MONO_GC_PARAMS wins, as in
# the serial run.
run_sharded() {
  local xml_out="" filtered=0 args=() arg
  while [ $# -gt 0 ]; do
    arg="$1"
    case "$arg" in
      -xml)
        [ $# -ge 2 ] || { echo "ERROR: -xml needs a file" >&2; return 2; }
        xml_out="$2"; shift 2; continue ;;
      -xmlv1|-html|-nunit|-junit)
        echo "ERROR: $arg is not supported with CLOUD_TEST_SHARDS; use -xml" >&2; return 2 ;;
      -class|-noclass|-method|-nomethod|-namespace|-nonamespace|-trait|-notrait)
        filtered=1 ;;
    esac
    args+=("$arg"); shift
  done

  export MONO_GC_PARAMS="${CALLER_MONO_GC_PARAMS:-$SHARD_GC_PARAMS}"
  echo "== Running $SHARDS shards at once (MONO_GC_PARAMS=$MONO_GC_PARAMS)"
  [ "$PARTS" = "1" ] || echo "== Part $PART of $PARTS: shards $((FIRST + 1)) to $((FIRST + SHARDS)) of $TOTAL"
  local i dir start_all pids=()
  start_all=$(date +%s)
  for i in $(seq 1 "$SHARDS"); do
    dir="$RUN_TMP/shard$i"
    mkdir -p "$dir/tmp"
    (
      start=$(date +%s)
      set +e
      PARSEK_TEST_SHARD="$((FIRST + i))/$TOTAL" PARSEK_TEST_SHARD_REPORT="$dir/report.txt" \
      PARSEK_TEST_SHARD_WEIGHTS="$REPO_ROOT/scripts/test-shard-weights.txt" TMPDIR="$dir/tmp" \
        mono "$RUNNER" Parsek.Tests.dll -noappdomain -parallel none ${args[@]+"${args[@]}"} -xml "$dir/results.xml" 2>&1 \
        | sed -u "s|^|[shard $((FIRST + i))/$TOTAL] |"
      echo "${PIPESTATUS[0]} $(( $(date +%s) - start ))" > "$dir/exit"
    ) &
    pids+=($!)
  done

  # Peak resident memory per shard, sampled every 2 s from the children of
  # each shard's subshell (mono and its output filter).
  (
    declare -A peak
    local_sum_peak=0
    while true; do
      sum=0
      for i in $(seq 1 "$SHARDS"); do
        rss=0
        for child in $(pgrep -P "${pids[$((i-1))]}" 2>/dev/null); do
          kb=$(awk '/^VmRSS:/{print $2}' "/proc/$child/status" 2>/dev/null || true)
          rss=$((rss + ${kb:-0}))
        done
        [ "$rss" -gt "${peak[$i]:-0}" ] && peak[$i]=$rss
        sum=$((sum + rss))
      done
      [ "$sum" -gt "$local_sum_peak" ] && local_sum_peak=$sum
      { for i in $(seq 1 "$SHARDS"); do echo "$i ${peak[$i]:-0}"; done; echo "sum $local_sum_peak"; } \
        > "$RUN_TMP/rss.tmp" && mv "$RUN_TMP/rss.tmp" "$RUN_TMP/rss.txt"
      sleep 2
    done
  ) &
  local sampler=$!

  local pid
  for pid in "${pids[@]}"; do wait "$pid" || true; done
  kill "$sampler" 2>/dev/null || true
  wait "$sampler" 2>/dev/null || true

  local failed=0 rc wall reports=() xmls=() peak_kb
  echo "== Shards done in $(( $(date +%s) - start_all )) s"
  for i in $(seq 1 "$SHARDS"); do
    dir="$RUN_TMP/shard$i"
    read -r rc wall < "$dir/exit" 2>/dev/null || { rc=255; wall="?"; }
    peak_kb=$(awk -v i="$i" '$1 == i {print $2}' "$RUN_TMP/rss.txt" 2>/dev/null || true)
    echo "shard $((FIRST + i))/$TOTAL: exit $rc, wall $wall s, peak RSS $(( ${peak_kb:-0} / 1024 )) MB"
    [ "$rc" = "0" ] || failed=1
    reports+=("$dir/report.txt")
    xmls+=("$dir/results.xml")
  done
  echo "all shards: peak summed RSS $(( $(awk '$1 == "sum" {print $2}' "$RUN_TMP/rss.txt" 2>/dev/null || echo 0) / 1024 )) MB"

  local check_args=(check --reports "${reports[@]}" --xml "${xmls[@]}")
  [ "$filtered" = "1" ] && check_args+=(--filtered)
  [ "$PARTS" = "1" ] || check_args+=(--first "$((FIRST + 1))" --of "$TOTAL")
  python3 "$REPO_ROOT/scripts/ci_test_shards.py" "${check_args[@]}" || failed=1

  if [ -n "$xml_out" ]; then
    for i in $(seq 1 "$SHARDS"); do
      [ -f "$RUN_TMP/shard$i/results.xml" ] && cp "$RUN_TMP/shard$i/results.xml" "$xml_out.shard$((FIRST + i)).xml"
      [ -f "$RUN_TMP/shard$i/report.txt" ] && cp "$RUN_TMP/shard$i/report.txt" "$xml_out.shard$((FIRST + i)).report.txt"
    done
    python3 "$REPO_ROOT/scripts/ci_test_shards.py" merge "$xml_out" "${xmls[@]}" || failed=1
  fi
  return "$failed"
}

RUN_TMP="$(mktemp -d "${RUNNER_TEMP:-${TMPDIR:-/tmp}}/parsek-xunit.XXXXXX")"
trap 'rm -rf "$RUN_TMP"' EXIT
cd "$OUT"
SHARDS="${CLOUD_TEST_SHARDS:-1}"
# `auto` is the PC's CI runners: scripts/ci_runner_scaler.py writes how many
# test processes the free memory allows; two when there is no such number.
if [ "$SHARDS" = "auto" ]; then
  SHARDS="$(cat "${PARSEK_SHARDS_FILE:-/run/parsek-ci/test-shards}" 2>/dev/null || true)"
  case "$SHARDS" in [1-8]) ;; *) SHARDS=2 ;; esac
fi
case "$SHARDS" in
  ''|*[!0-9]*) echo "ERROR: CLOUD_TEST_SHARDS must be a whole number, got '$SHARDS'" >&2; exit 2 ;;
esac
PART=1 PARTS=1
if [ -n "${CLOUD_TEST_PART:-}" ]; then
  if ! [[ "$CLOUD_TEST_PART" =~ ^([1-9][0-9]?)/([1-9][0-9]?)$ ]] || [ "${BASH_REMATCH[1]}" -gt "${BASH_REMATCH[2]}" ]; then
    echo "ERROR: CLOUD_TEST_PART must be P/M with 1 <= P <= M, got '$CLOUD_TEST_PART'" >&2; exit 2
  fi
  PART="${BASH_REMATCH[1]}" PARTS="${BASH_REMATCH[2]}"
fi
FIRST=$(( (PART - 1) * SHARDS ))
TOTAL=$(( PARTS * SHARDS ))
if [ "$TOTAL" -gt 1 ]; then
  run_sharded "$@"
  exit $?
fi
TMPDIR="$RUN_TMP" mono "$RUNNER" Parsek.Tests.dll -noappdomain -parallel none "$@"
