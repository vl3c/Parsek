# Parsek Automated Testing - Scenario Catalog

Companion to `automated-testing-plan.md` (v2). This file is the coverage
backbone: the dimension registry, the atomic mission blocks, the tiered
scenario ladder, the regression replay list, and the fixture sources.
Sources: repo design docs + bug archives (mined 2026-07-11), community
mission resources (web survey 2026-07-11). Plain ASCII.

---

## 1. Coverage-dimension registry (D1-D17)

Every scenario is a point in this dimension space. A scenario spec declares
which dimension values it covers; the coverage report is computed against
this registry. Full per-value source-file citations live in the mining
report; headline values only here.

- **D1 Recording lifecycle**: auto-record on launch / on EVA / on
  first-modification-after-switch (all shipped defaults, ParsekSettings.cs),
  switch-backgrounds-recording (renamed from
  `stop-on-switch` 2026-09-15, register B3: there is no Stop decision, and a
  vessel switch BACKGROUNDS the live recording), commit via
  revert-merge / scene exit / abort, commit in a FOREIGN SOI (the recording
  closes while the vessel is parked in orbit around another body - the B11/B12
  ORBIT lane), discard (career rollback), auto-merge, sub-2-point drop,
  switch-segment (Fly / Switch-To) + no-op auto-discard, scene-exit
  finalization, ballistic extrapolation, finalization cache.
- **D2 Sampling**: density presets, proximity cadence (BG), structural-event
  snapshots, threshold+debounce recording.
- **D3 Reference frames** (per TrackSection): absolute, surface/body-fixed,
  orbital checkpoint, relative-anchored non-loop (recorded anchor), relative
  loop (live PID), parent-anchored debris, boundary seam sections.
- **D4 Environment classification / optimizer**: Atmospheric / ExoPropulsive /
  ExoBallistic / SurfaceMobile / SurfaceStationary + hysteresis, env/body
  splits, surface graze suppression (optimizer step 5), persistence graze
  suppression (step 7, the `IsGrazePattern` collapse-walk), cohesive cross-body coast, tail trim,
  seed-event split, SplitAtUT.
- **D5 Tree / chain topology**: single-node tree, undock split, staging debris
  (TTL, promotion), EVA branch, controlled-decoupled child, dock merge
  (same tree), cross-tree foreign dock, chain continuation across switch,
  crash coalescing, BG recording, BG on-rails (NO TrackSections - modeled).
- **D6 Playback / ghost engine**: basic playback, loop period modes (one
  copy at a time when period >= span, overlapping copies when
  period < span, the global Auto period; Sec/Min/Hour are display units),
  self-overlap, overlap expiry and the 20-copy relaunch cap (old copies
  vanish when their flight ends; the cap auto-adjusts the cadence; the
  soft-cap system is removed), zone transitions
  (2.3km/50km/120km), watch mode + retarget + explosion hold, spawn-at-end
  (PID dedup), ghost map presence (TS icons, orbit lines, targeting),
  non-orbital polyline, reentry FX, attitude preservation, SOI-crossing
  playback, time-jump, CommNet relay, ghost audio, recorded-vs-rendered parity
  (the RenderParityOracle lens: the geometry actually rendered - the live
  OrbitDriver.orbit driving the icon and the orbit line - diffed against the
  recorded OrbitSegment).
- **D7 Part events (28 types)**: decouple/stage/destroy, engine FX
  (legacy + EFFECTS + Waterfall fallback), RCS, chute 2-phase/cut, shroud,
  fairing, panels/antennas/radiators, gear, bays, lights, dock/undock,
  inventory place/remove, flag plant.
- **D8 Ledger / economy (9 modules + infra)**: Science, Funds, Reputation,
  Milestones, Kerbals, Facilities, Contracts, Strategies, Route; recalc
  engine, orchestrator, KspStatePatcher, tombstones, ERS/ELS routing,
  ground-truth harness (CareerSaveParser + LedgerGroundTruthDiff), action
  blocking, recalc-from-ut0, epoch isolation after revert.
- **D9 Rewind / re-fly**: Rewind-to-Launch (and repeat Rewind-to-Launch off the
  same committed tree and the same `parsek_rw_` quicksave), Fast-Forward, Rewind-to-
  Separation, re-fly gate (5 preconditions), Unfinished Flights / STASH,
  Seal / Stash / Fly, supersede relation, tombstones, merge journal (crash
  recovery), HEAD/TIP origin split, terminal-kind classify, load-time sweep,
  RP disk usage + reaper, revert-during-re-fly dialog, read-back guard,
  reconciliation bundle.
