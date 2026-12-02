"""Pure decision logic for the M-A5 automated-testing harness orchestrator.

This module is the M-A5 analogue of the provisioner's ``provlib.py``: it holds
every non-trivial decision the harness makes as a side-effect-free function so
it is unit-testable with NO KSP, NO network, and NO filesystem writes. The thin
imperative shell (``run.py`` -- a SEPARATE module, not built here) does all I/O
(launch KSP, tail the channel files, kill the process tree, copy fixtures,
subprocess the ps1 verifiers) and calls into here for every branch it takes.

Covered here (design docs/dev/design-autotest-harness-core.md):
  - spec TOML validation (``validate_spec``)
  - scenario selection by id / tier / tag / cadence (``select_scenarios``)
  - seam response-stream evaluation with first-wins dedupe (``evaluate_response_stream``)
  - the named line parsers: ``parse_batch_complete_line``,
    ``parse_analysis_red_token``, ``parse_analysis_json``, ``parse_results_failures``
  - verdict classification (``classify_verdict`` + ``should_retry`` +
    ``classify_expected_fail`` + ``resolve_terminal``)
  - the unmet-mission tail decision (``SEAM_VERB_TAIL_ROLE`` +
    ``plan_unmet_mission_tail`` + ``spec_skips_tail_on_unmet_mission``), and the
    same cleanup-only tail after a refused seam step (``plan_unmet_step_tail``)
  - expectations evaluation (``evaluate_expectations``)
  - the in-game batch anti-vacuity gate (``batch_contract_vacuity_gap`` +
    ``vacuous_batch_complete_probes``), enforced by ``validate_spec``; for a
    MULTI-category selector it is applied per constituent
    (``parse_batch_selector_categories`` + ``selector_has_malformed_tokens`` +
    ``resolve_batch_tally_pins_by_category``)
  - the batch-tally SOURCE-SYNC gate (``parse_ingame_test_declarations`` +
    ``derive_batch_tally`` + ``resolve_batch_tally_pin`` /
    ``resolve_batch_tally_pins_by_category`` +
    ``batch_tally_pin_mismatches``): the pure half of the check that a spec's
    pinned ``total=``/``skipped=`` still agrees with the C# ``[InGameTest]``
    attributes. Enforced by a test-suite sweep, not ``validate_spec`` -- the
    C# tree is not on disk at harness run time (see the section note)
  - the M-B2 ledger-oracle PURE support: the ``[expectations.ledger]`` spec-surface
    validator (``validate_ledger_expectations``), the produced-save ``careerSave``
    block read (``parse_career_save_block``), and the leg-A stock-award capture
    (``parse_stock_award_lines`` / ``dedupe_captured_awards`` /
    ``unmatched_captured_awards``); the oracle MATH is the sibling ``oracle.py``
  - the modded-compat ghost-FX A/B: capture of the ``[FxFingerprint]`` producer
    lines from a produced KSP.log (``parse_fx_fingerprint_lines``) and the pure
    set-diff + report render of two captures (``diff_fx_fingerprints`` /
    ``format_fx_fingerprint_diff``)
  - log-validation profile selection (``select_logvalidate_profile``)
  - budget arithmetic (``step_wait_ok`` / ``required_step_wait``)
  - instance admission reuse over provlib (``admit_instance`` / ``build_expected_admission``)
  - coverage + flake computation (``compute_coverage`` / ``compute_flake``)
  - result-record serialization + schema gate (``serialize_result`` /
    ``deserialize_result`` / ``check_schema``)
  - run-id resolution (``format_run_id`` / ``claimed_run_ids`` /
    ``resolve_run_id``): the id every results/ artifact is keyed by, resolved so
    a second run can never overwrite a first run's evidence

Design authority: docs/dev/design-autotest-harness-core.md (Module M-A5).
Consumed contracts pinned against their public surfaces: the command seam
(response line grammar + verb table), the autorun hooks (BATCH_COMPLETE v1
line), the offline analyzer + baseline (``RED=`` gate token + the
``.analysis.json`` fail/stale split + ``BASELINE-*`` findings), the provisioner
(``provlib.compare_manifest`` / ``project_admission``).

ASCII only; stdlib only (plus provlib, the M-A6 pure sibling, for admission, and
saveparse, the M-C2/R9 pure sibling, for the save-parse spec-surface validation).
"""

from __future__ import annotations

import json
import math
import re
from dataclasses import dataclass, field
from typing import Any, Dict, Iterable, List, Optional, Sequence, Set, Tuple

SCHEMA_VERSION = 1

# ---------------------------------------------------------------------------
# Vocabulary tables (design Data Model + consumed seam verb table).
# ---------------------------------------------------------------------------

# Scenario tiers (design spec `tier` enum). Three non-cadence tiers exist
# alongside the four cadence tiers; CADENCE_TIERS maps NO cadence to any of them,
# so none is ever scheduled by a --cadence run:
# - `pending-fixture`: the scenario's fixture save is not committed yet; excluding
#   it prevents a terminal INVALID(staging) on every daily run self-quarantining a
#   scenario that never actually ran (M-A5 integration item 4). An operator
#   re-tiers it to its real cadence tier the moment the fixture lands.
# - `operator`: the scenario must not be picked up by a cadence run. Two reasons
#   qualify: (a) its PASS is unreachable unattended (e.g. RequiresFlight verbs
#   with no flight-entry verb - under a cadence it would only ever defer to a
#   TIMEOUT and burn boots); or (b) it is EXPENSIVE AND UNFLOWN, where a
#   systematic first-flight failure would red the sweep every night at full
#   budget x retries until someone sits down with it (B16-eve-orbit: 4,700 s
#   x `retry.policy = "once"` = ~2.6 h per night). A (b)-tiered spec carries an
#   inline PROMOTE note naming the nightly tier to restore after its first
#   green flight. It runs ONLY on an explicit `--tier operator` / `--id`
#   invocation. A `pending-operator` tag alone is non-gating; the tier is.
# - `longhaul`: the operator tier's long interplanetary lanes, split out by owner
#   ruling 2026-10-14 so `--tier operator` stays an affordable request. The rule is
#   mechanical: an operator-class spec whose measured wall
#   (harness/coverage/duration.json p50) is at least LONGHAUL_MIN_P50_SECONDS. It is
#   on-request exactly like `operator` (no cadence maps to it) and runs ONLY on an
#   explicit `--tier longhaul` / `--id` invocation. `--tier` is an exact match, so
#   the two tiers are disjoint and `--tier operator` does not select these lanes.
TIERS: Tuple[str, ...] = ("perpr", "daily", "nightly", "weekly", "pending-fixture",
                          "operator", "longhaul")

# The on-request tiers: in no cadence set, flown only when someone asks for them
# by `--tier` / `--id`. `pending-fixture` is in no cadence set either but is a
# readiness EXCLUSION, not an on-request tier, so it is not listed.
ON_REQUEST_TIERS: Tuple[str, ...] = ("operator", "longhaul")

# The long-haul threshold: 30 minutes of measured p50 wall per lane.
LONGHAUL_MIN_P50_SECONDS: float = 1800.0

# The provisioned instance profiles (design + M-A6). stock-tree is stock-minimal
# minus the two tech-tree mods, the scripted campaign program's host;
# modded-restock is modded-compat minus the four Waterfall folders, the host of
# the judged ReStock plume cases (part ghost parity P8, design E.6); c1-career is
# modded-compat minus ProbesBeforeCrew, the mirror of V's play install that his
# career lanes (RFF-1 / RFF-2, operator-local fixture) fly on.
INSTANCE_PROFILES: Tuple[str, ...] = ("stock-minimal", "modded-compat", "stock-tree",
                                      "modded-restock", "c1-career")

# v1 injectedRecordings value set (design S4). Any other value is rejected;
# broad preset/corpus-scoped injection is DEFERRED to M-A4 / M-B5. Three named fixture
# presets are added ahead of that, and they are SIBLINGS - same rewindable shape, one
# difference each:
#   "rewind-b9"        - the B9 rewindable-tree fixture (committed tree with a
#                        CREWLESS crashed booster sibling + a Rewind-to-Separation
#                        RewindPoint), `--filter InjectRewindB9`, for S4.1 / S1.5 / R1.
#   "rewind-crew-loss" - the same shape with a CREWED destroyed pod as the re-fly
#                        target, `--filter InjectRewindCrewLoss`, for CL stage B. The
#                        crew is what puts a KerbalAssignment+KerbalEndState.Dead row
#                        in the supersede subtree, which is the only way a merge can
#                        be observed tombstoning a kerbal death.
#   "refly-world-preservation" - the same shape with an UNRELATED FLEET inside the RP
#                        quicksave (a Station, the host save's own asteroids/comets
#                        re-admitted verbatim, a Flag, and a Probe + Debris pair both
#                        name-colliding with the re-flown craft),
#                        `--filter InjectReFlyWorldPreservation`, for
#                        S4.2-refly-world-preservation. Every OTHER rewind fixture's
#                        sidecar holds one vessel per slot and nothing else, which is
#                        the exact shape REFLY-DELETES-NON-SLOT-WORLD hid under: with
#                        no fleet in the fixture, a re-fly that deletes the fleet reds
#                        nothing.
# Keep in step with run.py's RP_SIDECAR_BY_PRESET (the fail-closed inject
# postcondition) and scripts/inject-recordings.ps1's $injectFilterByPreset.
INJECTED_RECORDINGS: Tuple[str, ...] = ("none", "all-synthetic", "rewind-b9",
                                        "rewind-crew-loss",
                                        "refly-world-preservation",
                                        "looped-interplanetary",
                                        # part-showcase: the auto-generated
                                        # "Part Showcase - <part>" corpus ALONE (no
                                        # flight recordings, chains, trees or game
                                        # actions), so a per-recording ghost-mesh
                                        # census over the produced log is exactly
                                        # comparable with the corpus size.
                                        # Consumer: S1.9-part-showcase-render.
                                        "part-showcase",
                                        # pending-limbo-tree: ONE recording tree,
                                        # FOUR leaves, written under the production
                                        # `isActive` RECORDING_TREE marker - the only
                                        # on-disk shape that restores as a
                                        # NON-Finalized pending tree
                                        # (TryRestoreActiveTreeNode ->
                                        # PendingTreeState.Limbo), which is the exact
                                        # precondition
                                        # ParsekScenario.AutoCommitPendingTreeOutsideFlight
                                        # branches on. Three leaves carry NO terminal
                                        # state (the shape a real
                                        # StashActiveTreeAsPendingLimbo produces) and
                                        # one of those is ESCAPING, the leaf whose
                                        # spawn decision differs with and without the
                                        # 2026-08-29 un-finalized situation gate.
                                        # `--filter InjectPendingLimboTree`. No
                                        # RewindPoint, so no RP sidecar. Consumers:
                                        # S0.9-automerge-pending-limbo-cold-load,
                                        # S0.10-automerge-limbo-warm-exit.
                                        "pending-limbo-tree",
                                        # relative-loop: ONE looped recording whose
                                        # RELATIVE sections are anchored to a LIVE
                                        # vessel through LoopAnchorVesselId (the
                                        # live-PID loop contract; production only
                                        # sets it at load, from `loopAnchorPid`).
                                        # The anchor pid is baked in: pad-runway-
                                        # pair's non-active runway rover, and the
                                        # injector refuses any other host.
                                        # `--filter InjectRelativeLoopAnchor`. No
                                        # RewindPoint. Consumer:
                                        # RL-1-relative-loop-live-anchor.
                                        "relative-loop",
                                        # single-point-hold: ONE committed
                                        # one-point recording (plus an orbit
                                        # tail) whose Orbiting end sits on
                                        # eva2-lko-crewed's loaded, non-active
                                        # Kerbal X Probe, so its end-of-playback
                                        # spawn is collision-blocked with no
                                        # walkback and the ghost is held past
                                        # EndUT. `--filter
                                        # InjectSinglePointHold`; the injector
                                        # refuses a target save at another UT.
                                        # No RP. Consumer:
                                        # SPW-11-rsc-warp-orbital-held-target.
                                        "single-point-hold",
                                        # single-point-hold-wide: the same
                                        # recording with its spawn box widened
                                        # past the 1000 m orbit-route phase
                                        # search, so the end spawn stays
                                        # blocked and the ghost is held.
                                        # `--filter InjectSinglePointHoldWide`.
                                        # No RP. Consumer:
                                        # EX-2-single-point-held-ghost.
                                        "single-point-hold-wide",
                                        # spawn-safety: TWO committed
                                        # single-recording trees on
                                        # eva2-lko-crewed, both ending
                                        # inside the lane's first rails
                                        # warp: a Landed recording whose
                                        # terminal snapshot still says
                                        # FLYING (the #169 situation
                                        # correction) on KSC grass outside
                                        # the exclusion circles, and an
                                        # Orbiting one whose terminal orbit
                                        # has a 60 km periapsis (the
                                        # terminal-orbit spawn deferral).
                                        # `--filter InjectSpawnSafety`; the
                                        # injector refuses a target save at
                                        # another UT. No RP. Consumer:
                                        # SS-1-spawn-safety-corrections.
                                        "spawn-safety",
                                        # spawn-control-target: ONE committed,
                                        # stationary, Landed recording ~130 m
                                        # from the Launch Pad, in progress at the
                                        # save's UT with a future EndUT, so a pad
                                        # vessel sees it as a Real Spawn Control
                                        # candidate whose row Warp is ENABLED.
                                        # `--filter InjectSpawnControlTarget`. No
                                        # RP. Consumer:
                                        # RSC-1-real-spawn-control-warp.
                                        "spawn-control-target",
                                        # drill-harvest-route: the M2 synthetic
                                        # drill-run tree `tree-drill-harvest-m2`
                                        # ALONE (all-synthetic carries it too,
                                        # beside dozens of recordings that would
                                        # move the Logistics roster). `--filter
                                        # InjectDrillHarvestRoute`. No RP.
                                        # Consumer: HV-1-harvest-route-analysis.
                                        "drill-harvest-route",
                                        # background-claim: ONE committed
                                        # two-recording tree on
                                        # eva2-lko-crewed: a root destroyed
                                        # before the save, and a PARENTLESS
                                        # background recording of the save's
                                        # real Kerbal X Probe (its pid and
                                        # launch guid) carrying an engine
                                        # ignite / shutdown and an hour-long
                                        # orbit tail, so the chain walker
                                        # claims the probe via
                                        # BACKGROUND_EVENT and the flight
                                        # scene ghosts it. `--filter
                                        # InjectBackgroundClaim`; the
                                        # injector refuses a target save at
                                        # another UT. No RP. Consumer:
                                        # CI-5-background-event-claim.
                                        "background-claim",
                                        # ghost-commnet-relay: THREE committed
                                        # single-recording trees, one relay craft
                                        # (RC-L01 + RA-2) on a Kerbin-synchronous
                                        # equatorial orbit each: A crewed
                                        # (Valentina, a Pilot) over the KSC, B
                                        # playback-disabled 30 deg east, C looped
                                        # with its real run before the save's
                                        # clock. A and B open 1 s after the save
                                        # UT and run 100000 s. `--filter
                                        # InjectGhostCommNetRelays`; authored
                                        # against gloops-airshow. No RP.
                                        # Consumers: CN-1-ghost-commnet-relay,
                                        # CN-1T-ghost-commnet-relay-ts.
                                        "ghost-commnet-relay",
                                        # ghost-commnet-live: THREE committed
                                        # single-recording trees on
                                        # duna-park-probe's DD1 probe's own
                                        # Duna orbit (mean anomaly offset): an
                                        # RA-100 relay 90 deg ahead (the limb),
                                        # an RA-100 relay 5 deg ahead (behind
                                        # Duna with the probe), a crewed RC-L01
                                        # control point with no relay 5 deg
                                        # behind. `--filter
                                        # InjectGhostCommNetLive`; the injector
                                        # refuses a target save at another UT.
                                        # No RP. Consumer:
                                        # CN-2-ghost-commnet-live-probe.
                                        "ghost-commnet-live",
                                        # ghost-commnet-timeline: THREE
                                        # committed single-recording trees on
                                        # gloops-airshow, Kerbin-synchronous:
                                        # an HG-5 deployable relay with one
                                        # deploy event, a relay ending
                                        # Destroyed, a relay ending Orbiting
                                        # (spawnable), all three transitions
                                        # inside the lane's warp. `--filter
                                        # InjectGhostCommNetTimeline`; the
                                        # injector refuses a target save at
                                        # another UT. No RP. Consumer:
                                        # CN-3-ghost-commnet-timeline-warp.
                                        "ghost-commnet-timeline",
                                        # ghost-commnet-lab: ONE committed
                                        # single-recording tree on
                                        # lab-lko-relay (ground stations
                                        # off): an RC-L01 + RA-100 relay on
                                        # a Kerbin-synchronous orbit 50 deg
                                        # west of the KSC, the only path
                                        # home of the orbiting science lab
                                        # in the lane's window. `--filter
                                        # InjectGhostCommNetLab`; the
                                        # injector refuses a target save at
                                        # another UT. No RP. Consumer:
                                        # LAB-11-lab-transmit-ghost-relay.
                                        "ghost-commnet-lab",
                                        # overlap-cap: ONE committed
                                        # single-recording tree on
                                        # pad-runway-pair, a 120 s ghost-only
                                        # climb beside the pad with its OWN
                                        # loop toggle and a 5 s period (under
                                        # span/20 = 6 s), starting after the
                                        # save's clock so every copy spawns
                                        # with the tracer on. `--filter
                                        # InjectOverlapCap`; the injector
                                        # refuses a target save at another UT.
                                        # No RP. Consumer:
                                        # OC-1-overlap-cap-per-recording.
                                        "overlap-cap",
                                        # standalone-loop-map: ONE committed
                                        # single-recording tree on
                                        # pad-runway-pair, a 1500 s ghost-only
                                        # circular Kerbin orbit at 100 km
                                        # looping on its OWN toggle every
                                        # 4000 s (never overlapping itself).
                                        # `--filter InjectStandaloneLoopMap`;
                                        # the injector refuses a target save
                                        # at another UT. No RP. Consumer:
                                        # SLM-1-standalone-loop-map-position.
                                        "standalone-loop-map",
                                        # rewind-readback: a crewless two-slot
                                        # rewindable tree (both slots
                                        # Destroyed, slot 1 an open Unfinished
                                        # Flight) under `rp_rb_root`, split
                                        # BEFORE career-science-pad's clock,
                                        # whose RP quicksave parks the slot
                                        # clones in orbit and re-admits the
                                        # host's REAL Jumping Flea verbatim, so
                                        # a lane that flies and recovers that
                                        # Flea after the split resurrects it
                                        # on the rewind. `--filter
                                        # InjectRewindReadback`; the injector
                                        # refuses a target save at another UT.
                                        # Consumers:
                                        # RB-1-rewind-readback-divergence,
                                        # RB-2-rewind-readback-within-range.
                                        "rewind-readback",
                                        # vessel-budget: EIGHT committed
                                        # single-recording trees, an uncrewed
                                        # probe each on a Kerbin-synchronous
                                        # orbit, opening 1 s after the save UT
                                        # and running 100000 s, so each is one
                                        # ghost map vessel in the Tracking
                                        # Station and none spawns. The host's
                                        # FLIGHTSTATE is untouched. `--filter
                                        # InjectVesselBudget`. No RP. Consumer:
                                        # VB-1-ghost-vessel-budget.
                                        "vessel-budget",
                                        # chain-tip-recovery: ONE committed
                                        # two-recording tree on gloops-airshow:
                                        # a SubOrbital root ended before the
                                        # save, and a PARENTLESS background
                                        # recording of a landed lander (its own
                                        # derived pid and launch guid, absent
                                        # from the save) with an engine ignite /
                                        # shutdown, in progress at the save UT
                                        # ~130 m from the pad, so the walker
                                        # claims it via BACKGROUND_EVENT and it
                                        # is a Real Spawn Control candidate.
                                        # `--filter InjectChainTipRecovery`. No
                                        # RP. Consumers:
                                        # CI-6-chain-tip-recover-no-respawn,
                                        # CI-8-chain-tip-original-pid.
                                        "chain-tip-recovery",
                                        # chain-tip-dock: ONE committed
                                        # two-recording tree on eva2-lko-crewed:
                                        # a Destroyed root ended before the
                                        # save, and a PARENTLESS background
                                        # recording of a small docking target
                                        # (its own derived pid and launch guid,
                                        # absent from the save) with an engine
                                        # ignite / shutdown and a 60 s orbit
                                        # tail on the focused Kerbal X's own
                                        # orbit ~140 m ahead, so the walker
                                        # claims it via BACKGROUND_EVENT and it
                                        # is an orbital Real Spawn Control
                                        # candidate. `--filter
                                        # InjectChainTipDock`; the injector
                                        # refuses a target save at another UT.
                                        # No RP. Consumer: CI-9-chain-tip-dock.
                                        "chain-tip-dock",
                                        # launch-site-claim: ONE committed
                                        # two-recording tree on pad-runway-pair:
                                        # a Destroyed root ended before the
                                        # save, and a PARENTLESS background
                                        # recording of the save's REAL Logi
                                        # Cargo Rig on the LaunchPad (its pid
                                        # 2200110038 and launch guid) with an
                                        # engine ignite / shutdown, ending
                                        # Landed an hour out, so the walker
                                        # claims the live Rig via
                                        # BACKGROUND_EVENT and the GC-2 gate
                                        # holds it outside flight. `--filter
                                        # InjectLaunchSiteClaim`; the injector
                                        # refuses a target save at another UT.
                                        # No RP. Consumer:
                                        # LS-1-launch-site-clear-claimed-vessel.
                                        "launch-site-claim",
                                        # rescan-substitute: ONE committed
                                        # single-recording tree APPENDED to
                                        # rover-relay-c-recorded's own
                                        # ParsekScenario (its three trees
                                        # stay): a stationary landed probe
                                        # 44 m north of the relay's base A
                                        # (its own derived pid and launch
                                        # guid, absent from the save), UT
                                        # 1185-1200, so the Space Center
                                        # spawns it at 1200: a new surface
                                        # vessel inside stop 1's 500 m
                                        # proximity radius. `--filter
                                        # InjectRescanSubstitute`; the
                                        # injector refuses a target save at
                                        # another UT and never cleans or
                                        # purges. No RP. Consumer:
                                        # RS-1-relay-route-endpoint-lost-rescan.
                                        "rescan-substitute",
                                        # leaves-departure: ONE committed
                                        # single-recording tree on
                                        # eva2-lko-crewed: a probe (its own
                                        # derived pid and launch guid, absent
                                        # from the save) on the focused Kerbal
                                        # X's own orbit ~140 m ahead that burns
                                        # 20 m/s prograde 300 s after load and
                                        # ends 900 s after load, so its Real
                                        # Spawn Control row reads Leaves.
                                        # `--filter InjectLeavesDeparture`; the
                                        # injector refuses a target save at
                                        # another UT. No RP. Consumer:
                                        # RSC-2-leaves-warp.
                                        "leaves-departure",
                                        # spawn-room: ONE committed
                                        # single-recording tree on
                                        # eva2-lko-crewed: a probe (its own
                                        # derived pid and launch guid, absent
                                        # from the save) on the focused Kerbal
                                        # X's own orbit ~6 m ahead that ends
                                        # Orbiting 60 s after load, so its Real
                                        # Spawn Control row reads Ready and its
                                        # spawn spot is inside the Kerbal X.
                                        # `--filter InjectSpawnRoom`; the
                                        # injector refuses a target save at
                                        # another UT. No RP. Consumer:
                                        # RSC-3-ready-spawn-room.
                                        "spawn-room",
                                        # spawn-stack: TWO committed
                                        # single-recording trees, "Stack Probe
                                        # A" and "Stack Probe B", Landed on the
                                        # SAME KSC grass point with a
                                        # TerminalPosition, ending ~30,000 s
                                        # after the save's clock, B 20 s after
                                        # A. `--filter InjectSpawnStack`. No
                                        # RP. Consumer:
                                        # TSS-3-two-deliveries-same-spot-ts.
                                        "spawn-stack",
                                        # future-recording-map: ONE committed,
                                        # NON-looped single-recording tree
                                        # opening 600 s after the save's
                                        # clock: a KSC ascent (one polyline
                                        # leg) then a Kerbin orbit segment.
                                        # `--filter InjectFutureRecordingMap`.
                                        # No RP. Consumer:
                                        # FRM-1-future-recording-draws-nothing-early.
                                        "future-recording-map",
                                        # passed-segments-map: ONE committed,
                                        # NON-looped single-recording tree
                                        # opening 60 s after the save's
                                        # clock: a KSC ascent, two partial
                                        # parking arcs, a transfer arc and
                                        # one arc after it (Kerbin).
                                        # `--filter InjectPassedSegmentsMap`.
                                        # No RP. Consumer:
                                        # FRM-2-map-draws-no-passed-segments.
                                        "passed-segments-map")

# Retry policies (design [retry].policy).
RETRY_POLICIES: Tuple[str, ...] = ("once", "none")

# Seam verdicts an `expect` may name (design). INTERRUPTED is UNREACHABLE in v1
# (the harness never restarts KSP mid-run, so the seam's at-most-once replay
# verdict is never observed) and is therefore NOT a valid `expect`.
SEAM_EXPECT_VERDICTS: Tuple[str, ...] = ("OK", "ERROR", "REJECTED", "TIMEOUT")

# M-B1 autopilot driver (design "Scenario spec [driver] extension"). validate_spec
# now accepts kind == "autopilot" as a SUPERSET of the seam driver; the mission
# step's `expect` is a fixed token, distinct from the seam verdicts above.
DRIVER_KINDS: Tuple[str, ...] = ("seam", "autopilot")
MISSION_STEP_EXPECT = "MISSION-OK"

# The mission subprocess's terminal verdicts (design Mission verdict). MISSION-OK
# is the met signal; the other four are DRIVER-VALIDITY INVALIDs mapped by
# classify_mission_step into retryable INVALID subkinds.
MISSION_VERDICT_OK = "MISSION-OK"
MISSION_VERDICT_ASSERT_FAIL = "MISSION-ASSERT-FAIL"
MISSION_VERDICT_CONNECT_TIMEOUT = "MISSION-CONNECT-TIMEOUT"
MISSION_VERDICT_FLAKE = "MISSION-FLAKE"
MISSION_VERDICT_ERROR = "MISSION-ERROR"
MISSION_VERDICTS: Tuple[str, ...] = (
    MISSION_VERDICT_OK, MISSION_VERDICT_CONNECT_TIMEOUT, MISSION_VERDICT_ASSERT_FAIL,
    MISSION_VERDICT_FLAKE, MISSION_VERDICT_ERROR,
)

# Seam known-verb table (consumed contract, design-autotest-command-seam.md).
# M-C1 (design-autotest-seam-verbs-c1.md) moved four verbs from RESERVED to
# IMPLEMENTED, mirroring the C# ReservedVerbs -> ImplementedVerbs move: InvokeRewind,
# AnswerMergeDialog, TimeJump, KscAction. The M-C1.1 follow-up added SaveGame (the M-B3
# L2/R6 persist-before-reload dependency); it was never in the RESERVED envelope, so it
# is a NEW implemented verb name. The tuple order below mirrors the C# ImplementedVerbs
# set (TestCommandVerbs.cs) exactly.
IMPLEMENTED_SEAM_VERBS: Tuple[str, ...] = (
    "SetSetting", "StartRecording", "StopRecording", "CommitTree", "DiscardTree",
    "RecordingState", "RunTests", "LoadGame", "MissionMark", "FlushAndQuit",
    "InvokeRewind", "AnswerMergeDialog", "TimeJump", "KscAction", "SaveGame",
    # M-C2 EVA batch (design-autotest-eva-missions.md): EvaExit / EvaBoard / PlantFlag,
    # additive like SaveGame (never in the RESERVED envelope). EVA-4 added EvaChuteDeploy
    # (the kerbal personal parachute), additive in the same way.
    "EvaExit", "EvaBoard", "PlantFlag", "EvaChuteDeploy",
    # R12 (design "> Update (R12)" block), TWO different shapes in one wave:
    #   ExitToSpaceCenter is ADDITIVE (never in the RESERVED envelope, like SaveGame and
    #     the EVA family): the driven FLIGHT -> SPACECENTER transition that reaches the
    #     pending-tree auto-commit. A generic LoadScene verb was rejected in favour of
    #     this narrow one.
    #   SimulateStockSwitchClick is a PROMOTION out of RESERVED_SEAM_VERBS below - the
    #     first since M-C1. The wire token is byte-identical before and after; only the
    #     response changes (REJECTED not-implemented-v1 -> a real terminal), so no
    #     committed spec's bytes move.
    # R12's THIRD piece needs no entry here at all: `scene=` is an additive ARG on the
    # existing LoadGame verb (see the scene-arg note in validate_spec).
    "ExitToSpaceCenter", "SimulateStockSwitchClick",
    # The arrival-validation lane promoted MissionConfig out of RESERVED (the second
    # strict promotion, same shape as R12's: wire token byte-identical, only the
    # response changes). It arms MISSION-level loop playback on a committed tree
    # through the production MissionStore.SetLoopEnabled path -- the switch re-aim
    # engagement gates on, which nothing driveable previously reached. 22 total,
    # mirroring the C# TestCommandVerbs.ImplementedVerbs set exactly.
    "MissionConfig",
    # The player-workflow lane promoted the THIRD and FOURTH reserved names, same
    # strict shape as the two before them. They close the flight-scene half of the
    # player loop MissionConfig only ARMED -- warp to the looped mission's next
    # faithful departure (StartLoopPlayback = the Missions window's "Warp to..."
    # button, driven through MissionLoopUnitBuilder -> ComputeNextRelaunchUT ->
    # ParsekFlight.FastForwardToEventUT) and then WATCH the replay (EnterWatchMode =
    # the "Watch" button, entry verified by read-back because the underlying call is
    # a silent-failing toggle). 24 total, mirroring the C#
    # TestCommandVerbs.ImplementedVerbs set exactly.
    "StartLoopPlayback", "EnterWatchMode",
    # M-A7 (design-autotest-render-composition.md). ADDITIVE, the SaveGame / EVA shape
    # rather than a promotion: the reserved envelope never carried an export verb. An
    # OBSERVATION verb -- it flushes the armed render-composition recorder's accumulation
    # to parsek-render-manifest.txt in the KSP root and reports the record counts, so a
    # lane can take the manifest at a chosen instant instead of provoking the scene-exit /
    # teardown auto-flush (which would change the very composition being measured). 25
    # total, mirroring the C# TestCommandVerbs.ImplementedVerbs set exactly.
    "ExportRenderManifest",
    # The map-view pair (RC-OWN-DRAW-HALF-IS-MAP-GATED in todo-and-known-bugs.md).
    # ADDITIVE, the same shape: the reserved envelope never carried a camera /
    # scene-presentation verb. They exist because of a MEASURED instrument gap, not a
    # wish -- GhostTrajectoryPolylineRenderer.Driver.LateUpdate's second statement is
    # `if (!MapView.MapIsEnabled) return;`, so on every render-composition lane flown to
    # date the ownership-PUBLISH half of the pipeline never ran once (zero `Polyline
    # frame:` summaries across a whole flight) while the INTENT half ran every frame. A
    # lane that never opens the map measures intent and calls it a draw. Both are
    # SINGLE-PHASE (stock assigns MapView.MapIsEnabled inside the call) and take no args.
    # ExitMapView is the mirror so a lane can close the map again before flight-scene
    # steps that behave differently under the overlay. 27 total, mirroring the C#
    # TestCommandVerbs.ImplementedVerbs set exactly.
    "EnterMapView", "ExitMapView",
    # Rewind-to-LAUNCH. ADDITIVE (the SaveGame / EVA / ExportRenderManifest shape, not
    # a promotion): the reserved envelope carried FlySlot / SealSlot / StashSlot, all of
    # them slot verbs against Rewind-to-SEPARATION's RewindPoint model, and none of them
    # this. TWO-PHASE like InvokeRewind and for the same mechanical reason - it copies a
    # quicksave, reloads the world, and the terminal cannot be emitted until the new
    # scene settles - except that where InvokeRewind lands back in FLIGHT this one ends
    # in SPACECENTER, which is why its terminal payload names the rewound recording and
    # tree (`rewound=true rec= tree= adjustedUT=`) rather than a live vessel. Its `tree=`
    # arg is OPTIONAL and auto-selects when exactly one committed tree exists; the
    # ambiguity that arg exists to resolve is a REJECTED (`ambiguous-tree`), never a
    # silent pick. 28 total, mirroring the C# TestCommandVerbs.ImplementedVerbs set
    # exactly.
    "InvokeRewindToLaunch",
    # The logistics pair (SealSlot + RouteCommand). Two PROMOTIONS out of
    # RESERVED_SEAM_VERBS below - the FIFTH and SIXTH since M-C1, same strict shape as
    # the four before them: the wire token is byte-identical and only the response
    # changes, so no committed spec's bytes move. 30 implemented / 5 reserved,
    # mirroring the C# TestCommandVerbs sets exactly.
    #
    # WHAT THEY CLOSE, and it is a measured wall rather than a wish: no driven lane
    # could create or operate a supply route, so every committed route fixture in the
    # suite is a HARVEST of a hand-flown session. Route candidacy is gated on a FULLY
    # SEALED tree (RouteCandidateFinder.IsTreeFullySealed wants every recording at
    # MergeState.Immutable) and a flight ending in flight-class terminals leaves open
    # provisionals behind, which is why H35's spec documents its own fixture as
    # deliberately NOT a candidate and names SealSlot's reserved status as the cause
    # (ROUTE-CANDIDACY-GATED-ON-SEAL-NO-SEAM-PATH in todo-and-known-bugs.md).
    #   SealSlot is the Unfinished Flights per-row Seal button
    #     (UnfinishedFlightSealHandler.TrySeal - flip the slot's effective tip, dirty
    #     its sidecars, bump the supersede state version, persist, then reap). It takes
    #     `tree=` (seal every open member, the route-candidacy consumer) or the D9
    #     `rp=` + `slot=` spelling, and is IDEMPOTENT: an already-sealed tree answers
    #     OK alreadySealed=true, never a reject.
    #   RouteCommand is the Logistics window's Create Route button (through the shared
    #     RouteCreationService funnel) plus the three row operations, dispatched by an
    #     `action=` arg the way KscAction dispatches its sub-actions:
    #     create / send-once / pause / activate / link / unlink / set-cadence / rescan /
    #     delete
    #     (ROUTECOMMAND_ACTIONS is the mirrored tuple, pinned against the C# KnownActions).
    # Both SINGLE-PHASE (synchronous state mutation, read-back is a final answer), so
    # neither joins DEFERRED_SEAM_VERBS and both ride the 60 s default budget - which
    # bounds only their game-not-loaded dispatch defer.
    "SealSlot", "RouteCommand",
    # (DeleteRecording, the Recordings-table per-row delete, sat here from 2026-09-02 to
    # 2026-09-26. It was removed with the table's delete button by the ruling that
    # recordings are never player-deletable; its lane S0.11-ksc-table-delete retired with
    # it, and the KSC reindex it drove stays pinned headlessly by
    # CommittedListNotificationTests.)
    # ListHandles, the R10 handle-list verb. ADDITIVE (31 -> 32 implemented, reserved
    # unchanged at 5): the reserved envelope never carried an enumeration verb. It is
    # the SEAM half of the runtime-handle path whose harness half is the ${step.field}
    # substitution above - an OBSERVATION verb whose payload is a flat, index-suffixed
    # enumeration of ONE handle family (`kind=` picks it), so a later step can name a
    # member by ${<step>.rp0} and the harness carries the LIVE id onto the wire.
    # Not a widened RecordingState: that verb's four-field payload is read by exact key
    # by eleven committed lanes and the R1 machine, and putting an unbounded list on it
    # would land on every one of those readers. SINGLE-PHASE (a synchronous walk of
    # in-memory state), so it rides the 60 s default budget, which only ever bounds its
    # game-not-loaded dispatch defer.
    "ListHandles",
    # WarpToUT, the REAL rails warp. ADDITIVE (32 -> 33 implemented, reserved
    # unchanged at 5): the reserved envelope never carried a warp verb, and this is
    # NOT a promotion of any reserved name. It is also NOT a second spelling of
    # TimeJump, and the difference is the reason it exists. TimeJump is an EPOCH
    # SHIFT - TimeJumpManager.ExecuteJump stops warp and moves the clock instantly
    # with frozen relative positions - so the clock advances and the vessel does not
    # travel. WarpToUT drives the stock rails rate ladder (TimeWarp.SetRate), so the
    # world SIMULATES forward and a descending vessel really re-enters and impacts.
    # RF-12's reading run measured exactly that gap and filed it as
    # RF12-NO-SEAM-PATH-CONCLUDES-A-REFLY-IN-FLIGHT: no seam path could conclude a
    # re-fly in flight because the only clock verb did not move the vessel. TWO-PHASE
    # and a DEFERRED_SEAM_VERB (below) - its completion polls an advancing clock and
    # can legitimately run minutes when stock clamps the ladder to 1x. `detach=true`
    # answers OK once the first ladder step is applied and keeps the warp running from
    # the addon's Update (later steps act DURING it; a later WarpToUT takes it over).
    "WarpToUT",
    # The GUI-census pair. ADDITIVE (33 -> 35 implemented, reserved unchanged at 5):
    # the reserved envelope never carried a screenshot verb or a UI-driving verb, so
    # neither is a promotion of any reserved name. They exist because a GUI review had
    # NO evidence surface at all, and both halves of that gap were measured rather
    # than assumed:
    #   - the always-collect leg has harvested `<instance>/Screenshots/` into
    #     `results/<runId>_shots/` since V3 and `tools/contact_sheet.py` renders
    #     whatever it finds, but nothing ever WROTE a file there - the only screenshot
    #     path in the game is the player's F1 key, so that tool's empty-state text
    #     ("no screenshots captured (the V4 capture verbs feed this)") has been the
    #     truth on every run to date;
    #   - every Parsek window's open flag is only ever written by a player click (the
    #     toolbar for the main window, then one button per sub-window), so an
    #     unattended run draws no window and a capture would photograph an empty scene.
    # CaptureScreenshot is TWO-PHASE (Unity writes the PNG at the end of a later frame,
    # so the head is held until the file exists at a stable size - which is what makes
    # the NEXT step ordered after the capture) but is deliberately NOT a
    # DEFERRED_SEAM_VERB: it rides the 60 s default budget, the EnterWatchMode shape,
    # because a capture that has not landed within a minute is broken and not slow.
    # UiAction is TWO-PHASE in exactly TWO of its six ops - `open` and `rect`, whose
    # read-back is only a statement about the game after a frame has been DRAWN (a window
    # can force-close itself on its first draw, and a GUILayout window's rect is resolved
    # during the draw) - and single-phase in `close` / `tab` / `complexity` / `describe`.
    # `complexity` only LOOKS deferred: the production setter queues the draw-visible
    # value and the applier then calls the production Update-latch, which is legitimate
    # because the seam pump runs in Update. Neither op joins DEFERRED_SEAM_VERBS: the
    # settle is one frame, so the 60 s default is the right bound.
    "CaptureScreenshot", "UiAction",
    # DumpGuiTree, the census's third verb. ADDITIVE (35 -> 36 implemented, reserved
    # unchanged at 5): the reserved envelope never carried a UI-introspection verb.
    # CaptureScreenshot gave a GUI review PIXELS; this gives it STRUCTURE, and the two
    # are driven as a PAIR under one label. The gap is not a preference: an IMGUI window
    # has no retained widget tree, no GameObject hierarchy and no accessibility surface,
    # so the only artefact of a window is the pixels it drew that frame - which cannot
    # say which rows a filter left visible, which control was disabled, what nests
    # inside what, or which tooltip a control published. GuiTreeRecorder records exactly
    # that for ONE Repaint pass and writes `Screenshots/<label>.gui.json`, which
    # ARTIFACT_SHOTS_SUFFIXES already harvests alongside the PNGs and
    # `tools/gui_tree_view.py` renders as boxes over the matching screenshot.
    # TWO-PHASE, and not optionally: arming asks for the NEXT Repaint pass, which the
    # recorder assembles and writes from the FOLLOWING LateUpdate, so a single-phase OK
    # would claim a file that does not exist - and the next step would not merely race
    # the write, it would change the very UI the pending capture is about to record.
    # NOT a DEFERRED_SEAM_VERB: it rides the 60 s default, behind the recorder's own
    # shorter 900-frame give-up (GuiTreeRecorder.ArmTimeoutFrames).
    "DumpGuiTree",
    # StockScreen. ADDITIVE (38 -> 39 implemented, reserved unchanged at 5): the GUI
    # census's route onto the STOCK KSP screens Parsek annotates (R&D, the Astronaut
    # Complex, Mission Control, Administration, a KSC facility menu, the launch-site
    # picker, the VAB and its crew panel). No UiAction op can reach them: UiAction drives
    # PARSEK's IMGUI windows, these are stock uGUI screens behind stock buildings. It
    # opens, selects and hovers through each screen's own entry point and presses no
    # stock action. Two-phase (the screen's own readiness signal plus a frame floor) on
    # the 60 s default budget, so NOT a DEFERRED_SEAM_VERB.
    "StockScreen",
    # The editor scene route (coverage wave 12, D14 scene-editor). ADDITIVE (39 -> 41
    # implemented, reserved unchanged at 5). DecideLoadRoute reaches only FLIGHT,
    # SPACECENTER and TRACKSTATION, so no run could stand in the VAB / SPH or launch from
    # there. GoToEditor clicks the building at the Space Center (the building's own
    # OnLeftClick, which saves persistent and loads the editor) and, with craft=, loads a
    # craft through the craft browser's own load; LaunchFromEditor presses the editor's
    # Launch button (EditorLogic.launchVessel). Both TWO-PHASE on the ExitToSpaceCenter
    # budget class (a scene change that parses no save off disk), so NOT
    # DEFERRED_SEAM_VERBS; their budgets ride DISPATCH_DEFERRAL_BUDGET_SECONDS.
    "GoToEditor", "LaunchFromEditor",
    # EvaGroundScience. ADDITIVE (41 -> 42 implemented, reserved unchanged at 5), the
    # EVA-family shape: the reserved envelope never carried an inventory verb. It drives
    # the stock EVA ground-science place (the inventory slot click, DeployInventoryItem,
    # plus one frame of the EVA jump key that confirms a placement) and pick-up (the
    # ground part's own Pick Up KSPEvent). Stock fires the onGroundSciencePartDeployed /
    # Removed events the recorder hooks; the seam fires none. Two-phase on a 120 s
    # budget (the EvaExit size), so NOT a DEFERRED_SEAM_VERB.
    "EvaGroundScience",
    # SafeWriteCrash. ADDITIVE (42 -> 43 implemented, reserved unchanged at 5): the D16
    # `safe-write` fault injection inside one boot. phase=arm arms FileIOUtils' one-shot
    # crash-after-temp hook on a committed recording's `.prec` and marks it dirty;
    # phase=coldreload runs the isolated-restore prep so the next LoadGame is a COLD load
    # (sidecars re-read, orphan sweep); phase=probe reports the sidecar digest, residue and
    # point count against the armed baseline. Single-phase on the default budget.
    "SafeWriteCrash",
    # SpinVessel. ADDITIVE (43 -> 44 implemented, reserved unchanged at 5): the D17
    # `persistent-rotation` host. Sets the active unpacked vessel spinning about its roll
    # axis (SAS off first) so a lane can put a rotating vessel on rails. Single-phase on
    # the default budget.
    "SpinVessel",
    # StashSlot. The SEVENTH strict PROMOTION out of RESERVED_SEAM_VERBS below (43 ->
    # 44 implemented, 5 -> 4 reserved), same shape as SealSlot: the wire token is
    # byte-identical and only the response changes, so no committed spec's bytes move.
    # It is the Recordings table's per-row Stash button
    # (UnfinishedFlightStashHandler.TryStash): open a stable separation leaf the default
    # Unfinished Flights predicate excluded (set ChildSlot.Stashed, demote the slot's
    # effective tip to CommittedProvisional) so it can be re-flown. `rp=` + `slot=`
    # only - SealSlot's slot-mode vocabulary verbatim (`target-arg-missing` /
    # `unknown-rp` / `unknown-slot`, all already mapped below); a handler refusal is
    # ERROR `stash-refused <handlerReason>`. SINGLE-PHASE with a read-back (the slot's
    # row reads as an Unfinished Flight), so it rides the 60 s default budget. Its
    # consumer is RF-20: the live re-fly of a focus slot that went EVA and re-boarded,
    # which ends Orbiting and is never an Unfinished Flight until stashed.
    "StashSlot",
    # The D18 player-action pair. ADDITIVE (44 -> 46 implemented, reserved unchanged at
    # 4): the reserved envelope never carried a spawn or a recovery verb. Both TWO-PHASE
    # on a 120 s budget (DISPATCH_DEFERRAL_BUDGET_SECONDS), so NOT DEFERRED_SEAM_VERBS.
    #   RealSpawn rec=<id> presses the Real Spawn Control row's "Warp" (Ready) for one
    #     recording through the button's own click body (SpawnControlUI.ExecuteRowWarp ->
    #     ParsekFlight.WarpToRecordingEnd) and answers OK `rec= pid= vessel= endUT=
    #     loaded=` once the playback loop has spawned the real vessel; `pid` is the handle
    #     a following SimulateStockSwitchClick / Recover consumes.
    #   Recover pid=<pid> invokes the flight scene's stock Recover button for the ACTIVE
    #     vessel (AltimeterSliderButtons.vesselRecoveryButton.onClick): stock fires
    #     OnVesselRecoveryRequested, saves, loads the Space Center and fires
    #     onVesselRecovered, and the verb answers OK `pid= vessel= scene= recovered=true`
    #     once it has observed that last event.
    "RealSpawn", "Recover",
    # ADDITIVE (46 -> 47 implemented, reserved unchanged at 4). TWO-PHASE, 120 s.
    #   TrackingStationRecover pid=<pid>, issued at the Space Center, recovers a vessel
    #     (usually NOT the active one) through the stock Tracking Station path: the
    #     building's own click, SpaceTracking.SetVessel, RecoverButton, the "Recover
    #     Vessel" confirm's own button (stock's OnRecoverConfirm fires onVesselRecovered
    #     with quick=false), the MissionRecoveryDialog's dismissal, then LeaveBtn; OK
    #     `pid= vessel= scene=SPACECENTER recovered=true quick=` once back at a settled
    #     Space Center.
    "TrackingStationRecover",
    # ADDITIVE (47 -> 48 implemented, reserved unchanged at 4). TWO-PHASE, 60 s.
    #   KscMarkerRecover pid=<pid>, issued at the Space Center, recovers a vessel landed
    #     or splashed on the home world through its stock KSCVesselMarker: the marker's
    #     own click (expand), then its RecoverButton; stock's KSCVesselMarkers.RecoverVessel
    #     fires onVesselRecovered with quick=false one frame later, with no confirm and
    #     no scene change. OK `pid= vessel= scene=SPACECENTER recovered=true quick=` once
    #     the recovery is observed and any MissionRecoveryDialog is closed.
    "KscMarkerRecover",
    # ADDITIVE (46 -> 47 implemented, reserved unchanged at 4). TWO-PHASE, 300 s, a
    # DEFERRED_SEAM_VERB.
    #   ReFlyRevert choice=discard|retry|cancel target=launch|prelaunch, issued in FLIGHT
    #     during a live Re-Fly session: the Esc menu's Revert. It opens the stock pause
    #     menu (PauseMenu.Display), presses Revert Flight and the stock Revert to Launch /
    #     Revert to VAB / SPH option (whose FlightDriver call RevertInterceptor's prefix
    #     blocks), then presses the chosen button of Parsek's Re-Fly revert dialog. OK
    #     once the outcome settled: Discard in the Space Center / editor after its load's
    #     OnLoad consumed the intent, Retry on a fresh session in FLIGHT, Cancel with the
    #     same session. Payload `choice= target= scene= session= rp= rpKept= slot=
    #     slotListed= unfinishedFlights= marker=`.
    "ReFlyRevert",
    # ADDITIVE (47 -> 48 implemented, reserved unchanged at 4). SINGLE-PHASE, default 60 s.
    #   RenameVessel name=<new name> [pid=<pid>], issued in FLIGHT: a player's accept in the
    #     stock rename dialog for one live vessel (the active one when pid= is absent). It
    #     invokes the private Vessel.onVesselRenameAccept(string, VesselType) by reflection
    #     with the vessel's own type, so Parsek's Harmony capture pair records the decision
    #     as for a player (vessel names, design-vessel-and-mission-names.md 15.3). OK
    #     `pid= old= new= type= active= changed= legs= decision= decisionName=`; `old` is
    #     the live stock name just before the accept, so a rename doubles as a read of it.
    #     2026-10-13 (no count change): `part=<part name> priority=<n>` drives the stock PART
    #     naming dialog's accept instead (Part.onVesselNamingAccept(string, VesselType, int)),
    #     which renames the vessel only when the part becomes its priority naming part; the
    #     OK payload adds `part= partId= priority= requested=`.
    "RenameVessel",
    # ADDITIVE (48 -> 50 implemented, reserved unchanged at 4), the vessel-names proof pair
    # (design-vessel-and-mission-names.md 15.3).
    #   PartAction button=undock|decouple|controlfrom|deploy|retract|startconverter|
    #     stopconverter|experiment|labprocess|labtransmit|inspect|radiatoron|radiatoroff|
    #     activate|explode|chute|runtest|transfer|servomax|servomin|rotoron|rotoroff|rotorbrake|
    #     breakpanel|breakwheel (stock's breakPanels() / DamageWheel(), the physics path's break;
    #     refusals deployable-not-found / wheel-not-found)|takedata|collectall (the EVA
    #     kerbal's "Take Data" on another vessel's experiment, ModuleScienceExperiment.
    #     CollectDataExternalEvent with the kerbal active; a container's "Collect All",
    #     ModuleScienceContainer.CollectAllAction on the active vessel; OK adds
    #     `dataBefore= dataAfter=`, ERROR science-not-moved when the receiver did not grow;
    #     refusals takedata-not-eva / takedata-needs-confirm / container-not-found /
    #     collect-not-active-vessel)
    #     [part=<part name>]
    #     [converter=<ConverterName>] [all=true] [pid=<pid>] [partPid=<part persistentId>]
    #     [resource=<R>] (transfer only: moves R from every other part of the vessel into
    #     the one named part, the vessel total unchanged; OK adds `resource= moved=
    #     sources= destBefore= destAfter= destMax=`; refusals
    #     resource-not-found / transfer-nothing-moved),
    #     [expectSnapshot=true|false rec=<recordingId> tolerance=<abs>] (inspect only), FLIGHT,
    #     SINGLE-PHASE, default 60 s: one
    #     button of one part's stock right-click menu (ModuleDockingNode.Undock,
    #     ModuleDecouplerBase.Decouple, ModuleCommand.MakeReference, ModuleAnimationGroup
    #     Deploy / Retract, BaseConverter Start / Stop, ModuleScienceExperiment.DeployExperiment,
    #     ModuleScienceLab.TransmitScience, ModuleActiveRadiator Activate / Shutdown,
    #     ModuleEngines Activate - "Activate Engine", no staging) pressed
    #     through its BaseEvent (a packed vessel included); labprocess is the
    #     results dialog's lab button, inspect presses nothing. OK `button= pid= part= partId=
    #     event= newPid= newName= vesselsBefore= vesselsAfter= activePid= activeName=
    #     converter= state= count= packed= warpIndex= warpRate= ut=`; all=true presses every
    #     candidate (not on undock / decouple / controlfrom). labprocess adds `labRoute= labValue=`
    #     (it writes the page's labValue itself and refuses a zero one before the send); inspect
    #     adds `snapshotMatch= snapshotMismatches=` (expectSnapshot=true compares the part's
    #     ModuleScienceLab with the recording's end snapshot).
    #   RevertToLaunch (no args), FLIGHT, TWO-PHASE, 180 s: stock's Revert to Launch outside a
    #     Re-Fly session (ReFlyRevert owns the in-session one), answered once the new flight is
    #     ready. OK `scene= activePid= activeName= situation=`.
    "PartAction",
    "RevertToLaunch",
    # ADDITIVE (50 -> 51 implemented, reserved unchanged at 4), the D4 `hysteresis` host.
    #   DriveVessel wheelThrottle=<-1..1, not 0> seconds=<game s, (0, 30]>, FLIGHT, TWO-PHASE,
    #     (or settleBelow=<m/s, (0, 0.1]> in place of wheelThrottle: wait, touching no
    #     control, until srfSpeed stayed below it for 0.5 game s; OK `settled=true
    #     gameSeconds= srfSpeed= situation=`, else ERROR drivevessel-did-not-settle),
    #     default 60 s: drives the active LANDED / SPLASHED vessel on its own wheel motors (a
    #     Vessel.OnFlyByWire wheelThrottle, Brakes released for the drive and restored after)
    #     until the game clock covered the span. OK only when the vessel really moved (max
    #     srfSpeed >= 0.5 m/s): `moved=true gameSeconds= maxSrfSpeed= pathMeters=
    #     displacementMeters= situation=`; otherwise ERROR drivevessel-did-not-move.
    #     Dock mode (2026-11-07): `untilDocked=true [maxSpeed=<m/s, (0, 1]>]` with
    #     wheelThrottle drives (throttle cut above maxSpeed, default 0.25) until stock couples
    #     one of the vessel's Ready docking ports (onPartCouple), then stops: OK `docked=true
    #     gameSeconds= maxSrfSpeed= pathMeters= dockUT= partnerPid= partnerName= activePid=
    #     activeName= activeParts=`; seconds spent with no couple is ERROR
    #     drivevessel-did-not-dock; no Ready port refuses no-docking-port.
    #     Crash mode (2026-11-16): `untilCrash=true` with wheelThrottle drives until the first
    #     stock part death (onPartDie, any vessel), then cuts the throttle: OK `crashed=true
    #     gameSeconds= maxSrfSpeed= impactSrfSpeed= pathMeters= crashUT= firstPart=
    #     firstPartVesselPid= ownPartsLost= otherPartsLost= activePid= activeName=` (OK even
    #     when the crash destroyed the driven vessel); no part death in the span is ERROR
    #     drivevessel-did-not-crash.
    "DriveVessel",
    # ADDITIVE (51 -> 52 implemented, reserved unchanged at 4), roadmap TC-1.
    #   ReadVesselResources (pid=<p>[,<p>...] | rec=<id>[,<id>...]) [resources=<R>[,<R>...]]
    #     [expect=<R>:<amount>[;...]] [tolerance=<abs>] [expectSnapshot=true|false], FLIGHT,
    #     Space Center or Tracking Station, SINGLE-PHASE, default 60 s, read-only: what is
    #     actually in the tanks of live vessels (live PartResources when loaded, proto part
    #     snapshots when not). `expect=` compares the SUM over the named vessels (the
    #     conservation check); `expectSnapshot=` each rec= vessel with its recording's end
    #     snapshot. OK `vessels= pids= names= loaded= parts= uidDigest= uidCollisions=
    #     missing= resources=`, `<R>= <R>Max=` per reported resource, `match= mismatches=
    #     snapshotMatch= snapshotMismatches=`. A rec= vessel that is not live is counted in
    #     `missing=` on an OK answer, a Parsek outcome a spec reds on, never a refusal.
    "ReadVesselResources",
    # ADDITIVE (52 -> 53 implemented, reserved unchanged at 4), the crew-across-vessels host.
    #   CrewTransfer kerbal=<full name> part=<runtime part name>, FLIGHT, TWO-PHASE, default
    #     60 s: a player's stock crew transfer between two crewed parts of the ACTIVE vessel
    #     (CrewTransfer.Create, then the transfer's own OnPartSelect on the destination). OK
    #     once stock dismissed it with the kerbal moved: `kerbal= pid= from= fromId= to= toId=
    #     crewFrom= crewTo=`.
    "CrewTransfer",
    # ADDITIVE (53 -> 54 implemented, reserved unchanged at 4), the GC-4 host.
    #   CycleVessel direction=next|prev [forceGhost=true|false], FLIGHT, SINGLE-PHASE,
    #     default 60 s: one press of stock's ] / [ vessel cycle through the cycle Prefix's own
    #     body after its key read (VesselCycleReFlySwitchPatch.RunCycle). OK `direction=
    #     outcome= detail= before= after= switched= candidates= candidatePids= ghostPids=
    #     ghostsDropped= refusedDropped= leftToStock= picked= stockWouldPick=
    #     stockWouldPickGhost= forceGhost= forceGhostPid=`.
    "CycleVessel",
    # ADDITIVE (54 -> 56 implemented, reserved unchanged at 4), the SEAT-1 host (owner ruling
    # 2026-10-24: a kerbal leaving an external command seat is an EVA, never an Undock).
    #   EvaSeatBoard (no args), FLIGHT, TWO-PHASE, default 60 s: the active EVA kerbal takes
    #     the nearest free external command seat within 10 m through stock's own
    #     KerbalEVA.BoardSeat. OK `kerbal= vesselPid= seatPart= seatId=` once seated, merged
    #     into the seat's vessel, that vessel active and Parsek quiescent for 10 polls.
    #   EvaSeatLeave (no args), FLIGHT, TWO-PHASE, default 60 s: the one seated kerbal of the
    #     active vessel leaves through stock's own KerbalEVA.OnDeboardSeat. OK `kerbal=
    #     kerbalPid= vehiclePid=` once the active vessel is that kerbal's EVA vessel, unseated.
    "EvaSeatBoard",
    "EvaSeatLeave",
    # ADDITIVE (56 -> 57 implemented, reserved unchanged at 4), the AJ-1 host (GC-13: the stock
    # alarm dialog's Jump bypassed every Parsek switch rule).
    #   AlarmJump vessel=<name>|pid=<pid> [jump=shown|always|never], FLIGHT, SINGLE-PHASE,
    #     default 60 s: a stock AlarmTypeRaw bound to the vessel is added, fired through stock's
    #     own TriggerAlarm (its message dialog spawns), and the dialog's Jump is pressed through
    #     stock's own OnJump, then the dialog is closed with Delete. OK `targetPid=
    #     targetIsGhost= targetLoaded= alarmId= stockWouldShowJump= jumpShown= decision= jump=
    #     pressed= before= after= switched= sceneLoadRequested= alarmRemoved=`.
    "AlarmJump",
    # ADDITIVE (57 -> 58 implemented, reserved unchanged at 4), the LS-1 host (todo
    # GC9-LAUNCH-SITE-CLEAR-RECOVERS-CLAIMED-VESSEL).
    #   LaunchSiteProbe, EDITOR (`[answer=abort|proceed]`) or SPACECENTER (`facility=VAB|SPH
    #     craft=<name> [answer=]`), TWO-PHASE, default 60 s: presses Launch on an OBSTRUCTED
    #     site through stock's own buttons (EditorLogic.launchVessel / the picker's Launch),
    #     reads stock's launch-site-clear dialog (TestWarning / LaunchSiteWarning), presses
    #     one of its buttons through the button's own callback and reports the facts. OK
    #     `path= site= dialog= buttons= proceedOffered= proceedInteractable= pressed= outcome=
    #     obstructingBefore= obstructingAfter=`; the lane judges them in its log contract.
    "LaunchSiteProbe",
    # ADDITIVE (58 -> 59 implemented, reserved unchanged at 4), the scripted campaign
    # program's CS-0 host.
    #   NewGame mode=<SCIENCE_SANDBOX|CAREER|SANDBOX> preset=<Easy|Normal|Moderate|Hard>
    #     save=<${runSave}>, Space Center only, TWO-PHASE, 300 s: replaces the loaded save with
    #     a GENUINE stock new game under the same name (quit to the main menu, delete the save
    #     keeping Ships/, GamePersistence.CreateNewGame + onGameNewStart + Game.Start). OK
    #     `mode= preset= save= scene= seed=` plus `funds= science= rep=` where the mode keeps
    #     them, once the Space Center settled on the new game with ParsekScenario loaded.
    "NewGame",
    # ADDITIVE (59 -> 60 implemented, reserved unchanged at 4), the FLG-1 host (a recorded flag
    # pick-up replayed after a rewind).
    #   PickUpFlag (no args), FLIGHT, TWO-PHASE, default 60 s: the active EVA kerbal takes down
    #     the nearest loaded real flag (not a ghost map vessel) within 5 m through stock's own
    #     FlagSite.PickUp, so Parsek's FlagPickUpCapturePatch runs as for a player. OK `flag=
    #     flagPid= kerbal= dist= fires=` once the flag vessel is gone and the scene settled.
    "PickUpFlag",
    # The map-geometry pair. ADDITIVE (60 -> 62 implemented, reserved unchanged at 4): the
    # map / Tracking Station picture instrument (docs/dev/design-map-geometry-dump.md).
    #   DumpMapGeometry label=<label>, FLIGHT with the map open or TRACKSTATION, TWO-PHASE,
    #     default 60 s: writes `Screenshots/<label>.map.json` (schema parsek-map-geometry/1)
    #     at the end of one rendered frame - the drawn vertices of every ghost orbit line,
    #     polyline leg, forward arc and route leg, every body and the camera - which
    #     ARTIFACT_SHOTS_SUFFIXES harvests beside the PNG of the same label. Read-only and
    #     independent of mapRenderTracing. OK `label= path= scene= bytes= frame= ghosts=
    #     lines= points= truncated=`.
    #   MapCamera focus=<body> [pitch=<deg>] [heading=<deg>] [distance=<m>] [hold=<s>],
    #     same scenes, TWO-PHASE, default 60 s: points the stock PlanetariumCamera at a body
    #     (pitch 90 = straight down, 0 = edge-on) and answers once the camera settled plus
    #     `hold` real seconds (0..10, default 0: stock's orbit-line fade takes about 4 s),
    #     with the applied values and whether stock clamped them. OK `focus= pitch=
    #     heading= distance= pitchClamped= distanceClamped= frames= hold=`.
    "DumpMapGeometry", "MapCamera",
    # ADDITIVE (62 -> 63 implemented, reserved unchanged at 4), the part ghost parity tool
    # (docs/dev/design-part-ghost-parity.md section 7).
    #   PartParitySweep label=<label> [op=reset|run] [filter=] [source=] [skins=] [states=]
    #     [contexts=] [views=] [tile=] [shard=k/n] [limit=] [controls=] [maxSeconds=60..480],
    #     FLIGHT with an orbiting active vessel (an air run, contexts=air: a host at the
    #     pad), TWO-PHASE, 540 s: one time-boxed step of the sweep (real
    #     one-part vessels spawned co-orbital, each beside its ghost, photographed and
    #     removed; files under <KSP root>/parsek-partparity/<label>/). OK `label= done= next=
    #     cases= complete= crashed= setupFaults= controls= wall= hostDamaged= hostDamage=`.
    "PartParitySweep",
    # ADDITIVE (63 -> 64 implemented, reserved unchanged at 4), the flight Esc-menu "Quit to
    # Main Menu" (stock saveAndExit(MAINMENU): confirm-exit, save, LoadScene(MAINMENU)).
    #   ExitToMainMenu, FLIGHT, TWO-PHASE, 120 s: refused `dialog-required variant=` when a
    #     merge modal would block the exit (a live Re-Fly, auto-merge off, an armed switch
    #     segment session); otherwise the prefix commits a live or pending tree without the
    #     dialog. OK `scene=MAINMENU persisted=true` once the main menu held for the NewGame
    #     settle polls. The next boot step is `LoadGame`, which runs from the main menu.
    "ExitToMainMenu",
    # ADDITIVE (64 -> 65 implemented, reserved unchanged at 4), the EVA-17 host (a live
    # jetpack flight recorded and replayed after a rewind).
    #   EvaMove mode=jetpack|walk dir=forward|back|left|right|up|down seconds=<0.1..30>
    #     [stow=true|false], FLIGHT, TWO-PHASE, 90 s: drives the active EVA kerbal with the
    #     player's own movement input (the jetpack deployed through stock's ToggleJetpack
    #     first) for `seconds` game seconds, the direction frozen in world space at the arm;
    #     up / down and stow are jetpack only. OK `kerbal= evaPid= mode= dir= seconds=
    #     startUT= endUT= effect= deployed= refPid= refDistStart= refDistEnd= refSpeed=` once
    #     the input was released, a requested stow took and the scene settled.
    "EvaMove",
    # ADDITIVE (65 -> 66 implemented, reserved unchanged at 4), the FW-1 host (the far
    # watch: a camera drone beside the player's ship, design-far-watch.md 17.4).
    #   FarWatch op=start (index=<n> | tree=<id|handle>) [mode=follow|hold], FLIGHT,
    #     TWO-PHASE, 120 s: OK `state=Following dronePid= shipPid= ghostIndex= mode=
    #     lastEnd=` once the drone is the active vessel; ERROR `far-watch-ended:<reason>`
    #     when the watch ended first. `op=stop` answers OK once it is back to Idle,
    #     `op=status` at once. While a watch runs every other state-mutating verb but a
    #     SaveGame to a residual name, WarpToUT, AlarmJump and EnterMapView / ExitMapView is
    #     REJECTED `far-watch-active`.
    "FarWatch",
    # ADDITIVE (66 -> 68 implemented, reserved unchanged at 4), the Tracking Station route:
    # the IN-SESSION Space Center <-> Tracking Station scene change a player makes, which
    # `LoadGame scene=trackstation` (a cold save load) cannot reach. Both no-arg,
    # TWO-PHASE, 120 s, each pressing one stock control once it is usable:
    #   GoToTrackingStation, at the Space Center: the building click
    #     (SpaceCenterBuilding.OnLeftClick -> TrackingStationBuilding.OnClicked: save
    #     persistent, load TRACKSTATION). OK `scene=TRACKSTATION introDismissed=` once the
    #     Tracking Station drew its settle frames (a new-game intro closed through its own
    #     button first).
    #   LeaveTrackingStation, in the Tracking Station: the Leave button
    #     (SpaceTracking.BtnOnClick_LeaveTrackingStation: save persistent, load
    #     SPACECENTER). OK `scene=SPACECENTER introDismissed=`.
    "GoToTrackingStation", "LeaveTrackingStation",
    # ADDITIVE (68 -> 69 implemented, reserved unchanged at 4), the leak soak's reading:
    #   MemoryProbe label=<l> [collect=true|false], any scene with a loaded game, TWO-PHASE
    #     with collect=true (the default: a full GC, Resources.UnloadUnusedAssets and a few
    #     settle frames first), single-phase with collect=false. Logs ONE line
    #     `memprobe label=<l> collect=<b> k=v ... elapsed=<s>s` (soakcheck.METRIC_KEYS);
    #     OK `label=` plus a few key numbers. Non-mutating (NonMutatingVerbs).
    "MemoryProbe",
    # ADDITIVE (69 -> 70 implemented, reserved unchanged at 4), a rescue lane's setup:
    #   PlaceBeside targetPid=<pid> | crew=<full kerbal name> distance=<m>, FLIGHT,
    #     SINGLE-PHASE: the active vessel put in orbit `distance` metres ahead of the target
    #     through stock's own Rendezvous cheat (FlightGlobals.SetShipOrbitRendezvous). OK
    #     `pid= targetPid= target= distance= ut= settleUT=`; world-mutating.
    "PlaceBeside",
    # ADDITIVE (70 -> 71 implemented, reserved unchanged at 4), Mission Rewatch step 1
    # (docs/dev/design-mission-rewatch.md 8, lane MRW-1):
    #   Rewatch op=start tree=<id|first|latest|name:x>, SPACECENTER, TWO-PHASE, 240 s (it
    #     crosses the rewind's load and the flight start): OK `state=Watching mission=<treeId>
    #     member=<recordingId> startUT=<root start UT>` once the far watch adopted the drone;
    #     ERROR `entry-refused:<token>`, `rewatch-aborted`; REJECTED `rewatch-active`,
    #     `rewatch-wrong-scene` and the tree-handle refusals. `op=stop` (the visit's flight,
    #     TWO-PHASE) answers OK `state=Idle scene=SPACECENTER restored=<n> deleted=<m>
    #     verified=<bool>` once the cold return's Space Center settled; `op=status` at once;
    #     `op=abandon` (test-only) answers OK, then the game quits mid-rewatch.
    "Rewatch",
)

# The M-A7 export verb, named once. Referenced by the verb/block coupling rule in
# `validate_spec`, which is the only place a verb SPELLING has to agree with an
# expectations-block name.
RENDER_MANIFEST_EXPORT_VERB = "ExportRenderManifest"

# The remaining FOUR stay RESERVED (SimulateStockSwitchClick left this set in R12;
# MissionConfig left it for the arrival-validation lane; StartLoopPlayback and
# EnterWatchMode left it for the player-workflow lane; SealSlot and RouteCommand left
# it for the logistics lane; StashSlot left it for the live EVA re-fly lane RF-20).
# Two deliberate hold-outs, each with a reason rather than a backlog position:
#   StopPlayback  - teardown is FlushAndQuit's job, so a stop verb would be a second,
#                   weaker owner of it.
#   FlySlot       - its mechanism is ALREADY driveable under a different name
#                   (InvokeRewind, the re-fly). A second spelling would make the wire
#                   token ambiguous about which half of the timeline machinery a spec
#                   exercised - the same argument that kept InvokeRewindToLaunch a
#                   separate verb rather than an InvokeRewind mode.
RESERVED_SEAM_VERBS: Tuple[str, ...] = (
    "StopPlayback", "FlySlot",
    "CrashAfterJournalPhase", "RunInvariantReport",
)

# Harness-owned, fixed Tier-C anomaly token set (design verifier 6 / N2). A
# scenario only ADDS known-benign exceptions via `allowedAnomalies`; it never
# redefines this set. Every token here is LIVE: some production `EmitAnomaly` call
# site raises it (pinned by AnomalyGroundTruthEnumerationTests).
#
# DEAD-TOKEN REMOVAL (2026-07-29). `icon-jump` used to sit in this tuple and was
# raised by NOTHING - the probe raises the icon-teleport family with
# `reason=icon-teleport` (MapRenderProbe.cs), so the token could never fire. It is
# RETIRED to ANOMALY_TOKENS_DEAD below. The removal changes no verdict by
# construction (a token no producer raises cannot be a hit), and it stops the
# gated set advertising coverage it does not have.
#
# DRIFT CLOSED (2026-08-04, the calibration sweep). The seven defect-signal reasons
# below are PROMOTED out of ANOMALY_REASONS_RAISED_UNGATED into this gate; only the
# two INSTRUMENT reasons stay report-only (rationale per token on that tuple). What
# the promotion is measured on - it is a calibration decision, not a rename:
#   * FIVE V1-map-dwell-mun-orbit real-geometry dwells, each ~130 nonzero-ghost probe
#     frames: runs 2026-07-30_1955, 2026-07-30_2023, the 2026-08-01 fix flight,
#     2026-08-02_1046, and a fresh 2026-08-04_1250_a2 (399 probe summaries /
#     130 nonzero-ghost frames / ZERO `phase=Anomaly` lines). V1 is the calibration
#     instrument this gate was explicitly deferred to.
#   * FRESH S1.4 / S1.6 / S1.7 readings 2026-08-04: probe exercised, silent.
#   * 155 tracer-on historical runs with ZERO raises of any of the seven.
#   * Every raise site is probe- or shadow-spine-gated (verified in the C# source),
#     so a raise needs the tracer armed AND the probe actually sampling.
# BLAST RADIUS is bounded and named. AS OF THE 2026-08-04 PROMOTION that was
# S1.4 / S1.6 / S1.7 / V1; the V-lane program has since widened it to ELEVEN specs,
# and the count is the thing that goes stale, so re-derive it rather than trusting
# this list: `grep -l mapRenderTracing harness/scenarios/*.toml`. At 2026-08-09 that
# is S1.4, S1.6, S1.7, V1, V2, V4, V5, V6M, V6T, V7M, V7T - and every one of them
# declares `allowedAnomalies = []`, which is the property this paragraph actually
# depends on (a widened gate can only red a spec that budgets nothing). The RED
# DIRECTION of this gate is already live-proven - `line-blink` red'd V1
# `PARSEK-FAIL(anomaly)` on 2026-07-30, and `icon-off-orbit` reds V7T on every
# flight - so promotion buys real coverage, not a decorative widening.
#
# ORDERING IS A CONTRACT: hits come back in THIS tuple's order (grep_anomaly_tokens),
# so the original six stay first and the seven promoted follow. Do not re-sort.
ANOMALY_TOKENS: Tuple[str, ...] = (
    "line-blink", "parity-drift", "decision-vs-truth",
    "polyline-orbit-overlap", "rigid-seam-tangent-discontinuity", "ledger-vs-truth",
    # Promoted 2026-08-04 (see the calibration evidence above).
    "icon-teleport", "icon-off-orbit", "gap-vs-retire", "decision-vs-old-truth",
    "clock-not-ready", "retire-not-held", "anchor-resolve-fail",
    # Gated at birth 2026-08-07 (flight-arrival lane): the FLIGHT-scene
    # loop-seam teleport instrument (GhostRenderTrace.EmitAnomaly, raised from
    # ParsekFlightGhostPositioner.TrackLoopSeamTeleport at orbit-segment changes, faithful
    # AND re-aimed members). Calibration is the pure predicate itself
    # (IsLoopSeamTeleport, unit-tested against the two measured populations:
    # healthy seams 7-10 km vs the 49-88 THOUSAND km re-aim defect class,
    # floor 1,000 km, warp-scaled expected-motion term, epoch-shift /
    # stale-prev / floating-origin suppressions). ghostRenderTracing-gated,
    # so only specs that arm that tracer can raise it; the V3 flight lanes
    # arm the faithful baseline on allowedAnomalies=[] and the re-aim
    # reproduction on an explicit documented tolerance + required token.
    "loop-seam-teleport",
)

# GROUND TRUTH: every `reason=` token the mod raises from PRODUCTION code (outside
# `Source/Parsek/InGameTests/`) that ANOMALY_TOKENS does not gate. Each entry is
# (reason, producer file:line) where the producer is the DECISION site - for a
# cutover-hardening raise (of the two left, `factory-parity`) that is the guard
# site, which calls a thin once-per-event MapRenderTrace wrapper that calls
# EmitAnomaly, so the emitted line is shaped exactly like a direct raise.
#
# This tuple is pinned against the C# source by AnomalyGroundTruthEnumerationTests:
# that test walks every EmitAnomaly call site under Source/Parsek (excluding
# InGameTests/), resolves the reason argument by position for both tracer
# signatures, and requires the derived set to partition EXACTLY into ANOMALY_TOKENS
# plus this tuple. A new raise site that nobody gates therefore reds the harness
# suite instead of quietly widening the fail-open.
#
# After the 2026-08-04 promotion this is no longer a backlog: it is the settled
# INSTRUMENT list. Both survivors are kept report-only DELIBERATELY, with a reason
# each, because a raise from either is not a rendered defect:
#
#   * `unaccounted-drawn-recording` is the S0 polyline-COVERAGE instrument (named as
#     such in .claude/CLAUDE.md's GhostTrajectoryPolylineRenderer entry - "the cheap
#     coverage proof"). It raises when a DRAWN recording is unaccounted for by the
#     coverage walk, i.e. it reports an instrumentation-completeness gap, not a
#     wrong pixel. Gating it would turn a hole in the coverage probe into a scenario
#     red, which inverts what the instrument is for.
#   * `factory-parity` is a shadow-comparator parity probe on ShadowRenderDriver:
#     the compared factory NEVER drives a draw. A disagreement is diagnostic
#     evidence for the render cutover, not a user-visible defect, so a raise should
#     inform the cutover rather than fail the flight that observed it.
#   * `seam-endpoint-outside-soi` is the ENCOUNTER-GEOMETRY instrument, and it is
#     here for the OPPOSITE reason to the two above: not because a raise would be
#     uninteresting, but because its evidence is not yet complete. It measures the
#     RENDERED conic at a recorded cross-body SOI handoff against the destination
#     body's sphere (pure core `Parsek.MapRender.SeamEndpointOracle`; raises on
#     ratio > 1.005, calibrated between two MEASURED populations - the S1.8 healthy
#     seam continuity at 1.2e-4 / 1.5e-4 of the crossed sphere against a 25 km pin,
#     and the 2026-06-15 looped-re-aim defect at 1.027 / 1.043).
#     UPDATED 2026-08-09 - IT HAS NOW FLOWN. The line above used to read "it has
#     NEVER FLOWN"; the seam-endpoint census re-flew the five V-lanes and TWO of
#     them exercised the lens on real geometry - V4 on the Sun->Duna arrival seam
#     and V7M on Kerbin->Minmus, both `evaluated=1 outsideSoi=0` (inside the
#     sphere), each reproduced bit-identically on three consecutive flights, with
#     ZERO raises across all five. So the "stays SILENT on real geometry" reading
#     that every token promoted on 2026-08-04 earned its gate from now EXISTS here
#     too, and this entry is no longer blocked on the lens being unflown.
#     WHAT STILL BLOCKS PROMOTION. Three blockers were recorded here; the Eve
#     lanes (2026-08-11, branch eve-loop-lanes) MEASURED the first two, and the
#     measurement is what now blocks gating, harder than the ignorance did:
#     (1) ~~The RAISE has never fired~~ MEASURED: the raise fired for the first
#     time on V8-eve-player-loop (ratio 4.6216, Sun->Eve, reproduced
#     bit-identically on five consecutive runs) - and the route was an ENGAGED
#     unit whose cycle-0 window TILT-DECLINED to a faithful window, i.e. a
#     genuine missing-encounter rendering (the 2026-06-15 defect class; see
#     that todo entry's first-raise paragraph). The detection path works.
#     (2) ~~The benign FAITHFUL-interplanetary population is unmeasured~~
#     MEASURED AND PINNED on V8F-eve-loop-faithful: a deliberate
#     forceFaithfulLoopPlayback loop raises five times per run - four Sun->Eve
#     arrival seams (one per self-overlap instance, ratios 52.70 / 47.51 /
#     138.21 / 203.20) plus a Kerbin->Mun TRANSIT seam (4.80; a moon encounter
#     recorded inside the span does not recur at shifted epochs - a benign
#     shape this entry had not catalogued). V8F REQUIRES outsideSoi=[1-9]:
#     on that lane the raise IS the designed reading.
#     THE CALIBRATION FACT THAT NOW BLOCKS GATING OUTRIGHT: the benign ratios
#     (4.80-203.2) STRADDLE the defect reading (4.6216). Ratio cannot separate
#     the populations; any gate must discriminate on unit MODE and seed
#     provenance (engaged-with-declined-window vs deliberate-faithful vs
#     re-aimed), which the raise line only carries as context fields today.
#     (3) UNCHANGED: the RE-TIMED re-aimed population (the F2 parking-departure
#     path searches transfer times around the geometric Hohmann time, NOT the
#     recorded tof - the s15 fixture's recorded tof is ~1.44x Hohmann - and
#     trims the render span to the new EARLIER arrival, so measuring at the
#     recorded seam is WRONG, not merely uncalibrated). The C# capture REFUSES
#     that sample (`skip.reaimed-seam-instant-unknown`, keyed on the driven
#     seed's own end disagreeing with the recorded seam); the parking path is
#     still exercised by NO committed lane, so nothing has flown it either way.
#     mapRenderTracing-gated, so only specs that arm that tracer can raise it.
#
# Promoting any of them later needs the same thing the seven needed: a measurement
# that it stays silent on real geometry, plus a reason to call a raise a defect.
ANOMALY_REASONS_RAISED_UNGATED: Tuple[Tuple[str, str], ...] = (
    ("unaccounted-drawn-recording", "Source/Parsek/MapRender/MapRenderProbe.cs:544"),
    # Both pointers moved with the M-A7 recorder hooks landing above them in the same
    # two files. Nothing about either instrument changed: this is the pointer-rot the
    # gate below exists to catch, re-derived from the source rather than nudged.
    #
    # The two rows are pinned by DIFFERENT rules, and the difference is the whole
    # reason the gate carries a `wrapper_routed_pointer` exemption (test_hlib.py,
    # `test_the_ungated_list_is_the_settled_instrument_set`):
    #   * `seam-endpoint-outside-soi` names the EmitAnomaly call the C# scan finds,
    #     so the gate checks it against the scan directly.
    #   * `factory-parity` reaches EmitAnomaly through a thin MapRenderTrace wrapper
    #     (EmitFactoryParity), which the scan does not attribute to this reason. Its
    #     pointer is therefore the DECISION SITE, per that convention: the
    #     `if (!result.IsMatch)` guard inside ShadowRenderDriver.AssertFactoryParity,
    #     which is where the raise is decided. It is NOT the wrapper call's own line
    #     and is not derived by shifting the previous number - read the guard out of
    #     the source when re-pinning it.
    #
    # The seam pointer moved AGAIN, 2303 -> 2361, on 2026-08-28: the line-blink
    # TracedPath-handoff exemption (V15M-LINEBLINK-IS-TRACEDPATH-HANDOFF-CADENCE)
    # landed above it in the same file. Nothing about the seam instrument changed;
    # the new number was re-derived from the scan, not shifted by arithmetic.
    # It moved 2376 -> 2445 on 2026-11-22: the faithful-seed PhaseLock tolerance
    # (todo SEAM-ENDPOINT-LENS-FORBID-ON-PHASE-LOCKED-MOON-LOOPS) landed above it.
    ("factory-parity", "Source/Parsek/MapRender/ShadowRenderDriver.cs:737"),
    ("seam-endpoint-outside-soi", "Source/Parsek/MapRender/MapRenderProbe.cs:2506"),
)

# RETIRED tokens: gated once, raised by nothing, REMOVED from ANOMALY_TOKENS
# (2026-07-29). Kept as a named constant for two reasons, both mechanical: the
# source-derived enumeration asserts each entry is still raised by NO producer (so
# a token that gains a producer stops being dead and has to be re-decided rather
# than silently staying out of the gate), and spec validation warns on an
# `allowedAnomalies` entry naming one (declaring a tolerance for a token the sweep
# cannot raise is inert, and the author should know).
#
# INVARIANT: this tuple and ANOMALY_TOKENS are DISJOINT. A dead token is retired
# FROM the gated set, never carried inside it.
ANOMALY_TOKENS_DEAD: Tuple[str, ...] = ("icon-jump",)

# Both tracers build their Tier-C line the same way: MapRenderTrace.EmitAnomaly ->
# EmitRaw(phase "Anomaly", "reason=" + Token(reason) + " " + details) and
# LedgerTrace.FormatAnomaly -> "phase=Anomaly ... reason=" + Token(reason). So an
# anomaly RAISE is identified by the phase marker plus the reason field - never by
# the bare token appearing somewhere in KSP.log.
ANOMALY_LINE_PHASE: str = "phase=Anomaly"
_ANOMALY_REASON_RE = re.compile(r"\breason=([^\s]+)")

# Log-validator rule codes (consumed contract, design verifier 4).
LOGVALIDATE_MARKER_PAIRING_RULES: Tuple[str, ...] = (
    "SES-000", "SES-001", "REC-001", "REC-003",
)
LOGVALIDATE_RECORDING_RULES: Tuple[str, ...] = ("REC-001", "REC-003")
# The one rule a live-recording run whose recording legitimately ends in the
# background suppresses (`[expectations] recordingEndsInBackground = true`).
LOGVALIDATE_RECORDING_STOP_RULE: str = "REC-003"
RECORDING_ENDS_IN_BACKGROUND_KEY: str = "recordingEndsInBackground"
LOGVALIDATE_ALWAYS_MANDATORY: Tuple[str, ...] = ("FMT-001", "FMT-002", "WRN-001")

# The seam's own fallback deferral ceiling (design S8). Spec validation caps a
# deferred-step budget at 60s BELOW this so the harness step-wait can always
# clear the seam's deferral window with margin.
SEAM_FALLBACK_DEFERRAL_SECONDS = 600
MAX_DEFERRED_STEP_BUDGET_SECONDS = 540
STEP_WAIT_MARGIN_SECONDS = 60

# Deferred (long-running) seam verbs whose per-step budget the 540s cap governs.
# M-C1 added InvokeRewind and TimeJump: the two two-phase verbs whose per-step budget
# the 540s cap + step-wait margin must govern. AnswerMergeDialog and KscAction are
# bounded-wait but complete quickly, so they ride the ordinary per-verb deferral budget
# and are NOT deferred here (design-autotest-seam-verbs-c1.md, hlib companion changes).
# EVA-4 added EvaChuteDeploy: its awaitDown stage holds the FIFO head through the kerbal's
# WHOLE chuted descent (minutes of real time at 1x), so it is genuinely long-running and the
# 540 s cap + step-wait margin must govern its per-step budget like the other four.
# R12 added NEITHER of its two verbs, deliberately. ExitToSpaceCenter IS two-phase (its
# terminal is deferred until SPACECENTER settles), but it sits in the AnswerMergeDialog
# class, not the LoadGame class: it drives a scene exit and completes as soon as that
# settles, so its C# budget is 120 s and it rides DISPATCH_DEFERRAL_BUDGET_SECONDS below.
# Membership here is about the 540 s CAP governing a spec-declared budget, not about being
# two-phase. SimulateStockSwitchClick is not a member either: its map site is single-phase,
# and its ts / ksc sites (two-phase, a stock Fly into a FLIGHT load) ride the per-verb
# 300 s row in DISPATCH_DEFERRAL_BUDGET_SECONDS below, under the cap.
# The player-workflow lane added StartLoopPlayback for the same reason M-C1 added
# TimeJump: it is a two-phase forward CLOCK jump (to the looped mission's next
# faithful departure, which can be tens of millions of seconds ahead), so the 540 s
# cap + step-wait margin must govern any budget a spec declares for it. Its sibling
# EnterWatchMode is deliberately ABSENT: it IS two-phase, but its completion is a
# camera read-back that lands within a frame or two, so it rides the plain 60 s
# default like KscAction.
# InvokeRewindToLaunch joins for InvokeRewind's reason VERBATIM: it is the same
# quicksave-copy + scene-reload shape, so its terminal is gated on a whole world load
# settling (here into SPACECENTER rather than back into FLIGHT), and the 540 s cap +
# step-wait margin must govern any budget a spec declares for it. Membership here is
# about that CAP, not about being two-phase - ExitToSpaceCenter is two-phase and
# deliberately absent, because a scene EXIT settles where a scene RELOAD does not.
#
# WarpToUT joins for a reason of its OWN, and not TimeJump's: TimeJump is here because
# its jump is instantaneous and only the spawn-queue settle is watched, while WarpToUT's
# completion watches a clock that advances in REAL time whenever stock clamps the ladder
# (a vessel under drag inside the atmosphere is pinned to 1x). Its 540 s budget - this
# module's own MAX_DEFERRED_STEP_BUDGET_SECONDS - must be out-waited by the harness
# step-wait, which is what puts it at the cap rather than under it.
#
# ReFlyRevert joins for InvokeRewindToLaunch's reason: its Discard is the same
# quicksave-copy + GamePersistence.LoadGame + scene load (into the Space Center or the
# editor) and its Retry is InvokeRewind's flight reload, so its terminal is gated on a
# whole world load settling and its 300 s budget sits under the cap.
#
# NewGame joins for LoadGame's reason: its terminal is gated on two scene loads and a save
# written by CreateNewGame then re-read by the Space Center bootstrap, a whole world load,
# and its 300 s budget sits under the cap.
#
# PartParitySweep joins for WarpToUT's reason: one step holds the FIFO head for minutes of
# real time (waves of spawns, settles, renders and removals until its maxSeconds time box,
# at most 480 s, ends), so its 540 s budget sits AT the cap and a spec's step budget must
# stay under it (design-part-ghost-parity.md section 7).
DEFERRED_SEAM_VERBS: Tuple[str, ...] = ("RunTests", "LoadGame", "InvokeRewind", "TimeJump",
                                        "EvaChuteDeploy", "StartLoopPlayback",
                                        "InvokeRewindToLaunch", "WarpToUT", "ReFlyRevert",
                                        "NewGame", "PartParitySweep")

# Per-verb seam-side DISPATCH deferral budgets (seconds), mirroring the C#
# DeferralBudget.BudgetSeconds table (TestCommands/TestCommandDispatcher.cs). A verb
# that is NOT a two-phase DEFERRED_SEAM_VERB still parks at the seam FIFO head up to
# its OWN dispatch deferral budget before the seam self-emits a TIMEOUT terminal
# (classified retryable driver-INVALID). If the harness step-wait for such a verb is
# only the bare per-step budget it can KILL a genuinely-deferring verb BEFORE the seam
# surfaces that TIMEOUT (M-A5 integration item 3): AnswerMergeDialog (60s dialog wait)
# and KscAction (60s career-ready wait) are the motivating cases -- deliberately NOT
# two-phase-deferred (they complete quickly once ready), but their nonzero deferral
# budget must be out-waited + margin so the seam's own verdict is OBSERVED, not
# pre-empted. Unlisted verbs ride DISPATCH_DEFERRAL_DEFAULT_SECONDS (the C# default,
# 60s). RunTests is scenario-budget-authoritative and is handled by the deferred
# branch; it is intentionally absent here.
DISPATCH_DEFERRAL_DEFAULT_SECONDS = 60.0
DISPATCH_DEFERRAL_BUDGET_SECONDS: Dict[str, float] = {
    "LoadGame": 300.0,
    "StartRecording": 180.0,
    "InvokeRewind": 300.0,
    # Mirrors DeferralBudget.AnswerMergeDialogSeconds, MEASURED (859 runs, 2026-09-10 to
    # 2026-10-05): OK max 7.2 s (n=65); 60 s is twice the C# re-fly resume-settle
    # fallback (30 s) that spends the front of the budget before the driven exit.
    "AnswerMergeDialog": 60.0,
    "TimeJump": 120.0,
    # WarpToUT, mirroring DeferralBudget.WarpToUTSeconds. NOT sized like TimeJump: an
    # epoch shift is instant, but a warp costs whatever stock's clamps allow, and a
    # clamped atmospheric descent costs REAL time one-for-one. 540 is this module's own
    # MAX_DEFERRED_STEP_BUDGET_SECONDS, and it is MEASURED: RF-12W's first reading run
    # covered 270 game-seconds in 73 real seconds above ~30 km and then ran the rest of
    # the descent at 1x when stock's altitude ceiling dropped to rate index 0.
    "WarpToUT": 540.0,
    "KscAction": 60.0,
    # M-C2 EVA verbs (F5): each per-verb DeferralBudget governs BOTH the head-defer AND the
    # two-phase completion wait (there is ONE C# budget per verb). Without these the harness
    # step-wait would ride the 60s default + margin and could KILL a genuinely-deferring
    # PlantFlag (180s) at ~120s, converting a retryable seam TIMEOUT into a terminal KILLED.
    # None is a DEFERRED_SEAM_VERB (all under the 540s cap); they ride this per-verb dict like
    # AnswerMergeDialog / KscAction.
    "EvaExit": 120.0,
    "PlantFlag": 180.0,
    "EvaBoard": 120.0,
    # EVA-4. Unlike the three above this one IS a DEFERRED_SEAM_VERB: its awaitDown
    # stage holds the head through the kerbal's whole chuted descent (~5-6 m/s under
    # the full stock EVA canopy). 420 s covers a ~2 km opening altitude with margin and
    # stays under the 540 s cap.
    "EvaChuteDeploy": 420.0,
    # Coverage wave 10, mirroring DeferralBudget.EvaGroundScienceSeconds: one action
    # (step / take / place / pickup) per command. MEASURED (859 runs, 2026-09-10 to
    # 2026-10-05): OK max 5.5 s (n=412); 60 s because the place ladder counts frames
    # (about 1,000 worst case, inside 60 s down to ~17 fps); every timeout in the
    # corpus waited the full old 120 s and none was a slow success.
    "EvaGroundScience": 60.0,
    # R12. ExitToSpaceCenter mirrors the C# ExitToSpaceCenterSeconds = 120.0, sized for
    # a driven scene exit and its settle rather than like LoadGame, which additionally
    # parses a cold save off disk. Without the row the harness step-wait would ride the 60 s default + margin
    # and could KILL a healthy KSC bootstrap - which re-reads persistent.sfs and runs
    # SetProtoModules -> the pending-tree auto-commit - at ~120 s, converting a retryable
    # seam TIMEOUT into a terminal KILLED.
    "ExitToSpaceCenter": 120.0,
    # ExitToMainMenu mirrors the C# ExitToMainMenuSeconds = 120.0: the ExitToSpaceCenter
    # size, a driven scene exit whose settle is the game unload rather than a save parse.
    "ExitToMainMenu": 120.0,
    # SimulateStockSwitchClick mirrors the C# SimulateStockSwitchClickSeconds = 300.0 (one
    # budget per verb). Its ts / ksc sites press a stock Fly that saves persistent and loads
    # FLIGHT from it, then wait for Parsek's consume to spend the intent: the LoadGame class.
    # The map site is single-phase, so for it the row only bounds the not-in-flight DEFER.
    "SimulateStockSwitchClick": 300.0,
    # Player-workflow lane. StartLoopPlayback mirrors the C#
    # StartLoopPlaybackSeconds = 120.0, sized like TimeJump because it IS the same
    # instantaneous clock set (Planetarium.SetUniversalTime via
    # TimeJumpManager.ExecuteForwardJump) plus the spawn-queue settle. Its sibling
    # EnterWatchMode is deliberately ABSENT: the C# verb rides DefaultSeconds (60 s)
    # because its completion is a camera read-back, so the default row here is
    # already correct.
    "StartLoopPlayback": 120.0,
    # Rewind-to-LAUNCH mirrors the C# InvokeRewind row (300 s) rather than the 120 s
    # scene-exit class, because it does what InvokeRewind does: copy a quicksave off
    # disk, tear the world down and load a cold save back in. Sizing it like
    # ExitToSpaceCenter would let the harness step-wait KILL a healthy SPACECENTER
    # bootstrap at ~180 s and convert a retryable seam TIMEOUT into a terminal KILLED.
    # It is ALSO a DEFERRED_SEAM_VERB, so this row bounds the head-defer while the
    # 540 s cap bounds any spec-declared budget - both apply, as they do for
    # LoadGame / InvokeRewind.
    "InvokeRewindToLaunch": 300.0,
    # The editor scene route, mirroring DeferralBudget.GoToEditorSeconds /
    # LaunchFromEditorSeconds. GoToEditor is the ExitToSpaceCenter class (a scene change
    # plus, with craft=, an in-scene editor restart); LaunchFromEditor waits for the FLIGHT
    # bootstrap of a NEW vessel and takes StartRecording's scene-wait size. Without the rows
    # the harness step-wait would ride the 60 s default + margin and could KILL a healthy
    # flight bootstrap before the seam's own verdict surfaced.
    "GoToEditor": 120.0,
    "LaunchFromEditor": 180.0,
    # The D18 player-action pair, mirroring DeferralBudget.RealSpawnSeconds /
    # RecoverSeconds. RealSpawn is the TimeJump size (the same synchronous epoch-shift
    # jump plus the spawn settle); Recover is the ExitToSpaceCenter size (the same scene
    # exit plus stock's 8-frame delay before it recovers the vessel).
    "RealSpawn": 120.0,
    "Recover": 120.0,
    # DeferralBudget.TrackingStationRecoverSeconds: two scene loads that re-read no save
    # (Space Center -> Tracking Station and back) plus a few frames of select / confirm /
    # summary dismissal, the Recover size.
    "TrackingStationRecover": 120.0,
    # DeferralBudget.KscMarkerRecoverSeconds: no scene load; the marker wait (180 frames)
    # plus stock's one-frame recovery. The default size, named so the table states it.
    "KscMarkerRecover": 60.0,
    # DeferralBudget.ReFlyRevertSeconds: the resume settle (up to 30 s), the stock menus,
    # then a quicksave LoadGame + scene load (Discard) or a flight reload (Retry). The
    # InvokeRewind / InvokeRewindToLaunch size.
    "ReFlyRevert": 300.0,
    # DeferralBudget.NewGameSeconds: the quit-to-main-menu save and load, the old save's
    # delete, CreateNewGame's persistent.sfs and the Space Center bootstrap that re-reads it.
    # The LoadGame size.
    "NewGame": 300.0,
    # DeferralBudget.RevertToLaunchSeconds: stock's flight reload from the post-init state,
    # a FLIGHT bootstrap that reads no save off disk (the LaunchFromEditor size). Not a
    # DEFERRED_SEAM_VERB: no spec declares a budget over the cap for it.
    "RevertToLaunch": 180.0,
    # DeferralBudget.PartParitySweepSeconds: the step's own maxSeconds time box (at most
    # 480 s) plus the last wave's teardown and the case files' write. The WarpToUT size, at
    # MAX_DEFERRED_STEP_BUDGET_SECONDS.
    "PartParitySweep": 540.0,
    # DeferralBudget.EvaMoveSeconds: the held input (at most 30 game seconds at 1x) plus a
    # minute for the pack toggle, the stow presses and the settle. Unmeasured (never flown).
    "EvaMove": 90.0,
    # DeferralBudget.FarWatchSeconds: the drone build, the two hand-overs and the teardown's
    # terrain wait. Unmeasured (never flown).
    "FarWatch": 120.0,
    # DeferralBudget.RewatchSeconds: the return point, the rewind's load and the flight start
    # (op=start), or the restore and the cold return load (op=stop). Unmeasured (never flown).
    "Rewatch": 240.0,
    # DeferralBudget.TrackingStationRouteSeconds: stock's persistent save and one scene load
    # that re-reads no save, the ExitToSpaceCenter size. Unmeasured (never flown).
    "GoToTrackingStation": 120.0,
    "LeaveTrackingStation": 120.0,
}

# Per-verb TAIL ROLE: what a seam verb DOES, used to decide whether it may still be
# driven after the mission step came back UNMET (design "The unmet-mission tail").
# Three roles, sitting alongside the DEFERRED / DISPATCH tables above because the
# classification is per-verb metadata like they are:
#   cleanup        teardown that MUST always run so the harness can collect and exit
#                  cleanly, whatever the mission did.
#   inert          observation / annotation only: reads state or stamps the log, never
#                  changes the game, the save, or Parsek's durable record.
#   world-mutating changes game / world / durable state: an in-world action, a career
#                  or ledger mutation, a save write, or a persisted setting.
# The UNMET-mission tail runs the CLEANUP verbs only. Inert verbs are skipped not
# because they are dangerous but because their observation is worthless on a run that
# is already terminally INVALID (see plan_unmet_mission_tail).
TAIL_ROLE_CLEANUP = "cleanup"
TAIL_ROLE_INERT = "inert"
TAIL_ROLE_WORLD_MUTATING = "world-mutating"
TAIL_ROLES: Tuple[str, ...] = (TAIL_ROLE_CLEANUP, TAIL_ROLE_INERT, TAIL_ROLE_WORLD_MUTATING)

# Every IMPLEMENTED_SEAM_VERBS entry carries an EXPLICIT role; the pairing is gated by
# a unit cell, so promoting a verb from RESERVED (or adding a new one, as SaveGame and
# the M-C2 EVA batch were) forces an explicit decision here rather than inheriting a
# default silently.
#
# Only StopRecording and FlushAndQuit are cleanup, and each earns it:
#   FlushAndQuit is the QUIT owner. Skipping it would leave KSP alive until the
#     step-wait / run-budget watchdog kills the tree, and KILLED outranks driver-INVALID
#     in classify_verdict -- the mission's own subkind would be MASKED and the attempt
#     would stop being retryable. It must always run.
#   StopRecording is the recorder's own teardown. It closes the recording so the
#     recorder flushes instead of being torn down mid-sample by the quit, and so the
#     collected KSP.log's recording markers pair. HONEST SCOPE: today EVA-4 is the ONLY
#     scenario that can ever reach this role. Six specs carry a StopRecording step
#     (EVA-1/2/3, S0.5, S0.6, EVA-4), but the first five are kind="seam" with no mission
#     step, so they never take the unmet-tail path at all; and every other autopilot
#     scenario (B1/B2/B4/B5/B6/B7, BDOCK-1, the three FORGE specs) has no StopRecording
#     step, so on THEIR unmet runs the recorder is live at quit either way. It is
#     cleanup because it is teardown that costs nothing and performs no in-world action,
#     not because the suite currently leans on it.
# Everything else is skipped on the unmet tail. Three calls deserve their reasoning:
#   CommitTree is world-mutating, NOT cleanup: it writes the failed attempt's junk tree
#     into the durable committed set and applies its resource deltas to the career. It
#     cannot buy anything back either -- an unmet mission is already terminal INVALID at
#     the classify_verdict "driver stage failed" branch, which precedes EVERY
#     save-reading verifier in that precedence chain, so the analyzer / expectations /
#     ledger-oracle verifiers are triage-only or SKIPPED on this path whether or not the
#     tree was committed.
#   DiscardTree is world-mutating too: deleting the failed attempt's recorded data would
#     destroy the exact forensics the collect-logs snapshot exists to preserve.
#   SaveGame is world-mutating because an explicit persist is not teardown. Do NOT read
#     that as protecting the FORGE fixture path: FlushAndQuit ITSELF forces a
#     GamePersistence.SaveGame("persistent", HighLogic.SaveFolder, OVERWRITE)
#     (ParsekTestCommandAddon.FlushAndQuitImpl), which is the SAME slot all three FORGE
#     specs' SaveGame step targets, so a half-forged state is persisted either way and
#     skipping the step changes nothing about what lands on disk. Guarding the mint is
#     the harvest tool's job (harvest_bdock_station.py --expect-situation), tracked
#     separately.
SEAM_VERB_TAIL_ROLE: Dict[str, str] = {
    "SetSetting": TAIL_ROLE_WORLD_MUTATING,      # persisted Parsek setting
    "StartRecording": TAIL_ROLE_WORLD_MUTATING,  # starts the recorder / an active tree
    "StopRecording": TAIL_ROLE_CLEANUP,
    "CommitTree": TAIL_ROLE_WORLD_MUTATING,
    "DiscardTree": TAIL_ROLE_WORLD_MUTATING,
    "RecordingState": TAIL_ROLE_INERT,           # read-only probe
    "RunTests": TAIL_ROLE_WORLD_MUTATING,        # in-game batch mutates the save
    "LoadGame": TAIL_ROLE_WORLD_MUTATING,        # replaces the loaded world
    "MissionMark": TAIL_ROLE_INERT,              # stamps one log line, nothing else
    "FlushAndQuit": TAIL_ROLE_CLEANUP,
    "InvokeRewind": TAIL_ROLE_WORLD_MUTATING,
    "AnswerMergeDialog": TAIL_ROLE_WORLD_MUTATING,
    "TimeJump": TAIL_ROLE_WORLD_MUTATING,
    # WarpToUT is world-mutating in the strongest sense in this table: it does not
    # merely move a clock, it SIMULATES the world forward, so a vessel can re-enter,
    # break up or impact inside the verb. Driving it on an unmet mission tail would
    # change the very world the tail is trying to report on.
    "WarpToUT": TAIL_ROLE_WORLD_MUTATING,
    "KscAction": TAIL_ROLE_WORLD_MUTATING,       # spends funds / hires / upgrades
    "SaveGame": TAIL_ROLE_WORLD_MUTATING,
    "EvaExit": TAIL_ROLE_WORLD_MUTATING,         # irreversible in-world action
    "EvaBoard": TAIL_ROLE_WORLD_MUTATING,
    "PlantFlag": TAIL_ROLE_WORLD_MUTATING,
    "EvaChuteDeploy": TAIL_ROLE_WORLD_MUTATING,  # the EVA-4 flight-1 pair, with EvaExit
    # R12. Both world-mutating, and neither is a borderline call.
    #   ExitToSpaceCenter tears down the FLIGHT scene: it persists, runs the finalize /
    #     stash pipeline, and reaches the pending-tree AUTO-COMMIT on KSC entry. That is
    #     CommitTree's durable write arriving by another route, so it inherits CommitTree's
    #     reasoning verbatim - driving it on an unmet run would commit the failed attempt's
    #     junk tree and apply its resource deltas to the career. It is emphatically NOT
    #     cleanup despite looking like teardown: FlushAndQuit already owns the quit, and an
    #     exit that COMMITS is not a no-cost close.
    "ExitToSpaceCenter": TAIL_ROLE_WORLD_MUTATING,
    #   SimulateStockSwitchClick arms a real StockActionIntentMarker and switches the
    #     active vessel, which starts a switch-segment branch on the live tree. An
    #     in-world action against a mission that never reached its envelope, exactly the
    #     class the unmet tail exists to stop firing.
    "SimulateStockSwitchClick": TAIL_ROLE_WORLD_MUTATING,
    # MissionConfig arms/disarms a committed mission's LOOP (production
    # SetLoopEnabled: anchor stamp + one-loop-per-tree clearing) -- persisted
    # mission state, so an unmet-mission tail must not drive it.
    "MissionConfig": TAIL_ROLE_WORLD_MUTATING,
    # Player-workflow lane. Both world-mutating, for DIFFERENT strengths of reason:
    #   StartLoopPlayback advances the game CLOCK (an in-place forward jump to the
    #     mission's next departure window, tens of millions of seconds on an
    #     interplanetary loop) and drives the engine's spawn queue and ledger recalc
    #     across everything it crossed. Irreversible in-session, in the same class as
    #     TimeJump above.
    #   EnterWatchMode is the weaker call and is written down as such: it writes no
    #     save and no durable Parsek record - it points the flight camera and takes an
    #     InputLockManager control lock on the active vessel for the watch session.
    #     It is NOT `inert` all the same, because that role means "reads state or
    #     stamps the log, never changes the game" (RecordingState / MissionMark), and
    #     locking the player's controls on an unattended vessel is a change to the
    #     live game. This table's fail-safe direction is world-mutating, and the
    #     UNMET tail skips both roles anyway, so the honest label costs nothing.
    "StartLoopPlayback": TAIL_ROLE_WORLD_MUTATING,
    "EnterWatchMode": TAIL_ROLE_WORLD_MUTATING,
    # M-A7. ExportRenderManifest is INERT, and this one is not a borderline call: it
    # reads the recorder's own in-memory accumulation and writes ONE file in the KSP
    # root. It touches no vessel, no save, no career, and no Parsek persisted state --
    # the RecordingState / MissionMark class exactly, except that its output is a file
    # rather than a log line. On an UNMET tail it is the kind of step worth still
    # driving: the manifest is forensics for the flight that just failed.
    "ExportRenderManifest": TAIL_ROLE_INERT,
    # The map-view pair is WORLD-MUTATING, and the call is EnterWatchMode's verbatim:
    # neither writes a save, a career or a durable Parsek record, but stock's
    # `MapView.enterMapView()` takes an `InputLockManager.SetControlLock(
    # ControlTypes.MAPVIEW, "MapView")` on the live game, disables the flight scripts in
    # `scriptsToDisable`, switches the camera through `CameraManager.SetCameraMap()` and
    # fires `GameEvents.OnMapEntered`. `inert` means "reads state or stamps the log, never
    # changes the game" (RecordingState / MissionMark), and locking the player's controls
    # on an unattended vessel is not that. This table's fail-safe direction is
    # world-mutating and the UNMET tail skips both roles anyway, so the honest label costs
    # nothing.
    #
    # ExitMapView is deliberately NOT `cleanup`, even though it undoes the above. Cleanup
    # is the "must always run on a terminally-INVALID run" role, and both members earn it
    # with an evidence argument: FlushAndQuit owns the quit (skipping it lets the watchdog
    # KILL the tree and mask the mission's subkind), and StopRecording closes the recorder
    # so its markers pair in the collected log. Nothing analogous is true here -- the
    # render-composition manifest's scene-exit / teardown flush runs whether the map is
    # open or shut, and the process is about to die anyway, so driving an exit on an unmet
    # tail buys no evidence and would add a step to every such tail.
    "EnterMapView": TAIL_ROLE_WORLD_MUTATING,
    "ExitMapView": TAIL_ROLE_WORLD_MUTATING,
    # Rewind-to-LAUNCH is world-mutating, and it is the least borderline row in this
    # table: it REPLACES THE LOADED WORLD from a quicksave and rewrites the career
    # pools with it - InvokeRewind's call and LoadGame's, at once. Driving it on an
    # unmet run would discard the very state the collect-logs snapshot exists to
    # preserve. Emphatically not `cleanup` despite ending in SPACECENTER: FlushAndQuit
    # owns the quit, and a rewind that reloads the save is not a no-cost close.
    "InvokeRewindToLaunch": TAIL_ROLE_WORLD_MUTATING,
    # The logistics pair. Both world-mutating, and neither is a borderline call.
    #   SealSlot is the least reversible verb in this table after the two rewinds: the
    #     CommittedProvisional -> Immutable flip is a documented ONE-WAY transition, it
    #     forces a GamePersistence.SaveGame, and it then REAPS the rewind-point
    #     quicksave files that the now-closed slots were holding open. Driving it on an
    #     unmet run would permanently close the re-fly options for the very attempt the
    #     collect-logs snapshot exists to preserve.
    #   RouteCommand writes a durable Route into the save on `create` and moves a
    #     route's dispatch state (with a RouteResumed / RoutePaused ledger row) on the
    #     three operations. Persisted career-adjacent state, exactly the class the
    #     unmet tail exists to stop firing.
    "SealSlot": TAIL_ROLE_WORLD_MUTATING,
    "RouteCommand": TAIL_ROLE_WORLD_MUTATING,
    # StashSlot is world-mutating for SealSlot's reason run backwards: it sets the
    # monotonic ChildSlot.Stashed bit (no un-stash path exists) and demotes the slot's
    # tip Immutable -> CommittedProvisional, which keeps the rewind point alive and puts
    # a new Unfinished Flight on the table. Driving it on an unmet run would open a
    # re-fly option the attempt never earned in the state collect-logs preserves.
    "StashSlot": TAIL_ROLE_WORLD_MUTATING,
    # ListHandles is `inert` for RecordingState's reason exactly: it walks in-memory
    # state and answers, changing nothing in the game, the save or the career, so it is
    # safe on an unmet tail. It is SKIPPED there anyway - not because it is dangerous
    # but because an enumeration taken on a run that is already terminally INVALID
    # observes nothing anyone will act on.
    "ListHandles": TAIL_ROLE_INERT,
    # ReadVesselResources is `inert` for ListHandles' reason: it reads tanks and answers,
    # changing nothing in the game, the save or the career.
    "ReadVesselResources": TAIL_ROLE_INERT,
    # The GUI-census pair, and the two rows DISAGREE - which is the point of having
    # both.
    #   CaptureScreenshot is `inert` for ExportRenderManifest's reason exactly: it
    #     writes ONE png under the KSP root and touches no vessel, no save, no career
    #     and no Parsek persisted state. On an UNMET tail it is the kind of step worth
    #     still driving (a picture of the failed flight is forensics), and it is skipped
    #     there anyway only because the tail runs cleanup alone.
    #   UiAction is `world-mutating`, and NOT because it opens windows. `op=complexity`
    #     goes through the production ParsekUI.SetUiComplexityMode, which PERSISTS
    #     uiComplexityMode via ParsekSettingsPersistence and then runs the Advanced ->
    #     Basic close set and the Missions tab clamp - a persisted Parsek setting, which
    #     is SetSetting's own row. The other ops are weaker (a window open flag is
    #     transient), but this table is per-VERB and its fail-safe direction is
    #     world-mutating, so the honest label costs nothing: the unmet tail skips
    #     `inert` too.
    "CaptureScreenshot": TAIL_ROLE_INERT,
    "UiAction": TAIL_ROLE_WORLD_MUTATING,
    # DumpGuiTree is `inert`, CaptureScreenshot's row exactly: it writes ONE json under
    # the KSP root and touches no vessel, no save, no career and no Parsek persisted
    # state. The Harmony interceptions it installs are the one thing that could argue
    # otherwise, and they do not - the recorder applies them at ARM and removes them when
    # the capture flushes, every body only OBSERVES, and none of the 17 targets is a
    # Parsek method at all (they are UnityEngine IMGUI funnels). It sits on the opposite
    # side of this table from its census partner UiAction for the reason that row states:
    # `op=complexity` PERSISTS a setting, and this verb persists nothing.
    "DumpGuiTree": TAIL_ROLE_INERT,
    # StockScreen is WORLD-MUTATING: it changes no career state, but it moves the game
    # between scenes (the VAB load SAVES persistent.sfs first, as the VAB building does)
    # and leaves stock screens open, which an unmet tail must not do.
    "StockScreen": TAIL_ROLE_WORLD_MUTATING,
    # The editor scene route moves the game between scenes (the building click SAVES
    # persistent.sfs first) and LaunchFromEditor puts a new vessel in the world.
    "GoToEditor": TAIL_ROLE_WORLD_MUTATING,
    "LaunchFromEditor": TAIL_ROLE_WORLD_MUTATING,
    # EvaGroundScience puts a part into the world as a new vessel, or takes one back into
    # a kerbal's inventory: an irreversible in-world action, the PlantFlag class.
    "EvaGroundScience": TAIL_ROLE_WORLD_MUTATING,
    # SafeWriteCrash is WORLD-MUTATING: arm dirties a committed recording and plants a
    # fault in the next save, coldreload wipes the in-memory stores ahead of a load.
    "SafeWriteCrash": TAIL_ROLE_WORLD_MUTATING,
    # SpinVessel changes the live vessel's attitude motion (and turns SAS off).
    "SpinVessel": TAIL_ROLE_WORLD_MUTATING,
    # RealSpawn moves the clock and puts a real vessel in the world; Recover removes one,
    # pays the recovery into the career and changes scene. Both irreversible in-world
    # actions an unmet tail must not take.
    "RealSpawn": TAIL_ROLE_WORLD_MUTATING,
    "Recover": TAIL_ROLE_WORLD_MUTATING,
    # TrackingStationRecover takes a vessel out of the world from the Tracking Station,
    # pays the recovery and changes scene twice: Recover's role.
    "TrackingStationRecover": TAIL_ROLE_WORLD_MUTATING,
    # KscMarkerRecover takes a vessel out of the world from the Space Center and pays the
    # recovery: Recover's role.
    "KscMarkerRecover": TAIL_ROLE_WORLD_MUTATING,
    # ReFlyRevert ends or restarts a Re-Fly session and loads a save: InvokeRewind's role.
    "ReFlyRevert": TAIL_ROLE_WORLD_MUTATING,
    # RenameVessel renames a live vessel (stock state a save captures) and records a
    # Parsek name decision.
    "RenameVessel": TAIL_ROLE_WORLD_MUTATING,
    # PartAction undocks / decouples / moves the control point of a live vessel.
    "PartAction": TAIL_ROLE_WORLD_MUTATING,
    # RevertToLaunch reloads the flight from stock's post-init state.
    "RevertToLaunch": TAIL_ROLE_WORLD_MUTATING,
    # DriveVessel moves a live vessel across the surface (and toggles its Brakes group).
    "DriveVessel": TAIL_ROLE_WORLD_MUTATING,
    # CrewTransfer moves a kerbal between two parts of a live vessel (stock state a save
    # captures, and the crew each half of a later undock carries).
    "CrewTransfer": TAIL_ROLE_WORLD_MUTATING,
    # PlaceBeside moves the active vessel into a new orbit.
    "PlaceBeside": TAIL_ROLE_WORLD_MUTATING,
    # CycleVessel switches the active vessel (stock state a save captures).
    "CycleVessel": TAIL_ROLE_WORLD_MUTATING,
    # The seat pair couples / undocks a kerbal's part (stock state a save captures).
    "EvaSeatBoard": TAIL_ROLE_WORLD_MUTATING,
    "EvaSeatLeave": TAIL_ROLE_WORLD_MUTATING,
    # NewGame replaces the loaded world and the save under its name (LoadGame's row).
    "NewGame": TAIL_ROLE_WORLD_MUTATING,
    # AlarmJump may switch the active vessel (stock state a save captures).
    "AlarmJump": TAIL_ROLE_WORLD_MUTATING,
    # LaunchSiteProbe can recover the site's vessels and launch (stock state a save captures).
    "LaunchSiteProbe": TAIL_ROLE_WORLD_MUTATING,
    # PickUpFlag removes a flag vessel and gives the kerbal the flag back (PlantFlag's mirror).
    "PickUpFlag": TAIL_ROLE_WORLD_MUTATING,
    # DumpMapGeometry is `inert`, DumpGuiTree's row exactly: it reads the map's drawn
    # geometry at the end of one frame and writes ONE json under the KSP root; it touches
    # no vessel, no save, no career and no Parsek persisted state (the one switch it sets,
    # the marker-position tap, is in-memory, observation-only and cleared when the capture
    # ends). On an UNMET tail the picture is forensics worth still taking.
    "DumpMapGeometry": TAIL_ROLE_INERT,
    # MapCamera is WORLD-MUTATING for EnterMapView's reason: it writes nothing durable, but
    # it retargets and moves the live map camera (stock state the player's view depends on),
    # which `inert` ("reads state or stamps the log") does not cover. The fail-safe
    # direction costs nothing: the UNMET tail skips both roles.
    "MapCamera": TAIL_ROLE_WORLD_MUTATING,
    # PartParitySweep is WORLD-MUTATING, NOT inert, for PickUpFlag's reason and more
    # strongly: it SPAWNS real vessels into the game, moves and destroys them, and writes
    # the sweep files. `inert` ("reads state or stamps the log, never changes the game")
    # cannot hold for a verb whose whole step is a sequence of vessel spawns and removals,
    # and the C# NonMutatingVerbs list leaves it out for the same fact.
    "PartParitySweep": TAIL_ROLE_WORLD_MUTATING,
    # ExitToMainMenu writes the save and unloads the game: ExitToSpaceCenter's role.
    "ExitToMainMenu": TAIL_ROLE_WORLD_MUTATING,
    # EvaMove moves the kerbal and burns its jetpack propellant (stock state a save captures).
    "EvaMove": TAIL_ROLE_WORLD_MUTATING,
    # FarWatch builds and removes the camera drone and switches the active vessel twice.
    "FarWatch": TAIL_ROLE_WORLD_MUTATING,
    # Rewatch saves the game, copies the save folder aside, rewinds, starts a flight and puts
    # the folder back on the way out (op=abandon also quits the game).
    "Rewatch": TAIL_ROLE_WORLD_MUTATING,
    # The Tracking Station route writes persistent.sfs and changes scene: ExitToSpaceCenter's
    # role.
    "GoToTrackingStation": TAIL_ROLE_WORLD_MUTATING,
    "LeaveTrackingStation": TAIL_ROLE_WORLD_MUTATING,
    # MemoryProbe reads memory, object counts, store sizes and file sizes and logs one line:
    # DumpMapGeometry's row (its collection frees only what nothing references).
    "MemoryProbe": TAIL_ROLE_INERT,
}

# ---------------------------------------------------------------------------
# Post-mission GATING role (EVA-4 fail-open closure, 2026-07-26).
#
# A DIFFERENT axis from SEAM_VERB_TAIL_ROLE above. That one answers "may the harness
# still DRIVE this verb after the mission came back UNMET?"; this one answers "on a
# MISSION-OK run, does this verb's own verdict GATE the result?".
#
# WHY IT EXISTS. On an autopilot driver run.py deliberately carves post-mission seam
# steps out of driverValidity, on the stated grounds that "a good flight Parsek then
# failed to record is a PARSEK-FAIL(expectation), NOT a driver-INVALID a retry would
# paper over". That reasoning is right for the RECORDING verbs, and the carve-out is
# kept for them. It was WRONG as a blanket rule, and EVA-4 flight 3 (2026-07-25) is
# the proof: the kerbal's canopy was cut mid-descent, the kerbal died, and the ONE
# channel that observed it - the EvaChuteDeploy step's own `eva-chute-kerbal-lost`
# terminal - was recorded as `verdict=ERROR met=false` and then consulted by NO gate.
# driverValidity reported PASS next to `allExpectedMet: false`. The run only red'd
# because the scenario's author happened to have written a forbidden-`[Parsek][ERROR]`
# regex and three required log tokens; delete any of those from the spec and a run
# that killed its own subject reports PASS.
#
# THE SPLIT. A post-mission step is `outcome` when its verdict is a statement about
# the WORLD's physical outcome that no other verifier re-derives, and `recording`
# when its verdict is a statement about PARSEK (or harness plumbing), which the
# analyzer / expectations / ledger chain already owns.
#   outcome   -> gates. Its failure means the FLIGHT failed after the handoff.
#   recording -> non-gating, exactly as before. Preserves the original carve-out.
# The four M-C2 EVA verbs, EvaGroundScience, PickUpFlag and EvaMove are the whole outcome
# set today: each one's OK/ERROR is a claim about a kerbal's in-world state (left the pod /
# boarded / flag planted / canopy opened and landed alive / part placed or picked up /
# flag taken down / flew or walked under its own input). Everything else is Parsek or plumbing.
#
# The pairing is gated by a unit cell, so promoting a RESERVED verb or adding a new
# one forces an explicit decision here instead of inheriting a default silently.
POST_MISSION_ROLE_OUTCOME = "outcome"
POST_MISSION_ROLE_RECORDING = "recording"
POST_MISSION_ROLES: Tuple[str, ...] = (POST_MISSION_ROLE_OUTCOME, POST_MISSION_ROLE_RECORDING)

SEAM_VERB_POST_MISSION_ROLE: Dict[str, str] = {
    "SetSetting": POST_MISSION_ROLE_RECORDING,
    "StartRecording": POST_MISSION_ROLE_RECORDING,
    "StopRecording": POST_MISSION_ROLE_RECORDING,
    "CommitTree": POST_MISSION_ROLE_RECORDING,
    "DiscardTree": POST_MISSION_ROLE_RECORDING,
    "RecordingState": POST_MISSION_ROLE_RECORDING,
    "RunTests": POST_MISSION_ROLE_RECORDING,     # in-game batch = a Parsek claim
    "LoadGame": POST_MISSION_ROLE_RECORDING,     # harness plumbing
    "MissionMark": POST_MISSION_ROLE_RECORDING,  # stamps one log line
    "FlushAndQuit": POST_MISSION_ROLE_RECORDING,
    "InvokeRewind": POST_MISSION_ROLE_RECORDING,      # a Parsek feature under test
    "AnswerMergeDialog": POST_MISSION_ROLE_RECORDING,  # ditto
    "TimeJump": POST_MISSION_ROLE_RECORDING,
    # WarpToUT: `recording`, deliberately, even though the verb can end a vessel. Its
    # OK means "the clock reached the target and warp came back down" - a statement
    # about the SEAM, not about a kerbal's physical in-world state, which is the whole
    # content of the `outcome` set. What the warp did to the vessel is asserted from
    # the terminal-state log lines a spec pins, exactly the ExitToSpaceCenter carve-out.
    "WarpToUT": POST_MISSION_ROLE_RECORDING,
    "KscAction": POST_MISSION_ROLE_RECORDING,    # career mutation, ledger-oracle territory
    "SaveGame": POST_MISSION_ROLE_RECORDING,
    "EvaExit": POST_MISSION_ROLE_OUTCOME,        # "the kerbal is out and clear"
    "EvaBoard": POST_MISSION_ROLE_OUTCOME,       # "the kerbal is aboard"
    "PlantFlag": POST_MISSION_ROLE_OUTCOME,      # "the flag is in the ground"
    "EvaChuteDeploy": POST_MISSION_ROLE_OUTCOME,  # "the canopy opened and the kerbal landed alive"
    # R12. Both `recording`, and the reason is the same for each: their verdicts are
    # statements about PARSEK and harness plumbing, which the analyzer / expectations /
    # log-contract chain already owns - not about a kerbal's physical in-world state,
    # which is the whole content of the `outcome` set. Note this axis's vocabulary is
    # outcome-vs-recording; the "world-mutating" call belongs to SEAM_VERB_TAIL_ROLE
    # above, and both verbs ARE world-mutating there. The two axes disagree by design.
    #   ExitToSpaceCenter's OK means "SPACECENTER settled with a game loaded". Whether the
    #     pending tree then auto-committed is proven by the grep-stable commit log lines
    #     the spec pins, exactly the original carve-out: a good flight Parsek then failed
    #     to commit is a PARSEK-FAIL(expectation), never a retryable driver-INVALID.
    "ExitToSpaceCenter": POST_MISSION_ROLE_RECORDING,
    #   SimulateStockSwitchClick's OK means "the marker was armed and the active vessel is
    #     the target" - deliberately NOT "a switch segment armed". The consume site refuses
    #     surface targets by design and still reports OK switched=true, so gating on this
    #     verdict would certify nothing while a failed arm rode through green anyway. The
    #     consume ROUTE is asserted from its own log line.
    "SimulateStockSwitchClick": POST_MISSION_ROLE_RECORDING,
    # MissionConfig's OK means "the mission's loop state is as commanded" -- a
    # Parsek playback claim, not a kerbal's physical outcome.
    "MissionConfig": POST_MISSION_ROLE_RECORDING,
    # Player-workflow lane. Both `recording`, and neither is close to the line: the
    # `outcome` set is exactly the verbs whose verdict is a claim about a KERBAL's
    # physical in-world state that no other verifier re-derives.
    #   StartLoopPlayback's OK means "the clock reached the mission's next departure
    #     window" - a Parsek playback / clock claim. Whether the loop then REPLAYED is
    #     proven by the render tracers, the anomaly sweep, and the spec's pinned log
    #     lines, which is the original carve-out exactly.
    #   EnterWatchMode's OK means "the flight camera is watching recording #N", a
    #     read-back of Parsek's own camera state. Gating on it would route a Parsek
    #     watch-entry defect through the mission-outcome subkind, which is for a
    #     flight that failed after the handoff.
    "StartLoopPlayback": POST_MISSION_ROLE_RECORDING,
    "EnterWatchMode": POST_MISSION_ROLE_RECORDING,
    # M-A7. `recording`: ExportRenderManifest's OK means "the manifest was written", a
    # statement about Parsek's own instrumentation, not about a kerbal's physical
    # in-world state. Whether the composition it records is CORRECT is the renderCompose
    # verifier row's job, which is the original carve-out exactly -- a good flight whose
    # manifest disagrees with the plan is a PARSEK-FAIL, never a retryable driver-INVALID.
    "ExportRenderManifest": POST_MISSION_ROLE_RECORDING,
    # The map-view pair. Both `recording`, and neither is near the line: the `outcome` set
    # is exactly the verbs whose verdict is a claim about a KERBAL's physical in-world
    # state that no other verifier re-derives. `EnterMapView`'s OK means "MapView.
    # MapIsEnabled reads true", a read-back of the game's own camera mode -- it is the
    # EnterWatchMode call one step further out. Gating on it would route a stock
    # camera-switch decline (ConstantMode, CanUseMap off, a MissionSystem block) through
    # the mission-outcome subkind, which is reserved for a flight that failed after the
    # handoff. What the open map is FOR -- the ownership-publish half actually running --
    # is proven downstream by the manifest's OWNERSHIP_CHANGE records through the
    # renderCompose row, which is the original carve-out exactly. Note the two axes
    # disagree on purpose: both are WORLD-MUTATING on the tail axis and `recording` here.
    "EnterMapView": POST_MISSION_ROLE_RECORDING,
    "ExitMapView": POST_MISSION_ROLE_RECORDING,
    # Rewind-to-LAUNCH is `recording`, inheriting InvokeRewind's row verbatim: its OK
    # means "Parsek rewound the tree to its launch and SPACECENTER settled", a claim
    # about a PARSEK FEATURE UNDER TEST, not about a kerbal's physical in-world state.
    # The `outcome` set is exactly the verbs whose verdict is that kerbal claim; routing
    # a rewind defect through mission-outcome would name the wrong cause AND skip the
    # save-reading verifiers that can actually describe it.
    "InvokeRewindToLaunch": POST_MISSION_ROLE_RECORDING,
    # The logistics pair. Both `recording`, and neither is near the line: the `outcome`
    # set is exactly the verbs whose verdict is a claim about a KERBAL's physical
    # in-world state that no other verifier re-derives.
    #   SealSlot's OK means "every recording in the tree reads Immutable" - a read-back
    #     of PARSEK's own merge state.
    #   RouteCommand's OK means "the route exists / its dispatch state is as commanded",
    #     a claim about a Parsek FEATURE UNDER TEST. Whether the route then DELIVERS is
    #     the saveParse / ledger-oracle chain's job, which is the original carve-out
    #     exactly: a good flight whose route then mis-dispatches is a PARSEK-FAIL, never
    #     a retryable driver-INVALID.
    # Both are WORLD-MUTATING on the tail axis; the two axes disagree by design.
    "SealSlot": POST_MISSION_ROLE_RECORDING,
    "RouteCommand": POST_MISSION_ROLE_RECORDING,
    # StashSlot is `recording`: its OK is a read-back of PARSEK's own merge state (the
    # slot is stashed and its row reads as an Unfinished Flight), never a claim about a
    # kerbal's physical in-world state.
    "StashSlot": POST_MISSION_ROLE_RECORDING,
    # ListHandles is `recording`: its OK is a read-back of Parsek's OWN store (which
    # RewindPoints / committed recordings / background members exist), never a claim
    # about a kerbal's physical in-world state, which is the whole content of `outcome`.
    "ListHandles": POST_MISSION_ROLE_RECORDING,
    # ReadVesselResources is `recording`: its OK is "the tanks were read", and what a spec
    # gates on (match=, missing=, uidCollisions=) is pinned through its log lines.
    "ReadVesselResources": POST_MISSION_ROLE_RECORDING,
    # The GUI-census pair. Both `recording`, and neither is near the line: the
    # `outcome` set is exactly the verbs whose verdict is a claim about a KERBAL's
    # physical in-world state that no other verifier re-derives. CaptureScreenshot's OK
    # means "a png of N bytes is on disk" and UiAction's means "the window / tab / mode
    # is as commanded" - statements about instrumentation and about Parsek's own UI
    # state. Gating on either would route a harvest hiccup or a UI-state defect through
    # the mission-outcome subkind, which is reserved for a flight that failed after the
    # handoff.
    "CaptureScreenshot": POST_MISSION_ROLE_RECORDING,
    "UiAction": POST_MISSION_ROLE_RECORDING,
    # DumpGuiTree is `recording` for the same reason as the pair above and is nowhere
    # near the line: its OK means "a control tree of N nodes is on disk", a statement
    # about instrumentation. The `outcome` set is exactly the verbs whose verdict is a
    # claim about a KERBAL's physical in-world state that no other verifier re-derives.
    "DumpGuiTree": POST_MISSION_ROLE_RECORDING,
    # StockScreen is `recording`: its verdict is a claim about a stock screen being on
    # screen, not about a kerbal's physical in-world state.
    "StockScreen": POST_MISSION_ROLE_RECORDING,
    # The editor scene route: a claim about a scene transition having settled, not about a
    # kerbal's physical in-world state.
    "GoToEditor": POST_MISSION_ROLE_RECORDING,
    "LaunchFromEditor": POST_MISSION_ROLE_RECORDING,
    # EvaGroundScience is `outcome`, the PlantFlag reading: its OK means "the part is on
    # the ground" / "the part is back in the kerbal's inventory", a physical in-world state
    # no other verifier re-derives.
    "EvaGroundScience": POST_MISSION_ROLE_OUTCOME,
    # SafeWriteCrash is `recording`: its verdict is about Parsek's sidecar persistence.
    "SafeWriteCrash": POST_MISSION_ROLE_RECORDING,
    # SpinVessel is `recording`: it sets up the subject a recording claim is about; its OK
    # is "the rigidbodies were given a spin", which the recorder's own lines re-derive.
    "SpinVessel": POST_MISSION_ROLE_RECORDING,
    # RealSpawn is `recording`: its OK is a read-back of Parsek's own spawn bookkeeping
    # (VesselSpawned + SpawnedVesselPersistentId), a Parsek claim. Recover is `recording`
    # too: its OK means "stock fired onVesselRecovered for the pid and the Space Center
    # settled", harness plumbing; whether Parsek then stamped the recording Recovered is
    # asserted from the terminal-state log lines a spec pins, the ExitToSpaceCenter
    # carve-out.
    "RealSpawn": POST_MISSION_ROLE_RECORDING,
    "Recover": POST_MISSION_ROLE_RECORDING,
    # TrackingStationRecover is `recording` for Recover's reason: its OK is "stock fired
    # onVesselRecovered for the pid and the Space Center settled again".
    "TrackingStationRecover": POST_MISSION_ROLE_RECORDING,
    # KscMarkerRecover is `recording` for the same reason: its OK is "stock fired
    # onVesselRecovered for the pid at the Space Center".
    "KscMarkerRecover": POST_MISSION_ROLE_RECORDING,
    # ReFlyRevert is `recording` for InvokeRewind's reason: its OK is "the Re-Fly revert
    # dialog's choice ran and its outcome settled", a Parsek feature under test.
    "ReFlyRevert": POST_MISSION_ROLE_RECORDING,
    # RenameVessel is `recording`: its OK is "stock renamed the vessel and Parsek's capture
    # ran", the subject the vessel-names claims are about, never a mission outcome.
    "RenameVessel": POST_MISSION_ROLE_RECORDING,
    # PartAction and RevertToLaunch are `recording` for RenameVessel's reason: their OK is
    # "stock ran the control", and the claims a lane pins are Parsek's response to it.
    "PartAction": POST_MISSION_ROLE_RECORDING,
    "RevertToLaunch": POST_MISSION_ROLE_RECORDING,
    # DriveVessel is `recording` for SpinVessel's reason: it sets up the subject a recording
    # claim is about (a vessel moving on the surface), and the recorder's own lines re-derive
    # what it did.
    "DriveVessel": POST_MISSION_ROLE_RECORDING,
    # CrewTransfer is `recording` for DriveVessel's reason: it sets up the subject the crew
    # claims are about (who sits in which half of a docked pair), never a mission outcome.
    "CrewTransfer": POST_MISSION_ROLE_RECORDING,
    # PlaceBeside is `recording` for DriveVessel's reason: it sets up the subject (two
    # vessels side by side in orbit), never a mission outcome.
    "PlaceBeside": POST_MISSION_ROLE_RECORDING,
    # CycleVessel is `recording`: its OK is a statement about Parsek's cycle filter (which
    # candidates it dropped, where the press landed), a Parsek claim, never a kerbal's state.
    "CycleVessel": POST_MISSION_ROLE_RECORDING,
    # The seat pair is `recording` for CrewTransfer's reason: each sets up the subject a
    # Parsek recording claim is about (the dock merge into the seat's vessel, the dismount
    # EVA branch), never a mission outcome on its own.
    "EvaSeatBoard": POST_MISSION_ROLE_RECORDING,
    "EvaSeatLeave": POST_MISSION_ROLE_RECORDING,
    # NewGame is `recording` for LoadGame's reason: harness plumbing (the save a lane starts
    # from), never a mission outcome.
    "NewGame": POST_MISSION_ROLE_RECORDING,
    # AlarmJump is `recording` for CycleVessel's reason: its OK is a statement about Parsek's
    # switch rules (whether the Jump was shown and whether it switched), never a mission outcome.
    "AlarmJump": POST_MISSION_ROLE_RECORDING,
    # LaunchSiteProbe is `recording`: its OK reports what Parsek's launch-site hold left on
    # stock's dialog (a Parsek claim), never a mission outcome.
    "LaunchSiteProbe": POST_MISSION_ROLE_RECORDING,
    # PickUpFlag is `outcome` for PlantFlag's reason, mirrored: "the flag is out of the ground
    # and back in the kerbal's hands", a kerbal's in-world state no verifier re-derives.
    "PickUpFlag": POST_MISSION_ROLE_OUTCOME,
    # The map-geometry pair is `recording` for DumpGuiTree's reason: DumpMapGeometry's OK
    # means "a map picture of N lines is on disk" and MapCamera's means "the map camera
    # settled where it was pointed", statements about instrumentation, never a kerbal's
    # in-world state.
    "DumpMapGeometry": POST_MISSION_ROLE_RECORDING,
    "MapCamera": POST_MISSION_ROLE_RECORDING,
    # PartParitySweep is `recording` for DumpMapGeometry's reason: its OK means "a sweep step
    # wrote N case files", a statement about instrumentation and Parsek's ghosts, never a
    # kerbal's in-world state.
    "PartParitySweep": POST_MISSION_ROLE_RECORDING,
    # ExitToMainMenu is `recording` for ExitToSpaceCenter's reason: its OK is a statement
    # about the commit-on-exit and the scene change, never a kerbal's in-world state.
    "ExitToMainMenu": POST_MISSION_ROLE_RECORDING,
    # EvaMove is `outcome` for PlantFlag's reason: "the kerbal flew or walked under its own
    # input" is a kerbal's in-world state no verifier re-derives.
    "EvaMove": POST_MISSION_ROLE_OUTCOME,
    # FarWatch is `recording`: its OK is a statement about Parsek's watch state machine and
    # the drone it owns, never a kerbal's or the ship's in-world state.
    "FarWatch": POST_MISSION_ROLE_RECORDING,
    # Rewatch is `recording` for FarWatch's reason: its OK is a statement about Parsek's
    # rewatch state machine and the folder restore, never a kerbal's in-world state.
    "Rewatch": POST_MISSION_ROLE_RECORDING,
    # The Tracking Station route is `recording` for ExitToSpaceCenter's reason: its OK is a
    # statement about the scene change, never a kerbal's in-world state.
    "GoToTrackingStation": POST_MISSION_ROLE_RECORDING,
    "LeaveTrackingStation": POST_MISSION_ROLE_RECORDING,
    # MemoryProbe is `recording` for DumpMapGeometry's reason: its OK is a statement about
    # instrumentation (a reading was logged), never a kerbal's in-world state.
    "MemoryProbe": POST_MISSION_ROLE_RECORDING,
}


def post_mission_step_gates(cmd: str) -> bool:
    """True iff a post-mission seam step running ``cmd`` gates the run result.

    Unknown / empty verbs read False (non-gating): an unrecognised verb is a spec
    fault the validator already rejects, and inventing a gate for it here would red
    runs on a vocabulary miss rather than on an outcome."""
    return SEAM_VERB_POST_MISSION_ROLE.get(str(cmd or "")) == POST_MISSION_ROLE_OUTCOME


# The seam's own verdict families, and what an unmet post-mission OUTCOME step means.
# The C# executors already draw the line this needs: a REFUSAL that had NO side effect
# rides "REJECTED" (`no-crew`, `kerbal-not-aboard`, `not-near-target`, `unknown-target`,
# `eva-chute-unavailable` ...), while a real terminal after the verb acted rides "ERROR"
# (`eva-exit-timeout`, `board-timeout`, `eva-chute-kerbal-lost` ...). Only the second
# family is a FLIGHT OUTCOME.
#
# Without this split every one of the ~30 terminals the four outcome verbs can emit
# collapses to "the flight failed after handoff": a typo in a post-mission EvaBoard's
# targetPid would report PARSEK-FAIL(mission-outcome), never be retried, and be filed
# against the mod - while the SAME typo on a pre-mission step reports INVALID(driver-arg)
# and retries once. Same fault, same classification, wherever it sits in the step list.
SEAM_VERDICT_OUTCOME_TERMINAL = "ERROR"

# The PARSEK-FAIL subkind of a run whose driver stage stayed valid while a driven seam
# step missed its expect (classify_verdict's last red before PASS).
UNMET_STEP_SUBKIND = "unmet-step"


def classify_post_mission_outcome_miss(step: "StepOutcome") -> Tuple[bool, str]:
    """Classify an UNMET post-mission outcome step as (is_flight_outcome, driver_subkind).

    ``(True, "")``  -> a genuine flight outcome; the caller reds PARSEK-FAIL(mission-outcome).
    ``(False, sk)`` -> a refusal / tooling / never-answered miss; the caller treats it as a
    driver-stage failure with subkind ``sk``, exactly as it would pre-mission.

    A ``msg`` the M-C1 refusal table recognises wins over the verdict family, so a verb
    that reports a known gate decline is classified by its REASON however it spells its
    verdict."""
    refusal = classify_seam_refusal_subkind(getattr(step, "msg", ""))
    if refusal:
        return False, refusal
    verdict = getattr(step, "verdict", None)
    if verdict is None:
        return False, "driver-stage"          # never answered
    if verdict == "TIMEOUT":
        return False, "seam-timeout"          # the seam never reached a terminal
    if verdict == SEAM_VERDICT_OUTCOME_TERMINAL:
        return True, ""
    return False, "driver-verdict-mismatch"   # REJECTED, or an unexpected verdict


def first_unmet_post_mission_outcome(
    steps: Sequence["StepOutcome"], mission_step_id: Optional[str]
) -> Optional["StepOutcome"]:
    """The first UNMET post-mission OUTCOME step, or None.

    ``mission_step_id`` is the mission-kind step's harness id; steps with a strictly
    GREATER id are post-mission. None (a seam-only driver with no mission step) reads
    None: on that driver every step already gates through ``all_expected_met``, so
    re-gating here would double-count and change nothing.

    Steps the harness never drove are not in ``steps`` at all (the unmet-mission tail
    records them separately), so a skipped tail cannot manufacture an outcome miss."""
    if mission_step_id is None:
        return None
    mid = str(mission_step_id)
    for outcome in steps:
        if str(outcome.step_id) <= mid:
            continue
        if outcome.met:
            continue
        if post_mission_step_gates(outcome.cmd):
            return outcome
    return None


def first_unmet_post_mission_step(
    steps: Sequence["StepOutcome"], mission_step_id: Optional[str]
) -> Optional["StepOutcome"]:
    """The first UNMET post-mission step of ANY role, or None.

    Same post-mission rule as ``first_unmet_post_mission_outcome`` (a strictly greater
    step id; None for a seam-only driver). The caller reads it for a refused RECORDING
    step: a verb that declined in a live state it would not act in (Recover refused
    while the landed craft still slides) is the same driver fault it is pre-mission,
    and everything after it in the tail only shows the cascade."""
    if mission_step_id is None:
        return None
    mid = str(mission_step_id)
    for outcome in steps:
        if str(outcome.step_id) <= mid:
            continue
        if not outcome.met:
            return outcome
    return None


def classify_post_mission_recording_refusal(step: Optional["StepOutcome"]) -> str:
    """The driver subkind of an unmet post-mission RECORDING step whose miss is a
    DRIVER fault, else "".

    The name is historical (it began with refusals only). What qualifies is every miss
    in which the verb did not act as the script asked, mapped exactly as the same miss
    is pre-mission (missionverify.stage_subkind_for):
      - a reason the M-C1 refusal table knows -> that refusal's subkind;
      - no reply at all -> ``driver-stage``;
      - TIMEOUT (the seam never reached a terminal) -> ``seam-timeout``;
      - LoadGame ERROR (harness plumbing that did not land) -> ``load-failed``;
      - any other non-ERROR verdict (REJECTED with an unknown reason, OK where the
        step expected a refusal) -> ``driver-verdict-mismatch``.
    Before DRIVER-VALIDITY-PASSES-WITH-UNMET-STEPS only the first kind counted, so a
    MISSION-OK run whose ExitToSpaceCenter timed out read driver-valid, and with no
    pinned token to notice, PASS. An ERROR from a recording verb stays "" here: the verb
    acted and failed, which is a claim about Parsek, so classify_verdict reds it
    PARSEK-FAIL(unmet-step) rather than retrying it away. OUTCOME steps are not read
    here; ``classify_post_mission_outcome_miss`` owns them."""
    if step is None or step.met or post_mission_step_gates(step.cmd):
        return ""
    refusal = classify_seam_refusal_subkind(getattr(step, "msg", ""))
    if refusal:
        return refusal
    if not step.found or step.verdict is None:
        return "driver-stage"
    if step.verdict == "TIMEOUT":
        return "seam-timeout"
    if step.verdict == SEAM_VERDICT_OUTCOME_TERMINAL:
        return "load-failed" if step.cmd == "LoadGame" else ""
    return "driver-verdict-mismatch"


# The spec-level opt-out, read off [driver]. DEFAULT TRUE = the safe behaviour (skip
# the world-mutating tail after an unmet mission); a spec sets it false only to opt
# back into the pre-2026-07-25 drive-everything tail, and must say why.
SKIP_TAIL_ON_UNMET_MISSION_KEY = "skipTailOnUnmetMission"
SKIP_TAIL_ON_UNMET_MISSION_DEFAULT = True

# The literal the harness substitutes with runSaveName before writing a LoadGame
# line to the channel (design [driver]).
RUN_SAVE_TOKEN = "${runSave}"

# Findings-list precedence marker (design S2): a rule id with this prefix is a
# fixture-authoring/baseline meta-finding, never a real Parsek defect.
BASELINE_RULE_PREFIX = "BASELINE-"


# ---------------------------------------------------------------------------
# R10 runtime handles: payload capture and ${step.field} substitution
# (design-autotest-harness-core.md -> "Runtime handles").
#
# The one missing data path is runtime -> spec. Every seam verb that addresses a
# LIVE object (InvokeRewind rp=, SealSlot rp=, SimulateStockSwitchClick pid=, and
# the since-removed DeleteRecording index=) took an id the TOML author had to know in advance, and a
# live id is a fresh Guid or a launch-assigned pid. R10 captures an OK step's
# response payload and lets a LATER step name a field of it.
#
# Everything below is pure. run.py owns the store's lifetime (per ATTEMPT, so a
# retry starts empty) and the file I/O; hlib owns every decision, including both
# tiers of the never-a-literal-on-the-wire rule: a spec-authorable fault is caught
# by validate_spec before any boot, and a runtime miss stops the step's line from
# being written at all. A runtime miss carries a `kind` naming its CAUSE, because
# the two causes are owed different verdicts: no-such-field (the verb answered OK
# and emits no such key) is DRIVER_UNRESOLVED_HANDLE_SUBKIND at the consumer, while
# no-payload (an earlier step refused / never answered) leaves the driver subkind to
# that step's own refusal, which has its own retry rule.
# ---------------------------------------------------------------------------

# The step-level key that names a step for later reference. Preferred over the
# index-derived harness id because inserting a step renumbers every later id while
# a label is stable.
STEP_LABEL_KEY = "label"

# Label grammar. Deliberately NARROWER than the reference grammar's ref slot: a
# label must start with a LETTER so it can never be confused with a harness step
# id ("0001"), which is the other thing a ref may name.
HANDLE_LABEL_RE = re.compile(r"^[A-Za-z][A-Za-z0-9_-]*$")

# ${<ref>.<field>} where <ref> is a step label OR a harness step id and <field> is
# one payload key. `${runSave}` keeps its own meaning and is the ONLY dot-less
# form, so it can never match here. An optional numeric offset
# (`${slp.relaunchUt+5}`, `${x.ut-0.5}`) adds to a numeric field at substitution
# time: the watch lanes land a few seconds AFTER a captured UT.
HANDLE_REF_RE = re.compile(
    r"\$\{([A-Za-z0-9][A-Za-z0-9_-]*)\.([A-Za-z0-9_]+)([+-][0-9]+(?:\.[0-9]+)?)?\}")



# The four envelope keys of a seam response line. They describe the EXCHANGE, not
# the object the verb answered about, so they are never captured as handle fields
# (a `${x.verdict}` would be a spec saying something the harness already knows).
SEAM_RESPONSE_ENVELOPE_KEYS: Tuple[str, ...] = ("id", "cmd", "verdict", "seq")

# The runtime tier's INVALID subkind: the referenced step answered OK but its
# payload carries no such field. NON-retryable and deliberately absent from
# RETRYABLE_INVALID_SUBKINDS -- a second boot cannot grow a field the verb does
# not emit, so a retry would only spend another KSP launch to learn the same thing.
DRIVER_UNRESOLVED_HANDLE_SUBKIND = "driver-unresolved-handle"

# The two CAUSES an unresolved reference can have, carried as `kind` on every
# unresolved row. The distinction is load-bearing, not cosmetic:
#   no-such-field  the referenced step answered OK and its payload simply carries
#                  no such key. Nothing earlier failed, so the CONSUMER owns the
#                  driver stage and DRIVER_UNRESOLVED_HANDLE_SUBKIND is correct.
#   no-payload     the referenced step captured nothing -- it refused, timed out,
#                  or never ran. That step's OWN outcome already maps to a subkind
#                  (its refusal / mismatch / timeout, retryable per its own rule),
#                  so blaming the consumer would REPLACE a retryable subkind with
#                  this non-retryable one and bury the fault that actually
#                  happened. run.py therefore owns the stage only for no-such-field.
UNRESOLVED_HANDLE_NO_SUCH_FIELD = "no-such-field"
UNRESOLVED_HANDLE_NO_PAYLOAD = "no-payload"


def percent_decode(value: str) -> str:
    """Decode one percent-encoded seam payload value (the inverse of run.py's
    ``encode_value`` / the C# ``TestCommandProtocol.Encode``): ``%XX`` is one raw
    BYTE and the accumulated bytes are decoded as UTF-8.

    TOLERANT, on mlib.decode_seam_value's precedent: a truncated or non-hex escape
    and a non-UTF-8 byte run both return the input UNCHANGED rather than raising.
    A capture runs on every OK step of every run, so a malformed payload must
    degrade to a literal a reader can see, never crash the drive loop."""
    text = str(value or "")
    if "%" not in text:
        return text
    try:
        raw = text.encode("ascii")
    except UnicodeEncodeError:
        return text
    out = bytearray()
    i = 0
    while i < len(raw):
        ch = raw[i]
        if ch == 0x25:  # '%'
            if i + 2 >= len(raw):
                return text
            try:
                out.append(int(raw[i + 1:i + 3].decode("ascii"), 16))
            except ValueError:
                return text
            i += 3
            continue
        out.append(ch)
        i += 1
    try:
        return out.decode("utf-8")
    except UnicodeDecodeError:
        return text


def find_handle_refs(value) -> List[Tuple[str, str, str]]:
    """Every well-formed ``${ref.field}`` in ``value`` as ``(token, ref, field)``,
    in occurrence order. A non-string, or a string with no reference, gives [].

    References may appear several per value and PARTIALLY inside one (the value is
    a template, not an alias), which is why this returns tokens rather than a
    single match."""
    if not isinstance(value, str):
        return []
    return [(m.group(0), m.group(1), m.group(2))
            for m in HANDLE_REF_RE.finditer(value)]


def find_malformed_handle_tokens(value) -> List[Tuple[str, str]]:
    """Every ``${...}`` in ``value`` that is NEITHER a whole-value ``${runSave}``
    NOR a well-formed handle reference, as ``(token, reason)``.

    Exists because the failure this whole contract prevents is a literal
    ``${...}`` reaching the wire: a typo'd token that simply did not match
    HANDLE_REF_RE would otherwise be forwarded verbatim and the seam would resolve
    an object named ``${handles.rp0}``. Reasons are named rather than pooled so a
    spec author reads WHICH mistake was made.

    ``${runSave}`` is legal ONLY as the WHOLE value, because that is the only shape
    its substitution has: run.py replaces a step arg on whole-value equality
    (``if v == RUN_SAVE_TOKEN``) rather than by search-and-replace, so an EMBEDDED
    one is never substituted and reaches the wire as the literal text. Accepting it
    here would leave the one ``${...}`` shape this scan exists to stop."""
    if not isinstance(value, str):
        return []
    out: List[Tuple[str, str]] = []
    i = 0
    while True:
        start = value.find("${", i)
        if start < 0:
            return out
        end = value.find("}", start)
        if end < 0:
            out.append((value[start:], "unclosed ${ (no closing brace)"))
            return out
        token = value[start:end + 1]
        i = end + 1
        inner = token[2:-1]
        if token == RUN_SAVE_TOKEN:
            if value == RUN_SAVE_TOKEN:
                continue
            out.append((token,
                        "%s is substituted only as a WHOLE value (run.py replaces "
                        "the arg on whole-value equality, never in place), so an "
                        "embedded one reaches the wire verbatim"
                        % RUN_SAVE_TOKEN))
            continue
        if HANDLE_REF_RE.fullmatch(token):
            continue
        if not inner:
            out.append((token, "empty reference"))
        elif "." not in inner:
            out.append((token, "dot-less form; the only dot-less token is %s"
                        % RUN_SAVE_TOKEN))
        else:
            ref, _, field = inner.partition(".")
            if not ref:
                out.append((token, "empty <ref> before the dot"))
            elif not field:
                out.append((token, "empty <field> after the dot"))
            else:
                out.append((token,
                            "<ref> must be a label matching %s or a harness step "
                            "id, and <field> must be [A-Za-z0-9_]+"
                            % HANDLE_LABEL_RE.pattern))


def capture_step_payload(parsed_fields: Optional[Dict[str, str]]) -> Dict[str, str]:
    """The capturable payload of ONE parsed seam response line: every field except
    the four envelope keys, percent-DECODED.

    ``ut`` and ``msg`` are captured like any other key -- a ``${x.ut}`` is a
    legitimate TimeJump input, and a refusal reason is a legitimate thing to fold
    into a later step. The CALLER decides whether the step qualifies (only a
    verdict=OK step captures at all): a refusal's payload is diagnostic, not a
    handle source."""
    if not parsed_fields:
        return {}
    return {k: percent_decode(v) for k, v in parsed_fields.items()
            if k not in SEAM_RESPONSE_ENVELOPE_KEYS}


def substitute_handle_refs(value, store: Optional[Dict[str, Dict[str, str]]]):
    """Resolve every ``${ref.field}`` in one value against ``store``
    (ref -> field map). Returns ``(new_value, substitutions, unresolved)``.

    ``substitutions`` rows are ``{"ref": token, "value": resolved}``;
    ``unresolved`` rows are ``{"ref": token, "kind": ..., "reason": ...}``, where
    ``kind`` is UNRESOLVED_HANDLE_NO_SUCH_FIELD or UNRESOLVED_HANDLE_NO_PAYLOAD.
    The ``kind`` is what lets the CALLER decide who owns the driver stage (see the
    constants' comment); ``reason`` stays the human sentence and is never parsed.
    A value carrying an unresolved reference is still returned with its RESOLVABLE
    tokens replaced, but the caller must treat a non-empty ``unresolved`` as
    terminal: the contract is that no ``${...}`` text ever reaches the wire.

    A non-string value passes through untouched (a TOML int budget is not a
    template), which is what keeps every pre-R10 arg table byte-identical."""
    if not isinstance(value, str):
        return value, [], []
    refs = find_handle_refs(value)
    if not refs:
        return value, [], []
    table = store or {}
    subs: List[Dict[str, str]] = []
    unresolved: List[Dict[str, str]] = []
    out = value
    for token, ref, field in refs:
        fields = table.get(ref)
        if fields is None:
            unresolved.append({"ref": token,
                               "kind": UNRESOLVED_HANDLE_NO_PAYLOAD,
                               "reason": "no captured payload for %r (the step "
                                         "either did not run or did not answer OK)"
                                         % ref})
            continue
        if field not in fields:
            unresolved.append({"ref": token,
                               "kind": UNRESOLVED_HANDLE_NO_SUCH_FIELD,
                               "reason": "%r answered OK but its payload has no "
                                         "field %r (fields: %s)"
                                         % (ref, field,
                                            ",".join(fields) or "<none>")})
            continue
        resolved = fields[field]
        offset = HANDLE_REF_RE.fullmatch(token).group(3)
        if offset:
            try:
                resolved = repr(float(resolved) + float(offset))
            except ValueError:
                unresolved.append({"ref": token,
                                   "kind": UNRESOLVED_HANDLE_NO_SUCH_FIELD,
                                   "reason": "%r field %r is %r, not a number, so the "
                                             "offset %s cannot apply"
                                             % (ref, field, fields[field], offset)})
                continue
        out = out.replace(token, resolved)
        subs.append({"ref": token, "value": resolved})
    return out, subs, unresolved


def substitute_step_args(args: Optional[Dict], store: Optional[Dict[str, Dict[str, str]]]):
    """``substitute_handle_refs`` over one step's arg table. Returns
    ``(new_args, substitutions, unresolved)`` where each row additionally carries
    ``arg`` (the arg key), which is what the result record's ``substitutions``
    list and the ``substituted ...`` log line are built from."""
    out: Dict = {}
    subs: List[Dict[str, str]] = []
    unresolved: List[Dict[str, str]] = []
    for key, value in (args or {}).items():
        new_value, s, u = substitute_handle_refs(value, store)
        out[key] = new_value
        for row in s:
            subs.append({"arg": str(key), "ref": row["ref"], "value": row["value"]})
        for row in u:
            unresolved.append({"arg": str(key), "ref": row["ref"],
                               "kind": row["kind"], "reason": row["reason"]})
    return out, subs, unresolved


def substitute_mission_params(params, store: Optional[Dict[str, Dict[str, str]]],
                              _path: str = ""):
    """``substitute_handle_refs`` over a ``[driver.missionParams]`` block, walking
    dicts and lists RECURSIVELY and touching STRING leaves only.

    Numbers and bools pass through untouched: they are tuning values, never
    templates, and coercing one would silently change a mission's parsed params.
    Each row's ``arg`` is the dotted path to the leaf (``rewindPointId``,
    ``slots.0``), so a substitution row names something a spec author can find."""
    subs: List[Dict[str, str]] = []
    unresolved: List[Dict[str, str]] = []
    if isinstance(params, dict):
        out_d: Dict = {}
        for key, value in params.items():
            child = "%s.%s" % (_path, key) if _path else str(key)
            out_d[key], s, u = substitute_mission_params(value, store, child)
            subs.extend(s)
            unresolved.extend(u)
        return out_d, subs, unresolved
    if isinstance(params, list):
        out_l: List = []
        for idx, value in enumerate(params):
            child = "%s.%d" % (_path, idx) if _path else str(idx)
            new_value, s, u = substitute_mission_params(value, store, child)
            out_l.append(new_value)
            subs.extend(s)
            unresolved.extend(u)
        return out_l, subs, unresolved
    new_value, s, u = substitute_handle_refs(params, store)
    for row in s:
        subs.append({"arg": _path, "ref": row["ref"], "value": row["value"]})
    for row in u:
        unresolved.append({"arg": _path, "ref": row["ref"], "kind": row["kind"],
                           "reason": row["reason"]})
    return new_value, subs, unresolved


def handle_ref_step_index(ref: str, step_labels: Dict[str, int],
                          step_count: int) -> Optional[int]:
    """The zero-based step index a ``<ref>`` names -- a declared label first, then
    the index-derived harness id -- or None when it names neither.

    Label wins over id by construction rather than by tie-break: a label cannot
    start with a digit (HANDLE_LABEL_RE), so the two namespaces are disjoint."""
    if ref in step_labels:
        return step_labels[ref]
    for i in range(step_count):
        if step_id_for_index(i) == ref:
            return i
    return None


def _walk_mission_param_strings(params, _path: str = "") -> List[Tuple[str, str]]:
    """Every STRING leaf of a missionParams block as ``(dotted path, value)``.

    The read-only twin of ``substitute_mission_params``' walk: validate_spec needs
    the same leaves the substitution will touch, and deriving them from one shape
    definition is what keeps the STATIC tier from validating a set of leaves the
    RUNTIME tier does not substitute (or the reverse)."""
    out: List[Tuple[str, str]] = []
    if isinstance(params, dict):
        for key, value in params.items():
            child = "%s.%s" % (_path, key) if _path else str(key)
            out.extend(_walk_mission_param_strings(value, child))
        return out
    if isinstance(params, list):
        for idx, value in enumerate(params):
            child = "%s.%d" % (_path, idx) if _path else str(idx)
            out.extend(_walk_mission_param_strings(value, child))
        return out
    if isinstance(params, str):
        out.append((_path, params))
    return out


def handle_ref_fault(ref: str, consumer_index: int, steps: Sequence[Dict],
                     step_labels: Dict[str, int]) -> str:
    """The STATIC fault in one ``<ref>`` read at ``consumer_index``, or "" when the
    reference is sound. One definition, used for both step args and missionParams,
    so the two consumers cannot drift on which references are legal.

    ``consumer_index`` is the index the reference must be strictly EARLIER than:
    the consuming step's own index for a step arg, the MISSION step's index for a
    missionParams leaf. The four faults are the four a TOML author can make, and
    every one of them is a KSP boot saved."""
    target = handle_ref_step_index(ref, step_labels, len(steps))
    if target is None:
        return ("%r names no step label and no harness step id in this spec"
                % ref)
    if target >= consumer_index:
        return ("%r names driver.steps[%d], which is not EARLIER than this "
                "reference; a payload exists only once its step has answered"
                % (ref, target))
    ref_step = steps[target] or {}
    if ref_step.get("phase") == "mission":
        return ("%r names driver.steps[%d], a mission-phase step: it writes "
                "nothing to the seam channel and has no response payload"
                % (ref, target))
    expect = ref_step.get("expect", "OK")
    if expect != "OK":
        return ("%r names driver.steps[%d] whose expect is %r; only a verdict=OK "
                "step captures a payload, so this reference can never resolve"
                % (ref, target, expect))
    return ""


# ---------------------------------------------------------------------------
# Logging format (pure). run.py writes these to harness/results/<runId>.log.
# ---------------------------------------------------------------------------


def format_log_line(level: str, step: str, message: str) -> str:
    """Format one harness-log line: ``[Harness][LEVEL][Step] message``.

    Mirrors ParsekLog's ``[Parsek][LEVEL][Subsystem]`` and the provisioner's
    ``[Provision][LEVEL][Step]`` (design Diagnostic Logging). ``level`` /
    ``step`` are passed through so a caller typo is visible, not swallowed.
    """
    return "[Harness][%s][%s] %s" % (level, step, message)


# ---------------------------------------------------------------------------
# Named line parsers (design "named line parsers"). All pure over strings.
# ---------------------------------------------------------------------------


@dataclass(frozen=True)
class BatchComplete:
    total: int
    passed: int
    failed: int
    skipped: int
    category: str
    scene: str


_BATCH_RE = re.compile(
    r"BATCH_COMPLETE v1 "
    r"total=(?P<total>\d+) passed=(?P<passed>\d+) failed=(?P<failed>\d+) "
    r"skipped=(?P<skipped>\d+) category=(?P<category>\S+) scene=(?P<scene>\S+)"
)


def parse_batch_complete_line(line: str) -> Optional[BatchComplete]:
    """Parse an M-A3 ``BATCH_COMPLETE v1`` line into its tally.

    ``line`` may carry the ``[Parsek][INFO][TestRunner]`` prefix; only the
    ``BATCH_COMPLETE v1 ...`` span is matched. Returns None for anything that is
    not a v1 line -- crucially a FUTURE ``BATCH_COMPLETE v2`` line returns None
    (contract guard, design Test Plan): a v1 harness must NOT silently misparse a
    v2 tally. The regex ends at the six fixed tokens in fixed order (the frozen
    orchestrator contract, InGameTestRunner.FormatBatchCompleteLine).
    """
    if line is None:
        return None
    m = _BATCH_RE.search(line)
    if not m:
        return None
    return BatchComplete(
        total=int(m.group("total")),
        passed=int(m.group("passed")),
        failed=int(m.group("failed")),
        skipped=int(m.group("skipped")),
        category=m.group("category"),
        scene=m.group("scene"),
    )


def find_batch_complete_lines(log_text: str) -> List[BatchComplete]:
    """Parse every ``BATCH_COMPLETE v1`` line in a KSP.log body (multi-category
    autorun emits per-token + aggregate lines, design edge 19)."""
    out: List[BatchComplete] = []
    for line in (log_text or "").splitlines():
        bc = parse_batch_complete_line(line)
        if bc is not None:
            out.append(bc)
    return out


def select_batch_complete(
    batches: Sequence[BatchComplete], category: str, scene: Optional[str] = None
) -> Optional[BatchComplete]:
    """Select the BATCH_COMPLETE line matching the driven category (+ scene when
    given), design edge 19. Exact category match; if a scene is supplied it must
    also match. Returns None when no line matches (a declared category with no
    per-token line -> the caller reds batch-incomplete)."""
    for bc in batches:
        if bc.category == category and (scene is None or bc.scene == scene):
            return bc
    return None


# ---------------------------------------------------------------------------
# Multi-category BATCH_COMPLETE aggregate (M-A5.1 revision of design note N3).
# A RunTests step with multiple categories ("A,B") or the literal "all" drives the
# M-A3 multi-category autorun: each constituent RunCategory batch emits its OWN
# per-category BATCH_COMPLETE line, then H1's multi-category driver emits ONE final
# aggregate line with category=multi:<count> carrying the UNION tally (design
# design-autotest-autorun-hooks.md ~270). v1's single-batch parser (select_batch_complete
# exact-category match) never matched such a selector: no per-category line carries
# "A,B", so the run false-reds batch-incomplete. This resolves that.
# ---------------------------------------------------------------------------

# The aggregate line's category token: "multi:<count>" (design M-A3 ~270). Anchored
# so a real C# category name (alphanumerics) can never be mistaken for the aggregate.
_MULTI_CATEGORY_RE = re.compile(r"^multi:(\d+)$")


def is_multi_category_selector(selector: Optional[str]) -> bool:
    """True when a RunTests/autorun selector drives MORE THAN ONE category and the
    M-A3 multi-category autorun therefore emits a category=multi:<count> aggregate.

    Two forms drive multiple categories (design M-A3 "Multi-category selector"): the
    literal ``all`` and a comma-separated token list. A single bare category token
    drives one batch + one BATCH_COMPLETE line (no aggregate). A None/empty selector
    (a seam-only scenario with no batch) is not multi.
    """
    if not selector:
        return False
    s = selector.strip()
    return s == "all" or "," in s


def parse_batch_selector_categories(selector: Optional[str]) -> List[str]:
    """The constituent categories a RunTests/autorun selector names, in order.

    The wire form is what the C# seam splits on: a comma list, whitespace around a
    token ignored. Returns:

      - ``[]`` for None / empty / whitespace-only (no batch, or the RunAll shape a
        spec expresses by omitting the arg entirely);
      - ``["all"]`` for the literal RunAll token. It is returned as a one-element
        list so callers can treat every selector uniformly, but it is NEVER an
        enumeration: "all" is whatever the assembly declares at run time, which is
        why validate_spec refuses it on a batch-owning spec. Compare against
        ``INGAME_RUNALL_CATEGORY`` before reading the list as constituents.
      - the stripped, non-empty tokens in declaration order otherwise. Order is
        preserved (not sorted, not de-duplicated) because it is the order the
        runner executes the batches in and the order an error message should name
        them in; ``selector_has_malformed_tokens`` is what rejects a duplicate.
    """
    if not selector:
        return []
    s = str(selector).strip()
    if not s:
        return []
    if s == INGAME_RUNALL_CATEGORY:
        return [INGAME_RUNALL_CATEGORY]
    return [tok.strip() for tok in s.split(",") if tok.strip()]


def selector_has_malformed_tokens(selector: Optional[str]) -> Optional[str]:
    """Why ``selector`` is a malformed comma list, or None when it is well formed.

    Truthy exactly when malformed, and the string names the defect so validate_spec
    can quote it rather than emit a bare "invalid". Two defects, both of which
    ``parse_batch_selector_categories`` would otherwise silently absorb into a
    SHORTER constituent list than the author wrote - and a shorter list is the
    unsafe direction, because the per-constituent admission gate then has fewer
    categories to demand pins for than the runner will actually batch:

      - an EMPTY token (``"A,,B"``, ``"A,"``, a leading comma). The C# split keeps
        the empty entry; whether the runner skips it or runs a category named ""
        is not something a spec should be allowed to discover on the instance.
      - a DUPLICATE token (``"A,A"``). The runner would batch A twice and print two
        ``category=A`` lines, so a single pinned line is satisfied while one of the
        two batches is entirely ungated - the two-RunTests-steps dodge wearing a
        different hat.

    A single bare category and the RunAll token are both well formed here; this
    function judges the LIST shape only, never whether a token names a real
    category (that is the tally cross-check's job) and never whether "all" is
    admissible (that is validate_spec's).
    """
    if not selector:
        return None
    s = str(selector).strip()
    if not s or s == INGAME_RUNALL_CATEGORY or "," not in s:
        return None
    raw = [tok.strip() for tok in s.split(",")]
    if any(not tok for tok in raw):
        return ("it contains an EMPTY category token (a doubled, leading or "
                "trailing comma)")
    seen: List[str] = []
    for tok in raw:
        if tok in seen:
            return ("it names %r more than once, so that category would be "
                    "batched twice and a single pinned line would leave one of "
                    "the two batches ungated" % tok)
        seen.append(tok)
    return None


def _is_aggregate(bc: BatchComplete) -> bool:
    return _MULTI_CATEGORY_RE.match(bc.category or "") is not None


def aggregate_category_count(bc: BatchComplete) -> Optional[int]:
    """The ``<count>`` an aggregate ``category=multi:<count>`` line declares, or None
    when ``bc`` is not an aggregate (design M-A3 ~270). This READS the regex count
    group v1 parsed but never cross-checked (SF2 / NIT 2): the count is the number of
    categories the multi-category autorun ran, so exactly that many per-category
    BATCH_COMPLETE lines must be present -- resolve_batch_complete gates on it."""
    m = _MULTI_CATEGORY_RE.match(bc.category or "")
    return int(m.group(1)) if m else None


def select_aggregate_batch_complete(
    batches: Sequence[BatchComplete],
) -> Optional[BatchComplete]:
    """Return the multi-category AGGREGATE BATCH_COMPLETE line (category
    ``multi:<count>``), or None when absent (design M-A3 ~270).

    The aggregate's ``failed`` is the UNION failed count across every category, so
    ``failed == 0`` on the aggregate is necessary (though the caller also cross-checks
    the per-category lines, see resolve_batch_complete) for ALL categories to have
    passed. A missing aggregate is NOT this function's concern -- resolve_batch_complete
    classifies a missing aggregate with per-category lines present as a defined fault.
    Likewise a DUPLICATE aggregate (two ``multi:<count>`` lines) is resolve_batch_complete's
    concern (item 10): this returns the FIRST for its `failed`, but resolve_batch_complete
    reds the duplicate as a defined fault rather than silently first-winning.
    """
    for bc in batches:
        if _is_aggregate(bc):
            return bc
    return None


@dataclass(frozen=True)
class BatchCompleteSelection:
    present: bool             # a usable gating BATCH_COMPLETE line was resolved
    failed: Optional[int]     # the gating failed count (aggregate UNION for multi)
    category: Optional[str]
    scene: Optional[str]
    multi: bool               # the selector drove multiple categories
    aggregate_missing: bool   # multi selector, per-category lines present, NO aggregate
    per_category_count: int   # non-aggregate BATCH_COMPLETE lines seen
    # SF2: aggregate present but its multi:<count> != per_category_count (a category
    # batch was cut off, or an unexpected extra batch appeared). A defined fault,
    # same treatment as aggregate_missing (present=False), never a silent pass.
    category_count_mismatch: bool = False
    expected_category_count: Optional[int] = None  # the aggregate's declared <count>
    # Item 10: MORE THAN ONE category=multi:<count> aggregate line present. Two aggregates
    # mean the multi-category summary emitted twice (a duplicated / concatenated run); a
    # silent first-wins could gate green off the wrong summary. A defined fault, same
    # treatment as aggregate_missing (present=False), never a silent pass.
    duplicate_aggregate: bool = False
    # HARNESS-GATES-ON-THE-FIRST-OF-TWO-SAME-CATEGORY-BATCHES. A single-category selector
    # the spec drives N times (N RunTests steps naming it, admitted through the
    # batchVacuityOptOut escape) owes N per-category lines. ``matched_runs`` is how many
    # lines matched, ``expected_runs`` is N, and ``runs_short`` (fewer lines than N, i.e.
    # a later batch cut off before its BATCH_COMPLETE) is a defined fault with the same
    # treatment as aggregate_missing (present=False), never a pass off the first line.
    matched_runs: int = 0
    expected_runs: int = 1
    runs_short: bool = False
    # The ``failed`` count ``parsek-test-results.txt`` can corroborate. The runner's
    # results file keeps the LAST status per test per scene, so a category batched twice
    # in one scene shows only the second batch there while ``failed`` sums both. The
    # results-count cross-check compares against this; ``failed`` is what gates.
    results_comparable_failed: Optional[int] = None


def resolve_batch_complete(
    batches: Sequence[BatchComplete], selector: Optional[str], scene: Optional[str] = None,
    expected_runs: int = 1,
) -> BatchCompleteSelection:
    """Resolve the gating BATCH_COMPLETE line for a driven selector (M-A5.1 N3).

    Single-category selector: EVERY per-category line naming the category gates, not
    the first one (HARNESS-GATES-ON-THE-FIRST-OF-TWO-SAME-CATEGORY-BATCHES: L13 drives
    one category twice, and its second batch's ``failed=1`` was never read). ``failed``
    is the SUM over the matching lines, and fewer matching lines than
    ``expected_runs`` (the number of RunTests steps that drive the category) is a
    defined fault: ``present=False`` + ``runs_short=True``. An empty selector (a
    seam-only scenario) keeps v1's first-line read. Multi-category selector ("all" / "A,B"): the gating line is the
    ``category=multi:<count>`` AGGREGATE, whose ``failed`` is the UNION across every
    category. Two invariants this enforces that v1 could not:

    - ``failed == 0`` means ALL categories passed. The gating ``failed`` is the MAX of
      the aggregate's union count and the sum of the per-category lines' failed counts,
      so a mis-summarized aggregate that under-reports (``multi:2 ... failed=0`` while a
      per-category line shows ``failed=3``) can NEVER read as an all-passed run.
    - A MISSING aggregate with per-category lines PRESENT is a DEFINED FAULT (the
      multi-category run emitted category batches but was cut off before H1's summary,
      or the aggregate emit failed): ``present=False`` + ``aggregate_missing=True`` so
      the caller reds batch-incomplete. It NEVER silently falls back to a per-category
      line as an all-passed pass (the regression this guards: a truncated multi-category
      run reading green off one category's line).
    - An aggregate whose declared ``multi:<count>`` does NOT equal the number of
      per-category lines present is a DEFINED FAULT (SF2): the count is the number of
      categories the autorun ran (design M-A3 ~270), so exactly that many per-category
      BATCH_COMPLETE lines must be present. FEWER lines than the count means a category
      batch was cut off before its BATCH_COMPLETE; MORE lines than the count means an
      unexpected extra batch (the aggregate and the per-category stream disagree). BOTH
      red via STRICT EQUALITY (design M-A3: one per-category line per sequentially-run
      token, so the count IS the line count): ``present=False`` + ``category_count_
      mismatch=True``, never a silent pass off a mis-counted aggregate.
    """
    per_category = [bc for bc in batches if not _is_aggregate(bc)]
    if not is_multi_category_selector(selector):
        if not selector:
            sel = batches[0] if batches else None
            return BatchCompleteSelection(
                present=sel is not None,
                failed=(sel.failed if sel else None),
                category=(sel.category if sel else None),
                scene=(sel.scene if sel else None),
                multi=False, aggregate_missing=False,
                per_category_count=len(per_category),
                category_count_mismatch=False, expected_category_count=None,
                matched_runs=(1 if sel else 0),
                results_comparable_failed=(sel.failed if sel else None))
        matches = [bc for bc in batches
                   if bc.category == selector and (scene is None or bc.scene == scene)]
        expected = max(1, int(expected_runs or 1))
        runs_short = bool(matches) and len(matches) < expected
        # The results file keeps the last status per test per scene, so only the last
        # line of each scene is what it can corroborate.
        last_by_scene: Dict[Optional[str], int] = {}
        for bc in matches:
            last_by_scene[bc.scene] = bc.failed
        first = matches[0] if matches else None
        return BatchCompleteSelection(
            present=bool(matches) and not runs_short,
            failed=(sum(bc.failed for bc in matches) if matches else None),
            category=(first.category if first else None),
            scene=(first.scene if first else None),
            multi=False, aggregate_missing=False,
            per_category_count=len(per_category),
            category_count_mismatch=False, expected_category_count=None,
            matched_runs=len(matches), expected_runs=expected, runs_short=runs_short,
            results_comparable_failed=(sum(last_by_scene.values()) if matches else None))

    aggregates = [bc for bc in batches if _is_aggregate(bc)]
    if len(aggregates) > 1:
        # Item 10: two multi:<count> aggregate lines -> a defined fault (the summary
        # emitted twice); never silently first-win one. present=False reds
        # batch-incomplete; the distinct duplicate_aggregate flag names the reason.
        return BatchCompleteSelection(
            present=False, failed=None, category=aggregates[0].category,
            scene=aggregates[0].scene, multi=True, aggregate_missing=False,
            per_category_count=len(per_category),
            category_count_mismatch=False,
            expected_category_count=aggregate_category_count(aggregates[0]),
            duplicate_aggregate=True)

    agg = select_aggregate_batch_complete(batches)
    if agg is not None:
        expected_n = aggregate_category_count(agg)  # the multi:<count> the regex parses
        if expected_n is not None and expected_n != len(per_category):
            # STRICT EQUALITY (SF2): the aggregate claims a category count the
            # per-category stream does not match -> a defined fault, never a silent
            # pass. present=False so the caller reds batch-incomplete (same treatment
            # as a missing aggregate); the distinct category_count_mismatch flag names
            # the reason.
            return BatchCompleteSelection(
                present=False, failed=None, category=agg.category, scene=agg.scene,
                multi=True, aggregate_missing=False,
                per_category_count=len(per_category),
                category_count_mismatch=True, expected_category_count=expected_n)
        # The gating failed is the UNION; take the larger of the aggregate's count and
        # the per-category sum so failed==0 can never hide a category that reported
        # failures (defends against a mis-summarized aggregate).
        per_cat_failed = sum(bc.failed for bc in per_category)
        effective_failed = max(agg.failed, per_cat_failed)
        return BatchCompleteSelection(
            present=True, failed=effective_failed, category=agg.category,
            scene=agg.scene, multi=True, aggregate_missing=False,
            per_category_count=len(per_category),
            category_count_mismatch=False, expected_category_count=expected_n,
            matched_runs=1, results_comparable_failed=effective_failed)

    # Multi selector, no aggregate line. Per-category lines present -> a defined fault
    # (never a silent pass off a per-category line). No lines at all -> a plain
    # batch-absent (batch never started), same as the single-category empty case.
    return BatchCompleteSelection(
        present=False, failed=None, category=None, scene=None,
        multi=True, aggregate_missing=(len(per_category) > 0),
        per_category_count=len(per_category),
        category_count_mismatch=False, expected_category_count=None)


def spec_batch_selectors(spec: Dict) -> List[Optional[str]]:
    """Every batch selector a spec drives, in order: one entry per RunTests step (its
    ``category`` arg verbatim, None when absent), else the ``[driver.autorun]`` tests
    selector, else ``[]`` (a seam-only spec). The run-time batch gate
    (``resolve_spec_batch_complete``) reads ALL of them; reading only the first is
    the hole HARNESS-GATES-ON-THE-FIRST-OF-TWO-SAME-CATEGORY-BATCHES closed."""
    driver = (spec or {}).get("driver", {}) or {}
    selectors = [((step or {}).get("args", {}) or {}).get("category")
                 for step in (driver.get("steps", []) or [])
                 if (step or {}).get("cmd") == "RunTests"]
    if selectors:
        return selectors
    autorun = driver.get("autorun")
    if isinstance(autorun, dict) and autorun.get("tests"):
        return [autorun.get("tests")]
    return []


def resolve_spec_batch_complete(
    batches: Sequence[BatchComplete], selectors: Sequence[Optional[str]]
) -> BatchCompleteSelection:
    """Resolve the gating BATCH_COMPLETE selection over EVERY batch a spec drives.

    ``selectors`` is one entry per RunTests step in step order (or the single autorun
    selector; empty for a seam-only spec). One step resolves exactly as
    ``resolve_batch_complete`` does. A selector repeated N times owes N matching lines
    (``expected_runs``). Several DISTINCT selectors are resolved one by one and combined:
    ``present`` only when every one is present, ``failed`` summed, every defined-fault
    flag OR-ed, so no batch the spec drove can sit outside the gate (the shape
    validate_spec admits only behind batchVacuityOptOut, and only for single named
    categories)."""
    if not selectors:
        return resolve_batch_complete(batches, None)
    counts: Dict[Optional[str], int] = {}
    for sel in selectors:
        counts[sel] = counts.get(sel, 0) + 1
    if len(counts) == 1:
        (only, n), = counts.items()
        return resolve_batch_complete(batches, only, expected_runs=n)
    parts = [resolve_batch_complete(batches, sel, expected_runs=n)
             for sel, n in counts.items()]
    present = all(p.present for p in parts)
    return BatchCompleteSelection(
        present=present,
        failed=(sum(p.failed for p in parts) if present else None),
        category=",".join(str(sel) for sel in counts),
        scene=parts[0].scene,
        multi=any(p.multi for p in parts),
        aggregate_missing=any(p.aggregate_missing for p in parts),
        per_category_count=parts[0].per_category_count,
        category_count_mismatch=any(p.category_count_mismatch for p in parts),
        expected_category_count=None,
        duplicate_aggregate=any(p.duplicate_aggregate for p in parts),
        matched_runs=sum(p.matched_runs for p in parts),
        expected_runs=sum(p.expected_runs for p in parts),
        runs_short=any(p.runs_short for p in parts),
        results_comparable_failed=(sum(p.results_comparable_failed for p in parts)
                                   if present else None))


# ---------------------------------------------------------------------------
# Anti-vacuity gate for in-game batch contracts (the "GREEN over ZERO executed
# tests" class, proved live on B10-career-passive-safety 2026-07-26).
#
# THE DEFECT THIS EXISTS FOR. B10 declared `RunTests category="RecordingInvariants"`
# and gated the batch on the single contract `BATCH_COMPLETE v1 .* failed=0\b`.
# Both RecordingInvariants tests are Scene = FLIGHT; B10's fresh-career fixture has
# zero VESSEL nodes, so TestCommandLoadGame.DecideLoadRoute takes the
# NoVesselSpaceCenter route and the batch runs at the Space Center. Every test was
# scene-eligibility skipped and the runner emitted
#   BATCH_COMPLETE v1 total=2 passed=0 failed=0 skipped=2 category=... scene=SPACECENTER
# which SATISFIES `failed=0` - a shipped daily scenario reading GREEN while executing
# ZERO tests, indefinitely. `failed=0` alone cannot distinguish "everything passed"
# from "nothing ran".
#
# THE RULE. A spec that OWNS a batch (a RunTests step or an [driver.autorun] block)
# must carry a logContracts.required pin that a VACUOUS batch cannot satisfy. This is
# NOT checked syntactically (a syntactic "must contain total=" rule is itself a
# tautology - `total=\d+` pins nothing). It is checked by CONSTRUCTION: synthesize
# every BATCH_COMPLETE line a vacuous batch could emit and confirm the spec's own
# patterns REJECT each one. A contract that accepts any of them is rejected at
# spec-validation time, before KSP is ever launched.
#
# WHAT COUNTS AS VACUOUS. The runner's tally always satisfies
# total == passed + failed + skipped (Passed/Failed/Skipped are recounted over the
# same `considered` set, InGameTestRunner.RunBatch). So `passed == 0 and failed == 0`
# forces `total == skipped`: the empty batch (all zero) and the all-skipped batch are
# the SAME one-parameter family, enumerated over `skipped`.
#
# EXACTLY WHAT THE GATE GUARANTEES, and the three ways it could be dodged before the
# 2026-07-26 review hardening closed them. The probe family covers ONE batch driven by
# ONE named category, so the guarantee only holds when the spec drives exactly that:
#   1. TWO RunTests steps - only the FIRST category was probed (and `batch_owners`
#      counts 1 for any n > 0), so a whole-tally pin on the first left the second
#      batch entirely ungated. CLOSED by SINGLE_BATCH_SELECTOR_RULE below: more than
#      one RunTests step is an ERROR.
#   2. A MULTI-category selector ("all" or "A,B") - the run-time gate is the
#      `category=multi:<n>` AGGREGATE, whose tally sums every constituent, so an
#      aggregate pin cannot express "category B was not vacuous" and a
#      single-constituent pin trivially rejects the OTHER constituent's probes for
#      the wrong reason (category-token mismatch). CLOSED FAIL-CLOSED from
#      2026-07-26 to 2026-09-07 by SINGLE_BATCH_SELECTOR_RULE refusing every multi
#      selector outright.
#      AMENDED 2026-09-07 - the comma list is now ADMISSIBLE, "all" is not. The
#      aggregate never grew a per-constituent surface and it did not need to: the
#      runner ALREADY emits one per-category BATCH_COMPLETE line per constituent
#      (TestRunnerShortcut's multi-category driver runs one RunCategory batch per
#      token and prints the aggregate last), and `evaluate_expectations` searches
#      every required pattern over the whole log independently. So per-constituent
#      non-vacuity IS expressible: one whole pin per constituent, each probed
#      against ONLY its own category's patterns. Filtering the probe input to the
#      constituent's own patterns is what closes the original dodge - a pattern for
#      category A rejects every B-probe by token mismatch, i.e. for the wrong
#      reason, so B's probe must never be shown A's pattern. "all" stays an ERROR
#      because its constituent set is not enumerable from the spec (it is whatever
#      the assembly declares at run time), so "every constituent is pinned" cannot
#      be decided statically at all.
#   3. TWO BATCH_COMPLETE patterns satisfied by DIFFERENT log lines -
#      `evaluate_expectations` re.searches each required pattern over the whole log
#      independently, so ANDing them against one synthesized probe was too weak.
#      CLOSED in batch_contract_vacuity_gap: discrimination now requires ONE single
#      pattern to reject the entire vacuous family.
# What the gate still does NOT do, stated plainly: it blocks only `passed == 0`. The
# `passed=[1-9][0-9]*` form its own error message recommends accepts 1-of-42. That
# form is for a spec whose exact split has not been measured yet; pin the whole tally
# as soon as a live run gives you one.
# ---------------------------------------------------------------------------

# The opt-out lives in [expectations.logContracts] beside the contract it exempts.
# It is deliberately two keys: a bare bool could drift in unexplained, so the reason
# is REQUIRED and a spec author has to write down why the batch cannot be pinned.
BATCH_VACUITY_OPT_OUT_KEY = "batchVacuityOptOut"
BATCH_VACUITY_OPT_OUT_REASON_KEY = "batchVacuityOptOutReason"

# The shape the anti-vacuity guarantee is defined over. Quoted verbatim in the
# validate_spec errors so a rejected spec author reads the reason, not just the rule.
#
# The NAME is kept from the 2026-07-26 rule it supersedes (it is quoted by id in
# several test messages and in the design doc), but the rule it states is the
# 2026-09-07 amendment: ONE RunTests step still, and a comma list now admitted on
# proof rather than refused on shape.
SINGLE_BATCH_SELECTOR_RULE = (
    "a batch-owning spec must drive exactly ONE RunTests step, and EVERY category "
    "that step names must carry its own whole BATCH_COMPLETE pin: a single category "
    "is probed directly, and a comma list is admitted only when each constituent's "
    "OWN pattern (never a sibling constituent's) rejects that constituent's entire "
    "vacuous family; the selector 'all' is refused outright because its constituent "
    "set is not enumerable from the spec")

# ---------------------------------------------------------------------------
# R5: the ISOLATED batch argument.
#
# `RunTests` gained an optional `isolated` arg (and `[driver.autorun]` an optional
# `isolated` bool) selecting InGameTestRunner's OTHER batch entry point. See
# derive_batch_tally for what changes inside the runner. What matters HERE is that
# the flag silently changes which tests execute, so every way of getting it wrong
# must be an ERROR at spec-validation time, before KSP is launched:
#
#   - a value that is not the string "true"/"false". The wire encoding is
#     run.py::encode_value == str(value), so the TOML bool `isolated = true`
#     travels as the token `isolated=True`, which the C# parse REJECTS
#     (TestCommandRunTests.TryParseIsolatedArg is case-sensitive by design). Left
#     unchecked the author would burn a full KSP boot to learn about a capital T.
#   - the arg on a step that is not RunTests. No other verb reads it, so it would
#     be silently inert -- and inert in the direction of "the author thinks the
#     batch is isolated and it is not", which produces an all-skipped tally that
#     reads as a Parsek regression.
#   - the key one TOML table too high (`driver.steps[i].isolated` instead of
#     `...args.isolated`, or `[driver]`/spec-root instead of `[driver.autorun]`).
#     Same silent-inert failure, same wrong direction. This mirrors the
#     misplaced-key guards already written for skipTailOnUnmetMission and
#     batchVacuityOptOut, both added after the same class of silent drop.
#   - `[driver.autorun] isolated` with no `tests`: nothing auto-runs, so the arm
#     is inert. The C# side WARNs on this at startup; a spec can be checked
#     statically, so here it is an error.
#
# The flag is deliberately NOT part of the selector string. See
# TestRunnerShortcut.EnvIsolatedVar for why a prefix would break the anti-vacuity
# probe family.
# ---------------------------------------------------------------------------

BATCH_ISOLATED_KEY = "isolated"

# The only two tokens the seam's TryParseIsolatedArg accepts, as TOML strings.
BATCH_ISOLATED_VALUES: Tuple[str, ...] = ("true", "false")

# ---------------------------------------------------------------------------
# R12 CLOSED-VALUE ARGS. Two verb-scoped args landed with R12, and both parse
# fail-closed and CASE-SENSITIVELY in C# (TestCommandLoadGame's scene= and
# TestCommandSimulateSwitchClick's site=, each modelled on TryParseIsolatedArg).
# So unlike `isolated`, a bad spelling is not silently inert - the seam answers a
# typed REJECTED. Validating them here is therefore not about closing a fail-open;
# it is about not burning a whole KSP boot to learn about a capital T, which is the
# same argument the isolated guard above makes and the same job validate_spec has
# everywhere else.
#
# Only the SPELLING is closed here: `site=ts` / `site=ksc` (the Tracking Station Fly and
# the KSC marker Fly, two-phase, each issued from its own scene) are as legal as `map`.
#
# `scene=flight` is absent from the accepted set on purpose and is not an oversight
# to be "fixed": a forced FLIGHT boot is not expressible (the focusable route needs
# an in-range activeVesselIdx only the save supplies) and it would widen known-gate
# 6, since the FLIGHT route deliberately does not run UpdateScenarioModules.
LOADGAME_SCENE_KEY = "scene"
LOADGAME_SCENE_VALUES: Tuple[str, ...] = ("spacecenter", "trackstation")

# RF-3/A1 `LoadGame allowLiveRecorder=`: the ONE opt-in past the `recording-active`
# dispatch guard, and only while a re-fly session marker is live. It exists because an
# F9 mid re-fly is a state ORDINARY PLAY reaches and the seam could not drive it at
# all - stopping the recorder first changes what the experiment observes, since a load
# WITH a live recorder is the event the guard describes.
#
# `refly` is the ONLY accepted spelling and there is deliberately no `true` / `any`:
# the value names WHICH live-recorder state it excuses, so a future second case is a
# second value carrying its own state term rather than a widening of this one. The C#
# parse (TestCommandLoadGame.TryParseAllowLiveRecorder) is the scene= parse verbatim,
# so the same three faults this table catches apply. The FOURTH fault - the arg on a
# step whose runtime state carries no marker - is NOT catchable here (it is a runtime
# fact), which is why the seam still answers `recording-active` in that case rather
# than executing: the arg buys nothing on its own.
# `LoadGame focusPid=<pid>` (vessel names, 2026-10-12): fly the save's vessel with this
# persistentId instead of the save's activeVesselIdx (the Tracking Station Fly button's
# StartAndFocusVessel(save, index)); a save written outside FLIGHT stores activeVessel = 0.
# Not a closed vocabulary: validate_loadgame_focus_step checks the pid grammar and that no
# `scene=` rides beside it. Mirrored from TestCommandLoadGame (LoadGameFocusPidSourceSyncTests).
LOADGAME_FOCUS_PID_KEY = "focusPid"
LOADGAME_FOCUS_PID_REASONS: Tuple[str, ...] = (
    "focus-pid-arg-invalid", "focus-pid-scene-conflict", "focus-pid-not-found",
    "focus-pid-ambiguous",
)


def validate_loadgame_focus_step(index: int, cmd: str, step_args: Dict) -> List[str]:
    """Pre-launch check of ``focusPid=``: only LoadGame reads it, never beside ``scene=``,
    and a literal value is a positive ASCII decimal uint (a handle is left to R10)."""
    if LOADGAME_FOCUS_PID_KEY not in step_args:
        return []
    raw = str(step_args.get(LOADGAME_FOCUS_PID_KEY))
    if cmd != "LoadGame":
        return ["driver.steps[%d].args.%s: only the LoadGame verb reads it, but this step is "
                "%r -- the arg would be silently ignored" % (index, LOADGAME_FOCUS_PID_KEY, cmd)]
    errors: List[str] = []
    if "${" not in raw and not (re.fullmatch(r"[0-9]+", raw) and 0 < int(raw) <= 4294967295):
        errors.append(
            "driver.steps[%d].args.%s: %r is not a positive decimal persistentId; the seam "
            "answers REJECTED focus-pid-arg-invalid" % (index, LOADGAME_FOCUS_PID_KEY, raw))
    if LOADGAME_SCENE_KEY in step_args:
        errors.append(
            "driver.steps[%d].args.%s: a scene= route flies nothing; the seam answers REJECTED "
            "focus-pid-scene-conflict" % (index, LOADGAME_FOCUS_PID_KEY))
    return errors


LOADGAME_ALLOW_LIVE_RECORDER_KEY = "allowLiveRecorder"
LOADGAME_ALLOW_LIVE_RECORDER_VALUES: Tuple[str, ...] = ("refly",)

# `LoadGame playerLoad=true` (design-load-restores-the-save.md 4.1): the load is the PLAYER's
# load of a save file (F9, the pause-menu Load, the main-menu Load), so the applier fires
# stock's `GameEvents.onGameStatePostLoad` with the loaded game's node after
# `GamePersistence.LoadGame` succeeds and before the scene request, the point stock's
# QuickSaveLoad fires it. The next OnLoad then classifies the load `Cold` with
# `coldReason=save-file`. ABSENT is the fixture load (staging a save, picking a scene,
# focusing a vessel) with its old in-session semantics. One value, the allowLiveRecorder=
# grammar: `true` lowercase only (a TOML bool reaches the wire as `True` and is refused),
# and `false` is not a spelling - omit the arg. The C# parse is
# TestCommandLoadGame.TryParsePlayerLoad, fail-closed and case-sensitive
# (`player-load-arg-invalid`, refused at dispatch before the state terms); mirrored by
# LoadGamePlayerLoadSourceSyncTests. It relaxes no guard: a live recorder still refuses
# `recording-active` unless allowLiveRecorder=refly admits it.
LOADGAME_PLAYER_LOAD_KEY = "playerLoad"
LOADGAME_PLAYER_LOAD_VALUES: Tuple[str, ...] = ("true",)
LOADGAME_PLAYER_LOAD_INVALID_REASON = "player-load-arg-invalid"

# `LoadGame backupFault=fail` (todo PRE-PARSEK-BACKUP-HOLD): arms a ONE-SHOT fault in the
# pre-Parsek backup, so the next backup attempt fails the way a full disk does (staging
# cleaned, `FAILED to back up` Error) and the save enters the backup hold. Consumed by the
# next attempt whether or not the load reaches one; an attempt that is skipped (footprint,
# marker, brand-new save) disarms it with a Warn. One value, the playerLoad= grammar:
# `fail` lowercase only, and nothing else is a spelling - omit the arg. The C# parse is
# TestCommandLoadGame.TryParseBackupFault, fail-closed and case-sensitive
# (`backup-fault-arg-invalid`, refused at dispatch before the state terms); mirrored by
# LoadGameBackupFaultSourceSyncTests. Automation-only: nothing in a player build arms it.
LOADGAME_BACKUP_FAULT_KEY = "backupFault"
LOADGAME_BACKUP_FAULT_VALUES: Tuple[str, ...] = ("fail",)
LOADGAME_BACKUP_FAULT_INVALID_REASON = "backup-fault-arg-invalid"

# S4.4 `RecordingState awaitRecorderLive=`: a named-condition WAIT on the read verb.
# With `refly` the seam DEFERS the read (`refly-recorder-not-live`) until a recorder is
# live AND a re-fly session marker is live - the state in which a bare LoadGame refuses
# `recording-active` and the `allowLiveRecorder=refly` load is admitted - and answers on
# the first frame that holds, bounded by the verb's default 60 s deferral budget (a wait
# that never ends reaches the harness as TIMEOUT with that defer reason). It exists
# because the re-fly recorder starts asynchronously after InvokeRewind answers, so a lane
# that needs it live raced it with inert steps (todo
# REFLY-UNFLOWN-PROVISIONAL-LANES-RACE-THE-RECORDER-START). One value, the
# allowLiveRecorder grammar: the value names WHICH live state is awaited. The C# parse is
# TestCommandRecordingState.TryParseAwaitRecorderLive, fail-closed and case-sensitive
# (`await-recorder-live-arg-invalid`); RecordingStateAwaitSourceSyncTests keeps the two
# byte-equal.
RECORDINGSTATE_AWAIT_RECORDER_LIVE_KEY = "awaitRecorderLive"
RECORDINGSTATE_AWAIT_RECORDER_LIVE_VALUES: Tuple[str, ...] = ("refly",)

SWITCHCLICK_SITE_KEY = "site"
SWITCHCLICK_SITE_VALUES: Tuple[str, ...] = ("map", "ts", "ksc")

# SimulateStockSwitchClick site=ts / site=ksc, mirrored IN ORDER from the FlyRejectReasons /
# FlyErrorReasons arrays of TestCommands/TestCommandSimulateSwitchClick.FlySites.cs
# (SwitchClickFlySourceSyncTests), with the per-site wrong-scene DEFER tokens and the OK
# payload's route.
SWITCHCLICK_FLY_REJECT_REASONS: Tuple[str, ...] = (
    "fly-control-missing", "cannot-fly-vessel", "target-not-owned",
    "target-has-no-ksc-marker", "fly-button-locked")
SWITCHCLICK_FLY_ERROR_REASONS: Tuple[str, ...] = (
    "fly-select-failed", "fly-no-scene-load", "fly-intent-not-armed", "fly-wrong-vessel",
    "fly-intent-not-consumed", "fly-returned-to-menu", "fly-timeout")
SWITCHCLICK_SITE_SCENE_DEFERS: Dict[str, str] = {
    "map": "not-in-flight", "ts": "not-in-trackstation", "ksc": "not-at-space-center"}
SWITCHCLICK_FLY_ROUTE = "stock-fly-control"

# career-ledger B.4: RunTests' `strict` arg, the per-scenario seam for
# LedgerGroundTruthDiff.StrictPerIdentityForTesting (which promotes the ground-truth
# diff's report-only per-identity divergences to hard failures). Parsed by
# TestCommandRunTests.TryParseStrictArg, whose contract is TryParseIsolatedArg's
# verbatim - so it belongs in the same closed-value table, and the three failures that
# table catches (case-variant KEY, arg on a verb that does not read it, value outside
# the closed set) are the three that would otherwise cost a KSP boot.
#
# WHY IT IS NOT MODELLED THE WAY `isolated` IS. `isolated` changes WHICH tests execute,
# so hlib derives batch tallies from it (spec_batch_isolated / derive_batch_tally).
# `strict` changes nothing about admission or the tally - it changes how one in-game
# cell classifies divergences it already found. Nothing downstream needs to know, so
# there is no spec_batch_strict and no tally coupling; the spelling gate is the whole
# harness-side contract.
#
# NO COMMITTED SPEC DECLARES IT (career-ledger B.4, 2026-08-18): L2's own reading run
# measured reportOnly=0 on career-pad-craft, so strict there adds NO coverage for a
# value-drift regression - there is nothing to promote. It WOULD still catch a
# recon-invents-an-identity regression, which is fixture-independent, so the gate is not
# inert; the deferral stands because the SUBJECT is thin. The row exists so the first
# spec that DOES have a subject for it gets the spelling gate on day one instead of
# discovering it on a flight.
RUNTESTS_STRICT_KEY = "strict"
RUNTESTS_STRICT_VALUES: Tuple[str, ...] = ("true", "false")

# R10 `ListHandles kind=`: WHICH handle family to enumerate. Closed and
# case-sensitive like the three above (`TestCommandListHandles.ParseKind` is the
# LoadGame `scene=` parse verbatim), and additionally REQUIRED - it is the only
# closed arg in this table with no default on either side. The seam answers
# `REJECTED kind-arg-missing` when it is absent and `REJECTED kind-arg-invalid`
# on any other spelling, so all three faults (a case-variant KEY, the arg on a
# verb that does not read it, a value outside the set) plus the absence cost a
# whole KSP boot to discover unless they are caught here. The REQUIRED half is
# enforced separately in validate_spec, because this table models CLOSED values
# and a missing key is not a value.
LISTHANDLES_KIND_KEY = "kind"
LISTHANDLES_KIND_VALUES: Tuple[str, ...] = ("rewindpoints", "committed", "active",
                                             "chains", "routes", "timeline")

# `ListHandles kind=chains expectDigest=<hex8>`: the OPTIONAL readback comparison.
# NOT a closed-value arg (its value is a digest, normally `${<label>.digest}` from an
# earlier chains capture), so it cannot ride VERB_SCOPED_CLOSED_ARGS; validate_spec
# checks it by hand. The seam REJECTS it on any other family
# (`expect-digest-kind-mismatch`) and on any value that is not eight lowercase hex
# digits (`expect-digest-invalid`), both after a whole boot.
LISTHANDLES_EXPECT_DIGEST_KEY = "expectDigest"
LISTHANDLES_EXPECT_DIGEST_RE = re.compile(r"^[0-9a-f]{8}$")
# The seam's two refusal reasons for the arg, byte-equal to
# `TestCommandListHandles.ExpectDigestKindMismatchReason` / `ExpectDigestInvalidReason`
# (pinned by ListHandlesSourceSyncTests).
LISTHANDLES_EXPECT_DIGEST_KIND_MISMATCH_REASON = "expect-digest-kind-mismatch"
LISTHANDLES_EXPECT_DIGEST_INVALID_REASON = "expect-digest-invalid"

# `ListHandles kind=chains` writes, besides its summary line, one Info line per
# ENUMERATED chain: `listhandles chain index=<i> pid=.. links=.. trees=.. treeIds=..
# tip=..`, where `trees` is the number of DISTINCT tree ids among the chain's links
# and `treeIds` those ids ordinal-sorted and comma-joined. A spec pins a pid-pooled
# cross-tree chain off that line (CI-4). Byte-equal to
# `TestCommandListHandles.ChainLogLinePrefix` / `ChainTreesKeySuffix` /
# `ChainTreeIdsKeySuffix` (pinned by ListHandlesSourceSyncTests).
LISTHANDLES_CHAIN_LOG_PREFIX = "listhandles chain"
LISTHANDLES_CHAIN_TREES_KEY = "trees"
LISTHANDLES_CHAIN_TREE_IDS_KEY = "treeIds"

# `ListHandles kind=routes` (the route read-back, roadmap C2) writes one Info line per
# ENUMERATED route: `listhandles route index=<i> id=.. name='..' status=.. completed=..
# ...`, the field order `LISTHANDLES_ROUTE_LOG_KEYS`. A reload lane pins a route's cursor
# and event counts off that line between steps. Byte-equal to
# `TestCommandListHandles.RouteLogLinePrefix` / `RouteLogLineKeys` (pinned by
# ListHandlesSourceSyncTests).
LISTHANDLES_ROUTE_LOG_PREFIX = "listhandles route"
LISTHANDLES_ROUTE_LOG_KEYS: Tuple[str, ...] = (
    "name", "status", "completed", "skipped", "cursor", "windowAnchor", "loopAnchorUT",
    "segment", "pendingStop", "cycleStartUT", "pendingDeliveryUT", "sendOnce", "pauseAfter",
    "origin", "stops", "stopPids", "stopFired", "dispatched", "debited", "pickedUp",
    "delivered", "paused", "resumed", "held", "sources", "sourceIds", "sourceEpochs",
    "sourceDrift",
)

# `ListHandles kind=timeline` (TL-1) writes one summary Info line, `listhandles timeline
# count=.. recordingRows=.. ...` in `LISTHANDLES_TIMELINE_LOG_KEYS` order, then one
# `listhandles timeline retired index=<i> type=.. subject=.. ut=.. twinCopies=..
# twinRows=..` per listed tombstoned ledger row. A lane pins the phantom pair
# (`retiredTwinCopies` >= 1, `retiredTwinRows=0`) off those lines. Byte-equal to
# `TestCommandTimelineReadback` (pinned by ListHandlesSourceSyncTests).
LISTHANDLES_TIMELINE_LOG_PREFIX = "listhandles timeline"
LISTHANDLES_TIMELINE_RETIRED_WORD = "retired"
LISTHANDLES_TIMELINE_LOG_KEYS: Tuple[str, ...] = (
    "count", "recordingRows", "actionRows", "legacyRows", "milestoneRows",
    "legacyMilestoneRows", "retired", "retiredWithTwin", "retiredTwinCopies",
    "retiredTwinRows",
)
LISTHANDLES_TIMELINE_RETIRED_LOG_KEYS: Tuple[str, ...] = (
    "type", "subject", "ut", "twinCopies", "twinRows",
)

# arg key -> (the ONLY verb that reads it, its closed value set). Iterated by
# validate_spec, so a fifth such arg is one row rather than a fifth copied block.
# GUI census: the UiAction vocabularies, mirrored from the C# pure half
# (TestCommands/TestCommandUiAction.cs). Mirrored rather than derived for the reason
# every other closed-arg row is: a spec that names a window or an op the seam does not
# know is a typed REJECTED that costs a whole KSP boot to learn, and these tables catch
# it before launch. The ORDER of UIACTION_WINDOW_VALUES is the C# table's order, which
# is the main window's own button order.
UIACTION_OP_KEY = "op"
UIACTION_OP_VALUES: Tuple[str, ...] = (
    "open", "close", "tab", "complexity", "rect", "describe",
    # The GUI-census follow-up ops. `pointer` moves the REAL OS cursor so Unity's own hit
    # test runs (hover styles, GUI.tooltip, the tooltip echo strip, the disabled-hover
    # echo); `find` turns a control's TEXT into a rect + centre a pointer step can chain;
    # `expand` drives a window's own set-of-expanded-keys; `target` opens a window ON a
    # target through its production opener instead of raising a bare IsOpen; `picker`
    # opens a popup a ROW arms; `dialog` reports the live uGUI PopupDialog, which
    # DumpGuiTree structurally cannot see.
    "pointer", "find", "expand", "target", "picker", "dialog",
    # GUI-P1: `playback` flips the per-recording ghost-playback tick box of the
    # Recordings tab, through RecordingStore.SetRecordingPlaybackEnabled - the single
    # writer every tick-box affordance routes through. It names NO window (the flag
    # lives on the Recording, and the surfaces it gates are drawn by three hosts, none
    # of which owns it), so it is absent from UIACTION_OPS_NEEDING_WINDOW below.
    "playback",
    # GUI-10: the two ops that finally put a modal on screen. `raise` calls ONE dialog's
    # own production spawn site and LEAVES IT STANDING, so `op=dialog` can report it and
    # CaptureScreenshot can photograph it; `dismiss` takes it down, by DismissPopup (the
    # default, because most of those confirms mutate the save) or by pressing one allowed
    # button. Both name a `popup=` and NO window - a PopupDialog is uGUI, which no
    # window-table row can name - so both are absent from UIACTION_OPS_NEEDING_WINDOW.
    "raise", "dismiss",
    # GUI-12: `run` runs ONE in-game test category through the runner a TEST-RUNNER
    # WINDOW owns, which is the only runner whose results that window's table draws - the
    # `RunTests` verb drives a third runner instance whose InGameTestInfo objects neither
    # window holds, so a batch through it photographs a table of dots under a label
    # claiming results. Takes `window=` (one of the two runner windows) and a REQUIRED
    # `category=`, plus an OPTIONAL `await=` (absent means true).
    "run",
    # Wave 6: the four ops that reach the states no op could. `state` drives a window's
    # SCALAR view state (the Timeline's source toggles, both archive filters, the
    # Recordings tab's expanded-stats columns, the time-range preset, the scroll offset);
    # `sort` selects a sortable table's column and direction through the same two fields
    # the header click writes; `select` drives the Missions tab's per-vessel include and
    # its cross-tree partner-journey include (the one op here that writes state which
    # PERSISTS with the save, so a lane using it runs on a throwaway staged fixture);
    # `edit` puts one of the in-place text editors into edit mode with a given draft.
    "state", "sort", "select", "edit",
    # GUI state gallery (P1): `mock` hands ONE window a synthetic VIEW MODEL from a
    # catalogue compiled into Parsek.dll while the real IMGUI draw code computes every
    # rect and string, so a census can photograph states no save reaches. A PAIRED op -
    # `mockState=none` is the clear - plus a read-only `describe=true` form that reports
    # the catalogue. It is ABSENT from UIACTION_OPS_NEEDING_WINDOW because that describe
    # form names no window; the apply and clear forms DO require one, which is checked by
    # the per-op branch in validate_uiaction_step below (mirroring the seam, which checks
    # it in the applier for the same reason).
    "mock",
    # `warp` presses the Real Spawn Control table's FIRST row warp button through the
    # button's own click body (SpawnControlUI.ExecuteRowWarp), and refuses when the table
    # has no row or the button is drawn disabled. Takes `window=` (only `spawncontrol`,
    # UIACTION_WARP_WINDOWS) and no other arg; `op=sort` picks which row is first.
    "warp")
UIACTION_WINDOW_KEY = "window"
UIACTION_WINDOW_VALUES: Tuple[str, ...] = (
    "main", "missions", "timeline", "kerbals", "logistics", "structure",
    # The Route History: the second instance of the log-table window (StructureListWindowUI
    # in route mode), opened from a supply route's Log button; populated by
    # op=target route=.
    "routehistory",
    # The Mission Profile: one mission's flight as a row of phase blocks, opened from the
    # Missions tab's Profile button; populated by op=target mission=.
    "profile",
    "settings", "spawncontrol", "testrunner",
    # LAST, because it is the one window the main window has no button for: the global
    # Ctrl+Shift+T runner (TestRunnerShortcut), a separate MonoBehaviour that carries the
    # same title as `testrunner` (the Settings-launched TestRunnerUI) and draws from its
    # OWN OnGUI - outside either scene host's showUI gate, in every scene but LOADING.
    "testrunnerglobal")
UIACTION_MODE_KEY = "mode"
# WarpToUT's optional ladder selector (coverage wave 5, D14 `warp-phys`). Absent = the
# live stock ladder (the verb's original behaviour); `phys` = stock physics warp, held
# for the whole warp. The C# parse (TestCommandWarpToUT.ResolveWarpMode) is exact and
# case-sensitive and REJECTS anything else `warp-ladder-invalid`.
WARPTOUT_LADDER_KEY = "ladder"
WARPTOUT_LADDER_VALUES: Tuple[str, ...] = ("phys",)
# WarpToUT's optional non-blocking mode (TestCommandWarpToUT.ResolveDetach): `true` answers
# OK once the first ladder step is applied and keeps the warp running, so later steps act
# during it. Closed to the STRING "true" (a TOML bool is sent as `True`); anything else is
# REJECTED `warp-detach-invalid`.
WARPTOUT_DETACH_KEY = "detach"
WARPTOUT_DETACH_VALUES: Tuple[str, ...] = ("true",)
UIACTION_MODE_VALUES: Tuple[str, ...] = ("basic", "advanced")

# `op=find`'s control-kind filter, mirroring TestCommandUiFind.CtrlValues, which itself
# mirrors GuiTreeAssembler.KindName - the pinned .gui.json contract, so a spec author
# reads one vocabulary and writes the same one.
#
# SPELLED `ctrl` AND NOT `kind`: VERB_SCOPED_CLOSED_ARGS allows exactly one owner verb
# per arg key and `kind=` is already ListHandles', so a `kind=` here would be rejected
# pre-launch as "only the ListHandles verb reads it".
UIACTION_CTRL_KEY = "ctrl"
UIACTION_CTRL_VALUES: Tuple[str, ...] = (
    "window", "group", "scrollview", "layoutgroup", "label", "box", "button",
    "repeatbutton", "toggle", "textfield", "buttongrid", "slider", "control")

# `op=expand`'s direction (absent means true - expanding is what a census asks for) and
# `op=playback`'s, where it is REQUIRED: that op is driven BOTH ways by design (off to
# prove a hidden ghost stays hidden, on to prove it comes back), so a defaulted direction
# would silently run the opposite half of a lane's check. ONE key with ONE closed
# vocabulary across the two ops, which is why the invalid half shares the seam's
# `state-arg-invalid` reason rather than spelling a per-op sibling.
UIACTION_STATE_KEY = "state"
UIACTION_STATE_VALUES: Tuple[str, ...] = ("true", "false")

# `op=mock`'s state selector: a catalogue id (`<window>.<family>.<variant>`) or the
# paired-clear sentinel `none`. OPEN valued, so deliberately NOT a
# VERB_SCOPED_CLOSED_ARGS row - that table models CLOSED vocabularies, and a catalogue
# grows every phase.
#
# SPELLED `mockState` AND NOT `state`, which the design sketched: `state=` is ONE arg
# key with ONE closed vocabulary across op=expand / op=playback / op=state (true|false,
# UIACTION_STATE_VALUES above), enforced pre-launch by VERB_SCOPED_CLOSED_ARGS - so a
# catalogue id in it is a validation error before any boot. Exactly the rule that made
# op=find's control filter `ctrl=` rather than `kind=`: one key, one vocabulary, and an
# open-valued selector gets its own key.
UIACTION_MOCK_STATE_KEY = "mockState"

# The paired-clear sentinel. A token rather than an empty value (the describe payload's
# `-` rule): a trailing `mockState=` on the wire reads as a truncated line.
UIACTION_MOCK_CLEAR_TOKEN = "none"

# `op=mock`'s read-only catalogue report. Closed boolean, the await= / commit= shape.
UIACTION_DESCRIBE_KEY = "describe"
UIACTION_DESCRIBE_VALUES: Tuple[str, ...] = ("true", "false")

# Every `op=mock` refusal token, mirrored from TestCommandUiMock's own consts (they are
# `internal const string ...Reason` there, each doc-commented PRE-CALL / POST-CALL /
# POST-SETTLE). Mirrored rather than derived for the reason every closed-arg row is
# mirrored: a token renamed on one side alone is a typed REJECTED a lane learns about
# after a whole KSP boot. GuiCensusSeamVerbTests reads the C# to keep the two equal.
UIACTION_MOCK_REFUSALS: Tuple[str, ...] = (
    "mock-arg-missing",
    "mock-state-unknown",
    "mock-window-unsupported",
    "mock-state-window-mismatch",
    "mock-refused-scene",
    "mock-refused-session-live",
    # The CURRENT complexity mode hides the window's launcher, so no player can have it on
    # screen: a launcher Basic hides has its window force-closed by the mode switch. No
    # mockable window's launcher is hidden today (the Kerbals window draws in both modes
    # since the 2026-09-22 owner re-ruling); the token stays for the next one.
    # Refused rather than drawn - the one thing this feature may not do is put an
    # impossible picture on the mirror.
    "mock-refused-mode",
    "mock-not-applied",
    "mock-restore-failed",
    # The scope is live and the window has been OBSERVED to have lost its mocked model -
    # something outside the declared suppression set wrote the injected member. Distinct
    # from mock-not-applied: that means the frame never drew the model, this means it was
    # there and went away, which sends an author to a MISSING SUPPRESSION SITE.
    "mock-scope-broken")

# The `SaveGame` / `LoadGame` / `RunTests` refusal while a mock scope is live. LANE
# HYGIENE rather than a data guard - nothing injected is read by a save path - so a lane
# clears its scope (`mockState=none`) before any verb that saves or loads.
SAVEGAME_REFUSED_GUI_MOCK_REASON = "save-refused-gui-mock"

# The windows the P1 applier has an injection seam and a builder family for, mirroring
# GuiMockCatalogue.SupportedWindows. `op=mock` on any other window answers
# mock-window-unsupported after a boot, so the validator refuses it here instead.
UIACTION_MOCKABLE_WINDOWS: Tuple[str, ...] = ("kerbals", "structure", "profile")

# `op=playback`'s OPTIONAL recording selector, and `op=picker window=missions`'s. OPEN
# valued (a RecordingId is a save-specific generated token, plus the picker's own `first`
# convenience), so it is deliberately NOT a VERB_SCOPED_CLOSED_ARGS row - that table
# models closed vocabularies. ABSENT on `op=playback` means EVERY recording, which is the
# select-all header toggle's own path and the only form a COMMITTED spec can write.
UIACTION_RECORDING_KEY = "recording"

# `op=pointer park=`. `false` is legal and means "an ordinary x/y move", so a generated
# spec can carry the key unconditionally.
UIACTION_PARK_KEY = "park"
UIACTION_PARK_VALUES: Tuple[str, ...] = ("true", "false")

# `op=pointer`'s two OPT-IN reach-further flags, both defaulting to false so every lane
# written before them is byte-identical.
#
# WHY THEY EXIST. GUI-CENSUS-POINTER-LANDS-BUT-HOVER-DOES-NOT-PAINT: on three lanes and
# four captures the cursor landed within 1 px of the resolved control and IMGUI painted
# no hover, no GUI.tooltip and no disabled-hover echo - the hover dumps hashed IDENTICAL
# to their un-hovered siblings. `focus=true` brings the game window to the foreground
# before the move (so it owns the input queue when the move lands); `nudge=true` sends
# one relative SendInput (+1,0)/(-1,0) pair after it, so the window receives a real
# WM_MOUSEMOVE rather than only a new cursor position. The second is the discriminator:
# SetCursorPos WARPS the cursor, and Unity's per-frame position sample follows a warp
# while the window's mouse EVENT stream does not.
#
# WHY NEITHER IS A DEFAULT. `op=pointer` is already the only op that reaches outside the
# process; the first STEALS the operator's foreground and the second synthesises input at
# the system level. A lane asks for them explicitly and the answer reports what they did
# (`focus=`, `nudge=`, `fgOutcome=`, `fg=`, `tooltip=` on the pointer payload).
UIACTION_FOCUS_KEY = "focus"
UIACTION_FOCUS_VALUES: Tuple[str, ...] = ("true", "false")
UIACTION_NUDGE_KEY = "nudge"
UIACTION_NUDGE_VALUES: Tuple[str, ...] = ("true", "false")

# `op=expand key=` prefixes, per window, mirroring TestCommandUiState. A window absent
# from this map keeps no expansion state the seam can drive, and `op=expand` against it
# is the `expand-unsupported-window` REJECTED - so the absence is meaningful here too.
# The `missions` row covers BOTH tabs of that one window: group folders and chain blocks
# on the Recordings tab, vessel / leg rows and each mission's collapse caret
# (`mission:<id>`) on the Missions tab. The `kerbals`
# row takes one prefix per TAB instead: `roster` drives a Roster row's replacement-chain
# view plus that tab's plain-kerbal fold row (key `(available)`), `flights` drives a
# Flights group's fold.
# The two runner-window rows take ONE prefix, `category`, and share its spelling
# because it names the same collection shape in both - each window keeps its own set and
# `window=` says which. On those two the load-bearing direction is `key=none`: both
# windows OPEN with every category expanded (each seeds its fold set from its own
# discovery), so the collapsed list is the state no capture had.
UIACTION_EXPAND_PREFIXES: Dict[str, Tuple[str, ...]] = {
    "missions": ("group", "chain", "vessel", "leg", "mission"),
    "logistics": ("row",),
    "kerbals": ("roster", "flights"),
    "testrunner": ("category",),
    "testrunnerglobal": ("category",),
}

# The two bulk key tokens. `all` is the affordance a census actually needs ("open every
# group folder"), because the ids it would otherwise have to name are save-specific and
# a committed spec cannot carry them. SHARED with `op=select`, whose key grammar is the
# same `<prefix>:<value>` shape and whose bulk tokens carry their direction the same way.
UIACTION_EXPAND_BULK_KEYS: Tuple[str, ...] = ("all", "none")

# `op=state key=` per window, mirroring TestCommandUiWindowState's key table. A window
# absent from this map keeps no scalar state the seam drives, and `op=state` against it
# is the `state-unsupported-window` REJECTED - so the absence is meaningful here too.
#
# `archived` is the Recordings tab's Archive header filter (GroupHierarchyStore.HideActive)
# in the POSITIVE sense (`state=true` lists archived recordings), valid on `missions` only:
# the Timeline has no archive control and never lists archived recordings. (The Missions
# tab's own "hide archived missions" filter, once `archivedMissions`, is gone: Missions
# Model 1 turned its per-mission mark into the collapse caret, driven by the `op=expand`
# key `mission:<id>`.)
UIACTION_STATE_KEYS: Dict[str, Tuple[str, ...]] = {
    "timeline": ("srcRecordings", "srcActions", "srcEvents", "customRange",
                 "preset", "scrollY"),
    "missions": ("archived", "scrollX"),
}

# Which half of `op=state`'s two-shaped grammar each key takes. A BOOL key takes
# `state=true|false` and refuses `value=`; a VALUE key the mirror. Refused rather than
# resolved by precedence (the `expand-state-with-bulk-key` rule): a step carrying the
# wrong half has misunderstood the key, and applying the other half would report OK over
# a state nobody asked for. Reasons: `state-value-arg-not-for-key` /
# `state-bool-arg-not-for-key`.
UIACTION_STATE_VALUE_KEYS: Tuple[str, ...] = ("preset", "scrollY", "scrollX")

# `op=state`'s open-valued half. Deliberately NOT a VERB_SCOPED_CLOSED_ARGS row: the two
# value keys take different shapes (a preset NAME, a scroll OFFSET in pixels), so the
# check is per key and lives in validate_ui_action_step.
UIACTION_VALUE_KEY = "value"

# `key=preset value=`: the five buttons the Timeline's preset row draws, in its own
# left-to-right order. They are the LABELS on purpose - the window stores
# TimeRangeFilterState.ActivePresetName from the button's own content.text, so the wire
# token, the label and the stored name are one string and cannot drift. `All` is the
# row's CLEAR button rather than a range.
UIACTION_PRESET_VALUES: Tuple[str, ...] = (
    "Last Day", "Last 7d", "Last 30d", "This Year", "All")

# `op=sort column=` per window, mirroring TestCommandUiSelectSort's tables, and
# `op=sort dir=`.
#
# THE `missions` ROW IS A UNION AND THE SEAM NARROWS IT. That one window hosts two tabs
# whose column sets COLLIDE (both have an index and a name column), so the seam applies
# the sort to the CURRENTLY SELECTED tab and REJECTS a column belonging to the other one,
# naming the live tab. This table cannot know the live tab pre-launch, so it validates
# the union - the `op=expand` division of labour exactly: shape here, state at the seam.
UIACTION_SORT_COLUMNS: Dict[str, Tuple[str, ...]] = {
    "missions": ("index", "name", "start", "phase", "site", "launch", "duration",
                 "status"),
    "logistics": ("name", "origin", "destination", "interval", "cycles", "next",
                  "status", "delivery"),
    # One token per sortable header, each on its own key. The Spawn date column shows
    # the same moment as Spawns, so it is a plain header with no token.
    "spawncontrol": ("craft", "dist", "speed", "spawns", "status"),
}
UIACTION_SORT_COLUMN_KEY = "column"
UIACTION_SORT_DIR_KEY = "dir"
UIACTION_SORT_DIR_VALUES: Tuple[str, ...] = ("asc", "desc")

# `op=select key=` prefixes (plus the shared bulk tokens above) and its REQUIRED
# direction. `vessel:` names a vessel ROW (by head, or by any one of its interval keys)
# and writes ALL of that row's own interval keys; `link:` a cross-tree foreign dock link
# id; `leg:` (coverage wave 6, D11 `leg-trim`) ONE composition-interval key, written
# through the interval checkbox's own body, so unticking a vessel's launch interval
# start-trims the loop and leaves the row Partial. Every value half may carry further
# colons, so the seam splits at the FIRST one - the `op=expand` key rule.
UIACTION_SELECT_PREFIXES: Tuple[str, ...] = ("vessel", "link", "leg")
UIACTION_INCLUDE_KEY = "include"
UIACTION_INCLUDE_VALUES: Tuple[str, ...] = ("true", "false")

# `op=run await=`. OPTIONAL and ABSENT MEANS TRUE, so every lane written before it is
# byte-identical. `await=false` returns as soon as the batch is confirmed dispatched,
# which is the only way a capture can show the runner's RUNNING control bar (the default
# form polls to completion, so the table it photographs is always a finished one).
UIACTION_AWAIT_KEY = "await"
UIACTION_AWAIT_VALUES: Tuple[str, ...] = ("true", "false")

# `op=edit field=` per window, mirroring TestCommandUiEdit's field table: WHICH in-place
# text editor to put into edit mode. All three live on the one Missions window, whose
# chrome RecordingsTableUI owns - the first two are drawn by its Recordings tab and group
# tree, the third by its Missions tab, so a lane selects the tab before it photographs
# one.
#
# THE OTHER SIX EDITORS ARE ABSENT ON PURPOSE. The GUI has nine, across three idioms.
# These three share the one idiom a seam can arm completely (a row key, a draft, and a
# focus sentinel the next draw pass consumes with a single GUI.FocusControl). The two
# Logistics editors need their route's detail panel expanded first and are mutually
# exclusive with each other; the four period / auto-loop / warp editors enter edit mode
# only when Unity's focused control name ALREADY matches, so writing their two fields
# would draw an unfocused text box - a picture no click can produce. Filed in
# docs/dev/todo-and-known-bugs.md rather than faked.
# `RouteCommand action=`: the nine the C# KnownActions carries, in its order. NOT a
# VERB_SCOPED_CLOSED_ARGS row - that table admits one owner verb per arg key and `action`
# is also KscAction's - so nothing else would catch a spec naming an action the seam does
# not know. Mirrored here so a cell can compare the two mechanically.
ROUTECOMMAND_ACTIONS: Tuple[str, ...] = (
    "create", "send-once", "pause", "activate", "link", "unlink", "set-cadence", "rescan",
    "delete")

UIACTION_EDIT_FIELD_KEY = "field"
UIACTION_EDIT_FIELDS: Dict[str, Tuple[str, ...]] = {
    "missions": ("recordingname", "groupname", "missiontitle"),
}

# The draft text. SPELLED `draft` and not `text`, because `text=` is already op=find's and
# this table admits one owner op per arg key - a `text=` here would be flagged pre-launch
# as an arg only op=find reads. The name also says what it is: a draft is not a committed
# value. OPEN valued (it is arbitrary typed text), so no closed row.
UIACTION_DRAFT_KEY = "draft"

# Whether to run the editor's own commit body after arming. ABSENT MEANS FALSE, which is
# the opposite of how the seam's other write ops default, and the asymmetry is the point:
# none of these commits is "write a name". A group or mission-title commit renames a root
# group plus its auto `/ Debris` and `/ Crew` subgroups plus Mission.Name atomically and
# rejects BOTH halves on a collision; a recording commit silently DROPS a row that has
# left the committed list. A lane that only wanted the mid-edit picture must not be able
# to rename the fixture's history by omission.
UIACTION_COMMIT_KEY = "commit"
UIACTION_COMMIT_VALUES: Tuple[str, ...] = ("true", "false")

# The windows each row-armed popup belongs to, mirroring
# TestCommandUiState.TryParsePicker: `missions` takes group= (Set Parent Group) or
# recording= (Manage Groups), `logistics` takes route= (the round-trip link picker).
UIACTION_PICKER_ARGS: Dict[str, Tuple[str, ...]] = {
    "missions": ("group", "recording"),
    "logistics": ("route",),
}

# `AnswerMergeDialog dialog=`: WHICH popup the verb answers. One value today and
# deliberately a closed SET rather than a bare default - the arg exists so the verb
# states its target, and a value outside the set must fail pre-launch instead of
# silently answering the merge dialog.
#
# The pre-switch decision dialog (MergeDialog.PreSwitchDialogName) is NOT in it: that
# verb completes on the post-answer scene settling out of FLIGHT, and the pre-switch
# buttons end in SetActiveVessel, which for a loaded target changes no scene at all. It
# is reachable for INSPECTION through `UiAction op=dialog`.
ANSWERMERGE_DIALOG_KEY = "dialog"
ANSWERMERGE_DIALOG_VALUES: Tuple[str, ...] = ("merge",)

# `AnswerMergeDialog exit=`: HOW the Re-Fly conclusion leaves flight before the dialog is
# answered. Absent = the saving Space Center exit; `quitWithoutSaving` = stock's Esc-menu
# "Quit without saving" (confirm-exit, LoadScene, no save); `mainMenu` = "Quit to Main
# Menu" (save, LoadScene(MAINMENU)). A Re-Fly keeps its dialog on every one of them.
# Closed; a VERB_SCOPED_CLOSED_ARGS row (AnswerMergeExitSourceSyncTests keeps the key,
# values and reason byte-equal to TestCommandMergeAnswer).
ANSWERMERGE_EXIT_KEY = "exit"
ANSWERMERGE_EXIT_VALUES: Tuple[str, ...] = ("quitWithoutSaving", "mainMenu")
ANSWERMERGE_EXIT_INVALID_REASON = "answermergedialog-exit-arg-invalid"

# `UiAction op=raise` / `op=dismiss`: WHICH Parsek modal, mirroring
# TestCommandUiDialogRaise's table (TestCommands/TestCommandUiDialogRaise.cs).
#
# SPELLED `popup` AND NOT `dialog`, for the same reason `op=find`'s filter is `ctrl` and
# not `kind`: VERB_SCOPED_CLOSED_ARGS admits exactly ONE owner verb per arg key, and
# `dialog=` is already AnswerMergeDialog's - so a `dialog=` here would be rejected
# pre-launch as "only the AnswerMergeDialog verb reads it".
#
# THE SET IS EIGHT OF THE 19, and the absences are the design rather than a backlog: a
# row is here only when its spawn is reachable by a pure in-process call with data the
# host already carries. The tree merge dialog needs a RecordingTree whose commit would
# write invented history; the pre-switch dialog needs a live Vessel and RE-SPAWNS ITSELF
# on non-button teardown; the ghost icon menu is spawned inside a Harmony Prefix over a
# live ghost in map view; the Tracking Station popup's host scene runs no ParsekUI at
# all; Re-Fly invoke / revert need a RewindPoint and a live session marker; Disband Group
# needs a live group closure. All of those stay FILED with their reason. The three
# Logistics confirms LEFT that list in wave 6: each needs a live Route / RouteCandidate,
# and each of those is resolvable from the store the window already draws, which is the
# same standard the recording-backed rows meet.
UIACTION_POPUP_KEY = "popup"
UIACTION_POPUP_VALUES: Tuple[str, ...] = (
    # The two that need nothing at all from the host, and the only two with no mutating
    # button: both are informational and carry a single OK.
    "actionblocked", "savefailed",
    # (The two Settings wipe confirmations, "wiperecordings" / "wipemilestones", left
    # with the Settings Data Management section on 2026-09-26: recordings are never
    # player-deletable.)
    # The three that need a committed recording from the effective set. `rewind`
    # additionally needs one whose rewind OWNER resolves, which its spawn site silently
    # returns on - the seam answers REJECTED dialog-target-unavailable instead.
    "rewind", "fastforward", "seal",
    # Wave 6: the three Logistics confirms, each needing a live Route / Route /
    # RouteCandidate the seam resolves as "the first one" from the store the window
    # itself draws. `deletedormantroute` is the one most likely to answer
    # dialog-target-unavailable on a committed fixture - a save with routes but none
    # dormant is the normal shape, and only a rewound one grows that bubble.
    "deleteroute", "deletedormantroute", "createroute")

# `op=dismiss press=`: press one button instead of dismissing the popup outright.
#
# ABSENT IS THE DEFAULT AND MEANS "dismiss without pressing", because most of these
# confirms MUTATE the save - a route delete is permanent, a seal is permanent, a warp
# moves UT - so a census lane that pressed them would destroy the fixture it is
# photographing. The seam refuses every mutating confirm (`press-not-allowed`), which is
# why this closed set is exactly the two harmless labels.
#
# Both happen to be single words, and that is NOT load-bearing - an earlier version of this
# comment said it was. The wire percent-encodes the space, % and = alike (TestCommandProtocol
# on the C# side, the identical byte test in run.py's encoder), so a future row whose safe
# button reads "No, cancel" needs no encoder work. The set is closed only because it is small
# and fixed, which is what lets a typo'd press= fail pre-launch instead of after a KSP boot.
UIACTION_PRESS_KEY = "press"
UIACTION_PRESS_VALUES: Tuple[str, ...] = ("OK", "Cancel")

# Per-window tab vocabularies. A window absent from this map has NO tab selector, and
# `op=tab` against it is the seam's `window-has-no-tabs` REJECTED - which is why the
# absence is meaningful here and not just missing data. Settings is the one that looks
# tabbed and is not: its six sections all draw in one pass (three hidden in Basic), so
# the Basic/Advanced capture PAIR is its section coverage. Logistics' section bubbles
# are expand-collapse, not a selector.
UIACTION_WINDOW_TABS: Dict[str, Tuple[str, ...]] = {
    "missions": ("missions", "recordings"),
    "timeline": ("overview", "details", "rewindff", "refly",
                 "contracts", "strategies", "facilities", "milestones", "tech"),
    "kerbals": ("roster", "outcomes"),
}

# The ops that REQUIRE a `window=` arg, mirroring TestCommandUiAction.OpNeedsWindow -
# and mirrored MECHANICALLY, by a cell that reads that method's body out of the C#
# (GuiCensusSeamVerbTests.test_the_ops_needing_a_window_mirror_the_c_sharp_predicate).
# Without it an op added on one side alone validates as legal here and is REJECTED by
# the seam after a whole KSP boot.
#
# `pointer`, `dialog`, `raise` and `dismiss` are absent BY CONSTRUCTION, not by
# omission: the pointer moves in screen space with no window in its grammar, and the
# other three are about uGUI PopupDialogs, which no window-table row can name - those
# three take `popup=` instead (UIACTION_POPUP_KEY).
UIACTION_OPS_NEEDING_WINDOW: Tuple[str, ...] = (
    "open", "close", "tab", "rect", "find", "expand", "target", "picker", "run",
    "state", "sort", "select", "edit", "warp")

# The windows `op=warp` is defined for, mirroring TestCommandUiAction.WindowHasWarpButton:
# the Real Spawn Control table (its first row's warp button) and the Timeline ("Warp to
# time"). Any other window answers `warp-unsupported-window`.
UIACTION_WARP_WINDOWS: Tuple[str, ...] = ("spawncontrol", "timeline")

# `op=warp window=timeline`'s args, mirroring TestCommandUiWarpTime: the four date fields
# (all REQUIRED, decimal integers, committed through the warp boxes' own parse) and the
# REQUIRED confirm answer. `window=spawncontrol` reads none of them and the seam REJECTS a
# step that names one (`warp-arg-unsupported`).
UIWARP_DATE_KEYS: Tuple[str, ...] = ("year", "day", "hour", "minute")
UIWARP_CONFIRM_KEY = "confirm"
UIWARP_CONFIRM_VALUES: Tuple[str, ...] = ("warp", "cancel")

# The four rect args, all REQUIRED together on `op=rect`: a partial rect mixes a
# commanded position with a stale size, so the capture it produces is not reproducible.
# `x` / `y` are SHARED with `op=pointer`, which takes the same client-pixel frame.
UIACTION_RECT_KEYS: Tuple[str, ...] = ("x", "y", "w", "h")

# `op=find`'s own two open-valued args (the closed `ctrl=` is a table row above).
UIFIND_TEXT_KEY = "text"
UIFIND_INDEX_KEY = "index"

# `op=expand`'s key arg.
UIACTION_EXPAND_KEY = "key"

# `op=run`'s REQUIRED in-game test category. OPEN valued - the categories come from the
# assembly's [InGameTest] attributes, so no closed table can carry them, but they are not
# save-specific either, which is why a COMMITTED spec may name one. SPELLED `category`,
# the same key the RunTests verb takes, because it names the same thing; that is also why
# it is NOT a VERB_SCOPED_CLOSED_ARGS row (that table allows one owner verb per key, and
# this key has two verbs and no closed vocabulary).
UIACTION_RUN_CATEGORY_KEY = "category"

# The windows `op=run` is defined for, mirroring TestCommandUiState.WindowOwnsTestRunner:
# the two that own an InGameTestRunner. Any other window answers
# `run-unsupported-window`.
UIACTION_RUNNABLE_WINDOWS: Tuple[str, ...] = ("testrunner", "testrunnerglobal")

# CaptureScreenshot's label rule, mirroring TestCommandCaptureScreenshot.IsValidLabel -
# the harness's own filename-safe id shape (`_ID_RE`) for the head, because the label
# becomes a filename in the harvested artifact directory, plus one TIGHTENING at the
# tail: no trailing `.` or `_`. That half exists because the census pairs this verb with
# `DumpGuiTree` under ONE label and the dump's writer runs
# `GuiTreeRecorder.SanitizeLabel`, which ends in `.Trim('.', '_')` - so `ksc-settings_`
# would produce `ksc-settings_.png` beside `ksc-settings.gui.json`, and the verb would
# report a path that does not exist. A trailing `-` stays legal: the sanitiser does not
# trim one, so both sides agree on it.
CAPTURE_LABEL_KEY = "label"
CAPTURE_LABEL_MAX_LENGTH = 96
_CAPTURE_LABEL_RE = re.compile(r"^[A-Za-z0-9]([A-Za-z0-9._-]*[A-Za-z0-9-])?$")
CAPTURE_SUPERSIZE_KEY = "superSize"
CAPTURE_SUPERSIZE_MAX = 4


def handle_shape_probe(value):
    """The string a per-value SHAPE check should judge when the authored value carries
    R10 handles, or ``None`` when there is nothing authored to judge. A WHOLE-VALUE
    handle (``${find.cx}``) is the seam's own payload field and probes as ``None``: the
    check is skipped, the token is still checked by the R10 static pass and by
    ``substitute_step_args``. An EMBEDDED handle keeps its authored surroundings with
    every ``${ref.field}`` replaced by the literal ``1``, so ``${find.cx}px`` probes as
    ``1px`` and still fails the dot-decimal check that would otherwise fail in-game as
    REJECTED pointer-arg-invalid after a whole KSP boot. A value with no handle probes
    as itself."""
    text = str(value)
    if not find_handle_refs(value):
        return text
    if HANDLE_REF_RE.fullmatch(text):
        return None
    return HANDLE_REF_RE.sub("1", text)


def value_is_handle_templated(value) -> bool:
    """True when a step-arg value carries at least one well-formed ``${ref.field}``.

    THE RULE THIS EXPRESSES, and it is one rule for every per-value SHAPE check in
    every verb validator below: a shape check reads the value as AUTHORED, and an R10
    handle reference is not the value - it is a placeholder run.py replaces with the
    referenced step's payload field before the args reach the wire
    (``substitute_step_args``). So a shape check run over the authored text is asking
    whether ``${f1.cx}`` is a dot-decimal number, and the answer is no for every
    well-formed reference there is. Left in, it makes the documented find-then-pointer
    chain (``op=find`` -> ``op=pointer x=${f1.cx} y=${f1.cy}``) a PRE-LAUNCH validation
    error, which is to say unwritable.

    WHAT STILL CHECKS THE TOKEN, so the skip is a deferral and not a hole. The R10
    STATIC pass (pass 2 of 2 in ``validate_spec``) runs over the same arg table and
    (a) rejects every ``${...}`` that is not a well-formed reference
    (``find_malformed_handle_tokens``), and (b) rejects a reference naming a step that
    is not an EARLIER seam step expecting OK (``handle_ref_fault``). At run time
    ``substitute_step_args`` refuses to put an unresolved token on the wire. What is
    NOT checked is the SHAPE of the substituted value - which is exactly right, because
    it is a payload field the seam itself produced (``cx`` is formatted ``F0`` from a
    float) and the harness has no authored text to judge.

    DELIBERATELY NOT APPLIED to the CLOSED-VALUE rows (``VERB_SCOPED_CLOSED_ARGS``:
    ``op=``, ``window=``, ``ctrl=``, ``state=``, ``park=``, ``dialog=``, ...). Those
    vocabularies are fixed at authoring time and small enough to write out, so a
    handle there would mean a spec that does not know which op it is running; the
    closed-set check stays fail-closed for them on purpose.
    """
    return bool(find_handle_refs(value))


def validate_capture_screenshot_step(index: int, step_args: Dict) -> List[str]:
    """Pre-launch shape checks for one ``CaptureScreenshot`` step.

    ``label=`` is REQUIRED and filename-safe; ``superSize=`` is optional and an integer
    in ``[1, 4]``. Both mirror the C# parses exactly, so every fault this catches would
    otherwise be a typed REJECTED after a whole KSP boot. Note ``label`` is deliberately
    NOT a ``VERB_SCOPED_CLOSED_ARGS`` row: ``MissionMark`` already owns that arg name,
    and that table asserts a single owner verb per key."""
    errors: List[str] = []
    raw = step_args.get(CAPTURE_LABEL_KEY)
    if raw is None:
        errors.append(
            "driver.steps[%d].args.%s: CaptureScreenshot REQUIRES it - the label is the "
            "capture's filename and the verb has no default, so the seam answers "
            "REJECTED label-arg-missing" % (index, CAPTURE_LABEL_KEY))
    else:
        text = handle_shape_probe(raw)
        if text is not None and (
                not _CAPTURE_LABEL_RE.match(text) or len(text) > CAPTURE_LABEL_MAX_LENGTH):
            errors.append(
                "driver.steps[%d].args.%s: %r is not filename-safe (must start "
                "alphanumeric, then alphanumerics / . / - / _ only, must not END in a "
                "'.' or a '_' - the dump writer's sanitiser trims those, so the two "
                "census verbs would disagree about the filename - max %d chars). The "
                "label becomes a file in the harvested artifact directory, so the seam "
                "is fail-closed and answers REJECTED label-arg-invalid"
                % (index, CAPTURE_LABEL_KEY, text, CAPTURE_LABEL_MAX_LENGTH))
    if CAPTURE_SUPERSIZE_KEY in step_args:
        text = handle_shape_probe(step_args.get(CAPTURE_SUPERSIZE_KEY))
        ok = text is None or (text.isdigit() and 1 <= int(text) <= CAPTURE_SUPERSIZE_MAX)
        if not ok:
            errors.append(
                "driver.steps[%d].args.%s: %r must be an integer 1..%d. The seam "
                "REJECTS anything else rather than clamping, because a typo that "
                "silently captured at 1x would read as a resolution problem"
                % (index, CAPTURE_SUPERSIZE_KEY, text, CAPTURE_SUPERSIZE_MAX))
    return errors


# StockScreen: the vocabularies, mirrored from the C# pure half
# (TestCommands/TestCommandStockScreen.cs; StockScreenSourceSyncTests keeps them
# byte-equal). `screen`, `act` and `pane` are closed and ride VERB_SCOPED_CLOSED_ARGS;
# `item` (a tech id, contract guid, strategy config name, facility id, craft name or
# kerbal name) and `part` (a runtime part name) are open-valued and checked for
# presence only.
STOCKSCREEN_VERB = "StockScreen"
STOCKSCREEN_SCREEN_KEY = "screen"
STOCKSCREEN_SCREEN_VALUES: Tuple[str, ...] = (
    "rnd", "astronaut", "missioncontrol", "administration", "facilitymenu",
    "launchsite", "editor", "crewdialog",
)
STOCKSCREEN_ACT_KEY = "act"
STOCKSCREEN_ACT_VALUES: Tuple[str, ...] = ("open", "close", "select", "hover")
STOCKSCREEN_PANE_KEY = "pane"
STOCKSCREEN_PANE_VALUES: Tuple[str, ...] = ("available", "active", "archive")
STOCKSCREEN_ITEM_KEY = "item"
STOCKSCREEN_PART_KEY = "part"
# TestCommandStockScreen.Supports, per screen.
STOCKSCREEN_SUPPORTED_ACTS: Dict[str, Tuple[str, ...]] = {
    "rnd": ("open", "close", "select", "hover"),
    "astronaut": ("open", "close", "hover"),
    "missioncontrol": ("open", "close", "select"),
    "administration": ("open", "close", "select"),
    "facilitymenu": ("open", "close", "hover"),
    "launchsite": ("open", "close", "select", "hover"),
    "editor": ("open", "close", "hover"),
    "crewdialog": ("open", "hover"),
}
# The seam's typed refusal / error reasons (TestCommandStockScreen.Reasons, same order).
STOCKSCREEN_REASONS: Tuple[str, ...] = (
    "stockscreen-screen-arg-missing", "stockscreen-screen-arg-invalid",
    "stockscreen-act-arg-missing", "stockscreen-act-arg-invalid",
    "stockscreen-act-unsupported", "stockscreen-item-arg-missing",
    "stockscreen-pane-arg-invalid", "stockscreen-pane-not-for-screen",
    "stockscreen-part-not-for-screen", "stockscreen-wrong-scene",
    "stockscreen-not-open", "stockscreen-already-open",
    "stockscreen-entry-not-found", "stockscreen-item-not-found",
    "stockscreen-no-tooltip", "stockscreen-career-only",
    "stockscreen-open-failed", "stockscreen-not-settled",
)


# The editor scene route: vocabularies mirrored from the C# pure half
# (TestCommands/TestCommandEditorRoute.cs; EditorRouteSourceSyncTests keeps them
# byte-equal). `facility` is closed but CANNOT ride VERB_SCOPED_CLOSED_ARGS: that table
# keys one verb per arg name and KscAction already owns `facility` (a facility id), so
# validate_go_to_editor_step checks its spelling. `craft` (a bare craft file stem) and
# LaunchFromEditor's `site` (a stock launch-site name) are open.
EDITORROUTE_GO_VERB = "GoToEditor"
EDITORROUTE_LAUNCH_VERB = "LaunchFromEditor"
EDITORROUTE_FACILITY_KEY = "facility"
EDITORROUTE_FACILITY_VALUES: Tuple[str, ...] = ("VAB", "SPH")
EDITORROUTE_CRAFT_KEY = "craft"
EDITORROUTE_SITE_KEY = "site"
# Refusals (REJECTED before anything was clicked) - each mapped to a driver-* subkind.
EDITORROUTE_REFUSAL_REASONS: Tuple[str, ...] = (
    "goeditor-facility-arg-missing", "goeditor-facility-arg-invalid",
    "goeditor-craft-arg-invalid", "goeditor-wrong-scene", "goeditor-craft-not-found",
    "goeditor-building-not-found", "goeditor-facility-closed",
    "launchfromeditor-wrong-scene", "launchfromeditor-no-ship",
    "launchfromeditor-launch-locked", "launchfromeditor-site-invalid",
    "launchfromeditor-site-obstructed",
)
# Post-click terminals (ERROR): the click happened and the scene never settled. NOT
# mapped, the switch-refused-by-stock rule - a refusal subkind would name a refusal that
# never happened.
EDITORROUTE_POST_ACT_REASONS: Tuple[str, ...] = (
    "goeditor-returned-to-menu", "goeditor-not-settled",
    "launchfromeditor-returned-to-menu", "launchfromeditor-not-settled",
)


def validate_go_to_editor_step(index: int, step_args: Dict) -> List[str]:
    """Pre-launch shape checks for one ``GoToEditor`` step: ``facility=`` is REQUIRED
    (its spelling is a VERB_SCOPED_CLOSED_ARGS row) and ``craft=``, when present, is a
    bare file stem - the C# side refuses a path separator or a ``..`` run."""
    errors: List[str] = []
    facility = step_args.get(EDITORROUTE_FACILITY_KEY)
    if facility is None:
        errors.append(
            "driver.steps[%d].args.%s: GoToEditor REQUIRES it (one of %s); the seam "
            "answers REJECTED goeditor-facility-arg-missing"
            % (index, EDITORROUTE_FACILITY_KEY,
               " or ".join(repr(v) for v in EDITORROUTE_FACILITY_VALUES)))
    elif facility not in EDITORROUTE_FACILITY_VALUES:
        errors.append(
            "driver.steps[%d].args.%s: %r must be one of %s (case-sensitive); the seam "
            "answers REJECTED goeditor-facility-arg-invalid"
            % (index, EDITORROUTE_FACILITY_KEY, facility,
               " or ".join(repr(v) for v in EDITORROUTE_FACILITY_VALUES)))
    craft = step_args.get(EDITORROUTE_CRAFT_KEY)
    if craft is not None and (not isinstance(craft, str) or not craft.strip()
                              or ".." in craft or any(c in craft for c in ("/", "\\", ":"))):
        errors.append(
            "driver.steps[%d].args.%s: %r must be a bare craft file stem; the seam answers "
            "REJECTED goeditor-craft-arg-invalid" % (index, EDITORROUTE_CRAFT_KEY, craft))
    return errors


def stockscreen_needs_item(screen: str, act: str, has_part: bool) -> bool:
    """TestCommandStockScreen.NeedsItem, verbatim."""
    if act == "select":
        return True
    if act == "hover":
        return not has_part and screen != "facilitymenu"
    if act == "open":
        return screen in ("facilitymenu", "editor")
    return False


def validate_stock_screen_step(index: int, step_args: Dict) -> List[str]:
    """Pre-launch shape checks for one ``StockScreen`` step: ``screen=`` and ``act=``
    are REQUIRED, the pair must be one the verb implements, ``item=`` must be present
    where the act needs it, and ``part=`` / ``pane=`` only where they are read. The
    closed spellings are VERB_SCOPED_CLOSED_ARGS rows; this adds what a flat table
    cannot say. Every fault here is a typed REJECTED after a whole KSP boot otherwise."""
    errors: List[str] = []
    screen = step_args.get(STOCKSCREEN_SCREEN_KEY)
    act = step_args.get(STOCKSCREEN_ACT_KEY)
    for key, value, allowed in ((STOCKSCREEN_SCREEN_KEY, screen, STOCKSCREEN_SCREEN_VALUES),
                                (STOCKSCREEN_ACT_KEY, act, STOCKSCREEN_ACT_VALUES)):
        if value is None:
            errors.append(
                "driver.steps[%d].args.%s: StockScreen REQUIRES it (one of %s); the seam "
                "answers REJECTED stockscreen-%s-arg-missing"
                % (index, key, " or ".join(repr(v) for v in allowed), key))
    if errors or screen not in STOCKSCREEN_SUPPORTED_ACTS:
        return errors
    if act not in STOCKSCREEN_SUPPORTED_ACTS[screen]:
        errors.append(
            "driver.steps[%d].args: screen=%s does not support act=%s (it supports %s); "
            "the seam answers REJECTED stockscreen-act-unsupported"
            % (index, screen, act, ", ".join(STOCKSCREEN_SUPPORTED_ACTS[screen])))
        return errors
    has_part = STOCKSCREEN_PART_KEY in step_args
    if has_part and not (act == "hover" and screen in ("rnd", "editor")):
        errors.append(
            "driver.steps[%d].args.%s: only a hover on screen=rnd or screen=editor reads "
            "it; the seam answers REJECTED stockscreen-part-not-for-screen"
            % (index, STOCKSCREEN_PART_KEY))
    if STOCKSCREEN_PANE_KEY in step_args and not (
            screen == "missioncontrol" and act in ("open", "select")):
        errors.append(
            "driver.steps[%d].args.%s: only screen=missioncontrol act=open|select reads "
            "it; the seam answers REJECTED stockscreen-pane-not-for-screen"
            % (index, STOCKSCREEN_PANE_KEY))
    if stockscreen_needs_item(screen, act, has_part) and not step_args.get(STOCKSCREEN_ITEM_KEY):
        errors.append(
            "driver.steps[%d].args.%s: screen=%s act=%s needs it; the seam answers "
            "REJECTED stockscreen-item-arg-missing" % (index, STOCKSCREEN_ITEM_KEY, screen, act))
    return errors


# SafeWriteCrash (D16 `safe-write`): mirrored from TestCommands/TestCommandSafeWriteCrash.cs
# (SafeWriteCrashSourceSyncTests keeps them byte-equal). `phase` is closed and rides
# VERB_SCOPED_CLOSED_ARGS; `recording` is an open committed-recording id, REQUIRED by
# phase=arm and read by no other phase.
SAFEWRITECRASH_VERB = "SafeWriteCrash"
SAFEWRITECRASH_PHASE_KEY = "phase"
SAFEWRITECRASH_PHASE_VALUES: Tuple[str, ...] = ("arm", "probe", "coldreload")
SAFEWRITECRASH_RECORDING_KEY = "recording"
SAFEWRITECRASH_REASONS: Tuple[str, ...] = (
    "safewritecrash-phase-arg-missing", "safewritecrash-phase-arg-invalid",
    "safewritecrash-recording-arg-missing", "safewritecrash-recording-not-found",
    "safewritecrash-no-sidecar", "safewritecrash-already-armed",
    "safewritecrash-arm-refused", "safewritecrash-no-baseline",
)


# The D18 player-action pair: mirrored from TestCommands/TestCommandRealSpawn.cs and
# TestCommandRecover.cs (RealSpawnRecoverSourceSyncTests keeps them byte-equal). Each
# verb takes ONE required open arg - a committed-recording id, or a vessel persistentId -
# usually a ${step.field} handle from ListHandles or an earlier RealSpawn.
REALSPAWN_VERB = "RealSpawn"
REALSPAWN_REC_KEY = "rec"
REALSPAWN_REASONS: Tuple[str, ...] = (
    "realspawn-rec-arg-missing", "realspawn-host-unavailable",
    "realspawn-unknown-recording", "realspawn-already-spawned",
    "realspawn-not-a-candidate", "realspawn-button-disabled",
    "realspawn-row-warps-to-departure",
)
RECOVER_VERB = "Recover"
RECOVER_PID_KEY = "pid"
RECOVER_REASONS: Tuple[str, ...] = (
    "recover-pid-arg-missing", "recover-pid-arg-invalid",
    "recover-mergedialog-arg-invalid", "recover-no-active-vessel", "recover-not-active-vessel",
    "recover-button-unavailable", "recover-button-locked",
    "recover-not-clear-to-save", "recover-cannot-leave-to-space-center",
)
# `Recover mergeDialog=refly`: the optional opt-in that lets a press inside a live Re-Fly
# session go into the Re-Fly merge modal (answered OK with mergeDialog=open, for the
# spec's next AnswerMergeDialog step) instead of being refused dialog-required. Closed,
# one value; a VERB_SCOPED_CLOSED_ARGS row (RealSpawnRecoverSourceSyncTests keeps the key
# and value byte-equal to TestCommandRecover.MergeDialogKey / MergeDialogReFlyValue).
RECOVER_MERGE_DIALOG_KEY = "mergeDialog"
RECOVER_MERGE_DIALOG_VALUES: Tuple[str, ...] = ("refly",)

# `ExitToSpaceCenter quitWithoutSaving=true`: drive stock's Esc-menu "Quit without saving"
# (onSceneConfirmExit, then LoadScene, no save) instead of the saving Space Center exit.
# Closed, one value; a VERB_SCOPED_CLOSED_ARGS row (ExitQuitWithoutSavingSourceSyncTests
# keeps the key, value and reason byte-equal to TestCommandExitToSpaceCenter).
EXIT_QUIT_WITHOUT_SAVING_VERB = "ExitToSpaceCenter"
EXIT_QUIT_WITHOUT_SAVING_KEY = "quitWithoutSaving"
EXIT_QUIT_WITHOUT_SAVING_VALUES: Tuple[str, ...] = ("true",)
EXIT_QUIT_WITHOUT_SAVING_INVALID_REASON = "exittospacecenter-quitwithoutsaving-arg-invalid"

# ExitToMainMenu: mirrored from TestCommands/TestCommandExitToMainMenu.cs
# (ExitToMainMenuSourceSyncTests keeps them byte-equal). No args. A refusal reuses
# ExitToSpaceCenter's `dialog-required`; the two ERROR reasons are its own.
EXIT_TO_MAIN_MENU_VERB = "ExitToMainMenu"
EXIT_TO_MAIN_MENU_TIMEOUT_REASON = "exittomainmenu-timeout"
EXIT_TO_MAIN_MENU_SAVE_FAILED_REASON = "exittomainmenu-save-failed"


# TrackingStationRecover: mirrored from TestCommands/TestCommandTrackingStationRecover.cs
# (TrackingStationRecoverSourceSyncTests keeps them byte-equal). One required pid= arg,
# the Recover grammar; `tsrecover-button-locked` is decided inside the Tracking Station
# and arrives as a late REJECTED.
TSRECOVER_VERB = "TrackingStationRecover"
TSRECOVER_PID_KEY = "pid"
TSRECOVER_REASONS: Tuple[str, ...] = (
    "tsrecover-pid-arg-missing", "tsrecover-pid-arg-invalid",
    "tsrecover-wrong-scene", "tsrecover-vessel-not-found",
    "tsrecover-target-is-ghost", "tsrecover-not-recoverable",
    "tsrecover-building-not-found", "tsrecover-facility-closed",
    "tsrecover-button-locked",
)


# KscMarkerRecover: mirrored from TestCommands/TestCommandKscMarkerRecover.cs
# (KscMarkerRecoverSourceSyncTests keeps them byte-equal). One required pid= arg, the
# Recover grammar; `kscrecover-marker-not-found` / `kscrecover-button-locked` are decided
# by the marker poll and arrive as late REJECTEDs (nothing was pressed).
KSCRECOVER_VERB = "KscMarkerRecover"
KSCRECOVER_PID_KEY = "pid"
KSCRECOVER_REASONS: Tuple[str, ...] = (
    "kscrecover-pid-arg-missing", "kscrecover-pid-arg-invalid",
    "kscrecover-wrong-scene", "kscrecover-vessel-not-found",
    "kscrecover-target-is-ghost", "kscrecover-not-recoverable",
    "kscrecover-marker-not-found", "kscrecover-button-locked",
)


# The Tracking Station route: mirrored from TestCommands/TestCommandTrackingStationRoute.cs
# (TrackingStationRouteSourceSyncTests keeps them byte-equal). No args. The REJECTED
# reasons are the C# `Reasons` array in order (the two *-locked ones arrive late, from the
# poll, with nothing pressed); the ERROR reasons follow a press and stay unmapped, the
# EDITORROUTE_POST_ACT_REASONS rule.
TSROUTE_GO_VERB = "GoToTrackingStation"
TSROUTE_LEAVE_VERB = "LeaveTrackingStation"
TSROUTE_REFUSAL_REASONS: Tuple[str, ...] = (
    "gototrackingstation-wrong-scene",
    "gototrackingstation-merge-dialog-pending",
    "gototrackingstation-building-not-found",
    "gototrackingstation-facility-closed",
    "gototrackingstation-facilities-locked",
    "leavetrackingstation-wrong-scene",
    "leavetrackingstation-merge-dialog-pending",
    "leavetrackingstation-not-allowed",
    "leavetrackingstation-leave-locked",
)
TSROUTE_POST_ACT_REASONS: Tuple[str, ...] = (
    "gototrackingstation-returned-to-menu",
    "gototrackingstation-timeout",
    "gototrackingstation-intro-not-dismissed",
    "leavetrackingstation-returned-to-menu",
    "leavetrackingstation-timeout",
    "leavetrackingstation-intro-not-dismissed",
)


# ReFlyRevert: mirrored from TestCommands/TestCommandReFlyRevert.cs (ReFlyRevertSourceSyncTests
# keeps them byte-equal). Two REQUIRED closed-value args, checked by
# validate_refly_revert_step (not VERB_SCOPED_CLOSED_ARGS: `choice` is AnswerMergeDialog's
# arg name too, and that table admits one owner verb per key). The menu / dialog refusals
# are decided by the completion poll and arrive as late REJECTEDs (no dialog button was
# pressed; the seam closes the stock menus first).
REFLYREVERT_VERB = "ReFlyRevert"
REFLYREVERT_CHOICE_KEY = "choice"
REFLYREVERT_TARGET_KEY = "target"
REFLYREVERT_CHOICE_VALUES: Tuple[str, ...] = ("discard", "retry", "cancel")
REFLYREVERT_TARGET_VALUES: Tuple[str, ...] = ("launch", "prelaunch")
REFLYREVERT_REASONS: Tuple[str, ...] = (
    "reflyrevert-choice-arg-missing", "reflyrevert-choice-arg-invalid",
    "reflyrevert-target-arg-missing", "reflyrevert-target-arg-invalid",
    "reflyrevert-wrong-scene", "reflyrevert-no-session",
    "reflyrevert-pause-menu-unavailable", "reflyrevert-revert-unavailable",
    "reflyrevert-option-unavailable", "reflyrevert-dialog-not-shown",
    "reflyrevert-choice-unavailable",
)


def validate_refly_revert_step(index: int, step_args: Dict) -> List[str]:
    """Pre-launch shape check for one ``ReFlyRevert`` step: ``choice=`` and ``target=``
    are both REQUIRED and each must be one of its closed, case-sensitive values (the
    seam's parse is fail-closed and answers REJECTED reflyrevert-*-arg-missing /
    -arg-invalid)."""
    errors: List[str] = []
    for key, values in ((REFLYREVERT_CHOICE_KEY, REFLYREVERT_CHOICE_VALUES),
                        (REFLYREVERT_TARGET_KEY, REFLYREVERT_TARGET_VALUES)):
        raw = step_args.get(key)
        if raw is None or str(raw) == "":
            errors.append(
                "driver.steps[%d].args.%s: %s REQUIRES it (one of %s); the seam answers "
                "REJECTED reflyrevert-%s-arg-missing"
                % (index, key, REFLYREVERT_VERB, " or ".join(repr(v) for v in values), key))
        elif raw not in values:
            errors.append(
                "driver.steps[%d].args.%s: %r must be one of %s (case-sensitive); the seam "
                "answers REJECTED reflyrevert-%s-arg-invalid"
                % (index, key, raw, " or ".join(repr(v) for v in values), key))
    return errors


# The largest persistentId a literal ``Recover pid=`` can name: KSP's persistentId is a
# uint, and the seam parses the arg with ``uint.TryParse``.
RECOVER_PID_MAX = 4294967295


# RenameVessel: mirrored from TestCommands/TestCommandRenameVessel.cs
# (RenameVesselSourceSyncTests keeps them byte-equal). `name=` is REQUIRED and must not be
# blank; `pid=` is OPTIONAL (absent = the active vessel) and, when present, has Recover's
# grammar. Neither is a closed-value arg, so neither sits in VERB_SCOPED_CLOSED_ARGS (and
# `name` is SetSetting / SaveGame / LoadGame's arg name too).
RENAMEVESSEL_VERB = "RenameVessel"
RENAMEVESSEL_NAME_KEY = "name"
RENAMEVESSEL_PID_KEY = "pid"
# The part-naming pair (both or neither): `part=` the runtime part name, `priority=` the
# part naming dialog's slider value, 0..GameSettings.VESSEL_NAMING_PRIORTY_LEVEL_MAX. The
# seam reads the live ceiling; the pre-launch check uses stock's shipped default (20), the
# value every provisioned instance runs with.
RENAMEVESSEL_PART_KEY = "part"
RENAMEVESSEL_PRIORITY_KEY = "priority"
RENAMEVESSEL_PRIORITY_MAX_DEFAULT = 20
RENAMEVESSEL_REASONS: Tuple[str, ...] = (
    "renamevessel-name-arg-missing", "renamevessel-name-arg-invalid",
    "renamevessel-pid-arg-invalid", "renamevessel-priority-arg-missing",
    "renamevessel-priority-arg-invalid", "renamevessel-priority-without-part",
    "renamevessel-no-active-vessel",
    "renamevessel-vessel-not-found", "renamevessel-target-is-ghost",
    "renamevessel-vessel-unloaded", "renamevessel-part-not-found",
    "renamevessel-part-ambiguous", "renamevessel-part-naming-unavailable",
    "renamevessel-accept-unavailable",
)


def validate_rename_vessel_step(index: int, step_args: Dict) -> List[str]:
    """Pre-launch shape check for one ``RenameVessel`` step: ``name=`` is REQUIRED and
    must not be blank (the seam answers REJECTED renamevessel-name-arg-missing /
    -arg-invalid), and an OPTIONAL literal ``pid=`` must be an ASCII decimal in
    1..4294967295 (Recover's grammar); a ``${step.field}`` handle in either is checked by
    the R10 static tier and resolved at run time."""
    errors: List[str] = []
    raw_name = step_args.get(RENAMEVESSEL_NAME_KEY)
    if raw_name is None or str(raw_name) == "":
        errors.append(
            "driver.steps[%d].args.%s: %s REQUIRES it; the seam answers REJECTED "
            "renamevessel-name-arg-missing" % (index, RENAMEVESSEL_NAME_KEY, RENAMEVESSEL_VERB))
    elif str(raw_name).strip() == "":
        errors.append(
            "driver.steps[%d].args.%s: %r is blank; the seam answers REJECTED "
            "renamevessel-name-arg-invalid" % (index, RENAMEVESSEL_NAME_KEY, raw_name))
    raw_pid = step_args.get(RENAMEVESSEL_PID_KEY)
    if raw_pid is not None and str(raw_pid) != "" and "${" not in str(raw_pid) and not (
            re.fullmatch(r"[0-9]+", str(raw_pid))
            and 0 < int(str(raw_pid)) <= RECOVER_PID_MAX):
        errors.append(
            "driver.steps[%d].args.%s: %r is not a positive decimal persistentId; the "
            "seam answers REJECTED renamevessel-pid-arg-invalid"
            % (index, RENAMEVESSEL_PID_KEY, raw_pid))
    raw_part = step_args.get(RENAMEVESSEL_PART_KEY)
    raw_priority = step_args.get(RENAMEVESSEL_PRIORITY_KEY)
    has_part = raw_part is not None and str(raw_part) != ""
    has_priority = raw_priority is not None and str(raw_priority) != ""
    if has_priority and not has_part:
        errors.append(
            "driver.steps[%d].args.%s: given without %s=; the seam answers REJECTED "
            "renamevessel-priority-without-part"
            % (index, RENAMEVESSEL_PRIORITY_KEY, RENAMEVESSEL_PART_KEY))
    elif has_part and not has_priority:
        errors.append(
            "driver.steps[%d].args.%s: %s= REQUIRES it (the part naming dialog's slider); "
            "the seam answers REJECTED renamevessel-priority-arg-missing"
            % (index, RENAMEVESSEL_PRIORITY_KEY, RENAMEVESSEL_PART_KEY))
    elif has_priority and "${" not in str(raw_priority) and not (
            re.fullmatch(r"[0-9]+", str(raw_priority))
            and int(str(raw_priority)) <= RENAMEVESSEL_PRIORITY_MAX_DEFAULT):
        errors.append(
            "driver.steps[%d].args.%s: %r is not a decimal in 0..%d (the part naming "
            "slider); the seam answers REJECTED renamevessel-priority-arg-invalid"
            % (index, RENAMEVESSEL_PRIORITY_KEY, raw_priority,
               RENAMEVESSEL_PRIORITY_MAX_DEFAULT))
    return errors


# PartAction: mirrored from TestCommands/TestCommandPartAction.cs (PartActionSourceSyncTests).
# `button=` is REQUIRED and closed (validated here, not as a VERB_SCOPED_CLOSED_ARGS row, so
# the act-specific `part=` rule sits beside it). `part=` is REQUIRED for every button but
# undock; `converter=` is OPTIONAL and only for startconverter / stopconverter (an exact
# BaseConverter.ConverterName); `all=` is OPTIONAL, closed to `true`, and refused on undock /
# decouple / controlfrom; `pid=` is OPTIONAL with Recover's grammar. `expectSnapshot=` (true |
# false), `rec=` (a recording id) and `tolerance=` (a decimal >= 0) are for inspect only;
# expectSnapshot=true needs rec=, and rec= / tolerance= need expectSnapshot=true.
# `partPid=` (any button) is OPTIONAL with the same uint grammar as `pid=`; `resource=` is
# REQUIRED on transfer and refused on every other button.
PARTACTION_VERB = "PartAction"
PARTACTION_BUTTON_KEY = "button"
PARTACTION_PART_KEY = "part"
PARTACTION_PID_KEY = "pid"
PARTACTION_CONVERTER_KEY = "converter"
PARTACTION_EXPECT_SNAPSHOT_KEY = "expectSnapshot"
PARTACTION_REC_KEY = "rec"
PARTACTION_TOLERANCE_KEY = "tolerance"
PARTACTION_PART_PID_KEY = "partPid"
PARTACTION_RESOURCE_KEY = "resource"
PARTACTION_BUTTONS_ACCEPTING_RESOURCE: Tuple[str, ...] = ("transfer",)
PARTACTION_EXPECT_SNAPSHOT_VALUES: Tuple[str, ...] = ("true", "false")
PARTACTION_BUTTONS_ACCEPTING_SNAPSHOT: Tuple[str, ...] = ("inspect",)
PARTACTION_BUTTON_VALUES: Tuple[str, ...] = (
    "undock", "decouple", "controlfrom", "deploy", "retract", "startconverter",
    "stopconverter", "experiment", "labprocess", "labtransmit", "inspect", "radiatoron",
    "radiatoroff", "activate", "explode", "chute", "runtest", "transfer", "servomax",
    "servomin", "rotoron", "rotoroff", "rotorbrake", "breakpanel", "breakwheel", "takedata",
    "collectall",
)
PARTACTION_BUTTONS_REQUIRING_PART: Tuple[str, ...] = tuple(
    b for b in PARTACTION_BUTTON_VALUES if b != "undock")
PARTACTION_BUTTONS_ACCEPTING_CONVERTER: Tuple[str, ...] = ("startconverter", "stopconverter")
PARTACTION_ALL_KEY = "all"
PARTACTION_ALL_VALUES: Tuple[str, ...] = ("true",)
PARTACTION_BUTTONS_ACCEPTING_ALL: Tuple[str, ...] = tuple(
    b for b in PARTACTION_BUTTON_VALUES
    if b not in ("undock", "decouple", "controlfrom", "explode", "transfer", "takedata",
                 "collectall"))
PARTACTION_REASONS: Tuple[str, ...] = (
    "partaction-button-arg-missing", "partaction-button-arg-invalid",
    "partaction-part-arg-missing", "partaction-converter-arg-unexpected",
    "partaction-all-arg-invalid", "partaction-all-arg-unexpected",
    "partaction-pid-arg-invalid", "partaction-part-pid-arg-invalid",
    "partaction-resource-arg-missing", "partaction-resource-arg-unexpected",
    "partaction-expect-snapshot-arg-invalid", "partaction-snapshot-arg-unexpected",
    "partaction-expect-snapshot-needs-rec", "partaction-rec-arg-invalid",
    "partaction-tolerance-arg-invalid",
    "partaction-no-active-vessel", "partaction-vessel-not-found",
    "partaction-target-is-ghost", "partaction-vessel-unloaded",
    "partaction-unknown-recording",
    "partaction-part-not-found", "partaction-converter-not-found",
    "partaction-part-ambiguous", "partaction-event-unavailable",
    "partaction-experiment-no-data", "partaction-lab-not-active-vessel",
    "partaction-lab-page-missing", "partaction-lab-value-zero", "partaction-lab-unavailable",
    "partaction-radiator-not-found", "partaction-engine-not-found",
    "partaction-parachute-not-found", "partaction-resource-not-found",
    "partaction-transfer-nothing-moved", "partaction-servo-not-found",
    "partaction-rotor-not-found", "partaction-deployable-not-found",
    "partaction-wheel-not-found", "partaction-container-not-found",
    "partaction-takedata-not-eva", "partaction-takedata-needs-confirm",
    "partaction-collect-not-active-vessel",
)


def validate_part_action_step(index: int, step_args: Dict) -> List[str]:
    """Pre-launch shape check for one ``PartAction`` step: ``button=`` REQUIRED and one of
    PARTACTION_BUTTON_VALUES (case-sensitive, the C# switch), ``part=`` REQUIRED for every
    button but ``undock``, an OPTIONAL non-empty ``converter=`` only on ``startconverter`` /
    ``stopconverter``, an OPTIONAL ``all=`` that is exactly ``true`` and not on ``undock`` /
    ``decouple`` / ``controlfrom``, an OPTIONAL literal ``pid=`` an ASCII decimal in
    1..4294967295, and the inspect-only ``expectSnapshot=`` (``true`` / ``false``, the STRING),
    ``rec=`` (needed by and only with ``expectSnapshot=true``) and ``tolerance=`` (a decimal
    >= 0, only with ``expectSnapshot=true``). A ``${step.field}`` handle is left to the R10
    static tier."""
    errors: List[str] = []
    act = step_args.get(PARTACTION_BUTTON_KEY)
    if act is None or str(act) == "":
        errors.append(
            "driver.steps[%d].args.%s: %s REQUIRES it; the seam answers REJECTED "
            "partaction-button-arg-missing" % (index, PARTACTION_BUTTON_KEY, PARTACTION_VERB))
    elif "${" not in str(act) and str(act) not in PARTACTION_BUTTON_VALUES:
        errors.append(
            "driver.steps[%d].args.%s: %r is not one of %s; the seam answers REJECTED "
            "partaction-button-arg-invalid"
            % (index, PARTACTION_BUTTON_KEY, act, ", ".join(PARTACTION_BUTTON_VALUES)))
    elif str(act) in PARTACTION_BUTTONS_REQUIRING_PART and not step_args.get(PARTACTION_PART_KEY):
        errors.append(
            "driver.steps[%d].args.%s: button=%s REQUIRES it; the seam answers REJECTED "
            "partaction-part-arg-missing" % (index, PARTACTION_PART_KEY, act))
    raw_converter = step_args.get(PARTACTION_CONVERTER_KEY)
    if (raw_converter is not None and str(raw_converter) != "" and act is not None
            and "${" not in str(act) and str(act) in PARTACTION_BUTTON_VALUES
            and str(act) not in PARTACTION_BUTTONS_ACCEPTING_CONVERTER):
        errors.append(
            "driver.steps[%d].args.%s: only %s read it, but this step is button=%s; the "
            "seam answers REJECTED partaction-converter-arg-unexpected"
            % (index, PARTACTION_CONVERTER_KEY,
               " / ".join(PARTACTION_BUTTONS_ACCEPTING_CONVERTER), act))
    raw_all = step_args.get(PARTACTION_ALL_KEY)
    if raw_all is not None and str(raw_all) != "" and "${" not in str(raw_all):
        # Step args are wire-encoded with str(value), so a TOML bool `true` is sent as `True`,
        # which the seam's case-sensitive parse refuses: the value must be the STRING "true".
        if isinstance(raw_all, bool) or str(raw_all) not in PARTACTION_ALL_VALUES:
            errors.append(
                "driver.steps[%d].args.%s: %r must be the STRING %s (a TOML bool is sent as "
                "`True`); the seam answers REJECTED partaction-all-arg-invalid"
                % (index, PARTACTION_ALL_KEY, raw_all,
                   " or ".join(repr(v) for v in PARTACTION_ALL_VALUES)))
        elif (act is not None and "${" not in str(act) and str(act) in PARTACTION_BUTTON_VALUES
              and str(act) not in PARTACTION_BUTTONS_ACCEPTING_ALL):
            errors.append(
                "driver.steps[%d].args.%s: button=%s presses one part only; the seam answers "
                "REJECTED partaction-all-arg-unexpected" % (index, PARTACTION_ALL_KEY, act))
    raw_pid = step_args.get(PARTACTION_PID_KEY)
    if raw_pid is not None and str(raw_pid) != "" and "${" not in str(raw_pid) and not (
            re.fullmatch(r"[0-9]+", str(raw_pid))
            and 0 < int(str(raw_pid)) <= RECOVER_PID_MAX):
        errors.append(
            "driver.steps[%d].args.%s: %r is not a positive decimal persistentId; the "
            "seam answers REJECTED partaction-pid-arg-invalid"
            % (index, PARTACTION_PID_KEY, raw_pid))
    raw_part_pid = step_args.get(PARTACTION_PART_PID_KEY)
    if raw_part_pid is not None and str(raw_part_pid) != "" and "${" not in str(raw_part_pid) \
            and not (re.fullmatch(r"[0-9]+", str(raw_part_pid))
                     and 0 < int(str(raw_part_pid)) <= RECOVER_PID_MAX):
        errors.append(
            "driver.steps[%d].args.%s: %r is not a positive decimal part persistentId; the "
            "seam answers REJECTED partaction-part-pid-arg-invalid"
            % (index, PARTACTION_PART_PID_KEY, raw_part_pid))
    raw_resource = step_args.get(PARTACTION_RESOURCE_KEY)
    has_resource = raw_resource is not None and str(raw_resource) != ""
    if act is not None and "${" not in str(act) and str(act) in PARTACTION_BUTTON_VALUES:
        if str(act) in PARTACTION_BUTTONS_ACCEPTING_RESOURCE and not has_resource:
            errors.append(
                "driver.steps[%d].args.%s: button=%s REQUIRES it; the seam answers REJECTED "
                "partaction-resource-arg-missing" % (index, PARTACTION_RESOURCE_KEY, act))
        elif str(act) not in PARTACTION_BUTTONS_ACCEPTING_RESOURCE and has_resource:
            errors.append(
                "driver.steps[%d].args.%s: only %s reads it, but this step is button=%s; the "
                "seam answers REJECTED partaction-resource-arg-unexpected"
                % (index, PARTACTION_RESOURCE_KEY,
                   " / ".join(PARTACTION_BUTTONS_ACCEPTING_RESOURCE), act))
    errors.extend(_validate_part_action_snapshot_args(index, step_args, act))
    return errors


def _validate_part_action_snapshot_args(index: int, step_args: Dict, act) -> List[str]:
    """The inspect-only snapshot args of one ``PartAction`` step, in the C#
    ``ParseSnapshotArgs`` gate order: an ``expectSnapshot=`` that is not the STRING ``true`` /
    ``false``, any of the three on another button, ``expectSnapshot=true`` without ``rec=``,
    ``rec=`` / ``tolerance=`` without it, a ``rec=`` holding a path sequence, a ``tolerance=``
    that is not a plain decimal >= 0. A value holding a ``${step.field}`` handle is skipped."""
    def literal(key):
        raw = step_args.get(key)
        if raw is None or str(raw) == "" or "${" in str(raw):
            return None
        return raw

    raw_expect = step_args.get(PARTACTION_EXPECT_SNAPSHOT_KEY)
    raw_rec = step_args.get(PARTACTION_REC_KEY)
    raw_tol = step_args.get(PARTACTION_TOLERANCE_KEY)
    has_expect = raw_expect is not None and str(raw_expect) != ""
    has_rec = raw_rec is not None and str(raw_rec) != ""
    has_tol = raw_tol is not None and str(raw_tol) != ""
    expect_lit = literal(PARTACTION_EXPECT_SNAPSHOT_KEY)
    if expect_lit is not None and (isinstance(expect_lit, bool)
                                   or str(expect_lit) not in PARTACTION_EXPECT_SNAPSHOT_VALUES):
        return ["driver.steps[%d].args.%s: %r must be the STRING true or false (a TOML bool is "
                "sent as `True`); the seam answers REJECTED partaction-expect-snapshot-arg-invalid"
                % (index, PARTACTION_EXPECT_SNAPSHOT_KEY, expect_lit)]
    known_button = act is not None and "${" not in str(act) and str(act) in PARTACTION_BUTTON_VALUES
    if ((has_expect or has_rec or has_tol) and known_button
            and str(act) not in PARTACTION_BUTTONS_ACCEPTING_SNAPSHOT):
        return ["driver.steps[%d].args: expectSnapshot= / rec= / tolerance= are for button=inspect "
                "only, but this step is button=%s; the seam answers REJECTED "
                "partaction-snapshot-arg-unexpected" % (index, act)]
    if has_expect and expect_lit is None:
        return []  # a ${step.field} handle: the R10 static tier checks it
    expect = expect_lit is not None and str(expect_lit) == "true"
    if expect and not has_rec:
        return ["driver.steps[%d].args.%s: expectSnapshot=true names no recording; the seam "
                "answers REJECTED partaction-expect-snapshot-needs-rec"
                % (index, PARTACTION_REC_KEY)]
    if not expect and (has_rec or has_tol):
        return ["driver.steps[%d].args: rec= / tolerance= need expectSnapshot=true; the seam "
                "answers REJECTED partaction-snapshot-arg-unexpected" % index]
    rec_lit = literal(PARTACTION_REC_KEY)
    if rec_lit is not None and ("/" in str(rec_lit) or "\\" in str(rec_lit) or ".." in str(rec_lit)):
        return ["driver.steps[%d].args.%s: %r is not a recording id; the seam answers REJECTED "
                "partaction-rec-arg-invalid" % (index, PARTACTION_REC_KEY, rec_lit)]
    tol_lit = literal(PARTACTION_TOLERANCE_KEY)
    if tol_lit is not None and not re.fullmatch(r"[0-9]*\.?[0-9]+|[0-9]+\.", str(tol_lit)):
        return ["driver.steps[%d].args.%s: %r is not a decimal >= 0; the seam answers REJECTED "
                "partaction-tolerance-arg-invalid" % (index, PARTACTION_TOLERANCE_KEY, tol_lit)]
    return []


# RevertToLaunch: mirrored from TestCommands/TestCommandRevertToLaunch.cs
# (RevertToLaunchSourceSyncTests). One optional closed arg: `target=launch|prelaunch`
# (absent = launch; prelaunch = Esc > Revert to VAB / SPH, landing in EDITOR).
REVERTTOLAUNCH_VERB = "RevertToLaunch"
REVERTTOLAUNCH_TARGET_KEY = "target"
REVERTTOLAUNCH_TARGET_VALUES: Tuple[str, ...] = ("launch", "prelaunch")
REVERTTOLAUNCH_REASONS: Tuple[str, ...] = (
    "reverttolaunch-target-arg-invalid", "reverttolaunch-refly-session",
    "reverttolaunch-unavailable", "reverttolaunch-prelaunch-unavailable",
)


def validate_revert_to_launch_step(index: int, step_args: Dict) -> List[str]:
    """Pre-launch shape check for one ``RevertToLaunch`` step: the verb takes only the
    optional ``target=launch|prelaunch``; any other arg would be sent and silently ignored,
    and another target value is refused ``reverttolaunch-target-arg-invalid``."""
    errors: List[str] = []
    extra = sorted(str(k) for k in (step_args or {}) if k != REVERTTOLAUNCH_TARGET_KEY)
    if extra:
        errors.append("driver.steps[%d].args: %s takes only %s=, so %s would be silently ignored"
                      % (index, REVERTTOLAUNCH_VERB, REVERTTOLAUNCH_TARGET_KEY, ", ".join(extra)))
    if step_args and REVERTTOLAUNCH_TARGET_KEY in step_args:
        value = step_args[REVERTTOLAUNCH_TARGET_KEY]
        if value not in REVERTTOLAUNCH_TARGET_VALUES:
            errors.append("driver.steps[%d].args.%s: %r is not one of %s; the seam answers "
                          "REJECTED reverttolaunch-target-arg-invalid"
                          % (index, REVERTTOLAUNCH_TARGET_KEY, value,
                             "|".join(REVERTTOLAUNCH_TARGET_VALUES)))
    return errors


# DriveVessel: mirrored from TestCommands/TestCommandDriveVessel.cs
# (DriveVesselSourceSyncTests). Drive mode: `wheelThrottle=` a finite value in [-1, 1]
# other than 0 and `seconds=` a finite span of game seconds in (0, 30], both REQUIRED.
# Settle mode: `settleBelow=` (m/s, finite, in (0, 0.1]) in place of `wheelThrottle=`,
# with the same `seconds=` as its bound; giving both is refused.
# Dock mode: the drive mode plus `untilDocked=true` (closed; refused with `settleBelow=`) and
# an OPTIONAL `maxSpeed=` (m/s, finite, in (0, 1]; only with `untilDocked=`). It ends OK at
# stock's first couple of one of the vessel's Ready docking ports, else ERROR
# drivevessel-did-not-dock when the span runs out.
# Crash mode: the drive mode plus `untilCrash=true` (closed; refused with `settleBelow=` or
# `untilDocked=`). It ends OK at the first stock part death of any vessel during the drive,
# else ERROR drivevessel-did-not-crash when the span runs out.
DRIVEVESSEL_VERB = "DriveVessel"
DRIVEVESSEL_THROTTLE_KEY = "wheelThrottle"
DRIVEVESSEL_SECONDS_KEY = "seconds"
DRIVEVESSEL_SETTLE_KEY = "settleBelow"
DRIVEVESSEL_UNTIL_DOCKED_KEY = "untilDocked"
DRIVEVESSEL_MAX_SPEED_KEY = "maxSpeed"
DRIVEVESSEL_UNTIL_DOCKED_VALUES: Tuple[str, ...] = ("true",)
DRIVEVESSEL_UNTIL_CRASH_KEY = "untilCrash"
DRIVEVESSEL_UNTIL_CRASH_VALUES: Tuple[str, ...] = ("true",)
DRIVEVESSEL_MAX_SECONDS = 30.0
DRIVEVESSEL_MAX_SETTLE_BELOW = 0.1
DRIVEVESSEL_MAX_DOCK_SPEED = 1.0
DRIVEVESSEL_REASONS: Tuple[str, ...] = (
    "drivevessel-throttle-arg-missing", "drivevessel-throttle-arg-invalid",
    "drivevessel-settle-arg-conflict", "drivevessel-settle-arg-invalid",
    "drivevessel-seconds-arg-missing", "drivevessel-seconds-arg-invalid",
    "drivevessel-dock-arg-invalid", "drivevessel-dock-arg-conflict",
    "drivevessel-maxspeed-arg-invalid", "drivevessel-maxspeed-arg-unexpected",
    "drivevessel-crash-arg-invalid", "drivevessel-crash-arg-conflict",
    "drivevessel-no-active-vessel", "drivevessel-vessel-packed",
    "drivevessel-not-on-surface", "drivevessel-no-wheel-motor",
    "drivevessel-no-docking-port",
)
DRIVEVESSEL_ERROR_REASONS: Tuple[str, ...] = (
    "drivevessel-vessel-lost", "drivevessel-did-not-move", "drivevessel-timeout",
    "drivevessel-did-not-settle", "drivevessel-did-not-dock",
    "drivevessel-did-not-crash",
)


def _finite_float_or_none(raw) -> Optional[float]:
    try:
        value = float(str(raw))
    except ValueError:
        return None
    return value if math.isfinite(value) else None


# ReadVesselResources: mirrored from TestCommands/TestCommandReadVesselResources.cs
# (ReadVesselResourcesSourceSyncTests). Exactly one selector, `pid=` (nonzero decimal uints)
# or `rec=` (recording ids), each a comma list of 1..8 entries; `resources=` a comma list of
# payload-key-safe names; `expect=` `R:amount;R:amount`; `tolerance=` a decimal >= 0;
# `expectSnapshot=` true|false, with rec= only. Not closed-value rows (`pid` is Recover's
# arg name too).
READVESSELRESOURCES_VERB = "ReadVesselResources"
READVESSELRESOURCES_PID_KEY = "pid"
READVESSELRESOURCES_REC_KEY = "rec"
READVESSELRESOURCES_RESOURCES_KEY = "resources"
READVESSELRESOURCES_EXPECT_KEY = "expect"
READVESSELRESOURCES_TOLERANCE_KEY = "tolerance"
READVESSELRESOURCES_EXPECT_SNAPSHOT_KEY = "expectSnapshot"
READVESSELRESOURCES_MAX_TARGETS = 8
READVESSELRESOURCES_KEYS: Tuple[str, ...] = (
    READVESSELRESOURCES_PID_KEY, READVESSELRESOURCES_REC_KEY,
    READVESSELRESOURCES_RESOURCES_KEY, READVESSELRESOURCES_EXPECT_KEY,
    READVESSELRESOURCES_TOLERANCE_KEY, READVESSELRESOURCES_EXPECT_SNAPSHOT_KEY,
)
READVESSELRESOURCES_REASONS: Tuple[str, ...] = (
    "readvesselresources-target-arg-missing", "readvesselresources-target-arg-conflict",
    "readvesselresources-pid-arg-invalid", "readvesselresources-rec-arg-invalid",
    "readvesselresources-too-many-targets", "readvesselresources-resources-arg-invalid",
    "readvesselresources-expect-arg-invalid", "readvesselresources-tolerance-arg-invalid",
    "readvesselresources-expect-snapshot-arg-invalid",
    "readvesselresources-expect-snapshot-needs-rec",
    "readvesselresources-unknown-recording", "readvesselresources-vessel-not-found",
    "readvesselresources-target-is-ghost",
)
_RESOURCE_NAME_RE = re.compile(r"[A-Za-z0-9_]+")
_INVARIANT_DECIMAL_RE = re.compile(r"[0-9]*\.?[0-9]+|[0-9]+\.")


def validate_read_vessel_resources_step(index: int, step_args: Dict) -> List[str]:
    """Pre-launch shape check for one ``ReadVesselResources`` step, the C# parse order: one
    selector of 1..8 entries, then ``resources=``, ``expect=``, ``tolerance=`` and
    ``expectSnapshot=``. A value holding a ``${step.field}`` handle is checked by the R10
    static tier and resolved at run time, so it is skipped here."""
    errors: List[str] = []
    v = READVESSELRESOURCES_VERB

    def literal(key):
        raw = step_args.get(key)
        if raw is None or str(raw) == "":
            return None
        return None if "${" in str(raw) else str(raw)

    raw_pid = step_args.get(READVESSELRESOURCES_PID_KEY)
    raw_rec = step_args.get(READVESSELRESOURCES_REC_KEY)
    has_pid = raw_pid is not None and str(raw_pid) != ""
    has_rec = raw_rec is not None and str(raw_rec) != ""
    if not has_pid and not has_rec:
        errors.append("driver.steps[%d].args: %s REQUIRES pid= or rec=; the seam answers "
                      "REJECTED readvesselresources-target-arg-missing" % (index, v))
    elif has_pid and has_rec:
        errors.append("driver.steps[%d].args: %s takes pid= OR rec=, not both; the seam "
                      "answers REJECTED readvesselresources-target-arg-conflict" % (index, v))
    else:
        key = READVESSELRESOURCES_PID_KEY if has_pid else READVESSELRESOURCES_REC_KEY
        raw = literal(key)
        if raw is not None:
            items = raw.split(",")
            if has_pid and not all(re.fullmatch(r"[0-9]+", i) and 0 < int(i) <= RECOVER_PID_MAX
                                   for i in items):
                errors.append("driver.steps[%d].args.pid: %r is not a comma list of positive "
                              "decimal persistentIds; the seam answers REJECTED "
                              "readvesselresources-pid-arg-invalid" % (index, raw))
            elif has_rec and not all(re.fullmatch(r"[0-9a-f]{32}", i) for i in items):
                errors.append("driver.steps[%d].args.rec: %r is not a comma list of recording "
                              "ids (32 lowercase hex); the seam answers REJECTED "
                              "readvesselresources-rec-arg-invalid" % (index, raw))
            elif len(items) > READVESSELRESOURCES_MAX_TARGETS:
                errors.append("driver.steps[%d].args.%s: %d entries, the seam reads at most %d; "
                              "it answers REJECTED readvesselresources-too-many-targets"
                              % (index, key, len(items), READVESSELRESOURCES_MAX_TARGETS))
    raw = literal(READVESSELRESOURCES_RESOURCES_KEY)
    if raw is not None:
        items = raw.split(",")
        if not all(_RESOURCE_NAME_RE.fullmatch(i) for i in items) or len(set(items)) != len(items):
            errors.append("driver.steps[%d].args.resources: %r is not a comma list of distinct "
                          "resource names; the seam answers REJECTED "
                          "readvesselresources-resources-arg-invalid" % (index, raw))
    raw = literal(READVESSELRESOURCES_EXPECT_KEY)
    if raw is not None:
        names = []
        ok = True
        for item in raw.split(";"):
            name, sep, amount = item.partition(":")
            if not sep or not _RESOURCE_NAME_RE.fullmatch(name) or name in names \
                    or not _INVARIANT_DECIMAL_RE.fullmatch(amount):
                ok = False
                break
            names.append(name)
        if not ok:
            errors.append("driver.steps[%d].args.expect: %r is not R:amount[;R:amount] with "
                          "distinct names and invariant decimals >= 0; the seam answers REJECTED "
                          "readvesselresources-expect-arg-invalid" % (index, raw))
    raw = literal(READVESSELRESOURCES_TOLERANCE_KEY)
    if raw is not None and not _INVARIANT_DECIMAL_RE.fullmatch(raw):
        errors.append("driver.steps[%d].args.tolerance: %r is not an invariant decimal >= 0; "
                      "the seam answers REJECTED readvesselresources-tolerance-arg-invalid"
                      % (index, raw))
    raw = literal(READVESSELRESOURCES_EXPECT_SNAPSHOT_KEY)
    if raw is not None:
        if raw not in ("true", "false"):
            errors.append("driver.steps[%d].args.expectSnapshot: %r is not true or false; the "
                          "seam answers REJECTED readvesselresources-expect-snapshot-arg-invalid"
                          % (index, raw))
        elif raw == "true" and not has_rec:
            errors.append("driver.steps[%d].args.expectSnapshot: needs rec= (a pid names no "
                          "recording); the seam answers REJECTED "
                          "readvesselresources-expect-snapshot-needs-rec" % index)
    extra = sorted(str(k) for k in step_args if k not in READVESSELRESOURCES_KEYS)
    if extra:
        errors.append("driver.steps[%d].args: %s reads only %s, so %s would be silently ignored"
                      % (index, v, ", ".join(READVESSELRESOURCES_KEYS), ", ".join(extra)))
    return errors


def validate_drive_vessel_step(index: int, step_args: Dict) -> List[str]:
    """Pre-launch shape check for one ``DriveVessel`` step: ``wheelThrottle=`` (drive) or
    ``settleBelow=`` (settle), never both, plus ``seconds=``, each REQUIRED and in range
    (the C# validators' bounds); the dock mode's ``untilDocked=true`` (not with settle) and
    its optional ``maxSpeed=``; the crash mode's ``untilCrash=true`` (not with settle or
    dock); and no other key (the verb reads none, so it would be
    sent and silently ignored)."""
    errors: List[str] = []
    raw = step_args.get(DRIVEVESSEL_THROTTLE_KEY)
    settle = step_args.get(DRIVEVESSEL_SETTLE_KEY)
    if settle is not None:
        if raw is not None:
            errors.append(
                "driver.steps[%d].args: %s takes %s or %s, not both; the seam answers "
                "REJECTED drivevessel-settle-arg-conflict"
                % (index, DRIVEVESSEL_VERB, DRIVEVESSEL_THROTTLE_KEY, DRIVEVESSEL_SETTLE_KEY))
        else:
            value = _finite_float_or_none(settle)
            if value is None or not 0.0 < value <= DRIVEVESSEL_MAX_SETTLE_BELOW:
                errors.append(
                    "driver.steps[%d].args.%s: %r is not a speed in (0, %g] m/s; the seam "
                    "answers REJECTED drivevessel-settle-arg-invalid"
                    % (index, DRIVEVESSEL_SETTLE_KEY, settle, DRIVEVESSEL_MAX_SETTLE_BELOW))
    elif raw is None or str(raw) == "":
        errors.append(
            "driver.steps[%d].args.%s: %s REQUIRES it; the seam answers REJECTED "
            "drivevessel-throttle-arg-missing"
            % (index, DRIVEVESSEL_THROTTLE_KEY, DRIVEVESSEL_VERB))
    else:
        value = _finite_float_or_none(raw)
        if value is None or value == 0.0 or not -1.0 <= value <= 1.0:
            errors.append(
                "driver.steps[%d].args.%s: %r is not a finite value in [-1, 1] other than 0; "
                "the seam answers REJECTED drivevessel-throttle-arg-invalid"
                % (index, DRIVEVESSEL_THROTTLE_KEY, raw))
    raw = step_args.get(DRIVEVESSEL_SECONDS_KEY)
    if raw is None or str(raw) == "":
        errors.append(
            "driver.steps[%d].args.%s: %s REQUIRES it; the seam answers REJECTED "
            "drivevessel-seconds-arg-missing"
            % (index, DRIVEVESSEL_SECONDS_KEY, DRIVEVESSEL_VERB))
    else:
        value = _finite_float_or_none(raw)
        if value is None or not 0.0 < value <= DRIVEVESSEL_MAX_SECONDS:
            errors.append(
                "driver.steps[%d].args.%s: %r is not a game-second span in (0, %g]; the "
                "seam answers REJECTED drivevessel-seconds-arg-invalid"
                % (index, DRIVEVESSEL_SECONDS_KEY, raw, DRIVEVESSEL_MAX_SECONDS))
    docked = step_args.get(DRIVEVESSEL_UNTIL_DOCKED_KEY)
    max_speed = step_args.get(DRIVEVESSEL_MAX_SPEED_KEY)
    if docked is None:
        if max_speed is not None:
            errors.append(
                "driver.steps[%d].args.%s: only a dock drive (%s=true) reads it; the seam "
                "answers REJECTED drivevessel-maxspeed-arg-unexpected"
                % (index, DRIVEVESSEL_MAX_SPEED_KEY, DRIVEVESSEL_UNTIL_DOCKED_KEY))
    elif isinstance(docked, bool) or str(docked) not in DRIVEVESSEL_UNTIL_DOCKED_VALUES:
        errors.append(
            "driver.steps[%d].args.%s: %r is not the string 'true'; the seam answers REJECTED "
            "drivevessel-dock-arg-invalid" % (index, DRIVEVESSEL_UNTIL_DOCKED_KEY, docked))
    elif settle is not None:
        errors.append(
            "driver.steps[%d].args: %s takes %s or %s, not both; the seam answers REJECTED "
            "drivevessel-dock-arg-conflict"
            % (index, DRIVEVESSEL_VERB, DRIVEVESSEL_UNTIL_DOCKED_KEY, DRIVEVESSEL_SETTLE_KEY))
    elif max_speed is not None:
        value = _finite_float_or_none(max_speed)
        if value is None or not 0.0 < value <= DRIVEVESSEL_MAX_DOCK_SPEED:
            errors.append(
                "driver.steps[%d].args.%s: %r is not a speed in (0, %g] m/s; the seam answers "
                "REJECTED drivevessel-maxspeed-arg-invalid"
                % (index, DRIVEVESSEL_MAX_SPEED_KEY, max_speed, DRIVEVESSEL_MAX_DOCK_SPEED))
    crash = step_args.get(DRIVEVESSEL_UNTIL_CRASH_KEY)
    if crash is not None:
        if isinstance(crash, bool) or str(crash) not in DRIVEVESSEL_UNTIL_CRASH_VALUES:
            errors.append(
                "driver.steps[%d].args.%s: %r is not the string 'true'; the seam answers "
                "REJECTED drivevessel-crash-arg-invalid"
                % (index, DRIVEVESSEL_UNTIL_CRASH_KEY, crash))
        elif settle is not None or docked is not None:
            errors.append(
                "driver.steps[%d].args: %s=true takes neither %s nor %s; the seam answers "
                "REJECTED drivevessel-crash-arg-conflict"
                % (index, DRIVEVESSEL_UNTIL_CRASH_KEY, DRIVEVESSEL_SETTLE_KEY,
                   DRIVEVESSEL_UNTIL_DOCKED_KEY))
    known = (DRIVEVESSEL_THROTTLE_KEY, DRIVEVESSEL_SECONDS_KEY, DRIVEVESSEL_SETTLE_KEY,
             DRIVEVESSEL_UNTIL_DOCKED_KEY, DRIVEVESSEL_MAX_SPEED_KEY,
             DRIVEVESSEL_UNTIL_CRASH_KEY)
    extra = sorted(str(k) for k in step_args if k not in known)
    if extra:
        errors.append("driver.steps[%d].args: %s reads only %s, so %s would be "
                      "silently ignored"
                      % (index, DRIVEVESSEL_VERB, ", ".join(known), ", ".join(extra)))
    return errors


# CrewTransfer: mirrored from TestCommands/TestCommandCrewTransfer.cs
# (CrewTransferSourceSyncTests). Both args REQUIRED and kept verbatim: `kerbal=` a crew
# member's full name, `part=` the destination's runtime part name (dot form).
CREWTRANSFER_VERB = "CrewTransfer"
CREWTRANSFER_KERBAL_KEY = "kerbal"
CREWTRANSFER_PART_KEY = "part"
CREWTRANSFER_REASONS: Tuple[str, ...] = (
    "crewtransfer-kerbal-arg-missing", "crewtransfer-part-arg-missing",
    "crewtransfer-no-active-vessel", "crewtransfer-vessel-not-ready",
    "crewtransfer-kerbal-not-aboard", "crewtransfer-transfer-running",
    "crewtransfer-part-not-found", "crewtransfer-part-ambiguous",
    "crewtransfer-transfer-unavailable",
)
CREWTRANSFER_ERROR_REASONS: Tuple[str, ...] = (
    "crewtransfer-threw", "crewtransfer-vetoed", "crewtransfer-timeout",
)


# CycleVessel: mirrored from TestCommands/TestCommandCycleVessel.cs
# (CycleVesselSourceSyncTests). `direction=` REQUIRED and exact (`next` | `prev`);
# `forceGhost=` optional, `true` / `false` (case-insensitive).
CYCLEVESSEL_VERB = "CycleVessel"
CYCLEVESSEL_DIRECTION_KEY = "direction"
CYCLEVESSEL_FORCE_GHOST_KEY = "forceGhost"
CYCLEVESSEL_DIRECTIONS: Tuple[str, ...] = ("next", "prev")
CYCLEVESSEL_REASONS: Tuple[str, ...] = (
    "cyclevessel-direction-arg-missing", "cyclevessel-direction-arg-invalid",
    "cyclevessel-forceghost-arg-invalid", "cyclevessel-no-active-vessel",
)
CYCLEVESSEL_OUTCOMES: Tuple[str, ...] = (
    "stock-early-return", "no-active-vessel", "no-candidates", "left-to-stock",
    "only-ghosts", "only-refused", "switched", "set-active-fallback",
    "pre-switch-handoff", "inert",
)


# EvaSeatBoard / EvaSeatLeave: mirrored from TestCommands/TestCommandEvaSeat.cs
# (EvaSeatSourceSyncTests). Neither verb reads an arg.
EVASEAT_BOARD_VERB = "EvaSeatBoard"
EVASEAT_LEAVE_VERB = "EvaSeatLeave"
EVASEAT_REASONS: Tuple[str, ...] = (
    "evaseatboard-not-eva", "evaseatboard-no-free-seat", "evaseatboard-not-near-seat",
    "evaseatboard-refused",
    "evaseatleave-no-active-vessel", "evaseatleave-not-seated",
    "evaseatleave-seated-ambiguous", "evaseatleave-tourist",
)
EVASEAT_ERROR_REASONS: Tuple[str, ...] = (
    "evaseatboard-threw", "evaseatboard-timeout",
    "evaseatleave-threw", "evaseatleave-timeout",
)


# PickUpFlag: mirrored from TestCommands/TestCommandPickUpFlag.cs (PickUpFlagSourceSyncTests).
# The verb reads no arg.
PICKUPFLAG_VERB = "PickUpFlag"
PICKUPFLAG_REASONS: Tuple[str, ...] = (
    "pickupflag-not-eva", "pickupflag-no-flag", "pickupflag-not-near-flag",
)
PICKUPFLAG_ERROR_REASONS: Tuple[str, ...] = (
    "pickupflag-threw", "pickupflag-flag-lost", "pickupflag-timeout",
)


# EvaMove: mirrored from TestCommands/TestCommandEvaMove.cs (EvaMoveSourceSyncTests).
EVAMOVE_VERB = "EvaMove"
EVAMOVE_MODE_KEY = "mode"
EVAMOVE_DIR_KEY = "dir"
EVAMOVE_SECONDS_KEY = "seconds"
EVAMOVE_STOW_KEY = "stow"
EVAMOVE_ARG_KEYS: Tuple[str, ...] = ("mode", "dir", "seconds", "stow")
EVAMOVE_MODES: Tuple[str, ...] = ("jetpack", "walk")
EVAMOVE_DIRS: Tuple[str, ...] = ("forward", "back", "left", "right", "up", "down")
EVAMOVE_JETPACK_ONLY_DIRS: Tuple[str, ...] = ("up", "down")
EVAMOVE_MIN_SECONDS = 0.1
EVAMOVE_MAX_SECONDS = 30.0
EVAMOVE_ARG_REASONS: Tuple[str, ...] = (
    "evamove-mode-invalid", "evamove-dir-invalid", "evamove-seconds-invalid",
    "evamove-stow-invalid",
)
EVAMOVE_REASONS: Tuple[str, ...] = (
    "evamove-not-eva", "evamove-no-jetpack", "evamove-no-fuel", "evamove-ragdoll",
    "evamove-not-on-ground", "evamove-pack-refused",
)
EVAMOVE_ERROR_REASONS: Tuple[str, ...] = (
    "evamove-threw", "evamove-kerbal-lost", "evamove-ragdolled", "evamove-no-effect",
    "evamove-stow-refused", "evamove-timeout",
)


# NewGame: mirrored from TestCommands/TestCommandNewGame.cs (NewGameSourceSyncTests). All
# three args are REQUIRED. `mode` CANNOT ride VERB_SCOPED_CLOSED_ARGS: that table keys one
# verb per arg name and UiAction already owns `mode` (the interface mode), so validate_spec
# skips the table's owner check for NewGame's own keys and validate_new_game_step checks the
# values. `save` must name the run save, the folder the boot LoadGame loaded, because the
# verb refuses any other (newgame-save-mismatch) and the produced-save harvest reads
# saves/<runSave>.
NEWGAME_VERB = "NewGame"
NEWGAME_MODE_KEY = "mode"
NEWGAME_PRESET_KEY = "preset"
NEWGAME_SAVE_KEY = "save"
# Optional `as=`: the game is created in ANOTHER folder and the loaded save is left as it is
# (the main-menu save switch, test-gap audit B4). The verb overwrites that folder the way
# stock's New Game overwrite does, so the validator holds it to `<runSaveName>-<suffix>`: a
# lane can only ever overwrite a folder named after its own run save.
NEWGAME_AS_KEY = "as"
NEWGAME_AS_SUFFIX_RE = re.compile(r"^[A-Za-z0-9_]+$")
NEWGAME_ARG_KEYS: Tuple[str, ...] = (NEWGAME_MODE_KEY, NEWGAME_PRESET_KEY, NEWGAME_SAVE_KEY,
                                     NEWGAME_AS_KEY)
NEWGAME_MODE_VALUES: Tuple[str, ...] = ("SCIENCE_SANDBOX", "CAREER", "SANDBOX")
NEWGAME_PRESET_VALUES: Tuple[str, ...] = ("Easy", "Normal", "Moderate", "Hard")
# The save sub-folder the verb's delete keeps (the craft a later GoToEditor craft= loads).
NEWGAME_PRESERVED_SAVE_ENTRY = "Ships"
NEWGAME_REASONS: Tuple[str, ...] = (
    "newgame-mode-arg-missing", "newgame-mode-arg-invalid",
    "newgame-preset-arg-missing", "newgame-preset-arg-invalid",
    "newgame-save-arg-missing", "newgame-save-arg-invalid",
    "newgame-wrong-scene", "newgame-save-mismatch", "newgame-main-menu-locked",
    "newgame-recorder-live", "newgame-active-tree", "newgame-pending-tree",
    "newgame-merge-dialog-pending", "newgame-refly-session",
    "newgame-switch-segment-session", "newgame-merge-journal", "newgame-as-arg-invalid",
)
# Post-exit terminals (ERROR): the verb left the Space Center and the new game did not land.
# NOT mapped to a refusal subkind (nothing was refused).
NEWGAME_ERROR_REASONS: Tuple[str, ...] = (
    "newgame-exit-timeout", "newgame-delete-failed", "newgame-create-failed",
    "newgame-returned-to-menu", "newgame-mismatch", "newgame-start-timeout",
)


def is_run_save_backup_entry(entry: str, run_save_name: str) -> bool:
    """True for a saves-root entry that is a PreParsekBackup sibling of the run save, or of a
    NewGame ``as=<runSave>-<suffix>`` save: ``<runSave> (pre-Parsek <ts>)`` or
    ``<runSave>-<suffix> (pre-Parsek <ts>)``. Never the run save, a second save, or another
    fixture's backup whose name merely starts with the run save's (``<runSave>x (pre-Parsek``)."""
    if not run_save_name:
        return False
    marker = " (pre-Parsek"
    i = entry.find(marker)
    if i < 0:
        return False
    owner = entry[:i]
    if owner == run_save_name:
        return True
    prefix = run_save_name + "-"
    return owner.startswith(prefix) and bool(NEWGAME_AS_SUFFIX_RE.match(owner[len(prefix):]))


def validate_new_game_step(index: int, step_args: Dict, run_save_name: Optional[str]) -> List[str]:
    """Pre-launch shape check for one ``NewGame`` step: ``mode=`` and ``preset=`` REQUIRED and
    in their closed, case-sensitive sets; ``save=`` REQUIRED and either ``${runSave}`` or the
    literal runSaveName (the LoadGame boot handshake's rule); no other key (the verb reads
    none, so it would be sent and silently ignored)."""
    errors: List[str] = []
    for key, values in ((NEWGAME_MODE_KEY, NEWGAME_MODE_VALUES),
                        (NEWGAME_PRESET_KEY, NEWGAME_PRESET_VALUES)):
        raw = step_args.get(key)
        if raw is None:
            errors.append(
                "driver.steps[%d].args.%s: NewGame REQUIRES it (one of %s); the seam answers "
                "REJECTED newgame-%s-arg-missing"
                % (index, key, " or ".join(repr(v) for v in values), key))
        elif raw not in values:
            errors.append(
                "driver.steps[%d].args.%s: %r must be one of %s (case-sensitive); the seam "
                "answers REJECTED newgame-%s-arg-invalid"
                % (index, key, raw, " or ".join(repr(v) for v in values), key))
    save = step_args.get(NEWGAME_SAVE_KEY)
    allowed_saves = [RUN_SAVE_TOKEN] + ([run_save_name] if run_save_name else [])
    if save is None:
        errors.append(
            "driver.steps[%d].args.%s: NewGame REQUIRES it ('%s'); the seam answers REJECTED "
            "newgame-save-arg-missing" % (index, NEWGAME_SAVE_KEY, RUN_SAVE_TOKEN))
    elif save not in allowed_saves:
        errors.append(
            "driver.steps[%d].args.%s: %r must be '%s' or runSaveName %r: the new game replaces "
            "the save the boot LoadGame loaded (the seam answers REJECTED newgame-save-mismatch "
            "for any other) and the produced-save harvest reads saves/<runSave>"
            % (index, NEWGAME_SAVE_KEY, save, RUN_SAVE_TOKEN, run_save_name))
    as_target = step_args.get(NEWGAME_AS_KEY)
    if as_target is not None:
        prefix = (run_save_name or "") + "-"
        suffix = str(as_target)[len(prefix):] if str(as_target).startswith(prefix) else ""
        if not run_save_name or not NEWGAME_AS_SUFFIX_RE.match(suffix):
            errors.append(
                "driver.steps[%d].args.%s: %r must be runSaveName plus '-' and a [A-Za-z0-9_] "
                "suffix (%r): the verb overwrites that folder like stock's New Game, so a lane may "
                "only name a folder of its own (the seam answers REJECTED newgame-as-arg-invalid "
                "for the loaded save or an unsafe name)"
                % (index, NEWGAME_AS_KEY, as_target, prefix + "b"))
    extra = sorted(str(k) for k in step_args if k not in NEWGAME_ARG_KEYS)
    if extra:
        errors.append("driver.steps[%d].args: NewGame reads only %s, so %s would be silently "
                      "ignored" % (index, ", ".join(NEWGAME_ARG_KEYS), ", ".join(extra)))
    return errors


# AlarmJump: mirrored from TestCommands/TestCommandAlarmJump.cs (AlarmJumpSourceSyncTests).
# Exactly one of `vessel=` / `pid=` (a positive base-10 uint); `jump=` optional, exact.
ALARMJUMP_VERB = "AlarmJump"
ALARMJUMP_VESSEL_KEY = "vessel"
ALARMJUMP_PID_KEY = "pid"
ALARMJUMP_JUMP_KEY = "jump"
ALARMJUMP_JUMP_VALUES: Tuple[str, ...] = ("shown", "always", "never")
ALARMJUMP_REASONS: Tuple[str, ...] = (
    "alarmjump-target-arg-missing", "alarmjump-target-arg-conflict",
    "alarmjump-pid-arg-invalid", "alarmjump-jump-arg-invalid",
    "alarmjump-no-alarm-clock", "alarmjump-target-not-found", "alarmjump-target-ambiguous",
)
ALARMJUMP_ERROR_REASONS: Tuple[str, ...] = (
    "alarmjump-add-failed", "alarmjump-trigger-failed", "alarmjump-no-dialog",
    "alarmjump-jump-threw",
)
ALARMJUMP_DECISIONS: Tuple[str, ...] = ("leave-to-stock", "refuse-ghost", "refuse-refly",
                                       "refuse-claimed", "inert")


def validate_alarm_jump_step(index: int, step_args: Dict) -> List[str]:
    """Pre-launch shape check for one ``AlarmJump`` step: exactly one of ``vessel=`` /
    ``pid=`` (a positive integer), ``jump=`` (when present) one of shown / always / never,
    and no other key (the verb reads none, so it would be sent and silently ignored)."""
    errors: List[str] = []
    vessel = step_args.get(ALARMJUMP_VESSEL_KEY)
    pid = step_args.get(ALARMJUMP_PID_KEY)
    has_vessel = vessel is not None and str(vessel) != ""
    has_pid = pid is not None and str(pid) != ""
    if not has_vessel and not has_pid:
        errors.append("driver.steps[%d].args: %s REQUIRES one of %s / %s; the seam answers "
                      "REJECTED alarmjump-target-arg-missing"
                      % (index, ALARMJUMP_VERB, ALARMJUMP_VESSEL_KEY, ALARMJUMP_PID_KEY))
    elif has_vessel and has_pid:
        errors.append("driver.steps[%d].args: %s takes only one of %s / %s; the seam answers "
                      "REJECTED alarmjump-target-arg-conflict"
                      % (index, ALARMJUMP_VERB, ALARMJUMP_VESSEL_KEY, ALARMJUMP_PID_KEY))
    elif has_pid and not (isinstance(pid, str) and HANDLE_REF_RE.fullmatch(pid)) and (
            isinstance(pid, bool) or not str(pid).isdigit() or int(str(pid)) <= 0
            or int(str(pid)) > 0xFFFFFFFF):
        # A ${label.key} reference (a pid an earlier step answered, MRW-3's
        # `Rewatch op=status otherVesselPid`) is checked when it resolves.
        errors.append("driver.steps[%d].args.%s: %r is not a positive uint; the seam answers "
                      "REJECTED alarmjump-pid-arg-invalid" % (index, ALARMJUMP_PID_KEY, pid))
    if ALARMJUMP_JUMP_KEY in step_args and str(step_args.get(ALARMJUMP_JUMP_KEY)) \
            not in ALARMJUMP_JUMP_VALUES:
        errors.append("driver.steps[%d].args.%s: %r is not one of %s; the seam answers REJECTED "
                      "alarmjump-jump-arg-invalid"
                      % (index, ALARMJUMP_JUMP_KEY, step_args.get(ALARMJUMP_JUMP_KEY),
                         "/".join(ALARMJUMP_JUMP_VALUES)))
    known = (ALARMJUMP_VESSEL_KEY, ALARMJUMP_PID_KEY, ALARMJUMP_JUMP_KEY)
    extra = sorted(str(k) for k in step_args if k not in known)
    if extra:
        errors.append("driver.steps[%d].args: %s reads only %s, so %s would be silently ignored"
                      % (index, ALARMJUMP_VERB, ", ".join(known), ", ".join(extra)))
    return errors


def validate_pick_up_flag_step(index: int, step_args: Dict) -> List[str]:
    """Pre-launch shape check for one ``PickUpFlag`` step: the verb reads no arg, so any key
    would be sent and silently ignored."""
    extra = sorted(str(k) for k in step_args)
    if extra:
        return ["driver.steps[%d].args: %s reads no args, so %s would be silently ignored"
                % (index, PICKUPFLAG_VERB, ", ".join(extra))]
    return []


def validate_eva_move_step(index: int, step_args: Dict) -> List[str]:
    """Pre-launch shape check for one ``EvaMove`` step, the C# TryParseArgs rules: mode and
    dir from their closed sets (up / down jetpack only), seconds a number in [0.1, 30],
    stow true / false and jetpack only, no other key."""
    errors: List[str] = []
    where = "driver.steps[%d].args" % index
    mode = step_args.get(EVAMOVE_MODE_KEY)
    if str(mode) not in EVAMOVE_MODES:
        errors.append("%s.%s: %r is not one of %s (the seam would refuse "
                      "evamove-mode-invalid)" % (where, EVAMOVE_MODE_KEY, mode, "/".join(EVAMOVE_MODES)))
    direction = step_args.get(EVAMOVE_DIR_KEY)
    if str(direction) not in EVAMOVE_DIRS:
        errors.append("%s.%s: %r is not one of %s (the seam would refuse "
                      "evamove-dir-invalid)" % (where, EVAMOVE_DIR_KEY, direction, "/".join(EVAMOVE_DIRS)))
    elif str(mode) == "walk" and str(direction) in EVAMOVE_JETPACK_ONLY_DIRS:
        errors.append("%s.%s: %r is jetpack only (the seam would refuse "
                      "evamove-dir-invalid)" % (where, EVAMOVE_DIR_KEY, direction))
    seconds = step_args.get(EVAMOVE_SECONDS_KEY)
    if not value_is_handle_templated(seconds):
        try:
            value = float(str(seconds)) if not isinstance(seconds, bool) else float("nan")
        except (TypeError, ValueError):
            value = float("nan")
        if not (EVAMOVE_MIN_SECONDS <= value <= EVAMOVE_MAX_SECONDS):
            errors.append("%s.%s: %r is not a number in [%s, %s] (the seam would refuse "
                          "evamove-seconds-invalid)" % (where, EVAMOVE_SECONDS_KEY, seconds,
                                                        EVAMOVE_MIN_SECONDS, EVAMOVE_MAX_SECONDS))
    if EVAMOVE_STOW_KEY in step_args:
        stow = step_args.get(EVAMOVE_STOW_KEY)
        stow_text = ("true" if stow else "false") if isinstance(stow, bool) else str(stow)
        if stow_text not in ("true", "false"):
            errors.append("%s.%s: %r is not true/false (the seam would refuse "
                          "evamove-stow-invalid)" % (where, EVAMOVE_STOW_KEY, stow))
        elif stow_text == "true" and str(mode) != "jetpack":
            errors.append("%s.%s: stow is jetpack only (the seam would refuse "
                          "evamove-stow-invalid)" % (where, EVAMOVE_STOW_KEY))
    extra = sorted(str(k) for k in step_args if k not in EVAMOVE_ARG_KEYS)
    if extra:
        errors.append("%s: %s reads only %s, so %s would be silently ignored"
                      % (where, EVAMOVE_VERB, ", ".join(EVAMOVE_ARG_KEYS), ", ".join(extra)))
    return errors



# FarWatch: mirrored from TestCommands/TestCommandFarWatch.cs (FarWatchSourceSyncTests).
FARWATCH_VERB = "FarWatch"
FARWATCH_OP_KEY = "op"
FARWATCH_INDEX_KEY = "index"
FARWATCH_TREE_KEY = "tree"
FARWATCH_MODE_KEY = "mode"
FARWATCH_VIA_KEY = "via"
FARWATCH_REC_KEY = "rec"
FARWATCH_DT_KEY = "dt"
FARWATCH_ARG_KEYS: Tuple[str, ...] = ("op", "index", "tree", "mode", "via", "rec", "dt")
FARWATCH_OPS: Tuple[str, ...] = ("start", "stop", "status", "cycle", "node", "alarm", "autosave",
                                 "markermenu", "markerwatch", "loseship",
                                 "orbitcontract")
FARWATCH_MODES: Tuple[str, ...] = ("follow", "hold")
FARWATCH_VIA_VALUES: Tuple[str, ...] = ("seam", "map", "recordings", "timeline", "missions")
# The window buttons a start can press (follow only; missions takes a tree).
FARWATCH_VIA_BUTTONS: Tuple[str, ...] = ("recordings", "timeline", "missions")
# The setup ops that take dt= (seconds ahead, > 0 and <= FARWATCH_MAX_DT_SECONDS).
FARWATCH_DT_OPS: Tuple[str, ...] = ("node", "alarm")
FARWATCH_MAX_DT_SECONDS = 21600.0
# The flight map ghost marker menu ops: markermenu opens it on one target (index / tree /
# rec, like start), markerwatch presses its Watch entry; neither reads mode, via or dt, and
# markerwatch names no target (the seam would refuse marker-arg-unread).
FARWATCH_MARKER_OPS: Tuple[str, ...] = ("markermenu", "markerwatch")
FARWATCH_MARKER_ARG_UNREAD_REASON = "marker-arg-unread"
# op=loseship destroys the running watch's own ship and reads no other key; op=orbitcontract
# (FW-28) accepts a stock orbit contract on the drone's orbit and reads no other key either.
FARWATCH_LOSESHIP_OP = "loseship"
FARWATCH_NO_ARG_OPS: Tuple[str, ...] = ("loseship", "orbitcontract")
FARWATCH_LOSESHIP_ARG_UNREAD_REASON = "loseship-arg-unread"


def validate_far_watch_step(index: int, step_args: Dict) -> List[str]:
    """Pre-launch shape check for one ``FarWatch`` step, the C# TryParseArgs rules: op from
    its closed set (required); node / alarm need dt (a positive number of seconds, at most
    a quarter day) and read nothing else; mode follow / hold; via seam / map / recordings /
    timeline / missions (every via but seam needs follow, which is the default mode, and
    missions needs a tree); for op=start and op=markermenu exactly one of index (a
    non-negative integer or a ${ref}), tree and rec; markermenu / markerwatch read no mode,
    via or dt, and markerwatch no target; loseship reads no key but op; no other key."""
    errors: List[str] = []
    where = "driver.steps[%d].args" % index
    op = step_args.get(FARWATCH_OP_KEY)
    if op is None:
        errors.append("%s.%s: required (the seam would refuse op-missing)" % (where, FARWATCH_OP_KEY))
    elif str(op) not in FARWATCH_OPS:
        errors.append("%s.%s: %r is not one of %s (the seam would refuse op-invalid)"
                      % (where, FARWATCH_OP_KEY, op, ", ".join(FARWATCH_OPS)))
    if str(op) in FARWATCH_DT_OPS:
        raw = step_args.get(FARWATCH_DT_KEY)
        if raw is None or str(raw) == "":
            errors.append("%s.%s: required for op=%s (the seam would refuse dt-missing)"
                          % (where, FARWATCH_DT_KEY, op))
        elif not str(raw).startswith("${"):
            try:
                dt = float(str(raw))
            except ValueError:
                dt = float("nan")
            if isinstance(raw, bool) or not (0.0 < dt <= FARWATCH_MAX_DT_SECONDS):
                errors.append("%s.%s: %r is not a number of seconds in (0, %s] (the seam would "
                              "refuse dt-invalid)" % (where, FARWATCH_DT_KEY, raw,
                                                      int(FARWATCH_MAX_DT_SECONDS)))
    elif FARWATCH_DT_KEY in step_args:
        errors.append("%s.%s: only op=node / op=alarm read dt, so it would be silently ignored"
                      % (where, FARWATCH_DT_KEY))
    if FARWATCH_MODE_KEY in step_args and str(step_args.get(FARWATCH_MODE_KEY)) not in FARWATCH_MODES:
        errors.append("%s.%s: %r is not one of %s (the seam would refuse mode-invalid)"
                      % (where, FARWATCH_MODE_KEY, step_args.get(FARWATCH_MODE_KEY),
                         ", ".join(FARWATCH_MODES)))
    if FARWATCH_VIA_KEY in step_args:
        via = str(step_args.get(FARWATCH_VIA_KEY))
        hold = str(step_args.get(FARWATCH_MODE_KEY, "follow")) == "hold"
        if via not in FARWATCH_VIA_VALUES:
            errors.append("%s.%s: %r is not one of %s (the seam would refuse via-invalid)"
                          % (where, FARWATCH_VIA_KEY, step_args.get(FARWATCH_VIA_KEY),
                             ", ".join(FARWATCH_VIA_VALUES)))
        elif via == "map" and hold:
            errors.append("%s.%s: the map entry is follow only (the seam would refuse "
                          "via-map-needs-follow)" % (where, FARWATCH_VIA_KEY))
        elif via in FARWATCH_VIA_BUTTONS and hold:
            errors.append("%s.%s: a window button entry is follow only (the seam would refuse "
                          "via-button-needs-follow)" % (where, FARWATCH_VIA_KEY))
        elif via == "missions" and FARWATCH_TREE_KEY not in step_args:
            errors.append("%s.%s: the Missions Watch button takes a tree (the seam would refuse "
                          "via-missions-needs-tree)" % (where, FARWATCH_VIA_KEY))
    if str(op) in FARWATCH_NO_ARG_OPS:
        unread = sorted(str(k) for k in step_args if k != FARWATCH_OP_KEY)
        if unread:
            errors.append("%s: op=%s does not read %s (the seam would refuse %s)"
                          % (where, op, ", ".join(unread), FARWATCH_LOSESHIP_ARG_UNREAD_REASON))
        return errors
    if str(op) in FARWATCH_MARKER_OPS:
        # dt is reported once by the dt rule above.
        unread = [k for k in (FARWATCH_MODE_KEY, FARWATCH_VIA_KEY) if k in step_args]
        if str(op) == "markerwatch":
            unread += [k for k in (FARWATCH_INDEX_KEY, FARWATCH_TREE_KEY, FARWATCH_REC_KEY) if k in step_args]
        if unread:
            errors.append("%s: op=%s does not read %s (the seam would refuse %s)"
                          % (where, op, ", ".join(sorted(unread)), FARWATCH_MARKER_ARG_UNREAD_REASON))
    if str(op) in ("start", "markermenu"):
        has_index = FARWATCH_INDEX_KEY in step_args
        has_tree = FARWATCH_TREE_KEY in step_args
        has_rec = FARWATCH_REC_KEY in step_args
        targets = int(has_index) + int(has_tree) + int(has_rec)
        if targets > 1:
            errors.append("%s: %s takes one of index, tree and rec (the seam would refuse "
                          "target-ambiguous)" % (where, op))
        elif targets == 0:
            errors.append("%s: %s needs index, tree or rec (the seam would refuse "
                          "target-missing)" % (where, op))
        elif has_index:
            raw = step_args.get(FARWATCH_INDEX_KEY)
            text = str(raw)
            if isinstance(raw, bool) or not (text.isdigit() or text.startswith("${")):
                errors.append("%s.%s: %r is not a non-negative integer (the seam would refuse "
                              "index-invalid)" % (where, FARWATCH_INDEX_KEY, raw))
    extra = sorted(str(k) for k in step_args if k not in FARWATCH_ARG_KEYS)
    if extra:
        errors.append("%s: %s reads only %s, so %s would be silently ignored"
                      % (where, FARWATCH_VERB, ", ".join(FARWATCH_ARG_KEYS), ", ".join(extra)))
    return errors


# Rewatch (docs/dev/design-mission-rewatch.md 8 step 1): mirrored from
# TestCommands/TestCommandRewatch.cs (RewatchSourceSyncTests).
REWATCH_VERB = "Rewatch"
REWATCH_OP_KEY = "op"
REWATCH_TREE_KEY = "tree"
REWATCH_CHECK_KEY = "check"
REWATCH_TARGET_KEY = "target"
REWATCH_TO_KEY = "to"
REWATCH_ROW_KEY = "row"
REWATCH_UT_KEY = "ut"
REWATCH_ARG_KEYS: Tuple[str, ...] = ("op", "tree", "check", "target", "to", "row", "ut")
REWATCH_OPS: Tuple[str, ...] = ("start", "stop", "status", "abandon", "probe", "jump")
# op=jump (design-mission-rewatch.md 13) warps to a mission moment the way a Profile row's `>`
# does, TWO-PHASE, OK once it arrived at 1x: exactly one of to=<next|last>, row=<Profile row
# key> or ut=<a number> (or a ${ref}); no other key.
REWATCH_JUMP_OP = "jump"
REWATCH_JUMP_TO_VALUES: Tuple[str, ...] = ("next", "last")
# op=probe (step 2, design 8 row 2) drives one entry point of the mission-only rule through
# its real code in the visit's flight: check=<one of these>, a target exactly for the three
# that name one (a body name or a vessel's persistent id).
REWATCH_PROBE_OP = "probe"
REWATCH_PROBE_CHECKS: Tuple[str, ...] = ("cycle", "mapfocus", "mapmenu", "switch", "exitwatch", "gates")
REWATCH_PROBE_TARGET_CHECKS: Tuple[str, ...] = ("mapfocus", "mapmenu", "switch")
# op=abandon (test-only) answers OK and then quits the game without leaving the rewatch.
REWATCH_ABANDON_OP = "abandon"
# tree=<id> | first | latest | name:<x>.
REWATCH_TREE_NAME_PREFIX = "name:"
# The seam's parse refusals (REJECTED msg=<reason>), byte-equal to the C# constants.
REWATCH_OP_MISSING_REASON = "op-missing"
REWATCH_OP_INVALID_REASON = "op-invalid"
REWATCH_TREE_MISSING_REASON = "tree-missing"
REWATCH_ARG_UNREAD_REASON = "arg-unread"
REWATCH_CHECK_MISSING_REASON = "check-missing"
REWATCH_CHECK_INVALID_REASON = "check-invalid"
REWATCH_TARGET_MISSING_REASON = "target-missing"
REWATCH_JUMP_TARGET_MISSING_REASON = "jump-target-missing"
REWATCH_JUMP_TARGET_AMBIGUOUS_REASON = "jump-target-ambiguous"
REWATCH_TO_INVALID_REASON = "to-invalid"
REWATCH_UT_INVALID_REASON = "ut-invalid"
REWATCH_ROW_NOT_FOUND_REASON = "row-not-found"
REWATCH_PARSE_REASONS: Tuple[str, ...] = (
    REWATCH_OP_MISSING_REASON, REWATCH_OP_INVALID_REASON, REWATCH_TREE_MISSING_REASON,
    REWATCH_ARG_UNREAD_REASON, REWATCH_CHECK_MISSING_REASON, REWATCH_CHECK_INVALID_REASON,
    REWATCH_TARGET_MISSING_REASON, REWATCH_JUMP_TARGET_MISSING_REASON,
    REWATCH_JUMP_TARGET_AMBIGUOUS_REASON, REWATCH_TO_INVALID_REASON, REWATCH_UT_INVALID_REASON,
    REWATCH_ROW_NOT_FOUND_REASON,
)
# op=jump's run-time answers: the row picks (REJECTED) and the jump's own ERRORs.
REWATCH_NO_LATER_ROW_REASON = "no-later-row"
REWATCH_NO_PROFILE_REASON = "no-profile"
REWATCH_JUMP_REFUSED_PREFIX = "jump-refused:"
REWATCH_JUMP_CANCELLED_PREFIX = "jump-cancelled:"
# The run-time refusals a spec may pin.
REWATCH_ENTRY_REFUSED_PREFIX = "entry-refused:"
REWATCH_ABORTED_ERROR = "rewatch-aborted"
REWATCH_TIMEOUT_ERROR = "rewatch-timeout"
REWATCH_NOT_WATCHING_REASON = "rewatch-not-watching"
REWATCH_WRONG_SCENE_REASON = "rewatch-wrong-scene"
# The rewatch return points live in the instance's GameData (design 5.2).
REWATCH_RETURN_POINT_SEGMENTS: Tuple[str, ...] = ("GameData", "Parsek", "PluginData", "Rewatch")


def validate_rewatch_step(index: int, step_args: Dict) -> List[str]:
    """Pre-launch shape check for one ``Rewatch`` step, the C# TryParseArgs rules: op from
    its closed set (required); op=start needs a non-empty tree (an id, first, latest,
    name:<x> or a ${ref}); every other op reads no tree; op=probe needs a check from its
    closed set and a target exactly when the check names one; no other op reads check or
    target; no key outside the verb's set."""
    errors: List[str] = []
    where = "driver.steps[%d].args" % index
    op = step_args.get(REWATCH_OP_KEY)
    check = step_args.get(REWATCH_CHECK_KEY)
    target = step_args.get(REWATCH_TARGET_KEY)
    jump_keys = (REWATCH_TO_KEY, REWATCH_ROW_KEY, REWATCH_UT_KEY)
    named = [k for k in jump_keys if k in step_args]
    if str(op) == REWATCH_JUMP_OP:
        if check is not None or target is not None or REWATCH_TREE_KEY in step_args:
            errors.append("%s: op=jump reads only %s (the seam would refuse %s)"
                          % (where, ", ".join(jump_keys), REWATCH_ARG_UNREAD_REASON))
        if not named:
            errors.append("%s: op=jump names its target, one of %s (the seam would refuse %s)"
                          % (where, ", ".join(jump_keys), REWATCH_JUMP_TARGET_MISSING_REASON))
        elif len(named) > 1:
            errors.append("%s: op=jump names one target, not %s (the seam would refuse %s)"
                          % (where, ", ".join(named), REWATCH_JUMP_TARGET_AMBIGUOUS_REASON))
        elif named[0] == REWATCH_TO_KEY and str(step_args.get(REWATCH_TO_KEY)) not in REWATCH_JUMP_TO_VALUES:
            errors.append("%s.%s: %r is not one of %s (the seam would refuse %s)"
                          % (where, REWATCH_TO_KEY, step_args.get(REWATCH_TO_KEY),
                             ", ".join(REWATCH_JUMP_TO_VALUES), REWATCH_TO_INVALID_REASON))
        elif named[0] == REWATCH_ROW_KEY and not str(step_args.get(REWATCH_ROW_KEY)).strip():
            errors.append("%s.%s: an empty row key (the seam would refuse %s)"
                          % (where, REWATCH_ROW_KEY, REWATCH_ROW_NOT_FOUND_REASON))
        elif named[0] == REWATCH_UT_KEY:
            ut = str(step_args.get(REWATCH_UT_KEY))
            if not ut.startswith("${"):
                try:
                    v = float(ut)
                    if v != v or v in (float("inf"), float("-inf")):
                        raise ValueError(ut)
                except ValueError:
                    errors.append("%s.%s: %r is not a number (the seam would refuse %s)"
                                  % (where, REWATCH_UT_KEY, ut, REWATCH_UT_INVALID_REASON))
        extra = sorted(str(k) for k in step_args if k not in REWATCH_ARG_KEYS)
        if extra:
            errors.append("%s: %s reads only %s, so %s would be silently ignored"
                          % (where, REWATCH_VERB, ", ".join(REWATCH_ARG_KEYS), ", ".join(extra)))
        return errors
    if named and op is not None and str(op) in REWATCH_OPS:
        errors.append("%s: op=%s does not read %s (the seam would refuse %s)"
                      % (where, op, ", ".join(named), REWATCH_ARG_UNREAD_REASON))
    if str(op) == REWATCH_PROBE_OP:
        if check is None:
            errors.append("%s.%s: op=probe names the check (the seam would refuse %s)"
                          % (where, REWATCH_CHECK_KEY, REWATCH_CHECK_MISSING_REASON))
        elif str(check) not in REWATCH_PROBE_CHECKS:
            errors.append("%s.%s: %r is not one of %s (the seam would refuse %s)"
                          % (where, REWATCH_CHECK_KEY, check, ", ".join(REWATCH_PROBE_CHECKS),
                             REWATCH_CHECK_INVALID_REASON))
        elif str(check) in REWATCH_PROBE_TARGET_CHECKS:
            if target is None or isinstance(target, bool) or not str(target).strip():
                errors.append("%s.%s: check=%s names its target (the seam would refuse %s)"
                              % (where, REWATCH_TARGET_KEY, check, REWATCH_TARGET_MISSING_REASON))
        elif target is not None:
            errors.append("%s: check=%s does not read %s (the seam would refuse %s)"
                          % (where, check, REWATCH_TARGET_KEY, REWATCH_ARG_UNREAD_REASON))
    elif check is not None or target is not None:
        errors.append("%s: op=%s does not read %s or %s (the seam would refuse %s)"
                      % (where, op, REWATCH_CHECK_KEY, REWATCH_TARGET_KEY, REWATCH_ARG_UNREAD_REASON))
    if op is None:
        errors.append("%s.%s: required (the seam would refuse %s)"
                      % (where, REWATCH_OP_KEY, REWATCH_OP_MISSING_REASON))
    elif str(op) not in REWATCH_OPS:
        errors.append("%s.%s: %r is not one of %s (the seam would refuse %s)"
                      % (where, REWATCH_OP_KEY, op, ", ".join(REWATCH_OPS), REWATCH_OP_INVALID_REASON))
    if str(op) == "start":
        tree = step_args.get(REWATCH_TREE_KEY)
        if tree is None or isinstance(tree, bool) or not str(tree).strip() \
                or str(tree) == REWATCH_TREE_NAME_PREFIX:
            errors.append("%s.%s: op=start names the mission (an id, first, latest or name:<x>; "
                          "the seam would refuse %s)" % (where, REWATCH_TREE_KEY, REWATCH_TREE_MISSING_REASON))
    elif op is not None and str(op) in REWATCH_OPS and REWATCH_TREE_KEY in step_args:
        errors.append("%s: op=%s does not read %s (the seam would refuse %s)"
                      % (where, op, REWATCH_TREE_KEY, REWATCH_ARG_UNREAD_REASON))
    extra = sorted(str(k) for k in step_args if k not in REWATCH_ARG_KEYS)
    if extra:
        errors.append("%s: %s reads only %s, so %s would be silently ignored"
                      % (where, REWATCH_VERB, ", ".join(REWATCH_ARG_KEYS), ", ".join(extra)))
    return errors


# ---------------------------------------------------------------------------
# Two-boot lanes (the relaunch, design-autotest-harness-core.md "Two-boot lanes"; first
# user: lane MRW-4, design-mission-rewatch.md 6.4). A seam step may carry the step-level
# key `relaunchAfter`, which ends the current KSP boot once the step answered its expect:
#   "exit" - the step itself makes the game quit (FlushAndQuit, Rewatch op=abandon); run.py
#            waits for the process to exit (bounded, RELAUNCH_EXIT_WAIT_SECONDS, then KILLED
#            scope relaunch-exit: a quit that never came).
#   "kill" - any other seam step; run.py kills the process tree once it answered (a crash,
#            nothing in the game runs after the answer).
# Then run.py moves the boot's KSP.log / Player.log aside, launches KSP again on the SAME
# install with NO re-staging (the save, the channel files and GameData/Parsek/PluginData/
# stay as the boot left them) and drives the next step, which must be the next boot's
# LoadGame of the staged save. Once KSP is down for good the set-aside logs are stitched
# back in front of the last boot's (one marker line per later boot), so every reader after
# the drive reads one KSP.log covering every boot of the attempt.
# ---------------------------------------------------------------------------

RELAUNCH_AFTER_KEY = "relaunchAfter"
RELAUNCH_EXIT = "exit"
RELAUNCH_KILL = "kill"
RELAUNCH_VALUES: Tuple[str, ...] = (RELAUNCH_EXIT, RELAUNCH_KILL)
# How long a boot may take to exit after its quitting step answered. KSP's own
# Application.Quit teardown is seconds; past this the attempt is KILLED (scope
# relaunch-exit): the seam answered OK for a quit that never came.
RELAUNCH_EXIT_WAIT_SECONDS = 120.0
RELAUNCH_KILL_SCOPE = "relaunch-exit"
# The two per-boot logs KSP / Unity rewrite at every boot (Player.log is the instance's
# own, slotrun.ksp_launch_args' -logFile).
RELAUNCH_BOOT_LOGS: Tuple[str, ...] = ("KSP.log", "Player.log")
# One line in front of every boot after the first in a stitched log. No `[Parsek]` in it,
# so the C# log validator never parses it as a Parsek line; a logContract may pin it to
# order a boot's lines (`\[harness\] ---- relaunch: boot 2 `).
RELAUNCH_STITCH_PREFIX = "[harness] ---- relaunch: boot "
RELAUNCH_STITCH_MARKER = RELAUNCH_STITCH_PREFIX + "%d of this attempt starts here ----"


def step_quits_the_game(step: Dict) -> bool:
    """True when a seam step's OK means the game then quits on its own: FlushAndQuit, and
    Rewatch op=abandon (test-only: OK, then Application.Quit without leaving the rewatch)."""
    if not isinstance(step, dict):
        return False
    cmd = step.get("cmd")
    if cmd == "FlushAndQuit":
        return True
    if cmd == REWATCH_VERB:
        return str((step.get("args", {}) or {}).get(REWATCH_OP_KEY)) == REWATCH_ABANDON_OP
    return False


def step_relaunch_mode(step: Dict) -> Optional[str]:
    """The step's relaunch mode ("exit" / "kill"), or None for a step that ends no boot.
    Read only after validate_relaunch_steps accepted the spec."""
    if not isinstance(step, dict):
        return None
    value = step.get(RELAUNCH_AFTER_KEY)
    return value if value in RELAUNCH_VALUES else None


def spec_boot_count(spec: Dict) -> int:
    """How many KSP boots the spec's drive runs: one plus one per relaunch step."""
    steps = ((spec or {}).get("driver", {}) or {}).get("steps", []) or []
    return 1 + sum(1 for s in steps if step_relaunch_mode(s) is not None)


def split_steps_into_boots(steps: Sequence[Dict]) -> List[List[int]]:
    """The step indices of each boot, in boot order: a relaunch step is the LAST step of
    its boot. A spec with no relaunch is one boot holding every index."""
    boots: List[List[int]] = [[]]
    for i, step in enumerate(steps or []):
        boots[-1].append(i)
        if step_relaunch_mode(step) is not None and i + 1 < len(steps):
            boots.append([])
    return boots


def spec_expects_live_recording_in_last_boot(spec: Dict) -> bool:
    """``spec_expects_live_recording`` over the LAST boot's steps only, the session the C#
    log validator reads (ParsekKspLogParser.SelectLatestSession picks the last
    `SessionStart`, and every boot prints one). Identical to ``spec_expects_live_recording``
    for a one-boot spec. A two-boot lane whose recording happens in boot 1 (MRW-4) has
    nothing to record in boot 2, so REC-001 / REC-003 are suppressed there; boot 1's lines
    are read by the logContract (required / forbidden run over the stitched log)."""
    driver = (spec or {}).get("driver", {}) or {}
    steps = driver.get("steps", []) or []
    boots = split_steps_into_boots(steps)
    if len(boots) <= 1:
        return spec_expects_live_recording(spec)
    last = [steps[i] for i in boots[-1]]
    sub = dict(spec)
    sub["driver"] = dict(driver)
    sub["driver"]["steps"] = last
    return spec_expects_live_recording(sub)


def validate_relaunch_steps(steps: Sequence[Dict], driver: Dict,
                            run_save_name: Optional[str] = None) -> List[str]:
    """The `relaunchAfter` rules: one of "exit" / "kill"; never on a mission-phase step;
    expect OK (a refused step ends no boot); "exit" only on a step that quits the game
    (FlushAndQuit, Rewatch op=abandon), "kill" never on one (the game is already going);
    never the last step; the next step is the next boot's LoadGame of the staged save (KSP
    boots to the main menu, where LoadGame is the boot handshake); and no autorun driver
    (its env hook would fire a batch at every boot)."""
    errors: List[str] = []
    steps = [s for s in (steps or []) if isinstance(s, dict)]
    any_relaunch = False
    for i, step in enumerate(steps):
        if RELAUNCH_AFTER_KEY not in step:
            continue
        where = "driver.steps[%d].%s" % (i, RELAUNCH_AFTER_KEY)
        value = step.get(RELAUNCH_AFTER_KEY)
        if isinstance(value, bool) or value not in RELAUNCH_VALUES:
            errors.append("%s: %r must be one of %s (or absent)"
                          % (where, value, ", ".join('"%s"' % v for v in RELAUNCH_VALUES)))
            continue
        any_relaunch = True
        if step.get("phase") == "mission":
            errors.append("%s: a mission-phase step writes nothing to the seam and cannot "
                          "end a boot" % where)
            continue
        quits = step_quits_the_game(step)
        if value == RELAUNCH_EXIT and not quits:
            errors.append("%s: \"exit\" only follows a step that quits the game (FlushAndQuit, "
                          "Rewatch op=%s); %r would leave KSP running and the relaunch would "
                          "wait out its exit window (use \"kill\" for a crash)"
                          % (where, REWATCH_ABANDON_OP, step.get("cmd")))
        if value == RELAUNCH_KILL and quits:
            errors.append("%s: \"kill\" on a step that quits the game races the game's own "
                          "exit; use \"exit\"" % where)
        if step.get("expect", "OK") != "OK":
            errors.append("%s: the step must expect OK (a refused step ends no boot, so there "
                          "is nothing to relaunch after)" % where)
        if i + 1 >= len(steps):
            errors.append("%s: the last step cannot relaunch (no step drives the next boot)"
                          % where)
            continue
        nxt = steps[i + 1]
        if nxt.get("cmd") != "LoadGame":
            errors.append("driver.steps[%d]: the step after a relaunch must be the next "
                          "boot's LoadGame, got %r" % (i + 1, nxt.get("cmd") or nxt.get("phase")))
        else:
            save_arg = (nxt.get("args", {}) or {}).get("save")
            if save_arg not in (RUN_SAVE_TOKEN, run_save_name):
                errors.append("driver.steps[%d] LoadGame save=%r: the next boot loads the "
                              "staged save ('%s'; nothing is re-staged between boots)"
                              % (i + 1, save_arg, RUN_SAVE_TOKEN))
    if any_relaunch and (driver or {}).get("autorun"):
        errors.append("driver.autorun: a two-boot lane (%s) cannot use autorun: its env hook "
                      "would fire the batch again at every boot" % RELAUNCH_AFTER_KEY)
    return errors


def relaunch_set_aside_name(log_name: str, boot_number: int) -> str:
    """The instance-root file a finished boot's log is moved to before the next launch:
    ``KSP.log`` of boot 1 -> ``KSP.boot1.log``."""
    stem, dot, ext = log_name.rpartition(".")
    if not dot:
        return "%s.boot%d" % (log_name, boot_number)
    return "%s.boot%d.%s" % (stem, boot_number, ext)


def is_relaunch_set_aside_name(name: str) -> bool:
    """True for a set-aside boot log (``KSP.boot<N>.log`` / ``Player.boot<N>.log``), which
    staging removes so a lane killed between its boots leaves nothing for the next lane."""
    for log_name in RELAUNCH_BOOT_LOGS:
        stem, _, ext = log_name.rpartition(".")
        if re.match(r"^%s\.boot[0-9]+\.%s$" % (re.escape(stem), re.escape(ext)), name or ""):
            return True
    return False


def stitch_boot_logs(boot_texts: Sequence[str]) -> str:
    """One log text from the boots' texts in boot order, a marker line in front of every
    boot after the first. A boot text that does not end in a newline gets one."""
    out: List[str] = []
    for n, text in enumerate(boot_texts, start=1):
        if n > 1:
            out.append(RELAUNCH_STITCH_MARKER % n + "\n")
        out.append(text)
        if text and not text.endswith("\n"):
            out.append("\n")
    return "".join(out)


def validate_eva_seat_step(index: int, cmd: str, step_args: Dict) -> List[str]:
    """Pre-launch shape check for one ``EvaSeatBoard`` / ``EvaSeatLeave`` step: neither verb
    reads an arg, so any key would be sent and silently ignored."""
    extra = sorted(str(k) for k in step_args)
    if extra:
        return ["driver.steps[%d].args: %s reads no args, so %s would be silently ignored"
                % (index, cmd, ", ".join(extra))]
    return []


# LaunchSiteProbe: mirrored from TestCommands/TestCommandLaunchSiteProbe.cs
# (LaunchSiteProbeSourceSyncTests). `facility` / `craft` are spelled like GoToEditor's keys
# (and `answer` avoids UiAction's scoped `press`), so the shape check is hand-written.
LAUNCHSITEPROBE_VERB = "LaunchSiteProbe"
LAUNCHSITEPROBE_FACILITY_KEY = "facility"
LAUNCHSITEPROBE_CRAFT_KEY = "craft"
LAUNCHSITEPROBE_ANSWER_KEY = "answer"
LAUNCHSITEPROBE_ANSWER_VALUES: Tuple[str, ...] = ("abort", "proceed")
LAUNCHSITEPROBE_FACILITY_VALUES: Tuple[str, ...] = ("VAB", "SPH")
LAUNCHSITEPROBE_REASONS: Tuple[str, ...] = (
    "launchsiteprobe-answer-arg-invalid",
    "launchsiteprobe-facility-arg-invalid",
    "launchsiteprobe-craft-arg-invalid",
    "launchsiteprobe-wrong-scene",
    "launchsiteprobe-arg-not-for-scene",
    "launchsiteprobe-craft-arg-missing",
    "launchsiteprobe-no-ship",
    "launchsiteprobe-launch-locked",
    "launchsiteprobe-site-clear",
    "launchsiteprobe-facility-not-found",
    "launchsiteprobe-picker-open",
    "launchsiteprobe-craft-not-found",
)
LAUNCHSITEPROBE_ERROR_REASONS: Tuple[str, ...] = (
    "launchsiteprobe-no-dialog",
    "launchsiteprobe-other-dialog",
    "launchsiteprobe-dialog-shape",
    "launchsiteprobe-not-settled",
    "launchsiteprobe-threw",
)


def validate_launch_site_probe_step(index: int, step_args: Dict) -> List[str]:
    """Pre-launch shape check for one ``LaunchSiteProbe`` step: ``answer=`` (when present) one
    of abort / proceed, ``facility=`` (when present) VAB / SPH (both matched exactly, as the
    seam does), ``craft=`` (when present) not blank, and no other key (it would be sent and silently ignored). Which keys the step's
    SCENE takes (the editor takes only ``answer``; the Space Center needs ``craft``) is the
    seam's own REJECTED gate: the spec does not know the scene a step lands in."""
    errors: List[str] = []
    known = (LAUNCHSITEPROBE_FACILITY_KEY, LAUNCHSITEPROBE_CRAFT_KEY, LAUNCHSITEPROBE_ANSWER_KEY)
    extra = sorted(str(k) for k in step_args if k not in known)
    if extra:
        errors.append("driver.steps[%d].args: LaunchSiteProbe reads only %s, so %s would be "
                      "silently ignored" % (index, "/".join(known), ", ".join(extra)))
    if LAUNCHSITEPROBE_ANSWER_KEY in step_args:
        v = str(step_args[LAUNCHSITEPROBE_ANSWER_KEY])
        if v not in LAUNCHSITEPROBE_ANSWER_VALUES:
            errors.append("driver.steps[%d].args.answer: %r is not one of %s"
                          % (index, step_args[LAUNCHSITEPROBE_ANSWER_KEY],
                             "/".join(LAUNCHSITEPROBE_ANSWER_VALUES)))
    if LAUNCHSITEPROBE_FACILITY_KEY in step_args:
        v = str(step_args[LAUNCHSITEPROBE_FACILITY_KEY])
        if v not in LAUNCHSITEPROBE_FACILITY_VALUES:
            errors.append("driver.steps[%d].args.facility: %r is not one of %s"
                          % (index, step_args[LAUNCHSITEPROBE_FACILITY_KEY],
                             "/".join(LAUNCHSITEPROBE_FACILITY_VALUES)))
    if LAUNCHSITEPROBE_CRAFT_KEY in step_args:
        if not str(step_args[LAUNCHSITEPROBE_CRAFT_KEY]).strip():
            errors.append("driver.steps[%d].args.craft: blank" % index)
    return errors


def validate_cycle_vessel_step(index: int, step_args: Dict) -> List[str]:
    """Pre-launch shape check for one ``CycleVessel`` step: ``direction=`` REQUIRED and one
    of ``next`` / ``prev`` exactly, ``forceGhost=`` (when present) ``true`` / ``false``, and
    no other key (the verb reads none, so it would be sent and silently ignored)."""
    errors: List[str] = []
    raw = step_args.get(CYCLEVESSEL_DIRECTION_KEY)
    if raw is None or str(raw).strip() == "":
        errors.append(
            "driver.steps[%d].args.%s: %s REQUIRES it; the seam answers REJECTED "
            "cyclevessel-direction-arg-missing"
            % (index, CYCLEVESSEL_DIRECTION_KEY, CYCLEVESSEL_VERB))
    elif str(raw) not in CYCLEVESSEL_DIRECTIONS:
        errors.append(
            "driver.steps[%d].args.%s: %r is not one of %s; the seam answers REJECTED "
            "cyclevessel-direction-arg-invalid"
            % (index, CYCLEVESSEL_DIRECTION_KEY, raw, "/".join(CYCLEVESSEL_DIRECTIONS)))
    if CYCLEVESSEL_FORCE_GHOST_KEY in step_args:
        force = step_args.get(CYCLEVESSEL_FORCE_GHOST_KEY)
        if isinstance(force, bool):
            force = "true" if force else "false"
        if str(force).lower() not in ("true", "false"):
            errors.append(
                "driver.steps[%d].args.%s: %r is not true / false; the seam answers REJECTED "
                "cyclevessel-forceghost-arg-invalid"
                % (index, CYCLEVESSEL_FORCE_GHOST_KEY, force))
    extra = sorted(str(k) for k in step_args
                   if k not in (CYCLEVESSEL_DIRECTION_KEY, CYCLEVESSEL_FORCE_GHOST_KEY))
    if extra:
        errors.append("driver.steps[%d].args: %s reads only %s and %s, so %s would be "
                      "silently ignored"
                      % (index, CYCLEVESSEL_VERB, CYCLEVESSEL_DIRECTION_KEY,
                         CYCLEVESSEL_FORCE_GHOST_KEY, ", ".join(extra)))
    return errors


# PlaceBeside: mirrored from TestCommands/TestCommandPlaceBeside.cs
# (PlaceBesideSourceSyncTests). Exactly one of `targetPid=` / `crew=`; `distance=` REQUIRED,
# metres in [PLACEBESIDE_MIN_DISTANCE, PLACEBESIDE_MAX_DISTANCE].
PLACEBESIDE_VERB = "PlaceBeside"
PLACEBESIDE_TARGET_PID_KEY = "targetPid"
PLACEBESIDE_CREW_KEY = "crew"
PLACEBESIDE_DISTANCE_KEY = "distance"
PLACEBESIDE_MIN_DISTANCE = 2.0
PLACEBESIDE_MAX_DISTANCE = 200.0
PLACEBESIDE_REASONS: Tuple[str, ...] = (
    "placebeside-target-arg-missing", "placebeside-target-arg-conflict",
    "placebeside-target-pid-arg-invalid", "placebeside-distance-arg-missing",
    "placebeside-distance-arg-invalid", "placebeside-no-active-vessel",
    "placebeside-target-not-found", "placebeside-target-ambiguous",
    "placebeside-target-is-active", "placebeside-target-not-in-flight",
)


def validate_place_beside_step(index: int, step_args: Dict) -> List[str]:
    """Pre-launch shape check for one ``PlaceBeside`` step: exactly one of ``targetPid=``
    (a positive uint, or a ``${label.key}`` handle) and ``crew=`` (not blank), ``distance=``
    REQUIRED and a number in range, and no other key."""
    errors: List[str] = []
    pid = step_args.get(PLACEBESIDE_TARGET_PID_KEY)
    crew = step_args.get(PLACEBESIDE_CREW_KEY)
    has_pid = pid is not None and str(pid).strip() != ""
    has_crew = crew is not None and str(crew).strip() != ""
    if not has_pid and not has_crew:
        errors.append("driver.steps[%d].args: %s needs %s or %s; the seam answers REJECTED "
                      "placebeside-target-arg-missing"
                      % (index, PLACEBESIDE_VERB, PLACEBESIDE_TARGET_PID_KEY, PLACEBESIDE_CREW_KEY))
    elif has_pid and has_crew:
        errors.append("driver.steps[%d].args: %s takes %s OR %s, not both; the seam answers "
                      "REJECTED placebeside-target-arg-conflict"
                      % (index, PLACEBESIDE_VERB, PLACEBESIDE_TARGET_PID_KEY, PLACEBESIDE_CREW_KEY))
    elif has_pid and "${" not in str(pid):
        text = str(pid)
        if not (text.isascii() and text.isdigit()) or not (0 < int(text) <= 0xFFFFFFFF):
            errors.append("driver.steps[%d].args.%s: %r is not a positive uint; the seam "
                          "answers REJECTED placebeside-target-pid-arg-invalid"
                          % (index, PLACEBESIDE_TARGET_PID_KEY, pid))
    raw = step_args.get(PLACEBESIDE_DISTANCE_KEY)
    if raw is None or str(raw).strip() == "":
        errors.append("driver.steps[%d].args.%s: %s REQUIRES it; the seam answers REJECTED "
                      "placebeside-distance-arg-missing"
                      % (index, PLACEBESIDE_DISTANCE_KEY, PLACEBESIDE_VERB))
    else:
        try:
            value = float(str(raw))
        except ValueError:
            value = float("nan")
        if not (PLACEBESIDE_MIN_DISTANCE <= value <= PLACEBESIDE_MAX_DISTANCE):
            errors.append("driver.steps[%d].args.%s: %r is not a distance in [%g, %g] m; the "
                          "seam answers REJECTED placebeside-distance-arg-invalid"
                          % (index, PLACEBESIDE_DISTANCE_KEY, raw, PLACEBESIDE_MIN_DISTANCE,
                             PLACEBESIDE_MAX_DISTANCE))
    extra = sorted(str(k) for k in step_args
                   if k not in (PLACEBESIDE_TARGET_PID_KEY, PLACEBESIDE_CREW_KEY,
                                PLACEBESIDE_DISTANCE_KEY))
    if extra:
        errors.append("driver.steps[%d].args: %s reads only %s, %s and %s, so %s would be "
                      "silently ignored"
                      % (index, PLACEBESIDE_VERB, PLACEBESIDE_TARGET_PID_KEY,
                         PLACEBESIDE_CREW_KEY, PLACEBESIDE_DISTANCE_KEY, ", ".join(extra)))
    return errors


def validate_crew_transfer_step(index: int, step_args: Dict) -> List[str]:
    """Pre-launch shape check for one ``CrewTransfer`` step: ``kerbal=`` and ``part=``
    REQUIRED and not blank (the seam answers REJECTED crewtransfer-*-arg-missing), and no
    other key (the verb reads none, so it would be sent and silently ignored)."""
    errors: List[str] = []
    for key, reason in ((CREWTRANSFER_KERBAL_KEY, "crewtransfer-kerbal-arg-missing"),
                        (CREWTRANSFER_PART_KEY, "crewtransfer-part-arg-missing")):
        raw = step_args.get(key)
        if raw is None or str(raw).strip() == "":
            errors.append(
                "driver.steps[%d].args.%s: %s REQUIRES it; the seam answers REJECTED %s"
                % (index, key, CREWTRANSFER_VERB, reason))
    extra = sorted(str(k) for k in step_args
                   if k not in (CREWTRANSFER_KERBAL_KEY, CREWTRANSFER_PART_KEY))
    if extra:
        errors.append("driver.steps[%d].args: %s reads only %s and %s, so %s would be "
                      "silently ignored"
                      % (index, CREWTRANSFER_VERB, CREWTRANSFER_KERBAL_KEY,
                         CREWTRANSFER_PART_KEY, ", ".join(extra)))
    return errors


def validate_real_spawn_recover_step(index: int, cmd: str, step_args: Dict) -> List[str]:
    """Pre-launch shape check for one ``RealSpawn`` / ``Recover`` step: the verb's one
    required arg (``rec=`` / ``pid=``) must be present and non-empty. A literal Recover
    pid must be an ASCII decimal in 1..4294967295, the range the seam's
    ``uint.TryParse(NumberStyles.None)`` accepts (``str.isdigit`` alone would pass a value
    above the uint max and a non-ASCII digit, both of which the seam rejects); a
    ``${step.field}`` handle is checked by the R10 static tier and resolved at run time."""
    errors: List[str] = []
    if cmd == REALSPAWN_VERB:
        key, reason = REALSPAWN_REC_KEY, "realspawn-rec-arg-missing"
    elif cmd == RECOVER_VERB:
        key, reason = RECOVER_PID_KEY, "recover-pid-arg-missing"
    else:
        return errors
    raw = step_args.get(key)
    if raw is None or str(raw) == "":
        errors.append(
            "driver.steps[%d].args.%s: %s REQUIRES it; the seam answers REJECTED %s"
            % (index, key, cmd, reason))
    elif cmd == RECOVER_VERB and "${" not in str(raw) and not (
            re.fullmatch(r"[0-9]+", str(raw))
            and 0 < int(str(raw)) <= RECOVER_PID_MAX):
        errors.append(
            "driver.steps[%d].args.%s: %r is not a positive decimal persistentId; the "
            "seam answers REJECTED recover-pid-arg-invalid" % (index, key, raw))
    return errors


def validate_tracking_station_recover_step(index: int, step_args: Dict) -> List[str]:
    """Pre-launch shape check for one ``TrackingStationRecover`` step: ``pid=`` is
    REQUIRED, and a literal must be an ASCII decimal in 1..4294967295 (the seam's
    ``uint.TryParse(NumberStyles.None)``, Recover's range); a ``${step.field}`` handle is
    checked by the R10 static tier and resolved at run time."""
    errors: List[str] = []
    raw = step_args.get(TSRECOVER_PID_KEY)
    if raw is None or str(raw) == "":
        errors.append(
            "driver.steps[%d].args.%s: %s REQUIRES it; the seam answers REJECTED "
            "tsrecover-pid-arg-missing" % (index, TSRECOVER_PID_KEY, TSRECOVER_VERB))
    elif "${" not in str(raw) and not (
            re.fullmatch(r"[0-9]+", str(raw))
            and 0 < int(str(raw)) <= RECOVER_PID_MAX):
        errors.append(
            "driver.steps[%d].args.%s: %r is not a positive decimal persistentId; the "
            "seam answers REJECTED tsrecover-pid-arg-invalid" % (index, TSRECOVER_PID_KEY, raw))
    return errors


def validate_ksc_marker_recover_step(index: int, step_args: Dict) -> List[str]:
    """Pre-launch shape check for one ``KscMarkerRecover`` step: ``pid=`` is REQUIRED,
    and a literal must be an ASCII decimal in 1..4294967295 (the seam's
    ``uint.TryParse(NumberStyles.None)``, Recover's range); a ``${step.field}`` handle is
    checked by the R10 static tier and resolved at run time."""
    errors: List[str] = []
    raw = step_args.get(KSCRECOVER_PID_KEY)
    if raw is None or str(raw) == "":
        errors.append(
            "driver.steps[%d].args.%s: %s REQUIRES it; the seam answers REJECTED "
            "kscrecover-pid-arg-missing" % (index, KSCRECOVER_PID_KEY, KSCRECOVER_VERB))
    elif "${" not in str(raw) and not (
            re.fullmatch(r"[0-9]+", str(raw))
            and 0 < int(str(raw)) <= RECOVER_PID_MAX):
        errors.append(
            "driver.steps[%d].args.%s: %r is not a positive decimal persistentId; the "
            "seam answers REJECTED kscrecover-pid-arg-invalid" % (index, KSCRECOVER_PID_KEY, raw))
    return errors


def validate_safe_write_crash_step(index: int, step_args: Dict) -> List[str]:
    """Pre-launch shape checks for one ``SafeWriteCrash`` step: ``phase=`` is REQUIRED
    (its spelling is the VERB_SCOPED_CLOSED_ARGS row's job) and ``recording=`` is
    required by phase=arm and read by no other phase."""
    errors: List[str] = []
    phase = step_args.get(SAFEWRITECRASH_PHASE_KEY)
    has_rec = bool(step_args.get(SAFEWRITECRASH_RECORDING_KEY))
    if phase is None:
        errors.append(
            "driver.steps[%d].args.%s: SafeWriteCrash REQUIRES it (one of %s); the seam "
            "answers REJECTED safewritecrash-phase-arg-missing"
            % (index, SAFEWRITECRASH_PHASE_KEY,
               " or ".join(repr(v) for v in SAFEWRITECRASH_PHASE_VALUES)))
    elif phase == "arm" and not has_rec:
        errors.append(
            "driver.steps[%d].args.%s: phase=arm needs it; the seam answers REJECTED "
            "safewritecrash-recording-arg-missing" % (index, SAFEWRITECRASH_RECORDING_KEY))
    elif phase != "arm" and SAFEWRITECRASH_RECORDING_KEY in step_args:
        errors.append(
            "driver.steps[%d].args.%s: only phase=arm reads it; it would be silently "
            "ignored" % (index, SAFEWRITECRASH_RECORDING_KEY))
    return errors


def validate_dump_gui_tree_step(index: int, step_args: Dict) -> List[str]:
    """Pre-launch shape checks for one ``DumpGuiTree`` step.

    ``label=`` is REQUIRED and filename-safe, the SAME rule as
    ``CaptureScreenshot``'s - which is what the C# side does too, by DELEGATING to that
    verb's predicate rather than restating it. A census pairs one dump with one PNG under
    one label, so a label one verb accepted and the other refused would leave a picture
    with no control tree beside it, and the fault would only surface as a typed REJECTED
    after a whole KSP boot.

    ``label`` is deliberately NOT a ``VERB_SCOPED_CLOSED_ARGS`` row, for the reason
    ``validate_capture_screenshot_step`` states: ``MissionMark`` already owns that arg
    name and that table asserts a single owner verb per key. The verb takes NO other arg -
    there is no ``superSize`` counterpart, because a dump has no resolution."""
    errors: List[str] = []
    raw = step_args.get(CAPTURE_LABEL_KEY)
    if raw is None:
        errors.append(
            "driver.steps[%d].args.%s: DumpGuiTree REQUIRES it - the label is the dump's "
            "filename and the verb has no default, so the seam answers REJECTED "
            "label-arg-missing" % (index, CAPTURE_LABEL_KEY))
    else:
        text = handle_shape_probe(raw)
        if text is not None and (
                not _CAPTURE_LABEL_RE.match(text) or len(text) > CAPTURE_LABEL_MAX_LENGTH):
            errors.append(
                "driver.steps[%d].args.%s: %r is not filename-safe (must start "
                "alphanumeric, then alphanumerics / . / - / _ only, must not END in a "
                "'.' or a '_' - the dump writer's sanitiser trims those, so the two "
                "census verbs would disagree about the filename - max %d chars). The "
                "label becomes a file in the harvested artifact directory, so the seam "
                "is fail-closed and answers REJECTED label-arg-invalid"
                % (index, CAPTURE_LABEL_KEY, text, CAPTURE_LABEL_MAX_LENGTH))
    return errors


# The map-geometry pair: mirrored from TestCommands/TestCommandDumpMapGeometry.cs and
# TestCommandMapCamera.cs (MapGeometrySeamVerbSourceSyncTests). Contract:
# docs/dev/design-map-geometry-dump.md.
DUMPMAPGEOMETRY_VERB = "DumpMapGeometry"
DUMPMAPGEOMETRY_SUFFIX = ".map.json"
DUMPMAPGEOMETRY_REASONS: Tuple[str, ...] = (
    "label-arg-missing", "label-arg-invalid", "map-view-closed", "not-in-map-scene",
)
DUMPMAPGEOMETRY_ERROR_REASONS: Tuple[str, ...] = (
    "map-geometry-capture-failed", "map-geometry-timeout",
)
MAPCAMERA_VERB = "MapCamera"
MAPCAMERA_FOCUS_KEY = "focus"
MAPCAMERA_PITCH_KEY = "pitch"
MAPCAMERA_HEADING_KEY = "heading"
MAPCAMERA_DISTANCE_KEY = "distance"
MAPCAMERA_HOLD_KEY = "hold"
MAPCAMERA_KEYS: Tuple[str, ...] = (
    MAPCAMERA_FOCUS_KEY, MAPCAMERA_PITCH_KEY, MAPCAMERA_HEADING_KEY, MAPCAMERA_DISTANCE_KEY,
    MAPCAMERA_HOLD_KEY,
)
MAPCAMERA_PITCH_RANGE: Tuple[float, float] = (-90.0, 90.0)
MAPCAMERA_HEADING_RANGE: Tuple[float, float] = (-360.0, 360.0)
MAPCAMERA_MAX_DISTANCE_METRES = 1e13
# Real seconds held after the camera settles, so stock's orbit-line fade (about 4 s at
# 1x) ends before a following CaptureScreenshot.
MAPCAMERA_HOLD_RANGE: Tuple[float, float] = (0.0, 10.0)
MAPCAMERA_REASONS: Tuple[str, ...] = (
    "mapcamera-focus-arg-missing", "mapcamera-unknown-body",
    "mapcamera-pitch-invalid", "mapcamera-pitch-out-of-range",
    "mapcamera-heading-invalid", "mapcamera-heading-out-of-range",
    "mapcamera-distance-invalid", "mapcamera-distance-out-of-range",
    "mapcamera-hold-invalid", "mapcamera-hold-out-of-range",
    "map-view-closed", "not-in-map-scene",
)
MAPCAMERA_ERROR_REASONS: Tuple[str, ...] = (
    "mapcamera-no-camera", "mapcamera-focus-not-targetable", "mapcamera-focus-not-applied",
    "mapcamera-scene-lost", "mapcamera-not-settled",
)


def validate_dump_map_geometry_step(index: int, step_args: Dict) -> List[str]:
    """Pre-launch shape checks for one ``DumpMapGeometry`` step.

    ``label=`` is REQUIRED and filename-safe, ``DumpGuiTree``'s rule verbatim (the C# side
    delegates to ``CaptureScreenshot``'s predicate): a map picture and its geometry pair
    under one label. The verb reads no other arg, so any other key would be sent and
    silently ignored."""
    errors = [e.replace("DumpGuiTree", DUMPMAPGEOMETRY_VERB)
              for e in validate_dump_gui_tree_step(index, step_args)]
    extra = sorted(str(k) for k in step_args if k != CAPTURE_LABEL_KEY)
    if extra:
        errors.append("driver.steps[%d].args: %s reads only %s, so %s would be silently "
                      "ignored" % (index, DUMPMAPGEOMETRY_VERB, CAPTURE_LABEL_KEY,
                                   ", ".join(extra)))
    return errors


# MemoryProbe: mirrored from TestCommands/TestCommandMemoryProbe.cs (MemoryProbeSourceSyncTests).
# The line it logs and the metric keys it carries live in soakcheck.py, the module that
# reads them.
MEMORYPROBE_VERB = "MemoryProbe"
MEMORYPROBE_COLLECT_KEY = "collect"
MEMORYPROBE_COLLECT_VALUES: Tuple[str, ...] = ("true", "false")
MEMORYPROBE_REASONS: Tuple[str, ...] = (
    "label-arg-missing", "label-arg-invalid", "memoryprobe-collect-invalid",
)
MEMORYPROBE_ERROR_REASONS: Tuple[str, ...] = (
    "memoryprobe-timeout", "memoryprobe-measure-failed",
)


def validate_memory_probe_step(index: int, step_args: Dict) -> List[str]:
    """Pre-launch shape checks for one ``MemoryProbe`` step.

    ``label=`` is REQUIRED, ``DumpGuiTree``'s rule (the C# side delegates to
    ``CaptureScreenshot``'s predicate): the label is one token of the ``memprobe`` line a
    soak reads. ``collect=`` is optional and exactly ``true`` / ``false`` (the seam's parse
    is case-sensitive, and a TOML bool would be sent as ``True``). No other key."""
    errors = [e.replace("DumpGuiTree", MEMORYPROBE_VERB)
              for e in validate_dump_gui_tree_step(index, step_args)]
    if MEMORYPROBE_COLLECT_KEY in step_args \
            and step_args.get(MEMORYPROBE_COLLECT_KEY) not in MEMORYPROBE_COLLECT_VALUES:
        errors.append("driver.steps[%d].args.%s: %r must be the STRING 'true' or 'false'; "
                      "the seam answers REJECTED memoryprobe-collect-invalid"
                      % (index, MEMORYPROBE_COLLECT_KEY, step_args.get(MEMORYPROBE_COLLECT_KEY)))
    extra = sorted(str(k) for k in step_args
                   if k not in (CAPTURE_LABEL_KEY, MEMORYPROBE_COLLECT_KEY))
    if extra:
        errors.append("driver.steps[%d].args: %s reads only %s and %s, so %s would be "
                      "silently ignored" % (index, MEMORYPROBE_VERB, CAPTURE_LABEL_KEY,
                                            MEMORYPROBE_COLLECT_KEY, ", ".join(extra)))
    return errors


def validate_map_camera_step(index: int, step_args: Dict) -> List[str]:
    """Pre-launch shape checks for one ``MapCamera`` step, the C# parse order.

    ``focus=`` is REQUIRED and non-blank (whether it names a body of this game is a live
    question the seam answers ``mapcamera-unknown-body``). ``pitch=`` / ``heading=`` /
    ``distance=`` / ``hold=`` are optional; when present each must be a finite invariant
    number in its range: pitch [-90, 90] degrees (90 = straight down), heading [-360, 360]
    degrees, distance (0, 1e13] metres, hold [0, 10] real seconds after the settle. A
    value carrying a ``${step.field}`` handle is resolved at run time, so its shape is not
    judged here. No other key is read."""
    errors: List[str] = []
    v = MAPCAMERA_VERB
    focus = step_args.get(MAPCAMERA_FOCUS_KEY)
    if focus is None or str(focus).strip() == "":
        errors.append("driver.steps[%d].args.%s: %s REQUIRES it (a body name); the seam "
                      "answers REJECTED mapcamera-focus-arg-missing"
                      % (index, MAPCAMERA_FOCUS_KEY, v))
    rows = (
        (MAPCAMERA_PITCH_KEY, MAPCAMERA_PITCH_RANGE[0], MAPCAMERA_PITCH_RANGE[1], False,
         "degrees", "mapcamera-pitch"),
        (MAPCAMERA_HEADING_KEY, MAPCAMERA_HEADING_RANGE[0], MAPCAMERA_HEADING_RANGE[1], False,
         "degrees", "mapcamera-heading"),
        (MAPCAMERA_DISTANCE_KEY, 0.0, MAPCAMERA_MAX_DISTANCE_METRES, True,
         "metres", "mapcamera-distance"),
        (MAPCAMERA_HOLD_KEY, MAPCAMERA_HOLD_RANGE[0], MAPCAMERA_HOLD_RANGE[1], False,
         "seconds", "mapcamera-hold"),
    )
    for key, lo, hi, lo_exclusive, unit, prefix in rows:
        if key not in step_args:
            continue
        raw = step_args.get(key)
        if raw is not None and value_is_handle_templated(raw):
            continue
        # A TOML bool would reach the wire as True / False, which the C# parse refuses.
        value = None if isinstance(raw, bool) or raw is None else _finite_float_or_none(
            str(raw).strip())
        if value is None:
            errors.append("driver.steps[%d].args.%s: %r is not a finite invariant number; "
                          "the seam answers REJECTED %s-invalid" % (index, key, raw, prefix))
            continue
        below = value <= lo if lo_exclusive else value < lo
        if below or value > hi:
            errors.append("driver.steps[%d].args.%s: %r is outside %s%g, %g] %s; the seam "
                          "answers REJECTED %s-out-of-range"
                          % (index, key, raw, "(" if lo_exclusive else "[", lo, hi, unit,
                             prefix))
    extra = sorted(str(k) for k in step_args if k not in MAPCAMERA_KEYS)
    if extra:
        errors.append("driver.steps[%d].args: %s reads only %s, so %s would be silently "
                      "ignored" % (index, v, ", ".join(MAPCAMERA_KEYS), ", ".join(extra)))
    return errors


# PartParitySweep: mirrored from TestCommands/TestCommandPartParitySweep.cs and
# TestCommandPartParitySweepCompletion.cs (PartParitySweepSourceSyncTests, comment-stripped).
# Contract: docs/dev/design-part-ghost-parity.md section 7. `op` is UiAction's
# VERB_SCOPED_CLOSED_ARGS row, so validate_spec skips the table's owner check for this
# verb's own keys and validate_part_parity_sweep_step checks every value here, in the C#
# parse order. Every present arg that does not parse is a typed REJECTED (never clamped):
# a widened sweep would overrun its step budget, a narrowed one would read as complete.
PARTPARITY_VERB = "PartParitySweep"
PARTPARITY_ARG_KEYS: Tuple[str, ...] = (
    "label", "op", "filter", "source", "skins", "states", "contexts", "fx", "motion", "frames",
    "views", "tile", "shard", "limit", "controls", "maxSeconds",
)
PARTPARITY_OP_VALUES: Tuple[str, ...] = ("reset", "run")
PARTPARITY_SKINS_VALUES: Tuple[str, ...] = ("default", "all")
PARTPARITY_CONTROLS_VALUES: Tuple[str, ...] = ("true", "false")
PARTPARITY_VIEWS_TOKENS: Tuple[str, ...] = ("required", "all")
# states= / contexts= (design-part-ghost-parity.md D.2; TryParseStates / TryParseContexts
# over PartParityStateRules.KnownStates / KnownContexts): `none` (the default, a stowed
# run), `all` (states only) or a csv of known names; `air` stands alone in contexts=.
PARTPARITY_NONE_TOKEN = "none"
PARTPARITY_STATES_ALL_TOKEN = "all"
PARTPARITY_STATE_VALUES: Tuple[str, ...] = (
    "stowed", "deployed", "open", "lit", "semi", "full", "jettisoned", "separated",
)
PARTPARITY_CONTEXT_VALUES: Tuple[str, ...] = ("alone", "stacked", "air", "fgv")
PARTPARITY_AIR_CONTEXT = "air"
# fx= (design-part-ghost-parity.md Appendix E.5; TryParseFx over PartParityFxRules): `none` (the
# default), `all` (ArgWords) or a csv of FX words (ArgKnownWords), with no states= and at most contexts=air
# beside it (FxCombinationValid). An fx= run with contexts=air holds its jets in the air and
# meets the pad host rule (host-not-at-pad) like every air run.
PARTPARITY_FX_VALUES: Tuple[str, ...] = ("plume", "rcs", "heat", "plate")
PARTPARITY_FX_KNOWN_VALUES: Tuple[str, ...] = PARTPARITY_FX_VALUES + ("plume-main",)
PARTPARITY_FX_ALL_TOKEN = "all"
# P9 (design-part-ghost-parity.md Appendix G; PartParityFxRules.BurstArgWords / DustArgWords):
# the fx= csv also names burst words (with exactly contexts=air) or the dust word (with
# exactly contexts=ground, a context only a dust run names), one kind per run; fx=all stays
# the P8 words. The live burst and dust driver is built (design G.7 piece X4,
# TestCommandPartParitySweep.BurstDustRunsBuilt); a build without it would REJECT a
# well-formed one burst-dust-runs-not-built.
PARTPARITY_FX_BURST_VALUES: Tuple[str, ...] = ("explode", "vessel-explode", "burst-custom", "decouple")
PARTPARITY_FX_DUST_VALUES: Tuple[str, ...] = ("dust",)
PARTPARITY_GROUND_CONTEXT = "ground"
PARTPARITY_BURST_DUST_RUNS_BUILT = True
PARTPARITY_BURST_DUST_RUNS_NOT_BUILT_REASON = "burst-dust-runs-not-built"

# motion= (Appendix H.1; TryParseMotion over PartParityMotionRules): `none` (the default),
# `all` (ArgWords, never `light`) or a csv of motion words (ArgKnownWords), with no states=, no
# fx= and at most contexts=air beside it (MotionCombinationValid). frames= (4..16, default 8)
# only on a motion run.
PARTPARITY_MOTION_VALUES: Tuple[str, ...] = (
    "deployable", "gear", "ladder", "animation-group", "cargo-bay", "animate-generic",
    "airbrake", "parachute", "robotics", "control-surface",
)
PARTPARITY_MOTION_KNOWN_VALUES: Tuple[str, ...] = PARTPARITY_MOTION_VALUES + ("light",)
PARTPARITY_MOTION_ALL_TOKEN = "all"
PARTPARITY_FRAMES_RANGE: Tuple[int, int] = (4, 16)
PARTPARITY_VIEW_VALUES: Tuple[str, ...] = (
    "side-a", "side-b", "top", "bottom", "side-c", "side-d", "hero",
)
PARTPARITY_TILE_RANGE: Tuple[int, int] = (256, 1024)
PARTPARITY_MAX_SECONDS_RANGE: Tuple[int, int] = (60, 480)
PARTPARITY_LIMIT_RANGE: Tuple[int, int] = (1, 100000)
PARTPARITY_MAX_SHARDS = 64
PARTPARITY_MAX_FILTER_LENGTH = 128
# The C# default when maxSeconds= is absent (DefaultMaxSeconds).
PARTPARITY_DEFAULT_MAX_SECONDS = 480
PARTPARITY_REASONS: Tuple[str, ...] = (
    "label-arg-missing", "label-arg-invalid", "op-arg-invalid",
    "filter-arg-invalid", "source-arg-invalid", "skins-arg-invalid",
    "states-arg-invalid", "contexts-arg-invalid", "fx-arg-invalid",
    "motion-arg-invalid", "frames-arg-invalid", "views-arg-invalid", "tile-arg-invalid", "shard-arg-invalid",
    "limit-arg-invalid", "controls-arg-invalid", "maxseconds-arg-invalid",
    "burst-dust-runs-not-built", "no-active-vessel", "host-not-orbiting", "host-not-at-pad",
)
# Post-act terminals (ERROR): the step ran and failed or hung. NOT mapped to a refusal
# subkind (nothing was refused; the runner may already have spawned vessels).
PARTPARITY_ERROR_REASONS: Tuple[str, ...] = ("partparity-step-failed", "partparity-timeout")
# The literal the capture engine's per-step summary Info line carries (design 11
# "Logging"); a lane's logContract anchors on it.
PARTPARITY_STEP_LINE_LITERAL = "PartParity step"

# The partParity verifier row's verdict classes (partparity.py owns the evaluation;
# literals here because classify_verdict reads them, pinned equal by
# PartParityVerdictWiringTests). All three INVALID subkinds are terminal (absent from
# RETRYABLE_INVALID_SUBKINDS: a retry's `op=reset` would discard the sweep) and NOT
# flake-exempt (a misbehaving instrument is this lane's own instability).
#   parity-controls    a control case did not reach its required outcome (design 4.5)
#   parity-instrument  the Python recompute of the shape measures disagrees with C#
#   parity-incomplete  the sweep did not reach done, or a planned case has neither a
#                      complete sidecar nor a recorded setup fault
#   parity-host-damaged  the C# host-integrity guard stopped the sweep: the host vessel
#                      lost parts, left its orbit or vanished, so the unrun cases are the
#                      instrument's fault (partparity ranks it ahead of the other four)
#   parity-state-press a state run (design-part-ghost-parity.md D.6) where more than half
#                      of one family's state cases ended action-failed or state-timeout:
#                      that family's press / wait / poll path is broken, so its `error`
#                      cases say nothing about its ghosts
# When one run trips several, partparity.combine names one, in the order host-damaged >
# controls > state-press > instrument > incomplete (the D.6 order: the press gate after
# the controls, before the recompute); classify_verdict takes that subkind as given.
PARTPARITY_INVALID_SUBKINDS: Tuple[str, ...] = (
    "parity-controls", "parity-instrument", "parity-incomplete", "parity-host-damaged",
    "parity-state-press",
)
# partparity.combine's ranking of the subkinds above, first wins.
PARTPARITY_INVALID_SUBKIND_ORDER: Tuple[str, ...] = (
    "parity-host-damaged", "parity-controls", "parity-state-press", "parity-instrument",
    "parity-incomplete",
)
PARTPARITY_PARSEK_FAIL_SUBKIND = "part-parity"

# ---------------------------------------------------------------------------
# The part parity harvest leg (design-part-ghost-parity.md section 5.1). After the
# lane's KSP exits, while the instance lock is still held, run.py MOVES each sweep
# directory the spec's PartParitySweep steps name,
#   <instance>/parsek-partparity/<label>/  ->  results/<runId>_partparity/<label>/
# instead of copying up to a GB into the pipelined verifier's private copy; the
# partParity row reads it in place. A same-volume rename; across volumes a copy
# then a delete. Its own retention pass (the `_shots` pass only prunes names ending
# `_shots`), and only manifest.json and the sidecars go to the results archive, under
# `<runId>/partparity/<label>/` (the archive already owns `<runId>/manifest.json`).
# ---------------------------------------------------------------------------

PARTPARITY_RESULTS_DIR_SUFFIX = "_partparity"
PARTPARITY_INSTANCE_ROOT = "parsek-partparity"
PARTPARITY_ARCHIVE_SUBDIR = "partparity"
PARTPARITY_ARCHIVE_MANIFEST = "manifest.json"
PARTPARITY_ARCHIVE_SIDECAR_SUFFIX = ".part.json"
# A full stock sweep is ~0.7 MB per case (atlas + thumbnail), so 500-1500 MB per
# install; keep the newest few whole.
PARTPARITY_KEEP_DIRS = 6
PARTPARITY_MAX_TOTAL_BYTES = 8 * 1024 * 1024 * 1024
# errno / winerror values of a rename across volumes, the one failure the harvest
# answers with copy + delete (EXDEV on POSIX; ERROR_NOT_SAME_DEVICE on Windows).
PARTPARITY_CROSS_DEVICE_ERRNOS: Tuple[int, ...] = (18,)
PARTPARITY_CROSS_DEVICE_WINERRORS: Tuple[int, ...] = (17,)


def partparity_results_dir_name(run_id: str) -> str:
    """``<runId>_partparity``: the run's harvested sweep directories live below it."""
    return "%s%s" % (run_id, PARTPARITY_RESULTS_DIR_SUFFIX)


@dataclass(frozen=True)
class PartParityHarvestEntry:
    label: str
    # "move" (the source exists) or "absent" (the sweep never wrote the label dir)
    action: str


def plan_part_parity_harvest(labels: Sequence[str],
                             present_labels: Iterable[str]) -> Tuple[PartParityHarvestEntry, ...]:
    """One entry per spec label, in spec order: ``move`` when the instance holds
    ``parsek-partparity/<label>/``, else ``absent`` (recorded; the verifier's
    completeness check turns it into INVALID(parity-incomplete))."""
    present = set(present_labels or ())
    return tuple(PartParityHarvestEntry(l, "move" if l in present else "absent")
                 for l in labels)


def partparity_move_needs_copy(errno_value: Optional[int],
                               winerror: Optional[int] = None) -> bool:
    """True when a rename failed only because source and destination are on different
    volumes, the one case the harvest falls back to copy + delete. Any other rename
    error is the harvest failing (recorded, never a silent copy of a locked tree)."""
    return (errno_value in PARTPARITY_CROSS_DEVICE_ERRNOS
            or winerror in PARTPARITY_CROSS_DEVICE_WINERRORS)


def select_partparity_dirs_to_prune(entries: Sequence[Tuple[str, float, int]],
                                    protect_name: Optional[str] = None,
                                    keep_dirs: Optional[int] = None,
                                    max_total_bytes: Optional[int] = None) -> List[str]:
    """Which ``*_partparity`` dirs the retention pass removes: the ``_shots`` rule
    (``select_shots_dirs_to_prune``: newest first, stop-on-trip, the current run's dir
    always kept) over its own budgets. Entries whose name does not end in the suffix
    are ignored, so a caller cannot hand it a sibling dir to delete."""
    own = [e for e in entries if e[0].endswith(PARTPARITY_RESULTS_DIR_SUFFIX)]
    return select_shots_dirs_to_prune(
        own, protect_name=protect_name,
        keep_dirs=PARTPARITY_KEEP_DIRS if keep_dirs is None else keep_dirs,
        max_total_bytes=(PARTPARITY_MAX_TOTAL_BYTES if max_total_bytes is None
                         else max_total_bytes))


def select_partparity_archive_files(label_dirs: Dict[str, Iterable[str]]
                                    ) -> List[Tuple[str, str]]:
    """``(label, file name)`` rows of a harvested ``<runId>_partparity`` dir that go to
    the results archive: each label's ``manifest.json`` and every ``*.part.json``,
    sorted; atlases, thumbnails and every other file stay out (a sweep is hundreds of
    MB of PNGs). Names with a path separator are refused."""
    rows: List[Tuple[str, str]] = []
    for label in sorted(label_dirs):
        if not _is_plain_name(label):
            continue
        for name in sorted(label_dirs[label] or ()):
            if not _is_plain_name(name):
                continue
            if (name == PARTPARITY_ARCHIVE_MANIFEST
                    or name.endswith(PARTPARITY_ARCHIVE_SIDECAR_SUFFIX)):
                rows.append((label, name))
    return rows
_PARTPARITY_DECIMAL_RE = re.compile(r"[0-9]+")
_PARTPARITY_ID_CHARS_RE = re.compile(r"[A-Za-z0-9._-]+")
_PARTPARITY_FILTER_RE = re.compile(r"[A-Za-z0-9._*?-]+")


def _partparity_int_in_range(text: str, lo: int, hi: int) -> bool:
    """TestCommandPartParitySweep.TryParseIntInRange: ASCII digits only (no sign, no
    whitespace), within [lo, hi]."""
    return bool(_PARTPARITY_DECIMAL_RE.fullmatch(text)) and lo <= int(text) <= hi


def _partparity_shard_ok(text: str) -> bool:
    """TryParseShard: ``k/n``, exactly one slash not at the start, 1 <= n <= 64, 1 <= k <= n."""
    slash = text.find("/")
    if slash <= 0 or slash != text.rfind("/"):
        return False
    n_text, k_text = text[slash + 1:], text[:slash]
    if not _partparity_int_in_range(n_text, 1, PARTPARITY_MAX_SHARDS):
        return False
    return _partparity_int_in_range(k_text, 1, int(n_text))


def _partparity_source_ok(text: str) -> bool:
    """TryParseSourceCsv: a non-empty csv, every item non-empty and ``[A-Za-z0-9._-]``."""
    if not text:
        return False
    return all(item and _PARTPARITY_ID_CHARS_RE.fullmatch(item) for item in text.split(","))


def _partparity_states_ok(text: str) -> bool:
    """TryParseStates: ``none``, ``all``, or a csv of known state words."""
    if text in (PARTPARITY_NONE_TOKEN, PARTPARITY_STATES_ALL_TOKEN):
        return True
    if not text:
        return False
    return all(item in PARTPARITY_STATE_VALUES for item in text.split(","))


def _partparity_contexts_ok(text: str) -> bool:
    """TryParseContexts: ``none`` or a csv of known contexts (KnownRunContexts: P6's and the
    dust run's ``ground``); ``air`` and ``ground`` only alone."""
    if text == PARTPARITY_NONE_TOKEN:
        return True
    if not text:
        return False
    items = text.split(",")
    if not all(item in PARTPARITY_CONTEXT_VALUES + (PARTPARITY_GROUND_CONTEXT,) for item in items):
        return False
    for alone in (PARTPARITY_AIR_CONTEXT, PARTPARITY_GROUND_CONTEXT):
        if alone in items and set(items) != {alone}:
            return False
    return True


def _partparity_fx_ok(text: str) -> bool:
    """TryParseFx: ``none``, ``all``, or a csv of FX words (KnownArgWords: P8's and P9's)."""
    if text in (PARTPARITY_NONE_TOKEN, PARTPARITY_FX_ALL_TOKEN):
        return True
    if not text:
        return False
    known = PARTPARITY_FX_KNOWN_VALUES + PARTPARITY_FX_BURST_VALUES + PARTPARITY_FX_DUST_VALUES
    return all(item in known for item in text.split(","))


def _partparity_fx_kind(fx_text: str) -> Optional[str]:
    """The kind of a well-formed fx= value's words: ``p8``, ``burst``, ``dust``, or None for a
    mix (FxCombinationValid refuses one)."""
    words = (list(PARTPARITY_FX_VALUES) if fx_text == PARTPARITY_FX_ALL_TOKEN
             else fx_text.split(","))
    kinds = {"burst" if w in PARTPARITY_FX_BURST_VALUES
             else "dust" if w in PARTPARITY_FX_DUST_VALUES else "p8" for w in words}
    return kinds.pop() if len(kinds) == 1 else None


def _partparity_fx_combination_ok(step_args: Dict, fx_text: Optional[str] = None) -> bool:
    """FxCombinationValid: an fx= run names no states= and words of ONE kind; P8 words with
    at most contexts=air, burst words with exactly contexts=air, the dust word with exactly
    contexts=ground (``none`` reads as absent, as the C# parse leaves it null; contexts= is
    canonicalised, so ``air,air`` is ``air``)."""
    states = str(step_args.get("states", PARTPARITY_NONE_TOKEN))
    contexts = str(step_args.get("contexts", PARTPARITY_NONE_TOKEN))
    if states != PARTPARITY_NONE_TOKEN:
        return False
    kind = _partparity_fx_kind(fx_text) if fx_text is not None else "p8"
    named = set() if contexts == PARTPARITY_NONE_TOKEN else set(contexts.split(","))
    if kind == "burst":
        return named == {PARTPARITY_AIR_CONTEXT}
    if kind == "dust":
        return named == {PARTPARITY_GROUND_CONTEXT}
    return kind == "p8" and (not named or named == {PARTPARITY_AIR_CONTEXT})


def _partparity_motion_ok(text: str) -> bool:
    """TryParseMotion: ``none``, ``all``, or a csv of motion words."""
    if text in (PARTPARITY_NONE_TOKEN, PARTPARITY_MOTION_ALL_TOKEN):
        return True
    if not text:
        return False
    return all(item in PARTPARITY_MOTION_KNOWN_VALUES for item in text.split(","))


def _partparity_motion_combination_ok(step_args: Dict) -> bool:
    """MotionCombinationValid: a motion= run names no states=, no fx= and at most
    contexts=air (``none`` reads as absent)."""
    return (str(step_args.get("fx", PARTPARITY_NONE_TOKEN)) == PARTPARITY_NONE_TOKEN
            and _partparity_fx_combination_ok(step_args))


def _partparity_views_ok(text: str) -> bool:
    """TryParseViews: ``required``, ``all``, or a csv of known view names."""
    if text in PARTPARITY_VIEWS_TOKENS:
        return True
    if not text:
        return False
    return all(item in PARTPARITY_VIEW_VALUES for item in text.split(","))


def _partparity_filter_ok(text: str) -> bool:
    """IsValidFilter: 1..128 chars of ``[A-Za-z0-9._-]`` plus the wildcards ``*`` / ``?``."""
    return (0 < len(text) <= PARTPARITY_MAX_FILTER_LENGTH
            and bool(_PARTPARITY_FILTER_RE.fullmatch(text)))


def validate_part_parity_sweep_step(index: int, step_args: Dict,
                                    budget: Optional[Any] = None) -> List[str]:
    """Pre-launch shape checks for one ``PartParitySweep`` step, the C# parse order.

    ``label=`` is REQUIRED and filename-safe (CaptureScreenshot's rule, which the C#
    delegates to); every other arg is optional and, when present, must parse exactly as
    ``TestCommandPartParitySweep.TryParseArgs`` parses it: ``op`` reset|run, ``filter`` a
    1..128-char glob of ``[A-Za-z0-9._-*?]``, ``source`` a csv of ``[A-Za-z0-9._-]`` names,
    ``skins`` default|all, ``states`` none|all|a csv of state words, ``contexts`` none|a csv
    of contexts (``air`` alone), ``fx`` none|all|a csv of FX words (no ``states`` and at most
    ``contexts=air`` beside it; a burst csv with exactly ``contexts=air`` and ``fx=dust`` with
    exactly ``contexts=ground``, the one context only a dust run names; a well-formed burst or
    dust run is refused ``burst-dust-runs-not-built`` until the live driver lands), ``motion``
    none|all|a csv of motion words (no ``states``, no ``fx`` and at most ``contexts=air``
    beside it), ``frames`` 4..16 (a motion run only), ``views`` required|all|a csv of view
    names, ``tile`` 256..1024,
    ``shard`` k/n (n <= 64), ``limit`` 1..100000, ``controls`` true|false, ``maxSeconds``
    60..480. No other key is read. When an ``op=run`` step (the default op) declares a
    ``budget`` it must cover the step's time box (``maxSeconds``, 480 when absent; an
    ``op=reset`` step only clears the label directory); the 540 s cap is validate_spec's
    DEFERRED_SEAM_VERBS rule. A value carrying a ``${step.field}`` handle in an open arg
    is resolved at run time, so its shape is not judged here; the closed args (op, skins,
    controls) stay fail-closed."""
    errors: List[str] = []
    v = PARTPARITY_VERB

    raw = step_args.get(CAPTURE_LABEL_KEY)
    if raw is None:
        errors.append(
            "driver.steps[%d].args.%s: %s REQUIRES it - the label names the sweep "
            "directory and the verb has no default, so the seam answers REJECTED "
            "label-arg-missing" % (index, CAPTURE_LABEL_KEY, v))
    else:
        text = handle_shape_probe(raw)
        if text is not None and (not _CAPTURE_LABEL_RE.fullmatch(text)
                                 or len(text) > CAPTURE_LABEL_MAX_LENGTH):
            errors.append(
                "driver.steps[%d].args.%s: %r is not filename-safe (CaptureScreenshot's "
                "label rule, max %d chars); the seam answers REJECTED label-arg-invalid"
                % (index, CAPTURE_LABEL_KEY, text, CAPTURE_LABEL_MAX_LENGTH))

    def closed(key, values, reason):
        if key in step_args and str(step_args.get(key)) not in values:
            errors.append(
                "driver.steps[%d].args.%s: %r must be one of %s (case-sensitive string); "
                "the seam answers REJECTED %s"
                % (index, key, step_args.get(key), " or ".join(repr(x) for x in values),
                   reason))

    def shaped(key, ok, what, reason):
        if key not in step_args:
            return
        text = handle_shape_probe(step_args.get(key))
        if text is not None and not ok(text):
            errors.append("driver.steps[%d].args.%s: %r must be %s; the seam answers "
                          "REJECTED %s" % (index, key, text, what, reason))

    closed("op", PARTPARITY_OP_VALUES, "op-arg-invalid")
    shaped("filter", _partparity_filter_ok,
           "a 1..%d-char glob of [A-Za-z0-9._-] plus * and ?" % PARTPARITY_MAX_FILTER_LENGTH,
           "filter-arg-invalid")
    shaped("source", _partparity_source_ok,
           "a csv of [A-Za-z0-9._-] source names with no empty item", "source-arg-invalid")
    closed("skins", PARTPARITY_SKINS_VALUES, "skins-arg-invalid")
    shaped("states", _partparity_states_ok,
           "'none', 'all' or a csv of %s" % ", ".join(PARTPARITY_STATE_VALUES),
           "states-arg-invalid")
    shaped("contexts", _partparity_contexts_ok,
           "'none' or a csv of %s ('air' and 'ground' alone)"
           % ", ".join(PARTPARITY_CONTEXT_VALUES + (PARTPARITY_GROUND_CONTEXT,)),
           "contexts-arg-invalid")
    shaped("fx", _partparity_fx_ok,
           "'none', 'all' or a csv of %s" % ", ".join(
               PARTPARITY_FX_KNOWN_VALUES + PARTPARITY_FX_BURST_VALUES + PARTPARITY_FX_DUST_VALUES),
           "fx-arg-invalid")
    fx_text = handle_shape_probe(step_args.get("fx")) if "fx" in step_args else None
    fx_run = (fx_text is not None and fx_text != PARTPARITY_NONE_TOKEN
              and _partparity_fx_ok(fx_text))
    if fx_run and not _partparity_fx_combination_ok(step_args, fx_text):
        errors.append("driver.steps[%d].args.fx: an FX run plans FX cases only, so it names no "
                      "states= and words of one kind: P8 words with at most contexts=air, burst "
                      "words with exactly contexts=air, dust with exactly contexts=ground; the "
                      "seam answers REJECTED fx-arg-invalid" % index)
    contexts_text = (handle_shape_probe(step_args.get("contexts"))
                     if "contexts" in step_args else None)
    if (contexts_text is not None and _partparity_contexts_ok(contexts_text)
            and PARTPARITY_GROUND_CONTEXT in contexts_text.split(",")
            and ("fx" not in step_args or fx_text == PARTPARITY_NONE_TOKEN)):
        errors.append("driver.steps[%d].args.contexts: the ground context is the dust run's "
                      "(fx=dust) alone; the seam answers REJECTED contexts-arg-invalid" % index)
    burst_dust_run = (fx_run and _partparity_fx_kind(fx_text) in ("burst", "dust")
                      and _partparity_fx_combination_ok(step_args, fx_text))
    shaped("motion", _partparity_motion_ok,
           "'none', 'all' or a csv of %s" % ", ".join(PARTPARITY_MOTION_KNOWN_VALUES),
           "motion-arg-invalid")
    motion_text = handle_shape_probe(step_args.get("motion")) if "motion" in step_args else None
    motion_run = (motion_text is not None and motion_text != PARTPARITY_NONE_TOKEN
                  and _partparity_motion_ok(motion_text))
    if motion_run and not _partparity_motion_combination_ok(step_args):
        errors.append("driver.steps[%d].args.motion: a motion run plans motion cases only, so it "
                      "names no states=, no fx= and at most contexts=air; the seam answers REJECTED "
                      "motion-arg-invalid" % index)
    if "frames" in step_args:
        frames_text = handle_shape_probe(step_args.get("frames"))
        if frames_text is not None and (
                not _partparity_int_in_range(frames_text, *PARTPARITY_FRAMES_RANGE)
                or (motion_text is not None and not motion_run)
                or "motion" not in step_args):
            errors.append("driver.steps[%d].args.frames: %r must be an integer %d..%d on a "
                          "motion= run; the seam answers REJECTED frames-arg-invalid"
                          % ((index, frames_text) + PARTPARITY_FRAMES_RANGE))
    shaped("views", _partparity_views_ok,
           "'required', 'all' or a csv of %s" % ", ".join(PARTPARITY_VIEW_VALUES),
           "views-arg-invalid")
    shaped("tile", lambda t: _partparity_int_in_range(t, *PARTPARITY_TILE_RANGE),
           "an integer %d..%d" % PARTPARITY_TILE_RANGE, "tile-arg-invalid")
    shaped("shard", _partparity_shard_ok,
           "k/n with 1 <= k <= n <= %d" % PARTPARITY_MAX_SHARDS, "shard-arg-invalid")
    shaped("limit", lambda t: _partparity_int_in_range(t, *PARTPARITY_LIMIT_RANGE),
           "an integer %d..%d" % PARTPARITY_LIMIT_RANGE, "limit-arg-invalid")
    closed("controls", PARTPARITY_CONTROLS_VALUES, "controls-arg-invalid")
    shaped("maxSeconds", lambda t: _partparity_int_in_range(t, *PARTPARITY_MAX_SECONDS_RANGE),
           "an integer %d..%d" % PARTPARITY_MAX_SECONDS_RANGE, "maxseconds-arg-invalid")

    if burst_dust_run and not PARTPARITY_BURST_DUST_RUNS_BUILT and not errors:
        errors.append("driver.steps[%d].args.fx: a burst or dust run is not built yet (design-"
                      "part-ghost-parity.md G.7 piece X4); the seam answers REJECTED %s"
                      % (index, PARTPARITY_BURST_DUST_RUNS_NOT_BUILT_REASON))

    if (isinstance(budget, (int, float)) and not isinstance(budget, bool)
            and str(step_args.get("op", "run")) == "run"):
        box_text = handle_shape_probe(step_args.get("maxSeconds", PARTPARITY_DEFAULT_MAX_SECONDS))
        if box_text is not None and _PARTPARITY_DECIMAL_RE.fullmatch(box_text):
            if budget < int(box_text):
                errors.append(
                    "driver.steps[%d].budget: %r is below the step's own time box "
                    "(maxSeconds=%s); the step would be waited on for less than it runs"
                    % (index, budget, box_text))

    extra = sorted(str(k) for k in step_args if k not in PARTPARITY_ARG_KEYS)
    if extra:
        errors.append("driver.steps[%d].args: %s reads only %s, so %s would be silently "
                      "ignored" % (index, v, ", ".join(PARTPARITY_ARG_KEYS), ", ".join(extra)))
    return errors


def validate_ui_action_step(index: int, step_args: Dict) -> List[str]:
    """Pre-launch shape checks for one ``UiAction`` step.

    ``op=`` is REQUIRED (the ListHandles ``kind=`` rule: there is no default op, and
    guessing one would let a typo'd spec mutate the UI in a way it never asked for), and
    each op's own required args are checked against it. The CLOSED-VALUE half of
    ``op`` / ``window`` / ``mode`` is handled by ``VERB_SCOPED_CLOSED_ARGS``; this
    function owns the per-op REQUIREDNESS and the window-dependent ``tab`` vocabulary,
    neither of which that flat table can express.

    Every per-value SHAPE check here (``x`` / ``y`` / ``w`` / ``h`` as dot-decimal
    numbers, ``index`` as a non-negative integer, ``key`` as a known
    ``<prefix>:<value>``) is SKIPPED for a value carrying an R10 handle reference - see
    ``value_is_handle_templated`` for the rule and for what still checks the token.
    Without the skip the documented ``op=find`` -> ``op=pointer x=${f1.cx}
    y=${f1.cy}`` chain is a pre-launch validation error, which is to say unwritable.
    REQUIREDNESS is unaffected: a templated value is still a value, so a step that
    names ``x`` and not ``y`` is still ``pointer-arg-missing``."""
    errors: List[str] = []
    op = step_args.get(UIACTION_OP_KEY)
    if op is None:
        errors.append(
            "driver.steps[%d].args.%s: UiAction REQUIRES it (one of %s). There is no "
            "default op, so the seam answers REJECTED op-arg-missing"
            % (index, UIACTION_OP_KEY,
               " or ".join(repr(v) for v in UIACTION_OP_VALUES)))
        return errors
    op = str(op)
    if op not in UIACTION_OP_VALUES:
        # The closed-value row already errors on this; return early so the per-op
        # checks below do not add a second, more confusing message about a `window`
        # arg for an op that does not exist.
        return errors

    window = step_args.get(UIACTION_WINDOW_KEY)
    if op in UIACTION_OPS_NEEDING_WINDOW and window is None:
        errors.append(
            "driver.steps[%d].args.%s: op=%s REQUIRES it (one of %s); the seam answers "
            "REJECTED window-arg-missing"
            % (index, UIACTION_WINDOW_KEY, op,
               ",".join(UIACTION_WINDOW_VALUES)))
    # `mock` is exempt from the stray-window check and from the requirement alike: it
    # reads `window=` for its apply and clear forms and NOT for `describe=true`, which is
    # the whole reason it is absent from UIACTION_OPS_NEEDING_WINDOW. Its own branch
    # below owns both halves of that rule.
    if (op not in UIACTION_OPS_NEEDING_WINDOW and op != "mock"
            and window is not None):
        errors.append(
            "driver.steps[%d].args.%s: op=%s does not read it, so the arg would be "
            "silently ignored" % (index, UIACTION_WINDOW_KEY, op))

    if op == "tab":
        window_name = str(window) if window is not None else None
        tab = step_args.get("tab")
        if tab is None:
            errors.append(
                "driver.steps[%d].args.tab: op=tab REQUIRES it; the seam answers "
                "REJECTED tab-arg-missing" % index)
        elif window_name in UIACTION_WINDOW_VALUES:
            allowed = UIACTION_WINDOW_TABS.get(window_name)
            if not allowed:
                errors.append(
                    "driver.steps[%d].args.tab: window %r has NO tab selector, so the "
                    "seam answers REJECTED window-has-no-tabs. The tabbed windows are "
                    "%s" % (index, window_name,
                            ", ".join(sorted(UIACTION_WINDOW_TABS))))
            elif str(tab) not in allowed:
                errors.append(
                    "driver.steps[%d].args.tab: %r is not a tab of window %r (its tabs "
                    "are %s). The seam's parse is fail-closed and CASE-SENSITIVE, so "
                    "any other spelling is a typed REJECTED that costs a whole KSP boot"
                    % (index, str(tab), window_name, ",".join(allowed)))
    elif "tab" in step_args:
        errors.append(
            "driver.steps[%d].args.tab: only op=tab reads it, but this step is op=%s -- "
            "the arg would be silently ignored" % (index, op))

    if op == "complexity" and step_args.get(UIACTION_MODE_KEY) is None:
        errors.append(
            "driver.steps[%d].args.%s: op=complexity REQUIRES it (one of %s); the seam "
            "answers REJECTED mode-arg-missing"
            % (index, UIACTION_MODE_KEY,
               " or ".join(repr(v) for v in UIACTION_MODE_VALUES)))
    if op != "complexity" and UIACTION_MODE_KEY in step_args:
        errors.append(
            "driver.steps[%d].args.%s: only op=complexity reads it, but this step is "
            "op=%s -- the arg would be silently ignored"
            % (index, UIACTION_MODE_KEY, op))

    if op == "find":
        if step_args.get(UIFIND_TEXT_KEY) is None:
            errors.append(
                "driver.steps[%d].args.%s: op=find REQUIRES it; the seam answers "
                "REJECTED find-text-arg-missing. A find with no text would answer the "
                "first node in the window, which is never what a lane meant"
                % (index, UIFIND_TEXT_KEY))
        raw_index = step_args.get(UIFIND_INDEX_KEY)
        if raw_index is not None:
            text = handle_shape_probe(raw_index)
            if text is not None and not text.isdigit():
                errors.append(
                    "driver.steps[%d].args.%s: %r must be a non-negative integer; the "
                    "seam answers REJECTED find-index-arg-invalid"
                    % (index, UIFIND_INDEX_KEY, text))
    else:
        stray = [k for k in (UIFIND_TEXT_KEY, UIFIND_INDEX_KEY, UIACTION_CTRL_KEY)
                 if k in step_args]
        if stray:
            errors.append(
                "driver.steps[%d].args: %s only mean anything on op=find, but this step "
                "is op=%s -- they would be silently ignored"
                % (index, ",".join(stray), op))

    if op == "expand":
        window_name = str(window) if window is not None else None
        key = step_args.get(UIACTION_EXPAND_KEY)
        if key is None:
            errors.append(
                "driver.steps[%d].args.%s: op=expand REQUIRES it (one of %s, or a "
                "<prefix>:<value> key); the seam answers REJECTED "
                "expand-key-arg-missing"
                % (index, UIACTION_EXPAND_KEY,
                   " or ".join(repr(v) for v in UIACTION_EXPAND_BULK_KEYS)))
        elif window_name in UIACTION_WINDOW_VALUES:
            prefixes = UIACTION_EXPAND_PREFIXES.get(window_name)
            if not prefixes:
                errors.append(
                    "driver.steps[%d].args.%s: window %r keeps no expansion state the "
                    "seam can drive, so op=expand answers REJECTED "
                    "expand-unsupported-window. The ones that do are %s"
                    % (index, UIACTION_EXPAND_KEY, window_name,
                       ", ".join(sorted(UIACTION_EXPAND_PREFIXES))))
            elif str(key) in UIACTION_EXPAND_BULK_KEYS:
                if UIACTION_STATE_KEY in step_args:
                    errors.append(
                        "driver.steps[%d].args: key=%s already CARRIES its direction, so "
                        "%s beside it either agrees redundantly or contradicts it; the "
                        "seam answers REJECTED expand-state-with-bulk-key rather than "
                        "letting the token win silently"
                        % (index, str(key), UIACTION_STATE_KEY))
            else:
                text = handle_shape_probe(key)
                head = None if text is None else (text.split(":", 1)[0] if ":" in text else None)
                if text is not None and (head is None or head not in prefixes or text.endswith(":")):
                    errors.append(
                        "driver.steps[%d].args.%s: %r must be %s or "
                        "<prefix>:<value> with a prefix window %r keeps (%s). The "
                        "seam's parse is fail-closed and CASE-SENSITIVE"
                        % (index, UIACTION_EXPAND_KEY, text,
                           " or ".join(repr(v) for v in UIACTION_EXPAND_BULK_KEYS),
                           window_name, ",".join(prefixes)))
    elif op not in ("state", "select", "edit") and UIACTION_EXPAND_KEY in step_args:
        # FOUR ops read `key=` now, and the grammars differ: a `<prefix>:<value>` pair
        # (expand, select), a bare field name (state), a row key whose meaning depends on
        # `field=` (edit), plus the bulk tokens on the two set-driving ones. One arg key,
        # four per-op parses - which is why each op checks its own below rather than
        # sharing a branch.
        errors.append(
            "driver.steps[%d].args.%s: only op=expand, op=state, op=select and "
            "op=edit read it, but this step is op=%s -- the arg would be silently ignored"
            % (index, UIACTION_EXPAND_KEY, op))
    if op == "run":
        window_name = str(window) if window is not None else None
        category = step_args.get(UIACTION_RUN_CATEGORY_KEY)
        if category is None or not str(category).strip():
            errors.append(
                "driver.steps[%d].args.%s: op=run REQUIRES a non-empty in-game test "
                "category; there is no \"run everything\" default (the full batch is "
                "minutes of tests, half of which mutate the save), so the seam answers "
                "REJECTED run-category-arg-missing"
                % (index, UIACTION_RUN_CATEGORY_KEY))
        if (window_name in UIACTION_WINDOW_VALUES
                and window_name not in UIACTION_RUNNABLE_WINDOWS):
            errors.append(
                "driver.steps[%d].args.%s: window %r owns no in-game test runner, so "
                "op=run answers REJECTED run-unsupported-window. The ones that do are %s"
                % (index, UIACTION_WINDOW_KEY, window_name,
                   ", ".join(UIACTION_RUNNABLE_WINDOWS)))
    elif UIACTION_RUN_CATEGORY_KEY in step_args:
        errors.append(
            "driver.steps[%d].args.%s: on a UiAction step only op=run reads it, but this "
            "step is op=%s -- the arg would be silently ignored (the RunTests VERB reads "
            "the same key, which is what makes this easy to misplace)"
            % (index, UIACTION_RUN_CATEGORY_KEY, op))

    warp_keys = UIWARP_DATE_KEYS + (UIWARP_CONFIRM_KEY,)
    if op == "warp":
        window_name = str(window) if window is not None else None
        if (window_name in UIACTION_WINDOW_VALUES
                and window_name not in UIACTION_WARP_WINDOWS):
            errors.append(
                "driver.steps[%d].args.%s: window %r has no warp button, so op=warp "
                "answers REJECTED warp-unsupported-window. The ones that do are %s"
                % (index, UIACTION_WINDOW_KEY, window_name,
                   ", ".join(UIACTION_WARP_WINDOWS)))
        if window_name == "timeline":
            missing = [k for k in UIWARP_DATE_KEYS if step_args.get(k) is None]
            if missing:
                errors.append(
                    "driver.steps[%d].args: op=warp window=timeline REQUIRES all of %s "
                    "(missing %s); the seam answers REJECTED warp-date-arg-missing"
                    % (index, ",".join(UIWARP_DATE_KEYS), ",".join(missing)))
            for key in UIWARP_DATE_KEYS:
                raw = step_args.get(key)
                if raw is None or value_is_handle_templated(raw):
                    continue
                if not re.match(r"^[+-]?[0-9]+$", str(raw).strip()):
                    errors.append(
                        "driver.steps[%d].args.%s: %r is not an integer; the warp box's "
                        "own parse refuses it, so the seam answers REJECTED "
                        "warp-date-arg-invalid" % (index, key, raw))
            confirm = step_args.get(UIWARP_CONFIRM_KEY)
            if confirm is None:
                errors.append(
                    "driver.steps[%d].args.%s: op=warp window=timeline REQUIRES it (one of "
                    "%s): the click only raises the confirm dialog, so the step names which "
                    "button answers it; the seam answers REJECTED warp-confirm-arg-missing"
                    % (index, UIWARP_CONFIRM_KEY, " or ".join(repr(v) for v in UIWARP_CONFIRM_VALUES)))
            elif str(confirm) not in UIWARP_CONFIRM_VALUES:
                errors.append(
                    "driver.steps[%d].args.%s: %r must be one of %s (case-sensitive); the "
                    "seam answers REJECTED warp-confirm-arg-invalid"
                    % (index, UIWARP_CONFIRM_KEY, confirm,
                       " or ".join(repr(v) for v in UIWARP_CONFIRM_VALUES)))
        else:
            for key in warp_keys:
                if key in step_args:
                    errors.append(
                        "driver.steps[%d].args.%s: only op=warp window=timeline reads it, "
                        "but this step is window=%s; the seam answers REJECTED "
                        "warp-arg-unsupported" % (index, key, window_name))
    else:
        for key in warp_keys:
            if key in step_args:
                errors.append(
                    "driver.steps[%d].args.%s: only op=warp window=timeline reads it, but "
                    "this step is op=%s -- the arg would be silently ignored"
                    % (index, key, op))

    if op not in ("expand", "playback", "state") and UIACTION_STATE_KEY in step_args:
        errors.append(
            "driver.steps[%d].args.%s: only op=expand, op=playback and op=state read it, "
            "but this step is op=%s -- the arg would be silently ignored"
            % (index, UIACTION_STATE_KEY, op))

    # ---- op=mock: the GUI state gallery primitive (P1) ----
    #
    # Three forms, and the per-op branch is here rather than in the tables because the
    # WINDOW requirement is per-INTENT: `describe=true` reports the whole catalogue and
    # names no window, so `mock` cannot sit in UIACTION_OPS_NEEDING_WINDOW. Everything a
    # table could not express is checked below, each fault costing a whole KSP boot
    # otherwise.
    if op == "mock":
        mock_state = step_args.get(UIACTION_MOCK_STATE_KEY)
        describe = step_args.get(UIACTION_DESCRIBE_KEY)
        describing = str(describe) == "true"
        if mock_state is None and not describing:
            errors.append(
                "driver.steps[%d].args: op=mock REQUIRES either %s=<catalogue id|%s> or "
                "%s=true; there is no default (applying a guessed state would photograph "
                "something the lane never asked for), so the seam answers REJECTED "
                "mock-arg-missing"
                % (index, UIACTION_MOCK_STATE_KEY, UIACTION_MOCK_CLEAR_TOKEN,
                   UIACTION_DESCRIBE_KEY))
        if mock_state is not None and describing:
            errors.append(
                "driver.steps[%d].args: op=mock names BOTH %s and %s=true, which do "
                "opposite things. The seam refuses rather than preferring one, so this is "
                "REJECTED mock-arg-missing"
                % (index, UIACTION_MOCK_STATE_KEY, UIACTION_DESCRIBE_KEY))
        if mock_state is not None:
            state_text = handle_shape_probe(mock_state)
            window_name = str(window) if window is not None else None
            if window is None:
                errors.append(
                    "driver.steps[%d].args.%s: op=mock with %s REQUIRES it (one of %s). "
                    "Only the %s=true form names no window; the seam answers REJECTED "
                    "window-arg-missing"
                    % (index, UIACTION_WINDOW_KEY, UIACTION_MOCK_STATE_KEY,
                       ",".join(UIACTION_MOCKABLE_WINDOWS), UIACTION_DESCRIBE_KEY))
            elif (window_name in UIACTION_WINDOW_VALUES
                    and window_name not in UIACTION_MOCKABLE_WINDOWS):
                errors.append(
                    "driver.steps[%d].args.%s: window %r has no injection seam in this "
                    "build, so op=mock answers REJECTED mock-window-unsupported. The "
                    "mockable windows are %s"
                    % (index, UIACTION_WINDOW_KEY, window_name,
                       ", ".join(UIACTION_MOCKABLE_WINDOWS)))
            if (state_text is not None
                    and state_text != UIACTION_MOCK_CLEAR_TOKEN
                    and window_name in UIACTION_MOCKABLE_WINDOWS
                    and not state_text.startswith(window_name + ".")):
                # A catalogue id is <window>.<family>.<variant>, so the window prefix is
                # checkable here. The seam answers mock-state-window-mismatch for it,
                # which is a whole boot to learn.
                errors.append(
                    "driver.steps[%d].args.%s: %r does not start with %r, so it names "
                    "another window's state and the seam answers REJECTED "
                    "mock-state-window-mismatch"
                    % (index, UIACTION_MOCK_STATE_KEY, state_text, window_name + "."))
    else:
        for stray in (UIACTION_MOCK_STATE_KEY, UIACTION_DESCRIBE_KEY):
            if stray in step_args:
                errors.append(
                    "driver.steps[%d].args.%s: only op=mock reads it, but this step is "
                    "op=%s -- the arg would be silently ignored"
                    % (index, stray, op))

    if op == "playback":
        # REQUIRED, unlike on op=expand where absent means `true`. This op is driven BOTH
        # ways by design, so a defaulted direction would silently run the opposite half of
        # the lane's check; the seam answers REJECTED state-arg-missing.
        if step_args.get(UIACTION_STATE_KEY) is None:
            errors.append(
                "driver.steps[%d].args.%s: op=playback REQUIRES it (one of %s). There is "
                "no default direction - the op is driven both ways - so the seam answers "
                "REJECTED state-arg-missing"
                % (index, UIACTION_STATE_KEY,
                   " or ".join(repr(v) for v in UIACTION_STATE_VALUES)))
        # `recording=` is OPTIONAL and open-valued. Absent means EVERY recording, which is
        # the only form a committed spec can write (a RecordingId is save-specific), so
        # there is nothing to check beyond its presence being legal.
    elif op != "picker" and UIACTION_RECORDING_KEY in step_args:
        # The two ops that read it are op=picker (window=missions, Manage Groups) and
        # op=playback. Anywhere else the arg is sent and silently ignored, which is the
        # failure this whole validator exists to catch pre-launch.
        errors.append(
            "driver.steps[%d].args.%s: only op=picker and op=playback read it, but this "
            "step is op=%s -- the arg would be silently ignored"
            % (index, UIACTION_RECORDING_KEY, op))

    if op == "state":
        window_name = str(window) if window is not None else None
        key = step_args.get(UIACTION_EXPAND_KEY)
        keys = (UIACTION_STATE_KEYS.get(window_name)
                if window_name in UIACTION_WINDOW_VALUES else None)
        if key is None:
            errors.append(
                "driver.steps[%d].args.%s: op=state REQUIRES it (window %r keeps %s); "
                "there is no \"the\" state of a window, so the seam answers REJECTED "
                "state-key-arg-missing"
                % (index, UIACTION_EXPAND_KEY, window_name,
                   ",".join(keys) if keys else "none"))
        elif window_name in UIACTION_WINDOW_VALUES and not keys:
            errors.append(
                "driver.steps[%d].args.%s: window %r keeps no scalar state the seam can "
                "drive, so op=state answers REJECTED state-unsupported-window. The ones "
                "that do are %s"
                % (index, UIACTION_EXPAND_KEY, window_name,
                   ", ".join(sorted(UIACTION_STATE_KEYS))))
        elif keys:
            text = handle_shape_probe(key)
            if text is not None and text not in keys:
                errors.append(
                    "driver.steps[%d].args.%s: %r is not a state key of window %r (its "
                    "keys are %s). The seam's parse is fail-closed and CASE-SENSITIVE"
                    % (index, UIACTION_EXPAND_KEY, text, window_name, ",".join(keys)))
            elif text is not None:
                # The two-shaped grammar: a BOOL key takes state=, a VALUE key takes
                # value=, and each REFUSES the other half rather than ignoring it.
                is_value_key = text in UIACTION_STATE_VALUE_KEYS
                has_state = UIACTION_STATE_KEY in step_args
                has_value = UIACTION_VALUE_KEY in step_args
                if is_value_key and has_state:
                    errors.append(
                        "driver.steps[%d].args: key=%s takes %s=, not %s=; the seam "
                        "answers REJECTED state-bool-arg-not-for-key"
                        % (index, text, UIACTION_VALUE_KEY, UIACTION_STATE_KEY))
                if is_value_key and not has_value:
                    errors.append(
                        "driver.steps[%d].args.%s: op=state key=%s REQUIRES it; the seam "
                        "answers REJECTED state-value-arg-missing"
                        % (index, UIACTION_VALUE_KEY, text))
                if not is_value_key and has_value:
                    errors.append(
                        "driver.steps[%d].args: key=%s takes %s=, not %s=; the seam "
                        "answers REJECTED state-value-arg-not-for-key"
                        % (index, text, UIACTION_STATE_KEY, UIACTION_VALUE_KEY))
                if not is_value_key and not has_state:
                    errors.append(
                        "driver.steps[%d].args.%s: op=state key=%s REQUIRES it (one of "
                        "%s). Every key here is driven BOTH ways by a census, so there "
                        "is no default direction and the seam answers REJECTED "
                        "state-arg-missing"
                        % (index, UIACTION_STATE_KEY, text,
                           " or ".join(repr(v) for v in UIACTION_STATE_VALUES)))
                raw_value = step_args.get(UIACTION_VALUE_KEY)
                probe = handle_shape_probe(raw_value) if raw_value is not None else None
                if probe is not None and text == "preset" \
                        and probe not in UIACTION_PRESET_VALUES:
                    errors.append(
                        "driver.steps[%d].args.%s: %r is not one of the preset row's "
                        "buttons (%s); the seam answers REJECTED "
                        "state-value-arg-invalid"
                        % (index, UIACTION_VALUE_KEY, probe,
                           ",".join(UIACTION_PRESET_VALUES)))
                if probe is not None and text in ("scrollY", "scrollX"):
                    bad = False
                    try:
                        bad = float(probe) < 0
                    except ValueError:
                        bad = True
                    if bad:
                        errors.append(
                            "driver.steps[%d].args.%s: %r must be a non-negative "
                            "dot-decimal number of pixels; the seam parses it with "
                            "InvariantCulture and answers REJECTED "
                            "state-value-arg-invalid" % (index, UIACTION_VALUE_KEY, probe))
    elif UIACTION_VALUE_KEY in step_args:
        errors.append(
            "driver.steps[%d].args.%s: on a UiAction step only op=state reads it, but "
            "this step is op=%s -- the arg would be silently ignored (the SetSetting VERB "
            "reads the same key, which is what makes this easy to misplace)"
            % (index, UIACTION_VALUE_KEY, op))

    if op == "sort":
        window_name = str(window) if window is not None else None
        columns = (UIACTION_SORT_COLUMNS.get(window_name)
                   if window_name in UIACTION_WINDOW_VALUES else None)
        column = step_args.get(UIACTION_SORT_COLUMN_KEY)
        if window_name in UIACTION_WINDOW_VALUES and not columns:
            errors.append(
                "driver.steps[%d].args.%s: window %r has no sortable table, so op=sort "
                "answers REJECTED sort-unsupported-window. The ones that do are %s"
                % (index, UIACTION_WINDOW_KEY, window_name,
                   ", ".join(sorted(UIACTION_SORT_COLUMNS))))
        if column is None:
            errors.append(
                "driver.steps[%d].args.%s: op=sort REQUIRES it; there is no default "
                "column, so the seam answers REJECTED sort-column-arg-missing"
                % (index, UIACTION_SORT_COLUMN_KEY))
        elif columns:
            text = handle_shape_probe(column)
            if text is not None and text not in columns:
                errors.append(
                    "driver.steps[%d].args.%s: %r is not a sortable column of window %r "
                    "(its columns are %s). On the missions window this table is the UNION "
                    "of both tabs' columns and the seam NARROWS it to the live tab, so a "
                    "column of the other tab passes here and is REJECTED "
                    "sort-column-invalid at the seam"
                    % (index, UIACTION_SORT_COLUMN_KEY, text, window_name,
                       ",".join(columns)))
        if step_args.get(UIACTION_SORT_DIR_KEY) is None:
            errors.append(
                "driver.steps[%d].args.%s: op=sort REQUIRES it (one of %s). A defaulted "
                "direction would silently photograph the other half of the state a lane "
                "asked for, so the seam answers REJECTED sort-dir-arg-missing"
                % (index, UIACTION_SORT_DIR_KEY,
                   " or ".join(repr(v) for v in UIACTION_SORT_DIR_VALUES)))
    else:
        for stray_key in (UIACTION_SORT_COLUMN_KEY, UIACTION_SORT_DIR_KEY):
            if stray_key in step_args:
                errors.append(
                    "driver.steps[%d].args.%s: only op=sort reads it, but this step is "
                    "op=%s -- the arg would be silently ignored"
                    % (index, stray_key, op))

    if op == "select":
        window_name = str(window) if window is not None else None
        if window_name in UIACTION_WINDOW_VALUES and window_name != "missions":
            errors.append(
                "driver.steps[%d].args.%s: only the 'missions' window has an include "
                "affordance, so op=select against %r answers REJECTED "
                "select-unsupported-window"
                % (index, UIACTION_WINDOW_KEY, window_name))
        key = step_args.get(UIACTION_EXPAND_KEY)
        if key is None:
            errors.append(
                "driver.steps[%d].args.%s: op=select REQUIRES it (one of %s, or a "
                "<prefix>:<value> key with a prefix of %s); the seam answers REJECTED "
                "select-key-arg-missing"
                % (index, UIACTION_EXPAND_KEY,
                   " or ".join(repr(v) for v in UIACTION_EXPAND_BULK_KEYS),
                   ",".join(UIACTION_SELECT_PREFIXES)))
        elif str(key) in UIACTION_EXPAND_BULK_KEYS:
            if UIACTION_INCLUDE_KEY in step_args:
                errors.append(
                    "driver.steps[%d].args: key=%s already CARRIES its direction, so %s "
                    "beside it either agrees redundantly or contradicts it; the seam "
                    "answers REJECTED select-include-with-bulk-key rather than letting "
                    "the token win silently"
                    % (index, str(key), UIACTION_INCLUDE_KEY))
        else:
            text = handle_shape_probe(key)
            head = None if text is None else (
                text.split(":", 1)[0] if ":" in text else None)
            if text is not None and (head is None
                                     or head not in UIACTION_SELECT_PREFIXES
                                     or text.endswith(":")):
                errors.append(
                    "driver.steps[%d].args.%s: %r must be %s or <prefix>:<value> with a "
                    "prefix of %s. The seam's parse is fail-closed and CASE-SENSITIVE"
                    % (index, UIACTION_EXPAND_KEY, text,
                       " or ".join(repr(v) for v in UIACTION_EXPAND_BULK_KEYS),
                       ",".join(UIACTION_SELECT_PREFIXES)))
            elif text is not None and UIACTION_INCLUDE_KEY not in step_args:
                errors.append(
                    "driver.steps[%d].args.%s: op=select REQUIRES it on a single key (one "
                    "of %s); the seam answers REJECTED select-include-arg-missing"
                    % (index, UIACTION_INCLUDE_KEY,
                       " or ".join(repr(v) for v in UIACTION_INCLUDE_VALUES)))
    elif UIACTION_INCLUDE_KEY in step_args:
        errors.append(
            "driver.steps[%d].args.%s: only op=select reads it, but this step is op=%s "
            "-- the arg would be silently ignored" % (index, UIACTION_INCLUDE_KEY, op))

    # `mission=` has TWO owner ops - op=target's structure-window selector and, since wave
    # 6, op=select's OPTIONAL one - so this is its own rule rather than an arm of the
    # include chain above. It was an arm of it once, which made an op=select step carrying
    # no mission= fall through to "only op=select reads it, but this step is op=select".
    if op not in ("target", "select") and "mission" in step_args:
        errors.append(
            "driver.steps[%d].args.mission: only op=target and op=select read it, but "
            "this step is op=%s -- the arg would be silently ignored"
            % (index, op))

    if op == "edit":
        window_name = str(window) if window is not None else None
        fields = (UIACTION_EDIT_FIELDS.get(window_name)
                  if window_name in UIACTION_WINDOW_VALUES else None)
        if window_name in UIACTION_WINDOW_VALUES and not fields:
            errors.append(
                "driver.steps[%d].args.%s: window %r owns no driveable in-place editor, "
                "so op=edit answers REJECTED edit-unsupported-window. The ones that do "
                "are %s"
                % (index, UIACTION_WINDOW_KEY, window_name,
                   ", ".join(sorted(UIACTION_EDIT_FIELDS))))
        field = step_args.get(UIACTION_EDIT_FIELD_KEY)
        if field is None:
            errors.append(
                "driver.steps[%d].args.%s: op=edit REQUIRES it (window %r owns %s); a "
                "window has several editors and there is no \"the\" one, so the seam "
                "answers REJECTED edit-field-arg-missing"
                % (index, UIACTION_EDIT_FIELD_KEY, window_name,
                   ",".join(fields) if fields else "none"))
        elif fields:
            text = handle_shape_probe(field)
            if text is not None and text not in fields:
                errors.append(
                    "driver.steps[%d].args.%s: %r is not an editor of window %r (its "
                    "editors are %s). The seam's parse is fail-closed and CASE-SENSITIVE"
                    % (index, UIACTION_EDIT_FIELD_KEY, text, window_name,
                       ",".join(fields)))
        if step_args.get(UIACTION_EXPAND_KEY) is None:
            errors.append(
                "driver.steps[%d].args.%s: op=edit REQUIRES it - every one of these "
                "editors is keyed by a ROW (a RecordingId, a group name, a Mission id), "
                "so an unkeyed arm would have to pick a row for the lane; the seam "
                "answers REJECTED edit-key-arg-missing" % (index, UIACTION_EXPAND_KEY))
    else:
        for stray_key in (UIACTION_EDIT_FIELD_KEY, UIACTION_DRAFT_KEY,
                          UIACTION_COMMIT_KEY):
            if stray_key in step_args:
                errors.append(
                    "driver.steps[%d].args.%s: only op=edit reads it, but this step is "
                    "op=%s -- the arg would be silently ignored"
                    % (index, stray_key, op))

    if op != "run" and UIACTION_AWAIT_KEY in step_args:
        errors.append(
            "driver.steps[%d].args.%s: only op=run reads it, but this step is op=%s -- "
            "the arg would be silently ignored" % (index, UIACTION_AWAIT_KEY, op))

    if op == "target":
        window_name = str(window) if window is not None else None
        if (window_name is not None
                and window_name not in ("structure", "routehistory", "profile")):
            errors.append(
                "driver.steps[%d].args.%s: only the 'structure' (Mission Log), "
                "'routehistory' (Route History) and 'profile' (Mission Profile) windows "
                "have a targeted opener, so op=target against %r answers REJECTED "
                "target-unsupported-window"
                % (index, UIACTION_WINDOW_KEY, window_name))
        if window_name == "routehistory":
            if step_args.get("route") is None:
                errors.append(
                    "driver.steps[%d].args: op=target window=routehistory REQUIRES "
                    "route=; the seam answers REJECTED target-arg-missing" % index)
        elif step_args.get("route") is not None:
            errors.append(
                "driver.steps[%d].args.route: the Mission Log and the Mission Profile "
                "take mission=; a route's runs are the Route History window "
                "(window=routehistory route=). The seam answers REJECTED "
                "target-route-retired" % index)
        elif step_args.get("mission") is None:
            errors.append(
                "driver.steps[%d].args: op=target REQUIRES mission=; the seam answers "
                "REJECTED target-arg-missing" % index)

    if op == "picker":
        window_name = str(window) if window is not None else None
        if window_name in UIACTION_WINDOW_VALUES:
            allowed = UIACTION_PICKER_ARGS.get(window_name)
            if not allowed:
                errors.append(
                    "driver.steps[%d].args.%s: window %r has no row-armed popup, so "
                    "op=picker answers REJECTED picker-unsupported-window. The ones "
                    "that do are %s"
                    % (index, UIACTION_WINDOW_KEY, window_name,
                       ", ".join(sorted(UIACTION_PICKER_ARGS))))
            else:
                named = [k for k in ("group", "recording", "route")
                         if step_args.get(k) is not None]
                if not named:
                    errors.append(
                        "driver.steps[%d].args: op=picker on window %r REQUIRES one of "
                        "%s; the seam answers REJECTED picker-arg-missing"
                        % (index, window_name, ",".join(allowed)))
                elif len(named) > 1 or named[0] not in allowed:
                    errors.append(
                        "driver.steps[%d].args: op=picker on window %r takes exactly "
                        "one of %s (given: %s); the seam answers REJECTED "
                        "picker-arg-conflict"
                        % (index, window_name, ",".join(allowed), ",".join(named)))

    if op == "pointer":
        park = step_args.get(UIACTION_PARK_KEY)
        has_x = step_args.get("x") is not None
        has_y = step_args.get("y") is not None
        if park == "true":
            if has_x or has_y:
                errors.append(
                    "driver.steps[%d].args: op=pointer takes park=true OR an x/y pair, "
                    "never both; the seam answers REJECTED pointer-arg-conflict" % index)
        elif not (has_x and has_y):
            errors.append(
                "driver.steps[%d].args: op=pointer REQUIRES both x= and y= (or "
                "park=true). A lone coordinate is REJECTED pointer-arg-missing, not a "
                "half-move" % index)
        for key in ("x", "y"):
            raw = step_args.get(key)
            if raw is None:
                continue
            probe = handle_shape_probe(raw)
            if probe is None:
                continue
            try:
                float(probe)
            except ValueError:
                errors.append(
                    "driver.steps[%d].args.%s: %r must be a dot-decimal number; the "
                    "seam parses it with InvariantCulture and REJECTS anything else"
                    % (index, key, str(raw)))
    if op != "pointer":
        for stray_key in (UIACTION_PARK_KEY, UIACTION_FOCUS_KEY, UIACTION_NUDGE_KEY):
            if stray_key in step_args:
                errors.append(
                    "driver.steps[%d].args.%s: only op=pointer reads it, but this step "
                    "is op=%s -- the arg would be silently ignored"
                    % (index, stray_key, op))

    if op in ("raise", "dismiss"):
        # popup= is REQUIRED on both: there is no default modal, and guessing one would
        # photograph a dialog the lane never asked for (the op= rule).
        if step_args.get(UIACTION_POPUP_KEY) is None:
            errors.append(
                "driver.steps[%d].args.%s: op=%s REQUIRES it (one of %s); the seam "
                "answers REJECTED popup-arg-missing"
                % (index, UIACTION_POPUP_KEY, op, ",".join(UIACTION_POPUP_VALUES)))
        if op == "raise" and step_args.get(UIACTION_PRESS_KEY) is not None:
            # A raise that pressed would take its own dialog down before the capture -
            # the exact defect that made AnswerMergeDialog unusable for the census (it
            # raises AND presses inside one completion pass).
            errors.append(
                "driver.steps[%d].args.%s: only op=dismiss reads it. A raise that "
                "pressed would dismiss the modal it exists to leave standing"
                % (index, UIACTION_PRESS_KEY))
    else:
        for stray_key in (UIACTION_POPUP_KEY, UIACTION_PRESS_KEY):
            if stray_key in step_args:
                errors.append(
                    "driver.steps[%d].args.%s: only op=raise and op=dismiss read it, but "
                    "this step is op=%s -- the arg would be silently ignored"
                    % (index, stray_key, op))

    if op == "rect":
        missing = [k for k in UIACTION_RECT_KEYS if step_args.get(k) is None]
        if missing:
            errors.append(
                "driver.steps[%d].args: op=rect REQUIRES all four of %s (missing: %s). "
                "A partial rect mixes a commanded position with a stale size, so the "
                "seam answers REJECTED rect-arg-missing"
                % (index, ",".join(UIACTION_RECT_KEYS), ",".join(missing)))
        for key in UIACTION_RECT_KEYS:
            raw = step_args.get(key)
            if raw is None:
                continue
            probe = handle_shape_probe(raw)
            if probe is None:
                continue
            try:
                float(probe)
            except ValueError:
                errors.append(
                    "driver.steps[%d].args.%s: %r must be a dot-decimal number; the "
                    "seam parses it with InvariantCulture and REJECTS anything else"
                    % (index, key, str(raw)))
    else:
        # `x` / `y` are SHARED with op=pointer (the same client-pixel frame), so only
        # `w` / `h` are rect-exclusive once pointer exists. Narrowing this list rather
        # than special-casing op=pointer keeps the rule "these keys mean nothing on this
        # op" true for every op at once.
        exclusive = UIACTION_RECT_KEYS if op != "pointer" else ("w", "h")
        stray = [k for k in exclusive if k in step_args]
        if stray:
            errors.append(
                "driver.steps[%d].args: %s only mean anything on op=rect, but this step "
                "is op=%s -- they would be silently ignored"
                % (index, ",".join(stray), op))
    return errors


def validate_list_handles_expect_digest(index: int, cmd: str,
                                        step_args: Dict) -> List[str]:
    """Pre-launch check of ``ListHandles kind=chains expectDigest=``: only that verb
    and family read it, and its value must be a handle reference or eight lowercase
    hex digits. Each fault is a typed REJECTED that would otherwise cost a boot."""
    errors: List[str] = []
    for key in step_args:
        if (isinstance(key, str) and key != LISTHANDLES_EXPECT_DIGEST_KEY
                and key.lower() == LISTHANDLES_EXPECT_DIGEST_KEY.lower()):
            errors.append(
                "driver.steps[%d].args.%s: the seam arg is spelled %r exactly (the C# "
                "lookup is case-sensitive), so this key would be sent and silently "
                "ignored" % (index, key, LISTHANDLES_EXPECT_DIGEST_KEY))
    if LISTHANDLES_EXPECT_DIGEST_KEY not in step_args:
        return errors
    if cmd != "ListHandles":
        errors.append(
            "driver.steps[%d].args.%s: only the ListHandles verb reads it, but this "
            "step is %r -- the arg would be silently ignored"
            % (index, LISTHANDLES_EXPECT_DIGEST_KEY, cmd))
        return errors
    if step_args.get(LISTHANDLES_KIND_KEY) != "chains":
        errors.append(
            "driver.steps[%d].args.%s: only kind=chains computes a digest; the seam "
            "answers REJECTED %s on any other family"
            % (index, LISTHANDLES_EXPECT_DIGEST_KEY,
               LISTHANDLES_EXPECT_DIGEST_KIND_MISMATCH_REASON))
    raw = step_args.get(LISTHANDLES_EXPECT_DIGEST_KEY)
    if not (isinstance(raw, str) and (value_is_handle_templated(raw)
                                      or LISTHANDLES_EXPECT_DIGEST_RE.match(raw))):
        errors.append(
            "driver.steps[%d].args.%s: %r must be ${<label>.digest} or eight lowercase "
            "hex digits; the seam answers REJECTED %s otherwise"
            % (index, LISTHANDLES_EXPECT_DIGEST_KEY, raw,
               LISTHANDLES_EXPECT_DIGEST_INVALID_REASON))
    return errors


VERB_SCOPED_CLOSED_ARGS: Dict[str, Tuple[str, Tuple[str, ...]]] = {
    LOADGAME_SCENE_KEY: ("LoadGame", LOADGAME_SCENE_VALUES),
    LOADGAME_ALLOW_LIVE_RECORDER_KEY: ("LoadGame", LOADGAME_ALLOW_LIVE_RECORDER_VALUES),
    LOADGAME_PLAYER_LOAD_KEY: ("LoadGame", LOADGAME_PLAYER_LOAD_VALUES),
    LOADGAME_BACKUP_FAULT_KEY: ("LoadGame", LOADGAME_BACKUP_FAULT_VALUES),
    RECORDINGSTATE_AWAIT_RECORDER_LIVE_KEY: ("RecordingState",
                                             RECORDINGSTATE_AWAIT_RECORDER_LIVE_VALUES),
    SWITCHCLICK_SITE_KEY: ("SimulateStockSwitchClick", SWITCHCLICK_SITE_VALUES),
    RUNTESTS_STRICT_KEY: ("RunTests", RUNTESTS_STRICT_VALUES),
    LISTHANDLES_KIND_KEY: ("ListHandles", LISTHANDLES_KIND_VALUES),
    UIACTION_OP_KEY: ("UiAction", UIACTION_OP_VALUES),
    UIACTION_WINDOW_KEY: ("UiAction", UIACTION_WINDOW_VALUES),
    UIACTION_MODE_KEY: ("UiAction", UIACTION_MODE_VALUES),
    WARPTOUT_LADDER_KEY: ("WarpToUT", WARPTOUT_LADDER_VALUES),
    WARPTOUT_DETACH_KEY: ("WarpToUT", WARPTOUT_DETACH_VALUES),
    UIACTION_CTRL_KEY: ("UiAction", UIACTION_CTRL_VALUES),
    UIACTION_STATE_KEY: ("UiAction", UIACTION_STATE_VALUES),
    UIACTION_PARK_KEY: ("UiAction", UIACTION_PARK_VALUES),
    UIACTION_FOCUS_KEY: ("UiAction", UIACTION_FOCUS_VALUES),
    UIACTION_NUDGE_KEY: ("UiAction", UIACTION_NUDGE_VALUES),
    UIACTION_POPUP_KEY: ("UiAction", UIACTION_POPUP_VALUES),
    UIACTION_PRESS_KEY: ("UiAction", UIACTION_PRESS_VALUES),
    UIACTION_SORT_DIR_KEY: ("UiAction", UIACTION_SORT_DIR_VALUES),
    UIACTION_INCLUDE_KEY: ("UiAction", UIACTION_INCLUDE_VALUES),
    UIACTION_AWAIT_KEY: ("UiAction", UIACTION_AWAIT_VALUES),
    UIACTION_COMMIT_KEY: ("UiAction", UIACTION_COMMIT_VALUES),
    UIACTION_DESCRIBE_KEY: ("UiAction", UIACTION_DESCRIBE_VALUES),
    ANSWERMERGE_DIALOG_KEY: ("AnswerMergeDialog", ANSWERMERGE_DIALOG_VALUES),
    ANSWERMERGE_EXIT_KEY: ("AnswerMergeDialog", ANSWERMERGE_EXIT_VALUES),
    STOCKSCREEN_SCREEN_KEY: (STOCKSCREEN_VERB, STOCKSCREEN_SCREEN_VALUES),
    STOCKSCREEN_ACT_KEY: (STOCKSCREEN_VERB, STOCKSCREEN_ACT_VALUES),
    STOCKSCREEN_PANE_KEY: (STOCKSCREEN_VERB, STOCKSCREEN_PANE_VALUES),
    SAFEWRITECRASH_PHASE_KEY: (SAFEWRITECRASH_VERB, SAFEWRITECRASH_PHASE_VALUES),
    RECOVER_MERGE_DIALOG_KEY: (RECOVER_VERB, RECOVER_MERGE_DIALOG_VALUES),
    EXIT_QUIT_WITHOUT_SAVING_KEY: (EXIT_QUIT_WITHOUT_SAVING_VERB, EXIT_QUIT_WITHOUT_SAVING_VALUES),
}


# ---------------------------------------------------------------------------
# OPERATOR-LOCAL fixture saves (GUI census).
#
# Every committed fixture lives under `fixtures/saves/<leaf>/` and is small enough to
# commit. A GUI census wants the opposite kind of host: a save with enough real content
# that every window has rows to draw - the operator's own 42 MB career, 110 recordings,
# 323 ledger actions. That cannot be committed, and it cannot be synthesised either
# (the point is the density, not a shape).
#
# So a lane may name a template under this SEPARATE prefix, staged by
# `harness/tools/stage_local_fixture.py` from a save the operator already has. The
# directory is gitignored, so a clone has the spec and not the bytes.
#
# WHY A SEPARATE PREFIX rather than another `fixtures/saves/` entry, and this is the
# deciding reason rather than tidiness: `test_saveparse.
# test_fixture_set_is_exactly_the_committed_set` lists the DIRECTORIES under
# `fixtures/saves/` and compares them to a pinned set. A staged local fixture there
# would red that cell on the operator's own machine the moment he staged it - the
# suite would be green for everyone who cannot run the lane and red for the one person
# who can. Under its own prefix the committed-set sweep is untouched in both states.
LOCAL_FIXTURE_PREFIX = "fixtures/local-saves/"

# The staging tool, named once. Referenced by the admission-error hint so a missing
# fixture says what to RUN rather than only what is absent.
LOCAL_FIXTURE_STAGING_TOOL = "harness/tools/stage_local_fixture.py"


def is_local_fixture_template(save_template: Optional[str]) -> bool:
    """True when ``save_template`` names an operator-local (uncommitted) fixture.

    Derived from the PATH rather than from a spec-id list, deliberately: a spec is then
    self-declaring, and the per-spec suites that must skip such a lane (they read the
    template off disk) cannot drift out of step with a hand-maintained set."""
    return str(save_template or "").replace("\\", "/").startswith(LOCAL_FIXTURE_PREFIX)


def local_fixture_hint(save_template: Optional[str]) -> Optional[str]:
    """The extra staging line a missing LOCAL fixture's error carries, or None for an
    ordinary committed template.

    A missing committed fixture is a repo fault ("that directory should be here"); a
    missing local one is an expected state on any machine but the operator's, and the
    only useful thing to say is which command produces it."""
    if not is_local_fixture_template(save_template):
        return None
    leaf = str(save_template or "").replace("\\", "/").rstrip("/").rsplit("/", 1)[-1]
    return ("this is an OPERATOR-LOCAL fixture and is not committed (the directory is "
            "gitignored); stage it with `python %s --from \"<a real KSP save dir>\" "
            "--as %s` before flying this lane"
            % (LOCAL_FIXTURE_STAGING_TOOL, leaf))


# D14 carries three GAME-MODE values alongside its body / warp / scene axes. A spec
# does not declare the mode it runs in: it inherits it from the save its fixture
# template stages, whose GAME node carries KSP's own `Mode = SANDBOX|CAREER|
# SCIENCE_SANDBOX`. That convention is the ONLY thing tying a claim to reality, so
# this table is what `test_d14_game_mode.py` pins the claims against. The spelling
# gap is deliberate: the registry value for KSP's `SCIENCE_SANDBOX` is `science-mode`,
# matching the registry's own hyphenated vocabulary.
D14_GAME_MODE_BY_SFS_MODE = {
    "SANDBOX": "sandbox",
    "CAREER": "career",
    "SCIENCE_SANDBOX": "science-mode",
}

# The D14 values that name a game mode (the subset a fixture's `Mode` can witness).
D14_GAME_MODE_VALUES = frozenset(D14_GAME_MODE_BY_SFS_MODE.values())


def d14_game_mode_value(sfs_mode: Optional[str]) -> Optional[str]:
    """The D14 registry value a KSP GAME `Mode` token claims, or None if unknown.

    Case- and whitespace-insensitive over the raw token; None (never a guess) for an
    unreadable or unmodelled mode, so a caller reports "cannot resolve" rather than
    silently passing a claim it never checked."""
    return D14_GAME_MODE_BY_SFS_MODE.get(str(sfs_mode or "").strip().upper())


def claimed_d14_game_modes(spec: Dict) -> List[str]:
    """The sorted game-mode values ``spec`` claims on D14 (usually 0 or 1)."""
    values = (spec.get("dimensionsCovered", {}) or {}).get("D14") or []
    return sorted({v for v in values if v in D14_GAME_MODE_VALUES})


def spec_batch_isolated(spec: Dict) -> bool:
    """True when ``spec``'s batch runs on the ISOLATED entry point (R5).

    Resolved over EVERY RunTests step, not just the first, then the
    ``[driver.autorun]`` block. Returns True when ANY of them is isolated.

    The first cut read only the FIRST RunTests step, on the reasoning that
    ``SINGLE_BATCH_SELECTOR_RULE`` permits only one. An adversarial review showed
    that is false in one committed, documented shape: a spec that takes the
    ``batchVacuityOptOut`` escape waives that rule, so

        steps[2] = RunTests category="X"                    # ordinary
        steps[3] = RunTests category="X" isolated="true"    # the REAL batch

    validated with zero errors while this function answered False -- so run.py
    logged ``batchIsolated=False``, ``CommittedBatchTallySourceSyncTests``
    validated the pin against the ORDINARY derivation (weaker, in the unsafe
    direction), and neither wiring-group class saw it. Answering True if ANY step
    is isolated fails toward the STRICTER derivation, and ``validate_spec``
    additionally rejects a spec whose RunTests steps disagree, so the ambiguous
    shape cannot be committed at all.
    """
    driver = (spec.get("driver", {}) or {})
    for step in (driver.get("steps", []) or []):
        if (step or {}).get("cmd") != "RunTests":
            continue
        if (((step or {}).get("args", {}) or {}).get(BATCH_ISOLATED_KEY)) == "true":
            return True
    autorun = driver.get("autorun")
    if not isinstance(autorun, dict):
        return False
    return autorun.get(BATCH_ISOLATED_KEY) is True

# Every scene token InGameTestRunner can print (HighLogic.LoadedScene.ToString()).
# The B10 defect WAS a scene surprise (the spec assumed FLIGHT, the fixture routed to
# SPACECENTER / earlier MAINMENU), so the probe sweeps them all: a contract that pins
# `scene=FLIGHT` rejects the off-scene probes by scene mismatch, which is exactly the
# behavior wanted - an off-scene vacuous batch reds.
_BATCH_PROBE_SCENES: Tuple[str, ...] = (
    "FLIGHT", "SPACECENTER", "TRACKSTATION", "EDITOR", "MAINMENU",
    "LOADING", "LOADINGBUFFER", "SETTINGS", "CREDITS", "PSYSTEM",
)

# Bounded enumeration of the all-skipped family. 256 comfortably exceeds every
# in-game category (the largest today is Logistics at 47), and any integer literal
# the spec's own patterns mention is added on top, so a pattern that pins a total
# ABOVE the bound is still probed at exactly the value it pins.
_BATCH_PROBE_MAX_SKIPPED = 256

# DECOY BATCH_COMPLETE-shaped lines that a KSP.log can carry REGARDLESS of what the
# driven batch did. `evaluate_expectations` re.searches each required pattern over the
# WHOLE log, so a pattern satisfied by one of these is satisfied even when the real
# batch was vacuous - which is why the discrimination test below must reject these too,
# not only the synthesized vacuous tallies.
#
# There is exactly one today: LogContractTests.BatchCompleteFormatValid (in-game
# category "LogContracts") pushes this literal through ParsekLog.Info to pin the H3
# format. It asserts the exact string, so it is stable, not a moving target. ANY new
# code path that prints a BATCH_COMPLETE-shaped line outside InGameTestRunner's batch
# end MUST be added here or the gate silently weakens.
_BATCH_DECOY_BODIES: Tuple[str, ...] = (
    "BATCH_COMPLETE v1 total=42 passed=40 failed=1 skipped=1 "
    "category=RecordingInvariants scene=FLIGHT",
)

# The probes carry the real KSP.log line prefix so a contract that anchors on
# "\[Parsek\]\[INFO\]\[TestRunner\]" is exercised as written; a BARE probe is swept
# too so a "^BATCH_COMPLETE"-anchored contract is not silently exempted.
_BATCH_PROBE_PREFIX = "[LOG 00:00:00.000] [Parsek][INFO][TestRunner] "


def _batch_probe_skipped_counts(patterns: Sequence[str]) -> List[int]:
    counts = set(range(0, _BATCH_PROBE_MAX_SKIPPED + 1))
    for pat in patterns:
        for lit in re.findall(r"\d+", str(pat)):
            try:
                counts.add(int(lit))
            except ValueError:  # pragma: no cover - findall only yields digits
                pass
    return sorted(counts)


def _batch_probe_categories(selector: Optional[str]) -> Tuple[str, ...]:
    """Category token the probed BATCH_COMPLETE line carries for ``selector``.

    ONE token, always, and ``selector`` is therefore a single CATEGORY here rather
    than a spec's whole selector string. A single-category spec passes its selector
    straight in; a multi-category spec (2026-09-07 amendment) calls
    ``batch_contract_vacuity_gap`` once PER CONSTITUENT with that constituent's own
    name and its own patterns, so the probe family stays single-category by
    construction either way. A None/empty selector is the RunAll shape the runner
    stamps as ``all``; ``validate_spec`` rejects THAT on a batch-owning spec, and
    the token is kept here only so a direct caller of the pure function gets a
    defined answer.
    """
    if not selector:
        return ("all",)
    return (selector.strip(),)


def vacuous_batch_complete_probes(
    selector: Optional[str], patterns: Sequence[str]
) -> List[str]:
    """Every KSP.log line a VACUOUS batch for ``selector`` could emit.

    Vacuous = zero tests EXECUTED: ``passed=0 failed=0``, which (see the module note
    above) forces ``total == skipped``. skipped=0 is the empty batch (the category
    matched nothing at all); skipped=N is the all-skipped batch (scene-ineligible or
    AllowBatchExecution=false). Pure; no I/O.
    """
    out: List[str] = []
    counts = _batch_probe_skipped_counts(patterns)
    for cat in _batch_probe_categories(selector):
        for scene in _BATCH_PROBE_SCENES:
            for n in counts:
                body = ("BATCH_COMPLETE v1 total=%d passed=0 failed=0 skipped=%d "
                        "category=%s scene=%s" % (n, n, cat, scene))
                out.append(_BATCH_PROBE_PREFIX + body)
                out.append(body)
    return out


def batch_contract_vacuity_gap(
    required_patterns: Sequence[str], selector: Optional[str]
) -> Optional[str]:
    """A vacuous BATCH_COMPLETE line this contract would ACCEPT, or None.

    THE DISCRIMINATION TEST IS PER-PATTERN, NOT PER-LINE, and that is load-bearing.
    ``evaluate_expectations`` applies each required pattern with ``re.search`` over
    the WHOLE log body INDEPENDENTLY - two patterns may be satisfied by two
    DIFFERENT lines. So it is NOT enough that no single probe satisfies every
    pattern at once: the log of a vacuous run contains other BATCH_COMPLETE-shaped
    text (``LogContractTests.BatchCompleteFormatValid`` pushes a literal
    ``BATCH_COMPLETE v1 total=42 passed=40 failed=1 skipped=1 ...`` through
    ParsekLog.Info), so a second pattern can be satisfied by a decoy while the first
    is satisfied by the vacuous tally. The contract therefore detects vacuity IFF
    at least ONE required pattern rejects the ENTIRE vacuous family on its own.

    Returns a probe line the contract would let through (so the error message can
    quote the exact tally that would have passed) or None when some single pattern
    discriminates.

    Patterns that do not name BATCH_COMPLETE are IGNORED here: they are satisfied by
    other log lines that a vacuous batch still emits, so they can never be the thing
    that reds an empty tally.
    """
    batch_patterns = [str(p) for p in (required_patterns or []) if "BATCH_COMPLETE" in str(p)]
    if not batch_patterns:
        return "<no logContracts.required pattern names BATCH_COMPLETE>"
    compiled = []
    for pat in batch_patterns:
        try:
            compiled.append(re.compile(pat))
        except re.error:
            # An invalid regex is already an expectations-evaluation mismatch at run
            # time; treat it as non-discriminating here rather than crashing validation.
            continue
    if not compiled:
        return "<every BATCH_COMPLETE pattern is an invalid regex>"
    probes = vacuous_batch_complete_probes(selector, batch_patterns)
    # A vacuous run's log carries the vacuous tally AND any batch-independent decoy,
    # and a pattern satisfied by EITHER is satisfied. So the discriminating pattern
    # must reject the union.
    decoys = [p for body in _BATCH_DECOY_BODIES
              for p in (_BATCH_PROBE_PREFIX + body, body)]
    admissible = probes + decoys
    for rx in compiled:
        if not any(rx.search(line) is not None for line in admissible):
            # This ONE pattern rejects every line a vacuous run could offer it, so no
            # combination of log lines can satisfy the contract over a vacuous batch.
            return None
    # Every pattern admits at least one vacuous tally. Quote the strongest evidence:
    # a probe the WHOLE contract accepts if one exists, else the first vacuous line
    # any single pattern accepts (the others being satisfiable by other log lines).
    for probe in probes:
        if all(rx.search(probe) is not None for rx in compiled):
            return probe
    for rx in compiled:
        for line in admissible:
            if rx.search(line) is not None:
                return ("%s  [accepted by required pattern %r; every OTHER "
                        "BATCH_COMPLETE pattern here can be satisfied by a DIFFERENT "
                        "log line, so the contract as a whole does not reject it]"
                        % (line, rx.pattern))
    return None  # pragma: no cover - unreachable: the loop above found a match


# ---------------------------------------------------------------------------
# Batch-tally SOURCE SYNC (the second half of the anti-vacuity rule).
#
# THE GAP THIS CLOSES. The anti-vacuity gate above forces a batch-owning spec to
# pin its tally WHOLE (`total=N passed=P failed=0 skipped=S`). Nothing then keeps
# those numbers in step with the C# they describe: `total` is the count of
# `[InGameTest(Category = "X")]` methods, and `P`/`S` follow from each test's
# `Scene` / `AllowBatchExecution` attributes. A developer adding one test to
# Missions / Periodicity / GameActionsHealth / RouteRewindTimeline /
# RecordingInvariants / GhostPlayback moves `total` by one and silently reds that
# category's daily scenario on its NEXT NIGHTLY RUN, with no local signal at all
# -- the failure surfaces hours later, in a different process, as a logContract
# mismatch on a spec they never opened.
#
# WHAT IS DERIVABLE, AND WHAT IS NOT. `RunTests` drives
# InGameTestRunner.RunCategory, which applies exactly two filters in this order:
#   1. FilterSceneEligibleBatchCandidates(scene) -- marks Skipped every test whose
#      RequiredScene is neither AnyScene nor the scene the batch runs in;
#   2. PrepareBatchExecution -- marks Skipped every REMAINING test declaring
#      AllowBatchExecution = false.
# Both mark Skipped, and `total` is `allTests.Count(Status != NotRun)` over the
# single-category batch, so total == sceneSkipped + batchSkipped + executable.
# The order matters for ATTRIBUTION (a test that is both scene-ineligible AND
# batch-disabled lands in bucket 1 only, never counted twice), which is why the
# derivation applies them in the same order the runner does.
#
# `total` is therefore EXACT. `skipped` is only a LOWER BOUND: a test that clears
# both filters can still self-skip at run time via InGameAssert.Skip on live
# fixture state (mode != CAREER, a non-stock body graph, a missing vessel), and no
# static read of the source can predict that. L1-passive-sandbox is the standing
# proof -- it pins skipped=3 over a category whose attributes force ZERO skips,
# because SANDBOX mode is precisely its subject. So the checks are:
#   total    == derived total                       (exact; a rename or an added
#                                                    test reds here)
#   skipped  >= sceneSkipped + batchSkipped        (attribute floor)
#   passed+failed <= executable                    (attribute ceiling)
#   passed+failed+skipped == total                 (the runner's own invariant)
# A pin using a regex class rather than a literal for a token simply leaves that
# token unchecked (no committed spec writes one today); `total=` is required as a
# LITERAL by the sweep, so the load-bearing check always applies.
#
# THE RESIDUAL, STATED. `skipped` being a floor and `passed+failed` a ceiling
# leaves a near-vacuous pin EXPRESSIBLE: `total=42 passed=1 failed=0 skipped=41`
# satisfies the exact total, the floor, the ceiling and the runner's own sum, and
# #1353's anti-vacuity probes only cover the `passed=0 failed=0` family, so
# nothing here reds it. Static analysis cannot close that: run-time
# `InGameAssert.Skip` is unbounded and a legitimate spec (L1-passive-sandbox)
# pins a skipped count its attributes do not force. Only a MEASURED tally off a
# live run distinguishes the two, which is why every committed pin carries one.
#
# TWO FAILURE MODES, TWO CHECKS. A form that was RECOGNISED but whose
# Category/Scene could not be resolved is reported by
# unresolved_ingame_declarations. A form NEVER RECOGNISED at all would simply be
# absent, shrinking a category total silently -- the one way this gate fails
# open. unclaimed_ingame_attribute_tokens is the second check: it re-scans for
# every attribute-position spelling of the name Roslyn accepts and reports the
# ones the strict parse did not claim.
#
# WHY A TEST-SUITE GATE AND NOT validate_spec. validate_spec is pure and runs
# inside run.py against a PROVISIONED instance, where the C# tree need not exist
# (the harness gates a shipped DLL, not a checkout). Reading the source is
# therefore the test suite's job; everything decided here is pure over strings so
# the sweep is a thin file-reading shell over these functions.
# ---------------------------------------------------------------------------

# The InGameTestAttribute.AnyScene sentinel ((GameScenes)(-1), "runs in any
# scene"). Modelled as None rather than -1 so a scene comparison against a real
# scene NAME can never accidentally succeed.
INGAME_ANY_SCENE: Optional[str] = None


@dataclass(frozen=True)
class InGameTestDecl:
    """One `[InGameTest(...)]` attribute as the runner's DiscoverTests would see it.

    ``scene`` is the bare enum member name ("FLIGHT") or ``INGAME_ANY_SCENE``
    (None) for a declaration with no ``Scene =`` argument, mirroring the
    attribute's own default. ``origin`` is "<file>:<line> <Member>" and exists
    only so a mismatch message can name the declarations it counted.

    ``restore_baseline`` is ``RestoreBatchFlightBaselineAfterExecution``, which
    defaults FALSE (the C# property has no initializer, unlike
    ``AllowBatchExecution``). It is the second admission input, and it matters only
    on the ISOLATED batch path: ``PrepareBatchExecutionIncludingFlightRestore``
    admits ``allow_batch OR restore_baseline`` where the ordinary
    ``PrepareBatchExecution`` admits ``allow_batch`` alone. Declared LAST so the
    positional constructor stays source-compatible.

    ``allow_batch_marker`` is empty for a resolved (absent-or-literal)
    ``AllowBatchExecution`` argument and carries the ``<unresolved:...>`` marker for
    a non-literal one (HLIB-ALLOWBATCH-NONLITERAL-FAILS-OPEN). When set,
    ``allow_batch`` is fail-CLOSED false (under-count admissions, red the pinned
    tally) and ``unresolved_ingame_declarations`` reports the declaration - the same
    loud path an unresolvable Category/Scene takes. Trailing default keeps the
    positional constructor source-compatible.
    """

    category: str
    scene: Optional[str]
    allow_batch: bool
    origin: str = ""
    restore_baseline: bool = False
    allow_batch_marker: str = ""


# The selector token InGameTestRunner.RunAll stamps as currentBatchSelector, and
# therefore the `category=` a RunAll batch prints. It is NOT a C# category: its
# batch spans EVERY declaration in the assembly (RunAll scene-filters `allTests`
# rather than a Where(t => t.Category == x) slice), which is how derive_batch_tally
# treats it. A declaration literally categorised "all" would be ambiguous with it;
# the sweep asserts none exists.
INGAME_RUNALL_CATEGORY = "all"

# `const string Foo = "bar"` -- the `Category = <const>` indirection
# RouteRewindTimelineRuntimeTests uses. Matched on the MASKED text (so a
# commented-out const is invisible) with the value read back off the ORIGINAL
# text at the captured span.
#
# Resolution is FILE-FLAT and LAST-WINS: consts are collected into one per-file
# dict with no class/namespace scoping, so two nested types in one file each
# declaring `const string Category` would resolve both to the second value. The
# tree has const-name collisions but none in a `Category =` position, and the
# `<unresolved:...>` marker only covers a name that is absent entirely, not one
# that is shadowed. If a file ever needs two differently-valued Category consts,
# scope this by enclosing type rather than trusting the flat dict.
_CS_CONST_STRING_RE = re.compile(
    r"\bconst\s+string\s+(?P<name>[A-Za-z_]\w*)\s*=\s*\"(?P<val>[^\"]*)\"")

# One ELEMENT of an attribute section, anchored at the element's start: an
# optional attribute target (`method:`), an optional namespace/type qualifier, the
# attribute name with C#'s optional `Attribute` suffix sugar, and then either its
# argument list or the end of the element (a bare `[InGameTest]`, legal C# taking
# every default including Category = "General" -- counted, not silently dropped).
#
# Anchoring at an element start is what keeps ORDINARY CODE out. An indexer whose
# subscript starts with a similarly named type (`lookup[InGameTestRunner.Tag]`,
# `map[InGameTestAttribute.Something]`) forms one element whose name is `Tag` /
# `Something`, so the trailing `(`-or-end requirement rejects it -- the same job
# the old `\[\s*InGameTest\s*(?:\(|\])` did by demanding the name sit immediately
# after `[`, but without also rejecting the four legal spellings Roslyn accepts
# (see unclaimed_ingame_attribute_tokens).
#
# No `^` anchor: this runs via re.match(mask, pos, endpos), which already anchors
# at pos, and `^` would additionally demand a LINE start there (see _CS_ASSIGN_RE).
# `$` does honour endpos, and is what recognises the bare form.
_CS_INGAME_ELEMENT_RE = re.compile(
    r"\s*(?:[A-Za-z_]\w*\s*:\s*)?"                  # [method: ...] target
    r"(?:global::)?(?:[A-Za-z_]\w*\s*\.\s*)*"       # Parsek.InGameTests. qualifier
    r"(?P<name>InGameTest(?:Attribute)?)\s*(?:(?P<open>\()|$)")

# Every spelling of the attribute NAME the C# compiler binds to
# InGameTestAttribute, for the RECOGNITION-completeness scan. `Attribute` is C#'s
# own attribute-name sugar ([InGameTest] and [InGameTestAttribute] are the same
# attribute), and the `\b` on both sides is what keeps InGameTestRunner /
# InGameTestInfo / InGameTests out.
_CS_INGAME_NAME_RE = re.compile(r"\bInGameTest(?:Attribute)?\b")

_CS_BRACKET_RE = re.compile(r"[\[\]]")


def _matching_bracket(mask: str, open_idx: int) -> int:
    """Offset of the `]` closing the `[` at ``open_idx``, or len(mask) when the
    source is truncated. Nesting-aware."""
    depth = 0
    for i in range(open_idx, len(mask)):
        c = mask[i]
        if c == "[":
            depth += 1
        elif c == "]":
            depth -= 1
            if depth == 0:
                return i
    return len(mask)


def _iter_ingame_attribute_uses(mask: str):
    """Yield ``(name_start, name_end, open_paren, section_close)`` for every
    attribute-position `InGameTest` use in ``mask``.

    Walks each balanced `[...]` region, splits it into top-level elements (the
    existing ``_split_arg_spans``, which already ignores commas nested in
    ``()``/``[]``/``{}`` and, running on the mask, commas inside strings), and
    matches each element against ``_CS_INGAME_ELEMENT_RE``. ``open_paren`` is None
    for a bare attribute. ``section_close`` is the region's `]`, which is where the
    member-name lookup must resume: an attribute written alongside others in one
    bracket has more text after its own `)`.
    """
    for bm in _CS_BRACKET_RE.finditer(mask):
        if bm.group() != "[":
            continue
        open_idx = bm.start()
        close_idx = _matching_bracket(mask, open_idx)
        for a, b in _split_arg_spans(mask, open_idx + 1, close_idx):
            em = _CS_INGAME_ELEMENT_RE.match(mask, a, b)
            if em is None:
                continue
            name_start, name_end = em.span("name")
            open_paren = em.start("open") if em.group("open") else None
            yield name_start, name_end, open_paren, close_idx


_CS_STRING_LITERAL_RE = re.compile(r"^\"((?:[^\"\\]|\\.)*)\"$")
_CS_SCENE_MEMBER_RE = re.compile(r"^(?:global::)?GameScenes\.([A-Za-z_]\w*)$")
# No `^` anchor: this is used with re.match(mask, pos, endpos), which already
# anchors at pos, and `^` would additionally demand a line start there.
_CS_ASSIGN_RE = re.compile(r"\s*(?P<name>[A-Za-z_]\w*)\s*=\s*")
_CS_MEMBER_NAME_RE = re.compile(r"([A-Za-z_]\w*)\s*\(")


def _mask_csharp_noise(text: str) -> str:
    """Blank comment bodies and string/char literal INTERIORS, preserving length.

    The result is positionally identical to ``text`` (newlines survive, so line
    numbers do too), which lets every structural scan below run on the mask while
    values are read back off the original at the same offsets. Masking is what
    makes the parse immune to the two traps a naive regex hits: an attribute-shaped
    string inside a ``Description =`` value (RuntimeTests has a Description that
    literally contains "[InGameTest]") and a commented-out attribute. Quotes
    themselves are KEPT so the argument splitter still sees literal boundaries.
    """
    out = list(text)
    n = len(text)

    def blank(a: int, b: int) -> None:
        for k in range(max(a, 0), min(b, n)):
            if out[k] != "\n":
                out[k] = " "

    i = 0
    while i < n:
        c = text[i]
        nxt = text[i + 1] if i + 1 < n else ""
        if c == "/" and nxt == "/":
            j = text.find("\n", i)
            j = n if j < 0 else j
            blank(i, j)
            i = j
        elif c == "/" and nxt == "*":
            j = text.find("*/", i + 2)
            j = n if j < 0 else j + 2
            blank(i, j)
            i = j
        elif c == "@" and nxt == "\"":
            # Verbatim string: no backslash escapes, "" is one literal quote.
            j = i + 2
            while j < n:
                if text[j] == "\"":
                    if j + 1 < n and text[j + 1] == "\"":
                        j += 2
                        continue
                    break
                j += 1
            blank(i + 2, j)
            i = min(j + 1, n)
        elif c == "\"" or c == "'":
            j = i + 1
            while j < n and text[j] != c and text[j] != "\n":
                j += 2 if text[j] == "\\" else 1
            blank(i + 1, j)
            i = min(j + 1, n)
        else:
            i += 1
    return "".join(out)


def _split_arg_spans(mask: str, start: int, end: int) -> List[Tuple[int, int]]:
    """Split an attribute argument list into top-level `(a, b)` spans.

    Runs on the MASK, so a comma inside a ``Description`` string is already blank
    and cannot split an argument. Nested ``()``/``[]``/``{}`` are tracked so an
    argument like ``Scene = (GameScenes)(-1)`` arrives at ``_resolve_scene`` as ONE
    span instead of being split at a comma it does not contain. Keeping it whole is
    all this does: ``_resolve_scene`` recognises ``GameScenes.X`` and the
    ``AnyScene`` member by name, so a raw cast still resolves to
    ``<unresolved:...>`` and reds the sweep. That is the intended outcome (an
    unmodelled form must be reported), not a gap in this splitter.
    """
    spans: List[Tuple[int, int]] = []
    depth = 0
    a = start
    for i in range(start, end):
        c = mask[i]
        if c in "([{":
            depth += 1
        elif c in ")]}":
            depth -= 1
        elif c == "," and depth == 0:
            spans.append((a, i))
            a = i + 1
    if mask[a:end].strip():
        spans.append((a, end))
    return spans


def _attr_arg_end(mask: str, open_paren: int) -> int:
    """Offset of the `)` closing the attribute argument list opened at
    ``open_paren``, or len(mask) when the source is truncated."""
    depth = 1
    for i in range(open_paren + 1, len(mask)):
        c = mask[i]
        if c == "(":
            depth += 1
        elif c == ")":
            depth -= 1
            if depth == 0:
                return i
    return len(mask)


def _member_name_after(mask: str, pos: int) -> str:
    """The method name following an attribute, skipping the attribute's own closing
    `]` and any FURTHER `[...]` attribute blocks stacked on the same member.

    Diagnostics only -- an empty string is harmless. Skipping the stacked blocks
    matters anyway: without it the name reads as the next attribute's own type
    ("Obsolete"), which would point a mismatch message at the wrong line.
    """
    i = pos
    n = len(mask)
    while i < n:
        while i < n and mask[i].isspace():
            i += 1
        if i < n and mask[i] == "]":
            i += 1  # the closing bracket of the attribute just parsed
            continue
        if i < n and mask[i] == "[":
            depth = 0
            while i < n:
                if mask[i] == "[":
                    depth += 1
                elif mask[i] == "]":
                    depth -= 1
                    if depth == 0:
                        i += 1
                        break
                i += 1
            continue
        break
    m = _CS_MEMBER_NAME_RE.search(mask, i, min(i + 400, n))
    return m.group(1) if m else ""


def parse_ingame_test_declarations(
    source_text: str, source_name: str = ""
) -> List[InGameTestDecl]:
    """Every `[InGameTest(...)]` declaration in one C# file, as the runner sees it.

    Pure over the file TEXT (the caller does the reading). Handles the four forms
    the tree actually uses, each of which defeats a one-line regex:
      - multi-line argument lists (``[InGameTest(\\n Category = "X",\\n ...)]``);
      - ``Category = <const>`` resolved against a ``const string`` in the same
        file (RouteRewindTimelineRuntimeTests declares
        ``private const string Category = "RouteRewindTimeline"``);
      - ``Description`` strings carrying commas, parentheses, or attribute-shaped
        text;
      - commented-out code and a bare ``[InGameTest]``.

    An unresolvable ``Category`` / ``Scene`` expression is NOT dropped: it is kept
    with a ``<unresolved:...>`` marker so it still counts toward a category total
    somewhere visible, and the sweep can assert that none exist. Silently dropping
    it would make the gate fail OPEN in exactly the case where the source grew a
    form this parser does not model.
    """
    text = source_text or ""
    mask = _mask_csharp_noise(text)
    consts: Dict[str, str] = {}
    for m in _CS_CONST_STRING_RE.finditer(mask):
        a, b = m.span("val")
        consts[m.group("name")] = text[a:b]

    out: List[InGameTestDecl] = []
    for name_start, _name_end, open_paren, section_close in \
            _iter_ingame_attribute_uses(mask):
        line = text.count("\n", 0, name_start) + 1
        named: Dict[str, str] = {}
        if open_paren is not None:
            args_end = _attr_arg_end(mask, open_paren)
            for a, b in _split_arg_spans(mask, open_paren + 1, args_end):
                am = _CS_ASSIGN_RE.match(mask, a, b)
                if am:
                    named[am.group("name")] = text[am.end():b].strip()
        # Resume the member-name lookup after the WHOLE attribute section, not
        # after this attribute's own `)`: an attribute sharing a bracket with
        # others has more text before the member ([Obsolete("x"), InGameTest(...)]).
        member = _member_name_after(mask, section_close)
        origin = "%s:%d %s" % (source_name or "<text>", line, member or "?")
        # A non-literal AllowBatchExecution resolves to None: keep it COUNTED but
        # marked (fail-closed false + <unresolved:> marker), mirroring how an
        # unresolvable Category/Scene is kept with a marker rather than dropped.
        allow_batch = _resolve_bool_default_true(named.get("AllowBatchExecution"))
        allow_batch_marker = ""
        if allow_batch is None:
            allow_batch_marker = "<unresolved:%s>" % named.get("AllowBatchExecution", "").strip()
            allow_batch = False
        out.append(InGameTestDecl(
            category=_resolve_category(named.get("Category"), consts),
            scene=_resolve_scene(named.get("Scene")),
            allow_batch=allow_batch,
            origin=origin,
            restore_baseline=_resolve_bool_default_false(
                named.get("RestoreBatchFlightBaselineAfterExecution")),
            allow_batch_marker=allow_batch_marker))
    return out


def _resolve_category(expr: Optional[str], consts: Dict[str, str]) -> str:
    """The attribute's effective Category. Absent -> "General" (the property
    initializer, which DiscoverTests also falls back to)."""
    if expr is None:
        return "General"
    sm = _CS_STRING_LITERAL_RE.match(expr)
    if sm:
        return sm.group(1)
    if expr in consts:
        return consts[expr]
    tail = expr.rsplit(".", 1)[-1]  # SomeType.Category
    if tail in consts:
        return consts[tail]
    return "<unresolved:%s>" % expr


def _resolve_scene(expr: Optional[str]) -> Optional[str]:
    """The attribute's effective Scene as a bare enum member name. Absent, or the
    explicit AnyScene sentinel, -> ``INGAME_ANY_SCENE``."""
    if expr is None:
        return INGAME_ANY_SCENE
    sm = _CS_SCENE_MEMBER_RE.match(expr)
    if sm:
        return sm.group(1)
    if expr.rsplit(".", 1)[-1] == "AnyScene":
        return INGAME_ANY_SCENE
    return "<unresolved:%s>" % expr


def _resolve_bool_default_true(expr: Optional[str]) -> Optional[bool]:
    """AllowBatchExecution: absent -> true (the property initializer); a literal
    ``true`` / ``false`` resolves as written; ANYTHING ELSE -> None (unresolved).

    HLIB-ALLOWBATCH-NONLITERAL-FAILS-OPEN, closed 2026-07-31: this used to read
    ``(expr or "true").strip() != "false"``, so a non-literal argument (a const
    indirection, a computed expression) silently resolved batch-ALLOWED - loosening
    the derived tally bounds in the direction that UNDER-reports skips, instead of
    failing loud the way Category/Scene do. The caller maps None to a
    ``<unresolved:...>`` marker (so ``unresolved_ingame_declarations`` reds the
    sync gate on the declaration itself) AND resolves the bool fail-CLOSED to
    false, the sibling ``_resolve_bool_default_false`` direction: an unreadable
    expression must under-count admissions so a pinned tally reds, never
    inflates."""
    if expr is None:
        return True
    s = expr.strip()
    if s == "true":
        return True
    if s == "false":
        return False
    return None


def _resolve_bool_default_false(expr: Optional[str]) -> bool:
    """RestoreBatchFlightBaselineAfterExecution: absent -> FALSE.

    The mirror image of ``_resolve_bool_default_true`` and deliberately not the
    same helper: the C# property carries NO initializer
    (``public bool RestoreBatchFlightBaselineAfterExecution { get; set; }``,
    InGameTestAttribute.cs), so its default is `default(bool)` == false, whereas
    ``AllowBatchExecution`` is initialized to true. Only a literal ``true``
    admits, which fails CLOSED: an expression this parse cannot read (a const
    indirection, say) reads as NOT restore-backed, so an isolated derivation
    UNDER-counts admissions and a spec pinning the higher number reds. The
    opposite default would silently inflate an isolated `passed=` pin.
    """
    return (expr or "false").strip() == "true"


def unresolved_ingame_declarations(
    decls: Sequence[InGameTestDecl],
) -> List[InGameTestDecl]:
    """Declarations whose Category, Scene, or AllowBatchExecution this parser
    could not resolve. A non-empty result means the source grew an attribute form
    the parse does not model -- a gate that must FAIL, not shrug.

    This catches only forms that were RECOGNISED and then failed to resolve. A
    form never recognised at all is caught by
    ``unclaimed_ingame_attribute_tokens``; the two together are what make
    "reported, never dropped" true."""
    return [d for d in decls
            if str(d.category).startswith("<unresolved:")
            or str(d.scene or "").startswith("<unresolved:")
            or str(getattr(d, "allow_batch_marker", "")).startswith("<unresolved:")]


def _line_text_at(text: str, offset: int) -> str:
    """The whitespace-collapsed source line containing ``offset``, truncated. Used
    only to make an unclaimed-token message actionable at a glance."""
    a = text.rfind("\n", 0, offset) + 1
    b = text.find("\n", offset)
    b = len(text) if b < 0 else b
    line = " ".join(text[a:b].split())
    return line if len(line) <= 160 else line[:157] + "..."


def unclaimed_ingame_attribute_tokens(
    source_text: str, source_name: str = ""
) -> List[str]:
    """Attribute-position `InGameTest` spellings ``parse_ingame_test_declarations``
    did NOT claim.

    RECOGNITION completeness, the mirror of ``unresolved_ingame_declarations``'s
    resolution completeness. The resolution check only ever sees forms the parse
    already recognised; a spelling it never matches is simply ABSENT, shrinking a
    category total with no marker anywhere -- the one way this gate fails open.

    That is not hypothetical. The original parse anchored on `[` immediately
    followed by the name, and the tree already contained FIVE
    ``[Parsek.InGameTests.InGameTest(...)]`` declarations (4 Ledger, 1 Rewind in
    IncompleteBallisticRuntimeTests.cs) that it silently dropped -- and that a raw
    ``[InGameTest(`` grep drops identically, so the two agreeing proved nothing.
    The parse now models the attribute-section grammar (optional `method:` target,
    optional namespace/type qualifier, C#'s optional `Attribute` suffix, and
    position anywhere in a comma-separated bracket), so all four spellings below
    are COUNTED rather than reported::

        [System.Obsolete("x"), InGameTest(Category = "GameActionsHealth")]
        [InGameTestAttribute(Category = "GameActionsHealth")]
        [Parsek.InGameTests.InGameTest(Category = "GameActionsHealth")]
        [method: InGameTest(Category = "GameActionsHealth")]

    This function is the residual backstop: it re-scans for EVERY occurrence of
    the attribute name inside an attribute bracket that looks like a use (followed
    by `(` or the bracket's end) and reports the ones no claim covers. The sweep
    asserts the list is empty, so the next spelling nobody anticipated reds
    locally instead of quietly moving a pinned total.

    Pure over the file TEXT. A reported occurrence is not automatically a bug in
    the source: the fix is EITHER to write the declaration in house style OR to
    teach ``_CS_INGAME_ELEMENT_RE`` the new form. What is not allowed is for it to
    pass unnoticed.
    """
    text = source_text or ""
    mask = _mask_csharp_noise(text)
    hits = [m.span() for m in _CS_INGAME_NAME_RE.finditer(mask)]
    if not hits:
        return []
    claimed = {ns for ns, _ne, _op, _sc in _iter_ingame_attribute_uses(mask)}
    # Attribute-bracket context, from a single ordered walk of the `[`/`]` marks
    # (masked, so a bracket inside a comment or string literal is already gone).
    # depth > 0 at the token start is what separates an attribute list from an
    # ordinary expression mentioning the type.
    marks = [(m.start(), m.group()) for m in _CS_BRACKET_RE.finditer(mask)]
    out: List[str] = []
    mi = 0
    depth = 0
    for a, b in hits:
        while mi < len(marks) and marks[mi][0] < a:
            depth = depth + 1 if marks[mi][1] == "[" else max(0, depth - 1)
            mi += 1
        if depth <= 0 or a in claimed:
            continue
        j = b
        while j < len(mask) and mask[j].isspace():
            j += 1
        # An attribute USE is the name followed by its argument list or the end of
        # the attribute; `typeof(InGameTestAttribute)` or `InGameTestAttribute.X`
        # inside a bracket is a reference, not a declaration. A `,` follow is NOT
        # in the set: the bare-attribute-sharing-a-bracket form it would cover is
        # already claimed by the parse, so admitting it would only add a
        # false-positive surface (a generic type argument inside an attribute
        # argument list).
        if j >= len(mask) or mask[j] not in "(]":
            continue
        out.append("%s:%d %s" % (source_name or "<text>",
                                 text.count("\n", 0, a) + 1,
                                 _line_text_at(text, a)))
    return out


@dataclass(frozen=True)
class BatchTallyDerivation:
    """What `RunCategory(category)` at ``scene`` must tally, from the attributes
    alone. ``skipped`` is split into the two runner filters, applied in the
    runner's order, so a mismatch message can say WHICH filter moved."""

    category: str
    scene: str
    total: int
    scene_skipped: int
    batch_skipped: int
    executable: int
    scene_skipped_members: Tuple[str, ...] = ()
    batch_skipped_members: Tuple[str, ...] = ()

    @property
    def attribute_skipped(self) -> int:
        """The FLOOR on the runner's `skipped=` token: the tests the two
        attribute filters skip before any test body runs. Run-time
        ``InGameAssert.Skip`` self-skips add to this and are not derivable."""
        return self.scene_skipped + self.batch_skipped


def derive_batch_tally(
    decls: Sequence[InGameTestDecl], category: str, scene: str,
    isolated: bool = False,
) -> BatchTallyDerivation:
    """Model InGameTestRunner.RunCategory's two filters over ``decls``.

    Order is the runner's (InGameTestRunner.cs:411): scene eligibility FIRST,
    then AllowBatchExecution over what survived. A test that is both
    scene-ineligible and batch-disabled is counted in the scene bucket ONLY,
    exactly as the runner counts it once.

    ``category`` may be ``INGAME_RUNALL_CATEGORY`` ("all"), the token RunAll
    stamps when a spec drives RunTests with no category argument. RunAll runs the
    two filters over the WHOLE ``allTests`` set rather than a category slice, so
    the derivation is the same two filters over every declaration -- not a lookup
    for a C# category named "all", which would derive total=0 and report the
    category as missing.

    ``isolated`` (R5) models the OTHER batch entry point. A spec whose RunTests
    step carries ``isolated = "true"`` (or whose ``[driver.autorun]`` sets
    ``isolated = true``) routes to ``RunCategoryIncludingFlightRestore``, whose
    admission filter is ``PrepareBatchExecutionIncludingFlightRestore``:

        if (test.AllowBatchExecution || test.RestoreBatchFlightBaselineAfterExecution)

    a strict SUPERSET of the ordinary filter's ``if (test.AllowBatchExecution)``.
    So the second stage drops only declarations that are neither batch-allowed nor
    restore-backed -- the genuinely manual-only ones. ``total`` is unaffected in
    both modes (BATCH_COMPLETE counts filtered tests too); what moves is the
    batch_skipped/executable split, which is exactly what an isolated spec's
    ``passed=`` / ``skipped=`` pin rests on.

    The scene stage is IDENTICAL in both modes: ``FilterSceneEligibleBatchCandidates``
    runs BEFORE either admission filter on all four entry points and knows nothing
    about the restore flag.

    NOT modelled, deliberately: ``PrepareBatchFlightRestoreExecution``, which the
    isolated path runs afterwards and which skips the restore-backed tests when no
    flight baseline is available. That outcome depends on live scene state
    (``FlightGlobals.ActiveVessel``, ``HighLogic.SaveFolder``), not on the
    attributes, so it belongs with the run-time ``InGameAssert.Skip`` guards this
    derivation already declines to predict. It can only push ``skipped`` HIGHER,
    which is the direction ``batch_tally_pin_mismatches`` already treats as
    un-derivable.
    """
    in_category = (list(decls) if category == INGAME_RUNALL_CATEGORY
                   else [d for d in decls if d.category == category])
    # Partitioned by predicate, never by membership: two declarations with the
    # same category/scene/flags would compare EQUAL as frozen dataclasses, and an
    # `in`-based split would then mis-bucket the duplicate.
    scene_skipped = [d for d in in_category
                     if d.scene is not INGAME_ANY_SCENE and d.scene != scene]
    eligible = [d for d in in_category
                if d.scene is INGAME_ANY_SCENE or d.scene == scene]
    batch_skipped = [d for d in eligible
                     if not (d.allow_batch or (isolated and d.restore_baseline))]
    return BatchTallyDerivation(
        category=category,
        scene=scene,
        total=len(in_category),
        scene_skipped=len(scene_skipped),
        batch_skipped=len(batch_skipped),
        executable=len(eligible) - len(batch_skipped),
        scene_skipped_members=tuple(d.origin for d in scene_skipped),
        batch_skipped_members=tuple(d.origin for d in batch_skipped))


@dataclass(frozen=True)
class BatchTallyPin:
    """The literal tokens a spec's `logContracts.required` pins on its
    BATCH_COMPLETE line. A token given as a regex class rather than a literal
    (``passed=[1-9][0-9]*``, the honest interim form when no live tally has been
    measured; no committed spec uses one today) reads as None = deliberately
    unpinned. ``total=`` is required as a literal by the sweep regardless."""

    total: Optional[int] = None
    passed: Optional[int] = None
    failed: Optional[int] = None
    skipped: Optional[int] = None
    category: Optional[str] = None
    scene: Optional[str] = None
    patterns: Tuple[str, ...] = ()

    @property
    def is_aggregate(self) -> bool:
        """True when the pinned category is the multi-category AGGREGATE token
        (``multi:<n>``, see resolve_batch_complete). No single C# category
        corresponds to it, and the pin does not carry the constituent list, so a
        per-category derivation is OUT OF SCOPE rather than failed."""
        return (self.category is not None
                and _MULTI_CATEGORY_RE.match(self.category) is not None)

    @property
    def statically_checkable(self) -> bool:
        """True when the pin names a literal, non-aggregate category + scene, which
        is what the derivation needs as its input. Everything else is optional."""
        return (self.category is not None and self.scene is not None
                and not self.is_aggregate)


# A trailing regex anchor a literal token may legitimately carry ("failed=0\b").
_PIN_TOKEN_TAIL_RE = re.compile(r"(?:\\b|\$)+$")


def _pin_token(pattern: str, name: str) -> Optional[str]:
    m = re.search(r"\b%s=(\S+)" % name, pattern)
    return m.group(1) if m else None


def _pin_literal_int(tok: Optional[str]) -> Optional[int]:
    if tok is None:
        return None
    t = _PIN_TOKEN_TAIL_RE.sub("", tok)
    return int(t) if re.fullmatch(r"\d+", t) else None


def _pin_literal_word(tok: Optional[str]) -> Optional[str]:
    """A pinned ``category=`` / ``scene=`` token, when it is a plain literal.

    The class admits ``-`` because C# category names really do carry one: the tree
    has seven hyphenated categories (Pipeline-Anchor, Pipeline-Smoothing,
    Pipeline-Frame, Pipeline-Outlier, Pipeline-Terrain, Pipeline-AnchorPropagate,
    Pipeline-Anchor-BubbleEntry). Without it every one of them was structurally
    UNPINNABLE: `resolve_batch_tally_pin` read category=None, `statically_checkable`
    went False, and `CommittedBatchTallySourceSyncTests` rejected the spec with
    "pins a BATCH_COMPLETE line with no literal category=/scene=" - a message that
    blames the spec author for a limitation of this character class. The runtime
    side never had the gap: _BATCH_RE reads `category=(?P<category>\\S+)`, so a real
    hyphenated BATCH_COMPLETE line has always parsed correctly, and this only ever
    disagreed with it on the static-pin path.

    Widening is safe against mistaking a REGEX for a literal: `-` is a metacharacter
    only inside a character class, and `[` / `]` are still excluded, so `[A-Z]-x`
    stays non-literal and is reported as unpinned rather than silently read as the
    seven-character category "[A-Z]-x". The hyphen is written last so it is a literal
    member of the class rather than a range.
    """
    if tok is None:
        return None
    t = _PIN_TOKEN_TAIL_RE.sub("", tok)
    return t if re.fullmatch(r"[A-Za-z0-9_:-]+", t) else None


def resolve_batch_tally_pin(
    required_patterns: Sequence[str],
) -> Optional[BatchTallyPin]:
    """Merge the BATCH_COMPLETE tokens a spec pins across ALL of its required
    patterns, or None when no pattern names BATCH_COMPLETE.

    Merging rather than reading one pattern is deliberate: nothing in the spec
    schema says the six tokens arrive in one pattern, and a spec that splits them
    over two patterns is still fully pinned. First literal wins; a LATER pattern
    contradicting an earlier literal is reported by
    ``batch_tally_pin_mismatches`` rather than silently resolved, since two
    patterns pinning different totals can never both be met.

    SINGLE-CATEGORY SPECS ONLY. The merge is across every BATCH_COMPLETE pattern
    regardless of which category each one pins, which is right for a spec that
    drives one category and WRONG for a MULTI-category spec: there the first
    pattern's `total=` and the second pattern's `scene=` would be merged into one
    pin describing no line the runner ever prints. A multi-category spec must use
    ``resolve_batch_tally_pins_by_category`` (2026-09-07 amendment).
    """
    pats = [str(p) for p in (required_patterns or []) if "BATCH_COMPLETE" in str(p)]
    if not pats:
        return None
    vals: Dict[str, object] = {}
    for pat in pats:
        for name, conv in (("total", _pin_literal_int), ("passed", _pin_literal_int),
                           ("failed", _pin_literal_int), ("skipped", _pin_literal_int),
                           ("category", _pin_literal_word),
                           ("scene", _pin_literal_word)):
            got = conv(_pin_token(pat, name))
            if got is not None and vals.get(name) is None:
                vals[name] = got
    return BatchTallyPin(
        total=vals.get("total"), passed=vals.get("passed"),
        failed=vals.get("failed"), skipped=vals.get("skipped"),
        category=vals.get("category"), scene=vals.get("scene"),
        patterns=tuple(pats))


def resolve_batch_tally_pins_by_category(
    required_patterns: Sequence[str],
) -> Dict[str, BatchTallyPin]:
    """One ``BatchTallyPin`` per LITERAL ``category=`` token the contract pins.

    The multi-category counterpart of ``resolve_batch_tally_pin`` (2026-09-07
    amendment). Patterns are grouped by the literal category they name and each
    group is resolved on its OWN, so a constituent's pin is merged only from the
    patterns that describe that constituent's line.

    Excluded from the grouping, deliberately:

      - patterns that do not name BATCH_COMPLETE (they are satisfied by other log
        lines and pin no tally);
      - patterns whose ``category=`` is absent or is a REGEX rather than a literal
        (``_pin_literal_word`` answers None). Such a pattern belongs to no
        constituent, so it can neither create a group nor join one - which is what
        makes "constituent C is unpinned" a decidable statement rather than one a
        wildcard could quietly satisfy;
      - the AGGREGATE (``category=multi:<n>``). It is a real and useful pin - it is
        what run.py gates the whole run on - but its tally sums the constituents
        and corresponds to no single C# category, so it is out of scope for a
        per-category derivation exactly as ``BatchTallyPin.is_aggregate`` says.

    The returned dict is keyed by the category token as written. An empty dict
    means the contract pins no per-category line at all.
    """
    by_category: Dict[str, List[str]] = {}
    for raw in (required_patterns or []):
        pat = str(raw)
        if "BATCH_COMPLETE" not in pat:
            continue
        cat = _pin_literal_word(_pin_token(pat, "category"))
        if cat is None or _MULTI_CATEGORY_RE.match(cat) is not None:
            continue
        by_category.setdefault(cat, []).append(pat)
    out: Dict[str, BatchTallyPin] = {}
    for cat, pats in by_category.items():
        pin = resolve_batch_tally_pin(pats)
        if pin is not None:
            out[cat] = pin
    return out


def batch_tally_pin_mismatches(
    pin: BatchTallyPin, decls: Sequence[InGameTestDecl], isolated: bool = False,
) -> List[str]:
    """Every way ``pin`` contradicts the `[InGameTest]` attributes in ``decls``.

    Empty list = the pin still agrees with the source. Each message is written to
    be actionable on its own, because the developer who reads it is the one who
    just added a test to a category they may never have heard of.

    ``isolated`` must be the spec's OWN batch mode (``spec_batch_isolated``). It
    is not a cosmetic pass-through: an isolated spec over an all-batch-disabled
    category derives ``executable = 0`` under the ordinary model, so its perfectly
    correct ``passed=N`` pin would be rejected, and -- worse in the other
    direction -- a spec that DROPPED its isolated arg would keep validating
    against the isolated derivation and read as green while running nothing.
    """
    problems: List[str] = []
    if pin.is_aggregate:
        # A multi-category batch gates on the UNION line, whose total sums several
        # categories the pin does not enumerate. Understood and out of scope, so
        # empty rather than a complaint -- unlike the case below, where the pin
        # simply could not be read.
        return []
    if not pin.statically_checkable:
        return ["pin does not name a literal category= and scene=, so the tally "
                "cannot be cross-checked against the source: %s"
                % " | ".join(pin.patterns)]

    d = derive_batch_tally(decls, pin.category, pin.scene, isolated=isolated)
    if d.total == 0:
        problems.append(
            "no [InGameTest(Category = \"%s\")] method exists in the source: the "
            "category was renamed or its file was lost, and the batch this spec "
            "gates would run EMPTY" % pin.category)
        return problems

    if pin.total is not None and pin.total != d.total:
        problems.append(
            "pins total=%d but the source declares %d [InGameTest(Category = "
            "\"%s\")] method(s). BATCH_COMPLETE's total is "
            "allTests.Count(Status != NotRun) over the single RunCategory batch, "
            "so it counts filtered tests too. At scene=%s the source derives "
            "total=%d = %d scene-skipped + %d batch-skipped + %d executable. "
            "passed= and skipped= are NOT derivable and must be RE-MEASURED off a "
            "live run of this spec: run-time InGameAssert.Skip decides the split, "
            "so do not compute them from the derivation above."
            % (pin.total, d.total, pin.category, pin.scene, d.total,
               d.scene_skipped, d.batch_skipped, d.executable))

    if pin.skipped is not None and pin.skipped < d.attribute_skipped:
        problems.append(
            "pins skipped=%d but the attributes already force %d skip(s) at "
            "scene=%s: %d scene-ineligible (%s) + %d %s (%s). Run-time "
            "InGameAssert.Skip guards can only push skipped HIGHER, never lower."
            % (pin.skipped, d.attribute_skipped, pin.scene, d.scene_skipped,
               ", ".join(d.scene_skipped_members) or "-", d.batch_skipped,
               "neither AllowBatchExecution nor "
               "RestoreBatchFlightBaselineAfterExecution (isolated batch)"
               if isolated else "AllowBatchExecution=false",
               ", ".join(d.batch_skipped_members) or "-"))

    if pin.passed is not None and pin.failed is not None:
        executed = pin.passed + pin.failed
        if executed > d.executable:
            problems.append(
                "pins passed=%d failed=%d (%d executed) but only %d test(s) in "
                "%s are batch-eligible at scene=%s on the %s batch path, so that "
                "many can never run.%s"
                % (pin.passed, pin.failed, executed, d.executable, pin.category,
                   pin.scene, "ISOLATED" if isolated else "ordinary",
                   "" if isolated else
                   " If this category's tests are AllowBatchExecution=false but "
                   "RestoreBatchFlightBaselineAfterExecution=true, the spec needs "
                   "isolated = \"true\" on its RunTests step (R5)."))

    if None not in (pin.total, pin.passed, pin.failed, pin.skipped):
        summed = pin.passed + pin.failed + pin.skipped
        if summed != pin.total:
            problems.append(
                "pinned tally is not self-consistent: passed=%d + failed=%d + "
                "skipped=%d = %d, but total=%d. The runner recounts all three "
                "over the same `considered` set, so total == passed + failed + "
                "skipped always holds and this line can never match."
                % (pin.passed, pin.failed, pin.skipped, summed, pin.total))

    for pat in pin.patterns:
        for name, conv, got in (("total", _pin_literal_int, pin.total),
                                ("passed", _pin_literal_int, pin.passed),
                                ("failed", _pin_literal_int, pin.failed),
                                ("skipped", _pin_literal_int, pin.skipped),
                                ("category", _pin_literal_word, pin.category),
                                ("scene", _pin_literal_word, pin.scene)):
            here = conv(_pin_token(pat, name))
            if here is not None and got is not None and here != got:
                problems.append(
                    "two required patterns pin conflicting %s= (%s vs %s); no "
                    "single BATCH_COMPLETE line can satisfy both"
                    % (name, got, here))
    return problems


# The terminal RED token is the LAST token on the [Analyzer] header line and the
# SOLE gate source (baseline doc). Anchored at end-of-line so a save leaf that
# literally contains "RED=0" earlier in the header can never spoof the gate.
_RED_RE = re.compile(r"\bRED=(\d+)\s*$")


def parse_analysis_red_token(analysis_txt: str) -> Optional[int]:
    """Read the terminal ``RED=<0|1>`` gate token from a ``.analysis.txt`` body.

    Scans for the ``[Analyzer]`` header line and returns the int value of its
    trailing ``RED=`` token (anchored end-of-line, never an earlier literal).
    Returns None when the header or the trailing RED token is ABSENT -- an absent
    gate token must NEVER read as RED=0 (design edge 12: the most dangerous
    silent pass); the caller treats None as an analyzer TOOLING failure.
    """
    if not analysis_txt:
        return None
    for line in analysis_txt.splitlines():
        if not line.startswith("[Analyzer]"):
            continue
        m = _RED_RE.search(line.rstrip())
        if m:
            return int(m.group(1))
        return None
    return None


@dataclass(frozen=True)
class AnalysisFinding:
    rule_id: str
    level: str  # FAIL | WARN | STALE | INFO
    target: str
    baselined: bool


@dataclass(frozen=True)
class AnalysisJson:
    fail_non_baselined: int
    stale_non_baselined: int
    findings: Tuple[AnalysisFinding, ...]

    def non_baseline_fail_findings(self) -> List[AnalysisFinding]:
        """FAIL findings whose rule id is NOT a ``BASELINE-*`` meta-finding and
        that are not baselined -- the REAL Parsek-defect FAILs (design S2)."""
        return [
            f for f in self.findings
            if f.level == "FAIL" and not f.baselined
            and not (f.rule_id or "").startswith(BASELINE_RULE_PREFIX)
        ]

    def baseline_fail_findings(self) -> List[AnalysisFinding]:
        """Non-baselined FAIL findings that ARE ``BASELINE-*`` meta-findings
        (fixture-authoring FAILs, e.g. BASELINE-FORBIDDEN, design S2)."""
        return [
            f for f in self.findings
            if f.level == "FAIL" and not f.baselined
            and (f.rule_id or "").startswith(BASELINE_RULE_PREFIX)
        ]


def parse_analysis_json(analysis_json: str) -> Optional[AnalysisJson]:
    """Read the fail/stale split + findings list from a ``.analysis.json`` body.

    The FAIL-vs-STALE SUBCLASSIFICATION of a RED=1 comes from HERE, never from
    the txt header (design S1): ``counts.failNonBaselined`` and
    ``counts.staleNonBaselined`` are JSON-only fields. Also lifts the findings
    list (rule id + level + baselined) so the harness can apply the BASELINE-*
    precedence (S2). Accepts a JSON string or an already-parsed dict. Returns
    None on a parse failure (the caller treats it as an analyzer tooling error).
    """
    if analysis_json is None:
        return None
    if isinstance(analysis_json, dict):
        obj = analysis_json
    else:
        try:
            obj = json.loads(analysis_json)
        except (ValueError, TypeError):
            return None
    if not isinstance(obj, dict):
        return None
    counts = obj.get("counts", {}) or {}
    findings: List[AnalysisFinding] = []
    for f in obj.get("findings", []) or []:
        if not isinstance(f, dict):
            continue
        findings.append(AnalysisFinding(
            rule_id=str(f.get("ruleId", "")),
            level=str(f.get("level", "")),
            target=str(f.get("target", "")),
            baselined=bool(f.get("baselined", False)),
        ))
    try:
        fnb = int(counts.get("failNonBaselined", 0))
        snb = int(counts.get("staleNonBaselined", 0))
    except (TypeError, ValueError):
        return None
    return AnalysisJson(fnb, snb, tuple(findings))


# A results-file FAILURE row is "    FAIL  <name> (...)". The ALL-RESULTS block
# uses the padded status "FAILED" -- a \bFAIL\b word boundary matches "FAIL" but
# NOT "FAILED" (E is a word char, so no boundary after the L), so this counts
# each failing row from the FAILURES block once and never double-counts the
# per-scene status rows.
_RESULTS_FAIL_RE = re.compile(r"^\s*FAIL\b")


def parse_results_failures(results_txt: str) -> int:
    """Count FAIL rows in a ``parsek-test-results.txt`` body (design verifier 5).

    Matches the ``FAILURES (grouped by scene)`` block's ``FAIL  <name>`` rows
    and deliberately does NOT match the ALL-RESULTS block's ``FAILED`` status
    rows (the ``\\bFAIL\\b`` boundary excludes ``FAILED``). Cross-checked by the
    caller against the BATCH_COMPLETE ``failed=`` count; a disagreement is itself
    a PARSEK-FAIL (the runner's own accounting is inconsistent).
    """
    if not results_txt:
        return 0
    count = 0
    for line in results_txt.splitlines():
        if _RESULTS_FAIL_RE.match(line):
            count += 1
    return count


def _parse_response_line(line: str) -> Optional[Dict[str, str]]:
    """Parse one seam response line ``id=.. cmd=.. verdict=.. seq=.. ...`` into a
    key->value dict. Returns None if it lacks the reserved id/cmd/verdict keys
    (a non-terminal / malformed line). Values stay percent-encoded (raw); the
    harness only decides on the un-encoded id/cmd/verdict tokens."""
    if not line or "=" not in line:
        return None
    fields: Dict[str, str] = {}
    for tok in line.split():
        if "=" not in tok:
            continue
        k, _, v = tok.partition("=")
        if k and k not in fields:
            fields[k] = v
    if "id" not in fields or "cmd" not in fields or "verdict" not in fields:
        return None
    return fields


# ---------------------------------------------------------------------------
# Seam poll schedule + incremental response tail (HARNESS-OVERHEAD).
#
# The addon pumps the command file EVERY FRAME, so a synchronous verb answers within
# a frame or two of the write. A flat 0.25 s poll therefore charged nearly every step
# a ~0.2 s floor: 47,280 of 48,203 measured seam gaps were 0.6 s or less (median
# 0.25 s), about 13.7 s per run. The schedule polls fast for a short window after each
# command write and then falls back to the old cadence, so a deferred verb that parks
# for minutes (RunTests, LoadGame) costs no more reads than it did before.
# ---------------------------------------------------------------------------

SEAM_FAST_POLL_SECONDS = 0.025
SEAM_FAST_POLL_WINDOW_SECONDS = 2.0
SEAM_SLOW_POLL_SECONDS = 0.25


def seam_poll_interval(seconds_since_write: Optional[float]) -> float:
    """Sleep before the next response read, given the time since this step's command
    line was written. Fast inside ``SEAM_FAST_POLL_WINDOW_SECONDS``, the old 0.25 s
    cadence after it. A missing or non-finite elapsed reads as the slow cadence (the
    pre-schedule behaviour), never as a spin; a NEGATIVE elapsed (a clock that stepped
    backwards) is treated as just-written, because the write certainly happened."""
    if seconds_since_write is None:
        return SEAM_SLOW_POLL_SECONDS
    try:
        elapsed = float(seconds_since_write)
    except (TypeError, ValueError):
        return SEAM_SLOW_POLL_SECONDS
    if not math.isfinite(elapsed):
        return SEAM_SLOW_POLL_SECONDS
    if elapsed < SEAM_FAST_POLL_WINDOW_SECONDS:
        return SEAM_FAST_POLL_SECONDS
    return SEAM_SLOW_POLL_SECONDS


def _response_text_lines(raw: bytes) -> List[str]:
    """Decode a response-file byte run the way run.py's whole-file reader always did
    (utf-8, errors=replace, universal newlines, blank lines dropped)."""
    text = raw.decode("utf-8", errors="replace").replace("\r\n", "\n").replace("\r", "\n")
    return [line for line in text.split("\n") if line.strip()]


def split_complete_response_lines(carry: bytes, chunk: bytes) -> Tuple[List[str], bytes]:
    """Fold newly read bytes into the response tail.

    Returns ``(complete_lines, new_carry)``: every newline-terminated line in
    ``carry + chunk``, decoded, plus the torn trailing fragment (bytes after the last
    ``\\n``) to prepend to the next read. The same whole-line rule the addon applies to
    the command file (TestCommandChannelIo.WholeLineByteCount), and the seam design's
    response contract: the file is append-only within a run and a torn trailing line
    was never durably written, so it is not a response yet. Cutting at a ``\\n`` byte
    never splits a UTF-8 sequence (0x0A cannot occur inside one), so a chunked decode
    equals the whole-file decode."""
    data = (carry or b"") + (chunk or b"")
    cut = data.rfind(b"\n")
    if cut < 0:
        return [], data
    return _response_text_lines(data[:cut + 1]), data[cut + 1:]


def torn_response_tail_lines(carry: bytes) -> List[str]:
    """The torn trailing fragment as the whole-file reader would have returned it, so a
    reader of ``result.response_lines`` keeps seeing exactly what it saw before. Never
    consulted for a terminal verdict: a half-written line is not a response."""
    if not carry:
        return []
    return _response_text_lines(carry)


def response_tail_restarted(offset: int, size: int) -> bool:
    """True when the response file is now SHORTER than the bytes already consumed:
    it was truncated or replaced (the harness truncates the channel files when it
    stages a fresh run). The tail must then restart from byte 0 rather than read past
    the end of a different file."""
    return size < offset


# ---------------------------------------------------------------------------
# Verifier build-once (HARNESS-OVERHEAD). analyze-recordings.ps1 and
# validate-ksp-log.ps1 each run `dotnet test`, whose build check of Parsek.Tests cost
# about 9.4 s and 7.3 s per run. run.py builds the test assembly ONCE at selection
# start and then passes -NoBuild to both scripts and to the seed analyzer (the
# injector has always run --no-build). A failed or timed-out build refuses the WHOLE
# selection pre-boot: running the verifiers against whatever assembly happens to be
# on disk would judge a flight with stale rules and say nothing.
# ---------------------------------------------------------------------------

TESTS_BUILD_INVALID_SUBKIND = "tooling-build"


@dataclass(frozen=True)
class TestsPrebuildDecision:
    ok: bool
    reason: str


def classify_tests_prebuild(exit_code: Optional[int], timed_out: bool,
                            assembly_present: bool) -> TestsPrebuildDecision:
    """Decide whether the selection-start ``dotnet build`` of Parsek.Tests may stand
    behind every later ``-NoBuild`` verifier run. Fail-closed on every leg: a timeout,
    a nonzero exit, or a zero exit that left no test assembly (the one shape in which
    ``-NoBuild`` would run NOTHING, the injector's measured fail-open) all refuse."""
    if timed_out:
        return TestsPrebuildDecision(False, "Parsek.Tests build timed out")
    if exit_code != 0:
        return TestsPrebuildDecision(False, "Parsek.Tests build failed (exit=%s)" % exit_code)
    if not assembly_present:
        return TestsPrebuildDecision(
            False, "Parsek.Tests build exited 0 but left no Parsek.Tests.dll")
    return TestsPrebuildDecision(True, "")


def verifiers_may_overlap(tests_prebuilt: bool) -> bool:
    """The analyzer and the log validation may run CONCURRENTLY only when both pass
    -NoBuild. Each is a `dotnet test` over the same Parsek.Tests project; without
    -NoBuild both would build it at once and race on its obj/ and bin/ outputs. With it
    they share nothing: separate processes and environments, the analyzer writes only
    under the produced save's analysis/ dir, and the log validation only reads
    KSP.log."""
    return bool(tests_prebuilt)


# ---------------------------------------------------------------------------
# Response-stream evaluation (design "Driving the seam" / evaluate_response_stream).
# ---------------------------------------------------------------------------


@dataclass(frozen=True)
class StepOutcome:
    step_id: str
    cmd: str
    expect: str
    verdict: Optional[str]  # observed; None when no response line for this id
    found: bool
    met: bool
    # The seam response line's `msg=` token (percent-encoded, as it appears on the
    # wire) or "" when absent. Carries the M-C1 verb-refusal reason prefix
    # (refly-gate / unknown-rp / no-live-dialog / career-not-ready / backward-jump ...)
    # the driver-stage subkind mapping reads (classify_seam_refusal_subkind).
    msg: str = ""


@dataclass(frozen=True)
class ResponseEvaluation:
    steps: Tuple[StepOutcome, ...]
    all_expected_met: bool
    first_unmet: Optional[StepOutcome]
    duplicate_ids: Tuple[str, ...]


def evaluate_response_stream(
    response_lines: Sequence[str], expected_steps: Sequence[Dict]
) -> ResponseEvaluation:
    """Match observed seam verdicts against each expected step's ``expect``.

    ``response_lines`` is the raw tail of ``parsek-test-responses.txt``;
    ``expected_steps`` is the driver's ordered steps, each a dict carrying
    ``id`` (the harness-assigned monotonic id, e.g. "0001"), ``cmd`` and
    ``expect``. Two contract points (design):
      - DEDUPE by id keeping the FIRST terminal line: an M-A2 crash-recovery
        rewrite re-emits a byte-equivalent terminal line, and first-wins matches
        the seam's own orchestrator contract, so a rewrite is NOT a second
        outcome (design edge 20).
      - A step whose observed verdict != its ``expect`` (or that has no response
        line at all) is UNMET and marks the driver stage failed at that step.
    """
    observed: Dict[str, str] = {}
    observed_msg: Dict[str, str] = {}
    duplicate_ids: List[str] = []
    for line in response_lines:
        parsed = _parse_response_line(line)
        if parsed is None:
            continue
        rid = parsed["id"]
        if rid in observed:
            duplicate_ids.append(rid)  # first-wins; the rewrite is ignored
            continue
        observed[rid] = parsed["verdict"]
        observed_msg[rid] = parsed.get("msg", "")

    outcomes: List[StepOutcome] = []
    first_unmet: Optional[StepOutcome] = None
    for step in expected_steps:
        sid = str(step.get("id"))
        cmd = str(step.get("cmd", ""))
        expect = str(step.get("expect", "OK"))
        verdict = observed.get(sid)
        found = verdict is not None
        met = found and verdict == expect
        outcome = StepOutcome(sid, cmd, expect, verdict, found, met,
                              msg=observed_msg.get(sid, ""))
        outcomes.append(outcome)
        if not met and first_unmet is None:
            first_unmet = outcome

    all_met = all(o.met for o in outcomes) if outcomes else False
    # dedupe preserving order for a stable, testable list
    seen: set = set()
    uniq_dups: List[str] = []
    for d in duplicate_ids:
        if d not in seen:
            seen.add(d)
            uniq_dups.append(d)
    return ResponseEvaluation(tuple(outcomes), all_met, first_unmet, tuple(uniq_dups))


# ---------------------------------------------------------------------------
# Shared craft overlay (harness/fixtures/shared-ships.toml). Pure.
# ---------------------------------------------------------------------------

# A save fixture's craft must sit at `<save>/Ships/VAB/<name>.craft`, because that
# is what kRPC's `SpaceCenter.launch_vessel("VAB", <name>, ...)` resolves against.
# Satisfying that with a physical copy per save cost 180,799 duplicated lines over
# 27 files (twelve byte-identical `Kerbal X.craft`), and every copy was its own
# drift risk -- `build_dd1_craft.py` had grown a three-path gate to chase them.
# One library copy under `fixtures/ships/` is now overlaid into the staged save
# per `shared-ships.toml`. The manifest's rationale and invariants live in that
# file's header; the enforcement lives in test_hlib's SharedShipsManifestTests.
SHARED_SHIPS_DIRNAME = "ships"
SHARED_SHIPS_MANIFEST_NAME = "shared-ships.toml"
# Where the overlay lands inside a staged save, as path SEGMENTS (the shell joins
# them with its own os.sep). KSP reads craft from the save's VAB subdirectory.
SHARED_SHIPS_DEST_SEGMENTS = ("Ships", "VAB")
SHARED_SHIP_SUFFIX = ".craft"

# Ship names become filename leaves under fixtures/ships/ AND under the staged
# save, so they take filename discipline: alphanumerics, dash, underscore, space
# and DOT. `\Z` not `$`, because Python's `$` also matches before a trailing
# newline -- `re.match(r"^[A-Za-z0-9 ]+$", "Kerbal X\n")` succeeds, and a name is
# a path component where that is never wanted.
#
# Dots are ALLOWED, unlike `_SAVE_NAME_RE`'s stance for runSaveName, because real
# KSP craft names carry them ("Mk1-3 Pod v2.1") and a blanket exclusion would
# reject a perfectly good library craft while blaming its name. The traversal
# tokens dots exist to smuggle are rejected explicitly instead, by
# `_is_safe_ship_name`: no name that is "." or "..", starts with a dot, or
# contains "..". That is a strictly smaller hole than the character class was
# hiding, and it is the part that actually matters.
_SHIP_NAME_RE = re.compile(r"^[A-Za-z0-9 ._-]+\Z")


def _is_safe_ship_name(ship: str) -> bool:
    """True when ``ship`` is safe to use as a path component (pure).

    Character class plus the explicit dotted-token rejections; see `_SHIP_NAME_RE`.
    A ship still has to exist in the library before anything is written, so this is
    defence in depth rather than the only gate."""
    if not ship or not _SHIP_NAME_RE.match(ship):
        return False
    if ship in (".", "..") or ship.startswith(".") or ".." in ship:
        return False
    return True


@dataclass(frozen=True)
class SharedShipOverlay:
    """Plan for one staged save: which library craft to copy where.

    ``entries`` are ``(library_leaf, dest_leaf)`` basename pairs -- the shell joins
    the first under ``fixtures/ships/`` and the second under
    ``<staged-save>/Ships/VAB/``. ``errors`` non-empty means DO NOT STAGE: the
    fixture tree and the manifest disagree, and staging anyway would boot a save
    whose `launch_vessel` cannot resolve its craft (a driver-INVALID discovered
    minutes later, after a full KSP boot, instead of pre-boot with the cause named).

    When ``errors`` is non-empty ``entries`` is PARTIAL, not empty: the rows that
    did resolve are still listed, for the diagnostic. Gate on ``errors``, never on
    ``entries`` being empty -- an unlisted save legitimately plans zero entries.
    """
    entries: Tuple[Tuple[str, str], ...]
    errors: Tuple[str, ...]


def parse_shared_ships_manifest(manifest: Optional[Dict]) -> Dict[str, Tuple[str, ...]]:
    """Normalize the parsed `shared-ships.toml` into ``{save: (ship, ...)}`` (pure).

    Accepts the whole parsed document (with its ``[ships]`` table) or the table
    itself, so a caller that already descended does not have to care. A malformed
    body yields ``{}`` rather than raising: the callers below turn an unresolved
    save into a NAMED error, which is a better failure than a traceback out of
    staging. Non-string ship entries are dropped here and re-reported as errors by
    ``plan_shared_ship_overlay`` (via the name check) so there is exactly one place
    that decides what a bad name looks like.
    """
    if not isinstance(manifest, dict):
        return {}
    table = manifest.get("ships") if isinstance(manifest.get("ships"), dict) else manifest
    out: Dict[str, Tuple[str, ...]] = {}
    for save, ships in table.items():
        if not isinstance(save, str) or not isinstance(ships, (list, tuple)):
            continue
        out[save] = tuple(s for s in ships if isinstance(s, str))
    return out


def plan_shared_ship_overlay(run_save_name: str,
                             manifest: Dict[str, Tuple[str, ...]],
                             library_ships: Iterable[str],
                             existing_vab_files: Iterable[str]) -> SharedShipOverlay:
    """Resolve the craft overlay for one staged save (pure).

    ``library_ships`` are the ship names present in `fixtures/ships/` (basenames
    minus `.craft`); ``existing_vab_files`` are the basenames the template's own
    `Ships/VAB/` already carries after the copytree. A save absent from the
    manifest overlays nothing and is NOT an error -- most fixtures (the fresh-*
    KSC templates, gloops-airshow's own `Auto-Saved Ship.craft`) need no shared
    craft at all.

    Three conditions are errors, all of them fixture-tree defects rather than
    spec defects, and all caught before a KSP boot:
      * a declared ship missing from the library (the manifest outlived the file);
      * a name outside `_SHIP_NAME_RE` (traversal / empty);
      * a declared ship the save ALSO carries physically -- ambiguous, and the
        signal that the dedup regressed, so it fails loudly instead of letting
        an overlay silently overwrite a divergent committed copy.
    """
    lib = set(library_ships)
    present_lower = set(f.lower() for f in existing_vab_files)
    entries: List[Tuple[str, str]] = []
    errors: List[str] = []
    seen: Set[str] = set()
    for ship in manifest.get(run_save_name, ()):  # declaration order is the copy order
        if ship in seen:
            continue
        seen.add(ship)
        if not _is_safe_ship_name(ship):
            errors.append("shared-ships[%s]: ship name %r not filename-safe "
                          "(alphanumerics, dash, underscore, space, dot; no leading "
                          "dot and no '..')" % (run_save_name, ship))
            continue
        leaf = ship + SHARED_SHIP_SUFFIX
        if ship not in lib:
            errors.append("shared-ships[%s]: %r not in the ship library "
                          "(expected fixtures/%s/%s)"
                          % (run_save_name, ship, SHARED_SHIPS_DIRNAME, leaf))
            continue
        # Case-insensitive, because Windows and macOS filesystems are: a committed
        # `kerbal x.craft` beside a declared `Kerbal X` is the same collision, and
        # overwriting it silently is what this branch exists to prevent.
        if leaf.lower() in present_lower:
            errors.append("shared-ships[%s]: %r is declared shared AND committed under "
                          "the fixture's own Ships/VAB -- remove one (the shared-library "
                          "copy is canonical)" % (run_save_name, ship))
            continue
        entries.append((leaf, leaf))
    return SharedShipOverlay(tuple(entries), tuple(errors))


def validate_shared_ships_manifest(manifest: Dict[str, Tuple[str, ...]],
                                   library_ships: Iterable[str],
                                   known_saves: Iterable[str]) -> Tuple[str, ...]:
    """Repo-level manifest invariants (pure); the guard test's decision half.

    Beyond the per-save resolution above this checks the two whole-tree
    properties: every save named here exists as a fixture directory (a renamed or
    deleted fixture leaves a row that resolves for nobody), and every library ship
    has at least TWO consumers. The second is what keeps the library honest -- a
    craft used once belongs in the fixture that uses it, where it is visible beside
    the save it serves rather than indirected through a manifest row for nothing.
    """
    lib = set(library_ships)
    saves = set(known_saves)
    errors: List[str] = []
    consumers: Dict[str, int] = {ship: 0 for ship in lib}
    for save in sorted(manifest):
        if save not in saves:
            errors.append("shared-ships: %r is not a fixture directory under "
                          "fixtures/saves/" % (save,))
        for ship in manifest[save]:
            if ship in consumers:
                consumers[ship] += 1
            elif not _is_safe_ship_name(ship):
                errors.append("shared-ships[%s]: ship name %r not filename-safe" % (save, ship))
            else:
                errors.append("shared-ships[%s]: %r not in the ship library" % (save, ship))
    for ship in sorted(consumers):
        if consumers[ship] == 0:
            errors.append("shared-ships: library craft %r has no consumer -- delete it or "
                          "move it back into the one fixture that needs it" % (ship,))
        elif consumers[ship] == 1:
            errors.append("shared-ships: library craft %r has ONE consumer -- a craft used "
                          "once belongs in that fixture's own Ships/VAB, not the library"
                          % (ship,))
    return tuple(errors)


# ---------------------------------------------------------------------------
# Spec validation (design Spec-validation rules / validate_spec). Pure.
# ---------------------------------------------------------------------------


@dataclass(frozen=True)
class SpecValidation:
    ok: bool
    errors: Tuple[str, ...]
    warnings: Tuple[str, ...]


_ID_RE = re.compile(r"^[A-Za-z0-9][A-Za-z0-9._-]*$")

# runSaveName (the saveTemplate leaf) becomes a filesystem directory name the
# shell rmtree's + copytree's, so it gets RecordingPaths-style ID discipline:
# alphanumerics, dash, underscore, space ONLY. Dots are deliberately EXCLUDED so
# "."/".." (and any dotted traversal token) cannot pass; the "+" rejects "".
_SAVE_NAME_RE = re.compile(r"^[A-Za-z0-9 _-]+$")


def _leaf_of(path: str) -> str:
    """Basename of a forward/back-slash path (the saveTemplate leaf = runSaveName)."""
    norm = (path or "").replace("\\", "/").rstrip("/")
    return norm.rsplit("/", 1)[-1] if norm else ""


def _registry_values(registry: Dict, dimension: str) -> Optional[List[str]]:
    table = registry.get(dimension)
    if not isinstance(table, dict):
        return None
    vals = table.get("values")
    if not isinstance(vals, list):
        return None
    return [str(v) for v in vals]


# A mission ref (design [driver].mission) becomes a `harness/missions/<mission>.py`
# filename leaf, so it gets filename discipline: alphanumerics, dash, underscore
# ONLY. Dots are EXCLUDED so "."/".." (and any dotted traversal token) cannot pass;
# the "+" rejects "". Mirrors _SAVE_NAME_RE's stance for the same reason.
_MISSION_RE = re.compile(r"^[A-Za-z0-9_][A-Za-z0-9_-]*$")


# The CLOSED set of `type` spellings a mission schema's `[params.<name>]` table may
# declare -- exactly the ones `_check_param_type`'s dispatch below understands. Named
# here rather than left implicit in the chain's literals for two reasons:
#
#   1. It is LOAD-BEARING. A schema that declares anything else (the real case:
#      `type = "boolean"`, which shipped in three committed schemas) used to fall
#      through the whole if/elif chain and return no errors -- a declaration that
#      validates ANY value, which is worse than no declaration because it LOOKS
#      checked. `_check_param_type` now gates on this set FIRST, so an unknown
#      spelling rejects loudly instead of silently checking nothing.
#   2. It is the SINGLE source the guard sweep reads. `test_hlib`'s
#      MissionSchemaDeclaredTypeTests walks every harness/missions/*.schema.toml and
#      asserts each declared type is in HERE, rather than carrying a second copy of
#      the list that could drift; a companion cell pins this tuple against the
#      dispatch chain's own literals so neither half can gain a spelling alone.
MISSION_PARAM_TYPES = ("float", "int", "number", "window", "list", "string", "bool")


def _check_param_type(name: str, value, decl: Dict) -> List[str]:
    """Type/range check one declared missionParam value against its schema entry
    (pure). ``decl`` is the mission schema's per-param table
    ``{"type": "<t>", "min": <num?>, "max": <num?>, "values": [<str>...]}``; only the
    declared facets are enforced, and ``values`` is honoured for ``list`` and
    ``string`` only (a closed vocabulary, checked at ADMIT - see the list arm). bool is rejected where a number is declared (Python ``bool`` is an
    ``int`` subclass, so an unguarded numeric check would silently accept True/False
    as 1/0). The declared ``type`` must be one of ``MISSION_PARAM_TYPES``; an unknown
    spelling rejects the DECLARATION rather than falling through unchecked."""
    errs: List[str] = []
    ptype = decl.get("type")
    if ptype not in MISSION_PARAM_TYPES:
        # Reject the declaration, not the value: a spelling the dispatch below does
        # not understand checks NOTHING, and silently checking nothing is exactly the
        # failure this guards. Names the accepted set so the fix is the error message.
        return ["missionParams.%s: schema declares unknown type %r (accepted: %s)"
                % (name, ptype, ", ".join(MISSION_PARAM_TYPES))]
    lo, hi = decl.get("min"), decl.get("max")
    if ptype in ("float", "int", "number"):
        if isinstance(value, bool) or not isinstance(value, (int, float)):
            errs.append("missionParams.%s: expected %s, got %r" % (name, ptype, value))
            return errs
        if ptype == "int" and not isinstance(value, int):
            errs.append("missionParams.%s: expected int, got %r" % (name, value))
        if isinstance(lo, (int, float)) and value < lo:
            errs.append("missionParams.%s: %r < min %r" % (name, value, lo))
        if isinstance(hi, (int, float)) and value > hi:
            errs.append("missionParams.%s: %r > max %r" % (name, value, hi))
    elif ptype == "window":
        if not (isinstance(value, dict)
                and isinstance(value.get("min"), (int, float))
                and isinstance(value.get("max"), (int, float))):
            errs.append("missionParams.%s: expected a window {min,max}, got %r" % (name, value))
        # min <= max is enforced structurally by _validate_mission_params below.
    elif ptype == "list":
        if not isinstance(value, (list, tuple)):
            errs.append("missionParams.%s: expected a list, got %r" % (name, value))
        elif isinstance(decl.get("values"), (list, tuple)) and decl["values"]:
            # OPTIONAL CLOSED VOCABULARY for a list param, checked at ADMIT.
            #
            # WHY IT EXISTS, from a measured near-miss: `partSweepSteps` members were
            # validated only by the phase machine's own COAST gate, which runs AFTER
            # the ascent. A single typo therefore passed admission, burned a whole
            # flight to the top of the coast, and only then failed closed as an
            # autopilot flake - which the retry policy would then fly AGAIN. A
            # closed-vocabulary list is exactly the kind of spec error that must die
            # at admission, before a KSP process is started.
            allowed = [str(v) for v in decl["values"]]
            bad = [str(v) for v in value if str(v) not in allowed]
            if bad:
                errs.append(
                    "missionParams.%s: unknown value(s) %s; allowed: %s"
                    % (name, ",".join(bad), ",".join(allowed)))
    elif ptype == "string":
        if not isinstance(value, str):
            errs.append("missionParams.%s: expected a string, got %r" % (name, value))
        elif isinstance(decl.get("values"), (list, tuple)) and decl["values"]:
            # The same OPTIONAL CLOSED VOCABULARY as the list arm, for a string
            # param that is an enum (science_bench_recover's recoverCreditPool): a
            # typo'd member must die at ADMIT rather than silently select a default.
            allowed = [str(v) for v in decl["values"]]
            if value not in allowed:
                errs.append(
                    "missionParams.%s: unknown value %s; allowed: %s"
                    % (name, value, ",".join(allowed)))
    elif ptype == "bool":
        if not isinstance(value, bool):
            errs.append("missionParams.%s: expected a bool, got %r" % (name, value))
    return errs


def _validate_mission_params(params: Dict, schema: Optional[Dict]) -> List[str]:
    """Validate a ``missionParams`` block (design "Spec-validation rules").

    PURE / SHELL split: the mission's declared param schema lives in
    ``harness/missions/<mission>.schema.toml`` and is parsed SHELL-SIDE (I/O), then
    injected here as ``schema``. When ``schema`` is None ONLY the schema-INDEPENDENT
    structural check runs -- every window-shaped value (a table carrying ``min`` and
    ``max``) must have ``min <= max``. When a schema IS provided, its ``params``
    declaration additionally drives required-key presence and per-value type/range
    checks. A missing required param or a window with ``min > max`` -> reject.

    Declared-schema shape (parsed shell-side):
        {"params": {"<name>": {"required": bool, "type": "<t>",
                                "min": <num?>, "max": <num?>}}}
    where ``<t>`` in {float, int, number, window, list, string, bool}; a ``window``
    param value is a table ``{"min": <num>, "max": <num>}``.
    """
    errs: List[str] = []
    params = params or {}
    # Structural (schema-independent): any window-shaped value must be min <= max.
    for pname, val in params.items():
        if isinstance(val, dict) and "min" in val and "max" in val:
            lo, hi = val.get("min"), val.get("max")
            if isinstance(lo, (int, float)) and isinstance(hi, (int, float)) and lo > hi:
                errs.append("missionParams.%s: window min %r > max %r (ill-formed)" % (pname, lo, hi))
    if schema is None:
        return errs
    declared = (schema.get("params", {}) or {}) if isinstance(schema, dict) else {}
    for pname, decl in declared.items():
        decl = decl or {}
        present = pname in params
        if bool(decl.get("required", False)) and not present:
            errs.append("missionParams.%s: required param missing" % (pname,))
            continue
        if present:
            errs.extend(_check_param_type(pname, params[pname], decl))
    return errs


RECORDINGS_COUNT_KEYS = ("min", "max")


def validate_recordings_count_spec(count_spec: Any) -> List[str]:
    """Shape errors for ``[expectations.recordings] count``. Absent (None) is fine; a
    declared count must be a table with only ``min`` / ``max``, each a non-negative
    int, and ``min <= max`` when both are set. An exact pin is ``{ min = N, max = N }``.
    Pure."""
    if count_spec is None:
        return []
    prefix = "expectations.recordings.count: "
    if not isinstance(count_spec, dict):
        return [prefix + "%r must be a { min = N, max = M } window (an exact pin is "
                "{ min = N, max = N }); a bare value is never evaluated" % (count_spec,)]
    errors: List[str] = []
    unknown = sorted(k for k in count_spec if k not in RECORDINGS_COUNT_KEYS)
    if unknown:
        errors.append(prefix + "unknown key(s) %s (only min / max)" % (unknown,))
    if not any(k in count_spec for k in RECORDINGS_COUNT_KEYS):
        errors.append(prefix + "declares neither min nor max")
    for key in RECORDINGS_COUNT_KEYS:
        if key not in count_spec:
            continue
        value = count_spec[key]
        if isinstance(value, bool) or not isinstance(value, int) or value < 0:
            errors.append(prefix + "%s = %r must be a non-negative int" % (key, value))
    cmin, cmax = count_spec.get("min"), count_spec.get("max")
    if (isinstance(cmin, int) and isinstance(cmax, int)
            and not isinstance(cmin, bool) and not isinstance(cmax, bool) and cmin > cmax):
        errors.append(prefix + "min %d > max %d" % (cmin, cmax))
    return errors


def validate_spec(spec: Dict, registry: Dict, bug_ids: Optional[Sequence[str]] = None,
                  mission_schemas: Optional[Dict] = None) -> SpecValidation:
    """Validate a parsed scenario spec against the design rules + the registry.

    Returns every failing rule (not just the first) so a spec author sees the
    whole problem set. Hard errors fail the spec (recorded INVALID-SPEC, KSP
    never launched); an unresolvable ``expectedFail.bugId`` is a WARNING only
    (a scenario may land just ahead of its todo-doc row, design).
    ``bug_ids`` is the injected set of resolvable todo-doc bug ids (I/O-free).

    M-B1 autopilot (design "Spec-validation rules for kind = autopilot"): a
    ``kind = "autopilot"`` spec is a SUPERSET of the seam driver -- the seam-step
    rules above still apply to its ``cmd``-kind steps, and it ADDS a mission ref,
    a ``missionParams`` block, and exactly one ``mission``-kind handoff step.
    ``mission_schemas`` is the injected registry of parsed
    ``harness/missions/<mission>.schema.toml`` bodies (mission name -> schema
    dict); it is the PURE half of the mission-ref / param check. SHELL-SIDE (I/O,
    NOT here): confirming the mission ``.py`` resolves on disk and reading the
    schema toml. When ``mission_schemas`` is None the mission-existence /
    declared-schema content checks are DEFERRED to the shell (only the
    structural mission-step / window checks run); when provided, an unknown
    mission and a param that violates its declared schema reject.
    """
    errors: List[str] = []
    warnings: List[str] = []

    schema = spec.get("schema")
    if schema != SCHEMA_VERSION:
        errors.append("schema: expected %d got %r" % (SCHEMA_VERSION, schema))

    sid = spec.get("id")
    if not isinstance(sid, str) or not sid or not _ID_RE.match(sid):
        errors.append("id: missing or not filename-safe: %r" % (sid,))

    tier = spec.get("tier")
    if tier not in TIERS:
        errors.append("tier: %r not in %s" % (tier, list(TIERS)))

    profile = spec.get("instanceProfile")
    if profile not in INSTANCE_PROFILES:
        errors.append("instanceProfile: %r not in %s" % (profile, list(INSTANCE_PROFILES)))

    fixture = spec.get("fixture", {}) or {}
    save_template = fixture.get("saveTemplate", "")
    run_save_name = _leaf_of(save_template)
    # The saveTemplate leaf IS runSaveName, staged as a directory the shell
    # rmtree's + copytree's. Reject anything that is not filename-safe (empty,
    # ".", "..", or a name outside [alnum dash underscore space]) so a spec can
    # never point staging at "saves/.." (an rmtree escape); the shell keeps a
    # belt-and-braces realpath-containment assert too (S1). Also reject an ABSOLUTE
    # saveTemplate: it is joined under harness/ as a relative fixture path, and an
    # absolute value would make the copytree source arbitrary.
    _tmpl_norm = (save_template or "").replace("\\", "/")
    _is_absoluteish = (
        _os.path.isabs(save_template)
        or _tmpl_norm.startswith("/")                        # POSIX-root / UNC-ish
        or (len(_tmpl_norm) >= 2 and _tmpl_norm[1] == ":"))  # drive-letter (C:/...)
    if _is_absoluteish:
        errors.append(
            "fixture.saveTemplate: %r must be a relative fixture path under harness/ "
            "(absolute path rejected)" % (save_template,))
    if not run_save_name or run_save_name in (".", "..") or not _SAVE_NAME_RE.match(run_save_name):
        errors.append(
            "fixture.saveTemplate: runSaveName %r not filename-safe "
            "(alphanumerics, dash, underscore, space only)" % (run_save_name,))
    inj = fixture.get("injectedRecordings")
    if inj not in INJECTED_RECORDINGS:
        errors.append("fixture.injectedRecordings: %r not in %s" % (inj, list(INJECTED_RECORDINGS)))
    # `[[fixture.liveState]]` - the per-spec LIVE ENDPOINT STATE the stage step
    # patches into the staged copy of the template (savepatch.py). Validated HERE
    # rather than at staging time for the reason every other fixture key is: a
    # malformed declaration must be an INVALID-SPEC with KSP never launched, not
    # an abort after the instance was prepared. The SHAPE checks are all that is
    # possible without the save in hand; whether the pid exists, the resource
    # exists on that vessel and the amount fits under `maxAmount` are the
    # applier's own assertions against the bytes (fail-closed, pre-boot).
    errors.extend(savepatch.validate_live_state(fixture))
    # `[fixture.career]` staged a career funds pool for the supply-route funds
    # gate, which is gone (todo LOGISTICS-WITHOUT-MONEY). A spec still declaring it
    # is refused rather than staged with the key silently ignored.
    if isinstance(fixture, dict) and "career" in fixture:
        errors.append("fixture.career: retired with supply-route money (todo "
                      "LOGISTICS-WITHOUT-MONEY); no lane stages a career funds pool")
    # `[[fixture.crewInventory]]` - a roster kerbal's personal inventory, written in
    # stock's own compact CSV form (coverage wave 10). Same module, same reason.
    errors.extend(savepatch.validate_crew_inventory(fixture))
    # `[[fixture.partInventory]]` - a FLIGHTSTATE container part's stored parts, in
    # the same compact CSV form (the ground-science cluster lanes, 2026-09-28).
    errors.extend(savepatch.validate_part_inventory(fixture))
    # `trackingStationIntroDone = true` - sets stock's `tsComplete` so the Tracking
    # Station's first-visit intro lock (intro_TS, which holds TIMEWARP) is never set.
    errors.extend(savepatch.validate_ts_intro_done(fixture))

    driver = spec.get("driver", {}) or {}
    kind = driver.get("kind")
    if kind not in DRIVER_KINDS:
        errors.append("driver.kind: %r must be 'seam' or 'autopilot'" % (kind,))
    is_autopilot = kind == "autopilot"

    steps = driver.get("steps", []) or []
    # A bare string in the steps array (a logContract line pasted one table too high)
    # is a spec error, not a crash: every step rule below reads a table.
    non_table = [i for i, s in enumerate(steps) if not isinstance(s, dict)]
    for i in non_table:
        errors.append("driver.steps[%d]: must be a table { cmd = ... }, got %s %r"
                      % (i, type(steps[i]).__name__, steps[i]))
    if non_table:
        steps = [s for s in steps if isinstance(s, dict)]
    autorun = driver.get("autorun")

    # skipTailOnUnmetMission (the unmet-mission tail opt-out): bool when present.
    # A string "false" would read as truthy and silently keep the legacy tail, so a
    # non-bool is an ERROR, not a coerced value. It only bites on an UNMET mission
    # step, so declaring it on a seam-only driver is inert -- warned, not rejected,
    # since it costs nothing and a driver may be converted to autopilot later.
    skip_tail = driver.get(SKIP_TAIL_ON_UNMET_MISSION_KEY)
    if skip_tail is not None and not isinstance(skip_tail, bool):
        errors.append("driver.%s: %r must be a bool"
                      % (SKIP_TAIL_ON_UNMET_MISSION_KEY, skip_tail))
    # MISPLACED-KEY guard. The flag is only read off [driver], and a key written after
    # the [driver.missionParams] header is scoped to driver.missionParams by TOML -- the
    # exact trap EVA-4-atmo-chute.toml already documents in-line for `steps`. Without
    # this the misplacement is SILENT and the reader falls back to the default, so an
    # author's deliberate opt-out is inert with nothing to notice. It fails in the safe
    # direction (the skip stays ON), which is why a silent drop would be so easy to miss;
    # reject it outright rather than warn, since the author explicitly asked for the
    # opposite of what they would get.
    for scope_name, scope in (("driver.missionParams", driver.get("missionParams")),
                              ("driver.autorun", autorun),
                              ("the spec root", spec)):
        if isinstance(scope, dict) and SKIP_TAIL_ON_UNMET_MISSION_KEY in scope:
            errors.append(
                "%s: %s belongs in [driver], not here (a key after the "
                "[driver.missionParams] header is TOML-scoped to that sub-table, so it "
                "would be silently ignored and the default would apply)"
                % (scope_name, SKIP_TAIL_ON_UNMET_MISSION_KEY))

    # First step must be a LoadGame boot handshake whose save arg is ${runSave}
    # or a literal equal to runSaveName (S3), so the loaded save cannot drift
    # from the staged save.
    if not steps:
        errors.append("driver.steps: empty; first step must be LoadGame")
    else:
        first = steps[0] or {}
        if first.get("cmd") != "LoadGame":
            errors.append("driver.steps[0]: must be LoadGame, got %r" % (first.get("cmd"),))
        else:
            save_arg = (first.get("args", {}) or {}).get("save")
            if save_arg not in (RUN_SAVE_TOKEN, run_save_name):
                errors.append(
                    "driver.steps[0] LoadGame save=%r must be '%s' or runSaveName %r"
                    % (save_arg, RUN_SAVE_TOKEN, run_save_name))

    # R10 STATIC tier, pass 1 of 2: collect the step LABELS a ${ref.field} may name.
    # A separate pass because a reference must resolve against the WHOLE label set to
    # tell "no such label" (a typo) from "a label declared LATER" (a forward
    # reference); reading them inline would report every forward reference as unknown
    # and send the author looking for a missing step.
    step_labels: Dict[str, int] = {}
    for i, step in enumerate(steps):
        step = step or {}
        if STEP_LABEL_KEY not in step:
            continue
        label = step.get(STEP_LABEL_KEY)
        if step.get("phase") == "mission":
            errors.append(
                "driver.steps[%d].%s: a mission-phase step writes nothing to the seam "
                "channel and has no response payload, so nothing can ever reference it"
                % (i, STEP_LABEL_KEY))
            continue
        if not isinstance(label, str) or not HANDLE_LABEL_RE.match(label):
            errors.append(
                "driver.steps[%d].%s: %r must match %s (a label is the stable name a "
                "${label.field} reference uses; it must start with a LETTER so it can "
                "never collide with a harness step id)"
                % (i, STEP_LABEL_KEY, label, HANDLE_LABEL_RE.pattern))
            continue
        if label == "runSave":
            errors.append(
                "driver.steps[%d].%s: %r is reserved -- %s is the run-save token and "
                "is the only dot-less ${} form"
                % (i, STEP_LABEL_KEY, label, RUN_SAVE_TOKEN))
            continue
        if label in step_labels:
            errors.append(
                "driver.steps[%d].%s: %r is already declared by driver.steps[%d]; a "
                "label must be unique per spec or a reference is ambiguous"
                % (i, STEP_LABEL_KEY, label, step_labels[label]))
            continue
        step_labels[label] = i

    run_tests_steps = 0
    run_tests_selector: Optional[str] = None
    run_tests_selectors: List[Optional[str]] = []
    mission_step_indices: List[int] = []
    first_loadgame_index: Optional[int] = None
    for i, step in enumerate(steps):
        step = step or {}
        # A mission-kind step (design M-B1) is a HARNESS-SIDE handoff, NOT a seam
        # command: it writes nothing to the channel, so it is EXEMPT from the
        # seam-verb / reserved-verb / seam-expect checks (which apply only to
        # cmd-kind steps). It carries its own fixed expect (MISSION-OK) and an
        # optional positive budget bounding the mission subprocess wall-clock.
        if step.get("phase") == "mission":
            mission_step_indices.append(i)
            # R5: the mission branch `continue`s before the isolated guards below,
            # so without this a mission step could carry `isolated` at either level
            # and be silently inert. A mission step is a harness-side handoff that
            # writes nothing to the channel, so the flag can never mean anything here.
            if BATCH_ISOLATED_KEY in step or BATCH_ISOLATED_KEY in (step.get("args", {}) or {}):
                errors.append(
                    "driver.steps[%d]: %s is meaningless on a mission-phase step "
                    "(a mission step writes nothing to the command channel), so it "
                    "would be silently ignored" % (i, BATCH_ISOLATED_KEY))
            m_expect = step.get("expect", MISSION_STEP_EXPECT)
            if m_expect != MISSION_STEP_EXPECT:
                errors.append(
                    "driver.steps[%d].expect: mission step must be %r, got %r"
                    % (i, MISSION_STEP_EXPECT, m_expect))
            m_budget = step.get("budget")
            if m_budget is not None and (not isinstance(m_budget, (int, float)) or m_budget <= 0):
                errors.append(
                    "driver.steps[%d].budget: mission step budget %r must be > 0" % (i, m_budget))
            continue
        cmd = step.get("cmd")
        if cmd == "LoadGame" and first_loadgame_index is None:
            first_loadgame_index = i

        # R5 `isolated`: see the BATCH_ISOLATED_KEY note above for why each of
        # these is an ERROR rather than a coerced value or a warning.
        step_args = step.get("args", {}) or {}
        if BATCH_ISOLATED_KEY in step:
            errors.append(
                "driver.steps[%d]: %s belongs in this step's args table, not "
                "beside cmd/expect (a key outside args is never written to the "
                "channel, so the batch would silently run NON-isolated)"
                % (i, BATCH_ISOLATED_KEY))
        # CASE VARIANT. There is no per-verb arg vocabulary, so an unknown arg key is
        # forwarded verbatim and the C# `ArgOrNull(cmd, "isolated")` (an exact,
        # case-sensitive dictionary lookup) simply misses `Isolated` / `ISOLATED`.
        # Silent, and inert in the unsafe direction.
        for key in step_args:
            if (isinstance(key, str) and key != BATCH_ISOLATED_KEY
                    and key.lower() == BATCH_ISOLATED_KEY):
                errors.append(
                    "driver.steps[%d].args.%s: the seam arg is spelled %r exactly "
                    "(the C# lookup is case-sensitive), so this key would be sent "
                    "and silently ignored" % (i, key, BATCH_ISOLATED_KEY))
        if BATCH_ISOLATED_KEY in step_args:
            if cmd != "RunTests":
                errors.append(
                    "driver.steps[%d].args.%s: only the RunTests verb reads it, "
                    "but this step is %r -- the arg would be silently ignored"
                    % (i, BATCH_ISOLATED_KEY, cmd))
            raw = step_args.get(BATCH_ISOLATED_KEY)
            if raw not in BATCH_ISOLATED_VALUES:
                errors.append(
                    "driver.steps[%d].args.%s: %r must be the STRING %s. Step args "
                    "are wire-encoded with str(value), so the TOML bool `true` "
                    "would be sent as the token `isolated=True` and the seam's "
                    "case-sensitive parse REJECTS it. Write %s = \"true\"."
                    % (i, BATCH_ISOLATED_KEY, raw,
                       " or ".join(repr(v) for v in BATCH_ISOLATED_VALUES),
                       BATCH_ISOLATED_KEY))
        # Verb-scoped closed-value args, one row each in VERB_SCOPED_CLOSED_ARGS
        # (sixteen as of 2026-09-15, counted off the table rather than incremented; the
        # list is here for orientation, the TABLE is the authority):
        #   LoadGame                   scene=              (R12)
        #   LoadGame                   allowLiveRecorder=  (RF-3/A1)
        #   LoadGame                   playerLoad=         (load restores the save, 4.1)
        #   RecordingState             awaitRecorderLive=  (S4.4)
        #   SimulateStockSwitchClick   site=
        #   RunTests                   strict=             (career-ledger B.4)
        #   ListHandles                kind=               (R10; also REQUIRED, see below)
        #   UiAction                   op=                 (GUI census; also REQUIRED)
        #   UiAction                   window=             (GUI census)
        #   UiAction                   mode=               (GUI census)
        #   UiAction                   ctrl=               (GUI census ops: op=find)
        #   UiAction                   state=              (GUI census ops: op=expand)
        #   UiAction                   park=               (GUI census ops: op=pointer)
        #   UiAction                   focus=              (GUI-10: op=pointer)
        #   UiAction                   nudge=              (GUI-10: op=pointer)
        #   UiAction                   popup=              (GUI-10: op=raise / op=dismiss)
        #   UiAction                   press=              (GUI-10: op=dismiss)
        #   AnswerMergeDialog          dialog=             (GUI census ops)
        # Same three failures the isolated guard above catches -- a case-variant KEY, the
        # arg on a verb that does not read it, and a value outside the closed set --
        # caught pre-launch instead of costing a KSP boot to learn.
        for arg_key, (owner_verb, allowed) in sorted(VERB_SCOPED_CLOSED_ARGS.items()):
            for key in step_args:
                # Compared lower-vs-lower on BOTH sides. Every arg key in the table was
                # all-lowercase until RF-3/A1's `allowLiveRecorder`, for which
                # `key.lower() == arg_key` can never be true - so the case-variant guard
                # would have been silently inert on the one key whose spelling is easiest
                # to get wrong. `key != arg_key` still gates it, so the exact spelling is
                # never flagged and no existing row's behaviour moves.
                if (isinstance(key, str) and key != arg_key
                        and key.lower() == arg_key.lower()):
                    errors.append(
                        "driver.steps[%d].args.%s: the seam arg is spelled %r exactly "
                        "(the C# lookup is case-sensitive), so this key would be sent "
                        "and silently ignored" % (i, key, arg_key))
            if arg_key not in step_args:
                continue
            # NewGame reads its own `mode=` (UiAction owns the table row); its value set
            # is checked by validate_new_game_step.
            if cmd == NEWGAME_VERB and arg_key in NEWGAME_ARG_KEYS:
                continue
            # MapCamera reads its own `focus=` (a body name; UiAction owns the table row
            # for op=pointer's true/false); validate_map_camera_step checks it.
            if cmd == MAPCAMERA_VERB and arg_key in MAPCAMERA_KEYS:
                continue
            # PartParitySweep reads its own `op=` (reset|run; UiAction owns the table row);
            # validate_part_parity_sweep_step checks it.
            if cmd == PARTPARITY_VERB and arg_key in PARTPARITY_ARG_KEYS:
                continue
            # EvaMove reads its own `mode=` (jetpack|walk) and `dir=` (an axis; UiAction
            # owns both table rows); validate_eva_move_step checks them.
            if cmd == EVAMOVE_VERB and arg_key in EVAMOVE_ARG_KEYS:
                continue
            # FarWatch reads its own `op=` (start|stop|status) and `mode=` (follow|hold;
            # UiAction owns both table rows); validate_far_watch_step checks them.
            if cmd == FARWATCH_VERB and arg_key in FARWATCH_ARG_KEYS:
                continue
            # Rewatch reads its own `op=` / `tree=`; validate_rewatch_step checks them.
            if cmd == REWATCH_VERB and arg_key in REWATCH_ARG_KEYS:
                continue
            if cmd != owner_verb:
                errors.append(
                    "driver.steps[%d].args.%s: only the %s verb reads it, but this "
                    "step is %r -- the arg would be silently ignored"
                    % (i, arg_key, owner_verb, cmd))
            raw = step_args.get(arg_key)
            if raw not in allowed:
                errors.append(
                    "driver.steps[%d].args.%s: %r must be one of %s. The seam's parse "
                    "is fail-closed and CASE-SENSITIVE, so any other spelling is a "
                    "typed REJECTED that costs a whole KSP boot to discover."
                    % (i, arg_key, raw, " or ".join(repr(v) for v in allowed)))
        # R10: `kind=` is REQUIRED on ListHandles, which is what makes it different
        # from every other row in VERB_SCOPED_CLOSED_ARGS (those are optional args
        # with a defined default on the C# side). The seam REJECTS a kind-less call
        # `kind-arg-missing`, so without this the omission costs a whole KSP boot.
        if cmd == "ListHandles" and LISTHANDLES_KIND_KEY not in step_args:
            errors.append(
                "driver.steps[%d].args.%s: ListHandles REQUIRES it (one of %s). The "
                "verb enumerates ONE handle family and has no default family, so the "
                "seam answers REJECTED kind-arg-missing."
                % (i, LISTHANDLES_KIND_KEY,
                   " or ".join(repr(v) for v in LISTHANDLES_KIND_VALUES)))
        errors.extend(validate_list_handles_expect_digest(i, cmd, step_args))
        # GUI census: the two verbs whose required args and per-op arg sets cannot be
        # expressed by the flat closed-value table above. Same purpose as the
        # ListHandles block: catch a spec fault pre-launch instead of after a boot.
        if cmd == "CaptureScreenshot":
            errors.extend(validate_capture_screenshot_step(i, step_args))
        elif cmd == "UiAction":
            errors.extend(validate_ui_action_step(i, step_args))
        elif cmd == "DumpGuiTree":
            errors.extend(validate_dump_gui_tree_step(i, step_args))
        elif cmd == DUMPMAPGEOMETRY_VERB:
            errors.extend(validate_dump_map_geometry_step(i, step_args))
        elif cmd == MEMORYPROBE_VERB:
            errors.extend(validate_memory_probe_step(i, step_args))
        elif cmd == MAPCAMERA_VERB:
            errors.extend(validate_map_camera_step(i, step_args))
        elif cmd == PARTPARITY_VERB:
            errors.extend(validate_part_parity_sweep_step(i, step_args, step.get("budget")))
        elif cmd == STOCKSCREEN_VERB:
            errors.extend(validate_stock_screen_step(i, step_args))
        elif cmd == EDITORROUTE_GO_VERB:
            errors.extend(validate_go_to_editor_step(i, step_args))
        elif cmd == SAFEWRITECRASH_VERB:
            errors.extend(validate_safe_write_crash_step(i, step_args))
        elif cmd in (REALSPAWN_VERB, RECOVER_VERB):
            errors.extend(validate_real_spawn_recover_step(i, cmd, step_args))
        elif cmd == TSRECOVER_VERB:
            errors.extend(validate_tracking_station_recover_step(i, step_args))
        elif cmd == KSCRECOVER_VERB:
            errors.extend(validate_ksc_marker_recover_step(i, step_args))
        elif cmd == REFLYREVERT_VERB:
            errors.extend(validate_refly_revert_step(i, step_args))
        elif cmd == RENAMEVESSEL_VERB:
            errors.extend(validate_rename_vessel_step(i, step_args))
        elif cmd == PARTACTION_VERB:
            errors.extend(validate_part_action_step(i, step_args))
        elif cmd == REVERTTOLAUNCH_VERB:
            errors.extend(validate_revert_to_launch_step(i, step_args))
        elif cmd == DRIVEVESSEL_VERB:
            errors.extend(validate_drive_vessel_step(i, step_args))
        elif cmd == READVESSELRESOURCES_VERB:
            errors.extend(validate_read_vessel_resources_step(i, step_args))
        elif cmd == CREWTRANSFER_VERB:
            errors.extend(validate_crew_transfer_step(i, step_args))
        elif cmd == CYCLEVESSEL_VERB:
            errors.extend(validate_cycle_vessel_step(i, step_args))
        elif cmd == PLACEBESIDE_VERB:
            errors.extend(validate_place_beside_step(i, step_args))
        elif cmd in (EVASEAT_BOARD_VERB, EVASEAT_LEAVE_VERB):
            errors.extend(validate_eva_seat_step(i, cmd, step_args))
        elif cmd == PICKUPFLAG_VERB:
            errors.extend(validate_pick_up_flag_step(i, step_args))
        elif cmd == EVAMOVE_VERB:
            errors.extend(validate_eva_move_step(i, step_args))
        elif cmd == FARWATCH_VERB:
            errors.extend(validate_far_watch_step(i, step_args))
        elif cmd == REWATCH_VERB:
            errors.extend(validate_rewatch_step(i, step_args))
        elif cmd == NEWGAME_VERB:
            errors.extend(validate_new_game_step(i, step_args, run_save_name))
        elif cmd == ALARMJUMP_VERB:
            errors.extend(validate_alarm_jump_step(i, step_args))
        elif cmd == LAUNCHSITEPROBE_VERB:
            errors.extend(validate_launch_site_probe_step(i, step_args))
        # LoadGame focusPid= (any verb: the validator flags it on a verb that ignores it).
        if LOADGAME_FOCUS_PID_KEY in step_args:
            errors.extend(validate_loadgame_focus_step(i, cmd, step_args))
        # R10 STATIC tier, pass 2 of 2: every ${ref.field} in this step's args must
        # be well-formed AND name an EARLIER seam step that expects OK. A fault here
        # would otherwise put a literal ${...} on the wire, where the seam resolves an
        # object with that name and REJECTS it after a whole boot.
        for arg_key, arg_value in sorted(step_args.items(),
                                         key=lambda kv: str(kv[0])):
            for token, reason in find_malformed_handle_tokens(arg_value):
                errors.append(
                    "driver.steps[%d].args.%s: %r is a malformed ${} token (%s); a "
                    "token that does not parse is forwarded VERBATIM to the seam"
                    % (i, arg_key, token, reason))
            for _token, ref, _field in find_handle_refs(arg_value):
                fault = handle_ref_fault(ref, i, steps, step_labels)
                if fault:
                    errors.append("driver.steps[%d].args.%s: %s" % (i, arg_key, fault))
        if cmd in RESERVED_SEAM_VERBS:
            errors.append("driver.steps[%d].cmd: %r is RESERVED, not v1-drivable" % (i, cmd))
        elif cmd not in IMPLEMENTED_SEAM_VERBS:
            errors.append("driver.steps[%d].cmd: %r is not a known seam verb" % (i, cmd))
        expect = step.get("expect", "OK")
        if expect not in SEAM_EXPECT_VERDICTS:
            errors.append(
                "driver.steps[%d].expect: %r not in %s (INTERRUPTED unreachable in v1)"
                % (i, expect, list(SEAM_EXPECT_VERDICTS)))
        budget = step.get("budget")
        if cmd == "RunTests":
            # The FIRST RunTests category is the selector the vacuity probe is built
            # for; run.py gates every step's batch (spec_batch_selectors).
            if run_tests_steps == 0:
                run_tests_selector = (step.get("args", {}) or {}).get("category")
            run_tests_selectors.append((step.get("args", {}) or {}).get("category"))
            run_tests_steps += 1
        if budget is not None and cmd in DEFERRED_SEAM_VERBS:
            if not isinstance(budget, (int, float)) or budget > MAX_DEFERRED_STEP_BUDGET_SECONDS:
                errors.append(
                    "driver.steps[%d].budget: %r must be <= %ds for a deferred %s (S8)"
                    % (i, budget, MAX_DEFERRED_STEP_BUDGET_SECONDS, cmd))

    # Exactly one BATCH owner: a RunTests step XOR an [driver.autorun] block,
    # never both; never neither when logContracts.required names BATCH_COMPLETE.
    autorun_has_tests = bool(autorun and autorun.get("tests"))
    expectations = spec.get("expectations", {}) or {}
    log_contracts = expectations.get("logContracts", {}) or {}
    required_patterns = log_contracts.get("required", []) or []
    requires_batch = any("BATCH_COMPLETE" in str(p) for p in required_patterns)
    batch_owners = (1 if run_tests_steps > 0 else 0) + (1 if autorun_has_tests else 0)
    if batch_owners > 1:
        errors.append("BATCH owner: both a RunTests step and [driver.autorun] declared (exactly one allowed)")
    if batch_owners == 0 and requires_batch:
        errors.append("BATCH owner: none declared but logContracts.required names BATCH_COMPLETE")

    # R5 `isolated` on the AUTORUN half. Unlike a step arg (a wire token, so a
    # string) this is a native TOML bool, because it becomes an env var the harness
    # sets from a truth test rather than a value it forwards verbatim.
    if isinstance(autorun, dict) and BATCH_ISOLATED_KEY in autorun:
        autorun_isolated = autorun.get(BATCH_ISOLATED_KEY)
        if not isinstance(autorun_isolated, bool):
            errors.append(
                "driver.autorun.%s: %r must be a bool (a string \"false\" reads as "
                "TRUTHY and would arm the isolated route the author was disabling)"
                % (BATCH_ISOLATED_KEY, autorun_isolated))
        elif autorun_isolated and not autorun_has_tests:
            errors.append(
                "driver.autorun.%s is armed but driver.autorun.tests is absent, so "
                "no batch auto-runs and the arm is inert (PARSEK_AUTORUN_ISOLATED "
                "without PARSEK_AUTORUN_TESTS; the addon WARNs about this at "
                "startup, and a spec can be caught here instead)"
                % BATCH_ISOLATED_KEY)
    # MISPLACED-KEY guard, same shape as skipTailOnUnmetMission / batchVacuityOptOut.
    # The autorun flag is read ONLY off [driver.autorun]; anywhere else it is
    # silently ignored and the batch runs NON-isolated while the author believes
    # otherwise.
    #
    # RECURSIVE, not an allowlist. The first cut named four scopes and a review
    # found four more that slipped through - including [expectations.logContracts],
    # which is where the OTHER batch-behaviour flag (batchVacuityOptOut) lives and is
    # therefore the single most plausible wrong home. An allowlist of wrong places is
    # the wrong shape for a rule of the form "anywhere but here": sweep everything and
    # carve out the two legitimate homes instead.
    _isolated_legit = [driver.get("autorun") if isinstance(driver.get("autorun"), dict) else None]
    for _s in (steps or []):
        if isinstance(_s, dict) and isinstance(_s.get("args"), dict):
            _isolated_legit.append(_s.get("args"))

    def _sweep_isolated(scope, path):
        if not isinstance(scope, dict):
            return
        if any(scope is legit for legit in _isolated_legit if legit is not None):
            return
        if BATCH_ISOLATED_KEY in scope:
            errors.append(
                "%s: %s belongs in [driver.autorun] (or in a RunTests step's args "
                "table), not here -- a key in this table is never read, so the batch "
                "would silently run NON-isolated" % (path or "the spec root",
                                                     BATCH_ISOLATED_KEY))
        for k, v in scope.items():
            if isinstance(v, dict):
                _sweep_isolated(v, "%s.%s" % (path, k) if path else k)
            elif isinstance(v, list):
                for j, item in enumerate(v):
                    if isinstance(item, dict):
                        _sweep_isolated(item, "%s.%s[%d]" % (path, k, j) if path else "%s[%d]" % (k, j))

    _sweep_isolated(spec, "")

    # R5: every RunTests step must agree on the batch mode. `spec_batch_isolated`
    # answers True if ANY step is isolated, so a spec whose steps DISAGREE would be
    # derived against a mode half its batches do not use. Unreachable while
    # SINGLE_BATCH_SELECTOR_RULE holds, but reachable through the documented
    # batchVacuityOptOut escape, which is exactly where a review found it.
    _rt_modes = {(((s or {}).get("args", {}) or {}).get(BATCH_ISOLATED_KEY) == "true")
                 for s in (steps or []) if (s or {}).get("cmd") == "RunTests"}
    if len(_rt_modes) > 1:
        errors.append(
            "driver.steps: RunTests steps DISAGREE on %s. The batch mode is a "
            "whole-spec property (it selects which tests are admitted and therefore "
            "which derivation every pinned tally is checked against), so a spec "
            "cannot drive one isolated batch and one ordinary batch. Split them into "
            "separate scenario specs." % BATCH_ISOLATED_KEY)

    # --- Anti-vacuity gate (the B10 "GREEN over ZERO executed tests" class). A spec
    # that owns a batch must pin a tally an EMPTY or ALL-SKIPPED batch cannot satisfy;
    # see the batch_contract_vacuity_gap module note for the mechanism (probe by
    # construction, never a syntactic "must mention total=" tautology).
    opt_out = log_contracts.get(BATCH_VACUITY_OPT_OUT_KEY)
    opt_out_reason = log_contracts.get(BATCH_VACUITY_OPT_OUT_REASON_KEY)
    if opt_out is not None and not isinstance(opt_out, bool):
        errors.append("expectations.logContracts.%s: %r must be a bool"
                      % (BATCH_VACUITY_OPT_OUT_KEY, opt_out))
    # MISPLACED-KEY guard, mirroring skipTailOnUnmetMission: a key written before the
    # [expectations.logContracts] header lands in a different TOML table and the flag
    # would be SILENTLY inert - and this one fails in the UNSAFE direction (the author
    # believes they opted out; validation then rejects the spec for a reason the
    # misplaced key was meant to waive). Reject outright so the misplacement is named.
    for scope_name, scope in (("expectations", expectations),
                              ("the spec root", spec),
                              ("driver", driver)):
        if isinstance(scope, dict):
            for key in (BATCH_VACUITY_OPT_OUT_KEY, BATCH_VACUITY_OPT_OUT_REASON_KEY):
                if key in scope:
                    errors.append(
                        "%s: %s belongs in [expectations.logContracts], not here "
                        "(a key outside that table is silently ignored)" % (scope_name, key))
    if batch_owners > 0:
        selector = run_tests_selector if run_tests_steps > 0 else (autorun or {}).get("tests")
        # SHAPE GATE (2026-07-26 review). The probe family is built for ONE batch
        # driven by ONE named category; outside that shape the anti-vacuity
        # guarantee simply does not hold, so the shape itself is enforced rather
        # than left as an unstated precondition. See the SINGLE_BATCH_SELECTOR_RULE
        # note above the probe helpers for the two dodges this closes.
        if opt_out is not True and run_tests_steps > 1:
            errors.append(
                "driver.steps: %d RunTests steps declared -- %s. Only the FIRST "
                "category is probed for vacuity, so every later batch's tally would "
                "be unpinned. Split the extra batch into its own scenario spec. "
                "Deliberate exception: set "
                "expectations.logContracts.%s = true with a %s."
                % (run_tests_steps, SINGLE_BATCH_SELECTOR_RULE,
                   BATCH_VACUITY_OPT_OUT_KEY, BATCH_VACUITY_OPT_OUT_REASON_KEY))
        if run_tests_steps > 1:
            # Even behind the opt-out, run.py gates every batch through
            # resolve_spec_batch_complete, which counts per-category lines per
            # selector; that count is defined only for single NAMED categories (a
            # comma list or RunAll emits an aggregate per step, and two aggregates
            # are a duplicate-aggregate fault that would red a healthy run).
            for j, sel in enumerate(run_tests_selectors):
                if not sel or is_multi_category_selector(sel):
                    errors.append(
                        "driver.steps: RunTests step %d of %d drives selector %r; a "
                        "spec with more than one RunTests step must name ONE category "
                        "on every step (run.py gates each repeated batch by counting "
                        "its own per-category BATCH_COMPLETE lines)"
                        % (j + 1, run_tests_steps, sel))
        constituents = parse_batch_selector_categories(selector)
        # "all" and an ABSENT selector are the same defect wearing two spellings:
        # the set of categories the batch will run is decided at RUN TIME by what
        # the assembly declares, so "every constituent carries its own whole pin"
        # is not a statement validation can evaluate at all. A COMMA LIST is
        # different - its constituents are written down - and since 2026-09-07 it
        # is admitted on per-constituent proof below rather than refused on shape.
        selector_is_runall = (not selector
                              or constituents == [INGAME_RUNALL_CATEGORY])
        if opt_out is not True and selector_is_runall:
            errors.append(
                "driver: batch selector %r is %s -- %s. The gating line for such a "
                "run is the category=multi:<n> AGGREGATE, whose tally sums the "
                "constituents, and the constituent set is not enumerable from the "
                "spec, so 'category B executed nothing' cannot be stated here at "
                "all. Name the categories explicitly (one, or a comma list with one "
                "whole pin per constituent). Deliberate exception: set "
                "expectations.logContracts.%s = true with a %s."
                % (selector,
                   "absent (RunTests with no category runs ALL categories)"
                   if not selector else "the RunAll token",
                   SINGLE_BATCH_SELECTOR_RULE,
                   BATCH_VACUITY_OPT_OUT_KEY, BATCH_VACUITY_OPT_OUT_REASON_KEY))
        if opt_out is True:
            if not isinstance(opt_out_reason, str) or not opt_out_reason.strip():
                errors.append(
                    "expectations.logContracts.%s: a non-empty %s is REQUIRED (an "
                    "unexplained opt-out is how the vacuous-batch class comes back)"
                    % (BATCH_VACUITY_OPT_OUT_KEY, BATCH_VACUITY_OPT_OUT_REASON_KEY))
        elif selector_is_runall:
            # Already rejected above with a reason of its own; probing a selector
            # whose constituents are unknowable would only add a second error
            # saying the same thing less precisely.
            pass
        elif len(constituents) > 1:
            # PER-CONSTITUENT ADMISSION (2026-09-07). One whole pin per category,
            # each probed against ONLY that category's own patterns. The filter is
            # the load-bearing part and it is why this is not simply
            # `batch_contract_vacuity_gap(required_patterns, C)` in a loop: a
            # pattern pinning category=A rejects every B-probe by token mismatch,
            # so with the unfiltered pattern list every constituent would be
            # reported non-vacuous the moment ANY sibling was pinned - which is the
            # exact "rejected for the wrong reason" dodge the 2026-07-26 rule
            # closed by refusing the whole shape.
            malformed = selector_has_malformed_tokens(selector)
            if malformed is not None:
                errors.append(
                    "driver: multi-category batch selector %r is malformed -- %s. "
                    "%s." % (selector, malformed, SINGLE_BATCH_SELECTOR_RULE))
            else:
                pins_by_category = resolve_batch_tally_pins_by_category(
                    required_patterns)
                for constituent in constituents:
                    pin = pins_by_category.get(constituent)
                    if pin is None or not pin.statically_checkable:
                        errors.append(
                            "expectations.logContracts.required: multi-category "
                            "batch selector %r names constituent %r, but no "
                            "required BATCH_COMPLETE pattern pins category=%s with "
                            "a literal scene= -- so that constituent's batch would "
                            "run UNGATED behind the aggregate. %s. Pin its own whole "
                            "per-category line (e.g. 'BATCH_COMPLETE v1 total=N "
                            "passed=N failed=0 skipped=0 category=%s scene=Y'). "
                            "Deliberate exception: set %s = true with a %s."
                            % (selector, constituent, constituent,
                               SINGLE_BATCH_SELECTOR_RULE, constituent,
                               BATCH_VACUITY_OPT_OUT_KEY,
                               BATCH_VACUITY_OPT_OUT_REASON_KEY))
                        continue
                    gap = batch_contract_vacuity_gap(pin.patterns, constituent)
                    if gap is not None:
                        errors.append(
                            "expectations.logContracts.required: multi-category "
                            "batch selector %r cannot detect a vacuous batch for "
                            "constituent %r -- that constituent's OWN pattern(s) "
                            "ACCEPT %s. A sibling constituent's pattern does not "
                            "count: it rejects these probes by category-token "
                            "mismatch, not by tally. Pin the tally that must "
                            "actually execute (e.g. 'BATCH_COMPLETE v1 total=N "
                            "passed=N failed=0 skipped=0 category=%s scene=Y', or "
                            "'passed=[1-9][0-9]*' when the exact split is not yet "
                            "measured); derive N from that category's [InGameTest] "
                            "Scene / AllowBatchExecution attributes and the "
                            "fixture's LoadGame route. Deliberate exception: set "
                            "%s = true with a %s."
                            % (selector, constituent, gap, constituent,
                               BATCH_VACUITY_OPT_OUT_KEY,
                               BATCH_VACUITY_OPT_OUT_REASON_KEY))
        else:
            gap = batch_contract_vacuity_gap(required_patterns, selector)
            if gap is not None:
                errors.append(
                    "expectations.logContracts.required: the batch contract for "
                    "selector %r cannot detect a vacuous batch -- it ACCEPTS %s. Pin "
                    "the tally that must actually execute (e.g. 'BATCH_COMPLETE v1 "
                    "total=N passed=N failed=0 skipped=0 category=X scene=Y', or "
                    "'passed=[1-9][0-9]*' when the exact split is not yet measured); "
                    "derive N from the category's [InGameTest] Scene / "
                    "AllowBatchExecution attributes and the fixture's LoadGame route. "
                    "Deliberate exception: set %s = true with a %s."
                    % (selector, gap, BATCH_VACUITY_OPT_OUT_KEY,
                       BATCH_VACUITY_OPT_OUT_REASON_KEY))
    elif opt_out is not None:
        warnings.append(
            "expectations.logContracts.%s declared on a spec with no batch owner: "
            "inert (there is no batch whose tally could be vacuous)"
            % (BATCH_VACUITY_OPT_OUT_KEY,))

    # PATTERN COMPILABILITY (2026-07-27, autotest-roadmap R1). Every logContracts
    # pattern is a REGEX applied with re.search (see evaluate_expectations), not a
    # literal. A KSP.log token containing regex metacharacters therefore has to be
    # escaped, and the natural way to write one is the broken way: the R1 debris
    # token `Child recording created (debris, TTL=` raises
    # `re.error: missing ), unterminated subpattern` verbatim.
    #
    # evaluate_expectations already CATCHES re.error and turns it into a mismatch,
    # so nothing crashes - but that check runs on the collected log, i.e. AFTER the
    # flight. A malformed pattern on B13 costs its measured 2,825 s p50 before it
    # reds, and the red says "invalid regex" rather than naming a Parsek defect.
    # Rejecting at validation time makes it a `--dry-run` error instead: free, and
    # before the run lock is even taken.
    #
    # Deliberately NOT paired with a "did you mean to escape this?" heuristic. A
    # pattern that compiles is the author's business - `terminalOrbitBody=\(null\)`
    # and `(Approach|ExoBallistic)` are both committed, load-bearing and correct -
    # so the only thing checkable without guessing intent is compilability.
    for facet in ("required", "forbidden"):
        patterns = log_contracts.get(facet)
        if patterns is None:
            continue
        if not isinstance(patterns, list):
            # Reachable for `forbidden` only: a non-list `required` is already
            # iterated at the BATCH_COMPLETE check above and raises there first.
            # Pre-existing, and out of this change's blast radius - noted so a
            # reader does not assume this line covers both facets.
            errors.append("expectations.logContracts.%s: %r must be a list of regex "
                          "patterns" % (facet, patterns))
            continue
        for pat in patterns:
            if not isinstance(pat, str):
                errors.append("expectations.logContracts.%s: %r must be a string"
                              % (facet, pat))
                continue
            try:
                re.compile(pat)
            except re.error as exc:
                errors.append(
                    "expectations.logContracts.%s: %r is not a valid regex (%s). "
                    "These patterns are applied with re.search, so a KSP.log token "
                    "carrying regex metacharacters must escape them. In a TOML "
                    "basic (double-quoted) string write %s to match a literal '(' "
                    "- the backslash is DOUBLED because TOML consumes one before "
                    "the regex engine ever sees it. Caught here rather than after "
                    "the flight, where evaluate_expectations would red the run on "
                    "a collected log."
                    % (facet, pat, exc, '"\\\\("'))
    # forwardedSeeds shape, for the same reason: a malformed item is a pre-launch
    # rejection, never an item that evaluates as a silent no-op after the flight.
    if FORWARDED_SEEDS_KEY in log_contracts:
        errors.extend(validate_forwarded_seeds_spec(log_contracts.get(FORWARDED_SEEDS_KEY)))

    # Two-boot lanes: the `relaunchAfter` step key (validate_relaunch_steps).
    errors.extend(validate_relaunch_steps(steps, driver, run_save_name))

    # Exactly one QUIT owner: a FlushAndQuit step XOR autorun.exit = true (N3).
    has_flush = any((s or {}).get("cmd") == "FlushAndQuit" for s in steps)
    autorun_exit = bool(autorun and autorun.get("exit"))
    quit_owners = (1 if has_flush else 0) + (1 if autorun_exit else 0)
    if quit_owners > 1:
        errors.append("QUIT owner: both FlushAndQuit and autorun.exit declared (exactly one allowed)")
    if quit_owners == 0:
        errors.append("QUIT owner: neither FlushAndQuit nor autorun.exit declared")

    # --- M-B1 autopilot driver rules (pure half; design "Spec-validation rules
    # for kind = autopilot"). The seam-kind rules above still apply to the seam
    # steps. A mission-kind step is exempt from the seam-verb / batch-owner /
    # quit-owner checks (it is neither a seam verb nor a BATCH/QUIT owner).
    mission = driver.get("mission")
    if is_autopilot:
        # EXACTLY ONE mission-kind step marks the handoff.
        if len(mission_step_indices) != 1:
            errors.append(
                "driver: kind 'autopilot' requires exactly one mission-kind step (found %d)"
                % (len(mission_step_indices),))
        # Mission ref present + filename-safe (a .py leaf; dots / traversal rejected).
        if not isinstance(mission, str) or not mission or not _MISSION_RE.match(mission):
            errors.append("driver.mission: missing or not filename-safe: %r" % (mission,))
        elif mission_schemas is not None and mission not in mission_schemas:
            # Unknown mission (the injected registry has no declared schema for it):
            # a boot would be wasted launching KSP for a mission that cannot run.
            # When mission_schemas is None this existence check is deferred to the
            # shell (the .py resolution is I/O).
            errors.append("driver.mission: unknown mission %r (no declared schema)" % (mission,))
        # Each mission step must FOLLOW a LoadGame (the FLIGHT handoff owner): the
        # mission cannot connect before KSP is in FLIGHT, so a mission step at index
        # 0 or before the first LoadGame is rejected.
        for mi in mission_step_indices:
            if first_loadgame_index is None or mi <= first_loadgame_index:
                errors.append(
                    "driver.steps[%d]: mission step must follow a LoadGame step "
                    "(no preceding LoadGame)" % (mi,))
        # missionParams: windows well-formed (min <= max) is structural and always
        # checked; required-keys + type/range are checked against the declared
        # schema only when it is injected (see _validate_mission_params).
        mission_schema = (mission_schemas or {}).get(mission) if isinstance(mission, str) else None
        errors.extend(_validate_mission_params(driver.get("missionParams", {}) or {}, mission_schema))
        # R10 STATIC tier over [driver.missionParams]. Same two checks as a step arg,
        # with the consumer index being the MISSION step's: params are substituted
        # immediately before spawn_mission, so any seam step BEFORE the handoff is a
        # legal source and any step after it (or the handoff itself) is not.
        mission_index = mission_step_indices[0] if mission_step_indices else len(steps)
        for path, value in _walk_mission_param_strings(driver.get("missionParams", {}) or {}):
            for token, reason in find_malformed_handle_tokens(value):
                errors.append(
                    "driver.missionParams.%s: %r is a malformed ${} token (%s); a "
                    "token that does not parse is handed to the mission VERBATIM"
                    % (path, token, reason))
            for _token, ref, _field in find_handle_refs(value):
                fault = handle_ref_fault(ref, mission_index, steps, step_labels)
                if fault:
                    errors.append("driver.missionParams.%s: %s" % (path, fault))
    else:
        # A mission-kind step only belongs under an autopilot driver.
        for mi in mission_step_indices:
            errors.append(
                "driver.steps[%d]: mission-kind step requires driver.kind 'autopilot'" % (mi,))
        if isinstance(skip_tail, bool):
            warnings.append(
                "driver.%s declared on a seam-kind driver: inert (there is no mission "
                "step whose UNMET outcome could skip a tail)"
                % (SKIP_TAIL_ON_UNMET_MISSION_KEY,))

    # MISPLACED-KEY guard for allowedAnomalies (same class as the
    # skipTailOnUnmetMission guard above, found 2026-07-26). The anomaly sweep
    # reads ``expectations.allowedAnomalies``, but a bare ``allowedAnomalies``
    # written after an ``[expectations.<sub>]`` header is TOML-scoped to that
    # sub-table and is silently never read.
    #
    # ERROR, not WARN. It shipped as a WARN for exactly one commit, while all 28
    # committed specs still carried the misplaced form and rejecting would have
    # invalidated the whole set. They were relocated in the same change that
    # promoted this, so the committed set validates clean and the check can be
    # hard. A warning is the wrong instrument here for three reasons:
    #   1. Nothing FAILS on a warning. The misplacement is invisible at exactly
    #      the moment it matters - a spec author declaring a tolerance believes
    #      it applies, and a green run then means "the anomaly did not happen",
    #      not "the anomaly was tolerated". S1.4 carried a dead
    #      polyline-orbit-overlap exception that way from its first commit.
    #   2. validate_spec runs BEFORE the KSP launch, so an error costs a fast
    #      pre-flight rejection with the fix named in the message - never a
    #      wasted run.
    #   3. The sub-table a bare key lands in depends on which header precedes it,
    #      so the trap re-arms every time a spec grows a new [expectations.<sub>]
    #      block. A hard gate is what makes it unrepeatable.
    # Checked over EVERY expectations sub-table, not just logContracts: the key
    # binds to whichever one it was written under.
    for sub_name, sub in sorted((expectations or {}).items()):
        if not isinstance(sub, dict) or "allowedAnomalies" not in sub:
            continue
        declared = sub.get("allowedAnomalies") or []
        errors.append(
            "expectations.%s.allowedAnomalies: allowedAnomalies belongs in "
            "[expectations], not [expectations.%s] (a bare key after that header "
            "is TOML-scoped to the sub-table, so the anomaly sweep never reads "
            "it). REQUIRED PLACEMENT: delete the key from under "
            "[expectations.%s] and write it in an explicit [expectations] table "
            "declared BEFORE every [expectations.<sub>] header, i.e. exactly "
            "`[expectations]` then `allowedAnomalies = %s` then the sub-tables%s"
            % (sub_name, sub_name, sub_name,
               # json renders a TOML-valid array (double quotes); repr() would
               # emit single quotes, which TOML rejects.
               json.dumps(list(declared)),
               "" if not declared
               else "; the declared exception(s) %s are INERT where they sit and "
                    "the sweep would run with none allowed" % (list(declared),)))

    # recordings.count is a { min, max } window. A bare int (`count = 35`) is NOT read
    # as an exact pin: evaluate_expectations skips any non-dict count (the pin never
    # gated) and run.py's verifier chain crashed on `.get("max")` (13 RW lanes INVALID
    # in the 2026-11-01 full run). Reject every other shape pre-launch.
    errors.extend(validate_recordings_count_spec(
        ((expectations or {}).get("recordings") or {}).get("count")))

    # The allowedAnomalies ENTRY shapes (bare token or { token, maxCount } budget).
    # Structural errors reject pre-launch for the same reason the misplaced-key guard
    # above does: a budget that silently fails to parse is a tolerance the author
    # believes is in force and is not. An inert declaration (a token the sweep can
    # never raise, e.g. the RETIRED icon-jump) is a WARNING, not an error - it costs
    # nothing at run time and hard-rejecting it would make a future token rename a
    # spec-invalid instead of a no-op.
    allowed_parse = parse_allowed_anomalies(expectations.get("allowedAnomalies") or [])
    errors.extend(allowed_parse.errors)
    warnings.extend(allowed_parse.warnings)

    # The REPORT-ONLY-by-default raw-Unity-exception scan's opt-in block. Declared
    # only by the armed allowlist pinned in UnityExceptionScanTests (do not restate
    # that roster's size here - it grows one arming decision at a time). Validated
    # here so an armed ceiling that would silently degrade to report-only
    # (misspelled key, non-int, negative) is a pre-launch rejection instead of a
    # gate everyone believes is on.
    if UNITY_EXCEPTIONS_BLOCK in expectations:
        errors.extend(validate_unity_exception_expectations(
            expectations.get(UNITY_EXCEPTIONS_BLOCK)))
        warnings.extend(unity_exception_expectation_warnings(
            expectations.get(UNITY_EXCEPTIONS_BLOCK)))

    # [expectations.analyzer] - the analyzer row's MODE (GUI census, 2026-09-10).
    # Same rationale as the block above: a malformed table must be a pre-launch
    # rejection, never a block that reads as gating-on while its author believed it
    # was off (or the reverse). Absent block = gating, which is every committed spec
    # but the two census lanes.
    if ANALYZER_BLOCK in expectations:
        errors.extend(validate_analyzer_expectations(
            expectations.get(ANALYZER_BLOCK)))

    # M-B2 ledger-oracle spec surface (design ~226): a malformed
    # [expectations.ledger] block must never launch KSP. The block surface is
    # checked directly; the per-entry surface DELEGATES to
    # oracle.parse_manifest_entries (2026-07-31), so a manifest that would red
    # post-flight as a hard PARSEK-FAIL(ledger) reds here instead - all but the
    # one funds fill-from-capture rule, which needs the produced log.
    if "ledger" in expectations:
        errors.extend(validate_ledger_expectations(expectations.get("ledger")))

    # [expectations.world.roster] (the career-ledger lane's roster sub-facet). Same
    # rationale as the ledger block: an unknown key or a scalar-string name list is a
    # claim that asserts nothing (or asserts per-character), so it must be a
    # pre-launch rejection rather than a flight that greens having proved nothing.
    world_block = expectations.get("world")
    if isinstance(world_block, dict) and "roster" in world_block:
        errors.extend(validate_world_roster_expectations(world_block.get("roster")))

    # M-C2 (R9) save-parse verifier spec surfaces: [expectations.rewind],
    # [expectations.recordings.structure], (gate 12)
    # [expectations.recordings.points] and [expectations.routes]. Same rationale
    # as the unityExceptions block above - a malformed window (or a non-bool
    # gating key) must be a pre-launch rejection, never a block that silently
    # evaluates as a no-op.
    if "rewind" in expectations:
        errors.extend(saveparse.validate_rewind_expectations(expectations.get("rewind")))
    recordings_block = expectations.get("recordings")
    if isinstance(recordings_block, dict) and saveparse.STRUCTURE_BLOCK in recordings_block:
        errors.extend(saveparse.validate_structure_expectations(
            recordings_block.get(saveparse.STRUCTURE_BLOCK)))
    if isinstance(recordings_block, dict) and saveparse.POINTS_BLOCK in recordings_block:
        errors.extend(saveparse.validate_points_expectations(
            recordings_block.get(saveparse.POINTS_BLOCK)))
    # The fifth block: recording SAMPLING quality (samplingq.py). An unknown
    # density is a pre-launch rejection, because every bound is derived from it.
    if isinstance(recordings_block, dict) and saveparse.SAMPLING_BLOCK in recordings_block:
        errors.extend(samplingq.validate_sampling_expectations(
            recordings_block.get(saveparse.SAMPLING_BLOCK)))
    # The sixth block: how each named vessel's recording ENDED (endingsq.py).
    if isinstance(recordings_block, dict) and saveparse.ENDINGS_BLOCK in recordings_block:
        errors.extend(endingsq.validate_endings_expectations(
            recordings_block.get(saveparse.ENDINGS_BLOCK)))
    # The fourth M-C2 block: the ROUTES node. Top-level beside `rewind` because
    # that is where it lives in the save.
    if saveparse.ROUTES_BLOCK in expectations:
        errors.extend(saveparse.validate_routes_expectations(
            expectations.get(saveparse.ROUTES_BLOCK)))
    # Declared-but-assertion-less UNARMED blocks degrade to an empty report row;
    # WARN like the unityExceptions precedent (armed-and-empty is a hard error
    # inside the validators above). The singular RESERVED `route` near-miss WARNs
    # too, now that a one-character slip is the difference between a gate and a
    # SKIPPED row.
    warnings.extend(saveparse.save_structure_expectation_warnings(expectations))
    warnings.extend(saveparse.reserved_route_block_warnings(expectations))

    # M-A7 render-composition verifier spec surface:
    # [expectations.renderComposition]. Same rationale as the two blocks above -
    # a malformed window, a non-bool gating key, an unknown warp-bucket / seam-kind
    # token, or an ARMED block with nothing assertable must be a pre-launch
    # rejection, never a block that silently evaluates as a no-op. The unarmed
    # assertion-less declaration is a WARNING, not an error: it still arms
    # PARSEK_RENDER_MANIFEST at launch and reports the measured facets, which is
    # exactly the reading run the arming workflow requires.
    if rendercompose.RENDER_COMPOSITION_BLOCK in expectations:
        errors.extend(rendercompose.validate_render_composition_expectations(
            expectations.get(rendercompose.RENDER_COMPOSITION_BLOCK)))
    warnings.extend(rendercompose.render_composition_expectation_warnings(expectations))

    # Ghost-lifecycle verifier spec surface: [expectations.ghostLifecycle]. Same
    # rationale as the three blocks above - a malformed window, a non-bool
    # `gating` / `requireBalanced`, or an uncompilable `destroyedReasons.forbidden`
    # pattern must be a pre-launch rejection, never a clause that silently
    # evaluates as a no-op. The regex compile in particular mirrors
    # `logContracts.required` / `forbidden`: a broken pattern discovered
    # post-flight costs a whole KSP boot, and an evaluator that swallowed the
    # error would report "nothing matched" for a clause that never ran.
    if ghostlife.GHOST_LIFECYCLE_BLOCK in expectations:
        errors.extend(ghostlife.validate_ghost_lifecycle_expectations(
            expectations.get(ghostlife.GHOST_LIFECYCLE_BLOCK)))
    # The TRACER coupling rides as a WARNING rather than an error, deliberately -
    # see the rationale on `ghost_lifecycle_expectation_warnings` (the vacuity
    # floor already reds the tracer-off run, and an error would refuse that
    # floor's own negative control).
    warnings.extend(ghostlife.ghost_lifecycle_expectation_warnings(
        expectations, steps))

    # Career-compare verifier spec surface: [expectations.careerCompare]
    # (careercmp.py). A malformed pair, an unknown facet in `known` / `minCompared`
    # or an unknown tolerance key is a pre-launch rejection; a pair file no
    # `SaveGame` step names is a warning (a mission may write it).
    if careercmp.CAREER_COMPARE_BLOCK in expectations:
        errors.extend(careercmp.validate_career_compare_expectations(
            expectations.get(careercmp.CAREER_COMPARE_BLOCK)))
    warnings.extend(careercmp.career_compare_expectation_warnings(expectations, steps))

    # Leak-soak verifier spec surface: [expectations.soak] (soakcheck.py). A malformed
    # block or an unknown metric is a pre-launch rejection; fewer MemoryProbe steps
    # labelled <probes><n> than minProbes is a warning (a mission may probe).
    if soakcheck.SOAK_BLOCK in expectations:
        errors.extend(soakcheck.validate_soak_expectations(
            expectations.get(soakcheck.SOAK_BLOCK)))
    warnings.extend(soakcheck.soak_expectation_warnings(expectations, steps))

    # Part ghost parity verifier spec surface: [expectations.partParity]
    # (partparity.py, design-part-ghost-parity.md section 10). Only `gating` is a key;
    # a declared block with no PartParitySweep step naming a literal label is refused,
    # because the row would have no sweep directory to judge.
    if partparity.PART_PARITY_BLOCK in expectations:
        errors.extend(partparity.validate_part_parity_expectations(
            expectations.get(partparity.PART_PARITY_BLOCK), steps))

    # VERB / BLOCK COUPLING. `PARSEK_RENDER_MANIFEST` is armed at launch by the
    # DECLARATION of [expectations.renderComposition] and by nothing else, so a
    # spec that drives ExportRenderManifest expecting OK without declaring the
    # block asks a recorder that was never armed to write a manifest, and then
    # nobody reads the result. Every symptom of that is quiet: the export either
    # refuses (reading as a driver-arg problem) or writes something the run JSON
    # carries no row for, while the verifier that exists to read it stays a blank
    # REPORT. Rejected PRE-LAUNCH, with the two fixes named.
    #
    # `expect = "REJECTED"` stays LEGAL - that is the negative-control shape, a
    # lane proving the verb declines while the recorder is unarmed, and it asserts
    # something precisely BECAUSE no block is declared.
    if rendercompose.RENDER_COMPOSITION_BLOCK not in expectations:
        for i, step in enumerate(steps):
            step = step or {}
            if step.get("cmd") != RENDER_MANIFEST_EXPORT_VERB:
                continue
            if step.get("expect") != "OK":
                continue
            errors.append(
                "driver.steps[%d] %s expects OK but the spec declares no "
                "[expectations.%s] block: the recorder is armed by that "
                "declaration alone, so this run exports nothing and no verifier "
                "reads it - declare the block, or expect REJECTED (the "
                "unarmed-recorder negative control)"
                % (i, RENDER_MANIFEST_EXPORT_VERB,
                   rendercompose.RENDER_COMPOSITION_BLOCK))

    # A SUM-model [expectations.ledger] block cannot be modeled across an in-run
    # rewind or a merge-dialog answer: InvokeRewind / InvokeRewindToLaunch restore a
    # quicksave and AnswerMergeDialog commits or discards the rewound attempt, so part
    # of the committed ledger ends up AHEAD of the save's clock, and the stock pools
    # then show the reservation-aware available amount, not seed + every delta.
    # Pairing the sum model with those verbs is a hard spec error (never launch KSP
    # for an unassertable run). A block declaring `timeline = "rewind-aware"` places
    # every entry on the clock and expects the design's available-at-end-UT pools
    # (oracle.compute_expected_rewind_aware), so it may pair with all three. TimeJump
    # stays allowed under the sum model (a forward jump keeps the sum valid). M-A5
    # integration item 1, TC-4.
    #
    # SCOPE: this check sees only `driver.steps`. A MISSION that drives a rewind over
    # the seam bridge (GS-4's kx_rewind_watch) is invisible to it; a lane pairing a
    # bridge-driven rewind with a sum-model ledger block is NOT refused here, because
    # spec validation cannot know a mission's emitted verbs statically.
    ledger_block_for_pairing = expectations.get("ledger")
    rewind_aware_ledger = (isinstance(ledger_block_for_pairing, dict)
                           and ledger_block_for_pairing.get(LEDGER_TIMELINE_KEY)
                           == "rewind-aware")
    if "ledger" in expectations and not rewind_aware_ledger:
        for i, step in enumerate(steps):
            scmd = (step or {}).get("cmd")
            if scmd in ("InvokeRewind", "InvokeRewindToLaunch", "AnswerMergeDialog"):
                errors.append(
                    "driver.steps[%d].cmd: %r cannot pair with a sum-model "
                    "[expectations.ledger] -- a rewind/merge leaves part of the ledger in "
                    "the committed future, which the seed+manifest sum cannot model; "
                    "declare timeline = \"rewind-aware\" (with ut on every entry)" % (i, scmd))

    # Dimensions covered: every key + value present in the registry.
    dims = spec.get("dimensionsCovered", {}) or {}
    for dim, values in dims.items():
        reg_vals = _registry_values(registry, dim)
        if reg_vals is None:
            errors.append("dimensionsCovered: unknown dimension %r" % (dim,))
            continue
        for v in values or []:
            if v not in reg_vals:
                errors.append("dimensionsCovered.%s: unknown value %r" % (dim, v))

    # Runtime budget + retry policy.
    runtime = spec.get("runtime", {}) or {}
    budget_seconds = runtime.get("budgetSeconds")
    if not isinstance(budget_seconds, (int, float)) or budget_seconds <= 0:
        errors.append("runtime.budgetSeconds: %r must be > 0" % (budget_seconds,))
    # Optional per-run window size (`screenResolution`) plus the known-key check
    # that keeps a misspelled opt-in from silently reading as "not declared".
    errors.extend(validate_screen_resolution(runtime))
    errors.extend(validate_recording_ends_in_background(spec))

    retry = spec.get("retry", {}) or {}
    if retry.get("policy") not in RETRY_POLICIES:
        errors.append("retry.policy: %r not in %s" % (retry.get("policy"), list(RETRY_POLICIES)))

    # Expected-fail bug id: WARN (not hard-fail) if unresolvable.
    exp_fail = spec.get("expectedFail", {}) or {}
    bug_id = exp_fail.get("bugId", "") or ""
    if bug_id and bug_ids is not None and bug_id not in bug_ids:
        warnings.append("expectedFail.bugId: %r not resolvable in the todo doc (dangling key)" % (bug_id,))
    # Optional expectedFail.subkind narrows the signature match to one PARSEK-FAIL
    # class (S2); an unknown subkind is a hard error (it could never match).
    ef_subkind = exp_fail.get("subkind", "") or ""
    if ef_subkind and ef_subkind not in PARSEK_FAIL_SUBKINDS:
        errors.append("expectedFail.subkind: %r not in %s"
                      % (ef_subkind, list(PARSEK_FAIL_SUBKINDS)))
    # Unknown keys + the optional per-token signature (expectedFail.mismatches).
    errors.extend(validate_expected_fail_block(exp_fail, spec.get("expectations")))

    # Optional [harvest] block: the produced-save snapshot opt-out. Absent on
    # every committed spec (the default is SNAPSHOT), so this only ever fires
    # for a spec that went out of its way to declare one. Typed strictly: a
    # misspelled key here would silently read as "no opt-out", which is the
    # benign direction, but a spec that MEANT to opt out and did not deserves
    # to be told at validation rather than to find a snapshot in results/.
    harvest = spec.get(SAVE_SNAPSHOT_SPEC_SECTION, {}) or {}
    if not isinstance(harvest, dict):
        errors.append("%s: must be a table" % SAVE_SNAPSHOT_SPEC_SECTION)
    else:
        unknown = sorted(k for k in harvest if k != SAVE_SNAPSHOT_SPEC_KEY)
        if unknown:
            errors.append("%s: unknown key(s) %s (accepted: %s)"
                          % (SAVE_SNAPSHOT_SPEC_SECTION, unknown,
                             [SAVE_SNAPSHOT_SPEC_KEY]))
        snap = harvest.get(SAVE_SNAPSHOT_SPEC_KEY)
        if snap is not None and not isinstance(snap, bool):
            errors.append("%s.%s: %r must be a boolean"
                          % (SAVE_SNAPSHOT_SPEC_SECTION, SAVE_SNAPSHOT_SPEC_KEY, snap))

    return SpecValidation(len(errors) == 0, tuple(errors), tuple(warnings))


# ---------------------------------------------------------------------------
# Scenario selection (design Scenario selection / select_scenarios). Pure.
# ---------------------------------------------------------------------------

# A cadence maps to a tier set (design section 10). per-pr is analyzer-on-fixtures
# only (no KSP), but at the SELECTION layer it resolves to the perpr tier specs.
# NOTE: the ON_REQUEST_TIERS ("operator", "longhaul") are intentionally in NO set
# here - their specs are never picked up by a cadence and run only under an explicit
# `--tier operator` / `--tier longhaul` / `--id`.
CADENCE_TIERS: Dict[str, Tuple[str, ...]] = {
    "per-pr": ("perpr",),
    "daily": ("daily",),
    "nightly": ("daily", "nightly"),
    "weekly": ("perpr", "daily", "nightly", "weekly"),
}


def select_scenarios(specs: Sequence[Dict], expr: str) -> List[Dict]:
    """Select scenarios by ``--id X`` / ``--tier T`` / ``--tag G`` / ``--cadence C``.

    ``expr`` is a "<kind> <value>" string. Selection is deterministic (input
    order preserved) so the exact set a cadence resolves to is unit-testable
    (design: a cadence must never silently drop or add scenarios). An unknown
    kind or an unmatched value yields an empty list.
    """
    parts = (expr or "").strip().split(None, 1)
    if len(parts) != 2:
        return []
    kind, value = parts[0], parts[1].strip()

    def _matches(spec: Dict) -> bool:
        if kind == "--id":
            return spec.get("id") == value
        if kind == "--tier":
            return spec.get("tier") == value
        if kind == "--tag":
            return value in (spec.get("tags", []) or [])
        if kind == "--cadence":
            tiers = CADENCE_TIERS.get(value)
            return tiers is not None and spec.get("tier") in tiers
        return False

    return [s for s in specs if _matches(s)]


# An explicit ordered id list (`run.py --ids-file`): the selection a planned run
# hands run.py, e.g. `tools/tier_runner.py --tier full`. Unlike select_scenarios it
# keeps the LIST's order, since the planner decided it, and reports the ids no
# loaded spec carries instead of dropping them silently (a spec deleted between a
# plan and its resume must show up in the log, not shrink the run unseen).
def parse_ids_file_text(text: str) -> List[str]:
    """The ids an ids file names, in file order: one per line, surrounding blanks
    stripped, blank lines and ``#`` comment lines skipped, a repeated id kept once
    (its first position)."""
    out: List[str] = []
    seen = set()
    for raw in (text or "").splitlines():
        line = raw.strip()
        if not line or line.startswith("#"):
            continue
        if line in seen:
            continue
        seen.add(line)
        out.append(line)
    return out


def select_scenarios_by_ids(specs: Sequence[Dict],
                            ids: Sequence[str]) -> Tuple[List[Dict], List[str]]:
    """``(selected, unknown)``: the specs named by ``ids`` in ``ids`` order, and the
    ids no spec carries (in ``ids`` order). A repeated id selects once."""
    by_id: Dict[str, Dict] = {}
    for spec in specs:
        sid = spec.get("id")
        if isinstance(sid, str) and sid not in by_id:
            by_id[sid] = spec
    selected: List[Dict] = []
    unknown: List[str] = []
    seen = set()
    for sid in ids:
        if sid in seen:
            continue
        seen.add(sid)
        spec = by_id.get(sid)
        if spec is None:
            unknown.append(sid)
        else:
            selected.append(spec)
    return selected, unknown


# A stop request: a file in results/ that asks a running selection to stop at the
# next lane boundary (`tools/tier_runner.py --stop` writes it). The lane in flight,
# its post-quit verification and a queued attempt-2 retry of a lane that already
# flew all finish; only lanes that have not started are dropped, and they get NO
# result row (a planned full run resumes them with `--resume`). run.py deletes the
# file when it honours it and at selection start (a request left over from a run
# that already ended must not stop the next one).
STOP_REQUEST_FILENAME = "stop-request"
STOP_HONOURED_MARKER = "stop request honoured"


def format_stop_honoured_line(ran_count: int, dropped: int) -> str:
    """The one harness line a honoured stop request writes. tier_runner keys on
    ``STOP_HONOURED_MARKER``; the counts follow it as ``key=value`` tokens."""
    return "%s: stopping after %d scenario(s); dropped=%d unstarted scenario(s) " \
           "(no result rows; resume a planned full run with tier_runner --resume)" \
           % (STOP_HONOURED_MARKER, ran_count, dropped)


# ---------------------------------------------------------------------------
# Instance admission (design Instance admission, reusing the M-A6 provlib pure
# functions so the harness and the provisioner diff the SAME projection).
# ---------------------------------------------------------------------------

import os as _os  # noqa: E402  (kept local to the admission/provlib coupling)
import sys as _sys  # noqa: E402

_PROVISION_DIR = _os.path.abspath(
    _os.path.join(_os.path.dirname(_os.path.abspath(__file__)), "..", "provision"))
if _PROVISION_DIR not in _sys.path:
    _sys.path.insert(0, _PROVISION_DIR)
import provlib  # noqa: E402  (the M-A6 pure sibling; admission reuse, design)
import saveparse  # noqa: E402  (the M-C2/R9 pure sibling; save-parse spec-surface validation lives there so validator + evaluator share one vocabulary)
import savepatch  # noqa: E402  (the pure FLIGHTSTATE patcher behind [[fixture.liveState]]; same rule - the module that APPLIES the block validates its spec surface)
import rendercompose  # noqa: E402  (the M-A7 pure sibling; same reason - the render-composition spec surface is validated by the module that evaluates it)
import ghostlife  # noqa: E402  (the ghost-lifecycle pure sibling; same reason - the [expectations.ghostLifecycle] surface is validated by the module that evaluates it)
import careercmp  # noqa: E402  (the career-compare pure sibling; the [expectations.careerCompare] surface is validated by the module that evaluates it)
import soakcheck  # noqa: E402  (the leak-soak pure sibling; the [expectations.soak] surface is validated by the module that evaluates it)
import partparity  # noqa: E402  (the part ghost parity pure sibling; same reason - the [expectations.partParity] surface is validated by the module that evaluates it)
import samplingq  # noqa: E402  (the recording-sampling pure sibling; same reason - the [expectations.recordings.sampling] surface is validated by the module that evaluates it)
import endingsq  # noqa: E402  (the recording-ending pure sibling; the [expectations.recordings.endings] surface is validated by the module that evaluates it)


def build_expected_admission(
    profile_name: str,
    ksp_version: str,
    components: Dict,
    settings_deltas: Dict,
    dev_sourced_mods: Dict,
) -> Dict:
    """Assemble the admission-relevant projection the harness expects for a run.

    This is the PURE half of the S11 expected-manifest construction recipe: the
    harness does NOT hand-author pins; run.py computes the hashed ``components``
    (incl. the CURRENT build's Parsek.dll hash), the applied ``settings_deltas``,
    and the ``dev_sourced_mods`` hashes exactly the way the provisioner stamps
    the on-disk manifest (that hashing is I/O, done in the shell), then feeds
    them here. The result is shaped so ``provlib.project_admission`` /
    ``provlib.compare_manifest`` diff it against the on-disk manifest field for
    field. Consequence (design policy): a Parsek rebuild changes the DLL hash, so
    the instance must be re-provisioned before the harness runs or admission
    correctly reds the run as drifted.
    """
    return {
        "profile": profile_name,
        "kspVersion": ksp_version,
        "components": components,
        "settingsDeltasApplied": settings_deltas,
        "devSourcedMods": dev_sourced_mods,
    }


@dataclass(frozen=True)
class AdmissionDecision:
    admitted: bool
    subkind: str  # "" | "manifest-missing" | "provision-incomplete" | "drift"
    diff: Tuple  # provlib.ManifestDiff tuple


# The reference-DLL check (todo HARNESS-MODDED-COMPAT-NEVER-PROVISIONED). Neither
# run.py nor tools/tier_runner.py provisions an instance, and the manifest check
# above only catches a DLL changed AFTER that instance's own provision, so a
# secondary instance (modded-compat) flew whatever Parsek.dll it last received:
# on 2026-10-12 a two-week-old build. stock-minimal is the instance every routine
# provision targets (CLAUDE.md, tier_runner's PROVISION_HINT), so its DEPLOYED
# Parsek.dll stands for the current build: any other instance whose deployed DLL
# hash differs from it is refused pre-boot as drift. Skipped when either DLL is
# absent (no reference to compare with) and for the reference instance DIR itself
# (``automation/stock-minimal``); every other install, the stock-minimal copies
# ``automation/stock-minimal-<k>`` included, is compared with it.
REFERENCE_DLL_PROFILE = "stock-minimal"
REFERENCE_DLL_DIFF_FIELD = "deployedParsekDll.sha256.vsReference"


def provision_command_hint(profile: str, copy: int = 1) -> str:
    """The operator command that re-provisions ``profile`` (a HUMAN call); copy
    k >= 2 of a profile is the install slot ``<profile>-<k>``."""
    hint = "cd harness && python provision/provision.py --profile %s" % profile
    if isinstance(copy, int) and copy >= 2:
        hint += " --copy %d" % copy
    return hint


def decide_reference_dll_drift(profile: Optional[str], instance_dll_sha: Optional[str],
                               reference_dll_sha: Optional[str],
                               same_instance: bool = False) -> Optional["provlib.ManifestDiff"]:
    """The admission diff entry for a secondary instance whose deployed Parsek.dll
    differs from the reference instance's, or None (the reference instance DIR
    itself, either hash unknown, or a match). ``expected`` is the reference
    hash, ``actual`` this instance's. Keyed on the instance DIR, not the
    profile: copy 2 of stock-minimal (``automation/stock-minimal-2``) is a
    secondary instance like any other, and is compared with copy 1."""
    if same_instance:
        return None
    if not instance_dll_sha or not reference_dll_sha:
        return None
    if instance_dll_sha.lower() == reference_dll_sha.lower():
        return None
    return provlib.ManifestDiff(REFERENCE_DLL_DIFF_FIELD, reference_dll_sha,
                               instance_dll_sha, "changed")


def admit_instance(
    expected: Dict,
    actual_manifest: Optional[Dict],
    incomplete_marker: bool = False,
    reference_dll_diff: Optional["provlib.ManifestDiff"] = None,
) -> AdmissionDecision:
    """Admit (or refuse) an instance before any KSP launch (design edge 6).

    A missing manifest, a ``.provision-incomplete`` marker beside it, or a
    NONEMPTY field-level diff from ``provlib.compare_manifest`` means the instance
    is not the one the scenario assumes -> refuse with INVALID(admission), NO
    launch. ``reference_dll_diff`` (decide_reference_dll_drift) joins that diff:
    a secondary instance carrying another build than the reference instance is
    drift too. Empty diff (and no marker/missing) -> admit. Classifying this
    INVALID (not PARSEK-FAIL) keeps environment drift out of the Parsek-defect
    bucket.
    """
    if actual_manifest is None:
        return AdmissionDecision(False, "manifest-missing", tuple())
    if incomplete_marker:
        return AdmissionDecision(False, "provision-incomplete", tuple())
    diff = tuple(provlib.compare_manifest(expected, actual_manifest))
    if reference_dll_diff is not None:
        diff = diff + (reference_dll_diff,)
    if diff:
        return AdmissionDecision(False, "drift", diff)
    return AdmissionDecision(True, "", tuple())


# ---------------------------------------------------------------------------
# Instance settings-sidecar baseline (the tracer-leak fix). Pure.
#
# THE LEAK. `SetSetting` does NOT only mutate the live per-save GameParameters:
# seven of the twelve whitelisted settings (Parsek's SettingWhitelist
# PersistenceRoute.GameParametersPlusSidecar) are ALSO written to the
# INSTANCE-WIDE `GameData/Parsek/PluginData/settings.cfg`, and Parsek's
# ParsekScenario.OnLoad applies that sidecar OVER whatever the loaded save
# carries. So one scenario's `SetSetting mapRenderTracing=true` silently pins the
# per-frame map/TS render tracer ON for EVERY later run on that instance -
# including multi-thousand-second autopilot flights that never asked for it, and
# whose anomaly sweep then gates on a tracer they did not declare. This was
# observed live: the automation instance's sidecar held exactly
# `mapRenderTracing = True` after S1.4.
#
# THE SECOND HALF OF THE LEAK. EIGHT of the eleven committed fixture saves ALSO
# carry `mapRenderTracing = True` inside their own GameParameters ParsekSettings
# node (they were harvested from a dev save with tracing on). The three that do
# NOT carry the key at all are fresh-career, fresh-sandbox and fresh-science.
# So for the eight, even a pristine sidecar would leave the tracer on for every
# flight off that fixture. Deleting the sidecar therefore does NOT fix it; only
# an explicit stored OFF does, because the sidecar is the layer that WINS over
# the save.
#
# THE FIX. run.py writes this deterministic baseline (the three diagnostic
# tracers pinned OFF) into the sidecar at STAGE, before launch, and again at
# TEARDOWN in the per-attempt finally. A scenario that wants a tracer declares it
# with its own SetSetting step, which is honoured for that run and reverted after
# it. Idempotent and self-healing: a run killed hard enough to skip teardown is
# cleaned by the next run's stage.
#
# THE ONE PINNED-ON KEY. `writeReadableSidecarMirrors` defaults OFF for players
# since 2026-09-26, but automation needs the readable `.prec.txt` mirrors: the
# fixture builders under harness/tools refuse a harvest whose trajectories have no
# mirror, and OptimizerTransferCohesionTests globs every fixture's `*.prec.txt`.
# The baseline therefore stamps it True (PINNED_ON_SETTING_KEYS). That changes
# nothing for a fixture that already carries the key (every one that does carries
# True) and keeps the ten that carry none on the old ON default.
#
# Every other sidecar-tracked setting stays unset, so the fixture's own values
# continue to govern it: verboseLogging, samplingDensity and ghostAudioVolume
# (the retired autoBackupExistingSaves /
# showCommittedFutureOverlays / blockCommittedActions keys are no longer read by
# the mod at all).
# ---------------------------------------------------------------------------

# Path of the sidecar RELATIVE to the instance directory (the shell joins it).
SETTINGS_SIDECAR_RELPATH: Tuple[str, ...] = (
    "GameData", "Parsek", "PluginData", "settings.cfg")

# The diagnostic tracer flags, pinned OFF. Values are written exactly as Parsek's
# ParsekSettingsPersistence.Save emits them (bool.ToString() -> "True"/"False");
# its reader is bool.TryParse, which accepts either casing.
TRACER_SETTING_KEYS: Tuple[str, ...] = (
    "ghostRenderTracing", "mapRenderTracing", "ledgerTracing")

# Sidecar-tracked settings the baseline pins ON (see the section comment above).
PINNED_ON_SETTING_KEYS: Tuple[str, ...] = ("writeReadableSidecarMirrors",)


def render_settings_sidecar_baseline() -> str:
    """The exact settings.cfg body the harness stages: the three tracer flags
    pinned False and the readable-mirror flag pinned True, nothing else.

    The file format is ConfigNode CONTENTS ONLY (no node-name wrapper) - that is
    what ConfigNode.Save writes and what ConfigNode.Load expects back, and it is
    the shape the live instance's leaked file had.
    """
    return ("".join("%s = False\n" % key for key in TRACER_SETTING_KEYS)
            + "".join("%s = True\n" % key for key in PINNED_ON_SETTING_KEYS))


def parse_settings_sidecar(text: Optional[str]) -> Dict[str, str]:
    """Parse a settings.cfg body into {key: raw-value}.

    Tolerant on purpose (this only ever feeds a LOG line, never a decision that
    could red a run): blank lines, comment lines and brace lines are ignored, and
    a duplicate key keeps the LAST occurrence, matching ConfigNode.GetValue's
    single-value read being last-write-wins for our single-writer file.
    """
    out: Dict[str, str] = {}
    for raw in (text or "").splitlines():
        line = raw.strip()
        if not line or line.startswith("//") or line in ("{", "}"):
            continue
        if "=" not in line:
            continue
        key, _, value = line.partition("=")
        key = key.strip()
        if key:
            out[key] = value.strip()
    return out


def settings_sidecar_tracers_on(text: Optional[str]) -> List[str]:
    """The tracer keys the given sidecar body leaves switched ON, in
    TRACER_SETTING_KEYS order.

    Used to make the leak VISIBLE in the harness log when the baseline is
    written: an empty list means the instance was already clean, a non-empty one
    names exactly which tracer a previous run (or a hand edit) left on. Anything
    other than a parseable true is treated as not-on, mirroring the mod's
    bool.TryParse-or-default read.
    """
    values = parse_settings_sidecar(text)
    return [k for k in TRACER_SETTING_KEYS
            if values.get(k, "").strip().lower() == "true"]


# ---------------------------------------------------------------------------
# Per-run KSP window resolution (`[runtime] screenResolution`). Pure.
#
# WHY A SPEC KEY. The provisioned instance's `settings.cfg` pins the window at
# 1280x720 (profiles/stock-minimal.toml), and every lane inherits it. The GUI
# census photographs Parsek windows wider or taller than that (Missions floors at
# 1355 px, Logistics at 1410 px, several Settings states run past 720 px), so
# those frames are cropped. A census lane opts in to a larger window; no other
# lane changes, because the render-composition and map lanes may depend on pixel
# sizes.
#
# WHY settings.cfg AND NOT UNITY LAUNCH ARGS. KSP overrides the window size from
# its own settings: `GameSettings.ApplyEngineSettings` starts
# `WaitAndSetResolution`, which calls `Screen.SetResolution(SCREEN_RESOLUTION_WIDTH,
# SCREEN_RESOLUTION_HEIGHT, FULLSCREEN)` ten frames after boot (decompiled, KSP
# 1.12.5). A `-screen-width` / `-screen-height` argument only sizes those first
# ten frames. So the run patches the three keys in the instance settings.cfg at
# STAGE and puts the original values back at TEARDOWN.
#
# CRASH SAFETY. Before the patch the shell writes a restore marker next to
# settings.cfg holding the ORIGINAL values of the three keys (marker first, patch
# second, so a crash between the two leaves a marker whose restore is a no-op).
# Every run's STAGE restores from a marker it finds before doing anything else,
# so a run whose teardown never executed (the harness process itself killed) is
# healed by the next run on the instance, whatever that run declares. Only the
# three key values are rewritten, never the whole file, so the restore cannot
# roll back anything provisioning or KSP wrote in between.
# ---------------------------------------------------------------------------

SCREEN_RESOLUTION_SPEC_KEY = "screenResolution"

# The [runtime] keys validate_spec accepts. A misspelled `screenResolution`
# would otherwise read as "no opt-in" and silently capture at 1280x720.
KSP_SETTINGS_SPEC_KEY = "kspSettings"
# `exclusive = true`: the lane moves the OS cursor or takes the foreground, so the
# parallel runner (tools/parallel_runner.py, lib/parallel.py) flies it alone, last.
EXCLUSIVE_SPEC_KEY = "exclusive"
RUNTIME_SPEC_KEYS: Tuple[str, ...] = (
    "budgetSeconds", SCREEN_RESOLUTION_SPEC_KEY, KSP_SETTINGS_SPEC_KEY,
    EXCLUSIVE_SPEC_KEY)

# The sizes a spec may ask for. 1280x720 is the provisioned default (declaring it
# is a no-op); 1920x1080 is the GUI census frame. A closed set, so a lane cannot
# ask for a window size nobody reviewed.
ALLOWED_SCREEN_RESOLUTIONS: Tuple[str, ...] = ("1280x720", "1920x1080")

# The KSP settings.cfg keys a screen override touches, in write order.
KSP_SCREEN_SETTING_KEYS: Tuple[str, ...] = (
    "SCREEN_RESOLUTION_WIDTH", "SCREEN_RESOLUTION_HEIGHT", "FULLSCREEN")

# The restore marker, next to the instance-root settings.cfg.
KSP_SCREEN_RESTORE_MARKER = provlib.KSP_SCREEN_RESTORE_MARKER

_SCREEN_RES_RE = re.compile(r"^([1-9][0-9]{2,4})x([1-9][0-9]{2,4})$")


def parse_screen_resolution(value: Any) -> Optional[Tuple[int, int]]:
    """`"1920x1080"` -> (1920, 1080); anything else -> None."""
    if not isinstance(value, str):
        return None
    m = _SCREEN_RES_RE.match(value.strip())
    if not m:
        return None
    return int(m.group(1)), int(m.group(2))


def validate_screen_resolution(runtime: Dict) -> List[str]:
    """Spec errors for the `[runtime]` table: unknown keys, and a
    `screenResolution` outside ALLOWED_SCREEN_RESOLUTIONS."""
    errors: List[str] = []
    runtime = runtime or {}
    for key in sorted(runtime):
        if key not in RUNTIME_SPEC_KEYS:
            errors.append("runtime.%s: unknown key (known: %s)"
                          % (key, ", ".join(RUNTIME_SPEC_KEYS)))
    if SCREEN_RESOLUTION_SPEC_KEY in runtime:
        value = runtime[SCREEN_RESOLUTION_SPEC_KEY]
        if not isinstance(value, str) or value not in ALLOWED_SCREEN_RESOLUTIONS:
            errors.append("runtime.%s: %r not in %s"
                          % (SCREEN_RESOLUTION_SPEC_KEY, value,
                             list(ALLOWED_SCREEN_RESOLUTIONS)))
    if EXCLUSIVE_SPEC_KEY in runtime and not isinstance(runtime[EXCLUSIVE_SPEC_KEY], bool):
        errors.append("runtime.%s: %r must be true or false"
                      % (EXCLUSIVE_SPEC_KEY, runtime[EXCLUSIVE_SPEC_KEY]))
    errors.extend(validate_ksp_gameplay_settings(runtime))
    return errors


def spec_screen_resolution(spec: Dict) -> Optional[Tuple[int, int]]:
    """The window size a spec asks for, or None when it declares none (the
    instance's own settings.cfg then governs, unchanged)."""
    runtime = (spec or {}).get("runtime") or {}
    value = runtime.get(SCREEN_RESOLUTION_SPEC_KEY)
    if not isinstance(value, str) or value not in ALLOWED_SCREEN_RESOLUTIONS:
        return None
    return parse_screen_resolution(value)


def fit_screen_resolution(requested: Tuple[int, int],
                          work_area: Optional[Tuple[int, int]],
                          chrome: Tuple[int, int] = (0, 0)
                          ) -> Tuple[Tuple[int, int], bool]:
    """Clamp a requested windowed client size to what the desktop work area can
    host once the window frame (`chrome` = extra width, extra height) is added.

    Returns ((width, height), clamped). An unknown work area (None, a non-Windows
    host, a failed probe) leaves the request unchanged: the clamp is a courtesy,
    and a window a little larger than the work area still renders. Each axis is
    clamped on its own (1920x1080 on a 1080p desktop with a taskbar becomes about
    1904x1017 once the frame is added),
    never scaled by aspect, because the census wants the widest frame it can get.
    """
    w, h = int(requested[0]), int(requested[1])
    if not work_area:
        return (w, h), False
    max_w = int(work_area[0]) - int(chrome[0])
    max_h = int(work_area[1]) - int(chrome[1])
    if max_w <= 0 or max_h <= 0:
        return (w, h), False
    fw, fh = min(w, max_w), min(h, max_h)
    return (fw, fh), (fw, fh) != (w, h)


_KSP_SETTING_LINE_RE = re.compile(r"^([ \t]*)([A-Za-z0-9_]+)([ \t]*=[ \t]*)(.*?)(\r?)$")


def _ksp_settings_top_level_lines(lines: Sequence[str]):
    """Yield (index, match) for every top-level `KEY = value` line. Lines inside
    a `{ }` block (the key-binding nodes) are not top-level."""
    depth = 0
    for i, raw in enumerate(lines):
        stripped = raw.strip()
        if stripped.startswith("{"):
            depth += 1
            continue
        if stripped.startswith("}"):
            depth = max(0, depth - 1)
            continue
        if depth:
            continue
        m = _KSP_SETTING_LINE_RE.match(raw)
        if m:
            yield i, m


def read_ksp_settings_values(text: Optional[str],
                             keys: Sequence[str] = KSP_SCREEN_SETTING_KEYS
                             ) -> Dict[str, str]:
    """The top-level values of `keys` in a KSP settings.cfg body (or in a
    restore marker, which uses the same `KEY = value` shape). A duplicate key
    keeps its first occurrence, which is the one the rewrite below touches."""
    wanted = set(keys)
    out: Dict[str, str] = {}
    for _, m in _ksp_settings_top_level_lines((text or "").split("\n")):
        if m.group(2) in wanted and m.group(2) not in out:
            out[m.group(2)] = m.group(4).strip()
    return out


def rewrite_ksp_settings_values(text: str, values: Dict[str, str]) -> str:
    """Return `text` with the first top-level line of each key in `values` set to
    the new value. Everything else - other keys, indentation, the spacing around
    `=`, CRLF vs LF line endings - is preserved byte for byte, so restoring the
    original values yields the original file whenever it carried every key. A
    key with no line is appended at the end, in the file's own newline
    convention; the restore marker does not record it, so it stays after the
    restore (a provisioned settings.cfg carries all three screen keys)."""
    lines = text.split("\n")
    done: Set[str] = set()
    for i, m in list(_ksp_settings_top_level_lines(lines)):
        key = m.group(2)
        if key in values and key not in done:
            lines[i] = "%s%s%s%s%s" % (m.group(1), key, m.group(3),
                                       values[key], m.group(5))
            done.add(key)
    out = "\n".join(lines)
    missing = [k for k in values if k not in done]
    if not missing:
        return out
    nl = "\r\n" if "\r\n" in text else "\n"
    if out and not out.endswith("\n"):
        out += nl
    return out + "".join("%s = %s%s" % (k, values[k], nl) for k in missing)


def screen_setting_values(size: Tuple[int, int]) -> Dict[str, str]:
    """The settings.cfg values that put KSP in a windowed `size` window.
    `FULLSCREEN` is written as KSP writes a bool (`bool.ToString()`)."""
    return {"SCREEN_RESOLUTION_WIDTH": str(int(size[0])),
            "SCREEN_RESOLUTION_HEIGHT": str(int(size[1])),
            "FULLSCREEN": "False"}


def render_screen_restore_marker(original: Dict[str, str]) -> str:
    """The restore marker body: the ORIGINAL values of the screen keys the run is
    about to overwrite, in `KEY = value` form. A key the file did not carry is
    left out, so the restore never invents one."""
    return "".join("%s = %s\n" % (k, original[k])
                   for k in KSP_SCREEN_SETTING_KEYS if k in original)


# ---------------------------------------------------------------------------
# Per-run KSP GAMEPLAY settings (`[runtime] kspSettings`). Pure.
#
# WHY. The game-settings test axis flies a lane at a stock setting the shared
# provisioned instance does not carry (a vessel budget small enough to bind, the
# KSC declutter toggled). Re-provisioning the shared instance for one lane would
# move every sibling lane; a per-run delta leaves the profile values in force
# for everyone else, exactly as `screenResolution` does for the window size.
#
# HOW. The same patch / restore contract as the screen override above, on its
# own marker (`settings.cfg.harness-gameplay-restore`) so the two opt-ins never
# share state: marker first holding the ORIGINAL values, patch second, restore
# at teardown and at the start of EVERY run's stage (a killed run is healed by
# the next one). Only the declared key values are rewritten.
#
# A CLOSED KEY SET. Each key is one a settings-axis lane has a stated reason to
# move, with a value validator; a lane cannot rewrite an arbitrary settings.cfg
# key (the render and physics keys the profile pins stay out of reach).
#   MAX_VESSELS_BUDGET - int >= -1 (stock: -1 = no limit; the dropdown offers
#                        0, 25, 50 ...; settings.cfg takes any int).
#   DECLUTTER_KSC      - bool, written as KSP writes one (`True` / `False`).
#   UI_SCALE           - number in [0.5, 3.0] (stock's UI Scale slider; Parsek's
#                        IMGUI windows follow it, todo S10). Written as the shortest
#                        decimal (`1.5`, `2`).
# Unlike the screen override, a gameplay delta the shell cannot apply makes the
# run INVALID(staging): a lane measuring a budget it did not get would read a
# green that proves nothing.
# ---------------------------------------------------------------------------

KSP_GAMEPLAY_SETTING_KEYS: Tuple[str, ...] = ("MAX_VESSELS_BUDGET", "DECLUTTER_KSC", "UI_SCALE")

KSP_UI_SCALE_MIN = 0.5
KSP_UI_SCALE_MAX = 3.0

KSP_GAMEPLAY_RESTORE_MARKER = provlib.KSP_GAMEPLAY_RESTORE_MARKER


def _canonical_ksp_gameplay_value(key: str, value: Any) -> Optional[str]:
    """The settings.cfg text for one declared value, or None when invalid."""
    if key == "MAX_VESSELS_BUDGET":
        if isinstance(value, bool) or not isinstance(value, int) or value < -1:
            return None
        return str(value)
    if key == "DECLUTTER_KSC":
        if not isinstance(value, bool):
            return None
        return "True" if value else "False"
    if key == "UI_SCALE":
        if isinstance(value, bool) or not isinstance(value, (int, float)):
            return None
        if value != value or value < KSP_UI_SCALE_MIN or value > KSP_UI_SCALE_MAX:
            return None
        return ("%.3f" % float(value)).rstrip("0").rstrip(".")
    return None


_KSP_GAMEPLAY_VALUE_HINTS = {
    "MAX_VESSELS_BUDGET": "int >= -1",
    "DECLUTTER_KSC": "bool",
    "UI_SCALE": "number in [%g, %g]" % (KSP_UI_SCALE_MIN, KSP_UI_SCALE_MAX),
}


def validate_ksp_gameplay_settings(runtime: Dict) -> List[str]:
    """Spec errors for `[runtime] kspSettings`: not a table, a key outside
    KSP_GAMEPLAY_SETTING_KEYS, or a value its validator rejects."""
    errors: List[str] = []
    runtime = runtime or {}
    if KSP_SETTINGS_SPEC_KEY not in runtime:
        return errors
    table = runtime[KSP_SETTINGS_SPEC_KEY]
    if not isinstance(table, dict) or not table:
        errors.append("runtime.%s: must be a non-empty table of %s"
                      % (KSP_SETTINGS_SPEC_KEY, ", ".join(KSP_GAMEPLAY_SETTING_KEYS)))
        return errors
    for key in sorted(table):
        if key not in KSP_GAMEPLAY_SETTING_KEYS:
            errors.append("runtime.%s.%s: unknown key (known: %s)"
                          % (KSP_SETTINGS_SPEC_KEY, key, ", ".join(KSP_GAMEPLAY_SETTING_KEYS)))
            continue
        if _canonical_ksp_gameplay_value(key, table[key]) is None:
            errors.append("runtime.%s.%s: %r is not a valid value (%s)"
                          % (KSP_SETTINGS_SPEC_KEY, key, table[key],
                             _KSP_GAMEPLAY_VALUE_HINTS.get(key, "?")))
    return errors


def spec_ksp_gameplay_settings(spec: Dict) -> Dict[str, str]:
    """{settings.cfg key: text} for a spec's valid `[runtime] kspSettings`, in
    KSP_GAMEPLAY_SETTING_KEYS order; {} when it declares none (the instance's
    own values then govern, unchanged). An invalid table yields {} too:
    validate_spec refuses such a spec before a run can reach this."""
    runtime = (spec or {}).get("runtime") or {}
    table = runtime.get(KSP_SETTINGS_SPEC_KEY)
    if not isinstance(table, dict) or validate_ksp_gameplay_settings(runtime):
        return {}
    return {k: _canonical_ksp_gameplay_value(k, table[k])
            for k in KSP_GAMEPLAY_SETTING_KEYS if k in table}


def render_gameplay_restore_marker(original: Dict[str, str]) -> str:
    """The gameplay restore marker body: the ORIGINAL values of the keys a run
    is about to overwrite. A key the file did not carry is left out."""
    return "".join("%s = %s\n" % (k, original[k])
                   for k in KSP_GAMEPLAY_SETTING_KEYS if k in original)


# ---------------------------------------------------------------------------
# Log-validation profile selection (design verifier 4 / B1 / S13). Pure.
# ---------------------------------------------------------------------------


@dataclass(frozen=True)
class LogValidateProfile:
    suppress_recording_rules: bool  # B1: count.max == 0 no-recording scenario
    killed_run_mode: bool           # S13: a KILLED attempt truncates the tail
    suppressed_rules: Tuple[str, ...]
    mandatory_rules: Tuple[str, ...]
    # A live-recording run whose recording ends in the background: REC-003 only.
    suppress_recording_stop_rule: bool = False


def spec_recording_ends_in_background(spec: Dict) -> bool:
    """True when the spec declares ``[expectations] recordingEndsInBackground = true``:
    the run records live, but its recording legitimately ends as a BACKGROUND
    recording the quit never stops (always-tree mode: a switch away from the
    recorded vessel backgrounds its recorder and nothing stops it; `FlushAndQuit`
    never commits, and `OnDestroy`'s ForceStop and `FinalizeTreeRecordings` print
    the Recorder `Recording stopped` line only for a live recorder that is not
    backgrounded). REC-003 then has no line to find; REC-001 stays mandatory, so a
    recording that never started still reds. Only an exact ``True`` counts."""
    expectations = (spec or {}).get("expectations") or {}
    return expectations.get(RECORDING_ENDS_IN_BACKGROUND_KEY) is True


def validate_recording_ends_in_background(spec: Dict) -> List[str]:
    """Spec errors for ``expectations.recordingEndsInBackground``: it must be a
    bool, and true only on a spec that records live (without a live recording the
    B1 profile already suppresses both REC rules, so the key would be inert)."""
    expectations = (spec or {}).get("expectations") or {}
    if not isinstance(expectations, dict) or RECORDING_ENDS_IN_BACKGROUND_KEY not in expectations:
        return []
    value = expectations[RECORDING_ENDS_IN_BACKGROUND_KEY]
    if not isinstance(value, bool):
        return ["expectations.%s: %r must be true or false"
                % (RECORDING_ENDS_IN_BACKGROUND_KEY, value)]
    if value and not spec_expects_live_recording(spec):
        return ["expectations.%s = true on a spec that records nothing live (no "
                "StartRecording step, no autoRecordOnLaunch / autoRecordOnEva = true): "
                "REC-001 and REC-003 are already suppressed, so the key is inert"
                % (RECORDING_ENDS_IN_BACKGROUND_KEY,)]
    return []


def spec_expects_live_recording(spec: Dict) -> bool:
    """True when the RUN itself is expected to write recording start/stop log
    lines: the driver carries a StartRecording step, or pins
    autoRecordOnLaunch=true / autoRecordOnEva=true via SetSetting. Injection-seeded
    scenarios (recordings present in the SAVE but never recorded live) return False -
    the first live S1.4 run proved count.max>0 is the WRONG suppression key:
    it red-flagged REC-001/REC-003 on a run that legitimately never records.
    M-C2 (F6): EVA-2 is a genuinely-recording run whose ONLY recording trigger is the
    autoRecordOnEva=true pin (no StartRecording, no autoRecordOnLaunch). Without this
    clause its REC-001/REC-003 marker rules would be SUPPRESSED and oracle invariant 5
    would be silently false on a run that really records."""
    driver = spec.get("driver", {}) or {}
    for step in driver.get("steps", []) or []:
        cmd = (step.get("cmd") or "")
        # A StartRecording the spec expects refused (GM-1: an inert game mode) records nothing.
        if cmd == "StartRecording" and (step.get("expect") or "OK") == "OK":
            return True
        if cmd == "SetSetting":
            name = (step.get("args", {}) or {}).get("name", "")
            value = str((step.get("args", {}) or {}).get("value", "")).lower()
            if name in ("autoRecordOnLaunch", "autoRecordOnEva") and value == "true":
                return True
    return False


def select_logvalidate_profile(live_recording_expected: bool, killed: bool,
                               recording_ends_in_background: bool = False) -> LogValidateProfile:
    """Select the two orthogonal log-validation suppression profiles by run shape.

    - Recording-rules suppression (B1, REVISED after the first live run): IFF
      the run does NOT expect live recording (``spec_expects_live_recording``
      is False - no StartRecording step, no autoRecordOnLaunch=true pin) the
      harness suppresses exactly REC-001/REC-003. The original key
      (``recordings.count.max == 0``) mis-fired on injection-seeded scenarios
      whose SAVE holds recordings the run never records live. When live
      recording IS expected the REC rules stay mandatory (a dropped recording
      still reds).
    - Killed-run mode (S13): a KILLED attempt adds ``-KilledRun``, suppressing the
      marker-pairing rules SES-000/SES-001/REC-001/REC-003 (a kill legitimately
      truncates the tail) while FMT/WRN stay mandatory.
    - Background-end mode: a live-recording run that declares
      ``recordingEndsInBackground`` (``spec_recording_ends_in_background``)
      suppresses REC-003 alone; REC-001 stays mandatory. Inert without a live
      recording (B1 already suppresses both).
    The profiles are independent (a run can be in any combination).
    """
    suppress_rec = not live_recording_expected
    suppress_stop = bool(live_recording_expected and recording_ends_in_background)
    suppressed: set = set()
    if suppress_rec:
        suppressed.update(LOGVALIDATE_RECORDING_RULES)
    if suppress_stop:
        suppressed.add(LOGVALIDATE_RECORDING_STOP_RULE)
    if killed:
        suppressed.update(LOGVALIDATE_MARKER_PAIRING_RULES)
    all_rules = set(LOGVALIDATE_MARKER_PAIRING_RULES) | set(LOGVALIDATE_ALWAYS_MANDATORY)
    mandatory = sorted(all_rules - suppressed)
    return LogValidateProfile(
        suppress_recording_rules=suppress_rec,
        killed_run_mode=bool(killed),
        suppressed_rules=tuple(sorted(suppressed)),
        mandatory_rules=tuple(mandatory),
        suppress_recording_stop_rule=suppress_stop,
    )


# ---------------------------------------------------------------------------
# Budget arithmetic (design Budget enforcement / S8). Pure.
# ---------------------------------------------------------------------------


def required_step_wait(seam_deferral_budget: float) -> float:
    """The harness step-wait a deferred step REQUIRES: the seam's deferral budget
    plus a 60s margin, so a genuine seam TIMEOUT is OBSERVED (a driver-INVALID,
    distinct from a hang) rather than pre-empted by a harness kill (S8)."""
    return float(seam_deferral_budget) + STEP_WAIT_MARGIN_SECONDS


def step_wait_ok(harness_step_wait: float, seam_deferral_budget: float) -> bool:
    """True iff ``harness_step_wait >= seam_deferral_budget + 60s`` (S8): the
    harness always gives the seam a full deferral window plus slack."""
    return float(harness_step_wait) >= required_step_wait(seam_deferral_budget)


def dispatch_deferral_budget(verb: str,
                             scenario_budget_seconds: Optional[float] = None) -> float:
    """The seam-side DISPATCH deferral budget (seconds) for ``verb``, mirroring the C#
    DeferralBudget.BudgetSeconds table (M-A5 integration item 3). RunTests defers to
    the scenario's declared runtime budget when supplied (else the two-phase branch's
    600s fallback governs it); every other verb reads DISPATCH_DEFERRAL_BUDGET_SECONDS,
    falling back to the 60s default. This is what a NON-two-phase verb parks at the seam
    head for before it self-emits a TIMEOUT terminal, so the harness step-wait for such
    a verb must out-wait it plus the standard margin."""
    if verb == "RunTests" and scenario_budget_seconds is not None:
        return float(scenario_budget_seconds)
    return DISPATCH_DEFERRAL_BUDGET_SECONDS.get(verb, DISPATCH_DEFERRAL_DEFAULT_SECONDS)


def required_dispatch_step_wait(verb: str,
                                scenario_budget_seconds: Optional[float] = None) -> float:
    """The harness step-wait a NON-two-phase seam verb REQUIRES so the seam's own
    dispatch-deferral TIMEOUT (a retryable driver-INVALID) is OBSERVED rather than
    pre-empted by a harness KILL: the verb's dispatch deferral budget plus the same 60s
    margin the two-phase ``required_step_wait`` uses (M-A5 integration item 3)."""
    return dispatch_deferral_budget(verb, scenario_budget_seconds) + STEP_WAIT_MARGIN_SECONDS


# ---------------------------------------------------------------------------
# Expectations evaluation (design verifier 7 / evaluate_expectations). Pure.
# ---------------------------------------------------------------------------


@dataclass(frozen=True)
class ExpectationResult:
    status: str  # "PASS" | "FAIL"
    mismatches: Tuple[str, ...]
    reserved: Tuple[str, ...]
    # The MEASURED counterpart of the evaluated spec facets, mirroring the
    # [expectations.*] block shape ({"recordings": {"count": 7}}). Added AFTER
    # the schema-1 results already in results/ were written, so it is purely
    # ADDITIVE and OPTIONAL: it defaults to empty, every existing positional
    # construction still type-checks, and a consumer must treat ABSENT as "this
    # run predates the measurement" - never as zero. See
    # ``observed_expectation_facets`` for what lands in it and why.
    observed: Dict[str, Any] = field(default_factory=dict)


# M-B2 (design ~495): on activation ``world`` LEFT this tuple -- the ledger-oracle
# verifier (chain slot 8) became its SOLE owner (vessel resource totals), so slot 7
# STOPS recording it as reserved and there is exactly ONE owner (no double-count).
# ``ledger`` was never reserved here (it is a tolerated-unknown block slot 7 ignores).
# M-C2 (R9): ``rewind`` LEFT the tuple the same way -- the save-parse verifier
# (saveparse.evaluate_save_structure, run as its own chain row) is its sole owner,
# alongside the ``[expectations.recordings.structure]`` and (gate 12)
# ``[expectations.recordings.points]`` sub-blocks. ``route`` and
# ``loop`` stay RESERVED: their consumers do not exist yet (no committed spec declares
# either), and building an evaluator with zero declarers would be unused surface.
# READ THAT LINE CAREFULLY AFTER 2026-09-02: the save-parse verifier now also owns
# the PLURAL ``routes`` block (the ROUTES node - route count, statuses, stops,
# source rows, endpoint identity). The SINGULAR ``route`` here is a DIFFERENT,
# still-unowned name and stays reserved; it was never the ROUTES-node surface.
# ``validate_spec`` WARNs on a spec declaring the singular, since a reserved block
# is recorded SKIPPED and a one-character slip would otherwise gate nothing.
RESERVED_EXPECTATION_BLOCKS: Tuple[str, ...] = ("route", "loop")


# ---------------------------------------------------------------------------
# logContracts.forwardedSeeds: judge the optimizer's forwarded permanent seeds
# themselves, not only their count (owner ruling 2026-10-15, todo
# TIER-2026-10-12-LANE-VARIANCE).
#
# `RecordingOptimizer.ForwardPermanentStateEvents` prints, once per split:
#   Forwarded <N> permanent state event(s) as seeds at UT=<f1>: [<entry>, <entry>, ...]
# with each entry `Type:partName#pid`, sorted by type, part name, pid (ordinal), and a
# null part name printed as `?` (`RecordingOptimizer.FormatForwardedSeedList`). A DLL
# older than that line prints the count only; such a line is a candidate that can
# never satisfy an item (the mismatch says so).
#
# Spec shape (under [expectations.logContracts]):
#   forwardedSeeds = [
#     { expected = ["Decoupled:launchClamp1", ...],
#       acceptableExtraGroups = [ { part = "R8winglet", types = ["Decoupled", "Destroyed"] } ] },
#   ]
# An item is satisfied when SOME seed line's entries (pid ignored) contain the
# `expected` multiset, and every leftover entry belongs to a pid whose leftover entries
# are EXACTLY one declared group: the declared part name on every entry and the
# declared types, each once. Several pids may each match a group. A lone half of a
# group, a group split across two pids, an unknown extra, a surplus copy of an
# expected entry and a missing expected entry all fail. Items are independent, so two
# items may be satisfied by two different lines (or both by one).
#
# A group's part may not also be named by the item's `expected` entries: with that
# restriction the leftover set is unique (which instance of an expected entry is
# consumed never matters), so the verdict needs no search.
# ---------------------------------------------------------------------------

FORWARDED_SEEDS_KEY = "forwardedSeeds"
FORWARDED_SEEDS_ITEM_KEYS: Tuple[str, ...] = ("expected", "acceptableExtraGroups")
FORWARDED_SEEDS_GROUP_KEYS: Tuple[str, ...] = ("part", "types")
# The PartEventType names `RecordingOptimizer.IsPermanentVisualStateEvent` accepts,
# the only types a forwarded seed can carry. A spec naming anything else would wait
# for a seed that can never be printed.
FORWARDED_SEED_TYPES: Tuple[str, ...] = (
    "Decoupled", "Destroyed", "FairingJettisoned", "ParachuteDestroyed", "ShroudJettisoned")
EXPECTATION_FORWARDED_SEEDS_MISS_PREFIX = "logContracts.forwardedSeeds not satisfied: "
# The substring every forwarded-seed line carries (the mutation lane indexes lines by it).
FORWARDED_SEEDS_LINE_MARKER = "permanent state event(s) as seeds at UT="
_FORWARDED_SEEDS_LINE_RE = re.compile(
    r"Forwarded (\d+) permanent state event\(s\) as seeds at UT=([0-9.]+)"
    r"(?:: \[([^\]\r\n]*)\])?")
_FORWARDED_SEED_ENTRY_RE = re.compile(r"^([A-Za-z]+):(\S+)#([0-9]+)$")
_FORWARDED_SEED_PART_RE = re.compile(r"^[^\s#,\[\]:]+$")


@dataclass(frozen=True)
class ForwardedSeedLine:
    """One parsed `Forwarded N ...` line. ``entries`` is ((type, part, pid), ...);
    ``problem`` is non-empty when the line cannot be judged (count-only line, an entry
    outside the grammar, or N disagreeing with the entry count)."""
    line_no: int
    count: int
    ut: str
    entries: Tuple[Tuple[str, str, int], ...]
    problem: str = ""


def parse_forwarded_seed_lines(log_text: str) -> List[ForwardedSeedLine]:
    """Every `Forwarded N permanent state event(s) as seeds at UT=...` line, in log
    order, with its seed list parsed. Pure."""
    out: List[ForwardedSeedLine] = []
    # Split on "\n" only (as the mutation lane's log model does), so line_no indexes
    # the same line in both.
    for i, line in enumerate((log_text or "").split("\n")):
        if FORWARDED_SEEDS_LINE_MARKER not in line:
            continue
        m = _FORWARDED_SEEDS_LINE_RE.search(line)
        if m is None:
            continue
        count = int(m.group(1))
        ut = m.group(2)
        body = m.group(3)
        if body is None:
            out.append(ForwardedSeedLine(i + 1, count, ut, (),
                                         "count-only line (no seed list; a DLL older "
                                         "than the forwarded seed list)"))
            continue
        entries: List[Tuple[str, str, int]] = []
        bad: List[str] = []
        for raw in ([s.strip() for s in body.split(",")] if body.strip() else []):
            em = _FORWARDED_SEED_ENTRY_RE.match(raw)
            if em is None:
                bad.append(raw)
            else:
                entries.append((em.group(1), em.group(2), int(em.group(3))))
        problem = ""
        if bad:
            problem = "unparseable seed entr%s %s" % ("y" if len(bad) == 1 else "ies", bad)
        elif len(entries) != count:
            problem = "count %d != %d listed seed(s)" % (count, len(entries))
        out.append(ForwardedSeedLine(i + 1, count, ut, tuple(entries), problem))
    return out


def judge_forwarded_seed_line(item: Dict, line: ForwardedSeedLine
                              ) -> Tuple[List[str], List[str]]:
    """(missing expected entries, unacceptable extra entries) of one seed line against
    one validated ``forwardedSeeds`` item. Both empty and no ``line.problem`` ->
    satisfied. Pure."""
    expected = [str(e) for e in (item.get("expected") or [])]
    groups = item.get("acceptableExtraGroups") or []
    need: Dict[str, int] = {}
    for key in expected:
        need[key] = need.get(key, 0) + 1
    left = list(line.entries)
    missing: List[str] = []
    for key in sorted(need):
        typ, _, part = key.partition(":")
        idx = [j for j, e in enumerate(left) if e[0] == typ and e[1] == part]
        if len(idx) < need[key]:
            missing.extend([key] * (need[key] - len(idx)))
        for j in sorted(idx[:need[key]], reverse=True):
            del left[j]
    by_pid: Dict[int, List[Tuple[str, str, int]]] = {}
    for e in left:
        by_pid.setdefault(e[2], []).append(e)
    unacceptable: List[str] = []
    for pid in sorted(by_pid):
        ents = by_pid[pid]
        types = sorted(e[0] for e in ents)
        ok = any(isinstance(g, dict)
                 and all(e[1] == g.get("part") for e in ents)
                 and types == sorted(str(t) for t in (g.get("types") or []))
                 for g in groups)
        if not ok:
            unacceptable.extend("%s:%s#%d" % e for e in sorted(ents))
    return missing, unacceptable


def evaluate_forwarded_seeds(items: object, log_text: str) -> List[str]:
    """Mismatch strings for a spec's ``logContracts.forwardedSeeds`` (empty -> every
    item satisfied). An unsatisfied item names the CLOSEST candidate line and what it
    lacked or carried extra, so a red reads without opening the log. Pure."""
    if not isinstance(items, list) or not items:
        return []
    lines = parse_forwarded_seed_lines(log_text)
    mismatches: List[str] = []
    for i, item in enumerate(items):
        if not isinstance(item, dict):
            continue
        n_expected = len(item.get("expected") or [])
        if not lines:
            mismatches.append(
                "%s[%d] (%d expected): no `Forwarded N permanent state event(s) as seeds "
                "at UT=...` line in the log" % (EXPECTATION_FORWARDED_SEEDS_MISS_PREFIX,
                                                i, n_expected))
            continue
        best = None
        for ln in lines:
            missing, extra = judge_forwarded_seed_line(item, ln)
            if not missing and not extra and not ln.problem:
                best = None
                break
            score = (1 if ln.problem else 0, len(missing) + len(extra))
            if best is None or score < best[0]:
                best = (score, ln, missing, extra)
        else:
            _, ln, missing, extra = best
            detail = "missing %s; unacceptable extra %s" % (missing, extra)
            if ln.problem:
                detail = "%s; %s" % (ln.problem, detail)
            mismatches.append(
                "%s[%d] (%d expected) by none of %d seed line(s); closest is log line %d "
                "(Forwarded %d at UT=%s): %s"
                % (EXPECTATION_FORWARDED_SEEDS_MISS_PREFIX, i, n_expected, len(lines),
                   ln.line_no, ln.count, ln.ut, detail))
    return mismatches


def validate_forwarded_seeds_spec(value: object) -> List[str]:
    """Spec errors for ``[expectations.logContracts] forwardedSeeds``. Pure."""
    key = "expectations.logContracts.%s" % FORWARDED_SEEDS_KEY
    if not isinstance(value, list) or not value:
        return ["%s: %r must be a non-empty list of tables" % (key, value)]
    errors: List[str] = []
    for i, item in enumerate(value):
        ik = "%s[%d]" % (key, i)
        if not isinstance(item, dict):
            errors.append("%s: %r must be a table" % (ik, item))
            continue
        unknown = sorted(k for k in item if k not in FORWARDED_SEEDS_ITEM_KEYS)
        if unknown:
            errors.append("%s: unknown key(s) %s (accepted: %s)"
                          % (ik, unknown, list(FORWARDED_SEEDS_ITEM_KEYS)))
        expected = item.get("expected")
        expected_parts: Set[str] = set()
        if not isinstance(expected, list) or not expected:
            errors.append("%s.expected: %r must be a non-empty list of \"Type:partName\" "
                          "strings (an empty list would let any seed-free line pass)"
                          % (ik, expected))
        else:
            for e in expected:
                typ, sep, part = (e.partition(":") if isinstance(e, str) else ("", "", ""))
                if not sep or typ not in FORWARDED_SEED_TYPES or not _FORWARDED_SEED_PART_RE.match(part):
                    errors.append("%s.expected: %r must be \"Type:partName\" with Type in %s "
                                  "and a part name carrying no whitespace or #,[]: (the pid "
                                  "is not part of an expected entry)"
                                  % (ik, e, list(FORWARDED_SEED_TYPES)))
                else:
                    expected_parts.add(part)
        groups = item.get("acceptableExtraGroups")
        if groups is None:
            continue
        if not isinstance(groups, list):
            errors.append("%s.acceptableExtraGroups: %r must be a list of tables" % (ik, groups))
            continue
        seen: Set[Tuple[str, Tuple[str, ...]]] = set()
        for j, g in enumerate(groups):
            gk = "%s.acceptableExtraGroups[%d]" % (ik, j)
            if not isinstance(g, dict):
                errors.append("%s: %r must be a table" % (gk, g))
                continue
            unknown = sorted(k for k in g if k not in FORWARDED_SEEDS_GROUP_KEYS)
            if unknown:
                errors.append("%s: unknown key(s) %s (accepted: %s)"
                              % (gk, unknown, list(FORWARDED_SEEDS_GROUP_KEYS)))
            part = g.get("part")
            types = g.get("types")
            if not isinstance(part, str) or not _FORWARDED_SEED_PART_RE.match(part):
                errors.append("%s.part: %r must be a part name with no whitespace or #,[]:"
                              % (gk, part))
            elif part in expected_parts:
                errors.append("%s.part: %r is also named by %s.expected; a group's part must "
                              "not be, or which seed is the extra would be ambiguous"
                              % (gk, part, ik))
            if (not isinstance(types, list) or not types
                    or not all(isinstance(t, str) and t in FORWARDED_SEED_TYPES for t in types)):
                errors.append("%s.types: %r must be a non-empty list of types from %s"
                              % (gk, types, list(FORWARDED_SEED_TYPES)))
            elif len(set(types)) != len(types):
                errors.append("%s.types: %r names a type twice (a pid's seed set carries "
                              "each type once)" % (gk, types))
            elif isinstance(part, str):
                sig = (part, tuple(sorted(types)))
                if sig in seen:
                    errors.append("%s: duplicates an earlier group" % gk)
                seen.add(sig)
    return errors


def observed_expectation_facets(recording_count: Optional[int]) -> Dict[str, Any]:
    """Build the MEASURED-facet dict verifier 7 records alongside its verdict.

    Why this exists: verifier 7 evaluated ``recordings.count`` against a window
    but recorded only the VERDICT, never the number. On a PASS the harness does
    not run collect-logs (design results layout / edge 18) and the produced save
    is transient, so a green run's measured count was UNRECOVERABLE post-hoc -
    which is exactly the number an operator needs to turn a provisional
    ``count = { min = 1, max = 10 }`` window into an honest pin. Recording it
    costs nothing (run.py already computed it for the comparison) and closes the
    loop: fly once green, read the count out of ``results/<runId>.json``, pin.

    Shape: mirrors the ``[expectations.*]`` spec surface, so a future measured
    facet slots in beside its spec counterpart without a format break
    (``{"recordings": {"count": 7}}``). ``recordings.count`` is the only facet
    THIS verifier owns: it is the one recordings facet derived from the
    ``.prec`` FILE listing rather than from the save's content. The logContracts
    facets are regex predicates with no numeric counterpart worth persisting,
    and route/loop stay RESERVED. The rewind / structure / points facets are
    owned and observed by the M-C2 save-parse verifier
    (saveparse.observed_structure_facets), not here - one owner per facet, and a
    facet read out of the SAVE belongs to the verifier that parses the save.

    Gate 12 is exactly why that split matters: ``count`` counts FILES, so two
    EMPTY recordings satisfy ``count = { min = 2, max = 2 }``. The claim "a
    recording recorded something" needs the save's per-recording ``pointCount``
    and therefore lives in ``[expectations.recordings.points]``, which also
    gives it the report-only-then-arm discipline this verifier does not have
    (a ``count`` mismatch is a hard FAIL the moment it is declared).

    Recording is UNCONDITIONAL on the spec: a scenario that declares no count
    window still gets its measured count recorded, which is how a NEW scenario
    earns its first honest window. A ``None`` count (save unreadable / not
    counted) omits the key entirely - ABSENT means "not measured", never zero.
    """
    observed: Dict[str, Any] = {}
    if recording_count is not None:
        observed["recordings"] = {"count": int(recording_count)}
    return observed


def evaluate_expectations(
    expectations: Dict, recording_count: Optional[int], log_text: str
) -> ExpectationResult:
    """Evaluate the v1-EVALUATED expectation blocks with tolerances.

    v1 evaluates: ``recordings.count`` (min/max window),
    ``logContracts.required`` / ``logContracts.forbidden`` (LITERAL KSP.log line
    regex patterns applied with ``re.search`` over the log body) and
    ``logContracts.forwardedSeeds`` (the optimizer's forwarded seed lists, judged
    entry by entry by ``evaluate_forwarded_seeds``). A mismatch ->
    FAIL (the caller reds PARSEK-FAIL expectation). The route/loop blocks are
    RESERVED: parsed + recorded SKIPPED until their verifiers land, so a scenario
    written now needs no format break then. ``world`` is NO LONGER reserved here
    (M-B2 gave verifier 8 sole ownership, design ~495), ``rewind`` is NO LONGER
    reserved here either (M-C2/R9 gave the save-parse verifier sole ownership,
    alongside ``recordings.structure`` and ``recordings.points`` which this
    evaluator ignores), and ``ledger`` is a tolerated-unknown block this
    evaluator ignores (verifier 8 owns it).

    NOTE the deliberate blind spot this evaluator keeps: ``recordings.count`` is
    a count of ``.prec`` FILES, so it cannot distinguish a recording that traced
    a flight from one that finalized with a single point (gate 12). That claim
    belongs to ``[expectations.recordings.points]`` on the save-parse verifier.

    The result also carries ``observed`` - the MEASURED facets
    (``observed_expectation_facets``) - so a green run's numbers survive into
    ``results/<runId>.json`` instead of dying with the transient save.
    """
    expectations = expectations or {}
    mismatches: List[str] = []

    recordings = expectations.get("recordings", {}) or {}
    count_spec = recordings.get("count")
    if isinstance(count_spec, dict) and recording_count is not None:
        cmin = count_spec.get("min", 0)
        cmax = count_spec.get("max")
        if isinstance(cmin, (int, float)) and recording_count < cmin:
            mismatches.append(EXPECTATION_COUNT_PREFIX + "%d < min %s" % (recording_count, cmin))
        if isinstance(cmax, (int, float)) and recording_count > cmax:
            mismatches.append(EXPECTATION_COUNT_PREFIX + "%d > max %s" % (recording_count, cmax))

    log_contracts = expectations.get("logContracts", {}) or {}
    text = log_text or ""
    for pat in log_contracts.get("required", []) or []:
        try:
            if re.search(pat, text) is None:
                mismatches.append("%s%s" % (EXPECTATION_REQUIRED_MISS_PREFIX, pat))
        except re.error:
            mismatches.append("%s%s" % (EXPECTATION_REQUIRED_INVALID_PREFIX, pat))
    for pat in log_contracts.get("forbidden", []) or []:
        try:
            if re.search(pat, text) is not None:
                mismatches.append("%s%s" % (EXPECTATION_FORBIDDEN_HIT_PREFIX, pat))
        except re.error:
            mismatches.append("%s%s" % (EXPECTATION_FORBIDDEN_INVALID_PREFIX, pat))
    mismatches.extend(evaluate_forwarded_seeds(log_contracts.get(FORWARDED_SEEDS_KEY), text))

    reserved = tuple(b for b in RESERVED_EXPECTATION_BLOCKS if b in expectations)
    status = "PASS" if not mismatches else "FAIL"
    return ExpectationResult(status, tuple(mismatches), reserved,
                             observed_expectation_facets(recording_count))


# ---------------------------------------------------------------------------
# Anomaly sweep (design verifier 6 / N2). Pure over pre-grepped hit tokens.
# ---------------------------------------------------------------------------


def _anomaly_reasons(log_text: Optional[str]) -> List[str]:
    """Every ``reason=`` value on a Tier-C ANOMALY line, in first-seen order.

    Anchored on ``phase=Anomaly`` so only an actual EmitAnomaly raise counts. This
    is the whole point: the sweep used to be a bare substring search for each token
    over the entire KSP.log, which made any log line that merely NAMED a token an
    anomaly hit. It was not hypothetical - S1.7's first flight reddened on
    ``[Parsek][INFO][TestRunner] SpineDrive parity-drift: sampled=True skip=(none)
    hasMeas=True maxDev=0.0m tol=1989.4m over=False``, a PhaseSpineSwap test line
    reporting ZERO drift (``over=False``) whose own diagnostic label happened to be
    the token. Any test, comment echo or future message naming a token would red an
    otherwise clean run.
    """
    seen: List[str] = []
    for line in (log_text or "").splitlines():
        if ANOMALY_LINE_PHASE not in line:
            continue
        m = _ANOMALY_REASON_RE.search(line)
        if m is not None and m.group(1) not in seen:
            seen.append(m.group(1))
    return seen


def grep_anomaly_tokens(log_text: Optional[str]) -> List[str]:
    """The harness-owned Tier-C anomaly tokens actually RAISED in ``log_text``.

    Returned in ``ANOMALY_TOKENS`` order so the hit list is deterministic
    regardless of emit order.
    """
    raised = set(_anomaly_reasons(log_text))
    return [t for t in ANOMALY_TOKENS if t in raised]


def count_anomaly_tokens(log_text: Optional[str]) -> Dict[str, int]:
    """RAISE COUNTS per harness-owned Tier-C token (design verifier 6, budget form).

    Same anchoring as ``grep_anomaly_tokens`` (a ``phase=Anomaly`` line whose
    ``reason=`` field is the whole token), but counts every raise instead of
    collapsing to first-seen. This is the input the per-token COUNT BUDGET needs: a
    tolerance of "this anomaly is known-benign" and a tolerance of "this anomaly
    fires at most N times on a healthy run" are different claims, and only the
    second can catch a regression that turns a rare transient into a storm.

    Only tokens in ANOMALY_TOKENS appear (an ungated reason is reported through
    ``unlisted_anomaly_reasons``, never counted into a gate).

    ZERO-COUNT CONVENTION, and it differs from ``scan_unity_exceptions`` on purpose -
    both feed operator budget-sizing, so the difference is worth naming. Here a token
    that never fired is ABSENT (an empty dict on a clean run reads as "no anomaly
    raised"); there every pattern reports its zero ("we looked, and saw none"). The
    reason is what an absent key would otherwise mean: the anomaly set is fixed and
    grep-able, so absence is unambiguous, whereas an absent exception pattern could not
    be told apart from a scan that never ran.
    """
    counts: Dict[str, int] = {}
    gated = set(ANOMALY_TOKENS)
    for line in (log_text or "").splitlines():
        if ANOMALY_LINE_PHASE not in line:
            continue
        m = _ANOMALY_REASON_RE.search(line)
        if m is None:
            continue
        token = m.group(1)
        if token in gated:
            counts[token] = counts.get(token, 0) + 1
    return counts


def unlisted_anomaly_reasons(log_text: Optional[str]) -> List[str]:
    """Anomaly reasons RAISED but absent from ``ANOMALY_TOKENS`` (REPORT-ONLY).

    Non-gating by design. The mod raises reasons the harness set does not carry
    (the report-only instruments in ANOMALY_REASONS_RAISED_UNGATED - THREE at
    2026-08-09, since the encounter-geometry lens joined the two the 2026-08-04
    promotion left behind; read the tuple rather than any count written in
    prose, because understating it understates the size of this exact
    fail-open), so a run can contain a real Tier-C raise
    that the sweep is structurally blind to. Widening the gating set is a
    decision with verdict consequences for every spec that pins
    ``mapRenderTracing`` - eleven of them at 2026-08-09 (S1.4, S1.6, S1.7, V1,
    V2, V4, V5, V6M, V6T, V7M, V7T), not the four this docstring used to name;
    re-derive with ``grep -l mapRenderTracing harness/scenarios/*.toml`` rather
    than trusting the list. Surfacing the drift is not such a decision. Sorted
    for a stable log line.
    """
    return sorted(r for r in _anomaly_reasons(log_text) if r not in ANOMALY_TOKENS)


# ---------------------------------------------------------------------------
# `allowedAnomalies` declaration surface (bare token + per-token count budget).
# ---------------------------------------------------------------------------

# The budgeted entry's keys. BACKWARD-COMPATIBLE BY CONSTRUCTION: an entry is
# EITHER a bare string (the historical form every committed spec uses, meaning
# "tolerate this token however often it fires") OR a table carrying `token` and
# `maxCount` ("tolerate up to N raises; the N+1st reds"). All 55 committed specs
# parse unchanged because none of them declares the table form.
ALLOWED_ANOMALY_TOKEN_KEY = "token"
ALLOWED_ANOMALY_MAX_COUNT_KEY = "maxCount"

# A bare token carries no ceiling. Sentinel rather than a huge int so the reporting
# layer can say "unbudgeted" instead of printing a magic number.
ANOMALY_BUDGET_UNLIMITED: Optional[int] = None


@dataclass(frozen=True)
class AllowedAnomalyParse:
    """Parsed ``expectations.allowedAnomalies`` (pure).

    ``budgets`` maps token -> ceiling, where the ceiling is ``None`` for a bare
    token (unbudgeted: tolerated at any count) and an ``int >= 0`` for the table
    form. ``errors`` are STRUCTURAL rejects (spec-invalid, no KSP boot);
    ``warnings`` are inert-declaration notes (a token the sweep can never raise).
    """
    budgets: Dict[str, Optional[int]] = field(default_factory=dict)
    errors: Tuple[str, ...] = tuple()
    warnings: Tuple[str, ...] = tuple()


def parse_allowed_anomalies(declared: Optional[Sequence]) -> AllowedAnomalyParse:
    """Parse the ``allowedAnomalies`` array into per-token budgets (pure).

    Accepted entry forms::

        "polyline-orbit-overlap"                          # bare  -> unbudgeted
        { token = "icon-teleport", maxCount = 3 }          # table -> reds at 4+

    A duplicate token keeps the TIGHTEST ceiling (a later bare entry cannot widen an
    earlier budget back to unlimited): the whole point of the budget is to be a
    ceiling, and a declaration that silently loosens one is the fail-open this
    mechanism exists to close.

    Structural rejects (errors): a NON-ARRAY declaration, a non-string / non-table
    entry, a table with no ``token``, a non-int or negative ``maxCount``, an unknown
    key in the table. Inert-declaration warnings: a token outside ANOMALY_TOKENS (the
    sweep can never raise it, so the tolerance does nothing) - RETIRED dead tokens are
    named as such.

    THE WHOLE-VALUE TYPE CHECK IS LOAD-BEARING, not defensive boilerplate. Python
    iterates a string by CHARACTER and a dict by KEY, so `allowedAnomalies =
    "line-blink"` or a bare inline table used to walk into per-character "tokens" -
    producing a garbage budget map with warnings only, and `validate_spec` still
    returning ok=True. A tolerance the author believes is in force and is not is a
    FALSE-RED risk, and it is the exact failure mode the misplaced-key guard was
    promoted from WARN to ERROR to close.
    """
    budgets: Dict[str, Optional[int]] = {}
    errors: List[str] = []
    warnings: List[str] = []
    if declared is not None and not isinstance(declared, (list, tuple)):
        return AllowedAnomalyParse(
            {},
            ("expectations.allowedAnomalies: %r must be an array of token strings or "
             "{ %s = \"...\", %s = N } tables (a bare string or table iterates by "
             "character / key into garbage budgets)"
             % (declared, ALLOWED_ANOMALY_TOKEN_KEY, ALLOWED_ANOMALY_MAX_COUNT_KEY),),
            tuple())
    for i, entry in enumerate(declared or ()):
        token: Optional[str] = None
        budget: Optional[int] = ANOMALY_BUDGET_UNLIMITED
        if isinstance(entry, str):
            token = entry
        elif isinstance(entry, dict):
            raw_token = entry.get(ALLOWED_ANOMALY_TOKEN_KEY)
            if not isinstance(raw_token, str) or not raw_token:
                errors.append(
                    "expectations.allowedAnomalies[%d]: a table entry requires a "
                    "non-empty `%s` (got %r)" % (i, ALLOWED_ANOMALY_TOKEN_KEY, entry))
                continue
            unknown = sorted(k for k in entry
                             if k not in (ALLOWED_ANOMALY_TOKEN_KEY,
                                          ALLOWED_ANOMALY_MAX_COUNT_KEY))
            if unknown:
                errors.append(
                    "expectations.allowedAnomalies[%d]: unknown key(s) %s (accepted: "
                    "%s, %s)" % (i, unknown, ALLOWED_ANOMALY_TOKEN_KEY,
                                 ALLOWED_ANOMALY_MAX_COUNT_KEY))
                continue
            token = raw_token
            if ALLOWED_ANOMALY_MAX_COUNT_KEY in entry:
                raw_max = entry[ALLOWED_ANOMALY_MAX_COUNT_KEY]
                if isinstance(raw_max, bool) or not isinstance(raw_max, int) or raw_max < 0:
                    errors.append(
                        "expectations.allowedAnomalies[%d].%s: %r must be a "
                        "non-negative integer raise ceiling"
                        % (i, ALLOWED_ANOMALY_MAX_COUNT_KEY, raw_max))
                    continue
                budget = int(raw_max)
        else:
            errors.append(
                "expectations.allowedAnomalies[%d]: %r must be a token string or a "
                "{ %s = \"...\", %s = N } table"
                % (i, entry, ALLOWED_ANOMALY_TOKEN_KEY, ALLOWED_ANOMALY_MAX_COUNT_KEY))
            continue

        if token not in ANOMALY_TOKENS:
            warnings.append(
                "expectations.allowedAnomalies[%d]: %r is %s, so the sweep can never "
                "raise it and this tolerance is INERT"
                % (i, token,
                   "a RETIRED dead token" if token in ANOMALY_TOKENS_DEAD
                   else "not a harness-owned Tier-C anomaly token"))
        if token in budgets:
            prior = budgets[token]
            # Tightest wins: a real ceiling beats unlimited, and the smaller of two
            # ceilings wins.
            if budget is None:
                budget = prior
            elif prior is not None:
                budget = min(prior, budget)
        budgets[token] = budget
    return AllowedAnomalyParse(budgets, tuple(errors), tuple(warnings))


def evaluate_anomaly_sweep(hit_tokens: Sequence[str], allowed_anomalies: Sequence,
                           hit_counts: Optional[Dict[str, int]] = None) -> List[str]:
    """Return the anomaly hits NOT tolerated by ``allowedAnomalies`` (verifier 6).

    ``hit_tokens`` is the set of harness-owned Tier-C anomaly tokens grepped from
    the KSP.log; a scenario only ADDS known-benign exceptions via
    ``allowedAnomalies`` (a DEDICATED field, never logContracts.forbidden), so
    the harness-owned sweep set stays fixed. Any hit not tolerated -> the caller
    reds PARSEK-FAIL(anomaly). Unknown tokens (not in ANOMALY_TOKENS) are ignored
    (the sweep set is fixed; a scenario cannot invent a new anomaly).

    TOLERANCE, two forms (see ``parse_allowed_anomalies``):
      - bare token -> tolerated at ANY count (the historical behavior, unchanged);
      - ``{ token, maxCount = N }`` -> tolerated up to N raises; N+1 reds.

    ``hit_counts`` is ``count_anomaly_tokens``'s per-token raise count. It is
    OPTIONAL so every existing 2-arg call still behaves identically: with no counts
    a hit is assumed to have fired ONCE, so any budget >= 1 tolerates it and a
    ``maxCount = 0`` declaration still reds. A budgeted token that is OVER budget is
    returned as a hit (with the count named by the caller's reporting row).
    """
    parse = parse_allowed_anomalies(allowed_anomalies)
    counts = hit_counts or {}
    unallowed: List[str] = []
    for t in hit_tokens:
        if t not in ANOMALY_TOKENS:
            continue
        if t not in parse.budgets:
            unallowed.append(t)
            continue
        budget = parse.budgets[t]
        if budget is None:
            continue
        if int(counts.get(t, 1)) > budget:
            unallowed.append(t)
    return unallowed


# ---------------------------------------------------------------------------
# Raw Unity exception scan (REPORT-ONLY by default; spec-armable). Pure.
# ---------------------------------------------------------------------------

# THE GAP THIS CLOSES. Every committed spec's `logContracts.forbidden` list carries
# PARSEK-AUTHORED tokens only (`\[Parsek\]\[ERROR\]` and friends), and the
# log-validation layer below it (`scripts/validate-ksp-log.ps1` ->
# `ParsekLogContractChecker`) parses ONLY `[Parsek]`-tagged lines - its five rules
# (SES-000/001, FMT-001/002, WRN-001, REC-001/003) are about session markers, the
# Parsek line FORMAT, WARN-level content and recording start/stop pairing. So a
# KSP.log full of raw Unity `NullReferenceException` stack traces or an IMGUI
# `ArgumentException: GUILayout` storm passes every gate the harness has: nothing
# in the chain looks at a line the mod did not write. No overlap is duplicated
# here - this scan is deliberately the complement of that layer.
#
# REPORT-ONLY BY DEFAULT; ARMED PER SCENARIO OFF MEASURED BASELINES. The counts
# land in the result JSON on EVERY run; an operator reads them off green runs,
# then arms `[expectations.unityExceptions] maxTotal = N` per scenario. The
# 2026-08-04 calibration sweep did exactly that for 14 specs (11 at 0; H23 at 6
# per the gate-13 shutdown-race arithmetic, S4.1 at 3, H5 at 5), and
# career-ledger B.2 added a 15th (L2 at 0, 2026-08-18) - the armed set and its
# per-spec evidence live in
# `UnityExceptionScanTests.test_only_the_armed_allowlist_arms_it`, which is the
# ONLY place that roster should be counted.
# Everything else stays report-only: the warp-family B/BDOCK specs measured a
# noisy 0-7 band across a failure-biased population, and the n<=2 specs have no
# stable baseline to cite yet.
#
# Each entry is (name, regex). Matched per LINE (an exception header line; the
# stack-trace lines below it do not repeat the type name), so the count is
# "exception occurrences", not "log lines mentioning exceptions".
UNITY_EXCEPTION_PATTERNS: Tuple[Tuple[str, "re.Pattern"], ...] = (
    # The overwhelmingly common Unity/KSP crash-in-a-frame signature.
    ("NullReferenceException", re.compile(r"\bNullReferenceException\b")),
    # A destroyed UnityEngine.Object still being touched - the ghost/proto-vessel
    # lifecycle class this project has hit repeatedly.
    ("MissingReferenceException", re.compile(r"\bMissingReferenceException\b")),
    ("IndexOutOfRangeException", re.compile(r"\bIndexOutOfRangeException\b")),
    # IMGUI layout mismatch: one bad OnGUI frame emits this EVERY frame for the
    # rest of the scene, which is exactly the storm a count budget catches.
    ("ArgumentException: GUILayout", re.compile(r"\bArgumentException:\s*GUILayout\b")),
)

# The spec block that ARMS the scan. Absent -> report-only. (The armed roster is
# pinned by UnityExceptionScanTests; do not restate its size here.)
UNITY_EXCEPTIONS_BLOCK = "unityExceptions"
UNITY_EXCEPTIONS_MAX_TOTAL_KEY = "maxTotal"
# The Parsek-frame ceiling (todo UNITY-SCANNER-BLIND-TO-PARSEK-STACK-FRAMES). A
# `maxTotal` budgets stock and MechJeb noise by COUNT and cannot tell a stock NRE
# from one thrown with Parsek on the stack; the wave-0910 ruling A4-b is that a
# `Parsek.` frame in any exception stack is a finding at ANY count, never a reason
# for a higher ceiling. So this key is independent of `maxTotal`: a spec may arm
# either, or both, and a block arming only this one leaves the count report-only.
UNITY_EXCEPTIONS_MAX_PARSEK_FRAMES_KEY = "maxParsekFrames"
# The Parsek THROW-SITE ceiling (operator ruling 2026-09-22 on todo
# UNITY-PARSEK-FRAME-CALLER-SHAPE: split the metric). `parsekFrames` counts any
# exception with a `Parsek.` frame anywhere on its stack, which includes a stock throw
# deep inside a stock method that Parsek code merely CALLED (V23M's wheel NRE under
# `TimeJumpManager.PutLoadedVesselsOnRails`, RF-11's scene-switch NRE under the seam's
# `LoadGameImpl`). `parsekThrowSite` is the subset whose throw site is a Parsek frame
# (see ``UNITY_STACK_FRAME``); `parsekCaller` is the rest. This key gates on the
# throw-site subset alone, so a lane whose only Parsek frames are callers can still
# arm a Parsek-owned ceiling. Independent of the other two keys.
UNITY_EXCEPTIONS_MAX_PARSEK_THROW_SITE_KEY = "maxParsekThrowSite"
UNITY_EXCEPTIONS_KEYS: Tuple[str, ...] = (UNITY_EXCEPTIONS_MAX_TOTAL_KEY,
                                          UNITY_EXCEPTIONS_MAX_PARSEK_FRAMES_KEY,
                                          UNITY_EXCEPTIONS_MAX_PARSEK_THROW_SITE_KEY)

UNITY_EXCEPTIONS_STATUS_REPORT = "REPORT"

# STACK READING. KSP.log is Unity's log with a record header on every logged line
# (`[LOG 22:17:48.820] ...`, likewise WRN / ERR / EXC / AST); a multi-line record's
# continuation lines carry NO header. Unity writes an exception's stack as exactly
# such continuation lines, in two measured shapes:
#   [EXC 22:17:48.820] NullReferenceException: Object reference not set ...
#   <TAB>MapObject.Awake () (at <4b44...>:0)
#   <TAB>Parsek.GhostMapPresence:EnsureGhostOrbitRenderers()
# and the GameEvents handler shape, which ends in a blank line:
#   [ERR 22:17:48.846] Exception handling event onVesselDestroy in class SpaceTracking:System.NullReferenceException: ...
#     at KSP.UI.Screens.SpaceTracking.onVesselDestroyed (Vessel v) [0x000f8] in <4b44...>:0
# So an exception's stack block is every line after its header line (a counted line or a
# frames-only opener, below) up to the next record header, exception line or `[Parsek]` line,
# whichever comes first. A header with no continuation lines is a truncated stack:
# it counts toward the total and can never count as a Parsek frame.
UNITY_LOG_RECORD_HEADER = re.compile(r"^\[(?:LOG|WRN|ERR|EXC|AST)\s+\d{1,2}:\d{2}:\d{2}(?:\.\d+)?\]")
# A Parsek frame is a stack line whose METHOD is in the Parsek assembly's namespace:
# the frame text, after the optional `at ` and `(wrapper ...)` prefixes, begins with
# `Parsek.`. Anchored at the start on purpose - `System.Linq.Enumerable.Any[Parsek.
# Recording]` is a stock frame with a Parsek type argument, and a Harmony-patched
# stock method (`SpaceTracking.buildVesselsList_Patch2`) is the STOCK body: a Parsek
# prefix or postfix that threw would appear as its own `Parsek.Patches...` frame.
UNITY_PARSEK_FRAME = re.compile(r"^\s*(?:at\s+)?(?:\(wrapper[^)]*\)\s*)?(Parsek\.[^\s(]+)")
# THE THROW SITE. A stack frame line is a continuation line whose text, after the same
# optional `at ` / `(wrapper ...)` prefixes, is a qualified method name (it carries a
# `.` or `:`) followed by its argument list: `<TAB>MapObject.Awake () (at <...>:0)`,
# `<TAB>Vessel:AddOrbitRenderer()`,
# `  at SpaceCenterCamera2.OnSceneSwitch (GameScenes scene) [0x0] in <...>:0`. Both
# Unity shapes list the INNERMOST frame first, so the throw site is the first frame
# line of the block. Message continuation lines (a multi-line exception message such
# as `Details(see log)`, a blank line) are not frames and are skipped.
# TRANSPARENT FRAMES. The runtime and engine layers - the BCL (`System.` / `Mono.`,
# e.g. `System.Math.Sign`, `Dictionary.get_Item`, `Enumerable.First`) and the Unity
# engine (`UnityEngine.`, including `(wrapper managed-to-native) UnityEngine.` ECalls,
# e.g. `Transform.get_position` on a destroyed object, `GetComponent[T]`,
# `GUILayoutUtility.EndLayoutGroup`) - throw there on behalf of their CALLER's
# arguments or state (NaN, a missing key, a dead object, an unbalanced layout group),
# so the throw site is the first frame outside them. Without that, S0.7's
# `ArithmeticException` from `Parsek.BallisticExtrapolator+TwoBodyOrbit.
# SolveHyperbolicKepler` passing NaN to `System.Math.Sign`, or a Parsek window's
# mismatched `GUILayout` group, would read as caller shapes. KSP, VehiclePhysics and
# other-mod frames are NOT transparent: a throw inside them under a Parsek caller is
# exactly the caller shape the split exists to separate.
# THE LOG-SITE STOP. In an `[EXC]` record the exception's own frames end where Unity's
# logger begins (`UnityEngine.DebugLogHandler:LogException`); every frame after it is
# the stack that CAUGHT and logged the exception (for a Unity message such as
# `OnDisable`, the engine call that invoked it), never the throw. So the transparent
# walk stops there: a block whose own frames were all transparent has an engine throw
# site, and a Parsek frame found only past the stop is a caller.
UNITY_STACK_FRAME = re.compile(
    r"^\s*(?:at\s+)?(?:\(wrapper[^)]*\)\s*)?[^\s(]*[.:][^\s(]+\s?\(")
UNITY_THROW_SITE_TRANSPARENT_FRAME = re.compile(
    r"^\s*(?:at\s+)?(?:\(wrapper[^)]*\)\s*)?(?:System|Mono|UnityEngine)\.")
UNITY_LOG_SITE_STOP_FRAME = re.compile(
    r"^\s*(?:at\s+)?UnityEngine\.DebugLogHandler[:.]LogException\b")
# The application-quit marker. Every collected harness log that reached a clean exit
# carries exactly one `flushandquit: Application.Quit` line (762 of the 781 unique
# collected runs swept 2026-09-22; the other 19 did not quit through the seam), written by
# `ParsekTestCommandAddon` in the same frame as its `Application.Quit()` call. The
# autorun exit (`InGameTestRunner.PerformAutorunExit`) is the only other quit path
# Parsek drives; no committed spec uses it, and it is listed so a future one is not
# read as "never quit". Matched only on a `[Parsek]` line, so a stack or message
# quoting the text cannot move the boundary. Note `flushandquit: scheduling
# Application.Quit (deferred one frame)` precedes the real quit and does NOT match.
UNITY_QUIT_MARKERS: Tuple[str, ...] = (
    "flushandquit: Application.Quit",
    "autorun exit: teardown+export complete",
)
# FRAMES-ONLY OPENERS. The four counted patterns are the classes a `maxTotal` budgets,
# but a Parsek frame is a finding under ANY exception class (an
# `InvalidOperationException` from LINQ, a `KeyNotFoundException` in a Parsek event
# handler). So two more line shapes open a stack block without touching ``counts``:
# any `[EXC ...]` record (Unity's own uncaught-exception record, whatever the class)
# and the GameEvents dispatcher's `Exception handling event <evt> in class
# <Type>:<Namespace.Class>Exception` line. Such an occurrence feeds only the stack
# figures (parsekFrames, its site, afterQuit) and ``uncounted``, so ``total`` and every
# armed ``maxTotal`` are unchanged by construction.
UNITY_EXC_RECORD = re.compile(r"^\[EXC\s+\d{1,2}:\d{2}:\d{2}(?:\.\d+)?\]")
UNITY_EVENT_HANDLER_EXCEPTION = re.compile(r"Exception handling event .*:\s*[\w.`+]*Exception\b")


@dataclass(frozen=True)
class UnityStackScan:
    """The stack-reading half of the raw-Unity-exception scan.

    ``counts`` is byte-identical to ``scan_unity_exceptions`` (per pattern, zeros
    included). ``uncounted`` is the number of exception occurrences of any OTHER class
    (the frames-only openers above). ``parsek_frames`` counts exception occurrences, of
    any class, whose stack block holds at least one ``Parsek.`` frame; ``after_quit``
    counts occurrences of any class logged after the first quit marker (``quit_marker_seen`` says whether there was one, so a 0 on a
    killed log is not read as "clean teardown"). ``parsek_frame_sites`` maps the
    FIRST (innermost) Parsek frame of each such occurrence, normalized to
    ``Namespace.Type.Method``, to its count - the evidence a mismatch names.
    ``parsek_throw_site`` is the subset of ``parsek_frames`` whose THROW SITE (first
    non-transparent frame line, ``UNITY_STACK_FRAME``) is itself a Parsek frame, and
    ``parsek_caller`` the rest (a Parsek frame present but not the throw site), so the
    two always sum to ``parsek_frames``. ``parsek_throw_site_sites`` keys the
    throw-site subset by that frame. ``after_quit_frameless`` is the part of ``counts``
    (counted patterns only, never a frames-only opener) logged after the first quit
    marker in a block with no Parsek frame: stock or third-party scene teardown after
    Parsek asked to quit, which an armed ``maxTotal`` does not count.
    """
    counts: Dict[str, int]
    parsek_frames: int = 0
    after_quit: int = 0
    quit_marker_seen: bool = False
    parsek_frame_sites: Dict[str, int] = field(default_factory=dict)
    uncounted: int = 0
    parsek_throw_site: int = 0
    parsek_caller: int = 0
    parsek_throw_site_sites: Dict[str, int] = field(default_factory=dict)
    after_quit_frameless: int = 0


@dataclass(frozen=True)
class UnityExceptionResult:
    """Outcome of the raw-Unity-exception scan.

    ``status`` is ``REPORT`` when the scenario arms neither ceiling (counts
    recorded, verdict untouched), else ``PASS`` / ``FAIL``. ``gating`` mirrors that
    as a bool so the caller does not string-compare. ``counts`` is per-pattern;
    ``total`` is their sum. The stack fields are ``None`` when the caller passed no
    stack scan.
    """
    status: str
    gating: bool
    total: int
    counts: Dict[str, int] = field(default_factory=dict)
    max_total: Optional[int] = None
    mismatches: Tuple[str, ...] = tuple()
    parsek_frames: Optional[int] = None
    after_quit: Optional[int] = None
    max_parsek_frames: Optional[int] = None
    parsek_frame_sites: Dict[str, int] = field(default_factory=dict)
    parsek_throw_site: Optional[int] = None
    parsek_caller: Optional[int] = None
    max_parsek_throw_site: Optional[int] = None
    parsek_throw_site_sites: Dict[str, int] = field(default_factory=dict)
    after_quit_frameless: Optional[int] = None


def _normalize_parsek_frame(raw: str) -> str:
    """``Parsek.GhostMapPresence:EnsureGhostOrbitRenderers()`` (EXC shape) and
    ``Parsek.GhostMapPresence.EnsureGhostOrbitRenderers`` (ERR ``at`` shape) are the
    same site; key both as the dotted form so a site count does not split by shape."""
    return raw.replace(":", ".").rstrip(".")


def scan_unity_exception_stacks(log_text: Optional[str]) -> UnityStackScan:
    """Count raw Unity exceptions AND read the stack under each one (pure).

    The counting rule is exactly ``scan_unity_exceptions``'s (per LINE, `[Parsek]`
    lines skipped, one count per matching pattern), so ``counts`` never moves an
    armed ``maxTotal``. On top of it, each counted line opens a stack block (see
    ``UNITY_LOG_RECORD_HEADER``), and so does a frames-only opener
    (``UNITY_EXC_RECORD`` / ``UNITY_EVENT_HANDLER_EXCEPTION``) that matched no counted
    pattern, with weight 1 and no effect on ``counts``. An occurrence counts once
    toward ``parsek_frames`` when its block holds a ``UNITY_PARSEK_FRAME``, and once
    toward ``after_quit`` when it follows the first ``UNITY_QUIT_MARKERS`` line. A line
    that matches two counted patterns counts once per pattern in ``counts`` and
    likewise in the stack figures. The first non-transparent frame line of a block
    (``UNITY_THROW_SITE_TRANSPARENT_FRAME``, walked no further than
    ``UNITY_LOG_SITE_STOP_FRAME``) is its throw site: when that frame is a Parsek frame the occurrence also counts toward
    ``parsek_throw_site``, otherwise a Parsek frame anywhere in the block counts it
    toward ``parsek_caller``. For a GameEvents ``[ERR]`` record the stack stops at the
    event dispatch, so its throw site is the handler's own innermost frame: a Parsek
    handler that threw reads as a throw site, and a stock handler reads as neither (its
    ``[EXC]`` twin carries any Parsek caller). A block with no frame line (a truncated
    stack) has no throw site and, having no Parsek frame either, counts in neither.
    """
    counts: Dict[str, int] = {name: 0 for name, _ in UNITY_EXCEPTION_PATTERNS}
    sites: Dict[str, int] = {}
    throw_sites: Dict[str, int] = {}
    parsek_frames = 0
    parsek_throw_site = 0
    after_quit = 0
    after_quit_frameless = 0
    quit_seen = False
    uncounted = 0
    open_weight = 0          # pattern hits (1 for frames-only) of the open block
    open_counted = False     # the open block's hits are counted patterns (in ``counts``)
    open_after_quit = False  # the open block was opened after the quit marker
    open_site: Optional[str] = None
    open_throw_seen = False  # the block's throw-site frame line has been read
    open_throw_site: Optional[str] = None   # that frame, when it is a Parsek frame

    def close_block() -> None:
        nonlocal parsek_frames, parsek_throw_site, open_weight, open_site
        nonlocal open_throw_seen, open_throw_site, after_quit_frameless
        nonlocal open_counted, open_after_quit
        if open_weight and open_site is None and open_counted and open_after_quit:
            after_quit_frameless += open_weight
        if open_weight and open_site is not None:
            parsek_frames += open_weight
            sites[open_site] = sites.get(open_site, 0) + open_weight
            if open_throw_site is not None:
                parsek_throw_site += open_weight
                throw_sites[open_throw_site] = throw_sites.get(open_throw_site, 0) + open_weight
        open_weight = 0
        open_site = None
        open_throw_seen = False
        open_throw_site = None
        open_counted = False
        open_after_quit = False

    for line in (log_text or "").splitlines():
        if "[Parsek]" in line:
            close_block()
            if not quit_seen and any(m in line for m in UNITY_QUIT_MARKERS):
                quit_seen = True
            continue
        hits = 0
        for name, pat in UNITY_EXCEPTION_PATTERNS:
            if pat.search(line) is not None:
                counts[name] += 1
                hits += 1
        counted = hits > 0
        if not hits and (UNITY_EXC_RECORD.match(line) is not None
                         or UNITY_EVENT_HANDLER_EXCEPTION.search(line) is not None):
            uncounted += 1
            hits = 1         # a frames-only block; ``counts`` untouched
        if hits:
            close_block()
            open_weight = hits
            open_counted = counted
            open_after_quit = quit_seen
            if quit_seen:
                after_quit += hits
            continue
        if UNITY_LOG_RECORD_HEADER.match(line):
            close_block()
            continue
        if not open_weight:
            continue
        m = UNITY_PARSEK_FRAME.match(line)
        if open_site is None and m is not None:
            open_site = _normalize_parsek_frame(m.group(1))
        if not open_throw_seen and UNITY_STACK_FRAME.match(line) is not None:
            if UNITY_LOG_SITE_STOP_FRAME.match(line) is not None:
                open_throw_seen = True       # engine throw site; the rest is the log site
            elif UNITY_THROW_SITE_TRANSPARENT_FRAME.match(line) is None:
                open_throw_seen = True
                if m is not None:
                    open_throw_site = _normalize_parsek_frame(m.group(1))
    close_block()
    return UnityStackScan(counts, parsek_frames, after_quit, quit_seen, sites, uncounted,
                          parsek_throw_site, parsek_frames - parsek_throw_site, throw_sites,
                          after_quit_frameless)


def scan_unity_exceptions(log_text: Optional[str]) -> Dict[str, int]:
    """Count raw Unity exception occurrences per pattern in a KSP.log body (pure).

    `[Parsek]`-tagged lines are SKIPPED: a Parsek line that names an exception is
    the mod REPORTING a caught one (already covered by the `[Parsek][ERROR]`
    forbidden tokens and by WRN-001), while this scan is about the exceptions
    nobody caught. Counting both would double-signal the same event and make the
    number an operator has to calibrate against un-interpretable.

    Every pattern gets a key, including a zero, so a result JSON reads as a
    measurement ("we looked, and saw none") rather than an absence. This is the
    OPPOSITE convention to ``count_anomaly_tokens`` (which omits zeros) - deliberate,
    and explained there.

    The per-pattern view of ``scan_unity_exception_stacks``; callers that also need
    the stack figures call that once instead of walking the log twice.
    """
    return dict(scan_unity_exception_stacks(log_text).counts)


def evaluate_unity_exceptions(counts: Optional[Dict[str, int]],
                              block: Optional[Dict],
                              stacks: Optional[UnityStackScan] = None) -> UnityExceptionResult:
    """Judge the scanned counts against an optional ``[expectations.unityExceptions]``.

    ABSENT block -> ``REPORT`` (non-gating). A DECLARED block gates on whichever of
    its two ceilings it arms: total > ``maxTotal`` -> ``FAIL`` naming the per-pattern
    breakdown; ``parsekFrames`` > ``maxParsekFrames`` -> ``FAIL`` naming the Parsek
    frame sites. Both over -> both mismatches. A declared block arming neither still
    reports (it declares nothing to gate on).

    ``maxParsekThrowSite`` gates the same way on ``parsekThrowSite`` (the subset whose
    throw site is a Parsek frame), naming the throw-site frames.

    ``maxTotal`` judges ``total`` LESS ``stacks.after_quit_frameless``: an exception
    logged after Parsek's quit marker with no Parsek frame on its stack is scene
    teardown by stock or another mod (KnowledgeBase, CrewHatchController, MechJeb
    ``OnDestroy``; todo L2-AFTER-QUIT-STOCK-NRE), so a zero ceiling stays a zero for the
    flight. ``total`` and ``counts`` still report every line, and an after-quit
    exception WITH a Parsek frame still counts (and feeds ``maxParsekFrames``).

    ``maxParsekFrames`` or ``maxParsekThrowSite`` armed with no ``stacks`` passed is
    FAIL-CLOSED ("unmeasured"): a ceiling that silently read as PASS because nobody
    looked is the fail-open this block exists to close. run.py always passes the
    stack scan.
    """
    counts = dict(counts or {})
    total = sum(int(v) for v in counts.values())
    pf = stacks.parsek_frames if stacks is not None else None
    aq = stacks.after_quit if stacks is not None else None
    sites = dict(stacks.parsek_frame_sites) if stacks is not None else {}
    pts = stacks.parsek_throw_site if stacks is not None else None
    pc = stacks.parsek_caller if stacks is not None else None
    ts_sites = dict(stacks.parsek_throw_site_sites) if stacks is not None else {}
    aqf = stacks.after_quit_frameless if stacks is not None else None
    gated_total = total - (aqf or 0)

    def _armed(key: str) -> Optional[int]:
        raw = block.get(key) if isinstance(block, dict) else None
        if raw is None or isinstance(raw, bool) or not isinstance(raw, int):
            return None
        return int(raw)

    max_total = _armed(UNITY_EXCEPTIONS_MAX_TOTAL_KEY)
    max_pf = _armed(UNITY_EXCEPTIONS_MAX_PARSEK_FRAMES_KEY)
    max_pts = _armed(UNITY_EXCEPTIONS_MAX_PARSEK_THROW_SITE_KEY)
    if max_total is None and max_pf is None and max_pts is None:
        return UnityExceptionResult(UNITY_EXCEPTIONS_STATUS_REPORT, False, total, counts,
                                    None, tuple(), pf, aq, None, sites, pts, pc, None,
                                    ts_sites, aqf)
    mismatches: List[str] = []
    if max_total is not None and gated_total > max_total:
        breakdown = ", ".join("%s=%d" % (n, counts.get(n, 0))
                              for n, _ in UNITY_EXCEPTION_PATTERNS if counts.get(n, 0))
        excluded = (" less %d frameless after quit" % aqf) if aqf else ""
        mismatches.append("unityExceptions.total %d%s > maxTotal %d (%s)"
                          % (gated_total, excluded, max_total, breakdown))
    if max_pf is not None:
        if pf is None:
            mismatches.append("unityExceptions.parsekFrames unmeasured (no stack scan) "
                              "with maxParsekFrames %d armed" % (max_pf,))
        elif pf > max_pf:
            where = ", ".join("%s=%d" % (s, sites[s]) for s in sorted(sites))
            mismatches.append("unityExceptions.parsekFrames %d > maxParsekFrames %d (%s)"
                              % (pf, max_pf, where))
    if max_pts is not None:
        if pts is None:
            mismatches.append("unityExceptions.parsekThrowSite unmeasured (no stack scan) "
                              "with maxParsekThrowSite %d armed" % (max_pts,))
        elif pts > max_pts:
            where = ", ".join("%s=%d" % (s, ts_sites[s]) for s in sorted(ts_sites))
            mismatches.append("unityExceptions.parsekThrowSite %d > maxParsekThrowSite %d (%s)"
                              % (pts, max_pts, where))
    return UnityExceptionResult("FAIL" if mismatches else "PASS", True, total, counts,
                                max_total, tuple(mismatches), pf, aq, max_pf, sites,
                                pts, pc, max_pts, ts_sites, aqf)


def validate_unity_exception_expectations(block: Optional[Dict]) -> List[str]:
    """Validate the optional ``[expectations.unityExceptions]`` block (pre-launch).

    Structural only, and deliberately strict about the keys it accepts: a
    misspelled ceiling that silently degrades to report-only is precisely the
    fail-open this block exists to close.
    """
    if block is None:
        return []
    if not isinstance(block, dict):
        return ["expectations.%s: must be a table" % (UNITY_EXCEPTIONS_BLOCK,)]
    errs: List[str] = []
    unknown = sorted(k for k in block if k not in UNITY_EXCEPTIONS_KEYS)
    if unknown:
        errs.append("expectations.%s: unknown key(s) %s (accepted: %s)"
                    % (UNITY_EXCEPTIONS_BLOCK, unknown, ", ".join(UNITY_EXCEPTIONS_KEYS)))
    for key in UNITY_EXCEPTIONS_KEYS:
        if key in block:
            raw = block[key]
            if isinstance(raw, bool) or not isinstance(raw, int) or raw < 0:
                errs.append("expectations.%s.%s: %r must be a non-negative integer"
                            % (UNITY_EXCEPTIONS_BLOCK, key, raw))
    return errs


def unity_exception_expectation_warnings(block: Optional[Dict]) -> List[str]:
    """Inert-declaration warnings for ``[expectations.unityExceptions]``.

    A declared block arming neither ceiling GATES NOTHING - it degrades silently to
    the same report-only behavior an absent block gets. That is not an error (the
    block is still well-formed), but an author who wrote the header believing they
    had armed a ceiling must be told they have not. WARN rather than ERROR for the
    same reason the inert-token case is a warning: nothing fails at run time."""
    if not isinstance(block, dict):
        return []
    if any(k in block for k in UNITY_EXCEPTIONS_KEYS):
        return []
    return ["expectations.%s: declared with none of `%s` / `%s` / `%s`, so it gates "
            "NOTHING - the scan stays REPORT-ONLY exactly as if the block were absent. Add "
            "`%s = N` (sized from a green run's unityExceptions.total) and/or `%s = 0` "
            "and/or `%s = 0`, or delete the block."
            % (UNITY_EXCEPTIONS_BLOCK, UNITY_EXCEPTIONS_MAX_TOTAL_KEY,
               UNITY_EXCEPTIONS_MAX_PARSEK_FRAMES_KEY,
               UNITY_EXCEPTIONS_MAX_PARSEK_THROW_SITE_KEY, UNITY_EXCEPTIONS_MAX_TOTAL_KEY,
               UNITY_EXCEPTIONS_MAX_PARSEK_FRAMES_KEY,
               UNITY_EXCEPTIONS_MAX_PARSEK_THROW_SITE_KEY)]


# ---------------------------------------------------------------------------
# Ledger-oracle support (design M-B2, docs/dev/design-autotest-ledger-oracle.md).
# The PURE half of the leg-A manifest capture + the produced-save careerSave read.
# The oracle MATH itself lives in the sibling ``oracle.py`` (parse / compute /
# diff / build-result); run.py glues these two libraries together. Everything
# here is side-effect-free over strings / dicts. It stayed import-free of oracle
# until 2026-07-31: `validate_ledger_expectations` now takes a DEFERRED
# `import oracle` to delegate per-entry validation (oracle imports only stdlib,
# so there is no cycle). Everything ELSE here is still oracle-free - it emits the
# raw entry-dict shape oracle.parse_manifest_entries consumes, and reads
# oracle-entry objects structurally via duck typing in the cross-check.
# ---------------------------------------------------------------------------

# The [expectations.ledger] spec-surface vocabulary (design Data Model ~226). v1
# accepts exactly one value each; a literal {funds,science,reputation} seed and
# non-default tolerance profiles are RESERVED (validate rejects an unknown value).
LEDGER_SEED_FROM_VALUES: Tuple[str, ...] = ("template",)
LEDGER_TOLERANCE_VALUES: Tuple[str, ...] = ("default",)

# The stock-award CROSS-CHECK mode (2026-07-29, shipped with the pattern rewrite).
# `report` (the DEFAULT, and what every committed spec but ONE takes by declaring
# nothing) records every unmatched captured award as a REPORT-ONLY oracle
# divergence; `gate` restores the hard PARSEK-FAIL(ledger) the code always
# intended. `CL-2-pod-impact-ledger` has declared `gate` since 2026-07-31.
#
# WHY THE DEFAULT IS `report` AND NOT `gate` (historical, and still the default).
# The cross-check was WRITTEN as a hard gate, but for a long time it had never once
# run with a working capture - it first did on 2026-07-30. STOCK_AWARD_PATTERNS
# matched invented shapes, so the captured set was empty on every flight and the
# gate could not fire. Making the patterns real turns that dormant gate live in one
# step, against scenarios NOBODY has measured it on. So the mechanism lands
# report-only, the counts land in the result JSON, and an operator arms
# `captureCrossCheck = "gate"` per scenario once a green run shows what that
# scenario's baseline award set actually is.
#
# CORRECTED 2026-07-29: this comment used to justify the deferral with "a career pad
# hop trips RecordsSpeed / FirstLaunch / RecordsAltitude funds awards plus two
# Progression rep awards, none declared by any L1 manifest". The three FUNDS awards
# are invisible to the capture - KSP logs none of them (STOCK_AWARD_PATTERNS_DEAD) -
# so only the `Progression` rep awards could ever surface as unexpected. The deferral
# still stands, for a stronger reason: no L1 spec can capture ANYTHING (all six are
# funds-only / science-only / all-zero / manifest-less, and all six are scene-ksc runs
# that never fly), so arming `gate` there would be a no-op gate reading green forever.
# Arming wants a REPUTATION-producing scenario.
LEDGER_CAPTURE_CROSS_CHECK_KEY = "captureCrossCheck"
LEDGER_CAPTURE_CROSS_CHECK_REPORT = "report"
LEDGER_CAPTURE_CROSS_CHECK_GATE = "gate"
LEDGER_CAPTURE_CROSS_CHECK_VALUES: Tuple[str, ...] = (
    LEDGER_CAPTURE_CROSS_CHECK_REPORT, LEDGER_CAPTURE_CROSS_CHECK_GATE,
)


def capture_cross_check_gates(ledger_block: Optional[Dict]) -> bool:
    """Does this scenario's ``[expectations.ledger]`` ARM the stock-award
    cross-check (pure)?

    True only for an explicit ``captureCrossCheck = "gate"``. An absent block, an
    absent key, or an unparsed value -> False (report-only). Fail-OPEN is correct
    here and only here: the alternative is a gate armed by accident on a scenario
    whose award baseline nobody has measured, which is how a green nightly turns
    red on a regex rather than on a defect. A malformed value never reaches this
    function - ``validate_ledger_expectations`` rejects it pre-launch."""
    if not isinstance(ledger_block, dict):
        return False
    return ledger_block.get(LEDGER_CAPTURE_CROSS_CHECK_KEY) == LEDGER_CAPTURE_CROSS_CHECK_GATE


# The expected-state model of `[expectations.ledger]` (TC-4). Absent / "sum" is the
# original seed + every declared delta. "rewind-aware" places every entry on the
# clock and expects what the game design says the stock pools show at the produced
# save's UT: funds and science AVAILABLE (the minimum projected balance through the
# committed future, floored at zero), reputation running (oracle.
# compute_expected_rewind_aware). It is the model a lane that rewinds or merges
# must declare; `retiredAttempts` names the entry `attempt` labels a Re-Fly
# tombstone retired.
LEDGER_TIMELINE_KEY = "timeline"
LEDGER_RETIRED_ATTEMPTS_KEY = "retiredAttempts"
# Optional milestone awards (oracle.decide_optional_award): manifest entries plus a
# `milestone` id, admitted only when the capture and the produced save both book it.
LEDGER_OPTIONAL_KEY = "optional"
LEDGER_OPTIONAL_MILESTONE_KEY = "milestone"

# The one oracle rejection reason a PRE-LAUNCH gate must NOT raise: it reads the
# captured pool, which is empty by construction before the flight. See the carve-out
# note in validate_ledger_expectations.
_LEDGER_FUNDS_FILL_MARKER = ".funds: null fill-from-capture is ambiguous"


def validate_ledger_expectations(ledger_block: Optional[Dict]) -> List[str]:
    """Validate the ``[expectations.ledger]`` spec-surface block (design ~226).

    A malformed ledger block must never launch KSP. The block-level surface is
    checked here directly (``seedFrom`` / ``tolerances`` in their accepted sets,
    ``manifest`` an array, ``captureCrossCheck`` in its
    accepted set), and the per-ENTRY surface is DELEGATED to
    ``oracle.parse_manifest_entries`` - the very parser whose rejections become a
    hard PARSEK-FAIL(ledger) after the flight - so a spec that would red post-flight
    reds pre-boot instead, for the same reason. The single exception is the funds
    fill-from-capture ambiguity, which reads the captured pool and is therefore
    skipped here; see the carve-out note at the call site. Returns every failing
    rule (mirrors validate_spec)."""
    if not isinstance(ledger_block, dict):
        return ["expectations.ledger: must be a table"]
    errs: List[str] = []
    sf = ledger_block.get("seedFrom", "template")
    if sf not in LEDGER_SEED_FROM_VALUES:
        errs.append("expectations.ledger.seedFrom: %r not in %s (a literal seed is reserved)"
                    % (sf, list(LEDGER_SEED_FROM_VALUES)))
    tol = ledger_block.get("tolerances", "default")
    if tol not in LEDGER_TOLERANCE_VALUES:
        errs.append("expectations.ledger.tolerances: %r not in %s"
                    % (tol, list(LEDGER_TOLERANCE_VALUES)))
    # The Rec-3 route-funds carve-out is gone with supply-route money (todo
    # LOGISTICS-WITHOUT-MONEY); a spec still declaring its keys is refused rather
    # than flown with the key silently ignored.
    for retired in ("rec3CarveOut", "rec3Whitelist"):
        if retired in ledger_block:
            errs.append("expectations.ledger.%s: retired with supply-route money "
                        "(todo LOGISTICS-WITHOUT-MONEY); remove the key" % retired)
    manifest = ledger_block.get("manifest", [])
    if not isinstance(manifest, list):
        errs.append("expectations.ledger.manifest: must be an array of entry tables")
    else:
        # PRE-LAUNCH ENTRY VALIDATION IS THE ORACLE'S OWN PARSER, CALLED HERE - not a
        # hand-rolled mirror of a chosen subset of its rules.
        #
        # WHY DELEGATION RATHER THAN A MIRROR (PR #1397 review, second pass). A
        # rejected manifest entry is a HARD manifest-parse-error PARSEK-FAIL(ledger)
        # AFTER the flight, so EVERY shape the oracle rejects costs a full flight to
        # discover. An earlier version of this function mirrored only `utWindow`,
        # then only `utWindow` + `ut` + entry-is-a-table, and justified the remainder
        # as "value/semantic rules rather than shape rules". That boundary did not
        # survive scrutiny: running the oracle with `captured=None` (exactly
        # pre-launch knowledge) rejects EVERY one of its rules deterministically, and
        # two of the supposedly-semantic ones - `seq` (must be an int) and
        # `stockReason` (non-empty string or array of them) - are pure type/shape
        # rules that CL-2's own manifest hand-writes on every entry. The honest
        # boundary is not "shape vs value", it is "does the rule need the produced
        # log?", and the answer is no for all but one. Delegating also removes the
        # drift surface entirely: there is no second implementation to keep in step.
        #
        # THE ONE CARVE-OUT: the funds fill-from-capture ambiguity. That rule reads
        # the CAPTURED pool, which is empty by construction pre-launch, so a null
        # funds amount always looks ambiguous here. Rejecting it would refuse a spec
        # the oracle could accept at run time - the UNSAFE direction (a pre-launch
        # gate must never be stricter than the parser it front-runs). It is skipped,
        # which leaves exactly one entry shape that still costs a flight; today that
        # shape is unreachable anyway (`STOCK_AWARD_PATTERNS_DEAD` - KSP logs no
        # funds award, so the fill can never resolve), and it is the only rule whose
        # pre-launch answer could ever differ from its run-time one.
        #
        # Error text is re-prefixed `entry[N]` -> `manifest[N]` so a reader is
        # pointed at the spec's own key path rather than the oracle's internal one.
        import oracle  # deferred sibling import: lib/ is on sys.path for every
                       # caller that already imported hlib from it, and oracle
                       # imports nothing from hlib (no cycle).
        for err in oracle.parse_manifest_entries(manifest).errors:
            if _LEDGER_FUNDS_FILL_MARKER in err:
                continue
            errs.append("expectations.ledger.manifest" + err.replace("entry[", "[", 1))
    errs.extend(_validate_ledger_optional(ledger_block))
    if LEDGER_CAPTURE_CROSS_CHECK_KEY in ledger_block:
        mode = ledger_block.get(LEDGER_CAPTURE_CROSS_CHECK_KEY)
        if mode not in LEDGER_CAPTURE_CROSS_CHECK_VALUES:
            errs.append("expectations.ledger.%s: %r not in %s"
                        % (LEDGER_CAPTURE_CROSS_CHECK_KEY, mode,
                           list(LEDGER_CAPTURE_CROSS_CHECK_VALUES)))
    errs.extend(_validate_ledger_timeline(ledger_block, manifest))
    return errs


def _validate_ledger_optional(ledger_block: Dict) -> List[str]:
    """The `[[expectations.ledger.optional]]` surface, pre-launch: an array of entry
    tables, each naming a non-empty `milestone` id and otherwise a manifest entry the
    oracle's own parser accepts. Refused under the rewind-aware model, which does not
    model it (an optional award there would be placed on a clock nobody declared)."""
    if LEDGER_OPTIONAL_KEY not in ledger_block:
        return []
    import oracle  # deferred sibling import, as in validate_ledger_expectations
    raw = ledger_block.get(LEDGER_OPTIONAL_KEY)
    if not isinstance(raw, list):
        return ["expectations.ledger.%s: must be an array of entry tables" % LEDGER_OPTIONAL_KEY]
    errs: List[str] = []
    if ledger_block.get(LEDGER_TIMELINE_KEY, oracle.TIMELINE_SUM) == oracle.TIMELINE_REWIND_AWARE:
        errs.append("expectations.ledger.%s: the %r model does not model optional awards"
                    % (LEDGER_OPTIONAL_KEY, oracle.TIMELINE_REWIND_AWARE))
    for i, e in enumerate(raw):
        if not isinstance(e, dict):
            errs.append("expectations.ledger.%s[%d]: not a table" % (LEDGER_OPTIONAL_KEY, i))
            continue
        ms = e.get(LEDGER_OPTIONAL_MILESTONE_KEY)
        if not isinstance(ms, str) or not ms.strip():
            errs.append("expectations.ledger.%s[%d].%s: %r must be a non-empty milestone id "
                        "(for example 'Kerbin/Landing')"
                        % (LEDGER_OPTIONAL_KEY, i, LEDGER_OPTIONAL_MILESTONE_KEY, ms))
        for err in oracle.parse_manifest_entries([e]).errors:
            if _LEDGER_FUNDS_FILL_MARKER in err:
                errs.append("expectations.ledger.%s[%d]: an optional award needs an "
                            "author constant (no fill-from-capture)" % (LEDGER_OPTIONAL_KEY, i))
                continue
            errs.append(("expectations.ledger.%s[%d]" % (LEDGER_OPTIONAL_KEY, i))
                        + err.split("]", 1)[1])
    return errs


def _validate_ledger_timeline(ledger_block: Dict, manifest) -> List[str]:
    """The rewind-aware model's spec surface (TC-4), checked pre-launch because each
    rule otherwise costs a flight: an unknown model name, a `retiredAttempts` that is
    not a list of non-empty strings, a retired label no entry carries (a typo that
    would retire nothing and quietly move the expectation), `retiredAttempts` on the
    sum model (inert there), and, under the rewind-aware model, an entry with neither
    `ut` nor `utWindow` (it cannot be placed on the clock)."""
    import oracle  # deferred sibling import, as in validate_ledger_expectations
    errs: List[str] = []
    model = ledger_block.get(LEDGER_TIMELINE_KEY, oracle.TIMELINE_SUM)
    if model not in oracle.TIMELINES:
        errs.append("expectations.ledger.%s: %r not in %s"
                    % (LEDGER_TIMELINE_KEY, model, list(oracle.TIMELINES)))
        return errs
    entries = manifest if isinstance(manifest, list) else []
    if LEDGER_RETIRED_ATTEMPTS_KEY in ledger_block:
        retired = ledger_block.get(LEDGER_RETIRED_ATTEMPTS_KEY)
        if model != oracle.TIMELINE_REWIND_AWARE:
            errs.append("expectations.ledger.%s: only the %r model reads it; under %r it "
                        "would retire nothing" % (LEDGER_RETIRED_ATTEMPTS_KEY,
                                                  oracle.TIMELINE_REWIND_AWARE, model))
        elif (not isinstance(retired, list)
              or any(not isinstance(a, str) or not a.strip() for a in retired)):
            errs.append("expectations.ledger.%s: %r must be an array of non-empty "
                        "attempt labels" % (LEDGER_RETIRED_ATTEMPTS_KEY, retired))
        else:
            labels = {e.get("attempt") for e in entries if isinstance(e, dict)}
            for a in retired:
                if a not in labels:
                    errs.append("expectations.ledger.%s: %r names no manifest entry's "
                                "attempt (it would retire nothing)"
                                % (LEDGER_RETIRED_ATTEMPTS_KEY, a))
    if model == oracle.TIMELINE_REWIND_AWARE:
        for i, e in enumerate(entries):
            if not isinstance(e, dict):
                continue
            if e.get("ut") is None and e.get("utWindow", e.get("ut_window")) is None:
                errs.append("expectations.ledger.manifest[%d]: the %r model needs ut or "
                            "utWindow on every entry (an entry off the clock is neither "
                            "past nor committed future)" % (i, oracle.TIMELINE_REWIND_AWARE))
    return errs


# The only keys `[expectations.world.roster]` accepts. Both are LISTS of kerbal
# names; the oracle correlates by name (oracle.diff_world_roster).
WORLD_ROSTER_KEYS = ("present", "absent")


def validate_world_roster_expectations(roster_block: Optional[Dict]) -> List[str]:
    """Validate the ``[expectations.world.roster]`` spec-surface block.

    Same rationale as ``validate_ledger_expectations``: a malformed roster block
    must never launch KSP. Two shapes matter, and both are silent no-ops without
    this gate:

    - An UNKNOWN key (``presnt = [...]``, ``dead = [...]``) contributes no claim,
      so the flight greens having asserted nothing. Rejected.
    - A SCALAR string (``absent = "Bill Kerman"``) is the natural TOML slip for a
      single name. The oracle iterates its declared sequences, so a bare string
      iterates CHARACTERS - it would assert on "B", "i", "l", ... and red for the
      wrong reason. Rejected: each key must be a LIST of non-empty strings.

    Returns every failing rule (mirrors validate_spec)."""
    if not isinstance(roster_block, dict):
        return ["expectations.world.roster: must be a table"]
    errs: List[str] = []
    for key in sorted(roster_block.keys()):
        if key not in WORLD_ROSTER_KEYS:
            errs.append("expectations.world.roster.%s: unknown key (accepted: %s)"
                        % (key, list(WORLD_ROSTER_KEYS)))
    for key in WORLD_ROSTER_KEYS:
        if key not in roster_block:
            continue
        val = roster_block.get(key)
        if not isinstance(val, list):
            errs.append("expectations.world.roster.%s: %r must be an array of kerbal "
                        "names (a bare string iterates characters)" % (key, val))
            continue
        for idx, name in enumerate(val):
            if not isinstance(name, str) or not name.strip():
                errs.append("expectations.world.roster.%s[%d]: %r must be a non-empty "
                            "kerbal name" % (key, idx, name))
    return errs


def parse_career_save_block(analysis_json) -> Optional[Dict]:
    """Extract the ``careerSave`` block from a ``.analysis.json`` (string or dict).

    Design verifier step 1 (~455): the ledger-oracle verifier reads the parsed
    produced-save totals from THIS block. Returns the block dict when present (it
    carries its own ``parsed`` / ``hasX`` facet flags, so facet-absence is read
    from the flags, NEVER from a missing block). Returns None when the block is
    ABSENT ENTIRELY (an old / broken analyzer -> the caller treats it as
    INVALID(tooling), edge 13, NEVER a silent pass) or the JSON is unparseable. A
    ``{parsed:false}`` block is returned AS-IS (facet-absent, not tooling-missing,
    per the WRITER CONTRACT that the block is ALWAYS emitted when the analyzer ran).
    """
    obj = analysis_json
    if isinstance(analysis_json, str):
        try:
            obj = json.loads(analysis_json)
        except (ValueError, TypeError):
            return None
    if not isinstance(obj, dict):
        return None
    block = obj.get("careerSave")
    if not isinstance(block, dict):
        return None
    return block


@dataclass(frozen=True)
class StockAwardPattern:
    """One enumerated, EN-pinned stock KSP.log award-line pattern (design Behavior
    "Manifest capture" ~372). ``facet`` is the career pool the award credits
    (``funds`` / ``science`` / ``reputation``); ``kind`` is the manifest kind. The
    ``regex`` MUST define a named group ``amount`` (the per-event DELTA) and MAY
    define ``reason`` (the stock ``TransactionReasons`` key), ``guid`` (contract
    identity) or ``subject`` (per-subject science id). ``measuredFrom`` cites the
    ARCHIVED REAL LOG LINE the pattern was derived from - not a design paragraph, a
    line a flight actually produced. A shape nobody has measured is NOT enumerated
    (see the science note below); inventing one is what made this table dead."""
    kind: str
    facet: str
    regex: "re.Pattern"
    emitter: str
    measured_from: str = ""


# UT correlation source (design ~390): a stock award line is not self-stamped, so
# the capture assigns ``ut`` by the NEAREST UT-stamped [Parsek] line at or before
# it. Parsek log lines carry ``ut=<value>``.
_STOCK_UT_RE = re.compile(r"\[Parsek\].*?\but=(?P<ut>-?\d+(?:\.\d+)?)")

# THE PATTERNS WERE DEAD AGAINST REAL LOGS, and this is the rewrite (2026-07-29,
# known-gate 3). The previous enumeration matched INVENTED shapes - keyed forms
# like `ContractSystem ... funds=<n>` and `ResearchAndDevelopment ... delta=<n>` -
# that no KSP build emits. Consequence: `parse_stock_award_lines` captured NOTHING
# on every run ever flown, so `unmatched_captured_awards` had an empty input and
# the ledger oracle's leg-A independence cross-check was a STRUCTURAL NO-OP
# dressed as a gate.
#
# The real KSP 1.12 idiom, MEASURED (both CL-1 flights, 2026-07-28, identical
# across them - quoted in docs/dev/todo-and-known-bugs.md:248-257 and, for the
# Progression line, docs/dev/done/todo-and-known-bugs-v4.md:1954):
#
#     Added -9.999828 (-10) reputation: 'VesselLoss'.
#     Added 0.9999995 (1) reputation: 'Progression'.
#
# i.e. `Added <appliedDelta> (<nominal>) reputation: '<TransactionReasons key>'`. The
# leading number is the APPLIED per-event DELTA (the parenthesised value is stock's
# rounded display of the nominal); the quoted tail is the stock reason key, which
# is the only identity a stock award line carries.
#
# ONLY REPUTATION IS CAPTURABLE. KSP LOGS NO FUNDS AWARD AND NO SCIENCE AWARD, and
# that is a property of the game, not a gap in our measurement (2026-07-29,
# known-gate 3 follow-up). Three independent proofs, all reproducible:
#
#   1. Assembly string table (KSP 1.12.5 Assembly-CSharp.dll, UTF-16LE literal
#      counts): `") reputation: '"` = 1, `") reputation. Total Rep: "` = 1,
#      `" funds: '"` = 0, `" science: '"` = 0. Read this as STRONG BUT NOT
#      SELF-SUFFICIENT: it rules out a per-pool literal, but a shared
#      pool-parameterised formatter (`"Added " + n + " " + pool + ": '"`) would
#      defeat a literal count. Proofs 2 and 3 close that hole; the three together
#      are conclusive, proof 1 alone is not. NOTE also that the `") reputation: '"`
#      count of 1 is a DEDUPED user-string-heap entry shared by TWO emit sites
#      (the `Added` and `Adding` branches below), not evidence of a single emitter.
#   2. Decompiled bodies: `Funding.AddFunds(double, TransactionReasons)` and
#      `ResearchAndDevelopment.AddScience(float, TransactionReasons)` mutate the pool
#      and fire GameEvents with NO Debug.Log of any kind. Only `Reputation` logs.
#   3. Field corpus: 137 collected KSP.logs, including a career run that credited
#      +4800 `RecordsSpeed` milestone funds (logs/2026-07-10_2339_rerun4-green),
#      contain ZERO stock funds/science award lines and exactly the rep lines above.
#
# The `Added 4800 funds: 'RecordsSpeed'` line the 2026-07-29 rewrite shipped was
# NEVER MEASURED - it was composed by analogy from the rep line. Its cited source
# (CL-1-pod-impact.toml "progress milestones: RecordsSpeed funds=4800") quotes
# PARSEK's own `[Parsek][INFO][GameStateRecorder] Game state: MilestoneAchieved ...
# funds=4800` line, and `parse_stock_award_lines` skips [Parsek]-tagged lines. So the
# rewrite reproduced, on the funds facet, the exact defect it closed on the others:
# a pattern and its tests agreeing with each other and both disagreeing with KSP.
# The funds pattern is RETIRED to STOCK_AWARD_PATTERNS_DEAD below rather than left
# in place advertising coverage it cannot have (same call, same reasoning, as the
# `icon-jump` retirement in ANOMALY_TOKENS_DEAD).
#
# KNOWN CAPTURE GAPS, two real KSP lines this enumeration deliberately does NOT
# match. They are NOT the same case, and conflating them would mislead whoever picks
# this up next:
#   - `Reputation.addReputation_discrete` logs `Adding <n> (<r>) reputation: '<reason>'.`
#     It DOES carry the TransactionReasons key, in exactly the quoted-tail form the
#     live pattern reads - the only thing that excludes it is the verb ("Adding", not
#     "Added"). So a pattern for it is technically writable and WOULD correlate. It is
#     absent for the one reason that governs this whole table: nobody has measured
#     that line in the field. Add it when a collected log produces one, not before.
#   - The no-reason `AddReputation` branch logs
#     `Added <n> (<r>) reputation. Total Rep: <total>` - period, not colon. This one
#     genuinely carries NO reason key, so it has no identity to correlate on even if
#     it were matched.
#   - THE THIRD GAP, and it is a different KIND from the two above: it is not a line
#     this table declines to match, it is the ABSENCE of a line. A strategy
#     `CurrencyConverter`'s reputation OUTPUT leg reaches the pool through
#     `Reputation.OnCurrenciesModified`, which calls `addReputation_granular` DIRECTLY -
#     bypassing both `AddReputation` and `addReputation_discrete`, the only two routines
#     that log anything. The pool moves and KSP writes NOTHING. So no pattern, present or
#     future, can corroborate a converter reputation leg from the log: `captureCrossCheck`
#     is structurally blind to that whole family, not merely unmeasured on it. Parsek
#     captures the leg from the query event instead (`StrategyConversionCapture` ->
#     `LedgerOrchestrator.BuildStrategyConversionAction` -> a nominal `ReputationEarning`
#     row), and the corroboration that IS available is the seam-declared-vs-save diff plus
#     the in-game `ConverterStrategy_ReputationLeg_CapturesEarning` cell. Do not add a
#     pattern for this one waiting for a field measurement; there is no line to measure.
# An award on either path moves the produced save, so the seam-declared-vs-save diff
# still catches it; only the leg-A corroboration is blind to it.
STOCK_AWARD_PATTERNS: Tuple[StockAwardPattern, ...] = (
    # Reputation - the ONLY stock award KSP writes to the log. `kind` is the generic
    # stock-award kind (see oracle.KINDS): a stock line names its TransactionReasons
    # key, not a manifest semantic, so mapping 'CrewRecruited' onto `kerbal-hire`
    # would be an unmeasured inference layered on top of the capture. The captured
    # amount is the APPLIED delta (post stock rep curve), which is why
    # `to_entry_dict` stamps repMode=applied rather than letting the oracle re-curve
    # a number that is already curved.
    StockAwardPattern(
        "stock-reputation-award", "reputation",
        re.compile(r"\bAdded\s+(?P<amount>-?\d+(?:\.\d+)?(?:[eE][-+]?\d+)?)\s*"
                   r"(?:\(\s*-?\d+(?:\.\d+)?\s*\)\s*)?"
                   r"reputation:\s*'(?P<reason>[^']*)'"),
        "Reputation.AddReputation",
        "Added -9.999828 (-10) reputation: 'VesselLoss'.  (CL-1 flights 1+2, "
        "2026-07-28); Added 0.9999995 (1) reputation: 'Progression'. "
        "(logs/2026-04-19_0049_career-ledger, archived in todo-and-known-bugs-v4.md:1954)"),
)

# RETIRED patterns: enumerated once, emitted by NOTHING in KSP, REMOVED from
# STOCK_AWARD_PATTERNS (2026-07-29). Kept as a named constant so the retirement is
# evidenced rather than silent, and so a maintainer who re-adds a funds pattern has
# to delete this entry and its test - a RE-DECISION forcing function.
#
# BE PRECISE ABOUT WHAT THIS DOES NOT DO. It is a WEAKER guard than the
# ANOMALY_TOKENS_DEAD precedent it is modelled on, and the difference matters. A dead
# anomaly token that gains a producer is caught at RUNTIME, because
# `unlisted_anomaly_reasons` reports any raised reason outside the gated set. There is
# no equivalent reporter here: `parse_stock_award_lines` never says "this line looked
# like an award and matched nothing". So if a future KSP build (or a mod) starts
# logging funds, NOTHING in this module reds - `test_retired_funds_shape_is_not_
# captured` is a pure unit test over these tables and cannot observe the game. The
# actual net for an unmatched award stays what it has always been: the award moves the
# produced save, and the seam-declared-vs-save diff catches it. Closing the gap
# properly would mean an unmatched-award-shape reporter mirroring
# `unlisted_anomaly_reasons`; that is deliberately NOT built here, because no measured
# line motivates it yet.
#
# Removing these moves no verdict by construction - a shape no build emits can never
# be captured.
#
# INVARIANT: this tuple and STOCK_AWARD_PATTERNS are DISJOINT by `kind`.
STOCK_AWARD_PATTERNS_DEAD: Tuple[StockAwardPattern, ...] = (
    StockAwardPattern(
        "stock-funds-award", "funds",
        re.compile(r"\bAdded\s+(?P<amount>-?\d+(?:\.\d+)?(?:[eE][-+]?\d+)?)\s*"
                   r"(?:\(\s*-?\d+(?:\.\d+)?\s*\)\s*)?"
                   r"funds:\s*'(?P<reason>[^']*)'"),
        "Funding.AddFunds (NO Debug.Log exists in this method)",
        "NEVER MEASURED - composed by analogy 2026-07-29, retired the same day. "
        "Assembly-CSharp.dll contains zero occurrences of \" funds: '\"."),
)

# A line reporting a post-grant running BALANCE (not a per-event DELTA) is
# INADMISSIBLE (design ~398 / Mental Model ~196): admitting it would double-count
# against the seed. Such a line is explicitly REJECTED (counted, never captured).
BALANCE_LINE_PATTERNS: Tuple["re.Pattern", ...] = (
    re.compile(r"\b(?:total|current|running|new)\s+funds\b", re.IGNORECASE),
    re.compile(r"\bfunds\s+balance\b", re.IGNORECASE),
    re.compile(r"\b(?:total|current|running|new)\s+science\b", re.IGNORECASE),
    re.compile(r"\b(?:total|current|running|new)\s+reputation\b", re.IGNORECASE),
)


@dataclass(frozen=True)
class CapturedAward:
    """One ``stock-log-captured`` award (design ~85 / ~372). ``ut`` is the nearest
    preceding UT-stamped [Parsek] line's UT, or None; ``seq`` is the log line
    ordinal (the seqKey when ``ut`` is null). Every captured amount is a DELTA.

    ``reason`` is the stock ``TransactionReasons`` key the award line quotes
    (``'VesselLoss'``, ``'Progression'``, ...). It is the ONLY identity a stock award
    line carries - there is no guid and no subject id on one - so it is what
    distinguishes two same-amount awards that differ only in cause. NOTE the capture
    is REPUTATION-ONLY (see STOCK_AWARD_PATTERNS): an earlier version of this
    docstring motivated the field with ``RecordsSpeed`` 4800 vs ``RecordsAltitude``
    4800 on one CL-1 hop, but KSP logs no funds award, so that pair never reaches the
    capture. The measured same-amount case is CL-1's two ``'Progression'`` +1 rep
    awards, which share amount AND reason and are separated by their distinct seqKeys.
    OPTIONAL with a default so every existing positional/keyword construction still
    builds."""
    kind: str
    facet: str
    amount: float
    contract_guid: str
    subject_id: str
    ut: Optional[float]
    seq: int
    raw_line: str
    reason: str = ""

    @property
    def seq_key(self):
        """The dedupe / sort seqKey, TYPE-TAGGED (design ~394), mirroring
        oracle.ManifestEntry.seq_key EXACTLY (the two are compared across types in the
        fill / unmatched matchers): ``("ut", <float>)`` when ``ut`` is known, else
        ``("ord", <int>)`` (the line ordinal). The tag prevents a null-UT ordinal 3
        from spuriously matching a captured award at UT 3.0 (3 == 3.0 untagged)."""
        return ("ut", self.ut) if self.ut is not None else ("ord", self.seq)

    def to_entry_dict(self) -> Dict:
        """The raw entry-dict shape oracle.parse_manifest_entries consumes (a
        ``stock-log-captured`` DELTA entry). Omits a facet key when the amount is
        on a different pool (a missing facet key parses as a 0 delta there)."""
        d: Dict = {
            "kind": self.kind,
            "provenance": "stock-log-captured",
            "amountKind": "delta",
            "seq": self.seq,
            self.facet: self.amount,
        }
        if self.facet == "reputation":
            # A stock rep award line reports the APPLIED (post-curve) delta - the
            # measured `-9.999828` for a nominal -10 IS the curve output. Stamping
            # `applied` stops the oracle putting a second curve pass over a number
            # that already carries one (the 15.1 double-curve distortion).
            d["repMode"] = "applied"
        if self.ut is not None:
            d["ut"] = self.ut
        if self.contract_guid:
            d["contractGuid"] = self.contract_guid
        if self.subject_id:
            d["subjectIds"] = [self.subject_id]
        if self.reason:
            d["stockReason"] = self.reason
        return d


@dataclass(frozen=True)
class StockCaptureResult:
    """Result of grepping the produced KSP.log for stock awards (design leg A)."""
    captured: Tuple[CapturedAward, ...]
    rejected_balance: int
    stock_lines: int  # award lines matched (before dedupe)


# The event-time milestone award line (GameStateRecorder.EnrichPendingMilestoneRewards,
# the Harmony postfix on stock's ProgressNode.AwardProgress, with stock's real
# values), the capture side of an `[[expectations.ledger.optional]]` award. Both the
# Info line and its Verbose store-skipped twin carry the award. A Parsek line, but
# the values are the ones stock awarded at event time, not a recalc output.
MILESTONE_AWARD_LINE_RE = re.compile(
    r"Milestone enriched(?: \(ledger only, store skipped\))?: '(?P<id>[^']+)' "
    r"funds=(?P<funds>-?[0-9]+(?:\.[0-9]+)?) rep=(?P<rep>-?[0-9]+(?:\.[0-9]+)?) "
    r"sci=(?P<sci>-?[0-9]+(?:\.[0-9]+)?)")


def parse_milestone_award_lines(log_text: str) -> Dict[str, List[Tuple[float, float, float]]]:
    """Every captured milestone award in a produced KSP.log, by qualified milestone id
    (``Kerbin/Landing``), as ``(funds, rep, sci)`` in log order (pure)."""
    out: Dict[str, List[Tuple[float, float, float]]] = {}
    for m in MILESTONE_AWARD_LINE_RE.finditer(log_text or ""):
        out.setdefault(m.group("id"), []).append(
            (float(m.group("funds")), float(m.group("rep")), float(m.group("sci"))))
    return out


def parse_stock_award_lines(log_text: str) -> StockCaptureResult:
    """Grep a produced KSP.log body for enumerated stock-award DELTA lines (pure).

    Walks the log once, tracking the most recent UT-stamped [Parsek] line so each
    award correlates to the nearest preceding UT (``ut = None`` + the line ordinal
    ``seq`` as the seqKey when none is in range, design ~390). A running-BALANCE
    line is explicitly REJECTED (counted, never captured; design ~398). At most one
    award is captured per line (the first matching enumerated pattern). This is the
    leg-A CAPTURE the oracle cross-checks against the produced save; a conservative
    enumeration is SAFE for the zero-delta flagship (design Mental Model ~199)."""
    captured: List[CapturedAward] = []
    rejected = 0
    last_ut: Optional[float] = None
    for idx, line in enumerate((log_text or "").splitlines()):
        m_ut = _STOCK_UT_RE.search(line)
        if m_ut is not None:
            try:
                last_ut = float(m_ut.group("ut"))
            except (TypeError, ValueError):
                pass
        # A [Parsek] diagnostic line is NEVER a stock award, but Parsek logs mention
        # stock emitter class names + delta= (e.g. the ledger tracer's ledger-vs-truth
        # lines), which would false-capture as an award and false-red an empty-manifest
        # B10. Skip award/balance matching on any [Parsek]-tagged line -- but only AFTER
        # the last_ut update above, because the UT correlation DEPENDS on these lines
        # (the stock-award UT is read from the nearest preceding [Parsek] ut= stamp).
        if "[Parsek]" in line:
            continue
        if any(bp.search(line) for bp in BALANCE_LINE_PATTERNS):
            rejected += 1
            continue
        for pat in STOCK_AWARD_PATTERNS:
            m = pat.regex.search(line)
            if m is None:
                continue
            try:
                amount = float(m.group("amount"))
            except (TypeError, ValueError):
                continue
            gd = m.groupdict()
            captured.append(CapturedAward(
                kind=pat.kind, facet=pat.facet, amount=amount,
                contract_guid=str(gd.get("guid") or ""),
                subject_id=str(gd.get("subject") or ""),
                ut=last_ut, seq=idx, raw_line=line.strip(),
                reason=str(gd.get("reason") or "")))
            break
    return StockCaptureResult(tuple(captured), rejected, len(captured))


def _captured_identity(award: "CapturedAward") -> str:
    """The identity a captured award carries: contract guid, else science subject,
    else the stock reason key. The reason fallback is load-bearing for the rewritten
    patterns - a stock award line has NO guid and NO subject, so without it two
    DIFFERENT awards of the same size share an identity and the dedupe silently
    collapses them into one effect. (An earlier version cited `RecordsSpeed` 4800 vs
    `RecordsAltitude` 4800 on one CL-1 hop; those are funds awards KSP never logs, so
    they never reach the capture - see STOCK_AWARD_PATTERNS.) Note the reason is NOT
    sufficient on its own: CL-1's two `'Progression'` awards share amount AND reason,
    and are separated by the seqKey the dedupe key also carries."""
    return award.contract_guid or award.subject_id or award.reason


def dedupe_captured_awards(captured: Sequence[CapturedAward]) -> List[CapturedAward]:
    """Dedupe captured awards on ``(seqKey, kind, contractGuid|subjectId|reason,
    roundedAmount)`` keeping the FIRST (design ~404 / edge 2). A stock line
    re-emitted on a scene reload at the SAME seqKey is one effect; a genuine second
    identical award at a DISTINCT seqKey survives (the seqKey is in the key).
    ``roundedAmount`` is the amount to 3 decimals (design ~402) so float-format
    jitter across re-emitted lines does not defeat the dedupe."""
    seen = set()
    out: List[CapturedAward] = []
    for c in captured:
        ident = _captured_identity(c)
        key = (c.seq_key, c.kind, ident, round(c.amount, 3))
        if key in seen:
            continue
        seen.add(key)
        out.append(c)
    return out


# Per-facet agreement window for captured-vs-seam corroboration, mirroring
# oracle.Tolerances defaults. run.py passes the run's ACTUAL tolerances; this is the
# fallback for a direct call. Reputation needs a real window rather than an exact
# compare: a seam entry declares the NOMINAL delta (-10) while the stock line reports
# the APPLIED, post-curve one (the measured -9.999828).
DEFAULT_CAPTURE_MATCH_TOLERANCES: Dict[str, float] = {
    "funds": 1.0, "science": 0.1, "reputation": 0.1,
}


def _entry_facet_amount(entry, facet: str) -> float:
    """The seam entry's declared delta on ``facet`` (structural read, duck-typed so
    this cross-check path needs no oracle import of its own; only
    ``validate_ledger_expectations`` imports oracle). Unknown facet -> 0.0."""
    try:
        return float(getattr(entry, facet, 0.0) or 0.0)
    except (TypeError, ValueError):
        return 0.0


def _identity_conflicts(entry, award: "CapturedAward") -> bool:
    """True when BOTH sides carry a STRUCTURED identity and they disagree.

    Structured = a contract guid or a science subject id. A real stock award line
    carries NEITHER (only its reason key), so for the funds / reputation lines this is
    always False and the match falls to seqKey + facet + amount. When the award DOES
    carry one (a future guid/subject-bearing capture), it must be among the entry's -
    fail-closed, and the multi-subject rule (item 10) is preserved: ANY declared
    subject id explains an award on that subject."""
    award_ident = award.contract_guid or award.subject_id
    if not award_ident:
        return False
    declared = _entry_identities(getattr(entry, "contract_guid", ""),
                                getattr(entry, "subject_ids", ()) or ())
    if declared == [""]:
        return False
    return award_ident not in declared


def unmatched_captured_awards(seam_entries, captured: Sequence[CapturedAward],
                              facet_tolerances: Optional[Dict[str, float]] = None
                              ) -> List[CapturedAward]:
    """Return captured awards NOT explained by a seam-declared entry (design edge 4).

    THE CORROBORATION KEY IS (seqKey, FACET, AMOUNT), NOT kind. `kind` was the join
    until 2026-07-29 and became structurally unsatisfiable the moment the capture
    started stamping the GENERIC `stock-funds-award` / `stock-reputation-award` kinds
    (oracle.KINDS): a seam entry carries a scenario semantic (`kerbal-hire`,
    `facility-upgrade`, ...) and a captured line carries the generic one, so the two
    can never be equal and EVERY captured award reported "unexpected" - including the
    scenario's own declared one. Reproduced against L1-hire-kerbal-career, whose own
    -62113 hire debit read as an unexpected award, which would have made
    `captureCrossCheck = "gate"` impossible to arm and the documented escalation path
    unwalkable. Kind cannot be repaired by mapping reasons onto semantics (nobody has
    measured such a mapping); what BOTH sides do carry comparably is the seqKey, the
    POOL and the AMOUNT.

    An award is EXPECTED iff some seam entry:
      - shares its type-tagged ``seq_key``, OR - when the entry declares a
        ``utWindow`` (the FLOWN-scenario key, see below) - the award carries a UT
        inside the entry's inclusive ``[lo, hi]`` window;
      - declares a NON-ZERO delta on the award's facet (an entry that does not touch
        that pool cannot explain an award on it);
      - agrees on the amount within the facet tolerance (reputation needs the window:
        the entry is NOMINAL, the stock line is post-curve APPLIED);
      - does not CONFLICT on a structured identity (guid / science subject) when both
        sides carry one - fail-closed, multi-subject preserved;
      - and, when the entry declares ``stockReason``, lists the award's stock reason
        key. That optional field TIGHTENS the match for an author who has read a green
        run's ``capturedRaw`` and wants the entry pinned to a named stock effect.

    THE ``utWindow`` KEY IS WHAT MAKES THE CROSS-CHECK ARMABLE ON A FLOWN SCENARIO
    (2026-07-31; found by `CL-2-pod-impact-ledger`'s first live capture). A captured
    award's ``seq_key`` is UT-valued whenever a UT-stamped [Parsek] line precedes it,
    and a flown spec cannot pin that UT: CL-2's impact award measured ut 119.7 (the
    archived B1 run of the same craft), 119.9 (flight 1) and 119.8 (flight 2), so the
    exact join can never fire and every captured award reported "unexpected" - making
    `captureCrossCheck = "gate"` unarmable exactly where it matters (a
    reputation-producing flight). A window is what a flown spec CAN honestly declare:
    the mission's phase bounds ("the impact lands between UT 100 and 140") are stable
    across runs even though the exact UT is not. A windowed entry matches ONLY awards
    carrying a real UT inside the inclusive bounds; a null-UT award never
    window-matches (nothing to judge), and an award outside the bounds stays
    unexpected. Declaring ``utWindow`` is OPT-IN PER ENTRY, and exactly ONE committed
    spec declares one - ``CL-2-pod-impact-ledger``, armed against the real game
    2026-07-31 (guarded by test_only_the_armed_allowlist_declares_a_ut_window), which
    is also the only committed spec that arms ``captureCrossCheck = "gate"``. Every
    other manifest is window-free and matches byte-identically to the pre-window
    behavior.

    ONE-TO-ONE PER (ENTRY, POOL): a match CONSUMES the pair ``(entry, facet)``, so one
    declared effect explains at most one award ON EACH POOL IT DECLARES. That is what
    stops two same-size awards at one seqKey from BOTH corroborating a single declared
    amount - the second stays unexpected, which is the correct signal. The measured
    instance is CL-1's two ``'Progression'`` +1 rep awards. (An earlier version of this
    docstring used `RecordsSpeed` 4800 / `RecordsAltitude` 4800; KSP logs no funds
    award, so that pair never reaches the capture - see STOCK_AWARD_PATTERNS.)

    The PER-POOL part is not a refinement, it is the multi-facet case: a
    contract-complete entry declares funds AND reputation, and consuming per ENTRY let
    whichever line matched first swallow the whole entry and leave its sibling
    permanently "unexpected" (reproduced: a funds 1000 + rep 5 entry against two log
    lines -> 1 unexpected). That reproduction used a synthetic funds line; against a
    REAL log the funds half never arrives, so today the rule is load-bearing only if a
    future producer starts logging a second pool. It is kept because the cost is nil
    and the alternative is a latent stranding bug. oracle's fill path already documents
    exactly this pairing and carries a facet filter for it; this is the same rule on
    the matching side. An entry that declares one pool is unchanged - it can still only
    ever explain one award.

    INDEPENDENCE IS PRESERVED (M-B2). This function only classifies; it never feeds
    ``compute_expected``, so a captured amount is still never summed into EXPECTED,
    and corroboration does not touch ``diff_expected_vs_parsed`` - the seam-declared
    vs produced-save leg reds exactly as before whether or not an award corroborated.
    Corroboration can only SUPPRESS the extra unexpected-award row, never weaken the
    save diff.

    ``seam_entries`` are oracle.ManifestEntry objects, read STRUCTURALLY, so this
    function needs no oracle import of its own.

    WHAT THIS RETURNS IS NOT AUTOMATICALLY A RED. The run.py caller decides whether an
    unmatched award is a HARD divergence or a REPORT-ONLY row from the scenario's
    ``[expectations.ledger] captureCrossCheck`` mode. Report-only remains the DEFAULT,
    because an unarmed career scenario also trips stock awards no seam manifest
    declares (those stay unexpected and are exactly what an operator must review
    before arming). ONE committed spec is ARMED as of 2026-07-31 -
    ``CL-2-pod-impact-ledger`` - the capture is reputation-only, and of the two specs
    that fly a reputation-producing crash it is the one that CAN carry a ledger block
    (CL-1 is forbidden one) - after the
    three-flight checklist in autotest-status.md known-gate 3 was walked against the
    real game; for it, a return value from this function is a PARSEK-FAIL(ledger)."""
    tolerances = facet_tolerances or DEFAULT_CAPTURE_MATCH_TOLERANCES
    available = list(seam_entries or ())
    # CANDIDATE ORDER: `stockReason`-PINNED entries first. The match is greedy (first
    # acceptable entry wins, no bipartite search), so with one pinned entry and one
    # unconstrained entry of the same amount at the same seqKey, LOG ORDER decided the
    # outcome: an award whose reason the pinned entry names could take the
    # unconstrained entry instead, stranding the pinned one and leaving the second
    # award unexpected. That penalizes exactly the author who did the extra work of
    # pinning reasons. Trying constrained entries first fixes it in both log orders,
    # because a pinned entry only accepts the award it names. Stable sort, so
    # declaration order is preserved inside each group.
    #
    # SECONDARY KEY, same greedy-strand reasoning one level down: NARROWER acceptance
    # first. An exact-seqKey entry accepts exactly one key (width 0); a `utWindow`
    # entry accepts a span (width hi-lo). A wider candidate tried first can swallow
    # an award a narrower entry names and strand the narrow one even when a perfect
    # assignment exists (adversarial review of PR #1397, probe S1: wide [0,200]
    # declared before narrow [100,140] against awards at 120 then 50 stranded the
    # narrow entry); trying the narrowest first cannot, because any award a narrower
    # entry accepts is judged against it before a wider one sees it. Exact entries
    # are width 0, so exact-before-window falls out of the same rule. Stable sort:
    # equal widths keep declaration order. This ordering IS live as of 2026-07-31:
    # `CL-2-pod-impact-ledger` declares three windowed entries, so the width key
    # orders them (impact width 300 after the two ascent widths of 100). It cannot
    # strand any of them - they are pinned to distinct `stockReason`s with amounts
    # ~11 apart against a 0.1 tolerance - but this is no longer a no-op branch, so
    # a change here must be re-checked against that spec rather than assumed inert.
    #
    # KNOWN GREEDY LIMIT, deliberate: the PINNED-FIRST primary key dominates, so a
    # stockReason-PINNED wide window is still tried before an UNPINNED exact entry
    # and can take the one award that entry names when both awards carry the pinned
    # reason (review probe S4). The alternative - a bipartite search - is not worth
    # its complexity for a corroboration classifier that only ever fails CLOSED
    # (a stranded entry yields a false "unexpected" row, never a false green).
    # AUTHORING RULE: keep pinned windows as narrow as the mission's phase bounds
    # allow; do not pair a broad pinned window with unpinned exact entries that
    # expect awards of the same reason.
    def _entry_acceptance_width(e) -> float:
        w = getattr(e, "ut_window", None)
        return (w[1] - w[0]) if w is not None else 0.0
    order = sorted(range(len(available)),
                   key=lambda i: (0 if getattr(available[i], "stock_reasons", ()) else 1,
                                  _entry_acceptance_width(available[i])))
    # Consumption is keyed (entry index, FACET) - see the per-pool rule above.
    consumed = set()
    out: List[CapturedAward] = []
    for c in captured:
        tol = float(tolerances.get(c.facet, 0.0))
        matched = False
        for i in order:
            if (i, c.facet) in consumed:
                continue
            e = available[i]
            window = getattr(e, "ut_window", None)
            if window is not None:
                # FLOWN-scenario key: inclusive UT window. A null-UT award has no
                # position to judge -> never window-matches (fail-closed).
                if c.ut is None or not (window[0] <= c.ut <= window[1]):
                    continue
            elif e.seq_key != c.seq_key:
                continue
            declared_amount = _entry_facet_amount(e, c.facet)
            if declared_amount == 0.0:
                continue
            if abs(declared_amount - c.amount) > tol:
                continue
            if _identity_conflicts(e, c):
                continue
            reasons = tuple(getattr(e, "stock_reasons", ()) or ())
            if reasons and c.reason not in reasons:
                continue
            consumed.add((i, c.facet))
            matched = True
            break
        if not matched:
            out.append(c)
    return out


def _entry_identities(contract_guid: str, subject_ids: Sequence[str]) -> List[str]:
    """The identity keys a manifest entry can explain: its contract guid (if any) plus
    each of its declared subject ids. Falls back to the single empty identity "" when
    the entry declares neither (a scalar-pool entry matches only an identity-less
    award). Fail-closed (item 10)."""
    ids: List[str] = []
    if contract_guid:
        ids.append(contract_guid)
    for s in subject_ids or ():
        if s and s not in ids:
            ids.append(s)
    return ids or [""]


# ---------------------------------------------------------------------------
# Ghost FX fingerprint capture + A/B set-diff (modded-compat lane). Pure.
# ---------------------------------------------------------------------------

# The producer is Source/Parsek/Ghost/GhostFxFingerprint.cs, which logs ONE canonical
# line per built ghost engine/RCS module in BOTH stock and Waterfall/ReStock
# installs. Its whole reason to exist is a MECHANICAL A/B: two runs of the same
# save (config pack off vs on) must produce the same fingerprint set per part,
# and any key that only one side carries -- or that both carry with different
# payloads -- is a visual divergence finding. This is the harness half of that:
# capture the set from a produced KSP.log, then set-diff two captures.
#
# On-disk line shape (ParsekLog.Write prefix + the producer's message):
#   [Parsek][VERBOSE][FxFingerprint] part='<partName>' kind=<engine|rcs> midx=<n>
#     systems=<n> nullSystems=<n> curves=em<N>/sp<M> fp=[<entry>|<entry>|...]
#
# Five properties of that shape drive the parse, each of them a trap:
#   1. `part=` is SINGLE-QUOTED and the value carries dots (KSP's runtime part
#      names are dot-form: `solidBooster.v2`), so the part is read out of the
#      quotes, never off a dot- or whitespace-split.
#   2. The `fp=[...]` payload contains SPACES and PARENTHESES (`pos=(0.00,1.20,
#      0.00)`) and its entries are '|'-JOINED, so neither a whitespace split nor
#      a '|' split can recover it. The producer sorts the entries Ordinal
#      (GhostFxFingerprint.BuildFingerprint), which is exactly what makes the
#      bracketed payload comparable BYTE-FOR-BYTE: order is already canonical, so
#      equality is string equality and the harness does no re-normalization.
#   3. ParsekLog's rate limiter appends " | suppressed=<N>" AFTER the closing
#      "]" on the next interval-passing emission for the same key (whether or
#      not the payload changed). The payload is therefore cut at the
#      LAST "]" of the line, never the first -- a first-bracket split would slice
#      the fp open on any line whose entries contain a bracket, and a naive
#      "strip everything after the first ' | '" would decapitate every multi-entry
#      fingerprint (the entries are '|'-joined).
#   4. `fp=[(none)]` is the legitimate no-systems payload, not a parse failure.
#      A part that legitimately built zero systems on BOTH sides must MATCH, and a
#      part that built systems on one side and `(none)` on the other is the single
#      most interesting finding this diff can report -- so `(none)` is carried as
#      an ordinary payload value rather than filtered out.
#   5. A collected KSP.log carries a timestamp/prefix before "[Parsek]", so the
#      match is ANCHORED ON THE SUBSTRING, never on line start.
#
# The rate limiter also means the SAME (part, kind, midx) key can be logged more
# than once in one run (5 s interval). A fingerprint is supposed to be STABLE for
# a built module, so repeats normally collapse to one value; when they DISAGREE
# that is itself a reportable fact about the run (an FX rebuild changed the
# geometry), so every distinct payload per key is retained and the diff reports
# the key as UNSTABLE on that side. Collapsing silently would let a divergence
# hide inside one run.
FX_FINGERPRINT_ANCHOR = "[Parsek][VERBOSE][FxFingerprint]"

# Fixed-order token grammar, matched against the anchored body already cut at its
# LAST "]". Every token is required; a line missing any of them is malformed.
_FX_FINGERPRINT_RE = re.compile(
    r"^\s*part='(?P<part>[^']*)'\s+"
    r"kind=(?P<kind>\S+)\s+"
    r"midx=(?P<midx>-?\d+)\s+"
    r"systems=(?P<systems>\S+)\s+"
    r"nullSystems=(?P<null_systems>\S+)\s+"
    r"curves=(?P<curves>\S+)\s+"
    r"fp=\[(?P<fp>.*)\]\s*$",
    re.DOTALL)


@dataclass(frozen=True)
class FxFingerprintParse:
    """One produced log's ghost-FX fingerprint capture (pure).

    ``entries`` maps ``(part, kind, midx)`` -> the SORTED tuple of DISTINCT
    canonical payloads seen for that key (normally length 1; length > 1 is the
    unstable case above). ``malformed`` counts ANCHORED lines the grammar
    rejected -- lines that carry the FxFingerprint tag but not the token set, so
    a producer-side format drift shows up as a number instead of silently
    shrinking the captured set. Lines without the anchor are not FX lines at all
    and are neither captured nor counted."""
    entries: Dict[Tuple[str, str, int], Tuple[str, ...]]
    malformed: int


def parse_fx_fingerprint_lines(lines: Iterable[str]) -> FxFingerprintParse:
    """Capture the ghost-FX fingerprint set from produced KSP.log lines (pure).

    ``lines`` is any iterable of log lines (a file handle, ``splitlines()``, a
    generator). Only lines containing ``FX_FINGERPRINT_ANCHOR`` are considered;
    for each, the body after the anchor is cut at its LAST "]" (dropping any
    rate-limiter " | suppressed=N" tail) and parsed against the fixed-order
    grammar. The captured value is the CANONICAL payload rebuilt from the parsed
    fields -- ``systems=... nullSystems=... curves=... fp=[...]`` -- so incidental
    whitespace differences between two runs can never read as a divergence, while
    the fp payload itself is carried through byte-for-byte (the producer already
    sorted it).

    ``midx`` is an int in the key so keys sort numerically rather than
    lexically (midx 10 after midx 2), which is what makes the report readable
    when a part carries more than nine engine modules."""
    entries: Dict[Tuple[str, str, int], List[str]] = {}
    malformed = 0
    for raw in lines or ():
        line = raw if isinstance(raw, str) else str(raw)
        anchor_at = line.find(FX_FINGERPRINT_ANCHOR)
        if anchor_at < 0:
            continue
        body = line[anchor_at + len(FX_FINGERPRINT_ANCHOR):]
        close_at = body.rfind("]")
        if close_at < 0:
            malformed += 1
            continue
        m = _FX_FINGERPRINT_RE.match(body[:close_at + 1])
        if m is None:
            malformed += 1
            continue
        try:
            midx = int(m.group("midx"))
        except (TypeError, ValueError):  # pragma: no cover - regex pins the digits
            malformed += 1
            continue
        key = (m.group("part"), m.group("kind"), midx)
        payload = ("systems=%s nullSystems=%s curves=%s fp=[%s]"
                   % (m.group("systems"), m.group("null_systems"),
                      m.group("curves"), m.group("fp")))
        seen = entries.setdefault(key, [])
        if payload not in seen:
            seen.append(payload)
    return FxFingerprintParse({k: tuple(sorted(v)) for k, v in entries.items()},
                              malformed)


@dataclass(frozen=True)
class FxFingerprintDiff:
    """The A/B set-diff of two ``parse_fx_fingerprint_lines`` captures (pure).

    ``keys_only_in_a`` / ``keys_only_in_b`` are the COVERAGE halves: a module one
    install builds and the other does not (the Waterfall config pack deleting a
    stock particle definition shows up here). ``changed`` is the geometry half:
    both sides built the module and the canonical payloads differ. ``unstable_a``
    / ``unstable_b`` flag keys whose OWN run disagreed with itself -- reported
    separately because such a key's ``changed`` verdict is not trustworthy
    evidence about the two installs. ``match_count`` is the number of shared keys
    whose value tuples are identical, i.e. the size of the proven-equivalent set,
    which is what makes a clean diff readable as coverage rather than as silence.
    Every list is sorted, so a report built from this is byte-stable."""
    keys_only_in_a: List[Tuple[str, str, int]]
    keys_only_in_b: List[Tuple[str, str, int]]
    changed: List[Tuple[Tuple[str, str, int], Tuple[str, ...], Tuple[str, ...]]]
    unstable_a: List[Tuple[str, str, int]]
    unstable_b: List[Tuple[str, str, int]]
    match_count: int


def diff_fx_fingerprints(a_entries: Dict[Tuple[str, str, int], Tuple[str, ...]],
                         b_entries: Dict[Tuple[str, str, int], Tuple[str, ...]]
                         ) -> FxFingerprintDiff:
    """Set-diff two fingerprint captures (pure; no I/O, no ordering assumptions).

    Takes the ``entries`` mappings (not the parse results) so a caller can diff
    a filtered or merged capture. A key present on both sides with EQUAL value
    tuples counts toward ``match_count``; unequal tuples land in ``changed``,
    INCLUDING the case where the inequality is only that one side saw two
    distinct payloads -- an unstable key still reports its disagreement rather
    than being excused from the diff, and the ``unstable_*`` lists say why.

    Each side's value tuple is SORTED before the compare (the parser already
    returns them sorted; this only defends a hand-built or merged capture), so
    two captures that saw the same payloads in a different order can never read
    as a divergence."""
    a_map = dict(a_entries or {})
    b_map = dict(b_entries or {})
    a_keys = set(a_map)
    b_keys = set(b_map)
    changed: List[Tuple[Tuple[str, str, int], Tuple[str, ...], Tuple[str, ...]]] = []
    matches = 0
    for key in sorted(a_keys & b_keys):
        av = tuple(sorted(a_map[key]))
        bv = tuple(sorted(b_map[key]))
        if av == bv:
            matches += 1
        else:
            changed.append((key, av, bv))
    return FxFingerprintDiff(
        keys_only_in_a=sorted(a_keys - b_keys),
        keys_only_in_b=sorted(b_keys - a_keys),
        changed=changed,
        unstable_a=sorted(k for k, v in a_map.items() if len(v) > 1),
        unstable_b=sorted(k for k, v in b_map.items() if len(v) > 1),
        match_count=matches,
    )


def _fx_key_text(key: Tuple[str, str, int]) -> str:
    """The key rendered in the producer's own field spelling, so a report line can
    be pasted straight back into a KSP.log grep."""
    part, kind, midx = key
    return "part='%s' kind=%s midx=%d" % (part, kind, midx)


def _fx_values_text(values: Sequence[str]) -> str:
    """Distinct payloads for one key on one side, joined with a separator that
    cannot occur inside a payload (the producer joins fp entries with a bare
    '|')."""
    return " ;; ".join(values)


def format_fx_fingerprint_diff(diff: FxFingerprintDiff,
                               a_label: str, b_label: str) -> List[str]:
    """Render an ``FxFingerprintDiff`` as report lines (pure, deterministic).

    One summary header plus ONE line per finding, in a fixed section order
    (only-in-a, only-in-b, changed, unstable-a, unstable-b) over already-sorted
    lists, so the same two captures always render byte-identically -- a report
    that reordered between runs could not be diffed itself. The leading token of
    every line is a stable grep key; the labels are payload, not structure, so a
    label containing spaces cannot break the token."""
    lines: List[str] = [
        "fx-fingerprint-diff a=%s b=%s match=%d changed=%d only-in-a=%d "
        "only-in-b=%d unstable-a=%d unstable-b=%d"
        % (a_label, b_label, diff.match_count, len(diff.changed),
           len(diff.keys_only_in_a), len(diff.keys_only_in_b),
           len(diff.unstable_a), len(diff.unstable_b))
    ]
    for key in diff.keys_only_in_a:
        lines.append("only-in-a side=%s %s" % (a_label, _fx_key_text(key)))
    for key in diff.keys_only_in_b:
        lines.append("only-in-b side=%s %s" % (b_label, _fx_key_text(key)))
    for key, a_values, b_values in diff.changed:
        lines.append("changed %s :: %s -> %s :: %s -> %s"
                     % (_fx_key_text(key), a_label, _fx_values_text(a_values),
                        b_label, _fx_values_text(b_values)))
    for key in diff.unstable_a:
        lines.append("unstable-a side=%s %s" % (a_label, _fx_key_text(key)))
    for key in diff.unstable_b:
        lines.append("unstable-b side=%s %s" % (b_label, _fx_key_text(key)))
    return lines


# ---------------------------------------------------------------------------
# Analyzer sub-classification (design verifier 3 / S1 / S2). Pure.
# ---------------------------------------------------------------------------


@dataclass(frozen=True)
class AnalyzerVerdict:
    status: str    # "PASS" | "PARSEK-FAIL" | "INVALID"
    subkind: str   # "" | "analyzer" | "analyzer-error" | "fixture-stale" | "fixture-authoring"
    top_rule: Optional[str]


def classify_analyzer(red: Optional[int], analysis_json: Optional[AnalysisJson]) -> AnalyzerVerdict:
    """Classify an analyzer result from the GATE token + the JSON split (S1/S2).

    The GATE is the terminal ``RED=`` token (the sole gate source). RED absent ->
    INVALID(analyzer-error) (never a green pass). RED=0 -> PASS. RED=1 splits via
    the JSON (never the txt header): a REAL non-BASELINE FAIL -> PARSEK-FAIL
    (analyzer), and it WINS over any BASELINE-* fixture-authoring FAIL (S2);
    BASELINE-*-only FAIL -> INVALID(fixture-authoring); stale-only
    (staleNonBaselined>0, failNonBaselined==0) -> INVALID(fixture-stale). A RED=1
    with no JSON detail falls back to PARSEK-FAIL (a red gate must never read green).
    """
    if red is None:
        return AnalyzerVerdict("INVALID", "analyzer-error", None)
    if red == 0:
        return AnalyzerVerdict("PASS", "", None)
    # red == 1 (or any nonzero): subclassify from the JSON.
    if analysis_json is None:
        return AnalyzerVerdict("PARSEK-FAIL", "analyzer", None)
    real_fails = analysis_json.non_baseline_fail_findings()
    if real_fails:
        return AnalyzerVerdict("PARSEK-FAIL", "analyzer", real_fails[0].rule_id)
    if analysis_json.fail_non_baselined > 0:
        # failNonBaselined counts a fail the findings list did not surface a
        # non-baseline entry for; a red fail must never read green -> analyzer defect.
        return AnalyzerVerdict("PARSEK-FAIL", "analyzer", None)
    baseline_fails = analysis_json.baseline_fail_findings()
    if baseline_fails:
        return AnalyzerVerdict("INVALID", "fixture-authoring", baseline_fails[0].rule_id)
    if analysis_json.stale_non_baselined > 0:
        return AnalyzerVerdict("INVALID", "fixture-stale", None)
    # RED=1 but the JSON shows no non-baselined fail/stale: a gate/JSON
    # disagreement; never read green -> treat as an analyzer defect.
    return AnalyzerVerdict("PARSEK-FAIL", "analyzer", None)


# ---------------------------------------------------------------------------
# The spec-declared analyzer MODE (`[expectations.analyzer] gating = false`). Pure.
#
# The analyzer row is GATING by default and stays byte-for-byte that way for every
# spec that declares nothing - which today is every committed spec but the two GUI
# census lanes. The block exists for ONE shape the chain could not express: a lane
# whose HOST carries pre-existing findings the lane neither causes nor observes.
#
# WHY A MODE RATHER THAN A QUARANTINE. `[expectedFail] subkind = "analyzer"` looks
# like the answer and is not, because `run.py`'s verifier chain SHORT-CIRCUITS on a
# non-PASS analyzer: every later row (logValidate, testResults, anomaly,
# expectations, saveParse, ...) is SKIPPED, so a quarantined lane's
# `[expectations.logContracts]` are never evaluated at all. A census that produced
# ZERO screenshots would then read EXPECTED-FAIL - green - while its spec header
# claimed the contracts "pin" the capture lines. The quarantine did not weaken the
# gate; it deleted every other gate on the lane.
#
# WHY NOT A BASELINE. The other apparent route is the analyzer's own per-save
# findings baseline (`<save>/analysis/baseline.cfg`, modes Forbid / Apply / Ignore).
# It is not reachable from here: `run.py` invokes `analyze-recordings.ps1` with
# `-FreshSaveGate` hard-coded, and the script REFUSES `-UseBaseline` together with
# it - the fresh-save gate's whole premise is that a produced save carries no
# baseline. Plumbing a baseline through would be a change to the gating
# architecture, which is an operator decision (see U1 in the todo doc), not a thing
# to take while authoring a lane.
#
# WHAT REPORT-ONLY MEANS, exactly: the analyzer still RUNS, its verdict is still
# computed and recorded (status REPORT, with the classified verdict status /
# subkind / topRule and the RED token beside it), and it neither short-circuits the
# chain nor reaches `classify_verdict`. Every OTHER verifier then evaluates
# normally, which is the whole point - the lane is gated on its own log contracts
# instead of on nothing.
#
# The armed set is an ALLOWLIST, mirroring M-C2's `ARMED_ALLOWLIST` discipline in
# the opposite direction: `test_hlib.ANALYZER_REPORT_ONLY_ALLOWLIST` names the specs
# permitted to switch the row off, and its cell reds when any other committed spec
# declares `gating = false`.
# ---------------------------------------------------------------------------

ANALYZER_BLOCK = "analyzer"
ANALYZER_GATING_KEY = "gating"

# The row's status when the spec turned gating off. Same spelling as the
# unityExceptions REPORT row, and for the same reason: a reader scanning statuses
# must be able to tell "measured, not judged" from PASS at a glance.
ANALYZER_STATUS_REPORT = "REPORT"


def analyzer_gating(expectations: Optional[Dict]) -> bool:
    """Whether the analyzer row GATES this scenario's verdict.

    True unless `[expectations.analyzer]` declares `gating = false`. Absent block,
    absent key and a non-bool value all read True: the fail-safe direction here is
    "the analyzer still gates", so a malformed block can only ever be stricter than
    the author meant (and `validate_analyzer_expectations` rejects it pre-launch
    anyway)."""
    block = (expectations or {}).get(ANALYZER_BLOCK)
    if not isinstance(block, dict):
        return True
    return block.get(ANALYZER_GATING_KEY) is not False


def validate_analyzer_expectations(block: object) -> List[str]:
    """Pre-launch shape check for `[expectations.analyzer]`.

    The block carries exactly one key. An unknown key or a non-bool `gating` is a
    hard error rather than a tolerated no-op: `gating = "false"` (a STRING) would
    read as gating-on under `is not False`, so a lane the author believed was
    report-only would short-circuit its whole verifier chain on the first flight -
    the exact failure this block exists to remove."""
    errors: List[str] = []
    if block is None:
        return errors
    if not isinstance(block, dict):
        errors.append("expectations.%s: must be a table, got %r"
                      % (ANALYZER_BLOCK, block))
        return errors
    for key in sorted(block):
        if key != ANALYZER_GATING_KEY:
            errors.append("expectations.%s.%s: unknown key (the only key is %r)"
                          % (ANALYZER_BLOCK, key, ANALYZER_GATING_KEY))
    if ANALYZER_GATING_KEY in block:
        value = block.get(ANALYZER_GATING_KEY)
        if not isinstance(value, bool):
            errors.append(
                "expectations.%s.%s: %r must be a TOML boolean (true / false), not a "
                "string - only the literal `false` turns the row report-only, so a "
                "quoted value would silently leave the analyzer gating"
                % (ANALYZER_BLOCK, ANALYZER_GATING_KEY, value))
    return errors


@dataclass(frozen=True)
class AnalyzerRow:
    """How one attempt's analyzer result is RECORDED and whether it acts.

    ``status`` is the row's own status - the classified verdict status when the row
    ACTS, ``REPORT`` when the spec's declaration demoted it. ``verdict`` is what
    reaches ``classify_verdict``: None on a demoted row, which is what keeps it out
    of the verdict. ``gating`` is whether THIS row acted, not what the spec
    declared - the two differ for the INVALID carve-out below, and ``run.py``'s
    "relabel the status to REPORT" branch keys off it. ``short_circuit`` is whether
    the rest of the verifier chain is skipped."""
    status: str
    gating: bool
    verdict: Optional[AnalyzerVerdict]
    short_circuit: bool


def analyzer_report_only_covers(verdict: Optional[AnalyzerVerdict]) -> bool:
    """Whether `gating = false` demotes THIS analyzer verdict.

    It covers a PASS and a PARSEK-FAIL FINDING - a statement about the recordings
    on the host, which is exactly what a report-only lane declares is not its
    subject. It does NOT cover an INVALID: every INVALID subkind is a statement
    about the ANALYZER RUN, not about the save it read.

      - ``analyzer-error``: no terminal ``RED=`` token, i.e. the analyzer produced
        no gate at all. Demoting it reports "nothing found" for a run in which
        nothing was read.
      - ``tooling``: the subprocess timed out TWICE (``_run_analyzer_retrying``
        already spent its retry). A wedged pwsh is a harness fault, and a lane
        whose analyzer never ran cannot claim its findings were reviewed.
      - ``fixture-authoring`` / ``fixture-stale``: ``BASELINE-FORBIDDEN`` in a
        produced save, or a baseline nothing matches. Both point at the fixture /
        re-harvest queue, and the census lanes are the ones staging a LOCAL fixture
        (``harness/tools/stage_local_fixture.py``), so this is the INVALID they are
        most likely to hit and the least safe to swallow.

    ``verdict`` None (the triage-only path) is covered: there is no reading to keep."""
    return verdict is None or verdict.status != "INVALID"


def evaluate_analyzer_row(verdict: Optional[AnalyzerVerdict],
                          gating: bool) -> AnalyzerRow:
    """Fold an analyzer verdict and the spec-declared mode into the recorded row.

    GATING (the default, and every committed spec but the two census lanes): the
    row IS the verdict and a non-PASS short-circuits the chain - byte-for-byte
    today's behaviour.

    REPORT-ONLY demotes FINDINGS ONLY. The declaration says "this host's recordings
    are not my subject"; it does not say "read the lane green when the analyzer
    could not read them at all". So an INVALID stays a verdict and still
    short-circuits, exactly as under gating - see ``analyzer_report_only_covers``.
    Without that carve-out a census lane greened on a wedged analyzer, on a missing
    ``RED=`` token, and on a ``BASELINE-FORBIDDEN`` its own staging tool could
    carry in - which is the very outcome the comments in
    ``harness/tools/stage_local_fixture.py`` cite as the reason they drop
    ``analysis/``.

    ``verdict`` None is the triage-only path (a driver-INVALID save the chain never
    reaches); it is recorded as-is and acts either way."""
    if not gating and analyzer_report_only_covers(verdict):
        return AnalyzerRow(ANALYZER_STATUS_REPORT, False, None, False)
    if verdict is None:
        return AnalyzerRow("SKIPPED", True, None, False)
    return AnalyzerRow(verdict.status, True, verdict, verdict.status != "PASS")


# ---------------------------------------------------------------------------
# Verdict classification (design Verdict classification / classify_verdict). Pure.
# ---------------------------------------------------------------------------

VERDICT_PASS = "PASS"
VERDICT_INVALID = "INVALID"
VERDICT_KILLED = "KILLED"
VERDICT_PARSEK_FAIL = "PARSEK-FAIL"
VERDICT_EXPECTED_FAIL = "EXPECTED-FAIL"
VERDICT_XPASS = "XPASS"

VERDICTS: Tuple[str, ...] = (
    VERDICT_PASS, VERDICT_PARSEK_FAIL, VERDICT_INVALID, VERDICT_KILLED,
    VERDICT_EXPECTED_FAIL, VERDICT_XPASS,
)

# Attended hold runs (run.py --hold, harness/lib/watchlane.py). A hold run asserts
# nothing, so its OBSERVED is deliberately NOT a member of VERDICTS: every reader
# that counts verdicts (coverage, flake, duration ledger, run index, lane health)
# drops a hold result through is_hold_result before it looks at the verdict.
RESULT_MODE_KEY = "mode"
RESULT_MODE_HOLD = "hold"
HOLD_VERDICT_OBSERVED = "OBSERVED"


def is_hold_result(result) -> bool:
    """True for a result record an attended ``--hold`` run wrote."""
    return isinstance(result, dict) and result.get(RESULT_MODE_KEY) == RESULT_MODE_HOLD

# The careerCompare row's PARSEK-FAIL subkind (careercmp.py).
CAREER_COMPARE_SUBKIND = "career-compare"

# The soak row's PARSEK-FAIL subkind (soakcheck.py).
SOAK_GROWTH_SUBKIND = "soak-growth"

# The PARSEK-FAIL subkinds classify_verdict can assign (the analyzer PARSEK-FAIL
# path carries subkind "analyzer"). An expectedFail.subkind, when present, must
# name one of these so the signature match is against a real failure class (S2).
PARSEK_FAIL_SUBKINDS: Tuple[str, ...] = (
    "batch-crashed", "analyzer", "log-contract", "results", "anomaly",
    "expectation", "ledger",
    # EVA-4 2026-07-25: a post-mission OUTCOME step failed on a MISSION-OK run
    # (see SEAM_VERB_POST_MISSION_ROLE). Named separately from "expectation" on
    # purpose - it is the CAUSE a sweep reader wants, where the expectation rows
    # are the downstream symptoms.
    "mission-outcome",
    # M-C2 (R9): a GATING-armed [expectations.rewind] / [expectations.recordings.
    # structure] / [expectations.recordings.points] mismatch
    # (saveparse.evaluate_save_structure). Named separately
    # from "expectation" for the same reason mission-outcome is: the structural
    # save assertion is its own failure class, and the flag is only reachable
    # for a scenario that armed gating = true. The verifier ships REPORT-ONLY;
    # exactly ONE committed spec arms it (S4.1-rewind-merge, promoted
    # 2026-07-31 after its report-only reading run), and the allowlist sweep
    # `test_no_committed_spec_arms_gating` keeps that set deliberate.
    "save-structure",
    # M-A7: a GATING-armed [expectations.renderComposition] mismatch, or any
    # FAIL-level RC-* rule finding under an armed block
    # (rendercompose.evaluate_render_composition). Its own failure class for the
    # same reason save-structure is - a composition red names WHAT THE MAP DREW,
    # which no expectation regex over the log can state. Ships REPORT-ONLY with
    # NO committed spec arming it; the RENDERCOMPOSE_ARMED_SPECS sweep in
    # test_hlib.py keeps that set deliberate.
    "render-composition",
    # A GATING-armed [expectations.ghostLifecycle] mismatch
    # (ghostlife.evaluate_ghost_lifecycle). Its own failure class for the same
    # reason the two above are: a ghost-lifecycle red names WHAT THE FLIGHT SCENE
    # SPAWNED (or failed to), which no expectation regex over the log states and
    # which the render-composition manifest - a MAP-pipeline record - cannot see.
    # Ships REPORT-ONLY with NO committed spec arming it; the GHOSTLIFE_ARMED_SPECS
    # sweep in test_hlib.py keeps that set deliberate.
    "ghost-lifecycle",
    # A GATING-armed [expectations.partParity] block with a failing part case
    # (partparity.evaluate_sweep). Its own class: a red names a part whose ghost looks
    # different from the real part, which no log line states. Ships REPORT-ONLY with
    # NO committed spec arming it; the PARTPARITY_ARMED_SPECS sweep in test_hlib.py
    # keeps that set deliberate.
    "part-parity",
    # A GATING-armed [expectations.careerCompare] problem (careercmp.evaluate_career_compare):
    # a reference / candidate save pair differs on a facet the spec does not list as
    # known, a declared save file is missing, or a facet compared fewer items than its
    # `minCompared` floor. Its own class: a red names career state (pools, techs,
    # milestones, roster, vessels) that a rewind + fast-forward did not reproduce. The
    # CAREERCMP_ARMED_SPECS roster in test_hlib.py keeps the armed set deliberate.
    CAREER_COMPARE_SUBKIND,
    # A GATING-armed [expectations.soak] problem (soakcheck.evaluate_soak): across the
    # post-warm-up cycle probes a store / object count changed, a memory or save-footprint
    # metric grew faster than its declared slope, or a probe or metric was missing. Its
    # own class: a red names a leak that repeating a cycle builds up, which no single
    # save or log line states. The SOAK_ARMED_SPECS roster in test_hlib.py keeps the armed
    # set deliberate.
    SOAK_GROWTH_SUBKIND,
    # DRIVER-VALIDITY-PASSES-WITH-UNMET-STEPS: the driver stage stayed valid but a
    # driven seam step missed its expect (a post-mission recording verb answered
    # ERROR). The last red before PASS, so a run never reads green over an unmet step.
    UNMET_STEP_SUBKIND,
)

# Subkinds a bugId-ONLY expectedFail key may NOT demote to EXPECTED-FAIL. An
# `[expectedFail] bugId = "..."` with no `subkind` matches ANY PARSEK-FAIL, which is
# the documented v1 adaptation - but EXPECTED-FAIL is GREEN (it sets lastGreen in
# compute_coverage and exits 0), so a scenario quarantined for one Parsek defect would
# silently absorb an unrelated subject death too. A quarantine must never be able to
# turn "the flight killed the kerbal it existed to save" green; demoting that requires
# spelling the subkind out.
NEVER_BUGID_ONLY_SUBKINDS: Tuple[str, ...] = ("mission-outcome",)

# The keys an `[expectedFail]` table may carry. Checked at validation because a
# misspelled narrowing key (`mismatch` for `mismatches`) would otherwise read as
# ABSENT, and absent is the WIDER match - the fail-open direction.
EXPECTED_FAIL_BUG_ID_KEY = "bugId"
EXPECTED_FAIL_SUBKIND_KEY = "subkind"
EXPECTED_FAIL_MISMATCHES_KEY = "mismatches"
# OPT-IN subset tolerance (2026-10-02, PWR-3): tokens a SECOND, intermittent, already
# filed defect may add to a run that carries the required signature. A run demotes
# when every `mismatches` token is present AND every observed token is in
# mismatches U optionalMismatches. Absent key = the plain set-equality rule, which
# stays the default for every other lane. `optionalBugId` names the filed defect the
# optional tokens belong to (required whenever optionalMismatches is declared).
EXPECTED_FAIL_OPTIONAL_MISMATCHES_KEY = "optionalMismatches"
EXPECTED_FAIL_OPTIONAL_BUG_ID_KEY = "optionalBugId"
EXPECTED_FAIL_KNOWN_KEYS: Tuple[str, ...] = (
    EXPECTED_FAIL_BUG_ID_KEY, EXPECTED_FAIL_SUBKIND_KEY, EXPECTED_FAIL_MISMATCHES_KEY,
    EXPECTED_FAIL_OPTIONAL_MISMATCHES_KEY, EXPECTED_FAIL_OPTIONAL_BUG_ID_KEY,
)

# The PARSEK-FAIL subkinds whose failing verifier reports a per-token mismatch list
# an `[expectedFail] mismatches = [...]` signature can be compared against. Only the
# expectations manifest today: its mismatch strings are deterministic literals built
# from the spec's own patterns (the EXPECTATION_*_PREFIX forms below), so a
# quarantine can name the exact tokens one defect produces. `save-structure` joined it
# on 2026-10-02 (PWR-3's physics-warp quarantine): its ARMED mismatch list
# (`detail.saveParse.armedMismatches`) is built from block-prefixed window labels
# ("recordings.sampling.jumps 1 != 0"); the strings embed the measured count, so a
# signature names one defect at one magnitude, and a changed magnitude reds as a
# changed defect - the equality rule below. The render-composition / ghost-lifecycle
# rows stay out until a lane needs them.
EXPECTED_FAIL_SIGNATURE_SUBKINDS: Tuple[str, ...] = ("expectation", "save-structure")

# The expectations-manifest mismatch shapes (evaluate_expectations builds every
# mismatch string from these; the expectedFail.mismatches validator accepts only the
# three a Parsek defect can produce - an invalid regex is a spec bug, not a defect).
EXPECTATION_COUNT_PREFIX = "recordings.count "
EXPECTATION_REQUIRED_MISS_PREFIX = "logContracts.required not matched: "
EXPECTATION_REQUIRED_INVALID_PREFIX = "logContracts.required invalid regex: "
EXPECTATION_FORBIDDEN_HIT_PREFIX = "logContracts.forbidden matched: "
EXPECTATION_FORBIDDEN_INVALID_PREFIX = "logContracts.forbidden invalid regex: "

# ---------------------------------------------------------------------------
# Boot-stall watchdog (todo HARNESS-BOOT-HANG-KILLED-BUDGET). Pure decisions; run.py
# owns the KSP.log reads and the kill.
#
# H69 2026-10-12: KSP wedged 1 s after "Log Initiated" (loading MechJebLib) and the
# harness only noticed when the LoadGame step wait ran out, 660 s later, as a
# non-retried KILLED(budget). A boot is now watched from launch until the FIRST of
# BOOT_READY_MARKER in this launch's KSP.log or any seam response line, and is
# stalled when the log has not grown for BOOT_STALL_NO_GROWTH_SECONDS or the marker
# has not appeared within BOOT_MAINMENU_DEADLINE_SECONDS of launch. Once the boot is
# ready the watchdog is latched off for the rest of the attempt.
#
# Thresholds, measured 2026-10-12 over the 115 archived automation runs with a
# MAINMENU line (automation/results-archive/*/KSP.log.gz): first log line to
# MAINMENU min 23.6 s, median 23.8 s, p90 24.5 s, max 42.1 s (the slow tail is the
# first boot after a provision; uncached ModuleManager boots measured 25 s); the
# largest gap between two log lines before MAINMENU was 5.6 s. KSP.log is
# line-flushed (the H69 log ends on a complete line at a non-block size), so file
# growth tracks line output. 90 s of silence is 16x the largest measured gap and
# 240 s to MAINMENU is 5.7x the slowest measured boot.
#
# The main-menu phase (todo VB-1-KSP-HANG-AT-MAIN-MENU). VB-1 2026-10-09: KSP wrote
# the MAINMENU line and then nothing at all, the seam never logged a `recv id=` for
# the first command, and the run sat out the whole LoadGame step wait as a
# non-retried KILLED(budget). Reaching MAINMENU therefore no longer switches the
# watchdog off: it keeps the no-growth rule (only that rule: the MAINMENU deadline
# is met) until the seam's first receipt line SEAM_RECEIPT_MARKER appears in this
# launch's KSP.log, or any seam response line. The seam reads its command file only
# outside LOADING (ParsekTestCommandAddon.Update), so its receipt of the first
# command follows MAINMENU within a few frames on every healthy boot; a log that
# stays silent for BOOT_STALL_NO_GROWTH_SECONDS after MAINMENU with no receipt is a
# wedged game, rule BOOT_STALL_RULE_NO_SEAM_RECEIPT, the same retryable boot-hang.
# The watchdog stops at the receipt, not at the response: after it, the seam owns
# the command (its own deferral budget and terminal verdicts), and a LoadGame may
# legitimately sit in a quiet deferral.
# ---------------------------------------------------------------------------

BOOT_HANG_SUBKIND = "boot-hang"
BOOT_READY_MARKER = "Scene Change : From LOADING to MAINMENU"
# The seam's per-command receipt (TestCommandDiagnostics.Receipt) as ParsekLog
# writes it: `[Parsek][INFO][TestCommands] recv id=<id> cmd=<verb> args=<n>`.
SEAM_RECEIPT_MARKER = "[TestCommands] recv id="
BOOT_STALL_NO_GROWTH_SECONDS = 90.0
BOOT_MAINMENU_DEADLINE_SECONDS = 240.0

BOOT_STALL_RULE_NO_GROWTH = "no-growth"
BOOT_STALL_RULE_NO_MAINMENU = "no-mainmenu"
BOOT_STALL_RULE_NO_SEAM_RECEIPT = "no-seam-receipt"

# The watchdog's phases: before MAINMENU (both rules), at the main menu before the
# seam's first receipt (no-growth only, named no-seam-receipt), and off.
BOOT_WATCH_PHASE_BOOT = "boot"
BOOT_WATCH_PHASE_MENU = "menu"
BOOT_WATCH_PHASE_OFF = "off"


@dataclass(frozen=True)
class BootWatchdogLimits:
    no_growth_seconds: float = BOOT_STALL_NO_GROWTH_SECONDS
    mainmenu_deadline_seconds: float = BOOT_MAINMENU_DEADLINE_SECONDS


@dataclass(frozen=True)
class BootStallDecision:
    stalled: bool
    rule: str = ""
    stall_seconds: float = 0.0


def boot_watch_phase(mainmenu_seen: bool, receipt_seen: bool,
                     response_seen: bool) -> str:
    """The watchdog phase from what this launch has shown so far. Any seam response
    switches it off. The seam's receipt switches it off only together with MAINMENU:
    the seam does not read commands during LOADING, so a receipt without the
    MAINMENU line is not expected, and the boot rules keep watching if it happens."""
    if response_seen or (mainmenu_seen and receipt_seen):
        return BOOT_WATCH_PHASE_OFF
    if mainmenu_seen:
        return BOOT_WATCH_PHASE_MENU
    return BOOT_WATCH_PHASE_BOOT


def decide_boot_stall(elapsed_since_launch: float, seconds_since_growth: float,
                      boot_ready: bool,
                      limits: Optional[BootWatchdogLimits] = None,
                      at_mainmenu: bool = False) -> BootStallDecision:
    """Whether a boot the seam has not yet acknowledged is stalled.

    ``seconds_since_growth`` counts from the last observed growth of THIS launch's
    KSP.log, or from launch when the log has not been touched yet. A ready boot
    (watchdog phase off) is never stalled, whatever the clocks say. Before MAINMENU
    the no-growth rule is checked first: it is the more specific diagnosis (the H69
    shape), and it names the silence. ``at_mainmenu`` (phase menu: MAINMENU seen, no
    seam receipt yet) applies the no-growth rule alone, under the rule name
    no-seam-receipt (the VB-1 shape); the MAINMENU deadline is already met."""
    if boot_ready:
        return BootStallDecision(False)
    lim = limits or BootWatchdogLimits()
    if at_mainmenu:
        if seconds_since_growth >= lim.no_growth_seconds:
            return BootStallDecision(True, BOOT_STALL_RULE_NO_SEAM_RECEIPT,
                                     float(seconds_since_growth))
        return BootStallDecision(False)
    if seconds_since_growth >= lim.no_growth_seconds:
        return BootStallDecision(True, BOOT_STALL_RULE_NO_GROWTH, float(seconds_since_growth))
    if elapsed_since_launch >= lim.mainmenu_deadline_seconds:
        return BootStallDecision(True, BOOT_STALL_RULE_NO_MAINMENU, float(elapsed_since_launch))
    return BootStallDecision(False)


def boot_log_scan_start(pre_identity: Optional[Tuple[int, int]],
                        cur_identity: Optional[Tuple[int, int]]) -> Optional[int]:
    """The byte offset to start scanning KSP.log from for this launch, or None while
    the file still belongs to the previous run.

    Identities are ``(size, mtime_ns)``; ``pre_identity`` is taken just before the
    launch. KSP truncates KSP.log at boot, so a file identical to the pre-launch one
    is the stale log and is not read (a stale MAINMENU line must never mark this boot
    ready). A changed file shorter than before was truncated: scan from 0. A changed
    file at least as long was appended to (or regrew past a tiny old log between two
    polls): scan from the old size, which skips only bytes far ahead of the marker."""
    if cur_identity is None:
        return None
    if pre_identity is None:
        return 0
    if cur_identity == pre_identity:
        return None
    pre_size = pre_identity[0]
    return 0 if cur_identity[0] < pre_size else pre_size


def scan_log_marker(marker: str, carry: bytes, chunk: bytes) -> Tuple[bool, bytes]:
    """Scan a new KSP.log chunk for ``marker``. ``carry`` is the tail of the previous
    chunk (per marker), so a marker split across two reads is still found. Returns
    ``(found, next_carry)``."""
    needle = marker.encode("ascii")
    buf = carry + chunk
    if needle in buf:
        return True, b""
    keep = len(needle) - 1
    return False, buf[-keep:]


def scan_boot_ready(carry: bytes, chunk: bytes) -> Tuple[bool, bytes]:
    """Scan a new KSP.log chunk for ``BOOT_READY_MARKER`` (see scan_log_marker)."""
    return scan_log_marker(BOOT_READY_MARKER, carry, chunk)


def scan_seam_receipt(carry: bytes, chunk: bytes) -> Tuple[bool, bytes]:
    """Scan a new KSP.log chunk for ``SEAM_RECEIPT_MARKER`` (see scan_log_marker)."""
    return scan_log_marker(SEAM_RECEIPT_MARKER, carry, chunk)


def last_complete_log_line(tail: bytes) -> str:
    """The last non-empty line of a KSP.log tail, decoded leniently and stripped, or
    "" when there is none. Used only for the boot-hang log line and result record."""
    text = tail.decode("utf-8", errors="replace")
    for line in reversed(text.splitlines()):
        line = line.strip()
        if line:
            return line
    return ""


def format_boot_hang_line(decision: BootStallDecision, elapsed_since_launch: float,
                          log_bytes: int, last_line: str) -> str:
    """The one Warn line written when the boot watchdog fires."""
    return ("boot-hang: rule=%s stall=%.0fs elapsed=%.0fs kspLogBytes=%d lastLine=%r; "
            "killing process tree -> INVALID %s (retry per policy)"
            % (decision.rule, decision.stall_seconds, elapsed_since_launch, log_bytes,
               last_line or "<none>", BOOT_HANG_SUBKIND))


# INVALID subkinds that are retry-once-then-INVALID for the driver/tooling
# stages (design). Everything else (admission, instance-locked/busy, fixture-*,
# spec-invalid, boot-crash-repeated) is a terminal INVALID. boot-hang is the
# boot-stall watchdog's kill, an environment fault retried like boot-crash.
RETRYABLE_INVALID_SUBKINDS: Tuple[str, ...] = (
    "boot-crash", BOOT_HANG_SUBKIND, "load-failed", "driver-verdict-mismatch", "driver-stage",
    "seam-timeout", "tooling", "analyzer-error",
    # M-B1 mission subkinds (design "hlib additions"): the FOUR retryable mission
    # verdicts join the driver/tooling retry set. tooling-venv is TERMINAL and is
    # deliberately NOT here (a missing / drifted venv is a provisioning fault a
    # retry cannot fix, caught at pre-launch ADMIT before any KSP boot).
    "mission", "tooling-krpc", "tooling-mission", "autopilot-flake",
    # M-C1 seam-verb refusal subkinds (design-autotest-seam-verbs-c1.md, M-A5
    # integration): every M-C1 verb refusal is a DRIVER problem (a gate decline,
    # insufficient funds/science, a backward jump, a missing dialog), classified
    # INVALID retry-once, NEVER PARSEK-FAIL. These refine the reporting; even before
    # a driver step emits them, a verdict-mismatch already retries via
    # driver-verdict-mismatch.
    "driver-gate", "driver-rewind", "driver-dialog", "driver-arg", "driver-career",
)

# M-C1 verb-refusal `msg=` prefix -> finer driver-* subkind (M-A5 integration item 6).
# The C# executors emit a typed refusal reason as the response line's msg (see
# TestCommands/ParsekTestCommandAddon*.cs + TestCommandKscAction.cs / GateRefusalMsg);
# without this map every M-C1 refusal collapses to the coarse driver-verdict-mismatch,
# leaving the five driver-* subkinds dead vocabulary. Keyed on the leading msg token
# (the wire msg is percent-encoded, so `refly-gate <reason>` arrives as
# `refly-gate%20<reason>` and matches on the `refly-gate` head). Verbs / reasons not in
# the table fall back to driver-verdict-mismatch (all retry-once INVALID either way).
_SEAM_REFUSAL_SUBKINDS: Dict[str, str] = {
    # InvokeRewind: a precondition gate declined (refly-gate) vs a bad RP/slot arg.
    "refly-gate": "driver-gate",
    "unknown-rp": "driver-arg",
    "unknown-slot": "driver-arg",
    # AnswerMergeDialog: the merge dialog the verb needed was not live / lacked the choice.
    "unknown-choice": "driver-dialog",
    "no-live-dialog": "driver-dialog",
    "choice-unavailable": "driver-dialog",
    # TimeJump: a refused / backward jump is rewind-class; a missing target is a bad arg.
    "backward-jump": "driver-rewind",
    "jump-refused": "driver-rewind",
    "missing-jump-target": "driver-arg",
    # WarpToUT: a malformed / past target and a bad cap are arg-class; an undriveable
    # warp (no TimeWarp controller, a stock TIMEWARP input lock) is a gate the verb
    # asked for and did not get. `target-out-of-range` is shared with TimeJump, which
    # emits the same token for the same finiteness guard.
    "missing-warp-target": "driver-arg",
    "target-out-of-range": "driver-arg",
    "backward-warp": "driver-arg",
    "max-rate-invalid": "driver-arg",
    "warp-unavailable": "driver-gate",
    "warp-locked": "driver-gate",
    # WarpToUT ladder=phys: an unknown ladder token is arg-class (fail-closed, like
    # maxRate); a game whose difficulty forbids physics warp is a gate.
    "warp-ladder-invalid": "driver-arg",
    "physics-warp-disallowed": "driver-gate",
    # WarpToUT detach=: anything but the string `true` is arg-class (fail-closed).
    "warp-detach-invalid": "driver-arg",
    # WarpToUT is scene-agnostic since TC-1 (FLIGHT, Space Center, Tracking Station), but
    # physics warp is a FLIGHT mode: `ladder=phys` outside FLIGHT is the spec asking for a
    # ladder that scene does not have, arg-class like an unknown ladder token.
    "physics-warp-not-in-flight": "driver-arg",
    # StockScreen: a spec-shaped fault (spelling, a missing arg, an act the screen does
    # not have, a row or part the fixture does not carry) is arg-class; a screen that is
    # not open / already open, a wrong scene or a non-career save is a gate the verb
    # asked for and did not get, and so is a stock entry point that threw or never
    # settled.
    "stockscreen-screen-arg-missing": "driver-arg",
    "stockscreen-screen-arg-invalid": "driver-arg",
    "stockscreen-act-arg-missing": "driver-arg",
    "stockscreen-act-arg-invalid": "driver-arg",
    "stockscreen-act-unsupported": "driver-arg",
    "stockscreen-item-arg-missing": "driver-arg",
    "stockscreen-pane-arg-invalid": "driver-arg",
    "stockscreen-pane-not-for-screen": "driver-arg",
    "stockscreen-part-not-for-screen": "driver-arg",
    "stockscreen-item-not-found": "driver-arg",
    "stockscreen-wrong-scene": "driver-gate",
    "stockscreen-not-open": "driver-gate",
    "stockscreen-already-open": "driver-gate",
    "stockscreen-entry-not-found": "driver-gate",
    "stockscreen-no-tooltip": "driver-gate",
    "stockscreen-career-only": "driver-gate",
    "stockscreen-open-failed": "driver-gate",
    "stockscreen-not-settled": "driver-gate",
    # SafeWriteCrash: a missing / misspelt arg, an unknown recording id or a fixture
    # recording with no .prec is arg-class; an already-armed hook, a seam-refused arm or a
    # probe with no armed baseline is a gate the lane asked for and did not get.
    "safewritecrash-phase-arg-missing": "driver-arg",
    "safewritecrash-phase-arg-invalid": "driver-arg",
    "safewritecrash-recording-arg-missing": "driver-arg",
    "safewritecrash-recording-not-found": "driver-arg",
    "safewritecrash-no-sidecar": "driver-arg",
    "safewritecrash-already-armed": "driver-gate",
    "safewritecrash-arm-refused": "driver-gate",
    "safewritecrash-no-baseline": "driver-gate",
    # KscAction: dispatch not-ready + career-state declines are career-class; unknown /
    # missing targets are arg-class.
    "career-not-ready": "driver-career",
    "unknown-action": "driver-arg",
    "unknown-tech-node": "driver-arg",
    "unknown-facility": "driver-arg",
    "unknown-kerbal": "driver-arg",
    "unknown-target": "driver-arg",
    "missing-arg": "driver-arg",
    "insufficient-science": "driver-career",
    "insufficient-funds": "driver-career",
    "facility-at-max": "driver-career",
    "node-already-unlocked": "driver-career",
    "kerbal-not-applicant": "driver-career",
    # hire-kerbal kerbal=applicant-first with an empty applicant pool: a live career state.
    "no-applicant": "driver-career",
    "kerbal-parsek-managed": "driver-career",
    "kerbal-not-dismissable": "driver-career",
    "blocked-committed": "driver-career",
    # KscAction demolish-building / repair-facility (KSC-building ledger lane).
    "unknown-building": "driver-arg",
    "building-already-down": "driver-career",
    "facility-intact": "driver-career",
    # Stock's own call left no effect (Demolish() kept the building intact / RepairFacility
    # repaired nothing, e.g. its CanAfford gate declined).
    "demolish-not-applied": "driver-gate",
    "repair-not-applied": "driver-gate",
    # upgrade-facility whose level did not move while Parsek's guard allowed it.
    "upgrade-not-applied": "driver-gate",
    # KscAction activate-strategy / deactivate-strategy (the Administration building's
    # activate and cancel). A name the strategy system does not know and an unparseable
    # commitment are the SPEC's fault; an already-active / not-active strategy, a full slot
    # table and stock's own CanBeActivated / CanBeDeactivated decline (the msg carries
    # stock's localized reason after the token) are career state; a stock call that left
    # no effect is a gate, like demolish-not-applied.
    "unknown-strategy": "driver-arg",
    "factor-arg-invalid": "driver-arg",
    "strategy-already-active": "driver-career",
    "strategy-not-active": "driver-career",
    "no-strategy-slot": "driver-career",
    "strategy-cannot-activate": "driver-career",
    "strategy-cannot-deactivate": "driver-career",
    "activate-not-applied": "driver-gate",
    "deactivate-not-applied": "driver-gate",
    # KscAction accept-contract (Mission Control's Accept, Contract.Accept()). A guid the
    # contract system does not hold is the SPEC's fault; a contract that is no longer
    # Offered is career state. A committed-timeline refusal is `blocked-committed`, above.
    "unknown-contract": "driver-arg",
    "contract-not-offered": "driver-career",
    # The stock-UI click-block sub-actions (KB-4): decline-contract / cancel-contract /
    # sack-kerbal / press-strategy / purchase-part / purchase-all / assign-crew. A part
    # name the loader does not know is the SPEC's fault; a stock screen the sub-action
    # presses a control on that is not open (or a button the build does not have), or a
    # press that changed nothing without a refusal the seam can read, is a gate; the
    # target already in the state the click would put it in is career state. A
    # committed-timeline refusal is `blocked-committed`, above.
    "unknown-part": "driver-arg",
    "strategy-not-selected": "driver-arg",
    "contract-not-active": "driver-career",
    "part-tech-not-researched": "driver-career",
    "part-already-purchased": "driver-career",
    "node-not-researched": "driver-career",
    "nothing-to-purchase": "driver-career",
    "kerbal-already-assigned": "driver-career",
    "no-empty-seat": "driver-career",
    "administration-not-open": "driver-gate",
    "rnd-not-open": "driver-gate",
    "crew-dialog-not-open": "driver-gate",
    "button-not-found": "driver-gate",
    "button-no-effect": "driver-gate",
    # KscAction define-upgrade / purchase-upgrade (todo PART-UPGRADE-PURCHASE-UNRESERVED; stock
    # defines no PARTUPGRADE, so a lane defines a synthetic one first). A bad cost or an upgrade
    # name nothing defined is the SPEC's fault; a second definition, an unresearched tech and an
    # upgrade already unlocked are career state; a handler or definition that did not take is a
    # gate. A committed-timeline or reserve refusal is `blocked-committed`, above.
    "cost-arg-invalid": "driver-arg",
    "unknown-upgrade": "driver-arg",
    "upgrade-already-defined": "driver-career",
    "upgrade-tech-not-researched": "driver-career",
    "upgrade-already-unlocked": "driver-career",
    "upgrade-handler-missing": "driver-gate",
    "define-not-applied": "driver-gate",
    # KscAction gift-tech (stock's free tech unlock, UnlockProtoTechNode): the node did not
    # read Available after the call.
    "gift-not-applied": "driver-gate",
    # R12 (design "> Update (R12)"). Both verbs ship a TYPED refusal taxonomy; without
    # these rows every one of them collapses to the coarse driver-verdict-mismatch and the
    # taxonomy is decorative on the harness side. Same retryability either way - these
    # refine WHICH driver-* subkind the report names.
    #
    # LoadGame scene= : a bad spelling is an ARG fault, caught before the save is read.
    "scene-arg-invalid": "driver-arg",
    # LoadGame allowLiveRecorder= (RF-3/A1): same shape, same class. The refusal a
    # spec is far more likely to meet on this arg is `recording-active` (the opt-in
    # parsed but no re-fly marker was live), which already has its own row - and that
    # separation is the point: a TYPO and a wrong STATE must not report as one thing.
    "allow-live-recorder-arg-invalid": "driver-arg",
    # LoadGame playerLoad= (load restores the save, 4.1): a spelling fault, refused at
    # dispatch before the recorder / load-in-flight terms.
    "player-load-arg-invalid": "driver-arg",
    # LoadGame backupFault= (pre-Parsek backup hold): a spelling fault, refused at dispatch
    # before the recorder / load-in-flight terms.
    "backup-fault-arg-invalid": "driver-arg",
    # LoadGame focusPid= (vessel names): a malformed pid and a scene= beside it are the
    # SPEC's fault, and so are a pid the save does not carry and one it carries twice.
    "focus-pid-arg-invalid": "driver-arg",
    "focus-pid-scene-conflict": "driver-arg",
    "focus-pid-not-found": "driver-arg",
    "focus-pid-ambiguous": "driver-arg",
    # RecordingState awaitRecorderLive= (S4.4): the same arg-class refusal. Its other
    # outcome, a wait that never ends, is a DEFER (`refly-recorder-not-live`) and so
    # reaches the harness as TIMEOUT, which needs no row here.
    "await-recorder-live-arg-invalid": "driver-arg",
    # ExitToSpaceCenter: the wedge guard declined because a merge modal would spawn. A
    # GATE decline, not a bad arg - the spec must set autoMerge (v1 supported shape).
    "dialog-required": "driver-gate",
    "exittospacecenter-quitwithoutsaving-arg-invalid": "driver-arg",
    "answermergedialog-exit-arg-invalid": "driver-arg",
    # The D18 player-action pair (RealSpawn / Recover). The missing / malformed arg and the
    # unknown recording are the SPEC's fault (arg-class); every other refusal is a live
    # state the click would not act in - no row, a greyed or departure button, a vessel
    # that is not the active one, a locked Recover button - so a gate. Recover's wedge
    # guard reuses `dialog-required` above. Mirrored from the C# `Reasons` arrays
    # (RealSpawnRecoverSourceSyncTests).
    "realspawn-rec-arg-missing": "driver-arg",
    "realspawn-host-unavailable": "driver-gate",
    "realspawn-unknown-recording": "driver-arg",
    "realspawn-already-spawned": "driver-gate",
    "realspawn-not-a-candidate": "driver-gate",
    "realspawn-button-disabled": "driver-gate",
    "realspawn-row-warps-to-departure": "driver-gate",
    "recover-pid-arg-missing": "driver-arg",
    "recover-pid-arg-invalid": "driver-arg",
    "recover-mergedialog-arg-invalid": "driver-arg",
    "recover-no-active-vessel": "driver-gate",
    "recover-not-active-vessel": "driver-gate",
    "recover-button-unavailable": "driver-gate",
    "recover-button-locked": "driver-gate",
    "recover-not-clear-to-save": "driver-gate",
    "recover-cannot-leave-to-space-center": "driver-gate",
    # TrackingStationRecover: the malformed arg and a pid that names no real vessel (or a
    # ghost) are the SPEC's fault; the wrong scene (the goeditor-wrong-scene call), an
    # unrecoverable vessel, a closed or
    # missing building and a Recover button stock locked are live states the click would
    # not act in. Mirrored from the C# `Reasons` array (TrackingStationRecoverSourceSyncTests).
    "tsrecover-pid-arg-missing": "driver-arg",
    "tsrecover-pid-arg-invalid": "driver-arg",
    "tsrecover-wrong-scene": "driver-gate",
    "tsrecover-vessel-not-found": "driver-arg",
    "tsrecover-target-is-ghost": "driver-arg",
    "tsrecover-not-recoverable": "driver-gate",
    "tsrecover-building-not-found": "driver-gate",
    "tsrecover-facility-closed": "driver-gate",
    "tsrecover-button-locked": "driver-gate",
    # KscMarkerRecover: the TrackingStationRecover split. The malformed arg and a pid that
    # names no real vessel (or a ghost) are the SPEC's fault; the wrong scene, a vessel
    # stock gives no marker, a marker that never appeared and a locked or non-interactable
    # Recover are live states the press would not act in. Mirrored from the C# `Reasons`
    # array (KscMarkerRecoverSourceSyncTests).
    "kscrecover-pid-arg-missing": "driver-arg",
    "kscrecover-pid-arg-invalid": "driver-arg",
    "kscrecover-wrong-scene": "driver-gate",
    "kscrecover-vessel-not-found": "driver-arg",
    "kscrecover-target-is-ghost": "driver-arg",
    "kscrecover-not-recoverable": "driver-gate",
    "kscrecover-marker-not-found": "driver-gate",
    "kscrecover-button-locked": "driver-gate",
    # The Tracking Station route: every refusal is a live state the click would not act in
    # (the wrong scene, a merge dialog up, a closed or missing building, a lock stock's own
    # control respects); the verbs take no args, so none is the spec's spelling. Mirrored
    # from the C# `Reasons` array (TrackingStationRouteSourceSyncTests).
    "gototrackingstation-wrong-scene": "driver-gate",
    "gototrackingstation-merge-dialog-pending": "driver-gate",
    "gototrackingstation-building-not-found": "driver-gate",
    "gototrackingstation-facility-closed": "driver-gate",
    "gototrackingstation-facilities-locked": "driver-gate",
    "leavetrackingstation-wrong-scene": "driver-gate",
    "leavetrackingstation-merge-dialog-pending": "driver-gate",
    "leavetrackingstation-not-allowed": "driver-gate",
    "leavetrackingstation-leave-locked": "driver-gate",
    # ReFlyRevert: a malformed arg is the SPEC's fault; the wrong scene, no live Re-Fly
    # session, a pause menu that never opened, a greyed Revert Flight and an option stock
    # does not offer (Revert to VAB / SPH on a resumed flight) are live states the press
    # would not act in; a Re-Fly revert dialog that never showed or lacks the chosen button
    # is the dialog class AnswerMergeDialog's `no-live-dialog` / `choice-unavailable` sit
    # in. Mirrored from the C# `Reasons` array (ReFlyRevertSourceSyncTests).
    "reflyrevert-choice-arg-missing": "driver-arg",
    "reflyrevert-choice-arg-invalid": "driver-arg",
    "reflyrevert-target-arg-missing": "driver-arg",
    "reflyrevert-target-arg-invalid": "driver-arg",
    "reflyrevert-wrong-scene": "driver-gate",
    "reflyrevert-no-session": "driver-gate",
    "reflyrevert-pause-menu-unavailable": "driver-gate",
    "reflyrevert-revert-unavailable": "driver-gate",
    "reflyrevert-option-unavailable": "driver-gate",
    "reflyrevert-dialog-not-shown": "driver-dialog",
    "reflyrevert-choice-unavailable": "driver-dialog",
    # RenameVessel: a missing / blank name, a malformed pid, a pid naming no live vessel and
    # a ghost map vessel are the SPEC's fault; no active vessel and a KSP build without the
    # stock accept method are live states the rename would not act in. Mirrored from the C#
    # `Reasons` array (RenameVesselSourceSyncTests).
    "renamevessel-name-arg-missing": "driver-arg",
    "renamevessel-name-arg-invalid": "driver-arg",
    "renamevessel-pid-arg-invalid": "driver-arg",
    "renamevessel-no-active-vessel": "driver-gate",
    "renamevessel-vessel-not-found": "driver-arg",
    "renamevessel-target-is-ghost": "driver-arg",
    "renamevessel-accept-unavailable": "driver-gate",
    # The part-naming pair: an unpaired or out-of-range priority, a part name the vessel does
    # not carry (or carries twice) are the SPEC's fault; an unloaded vessel (no part menu) and
    # a part whose menu shows no naming button are live states the accept would not act in.
    "renamevessel-priority-arg-missing": "driver-arg",
    "renamevessel-priority-arg-invalid": "driver-arg",
    "renamevessel-priority-without-part": "driver-arg",
    "renamevessel-vessel-unloaded": "driver-gate",
    "renamevessel-part-not-found": "driver-arg",
    "renamevessel-part-ambiguous": "driver-arg",
    "renamevessel-part-naming-unavailable": "driver-gate",
    # PartAction: a missing / unknown button, a missing part, a converter filter on a
    # non-converter button, an all= that is not `true` or sits on a one-part button, a
    # malformed pid, a pid naming no live vessel, a ghost, a named part
    # the vessel lacks, a converter name the part lacks and an ambiguous selector are the
    # SPEC's fault; no active vessel, an unloaded vessel, a button stock does not show, an
    # experiment holding no data yet and a build whose experiment lacks the private lab method
    # are live / build states the click would not act in. Mirrored from the C# `Reasons` array
    # (PartActionSourceSyncTests).
    "partaction-button-arg-missing": "driver-arg",
    "partaction-button-arg-invalid": "driver-arg",
    "partaction-part-arg-missing": "driver-arg",
    "partaction-converter-arg-unexpected": "driver-arg",
    "partaction-all-arg-invalid": "driver-arg",
    "partaction-all-arg-unexpected": "driver-arg",
    "partaction-pid-arg-invalid": "driver-arg",
    # partPid= malformed, resource= missing on a transfer or given on another button.
    "partaction-part-pid-arg-invalid": "driver-arg",
    "partaction-resource-arg-missing": "driver-arg",
    "partaction-resource-arg-unexpected": "driver-arg",
    # The inspect-only snapshot args: malformed, on another button, or incomplete.
    "partaction-expect-snapshot-arg-invalid": "driver-arg",
    "partaction-snapshot-arg-unexpected": "driver-arg",
    "partaction-expect-snapshot-needs-rec": "driver-arg",
    "partaction-rec-arg-invalid": "driver-arg",
    "partaction-tolerance-arg-invalid": "driver-arg",
    "partaction-no-active-vessel": "driver-gate",
    "partaction-vessel-not-found": "driver-arg",
    "partaction-target-is-ghost": "driver-arg",
    "partaction-vessel-unloaded": "driver-gate",
    # expectSnapshot rec= naming no committed recording: the spec's fault.
    "partaction-unknown-recording": "driver-arg",
    "partaction-part-not-found": "driver-arg",
    "partaction-converter-not-found": "driver-arg",
    "partaction-part-ambiguous": "driver-arg",
    "partaction-event-unavailable": "driver-gate",
    "partaction-experiment-no-data": "driver-gate",
    # labprocess on a vessel that is not the active one: the spec's fault (stock values the
    # page against the active vessel's lab). No results page after the review, a zero labValue
    # and no lab able to take the datum are live states the send would not act in.
    "partaction-lab-not-active-vessel": "driver-arg",
    "partaction-lab-page-missing": "driver-gate",
    "partaction-lab-value-zero": "driver-gate",
    "partaction-lab-unavailable": "driver-gate",
    # A radiator button on a part carrying no ModuleActiveRadiator: a spec typo, like a
    # converter name the part lacks.
    "partaction-radiator-not-found": "driver-arg",
    # The engine button on a part carrying no ModuleEngines: the same spec typo.
    "partaction-engine-not-found": "driver-arg",
    # The chute button on a part carrying no ModuleParachute: the same spec typo.
    "partaction-parachute-not-found": "driver-arg",
    # A transfer into a named part that cannot hold the resource: the same spec typo. A plan
    # that moves nothing (destination full, no other part holding it) is a live state.
    "partaction-resource-not-found": "driver-arg",
    "partaction-transfer-nothing-moved": "driver-gate",
    # The servo buttons on a part carrying no hinge / rotation servo: the same spec typo.
    "partaction-servo-not-found": "driver-arg",
    # The rotor buttons on a part carrying no Breaking Ground rotor: the same spec typo.
    "partaction-rotor-not-found": "driver-arg",
    # breakpanel / breakwheel on a named part carrying no ModuleDeployablePart /
    # ModuleWheelDamage: a spec fault, like the other typed-module refusals.
    "partaction-deployable-not-found": "driver-arg",
    "partaction-wheel-not-found": "driver-arg",
    # collectall on a part carrying no ModuleScienceContainer, or on a vessel that is not the
    # active one, and takedata while no EVA kerbal is active: the spec's fault. A
    # non-rerunnable experiment while stock would ask the player to confirm is a live setting.
    "partaction-container-not-found": "driver-arg",
    "partaction-collect-not-active-vessel": "driver-arg",
    "partaction-takedata-not-eva": "driver-arg",
    "partaction-takedata-needs-confirm": "driver-gate",
    # RevertToLaunch: a live Re-Fly marker and stock not offering the option are live states
    # (RevertToLaunchSourceSyncTests).
    "reverttolaunch-target-arg-invalid": "driver-arg",
    "reverttolaunch-refly-session": "driver-gate",
    "reverttolaunch-unavailable": "driver-gate",
    "reverttolaunch-prelaunch-unavailable": "driver-gate",
    # DriveVessel: a missing / out-of-range arg is the SPEC's fault; no active vessel, a packed
    # vessel, a vessel off the surface and one with no wheel motor are live states the drive
    # would not act in (DriveVesselSourceSyncTests).
    "drivevessel-throttle-arg-missing": "driver-arg",
    "drivevessel-throttle-arg-invalid": "driver-arg",
    "drivevessel-settle-arg-conflict": "driver-arg",
    "drivevessel-settle-arg-invalid": "driver-arg",
    "drivevessel-seconds-arg-missing": "driver-arg",
    "drivevessel-seconds-arg-invalid": "driver-arg",
    "drivevessel-dock-arg-invalid": "driver-arg",
    "drivevessel-dock-arg-conflict": "driver-arg",
    "drivevessel-maxspeed-arg-invalid": "driver-arg",
    "drivevessel-maxspeed-arg-unexpected": "driver-arg",
    "drivevessel-crash-arg-invalid": "driver-arg",
    "drivevessel-crash-arg-conflict": "driver-arg",
    "drivevessel-no-active-vessel": "driver-gate",
    "drivevessel-vessel-packed": "driver-gate",
    "drivevessel-not-on-surface": "driver-gate",
    "drivevessel-no-wheel-motor": "driver-gate",
    # A dock drive whose vessel has no docking port in stock's Ready state.
    "drivevessel-no-docking-port": "driver-gate",
    # ReadVesselResources: every refusal is the SPEC's fault (a malformed arg, a recording
    # id the store does not hold, a pid naming no live vessel or a ghost). A rec= vessel
    # that is not live is NOT a refusal: it is `missing=` on an OK answer, so a spawn that
    # did not happen reds as a Parsek outcome (ReadVesselResourcesSourceSyncTests).
    "readvesselresources-target-arg-missing": "driver-arg",
    "readvesselresources-target-arg-conflict": "driver-arg",
    "readvesselresources-pid-arg-invalid": "driver-arg",
    "readvesselresources-rec-arg-invalid": "driver-arg",
    "readvesselresources-too-many-targets": "driver-arg",
    "readvesselresources-resources-arg-invalid": "driver-arg",
    "readvesselresources-expect-arg-invalid": "driver-arg",
    "readvesselresources-tolerance-arg-invalid": "driver-arg",
    "readvesselresources-expect-snapshot-arg-invalid": "driver-arg",
    "readvesselresources-expect-snapshot-needs-rec": "driver-arg",
    "readvesselresources-unknown-recording": "driver-arg",
    "readvesselresources-vessel-not-found": "driver-arg",
    "readvesselresources-target-is-ghost": "driver-arg",
    # CrewTransfer: a missing arg, a kerbal the active vessel does not carry and a part name
    # no valid destination (or several) carries are the SPEC's fault; no active vessel, a
    # packed one, a transfer already open and a destination that is full or refuses transfers
    # are live states the transfer would not act in (CrewTransferSourceSyncTests).
    "crewtransfer-kerbal-arg-missing": "driver-arg",
    "crewtransfer-part-arg-missing": "driver-arg",
    "crewtransfer-no-active-vessel": "driver-gate",
    "crewtransfer-vessel-not-ready": "driver-gate",
    "crewtransfer-kerbal-not-aboard": "driver-arg",
    "crewtransfer-transfer-running": "driver-gate",
    "crewtransfer-part-not-found": "driver-arg",
    "crewtransfer-part-ambiguous": "driver-arg",
    "crewtransfer-transfer-unavailable": "driver-gate",
    # CycleVessel: a missing or misspelled arg is the SPEC's fault; no active vessel is a
    # live state the press would not act in (CycleVesselSourceSyncTests).
    "cyclevessel-direction-arg-missing": "driver-arg",
    "cyclevessel-direction-arg-invalid": "driver-arg",
    "cyclevessel-forceghost-arg-invalid": "driver-arg",
    "cyclevessel-no-active-vessel": "driver-gate",
    # PlaceBeside: an arg the verb parses before reading the world is the SPEC's fault; a
    # target the world does not hold (or holds twice, or holds landed) and no active vessel
    # are live states the placement would not act in (PlaceBesideSourceSyncTests).
    "placebeside-target-arg-missing": "driver-arg",
    "placebeside-target-arg-conflict": "driver-arg",
    "placebeside-target-pid-arg-invalid": "driver-arg",
    "placebeside-distance-arg-missing": "driver-arg",
    "placebeside-distance-arg-invalid": "driver-arg",
    "placebeside-no-active-vessel": "driver-gate",
    "placebeside-target-not-found": "driver-gate",
    "placebeside-target-ambiguous": "driver-gate",
    "placebeside-target-is-active": "driver-gate",
    "placebeside-target-not-in-flight": "driver-gate",
    # EvaSeatBoard / EvaSeatLeave read no args, so every refusal is a live state the move
    # would not act in (the kerbal not out, no free seat in reach, nobody seated, a tourist,
    # or stock's FSM declining the board) (EvaSeatSourceSyncTests).
    "evaseatboard-not-eva": "driver-gate",
    "evaseatboard-no-free-seat": "driver-gate",
    "evaseatboard-not-near-seat": "driver-gate",
    "evaseatboard-refused": "driver-gate",
    "evaseatleave-no-active-vessel": "driver-gate",
    "evaseatleave-not-seated": "driver-gate",
    "evaseatleave-seated-ambiguous": "driver-gate",
    "evaseatleave-tourist": "driver-gate",
    # PickUpFlag reads no args, so every refusal is a live state the pick-up would not act in
    # (the kerbal not out, no real loaded flag, the nearest one out of reach)
    # (PickUpFlagSourceSyncTests).
    "pickupflag-not-eva": "driver-gate",
    "pickupflag-no-flag": "driver-gate",
    "pickupflag-not-near-flag": "driver-gate",
    # EvaMove: an arg spelling or range is the SPEC's fault; every other refusal is a live
    # state the move would not act in (no EVA kerbal, no jetpack or propellant, a ragdoll,
    # a walk off the ground, stock's toggle refusing in the kerbal's FSM state)
    # (EvaMoveSourceSyncTests).
    "evamove-mode-invalid": "driver-arg",
    "evamove-dir-invalid": "driver-arg",
    "evamove-seconds-invalid": "driver-arg",
    "evamove-stow-invalid": "driver-arg",
    "evamove-not-eva": "driver-gate",
    "evamove-no-jetpack": "driver-gate",
    "evamove-no-fuel": "driver-gate",
    "evamove-ragdoll": "driver-gate",
    "evamove-not-on-ground": "driver-gate",
    "evamove-pack-refused": "driver-gate",
    # The map-geometry pair (MapGeometrySeamVerbSourceSyncTests). MapCamera's arg
    # spellings, ranges and a body the game does not have are the SPEC's fault; a map that
    # is not open (FLIGHT) or a scene with no map is a live state the verb does not drive
    # (an EnterMapView step first). DumpMapGeometry's label refusals are CaptureScreenshot's
    # tokens and stay unmapped like theirs. The ERROR terminals (the capture failed, the
    # camera did not settle) are post-act and ride driver-verdict-mismatch.
    "mapcamera-focus-arg-missing": "driver-arg",
    # MemoryProbe's collect= spelling is the spec's fault (its label tokens are
    # CaptureScreenshot's and stay unmapped like theirs); its ERROR terminals (the unload
    # timed out, the read threw) are post-act and ride driver-verdict-mismatch.
    "memoryprobe-collect-invalid": "driver-arg",
    "mapcamera-unknown-body": "driver-arg",
    "mapcamera-pitch-invalid": "driver-arg",
    "mapcamera-pitch-out-of-range": "driver-arg",
    "mapcamera-heading-invalid": "driver-arg",
    "mapcamera-heading-out-of-range": "driver-arg",
    "mapcamera-distance-invalid": "driver-arg",
    "mapcamera-distance-out-of-range": "driver-arg",
    "mapcamera-hold-invalid": "driver-arg",
    "mapcamera-hold-out-of-range": "driver-arg",
    "map-view-closed": "driver-gate",
    "not-in-map-scene": "driver-gate",
    # PartParitySweep (PartParitySweepSourceSyncTests): the arg spellings are the SPEC's
    # fault; a FLIGHT with no active vessel, or one not in a stable orbit, is a live state
    # the sweep does not spawn around. Its label refusals are CaptureScreenshot's tokens and
    # stay unmapped like theirs, and so does `op-arg-invalid`, UiAction's token (one reason
    # string, one classification for both verbs).
    "filter-arg-invalid": "driver-arg",
    "source-arg-invalid": "driver-arg",
    "skins-arg-invalid": "driver-arg",
    "states-arg-invalid": "driver-arg",
    "contexts-arg-invalid": "driver-arg",
    "fx-arg-invalid": "driver-arg",
    "burst-dust-runs-not-built": "driver-arg",
    "motion-arg-invalid": "driver-arg",
    "frames-arg-invalid": "driver-arg",
    "views-arg-invalid": "driver-arg",
    "tile-arg-invalid": "driver-arg",
    "shard-arg-invalid": "driver-arg",
    "limit-arg-invalid": "driver-arg",
    "controls-arg-invalid": "driver-arg",
    "maxseconds-arg-invalid": "driver-arg",
    "host-not-orbiting": "driver-gate",
    "host-not-at-pad": "driver-gate",
    # NewGame: the six arg refusals are the spec's fault; the rest are a live state the new
    # game would not start from (the wrong scene, another save loaded, stock's main-menu
    # lock, Parsek state a lane must resolve first) (NewGameSourceSyncTests).
    "newgame-mode-arg-missing": "driver-arg",
    "newgame-mode-arg-invalid": "driver-arg",
    "newgame-preset-arg-missing": "driver-arg",
    "newgame-preset-arg-invalid": "driver-arg",
    "newgame-save-arg-missing": "driver-arg",
    "newgame-save-arg-invalid": "driver-arg",
    "newgame-wrong-scene": "driver-gate",
    "newgame-save-mismatch": "driver-arg",
    "newgame-main-menu-locked": "driver-gate",
    "newgame-recorder-live": "driver-gate",
    "newgame-active-tree": "driver-gate",
    "newgame-pending-tree": "driver-gate",
    "newgame-merge-dialog-pending": "driver-gate",
    "newgame-refly-session": "driver-gate",
    "newgame-switch-segment-session": "driver-gate",
    "newgame-merge-journal": "driver-gate",
    "newgame-as-arg-invalid": "driver-arg",
    # AlarmJump: an arg the spec misspelled or a target it misnamed is the SPEC's fault; no
    # running Alarm Clock scenario is a live state the verb would not act in
    # (AlarmJumpSourceSyncTests).
    "alarmjump-target-arg-missing": "driver-arg",
    "alarmjump-target-arg-conflict": "driver-arg",
    "alarmjump-pid-arg-invalid": "driver-arg",
    "alarmjump-jump-arg-invalid": "driver-arg",
    "alarmjump-no-alarm-clock": "driver-gate",
    "alarmjump-target-not-found": "driver-arg",
    "alarmjump-target-ambiguous": "driver-arg",
    # LaunchSiteProbe: arg spellings and an arg the step's scene does not take are the SPEC's
    # fault; the rest is a live state the probe would not press in (wrong scene, no ship, a
    # held launch lock, a site with nothing on it, no building / an open picker / no such
    # craft row) (LaunchSiteProbeSourceSyncTests).
    "launchsiteprobe-answer-arg-invalid": "driver-arg",
    "launchsiteprobe-facility-arg-invalid": "driver-arg",
    "launchsiteprobe-craft-arg-invalid": "driver-arg",
    "launchsiteprobe-arg-not-for-scene": "driver-arg",
    "launchsiteprobe-craft-arg-missing": "driver-arg",
    "launchsiteprobe-wrong-scene": "driver-gate",
    "launchsiteprobe-no-ship": "driver-gate",
    "launchsiteprobe-launch-locked": "driver-gate",
    "launchsiteprobe-site-clear": "driver-gate",
    "launchsiteprobe-facility-not-found": "driver-gate",
    "launchsiteprobe-picker-open": "driver-gate",
    "launchsiteprobe-craft-not-found": "driver-gate",
    # SimulateStockSwitchClick, arg half: site / selector spellings and target resolution.
    # target-not-found / -name-ambiguous / -is-ghost are arg-class because each one means
    # the SPEC named the wrong thing, the same call `unknown-target` gets for KscAction.
    "site-arg-invalid": "driver-arg",
    "target-arg-missing": "driver-arg",
    "pid-arg-invalid": "driver-arg",
    "vessel-arg-invalid": "driver-arg",
    "target-not-found": "driver-arg",
    "target-name-ambiguous": "driver-arg",
    "target-is-ghost": "driver-arg",
    # SimulateStockSwitchClick, gate half: the live state declined the click. Not a spec
    # spelling - the run reached a state the v1 verb does not drive.
    "scenario-not-ready": "driver-gate",
    "cannot-switch-vessels-far": "driver-gate",
    "target-already-active": "driver-gate",
    "target-unloaded": "driver-gate",
    "dialog-pending": "driver-dialog",
    # SimulateStockSwitchClick site=ts / site=ksc (SWITCHCLICK_FLY_REJECT_REASONS): a
    # target stock would not fly is the spec's naming error; a control that never drew or a
    # locked Fly button is the live state's. The ERROR half (fly-no-scene-load, ...) is
    # observed after the press and stays out of this table.
    "fly-control-missing": "driver-gate",
    "cannot-fly-vessel": "driver-gate",
    "target-not-owned": "driver-arg",
    "target-has-no-ksc-marker": "driver-arg",
    "fly-button-locked": "driver-gate",
    # The loop lanes (design "> Update (the loop lanes)"): MissionConfig,
    # StartLoopPlayback and EnterWatchMode. Same R12 reasoning - the three verbs ship
    # typed refusals and without these rows every one of them collapses to the coarse
    # driver-verdict-mismatch. MissionConfig's rows are the PRE-EXISTING gap (it landed
    # 2026-08-06 with no table entries at all); the other two are swept in with it so
    # the whole family maps in one pass.
    #
    # THE TABLE IS KEYED BY MSG TOKEN ALONE, not by (verb, msg): three tokens are
    # SHARED across these verbs and map identically, so no per-verb key is needed.
    #   tree-arg-missing   : StartLoopPlayback + MissionConfig
    #   unknown-tree       : StartLoopPlayback + EnterWatchMode + MissionConfig
    #   no-flight-instance : StartLoopPlayback + EnterWatchMode (and the older
    #                        RequiresFlight verbs, which emit the same token)
    # The VERDICT on a shared token is NOT uniform - `unknown-tree` is REJECTED on
    # StartLoopPlayback / EnterWatchMode (a no-side-effect lookup miss) but ERROR on
    # MissionConfig (a pre-existing outlier). That divergence does not reach here:
    # this table maps the refusal MSG to a subkind and never reads the verdict, and
    # both verdicts route through the same driver-* INVALID retry-once. Spec authors
    # DO have to care - see the design doc's loop-lanes update note.
    #
    # Arg half: the SPEC named or spelled something wrong (the `unknown-target` call).
    "tree-arg-missing": "driver-arg",
    "unknown-tree": "driver-arg",
    # The watch-lane tree handle (TestCommandTreeHandle: first / latest / name:<x>)
    # named no tree, or more than one: the spec's handle, not the game.
    "tree-handle-no-trees": "driver-arg",
    "tree-handle-no-match": "driver-arg",
    "tree-handle-ambiguous": "driver-arg",
    "index-arg-invalid": "driver-arg",
    "index-out-of-range": "driver-arg",
    "loop-arg-invalid": "driver-arg",
    "interval-arg-invalid": "driver-arg",
    # MissionConfig `unit=` (GS-12): present and not exactly `sec` / `auto`.
    "unit-arg-invalid": "driver-arg",
    # Gate half: the live state declined. Nothing is misspelled - the run reached a
    # state these verbs do not drive. `loop-not-armed` wants a MissionConfig step
    # first; `unit-not-built` / `no-next-window` mean the mission resolved no loop unit
    # or no forward relaunch; `window-not-forward` is the backward-jump guard
    # (FastForwardToEventUT silently no-ops backward); `no-watchable-ghost` is the
    # auto-select conjunction refusing (active-ghost / body / range);
    # `no-flight-instance` is a RequiresFlight verb reaching a scene with no
    # ParsekFlight. `watch-not-entered` is the read-back give-up on a SILENT toggle
    # refusal - the verb DID call EnterWatchMode and WatchModeController's own guards
    # declined it, so it is a state gate wearing a timeout's clothes, not a bad arg.
    "loop-not-armed": "driver-gate",
    "unit-not-built": "driver-gate",
    "no-next-window": "driver-gate",
    "window-not-forward": "driver-gate",
    "no-flight-instance": "driver-gate",
    "no-watchable-ghost": "driver-gate",
    "watch-not-entered": "driver-gate",
    # Rewind-to-LAUNCH. Its taxonomy splits the same way InvokeRewind's does, so the
    # rows follow InvokeRewind's calls rather than inventing new ones:
    #   `rewind-gate <reason>` is the precondition gate declining - the `refly-gate`
    #     row's exact shape, compound reason and all (it arrives percent-encoded as
    #     `rewind-gate%20<reason>` and classifies off the head token), so driver-GATE.
    #   `no-committed-tree` is a GATE, not an arg fault: the spec named nothing wrong -
    #     the run simply reached a state with no committed tree to rewind. It is the
    #     `loop-not-armed` call, and the fix is an earlier step, not a spelling.
    #   `ambiguous-tree` is ARG-class: more than one committed tree exists and the
    #     OPTIONAL `tree=` arg is what disambiguates, so the spec has to name one.
    # `unknown-tree` needs no row - it is already mapped to driver-arg above and shared
    # verbatim (this table is keyed by msg token alone, never by (verb, msg)).
    "rewind-gate": "driver-gate",
    "no-committed-tree": "driver-gate",
    "ambiguous-tree": "driver-arg",
    # The logistics pair (SealSlot + RouteCommand). Same reasoning as R12 and the loop
    # lanes: both ship a typed refusal taxonomy and without these rows every token
    # collapses to the coarse driver-verdict-mismatch.
    #
    # SealSlot (and, since RF-20, StashSlot, whose REJECTED set is SealSlot's slot mode
    # verbatim) needs NO NEW ROWS AT ALL, and that is a property of the design rather
    # than an oversight: it deliberately reuses vocabulary that is already mapped -
    # `target-arg-missing` (SimulateStockSwitchClick), `unknown-rp` / `unknown-slot`
    # (InvokeRewind, verbatim, including the "an absent arg is just an unresolvable
    # target" choice) and `unknown-tree` (the loop lanes). This table is keyed by msg
    # token alone, never by (verb, msg), so they map for the new verb for free.
    #
    # RouteCommand reuses `missing-arg` / `unknown-action` (KscAction's sub-action
    # vocabulary, since it dispatches the same way), `tree-arg-missing` /
    # `unknown-tree` / `interval-arg-invalid` (the loop lanes). Its own tokens split
    # the usual two ways:
    #   Arg half - the SPEC named or spelled something wrong (the `unknown-target`
    #     call). `route-ambiguous` is arg-class rather than gate-class because the fix
    #     is a longer selector in the spec, not an earlier step.
    "route-arg-missing": "driver-arg",
    "unknown-route": "driver-arg",
    "route-ambiguous": "driver-arg",
    #   Gate half - nothing is misspelled; the run reached a state the verb does not
    #     drive, and the fix is an EARLIER STEP (the `loop-not-armed` call).
    #     `tree-not-sealed` wants a SealSlot step first. `candidate-ineligible` is
    #     compound on the wire (`candidate-ineligible%20MissingRouteProof`, the
    #     `refly-gate` shape) and classifies off its head token; it means the FLIGHT did
    #     not produce a promotable supply run, which is a fixture question.
    #     `candidate-dismissed` / `candidate-already-promoted` mean the tree was
    #     consumed already. `route-build-rejected` carries the builder's own reason as
    #     its tail.
    "tree-not-sealed": "driver-gate",
    "candidate-ineligible": "driver-gate",
    "candidate-dismissed": "driver-gate",
    "candidate-already-promoted": "driver-gate",
    "route-build-rejected": "driver-gate",
    # Wave 6 added three actions (link / unlink / set-cadence) and nine tokens with them.
    # They split the same two ways, and without these rows every one collapses to the
    # coarse driver-verdict-mismatch.
    #   Arg half - the SPEC named or spelled something wrong. `unknown-partner` and
    #     `partner-ambiguous` are the `unknown-route` / `route-ambiguous` pair for the
    #     second selector, so they take the same class for the same reason: the fix is a
    #     longer selector in the spec. `cadence-arg-missing` / `cadence-arg-invalid` are
    #     the `interval-arg-invalid` shape.
    "unknown-partner": "driver-arg",
    "partner-ambiguous": "driver-arg",
    "cadence-arg-missing": "driver-arg",
    "cadence-arg-invalid": "driver-arg",
    #   Gate half - nothing is misspelled; the run reached a state the action does not
    #     drive and the fix is an EARLIER STEP or a different fixture. `link-self` is the
    #     one borderline call: the spec did name one route twice, but the remedy is a
    #     different PARTNER rather than a better spelling of the same one, and a lane that
    #     resolved both selectors to one route has a fixture with fewer routes than it
    #     thought. `link-already-linked` wants an `action=unlink` first; `route-not-linked`
    #     wants a link first; `link-no-candidate` means no eligible partner exists at all;
    #     `cadence-unchanged` means the route already carries that multiplier.
    "link-self": "driver-gate",
    "link-already-linked": "driver-gate",
    "link-no-candidate": "driver-gate",
    "route-not-linked": "driver-gate",
    "cadence-unchanged": "driver-gate",
    #   `rescan-not-offered` (RS-1): the route's Logistics row draws no enabled Re-scan
    #     button (not EndpointLost, or no surface stop), so the fix is an earlier step that
    #     loses the endpoint, never a better spelling.
    "rescan-not-offered": "driver-gate",
    # The editor scene route. Arg half: the spec named something wrong (a facility, a
    # craft that is not in either Ships folder or the stock craft, a site this editor does
    # not offer). Gate half: the run is in a state the click does not drive - the wrong
    # scene, no building / no ship, a locked or closed facility, a locked Launch button, or
    # an obstructed site (stock's recover-the-obstruction dialog). The post-click
    # ERROR terminals (returned-to-menu / not-settled) stay unmapped.
    "goeditor-facility-arg-missing": "driver-arg",
    "goeditor-facility-arg-invalid": "driver-arg",
    "goeditor-craft-arg-invalid": "driver-arg",
    "goeditor-craft-not-found": "driver-arg",
    "goeditor-wrong-scene": "driver-gate",
    "goeditor-building-not-found": "driver-gate",
    "goeditor-facility-closed": "driver-gate",
    "launchfromeditor-site-invalid": "driver-arg",
    "launchfromeditor-wrong-scene": "driver-gate",
    "launchfromeditor-no-ship": "driver-gate",
    "launchfromeditor-launch-locked": "driver-gate",
    "launchfromeditor-site-obstructed": "driver-gate",
    # NOT mapped, deliberately, and for the SAME reason as switch-refused-by-stock:
    # `route-action-refused`, `seal-incomplete` and `seal-refused` are all POST-ACT
    # terminals (ERROR, not REJECTED). The verb reached the production call and the
    # PRODUCT declined, or the seal pass ran and left something open - claiming a
    # refusal subkind would name a refusal that never happened, so they ride the coarse
    # driver-verdict-mismatch.
    #
    # NOT mapped, deliberately: PartAction's `partaction-lab-walk-stopped`, the ERROR of an
    # all=true labprocess walk that refused on a later candidate after earlier presses had
    # already sent data. A post-act terminal like the three above.
    # `partaction-science-not-moved` (a takedata / collectall press that left its receiving
    # container no fuller) is the same kind of post-act terminal.
    #
    # NOT mapped, deliberately: StartLoopPlayback's `jump-timeout`. Like switch-threw /
    # switch-refused-by-stock it is a POST-arm terminal - the clock jump was initiated
    # and never landed - so it rides the coarse driver-verdict-mismatch rather than
    # claiming a refusal that never happened.
}


def classify_seam_refusal_subkind(msg: Optional[str]) -> str:
    """Map an M-C1 verb-refusal response ``msg`` to a finer driver-* subkind, or ""
    when the reason is unrecognized (the caller then uses driver-verdict-mismatch).
    Reads only the leading token so a compound gate reason (``refly-gate <detail>``,
    on the wire ``refly-gate%20<detail>``) still classifies. Pure (M-A5 item 6)."""
    token = (msg or "").split("%20", 1)[0].strip()
    return _SEAM_REFUSAL_SUBKINDS.get(token, "")


@dataclass(frozen=True)
class Verdict:
    verdict: str
    subkind: str
    retryable: bool
    reason: str
    expected_fail_matched: bool = False
    note: str = ""


def expected_fail_signature_matched(base_verdict: str, base_subkind: str,
                                    ef_subkind: str,
                                    ef_mismatches: Optional[Sequence[str]] = None,
                                    observed_mismatches: Optional[Sequence[str]] = None,
                                    ef_optional: Optional[Sequence[str]] = None
                                    ) -> bool:
    """Decide whether a computed verdict matches the tracked expected-fail signature
    (S2). Only a PARSEK-FAIL can match. When ``ef_subkind`` is empty the match is
    bugId-only (ANY PARSEK-FAIL matches -- the v1 adaptation the run.py caller warns
    about at demotion time); when set, the base verdict's subkind must equal it, so
    an expected-fail scenario that fails a DIFFERENT way (subkind mismatch) stays
    PARSEK-FAIL instead of being demoted to EXPECTED-FAIL.

    ``ef_mismatches`` (the optional ``[expectedFail] mismatches`` list; None = key
    absent = the subkind-only match above) narrows further to ONE defect: the run's
    ``observed_mismatches`` (the failing verifier's own list, see
    ``expected_fail_observed_mismatches``) must EQUAL the declared set, compared as
    sets. Equality, not subset: an extra red is an unrelated break and must stay
    PARSEK-FAIL, and a MISSING declared token means the defect changed shape (half
    fixed, or failing a different way) - also new information a green verdict would
    hide. Fails closed: a declared list with no subkind, a subkind outside
    EXPECTED_FAIL_SIGNATURE_SUBKINDS, or no observed list never matches.

    ``ef_optional`` (``[expectedFail] optionalMismatches``, opt-in) relaxes the upper
    bound only: every declared ``ef_mismatches`` token must still be observed, and the
    observed set may additionally carry any ``ef_optional`` token, but nothing else.
    It is ignored without ``ef_mismatches`` (validation refuses that shape)."""
    if base_verdict != VERDICT_PARSEK_FAIL:
        return False
    if ef_mismatches is not None:
        if not ef_subkind or ef_subkind not in EXPECTED_FAIL_SIGNATURE_SUBKINDS:
            return False
        if base_subkind != ef_subkind or observed_mismatches is None:
            return False
        seen = set(observed_mismatches)
        required = set(ef_mismatches)
        if ef_optional:
            return required <= seen and seen <= (required | set(ef_optional))
        return seen == required
    if not ef_subkind:
        # bugId-only demotion, EXCEPT for the subkinds in NEVER_BUGID_ONLY_SUBKINDS. A
        # quarantine key is a statement about ONE tracked Parsek defect; letting it also
        # swallow "the flight killed its own subject" would re-open the exact fail-open
        # this subkind exists to close - and EXPECTED-FAIL is in GREEN_VERDICTS, sets
        # lastGreen in compute_coverage, and exits 0. Demoting a subject death requires
        # naming it explicitly (subkind = "mission-outcome").
        return base_subkind not in NEVER_BUGID_ONLY_SUBKINDS
    return base_subkind == ef_subkind


def expected_fail_observed_mismatches(base_subkind: str,
                                      verifier_detail: Optional[Dict]) -> Optional[List[str]]:
    """The failing verifier's own mismatch list for a PARSEK-FAIL of ``base_subkind``,
    read from run.py's per-verifier ``detail`` dict, or None when that subkind has no
    per-token list (not in EXPECTED_FAIL_SIGNATURE_SUBKINDS) or the row is absent.
    None makes a declared ``[expectedFail] mismatches`` signature fail closed."""
    if base_subkind not in EXPECTED_FAIL_SIGNATURE_SUBKINDS:
        return None
    if base_subkind == "save-structure":
        row = (verifier_detail or {}).get("saveParse")
        field_name = "armedMismatches"
    else:
        row = (verifier_detail or {}).get("expectations")
        field_name = "mismatches"
    if not isinstance(row, dict):
        return None
    mismatches = row.get(field_name)
    if not isinstance(mismatches, (list, tuple)):
        return None
    return [str(m) for m in mismatches]


_TODO_SHORT_ID_RE = re.compile(r"\b([A-Z]\d+[A-Za-z0-9-]*)\b")
# A todo entry's own id: the `## ID:` heading (struck through once closed).
_TODO_HEADING_ID_RE = re.compile(r"^## (?:~~)?([A-Z0-9][A-Z0-9-]*[A-Z0-9]):", re.M)


def parse_todo_bug_ids(text: Optional[str]) -> List[str]:
    """The ids an `[expectedFail] bugId` may resolve to in the todo doc: every short
    letter-digit token (`B14`, `H22-...`, the historical scrape) plus every entry
    heading id (`## PHYSWARP-RATE-CHANGE-SAMPLE-SKEW: ...`), the form every current
    entry uses. Sorted, deduplicated. Pure."""
    text = text or ""
    ids = set(_TODO_SHORT_ID_RE.findall(text))
    ids.update(_TODO_HEADING_ID_RE.findall(text))
    return sorted(ids)


def validate_expected_fail_block(exp_fail: object, expectations: Optional[Dict]) -> List[str]:
    """Structural errors in a spec's ``[expectedFail]`` table beyond the bugId /
    subkind checks validate_spec already runs: unknown keys, and the optional
    ``mismatches`` per-token signature. Pure.

    ``mismatches`` must be a non-empty list of distinct non-empty strings, needs a
    non-empty ``bugId`` (it is inert without one) and a ``subkind`` in
    EXPECTED_FAIL_SIGNATURE_SUBKINDS, and every entry must be a mismatch string the
    expectations verifier can actually emit for THIS spec: a ``recordings.count``
    line, or a required-miss / forbidden-hit line whose pattern is declared in the
    spec's own ``[expectations.logContracts]``. A signature naming a pattern the spec
    no longer declares could never match, so the quarantine would silently stop
    absorbing its defect; that is caught here rather than at the next flight."""
    errors: List[str] = []
    if not isinstance(exp_fail, dict):
        return ["expectedFail: must be a table"]
    unknown = sorted(k for k in exp_fail if k not in EXPECTED_FAIL_KNOWN_KEYS)
    if unknown:
        errors.append("expectedFail: unknown key(s) %s (accepted: %s)"
                      % (unknown, list(EXPECTED_FAIL_KNOWN_KEYS)))
    optional = exp_fail.get(EXPECTED_FAIL_OPTIONAL_MISMATCHES_KEY)
    opt_key = "expectedFail.%s" % EXPECTED_FAIL_OPTIONAL_MISMATCHES_KEY
    if EXPECTED_FAIL_OPTIONAL_MISMATCHES_KEY in exp_fail:
        if EXPECTED_FAIL_MISMATCHES_KEY not in exp_fail:
            errors.append("%s: requires expectedFail.mismatches (the required signature); "
                          "optional tokens alone would demote a run that fails only "
                          "the tolerated way" % opt_key)
        if (not isinstance(optional, list) or not optional
                or not all(isinstance(o, str) and o.strip() for o in optional)):
            errors.append("%s: %r must be a non-empty list of non-empty strings"
                          % (opt_key, optional))
            optional = None
        opt_bug = exp_fail.get(EXPECTED_FAIL_OPTIONAL_BUG_ID_KEY, "")
        if not isinstance(opt_bug, str) or not opt_bug.strip():
            errors.append("%s: requires a non-empty expectedFail.%s naming the filed "
                          "defect the optional tokens belong to"
                          % (opt_key, EXPECTED_FAIL_OPTIONAL_BUG_ID_KEY))
        elif opt_bug == (exp_fail.get(EXPECTED_FAIL_BUG_ID_KEY, "") or ""):
            errors.append("expectedFail.%s: must name a DIFFERENT filed defect than "
                          "bugId (the required signature already belongs to bugId)"
                          % EXPECTED_FAIL_OPTIONAL_BUG_ID_KEY)
        if isinstance(optional, list) and isinstance(exp_fail.get(EXPECTED_FAIL_MISMATCHES_KEY), list):
            overlap = sorted(set(optional) & set(exp_fail.get(EXPECTED_FAIL_MISMATCHES_KEY)))
            if overlap:
                errors.append("%s: %s also in expectedFail.mismatches" % (opt_key, overlap))
    elif EXPECTED_FAIL_OPTIONAL_BUG_ID_KEY in exp_fail:
        errors.append("expectedFail.%s: inert without expectedFail.%s"
                      % (EXPECTED_FAIL_OPTIONAL_BUG_ID_KEY, EXPECTED_FAIL_OPTIONAL_MISMATCHES_KEY))
    if EXPECTED_FAIL_MISMATCHES_KEY not in exp_fail:
        return errors
    sigs = exp_fail.get(EXPECTED_FAIL_MISMATCHES_KEY)
    # Optional tokens are checked with the same shape rules as the required ones.
    all_sigs = list(sigs) + list(optional or []) if isinstance(sigs, list) else sigs
    key = "expectedFail.%s" % EXPECTED_FAIL_MISMATCHES_KEY
    if (not isinstance(sigs, list) or not sigs
            or not all(isinstance(s, str) and s.strip() for s in sigs)):
        errors.append("%s: %r must be a non-empty list of non-empty strings" % (key, sigs))
        return errors
    if len(set(sigs)) != len(sigs):
        errors.append("%s: duplicate entries %s" % (
            key, sorted({s for s in sigs if sigs.count(s) > 1})))
    if not (exp_fail.get(EXPECTED_FAIL_BUG_ID_KEY, "") or ""):
        errors.append("%s: requires a non-empty expectedFail.bugId (the signature is "
                      "inert without one)" % key)
    ef_subkind = exp_fail.get(EXPECTED_FAIL_SUBKIND_KEY, "") or ""
    if ef_subkind not in EXPECTED_FAIL_SIGNATURE_SUBKINDS:
        errors.append("%s: requires expectedFail.subkind in %s (got %r); only those "
                      "verifiers report a per-token mismatch list"
                      % (key, list(EXPECTED_FAIL_SIGNATURE_SUBKINDS), ef_subkind))
        return errors
    if ef_subkind == "save-structure":
        # Every entry must be a window mismatch of a block the spec ARMS: the armed
        # list is the only one a save-structure PARSEK-FAIL is decided by, and its
        # strings are "<block>.<key> ..." (saveparse._check_window). A structural
        # fault ("<block>: ...") is not a defect signature and is refused.
        armed = saveparse.armed_structure_blocks(expectations or {})
        for s in all_sigs:
            if not any(s.startswith(b + ".") for b in armed):
                errors.append("%s: %r is not a window mismatch of an ARMED save-parse "
                              "block (armed: %s)" % (key, s, list(armed)))
        return errors
    log_contracts = ((expectations or {}).get("logContracts", {}) or {})
    required = set(log_contracts.get("required", []) or [])
    forbidden = set(log_contracts.get("forbidden", []) or [])
    for s in all_sigs:
        if s.startswith(EXPECTATION_REQUIRED_MISS_PREFIX):
            pat = s[len(EXPECTATION_REQUIRED_MISS_PREFIX):]
            if pat not in required:
                errors.append("%s: %r names a pattern not in "
                              "expectations.logContracts.required" % (key, s))
        elif s.startswith(EXPECTATION_FORBIDDEN_HIT_PREFIX):
            pat = s[len(EXPECTATION_FORBIDDEN_HIT_PREFIX):]
            if pat not in forbidden:
                errors.append("%s: %r names a pattern not in "
                              "expectations.logContracts.forbidden" % (key, s))
        elif s.startswith(EXPECTATION_COUNT_PREFIX):
            pass
        else:
            errors.append("%s: %r is not a mismatch the expectations verifier emits "
                          "(expected a %r, %r or %r line)"
                          % (key, s, EXPECTATION_REQUIRED_MISS_PREFIX,
                             EXPECTATION_FORBIDDEN_HIT_PREFIX, EXPECTATION_COUNT_PREFIX))
    return errors


# Parallel-run INVALID subkinds (install slots, harness/lib/slots.py). Every one is a
# pre-boot refusal about the MACHINE, never about the scenario, so all six are
# flake-exempt (FLAKE_EXEMPT_INVALID_SUBKINDS) and none is retried.
#   port-busy              a kRPC port of the instance already accepts a connection
#                          (another KSP or tool listens there; a mission would drive it).
#   runner-token           a `run.py --slot` child whose parallel runner no longer holds
#                          the machine lock (token mismatch, runner pid gone).
#   slot-locked            the instance's slot lock is held by another live process.
#   slot-profile-mismatch  a `--slot` child (or a `--lease` run) was handed a lane of
#                          another profile than its copy's.
#   lease-invalid          a `run.py --lease` whose worktree holds no live copy lease
#                          (none claimed, released, expired, or re-claimed by another).
#   lease-exclusive        a `run.py --lease` was handed a lane that moves the cursor or
#                          takes the foreground (parallel.exclusive_reason); such a lane
#                          needs the whole machine, so it flies with no lease live.
PORT_BUSY_SUBKIND = "port-busy"
RUNNER_TOKEN_SUBKIND = "runner-token"
SLOT_LOCKED_SUBKIND = "slot-locked"
SLOT_PROFILE_MISMATCH_SUBKIND = "slot-profile-mismatch"
LEASE_INVALID_SUBKIND = "lease-invalid"
LEASE_EXCLUSIVE_SUBKIND = "lease-exclusive"
PARALLEL_RUN_INVALID_SUBKINDS: Tuple[str, ...] = (
    PORT_BUSY_SUBKIND, RUNNER_TOKEN_SUBKIND, SLOT_LOCKED_SUBKIND,
    SLOT_PROFILE_MISMATCH_SUBKIND, LEASE_INVALID_SUBKIND, LEASE_EXCLUSIVE_SUBKIND,
)


def classify_expected_fail(base: Verdict, bug_id: str, signature_matched: bool) -> Verdict:
    """Overlay the expected-fail semantics on a computed verdict (design N8/N11).

    An ``expectedFail.bugId`` scenario is NEVER a plain PASS: a clean run is XPASS
    (the guard must not silently drop). A PARSEK-FAIL whose SIGNATURE matches the
    tracked bug is demoted to EXPECTED-FAIL (green-for-triage); a PARSEK-FAIL that
    fails a DIFFERENT way stays PARSEK-FAIL (signature-based, not any-failure).
    INVALID/KILLED are environment/tooling events, unaffected by the key.
    """
    if not bug_id:
        return base
    if base.verdict == VERDICT_PARSEK_FAIL and signature_matched:
        return Verdict(VERDICT_EXPECTED_FAIL, base.subkind, False,
                       "expected-fail signature matched bugId=%s" % bug_id, True, base.note)
    if base.verdict == VERDICT_PASS:
        return Verdict(VERDICT_XPASS, "", False,
                       "expected-fail bugId=%s unexpectedly passed" % bug_id, False, base.note)
    return base


def classify_verdict(driver: Dict, verifiers: Dict, expected_fail: Dict,
                     attempt: int, retry_policy: str) -> Verdict:
    """Map a run attempt's facts to the taxonomy
    {PASS, PARSEK-FAIL, INVALID, KILLED, EXPECTED-FAIL, XPASS} (design).

    Precedence (first match wins), then the expected-fail overlay:
      spec-invalid / admission / instance-locked / instance-busy -> INVALID (no retry)
      runner-token / slot-locked / slot-profile-mismatch / port-busy -> INVALID (no retry)
      watchdog KILL -> KILLED (no retry; torn save skipped)
      boot-crash -> INVALID (retry once; repeated -> boot-crash-repeated, terminal)
      boot-hang (boot-stall watchdog kill before MAINMENU) -> INVALID (retry once)
      post-boot self-exit w/ pending step OR expected-batch absent -> PARSEK-FAIL(batch-crashed)
      driver stage failed -> INVALID (retry once)
      verifier tooling timeout / analyzer-error -> INVALID (retry the subprocess)
      analyzer RED=1 real fail -> PARSEK-FAIL; stale-only/baseline-only -> INVALID
      post-mission outcome step unmet -> PARSEK-FAIL(mission-outcome)
      part-parity instrument (host-damaged > controls > state-press > recompute >
          completeness, the row names one) -> INVALID (no retry)
      log-contract / results / anomaly / unity-exception / expectation /
          save-structure / render-composition / ghost-lifecycle / part-parity /
          career-compare / ledger -> PARSEK-FAIL
      else -> PASS
    ``retryable`` is a recommendation; ``should_retry`` is the authority
    combining attempt + policy.
    """
    def V(verdict, subkind, reason, retryable=False):
        return Verdict(verdict, subkind, retryable, reason)

    base: Optional[Verdict] = None

    if not driver.get("spec_valid", True):
        base = V(VERDICT_INVALID, "spec-invalid", "spec failed validation")
    elif not driver.get("admission_ok", True):
        base = V(VERDICT_INVALID, driver.get("admission_subkind", "admission"), "admission drift/missing")
    elif not driver.get("instance_lock_ok", True):
        base = V(VERDICT_INVALID, "instance-locked", "run lock held by a live sibling")
    elif driver.get("instance_busy", False):
        base = V(VERDICT_INVALID, "instance-busy", "a live KSP is bound to the instance")
    elif not driver.get("runner_token_ok", True):
        base = V(VERDICT_INVALID, RUNNER_TOKEN_SUBKIND,
                 "the parallel runner no longer holds the machine lock")
    elif not driver.get("slot_lock_ok", True):
        base = V(VERDICT_INVALID, SLOT_LOCKED_SUBKIND, "slot lock held by a live process")
    elif not driver.get("slot_profile_ok", True):
        base = V(VERDICT_INVALID, SLOT_PROFILE_MISMATCH_SUBKIND,
                 "the lane's instance profile is not the slot's")
    elif driver.get("port_busy", False):
        base = V(VERDICT_INVALID, PORT_BUSY_SUBKIND,
                 "a kRPC port of the instance already accepts connections")
    elif verifiers.get("killed", False):
        base = V(VERDICT_KILLED, "budget", "watchdog killed the process tree")
    elif driver.get("boot_crashed", False):
        if driver.get("boot_crash_repeated", False):
            base = V(VERDICT_INVALID, "boot-crash-repeated", "deterministic boot crash on retry")
        else:
            base = V(VERDICT_INVALID, "boot-crash", "process exited during boot-wait", retryable=True)
    elif driver.get("boot_hung", False):
        # After boot-crash and ahead of every verifier flag: the tree was killed
        # before the game reached MAINMENU, so nothing downstream is evidence about
        # Parsek. Not KILLED: the run budget did not expire, the boot stalled.
        base = V(VERDICT_INVALID, BOOT_HANG_SUBKIND,
                 "boot stalled before MAINMENU; watchdog killed the tree", retryable=True)
    elif driver.get("batch_crashed", False):
        base = V(VERDICT_PARSEK_FAIL, "batch-crashed", "post-boot self-exit aborted the batch")
    elif not driver.get("valid", True):
        subkind = driver.get("stage_subkind", "driver-stage")
        # R10 carve-out: an unresolved ${step.field} is the ONE driver-stage failure a
        # retry cannot change. Every other one is a timing / gate / world-state fault a
        # second boot might clear; this one says the verb answered OK and does not emit
        # that field, which is a property of the build, not of the run.
        base = V(VERDICT_INVALID, subkind, "driver stage failed",
                 retryable=(subkind != DRIVER_UNRESOLVED_HANDLE_SUBKIND))
    elif verifiers.get("batch_expected", False) and not verifiers.get("batch_present", True):
        base = V(VERDICT_PARSEK_FAIL, "batch-crashed", "expected BATCH_COMPLETE absent")
    elif verifiers.get("tooling_invalid", False):
        base = V(VERDICT_INVALID, verifiers.get("tooling_subkind", "tooling"),
                 "verifier subprocess tooling failure", retryable=True)
    else:
        analyzer = verifiers.get("analyzer")
        if analyzer is not None:
            if analyzer.status == "INVALID":
                base = V(VERDICT_INVALID, analyzer.subkind, "analyzer %s" % analyzer.subkind,
                         retryable=(analyzer.subkind == "analyzer-error"))
            elif analyzer.status == "PARSEK-FAIL":
                base = V(VERDICT_PARSEK_FAIL, analyzer.subkind,
                         "analyzer red topRule=%s" % (analyzer.top_rule,))
        if base is None and verifiers.get("part_parity_invalid", False):
            # The part ghost parity instrument did not prove itself (a control not
            # `ok`, a family whose state press mostly failed, a Python recompute that
            # disagrees with the C# measures, a sweep that did not finish, or a host
            # the integrity guard found damaged; the row has already picked one by
            # PARTPARITY_INVALID_SUBKIND_ORDER). Nothing the row measured is evidence about the
            # ghost, and the lane's step-line pins would read the same fault as a
            # log-contract red, so this INVALID is placed ahead of every contract
            # verifier. Terminal: a retry re-runs `op=reset` and discards the sweep.
            base = V(VERDICT_INVALID,
                     verifiers.get("part_parity_subkind") or PARTPARITY_INVALID_SUBKINDS[0],
                     "part parity instrument: %s" % (verifiers.get("part_parity_reason") or "-"))
        if base is None:
            if verifiers.get("mission_outcome_unmet", False):
                # EVA-4 2026-07-25: a post-mission OUTCOME step failed on a run whose
                # mission returned MISSION-OK. Deliberately ahead of the three
                # contract verifiers below, because they see the SYMPTOMS (a missing
                # completion token, a forbidden ERROR line, a short recordings count)
                # while this row names the CAUSE, and a subkind that names the cause
                # is what a sweep reader needs. Deliberately PARSEK-FAIL rather than a
                # retryable driver-INVALID: routing it through the driver stage would
                # (1) preempt and SKIP every verifier below, throwing away the very
                # evidence that made this run diagnosable, and (2) let an intermittent
                # subject death retry into a PASS-with-a-flake-note. The carve-out
                # this closes made the same argument in reverse ("NOT a driver-INVALID
                # a retry would paper over"), so this keeps its reasoning and only
                # stops assuming a spec author will always have written the regex.
                base = V(VERDICT_PARSEK_FAIL, "mission-outcome",
                         "a post-mission outcome step failed on a MISSION-OK run")
            elif verifiers.get("log_validate_failed", False):
                base = V(VERDICT_PARSEK_FAIL, "log-contract", "log validation failed")
            elif verifiers.get("results_failed", False) or verifiers.get("results_mismatch", False):
                base = V(VERDICT_PARSEK_FAIL, "results", "results FAIL rows or count mismatch")
            elif verifiers.get("anomaly_hit", False):
                base = V(VERDICT_PARSEK_FAIL, "anomaly", "unallowed Tier-C anomaly line")
            elif verifiers.get("unity_exceptions_over_budget", False):
                # Only reachable for a scenario that DECLARED
                # [expectations.unityExceptions]; the scan is report-only otherwise,
                # so this branch is inert for every committed spec today.
                base = V(VERDICT_PARSEK_FAIL, "unity-exception",
                         "raw Unity exception count over the declared maxTotal")
            elif verifiers.get("expectation_mismatch", False):
                base = V(VERDICT_PARSEK_FAIL, "expectation", "expectations manifest mismatch")
            elif verifiers.get("save_structure_mismatch", False):
                # Only reachable for a scenario that DECLARED an M-C2 block with
                # gating = true; the save-parse verifier is report-only otherwise,
                # so this branch is inert for every committed spec today.
                base = V(VERDICT_PARSEK_FAIL, "save-structure",
                         "gating save-structure expectations mismatch")
            elif verifiers.get("render_composition_mismatch", False):
                # Only reachable for a scenario that DECLARED
                # [expectations.renderComposition] with gating = true; the M-A7
                # render-composition verifier is report-only otherwise, so this
                # branch is inert for every committed spec today (pinned by the
                # RENDERCOMPOSE_ARMED_SPECS sweep). Placed after save-structure and
                # before ledger: a composition red is a claim about what the MAP
                # DREW, which is downstream of the save's structure and upstream of
                # the career ledger.
                base = V(VERDICT_PARSEK_FAIL, "render-composition",
                         "gating render-composition expectations mismatch")
            elif verifiers.get("ghost_lifecycle_mismatch", False):
                # Only reachable for a scenario that DECLARED
                # [expectations.ghostLifecycle] with gating = true; the row is
                # report-only otherwise, so this branch is inert for every
                # committed spec today (pinned by the GHOSTLIFE_ARMED_SPECS
                # sweep). Placed after render-composition and before ledger: a
                # lifecycle red is a claim about what the FLIGHT SCENE spawned,
                # which is downstream of what the map drew and upstream of the
                # career ledger.
                base = V(VERDICT_PARSEK_FAIL, "ghost-lifecycle",
                         "gating ghost-lifecycle expectations mismatch")
            elif verifiers.get("part_parity_mismatch", False):
                # Only reachable for a scenario that DECLARED [expectations.partParity]
                # with gating = true; the part verdicts are report-only otherwise (the
                # PARTPARITY_ARMED_SPECS sweep in test_hlib.py keeps that set
                # deliberate). A red names a part whose ghost differs from the real part.
                base = V(VERDICT_PARSEK_FAIL, PARTPARITY_PARSEK_FAIL_SUBKIND,
                         "gating part-parity verdicts: a part case failed")
            elif verifiers.get("career_compare_mismatch", False):
                # Only reachable for a scenario that DECLARED
                # [expectations.careerCompare] with gating = true (the
                # CAREERCMP_ARMED_SPECS roster in test_hlib.py). Placed before ledger:
                # a red names the save pair that differs, which is the more specific
                # statement when both rows red over the same career.
                base = V(VERDICT_PARSEK_FAIL, CAREER_COMPARE_SUBKIND,
                         "gating career-compare: a reference / candidate save pair differs")
            elif verifiers.get("soak_growth", False):
                # Only reachable for a scenario that DECLARED [expectations.soak] with
                # gating = true (the SOAK_ARMED_SPECS roster in test_hlib.py). After
                # career-compare: a pair that differs names the state a cycle lost, the
                # more specific claim when both red over the same run.
                base = V(VERDICT_PARSEK_FAIL, SOAK_GROWTH_SUBKIND,
                         "gating soak: a store, object count or footprint grew across cycles")
            elif verifiers.get("ledger_drift", False):
                base = V(VERDICT_PARSEK_FAIL, "ledger", "world/ledger oracle drift")
            elif verifiers.get("unmet_step", False):
                # DRIVER-VALIDITY-PASSES-WITH-UNMET-STEPS. Last, so it only ever turns a
                # would-be PASS red and never moves a richer verdict: the driver stage
                # stayed valid (a post-mission recording verb answered ERROR, i.e. it
                # acted and failed, a Parsek claim) but a driven step missed its expect.
                base = V(VERDICT_PARSEK_FAIL, UNMET_STEP_SUBKIND,
                         "a driven seam step missed its expected verdict")
            else:
                base = V(VERDICT_PASS, "", "driver valid, every verifier PASS/SKIPPED")

    ef = expected_fail or {}
    return classify_expected_fail(base, ef.get("bugId", "") or "", bool(ef.get("signature_matched", False)))


def should_retry(verdict: Verdict, attempt: int, retry_policy: str) -> bool:
    """Authority on whether to retry (design retry decision / edges 25/12/30).

    Retry iff policy is ``once``, this is attempt 1, and the verdict is a
    retryable INVALID subkind (driver/boot/tooling/analyzer-error). PARSEK-FAIL is
    NEVER retried (a defect is a defect); KILLED is not retried by default (a hang
    recurs); a terminal INVALID (admission, fixture-*, boot-crash-repeated,
    spec-invalid) is not retried.
    """
    if retry_policy != "once":
        return False
    if attempt >= 2:
        return False
    if verdict.verdict != VERDICT_INVALID:
        return False
    return verdict.subkind in RETRYABLE_INVALID_SUBKINDS


# ---------------------------------------------------------------------------
# Deterministic seam errors are not retried (operator ruling 2026-10-06: "Don't
# retry when the failure is a definite error from the seam, and keep retrying
# everything that looks like random flakiness. We can recheck failures manually.").
#
# should_retry above stays the authority on the verdict/subkind/attempt/policy
# axes; decide_retry adds ONE narrower veto behind it. A retryable INVALID is NOT
# retried when the driver step the driver stage BLAMED answered ERROR or REJECTED
# with a reason in DETERMINISTIC_SEAM_ERROR_REASONS - a reason that names a property
# of the spec text, the build, or a one-way world state the re-staged fixture and
# the same drive reproduce. Everything else (a TIMEOUT, a deferral that ran out its
# budget, not-safe-point, a kRPC / mission / autopilot fault, a boot crash, a
# tooling fault, any reason NOT named here) keeps today's retry exactly.
#
# The set is CLOSED and deliberately narrow; a reason missing from it is retried,
# which is the pre-ruling behaviour, so an omission costs one boot, never a lost
# signal. Each member must exist as a string literal in Source/Parsek/TestCommands
# (DeterministicSeamErrorSourceSyncTests). Left OUT on purpose, with the evidence
# from the 48 recorded retries (2026-09-10..10-03):
#   - every *-timeout / *-not-settled ERROR (step-timeout, placement-timeout,
#     place-gate-timeout, goeditor-not-settled, launchfromeditor-not-settled,
#     tsrecover-timeout, answer-timeout): a wait that ran out is timing by nature;
#   - recording-active (LoadGame / InvokeRewindToLaunch): 1 of 4 retries PASSED
#     (the recorder had not yet stopped);
#   - warp-locked: 3 of 3 retries PASSED (a focus-loss input lock);
#   - start-refused (StartRecording): 2 of 3 retries PASSED;
#   - the UiAction pointer / hover errors: 2 of 3 retries PASSED (window focus);
#   - no-refly-dialog: a DEFER reason only, so it reaches the harness as TIMEOUT;
#   - fixture lookups that resolve scene objects or mutable career state
#     (unknown-building, unknown-facility, unknown-kerbal, unknown-contract,
#     unknown-tree, unknown-rp, unknown-slot) and the gate families (refly-gate,
#     rewind-gate, stockscreen-*, the driver-dialog / driver-career reasons):
#     plausibly deterministic, but each reads live state a load race could change,
#     so they stay retried until a case is made for one by name.
# ---------------------------------------------------------------------------

# The seam verdicts a deterministic seam error can carry. TIMEOUT is excluded by
# construction: it is the one verdict that always means a wait ran out.
DETERMINISTIC_SEAM_ERROR_VERDICTS: Tuple[str, ...] = ("ERROR", "REJECTED")

# The driver-stage subkinds a seam step's own refusal maps to (stage_subkind_for).
# The veto applies ONLY when the run's INVALID came from the driver stage: an
# INVALID(tooling) / (analyzer-error) / (boot-crash) / (mission) run that also
# carries an unmet NON-gating post-mission step keeps its retry, because that step
# is not what failed the attempt.
DETERMINISTIC_SEAM_ERROR_STAGE_SUBKINDS: Tuple[str, ...] = (
    "driver-verdict-mismatch", "load-failed",
    "driver-gate", "driver-rewind", "driver-dialog", "driver-arg", "driver-career",
)

# The closed reason set. Grouped by WHY a retry reproduces the reply.
DETERMINISTIC_SEAM_ERROR_REASONS: Tuple[str, ...] = (
    # (1) Protocol rejects (TestCommandDispatcher stage 2 / TestCommandProtocol):
    # the seam parsed the spec-authored command LINE or looked the verb up in the
    # build's verb table. The retry writes the byte-identical line to the same DLL.
    "malformed", "missing-id", "malformed-id", "missing-cmd", "malformed-verb",
    "unknown-command", "not-implemented-v1",
    # (2) World states that are one-way or stably closed by the time the reply is
    # written. active-vessel-lost: stock's DEAD state is one-way and the guard only
    # fires on a vessel the step itself captured (TestCommandActiveVesselLoss); the
    # retry re-stages the same fixture and drives the same steps into the same
    # death (EVA-8, 2026-09-29: every retry reproduced it). not-eva: the dispatcher
    # already DEFERS until the active vessel is an EVA kerbal, so a REJECTED not-eva
    # is the executor's instant "stably-closed cause" refusal, not the settle wait
    # (that one ends TIMEOUT). not-in-flight: REJECTED only for CommitTree in a
    # SETTLED non-FLIGHT scene (RejectOutsideFlightVerbs; the dispatcher's own
    # record: 217 runs, all 10 that deferred it ended TIMEOUT, none executed).
    "active-vessel-lost", "not-eva", "not-in-flight",
    # (3) Spec-text argument refusals: the verb validated its OWN args (presence,
    # spelling, number format, closed value sets) before reading any world state.
    # The retry sends the same args.
    "missing-arg", "missing-jump-target", "missing-warp-target",
    "max-rate-invalid", "warp-ladder-invalid", "warp-detach-invalid",
    # WarpToUT `ladder=phys` outside FLIGHT: the spec put a physics-ladder warp in a
    # scene that has none; the retry reaches the same scene with the same arg.
    "physics-warp-not-in-flight",
    "allow-live-recorder-arg-invalid", "await-recorder-live-arg-invalid",
    "player-load-arg-invalid", "backup-fault-arg-invalid",
    "cadence-arg-invalid", "cadence-arg-missing",
    "category-arg-empty", "dialog-arg-invalid",
    "drivevessel-seconds-arg-invalid", "drivevessel-seconds-arg-missing",
    "drivevessel-settle-arg-conflict", "drivevessel-settle-arg-invalid",
    "drivevessel-throttle-arg-invalid", "drivevessel-throttle-arg-missing",
    "drivevessel-dock-arg-invalid", "drivevessel-dock-arg-conflict",
    "drivevessel-maxspeed-arg-invalid", "drivevessel-maxspeed-arg-unexpected",
    "drivevessel-crash-arg-invalid", "drivevessel-crash-arg-conflict",
    "crewtransfer-kerbal-arg-missing", "crewtransfer-part-arg-missing",
    "cyclevessel-direction-arg-invalid", "cyclevessel-direction-arg-missing",
    "cyclevessel-forceghost-arg-invalid",
    "placebeside-target-arg-missing", "placebeside-target-arg-conflict",
    "placebeside-target-pid-arg-invalid", "placebeside-distance-arg-missing",
    "placebeside-distance-arg-invalid",
    "edit-commit-arg-invalid",
    "edit-field-arg-missing", "edit-key-arg-missing", "expand-key-arg-missing",
    "exittospacecenter-quitwithoutsaving-arg-invalid",
    "answermergedialog-exit-arg-invalid",
    "factor-arg-invalid", "filter-arg-invalid", "find-ctrl-arg-invalid",
    "find-index-arg-invalid",
    "find-text-arg-missing", "focus-pid-arg-invalid", "focus-pid-scene-conflict",
    "goeditor-craft-arg-invalid",
    "goeditor-facility-arg-invalid", "goeditor-facility-arg-missing",
    "index-arg-invalid", "interval-arg-invalid", "isolated-arg-invalid",
    "controls-arg-invalid", "limit-arg-invalid", "maxseconds-arg-invalid",
    "shard-arg-invalid", "skins-arg-invalid", "source-arg-invalid", "tile-arg-invalid",
    "views-arg-invalid", "states-arg-invalid", "contexts-arg-invalid", "fx-arg-invalid",
    "burst-dust-runs-not-built",
    "motion-arg-invalid", "frames-arg-invalid",
    "kind-arg-invalid", "kind-arg-missing", "kscrecover-pid-arg-invalid",
    "kscrecover-pid-arg-missing", "label-arg-invalid", "label-arg-missing",
    "memoryprobe-collect-invalid",
    "loop-arg-invalid",
    "mapcamera-distance-invalid", "mapcamera-distance-out-of-range",
    "mapcamera-focus-arg-missing", "mapcamera-heading-invalid",
    "mapcamera-heading-out-of-range", "mapcamera-hold-invalid",
    "mapcamera-hold-out-of-range", "mapcamera-pitch-invalid",
    "mapcamera-pitch-out-of-range",
    "mock-arg-missing", "mode-arg-invalid", "mode-arg-missing",
    "op-arg-invalid", "op-arg-missing", "partaction-all-arg-invalid",
    "partaction-all-arg-unexpected", "partaction-button-arg-invalid",
    "partaction-button-arg-missing", "partaction-converter-arg-unexpected",
    "partaction-part-arg-missing", "partaction-pid-arg-invalid",
    "partaction-part-pid-arg-invalid", "partaction-resource-arg-missing",
    "partaction-resource-arg-unexpected",
    "partaction-expect-snapshot-arg-invalid", "partaction-snapshot-arg-unexpected",
    "partaction-expect-snapshot-needs-rec", "partaction-rec-arg-invalid",
    "partaction-tolerance-arg-invalid", "picker-arg-conflict", "picker-arg-missing",
    "pid-arg-invalid", "pointer-arg-conflict", "pointer-arg-invalid",
    "pointer-arg-missing", "popup-arg-missing",
    "readvesselresources-expect-arg-invalid",
    "readvesselresources-expect-snapshot-arg-invalid",
    "readvesselresources-expect-snapshot-needs-rec",
    "readvesselresources-pid-arg-invalid", "readvesselresources-rec-arg-invalid",
    "readvesselresources-resources-arg-invalid",
    "readvesselresources-target-arg-conflict", "readvesselresources-target-arg-missing",
    "readvesselresources-tolerance-arg-invalid", "readvesselresources-too-many-targets",
    "realspawn-rec-arg-missing",
    "recover-mergedialog-arg-invalid",
    "recover-pid-arg-invalid", "recover-pid-arg-missing", "rect-arg-invalid",
    "rect-arg-missing", "reflyrevert-choice-arg-invalid",
    "reflyrevert-choice-arg-missing", "reflyrevert-target-arg-invalid",
    "reflyrevert-target-arg-missing", "renamevessel-name-arg-invalid",
    "reverttolaunch-target-arg-invalid",
    "renamevessel-name-arg-missing", "renamevessel-pid-arg-invalid",
    "renamevessel-priority-arg-invalid", "renamevessel-priority-arg-missing",
    "renamevessel-priority-without-part",
    "route-arg-missing", "run-await-arg-invalid",
    "run-category-arg-missing", "safewritecrash-phase-arg-invalid",
    "safewritecrash-phase-arg-missing", "safewritecrash-recording-arg-missing",
    "scene-arg-invalid", "select-include-arg-invalid", "select-include-arg-missing",
    "select-key-arg-missing", "site-arg-invalid", "sort-column-arg-missing",
    "sort-dir-arg-invalid", "sort-dir-arg-missing", "spinvessel-rate-arg-invalid",
    "spinvessel-rate-arg-missing", "state-arg-invalid", "state-arg-missing",
    "state-bool-arg-not-for-key", "state-key-arg-missing", "state-value-arg-invalid",
    "state-value-arg-missing", "state-value-arg-not-for-key",
    "stockscreen-act-arg-invalid", "stockscreen-act-arg-missing",
    "stockscreen-item-arg-missing", "stockscreen-pane-arg-invalid",
    "stockscreen-screen-arg-invalid", "stockscreen-screen-arg-missing",
    "strict-arg-invalid", "supersize-arg-invalid", "tab-arg-missing",
    "target-arg-missing", "tree-arg-missing", "tsrecover-pid-arg-invalid",
    "tsrecover-pid-arg-missing", "unit-arg-invalid", "vessel-arg-invalid",
    "window-arg-missing",
)

# The result-JSON key and the rule name it carries.
RETRY_SKIPPED_KEY = "retrySkipped"
RETRY_SKIP_RULE_DETERMINISTIC_SEAM_ERROR = "deterministic-seam-error"


def seam_reason_token(msg: Optional[str]) -> str:
    """The leading reason token of a seam reply's ``msg=`` (percent-encoded on the
    wire, so ``refly-gate%20<detail>`` reads ``refly-gate``). "" when absent."""
    text = (msg or "").split("%20", 1)[0]
    return text.split(None, 1)[0] if text.strip() else ""


def blamed_driver_step(result: Dict) -> Optional[Dict]:
    """The driver step the driver stage blamed for the attempt, read from a durable
    result record, or None when no SEAM step owns the failure.

    Mirrors missionverify.compose_driver_validity over the recorded rows (pure):
      - seam-only driver: the first unmet row (``met`` is False) in record order;
      - autopilot driver (a ``phase = mission`` row): the first unmet row BEFORE the
        mission row; else an unmet mission row owns it (None - a mission is never a
        seam reply); else a met mission whose post-mission OUTCOME step was a driver
        fault (``verifiers.missionOutcome.firstUnmet`` with a ``driverSubkind``),
        returned as that row. A post-mission recording step is blamed when it is the
        first post-mission miss and the seam did not carry it out (refused, timed out,
        unanswered; ``verifiers.missionOutcome.recordingRefusal``), which precedes any
        outcome miss; a recording verb's own ERROR does not fail the driver stage.
    The returned dict carries at least ``id`` / ``cmd`` / ``verdict`` / ``msg``."""
    steps = ((result or {}).get("driver") or {}).get("steps") or []
    mission_idx = next((i for i, s in enumerate(steps)
                        if isinstance(s, dict) and s.get("phase") == "mission"), None)
    head = steps if mission_idx is None else steps[:mission_idx]
    for s in head:
        if isinstance(s, dict) and s.get("met") is False:
            return s
    if mission_idx is None:
        return None
    if steps[mission_idx].get("met") is not True:
        return None
    outcome = (((result or {}).get("verifiers") or {}).get("missionOutcome") or {})
    refusal = outcome.get("recordingRefusal")
    if isinstance(refusal, dict) and refusal.get("driverSubkind"):
        return refusal
    first = outcome.get("firstUnmet")
    if isinstance(first, dict) and first.get("driverSubkind"):
        return first
    return None


def deterministic_seam_error_retry_skip(result: Dict) -> Optional[Dict]:
    """The ``retrySkipped`` record when this attempt's failure is a deterministic seam
    error (see the section comment), else None.

    All five must hold: the attempt is INVALID with a driver-stage subkind
    (DETERMINISTIC_SEAM_ERROR_STAGE_SUBKINDS); the blamed step is a SEAM step (has a
    ``cmd``); its args carried no runtime ``${step.field}`` substitution (a captured
    value can differ on the next attempt, so the retry would NOT resend the same
    args); its seam verdict is ERROR or REJECTED; and its reply's leading reason
    token is in DETERMINISTIC_SEAM_ERROR_REASONS. Pure."""
    if not isinstance(result, dict):
        return None
    if result.get("verdict") != VERDICT_INVALID:
        return None
    if result.get("subkind") not in DETERMINISTIC_SEAM_ERROR_STAGE_SUBKINDS:
        return None
    step = blamed_driver_step(result)
    if step is None or not step.get("cmd"):
        return None
    if step.get("substitutions"):
        return None
    if step.get("verdict") not in DETERMINISTIC_SEAM_ERROR_VERDICTS:
        return None
    reason = seam_reason_token(step.get("msg"))
    if reason not in DETERMINISTIC_SEAM_ERROR_REASONS:
        return None
    return {"rule": RETRY_SKIP_RULE_DETERMINISTIC_SEAM_ERROR,
            "reason": reason, "stepId": str(step.get("id", "")),
            "verb": step.get("cmd"), "seamVerdict": step.get("verdict")}


def decide_retry(verdict: Verdict, attempt: int, retry_policy: str,
                 result: Optional[Dict]) -> Tuple[bool, Optional[Dict]]:
    """``(retry, retrySkipped)`` for one finished attempt.

    ``should_retry`` decides first and is unchanged; only when it says retry is the
    deterministic-seam-error veto consulted. The verdict and subkind are never
    touched: the veto changes the retry decision and nothing else."""
    if not should_retry(verdict, attempt, retry_policy):
        return False, None
    skip = deterministic_seam_error_retry_skip(result or {})
    if skip is not None:
        return False, skip
    return True, None


def format_retry_skip_line(scenario_id: str, skip: Dict) -> str:
    """The one harness-log line written when the veto fires."""
    return ("retry skipped scenario=%s rule=%s stepId=%s verb=%s seamVerdict=%s "
            "reason=%s (deterministic seam error; a retry would reproduce it)"
            % (scenario_id, skip.get("rule"), skip.get("stepId"), skip.get("verb"),
               skip.get("seamVerdict"), skip.get("reason")))


def resolve_terminal(attempts: Sequence[Verdict]) -> Verdict:
    """Reduce an ordered list of attempt verdicts to the terminal result.

    An attempt-1 INVALID followed by an attempt-2 PASS terminates PASS carrying a
    ``flakedThenPassed`` note (there is no FLAKE verdict; the attempt-1 INVALID
    still feeds the flake ledger numerator). Otherwise the last attempt's verdict
    is terminal.
    """
    if not attempts:
        return Verdict(VERDICT_INVALID, "no-attempts", False, "no attempts recorded")
    last = attempts[-1]
    if last.verdict == VERDICT_PASS and any(a.verdict == VERDICT_INVALID for a in attempts[:-1]):
        return Verdict(last.verdict, last.subkind, last.retryable, last.reason,
                       last.expected_fail_matched, "flakedThenPassed")
    return last


# ---------------------------------------------------------------------------
# Subprocess-scoped retry scope (M-A5.1, design note "subprocess-scoped tooling
# retry" / S14 / edges 12,30). Pure. v1 retried the WHOLE attempt (re-stage +
# re-boot KSP, ~10 min) for a retryable INVALID even when only a cheap verifier
# subprocess flaked (a wedged pwsh analyzer, a transient log-validate failure).
# This classifier lets run.py re-run JUST the wedged verifier subprocess over the
# SAME already-produced run artifacts ONCE before falling back to the whole-attempt
# retry. The re-invocation itself is the shell's (behind the Runtime seam); the
# SCOPE decision is here.
# ---------------------------------------------------------------------------

RETRY_SCOPE_NONE = "none"                    # not retryable at the verifier level
RETRY_SCOPE_SUBPROCESS = "subprocess"        # re-run THIS subprocess over the SAME artifacts, once
RETRY_SCOPE_WHOLE_ATTEMPT = "whole-attempt"  # fall back to the whole-attempt retry (fresh stage + boot)

# The verifier stages that shell out over the PRODUCED run artifacts (KSP.log / the
# produced save) and can be re-invoked WITHOUT a fresh KSP boot. Only these two shell
# scripts are subprocess-retryable in v1 (design: "re-invoke just the wedged
# analyze-recordings.ps1 / validate-ksp-log.ps1 over the already-produced save").
SUBPROCESS_RETRYABLE_STAGES: Tuple[str, ...] = ("analyzer", "logValidate")

# The verifier-stage fault subkinds a subprocess retry can address: a wedged/killed
# subprocess (``tooling`` -- a per-subprocess wall-clock timeout, S14) or an analyzer
# that RAN but emitted no terminal RED gate token (``analyzer-error`` -- the analyzer
# CRASH case, distinct from a RED=1 VERDICT). A Parsek VERDICT (analyzer RED=1 ->
# PARSEK-FAIL, or a log-contract FAIL) is NEVER in this set: it is a real signal that
# must never be re-run away (the HARD CONSTRAINT "analyzer RED is a verdict, analyzer
# CRASH is tooling").
SUBPROCESS_RETRYABLE_SUBKINDS: Tuple[str, ...] = ("tooling", "analyzer-error")


def classify_retry_scope(stage: str, is_tooling_fault: bool, subkind: str) -> str:
    """Decide the retry SCOPE for one verifier-stage outcome (M-A5.1).

    ``is_tooling_fault`` is the caller's assertion that this outcome is a TOOLING
    fault (a wedged/crashed subprocess), NOT a Parsek verdict -- the load-bearing
    guard: a Parsek verdict (analyzer RED=1 -> PARSEK-FAIL, a log-contract FAIL)
    passes ``is_tooling_fault=False`` and gets RETRY_SCOPE_NONE, so a real defect is
    never re-run away (regression: a subprocess retry silently flipping a RED to green
    on a nondeterministic analyzer). Given a genuine tooling fault:

    - a subprocess-retryable stage (``analyzer`` / ``logValidate``) with a
      subprocess-retryable subkind (``tooling`` / ``analyzer-error``) -> SUBPROCESS:
      re-run that subprocess over the SAME artifacts once (no fresh boot);
    - any other tooling fault (a stage that cannot be re-run over the same artifacts,
      e.g. the ledger-oracle careerSave read, or a non-retryable subkind) ->
      WHOLE_ATTEMPT: the existing whole-attempt retry path is unchanged for it.

    The subprocess retry is a REFINEMENT in front of the whole-attempt retry, never a
    replacement: a SUBPROCESS retry that still faults falls through to WHOLE_ATTEMPT
    via the unchanged classify_verdict / should_retry taxonomy (this function does not
    decide that fall-through; the caller re-runs once, then lets the second outcome
    flow through the normal INVALID path).
    """
    if not is_tooling_fault:
        return RETRY_SCOPE_NONE
    if stage in SUBPROCESS_RETRYABLE_STAGES and subkind in SUBPROCESS_RETRYABLE_SUBKINDS:
        return RETRY_SCOPE_SUBPROCESS
    return RETRY_SCOPE_WHOLE_ATTEMPT


# ---------------------------------------------------------------------------
# Mission step classification + venv admission (design M-B1 "hlib additions").
# Pure; feeds the EXISTING driver-validity stage. run.py maps the mission
# subprocess's verdict through classify_mission_step and admits the mission venv
# via venv_admission at the pre-launch ADMIT phase (alongside instance admission).
# ---------------------------------------------------------------------------

# Mission verdict -> INVALID subkind map (design Failure taxonomy mapping table).
# MISSION-OK has NO subkind (it is the met signal). All four failure subkinds are
# RETRYABLE (they are in RETRYABLE_INVALID_SUBKINDS); venv drift is handled
# separately by venv_admission and maps to the TERMINAL tooling-venv.
MISSION_VERDICT_SUBKINDS: Dict[str, str] = {
    MISSION_VERDICT_CONNECT_TIMEOUT: "tooling-krpc",
    MISSION_VERDICT_ASSERT_FAIL: "mission",
    MISSION_VERDICT_FLAKE: "autopilot-flake",
    MISSION_VERDICT_ERROR: "tooling-mission",
}

# The terminal (non-retryable) venv-admission subkind (design edge 4). Deliberately
# ABSENT from RETRYABLE_INVALID_SUBKINDS: should_retry therefore never retries it.
VENV_INVALID_SUBKIND = "tooling-venv"


def classify_mission_step(mission_verdict: Optional[str]) -> Tuple[bool, str]:
    """Map a mission subprocess verdict to ``(met, INVALID subkind)`` (design table).

    ``MISSION-OK`` -> ``(True, "")``: the mission step is MET; run.py proceeds into
    the seam teardown and the FULL verifier chain runs. That verifier chain is
    ORTHOGONAL to this gate -- a MISSION-OK flight that Parsek then mis-records is
    still PARSEK-FAIL, decided by ``classify_verdict`` over the produced save, NOT
    here (the mission-validity gate only answers "did we get a valid flight to test
    against"). Each non-OK verdict -> ``(False, subkind)``: CONNECT-TIMEOUT ->
    ``tooling-krpc``, ASSERT-FAIL -> ``mission``, FLAKE -> ``autopilot-flake``,
    ERROR -> ``tooling-mission``; all four are retryable-once. A None / unknown
    verdict FAILS CLOSED to ``(False, "tooling-mission")`` -- the design's
    missing-result fallback (edge 12): a mission that never wrote a readable verdict
    is a tooling INVALID, never a silent met.
    """
    if mission_verdict == MISSION_VERDICT_OK:
        return True, ""
    subkind = MISSION_VERDICT_SUBKINDS.get(mission_verdict or "")
    if subkind is None:
        return False, "tooling-mission"
    return False, subkind


# ---------------------------------------------------------------------------
# The unmet-mission tail (design "The unmet-mission tail"). Pure.
# ---------------------------------------------------------------------------


def step_id_for_index(index: int) -> str:
    """The harness-assigned monotonic seam id for a zero-based step index.

    ONE definition shared by the drive loop and the tail planner, so a planned
    skip row and the line the drive loop would have written carry the same id.
    Ids are index-derived, never sequence-derived: skipping a step does NOT
    renumber the ones after it, so a result row still points at the spec's step.
    """
    return "%04d" % (index + 1)


def seam_verb_tail_role(verb: str) -> str:
    """The TAIL ROLE of a seam verb (cleanup / inert / world-mutating).

    An UNKNOWN verb FAILS SAFE to ``world-mutating``: an unclassified verb is
    presumed to do something, so the unmet tail skips it rather than driving a
    verb nobody has reasoned about. The companion unit cell asserts every
    IMPLEMENTED_SEAM_VERBS entry has an explicit row, so this fallback covers a
    typo or an unreleased verb, never a shipped one.
    """
    return SEAM_VERB_TAIL_ROLE.get(verb, TAIL_ROLE_WORLD_MUTATING)


def spec_skips_tail_on_unmet_mission(spec: Dict) -> bool:
    """Read ``[driver].skipTailOnUnmetMission``, defaulting to the SAFE True.

    Absent / non-bool -> the default (validate_spec is the place that reds a
    non-bool; this reader never has to guess what a string "false" meant)."""
    driver = (spec or {}).get("driver", {}) or {}
    value = driver.get(SKIP_TAIL_ON_UNMET_MISSION_KEY)
    if isinstance(value, bool):
        return value
    return SKIP_TAIL_ON_UNMET_MISSION_DEFAULT


@dataclass(frozen=True)
class TailStepDisposition:
    index: int          # zero-based index into driver.steps
    step_id: str        # the id the drive loop assigns that index
    cmd: str            # "" for a mission-kind step (never reachable in a tail)
    role: str           # one of TAIL_ROLES
    run: bool           # True = still driven, False = skipped


@dataclass(frozen=True)
class UnmetTailPlan:
    skip_enabled: bool
    dispositions: Tuple[TailStepDisposition, ...]
    run_indices: Tuple[int, ...]
    skipped_indices: Tuple[int, ...]
    summary: str


# Why a tail step was not driven, carried as ``reason`` on every
# ``driver.skippedTailSteps`` row. ``mission-unmet``: the mission step came back
# UNMET (plan_unmet_mission_tail). ``step-unmet``: a SEAM step missed its ``expect``
# in a way that already made the attempt a terminal driver-stage INVALID
# (plan_unmet_step_tail; the decision is missionverify.drive_stop_subkind).
TAIL_SKIP_REASON_MISSION_UNMET = "mission-unmet"
TAIL_SKIP_REASON_STEP_UNMET = "step-unmet"


def plan_unmet_mission_tail(steps: Sequence[Dict], mission_index: int,
                            skip_tail: bool = SKIP_TAIL_ON_UNMET_MISSION_DEFAULT
                            ) -> UnmetTailPlan:
    """Decide which post-mission seam steps still run after an UNMET mission step.

    Motivating incident (EVA-4-atmo-chute flight 1, 2026-07-24): the mission
    ASSERT-FAILed with ``eva-window-missed`` (the pod was descending at -295 m/s,
    never inside the EVA envelope) and the harness drove the tail anyway, EVAing a
    kerbal out of a pod at terminal velocity ~356 m above the ground. That tail was
    harmless while every post-mission tail was StopRecording / CommitTree /
    FlushAndQuit; it stopped being harmless the moment a tail contained IRREVERSIBLE
    IN-WORLD actions.

    The rule: after an unmet mission, drive the CLEANUP steps only (``role ==
    cleanup``), skip everything else. Steps at or before ``mission_index`` are NOT
    part of the tail and never appear in the plan -- they already ran, and the
    pre-mission steps are what gate driver validity.

    Skipping costs the run NOTHING it could have used: an unmet mission is already
    a terminal-for-this-attempt driver-INVALID at ``classify_verdict``'s "driver stage
    failed" branch, which precedes EVERY save-reading verifier in that chain, so the
    analyzer (triage-only),
    logValidate / testResults / anomalySweep / expectations (SKIPPED on
    ``not driver_valid``), the save-parse row (SKIPPED, reason driver-invalid,
    facets recorded triage-only) and the ledger oracle (SKIPPED, reason
    driver-invalid) contribute nothing to the verdict on this path whether or
    not the tail ran.
    What skipping buys: no in-world action the scenario's own design says cannot
    happen, no deferral budget burned per failed attempt (EvaExit 120s +
    EvaChuteDeploy 420s, doubled under retry-once), and a collected save / log that
    carries only what the flight actually did.

    ``skip_tail=False`` (spec opt-out) returns the legacy plan: every tail step
    runs, ``skipped_indices`` empty. The dispositions are still computed so the
    harness can log WHAT it is about to drive.
    """
    dispositions: List[TailStepDisposition] = []
    run_indices: List[int] = []
    skipped_indices: List[int] = []
    for i in range(mission_index + 1, len(steps)):
        step = steps[i] or {}
        if step.get("phase") == "mission":
            # A second mission-kind step is rejected by validate_spec ("exactly one"),
            # so this is unreachable for an admitted spec; classify it world-mutating
            # (it flies a vessel) rather than silently treating it as runnable.
            cmd, role = "", TAIL_ROLE_WORLD_MUTATING
        else:
            cmd = str(step.get("cmd", ""))
            role = seam_verb_tail_role(cmd)
        run = (not skip_tail) or role == TAIL_ROLE_CLEANUP
        dispositions.append(TailStepDisposition(i, step_id_for_index(i), cmd, role, run))
        (run_indices if run else skipped_indices).append(i)

    if not skip_tail:
        summary = ("skipTailOnUnmetMission=false: driving the FULL %d-step tail "
                   "despite the unmet mission" % len(dispositions))
    elif not dispositions:
        summary = "no post-mission tail steps"
    elif not skipped_indices:
        summary = "tail is cleanup-only (%d step(s)); nothing to skip" % len(run_indices)
    else:
        summary = ("skipping %d of %d tail step(s) [%s]; driving cleanup [%s]"
                   % (len(skipped_indices), len(dispositions),
                      ", ".join("%s:%s(%s)" % (d.step_id, d.cmd or "mission", d.role)
                                for d in dispositions if not d.run),
                      ", ".join("%s:%s" % (d.step_id, d.cmd)
                                for d in dispositions if d.run) or "none"))
    return UnmetTailPlan(bool(skip_tail), tuple(dispositions),
                         tuple(run_indices), tuple(skipped_indices), summary)


def plan_unmet_step_tail(steps: Sequence[Dict], unmet_index: int) -> UnmetTailPlan:
    """Decide which steps still run after the seam step at ``unmet_index`` missed its
    ``expect`` and thereby made the attempt a terminal driver-stage INVALID
    (todo SEAM-DRIVER-KEEPS-DRIVING-AFTER-A-REFUSED-STEP).

    Motivating incident (IR-2, 2026-10-24 ``_0934`` / ``_0946_a2``): ``LaunchFromEditor``
    came back REJECTED and the harness drove the remaining 20 steps from the editor
    anyway; every scene-gated verb deferred to its own timeout, about 711 s per
    attempt for a verdict known at step 11.

    Same rule as the unmet-mission tail: drive the CLEANUP verbs only (so
    ``FlushAndQuit`` still brings KSP down cleanly and the attempt is never turned
    into a KILLED, which would outrank and mask the step's own subkind), skip the
    rest. A later mission-kind step is skipped too (world-mutating: it flies a
    vessel), so a refused pre-mission step spends no mission budget. Nothing the
    skip drops could move the verdict: the caller only plans this tail once the
    driven prefix is already driver-INVALID, which outranks every save-reading
    verifier. There is no spec opt-out; the steps after a refused one only show the
    cascade."""
    plan = plan_unmet_mission_tail(steps, unmet_index, skip_tail=True)
    if not plan.dispositions:
        summary = "no steps after the unmet step"
    elif not plan.skipped_indices:
        summary = "the rest is cleanup-only (%d step(s)); nothing to skip" % len(plan.run_indices)
    else:
        summary = ("skipping %d of %d remaining step(s) [%s]; driving cleanup [%s]"
                   % (len(plan.skipped_indices), len(plan.dispositions),
                      ", ".join("%s:%s(%s)" % (d.step_id, d.cmd or "mission", d.role)
                                for d in plan.dispositions if not d.run),
                      ", ".join("%s:%s" % (d.step_id, d.cmd)
                                for d in plan.dispositions if d.run) or "none"))
    return UnmetTailPlan(plan.skip_enabled, plan.dispositions, plan.run_indices,
                         plan.skipped_indices, summary)


# ---------------------------------------------------------------------------
# ROUTE-1 MID-MISSION SEAM WRITES (HARNESS-MIDMISSION-COMMIT-BYPASS, found
# 2026-07-28 by the retrospective review of PRs #1345-#1363).
#
# WHAT THE TAIL GATE ABOVE DOES NOT COVER. `plan_unmet_mission_tail` gates
# `driver.steps` -- the steps run.py itself writes into the seam channel. The
# route-1 bridge is a SECOND path to the same verbs: `mission_runner` writes
# `id=<reserved> cmd=CommitTree` (and, through the generalized sibling,
# `id=<reserved>.<tag> cmd=<verb> ...`) into the SAME channel from inside the
# mission subprocess, mid-flight, BEFORE the mission's verdict exists. A mission
# that commits mid-flight and THEN returns UNMET has therefore landed a
# world-mutating write the tail gate never saw.
#
# WHAT THIS IS, AND DELIBERATELY IS NOT. REPORT-ONLY. It counts those writes and
# classifies them through `seam_verb_tail_role` -- the same FUNCTION the tail gate
# calls, not merely the table it reads, so the two paths share the unknown-verb
# fallback as well as the rows and are genuinely measured on one scale. It moves NO
# verdict and gates NOTHING -- the M-C2 save-parse discipline (measure report-only
# first, arm from evidence later) applied to a hole nobody has yet fallen into.
#
# WHY REPORT-ONLY IS THE PROPORTIONATE ANSWER TODAY, stated so a future reader can
# check the reasoning rather than inherit it:
#   1. NO COMMITTED MISSION HAS BEEN OBSERVED TO HIT IT. The only emitters of a
#      mid-mission CommitTree are the B-DOCK / orbit-commit machines, on their
#      SUCCESS path. Note this is an observation, not a structural guarantee:
#      `mission_runner._perform_seam_commit` appends the line and THEN polls, so a
#      commit that times out (or any later assertion failure) leaves the write in
#      the channel with an unmet mission -- exactly the `exposed` shape.
#   2. THE STATE DOES NOT LEAK. `run.py::stage_fixture` rmtree's and re-copies the
#      save template at the start of EVERY attempt, so a junk mid-mission commit
#      dies with the run save. The exposure is within-run, not across runs.
#   3. THE RUN IS ALREADY INVALID. An unmet mission is terminal driver-INVALID at
#      `classify_verdict`'s "driver stage failed" branch, which precedes every
#      save-reading verifier -- so a gate here would mostly rename an outcome that
#      is already failing.
# What was genuinely missing is that the fact was INVISIBLE: nothing in the result
# record said a mid-mission world-mutating write had fired at all. That is what
# this closes. If a future forge/mission ever does mid-commit and then fail, the
# evidence for arming a real gate will be sitting in its result JSON.
# ---------------------------------------------------------------------------

@dataclass(frozen=True)
class MidMissionSeamWrites:
    """What the mission subprocess wrote into the seam channel on its own account."""
    total: int
    world_mutating: int
    verbs: Tuple[str, ...]          # distinct verbs, sorted; EMPTY if no line carried a
                                    # NON-EMPTY cmd= (a bare `cmd=` counts as none)
    exposed: bool                   # a world-mutating write + an UNMET mission
    summary: str


def parse_mid_mission_seam_writes(channel_text: str, reserved_id: str,
                                  mission_met: bool) -> MidMissionSeamWrites:
    """Count the route-1 writes in a seam command channel. Pure; text in, counts out.

    A line is the MISSION's (not the driver's) exactly when its id is the reserved
    id handed to the mission subprocess, or a `<reserved>.<tag>` sub-id of it. The
    driver's own steps use index-derived ids (`step_id_for_index`), and the mission
    step -- which consumes an index but writes nothing itself -- is what donates
    the reserved id, so the two families cannot collide.

    Unparseable and id-less lines are IGNORED rather than guessed at: this is a
    report-only instrument, and a parser that invented attribution would be worse
    than one that under-reports.

    An UNKNOWN verb is classified through ``seam_verb_tail_role`` -- the same
    FUNCTION the unmet tail gate calls, not a bare lookup in the table it reads.
    That distinction is the whole point: the function FAILS SAFE to world-mutating,
    and a bare ``.get()`` here failed OPEN, so the two paths disagreed about exactly
    the case the "one scale" claim is meant to cover -- a verb nobody has reasoned
    about. Failing open in a RISK instrument is the wrong direction: it would report
    ``worldMutating=0, exposed=False`` for a write the tail gate would have refused
    to drive. Latent today (every mission-emitted verb has an explicit row, and a
    unit cell keeps the table total over IMPLEMENTED_SEAM_VERBS), but the mission
    side takes an arbitrary verb string, so it is one new verb away from mattering.

    ONE ACKNOWLEDGED DIVERGENCE, stated rather than glossed: for the EMPTY verb the two
    paths differ on purpose. ``plan_unmet_mission_tail`` hands ``seam_verb_tail_role``
    a declared step's ``cmd`` and gets world-mutating for ``""``, which is right there
    -- a spec step with no verb is malformed and must not be driven. Here an empty
    ``cmd`` is a LINE we could not parse, not a verb nobody has reasoned about, and
    counting it as world-mutating would invent attribution rather than fail safe. Same
    table, same function, deliberately different treatment of the one input that means
    something different on each side.
    """
    reserved = str(reserved_id or "")
    total = 0
    world_mutating = 0
    verbs: List[str] = []
    world_mutating_verbs: List[str] = []
    if reserved:
        for raw in (channel_text or "").splitlines():
            line = raw.strip()
            if not line:
                continue
            fields = {}
            for token in line.split():
                key, sep, value = token.partition("=")
                if sep and key not in fields:
                    fields[key] = value
            line_id = fields.get("id", "")
            if line_id != reserved and not line_id.startswith(reserved + "."):
                continue
            total += 1
            verb = fields.get("cmd", "")
            if not verb:
                # No verb: either no `cmd=` key, or a bare `cmd=` with an empty value.
                # Both are lines we could not parse, so both land here. Counted in `total` (a line under the
                # mission's id IS a mission write) but NOT claimed world-mutating -- that would
                # be inventing attribution, which this parser deliberately refuses to do. The
                # fail-safe below is for an unknown VERB, which is a different thing from an
                # unparsed line: there, a name exists and we simply have no row for it.
                continue
            if verb not in verbs:
                verbs.append(verb)
            if seam_verb_tail_role(verb) == TAIL_ROLE_WORLD_MUTATING:
                world_mutating += 1
                if verb not in world_mutating_verbs:
                    world_mutating_verbs.append(verb)

    exposed = world_mutating > 0 and not mission_met
    # "no cmd", not "unknown": an unrecognised verb now renders BY NAME (it fails safe
    # and is listed), so this placeholder can only mean "no line carried a verb at all".
    all_verbs = ", ".join(sorted(verbs)) or "no cmd"
    if not total:
        summary = "no route-1 mid-mission seam writes"
    elif exposed:
        # Name the WORLD-MUTATING verbs here, not every verb seen: this is the line an
        # operator reads when deciding whether to arm a gate, and listing the cleanup /
        # inert verbs alongside a world-mutating COUNT overstated the blast radius
        # ("1 world-mutating ... [CommitTree, RecordingState, StopRecording]").
        summary = ("REPORT-ONLY: %d world-mutating mid-mission seam write(s) [%s] fired "
                   "BEFORE the mission returned UNMET; the unmet-mission tail gate covers "
                   "driver.steps only and never saw them (all verbs: [%s])"
                   % (world_mutating, ", ".join(sorted(world_mutating_verbs)) or "no cmd",
                      all_verbs))
    else:
        # NOT necessarily "mission met": this branch is also every write whose verbs are all
        # cleanup/inert on an UNMET mission (StopRecording and RecordingState are both real
        # mission-emitted verbs). Saying "mission met" there put a false statement in the one
        # operator-facing line the instrument exists to produce.
        summary = ("%d route-1 mid-mission seam write(s) [%s], %d world-mutating; mission %s"
                   % (total, all_verbs, world_mutating, "met" if mission_met else "UNMET"))
    return MidMissionSeamWrites(total, world_mutating, tuple(sorted(verbs)), exposed, summary)


def venv_admission(stamp: Optional[Dict], requirements: Optional[Dict]) -> Tuple[bool, str]:
    """Admit (or refuse) the mission venv before any KSP launch (design edge 4).

    Mirrors ``admit_instance`` for the mission venv: run at the pre-launch ADMIT
    phase. The venv is admitted only when its ``.venv-stamp.json`` records a pin set
    that MATCHES the committed ``requirements.txt`` pins; a MISSING stamp (never
    bootstrapped) or a DRIFTED pin (requirements changed without a re-bootstrap) is
    refused. A refusal ALWAYS carries the TERMINAL, non-retryable ``tooling-venv``
    subkind (absent from RETRYABLE_INVALID_SUBKINDS, so ``should_retry`` never
    retries it): a retry cannot re-bootstrap a venv, and a stale / absent kRPC
    client must never silently certify a flight.

    PURE / SHELL split: the caller reads the stamp JSON and parses
    ``requirements.txt`` (I/O); both arrive here already parsed. ``stamp`` is
    None / empty when the stamp file is absent. ``requirements`` maps distribution
    name -> pinned version (e.g. ``{"krpc": "0.5.4", "protobuf": "4.21.0"}``); the
    stamp's frozen resolved pins live under ``stamp["pins"]`` (same shape). Only the
    COMMITTED requirements are enforced -- an extra pin in the stamp not yet promoted
    into ``requirements`` (the PROVISIONAL protobuf line before the first verified
    bootstrap) is tolerated, so the venv is not falsely refused pre-promotion.
    """
    if not stamp:
        return False, VENV_INVALID_SUBKIND
    reqs = requirements or {}
    stamp_pins = stamp.get("pins", {}) or {}
    for dist, want in reqs.items():
        if str(stamp_pins.get(dist)) != str(want):
            return False, VENV_INVALID_SUBKIND
    return True, ""


# ---------------------------------------------------------------------------
# Run id (design Result record). Pure.
#
# results/<runId>.json and EVERY sibling artifact -- <runId>_shots/ (holding the
# collected KSP.log), <runId>_contact.html, <runId>_mission.json,
# <runId>_mission.stdout.log, <runId>.manifest.json, <runId>.seed -- are keyed by
# the run id ALONE, and the id stamps only the MINUTE. So two runs of one
# scenario started inside the same minute used to land on one id, and the second
# silently overwrote the first's evidence.
#
# Observed 2026-08-01: two H23-tracking-station flights 52 seconds apart left two
# per-invocation harness logs (those ARE second-granular) but ONE result JSON and
# ONE _shots dir. The first flight's clean verdict and its collected KSP.log were
# gone, nothing warned, and a reader of results/ could not tell two runs happened
# -- exactly the silent evidence loss the contact sheet exists to prevent.
#
# The id is now resolved against what results/ ALREADY holds: a claimed base id
# takes a `_run<N>` run-instance suffix instead of overwriting. The suffix sits
# BEFORE the `_a<N>` attempt suffix, so the attempts of one run stay grouped under
# one stem and `_a<N>` stays TERMINAL (status.split_run_id parses it there).
# `_run<N>` and `_a<N>` are different axes and must not be conflated: `_a<N>` is
# the retry policy re-flying ONE run, `_run<N>` is a SEPARATE run that would have
# collided.
# ---------------------------------------------------------------------------

# The runId's UTC timestamp granularity. Deliberately still the MINUTE: the
# collision guard below, not a finer stamp, is what makes an overwrite
# impossible, and the minute stamp is what status.py's run-id parse and every
# committed doc example already read.
RUN_ID_TIMESTAMP_FORMAT = "%Y-%m-%d_%H%M"

# Every results/ filename shape a run claims, MOST-SPECIFIC FIRST -- ".json" must
# be tried LAST or it would strip "<runId>_mission.json" to "<runId>_mission".
# An entry matching none of these (summary.txt, index.html, *_harness.log,
# .pending, *.tmp) belongs to no run and is ignored.
RUN_ID_ARTIFACT_SUFFIXES: Tuple[str, ...] = (
    "_mission.stdout.log",
    "_mission.json",
    ".manifest.json",
    "_status.json",
    "_contact.html",
    "_shots",
    ".claim",
    ".seed",
    ".json",
)

# The zero-cost stake a run drops the instant it resolves its id, closing the
# window between resolving and writing the first real artifact (run.py's
# `_try_claim_run_id`). Two CONCURRENT run.py invocations of one scenario both
# resolve before either writes -- the per-instance run lock does not help, since
# the refused one writes its INVALID(instance-locked) record immediately while
# the winner is still flying -- so without an exclusive-create stake they would
# both land on the same base id.
RUN_ID_CLAIM_SUFFIX = ".claim"


def format_run_id(stamp: str, scenario_id: str, attempt: int = 1,
                  ordinal: int = 1) -> str:
    """``<stamp>_<scenarioId>[_run<ordinal>][_a<attempt>]``.

    Ordinal 1 / attempt 1 add nothing, so the ordinary run id is unchanged from
    before the collision guard existed.
    """
    run_id = "%s_%s" % (stamp, scenario_id)
    if ordinal > 1:
        run_id += "_run%d" % ordinal
    if attempt > 1:
        run_id += "_a%d" % attempt
    return run_id


def claimed_run_ids(names: Iterable[str]) -> Set[str]:
    """The run ids a results-dir listing already holds artifacts for.

    Takes the raw directory entry names (files AND the ``_shots`` dirs) so the
    caller does no stat-ing, and returns every id that owns at least one of
    ``RUN_ID_ARTIFACT_SUFFIXES``. A run whose result JSON is missing but whose
    ``_shots`` dir survived still counts as claimed -- the point is to never
    write over ANY surviving artifact of an earlier run.
    """
    claimed: Set[str] = set()
    for name in names or ():
        for suffix in RUN_ID_ARTIFACT_SUFFIXES:
            if name.endswith(suffix) and len(name) > len(suffix):
                claimed.add(name[:-len(suffix)])
                break
    return claimed


@dataclass(frozen=True)
class RunIdResolution:
    run_id: str
    # The run-instance ordinal that produced ``run_id`` (1 = no suffix).
    ordinal: int
    # The already-claimed ids this resolution stepped over, in the order tried.
    # Non-empty means a collision happened and the caller must SAY SO.
    collided_with: Tuple[str, ...]

    @property
    def collided(self) -> bool:
        return bool(self.collided_with)


def resolve_run_id(stamp: str, scenario_id: str, claimed: Iterable[str],
                   attempt: int = 1, min_ordinal: int = 1) -> RunIdResolution:
    """The first run id at or above ``min_ordinal`` that ``claimed`` does not
    already hold, plus the claimed ids it stepped over.

    ``min_ordinal`` carries a run-instance ordinal already resolved for attempt 1
    into the later attempts of the SAME run, so those attempts share one stem
    (``..._run2`` / ``..._run2_a2``) instead of drifting apart.

    Terminates without an arbitrary cap: ``claimed`` is finite, so at most
    ``len(claimed) + 1`` ordinals can be occupied. A cap would have to either
    raise (losing a verdict, which the design forbids) or overwrite (the bug),
    and neither is acceptable.
    """
    taken = frozenset(claimed or ())
    collided: List[str] = []
    ordinal = max(1, int(min_ordinal))
    while True:
        candidate = format_run_id(stamp, scenario_id, attempt, ordinal)
        if candidate not in taken:
            return RunIdResolution(candidate, ordinal, tuple(collided))
        collided.append(candidate)
        ordinal += 1


# ---------------------------------------------------------------------------
# Result record serialization + schema gate (design Result record). Pure.
# ---------------------------------------------------------------------------


def check_schema(obj: Dict, expected: int = SCHEMA_VERSION) -> Tuple[bool, str]:
    """Gate a persisted artifact's top-level ``schema`` (design Backward Compat).

    A future schema is REFUSED with a clear message (not mis-parsed): a schema
    bump must make the harness refuse an old/new artifact rather than silently
    mis-admit it. Returns (ok, message).
    """
    got = (obj or {}).get("schema")
    if got == expected:
        return True, "schema %d ok" % expected
    if isinstance(got, int) and got > expected:
        return False, "schema %d newer than supported %d; refusing" % (got, expected)
    return False, "schema %r != expected %d" % (got, expected)


def serialize_result(result: Dict) -> str:
    """Serialize a result record deterministically (stable key order, no volatile
    absolute paths in the compared fields, floats via repr through json).

    Byte-identical output for identical inputs, so results diff cleanly and the
    coverage tool parses them without guessing (design determinism test). Uses
    ``\\n`` line endings explicitly so a record written on Windows and Linux is
    byte-identical.
    """
    text = json.dumps(result, sort_keys=True, indent=2, ensure_ascii=True)
    return text.replace("\r\n", "\n") + "\n"


def deserialize_result(text: str) -> Dict:
    """Parse a serialized result record back to a dict (round-trip partner of
    ``serialize_result``)."""
    return json.loads(text)


# ---------------------------------------------------------------------------
# Coverage computation (design Coverage + flake generation / compute_coverage).
# ---------------------------------------------------------------------------

# Result verdicts that count as a GREEN for coverage (design: PASS or
# EXPECTED-FAIL for a scenario that covers the value).
GREEN_VERDICTS: Tuple[str, ...] = (VERDICT_PASS, VERDICT_EXPECTED_FAIL)


def _result_utc(result: Dict) -> str:
    """The comparable UTC timestamp of a result (endedUtc preferred, else
    startedUtc, else empty). UTC ISO-8601 string compare is immune to tz/DST
    (design edge 26)."""
    return str(result.get("endedUtc") or result.get("startedUtc") or "")


@dataclass(frozen=True)
class CoverageValue:
    dimension: str
    value: str
    covered_by: Tuple[str, ...]
    last_green: Optional[str]
    status: str  # "" | "UNCOVERED" | "EXPECTED-FAIL:<bugId>"


@dataclass(frozen=True)
class CoverageReport:
    values: Tuple[CoverageValue, ...]
    uncovered: Tuple[str, ...]           # "<D>/<value>" tokens
    expected_fail_table: Dict            # bugId -> [(scenarioId, latestVerdict)]
    rollup: Dict


def _registry_pairs(registry: Dict) -> List[Tuple[str, str]]:
    pairs: List[Tuple[str, str]] = []
    for dim in sorted(k for k in registry if k != "schema"):
        vals = _registry_values(registry, dim)
        if vals is None:
            continue
        for v in vals:
            pairs.append((dim, v))
    return pairs


def _latest_result_by_scenario(results: Sequence[Dict]) -> Dict[str, Dict]:
    latest: Dict[str, Dict] = {}
    for r in results:
        sid = r.get("scenarioId")
        if sid is None:
            continue
        prev = latest.get(sid)
        if prev is None or _result_utc(r) >= _result_utc(prev):
            latest[sid] = r
    return latest


def compute_coverage(specs: Sequence[Dict], results: Sequence[Dict], registry: Dict) -> CoverageReport:
    """Map every registry ``(dimension, value)`` to its covering scenarios + last
    green run, plus the uncovered list, the expected-fail table, and a rollup.

    A value's ``last_green`` is the newest result (UTC string compare) whose
    verdict is PASS or EXPECTED-FAIL for a scenario that covers it; a value with
    zero covering scenarios is UNCOVERED; a value covered ONLY by expected-fail
    scenarios is tagged EXPECTED-FAIL:<bugId>. Deterministic given the inputs
    (sorted iteration), so coverage diffs are readable (design stability test):
    a red run must never count as coverage (false "exhaustive" signal), and a
    genuinely covered value must never show uncovered.
    """
    # scenario id -> its expectedFail bugId (from the spec)
    spec_bug: Dict[str, str] = {}
    covered_by: Dict[Tuple[str, str], List[str]] = {}
    for spec in specs:
        sid = spec.get("id")
        if sid is None:
            continue
        spec_bug[sid] = (spec.get("expectedFail", {}) or {}).get("bugId", "") or ""
        dims = spec.get("dimensionsCovered", {}) or {}
        for dim, values in dims.items():
            for v in values or []:
                covered_by.setdefault((dim, v), []).append(sid)

    # newest green result per scenario id
    green_utc: Dict[str, str] = {}
    for r in results:
        if r.get("verdict") in GREEN_VERDICTS:
            sid = r.get("scenarioId")
            u = _result_utc(r)
            if sid is not None and (sid not in green_utc or u >= green_utc[sid]):
                green_utc[sid] = u

    values: List[CoverageValue] = []
    uncovered: List[str] = []
    covered_count = 0
    ef_value_count = 0
    for dim, val in _registry_pairs(registry):
        scenarios = sorted(covered_by.get((dim, val), []))
        last_green: Optional[str] = None
        for sid in scenarios:
            u = green_utc.get(sid)
            if u and (last_green is None or u > last_green):
                last_green = u
        if not scenarios:
            status = "UNCOVERED"
            uncovered.append("%s/%s" % (dim, val))
        elif all(spec_bug.get(sid) for sid in scenarios):
            # covered only by expected-fail scenarios
            bug = next((spec_bug[sid] for sid in scenarios if spec_bug.get(sid)), "")
            status = "EXPECTED-FAIL:%s" % bug
            ef_value_count += 1
            covered_count += 1
        else:
            status = ""
            covered_count += 1
        values.append(CoverageValue(dim, val, tuple(scenarios), last_green, status))

    # expected-fail table: bugId -> [(scenarioId, latestVerdict)]
    latest = _latest_result_by_scenario(results)
    ef_table: Dict[str, List[Tuple[str, str]]] = {}
    for sid, bug in sorted(spec_bug.items()):
        if not bug:
            continue
        latest_verdict = (latest.get(sid, {}) or {}).get("verdict", "never")
        ef_table.setdefault(bug, []).append((sid, latest_verdict))

    rollup = {
        "values": len(values),
        "covered": covered_count,
        "uncovered": len(uncovered),
        "expectedFailValues": ef_value_count,
        "xpass": sum(1 for sid in spec_bug if spec_bug[sid]
                     and (latest.get(sid, {}) or {}).get("verdict") == VERDICT_XPASS),
    }
    return CoverageReport(tuple(values), tuple(uncovered), ef_table, rollup)


def coverage_to_json_obj(report: CoverageReport) -> Dict:
    """Deterministic JSON-serializable projection of a CoverageReport (stable key
    order via json.dumps sort_keys; design coverage stability test)."""
    return {
        "schema": SCHEMA_VERSION,
        "rollup": report.rollup,
        "values": [
            {
                "dimension": cv.dimension,
                "value": cv.value,
                "coveredBy": list(cv.covered_by),
                "lastGreen": cv.last_green,
                "status": cv.status,
            }
            for cv in report.values
        ],
        "uncovered": list(report.uncovered),
        "expectedFail": {bug: [list(t) for t in rows]
                         for bug, rows in report.expected_fail_table.items()},
    }


def coverage_to_txt(report: CoverageReport) -> str:
    """Grep-friendly coverage report, one line per value (design):
    ``<D> <value> coveredBy=<n> lastGreen=<utc|never> [UNCOVERED|EXPECTED-FAIL:<bugId>]``."""
    lines: List[str] = []
    for cv in report.values:
        tag = (" " + cv.status) if cv.status else ""
        lines.append("%s %s coveredBy=%d lastGreen=%s%s" % (
            cv.dimension, cv.value, len(cv.covered_by),
            cv.last_green if cv.last_green else "never", tag))
    return "\n".join(lines) + ("\n" if lines else "")


# ---------------------------------------------------------------------------
# Flake computation + quarantine (design Coverage + flake generation / N4). Pure.
# ---------------------------------------------------------------------------

from datetime import datetime, timedelta  # noqa: E402

QUARANTINE_RATE = 0.20
FLAKE_WINDOW_DAYS = 7

# Attempt outcomes that count toward the flake (quarantine) rate: KILLED counts
# too (N4) -- a scenario that keeps timing out is as unusable in nightly as one
# that keeps going INVALID.
FLAKE_NUMERATOR_VERDICTS: Tuple[str, ...] = (VERDICT_INVALID, VERDICT_KILLED)

# INVALID subkinds that carry NO information about the scenario and are therefore
# dropped from the flake ledger entirely -- neither numerator NOR denominator.
#
# Every subkind here is an ENVIRONMENT or CONCURRENCY fault: a property of the
# MACHINE at that moment, identical for whatever scenario happened to be selected,
# and never evidence about the scenario itself.
#
#   tooling-venv    the mission venv is missing or drifted -- "a provisioning fault
#                   a retry cannot fix" (classify_mission_step). TWO paths reach it:
#                   the load-bearing pre-launch ADMIT gate (no KSP boot), and
#                   run.py's in-flight backstop, which re-reads the stamp at the
#                   mission step and so CAN trip after a boot, on a venv mutated
#                   post-ADMIT. Do NOT restate this set as "pre-boot only": the
#                   backstop path burns boot + stage + mission-budget time before
#                   it fires. Scenario-agnostic is the property that earns the
#                   exemption; costing nothing is not, and is not true here.
#   instance-locked a live sibling holds the machine lock (pre-boot preflight).
#   instance-busy   a live KSP is already bound to the instance (pre-boot preflight).
#   tooling-build   the selection-start Parsek.Tests build failed (pre-boot, whole
#                   selection); the verifiers would otherwise run stale rules.
#
# WHY DROP RATHER THAN JUST NOT COUNT: the attempt never got a verdict ON THE
# SCENARIO, so it is not an observation about it. Leaving it in the denominator
# would DILUTE a genuine flake rate (a scenario that really fails 1-in-4 reads as
# healthier the more venv/lock noise sits beside it) -- under-quarantining is the
# worse error here, since quarantine is the signal a human acts on.
#
# THE PATHOLOGY THIS FIXES: quarantine is STICKY and human-only (see compute_flake),
# so a single environment fault permanently quarantines whatever scenario it landed
# on and no amount of subsequent green runs heals it. These faults arrive in BATCHES
# -- run.py's own lock comment notes a sibling taking the instance mid-nightly left
# "every remaining scenario died non-retryable INVALID(instance-locked)", i.e. one
# sibling could permanently quarantine the rest of the suite. Measured instance:
# CL-3-refly-crew-tombstone hit rate=0.50 quarantined=True off ONE tooling-venv in a
# fresh worktree whose gitignored missions/.venv had never been bootstrapped.
#
# DELIBERATELY NOT EXEMPT: `spec-invalid` (that scenario's OWN spec failed
# validation -- genuinely scenario-attributable), and `admission` (its subkind is
# caller-supplied via driver["admission_subkind"] and can carry scenario-relevant
# detail; it stays visible until there is evidence it misattributes). Every
# retryable subkind -- boot-crash, driver-stage, seam-timeout, the mission
# subkinds -- keeps counting: those ARE the scenario being unstable, which is
# exactly what quarantine exists to catch.
# The pipelined post-quit worker raised (a harness defect, not the scenario): the
# lane gets an INVALID row naming the exception. Not retryable, flake-exempt.
POST_QUIT_ERROR_SUBKIND = "post-quit-error"
# The disk that holds the instance has less free space than the run floor: the
# lane refuses before staging or booting KSP (a full disk mid-flight truncates
# saves and logs). Machine state, not the scenario: not retryable, flake-exempt.
DISK_FLOOR_SUBKIND = "disk-floor"
FLAKE_EXEMPT_INVALID_SUBKINDS: Tuple[str, ...] = (
    VENV_INVALID_SUBKIND, "instance-locked", "instance-busy", POST_QUIT_ERROR_SUBKIND,
    DISK_FLOOR_SUBKIND,
    # The selection-start Parsek.Tests build failed: a property of the worktree, and
    # every selected scenario receives the same row before any KSP boot.
    TESTS_BUILD_INVALID_SUBKIND,
    # Parallel-run refusals (see PARALLEL_RUN_INVALID_SUBKINDS): machine state.
) + PARALLEL_RUN_INVALID_SUBKINDS


# The run floor: run.py refuses a lane INVALID(disk-floor) when the disk that
# holds the instance has less free space than this. A flight writes a few hundred
# MB (save, logs, screenshots) and KSP itself needs headroom, so 15 GB stops the
# flights well before the disk fills. Override with PARSEK_HARNESS_DISK_FLOOR_GB
# (a number of GB; 0 turns the floor off).
DISK_FLOOR_DEFAULT_GB = 15.0
DISK_FLOOR_ENV = "PARSEK_HARNESS_DISK_FLOOR_GB"


def disk_floor_bytes(env_value: Optional[str]) -> int:
    """The run floor in bytes from the env override (None / empty / unparsable /
    negative -> the default; 0 -> 0, the floor off)."""
    gb = DISK_FLOOR_DEFAULT_GB
    if env_value is not None and str(env_value).strip() != "":
        try:
            parsed = float(str(env_value).strip())
            if parsed >= 0:
                gb = parsed
        except ValueError:
            pass
    return int(gb * 1024 * 1024 * 1024)


def decide_disk_floor(free_bytes: Optional[int], floor_bytes: int) -> Tuple[bool, str]:
    """(ok, reason) for the pre-launch free-space check. An unknown free space
    (None) or a floor of 0 passes: the check must never refuse a lane on a probe
    it could not make."""
    if floor_bytes <= 0:
        return True, "floor-off"
    if free_bytes is None:
        return True, "free-unknown"
    if free_bytes < floor_bytes:
        return False, ("free %.1f GB is under the %.1f GB floor"
                       % (free_bytes / 1024.0 ** 3, floor_bytes / 1024.0 ** 3))
    return True, "ok"


def flake_entry_is_exempt(attempt: Dict) -> bool:
    """True when one flake-ledger entry is a scenario-agnostic environment fault.

    Only INVALID entries can be exempt (a KILLED is a real budget overrun of THIS
    scenario). An entry with no ``subkind`` key -- every entry written before the
    field shipped -- is never exempt, so an existing ledger keeps its old arithmetic.
    """
    if (attempt or {}).get("outcome") != VERDICT_INVALID:
        return False
    return (attempt or {}).get("subkind") in FLAKE_EXEMPT_INVALID_SUBKINDS


@dataclass(frozen=True)
class FlakeResult:
    total: int
    numerator: int  # INVALID + KILLED within the window
    rate: float
    quarantined: bool


def _parse_iso(ts: str) -> Optional[datetime]:
    if not ts:
        return None
    try:
        return datetime.fromisoformat(ts.replace("Z", "+00:00"))
    except (ValueError, TypeError):
        return None


# ---------------------------------------------------------------------------
# Cross-run DURATION record (2026-07-25 telemetry audit, finding G5).
#
# flake.json tracked {total, numerator, rate, quarantined} and NOTHING about how
# long a scenario takes, and every artifact that carried a duration was
# gitignored (results/*.json, results/summary.txt, coverage/*), so no durable
# cross-run history existed at all.
#
# MEASURED CONSEQUENCE: the B12 spec header claimed "Fly B11 FIRST ... it prices
# the capture tail in ~20 wall-minutes instead of ~30", while every archived run
# says the opposite -- B11 PASS wall 1315 / 1319 / 1317 / 1317 s, B12 PASS wall
# 627 / 627 / 627 / 626 s. Backwards across four runs each, unnoticed, because
# nothing ever compared two runs of the same scenario.
#
# duration.json IS the history and is COMMITTED (it is a few hundred bytes and
# regenerating it requires re-flying the suite).
#
# THE LEDGER IS SAMPLE-BASED, NOT SUMMARY-BASED (2026-07-26 review, MAJOR-2).
# The first cut recomputed the whole record from ``results/*.json`` and wrote it
# over the committed file. ``results/`` is GITIGNORED and per-checkout, so a
# fresh worktree that flew ONE scenario replaced the 24-scenario record with one
# entry (observed live 2026-07-25). Merging only the MISSING scenarios forward
# fixes the wipe but not the measured one: under the project's
# one-worktree-per-branch workflow, the scenario the run DID measure had its
# committed ``{"n": 5, "p50": 1317}`` replaced by a per-checkout ``{"n": 1,
# "p50": 1400}`` -- and ``n < DURATION_MIN_SAMPLES`` DISARMS the regression warn.
# Only 3 of the 24 committed entries carry ``n >= 3``, so that is one worktree
# run away from disarming the whole warn.
#
# So the ledger stores the SAMPLES (a bounded per-scenario tail, keyed by
# ``endedUtc``) and recomputes ``n / p50 / p95 / last`` over the union of the
# committed samples and this run's new PASS values. ``n`` is then a real global
# count, not a per-checkout artifact, and merging the same result set twice is
# idempotent because the key already exists. See ``merge_durations`` for the
# watermark rule that keeps an accumulating results dir from re-counting the
# samples that have aged out of the bounded tail.
# ---------------------------------------------------------------------------

# A scenario needs at least this many PASS samples before a slow run is worth
# warning about. With 1 sample last == p50 by construction; with 2 a single
# outlier moves the median enough to make the ratio meaningless.
DURATION_MIN_SAMPLES = 3
# How many PASS samples per scenario the committed ledger keeps. 10 bounds the
# file (one JSON line per sample, so ~240 lines for the whole suite) while
# leaving p50/p95 computed over a window several runs deep. Older samples fall
# off the FRONT; ``n`` keeps counting them, so a scenario that has been green 40
# times reports n=40 with a 10-sample percentile window.
DURATION_SAMPLE_TAIL = 10
# last > factor * p50 warns. 1.5x is well outside the measured run-to-run
# spread: B12's four passes span 626-627 s (0.2%) and B11's four span
# 1315-1319 s (0.3%), so anything approaching 1.5x is a real change, not noise.
DURATION_WARN_FACTOR = 1.5


def _percentile(values: Sequence[float], pct: float) -> float:
    """Nearest-rank percentile over a NON-EMPTY sorted-able sequence. Chosen
    over interpolation because it always returns a value that was actually
    measured, and it is exact for n == 1. Pure."""
    ordered = sorted(float(v) for v in values)
    if not ordered:
        raise ValueError("percentile of an empty sequence")
    rank = int(math.ceil((pct / 100.0) * len(ordered)))
    rank = min(max(rank, 1), len(ordered))
    return ordered[rank - 1]


def duration_samples(results: Sequence[Dict]) -> Dict[str, Dict[str, float]]:
    """The PASS wall-duration SAMPLES one result set contributes, as
    ``{scenarioId: {endedUtc: wallSeconds}}``.

    PASS results ONLY: an INVALID that died on a budget or a KILLED that was
    reaped at the wall bound measures the BOUND, not the scenario, and folding
    those in would drag the median toward the timeout.

    The sample KEY is ``endedUtc`` (design edge 26: UTC ISO-8601 string compare
    is immune to tz/DST, and sorts chronologically), which makes the merge
    idempotent: re-reading a results directory that already contributed a sample
    cannot count it twice. Results carrying the same ``runId`` collapse to the
    newest one FIRST -- ``results/<runId>.json`` is one file per run, so two rows
    with one runId can only be a caller passing the same run twice.

    Pure; ``run.py`` owns the I/O.
    """
    by_run: Dict[Tuple[str, str], Tuple[str, float]] = {}
    loose: Dict[str, List[Tuple[str, float]]] = {}
    for result in results or []:
        if (result or {}).get("verdict") != VERDICT_PASS:
            continue
        sid = result.get("scenarioId")
        wall = result.get("wallSeconds")
        if not sid or not isinstance(wall, (int, float)) or isinstance(wall, bool):
            continue
        if not math.isfinite(float(wall)):
            continue
        utc = _result_utc(result)
        run_id = result.get("runId")
        if run_id:
            key = (str(sid), str(run_id))
            prev = by_run.get(key)
            if prev is None or utc >= prev[0]:
                by_run[key] = (utc, float(wall))
        else:
            loose.setdefault(str(sid), []).append((utc, float(wall)))

    out: Dict[str, Dict[str, float]] = {}
    for (sid, _run_id), (utc, wall) in by_run.items():
        out.setdefault(sid, {})[utc] = wall
    for sid, rows in loose.items():
        for utc, wall in rows:
            out.setdefault(sid, {})[utc] = wall
    return out


def _summarize_samples(samples: Dict[str, float], n: int) -> Dict:
    """One ledger entry from a NON-EMPTY sample map plus the global count ``n``.
    ``last`` is the newest sample by UTC key; ``lastVsP50`` is None when p50 is 0
    (a degenerate all-zero record) so the caller never divides by zero. Pure."""
    ordered = [samples[k] for k in sorted(samples)]
    p50 = _percentile(ordered, 50.0)
    p95 = _percentile(ordered, 95.0)
    last = ordered[-1]
    return {
        "n": int(n),
        "p50": round(p50, 3),
        "p95": round(p95, 3),
        "last": round(last, 3),
        "lastVsP50": (round(last / p50, 3) if p50 > 0.0 else None),
        "samples": {k: round(float(v), 3) for k, v in samples.items()},
    }


def _entry_samples(entry: Dict) -> Dict[str, float]:
    """The usable ``samples`` map out of a persisted ledger entry (hand-edited
    or older-shape entries yield {}). Pure."""
    raw = (entry or {}).get("samples")
    if not isinstance(raw, dict):
        return {}
    out: Dict[str, float] = {}
    for key, value in raw.items():
        if not isinstance(key, str) or not key:
            continue
        if isinstance(value, bool) or not isinstance(value, (int, float)):
            continue
        if not math.isfinite(float(value)):
            continue
        out[key] = float(value)
    return out


def _entry_is_wellformed(entry: Dict) -> bool:
    """True when a persisted ledger entry carries the FULL numeric shape that
    the warn and the warn's log line read (``n``, ``p50``, ``p95``, ``last``,
    and a numeric-or-null ``lastVsP50``). A hand-edited partial entry -- the
    file is committed and therefore editable -- is dropped by the merge rather
    than carried forward to KeyError at the end of a whole flown suite. Pure."""
    if not isinstance(entry, dict):
        return False
    n = entry.get("n")
    if isinstance(n, bool) or not isinstance(n, int) or n < 0:
        return False
    for key in ("p50", "p95", "last"):
        value = entry.get(key)
        if isinstance(value, bool) or not isinstance(value, (int, float)):
            return False
        if not math.isfinite(float(value)):
            return False
    ratio = entry.get("lastVsP50")
    if ratio is not None and (isinstance(ratio, bool)
                              or not isinstance(ratio, (int, float))
                              or not math.isfinite(float(ratio))):
        return False
    return True


def merge_durations(prior: Dict[str, Dict], fresh_samples: Dict[str, Dict[str, float]],
                    tail: int = DURATION_SAMPLE_TAIL) -> Dict[str, Dict]:
    """Merge this run's PASS samples into the COMMITTED ledger and recompute.

    ``prior`` is the committed ``scenarios`` block; ``fresh_samples`` is
    ``duration_samples(results)`` over THIS checkout's ``results/`` directory.
    Three properties, each of which a live failure or a review finding paid for:

    1. A scenario this run did not measure keeps its committed entry verbatim.
       Without this a fresh worktree flying one scenario overwrote the whole
       24-scenario record with 1 entry (observed 2026-07-25).
    2. A scenario this run DID measure keeps its committed SAMPLES too -- the
       new value is appended, it does not replace them. Without this the same
       fresh worktree turned ``{"n": 5, "p50": 1317}`` into ``{"n": 1, "p50":
       1400}``, and ``n=1 < DURATION_MIN_SAMPLES`` silently DISARMS the
       regression warn for that scenario.
    3. ``n`` counts every sample ever contributed, including ones that have
       aged out of the bounded tail, so the warn's arming gate reflects real
       history rather than the window size.

    THE LEDGER ONLY EVER ADVANCES. A sample is NEW only when its ``endedUtc``
    key is strictly newer than every key the committed tail holds. Anything at
    or below that watermark is assumed already counted and is ignored --
    otherwise a long-lived worktree double-counts on every run: its ``results/``
    dir accumulates, so once the tail truncates, the samples that aged OUT of
    the tail are still in the results dir, absent from the tail, and would be
    re-added as if new (25 real samples -> n=41 after one more run). The cost is
    that a result carrying an out-of-order older ``endedUtc`` is skipped; the
    error direction is an UNDER-count, which can only make the warn more
    conservative, never falsely loud.

    BOOTSTRAP (a summary-only committed entry, no ``samples`` key): there is no
    watermark, so this run's samples may or may not be the very ones the
    committed ``n`` already counted -- a long-lived worktree's results dir holds
    exactly them. ``n`` is therefore ``max(prior_n, len(samples))``, not a sum:
    a fresh worktree keeps the committed ``n`` (so the warn stays armed, which
    is the whole point) and a long-lived one does not double it. One
    transitional run may under-count by the samples it measured; from the next
    merge on the incremental rule takes over.

    STATE OF THE COMMITTED LEDGER (2026-07-26 review round 2). The first cut of
    this file shipped SUMMARY-ONLY: all 24 entries lacked ``samples``, so every
    scenario would have taken the BOOTSTRAP branch on the next run and neither
    the watermark rule nor the bounded tail was exercised by the artifact the
    repo actually carries. That is now fixed at the source: ``duration.json``
    was regenerated through this exact function over the archived
    ``results/*.json``, so all 24 entries carry their samples and every one of
    them takes the INCREMENTAL branch from the next merge on. BOOTSTRAP now
    only covers a genuinely new scenario or a hand-stripped entry.

    Entries with no samples on either side are carried forward only when they
    carry the full numeric shape; a hand-edited partial entry is DROPPED (it
    would otherwise reach the warn's format string and KeyError at the end of a
    flown suite). Pure; ``run.py`` owns the I/O.
    """
    prior = prior or {}
    fresh_samples = fresh_samples or {}
    out: Dict[str, Dict] = {}
    for sid in sorted(set(prior) | set(fresh_samples)):
        entry = prior.get(sid) or {}
        if not isinstance(entry, dict):
            entry = {}
        kept = _entry_samples(entry)
        watermark = max(kept) if kept else None
        incoming = fresh_samples.get(sid) or {}
        added = {k: v for k, v in incoming.items()
                 if k not in kept and (watermark is None or k > watermark)}
        # Prior samples WIN on a key collision: the committed value is the one
        # every other checkout already agrees on.
        merged = dict(kept)
        merged.update(added)
        if not merged:
            if _entry_is_wellformed(entry):
                out[sid] = dict(entry)
            continue
        prior_n = entry.get("n")
        prior_n = int(prior_n) if (isinstance(prior_n, int)
                                   and not isinstance(prior_n, bool)
                                   and prior_n >= 0) else 0
        if watermark is None:
            n = max(prior_n, len(merged))
        else:
            n = max(prior_n, len(kept)) + len(added)
        window = merged
        if tail and len(merged) > tail:
            window = {k: merged[k] for k in sorted(merged)[-int(tail):]}
        out[sid] = _summarize_samples(window, n)
    return out


def compute_durations(results: Sequence[Dict]) -> Dict[str, Dict]:
    """The ledger a result set produces ON ITS OWN, i.e. with NO committed prior:
    ``merge_durations({}, duration_samples(results))``.

    Kept as the one-shot form for tests and for the very first write of a fresh
    ledger. The live path in ``run.py`` NEVER uses it -- it must merge into the
    committed file, because ``results/`` is gitignored and per-checkout. Pure.
    """
    return merge_durations({}, duration_samples(results))


def duration_regressions(durations: Dict[str, Dict],
                         warn_factor: float = DURATION_WARN_FACTOR,
                         min_samples: int = DURATION_MIN_SAMPLES) -> List[str]:
    """The scenario ids whose LAST PASS ran more than ``warn_factor`` times the
    median, once at least ``min_samples`` PASS samples exist. Sorted, pure.

    The min-samples gate is what keeps this from crying on a scenario's second
    ever green run, where the median is one sample away from the value it is
    being compared against.

    An entry that does not carry the FULL numeric shape is never flagged: the
    caller formats ``last`` / ``p50`` / ``p95`` / ``n`` into the warn line, and
    the ledger is a committed, hand-editable file (2026-07-26 review, MINOR-8).
    """
    hits: List[str] = []
    for sid, entry in sorted((durations or {}).items()):
        if not _entry_is_wellformed(entry):
            continue
        if int(entry.get("n", 0)) < min_samples:
            continue
        ratio = entry.get("lastVsP50")
        if isinstance(ratio, (int, float)) and not isinstance(ratio, bool) \
                and math.isfinite(float(ratio)) and float(ratio) > warn_factor:
            hits.append(sid)
    return hits


def compute_flake(
    attempts: Sequence[Dict],
    now: Optional[str] = None,
    prior_quarantined: bool = False,
    window_days: int = FLAKE_WINDOW_DAYS,
) -> FlakeResult:
    """Compute the rolling flake rate + quarantine for one (scenario, stage).

    ``attempts`` are per-attempt records
    ``{"utc": iso, "outcome": verdict, "subkind": str}``.
    rate = (INVALID + KILLED) / attempts over the trailing ``window_days``
    (KILLED counts, N4). ``> 0.20`` sets ``quarantined = True``. Quarantine is
    STICKY and human-only: ``prior_quarantined`` carries forward regardless of a
    subsequent quiet window (a benched scenario runs 0 attempts, so its window
    cannot self-heal; only a human spec edit unquarantines it). A flakedThenPassed
    PASS still contributes its attempt-1 INVALID to the numerator (the caller
    records both attempts).

    Entries matching :func:`flake_entry_is_exempt` are dropped from BOTH total and
    numerator: a scenario-agnostic environment fault (venv drift, machine lock,
    busy instance) is a property of the machine, not a verdict on this scenario.
    Counting one in the denominator would dilute a genuine rate;
    counting it in the numerator permanently quarantines a healthy scenario,
    because quarantine is sticky. See FLAKE_EXEMPT_INVALID_SUBKINDS.
    """
    cutoff: Optional[datetime] = None
    now_dt = _parse_iso(now) if now else None
    if now_dt is not None:
        cutoff = now_dt - timedelta(days=window_days)

    total = 0
    numerator = 0
    for a in attempts:
        if cutoff is not None:
            adt = _parse_iso(str(a.get("utc", "")))
            if adt is not None and adt < cutoff:
                continue
        # Scenario-agnostic environment fault: not an observation about this
        # scenario, so it leaves neither the numerator nor the denominator.
        if flake_entry_is_exempt(a):
            continue
        total += 1
        if a.get("outcome") in FLAKE_NUMERATOR_VERDICTS:
            numerator += 1

    rate = (numerator / total) if total else 0.0
    quarantined = bool(prior_quarantined) or rate > QUARANTINE_RATE
    return FlakeResult(total, numerator, rate, quarantined)


# ---------------------------------------------------------------------------
# Subprocess-recovered flake accrual (M-A5.1 SF1). Pure. A whole-attempt flake
# writes its attempt-1 INVALID as its OWN durable result JSON, so the flake
# numerator sees that INVALID directly (see resolve_terminal's flakedThenPassed).
# A SUBPROCESS-recovered flake (a wedged analyzer / log-validate re-run once over
# the same artifacts, recovering WITHOUT a fresh boot) writes only ONE PASS result
# JSON, so its in-attempt tooling fault would be INVISIBLE to the numerator and a
# chronically-wedging tool would never accrue toward the 20% quarantine threshold.
# These helpers make a recovered subprocess retry accrue exactly like a whole-attempt
# flakedThenPassed: alongside the PASS attempt entry, a synthetic INVALID entry.
# ---------------------------------------------------------------------------


def recovered_subprocess_retries(result: Dict) -> List[Dict]:
    """The RECOVERED ``verifiers.subprocessRetry`` entries in one durable result.

    A recovered entry is one that ``retried`` a wedged verifier subprocess AND had the
    re-run clear the tooling fault (``recovered``). Only recovered retries are counted:
    a subprocess retry that did NOT recover fails the whole attempt INVALID, which is
    written as its OWN result JSON and accrues via its verdict -- adding a synthetic
    INVALID for it here would double-count. Reads the field structurally (a list of
    ``{"stage","retried","attempt1","attempt2","recovered"}`` dicts) so a result with
    no field (a clean run) yields an empty list.
    """
    verifiers = (result or {}).get("verifiers", {}) or {}
    retries = verifiers.get("subprocessRetry", []) or []
    out: List[Dict] = []
    for r in retries:
        if isinstance(r, dict) and r.get("retried") and r.get("recovered"):
            out.append(r)
    return out


def flake_attempt_entries(result: Dict) -> List[Dict]:
    """The per-attempt flake-ledger entries one durable result contributes (SF1).

    Always the result's own ``{"utc","outcome"}`` entry (the verdict the numerator
    already counts for a plain INVALID/KILLED). PLUS, when the result carries a
    RECOVERED subprocess retry AND its own verdict does NOT already count toward the
    flake numerator, ONE synthetic INVALID entry -- so a flake that the subprocess retry
    papered over inside a single boot still accrues toward the scenario's quarantine
    rate, exactly as a whole-attempt flakedThenPassed's attempt-1 INVALID JSON does.

    Item 10: the synthetic entry fires for ANY non-numerator verdict (PASS, PARSEK-FAIL,
    EXPECTED-FAIL, XPASS), not PASS alone -- a chronically-wedging analyzer on a FAILING
    scenario must still accrue toward quarantine, otherwise a scenario that reds for a
    genuine Parsek reason masks its own tooling flake forever. A result whose verdict is
    ALREADY a numerator verdict (INVALID/KILLED) adds NO synthetic entry: its own entry
    already accrues, and a non-recovered whole-attempt retry writes its own INVALID JSON
    -- either way a synthetic would double-count. The caller extends the scenario's
    attempt list with the returned entries.

    The result's own ``subkind`` rides along on its entry so ``compute_flake`` can
    drop scenario-agnostic environment faults (FLAKE_EXEMPT_INVALID_SUBKINDS). The
    SYNTHETIC entry deliberately carries no subkind: a recovered subprocess retry is
    a real tooling flake of THIS scenario's run and must keep accruing.
    """
    utc = (result or {}).get("endedUtc", "")
    verdict = (result or {}).get("verdict")
    entries: List[Dict] = [{"utc": utc, "outcome": verdict,
                            "subkind": (result or {}).get("subkind", "")}]
    if verdict not in FLAKE_NUMERATOR_VERDICTS and recovered_subprocess_retries(result):
        entries.append({"utc": utc, "outcome": VERDICT_INVALID, "subkind": ""})
    return entries


# ---------------------------------------------------------------------------
# V3 always-collect artifact decisions (design-testing-unified section 6, V3).
# Pure: run.py's unconditional per-run artifact step (copy the run's KSP.log +
# any run-window screenshots into results/<runId>_shots/) delegates its two
# decisions here -- how much of a possibly-huge KSP.log to copy, and which
# Screenshots/ files belong to THIS run. The copy itself is shell I/O in run.py.
# ---------------------------------------------------------------------------

# KSP.log copy cap. A green run's log is a few MB, but a hung run at high warp
# with a per-frame tracer armed can reach GBs; the artifact copy must be bounded
# or a single bad run fills the results volume. On an oversize log the copy keeps
# the HEAD (session markers, boot, the first anomalies) plus the TAIL (the
# BATCH_COMPLETE line, teardown, the most recent anomalies -- the contact sheet's
# primary inputs) and drops the middle with an explicit marker line, because the
# verdict-bearing lines cluster at both ends while the middle of a runaway log is
# almost always the same per-frame spam repeated.
ARTIFACT_LOG_CAP_BYTES = 64 * 1024 * 1024
ARTIFACT_LOG_HEAD_BYTES = 8 * 1024 * 1024
ARTIFACT_LOG_TAIL_BYTES = 56 * 1024 * 1024

# Shots-dir selection. The instance's Screenshots/ dir accumulates across runs,
# so only files stamped inside THIS run's wall-clock window are collected (with a
# small slack for filesystem mtime granularity). Caps bound a capture-storm run.
#
# Matched by SUFFIX rather than by the extension after the last dot, because the
# set is no longer images only: GuiTreeRecorder writes one Repaint pass's whole
# control tree to `Screenshots/<label>.gui.json` precisely so a dump rides along
# with the run's images (docs/dev/design-gui-tree-dump.md). A plain `.json` in
# that directory is somebody else's file and is NOT collected - a distinction a
# last-dot extension test cannot express. MapGeometryRecorder writes the map's drawn
# geometry to `Screenshots/<label>.map.json` for the same reason
# (docs/dev/design-map-geometry-dump.md); its size is bounded by the dump's own point
# caps (on the order of 20 MB at the 262144-point cap), well under the byte cap below.
# The FXC flight rig (part parity P9 X8, lane FXC-1) writes its index of marks, shots and
# controls to `Screenshots/fxc1-*.fxc.json` beside its PNGs, so the reference page finds
# every picture it names in the same `_shots` folder (a few hundred KB).
ARTIFACT_SHOTS_SUFFIXES: Tuple[str, ...] = (".png", ".jpg", ".jpeg", ".gui.json", ".map.json", ".fxc.json")
# P1b (GUI state gallery). RAISED FROM 64, which was the single highest-leverage
# number in the design: a capture PAIR is TWO files (both `.png` and `.gui.json` are in
# ARTIFACT_SHOTS_SUFFIXES above), so a 64-file cap harvested at most 32 STATES and
# dropped the rest into `skipped_over_cap` - reported as artifacts.screenshotsSkipped
# and easy to miss. Every current lane reads 0 skipped because GUI-1's 45 files sit just
# under the old cap, which is precisely why nothing ever noticed the ceiling.
#
# 1024 files = 512 states, against a design target of ~400 with headroom for the
# BOTH-modes form of a gallery run. The cap is not a budget, it is a capture-storm
# guard: the BYTE cap below is what actually bounds a run's size.
ARTIFACT_MAX_SCREENSHOTS = 1024

# RAISED FROM 256 MB for the same phase, and it was the closer of the two at scale.
# Measured across 30 PASS GUI-census runs: PNG median 194 KB / mean 353 KB / p90 660 KB,
# `.gui.json` median 14.8 KB / mean 74.3 KB / max 2.44 MB. 400 states is 63 MB at the
# median, 128 MB at the mean and 257 MB at p90 - i.e. exactly AT the old cap in the
# worst case. 768 MB clears p90 for 400 states with room, and keeps a runaway capture
# loop from filling a disk.
#
# The thing to watch next is ARTIFACT_SHOTS_MAX_TOTAL_BYTES (2 GB) across RETAINED runs,
# which is a different cap over a different scope and is deliberately NOT raised here:
# it bounds the results tree, not one run.
ARTIFACT_MAX_SCREENSHOT_BYTES = 768 * 1024 * 1024
ARTIFACT_SCREENSHOT_MTIME_SLACK_SECONDS = 2.0


@dataclass(frozen=True)
class ArtifactLogCopyPlan:
    copy_all: bool
    head_bytes: int   # bytes to keep from the start (truncated plan only)
    tail_bytes: int   # bytes to keep from the end (truncated plan only)


def plan_artifact_log_copy(size_bytes: int,
                           cap_bytes: Optional[int] = None,
                           head_bytes: Optional[int] = None,
                           tail_bytes: Optional[int] = None) -> ArtifactLogCopyPlan:
    """Decide how much of the run's KSP.log the artifact step copies.

    ``size_bytes <= cap_bytes`` -> copy the whole file. Larger -> keep the first
    ``head_bytes`` + the last ``tail_bytes`` (clamped so head+tail never exceeds
    the cap, and tail wins the clamp -- the tail carries BATCH_COMPLETE and the
    teardown lines, the single most verdict-relevant region). A non-positive or
    unknown size reads as "copy all" (the copy loop then just streams whatever is
    there; an unreadable file degrades at the I/O layer, never here).

    The cap parameters default to None and resolve to the module constants AT
    CALL TIME (adversarial review NIT 6): def-time defaults would freeze the
    constants, making a rebound ``hlib.ARTIFACT_LOG_CAP_BYTES`` inert -- and a
    test could then only exercise the truncation path by writing a real 64 MiB
    file.
    """
    if cap_bytes is None:
        cap_bytes = ARTIFACT_LOG_CAP_BYTES
    if head_bytes is None:
        head_bytes = ARTIFACT_LOG_HEAD_BYTES
    if tail_bytes is None:
        tail_bytes = ARTIFACT_LOG_TAIL_BYTES
    if size_bytes <= cap_bytes or size_bytes <= 0:
        return ArtifactLogCopyPlan(True, 0, 0)
    tail = max(0, min(tail_bytes, cap_bytes))
    head = max(0, min(head_bytes, cap_bytes - tail))
    return ArtifactLogCopyPlan(False, head, tail)


def select_run_screenshots(candidates: Sequence[Tuple[str, float, int]],
                           run_start_epoch: float,
                           max_count: Optional[int] = None,
                           max_bytes: Optional[int] = None,
                           mtime_slack: Optional[float] = None
                           ) -> Tuple[List[str], int, int]:
    """Select which Screenshots/ files belong to this run's artifact snapshot.

    ``candidates`` are ``(name, mtime_epoch, size_bytes)`` rows for the files in
    the instance's Screenshots dir. Returns ``(selected_names, skipped_prior,
    skipped_over_cap)``:

    - only ARTIFACT_SHOTS_SUFFIXES count -- the images plus a GUI-tree dump's
      ``.gui.json`` (case-insensitive, matched as a SUFFIX; anything else is
      ignored entirely -- neither selected nor counted);
    - a file older than ``run_start_epoch - mtime_slack`` is a PRIOR run's
      capture (the dir accumulates across runs) -> counted in ``skipped_prior``;
    - survivors are considered in ``(mtime, name)`` order under a GREEDY-FILL
      byte budget (adversarial review NIT 7, deliberate): a file that would
      overflow ``max_bytes`` is skipped and LATER, smaller files may still be
      selected -- one oversize capture must not evict every capture after it.
      The count cap, once hit, drops everything later. Every drop is counted in
      ``skipped_over_cap`` so the artifact record can say "N more existed"
      instead of silently under-reporting.

    Caps default to None and resolve to the module constants at call time
    (same testability rationale as ``plan_artifact_log_copy``).
    """
    if max_count is None:
        max_count = ARTIFACT_MAX_SCREENSHOTS
    if max_bytes is None:
        max_bytes = ARTIFACT_MAX_SCREENSHOT_BYTES
    if mtime_slack is None:
        mtime_slack = ARTIFACT_SCREENSHOT_MTIME_SLACK_SECONDS
    threshold = run_start_epoch - mtime_slack
    eligible: List[Tuple[float, str, int]] = []
    skipped_prior = 0
    for name, mtime, size in candidates:
        lowered = name.lower() if name else ""
        if not any(lowered.endswith(sfx) for sfx in ARTIFACT_SHOTS_SUFFIXES):
            continue
        if mtime < threshold:
            skipped_prior += 1
            continue
        eligible.append((mtime, name, size))
    eligible.sort()
    selected: List[str] = []
    total_bytes = 0
    skipped_over_cap = 0
    for mtime, name, size in eligible:
        if len(selected) >= max_count or total_bytes + max(0, size) > max_bytes:
            skipped_over_cap += 1
            continue
        selected.append(name)
        total_bytes += max(0, size)
    return selected, skipped_prior, skipped_over_cap


# Shots-dir retention (adversarial review MAJOR 1). The always-collect step
# writes up to ARTIFACT_LOG_CAP_BYTES per attempt into results/<runId>_shots/,
# results/ is gitignored (growth invisible to `git status`), and nothing else
# ever prunes it -- so without retention a nightly cadence fills the volume the
# harness stages fixtures into, which then reds runs for an unrelated reason.
# Retention prunes OLDEST-FIRST, keeps the heavy *_shots dirs only (result
# JSONs / summary / logs / contact HTML are KB-scale history and are NEVER
# touched -- the contact page already embeds the extracted key lines as text,
# so a pruned run keeps its scannable sheet and loses only the raw log + the
# image files behind it).
ARTIFACT_SHOTS_KEEP_DIRS = 40
ARTIFACT_SHOTS_MAX_TOTAL_BYTES = 2 * 1024 * 1024 * 1024


def select_shots_dirs_to_prune(entries: Sequence[Tuple[str, float, int]],
                               protect_name: Optional[str] = None,
                               keep_dirs: Optional[int] = None,
                               max_total_bytes: Optional[int] = None) -> List[str]:
    """Which ``*_shots`` dirs the retention pass removes.

    ``entries`` are ``(dir_name, mtime_epoch, total_size_bytes)`` rows for every
    shots dir under results/. Walks NEWEST first, keeping dirs until EITHER
    budget (``keep_dirs`` count / ``max_total_bytes``) trips -- and from the
    first trip on, EVERYTHING OLDER is pruned (stop-on-trip, review NEW-4:
    retention priority is strictly newest-wins, so a large recent run must
    never be evicted while tiny older runs survive past it). ``protect_name``
    (the CURRENT run's dir) is always kept regardless of budgets -- the run that
    just collected its artifacts must never prune itself. Returned oldest
    first. Caps default to None and resolve to the module constants at call
    time.
    """
    if keep_dirs is None:
        keep_dirs = ARTIFACT_SHOTS_KEEP_DIRS
    if max_total_bytes is None:
        max_total_bytes = ARTIFACT_SHOTS_MAX_TOTAL_BYTES
    newest_first = sorted(entries, key=lambda e: (e[1], e[0]), reverse=True)
    prune: List[str] = []
    kept = 0
    kept_bytes = 0
    tripped = False
    for name, _mtime, size in newest_first:
        if name == protect_name:
            kept += 1
            kept_bytes += max(0, size)
            continue
        if tripped or kept >= keep_dirs or kept_bytes + max(0, size) > max_total_bytes:
            tripped = True
            prune.append(name)
        else:
            kept += 1
            kept_bytes += max(0, size)
    prune.reverse()  # oldest first, so a partial prune removes the oldest
    return prune


# ---------------------------------------------------------------------------
# Produced-save snapshot (HARNESS-PRODUCED-SAVE-CLOBBERED-BY-SIBLING-RUN).
#
# The produced save lives at <instance>/saves/<saveTemplate leaf>, and the leaf
# is shared by every scenario that stages from the same template. Staging
# rmtree's it as its first destructive act, and the machine lock is released
# when a run ENDS -- exactly when the produced save's useful life begins. So a
# sibling session's next run destroys the finished run's output within seconds
# (measured: 9 s), and the harvest that follows misreads a green flight as a
# mission that never left the pad.
#
# The fix is ownership: each run copies its produced save into its OWN results
# folder BEFORE the lock is released, so the bytes a harvest reads can no longer
# be rewritten by anyone. These two functions are the PURE half -- whether to
# copy, and which old snapshots the retention pass removes. The copy itself is
# the shell's (run.py _snapshot_produced_save).
# ---------------------------------------------------------------------------

# Default: SNAPSHOT ON EVERY VERDICT. A PARSEK-FAIL save is forensic evidence
# (it is the only copy of the state that produced the failure), a PASS save is
# the harvest source for the next fixture, and an INVALID save is how a driver
# fault is told apart from a Parsek one. Nothing here reads the verdict to
# decide; the verdict is recorded in the reason so the log line says what was
# preserved.
SAVE_SNAPSHOT_KEEP_PER_SCENARIO = 3
# Per-snapshot size ceiling. A save is normally single-digit MB; a run that
# somehow produced gigabytes is a runaway, and copying it would trade the
# forensic value of ONE run for the disk every later run needs.
SAVE_SNAPSHOT_MAX_BYTES = 2 * 1024 * 1024 * 1024
# Refuse the copy when it would leave the volume below this. The harness stages
# fixtures onto the same disk, so filling it reds every later run for an
# unrelated reason -- a snapshot must never be the thing that does that.
SAVE_SNAPSHOT_FREE_DISK_FLOOR_BYTES = 5 * 1024 * 1024 * 1024
# Spec opt-out: [harvest] snapshotProducedSave = false. Opt-OUT, not opt-in, so
# a spec author never has to have predicted that a run would be worth keeping.
SAVE_SNAPSHOT_SPEC_SECTION = "harvest"
SAVE_SNAPSHOT_SPEC_KEY = "snapshotProducedSave"
# The two directory-name suffixes the snapshot owns, canonical HERE so the pure
# sweep below and the shell that creates the directories cannot drift apart
# (run.py aliases both). The copy lands in <runId>_save.harness-tmp and is
# renamed to <runId>_save, so the final name is never a partial directory.
SAVE_SNAPSHOT_DIR_SUFFIX = "_save"
SAVE_SNAPSHOT_TMP_SUFFIX = ".harness-tmp"


@dataclass
class SaveSnapshotDecision:
    """Whether this run copies its produced save into results/, and why."""
    snapshot: bool
    reason: str


def decide_save_snapshot(verdict: str,
                         spec: Optional[Dict],
                         save_bytes: Optional[int],
                         free_bytes: Optional[int],
                         save_present: bool = True,
                         max_bytes: Optional[int] = None,
                         free_floor_bytes: Optional[int] = None) -> SaveSnapshotDecision:
    """Decide whether the run's produced save is snapshotted into results/.

    Ordered so the cheapest structural refusals come first and the disk facts
    last. ``save_bytes`` / ``free_bytes`` may be None when the shell could not
    measure them (an OSError on the stat / disk_usage call); an UNKNOWN fact is
    admitted rather than treated as a refusal -- losing a snapshot is the
    expensive outcome, and a copy that then fails on a full disk is a Warn that
    leaves the verdict alone.

    Reasons are grep-stable prefixes; the snapshot reason carries the verdict so
    one log line says what was preserved and under which outcome.
    """
    if max_bytes is None:
        max_bytes = SAVE_SNAPSHOT_MAX_BYTES
    if free_floor_bytes is None:
        free_floor_bytes = SAVE_SNAPSHOT_FREE_DISK_FLOOR_BYTES
    if not save_present:
        # An early-refusal run (admission drift, instance-locked, spec-invalid)
        # never staged a save, so there is nothing of its own to preserve.
        return SaveSnapshotDecision(False, "no-produced-save")
    harvest = ((spec or {}).get(SAVE_SNAPSHOT_SPEC_SECTION, {}) or {})
    if harvest.get(SAVE_SNAPSHOT_SPEC_KEY) is False:
        return SaveSnapshotDecision(
            False, "spec-opt-out %s.%s=false" % (SAVE_SNAPSHOT_SPEC_SECTION,
                                                 SAVE_SNAPSHOT_SPEC_KEY))
    if save_bytes is not None and save_bytes > max_bytes:
        return SaveSnapshotDecision(
            False, "size-cap bytes=%d cap=%d" % (save_bytes, max_bytes))
    if save_bytes is not None and free_bytes is not None \
            and free_bytes - save_bytes < free_floor_bytes:
        return SaveSnapshotDecision(
            False, "free-disk-floor free=%d need=%d floor=%d"
            % (free_bytes, save_bytes, free_floor_bytes))
    return SaveSnapshotDecision(True, "every-verdict-default verdict=%s" % (verdict,))


def select_save_snapshot_dirs_to_prune(
        entries: Sequence[Tuple[str, str, float]],
        protect_name: Optional[str] = None,
        keep_per_scenario: Optional[int] = None) -> List[str]:
    """Which ``results/*_save`` dirs the retention pass removes.

    ``entries`` are ``(dir_name, scenario_id, mtime_epoch)`` rows for every
    produced-save snapshot under results/. No size term, deliberately: the
    window is a COUNT per scenario, so a byte budget would only buy a
    directory-tree walk of every snapshot on every run for a number nothing
    reads. Retention is PER SCENARIO,
    not global: the reason to keep a snapshot is that it is the newest evidence
    for ITS scenario, and a global window would let one busy scenario evict
    every other scenario's only copy. Within a scenario, newest-first;
    everything past ``keep_per_scenario`` is pruned. ``protect_name`` (the
    CURRENT run's dir) is always kept and counts toward its scenario's window.

    A row whose ``scenario_id`` is empty (no result JSON to read it from, and a
    run id the caller could not parse) buckets under its OWN dir name, so an
    unattributable snapshot can never be pruned by another scenario's budget --
    deletion fails closed. Returned oldest first, so a partial prune removes the
    oldest.
    """
    if keep_per_scenario is None:
        keep_per_scenario = SAVE_SNAPSHOT_KEEP_PER_SCENARIO
    buckets: Dict[str, List[Tuple[str, float]]] = {}
    for name, scenario_id, mtime in entries:
        key = scenario_id or ("\x00unattributed\x00" + name)
        buckets.setdefault(key, []).append((name, mtime))
    prune: List[Tuple[float, str]] = []
    for _key, rows in buckets.items():
        newest_first = sorted(rows, key=lambda r: (r[1], r[0]), reverse=True)
        kept = 0
        for name, mtime in newest_first:
            if name == protect_name:
                kept += 1
                continue
            if kept >= keep_per_scenario:
                prune.append((mtime, name))
            else:
                kept += 1
    prune.sort()
    return [name for _mtime, name in prune]


def select_stale_save_snapshot_tmp_dirs_to_sweep(
        names: Sequence[str],
        protect_name: Optional[str] = None) -> List[str]:
    """Which ``results/<runId>_save.harness-tmp`` dirs the retention pass removes.

    The copy lands in a tmp name and is renamed, so no partial directory can be
    read as a whole save. The cost is that a run KILLED mid-copy (budget
    watchdog, Ctrl-C, a crash) leaves its tmp dir behind forever: the per
    scenario retention above only sees ``*_save`` names, and only a later run
    that reproduced the SAME runId would overwrite it. This sweep is that
    orphan's only reaper.

    "Stale" is simply "not the current run's". No age term, and none is needed:
    the machine lock makes runs mutually exclusive machine-wide, so any OTHER
    run's tmp dir cannot be a copy in progress -- it is the residue of a run
    that already ended. ``protect_name`` is the current run's tmp dir name and
    is never returned even when it exists (the pass can run while that copy is
    still being written, e.g. from the failure branch).

    ``names`` may be every directory name under results/; the gate is the NAME
    pattern, so a ``_shots`` dir, a result JSON, a contact sheet or anything
    else can never be selected. A name must be exactly
    ``<nonempty runId>`` + ``_save`` + ``.harness-tmp``. Returned sorted, so the
    log line and the deletion order are deterministic.
    """
    suffix = SAVE_SNAPSHOT_DIR_SUFFIX + SAVE_SNAPSHOT_TMP_SUFFIX
    out = []
    for name in names:
        if not name.endswith(suffix):
            continue
        if len(name) <= len(suffix):  # a bare "_save.harness-tmp", no runId
            continue
        if protect_name is not None and name == protect_name:
            continue
        out.append(name)
    return sorted(out)


# ---------------------------------------------------------------------------
# Machine-wide results archive (HARNESS-RESULTS-ARCHIVE).
#
# results/ is gitignored and lives INSIDE a worktree, so removing the worktree
# deletes its whole run history. That lost a ~860-run corpus the flight
# efficiency analyzer (tools/flight_efficiency.py) depended on. After every
# attempt run.py therefore copies the run's DURABLE SMALL artifacts into
# ``<umbrella>/automation/results-archive/<runId>/``, outside every worktree:
# the result / status / mission JSONs, the mission stdout, this scenario's
# slice of the invocation harness log, and the collected KSP.log, both gzipped. Screenshots, saves and the
# other bulky artifacts stay out (they are what the per-worktree retention
# passes exist to bound).
#
# Pure decisions only here (what to copy, under which name, the manifest); the
# copy is shell I/O in run.py (``archive_run_results``), shared by the back-fill
# tool tools/archive_results.py. Archiving is verdict-neutral by contract: a
# failure is a Warn line, never a changed verdict.
# ---------------------------------------------------------------------------

# Relative to the umbrella root, the same convention as provlib.MACHINE_LOCK_RELPATH
# (``automation/`` is the machine-wide, outside-git directory every worktree shares).
RESULTS_ARCHIVE_RELPATH: Tuple[str, ...] = ("automation", "results-archive")
# Set to a truthy value (anything but "", "0", "false", "no", "off") to skip
# archiving entirely: tests, CI, or an operator who does not want the copy.
RESULTS_ARCHIVE_OPT_OUT_ENV = "PARSEK_HARNESS_NO_ARCHIVE"
RESULTS_ARCHIVE_MANIFEST_NAME = "manifest.json"
RESULTS_ARCHIVE_MANIFEST_SCHEMA = 1
# The collected KSP.log is the one large input (up to ARTIFACT_LOG_CAP_BYTES);
# text logs compress roughly 10-20x, and flight_efficiency reads the gzip directly.
RESULTS_ARCHIVE_KSP_LOG_NAME = "KSP.log.gz"
# A run dir is built as ``.<runId>`` + this suffix and renamed into place, so a
# reader never sees a half-written archive. The leading dot keeps it out of
# every run-id-shaped listing.
RESULTS_ARCHIVE_TMP_SUFFIX = ".archive-tmp"
RESULTS_ARCHIVE_OLD_SUFFIX = ".archive-old"

# Per-run results/ files archived verbatim, in manifest order. The result JSON
# is the only REQUIRED one; the rest exist only for some runs (a seam-only run
# has no mission files, a pre-launch refusal has no status file).
RESULTS_ARCHIVE_RUN_SUFFIXES: Tuple[str, ...] = (
    ".json",
    "_status.json",
    "_mission.json",
    "_mission.stdout.log",
)

_ARCHIVE_FALSE_VALUES = ("", "0", "false", "no", "off")


def results_archive_disabled(env: Optional[Dict[str, str]]) -> bool:
    """True when the opt-out env var holds a truthy value."""
    value = (env or {}).get(RESULTS_ARCHIVE_OPT_OUT_ENV)
    if value is None:
        return False
    return value.strip().lower() not in _ARCHIVE_FALSE_VALUES


# Pipelined post-quit verification (owner ruling 2026-10-14): lane N's verifier
# chain, classification and result writes run on a private copy of its artifacts
# while lane N+1 stages and boots. This env var (or run.py --serial-verify) puts
# every lane back on the serial path, verify-then-next-lane, unchanged.
SERIAL_VERIFY_ENV = "PARSEK_HARNESS_SERIAL_VERIFY"


def pipelined_verify_enabled(env: Optional[Dict[str, str]], serial_flag: bool) -> bool:
    """True unless the CLI flag or a truthy SERIAL_VERIFY_ENV asks for the serial path.
    Same truthiness rule as the archive opt-out (empty / 0 / false / no / off is off)."""
    if serial_flag:
        return False
    value = (env or {}).get(SERIAL_VERIFY_ENV)
    if value is None:
        return True
    return value.strip().lower() in _ARCHIVE_FALSE_VALUES


def results_archive_relpath(run_id: str) -> Tuple[str, ...]:
    """The archived run dir relative to the umbrella root."""
    return RESULTS_ARCHIVE_RELPATH + (run_id,)


def results_archive_tmp_name(run_id: str) -> str:
    return "." + run_id + RESULTS_ARCHIVE_TMP_SUFFIX


def results_archive_old_name(run_id: str) -> str:
    return "." + run_id + RESULTS_ARCHIVE_OLD_SUFFIX


@dataclass(frozen=True)
class ArchiveEntry:
    # Source as path components relative to the results dir, or None when the
    # source is the harness log (whose path the shell holds; it may live anywhere).
    source_rel: Optional[Tuple[str, ...]]
    dest_name: str
    gzip: bool = False


@dataclass(frozen=True)
class ResultsArchivePlan:
    run_id: str
    entries: Tuple[ArchiveEntry, ...]
    missing: Tuple[str, ...]        # optional names not present (reported, not an error)
    skip_reason: Optional[str]      # set -> archive nothing


def _is_plain_name(name: str) -> bool:
    return (bool(name) and name not in (".", "..")
            and "/" not in name and "\\" not in name)


def plan_results_archive(run_id: str, present_names: Iterable[str],
                         shots_ksp_log_present: bool,
                         harness_log_name: Optional[str],
                         partparity_files: Sequence[Tuple[str, str]] = ()
                         ) -> ResultsArchivePlan:
    """Which of a run's artifacts go into its archive dir, and under which names.

    ``present_names`` is the results-dir listing (file names; the caller does
    the listing). ``shots_ksp_log_present`` says whether
    ``<runId>_shots/KSP.log`` exists. ``harness_log_name`` is the basename of
    the invocation's harness log, or None when there is none to copy. A run
    with no result JSON archives nothing: the result is what names the verdict,
    and an archive without one cannot be told apart from a stray copy.
    ``partparity_files`` are ``(label, name)`` rows of the run's harvested part
    parity sweeps (``select_partparity_archive_files``); each is archived as
    ``partparity/<label>/<name>``, never reported missing (most lanes sweep none).
    """
    if not _is_plain_name(run_id or ""):
        return ResultsArchivePlan(run_id, (), (), "invalid run id")
    present = set(present_names or ())
    if run_id + ".json" not in present:
        return ResultsArchivePlan(run_id, (), (), "no result json")
    entries: List[ArchiveEntry] = []
    missing: List[str] = []
    for suffix in RESULTS_ARCHIVE_RUN_SUFFIXES:
        name = run_id + suffix
        if name in present:
            entries.append(ArchiveEntry((name,), name))
        else:
            missing.append(name)
    if harness_log_name and _is_plain_name(harness_log_name):
        dest = (harness_log_name if harness_log_name.endswith(".gz")
                else harness_log_name + ".gz")
        entries.append(ArchiveEntry(None, dest, gzip=True))
    else:
        missing.append("harness log")
    if shots_ksp_log_present:
        entries.append(ArchiveEntry((run_id + "_shots", "KSP.log"),
                                    RESULTS_ARCHIVE_KSP_LOG_NAME, gzip=True))
    else:
        missing.append(run_id + "_shots/KSP.log")
    for label, name in partparity_files or ():
        if _is_plain_name(label) and _is_plain_name(name):
            entries.append(ArchiveEntry((partparity_results_dir_name(run_id), label, name),
                                        "/".join((PARTPARITY_ARCHIVE_SUBDIR, label, name))))
    return ResultsArchivePlan(run_id, tuple(entries), tuple(missing), None)


def build_results_archive_manifest(run_id: str, origin: str, archived_utc: str,
                                   worktree: Optional[str], git_head: Optional[str],
                                   parsek_dll_sha256: Optional[str],
                                   files: Sequence[Tuple[str, int, int]],
                                   missing: Sequence[str] = (),
                                   harness_log: Optional[str] = None) -> Dict[str, Any]:
    """The per-run ``manifest.json``. ``files`` rows are
    ``(archived name, archived bytes, source bytes)``; the two sizes differ only
    for the gzipped files. ``origin`` is ``run`` (run.py) or ``backfill``.
    ``harness_log`` says what the archived harness log holds: ``slice`` (this
    scenario's block), ``full`` (the run id was not found, whole log kept) or
    None (no harness log)."""
    rows = [{"name": n, "bytes": int(b), "sourceBytes": int(s)} for n, b, s in files]
    return {
        "schema": RESULTS_ARCHIVE_MANIFEST_SCHEMA,
        "runId": run_id,
        "origin": origin,
        "archivedUtc": archived_utc,
        "worktree": worktree,
        "gitHead": git_head,
        "parsekDllSha256": parsek_dll_sha256,
        "files": rows,
        "totalBytes": sum(r["bytes"] for r in rows),
        "missing": list(missing),
        "harnessLog": harness_log,
    }


def serialize_results_archive_manifest(manifest: Dict[str, Any]) -> str:
    return json.dumps(manifest, indent=2, sort_keys=True) + "\n"


# The per-scenario closing line run.py writes (``_run_scenario_with_retry``), and
# the per-invocation lock lines flight_efficiency reads as invocation facts.
HARNESS_LOG_COST_MARKER = "[Cost] scenario cost"
HARNESS_LOG_LOCK_MARKER = "[Lock]"


# Pipelined verification (SERIAL_VERIFY_ENV unset) writes a lane's flight lines live
# while the previous lane's post-quit lines are still pending, so a scenario's lines
# are no longer contiguous in the invocation log. run.py brackets every flight with
# the two lane lines below (step "Lane") and holds each scenario's post-quit lines
# (verify, classify, result writes, Retry, Cost) until its terminal, so a Cost block
# still holds exactly one scenario's Result / Retry / Cost lines and its flights are
# found by run id. A serial-mode log carries no markers and slices exactly as before.
HARNESS_LOG_LANE_BEGIN_MARKER = "[Lane] lane flight begin"
HARNESS_LOG_LANE_END_MARKER = "[Lane] lane flight end"
_LANE_END_RUN_ID_RE = re.compile(r"\[Lane\] lane flight end runId=(\S+)")
_RESULT_WRITTEN_PATH_RE = re.compile(r"result written (\S+)$")


def format_lane_begin_message(scenario_id: str, attempt: int) -> str:
    return "lane flight begin scenario=%s attempt=%d" % (scenario_id, attempt)


def format_lane_end_message(run_id: str, scenario_id: str, attempt: int) -> str:
    return "lane flight end runId=%s scenario=%s attempt=%d" % (run_id, scenario_id, attempt)


def _lane_segments(lines: Sequence[str]) -> List[Tuple[int, int, Optional[str]]]:
    """``(first, last, runId)`` index ranges of the bracketed flights, in log order.
    A begin with no end closes at the next begin (or the log end) with runId None,
    so a flight that died mid-lane is dropped from every slice rather than glued to
    a neighbour. An end with no open begin is an ordinary line."""
    segments: List[Tuple[int, int, Optional[str]]] = []
    open_at: Optional[int] = None
    for i, line in enumerate(lines):
        if HARNESS_LOG_LANE_BEGIN_MARKER in line:
            if open_at is not None:
                segments.append((open_at, i - 1, None))
            open_at = i
        elif HARNESS_LOG_LANE_END_MARKER in line and open_at is not None:
            m = _LANE_END_RUN_ID_RE.search(line)
            segments.append((open_at, i, m.group(1) if m else None))
            open_at = None
    if open_at is not None:
        segments.append((open_at, len(lines) - 1, None))
    return segments


def _result_written_run_ids(lines: Sequence[str]) -> Set[str]:
    out: Set[str] = set()
    for line in lines:
        if "result written" not in line:
            continue
        m = _RESULT_WRITTEN_PATH_RE.search(line.rstrip())
        if not m:
            continue
        name = m.group(1).replace("\\", "/").rsplit("/", 1)[-1]
        if name.endswith(".json"):
            out.add(name[:-len(".json")])
    return out


def _cost_block_bounds(lines: Sequence[str], run_id: str) -> Optional[Tuple[int, int]]:
    token = run_id + ".json"
    hit = None
    for i, line in enumerate(lines):
        if "result written" in line and line.rstrip().endswith(token):
            hit = i
            break
    if hit is None:
        return None
    start = 0
    for j in range(hit - 1, -1, -1):
        if HARNESS_LOG_COST_MARKER in lines[j]:
            start = j + 1
            break
    end = len(lines)
    for j in range(hit, len(lines)):
        if HARNESS_LOG_COST_MARKER in lines[j]:
            end = j + 1
            break
    return start, end


def slice_harness_log_for_run(lines: Sequence[str], run_id: str) -> Optional[List[str]]:
    """This run's scenario block out of a per-invocation harness log.

    One run.py invocation flies a whole selection into ONE log, so archiving
    the whole log per run stores N growing copies for an N-run selection. Each
    scenario block ends at its ``[Cost] scenario cost`` line, so the block is
    everything after the previous Cost line (or the log start) up to and
    including the next Cost line at or after this run's ``result written
    .../<runId>.json`` line (or the end of the log). Both attempts of a retried
    scenario share one block, which holds the ``[Retry]`` and ``[Cost]`` lines.
    The invocation's ``[Lock]`` lines from before the block are prepended so a
    later scenario's slice still carries the lock facts. Returns None when the
    log never wrote this run's result (the caller then keeps the whole log).
    Lines keep whatever endings the caller passed.

    A pipelined log (lane markers present): the bracketed flights are lifted out
    first, the Cost block is found over what remains, and the flights whose run id
    that block wrote a result for go back between the header and the block. The
    slice then holds every line of this scenario and none of a neighbour's: its
    flights in attempt order, then its post-quit block.
    """
    segments = _lane_segments(lines)
    if not segments:
        bounds = _cost_block_bounds(lines, run_id)
        if bounds is None:
            return None
        start, end = bounds
        header = [ln for ln in lines[:start] if HARNESS_LOG_LOCK_MARKER in ln]
        return header + list(lines[start:end])
    in_segment: Set[int] = set()
    for first, last, _rid in segments:
        in_segment.update(range(first, last + 1))
    rest = [ln for i, ln in enumerate(lines) if i not in in_segment]
    bounds = _cost_block_bounds(rest, run_id)
    if bounds is None:
        return None
    start, end = bounds
    header = [ln for ln in rest[:start] if HARNESS_LOG_LOCK_MARKER in ln]
    body = list(rest[start:end])
    own = _result_written_run_ids(body)
    flights: List[str] = []
    for first, last, rid in segments:
        if rid is not None and rid in own:
            flights.extend(lines[first:last + 1])
    return header + flights + body


def harness_log_names_for_runs(log_texts: Dict[str, str],
                               run_ids: Iterable[str]) -> Dict[str, str]:
    """Back-fill only: map each run id to the harness log that wrote its result.

    run.py logs ``result written <path>/<runId>.json`` on every result write,
    so a log carrying that token is the invocation that flew the run. When
    several logs carry it, the lexicographically LAST name wins: the names are
    UTC stamps, so that is the newest. Runs with no matching log are absent.
    """
    out: Dict[str, str] = {}
    for rid in run_ids:
        needles = (rid + ".json\n", rid + ".json\r\n")
        for name in sorted(log_texts):
            text = log_texts[name]
            if "result written" not in text:
                continue
            if any(n in text for n in needles) or text.endswith(rid + ".json"):
                out[rid] = name
    return out
