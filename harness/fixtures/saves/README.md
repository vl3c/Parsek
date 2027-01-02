# Career ledger fixtures (M-B3)

> **Craft files:** a craft flown by two or more of these fixtures is committed once
> in `../ships/` and overlaid into the staged save's `Ships/VAB/` per
> `../shared-ships.toml`. Add a manifest row rather than copying a `.craft` into a
> fixture; `SharedShipsManifestTests` reds on a re-introduced copy. See
> `harness/README.md` -> "Fixture saves and the shared craft library".

File-constructed, synthetic, pure-stock save templates for the L1 ledger-accuracy
scripts and B10. Built headlessly (no KSP launch) by trimming the cleanest existing
CAREER dev save down to a deterministic clean-slate KSC. Source template: the dev
install `test career` save (KSP 1.12.5), reset per the M-B3 operator checklist in
`docs/dev/todo-and-known-bugs.md`.

Each fixture is `persistent.sfs` + `persistent.loadmeta` + `AddOns/DistantObject/Settings.cfg`
(the derived-by-construction fixtures `coalescer-pad`, `career-earned-ksc`,
`mun-escape-probe-stack`, `graze-high-probe-stack`, `graze-low-probe-stack`,
`minmus-crossing-stack`, `mun-fall-target-stack`, `root-autostrut-stack`,
`satellite-carrier-lko`, `satellite-carrier-painted`, `docked-pair-one-key-lko`, `eva2-lko-descent`, `eva2-lko-spectrometer`, `gs1-armed-chute-drop` and `gs1-low-chute-drop` carry no
`AddOns/`; nothing in the harness reads it).
No craft in flight, no active/offered contracts, no completed milestones, no unlocked
tech beyond the mode default `start` node, all facilities at level 0, no Parsek footprint
(no `Parsek/` dir, no `ParsekScenario` SCENARIO node, no `ParsekSettings` custom-param),
default career difficulty multipliers (all 1.0). Third-party mod SCENARIO nodes
(`Trajectories`, `Tracking_Persistence`) stripped; `start` tech node parts reduced to a
pure base-stock set (ReStock / Making-History parts dropped).

### Known artifact: ReStock shroud names on stock parts (visual only)

The donor craft were saved on the ReStock dev install, and stock `ModuleJettison` persists
the mesh name it resolved there (`activejettisonName`). On the stock-minimal automation
instance that name does not exist, so the shroud or fairing stays visible on the live
vessel even though `isJettisoned = True`. The cause is in stock code (decompiled KSP
1.12.5): in flight, `LoadJettisonMeshState` looks the transform up by the persisted
`activejettisonName` only. On a miss `FetchActiveMeshTransform` falls back to a null
`jettisonTransform`, so `SetupJettisonState` has no object to hide. The drag cube is still
set to the jettisoned state. The editor re-resolves the name from the cfg `jettisonName`,
which is why a craft launched from the VAB looks right.

What you will see: the RT-5 Flea (`solidBooster.sm.v2`, persisted `ShroudSRB`, stock mesh
`shroud`) on the "Jumping Flea" shows its bottom skirt in every lane whose save carries
that name. That covers `b1-pad-craft`, the `career-*-pad*` saves derived from it,
`k2-held-kerbal-pad`, `preparsek-untouched-career` and `refly-a-recorded`. The same
artifact appears on `HeatShield2` (persisted `HeatShield25Fairing`, stock mesh `fairing`)
in `b2-lko-craft`, `duna-one-recorded`, `duna-park-recorded` and
`interbody-route-recorded`. Parsek ghosts do not show it. `GhostVisualBuilder` resolves
the cfg `jettisonName` and honours the snapshot's `isJettisoned`, so a ghost of the craft
has no skirt while the live vessel does. A vessel that Parsek spawns from a snapshot
carries the persisted name verbatim and looks the same as the live vessel, which is
faithful to stock. Not a Parsek defect. The fixtures are deliberately left as they are:
re-resolving the name would change the live part's shape, which every measured flight pin
on these saves was taken with. Observed on HC-2 `2026-10-03_1533`.

## fresh-career (GAME Mode = CAREER)

Shared by B10 + the four career L1 scripts (hire / dismiss / research / upgrade) +
`R7c-rewind-spacecenter`, and the derivation base for `career-pad-craft` (and, below
that, `career-science-pad` / `career-earned-pad`, and below `career-science-pad` again,
`career-contract-pad`) and for `strategy-career`.

**Its `rep = 0` is load-bearing DOWNSTREAM, not just here.** KSP's granular reputation
curve is state-dependent, and `CL-2-pod-impact-ledger` - which flies `career-pad-craft`,
derived from this save - pins KSP's OWN post-curve digits as an EXACT-DIGIT logContract
regex: `Added -9.999828 (-10) reputation: 'VesselLoss'`, plus
`Added 0.9999995 (1) reputation: 'Progression'`. Measured against `oracle.apply_rep_curve`
as of PR #1508's residual-step port - which now reproduces that Progression pin to all
seven printed digits at rep 0, so it is a calibrated instrument rather than an analogy -
a -10 nominal lands at -9.9996061 from rep 0 against -10.0001546 from rep 25, a 5.5e-4
shift and ~500x the last printed digit. Note which surface binds: the oracle's reputation
FACET would NOT red (5.5e-4 sits far inside its 0.1 tolerance); the exact-digit regex is
what would have to be re-flown. A consumer that needs a nonzero reputation therefore gets a SIBLING
(see `strategy-career`), never a seed here; `FreshCareerStaysUnseededTests` in
`harness/lib/test_strategy_career_fixture.py` is what makes that a red rather than an
argument.

| Facet | Pinned value | Read by |
| --- | --- | --- |
| Funding funds | `500000` | `CareerSaveParser` seed (hasFunds) |
| ResearchAndDevelopment sci | `100` | seed (hasScience) |
| Reputation rep | `0` | seed (hasRep) |
| Facilities (all 10) | `lvl = 0` (level 0) | facility facet |
| Roster (hired crew) | EXACTLY Jebediah / Bill / Bob / Valentina Kerman (4 Crew, 0 assigned, 0 Parsek reservations/stand-ins) | hire cost curve input |
| Applicant (hire target) | `Verhat Kerman` (Engineer) | `L1-hire-kerbal-career` step arg |
| Dismissable kerbal | `Bill Kerman` | `L1-dismiss-kerbal-career` step arg |

Author constants declared in the specs (assert `expected == save` on the touched pool).
THIS TABLE IS THE LEDGER for the specs' `VERIFY-PENDING-OPERATOR` markers - a spec
claiming outstanding operator work and a row here reading **VERIFIED** cannot both be
right. On 2026-07-31 TWO specs were in exactly that state (`L1-research-node-career`,
and `-science` riding its constant). The other two stale tags failed the other way:
this table AGREED with them and both were wrong together (hire, upgrade-facility), which
is worse - a ledger that agrees with a stale spec proves nothing. Keep the two in step:

| Spec | Constant | Status |
| --- | --- | --- |
| `L1-research-node-career` | `basicRocketry` science = `-5.0` | **VERIFIED**: the source save's `basicRocketry` Tech node carried `cost = 5` (stock 1.12.5 tech data). |
| `L1-hire-kerbal-career` | hire funds = `-62113.0` at hired-count 4 | **VERIFIED** 2026-07-31 off run `2026-07-23_1952`: the GameVariables recruit-cost curve measured -62113, NOT the -24000 guessed here. The spec was corrected on the live run (`L1-hire-kerbal-career.toml`, "LIVE-CONFIRMED (2026-07-23)"); this row was not, and stayed wrong for eight days. |
| `L1-upgrade-facility-career` | Tracking Station level 0->1 funds = `-150000.0` | **VERIFIED** 2026-07-31: the first live run's ledger math passed at exactly -150,000 with hardDivergences=0 (that run red'd only on a since-fixed `FacilityUpgraded` logContract); green at `2026-07-23_1955`. |
| `L1-dismiss-kerbal-career` | all pools = `0.0` | pool-neutral (stock does not refund a hire). |

Budget check: `500000 - 150000 (upgrade) - 62113 (hire) = 287887 >= 0`. (Was written
against the guessed 24000 hire cost; still comfortably positive at the measured one.)

## career-observatory (GAME Mode = CAREER, derived from fresh-career)

The RBD-1 host on `modded-discovery`. `harness/tools/build_career_observatory.py` adds one facility
node to `fresh-career`, `SpaceCenter/Observatory` at level 0, as stock writes it for a career started
with ResearchBodies; without it stock puts the building at its top level. `--check` runs in
`harness/lib/test_modded_discovery_fixture.py`.

## career-pad-craft (GAME Mode = CAREER, 1 VESSEL)

The first CAREER save in the repo carrying a flyable craft (roadmap item R11). Built for
`CL-1-pod-impact`, the crew-loss atom (absorbed into `CL-2-pod-impact-ledger` on
2026-10-14, which flies the same mission on it), and available to any later scenario whose
subject is a career-ledger consequence of a FLIGHT rather than of a KSC button.

Built BY CONSTRUCTION, headlessly, by `harness/tools/build_career_pad_craft.py` - no
forge flight and no operator session. `python harness/tools/build_career_pad_craft.py
--check` re-verifies every post-condition against the COMMITTED bytes, so a reviewer can
confirm the fixture is what the recipe produces without regenerating it. That path
is WIRED, not decorative: `FixtureDriftTests` in
`harness/missions/lib/test_cl1_crew_loss.py` runs the same verify in-process AND
re-runs the splice over the current inputs, asserting byte-identity with the
committed save - so a change to `fresh-career` or `b1-pad-craft` reds in the suite
instead of drifting silently into a live flight.

Exactly three edits against `fresh-career`'s save, plus a `persistent.loadmeta`
restamp (vessel count + UT; every other loadmeta field is unchanged because the
splice moves no pool):

1. `fresh-career`'s empty `FLIGHTSTATE` replaced by `b1-pad-craft`'s, with every
   non-`Ship` `VESSEL` dropped (that removes one `type = SpaceObject` asteroid, which
   `fresh-career`'s own `DiscoverableObjects` scenario never registered and which would
   otherwise be a free variable in any consumer's `expectations.recordings.count`).
   `activeVessel` re-indexed onto the surviving ship.
2. The `ROSTER` row for `Jebediah Kerman` replaced by `b1-pad-craft`'s, so it is the
   `state = Assigned` row KSP itself wrote alongside this exact vessel.
3. The donor's INERT `SCENARIO{name=ParsekScenario}` node (7 lines: `scene`,
   `missionHideArchived`, `gameStateEventCount`; no recordings, no trees, no ledger
   state) copied in. **This is load-bearing and it cost a flight to learn.**
   `fresh-career` deliberately carries no Parsek footprint, which is right for the
   four L1 scripts because they enter through the seam's SPACECENTER route, where
   `LoadGameImpl` writes `persistent.sfs` after `UpdateScenarioModules`
   (autotest-status known-gate 6). The FLIGHT focus route does not. CL-1 flight 1
   (2026-07-28) flew the whole profile correctly and produced ZERO recordings: not
   one `[Scenario]` line in the collected KSP.log, and no `ParsekScenario` node in
   the produced save, so `OnSave` never ran. Every fixture that has ever flown
   carries this node; the only ones without it are the three never-flown `fresh-*`
   KSC templates. A POPULATED node is also what suppresses `PreParsekBackup` at
   load, so an emptied one would be a different and untested shape.

The craft is copied VERBATIM - same `pid`, same `persistentId`, same parts, same
`stg = 2`, same `automateSafeDeploy = 0` on the chute - so `b1-pad-craft`'s MEASURED
flight profile applies to it byte for byte.

| Facet | Pinned value | Why it matters |
| --- | --- | --- |
| Mode | `CAREER` | a SANDBOX death cannot exercise the ledger at all. NOTE: the CL-1 atom asserted nothing about the ledger (its commit was unreachable without a scene exit); `CL-2-pod-impact-ledger`, which absorbed it on 2026-10-14, carries the ledger block; career still matters here because `MissingCrewsRespawn` decides the kerbal's terminal roster reading, and because the run MEASURES the career-milestone terms the ledger extension needs |
| Funding / RnD / Reputation | `500000` / `100` / `0` | inherited from `fresh-career`; the ledger-oracle seed |
| Facilities (all 10) | `lvl = 0` | inherited |
| Vessel | stock "Jumping Flea" (mk1pod.v2 + parachuteSingle + 2x GooExperiment + solidBooster.sm.v2 + fins), `sit = PRELAUNCH` on the LaunchPad | `stg = 2`, booster at `istg = 1` and chute at `istg = 0`, so ONE stage activation ignites the booster and leaves the chute stowed |
| Crew | `Jebediah Kerman`, `state = Assigned`, aboard the pod | `type = Crew` is load-bearing: kRPC `GetKerbal` scans `CrewRoster.Crew` |
| `MissingCrewsRespawn` | `False` (inherited) | with it off the kerbal settles at `Dead`; with it on stock walks `Dead -> Missing`. CL-1 pins the FIRST hop for that reason |
| Parsek footprint | none | keeps the analyzer's Forbid gate clean, and leaves `KerbalsModule.IsManaged` no reservation to claim (a claimed kerbal's `CrewStatusChanged` emit is SUPPRESSED) |

No tech-tree edit is needed: a persisted `VESSEL` node loads regardless of unlock state,
and every part on this craft is in the stock `start` node anyway.

The spec-to-fixture pairing (crew name aboard, Assigned, career, one vessel, respawn off,
no Parsek footprint) is gated by `SpecFixtureSyncTests` in
`harness/missions/lib/test_cl1_crew_loss.py` - nothing else checks it, and getting it
wrong costs a live flight to discover.

## career-science-pad (GAME Mode = CAREER, 1 VESSEL)

`career-pad-craft` with a DIRECT antenna and the ElectricCharge to spend on it. Used by
`L3-career-science-recover`, the post-fix career forge - the first scenario in the suite
that makes a career EARN rather than SPEND.

**WHY IT EXISTS, and it cost two flights to learn.** kRPC filters transmitters by
`IScienceDataTransmitter.CanTransmit()`, and stock `ModuleDataTransmitter.CanTransmit()`
returns false for `antennaType == INTERNAL` BEFORE it consults CommNet at all. The
Jumping Flea aboard `career-pad-craft` carries exactly one transmitter - `mk1pod.v2`'s
built-in INTERNAL antenna - so **stock forbids transmitting science from that craft**,
and no re-fly changes it. `L3-career-science-recover` run `2026-08-19_1823` flew a
textbook mission (peak apoapsis 19,990 m, `LANDED`, all three experiments run) and still
terminated `transmit-credited-no-science`. That is the fixture-fault class
`design-autotest-mission-library.md` Amendment A describes, so the answer is a SIBLING
fixture, not another flight.

Built BY CONSTRUCTION, headlessly, by `harness/tools/build_career_science_pad.py` - no
forge flight and no operator session. `python harness/tools/build_career_science_pad.py
--check` re-verifies every post-condition against the COMMITTED bytes. That path is
WIRED, not decorative: `CareerSciencePadFixtureDriftTests` in
`harness/missions/lib/test_science_bench_recover.py` runs the same verify in-process AND
re-runs the splice over the current `career-pad-craft`, asserting byte-identity with the
committed save - so a move anywhere up the derivation chain (`fresh-career` ->
`b1-pad-craft` -> `career-pad-craft` -> here) reds in the suite instead of drifting
silently into a live flight.

**Exactly one edit** against `career-pad-craft`'s save: three additive `PART` nodes,
surface-attached to the pod and APPENDED after the existing eight, plus the `Title`
restamp. The `persistent.loadmeta` is unchanged because the splice moves neither the
vessel count nor the UT.

1. `SurfAntenna` (Communotron 16-S). The whole point: its cfg declares
   `antennaType = DIRECT`. 0.015 t.
2. `batteryPack` (Z-100, 100 EC).
3. `batteryPack` (Z-100, 100 EC).

**The batteries are not padding.** Stock charges `packetResourceCost` per `packetSize`
Mits, and both values come off the ANTENNA rather than the experiment - through a
`SurfAntenna` (2 Mits / 12 EC) the three experiments aboard cost 156 EC to transmit:
5 packets x 12 EC per Mystery Goo (10 Mits) twice, plus 3 packets x 12 EC for the crew
report (5 Mits). `mk1pod.v2` carries 50, and the 2026-08-19 flight measured that 50 as
UNSPENT at touchdown, so 50 is genuinely what a transmit would have had to spend - enough
for the crew report alone and for neither Goo. Two Z-100s take the craft to 250 EC, a
94 EC margin over the worst case. `transmitMinScienceGain` only needs ONE subject to
credit, so the margin is defense in depth rather than a prediction.

**Hand-authoring a PART node is the failure mode the automation-first fixture rule exists
to avoid, and this is not it.** `CAREER-FORGE-NEEDS-A-DIRECT-ANTENNA` named three
concrete hazards and the splice answers each mechanically rather than by care:
a fresh `persistentId` (assigned as fixed literals and asserted unique across the vessel,
along with `uid`); the `srfN` / `attN` strings (`srfN = srfAttach, 0` with `attm = 1`,
the shape the two Mystery Goos on this same pod already carry, and every parent /
surface-attach index is range-checked); and the `stg` renumber (**not needed** - every
spliced part is `istg = -1`, and appending after the last existing part means no existing
index moves, so no `parent`, `srfN`, `attN` or `sym` reference in the save is disturbed).
The pose is DERIVED, not typed: both position and rotation are the -x Mystery Goo's
measured pair carried through a rigid yaw about the pod's +Y axis, so the parts land on
free azimuths of a ring KSP itself authored. That made the FORGE route - author a
`.craft`, add a `FORGE-*` spec, fly it, harvest it - two flights of scaffolding for
something a byte-identity gate proves for free.

| Facet | Pinned value | Why it matters |
| --- | --- | --- |
| Mode | `CAREER` | inherited; a non-career save has no pools for the forge to move |
| Funding / RnD / Reputation | `500000` / `100` / `0` | inherited unchanged; the ledger-oracle seed |
| Facilities (all 10) | `lvl = 0` | inherited |
| Vessel | the base's Jumping Flea **byte for byte** (parts 0-7), plus `SurfAntenna` + 2x `batteryPack` at indices 8-10 | the byte-identity of the first eight is asserted, so B1's MEASURED flight profile still transfers and the six specs flying the base are untouched |
| Antenna | `SurfAntenna`, `antennaType = DIRECT` (part cfg) | the ONLY reason this fixture exists. `antennaType` lives in the cfg and never in the save, so the part NAME is the assertion |
| ElectricCharge | 250 (50 pod + 2x100) | 156 EC is what the three experiments cost to transmit; gated, not commented |
| Staging | `stg = 2` unchanged, every spliced part `istg = -1` | the chute-arming logic was measured against B1's stage list; an accidentally-staged part would silently edit it |
| Mass added | +0.025 t (0.94%) | MEASURED consequence is DRAG, not weight: peak apoapsis 15,599.8 m on run `2026-08-19_1912` against 19,990 m for the bare craft, a 22% loss. Both inside the flight leg's 6,000-30,000 m window; size any tightening against 15,600 |
| Crew | `Jebediah Kerman`, `state = Assigned`, aboard the pod | inherited; `type = Crew` is load-bearing for kRPC `GetKerbal` |
| Parsek footprint | none (inert `ParsekScenario` node only) | keeps the analyzer's Forbid gate clean; measured `RED=0` |

Both spliced part names are already in this save's purchased-parts set (the ProbesBeforeCrew
tree relocation puts `SurfAntenna` and `batteryPack` in the `start` node), and `verify`
asserts that rather than trusting it - a persisted `VESSEL` loads regardless of unlock
state, so a career fixture could otherwise quietly fly a part its career cannot build.

The spec-to-fixture pairing (career, one vessel, antenna aboard, inert ParsekScenario
node) is gated by `CareerSciencePadSpecFixtureSyncTests` in
`harness/missions/lib/test_science_bench_recover.py`.

## career-contract-pad (GAME Mode = CAREER, 1 VESSEL)

`career-science-pad` with its `Title` restamped and ONE new sidecar. Used by
`L5-career-contract-complete`, the first committed scenario that drives Parsek's
contract state machine past ACCEPT.

**WHY IT EXISTS.** `ContractsModule` has four transitions plus `PrePass`'s
synthetic-fail injection, and only `ProcessAccept` had a gate: `career-earned-pad`
carries a fixture-spliced `type = 5` row, and its builder's TRAP 3 explains why that
fixture must NOT also carry a terminal row. So the terminal side had to come from a
different fixture - and, to be worth flying, from the CODE rather than from another
spliced row.

**THE WHOLE FIXTURE IS THE SIDECAR.** The save differs from the donor on ONE line (the
`Title`), asserted so, which is what lets `L5` reuse every one of `L3`'s flight-leg
parameters and pools without re-measuring them. `Parsek/GameState/ledger.pgld` carries
exactly TWO `type = 5` rows and no terminal row of any kind.

| Facet | Pinned value | Why it matters |
|---|---|---|
| Row A | `5f2c1b84-93ae-4d07-b6c1-0e8a4d51f3b9`, `ut = 5`, `seq = 1`, `deadlineAbsUT = 9201600` | THE CONTROL. Four orders of magnitude past this flight's ~350 s span, so A stays ACTIVE from load to commit. Its `Accept:` line is what says the sidecar loaded at all |
| Row B | `c47d0a91-6b25-4e83-9f1a-2d60be3c7845`, `ut = 6`, `seq = 2`, `deadlineAbsUT = 100` | THE EXPERIMENT, and the number is sized against TWO clocks. `PrePass` takes `nowUT` from the last surviving action's UT: on the COLD-LOAD walk that is B's own 6, so B loads ACTIVE alongside A (`activeSlots=2/2`); by the COMMIT-time walk the flight has written rows out to ~348, so `nowUT` passes 100 and the injection fires. Below 6 and B is retired before it is ever active; above ~348 and it never fires - and the second failure mode looks green |
| Terminal rows | NONE (`type = 6` and `type = 7` both absent, asserted) | THE INVERTED TRAP 3. A fixture-carried fail would make every token pass without `ContractsModule.PrePass` ever running |
| `advanceFunds` | 0 on BOTH rows | TRAP 1: `FundsModule.ProcessContractAccept` credits an advance unconditionally, so a nonzero one moves the funds pool off 500000 before the flight starts |
| Penalty pack | `fundsPenalty = 9000` on both; `repPenalty = 4` on A, `1` on B | The funds figure is a real generated PartTest's `values[4]` off `375b4446-...` in `Source/Parsek.Tests/Fixtures/C2CareerPostFix/`. B's reputation figure is deliberately NOT that contract's 4: this career ends the flight at reputation 2, and a 4-point debit would drive the pool NEGATIVE - a state stock supports but no committed run has exercised, which would put an unrelated first on the same flight |
| Accept UTs | 5 and 6, both below the save's `UT = 9.0599999999998957` | `Ledger.Reconcile` prunes any contract-lifecycle row whose UT exceeds the save clock on cold load. A row authored in the future simply vanishes and the flight logs nothing |
| `recordingId` | absent on both | a contract is accepted at Mission Control, not inside a flight, and a tag naming a recording the save does not hold is pruned by the same reconcile |
| Stock `CONTRACTS` | EMPTY, asserted | the fixture makes NO claim about KSP-side contract state - see below |
| Sibling sidecars | none (`events.pgse` / `milestones.pgsm` / `baseline_*.pgsb` absent) | each loader logs a benign "starting fresh" line. The visible consequence is `PatchContracts: no snapshot for contractId=... - skipping` per ledger-active contract, which is expected and inert |
| Craft / pools | the donor's, byte-identical | funds 500000, science 100, reputation 0, and B1's Jumping Flea with `L3`'s measured apoapsis window |

**THE COMPLETE SIDE IS NOT HERE, AND THAT IS A MEASUREMENT.** The first build of this
fixture spliced a `state = Active` `PartTest` CONTRACT into the save so the mission's
launch staging would complete it live, with the whole mechanism derived from the
decompiled `Assembly-CSharp` first. Run `2026-08-20_2217_L5-career-contract-complete`
flew it MISSION-OK with every verifier green and the completion never fired: the
contract was gone from `ContractSystem` before the mission's first frame, and stock
re-OFFERED a fresh contract with the identical subject 8 s later. The cause is
upstream of contracts entirely - the spliced `Progress { FirstLaunch }` node did not
restore, so `PartTest.MeetRequirements()` read false and `Contract.Update()` retired
the contract on its first tick. Filed with the full evidence as
`SAVE-AUTHORED-PROGRESS-NODE-DOES-NOT-RESTORE` in `docs/dev/todo-and-known-bugs.md`.
Until that is explained, a save-authored Active `PartTest` cannot be made to survive
in this lineage, which is why this fixture's every claim lives in the ledger.