- **D10 Logistics / routes**: candidate detection, KSC origin (funds +
  recovery credit), docked-depot origin, dock / claw producers, delivery /
  pickup / mixed direction, resource cargo, inventory cargo (multi-module,
  stack, volume/mass admission), harvest provenance, multi-stop,
  multi-origin escrow, round-trip pair, inter-body Nth-window, dispatch
  cadence, hold reasons, destination-full gate, route map lines,
  route x rewind interaction.
- **D11 Missions / periodicity / re-aim**: default mission per tree, leg
  trim, whole-mission loop on span clock, self-overlap, clone, phase-lock
  (pad-align, Mun/Minmus window), zero-drift schedule, re-aim Lambert per
  window, loiter compression, arrival hold, eccentric/inclined targets,
  heliocentric-parking departure, station phase-lock, multi-moon config
  hold, land+dock dual constraint, partner journey, S4 arrival re-stitch,
  fail-closed-to-faithful.
- **D12 Crew / kerbals**: stand-ins, seat matching, rescue marker, crew death
  in flight, dead-crew strip, tombstone + rep penalty, missed-EndUT auto-free,
  crew swap, hire/dismiss patches. (Reservation + auto-hire was retired
  2026-09-25: no auto-hire path exists; generated stand-ins replaced it.)
- **D13 Spawn safety**: bbox block, trajectory walkback, terrain correction,
  KSC exclusion (a flight ending there is retired), situation correction,
  surface orbit reseed, PID dedup (tracking-station handoff), 3-cycle abandon,
  terminal-orbit safety, Real Spawn Control. (Proximity offset was retired
  2026-09-25: the code was replaced by bounding-box detection.)
- **D14 Environment axes** (multipliers): body (Kerbin..Eeloo, Jool moons),
  atmosphere (a replay around a non-Kerbin atmospheric body), SOI count, warp
  rate (1x = ghosts replayed at 1x in the render warp histogram / phys / rails /
  high),
  scene (Flight / Map / TS / KSC / Editor), game mode (Career / Science /
  Sandbox), cold-load UT=0 hazard.
- **D15 UI surfaces**: OUT OF SCOPE for automation (no layer can observe
  IMGUI; manual checklists per test-coverage-matrix remain the owner).
  Exception, the one honest automated cell: TimelineBuilder is a pure
  headless projection of ERS/ELS (timeline design 3.4) - assert every ELS
  action maps to exactly one entry, UT-sorted, ineffective rows demoted.
- **D16 Storage / format**: sidecar set (.prec binary v3 / .craft / .pcrf /
  .pann annotations - stale-annotation-vs-prec consistency is an analyzer
  invariant, rendering design 17.3.1), RP quicksaves, Deflate snapshots,
  .txt mirrors, alias mode, .sfs scenario node, schema gate (format 1 /
  generation 4), path validation, safe-write, pre-Parsek backup.
- **D17 Mod compatibility**: Waterfall + SWE pristine fallback, ReStock/+,
  PersistentRotation, BetterTimeWarp, Making History. (RemoteTech/CommNet was
  retired 2026-09-26: Parsek's only RemoteTech behaviour is switching ghost
  CommNet off, which is unit-tested.)
  Runs ONLY on the modded-compat instance profile (plan section 10), with ONE
  exception ruled 2026-09-15 (register B5): Making History is junctioned into
  every instance as a stock asset payload, so its cell is alt-site launch
  capture hosted on stock-minimal.
