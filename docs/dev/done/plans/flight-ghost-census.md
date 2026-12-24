# Flight-scene ghost census

> Archived 2026-12-23: built and gating on its lanes; the contract is in `harness/README.md`.

Status: BUILT 2026-12-22 on the owner's go (same day), read on eight lanes and ARMED
2026-12-23 on GS-8, GS-9, GS-12, GS-13, LDL-1 and SLE-1 (section 4). Written 2026-11-27 with todo MISSION-LOOP-DEBRIS-DORMANT-AS-HISTORICAL.
Sections 2 and 3 describe what was built, and section 7 where it differs from the plan.

## 1. Why

The 1.0.3 regressions the owner found after release (looped booster debris missing,
parts missing on ghosts) both flew green through every lane that watched the same
flight. The reason is the shape of what the harness can read:

- `GhostRenderTrace` (`ghostRenderTracing`) writes a line when a ghost mesh is SPAWNED
  or DESTROYED, and `harness/lib/ghostlife.py` counts those lines. A ghost that is
  never spawned writes nothing, so the tracer cannot say a ghost is MISSING; a lane
  only catches an absence if its author pinned a per-vessel floor for that exact
  population and that exact path (GS-8 / GS-9 pin the debris only for the
  Rewind-to-Launch first run).
- The M-A7 render-composition manifest (`docs/dev/design-autotest-render-composition.md`)
  describes the map, Tracking Station and KSC pipelines, never the flight-scene mesh.
- No line states how many of a ghost's parts are visible, so a ghost built with half
  its parts reads exactly like a whole one.

The census closes both gaps with one periodic line that states, for the flight scene,
what SHOULD be drawn next to what IS drawn, with the reason for every difference.

## 2. The producer

`FlightGhostCensus.cs` (pure: the verdict and the text) and `GhostPlaybackEngine.Census.cs`
(the facts), behind the existing `ghostRenderTracing` setting, never on in a player build by
default:

    [Parsek][INFO][GhostCensus] ut=<F1> warp=<F0> why=<change|heartbeat> expected=<n>
        drawn=<n> hidden=<n> skipped=<n> pending=<n> missing=<n> extra=<n>
        rows=<idx>:<recId8>:<state>:<visible>/<attached>/<snapshot>[xN][:<reason>];...
    [Parsek][INFO][GhostCensus] name idx=<n> rec=<recId8> recId=<id> debris=<T|F> vessel=<name>

- Cadence: the scene is looked at four times a real second and a line is written when the row
  list CHANGES, plus a heartbeat every 10 s of real time. The `name` line is written once per
  index and recording, before the first line that uses it.
- `expected` is decided from clocks alone: the recording's own window, its own loop, its
  mission loop unit (`ResolveTrackingStationSampleUT`, the clock every map surface reads), or
  the looping parent a piece of debris rides, on the debris' own window. It never reads a skip
  reason or a ghost state, so a ghost the host leaves out is still expected. Where a schedule
  has several copies in flight only the newest is asked for.
- `drawn`: an active mesh with at least one visible part, the primary ghost or any loop copy
  (`xN` = how many). `extra`: the same for a recording no clock asks for (an end hold, an older
  copy still flying). `hidden`: a rule hid it (`warp-hidden`, `chain-shadowed`,
  `anchor-refly-unstable`, `distance`, `coverage-retired`, `anchor-retired`,
  `destroyed-early`, `exploded`, `loop-pause`). `skipped`: the host or the engine declined it,
  with its `GhostPlaybackSkipReason` token. `pending`: nothing drawn, no reason, for less than
  5 s (a build). `missing`: the same for 5 s or more, or a build that failed,
  or a recording whose turn threw (`playback-failed`).
- `visible` / `attached` / `snapshot`: the ghost's active part objects, the parts the ghost's
  own books say are still on the ship (a decoupled part leaves them), and the parts of the
  snapshot it was built from. A ghost with a mesh and no visible part is never `drawn`.

With tracing off the engine pays one settings read per frame.

## 3. The verifier row

`harness/lib/flightcensus.py`, shaped like `ghostlife.py`: a tolerant parser over the collected
KSP.log, facets recorded on every run, `[expectations.flightCensus]` validated from
`hlib.validate_spec`, REPORT-ONLY unless the block declares `gating = true`
(PARSEK-FAIL(flight-census)), with the armed set pinned by `FLIGHTCENSUS_ARMED_SPECS` in
`test_flightcensus.py`. A declared block over a log with no census line is a mismatch.

- `missing = { max = 0 }`: how many recordings were ever missing. The default when left out.
- `vessels = { "<name>" = { drawn = { min = N }, peakDrawn = ... } }`: how many recordings of
  that name were drawn at some point, and the most at one look.
- `partsWhole = true`: every drawn row must read visible == attached, above zero.
- `allowedSkipReasons = [...]`: any `hidden` or `skipped` reason outside the list is a
  mismatch, so a new dormancy path cannot hide a population silently.
- Not judged: `neverDrawn`, the recordings that were expected and never once up.

## 4. Where it runs first

Turn the setting on (most already have `ghostRenderTracing=true`) and declare the block
report-only on: GS-8, GS-9 and GS-12 (the staged Kerbal X under watch, first run and
loop copies), LDL-1 (the loaded-save loop, WL-1's own setup), and the V*M player-loop lanes that
already loop a loaded fixture (V12, V22M, V23M, GS-13). Arm each after a reading run
whose facets match, per the standard discipline.

As flown: V12, V22M and V23M jump on or quit within moments of a ghost appearing, so the
block was taken off them. SLE-1 (a recording looped on its own) was added; it caught the
first real defect, a ghost invisible from its second pass on.

## 5. Cost and risk

- Off by default; when on, one line per change plus one per 10 s.
- `missing` depends on `expected` being right. A wrong `expected` (a designed-hidden
  ghost the census does not know about) reads as a false red, so the first cut lists
  every designed-hidden reason it honours in the module docstring, and each lane stays
  report-only until a reading run shows `missing=0` on a correct flight.
- The part count must come from the built ghost, never from the recording, or it would
  agree with itself by construction.

## 6. Not in scope

The map and Tracking Station census (M-A7 already covers those pipelines), KSC ghosts
(no loop-synced debris path there today; see LOOP-FALL-KSC-TS-SINGLE-COPY), and any
player-facing surface.

## 7. Differences from the plan as first written

- The producer is in the playback engine, not the flight host: only the engine knows why it
  hid a ghost after the host let it through (distance, coverage, warp).
- `pending` and `extra` are new states. A build takes some frames, and calling it missing would
  red every lane; a ghost held at its end is up on purpose while its window is over.
- Three part numbers instead of two. The snapshot count alone cannot tell a dropped stage from
  a part that was never built.
- WL-1 does not declare the block: it is generated by `make_watch_lane.py`, and LDL-1 flies
  the same loop. Its facets are recorded like every lane's.
- Part counts are read at every look (four a second, tracing only), not on part events: a part
  that vanishes with no event is the case to catch.
- Debris recorded without a snapshot is skipped by design (#232) and reads
  `missing:visual-load-failed`; no lane's fixture has one.
- Not covered: ghosts the host draws outside the engine (a claimed vessel's chain ghost).