Built BY CONSTRUCTION by `harness/tools/build_career_contract_pad.py`; `--check`
re-verifies every post-condition against the COMMITTED bytes and is WIRED through
`CareerContractPadFixtureDriftTests` and `CareerContractPadDeadlineArithmeticTests`
in `harness/lib/test_career_contract_pad.py`.

## career-requirements-loss-pad (GAME Mode = CAREER, 1 VESSEL, derived from career-science-pad)

The host of `L14-contract-requirements-loss-terminal-row` (todo
STOCK-OFFER-EXPIRED-ACTIVE-CONTRACT-NO-TERMINAL-ROW): an Active contract whose requirement
is already false, so stock's first `Contract.Update()` ends it as `OfferExpired`.
`career-science-pad` with its `Title` restamped, ONE `CONTRACT` spliced into the empty
`ContractSystem/CONTRACTS` node, `ongoingContracts = 1` in the loadmeta, and one sidecar.

| Facet | Pinned value | Why it matters |
| --- | --- | --- |
| Contract | `PartTest` `375b4446-c861-4b4d-bf97-ef38407246a4`, RT-5 Flea in flight over Kerbin at 59-64 km, copied from `career-earned-pad` (stock-written, C2 career) with `state = Active`, `viewed = Read`, advance 0, `dateAccepted = 6`, `dateDeadline = 9201606` | a start-tech part, and a test a pad that never launches cannot complete |
| ProgressTracking | `Progress {}` EMPTY, no `FirstLaunch` anywhere (asserted) | `PartTest.MeetRequirements()` reads `NodeComplete("FirstLaunch")`: false here, so stock ends the contract on its first tick (the measured analog is L5's first build, run `2026-08-20_2217`) |
| Ledger | ONE `type = 5` row, `ut = 6`, `advanceFunds = 0`, `deadlineAbsUT = 9201606`, `fundsPenalty = 9000`, `repPenalty = 4`, no `recordingId`, no terminal row | the accept sits below the save clock (9.06) so `Ledger.Reconcile` keeps it; the deadline is out of reach so `PrePass` never fails it; the penalties stay nonzero so a regression that charged them moves the HARD-gated pools |
| Pools / craft | the donor's, byte-identical (500000 / 100 / 0, the Jumping Flea PRELAUNCH) | the lane's ledger oracle expects the seed unchanged |

Built BY CONSTRUCTION by `harness/tools/build_career_requirements_loss_pad.py`; `--check`
re-verifies every post-condition against the committed bytes and is wired through
`CareerRequirementsLossPadFixtureDriftTests` in
`harness/lib/test_career_requirements_loss_pad.py` (byte-identical rebuild from the current
`career-science-pad` and `career-earned-pad`).

## career-earned-pad (GAME Mode = CAREER, 1 VESSEL)

The suite's only fixture that is BOTH a career with populated per-identity facets AND
focusable into the FLIGHT scene. Used by `L4-ledger-groundtruth-strict`, the
career-ledger B.4 strict-per-identity lane.

**WHY IT EXISTS.** The in-game `LedgerGroundTruth` cell is `Scene = GameScenes.FLIGHT`,
and strict mode promotes every report-only per-identity divergence to a hard failure -
so arming it needs a subject whose per-identity facets are actually populated. Exactly
one committed career has them: the save harness run
`2026-08-19_2130_L3-career-science-recover` produced, a driven flight that earned three
science subjects, transmitted them, and RECOVERED a crewed craft. That save carries
**zero VESSEL nodes**, precisely because the craft was recovered - so booting it routes
`LoadGame` to NoVesselSpaceCenter and a FLIGHT-scene batch scene-skips its only
declaration, the vacuity defect B10 and `L1-passive-sandbox` were re-flown to fix.
Splicing a PRELAUNCH craft into a career that has none is the same problem
`build_career_pad_craft.py` solved for `fresh-career`, with the halves reversed: there
the career was empty and the craft was the payload; **here the career IS the payload**.

Built BY CONSTRUCTION, headlessly, by `harness/tools/build_career_earned_pad.py` - no
forge flight and no operator session. `python harness/tools/build_career_earned_pad.py
--check` re-verifies every post-condition against the COMMITTED bytes. That path is
WIRED, not decorative: `CareerEarnedPadFixtureDriftTests` in
`harness/lib/test_career_earned_pad.py` runs the same verify in-process AND re-runs the
splice over the current inputs, asserting byte-identity with the committed save. Its
BASE is the xUnit fixture `Source/Parsek.Tests/Fixtures/C2CareerPostFix/`, so a
re-harvest of that career reds here rather than leaving a strict-armed flight measuring
a subject nobody meant to ship.

**Five edits** against the harvested career save, plus one against the copied
`Parsek/GameState/ledger.pgld`:

1. `career-science-pad`'s single `type = Ship` VESSEL, inserted into the base's OWN
   FLIGHTSTATE. The base's node is KEPT rather than replaced - the one deliberate
   departure from `build_career_pad_craft.py`'s whole-node swap - because it carries
   `UT = 408.72`, the clock all 14 ledger actions were written against; the donor's is
   `9.06`, i.e. before every one of them.
2. The spliced vessel's `pid` and `persistentId` are RE-STAMPED. **This is the
   load-bearing edit, not hygiene.** The donor craft IS the craft this career flew and
   recovered, so its committed identity (`f77e4207...` / `2905720181`) is byte-identical
   to both recordings' `recordedVesselGuid` / `vesselPersistentId`, and
   `LedgerGroundTruthDiff.CompareRecovery` treats a recovery credit whose vessel is still
   PRESENT in the save as a divergence - ALWAYS-HARD when guid-corroborated, report-only
   when pid-only, and strict promotes the report-only one anyway. A verbatim splice would
   have red the armed run on a fixture artifact that reads exactly like a product defect.
3. The `rewindSave = parsek_rw_*` hints are stripped and `Parsek/Saves/` is not copied,
   the two halves `CommittedFixtureRewindSaveTests` pins together.
4. Jebediah's ROSTER `state` is flipped `Available` -> `Assigned`, and **nothing else in
   his row is touched**. The base builder swaps the whole row for the donor's; that here
   would delete his `CAREER_LOG` (`flight = 1`, `Land,Kerbin`, `Flight,Kerbin`,
   `Recover`) - the SAVE side of the diff's `KerbalXp` facet. The reconstruction credits
   those entries off the ledger, so losing them would manufacture a `PhantomInRecon`
   divergence: report-only by default, promoted by strict, and a fixture artifact again.
5. **One `Offered` `CONTRACT` row is re-stated `Active`, and a matching `type = 5`
   (`ContractAccept`) `GAME_ACTION` row is appended to the copied ledger.** Added
   2026-08-20; together they are the D8 `contracts` cell. Before them the career's seven
   contracts were all `Offered`, which is the worst of the three states for the gate:
   enough to keep `LedgerGroundTruthDiff.CompareContracts` from taking its
   "save has no contract facet -> skip" exit, so the facet always counted toward the
   pinned `facetsCompared=10`, and not enough to make it compare anything - both sides
   read 0. **It is fixture-carried because a driven accept is unreachable**, not merely
   expensive: the M-A2 seam's `KscAction` has four kinds and none of them is "accept a
   contract", and `Contract.Accept()` is a UI-only entry point Parsek itself
   Harmony-blocks. It is faithful anyway - the hand-played c2 career's own ledger carries
   a `PartTest` accept whose row has no `recordingId` and originates at KSC, and this row
   is that one's shape field for field. **Three arithmetic traps** are honored and
   asserted by `verify_ledger`: `advanceFunds = 0` (a positive advance is credited
   unconditionally by `FundsModule` and would move the HARD-gated funds pool), an
   unelapsed `deadlineAbsUT` (`ContractsModule.PrePass` injects a synthetic `ContractFail`
   at an elapsed deadline, emptying the active set AND applying two penalties), and NO
   `type = 6` completion row (it would free the slot and re-vacuify the compare). WHICH
   contract is load-bearing too: `19e7ba6c...` tests `liquidEngine2.v2` at
   `sit = LANDED`, and the pad craft carries neither, so it cannot resolve mid-batch.

| Facet | Pinned value | Why it matters |
| --- | --- | --- |
| Mode | `CAREER` | the cell is career-only and Skips otherwise |
| Funding / RnD / Reputation | `536558` / `111.599998` / `1.99999881` | the EARNED pools, not the seed. A fixture reading 500000 / 100 / 0 would mean the splice dropped the career it exists to carry |
| Vessel | one `type = Ship` Jumping Flea, `sit = PRELAUNCH`, `activeVessel = 0` | the FLIGHT route, and nothing else. It is the key, not the subject |
| Vessel identity | `pid` / `persistentId` re-stamped, asserted to collide with no recorded identity | see edit 2 - the difference between a real red and a manufactured one |
| FLIGHTSTATE UT | `408.72`, asserted greater than every `explicitEndUT` | the career's own clock survived the splice |
| Parsek footprint | 1 committed tree, 2 recordings, `ledger.pgld` with 15 actions | THE PAYLOAD. The tree carries no `isActive` key, so the cell's no-active-uncommitted-tree guard passes. 14 of the 15 rows are the harvest's; the 15th is the appended `ContractAccept` (edit 5) |
| Contracts | 7 `CONTRACT` nodes, EXACTLY ONE of them `Active` (`19e7ba6c...`), with a matching `type = 5` ledger row | see edit 5. Live-measured `ParseContracts: total=7 active=1` -> `CompareContracts: reconActive=1 saveActive=1 phantoms=0 mismatches=0 missing=0` on run `2026-08-20_1644` |
| Crew | `Jebediah Kerman`, `state = Assigned`, `CAREER_LOG` intact | see edit 4 |
| Trajectory mirrors | `.prec.txt` committed, `_vessel.craft.txt` / `_ghost.craft.txt` absent | the harness gates the two mirror families in OPPOSITE directions; carrying exactly one family is what lets this fixture be a plain copy of the base tree |

The spec-to-fixture pairing is gated by `L4SpecFixtureSyncTests` in the same file, and
the structural counts by `CommittedFixtureSweepTests.RECORDED_FIXTURES` in
`harness/lib/test_saveparse.py`.

## k2-held-kerbal-pad (GAME Mode = CAREER, 2 VESSELS, 2 recordings, derived from career-earned-pad)

`career-earned-pad` plus a clone of `rover-route-recorded`'s crewless `rover fuel 0`
(PRELAUNCH on the runway start, ~1.8 km from the pad; the donor `pad-runway-pair` also
clones). The clone is inserted at VESSEL index 0 and the base's `activeVessel = 0` now
focuses it, so the list reads [rover, pad craft]. That is the whole point: Jebediah Kerman
is held open-ended by the career's committed `Jumping Flea` flight and sits in the pad
craft, whose launch guid and pid do not match the recorded flight's, and the flight-ready
crew swap only takes a held kerbal out of the ACTIVE vessel. Booting on the rover leaves
Jeb aboard a live vessel that continues no committed flight, the state block audit row K2
is about (a Switch-To onto it runs no crew swap). The clone's launch Guid, vessel
`persistentId` and every nested `persistentId` are re-derived deterministically (seed
`k2-held-kerbal-pad/v1`), `lct` / `lastUT` are re-stamped to the base UT, and part `uid`s
are asserted not to collide with the base. The save `Title` and `loadmeta`'s `vesselCount`
(1 -> 2) are the only other edits; every other file is career-earned-pad's byte for byte.
Built and drift-gated by `harness/tools/build_k2_held_kerbal_pad.py` (`--check`) and
`harness/lib/test_k2_held_kerbal_pad.py`; the structural counts by
`CommittedFixtureSweepTests.RECORDED_FIXTURES`. Host of `KB-5-flight-eva-block-held-kerbal`.

## career-earned-pad-oldgen (GAME Mode = CAREER, 1 VESSEL, 2 recordings in an inert tree, derived from career-earned-pad)

`career-earned-pad` with its one committed tree stamped as a save written by an OLDER
Parsek build, the GC-3 host (`GC-3-other-generation-tree-kept-inert`, todo
GC3-SCHEMA-REJECTED-TREES-LOSE-EARNED-VALUE). The product keeps such a tree INERT
(`InertRecordingTrees`): it is set aside at load, written back node-verbatim on every save,
and its recording ids count as known, so the 11 ledger rows tagged to its two recordings
(four milestones with their funds and reputation awards, three science subjects, the 4558
recovery funds row, kerbal rows) survive the reconcile. Three edits, nothing else:

1. `persistent.sfs`: the TREE-level `recordingSchemaGeneration` (the value directly under
   `RECORDING_TREE`) `4` -> `3`. That is the minimal edit that makes the WHOLE tree inert:
   `RecordingTree.Load` checks it before reading any recording and returns an empty tree,
   and `InertRecordingTrees.ClassifySchemaRejection` answers `tree-generation-older`. The
   two RECORDING stamps and the sidecars stay at `4` on purpose: the product never reads
   them for a tree rejected at tree level, while the offline analyzer reads each
   RECORDING's own stamp and ignores the tree-level one, so restamping them would only add
   an INV5 analyzer red the product does not share.
2. `Parsek/GameState/ledger.pgld`: the header `recordingSchemaGeneration` `4` -> `3`, as an
   older build writes it. The ledger loads on its own `version` (owner ruling,
   GC3-LEDGER-GENERATION-GATE-DROPS-ROWS); the rows are untouched.
3. The save `Title`.

No rewind point: no committed career fixture carries both a rewind point and earned rows
tagged to its recordings, so the reaper half of GC-3 is not covered here. Built and
drift-gated by `harness/tools/build_career_earned_pad_oldgen.py` (`--check`) and
`harness/lib/test_career_earned_pad_oldgen.py`, which also keeps the lane's pinned counts
(tree id, generations, 16 rows, `validRecordingIds=2`, five credited milestones) equal to
the fixture bytes. Structural counts in `CommittedFixtureSweepTests.RECORDED_FIXTURES`,
whose `otherGenerationTrees` key names the one deliberately other-generation tree.

## career-earned-ksc (GAME Mode = CAREER, 0 VESSELS, 2 recordings)

`career-earned-pad`'s career WITHOUT the spliced pad craft: the xUnit base
`Source/Parsek.Tests/Fixtures/C2CareerPostFix/` copied by
`harness/tools/build_career_earned_ksc.py` with only the two hygiene edits the pad
builder applies (every `rewindSave = parsek_rw_*` hint stripped, `Parsek/Saves/` not
copied). Zero VESSEL nodes, so `LoadGame` takes the NoVesselSpaceCenter route; nine
CONTRACT nodes stay `Offered` and none is Active (the Active splice is the pad
sibling's D8 cell and needs a craft to be honest). It exists because `ResourceTopBar`'s
two cells are career-only AND Space-Center-scoped and no committed career booted to
the Space Center (H71 drives them here, and since 2026-09-08 BOTH of its cells
execute). The nine Offered contracts were meant to reach the two `StockUiOverlay`
Mission Control cells as well, AND SINCE 2026-09-08 THEY DO: `H45-stock-ui-overlay` was
hosted here and executed all six of its cells (it moved to the pad sibling on 2026-09-28,
whose one Active contract its Cancel cell needs; the pad craft is harmless under its
`scene=spacecenter` boot).
~~The census read them skipping here exactly as on H45 ("rows=9, contractRows=0"): the
offered rows populate only with the Mission Control building UI open, which no seam
verb drives.~~ That reading was wrong, and this fixture is what disproved it: `rows=9`
meant the building UI WAS open and nine rows had been walked, so what failed was the
row-to-contract lookup, in Parsek's production overlay as much as in the test (stock
stores a `MissionControl.MissionSelection` in `UIListItem.Data`, which a bare
`as Contract` never sees). Fixed in
`StockUiOverlayController.ExtractMissionControlRowContract`, and these nine Offered
rows are what the fixed lookup reads. `career-contract-pad` cannot substitute: its one
contract is Active, so it puts no Offered row in front of the screen.
Like `coalescer-pad`, it carries no `AddOns/` directory: the xUnit base has none, and
nothing in the harness requires it (H71 flew green without it). Drift-gated by
`harness/lib/test_career_earned_ksc.py` (`--check` byte identity, shape, and the pad
sibling's ledger extending this one by exactly its accept row).

## career-earned-ksc-jeb-home (GAME Mode = CAREER, 0 VESSELS, 2 recordings)

`career-earned-ksc` plus ONE `KerbalRecovered` ledger row (type 34, UT 348.08, tagged to
`5436a7e8...`), the RW-29 host. The base was harvested before a crewed recovery wrote that row,
so its Jebediah Kerman reads held for ever; here he is home, as in every career since 1.0.
Built by `harness/tools/build_career_earned_ksc_jeb_home.py` and drift-gated by
`harness/lib/test_career_earned_ksc_jeb_home.py`.

## career-earned-ksc-retired-milestone (GAME Mode = CAREER, 0 VESSELS, 2 recordings)

`career-earned-ksc` plus ONE `LEDGER_TOMBSTONES` entry (the ParsekScenario node's last
child) retiring the `Kerbin/Science` milestone row (`act_9483fb3b...`, UT 346.08, tagged to
`1d611e75...`), the TL-1 host. Its milestone-store copy in
`Parsek/GameState/milestones.pgsm` keeps the same, visible, tag, which is the display state of
todo TIMELINE-PHANTOM-MILESTONE-AFTER-REFLY-OF-LATER-SEGMENT. No flight on the current build
writes it (a milestone is a sealing row under design 2.12 Rule 1, so no merge can tombstone
one); it stands for the saves a pre-ruling merge wrote. Built by
`harness/tools/build_career_earned_ksc_retired_milestone.py` and drift-gated by
`harness/lib/test_career_earned_ksc_retired_milestone.py` (`--check` byte identity, shape,
the tombstone block as the only change from the base, and the identities TL-1 quotes).

## recording-quarantine-ksc (GAME Mode = CAREER, 0 VESSELS, 2 recordings)

`career-earned-ksc` with its `Parsek/Recordings/` rearranged into every state
`ParsekFileCollector` judges on a cold load (design-load-restores-the-save.md 4.5, "The
quarantine"), the QR-1 host. Built by `harness/tools/build_recording_quarantine_ksc.py`
and drift-gated by `harness/lib/test_recording_quarantine_ksc.py` (`--check` byte
identity, shape, and every hash and byte count QR-1's log contract quotes). The save
changes in two lines only: R1 (`1d611e75...`) names `vesselHash` / `ghostHash` of the
base snapshot bytes. On disk:

- R1's vessel / ghost heads hold a NEWER copy (base bytes plus an ASCII trailer) the save
  does not name; the named ghost waits as a live version in `_versions/`, the named vessel
  in `_versions/_quarantine/2020-01-01/` (GC-15: a save restored from outside the folder).
- R2 (`5436a7e8...`) has no head: all five files wait in `_quarantine/2020-01-01/`.
- Unnamed five-file sets (R2's bytes under a synthetic id): `9f1e5...01` at the head
  position (quarantined into today's folder and kept), `9f1e5...02` in
  `_quarantine/2020-01-01/` (purged), `9f1e5...03` flat in `_quarantine/` (dated).
- An unnamed version `9f1e5...04.<hash>_ghost.craft` in `_versions/_quarantine/2020-01-01/`
  (purged).

`2020-01-01` is expired under any clock the lane flies (14-day grace). It is the only
fixture allowed to commit a `_quarantine` directory (`CommittedFixtureQuarantineTests.
ALLOWED`); every committed `.prec` keeps its `.prec.txt` and `_vessel.craft` siblings, and
no snapshot mirror is committed. `test_saveparse.RECORDED_FIXTURES` lists R1 only in
`recordingIds`, because R2's `.prec` is deliberately not at the head position.

## stock-screen-census (GAME Mode = CAREER, 0 VESSELS, 3 recordings)

`career-earned-ksc` plus a COMMITTED TIMELINE AFTER THE SAVE CLOCK (UT 409.56), the
state a rewind leaves behind, so every stock-screen annotation of the reservation
overlay program (docs/dev/research/stock-ui-reservation-overlays-2026-09-25.md) has a
subject. Built by construction, never hand-edited: `Source/Parsek.Tests/StockScreenCensusFixture.cs`
(write it with `PARSEK_WRITE_STOCK_SCREEN_FIXTURE=1 dotnet test --filter WriteFixture`);
`StockScreenCensusFixtureTests` re-builds it and compares it with the committed tree,
and reads the committed ledger through `CommittedFutureIndex` to prove each item below
gets its mark or block. What the builder adds:

- **Ledger rows** (serialized by `GameAction.SerializeInto`), KSC-origin unless noted.
  Past: the D8 accept of the decoupler test `07c8e34d` at UT 360 (`career-earned-pad`'s
  splice verbatim) and the activation of `AppreciationCampaignCfg` at UT 390. Future:
  `basicRocketry` researched (30000), the Offered survey `90e4faaf` accepted (50000),
  the applicant `Verhat Kerman` hired (70000), the Tracking Station upgraded to level 2
  (90000), `probeCoreSphere.v2` bought for 1400 (110000), `Bill Kerman`'s assignment to
  the flight and the decoupler test's completion (130000 / 130060, tagged to the flight),
  `AppreciationCampaignCfg` deactivated (150000) and `OutsourcedResearchCfg` activated
  (160000).
- **One synthetic committed recording tree**, `Census Hopper` (`5c0c7e3a...`), a
  Recovered pad hop from UT 130000 to 130120 crewed by Bill Kerman, written through
  `RecordingTree.Save` and `ScenarioWriter.WriteSidecarFiles` (`.prec`, `.prec.txt`,
  `_vessel.craft`). Its Recovered crew end state holds Bill until its end, so he is
  reserved for the whole lane.
- **Stock state**: the decoupler test `Active` (state + values pack, as the pad
  sibling), a `STRATEGY` node for `AppreciationCampaignCfg` (stock's name / date /
  factor shape), `probeCoreSphere.v2` removed from the `start` node's purchased parts,
  `BypassEntryPurchaseAfterResearch = False` (the part block is inert with it on), and
  the shared `Jumping Flea` craft (`fixtures/ships`, staged through
  `fixtures/shared-ships.toml`) for the launch-site picker and the VAB.

Mission Control and Administration stay at level 1 (two contract slots, one strategy),
so the one Active contract plus the committed accept fill both slots at UT 50000 and
every other Offered row carries the C2 slot block. The earliest committed row is
30000 s after the clock, so a Space Center lane at 1x cannot reach it. Hosts
`GUI-28-census-stock-screens`, `KB-3-ksc-click-blocks-after-rewind` (which presses the
tech, upgrade, hire and accept controls its four reservations block) and
`KB-4-ksc-click-blocks-remaining` (Decline, Cancel, the slot-starved Accept, both
Administration buttons, the dismiss, the part purchase and purchase-all, the VAB crew
seat; it upgrades the Administration in-lane to free a strategy slot, since at level 1 the
active strategy fills the only one and stock refuses first).

## stock-screen-census-repair (GAME Mode = CAREER, 0 VESSELS, 3 recordings)

`stock-screen-census` (a fresh build of it, in memory) plus the state
KSC-REPAIR-AFTER-REWIND-DOUBLE-CHARGE is about: a building destroyed NOW whose repair is a
committed FUTURE row, what a Parsek rewind between a collapse and its repair leaves behind.
Built by construction, never hand-edited: `Source/Parsek.Tests/StockScreenRepairFixture.cs`
(write it with `PARSEK_WRITE_STOCK_SCREEN_FIXTURE=1 dotnet test --filter WriteRepairFixture`,
and rewrite it whenever the census fixture is rewritten); `StockScreenRepairFixtureTests`
re-builds it, compares it with the committed tree, and reads it through
`CommittedFutureIndex` to prove the Tracking Station repair is blocked (and that the census
sibling never blocks). What the builder adds to the census:

- `SpaceCenter/TrackingStation/Facility/OuterDish` `intact = False` in `ScenarioDestructibles`
  (the shape `DestructibleBuilding.Save` writes for a collapsed building; the intact sibling
  `.../Facility/building` stays up). The dish is KB-1's target.
- Two KSC-origin ledger rows: the dish's `FacilityDestruction` at UT 400 (after the census's
  past strategy activation, before the clock) and its `FacilityRepair` at UT 80000, cost 4000
  (the level-0 cost KB-1's flights measured), BEFORE the census's Tracking Station upgrade at
  UT 90000, whose structure reset would otherwise have repaired it first.
- The save title `stock-screen-census-repair (CAREER)`. Nothing else differs; the
  recordings are the census's three.

Hosts `KB-2-ksc-repair-block-after-rewind`.

## career-same-name-pad (GAME Mode = CAREER, 1 VESSEL, 2 recordings)

The recovery correlator's repro subject: a career that has already flown its pad craft
ONCE - two chained `Jumping Flea` recordings under launch guid `f77e4207...` - and has
banked NOTHING from it, with the same craft back on the pad under a FRESH launch guid.
Used by `L6-career-same-name-recover`.

**WHY IT EXISTS, and it was measured rather than assumed.**
`KERBAL-XP-RECOVERY-PICK-IS-NAME-AND-UT-ONLY` stage 2 needs a live recovery where the
correlator's stage-1 launch-guid filter actually has same-name candidates to drop. L6's
first reading run (`2026-09-02_1137`) tried to get that for free by re-flying
`science_bench_recover` over `career-earned-pad`, which already carries those two
recordings - and it flew, landed and collected, but TRANSMIT credited ZERO career
science, because that save is L3's PRODUCED one and its launchpad biome is already
banked to cap. The mission's structural transmit -> recover gate therefore failed BEFORE
recovery, the phase the correlator fires in, and the schema forbids a transmit floor
below 0.001 (`science_bench_recover.schema.toml`), so no param rescues it. **The
banked-science conflict is intrinsic to reusing a produced save.**

**THE SPLIT THAT ANSWERS IT:** take the RECORDINGS from the produced save
(`Source/Parsek.Tests/Fixtures/C2CareerPostFix/`) and the CAREER from the PRE-FLIGHT one
(`career-science-pad`, the save L3 flies). The two halves are two moments of ONE
timeline, which is why those recordings' `preLaunchFunds = 500000` /
`preLaunchScience = 100` are the host's own live pools.

Built BY CONSTRUCTION, headlessly, by `harness/tools/build_career_same_name_pad.py` - no
forge flight and no operator session. `--check` re-verifies every post-condition against
the COMMITTED bytes and is WIRED through `CareerSameNamePadFixtureDriftTests` in
`harness/lib/test_career_same_name_pad.py`, which also re-runs the splice and asserts
byte-identity, so a re-harvest of `C2CareerPostFix` reds here.

**Five edits**, all against the HOST save text:

1. `C2CareerPostFix`'s `RECORDING_TREE` (both `Jumping Flea` recordings, verbatim - no
   id, UT or point count rewritten) spliced into the host's `ParsekScenario` node, with
   `Parsek/Recordings/` copied alongside it.
2. The `rewindSave = parsek_rw_*` hint stripped, because `Parsek/Saves/` is not copied -
   the two halves `CommittedFixtureRewindSaveTests` pins together.
3. **The load-bearing edit:** the host VESSEL's `pid` re-stamped to `9b3c71e4...`. The
   host craft IS the craft those recordings recorded, so its committed `pid` is
   byte-identical to their `recordedVesselGuid`; left alone, the live launch and both
   recordings read as the SAME launch and the filter would drop nothing.
4. `persistentId` deliberately NOT re-stamped. KSP bakes it into the `.craft` and reuses
   it on every launch, so a genuine relaunch DOES collide on pid while carrying a fresh
   `Vessel.id`. Keeping `2905720181` on both sides is what makes this a repro of the trap
   the todo entry names rather than a case nothing could confuse.
5. The career clock moved to the produced save's own `409.56` (and the vessel's `lct` /
   `lastUT` with it), so both recordings lie wholly in the PAST of a craft that has just
   rolled out. The host's `9.06` would leave committed recordings running into the
   future at load.

**What is deliberately NOT copied:** the produced save's `Parsek/GameState/ledger.pgld`.
Its rows credit the very science this fixture must leave un-banked, and the
recalculation engine patches KSP state from the ledger - splicing it back would rebuild
the blocker. Two recordings with no ledger rows is coherent; a banked pool with an
un-banked ledger is not.

## strategy-career (GAME Mode = CAREER, 0 VESSELS)

`fresh-career` with a reputation seed and nothing else. Used by
`L3-strategy-currency-conversion`, and it exists to close that spec's one pinned
coverage gap.

**WHY IT EXISTS.** `OperationStrategy_RewardMultiplier_IsCapturedOnNominalReason`
(named `..._IsNotCaptured` until 2026-08-21, when the funds gate was reason-qualified
and its Progression uplift turned out to be capture-worthy) drives stock
`LeadershipInitiative`, and on `fresh-career` it self-skipped every run with
`'LeadershipInitiative' cannot be activated on this save: Cannot afford Setup Cost: Not
enough Reputation`, so the matrix's only real hole was its own negative control.

**THE REQUIREMENT, READ FROM STOCK.** `Strategies.cfg`'s `LeadershipInitiative` declares
`initialCostReputationMin = 10.0` / `initialCostReputationMax = 100.0` /
`factorSliderDefault = 0.05`; `Strategy.InitialCostReputation` is
`FactorLerp(min, max)` = `Mathf.Lerp(10, 100, 0.05)` = **14.5**, and
`Strategy.CanBeActivated` compares the CURRENT pool against it (an activation-time
check, not a persisted one). `Strategy.Create` assigns `factorSliderDefault` whenever
`Factor == 0`, which the base's EMPTY `STRATEGIES` node guarantees.

**WHY A SEED AND NOT AN IN-BATCH TOP-UP.** A top-up is a positive reputation ACTION and
there is no positive no-recurve action type, so it would have to survive Parsek's replica
of KSP's granular curve against the reputation guard's 0.01 epsilon - which is why the
spec previously refused to force it. A SEED is not an action: it lands as a
`ReputationInitial` row, which `ReputationModule.ProcessReputationInitial` assigns
directly, no curve. `Activate()` then charges the 14.5 with
`AddReputation(-cost, TransactionReasons.StrategySetup)` (a ledger-modelled reason), and
the cell restores the pool with `SetReputation` (absolute, no curve) in its `finally`.

**WHY A SIBLING AND NOT A SEED ON THE BASE.** See the `fresh-career` section: fourteen
committed specs sit on that save or its derivatives, and two of them pin post-curve
reputation amounts that a nonzero pool would move.

| Facet | Pinned value | Why it matters |
| --- | --- | --- |
| Reputation rep | `25` | the subject. Solved for, not chosen: floor 14.5 (the gate above), ceiling 35.0 (`UnpaidResearchProgramCfg`'s own lerped reputation setup cost, the next stock threshold a rising pool would newly unblock; `AgressiveNegotiations`' `requiredReputationMin` 38.0 is next after that). 25 is the whole number nearest the centre of `[14.5, 35.0)`. The ceiling matters because two cells in this category take whatever `ProbeActivatableStockStrategy` returns - the FIRST activatable entry in `StrategySystem.Instance.Strategies` - so the seed must move the activatable set as little as the requirement allows. `AppreciationCampaignCfg` (funds-only, already activatable at rep 0) still sits ahead of everything the seed unblocks, so the probe's pick does not move |
| loadmeta `reputationPercent` | `2` | `(int)(rep / 10f)`, verbatim what `LoadGameDialog`'s save-info reader computes. Load-menu preview only |
| Funding / RnD | `500000` / `100` | inherited from `fresh-career`; the science seed is what the two science-costing cells top up from |
| VESSEL count | `0` (inherited) | load-bearing: all seven `StrategyLifecycle` declarations are `Scene = SPACECENTER`, and it is the empty `FLIGHTSTATE` that makes `DecideLoadRoute` take the `NoVesselSpaceCenter` route where they are all eligible. One vessel would route to FLIGHT and scene-skip the whole category |
| `STRATEGIES` node | empty (inherited) | every strategy is built fresh from config at `factorSliderDefault`, which is what pins the 14.5. A persisted strategy could carry any `factor` |
| Parsek footprint | none (inherited) | same KSC-route reasoning as the base |

Built BY CONSTRUCTION, headlessly, by `harness/tools/build_strategy_career.py` - no
forge flight and no operator session. **Exactly two lines** of the save differ from
`fresh-career`: the GAME `Title` and the `Reputation` SCENARIO's `rep`. `--check`
re-verifies every post-condition against the COMMITTED bytes, and that path is WIRED:
`StrategyCareerFixtureDriftTests` / `StrategyCareerSeedBandTests` /
`L3SpecStagesTheSeededFixtureTests` in `harness/lib/test_strategy_career_fixture.py`
run the same verify in-process, re-run the splice over the current `fresh-career`
asserting byte-identity, re-derive BOTH band bounds from the stock numbers, and check
the spec still stages this fixture and pins the closed tally.

## coalescer-pad (GAME Mode = SANDBOX, 1 VESSEL, derived from gs1-two-stage-pad)

`gs1-two-stage-pad`'s `persistent.sfs` and `persistent.loadmeta` byte for byte, except
that the `GS1 Auto-Chute Booster`'s `Decoupler.1` moves from inverse stage 1 to 2 and
its `liquidEngine2` from 2 to 1 (`sqor` swapped the same way), so the FIRST
`ActivateNextStage()` on the pad fires the decoupler and separates the probe-core
booster as a CONTROLLED child while the engine stays unlit. That is what the two
in-game `Coalescer` cells need from their single staging call; on gs1 itself the first
stage lights the engine and both cells skip (H62's first census, 2026-09-06, read
`passed=0 skipped=2`). Built and drift-gated by `harness/tools/build_coalescer_pad.py`
(`--check`) and `harness/lib/test_coalescer_pad.py`; no `Ships/VAB` overlay because the
lane launches nothing through kRPC. Host of `H62-coalescer-isolated`.

## mun-escape-probe-stack (GAME Mode = SANDBOX, 1 VESSEL + 1 asteroid + pad debris, derived from gs2-orbital-stack)

`gs2-orbital-stack`'s `persistent.sfs` and `persistent.loadmeta` byte for byte, except
that the `Kerbal X` VESSEL (the crewed stack with its probe-cored core under
`Decoupler.2` partPid 2923926328) reads `sit = ESCAPING`, `hgt = -1`, a recomputed
`alt`, and an ORBIT on a Mun ESCAPE hyperbola (REF 2, ECC 1.2, SMA -2,500,000 m,
periapsis radius 500 km, v_inf 161.4 m/s; INC / LPE / LAN are the LKO orbit's own) with
`MNA` set so the Mun SOI exit falls 900 game s after the save UT 416.91. The Kerbin orbit
after the exit is bound whatever the asymptote direction. It exists because a released
CONTROLLED child is the only background vessel Parsek keeps recording across a rails warp
(a debris recording ends when its parent packs), and no committed host carries one on a
trajectory that leaves an SOI without a burn. Built and drift-gated by
`harness/tools/build_mun_escape_probe_stack.py` (`--check`) and
`harness/lib/test_mun_escape_probe_stack.py`, which also re-derives the exit time from the
committed elements and checks SOI-3's WarpToUT target against it; no `AddOns/` and no
`Ships/VAB` overlay (the lane launches nothing). Host of `SOI-3-bg-probe-mun-exit-on-rails`.

## minmus-crossing-stack, mun-fall-target-stack, root-autostrut-stack (GAME Mode = SANDBOX, derived)

Three saves with the crewed `Kerbal X` stack of `gs2-orbital-stack`, UT 416.91, each changed
only in the lines named here. Built and drift-gated by
`harness/tools/build_left_ship_stacks.py` (`--check`) and
`harness/lib/test_left_ship_stacks.py`; no `AddOns/`, no `Ships/`.

* `minmus-crossing-stack` (host of `SPW-13`): the stack on a closed Kerbin orbit, periapsis
  radius 24.1 Mm, apoapsis radius 52.2 Mm, half a degree off Minmus' plane, so it meets
  Minmus again and again over the years. The first meeting is 1.8 million s ahead. The
  elements were picked by running the mod's own spawn carry over 60 starts jittered by 0.5
  m/s: 35 years later all 60 still had a ship and 54 had changed sphere 8 times or more.
* `mun-fall-target-stack` (host of `ASR-12`): `mun-escape-probe-stack` with the save's
  asteroid (pid 1490391000) on a closed Mun orbit that hits the surface: apoapsis 200 km up
  at the save's UT, impact near UT 1450. The lane moves the ship beside it with
  `PlaceBeside`.
* `root-autostrut-stack` (host of `DKN-12`): the stack with `autostrutMode = Heaviest` on its
  root part, the command pod, and the asteroid 1 km behind it on the same orbit.

## gs2-orbital-stack-career-station (GAME Mode = CAREER, 1 VESSEL + 1 asteroid, derived from gs2-orbital-stack + fresh-career)

`gs2-orbital-stack` put through `build_route_career.py`'s career conversion (mode, PARAMETERS,
career scenarios, tech, top-level facilities, the 3 pieces of KSC debris removed) plus one
Offered `StationContract` (guid `9d0f2a57-3b7e-5c0e-8a53-6f1f0c2b7d41`) whose
`SpecificVesselParameter` names the orbiting `Kerbal X` by guid and 41 part ids. No career
save held such a contract, so the node is written from stock's decompiled `Contract.Save`
code, not harvested; the reward amounts and the two display nouns are chosen. It is the host
of `CT-6-station-contract-follows-ship-after-rewind`. Built and drift-gated by
`harness/tools/build_gs2_orbital_stack_career_station.py` (`--check`) and
`harness/lib/test_gs2_orbital_stack_career_station.py`; no `AddOns/`. `shared-ships.toml`
overlays `Jumping Flea`, which the lane launches to reach the flight scene.

## graze-high-probe-stack / graze-low-probe-stack (GAME Mode = SANDBOX, 1 VESSEL + 1 asteroid + pad debris, derived from gs2-orbital-stack)

`gs2-orbital-stack`'s `persistent.sfs` and `persistent.loadmeta` byte for byte, except
that the `Kerbal X` VESSEL (the crewed stack with its probe-cored core under
`Decoupler.2` partPid 2923926328) reads `sit = SUB_ORBITAL`, the apoapsis altitude as
`alt`, and an ORBIT whose `SMA` / `ECC` / `MNA` put it on a GRAZING Kerbin orbit: the
apoapsis radius is the LKO orbit's own (~106 km), the periapsis altitude is 40 km
(`graze-high`, above the ~22-25 km line where stock deletes an unloaded vessel at 1 kPa)
or 15 km (`graze-low`, below it), and `MNA = pi` with the source's `EPH` (the save UT
416.91) starts the stack AT apoapsis, minutes before the descent reaches the atmosphere.
INC / LPE / LAN / REF are the source's. They exist because no mission can put a stage on
such an orbit without a deorbit burn the harness has no verb for. Built and drift-gated by
`harness/tools/build_graze_probe_stacks.py` (`--check`) and
`harness/lib/test_graze_probe_stacks.py`, which also re-derives both periapses from the
committed elements; no `AddOns/` and no `Ships/VAB` overlay (the lanes launch nothing).
Hosts of `ASR-3-graze-above-1kpa-stays-orbiting` / `ASR-4-graze-below-1kpa-destroyed`.

## satellite-carrier-lko (GAME Mode = SANDBOX, 1 VESSEL + 1 asteroid + pad debris, derived from gs2-orbital-stack)

`gs2-orbital-stack` with four satellites on the `Kerbal X` stack in its ~100 km orbit: each
a `radialDecoupler1-2`, an empty `fuelTank` and a `probeCoreOcto2.v2`, 90 degrees apart round
the middle Rockomax32 tank, all four decouplers alone in the next stage (`stg = 4`), so one
stage press releases four controllable vessels. The twelve parts are lifted from
`eva-construct-pad` and `gs1-two-stage-pad`; crew, orbit and everything else are the
source's. Built and drift-gated by `harness/tools/build_satellite_carrier_lko.py` (`--check`)
and `harness/lib/test_satellite_carrier_lko.py`; no `AddOns/` and no `Ships/VAB` overlay.
Host of `SAT-1-four-satellites-one-stage`.

## satellite-carrier-painted (GAME Mode = SANDBOX, 1 VESSEL + 1 asteroid + pad debris, derived from satellite-carrier-lko)

`satellite-carrier-lko` with its Title restamped and the `Kerbal X` painted as in the editor with
Technicolor: a `ModuleTechnicolor` node with two strong colours a zone on the pod, both stack
decouplers, the four big tanks, the four radial decouplers and the probes' tanks, and a variant of
ReStockPBR's on the parts whose variants that pack replaces. Without the mod the nodes are ignored.
Built and drift-gated by `harness/tools/build_satellite_carrier_painted.py` (`--check`) and
`harness/lib/test_satellite_carrier_painted.py`. Host of `PP-114-painted-staging-replay` (install
`modded-pbr`).

## gs1-armed-chute-drop (GAME Mode = SANDBOX, 1 VESSEL + 1 asteroid, derived from gs1-two-stage-pad)

`gs1-two-stage-pad`'s `persistent.sfs` and `persistent.loadmeta` byte for byte, except
that the `GS1 Auto-Chute Booster` VESSEL (root `mk1pod.v2` crewed by Valentina Kerman with
a Mk16 `parachuteSingle`, `Decoupler.1` partPid 1500054019, then the `probeCoreOcto2.v2`
booster with six Mk2-R `parachuteRadial`, all seven STOWED with `minAirPressureToOpen =
0.04`) is lifted 62 km straight above the pad: `sit = FLYING`, `landed = False`,
`landedAt` / `displaylandedAt` empty, `alt` the apex altitude (~62.07 km), `hgt = -1`, and
an ORBIT whose `SMA` / `ECC` put the apoapsis 62 km above the pad vessel's own (its
KSP-written PRELAUNCH orbit already sits at apoapsis at the save UT, so INC / LPE / LAN /
MNA = pi / EPH / REF stay the source's) with Kerbin's co-rotation speed there: the craft
starts at rest relative to the air at the top of a near-vertical drop. It exists because
no committed host carries a chuted craft above the 0.04 atm opening line (~16-18 km), and
the harness has no verb for an ascent there. Built and drift-gated by
`harness/tools/build_gs1_armed_chute_drop.py` (`--check`) and
`harness/lib/test_gs1_armed_chute_drop.py`; no `AddOns/` and no `Ships/VAB` overlay (the
lane launches nothing). Host of `ASR-8-armed-chute-stage-falls-drag-free`.

## gs1-low-chute-drop (GAME Mode = SANDBOX, 1 VESSEL + 1 asteroid, derived from gs1-two-stage-pad)

`gs1-armed-chute-drop`'s derivation with a 1500 m lift in place of 62 km, and `rot` turned a
quarter turn so the craft lies on its side, nose west: the decoupler throws the two halves
apart sideways, so neither lands on the other's canopy. At rest at UT 25.34 it reaches the
ground no earlier than UT 42.8. Built and drift-gated by
`harness/tools/build_gs1_low_chute_drop.py` (`--check`) and
`harness/lib/test_gs1_low_chute_drop.py`; no `AddOns/` and no `Ships/VAB` overlay. Host of
`ASR-10-stock-lands-a-predicted-crash` and, on `modded-realchute`, of
`ASR-11-realchute-stage-ends-landed`.

## docked-pair-one-key-lko (GAME Mode = SANDBOX, derived from bdock-second-dock-recorded)

The source's docked `Kerbal X` pair at about 102 km (pid 3620499050, 56 parts, both crews
aboard) with its other ships, and the inert ParsekScenario node of `gs2-orbital-stack` in place
of the source's recorded tree, so it holds no recording. `Custom01` is bound to the active
half's Decoupler.2 (part 2) and to the undock of the other ship's port (part 28); that port
names the leaving ship `Docked Kerbal X`. Built and drift-gated by
`harness/tools/build_docked_pair_one_key_lko.py` (`--check`) and
`harness/lib/test_docked_pair_one_key_lko.py`; no `AddOns/`. Host of
`DKN-9-one-key-decouple-and-undock`.

## eva2-lko-descent (GAME Mode = SANDBOX, derived from eva2-lko-crewed)

The source's `Kerbal X` (pid 3620499050, 28 parts, active) and its crewless `Kerbal X Probe`
(pid 2614652043) 60 m ahead of it, both on a 100 x 30 km ellipse on the way down: 84 km at the save
UT 421.19, 70 km at UT 546.2. The other seat holds engineer Bill Kerman in place of Bob, with an
empty inventory. Built and drift-gated by `harness/tools/build_eva2_lko_descent.py` (`--check`)
and `harness/lib/test_eva2_lko_descent.py`; no `AddOns/`. Host of
`EVA-25-cut-keeps-removed-part-off`.

## frozen-crew-lko (GAME Mode = SANDBOX, 1 VESSEL, derived from eva2-lko-crewed)

`FRZ Sleeper Ship` (pid 2710601000, active) on the source's 93 x 106 km orbit and clock: its Mk1-3 pod with
20,000 charge, a DeepFreeze `CRY-1300Freezer` and a USI Life Support `USILS.CryoTank250` under it. Bob sits in
the pod, Jebediah and Valentina in the freezer, Bill in the cryo tank, all awake. Opens only on an install
with both mods (`modded-cryo`). Built and drift-gated by `harness/tools/build_frozen_crew_lko.py` (`--check`)
and `harness/lib/test_frozen_crew_lko.py`; no `AddOns/`. Host of `FRZ-1-frozen-crew-across-rewind`.

## eva2-lko-spectrometer (GAME Mode = SANDBOX, derived from eva2-lko-crewed)

The source byte for byte, except its `Title` and the crewless `Kerbal X Probe` (pid 2614652043),
which gains a 14th part: Station Science's Spectrometron (`StnSciSpectro`) on the free top node of its
root decoupler, saved while its lights come on (`animTime = 0`, `animSpeed = 0.1`: lit 10 s after the
ship loads, then switched off by the mod). It needs the mod, so it flies on `modded-parts`. Built and
drift-gated by `harness/tools/build_eva2_lko_spectrometer.py` (`--check`) and
`harness/lib/test_eva2_lko_spectrometer.py`; no `AddOns/`. Host of `PP-108-lab-lights-visit-discarded`.

## kerbin-splashdown-pod-in-air / kerbin-splashdown-pod-suborbital (GAME Mode = SANDBOX, derived from kerbin-splashdown-recorded)

`kerbin-splashdown-recorded` byte for byte (every recording sidecar, the ParsekScenario node with the looped Kerbal X tree, `AddOns/`), except the save clock and the B4 capsule (`#autoLOC_501232`, mk1-3pod with Jebediah, parachute CUT). The clock (FLIGHTSTATE `UT`, the loadmeta `UT`, the capsule's `lastUT` and ORBIT `EPH`) moves to UT 21560, 24 s before the looped mission's anchor 21583.965183089826, so a `MissionConfig loop=true` sent first keeps that anchor and the chain members play with no `StartLoopPlayback` jump. `-pod-in-air`: the capsule lifted to 25 km straight above its landing spot at rest relative to the air (`sit = FLYING`; LAN turned with Kerbin so the apoapsis stays over the spot). `-pod-suborbital`: the capsule on an equatorial prograde arc, periapsis 60 km, apoapsis 106.4 km, through 71 km (h_safe) at UT 22490, its periapsis on the far side of Kerbin from the coast ghost (`sit = SUB_ORBITAL`, `lat` / `lon` / `alt` its place at UT 21560). Built and drift-gated by `harness/tools/build_far_watch_pod_fixtures.py` (`--check`) and `harness/lib/test_far_watch_pod_fixtures.py`, which re-derives the timeline and the ghost separation from the committed elements and the recording's points. Hosts of `FW-3-far-watch-refused-in-air` and `FW-4-far-watch-forced-return`.

## pad-runway-pair (GAME Mode = SANDBOX, 2 VESSELS + 1 asteroid, derived from logi-cargo-pad)

`logi-cargo-pad`'s save plus a clone of `rover-route-recorded`'s `rover fuel 0` (a real
harvested vessel, PRELAUNCH on the runway start, ~1.8 km from the pad). The clone is
inserted at VESSEL index 0 and `activeVessel` moves 1 -> 2, so the list reads [rover,
asteroid, Rig] and the fixture still boots focused on the `Logi Cargo Rig` on the pad.
Index 0 matters: a save written at the Space Center carries `activeVessel = 0`, so after
a Rewind-to-Launch strips the Rig, the SaveGame + LoadGame the EX-1 lane does lands in
FLIGHT on the rover, inside ghost range of the pad. The clone's launch Guid, vessel
`persistentId` and every nested `persistentId` are re-derived deterministically, and
`lct` / `lastUT` are re-stamped to the base UT. `loadmeta` `vesselCount` is 2. Built and
drift-gated by `harness/tools/build_pad_runway_pair.py` (`--check`) and
`harness/lib/test_pad_runway_pair.py`. Host of `EX-1-ghost-extension-past-endut`.

## eva-construct-pad (GAME Mode = SANDBOX, 2 VESSELS + 1 asteroid, 0 recordings, derived from eva3-pad-3crew)

`eva3-pad-3crew`'s save (the Kerbal X PRELAUNCH on the pad with Jebediah, Bill and Bob aboard; Bill
Kerman is an Engineer, the only trait stock lets open the EVA construction panel) plus a crewless
clone of `rover-route-recorded`'s `rover fuel 0` (16 parts: six OX-STAT panels, two
ConformalStorageUnits, the first holding an evaChute, and a Clamp-O-Tron as the LAST part with its
top node free), moved to lat -0.103559624817681, lon -74.544550495871917 (~153 m from the pad:
outside the KSC exclusion zone, inside the physics bubble), `sit = LANDED`, alt 69.2 (the
terrain plus 1.4 m; ground positioning settles it), `landedAt` empty. The clone's launch Guid,
vessel `persistentId` and every nested `persistentId` are re-derived deterministically from the
seed `eva-construct-pad/v1` (vessel persistentId 1871615455, which EVA-11 names as its step
anchor and in its log contract), and `lct` / `lastUT` are re-stamped to the base UT. The vessel
list reads [Kerbal X, asteroid, rover] with `activeVessel = 0`, so the fixture boots focused on
the Kerbal X AND a save written at the Space Center (`activeVessel = 0`) reloads FLIGHT on it.
`loadmeta` `vesselCount` is 2. Built and drift-gated by
`harness/tools/build_eva_construct_pad.py` (`--check`) and `harness/lib/test_eva_construct_pad.py`
(which also reds when the EVA-11 spec names any other rover pid); re-run the builder after a
re-forge of either source fixture. Host of `EVA-11-construction-foreign-claim` and the intended
host of roadmap RC-6 (an EVA take from the rover's container).

## seat-rover-pad (GAME Mode = SANDBOX, 2 VESSELS + 1 asteroid, 0 recordings, derived from eva-construct-pad)

`eva-construct-pad`'s save byte for byte (the pad Kerbal X with Jebediah, Bill and Bob aboard, the
asteroid, the crewless `rover fuel 0` with persistentId 1871615455 and launch Guid
9892740591b9b500ab14bbc687377a0b, LANDED ~153 m from the pad; `activeVessel = 0`), with two
changes to persistent.sfs: the Title reads `seat-rover-pad (SANDBOX)`, and the rover gains a 17th
PART, an EAS-1 External Command Seat (`seatExternalCmd`) surface-attached (`attm = 1`,
`srfN = srfAttach, 2`) to the rover's advSasModule (part index 2), upright on its top. The seat is
authored with NO MODULE node, so KerbalSeat loads its prefab defaults: an empty seat. Its cid,
uid and persistentId are derived from the seed `seat-rover-pad/v1` and checked against every id in
the save. Every other file is copied verbatim. Built and drift-gated by
`harness/tools/build_seat_rover_pad.py` (`--check`) and `harness/lib/test_seat_rover_pad.py`
(which also reds when either SEAT spec names another template or rover pid); re-run the builder
after a re-forge of `eva-construct-pad`. Host of `SEAT-2-seat-occupant-survives-spawn` and
`SEAT-3-foreign-seat-claim-rewind` (both authored 2026-10-24, never flown).

## eva2-lko-contract-done (GAME Mode = SANDBOX, 2 VESSELS + 1 asteroid + pad debris, 0 recordings, derived from eva2-lko-crewed)

`eva2-lko-crewed` with its `Title` restamped and ONE new sidecar,
`Parsek/GameState/ledger.pgld`: contract `54865488-96c1-4414-b81b-3e421d4d4a93` accepted
at UT 100 (`type = 5`, `deadlineAbsUT = 800`, advance 0, no penalty) and completed on time
at UT 200 (`type = 6`, every reward 0), both below the save clock 421.19 (Reconcile prunes a
contract row past it) and neither tagged with a recording. Built by
`harness/tools/build_eva2_lko_contract_done.py`, byte-gated by
`harness/lib/test_eva2_lko_contract_done.py`. Used by `L15-resolved-contract-deadline-passes`,
which flies FW-22's record / commit / rewind prefix on it: the deadline 800 sits inside the
crossing window FW-22 measured after its Rewind-to-Launch reload, `(408.91, 1147.52]`, so the
flight clock passes the deadline of a contract the ledger resolved before the stretch
(todo REWATCH-ATMO-ENTRY-RECALC). Sandbox: no pool and no stock contract moves.

## miner-rover-landed (GAME Mode = SANDBOX, 2 VESSELS, 0 recordings, derived from fresh-sandbox)

`fresh-sandbox`'s save plus V's real `Mining Rover RC` (the VESSEL node from his dev save `isru`,
committed under `harness/fixtures/donors/isru-mining-rover/` with its provenance) as vessel
index 0, `activeVessel = 0`. 27 parts: four MiniDrills, a MiniISRU, two RadialOreTanks, an
FL-T200, two radial RCS tanks, four rover wheels, four RTGs, four small radiators and two large
batteries on a probe core; crewless, LANDED at lat 0.0296, lon -74.7247 (just west of the KSC,
where V parked it), vessel persistentId 110406740. Identities (pid, persistentIds,
part uids) are verbatim. FLIGHTSTATE and `loadmeta` `UT` are 30 and `vesselCount` 2; the rover's
`lct` / `lastUT` / ORBIT `EPH` and every converter and harvester `lastUpdateTime` are 30 and `met`
0, so nothing catches up on load; Ore, LiquidFuel, Oxidizer and MonoPropellant amounts are 0
(capacity kept, ElectricCharge verbatim), so the drills and the ISRU start with room to fill;
drills retracted and every converter off, as V left them; the four radiators are switched ON
(V had them off, and MINE-2's first flight overheated every 1200 K part in a rails warp without
them). The ten `ModuleRestock*` modules are
stripped (the stock-minimal instance has no ReStock). The base carries no ParsekScenario node,
but a focusable save boots through the FLIGHT route, so the builder splices `b1-pad-craft`'s inert
three-value node. Vessel index 1 is the `Observer Probe`, a crewless clone of
`eva2-lko-crewed`'s 13-part `Kerbal X Probe` ORBITING Kerbin (PE ~93 km), renamed so logs never
read it as a Kerbal X: the FLIGHT host a lane needs after Rewind-to-Launch strips the rover
(TimeJump and Real Spawn Control require FLIGHT, and a save holding only the stripped rover
reloads at the Space Center). Its launch Guid, vessel `persistentId` (2109271953) and every
part `persistentId` are re-derived from the seed `miner-rover-landed/observer-probe/v1`, part
uids verbatim (asserted disjoint from the rover's), `lct` / `lastUT` / ORBIT `EPH` 30 and `met`
0 with the other orbital elements verbatim. Built and drift-gated by
`harness/tools/build_miner_rover_landed.py`
(`--check`) and `harness/lib/test_miner_rover_landed.py`. The first fixture with a drill, an
ISRU, ore storage and Ore capacity (MINING-ISRU-UNTESTED-END-TO-END).

## miner-rover-pad (GAME Mode = SANDBOX, 3 VESSELS, 0 recordings, derived from miner-rover-depot)

`miner-rover-depot` with its miner standing as a launch: `sit = PRELAUNCH`, `launchedFrom =
LaunchPad`, 20 Ore in each of its two RadialOreTanks. The depot, the probe, every identity and the
miner's place (about 1.9 km from the pad, where the drills are proven) are the base's. A recording
started on it has the space center as its origin (launch site Launch Pad), so its route can be
trimmed to a mining start whose delivery is smaller than the flown one. Host of
`MINE-17-launched-miner-mining-start-clamp`. Built and drift-gated by
`harness/tools/build_miner_rover_pad.py` (`--check`) and `harness/lib/test_miner_rover_pad.py`.

## scoop-rover-depot (GAME Mode = SANDBOX, 3 VESSELS, 0 recordings, derived from miner-rover-depot)

`miner-rover-depot` with SpaceDust's 1.25 m atmosphere processor on the miner in place of its four
drills (part 24, on top of the MiniISRU, looking at the sky, switched off) and room for 200
LqdNitrogen and 200 LqdOxygen in every RadialOreTank of the miner and the depot. Loads only where
SpaceDust and the Community Resource Pack are installed (profile `modded-nertea`). Host of
`MINE-25-scooped-gas-depot-route`. Built and drift-gated by `harness/tools/build_scoop_rover_depot.py`
(`--check`) and `harness/lib/test_scoop_rover_depot.py`.

## miner-rover-mining-extension (GAME Mode = SANDBOX, 3 VESSELS, 0 recordings, derived from miner-rover-depot)

`miner-rover-depot` with the miner's four stock `MiniDrill` parts replaced by `SMX.0mStackDrill`, the
0.625 m drill of Stockalike Mining Extension, in the same places with the same identities; the mod's
drill hangs on its top stack node, since it has no surface attachment. The save names the part and
carries nothing of the mod, so it loads only on the `modded-wheels` install. Host of
`MINE-24-mining-extension-drills-route`. Built and drift-gated by
`harness/tools/build_miner_rover_mining_extension.py` (`--check`) and
`harness/lib/test_miner_rover_mining_extension.py`.

## miner-pad-neighbour (GAME Mode = SANDBOX, 2 VESSELS, 0 recordings, derived from rover-crash-watched)

`rover-crash-watched` for a miner that is LAUNCHED: no miner stands in the save, it comes from
`Ships/VAB/Pad Miner.craft` (V's mining rover with every cargo tank empty and a Clamp-O-Tron Jr on
its front). `Ore Depot` stands on the launch pad 1.5 m ahead of where that craft appears, ports
facing, with `landedAt` empty (stock recovers what stands on a pad by that key when a craft is
launched there). `Miner Watcher`, index 0 and active, stands on the start of the runway, 1.8 km off:
loaded but packed as seen from the pad. The builder's header has the stock code behind each
placement. Host of `MINE-20-launched-miner-looks-at-another-ship`. Built and drift-gated by
`harness/tools/build_miner_pad_neighbour.py` (`--check`) and
`harness/lib/test_miner_pad_neighbour.py`.

## depot-route-two-missions (GAME Mode = SANDBOX, 3 VESSELS and asteroids, 22 recordings, derived from depot-route-recorded)

`depot-route-recorded` as a build up to 1.0.6 saved a flight whose player looked at another ship and
came back: the launch and its boosters are one mission, the rest of the flight, from 1734.52 on, is
another (`2b7c1d5e90f34a6c8d1e4f7a0b3c6d92`), and nothing links them but the ship's launch id. The
cut is made by the builder, at the place where the flight's two recordings meet; no trajectory
changes. No stored route, and room in the orbiting `Depot`. Host of
`MINE-21-route-of-a-flight-saved-as-two-missions` and of `JoinedFlightReplayTests`. Built and
drift-gated by `harness/tools/build_depot_route_two_missions.py` (`--check`) and
`harness/lib/test_build_depot_route_two_missions.py`.

## miner-rover-watched (GAME Mode = SANDBOX, 2 VESSELS, 0 recordings, derived from miner-rover-landed)

`miner-rover-landed` with its index-1 `Observer Probe` swapped for `Miner Watcher`, a crewless
clone of `rover-route-recorded`'s 16-part `rover fuel 0` parked 120 m due north of the miner
(lat 0.0410754), LANDED, with `skipGroundPositioning = False` so KSP settles it on the terrain
at load, re-derived identities from the seed `miner-rover-watched/watcher/v1`, and `lct` /
`lastUT` / ORBIT `EPH` 30. The miner (index 0, active) is byte-identical to the base's. The
neighbour is the FLIGHT host after a rewind: close enough to draw the miner's ghost and to load a real miner. Built and drift-gated by `harness/tools/build_miner_rover_watched.py`
(`--check`) and `harness/lib/test_miner_rover_watched.py`.

## miner-rover-near (GAME Mode = SANDBOX, 2 VESSELS, 0 recordings, derived from miner-rover-watched)

`miner-rover-watched` with the watcher 80 m north of the miner (lat 0.0372556), inside the 100 m a
Real Spawn Control Warp needs. Host of MINE-7, MINE-8, MINE-9, MINE-13 and PP-155, which warp to the
real miner. Built and drift-gated by `harness/tools/build_miner_rover_near.py` (`--check`) and
`harness/lib/test_miner_rover_near.py`.

## miner-rover-full (GAME Mode = SANDBOX, 2 VESSELS, 0 recordings, derived from miner-rover-landed)

`miner-rover-landed` with only six RESOURCE `amount`s of the miner changed: Ore 74.9 in each of
the two RadialOreTanks (149.8 of 150) and LiquidFuel / Oxidizer / MonoPropellant at their own
`maxAmount` (90 / 110 / 20 + 20). ElectricCharge, the RTGs, every module, the `Observer Probe`,
`loadmeta` and every identity are the base's. With the ISRU's Lf+Ox outputs full, the drills'
ore goes only to the ore tanks, which they top up and stop. Host of `MINE-11a-rover-full-tanks`.
Built and drift-gated by `harness/tools/build_miner_rover_variants.py` (`--check`) and
`harness/lib/test_miner_rover_variants.py`.

## miner-rover-starved (GAME Mode = SANDBOX, 2 VESSELS, 0 recordings, derived from miner-rover-landed)

`miner-rover-landed` with the miner's four `rtg` parts (indices 12..15, leaves on the FL-T200, one
symmetry set) DROPPED and the 23 surviving parts' `parent` / `sym` / `srfN` / `attN` index
references renumbered (KSP writes this shape itself when parts leave a vessel), and every
ElectricCharge `amount` 0 (probe core and both batteries; capacity kept). Ore / LF / Ox / Mono
stay empty as in the base; the `Observer Probe`, `loadmeta` and every identity are the base's.
The parts are dropped rather than the generators switched off: the RTG's cfg `isAlwaysActive`
makes `ModuleGenerator.OnStart` re-activate it on every load, and a saved `isAlwaysActive =
False` override is not persistent, so the first save after it (the rewind point, the end
snapshot) would bring the power back (decompiled, KSP 1.12.5; the builder header has the
detail). Host of `MINE-11b-rover-ec-starved`. Built and drift-gated by
`harness/tools/build_miner_rover_variants.py` (`--check`) and
`harness/lib/test_miner_rover_variants.py`.

## miner-rover-autopilot (GAME Mode = SANDBOX, 2 VESSELS, 0 recordings, derived from miner-rover-landed)

`miner-rover-landed` with one part appended to the miner: `BonVoyageModule`, the autopilot part of
the mod BonVoyage, surface-attached on top of the FL-T200 (index 7) between the RTGs, without a
drive order. Its PART block is the first RTG's with re-derived identities (seed
`miner-rover-autopilot/part/v1`), the part cfg's mass and the mod's part module in place of the
generator. Every other line of the miner, the `Observer Probe` and `loadmeta` are the base's. Only
`modded-background` can load the rover. Host of `PP-131-bonvoyage-drive-while-away`. Built and
drift-gated by `harness/tools/build_miner_rover_variants.py` (`--check`) and
`harness/lib/test_miner_rover_variants.py`.