- **D18 Ghost chains / paradox prevention** (flight-recorder design 12-14;
  the mod's headline promise, previously uncovered): committed-interaction
  vessel claiming, ghost conversion of quicksave vessels after rewind,
  intermediate spawn suppression along a chain, chain-tip spawn preserving
  the ORIGINAL vessel PID, cross-tree chain linking, ghost extension past
  EndUT (the bounded 5 s hold: KSC exclusion zone, single-point recording,
  failed spawn; ruled 2026-09-23), background-event claims (12.9.6), chain terminated
  by destruction/recovery (12.9.1/12.9.8), chain state re-derived (never
  persisted - determinism across consecutive loads, 20.2), relative-state
  time jump observables (14.5-14.7: positions/velocities/attitudes
  unchanged, orbital epochs shifted by exactly the delta, earlier-tip
  auto-spawn, jump-then-rewind leaves no persistent state), rewind strip ->
  ReconcileSpawnStateAfterStrip -> re-spawn cycle (13.11), loop
  first-run-is-real (exactly one real vessel across N loop cycles and
  rewind re-crossings, 2.2 principle 9 / 12.7).
- **D19 Competitive multiplayer race** (`docs/dev/design-competitive-multiplayer.md`;
  values arrive with the race lanes): the stock site baseline read through
  `ListHandles kind=sites` in a single-player save (RACE-0, multiplayer T-07), the
  values a restored stock Kerbin is compared against after a race save. RACE-20
  (T-44) claims no value: a save with no race mark logs only the race gate's idle
  line in flight, at the Space Center and in the Tracking Station. RACE-1 (T-13)
  claims `create` (a race made in a shared folder with its own save), `join` (three
  players take its other seats, and one starts over in his) and `refusal` (what the
  setup turns away: a second race, a folder with none, a taken name or look, a fifth
  player). RACE-9 (T-29) claims `ingame` (the Space Center's race categories run in a
  race save it makes, at slot 1). RACE-23 and RACE-24 (T-35, T-36) claim `ingame` too: the
  rival categories on the pad, in orbit and in the Tracking Station. SITES-1 (R2-12)
  claims `player-sites`: the same reading in a race save of each of the four sites,
  before a launch, in the flight and after a full-value recovery at the player's own pad.
  SITES-2 (R2-13) claims `content-check` (the question on an install that differs) and reads stock
  Kerbin and the sites again after every way from one game to the next.
  SITES-3 (R2-14) claims `launch-rules`: where a race lets a player launch from, with
  and without the other launch sites. RACE-7 (T-32) claims `holder-change`: a rival's
  newer share takes a first this player held, while the Space Center is open.
  RACE-14 (T-40) claims `scoring-marks`: test tools, uncounted parts, another tech tree, a debug
  button, a retake, an unshared flight and a share after the end, on the final score of a normal race.
  RACE-13a and RACE-13b (T-34, a pair) claim `paired-copies`: two games run at once, fly and share into
  one folder in the same seconds, and each ends with the other's flight.
  RACE-66a and RACE-66b (R9-06, a pair) claim `statistics`: two flown careers in one game, whose numbers the
  game counts and the harness works out again from the shared flights.
  RACE-25 (T-56) claims `retake`: an orbit flown after a rewind to an earlier launch takes a rival's two
  firsts. RACE-26 claims `no-retakes`: the same flight against the house rule takes neither. RACE-27
  claims `refly`: a shared flight is flown again, and the rival gets the replacement with the merge.
  RACE-29 (R1-28) claims `gameplay-mods`: a game with ticked mods refuses an install with others and
  counts their parts; RACE-17's and SITES-2's games have mods too.
  RACE-28 (R1-29) claims `load-rule`: F9 and the Load windows open only a save made in a flight that still
  has every merged flight of the game.
  RACE-42 (R7-11) claims `save-lock`: a save of the game opens only in a KSP with Parsek, from the Load
  windows, with F9 and from the main menu.
  RACE-6 (T-39) claims `two-saves` (a flight committed in one save reaches another through the
  shared folder, and the orbit stock paid in it reaches the other board) and `quickload-drop` (both leave
  the race when their player loads a save from before the flight and plays on; the seam's own load is not
  held by the load rule).
  RACE-2 (T-24) claims `import`: a shared folder with conflict copies, a half-synced share and one of a
  newer Parsek is taken in as far as it can be trusted.
  RACE-3 (T-26) claims `rival-ghosts`: a rival's shared flights are in another player's game at their
  dates, are no vessels, and are still there after a rewind. RACE-12 (T-33) has a ship that was really
  flown (the folder RCA-1 left), from its climb to its recovery.
  RACE-4 (T-27) claims `isolation`: one session played from one save without rivals and with them leaves
  the same save.
  RACE-8 (T-25) claims `export`: what a player shares while the shared folder is away goes out later
  under its own number, and his files in the folder are put back when somebody changed or deleted them.
  RCA-1, RCB-1 and RCA-2 (T-50, T-53) claim `campaign`: two careers fly the scripted career's own
  flights in one race, in turn, and a first changes hands to the earlier day. RCB-2 to RCB-5 and
  RCA-3 to RCA-5 (T-57) carry both careers on to the Mun.
  RCI-1 to RCI-9 (T-55) claim `integration`: single-player lanes with rewinds, Re-Flys, loads, a save
  switch and a route keep every pin in a race with a rival in the air, and share what is committed.

The existing 68 in-game test categories are the canary layer over these
dimensions; the full list is in the mining report and in
`Source/Parsek/InGameTests/`.

## 2. Atomic mission blocks (B1-B10)

Smallest flights that together touch the most dimensions. Each block lists
its fixture shortcut (synthetic recording or stock Scenario save).

| Block | Mission | Dimensions | Fixture shortcut |
|---|---|---|---|
| B1 | Pad hop: launch, hop, land 2km, revert-merge | D1,D2,D4(atmo),D6,D7(SRB+chute),D13 | Flea Flight synthetic #3 |
| B2 | Ascent to LKO, hold attitude, commit | D3(orbital),D6,D13,D14 | Orbit-1 synthetic #6 |
| B3 | EVA branch: pad craft, EVA, walk, board | D1(EVA),D5(EVA),D12 | PadWalk synthetic #1; stock "EVA in Kerbin Orbit" for orbital variant |
| B4 | Undock split in orbit, both children live | D5(undock,BG),D6(tree),D9(RP) | Undock tree synthetic #9 |
| B5 | Stage AB stack: B to orbit, A debris | D5(staging,TTL),D9(RP multi) | - |
| B6 | Rendezvous + dock + transfer + undock | D5(dock),D7(dock),D10(candidate),D8(manifest) | stock "Space Station 1" scenario save (target pre-exists) |
| B7 | Mun transfer, land, return | D3,D4(SOI),D14(Mun) | stock "Mun Orbit" + "Powered Landing" saves skip legs |
| B8 | Loop B7 tree as mission, phase-locked | D6(loop),D11(span,phase) | inject committed B7 tree |
| B9 | Crash A from B5, rewind, re-fly, merge | D9(full),D8(recalc) | inject tree with Crashed sibling + RP |
| B10 | Career passive safety: stock actions only, warp, scene change, cold load | D8(all),D14(career),D16 | fresh career save |
| B11 | Mun ORBIT: transfer, capture burn, park, commit while parked in the Mun SOI | D1(commit-in-foreign-soi),D3,D4,D14(mun) | b2-lko-craft (shared with B2/B4/B5/B6) |
| B12 | Minmus ORBIT: the B11 machine on the minmus axis | As B11 with D14 minmus | b2-lko-craft |
| B13 | Mun LANDING: the B11 machine plus a MechJeb untargeted descent, a settled landed dwell, and a commit ON THE SURFACE | D1(commit-landed-foreign-body),D3,D4(surface-stationary),D14(mun) | b2-lko-craft (shared with B2/B4/B5/B6/B11) |
| B14 | Minmus LANDING: the B13 machine on the minmus axis | As B13 with D14 minmus and D4(surface-mobile) in place of surface-stationary | b2-lko-craft |
| B15 | Eve interplanetary FLYBY (INWARD transfer): the B7 machine and param set with targetBodyName=Eve | D3,D4,D14(eve,soi-count,warp-high) | b2-lko-craft (shared with B2/B4/B5/B6/B7/B11-B14) |
| B16 | Eve ORBIT: B7's five interplanetary params AND B11/B12's capture tail in one mission - capture + park + commit after a HELIOCENTRIC traverse | D1(commit-in-foreign-soi),D3,D4,D14(eve,soi-count,warp-high) | b2-lko-craft |

B10 requires almost no flying and covers the historically most destructive
regressions (R1/R2/R4-R7 below).

B11/B12 ARE THE ROADMAP'S "B8 Mun/Minmus ORBIT missions" ITEM. The roadmap used
the informal label "B8", which collides with this table's existing B8 (loop the
B7 tree as a mission) and would also have collided with B9 / B10; B3 is likewise
taken by the EVA branch. The ORBIT lane is therefore B11 (Mun) + B12 (Minmus),
and `autotest-status.md`'s roadmap entry names those ids. The lane's whole
reason to exist is the END STATE, not the flight: every other lunar /
interplanetary case (B5 Mun flyby, B6 Minmus flyby, B7 Duna flyby) passes
THROUGH a foreign SOI and comes back or continues, so none of them ever
exercises the commit path, the terminal classification, or the
background-recording handoff for a tree whose recording CLOSES while the vessel
is in orbit around another body. B11/B12 close and commit exactly there, which
is why they claim the new D1 `commit-in-foreign-soi` value.

B13/B14 ARE THE ROADMAP'S "Mun/Minmus LANDING missions" ITEM, and they take
the next free ids for the same reason B11/B12 did. They are the B11/B12 machine
with one more param, `landingEnabled`, and they exist for an end state neither
the flyby nor the orbit lane reaches: a recording that ENDS **LANDED ON ANOTHER
BODY**. B11/B12 close in ORBIT around a foreign body and B1/B4 land on KERBIN,
so nothing in the suite exercises the `Landed` terminal classification for a
foreign-body tree, the SURFACE-class TrackSections the environment classifier
only reaches on an AIRLESS body (`Approach -> Surface*`, unreachable where an
atmosphere classifies first), the landing-leg part events, or the landed-vessel
ghost / playback surface. That is why they claim the new D1
`commit-landed-foreign-body` value and the two previously unclaimed D4 surface
classes - `surface-stationary` on B13 and `surface-mobile` on B14, each claimed
by the scenario whose flight MEASURED that class and gated by a class-specific
log token, because which class a touchdown confirms is `srfSpeed > 0.1` at the
confirm frame and not a property of the lane.

B15/B16 ARE THE ROADMAP'S "Eve flyby (cheap B7 clone)" CANDIDATE, promoted and
widened to a pair, and they take the next free ids for the same reason B11-B14
did. Unlike the three lanes above them, THEY CLAIM NO NEW DIMENSION VALUE and
they add NO new machine code: B15 is B7's exact param set re-valued for Eve, and
B16 is that set unioned with B11/B12's capture tail. The union is the only thing
here that had never been flown, and it needed no third mechanism because the two
param groups are read by disjoint parts of `mlib.b5_decide` (interplanetary
shapes everything before the target SOI, capture shapes everything after it).