## gloops-airshow-hard (GAME Mode = SANDBOX, 1 VESSEL + 1 asteroid, derived from gloops-airshow)

`gloops-airshow`'s `persistent.sfs` and `persistent.loadmeta` byte for byte, except four
values in the top-level `PARAMETERS` node: `preset = Normal -> Hard` and, in its `FLIGHT`
section, `CanQuickLoad`, `CanRestart` and `CanLeaveToEditor` `True -> False` (the three
flight flags KSP's own Hard preset turns off; the `DIFFICULTY` section is untouched).
`preset` is only a label: decompiled `GameParameters.Load` parses it and then loads every
section's values as written. The `rewind-b9` injector builds its RewindPoint quicksave from
the staged save, so the re-fly the lanes invoke also loads a `CanRestart = False` game. The
S4.1 host on a Hard-preset flight, for KSP-SETTINGS-AUDIT S7 (stock hides Revert Flight,
re-fly Retry is not offered, Merge / Discard by leaving the flight). Built and drift-gated
by `harness/tools/build_gloops_airshow_hard.py` (`--check`) and
`harness/lib/test_gloops_airshow_hard.py`; no `Ships/VAB` or `AddOns` copy because its lanes
launch nothing through kRPC. Host of `RF-16-hard-preset-refly-exit-merge` and
`RF-17-hard-preset-refly-exit-discard` (two lanes, one leaf: neither harvests its produced
save, so the shared staged directory is harmless).

## career-pad-craft-hard (GAME Mode = CAREER, 1 VESSEL, derived from career-pad-craft)

`career-pad-craft`'s `persistent.sfs` and `persistent.loadmeta` byte for byte, except eleven
values in the top-level `PARAMETERS` node set to KSP 1.12.5's Hard preset (decompiled
`GameParameters.SetDifficultyPresets`): `preset = Custom -> Hard`; `FLIGHT` `CanQuickLoad`,
`CanRestart`, `CanLeaveToEditor` `True -> False`; `DIFFICULTY`
`BypassEntryPurchaseAfterResearch` `True -> False` and `AllowOtherLaunchSites`
`False -> True`; `CAREER` funds / rep / science gain `1 -> 0.6` and funds / rep loss
`1 -> 2`. The source already carries every other Hard value (starting funds 10000, decline
rep 3, no respawn, resource abundance 0.5, CommNet on), and the builder asserts each of them.
The first career fixture that is not x1: the game-settings axis's Hard host. Built and
drift-gated by `harness/tools/build_career_pad_craft_hard.py` (`--check`) and
`harness/lib/test_career_pad_craft_hard.py`; no `AddOns` copy (seam-only lanes). Host of
`HC-1-hard-career-ledger`.