BE SKEPTICAL ABOUT WHAT THIS PAIR BUYS - the specs are, and so should this
table be. A plain Eve flyby re-exercises B7's cross-SOI surface at a different
body, and an Eve capture re-exercises B11/B12's commit-in-foreign-SOI at a
different body; both are MULTIPLIERS on the D14 axis, not new mechanisms. B16's
one genuinely unclaimed surface is that the capture tail runs after a
HELIOCENTRIC traverse - two SOI transitions and an arrival v_inf ~4x the Mun's -
so the committed tree's terminal orbit body is reached from interplanetary space
rather than from inside the home system.

THE THING EVE COULD HAVE BOUGHT, AND DELIBERATELY DOES NOT. Eve has the deepest
atmosphere in the stock system (90 km) and is the only non-Kerbin body this
craft can reach that has one, so a NON-KERBIN ATMOSPHERIC TrackSection is real
unclaimed coverage - B13/B14 bought only the airless `Approach -> Surface*`
path. Neither B15 nor B16 claims it, for three stacked reasons recorded in the
B15 spec: the profiles pass at 1,000 km and park at 5,000 km, nowhere near air;
the recorders early-return on `isOnRails` / `packed`, so a packed high-warp pass
emits no Atmospheric section anyway; and - the blocker that outlives the other
two - NO EMITTED LOG LINE PAIRS AN ENVIRONMENT CLASS WITH A BODY NAME, so the
claim is not even assertable today. A follow-up aerobraking variant would first
need a Parsek change adding `body=` to the `TrackSection started:` format
string, mirroring the B13 `terminalOrbitBody` fix.

B8 additional assertion (loop first-run-is-real, D18): after 3 loop cycles
plus one rewind re-cross of the spawn window, exactly ONE real vessel with
the recording's spawn PID exists (save parse).

Investment note (from design-doc re-review): the test-coverage matrix
already rates recording/boundary detection Strong across all modes; the
destructive bug mass sits in career economy, save integrity, routes x
rewind, and map render. Marginal flying hours beyond B1-B7 go to B10, the
L-track, playback sessions, and the F-series - not to more recorder
breadth.

## 3. Scenario ladder (repo design-doc scenarios x community archetypes)

Tiers 0-5. Repo scenarios (S*) from design docs; community archetypes (A*)
from the mission-ladder survey with automation-readiness:
TRIVIAL = one MechJeb/kRPC.MechJeb call; SCRIPTED = public script exists;
HARD = hand-build; IMPRACTICAL = human needed.

### Tier 0 - pad / trivial (TRIVIAL)
- S0.1 pad hop + end-spawn ghost (B1); S0.2 pad-walk EVA ghost; S0.3
  suborbital arc + chute; S0.4 destroyed-near-KSC fallback sphere.
- A1 hover/hop, A2 suborbital (kRPC tutorial script + craft).

### Tier 1 - orbit, one vessel (TRIVIAL/SCRIPTED)
- S1.1 ascent to orbit + orbital-attitude spawn; S1.2 island cruise landed
  spawn; S1.3 close-spawn 250m offset; S1.4 Gloops airshow loop.