## career-science-pad-hard (GAME Mode = CAREER, 1 VESSEL, derived from career-science-pad)

`career-science-pad`'s `persistent.sfs` (CRLF, as committed) and `persistent.loadmeta` byte
for byte, except the same eleven `PARAMETERS` values `career-pad-craft-hard` sets (KSP 1.12.5's
Hard preset: x0.6 funds / science / reputation gain, x2 losses, quickload / restart /
leave-to-editor off, entry purchase required, other launch sites allowed). The EDITS table is
imported from `build_career_pad_craft_hard.py`, so the two Hard hosts cannot disagree; the
source's PARAMETERS node equals `career-pad-craft`'s, which the drift test asserts. The Hard
host for a career that EARNS: L3's science-bench pad craft (antenna + batteries) under Hard
multipliers. Built and drift-gated by `harness/tools/build_career_science_pad_hard.py`
(`--check`) and `harness/lib/test_career_science_pad_hard.py`; no `AddOns` copy. Host of
`HC-2-hard-career-earn-spend`.

## career-pad-craft-zero-funds (GAME Mode = CAREER, 1 VESSEL, derived from career-pad-craft)

`career-pad-craft`'s `persistent.sfs` and `persistent.loadmeta` byte for byte, except three
lines: `SCENARIO Funding funds = 500000 -> 0`, `PARAMETERS CAREER StartingFunds = 10000 -> 0`
and the loadmeta's cached `funds = 500000 -> 0`. No `Parsek/` directory, so its first boot is
a first-ever Parsek load of a career that starts at zero funds (KSP-SETTINGS-AUDIT S4). Built
and drift-gated by `harness/tools/build_career_pad_craft_zero_funds.py` (`--check`) and
`harness/lib/test_career_pad_craft_zero_funds.py`; no `AddOns` copy (seam-only lane). Host of
`ZF-1-zero-funds-career`.

## career-pad-craft-purchase (GAME Mode = CAREER, 1 VESSEL, derived from career-pad-craft)

`career-pad-craft`'s `persistent.sfs` and `persistent.loadmeta` byte for byte, except three
lines: `PARAMETERS DIFFICULTY BypassEntryPurchaseAfterResearch = True -> False`, `SCENARIO
Reputation rep = 0 -> 120` and the loadmeta's cached `reputationPercent = 0 -> 12`. So a
researched part costs its entry cost, and Aggressive Negotiations (which stock refuses below
its required reputation; `cs-career-mun4` activated it at 115) can be activated. No committed
career had both: the entry-purchase hosts hold reputation 0 or 2, and every reputation-rich
host bypasses entry purchases. The multipliers stay x1 (unlike `career-pad-craft-hard`), so
nothing sits between the strategy's reputation leg and the rule under test. Built and
drift-gated by `harness/tools/build_career_pad_craft_purchase.py` (`--check`) and
`harness/lib/test_career_pad_craft_purchase.py`; no `AddOns` copy (seam-only lanes). Host of
`RW-23-strategy-part-purchase-rebuy` and `RW-24-strategy-slot-needed-after-rewind`.

## career-pad-craft-funding-mods (GAME Mode = CAREER, 1 VESSEL, derived from career-pad-craft)

`career-pad-craft`'s `persistent.sfs` with two nodes added and nothing changed (State Funding's
difficulty settings and its scenario data, the answer to its government window), the source's
`persistent.loadmeta` byte for byte, and Bureaucracy's `BureaucracySettings.cfg`. Both mods get a
budget period of nine minutes (they pay at UT 540, 1080 and 1620), so a replay in orbit can be under
way when one ends. Bureaucracy's own data is left out on purpose: its first budget is then the one of
a career that gets the mod. Built and drift-gated by
`harness/tools/build_career_pad_craft_funding_mods.py` (`--check`) and
`harness/lib/test_career_pad_craft_funding_mods.py`; no `AddOns` copy (seam-only lane). Host of
`FMP-1-funding-mods-paid-once-after-rewind`.

## career-gs1-two-stage-pad (GAME Mode = CAREER, 1 VESSEL, derived from fresh-career + gs1-two-stage-pad)