- S1.5 rewind loop (core loop, D18): fly B1, commit, warp past EndUT
  (vessel spawns), quicksave, rewind via seam, assert vessel stripped,
  ghost replays, vessel re-spawns at EndUT situation-corrected; crew
  re-reservation + resource reset against the ledger oracle.
- A3 LKO (MechJeb ascent), A5 exact-orbit satellite deploy (contract
  params), A4 orbital EVA (HARD - jetpack control).

### Tier 2 - multi-vessel split, one mission (SCRIPTED)
- S2.1 undock split two children; S2.2 mid-flight EVA branch; S2.3 staging
  with recoverable booster; S2.4 destruction-test tree (one child destroyed).
- A6 rendezvous (MechJeb), A7 docking (TRIVIAL small craft; HARD large),
  A14 rescue/tourist chain (ElWanderer kOS scripts).

### Tier 3 - loop / mission / single-body SOI (SCRIPTED)
- S3.1 Mun mission whole-tree loop phase-locked; S3.2 pad-aligned
  launch+orbit loop; S3.3 Kerbin-Duna re-aim loop (synodic); S3.4 drop-pod
  fork loop with camera handoff; S3.5 eccentric target re-aim (Eeloo/Moho).
  NOTE: S3.3/S3.5 (and R10-R12) target the re-aim subsystem which is
  actively in flux (launch-escape seam failed playtest, cross-SOI kink
  open, Lambert-reliability branch in progress); they enter the coverage
  ledger under the expected-fail/quarantined-by-known-bug state keyed to
  todo-doc bug IDs, so they cannot poison nightly triage.
- A8 Mun flyby free-return, A9 Mun landing, A10 Minmus landing,
  A16 Duna round trip.

### Tier 4 - rewind / re-fly / cross-tree / station (mixed)
- S4.1 re-fly crashed booster (supersede + tombstone); S4.2 re-fly stranded
  EVA kerbal (RETIRED by the 2026-09-27 owner ruling: Re-Fly is for vessel
  separations only, an EVA never gets a Rewind Point); S4.3 4-probe constellation deploy + later flies; S4.4 station
  rendezvous phase-locked loop; S4.5 cross-tree partner-journey loop;
  S4.6 land+dock dual constraint.
- S4.7 chain rewind (D18, the paradox-prevention scenario): commit B6
  (docked to pre-existing station), rewind before its StartUT, assert
  (i) station despawned + ghosted (log contract + kRPC vessel list),
  (ii) docking physically impossible during ghost window (no dock events),
  (iii) at tip UT combined vessel spawns with the ORIGINAL station PID
  (save parse), (iv) with a second committed docking, intermediate spawn
  at link 1 suppressed and ghost mesh transitions (12.9.5).
- S4.8 time jump (D18): 80m rendezvous approach to a ghost (injected chain
  fixture), TimeJump via seam, assert relative position delta within
  tolerance, SMA/ecc/inc unchanged, MNA-at-epoch shifted exactly by delta,
  earlier tips auto-spawned (14.6), jump-then-rewind leaves no state.
- A13 station assembly (multi-launch dock), A15 asteroid claw (HARD),
  Apollo-style (compact 2-dock + Mun SOI - best mid-tier torture test).

### Tier 5 - career + routes + layered rewinds (the end goal)
- S5.1 KSC-station supply route full cycle; S5.2 hub-and-spoke chained
  routes; S5.3 inter-body Nth-window route; S5.4 multi-stop + round-trip
  pair; S5.5 Jool-5 multi-moon loop; S5.6 route x rewind interaction;
  S5.7 grand career oracle run (see L-track in the plan).
- A19 Jool-5 single leg (flagship many-SOI test), Kessler swarm (N
  satellites for simultaneous-ghost stress). A18 Eve ascent, A11 rover,
  A12 SSTO, A17 ISRU: HARD, defer; A20 grand tour: IMPRACTICAL, segment.