`career-pad-craft`'s recipe with a different donor: `harness/tools/build_career_gs1_two_stage_pad.py`
runs `build_career_pad_craft.build` over `fresh-career`'s save with `gs1-two-stage-pad` as the
donor and `Valentina Kerman` as the crew. Three edits against `fresh-career`: its empty
`FLIGHTSTATE` replaced by the donor's minus the `Ast. VPA-167` asteroid (`activeVessel` 1 -> 0),
Valentina's roster row replaced by the donor's `Assigned` one, and the donor's inert
`ParsekScenario` node copied in (the FLIGHT focus route needs it, CL-1 flight 1); plus the
loadmeta restamp (vessel count, UT). The `GS1 Auto-Chute Booster` VESSEL node (pid
2200110033: mk1pod.v2 + chute + TD-12 over an OKTO2 probe booster with six radial chutes) is the
donor's byte for byte, so `gs1_auto_chute_booster` and QL-4's parameters transfer; a persisted
vessel loads regardless of the career's tech unlocks and the lane never launches from the
editor. Every career surface is `fresh-career`'s: 500000 / 100 / 0, facilities at level 0 (a
landed Kerbin EVA is still allowed), and an EMPTY ProgressTracking tree, which is the hosted
lane's premise: the first EVA on Kerbin's surface pays the SurfaceEVA milestone. `AddOns/` is
the base's; the donor's `Ships/` is not copied. Built and drift-gated by the builder
(`--check`) and `harness/lib/test_career_gs1_two_stage_pad.py` (byte-identity with a fresh
build, the vessel against the donor's, the empty progress tree). Host of
`QL-2b-quickload-booster-career-reward-not-paid`.

## career-gs1-leadership-pad (GAME Mode = CAREER, 1 VESSEL, derived from career-gs1-two-stage-pad)

`career-gs1-two-stage-pad` with stock's Leadership Initiative already active, and nothing else
different: `harness/tools/build_career_gs1_leadership_pad.py` adds one
`STRATEGY { name = LeadershipInitiative  date = 0  factor = 0.0500000007 }` to the empty
`StrategySystem` `STRATEGIES` node and restamps the Title; the loadmeta and `AddOns/` are copied
byte for byte. Leadership Initiative multiplies Progression (milestone) rewards, so the hosted
lane's SurfaceEVA milestone carries a strategy share. A save node, not an activation: activating
it in game costs a 14.5 reputation setup fee and this career's pool is 0, while decompiled
`Strategy.Load` marks any loaded `STRATEGY` node active and registers its effects (the node is
the shape `StrategySystem.OnSave` writes). Parsek's ledger holds no activation row for it, which
`StrategyStatePatcher` reads as Unmanaged and leaves alone. Drift-gated by the builder (`--check`)
and `harness/lib/test_career_gs1_leadership_pad.py`. Host of
`QL-2c-quickload-strategy-share-not-kept`.

## lab-lko-sandbox (GAME Mode = SANDBOX, 1 VESSEL + 1 asteroid, harvested from LABX-1)

The `LABX-1-lab-orbit-ascent` produced save (run `2026-10-17_1957`, PASS attempt 1, the current
craft shape; first harvested from `2026-10-17_1747` before the antenna and tender), harvested
from the run's own snapshot by `harvest_bdock_station.py --target-name lab-lko-sandbox
--expect-situation ORBITING` (never `--force`). The by-construction `LABX Orbital Lab`
(`harness/tools/build_lab_orbit_craft.py`) parked ORBITING Kerbin at ~107 x 93 km, throttle cut,
ONE vessel of 26 parts with the spent booster gone: Mk1 pod (Valentina Kerman, Pilot) with a
Communotron 16-S, the probe tender above it (Clamp-O-Tron Jr pair, OKTO, Z-200; never staged),
Science Jr, Mystery Goo, 2HOT, PresMat, Mobile Processing Lab (Bob Kerman, Scientist, in lab
seat 0), RW-L wheel, X200-16 + Poodle with eight RTGs and four Z-400s. Plus the stock `Ast. VPA-167` asteroid KSP
spawned during the coast. No recordings (the lane pins `autoRecordOnLaunch` false); the
ParsekScenario node is the forge base's inert one with two dead `MILESTONE_STATE` rows (the
`eva2-lko-crewed` / `gs2-orbital-stack` shape). The harvest dropped the forge base's five library
craft and kept a byte-identical copy of `LABX Orbital Lab.craft`, its second consumer, so the
craft was promoted to `fixtures/ships/`; `shared-ships.toml` overlays all six. SANDBOX has no
R&D, so the lab stores no data here: this save is the DONOR of `lab-lko-science`.

## lab-lko-science (GAME Mode = SCIENCE_SANDBOX, 1 VESSEL, derived from fresh-science + lab-lko-sandbox)

The science-lab lanes' host. `harness/tools/build_lab_lko_science.py` runs
`build_career_pad_craft`'s splice shape over `fresh-science`: its empty `FLIGHTSTATE` replaced by
`lab-lko-sandbox`'s minus the asteroid (`activeVessel` 1 -> 0; the vessel byte for byte),
Valentina's and Bob's roster rows replaced by the donor's `Assigned` ones, the donor's
ProgressTracking (this flight's FirstLaunch / records / ReachedSpace / Kerbin Orbit, so loading
does not award orbit again) and ParsekScenario node (its `MILESTONE_STATE` rows excised, the
`duna-park-probe` precedent) copied in, and 29 `Tech` nodes added, `state = Available`, each
listing every part it unlocks: the closure of the craft's parts' nodes under the AUTOMATION
instance's tree (`GameData/ModuleManager.TechTree`, CommunityTechTree + ProbesBeforeCrew), so
the lab is unlocked through `specializedCommandModules`, not stock `advExploration`. The science
pool stays `fresh-science`'s 100 (the nodes are granted, not bought). `AddOns/` is the base's;
the craft arrives through the `shared-ships.toml` overlay. Built and drift-gated by the builder
(`--check`) and `harness/lib/test_lab_lko_science.py`.

## lab-pad-seeded (GAME Mode = SCIENCE_SANDBOX, 1 VESSEL PRELAUNCH, derived from lab-lko-science)

`harness/tools/build_lab_seeded_variants.py`: `lab-lko-science` with two edits. The LABX
Orbital Lab upper stage (as flown: booster gone, Poodle staged at zero throttle) is moved to
the LaunchPad, every pad-dependent VESSEL key (sit `PRELAUNCH`, landed, landedAt, lat, lon,
nrm, rot, camera) and the ORBIT block taken from `gs1-two-stage-pad`'s KSP-written vessel,
alt / hgt from the pad surface plus the stage's root-to-Poodle-node height (stock's
CheckGroundCollision settles it on unpack). PRELAUNCH, not LANDED, because stock offers
Revert to Launch only for a vessel that loaded PRELAUNCH (FlightDriver sets
CanRevertToPostInit from it; VN-5 proved the route). Revert to VAB cannot be carried by any
fixture. The lab: `dataStored = 204` (the stock lab-value sum of its sixteen subjects),
`storedScience = 12.5`, `EXPERIMENT_DATA` = the Thermometer, PresMat, Goo and Materials Bay
subjects at Kerbin FlyingLow / FlyingHigh / InSpaceLow / InSpaceHigh; research off. Hosts
LAB-9b / LAB-14. Drift-gated by `--check` and `harness/lib/test_lab_seeded_variants.py`.

## lab-lko-seeded (GAME Mode = SCIENCE_SANDBOX, 1 VESSEL ORBITING, derived from lab-lko-science)

Same builder: `lab-lko-science`'s orbiting vessel unchanged but for the lab, whose stores sit
just under the stock caps (`dataStored = 740` of 750, `storedScience = 499` of 500, the caps
being part-cfg values the converter clamps to). `EXPERIMENT_DATA` lists the twelve
FlyingLow / FlyingHigh / InSpaceHigh subjects and leaves the four InSpaceLow ones out, so in
this orbit the Thermometer (lab value 5) and PresMat (8) still fit and the Goo (15) and
Materials Bay (22) are refused for capacity. Research off. Hosts the lab-cap lanes.
Drift-gated with `lab-pad-seeded`.

## lab-lko-seeded-transmit (GAME Mode = SCIENCE_SANDBOX, 1 VESSEL ORBITING, derived from lab-lko-science)

`harness/tools/build_lab_lko_transmit.py`: `lab-lko-science` with ONE vessel edit, the lab's
`storedScience = 0` -> `12.5` (the pad variant's value: a transmit pays 12.50 at once, 12 Mits
in six 16-S packets, 72 EC). `dataStored` stays 0 and `EXPERIMENT_DATA` stays empty, so every
subject is storable. The probe tender stays joined above the pod by its two PreAttached
Clamp-O-Tron Jr ports: its first `PartAction button=undock` is the Re-Fly separation (a
JointBreak split with cause UNDOCK and two controllable sides, so a Rewind Point). Research
off. Hosts LAB-10 / LAB-10b / LAB-13. In this orbit the KSC ground station sees the vessel from
about UT 2105 to 2480 (the first pass after the fixture's UT 355.8), so the lanes transmit
inside that window. Drift-gated by `--check` and `harness/lib/test_lab_lko_transmit.py`.

## lab-lko-wildblue (GAME Mode = SCIENCE_SANDBOX, 1 VESSEL ORBITING, derived from lab-lko-science)

`harness/tools/build_lab_lko_wildblue.py`: `lab-lko-science` as a save flown with MOLE or Pathfinder
installed, whose patch gives the stock Mobile Processing Lab a `WBIExperimentLab` and ResearchKits.
The added module holds 12 science, which its Transmit button pays at once, and its research is on;
the part also gets 120 of 120 ResearchKits. Hosts WBI-1 on `modded-wildblue`; without the mods KSP
drops both. Drift-gated by `--check` and `harness/lib/test_lab_lko_wildblue.py`.

## lab-lko-tender-rcs (GAME Mode = SCIENCE_SANDBOX, 1 VESSEL ORBITING, derived from lab-lko-seeded-transmit)

`harness/tools/build_lab_lko_tender_rcs.py`: `lab-lko-seeded-transmit` with six parts appended
on the probe tender's OKTO, so MechJeb's docking autopilot can fly the tender: four RCSBlock.v2
(a 4-way symmetry ring) and two full radialRCSTank (20 MonoPropellant each, a 2-way pair, so
the centre of mass stays on the stack axis), their part texts copied from `bdock-recorded` and
`miner-rover-full` at build time, with fresh cid / uid / persistentId. The one other vessel edit
is the RCS action group `True` -> `False` (the blocks spend no monopropellant while the pair is joined; the d5_redock mission turns RCS on for the tender alone).
The LABX craft file is untouched and both parts are already researched (`advFlightControl`).
Hosts LAB-13b (separate, re-dock, process while docked, true undock, transmit). The KSC window
is the base's (about UT 2105 to 2480). Drift-gated by `--check` and
`harness/lib/test_lab_lko_tender_rcs.py`.

## The Klaw / asteroid hosts: ast-klaw-lko, com-klaw-lko, ast-miner-lko, ast-mothership-lko (GAME Mode = SANDBOX, ORBITING, derived from lab-lko-sandbox)

`harness/tools/build_ast_klaw_fixtures.py`: `lab-lko-sandbox` with every vessel replaced, so a
lane starts already parked beside a rock in low Kerbin orbit instead of flying an ascent and a
rendezvous. Every vessel rides the LABX's own orbit (about 100 km, the base's UT 355.83) with
only MNA moved by its along-track offset, so the set stays together to within the orbit's 1
percent eccentricity over a lane.

- `ast-klaw-lko` (AST-1, AST-2): `AST Klaw` (active, pid 2710401000) at 0 m, the base asteroid
  `Ast. VPA-167` (pid 1490391000, class A) 60 m ahead, `AST Watcher` (an OKTO and a Z-200, pid
  2710403000, the post-rewind focus) 300 m behind.
- `com-klaw-lko` (COM-1): the same with the comet `UnknownComet` of `depot-route-recorded`
  (pid 3656867723, nucleus radius 44.47 m, size 5 kept) 150 m ahead.
- `ast-miner-lko` (AST-3): `AST Miner` (the Klaw probe plus a MiniDrill, an empty RadialOreTank
  and two Z-400 packs, pid 2710402000) at 0 m, the rock 60 m ahead, `AST Depot` (an OKTO, a Ready
  Jr port, an empty RadialOreTank of part pid 2710004003, pid 2710404000) 150 m behind.
- `ast-mothership-lko` (AST-4): `AST Klaw` with a mothership (Jr port of part pid 2710001010,
  OKTO, Z-200) PreAttached under the probe's own Jr port, the rock 100 m ahead.

The Klaw probe: an OKTO root, a Z-200 above it, the Klaw (`GrapplingDevice`) forward-most on
+Y, a Jr port under the OKTO, four RV-105 blocks and two Stratus-V tanks on the OKTO ring. Part
bodies are donor text byte for byte (`lab-lko-sandbox`, `bdock-recorded`, `miner-rover-full`).
INVENTED, since no committed save carries a Klaw: the Klaw PART header (mass, surface
attachment, position) and a body with NO MODULE node (prefab defaults, disarmed; the shape stock
writes for an unloaded asteroid), the rock DISCOVERY (`state = 29`, `lifetime` / `refTime` =
Infinity, asteroid `size = 0`), every non-donor position, and the identities. Save edits:
CommNet off (an OKTO cannot translate on RCS without a link), full SAS in sandbox on (the
approach holds SAS Target), Bob and Valentina freed. Whether KSP loads and saves the module-less
Klaw normally is a first-flight observation. Drift-gated by `--check` and
`harness/lib/test_ast_klaw_fixtures.py`.

## station-pair-lko (GAME Mode = SANDBOX, 3 VESSELS ORBITING, derived from lab-lko-sandbox)

The LSD-5 host (owner ruling R14's origin half: a supply route that starts docked at an
orbital station pauses while that station is off its recorded orbit).
`harness/tools/build_station_pair_lko.py` runs `build_ast_klaw_fixtures.py`'s writer over
`lab-lko-sandbox` with every vessel replaced, all three on the LABX's own orbit (about 100 km,
UT 355.83) with only MNA moved:

- `LSD5 Tug` (active, type Probe, pid 2710511000) at 0 m: an OKTO, a Ready Jr port on top
  facing Station A, a Z-200, four RV-105 blocks, two Stratus-V pairs (80 MonoPropellant), two
  Z-400 packs and one EMPTY RadialOreTank (part pid 2710011007).
- `Station A` (type Station, pid 2710512000) 40 m ahead: an OKTO, a Ready Jr port under it
  facing the tug, a Z-200, three RadialOreTanks of 75 Ore each and one Sepratron (part pid
  2710012006) whose SolidFuel is cut to 1 unit (about 8.9 m/s for the station). The tanks and
  the Sepratron all sit at the OKTO's origin on the stack axis, so the centre of mass stays on
  the motor whatever the tanks drain and the push spins nothing.
- `Station B` (type Station, pid 2710513000) 40 m behind: an OKTO, a Ready Jr port on top
  facing the tug, a Z-200 and three EMPTY RadialOreTanks (the first of part pid 2710013003).

Part bodies are donor text byte for byte (`lab-lko-sandbox`, `bdock-recorded`,
`miner-rover-full`, `b18-dres-pad`); every position, the overlapping Station A layout and the
identities are invented. Save edits are the Klaw hosts' (CommNet off, full SAS in sandbox, Bob
and Valentina freed). Whether KSP loads the overlapping parts and the Sepratron's push as
derived is a first-flight observation. Drift-gated by `--check` and
`harness/lib/test_station_pair_lko.py`.

## station-pair-rcs-lko (GAME Mode = SANDBOX, 3 VESSELS ORBITING, derived from lab-lko-sandbox)

The host of the recording lanes STY-0 and RDK-4, written by the same builder as
`station-pair-lko` (`harness/tools/build_station_pair_lko.py`), with the same vessels, vessel
pids and part pids, and two differences:

- `Station B` can fly: four RV-105 blocks and one Stratus-V pair (40 MonoPropellant) on its
  OKTO, 0.8 m down, about the height of its centre of mass (12 parts instead of 6). RDK-4
  switches to it and flies it onto the tug.
- `Station A`'s Ore is 75 instead of 225, all in one tank (part pid 2710012003). The seam's
  `PartAction transfer` fills a tank from every other part of the docked pair, the station's
  parts first, so a station with ore in a second tank cannot be given any. STY-0 gives 5 back.

Whether MechJeb docks with the station's ring is a first-flight observation. Drift-gated by
`--check` and `harness/lib/test_station_pair_lko.py`.

## station-trio-rcs-lko (GAME Mode = SANDBOX, 4 VESSELS ORBITING, derived from lab-lko-sandbox)

The host of the recording lane STY-1 (plan-routes-1-0-6 T5.0b, a flight from Station A to
Station B to Station C), written by the same builder: `station-pair-rcs-lko` with its three
vessels byte for byte and one more on the same orbit:

- `Station C` (type Station, pid 2710514000) 8,000 m behind the tug: `station-pair-lko`'s
  Station B again (an OKTO, a Ready Jr port on top, a Z-200, no RCS, 6 parts) with three EMPTY
  RadialOreTanks, 225 Ore of room, the first of part pid 2710014003.

8,000 m, because the docks leave the docked pair up to about 100 m of semi-major axis off C's
orbit, which moves C up to about 3.3 km by the end of STY-1's three laps at Station B: C is then
4.7 to 11.3 km behind, always one prograde burn and one lap away, and out of load range of the
first two docks. The builder's module comment has the bounds. Never loaded in the game yet.
Drift-gated by `--check` and `harness/lib/test_station_pair_lko.py`.

## The dkn-* hosts: dkn-claw-lko, dkn-drift-dock-lko, dkn-drift-dock-descent, dkn-drift-dock-depot, dkn-dead-base-lko, dkn-drift-dock-tug-keeps, dkn-magnets-blocked-lko (GAME Mode = SANDBOX, derived from lab-lko-sandbox)

`harness/tools/build_dock_neighbours_fixtures.py`, over the Klaw hosts' writer (same base, same
save edits, UT 355.83). Ships about to join, for three docking cases no recorded flight holds:

- `dkn-claw-lko` (DKN-1): `AST Klaw` (active, type Probe, pid 2710401000, the Klaw hosts' probe)
  and `DKN Derelict` (type Ship, pid 2710521000, a full X200-16 tank with an OKTO) 60 m ahead,
  standing on world up so its round side always faces the approach. The derelict outranks the
  probe, so stock merges the probe INTO it.
- `dkn-drift-dock-lko` (DKN-2, DKN-7): `DKN Watcher` (active, pid 2710522000) 100 m behind `DKN Station`
  (type Ship, pid 2710523000), and `DKN Tug` (type Probe, pid 2710524000) 8 m above the station,
  Jr port to Jr port, coming down at 0.15 m/s. The ports meet about 49 s after the save's UT
  with nobody flying.
- `dkn-drift-dock-descent` (DKN-3): the same station and tug, the tug active, both SUB_ORBITAL on
  a 100 x 30 km ellipse on the way down, 125 s before 70 km.
- `dkn-drift-dock-depot` (DKN-5): `DKN Depot` (type Ship, pid 2710525000), a battery and a port with
  no command part, and the same tug, active, drifting onto it.
- `dkn-dead-base-lko` (DKN-11): `DKN Lander` (active, type Lander, pid 2710526000) alone on the
  station's orbit: that depot as root with the tug built onto its port (a PreAttached pair), so an
  undock leaves the half with no command the old vessel id. Never loaded in the game yet.
- `dkn-drift-dock-tug-keeps` (DKN-14): the depot of `dkn-drift-dock-depot` with type Probe, the tug (active)
  and the watcher of `dkn-drift-dock-lko`. Equal types go by mass in stock, so the tug absorbs the depot and
  an undock lets the DEPOT go as the new vessel. Never loaded in the game yet.
- `dkn-magnets-blocked-lko` (DKN-17): the ships of `dkn-drift-dock-lko` with both ports sunk into their probe
  cores. The cores touch with the ports 0.36 m apart: inside stock's 0.5 m pull, outside its 0.06 m
  capture, so they pull and can never dock. The tug starts 60 m up at 1.2 m/s and arrives at about
  UT 405. Flown green `2027-01-01_0618`.

The tug's elements come from the station's state vector with the offset and the speed added
along world up, so the approach is a straight line on the port axis. Part bodies are donor text
byte for byte (`lab-lko-sandbox`, `bdock-recorded`, `miner-rover-full`); positions and
identities are invented. The first three flew 2026-12-22: the claw took hold and the ports docked by
the drift alone. Drift-gated by `--check` and `harness/lib/test_dock_neighbours_fixtures.py`.

## collision-pair-lko (GAME Mode = SANDBOX, 1 VESSEL ORBITING, derived from lab-lko-sandbox)

`COL Pair` (active, type Ship, pid 2710541000, 13 parts), one upright ship made of two on a
decoupler with no ejection force, 70 s before the descending node of the base's orbit (save UT
355.83). Each half is an OKTO on a full FL-T400, with empty FL-T200 tanks beside it that lie over the
other half's FL-T400. The empty tanks carry the pieces: a full FL-T200 per half and two nose cones on
the upper one, whose first tank to strike carries its FL-T200 and a cone. Turned off
its orbit and back, the upper half lands on the lower one and only the empty tanks break. Part
bodies are donor text (`lab-lko-sandbox`, `bdock-recorded`, `gs1-two-stage-pad`) but for the tank
amounts and the ejection force; positions and identities are invented. Flown
2026-12-25. Built and drift-gated by `harness/tools/build_collision_pair_lko.py` (`--check`) and
`harness/lib/test_collision_pair_lko.py`. Host of `COL-1-two-ships-shed-in-one-collision`.

## lab-pad-career (GAME Mode = CAREER, 1 VESSEL PRELAUNCH, derived from strategy-career + lab-pad-seeded)

The LAB-12 host (a lab transmit under a science-taking strategy). `harness/tools/build_lab_pad_career.py`
runs `build_career_pad_craft`'s splice shape over `strategy-career` (funds 500,000, reputation 25,
every facility at level 0, an EMPTY `STRATEGIES` node): its empty `FLIGHTSTATE` replaced by
`lab-pad-seeded`'s verbatim (the LABX Orbital Lab PRELAUNCH on the pad, its lab at 12.5 science /
204 data, the Communotron 16-S; save UT 355.83), Valentina's and Bob's roster rows replaced by the
donor's `Assigned` ones, the donor's inert ParsekScenario node inserted, the R&D `Tech` children
replaced by the donor's (`start` plus the craft's 29 nodes) and `sci` seeded to 400. Patents
Licensing (`PatentsLicensingCfg`) at the seam's factor 0.05 costs 263.25 science and nothing else;
Administration level 0 gives exactly one strategy slot (decompiled `GetActiveStrategyLimit`). The
strategy is NOT active in the save: the lane activates it through `KscAction activate-strategy`, so
Parsek sees a player activation. Everything else is `strategy-career`'s, ProgressTracking included.
Drift-gated by `--check` and `harness/lib/test_lab_pad_career.py`.

## logi-cargo-career (GAME Mode = CAREER, 1 VESSEL PRELAUNCH, derived from fresh-career + logi-cargo-pad)

The H73 host: H38's `Logistics` rig in a career, so `RouteRewindRedeliveryInGameTest`'s
funds-flat assertion runs with a live `Funding` singleton (every other Logistics host is
SANDBOX and skips it). `harness/tools/build_logi_cargo_career.py` runs
`build_career_pad_craft`'s splice shape over a copy of `fresh-career` (funds 500,000, science
100, reputation 0, every facility at level 0, an EMPTY ProgressTracking tree): its empty
`FLIGHTSTATE` replaced by `logi-cargo-pad`'s minus the `Ast. VPA-167` asteroid (`activeVessel`
1 -> 0; the `Logi Cargo Rig` VESSEL byte for byte, pid 2200110038, `type = Probe`, PRELAUNCH,
UT 25.26), the donor's ParsekScenario node inserted with its one `MILESTONE_STATE` row excised
(the `lab-lko-science` precedent), and the 29 `Tech` nodes of `build_lab_lko_science.TECH_NODES`
(the set `lab-pad-career` carries) plus three more, all added `state = Available` with the science
pool left at 100 (granted, not bought). The rig is uncrewed, so the ROSTER is `fresh-career`'s
untouched, and `build_career_pad_craft.build()` (Ship-only, crew swap) is not reused as is. Tech:
every rig part is unlocked. `liquidEngine2` (basicRocketry), `fuelTank` (advRocketry),
`smallCargoContainer` and the stored `evaRepairKit` (spaceExploration) and `FuelCell` (electrics)
come from TECH_NODES, the only committed ancestor-closed set holding those four nodes (no committed
file carries the tree's Parent entries), so the whole closure is granted rather than a guessed
subset. The other three come from a 2026-10-21 read of the automation instance's
`GameData/ModuleManager.ConfigCache` / `ModuleManager.TechTree` on the operator PC:
`probeCoreOcto2.v2` -> precisionEngineering (160; parents miniaturization or electrics),
`cargoContainer` -> advExploration (160; parent spaceExploration), the stored `evaScienceKit` ->
miniaturization (90; parent basicScience). Those three nodes list only the rig's part (the read did
not enumerate their other parts, which read as unpurchased). The builder's `verify()` checks every
rig part is listed by a granted node and every declared parent is granted. Career PARAMETERS
differ from the SANDBOX donor in ways a Logistics cell could see: `ResourceTransferObeyCrossfeed
= True` (donor False) and every facility at level 0 (a sandbox has every facility at its top
level). `AddOns/` is the base's; the donor's
`Ships/` is not copied. Drift-gated by `--check` and `harness/lib/test_logi_cargo_career.py`.

## The `<source>-career` route copies (GAME Mode = CAREER, derived from five SANDBOX route saves)

`rover-relay-c-recorded-career`, `depot-route-recorded-career`, `gloops-airshow-career`,
`bdock-recorded-career` and `rover-route-recorded-career`: the hosts of H74 / H75 (RVR-7 / RVR-8),
H76 (H40), H77 (H34), H78 (H39) and H79 (H58), each lane flying its source's driver steps
verbatim so the game mode is the only variable moved. `harness/tools/build_route_career.py`
builds all five by construction from the committed source save and `fresh-career` (both read,
never modified). Three files are rewritten; every other file (recordings, sidecars, baselines,
milestones, events, RewindPoints, AddOns, Ships) is the source's byte for byte, and each file
keeps its own LF / CRLF line endings.

- `persistent.sfs`: `Mode = CAREER`, a `<target> (CAREER)` title, `fresh-career`'s whole
  PARAMETERS node with the source's `ParsekSettings` child carried over, and `fresh-career`'s
  Funding (500000), ResearchAndDevelopment (science 100, plus `build_lab_lko_science.TECH_NODES`
  and `build_logi_cargo_career.RIG_EXTRA_TECH_NODES`, the 32 nodes H73's host carries, granted not
  bought), Reputation (0), ScenarioUpgradeableFacilities (every building at its TOP level,
  `lvl = 1`), StrategySystem, ScenarioContractEvents and ContractSystem, inserted at
  `fresh-career`'s relative positions. FLIGHTSTATE, ROSTER, ProgressTracking and the
  ParsekScenario node are untouched.
- `persistent.loadmeta`: `gameMode`, `funds`, `science`, `reputationPercent` and
  `ongoingContracts` from `fresh-career`.
- `Parsek/GameState/ledger.pgld` (none in `gloops-airshow`): the SANDBOX starting-value rows
  (ScienceInitial and ReputationInitial at 0, both in every source ledger), every
  MilestoneAchievement row with a non-zero funds / science / reputation award (5 / 18 / 12 / 5 in
  rover-relay-c / depot-route / bdock / rover-route; kept, they would make the seed refuse the
  live science pool and the walk run above the live funds), and the legacy supply-route rows
  (3 in depot-route, 4 in rover-route; the ledger load drops them anyway) are removed. Zero-award
  milestone rows and KerbalAssignment rows stay. Parsek therefore seeds funds 500000 and science
  100 off the career save at the first load; reputation 0 with no history stays deferred, as on
  `logi-cargo-career`. Any other pool-moving row type is refused by the builder, not guessed at.

Career PARAMETERS differ from the sandbox sources in ways a cell could see
(`ResourceTransferObeyCrossfeed = True`, CommNet `rangeModifier = 0.65`, `EnableKerbalExperience =
True`, the HETTN tech tree swapped for `GameData/ModuleManager.TechTree`). `bdock-recorded-career`'s
three RewindPoints quicksaves stay SANDBOX saves (no lane on it loads one). NOT FIT FOR LEDGER
GROUND TRUTH (L2-style) checks: the sources were flown in SANDBOX and carry no launch-cost,
recovery or hire rows. Drift-gated by `--check` and `harness/lib/test_route_career.py` (byte
identity, the per-source strip counts, career shape, and that each lane's driver equals its
source's). All six lanes flew green on their first flights on 2026-10-21. Measured at the first
load: stock earns career rewards the ledger has no row for on two copies, so the drawdown guard
logs clamps there. `depot-route-recorded-career` gets the Kerbin/Rendezvous milestone (+12000 funds,
+1 science, +2 rep; the source's ProgressTracking has no such node) and a +624 debris recovery.
`bdock-recorded-career` gets four KSC debris recoveries (+914 funds). Todo
ROUTE-CAREER-FIXTURES-EARN-STOCK-EVENTS-AT-LOAD.

## lab-lko-relay (GAME Mode = SCIENCE_SANDBOX, 1 VESSEL ORBITING, derived from lab-lko-science)

Same builder: `lab-lko-science`'s orbiting vessel (about 107 x 92 km, inclination 0.09 deg)
with `lab-pad-seeded`'s lab (`dataStored = 204`, the sixteen subjects, `storedScience = 12.5`,
research off), plus ONE save-level edit: `CommNetParams.enableGroundStations = False`. Stock
(decompiled `CommNetHome.CreateNode`) then removes every home that is not the KSC (the base
has `AllowOtherLaunchSites = False`), and with `occlusionMultiplierAtm = 1` the KSC sees the
lab only within about 31 degrees of longitude, so for most of each ~2,150 s synodic pass the
lab has no path home at all. The LAB-11 injection preset `ghost-commnet-lab` adds the one
committed relay recording (a Kerbin-synchronous RA-100 relay 50 deg west of the KSC) whose
ghost bridges it; the windows are derived and pinned by `GhostCommNetLabLaneGeometryTests`.
Drift-gated with `lab-pad-seeded`.

## fresh-science (GAME Mode = SCIENCE_SANDBOX)

Science pool only: `ResearchAndDevelopment sci = 100`, no Funding / Reputation /
facilities / contracts. `CareerSaveParser` sets hasFunds / hasRep false (oracle
facet-skips them). Stock starting kerbals (Jeb/Bill/Bob/Val), no applicant. Used by
`L1-research-node-science` (research `basicRocketry`, science-only assertion). Depends on
the M-C1 `research-node` SCIENCE_SANDBOX readiness widen (RnDPresent) which has landed.
No craft is committed in the save; `fixtures/shared-ships.toml` overlays the shared
`Jumping Flea` (every part on the start node) for `SH-1-science-held-for-committed-tech`,
which launches it from the VAB to record a pad flight to rewind to.

## fresh-sandbox (GAME Mode = SANDBOX)

No economy pool at all: every `hasX` false. Stock starting kerbals. Used by
`L1-passive-sandbox` (pure B10 passive variant, no KscAction driven).

**KNOWN BLOCKER (not a fixture defect):** a SANDBOX template has no pools by definition,
and `run.py::_capture_seed_baseline` terminal-INVALIDs any `[expectations.ledger]`
scenario whose template parses with all pools absent (`invalid-fixture`). So
`L1-passive-sandbox` stays terminal-INVALID at run time until either (a) the seed-baseline
gate is taught to accept a no-pools template when the manifest is empty (expected == seed
== all-absent, the facet-skip path the spec assumes), or (b) the `[expectations.ledger]`
block is removed from `L1-passive-sandbox` (it then runs as a pure recording-invariants
passivity proof). ~~Left at `pending-fixture` until that is resolved.~~ RESOLVED - it is `tier = "daily"` and live-proven (see the status paragraph below).

## Recorded-state fixtures - where they ARE documented, and five that are here

This file's scope is the FILE-CONSTRUCTED career/fresh templates above. The
RECORDED-state fixtures (harvest `--keep-parsek`, where the committed RECORDING is the
payload) are documented in `harness/lib/test_saveparse.py::RECORDED_FIXTURES` - one
commented block per fixture carrying its provenance, its measured shape and its pins -
plus each one's own `harness/tools/build_*.py` header. That is deliberate rather than an
omission: the pin and the prose sit in the same place, so a re-harvest that moves the
shape reds against the paragraph describing it. Do not restate a recorded fixture's shape
here; a second copy of a moving list is a second thing to leave stale.

FOUR ENTRIES SIT HERE ANYWAY, each for its own reason. `rover-route-recorded`,
`rover-relay-recorded` and `rover-relay-c-recorded` are POINTERS worth keeping, because
the naming rule they rest on can destroy an operator's own save if it is ever forgotten -
and because the two relays' reasons to exist are things no structural facet can express
(one carries ZERO origin proofs, the other TWO that name the WRONG origin).
(A fifth, `rover-route-career`, was retired 2026-10-21 with the supply-route money it was
built to measure, todo LOGISTICS-WITHOUT-MONEY.) `refly-a-recorded` is here because of a LIMITATION a
lane author must meet before choosing it and that no facet states: its RewindPoint is
gone, so it cannot re-fly. No entry restates a shape `RECORDED_FIXTURES` already pins.

### refly-a-recorded (GAME Mode = SANDBOX, 2 real vessels + 5 asteroids)

The RE-FLY CONTINUATION host (RF-7M / RF-7T), landed 2026-09-08. Harvested from the
operator's own MANUAL Re-Fly session on the DEV instance, collected into the umbrella
`logs/2026-09-08_2317_refly-a-manual/` (save `re-fly-a`) against DLL commit `2effc9d49`
(main at the time); finished by `harness/tools/build_refly_a_recorded.py`, shape pinned in
`RECORDED_FIXTURES` and wired into the suite by
`harness/lib/test_build_refly_a_recorded.py`.

**THE SEED SESSION, because the fixture is only legible against it.** A crewed "Kerbal X
With Probe" launched; the probe decoupled at UT 189.32 into a two-slot RewindPoint (slot 0
the pod, slot 1 the probe). The scene exited at UT 1078.5 with the pod ALIVE and
SUB-ORBITAL, so the finalizer extrapolated a re-entry tail - two `isPredicted` orbit
segments to an impact at UT 2348.5 - and stamped `terminal = Destroyed`. The commit
promoted slot 0 to `CommittedProvisional` (`IsUnfinishedFlight=true ... reason=crashed`),
and 230 ms later, inside the same commit, the optimizer's phase-change split at UT 191.04
moved the terminal onto a NEW chain tip without its `MergeState`. The slot read
`reason=sealedTipClosed` from then on, its Unfinished Flights row never drew, and after
the probe's re-fly merged, `ReapOrphanedRPs: reaped=1` deleted the RewindPoint quicksave.

**IT CANNOT RE-FLY, AND THAT IS WHY THIS ENTRY EXISTS.** The RP was reaped before the
save was collected, so a lane needing a live RewindPoint must fly one (the RF-1
`gs1_auto_chute_booster` sibling-down variant) or inject one of the three xUnit rewind
presets. What this fixture serves instead is everything that can be read WITHOUT one: the
map / TS render lanes over a predicted tail, and any load-time or classification lane.

Two further things a future re-harvest must not lose, both asserted by the builder's
`--check` rather than left to this prose:

- **It carries the corpus's only `RECORDING_SUPERSEDES` row** (the probe's re-fly,
  `d096297d` -> `rec_d4b696...`), live on both sides. The two free-play Duna strips each
  DROPPED an orphan supersede row; this one must survive.
- **It is a DEFECT fixture, so healing is a red, not an improvement.** Its chain tip
  carrying no `mergeState` key and its predicted segments having a subsurface periapsis
  are what RF-1 and RF-7 are authored against. If a re-harvest against a fixed DLL loses
  either shape, re-fly the lanes against that DLL - do not re-pin the fixture to whatever
  the new bytes say.
- **THE ANALYZER READS `RED=0 WARN=1` ON IT, AND THE WARN IS EXPECTED.** The one finding
  is `INV12-SPLIT-CLOSED-SLOT`, added by #1662, and it names this fixture's frozen defect
  chain: HEAD `32ca5546` `CommittedProvisional` -> TIP `8da7c2c2` `Immutable`. That is
  the rule doing its job on the corpus's only carrier of the shape, not a fixture fault.
  Do NOT "fix" it and do not baseline it away; a reading of `WARN=0` here means the
  defect shape is gone and the note above applies. The twin `refly-autopilot-recorded`
  reads `WARN=0`, which is the same pair stated in analyzer terms.

### refly-a-recorded-replay-scope (GAME Mode = SANDBOX, derived from refly-a-recorded)

`refly-a-recorded` byte for byte (every recording sidecar, `AddOns/`, the loadmeta and every
other line of `persistent.sfs`) plus one child node appended to the ParsekScenario node,
after `RECORDING_SUPERSEDES`: `PLAYBACK_REPLAY_SCOPE { inScope = 8da7c2c2a6d84505b4bc121fdb9f528f }`,
the replay-scope latch a save written while the Kerbal X pod tip replays carries
(`PlaybackScopeTracker.SaveInto`). A plain (not looped) committed recording draws a ghost only
in replay scope (BUG-B); the source loads at UT 700, past the pod tip's start 191.04, with no
latch, so its pod tip never draws there (FW-15's first flight `2026-11-28_1741`, INVALID
`ghost-not-resolvable`). A Cold load installs the latch (`Replay scope installed from the save
(load Cold): inScope=1`) and the pod tip plays from UT 700 with no loop; every other recording
stays historical as in the source. Built and drift-gated by
`harness/tools/build_refly_a_recorded_replay_scope.py` (`--check`) and
`harness/lib/test_refly_a_recorded_replay_scope.py`. Host of `FW-15-far-watch-ghost-ends-no-loop`.

### kerbin-splashdown-overlap-loop (GAME Mode = SANDBOX, derived from kerbin-splashdown-recorded)

`kerbin-splashdown-recorded` byte for byte (every recording sidecar, `AddOns/`, the loadmeta and
every other line of `persistent.sfs`) with two values of W1's Kerbal X RECORDING node
(`28b6e543d67c4d1c9e4763b451c01df5`, UT [34.54, 1274.68], launched from the pad, about
1,200 km downrange at its end) changed: `loopPlayback = False` -> `True` and
`loopIntervalSeconds = 10` -> `600` (no `loopTimeUnit`, so seconds). The recording loops on
its own every 600 s, shorter than its 1240.1 s, so it is a plain one-recording overlap loop:
copy k launches at 34.54 + 600 k and up to three copies fly at once. It is loopable (it names
a launch site), so the load sweep `SanitizeNonLoopableLoopPlayback` keeps the flag (a pure
orbital coast loses it: the first FW-30 host, `refly-a-recorded` with the pod tip looped, was
un-looped at load). No mission is looped (the save has no MISSION node). The ship is the pad
debris (pid 1013365558), beside every copy's launch. Built and drift-gated by
`harness/tools/build_kerbin_splashdown_overlap_loop.py` (`--check`) and
`harness/lib/test_kerbin_splashdown_overlap_loop.py`. Host of
`FW-30-far-watch-w-overlap-copies`.

### refly-a-recorded-end-spawn (GAME Mode = SANDBOX, derived from refly-a-recorded)

`refly-a-recorded` byte for byte (every recording sidecar, `AddOns/` and every other line)
with the probe recording `rec_d4b696b61b544c1e8013073c611c8477` (the Re-Fly attempt, UT
[190.40, 1060.71], terminal Orbiting, `_vessel.craft` ORBITING with no crew) put back to
"not yet spawned": its `spawnedPid = 3049612057` line and the vessel that pid names (the last
VESSEL of FLIGHTSTATE, after the active Flea, so `activeVessel = 1` is unchanged) are dropped,
the ParsekScenario node gains `PLAYBACK_REPLAY_SCOPE { inScope = rec_d4b696b61b544c1e8013073c611c8477 }`
after `RECORDING_SUPERSEDES` (the source loads at UT 700, past its start, with no latch), and
`persistent.loadmeta` reads `vesselCount = 1`. A Cold load installs the latch, the probe's
ghost plays from UT 700 and its end at 1060.71 spawns the vessel. Built and drift-gated by
`harness/tools/build_refly_a_recorded_end_spawn.py` (`--check`) and
`harness/lib/test_refly_a_recorded_end_spawn.py`. Host of `FW-16-far-watch-end-spawn-switch`.

### refly-autopilot-recorded (GAME Mode = SANDBOX, 2 real vessels + asteroids)

`refly-a-recorded`'s FIXED-BEHAVIOUR TWIN, landed 2026-09-09. Produced by
`RF-9-atmosphere-exit-split-stays-open` run `2026-09-08_2258` (PASS attempt 1, on the
post-#1658 / post-#1659 DLL, deployed hash `cd8ddb6b691e3fb8`), harvested with
`--keep-parsek` and finished by `harness/tools/build_refly_autopilot_recorded.py`;
shape pinned in `RECORDED_FIXTURES`, gated by
`harness/lib/test_refly_autopilot_recorded.py`.

**IT IS HERE FOR THE PAIR, and the pair is the whole regression floor for PR #1658.**
The seed and this save are the same flight shape - a crewed Kerbal X whose probe-cored
core comes off inside the atmosphere, whose top stack then coasts out through 70 km and
is left there when the scene exits, so the optimizer splits the promoted recording at
the Atmospheric -> ExoBallistic boundary - with opposite outcomes frozen on disk:

    refly-a-recorded   (pre-fix)   TIP 8da7c2c2  chainIndex 1  NO mergeState key
    refly-autopilot    (post-fix)  TIP a76c3839  chainIndex 1  mergeState = CommittedProvisional

and this one carries it TWICE, on the pod chain and on the probe chain, which is both
slots of one RewindPoint rather than one. The drift test reads the SIBLING fixture too,
so a re-harvest that healed the defect copy cannot leave this one asserting against
nothing.

**AND IT IS REPRODUCIBLE, WHICH IS THE OTHER HALF OF WHY IT EXISTS.**
`refly-a-recorded` is an evening an operator flew by hand and can never fly identically
again; this is the output of a committed spec plus a committed mission profile, so
re-harvesting it is a command rather than a session. That matters for the render lanes:
RF-7M / RF-7T read the seed's predicted tail today, and this save carries the same shape
(`a76c3839`, two `isPredicted` segments) on a flight anyone can re-fly.

**THE RENDER LANES WERE DELIBERATELY NOT RE-POINTED AT IT.** RF-7M's tokens are QUOTED
from a measured log and cut to the seed's own recording ids, and both lanes' headers are
the reproduction record for two defects: re-pointing them would throw that away and
replace measured tokens with derived ones, which is the trade the RF-7M re-pin of
2026-09-08 was careful to avoid. The right shape is a NEW lane over these bytes, with its
own reading run and its own derivation - and the fixture is committed so that lane costs a
spec rather than a flight night.

Two things a lane author must know before choosing it:

- **Its RewindPoint SURVIVED** (`rp_404ea488`, quicksave on disk) - the difference the
  fix makes - so unlike the seed this host CAN be re-flown.
- **Its RewindPoint quicksave's own rewind-to-LAUNCH references were CLEARED on
  2026-09-09**, and the reason is worth a lane author's attention. The quicksave embeds
  its own copy of the ParsekScenario, hints included, and the harvest had cleared only
  the copy in `persistent.sfs` - so RF-11's re-fly read the pruned name back out of
  `PARSEK_ACTIVE_TREE`, `SaveActiveTreeIfAny` copied it onto the tree root, and the
  analyzer FAILed `INV9-REWINDPOINT missing-rewind-save-provisional` on a recording
  pointing at a file this fixture does not carry. The edit is value-only (the keys stay,
  no PART name and no line count moves, so the deep-parse precondition and every pinned
  count are untouched) and both `build_refly_autopilot_recorded.py --check` and
  `CommittedFixtureRewindSaveTests` now gate the absence against any `parsek_rw_*` value
  rather than one key's spelling - the first pass cleared `rewindSave` and the lane was
  still red, because the key the restore reads is `resumeRewindSave`. Filed as
  RF11-REWINDPOINT-QUICKSAVE-CARRIES-A-PRUNED-REWIND-SAVE-HINT. `bdock-recorded`'s three
  quicksaves KEEP theirs: their bytes are more load-bearing and seven lanes re-fly that
  fixture green, which is the evidence the residual does not reach a FAIL there.

- **It carries NO rewind-to-LAUNCH save, and neither does any other recorded fixture.**
  The produced save had one and the harvest keeps it out, which is POLICY:
  `harvest_bdock_station.py` prunes the directory and clears the hint,
  `CommittedFixtureRewindSaveTests` forbids it everywhere, and
  `build_rover_route_recorded.py` gates the absence in both directions. A lane that needs
  a rewindable tree PRODUCES one in-run instead - `FlightRecorder.CaptureRewindSave`
  writes the quicksave at every non-promotion recording start, so StartRecording /
  StopRecording / CommitTree mints one that `tree=latest` resolves to, which is exactly
  what H58 does and what RF-4's re-host should do rather than carrying payload.

### refly-split-crewed-recorded (GAME Mode = SANDBOX)

The RP-SPLIT RE-FLY HOST, landed 2026-09-23 for RF-13 (TOMBSTONED-DEATH-RESURRECTS-ON-
RELOAD-AFTER-A-RP-SPLIT). Produced by `RF-13H-crewed-crash-refly-host` run
`2026-09-22_2315` (PASS attempt 1) and harvested with
`harvest_bdock_station.py --target-name refly-split-crewed-recorded --keep-parsek`;
shape pinned in `RECORDED_FIXTURES`.

GS-4's crewed Kerbal X with the probe-cored core discarded inside the atmosphere (the
RewindPoint at UT 118.48), and the top stack left coasting in the atmosphere at the scene
exit, so the finalizer ran it to a predicted impact. The result is ONE crewed recording
(pod `816a8822`, Bill and Bob) from launch through the rewind point to a death, with no
optimizer split, and Dead crew rows in the ledger. A re-fly merge of slot 0 therefore
SPLITS that recording at the rewind point, which is the common player shape and the one
no earlier fixture carried: `refly-autopilot-recorded` already holds a merged zero-point
re-fly, and RF-9's flight crosses 70 km so its death sits on the optimizer's second
segment. Never re-flown: no supersedes, no tombstones. The RewindPoint quicksave's
`rewindSave` and `resumeRewindSave` VALUES were cleared after the harvest (keys kept),
the corpus-wide RF-11 policy `CommittedFixtureRewindSaveTests` gates.

### refly-split-crewed-merged (GAME Mode = SANDBOX)

`refly-split-crewed-recorded` AFTER its RP-split re-fly merge, landed 2026-09-23 for
RF-13R (the cold-reload half of TOMBSTONED-DEATH-RESURRECTS-ON-RELOAD-AFTER-A-RP-SPLIT).
Produced by `RF-13-refly-split-crew-survives-reload` run `2026-09-23_1503` on the
post-#1770 DLL and harvested with
`harvest_bdock_station.py --target-name refly-split-crewed-merged --keep-parsek`; shape
pinned in `RECORDED_FIXTURES`.

The merge split pod `816a8822` at the rewind point: HEAD `816a8822` (29.92..118.48, no
terminal, crew end states moved to TIP) stays visible, TIP `2e31fb1e` (Destroyed) is
superseded by the re-fly `rec_92498045` (Orbiting, Bill and Bob aboard), and two
tombstones retire TIP's two Dead rows. Those rows still carry the ORIGIN's `ut` /
`startUT` 29.92 and `endUT` 325.9, so the next COLD load's `MigrateKerbalAssignments`
re-derives them: that re-derivation is what RF-13R reads. The harvest's situation gate
passed on the save's active vessel, an asteroid, so it proves nothing here; the
RewindPoint quicksave's `rewindSave` values were already clear (inherited from the
host).

### rover-route-recorded (GAME Mode = SANDBOX, 3 real vessels + 8 asteroids)

The supply-route lane host (RVR-1 / RVR-2 / RVR-3), landed 2026-08-30. Harvested from a
scratch COPY of the operator's hand-flown `logistics-rover-A` save (collected into
`.claude/worktrees/logs/2026-08-30_1106_rover-route/`), finished by
`harness/tools/build_rover_route_recorded.py`, shape pinned in `RECORDED_FIXTURES` and
wired into the suite by `harness/lib/test_build_rover_route_recorded.py`.

**IT IS NAMED FOR THE LANE AND NEVER FOR THE SOURCE SAVE, and that is a safety rule
rather than a style one.** `run.py::stage_fixture` rmtree's the same-named save inside
the automation instance, so a fixture called `logistics-rover-a` would DELETE the
operator's hand-played save the first time any scenario staged it. Every recorded harvest
follows this; `build_depot_route_recorded.py` states it in the same words.

Two facts about it belong in a human-readable place because they are what make it useful
and what a future re-harvest could silently lose:

- **Its route window is TARGET-branch**, because the two rovers carry DIFFERENT baked
  `persistentId`s. Every other committed route window in the suite is initiator-branch on
  one shared baked id (two Kerbal X descendants), which is why
  `RouteProof_ActiveAsTargetDockWindow_HasEndpointProof` and
  `RouteProof_CrossTreeCommittedPartner_HasEndpointProof` sit in H39's and H40's
  MEASURED_SKIPPED rosters as a HARVEST requirement. This is that harvest.
- **It carries no `ROUTES` node and no `mergeState` key anywhere** - i.e. it is the route
  CANDIDATE host (both trees already fully sealed, route not yet created), the mirror
  image of `depot-route-recorded` and not interchangeable with it. That is what gives
  `RVR-2`'s driven `RouteCommand action=create` something to do.
- **Its endpoint inventory was REPAIRED on 2026-09-01, after RVR-2's first flight**, and
  a re-harvest must repeat the repair rather than inherit these bytes. The source save
  was written AFTER the operator had hand-created route `fd6ee2ff` over the same trees
  and driven one Send Once, so the harvested endpoint `rover fuel 0` (pid 2123618197)
  carried that delivery's output: two extra `STOREDPART` nodes and no free inventory
  slot. RVR-2 flight 1 executed its whole driven chain and then blocked at cycle 0
  (`BLOCKED kind=DestinationFull reason=stored-part:evaScienceKit`) instead of
  delivering - a route-creation lane cannot start from a destination the same delivery
  has already filled. The builder strips exactly the two slots the delivery's own
  `Inventory store:` log lines name (`part7/mod1/slot1` evaChute, `part7/mod1/slot2`
  evaScienceKit), leaves the second container verbatim, and rewrites the module's
  `inventory = ` mirror. The 297.6 / 400 LiquidFuel is post-delivery too and is
  deliberately KEPT: 102.4 of headroom against a 97.6 manifest is what makes RVR-2's
  chain (run 1 in full, run 2 the 4.8 left, run 3 held) reachable in three driven runs.

All three are asserted by the builder's `--check`, so a re-harvest that lost any of them
reds in `harness/lib` rather than on a flight.

### rover-relay-recorded (GAME Mode = SANDBOX, 3 real vessels + 3 asteroids)

The ZERO-PROOF RELAY host (RVR-5 / RVR-6), landed 2026-09-02. **READ THE 2026-09-03
UPDATE AT THE END OF THIS SECTION FIRST**: the two fail-closed refusals described below
are both CLOSED, and RVR-5 now pins the ADMISSION of this relay rather than its refusal.
The refusal material is kept verbatim because these bytes are unchanged and the two
producer readings are still the only committed record of what the old behaviour was. Harvested from a scratch
COPY of the operator's hand-flown `logistics-rover-B` save (flown 2026-09-02, collected
into the umbrella `logs/2026-09-02_2041/`), finished by
`harness/tools/build_rover_relay_recorded.py`, shape pinned in `RECORDED_FIXTURES` and
wired into the suite by `harness/lib/test_build_rover_relay_recorded.py`.

**IT IS NAMED FOR THE LANE AND NEVER FOR THE SOURCE SAVE**, the same safety rule its
sibling states: `run.py::stage_fixture` rmtree's the same-named save inside the automation
instance, so a fixture called `logistics-rover-b` would DELETE the operator's hand-played
save the first time any scenario staged it.

The flight: three identical 16-part rovers A, B and C on the KSC shore, all LANDED on
Kerbin, each with one `ModuleCommand` and one `dockingPort2` and no grapple. C drove to B,
docked at UT 218.22, loaded +200 LiquidFuel (B 200 -> 0), undocked at UT 276.00, drove
~780 m to A, docked at UT 340.12, unloaded 126.8 LiquidFuel (A 200 -> 326.8), undocked at
UT 402.50 and drove away. Saved at UT 443.64 from the SPACE CENTER with C's recording
stopped. The three rovers sit **336 m apart (A-C), 783 m (A-B) and 983 m (B-C)** - far
outside the ~200 m docking range, so the relay is a genuine drive, and well inside physics
range of each other. **CORRECTED 2026-09-02 BY MEASUREMENT**: this used to conclude "so
any route driven over these bytes would take `path=loaded` rather than the sibling
fixture's `path=unloaded`". Separation does NOT decide the writer path on a DRIVEN lane -
RVR-7's first census read `path=unloaded` on every writer over the OTHER relay fixture,
whose rovers are just as close, because a seam `TimeJump` warps with the endpoints PACKED
and it is the load state at the DISPATCH TICK that decides. The separation still decides
what a PLAYER sees, and it is still what makes this a drive rather than a warp.

Four facts belong in a human-readable place, because they are what make it useful and what
a future re-harvest could silently lose:

- **NO ROUTE WAS EVER CREATED, and there are TWO INDEPENDENT fail-closed reasons.** The
  first is the product working by decision, the second is an open defect, and fixing only
  one still produces no route.
  1. **No `ROUTE_ORIGIN_PROOF`, because neither docked half is a player-typed depot.** The
     producer's own line, once per dock: `RouteOriginProof skipped: no depot half
     recId=1461186781 vessel='rover C' seams=2 candidates=0 isEva=False (neither docked
     half is typed Base or Station, so no supply origin was recorded; set the depot's type
     in the tracking station)`. All three rovers are `vesselType = Rover`. This is the
     standing todo entry ROUTE-ORIGIN-PROOF-REQUIRES-A-PLAYER-TYPED-DEPOT, and these are
     the first committed bytes that hold its output. It is a DIFFERENT zero from
     `rover-route-recorded`'s, whose producer skips because both trees start at a KSC site.
  2. **`RouteAnalysisStatus.MixedPickupDelivery` - an unwitnessed inventory gain, and
     unlike reason 1 this one is an OPEN PRODUCT DEFECT.** While docked at hop 1 the player
     moved the **same** `DeployedCentralStation` (and an `evaChute`) out of B's inventory
     into C's, and the station RE-HASHED in transit: it left B as `5072997a...` and arrived
     on C as `5bcde9ad...`. Stock's `ModuleInventoryPart.StoreCargoPartAtSlot(Part, int)`
     rebuilds a live `ProtoPartSnapshot`, so `ModuleGroundExpControl.OnSave` writes a
     runtime-computed `canComm` value the craft-authored `STOREDPART` never had, and
     `ComputeInventoryPayloadIdentityHash` hashes module-level values by design - so a
     value STOCK adds on the way through changes the identity of a part nobody swapped.
     `RouteAnalysisEngine.HasUnwitnessedInventoryGain` pairs gains to losses BY HASH, so
     the gain has nothing to pair with and the window fails closed. The `evaChute` and
     `evaScienceKit` moved in the same window closed cleanly, because their modules write
     nothing computed. Filed as
     LOGISTICS-INVENTORY-IDENTITY-HASH-BREAKS-ON-A-LIVE-CARGO-MOVE (OPEN, needs a design
     call). **THESE BYTES ARE THAT DEFECT'S ONLY COMMITTED SUBJECT and `RVR-5` is its
     regression instrument, so DO NOT "clean up" the fixture** - a re-harvest that moved no
     inventory would retire both silently, which is why the builder pins the whole
     gain/loss walk.
- **Both of its route windows are TARGET-branch with a cross-tree partner**, where
  `rover-route-recorded` holds that property once. Each window's `transferTargetPid` is
  carried by the single recording of its own origin tree, which is why the forest is THREE
  trees and why neither origin tree is spare payload.
- **The resource half of the relay BALANCES on both hops** (+200 / -200 and -126.8 /
  +126.8). A reader of RVR-5's `candidate-ineligible` refusal must not conclude the
  resource bookkeeping failed; it did not, the inventory half did, and only on hop 1.
- **Its `activeVessel` is a BUILDER EDIT.** The source was saved from the SPACE CENTER, so
  KSP left `activeVessel = 0` pointing at `Ast. UYX-230`, a stock asteroid in solar orbit.
  That save BOOTS - `IsLoadedGameFocusable` accepts it - straight into deep space 13.5 Gm
  out with all three rovers unloaded and every live-vessel `Logistics` guard skipping. The
  builder re-points it to index 1, `rover C`, LANDED. **A re-harvest must repeat that
  re-point**, and the harvest's `--expect-situation ORBITING` is armed against the SOURCE
  for exactly this reason (passing `LANDED` would fail the gate on a healthy source).
  The three asteroids are KEPT verbatim, on the sibling's precedent: pruning them would
  move every index the re-point resolves against for no benefit, and no lane reads them.

All four are asserted by the builder's `--check`, so a re-harvest that lost any of them
reds in `harness/lib` rather than on a flight.

**UPDATE 2026-09-03 - BOTH REFUSALS ARE CLOSED AND RVR-5 IS NOW A POSITIVE LANE.** Reason
2 was fixed by PR #1620, which rules stored inventory cargo GENERIC and matches it BY KIND
(part name + variant + per-resource fill bucket; module state ignored entirely), so stock's
transit-added `canComm` no longer touches the key - proven headless over these exact bytes
by `Source/Parsek.Tests/Logistics/InventoryPayloadKindKeyTests.cs`. Reason 1 was closed by
PR #1618, which moved the origin binding to the undock and off the depot type, plus the
analysis-side follow-up that derives the ORIGIN from the PICKUP WINDOW - the vessel the
transport took cargo FROM. Both serve the operator ruling of 2026-09-03: **route candidates
come from the ACTIONS - dock, take fuel or cargo FROM, undock, dock elsewhere, transfer TO,
undock = a valid route.** THE FIXTURE IS UNCHANGED; only what the analysis does with it
moved, and the builder still pins the whole gain/loss walk and both hash constants. Its
role is now the ZERO-PROOF half of a pair with `rover-relay-c-recorded` below.

ONE FURTHER FACT WORTH RECORDING HERE, because the section above states the opposite and
it cost a reading to settle: `RECORDED_FIXTURES` says a route driven over these bytes would
find no live endpoint, since `Part.Undock` re-pidded rovers B and A away from the pids the
windows name. That is true of the PID STEP only. `RouteEndpointResolver` walks RootPart ->
Pid -> SurfaceProximity, and the proximity step is bounded by
`RouteOrchestrator.SurfaceProximityRadiusMeters = 500` against the window's own recorded
`ENDPOINT_AT_DOCK` coordinates, which every one of these landed rovers is within metres of.
Treat "the endpoint cannot resolve" as unverified on both relay fixtures.

### rover-relay-c-recorded (GAME Mode = SANDBOX, 3 real vessels + 6 asteroids)

The WRONG-PROOF RELAY host (`RVR-7-rover-relay-c-dispatch`), landed 2026-09-03. Harvested
from a scratch COPY of the operator's hand-flown `logistics-rover-c` save (flown
2026-09-02, collected into the umbrella `logs/2026-09-03_0026_rover-c/`), finished by
`harness/tools/build_rover_relay_c_recorded.py`, shape pinned in `RECORDED_FIXTURES` and
wired into the suite by `harness/lib/test_build_rover_relay_c_recorded.py`.

**IT IS NAMED FOR THE LANE AND NEVER FOR THE SOURCE SAVE**, the same safety rule both
siblings state: `run.py::stage_fixture` rmtree's the same-named save inside the automation
instance, so a fixture called `logistics-rover-c` would DELETE the operator's hand-played
save the first time any scenario staged it.

The flight: three identical 16-part rovers named A, B and C on the KSC shore, all LANDED on
Kerbin, each with one `probeStackSmall`, two `ConformalStorageUnit` containers of three
slots, and one `dockingPort2`; no grapple. C drove to B, docked at UT 155.82, LOADED +154.4
LiquidFuel (B 200 -> 45.6) and three stored items, undocked at UT 212.54, drove to A, docked
at UT 274.18, UNLOADED 200 LiquidFuel (A 200 -> 400) and four items, undocked at UT 335.32
and drove off. Saved at UT 410.40 from the SPACE CENTER. The three rovers sit **313 m apart
(A-C), 731 m (A-B) and 1041 m (B-C)** - far outside the ~200 m docking range, so the relay is
a genuine drive, and well inside physics range of each other. **MEASURED, and NOT what
the separation predicts**: RVR-7's cycle took `path=unloaded` on every writer, because a
seam `TimeJump` warps with the endpoints PACKED and it is the load state at the DISPATCH
TICK that decides the writer path, not the distance. A player driving the same relay by
hand would see the loaded path.

**WHY IT EXISTS: IT CARRIES TWO PERSISTED `ROUTE_ORIGIN_PROOF` NODES AND BOTH NAME THE
WRONG ORIGIN.** Every other route fixture in the corpus carries ZERO
(`rover-route-recorded` skips on the KSC-site start, `rover-relay-recorded` on the untyped
depot), so these are the only committed bytes on which an analysis can be shown to IGNORE a
bound proof and derive the origin from the pickup window instead. The two lines the
2026-09-02 undock binder wrote, quoted VERBATIM from the source flight's KSP.log (lines
22361 and 25769):

```
RouteOriginProof bound at undock: recording=39ac117a8a8b4d61b1296983e7d538a8
    ut=212.54000000003492 binding=BoundToHalfB recoveredFromStopStamp=0 originHalf=B
    originRoot=3466447829 originName='C' originType=3 originPid=612987736
    guidDecision=Stamped transportRoot=549109006 transportParts=16 pickup=Carried
    pickupValidated=0 pickupDelta=[LiquidFuel=-154.4;inv:-3] startRes=1 undockRes=1
    startInv=3 undockInv=1

RouteOriginProof bound at undock: recording=b9df0ee00fd84831a0d9619b4e34fc97
    ut=335.319999999985 binding=BoundToHalfB recoveredFromStopStamp=0 originHalf=B
    originRoot=701791207 originName='A' originType=3 originPid=4280917262
    guidDecision=Stamped transportRoot=3466447829 transportParts=16 pickup=Carried
    pickupValidated=0 pickupDelta=[LiquidFuel=-200.0;inv:-4] startRes=1 undockRes=1
    startInv=4 undockInv=3
```

Read the two `originName=` values against what actually happened:

- **Hop 1 (dock at B) is the PICKUP** - C took +154.4 LiquidFuel and 3 items out of B, so
  the correct origin is **B**. The binder bound **C**, the TRANSPORT ITSELF, and named B as
  the transport (`transportRoot=549109006` is B's root part). The two halves are exactly
  inverted.
- **Hop 2 (dock at A) is the DELIVERY** - it has no pickup and therefore no origin at all.
  The binder bound **A**, the DESTINATION.

Both say `pickup=Carried pickupValidated=0`: the binder recorded that it never validated
the pickup and simply bound the half it could see at the undock. **DO NOT "REPAIR" THE
PROOFS** - stripping or correcting them turns this fixture into a second, slightly
different copy of `rover-relay-recorded` and retires the only subject the override has. The
builder's `verify_wrong_origin_proofs` reds if either proof ever becomes correct.

Four more facts belong in a human-readable place:

- **THE HOP-1 IDENTITY SWAP, and it is what makes this fixture structurally different
  rather than a re-flight.** When C docked to B, KSP resolved the COMBINED vessel to
  **B's** identity: the dock-member recording `39ac117a` carries B's `persistentId` AND B's
  `recordedVesselGuid`. Three consequences. (a) **Window 0 is INITIATOR-branch** - its
  `transferTargetPid` equals the carrying recording's pid - where BOTH of
  `rover-relay-recorded`'s windows are TARGET-branch; only window 1 is TARGET-branch here,
  so do not carry the sibling's "two target-branch windows" claim across. (b) It is the
  mechanism behind wrong proof 1: `binding=BoundToHalfB` picked C, because half B of that
  seam IS C once the merged vessel took B's name. (c) The relay tree's ROOT `8604fbc7`
  carries no `_vessel.craft`, the same dock-merge-parent shape as the sibling's `31e84302`
  - and **neither operator source carried one, or a `_vessel.craft.txt`, before any harvest
  ran** (checked in both). The sibling passes `CommittedFixtureMirrorTests` only because
  its merged vessel kept C's guid; here the guid correlator cannot see the identical
  situation, so that cell grew a third, dock-merge-parent exemption in the same commit as
  this fixture.
- **THE FLOW DIRECTIONS ARE WHAT THE PROOFS CONTRADICT, and they close in BOTH
  dimensions.** Window 0's transport GAINS (+154.4 LiquidFuel; station, chute and kit each
  +1 by kind) against B losing the same, and window 1's transport LOSES (-200 LiquidFuel;
  -1 / -1 / -2 by kind) against A gaining the same. A window whose transport gains is a
  pickup and its endpoint is the SOURCE; one whose transport loses is a delivery and its
  endpoint is the DESTINATION. That derivation - source B, destination A, ONE route - is
  computed from the bytes by the builder's `verify_flow_directions`, not restated.
- **IT IS STAGED AT START-OF-CYCLE, AND THAT IS A BUILDER EDIT.** As harvested the save
  was written AFTER the relay ran, so the endpoints had already absorbed it: B held
  LiquidFuel 45.6/400 against the window's own 154.4 pickup manifest, and A **400/400 with
  6 of 6 inventory slots occupied**. The source could not cover its pickup
  (`RouteOriginCargoCheck.HasRequired`, eligibility step 6) and nothing fitted at the
  destination (step 8), so every driven cycle BLOCKED and emitted nothing. A
  route REPLAYS a recorded run against the CURRENT live endpoints, so the subject a
  dispatch lane wants is the state at the start of the NEXT cycle - and step 3 of the
  builder produces it WITHOUT inventing a number, by restoring each PHYSICAL endpoint to
  the state ITS OWN WINDOW recorded at ITS dock:

  | vessel | restored from | LiquidFuel | inventory |
  |---|---|---|---|
  | B (pid 90564594) | window 0's `DOCK_ENDPOINT_*` | 200 / 400 | station, chute, kit x2 |
  | A (pid 4280917262) | window 1's `DOCK_ENDPOINT_*` | 200 / 400 | station, chute, kit x2 |
  | C (pid 612987736) | **untouched** | 154.4 / 400 | as the relay left it |

  The `STOREDPART` bytes are **lifted verbatim** out of the window snapshots, inner
  `persistentId` included, and only FLIGHTSTATE is touched - no recording, no window, no
  branch point, no origin proof, since the windows are the repair's own input. C is left
  alone because a dispatch never reads the transport's hold: the pickup writer removes
  from the SOURCE and the delivery writer stores into the DESTINATION.
  **The precedent is `build_rover_route_recorded.py` step 3**, which strips the two
  `STOREDPART` nodes a hand-driven Send Once had already delivered into ITS endpoint -
  same class of edit, same reason, and RVR-2 flight 1 is the flight that was lost to not
  having it.
  **WHERE THE PARTS GO WAS THE HARD HALF.** The window records a `slotIndex` but not which
  of the two containers, and rover A holds a station at slot 1 in BOTH - so a
  slot-index-only rule picks the wrong one. The placement table is derived by inner `PART
  persistentId` on A (the window's three pids appear at container 0 slot 0, container 1
  slot 0 and container 1 slot 1), corroborated by what is left on C and by B's own
  surviving kit. The two stations even differ in size, 165 lines against 166: the
  delivered one went through a live `StoreCargoPartAtSlot` and picked up
  `ModuleGroundExpControl.OnSave`'s `canComm`.
  **What the repair does NOT buy is a second cycle.** After cycle 0 the endpoints are
  spent again exactly as the operator left them, which is why RVR-7 drives ONE send-once
  where RVR-2 drives three - and why it can FORBID both hold tokens.
- **Its `activeVessel` is a BUILDER EDIT.** The source was saved from the SPACE CENTER, so
  KSP left `activeVessel = 0` pointing at `Ast. RQL-681`, a stock asteroid in solar orbit.
  That save BOOTS - `IsLoadedGameFocusable` accepts it - straight into deep space with all
  three rovers unloaded and every live-vessel `Logistics` guard skipping. The builder
  re-points it to index 5, rover `C`, LANDED (type `Probe`, not the sibling's `Rover`). **A
  re-harvest must repeat that re-point**, and the harvest's `--expect-situation ORBITING`
  is armed against the SOURCE for exactly this reason - passing `LANDED` would fail the
  gate on a healthy source. The six asteroids are KEPT verbatim, on the siblings'
  precedent. **NEVER PASS `--force` to the harvest**: the situation gate is the only thing
  between a clobbered source and a silently wrong fixture.

All of the above is asserted by the builder's `--check`, so a re-harvest that lost any of
it reds in `harness/lib` rather than on a flight. The repair's own post-conditions are
re-derived from the windows rather than from constants, and one of them exists because the
first draft got it wrong in a way every count still passed: a lifted `STOREDPART` carries a
nested `PART` whose modules write their own `stagingEnabled` at a deeper indent, a
prefix-only depth test anchored on one of those, and the `inventory` CSV was spliced into
the middle of a stored part. The gate is now structural - the CSV must equal the
slot-ascending part names of the container's own `STOREDPART`s, and be absent entirely when
the container is empty - and it was mutation-tested.

### rover-relay-c-trimmed-only (GAME Mode = SANDBOX, derived from rover-relay-c-recorded)

The host of `RVR-26-rover-relay-c-trimmed-only`: a flight that is refused as a supply route while
one part of it qualifies. **PARTLY EDITED, NOT FLOWN.** It is `rover-relay-c-recorded` with one cargo
window added to the launch recording `8604fbc7`: a dock at UT 140, on the drive from the runway to B,
with no `undockUT`. Fuel gained at a dock whose end was never recorded has no recorded source, so the
whole flight and every part from the launch are refused (`UntrackedCargoGain`), and the part from B to
A (154.4 LiquidFuel and three stored parts) still qualifies. Only `persistent.sfs` differs from the
source: that window, `Title` and `Description`. Built by
`harness/tools/build_rover_relay_c_trimmed_only.py`, drift-gated by
`harness/lib/test_build_rover_relay_c_trimmed_only.py`. Replace it when a flight of this kind has been
flown and recorded.

### rover-relay-c-parts-only (GAME Mode = SANDBOX, derived from rover-relay-c-recorded)

The host of `RVR-33-parts-only-route`: a supply flight whose two stops move stored parts and no
resource. **PARTLY EDITED, NOT FLOWN.** It is `rover-relay-c-recorded` with its two fuel transfers
(154.4 LiquidFuel at B, 200 at A) edited out of the amounts the tree's recordings hold, so each rover
reads 200 of 400 before and after every dock. The stored parts (three taken at B, four units given at
A), the ships in the world and every sidecar are the source's. Only `persistent.sfs` differs: those 15
amounts, `Title` and `Description`. Built by `harness/tools/build_rover_relay_c_parts_only.py`,
drift-gated by `harness/lib/test_build_rover_relay_c_parts_only.py`. Replace it when a drive that moves
only parts has been flown and recorded.

### bdock-origin-redock-recorded (GAME Mode = SANDBOX, flown and recorded)

Recorded by lane `RDK-3-origin-redock-record`. Station A twice in a row (50, then 25 Ore), Station B
(75 delivered). Three docks, three undocks, ten recordings in one committed, unsealed tree; no
route. Harvested with `--keep-parsek`.

### bdock-station-flown-recorded (GAME Mode = SANDBOX, flown and recorded)

Recorded by lane `RDK-4-station-flown-redock-record`. 25 Ore given to Station B, then Station B
itself is flown back onto the tug and 10 Ore go back. Three docks, three undocks, ten recordings in
one committed, unsealed tree; no route. Harvested with `--keep-parsek`.

### station-stay-recorded (GAME Mode = SANDBOX, flown and recorded)

Recorded by lane `STY-0-station-stay-round-trip-record`. 20 Ore out of Station A, 15 to Station B,
9,798.5 s docked there on rails, a one-lap return, the last 5 Ore to Station A. Three docks, three
undocks, ten recordings in one committed, unsealed tree; no route. Harvested with `--keep-parsek`.

### station-trio-recorded (GAME Mode = SANDBOX, flown and recorded)

Recorded by lane `STY-1-three-station-stay-record`. 20 Ore out of Station A, 15 to Station B,
5,877.2 s docked there on rails, a one-lap flight to Station C 8 km behind, the last 5 Ore there.
Three docks, three undocks, ten recordings in one committed, unsealed tree; no route. Harvested with
`--keep-parsek`.

### duna-depot-undocked (GAME Mode = SANDBOX, derived from interbody-route-recorded)

The host of `DSL-1-duna-station-landing-record` and `DSI-1-duna-station-ike-orbit-record`: the ship
`Duna Supply 1`, active, 117 m from `Depot Station Duna I` 233 s after it undocked from it, with its
whole recorded flight (pad, Duna, dock, delivery, undock; 13 recordings, one committed tree) and no
route. It is the owner's save set back to UT 72353500 with the other flights, their vessels and the
later ledger rows taken out; the recording sidecars are the source's bytes and the orbits its conics.
Built by `harness/tools/build_duna_depot_undocked.py`, drift-gated by
`harness/lib/test_duna_depot_undocked.py`.

### kerbin-park-nerv-duna, kerbin-park-nerv-jool (GAME Mode = SANDBOX, derived from jool-park-nerv)

The hosts of `TOF-1-slow-duna-trip-record` and `TOF-2-fast-jool-trip-record`: the nuclear ship of
`jool-park-nerv` alone, on a round level orbit 700 km above Kerbin, 1,800 s before the burn that the
lane's `plannedNodeUt` / `plannedNodeProgradeMps` name. No recording. The orbit and the UT belong to
the node: change one and the ship misses its planet. Built by
`harness/tools/build_kerbin_park_nerv.py` (`LEGS`), drift-gated by
`harness/lib/test_kerbin_park_nerv.py`, which also flies both nodes through a two-body model.

### duna-second-station (GAME Mode = SANDBOX, derived from duna-depot-undocked)

The host of `DSS-1-second-duna-station-dock-record`: `duna-depot-undocked` byte for byte plus one
vessel, `Duna Station II` (a tank with room for 60 LiquidFuel, a Clamp-O-Tron, a probe core), whose
port stands 8 m in front of the ship's free one and closes at 0.15 m/s, so the two dock by themselves
about 53 s after the save's UT 72353500. Built by `harness/tools/build_second_station.py` (a new
target is one row in its `TARGETS`), drift-gated by `harness/lib/test_second_station.py`.

### duna-two-stations-recorded (GAME Mode = SANDBOX, flown and recorded)

Recorded by lane `DSS-1-second-duna-station-dock-record` on `duna-second-station`. One flight from
Kerbin's ground to `Depot Station Duna I` (257.83 LiquidFuel and 315.13 Oxidizer delivered), off it
again, and 284 s later a dock with `Duna Station II`, which takes 60 LiquidFuel. Two docks, two
undocks, 17 recordings in one committed tree, no route. Nobody recorded the ship for 188 s between
the two docks (the source save is that much later than its last recording). Harvested with
`--keep-parsek`.

### duna-station-landing-recorded (GAME Mode = SANDBOX, flown and recorded)

Recorded by lane `DSL-1-duna-station-landing-record` on `duna-depot-undocked`. One flight from Kerbin's
ground to `Depot Station Duna I` (cargo delivered), off it again, one lap round Duna and down to Duna's
ground. One dock, one undock, one landing, 17 recordings in one committed tree, no route; the save also
holds the tree's in-flight copy, and nobody recorded the ship for 188 s after the undock, as in
`duna-station-ike-recorded`. Harvested with `--keep-parsek`.

### duna-station-ike-recorded (GAME Mode = SANDBOX, flown and recorded)

Recorded by lane `DSI-1-duna-station-ike-orbit-record` on `duna-depot-undocked`. One flight from
Kerbin's ground to `Depot Station Duna I` (cargo delivered), off it again, and on to a 46 x 107 km
orbit round Ike. One dock, one undock, 18 recordings in one committed tree, no route; the save also holds
the tree's in-flight copy. Nobody recorded the ship for 188 s after the undock (the source save is
that much later than its last recording). Harvested with `--keep-parsek`.

### minmus-dock-ship-recorded (GAME Mode = SANDBOX, flown and recorded)

Recorded by lane `MDK-0-minmus-docking-ship-record`: B12's flight from the pad into Minmus orbit by the
docking Kerbal X, whose Clamp-O-Tron is free. 12 recordings in one committed tree, one rewind point,
no dock and no route. It is the source of the Minmus depot dock (MDK-1, a station from
`harness/tools/build_second_station.py`). Harvested with `--keep-parsek`.

### ike-first-station (GAME Mode = SANDBOX, derived from duna-station-ike-recorded)

The host of `DSI-2-ike-station-dock-record`: `duna-station-ike-recorded` (the ship that called at the
Duna station and went on to Ike, its tree committed and a copy of it still recording) plus one vessel,
`Ike Station`, built and placed as `duna-second-station`'s is, at UT 72365364.51. This station carries
two MonoPropellant side tanks more, one with room for 20 units, because the ship is a capsule with no
fuel tank left. The ship's RCS switch is off (it was on); nothing else of the source changes. Same
builder, same test.

### ike-station-recorded (GAME Mode = SANDBOX, flown and recorded)

Recorded by lane `DSI-2-ike-station-dock-record` on `ike-first-station`. One flight from Kerbin's ground to
`Depot Station Duna I` (cargo delivered), on to Ike, a dock with `Ike Station` (20 MonoPropellant delivered)
and off it again. Two docks, two undocks, 22 recordings in one committed tree, no route, one rewind point
(the last undock), so a route needs a `SealSlot` first. Nobody recorded the ship for 188 s after the first
undock, as in `duna-station-ike-recorded`. Harvested with `--keep-parsek`.

### minmus-first-station (GAME Mode = SANDBOX, derived from minmus-dock-ship-recorded)

The host of `MDK-1-minmus-station-dock-record`: `minmus-dock-ship-recorded` (the docking Kerbal X that
MDK-0 flew from the pad into a 41 km Minmus orbit, its tree committed and a copy of it still recording)
plus one vessel, `Minmus Station`, built and placed as `duna-second-station`'s is, at UT 279489.17. The
ship's RCS switch is off (it was on); nothing else of the source changes. Same builder, same test.

### minmus-station-recorded (GAME Mode = SANDBOX, flown and recorded)

Recorded by lane `MDK-1-minmus-station-dock-record` on `minmus-first-station`. One flight from Kerbin's
ground to a station round Minmus (60 LiquidFuel delivered) and off it again: one dock, one undock, 16
recordings in one committed tree, no route. The first recorded flight to a station round a tilted moon.
Harvested with `--keep-parsek`.

### duna-slow-trip-recorded (GAME Mode = SANDBOX, flown and recorded)

Recorded by lane `TOF-1-slow-duna-trip-record` on `kerbin-park-nerv-duna`: a nuclear ship leaves an orbit
round Kerbin on a computed burn, goes 1.6 times round the Sun (21 million s) and into orbit round Duna. One
recording in one committed tree; the save also holds the tree's in-flight copy. The first recorded trip of
more than one and a half turns; its loop leaves the whole turn out (LP-15). Harvested with `--keep-parsek`.

### jool-fast-trip-recorded (GAME Mode = SANDBOX, flown and recorded)

Recorded by lane `TOF-2-fast-jool-trip-record` on `kerbin-park-nerv-jool`: a nuclear ship leaves an orbit
round Kerbin on a computed burn, crosses to Jool in 8.8 million s on a path that never comes back to the
Sun, and brakes into a long ellipse. One recording in one committed tree; the save also holds the tree's
in-flight copy. The first recorded open path round the Sun: a loop finds a closed path only for some
launches and jumps on the others. Harvested with `--keep-parsek`.

### sun-orbit-dres-recorded (GAME Mode = SANDBOX, flown and recorded)

Recorded by lane `SUN-1-sun-orbit-dres-record`: a nuclear ship on a round, level orbit round the Sun
(25 million km, between Duna and Dres) waits 6.4 million s there, burns, coasts for 17 million s and
goes into orbit round Dres. 3 recordings in one committed tree; the save also holds the tree's
in-flight copy. The first recorded flight that starts round the Sun, so it has no planet to leave.
Harvested with `--keep-parsek`.

### miner-launch-recorded (GAME Mode = SANDBOX, flown and recorded)

Recorded by lane `MINE-17-launched-miner-mining-start-clamp` on `miner-rover-pad`: V's mining rover starts
as a launch with 40 Ore aboard, mines for half an hour, docks with the Ore depot, hands everything over and
undocks. 4 recordings in one committed tree; the route the lane made is not in it. Harvested with
`--keep-parsek`.

### miner-launch-lost-record (GAME Mode = SANDBOX, derived from miner-launch-recorded)

`miner-launch-recorded` as a build up to 1.0.6 could save it: without the `ROUTE_HARVEST_WINDOWS` node of its
launch recording, so the 3.06 Ore it mined have no record but the drill's own events. Nothing else differs.
Host of `MINE-23-mining-site-start-of-a-lost-mining-record` and of `LostMiningFixtureTests`. Built and
drift-gated by `harness/tools/build_miner_launch_lost_record.py` (`--check`) and
`harness/lib/test_build_miner_launch_lost_record.py`.

### rover-two-flights-unmarked (GAME Mode = SANDBOX, recorded, one line edited)

The host of `FW-44-landed-ship-stands-with-no-mark`: a mining rover recorded on the ground (UT 31.5 to 54.9),
left there, and taken again from the Tracking Station (300.2 to 340.0), with a second rover 120 m north to
look on from. It is `fw43-rewound.sfs` of lane `FW-43-landed-ship-stands-until-its-next-flight` (run
`2026-12-29_0535`) without the line `terminalSpawnSupersededBy` of the first recording. A save of 1.0.4 can
hold two flights like this, with the switch link and no mark. The rewind save is pruned and its name cleared,
as every harvest does. Gated by `harness/lib/test_rover_two_flights_unmarked.py`.

### route-station-big-station (GAME Mode = SANDBOX, derived from bdock-redock-transfer-recorded)

The host of `RDK-10-route-to-a-station-on-a-bigger-station`: the source save byte for byte plus one vessel, `Big Station`
(type Station, 9 t, 2710534000), built and placed as `duna-second-station`'s is. Its port stands 5 m in front of Station B's
free one and closes at 0.15 m/s, so the two dock by themselves about 33 s after the save's UT 3900.37. Both are of type Station
and it is the heavier, so stock keeps its id and Station B (root part flightID 1710013000) is a part of it from then on. Built
by `harness/tools/build_second_station.py`, drift-gated by `harness/lib/test_second_station.py`.

### dkn-dock-rewound (GAME Mode = SANDBOX, recorded, one recording edited)

The host of `WSH-7-station-whose-last-sample-is-newer-than-its-end-orbit`: `dkn-drift-dock-lko` at UT 358.15,
after a rewind to before the tug's launch. `DKN Watcher` in orbit, `DKN Station` held, and two committed trees:
the station's flight (UT 365.8 to 371.97) and the tug's (373.05 to the docking at 401.37, then the joined ship to
417.99). It is `wsh5-rewound.sfs` of lane `WSH-5-station-drawn-until-the-depot-docks` (run `2026-12-30_2325`)
with the station's recording given the two traits of the owner's lab: its stored end orbit is dated one physics tick
(0.02 s) back on the same orbit, so its last sample is newer than that orbit, and the first 0.04 s of its flight are an
orbit segment on that same orbit instead of two samples, as in a flight begun by switching to the ship (`pointCount` and
`precHash` follow; its `.pann` is left out, the game writes it anew). The rewind saves are not in it and their names are cleared, as
every harvest does; so is the log path in `envInfo`. Gated by `harness/lib/test_dkn_dock_rewound.py`.

### depot-route-ground-stop-derived (GAME Mode = SANDBOX, derived from depot-route-recorded)

The host of `LSD-15-route-ground-stop-then-station`: a flight that docks at a depot on the ground and
then flies to an orbiting station. **PARTLY EDITED, NOT FLOWN.** It is `depot-route-recorded` with 300 s
on the pad put before the recorded liftoff (the launch recording `44129e52` starts at 1120.247 instead of
1420.247), 200 s of them docked at a depot beside the pad, where it delivers 100 LiquidFuel. The depot is
the rover `B` of `rover-relay-c-recorded` with its own ids, renamed `Ground Depot` and set 100 m south of
the pad (200 of 400 LiquidFuel). The orbiting `Depot`, full in the source, holds 600 LiquidFuel and 700
Oxidizer so it can take a delivery, and the source's stored route is dropped (the lane creates its own).
The ship and the rover were never one vessel: no dock branch point, no recording of the docked pair, and
the ship lifts off with the delivered fuel still aboard. Only the launch recording's `.prec` and
`.prec.txt`, `persistent.sfs` and `persistent.loadmeta` differ from the source. Built by
`harness/tools/build_depot_route_ground_stop_derived.py`, drift-gated by
`harness/lib/test_build_depot_route_ground_stop_derived.py`; what the mod reads off it is held by
`RouteGroundStopFixtureTests`. Replace it when a flight of this kind has been flown and recorded.

## Re-tier

The rule: re-tier from `pending-fixture` to `daily` is the LAST step of a spec's first
green live run, coupling re-tier with confirm-green per the M-B3 checklist and avoiding
the never-run-daily self-quarantine (todo item 4).

STATUS, corrected 2026-07-28 (this section still read "all seven specs stay
`pending-fixture`", which the status doc had already superseded): the seven L1 specs are
DONE and LIVE-PROVEN, all re-tiered to `daily`, and the `L1-passive-sandbox`
seed-baseline blocker described above is resolved. `docs/dev/autotest-status.md` is the
single status authority - see its "Operator items outstanding" item 1. `career-pad-craft`
is LIVE-PROVEN as of 2026-07-28: its consumer `CL-1-pod-impact` flew green on its
second flight and is re-tiered `nightly`. Flight 1 red and found a real defect in this
fixture - the missing `ParsekScenario` node, edit 3 above.

## duna-direct-landing-recorded (GAME Mode = SANDBOX, 1 VESSEL, 7 recordings in 1 committed tree)

PROVENANCE: `B17L-duna-direct-landing`, run `2026-12-21_2208`, PASS attempt 1 (branch
`claude/b17l-duna-landing-1797864508` head fd9d5bdec0, automation DLL sha256 prefix
b185502860d98d4d), harvested `--keep-parsek --expect-situation LANDED` from the run's own
`_save` snapshot. B17's DD1 probe flies the pad-aligned direct Kerbin -> Duna transfer,
captures into a ~864 km Duna park held 5700 s under physics warp, deorbits, coasts down to
the air on rails (`descentAirRailsFloorMeters = 60000`), and MechJeb lands it on Duna (lat
0.814, lon -127.158, all 14 parts intact); the tree is committed Landed. Tree
`d7c1c2982b1e4b4884034090503b8a87`, cut by split rule v4 into the vessel line `2c56b1bc`
ascent, `492edadb` circularization, `0c836893` orbit (Kerbin orbit, the transfer, the Duna
capture and the whole park, which was recorded as Absolute points because it ran under
physics warp), `3d48ea63` deorbit (two frameless OrbitalCheckpoint sections on a Duna conic,
9166065.9-9169062.2 and 9169064.8-9169311.9, from the rails coast, between short Absolute
spans), `969581eb` reentry and `b0fe960c` surface (Landed), plus `e2dc8fe2` booster debris
(Destroyed). It is the direct-landing subject of W1 step E2 (the later-piece turn: the
deorbit row is the later piece that holds the target conic) and lane V3L2. The tree is
also written a second time as the `isActive = True` in-flight copy (the landed probe kept
recording after the commit). Craft come from the shared library (`../shared-ships.toml`).
It also carries the retained `Parsek/Recordings/_versions` bodies the save names. Payload
pinned in `harness/lib/test_saveparse.py` `RECORDED_FIXTURES`.

## duna-ike-recorded (GAME Mode = SANDBOX, 1 VESSEL, 3 recordings in 1 committed tree)

PROVENANCE: `B36-duna-ike-continuation`, run `2026-12-01_1917`, PASS attempt 1 (main
1dddb9ef2, a build carrying PR #2588, automation DLL sha256 prefix 04711f0d), harvested
`--keep-parsek --expect-situation ORBITING` from the run's own `_save` snapshot. It
replaces the 2026-11-07 harvest, whose root carried COMMITTED-RESTORE-APPENDS-TO-ROOT's
stray Ike tail. The DD1 probe of `duna-direct-recorded` (B17) flew B23's Duna->Ike hop
with no kill pair, so the hop is recorded into B17's committed tree
`ccb5e4afd7974dbe9118090468ac00ae`: one tree that crosses Duna's SOI and then Ike's, the
subject of the lone-moon arrival hold loop lanes V31M / V31T. Recordings: `311d98e3` the
pad head (the load-time split cut the root; its sections are all Kerbin), `0efa81df` the
load-split tail the restore resumed, Kerbin->Duna->Ike in one row (Orbiting Ike), and
`3397c2e5` booster debris (Destroyed). The tree is also written a second time as the
`isActive = True` in-flight copy (the committed-spawned restore resumed it after the
commit). Craft come from the shared library (`../shared-ships.toml`). It also carries the
retained `Parsek/Recordings/_versions` bodies of the tail `0efa81df` (`.prec` and
`_vessel.craft`) that the save names; the harvest keeps exactly the versions the save
names. Payload pinned in `harness/lib/test_saveparse.py` `RECORDED_FIXTURES`.

## eve-gilly-recorded (GAME Mode = SANDBOX, 1 VESSEL, 9 recordings in 1 committed tree)

PROVENANCE: `B37-eve-gilly-continuation`, run `2026-12-01_1923`, PASS attempt 1 (main
1dddb9ef2, a build carrying PR #2588, automation DLL sha256 prefix 04711f0d), harvested
`--keep-parsek --expect-situation ORBITING` from the run's own `_save` snapshot. It
replaces the 2026-11-07 harvest, whose root carried a stray Gilly tail. The crewed
Kerbal X upper stage of `eve-orbit-recorded` (B16) flew B24's Eve->Gilly hop with no
kill pair, so the hop is recorded into B16's committed tree
`16af6b5e546a4bef86fcd8cde1ddc924`: one tree that crosses Eve's SOI and then Gilly's, the
subject of the lone-moon arrival hold loop lanes V32M / V32T. Over `eve-orbit-recorded`'s
eight: `75a6ab25` is now the pad head only and `d10ac112`, the load-split tail the restore
resumed, carries Kerbin->Eve->Gilly in one row (Orbiting Gilly). The tree is also written
a second time as the `isActive = True` in-flight copy. It also carries the retained
`Parsek/Recordings/_versions` bodies of the tail `d10ac112` (`.prec` and `_vessel.craft`)
that the save names; the harvest keeps exactly the versions the save names. Payload
pinned in `harness/lib/test_saveparse.py` `RECORDED_FIXTURES`.

## jool-laythe-recorded (GAME Mode = SANDBOX, 1 VESSEL, 6 recordings in 1 committed tree)

PROVENANCE: `B38-jool-laythe-continuation`, run `2026-12-01_1936`, PASS attempt 1 (main
1dddb9ef2, a build carrying PR #2588, automation DLL sha256 prefix 04711f0d), harvested
`--keep-parsek --expect-situation ORBITING` from the run's own `_save` snapshot. It
replaces the 2026-11-07 harvest, whose root carried a stray Laythe tail. The Duna Rocket
of `jool-orbit-recorded` (B22) flew B25's Jool->Laythe hop with no kill pair, so the hop
is recorded into B22's committed tree `6ec68e87b782476f970a71df8c8b4685`: one tree that
crosses Jool's SOI and then Laythe's, the subject of the lone-moon arrival hold loop lanes
V33M / V33T. Over `jool-orbit-recorded`'s five: `ddcc6d00` is now the pad head only and
`192d9252`, the load-split tail the restore resumed, carries Kerbin->Jool->Laythe in one
row (Orbiting Laythe). The tree is also written a second time as the `isActive = True`
in-flight copy. Craft come from the shared library (`../shared-ships.toml`). It also
carries the retained `Parsek/Recordings/_versions` bodies of the tail `192d9252` (`.prec`
and `_vessel.craft`) that the save names; the harvest keeps exactly the versions the save
names. Payload pinned in `harness/lib/test_saveparse.py` `RECORDED_FIXTURES`.

## minmus-duna-recorded / minmus-kpark-duna-recorded / mun-duna-recorded (GAME Mode = SANDBOX, 1 VESSEL, 1 committed tree each)

PROVENANCE: the three flights that start at a moon and end at another planet (todo
REAIM-MOON-LAUNCH), flown 2026-12-22 on branch `claude/s5-moon-lanes-1797937159` head
d308345606, automation DLL sha256 prefix 7ba650a3de9f4147, each PASS attempt 1 and harvested with the command in B49's header
(`--keep-parsek --expect-situation ORBITING`) from its run's own `_save` snapshot:

| Fixture | Lane and run | Tree | Recordings | Leaves the moon | Leaves Kerbin | At Duna |
| --- | --- | --- | --- | --- | --- | --- |
| `minmus-duna-recorded` | B49, `2026-12-22_1806` | `d06940fe` | `7ae45eb7` | 5,290,911 | 5,556,623 | 11,556,137 |
| `minmus-kpark-duna-recorded` | B49K, `2026-12-22_1828` | `3f264913` | `49f4edd3`, `3d61fdbd` | 5,287,996 | 5,652,514 | 11,671,599 |
| `mun-duna-recorded` | B50, `2026-12-22_1904` | `8ce4f418` | `8b69e557` | 5,298,727 | 5,402,609 | 11,090,517 |

A crewed Kerbal X upper stage, already in orbit of its moon (hosts `minmus-park-kerbalx`,
`mun-park-kerbalx`), falls to a 150 km Kerbin periapsis, burns there for Duna and is captured
into a 300 x 1,500 km Duna orbit. There is no pad and no staging: the recording starts about
2,700 s before the burn out of the moon's orbit. B49 and B50 are one row (moon, Kerbin, Sun,
Duna), the shape the loop planner refuses to aim; B49K brakes into a 150 x 8,000 km Kerbin
orbit for three revolutions, so the split rules cut it at the braking burn (5,472,370.9) and its
second row starts at Kerbin. Every coast is on rails; only the burns and a few seconds around
warp changes are Absolute points. Each save writes its tree a second time as the
`isActive = True` in-flight copy, and carries the `Parsek/Recordings/_versions` files it names.
No `Ships/` folder: nothing launches from these saves. Payload pinned in
`harness/lib/test_saveparse.py` `RECORDED_FIXTURES`.

## minmus-ground-duna-recorded (GAME Mode = SANDBOX, 1 VESSEL, 3 recordings in 1 committed tree)

PROVENANCE: `B49G-minmus-ground-duna-transfer`, run `2026-12-23_0726`, MISSION-OK on attempt 2
(2082 s; attempt 1, `_0712`, tipped over while landing), head 27d2ae2e12, automation DLL sha256
prefix b8f0fc407206081e, harvested `--keep-parsek --expect-situation ORBITING` from attempt 2's own
`_save` snapshot. The Kerbal X upper stage of `minmus-park-kerbalx` lands on Minmus with nothing
recorded, then one flight is recorded from standing there to a Duna orbit (tree
`6a3e28e5dca84a378e7f79ce864be820`): `79330180` on the ground (5,280,003.6 to 5,280,025.8),
`845b89ee` the climb (to 5,280,624.8), `ca5992f5` space (to 11,778,075.3: Minmus exit 5,301,702,
Kerbin exit 5,571,786, Duna entry 11,731,180). It is the only recording that starts on the ground
of Minmus. Its loop (lane V49G) lifts off when the ground and Minmus have turned alike; a window that cannot
turn repeats the last whole revolution flown on rails (4,587.2 s, ending at 5,285,597.2). The save writes its tree a second
time as the `isActive = True` in-flight copy. No `Ships/` folder: nothing launches from it. Payload
pinned in `harness/lib/test_saveparse.py` `RECORDED_FIXTURES`.

## duna-aerocapture-recorded / duna-long-park-landing-recorded (GAME Mode = SANDBOX, 2 VESSELS, 1 committed tree each)

PROVENANCE: `B17A-duna-aerocapture-orbit`, run `2026-12-23_1218` (1317 s), and `B17P-duna-long-park-landing`,
run `2026-12-23_1240` (1170 s), both MISSION-OK on attempt 1, head a30cd268fa, automation DLL sha256 prefix
42b2abb639ee, harvested `--keep-parsek` from each run's own `_save` snapshot (`--expect-situation ORBITING`
and `LANDED`). Both fly B17's DD1 probe from the pad to Duna in one tree with one dropped booster.

- `duna-aerocapture-recorded` (tree `70723b19fd68431cba04d119167988c9`, 5 recordings): the only recording that
  goes through a planet's air and comes back out. Duna entry 9,127,699.5, a burn 25,000 km up, air from
  9,169,427.0 to 9,169,709.3 at 50 km (lowest 20.1 km), a burn at the top of the orbit 9,175,771.7 to 9,175,787.9,
  parked at 99.6 x 1,470.5 km. The commit cut it at the entry to the air: `a307eab9` flies to it, `bcfd8682` holds the
  pass and the orbit. Its loop is lane V3A.
- `duna-long-park-landing-recorded` (tree `5d73809386fa4376b3c9477f721b8279`, 7 recordings): capture burn at 870 km
  9,159,663.2 to 9,159,728.1, 24 whole turns round Duna, deorbit burn 9,519,729.9, down at 9,523,347.9. The only landing
  whose loop cuts its parking orbit at the target. `7aa69f37` flies to the deorbit burn; `74a0cbec`, `8bd85505` and
  `5bb2b984` land. Its loop is lane V3P.

Each save writes its tree a second time as the `isActive = True` in-flight copy. No `Ships/` folder: the shared
library holds the three craft. Payload pinned in `harness/lib/test_saveparse.py` `RECORDED_FIXTURES`.

## eve3-landing-stock / duna3-landing-stock (GAME Mode = SANDBOX, 0 VESSELS, 1 committed tree each)

PROVENANCE: stock copies of the operator's own "Eve 3 - PL" (9 recordings, tree
`2361705ae77d4a9a9bdc45d6578b97b5`) and "Duna 3 - PL" (10 recordings, tree
`3b58b100326e4084bae00c66f682a19e`) landing missions, flown by hand in his modded career,
for the W1 landings plan (step F1). Built by `harness/tools/build_stock_landing_copy.py`
over the `fresh-sandbox` template from the local fixtures `eve3-pl` / `duna3-pl` (staged
read-only with `stage_local_fixture.py --no-quicksaves` from a collected copy of that
save, never from the install). Each holds only `persistent.sfs` (the template plus one
ParsekScenario tree, its MISSION row and folders) and that tree's `Parsek/Recordings`
sidecars with their `.prec.txt` readable mirrors; the template's `persistent.loadmeta` and `AddOns/DistantObject/Settings.cfg`
come along unchanged. The builder dropped the other trees, the ledger, the rewind point and
every non-stock part and vessel module. Two ReStock+ parts were mapped to stock with
`--map-part`: `restock-fuel-tank-0625-3 = miniFuelTank` (a 0.625 m LF/O tank, 16.2 / 19.8
units, to the Oscar-B) and `restock-reactionwheel-radial-1 = sasModule` (a small radial
reaction wheel, 2.5 kN m, to the small inline wheel; stock has no radial one). No crew,
value or string mapping was needed: the crew are template roster kerbals. Rebuild with
`build_stock_landing_copy.py --from <leaf> --mission "<name>" --as <fixture>` with the same
two `--map-part` entries; `--as <fixture> --check` re-verifies a committed copy. Payload
pinned in `harness/lib/test_saveparse.py` `RECORDED_FIXTURES`.

## moho2-landing-stock (GAME Mode = SANDBOX, 0 VESSELS, 1 committed tree)

PROVENANCE: a stock copy of the operator's own "Moho 2 - PL" (12 recordings, tree
`c173a6905c994264a42b29064bc70996`), an uncrewed probe flown by hand in his modded career
that lands DIRECTLY on Moho: it leaves Kerbin orbit, enters Moho's sphere of influence and
touches down about 27 minutes later, with no parking orbit at Moho and no parachutes (it
lands on five Ant engines). Its main line at Moho is the transfer row (`orbit`, ending at
the SOI entry), then `approach`, `space` (a short capture coast with orbit segments),
`approach` (one orbit segment, then the powered descent) and `surface` (Landed). The
transfer stage drops 2.3 s before the SOI entry and stays orbiting the Sun; one more stage
crashes on Moho. It is the direct-landing case for the W1 later-piece turn. Built by
`harness/tools/build_stock_landing_copy.py` over the `fresh-sandbox` template from the
local fixture `c1-moho2` (staged read-only with `stage_local_fixture.py --no-quicksaves`
from the save itself; the builder only reads it), with the same file set and drops as
`eve3-landing-stock`. Four ReStock+ parts were mapped to stock with `--map-part`:
`restock-fuel-tank-0625-5 = miniFuelTank` (a small 0.625 m LF/O tank, 4.05 / 4.95 units,
to the Oscar-B), `restock-reactionwheel-radial-1 = sasModule` (as in the Eve 3 / Duna 3
copies), `restock-reactionwheel-1875-1 = advSasModule` (a 1.875 m inline wheel, 22.5 kN m,
to the Advanced Inline Stabilizer; stock has no 1.875 m wheel) and `restock-antenna-stack-3
= HighGainAntenna` (the stack-mounted Communotron HG-61, a 15 G direct relay-less antenna,
to the HG-55 with the same power). No crew, value or string mapping was needed: the
recording's one free-text token, `spawnSuppressedByRewindReason = same-recording`, is one
of Parsek's own reason codes, which the builder classifies as an enum. Rebuild with
`build_stock_landing_copy.py --from c1-moho2 --mission "Moho 2 - PL" --as
moho2-landing-stock` with the same four `--map-part` entries; `--check` re-verifies it.
Payload pinned in `harness/lib/test_saveparse.py` `RECORDED_FIXTURES`.