- **Loop-render coverage toward "any origin, any destination"**: the class
  taxonomy, gap register and ranked sequencing live in
  `autotest-roadmap.md` -> "The loop-render coverage program", which is also
  the single home for those lanes' scenario-id reservations (that doc owns the
  direction; this catalog gains the scenario blocks as lanes are authored).
  Tier 4's S4.4 above (station rendezvous phase-locked loop) is subsumed by
  that program's first gap - track it there, not under both ids.
  - **G3a surface endpoints, authored 2026-08-21, PENDING THEIR FIXTURES.**
    The first loop subjects in the suite that do not end at an ORBIT; below
    atmosphere there is no conic, so these lanes pin the owned descent
    polyline and the suppressed-icon marker fallback rather than a proto
    orbit line. Neither needs a new B id - both producers are committed and
    live-proven, and what is missing is a HARVEST, not a flight capability.
    - V22M / V22T / V22K - Kerbin surface arrival over
      `kerbin-splashdown-recorded` (harvest `--keep-parsek` from a
      `B4-reentry-splashdown` re-fly). A launch-body-only loop, so the
      pre-registered road is faithful fixed cadence and the lane gates on
      nothing there. **V22K is the first V lane ever to use the KSC render
      host**, whose Kerbin gate a surface subject is the first to make
      non-vacuous.
    - V23M / V23T - Mun landing over `mun-landing-recorded` (harvest from a
      `B13-mun-landing` re-fly). V6 with the endpoint moved from orbit to
      surface: the same Kerbin -> Mun phase-lock road, one shape dimension
      changed, and its own A/B control. No KSC half - that host is vacuous
      for a non-Kerbin subject.

## 4. Regression replay list (R1-R26)

Historically bug-producing situations, highest value first. Full citations
in the mining report; bug sources are todo-and-known-bugs.md + v7 archive.

| # | Scenario | Systems |
|---|---|---|
| R1 | Pure-stock career play: science/funds must not drift (BUG-A/B) | D8,D14 |
| R2 | Cold-load established career: no economy wipe at UT=0 (BUG-F) | D8,D16 |
| R3 | Stock Revert must not delete unrelated live craft (BUG-H) | D9,D13 |
| R4 | First atmosphere crossing: no world-record recalc freeze | D8,D4 |
| R5 | Discard recording: contract/science/milestone earned live survives | D1,D8 |
| R6 | Scene change: no silent facility-upgrade refund | D8 |
| R7 | Stock contract re-fire: no N-fold reward bake | D8 |
| R8 | Loop Mun leg, warp through orbit-raise gap + SOI (warp-reseed-lag) | D6,D14 |
| R9 | Quickload mid-recording then commit (Limbo tree serialization) | D1,D16,D9 |
| R10 | Re-aimed heliocentric transfer renders in-plane | D11 |
| R11 | Re-aim transfer line reaches destination (no arc-clip truncation) | D11 |
| R12 | Span>synodic re-aim: correct transfer at EVERY relaunch | D11 |
| R13 | TS Fly loads right vessel with ghost trajectories | D6,D15 |
| R14 | Route ghost docks recorded station, not 20km copy; no dup ghost | D10,D6 |
| R15 | Route rewind: funds spent must re-deliver goods | D10,D9 |
| R16 | Route to full destination holds, no debit-then-drop | D10 |
| R17 | Multi-module inventory delivery fills beyond first container | D10 |
| R18 | EVA spawn walkback clears overlapping endpoint | D13,D1 |
| R19 | Dock/undock: no triple identical-UT structural snapshots | D5,D2 |
| R20 | Stand-in kerbal not duplicated across live vessels | D12 |
| R21 | Static GameEvent OnLoad NRE must not wipe recording index | D16 |
| R22 | OnSave must not hollow a save whose load faulted | D16 |
| R23 | Committed-restore-clone discard reverts cleanly | D1 |
| R24 | TS ghost icon must not circle underground on clipped orbit | D6 |
| R25 | Save-load-into-flight with BTW/Waterfall: no NRE flood | D14,D17 |
| R26 | Waterfall SWE !EFFECTS{} does not kill ghost plumes | D17,D7 |

The done/ archives hold 300+ resolved bugs; this list is the rotation seed,
extend as tiers come online.

R13 caveat: kRPC's `active_vessel` setter does NOT pass through the patched
stock handlers (MapContextMenuOptions.FocusObject.OnSelect /
SpaceTracking.FlyVessel), so R13 certifies the wrong code path unless the
command seam's SimulateStockSwitchClick command (arms the real
StockActionIntentMarker) is used. Do not claim switch-segment coverage
without it.

## 4b. Fault-injection family (F-series, never-corrupt contract)

Cheapest severe-bug coverage in the catalog: boot cycles only, no flying.
Sources: flight-recorder design 19.2-19.7, storage safe-write,
PreParsekBackup, merge journal.

| # | Fault | Assert |
|---|---|---|
| F1 | Truncated .prec | recording shown "damaged", no partial parse, zero loss elsewhere, log contract line |
| F2 | Deleted _vessel.craft | "missing data" state, tree intact |
| F3 | Wrong-generation sidecar | reject with reason generation-older/newer, rest of save loads |
| F4 | Cycle-injected tree topology | rejected, no chain-walker hang, no ghosting, no loss |
| F5 | Kill during safe-write | .tmp recovery on next load, no hollowed file |
| F6 | First cold-load backup | pre-Parsek sibling save exists and is pristine |
| F7 | Crash after merge-journal phase X (test command CrashAfterJournalPhase) | RunFinisher rolls back or completes per phase, for every X |
| F8 | Stale .pann vs regenerated .prec | annotation consistency invariant flags it |

## 5. Fixture sources

### 5.1 Stock Scenario saves (ship with KSP, version-matched, zero flying)
Space Station 1 (docking target pre-built), Mun Orbit, Mun Rover, Powered
Landing, Impending Impact, ARM_Asteroid1/2 (claw), Refuel at Minmus,
Prospecting Eeloo, Exploring Gilly, Jool Aerobrake, EVA in Kerbin Orbit,
EVA on Duna, Dynawing Re-entry / Final Approach, Transmissions.
Enumerate live from `KSP/Scenarios/*.sfs`. Highest value: Space Station 1,
Mun Orbit, Powered Landing, ARM_Asteroid1, Dynawing Final Approach - each
isolates one recorder-critical maneuver with no ramp-up flight.

### 5.2 Craft files (pin exact files in repo)
- kRPC tutorial craft (co-designed with their scripts): suborbital +
  LaunchIntoOrbit.craft - default for Tier 0/1.
- Bundled stock craft: Kerbal X (LKO/Mun), Kerbal 1/2 (suborbital),
  Dumpling (satellite), Aeris 4A (SSTO, defer), Acapello + Dynawing
  (Making History; Apollo-style and shuttle profiles).
- KerbalX only as last resort; verify stock-parts-only.

### 5.3 Synthetic recordings + injected saves
The existing `docs/dev/synthetic-recordings.md` library (pad walk, Flea
Flight, suborbital, destroyed-vessel, Orbit-1, close-spawn, island cruise,
undock trees #9-11) plus `InjectAllRecordings` remain the zero-flight
fixture path for playback-facing tests and D9 base states (inject a tree
with a Crashed sibling + RP for re-fly scenarios).

### 5.4 Autopilot scripts (external, per archetype)
- kRPC.MechJeb: ascent, maneuver, rendezvous, docking, landing (one call
  each) - primary for Tiers 0-3.
- Art Whaley kRPC demos (rendezvous.py, docking), kRPC official tutorials.
- kOS: RAMP (xeger/kos-ramp, near-turnkey launch/node/rendezvous/dock/land),
  ElWanderer kOS_scripts (satellite/tourist/rescue boot scripts), KSLib
  (MIT building blocks).

### 5.5 Known autopilot failure modes (build detection into the harness)
- MechJeb ascent: warp stutter during coast (noisy velocity), weak on
  low-TWR/wobbly stacks.
- MechJeb landing: arms only below altitude threshold, can silently abort
  or brake late (overshoot); worse with atmosphere.
- MechJeb docking: reliable only for small RCS-balanced craft - keep test
  craft small or budget retries.
- Timewarp entry can shift orbit params in edge cases; guard recorder
  assertions around warp transitions.

## 6. What simple missions CANNOT reach (needs multi-session orchestration)

- Re-fly merge / supersede / tombstone / journal crash recovery (2+ sessions
  + quicksave reload, or injected base state).
- Cross-tree foreign dock / partner journey (two independent launches).
- Supply routes end-to-end (committed dock run first, then N loop cycles
  across warp and save/load to observe dispatch, escrow, recovery credit).
- Multi-stop / multi-origin / round-trip / inter-body routes (multi-window,
  game-days of UT).
- Re-aim per-window correctness over many synodic windows.
- Multi-moon config hold (needs a Jool-5-shaped tree fixture).
- Loop self-overlap expiry and the 20-copy cadence cap (several relaunch cycles under warp).
- Ledger recalc-from-UT=0 with many actions at distinct UTs.
- Quickload/rewind against in-progress recording (save-state manipulation).
- Warp-reseed-lag (scripted high-warp crossing of specific gaps).
- Cold-load / OnSave fault injection (process restarts).

Harness implication: three fixture tiers - (a) autopilot-flown atomic
blocks, (b) injected synthetic base states, (c) multi-session orchestration
scripts (fly-commit-restart-observe).
