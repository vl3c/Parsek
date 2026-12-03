# Split rule version 4: causal maneuver cuts (design)

Status: design only, nothing built. First draft 2026-12-03; revised the same day after a clean
review (eight blocking problems, section 10) and four owner rulings (1.3). Review before any code.
Build after the 4.8 steps of the Mission Profile, the Recordings table section headers
(design-mission-profile.md 4.9) and the map lines by section (4.10), in that order (owner's go,
decision card of 2026-12-03, S5).
Scope confirmed by the owner on a second card the same evening ("New cuts after the headers"):
new flights only, after the headers; versions 1 to 3 are not edited. The rule this version makes
mechanical, and where versions 1 to 3 still change a committed row, is stated once in
`docs/parsek-flight-recorder-design.md` 14.1 ("What a commit fixes").
Inputs: `docs/dev/design-mission-profile.md` 4.2, 4.8 and 4.9; split rule versions 1 to 3
(`docs/dev/done/plans/optimizer-persistence-split.md` sections 3, 14 and 14.1;
`RecordingOptimizer.cs`, `RecordingOptimizer.SplitRules.cs`, `RecordingOptimizer.BurnCuts.cs`,
`CommittedListOptimizer.cs`); the transfer-cohesion plan
(`docs/dev/done/plans/optimizer-split-transfer-cohesion.md`) and the re-aim finding (todo
REAIM-CLASSIFIER-FRAGILE-TO-MEMBER-SPLITS); a scratch measurement over every committed fixture
(section 2; the probe is not committed).

## 1. Goal, non-goals, rulings, what stays frozen

### 1.1 Goal

A flight committed after version 4 ships gets Recordings table rows that line up with its Mission
Profile sections: every section edge that a cut made at commit time CAN know about gets a row
boundary, so the section headers of 4.9 sit between rows instead of being combined over several
sections. The measure is the one 4.9 conclusion 3 set: the share of phase edges of each kind that
have a cut.

### 1.2 Non-goals

- Re-cutting any existing flight. A recording keeps the rule version it was committed under, and
  versions 1 to 3 keep today's behaviour everywhere, including the places version 4 changes for its
  own rows (1.7).
- Changing the Profile. The Profile reads with hindsight and decides which cuts are edges; version
  4 only supplies candidate cuts. (Section 9 item 4 recommends one Profile change, separately.)
- The section headers in the table (4.9) and the map lines (4.10): built before version 4, for old
  flights too, and they work without it.
- Changing the recorder or a sidecar. The save gains one additive key (section 6).
- Cutting the by-design exceptions 4.9 lists: the pad time (rule 5b), whole sibling and
  interplanetary transfers, anything inside an atmosphere pass.
- EVA kerbals and debris: they keep the rules they have today (EVA version 1, debris the version-2
  environment rules), as under version 3.

### 1.3 Owner rulings this design implements

The governing rule (owner, 2026-12-03 22:11Z, on the card "Let a later flight of the same ship
change its earlier rows?", answer "Never"):

> "after optimizer commits recordings to the timeline, we can extend the chain but not modify;
> recordings are immutable on the timeline after being committed; the optimizer is basically the
> last chance to organize them, after that, we just extend and add links to the chain etc (with the
> exception of the re-fly, thats a separate case in which we replace etc.)"

For version 4 rows this means: the optimizer decides ONCE, in the pass that runs at the commit that
puts the rows on the timeline. After that a version-4 row is never split, merged, folded, trimmed or
re-roled, by a later pass, a cold load or a later flight of the same ship; later flying only appends
new rows and links. Re-Fly is the one exception (5.3). Sections 1.6 and 1.7 are the mechanism.

The rulings of 2026-12-03 (earlier in the day):

- Each Recordings table row stays ONE recording (a chain link, the result of the optimizer and
  finalizer passes).
- "Headers, then new cut rules": the section headers come first, built separately and reading old
  flights too; version 4 then makes NEW flights' rows line up. Versions 1 to 3 are frozen; an old
  flight is never re-cut (ruling Q5).
- The optimizer, the finalizer and the Profile "should all work in harmony".
- Profile section rules (4.8): burns at most 120 s of game time apart are one maneuver; a maneuver
  that leaves an orbit opens the next section at its first burn's start; a maneuver that arrives in
  an orbit closes the section at its last burn's end; a departure in several kicks starts the
  Transfer at the LAST burn; corrections belong to the Transfer; Descents are read back from the
  landing, and a fall that is undone is orbit maneuvering; a braking burn on the way home into an
  orbit that is then kept ends the return leg at that burn.
- 4.9 conclusion 3: rows are cut CAUSALLY, at every maneuver that COULD be a section edge; the
  Profile, reading back from the end, picks which cuts are edges; a row cannot use hindsight,
  because a cut must not move when the flight's future is flown again (4.2). A cut inside a section
  costs nothing (two rows under one header); an edge with no cut is the only miss.

Three rulings from decision cards of 2026-12-03, 22:08 to 22:10Z:

- R-KICKS, a departure done in several kicks: "A row per kick that heads there". Each kick already
  aimed at the target starts a new row; one Transfer header sits above them; rows never change
  after they are cut. Rejected: re-cutting with hindsight once the last kick is known. The design's
  part is that "heads there" is TRUE (the encounter test of 3.1: a kick that only raises the
  apoapsis past a moon's orbit heads nowhere) and that the sibling and interplanetary transfers the
  earlier ruling keeps whole stay whole (3.6). A multi-kick departure toward a sibling stays one
  row: the whole-transfer ruling is the more specific one, and G1 holds every kick whose coast meets
  the sibling (no question). The one shape where the two rulings still meet is an escape whose
  coast heads nowhere yet, aimed by a later burn: 8.1.
- R-NAMES, row names: "Keep the name from the cut". A row burned toward the ground and then undone
  still reads `deorbit`; the section header shows what really happened. A display-only real name
  is possible later work and is never `SegmentRole` (3.8).
- R-LATER, a later flight of the same ship: "Never" changes its earlier rows. Rows from a committed
  flight keep their cuts exactly, nothing added or removed (the governing rule above).

### 1.4 What stays frozen, and why version 4 gets its own helpers

The bodies of the version-1, 2 and 3 rules stay byte for byte: `IsSplittableEnvOrBodyBoundary`,
`IsSplittableBoundaryV2` and the pass map, the burn cut code of `RecordingOptimizer.BurnCuts.cs`
and, by name, the helpers both 4.8.2 and 4.9 list: `IsBurnSection` (BurnCuts.cs:325),
`ExtendBurnRun` (:387), `BurnMergeGapSeconds` (:33), `BurnCorrectionRelSma` (:40),
`FindCoastElements` (:475), `OrbitAlreadyReaches` (:533).

Version 4 calls none of the version-3 helpers and none of the Profile's fact readers, even where
its own copy is equal today:

- The optimization pass runs on every cold load over every committed row of versions 1 to 3. Any
  edit to a helper a version-3 row reads re-cuts that row on the next load, which ruling Q5 forbids.
  A helper version 4 shares is a helper someone will fix for version 4 (B1 to B3 of 4.9 are exactly
  such fixes).
- The Profile's fact readers (`MissionPhaseAnalyzer.Facts.cs`, `.Burns.cs`) are meant to keep
  improving (4.8.1, 4.8.3, the predicted tail). Version 4 owns FROZEN copies of every fact reader
  it uses (3.1, "Orbit facts"), with a fixed tier set; a later reader or tier is version 5. (A
  version-4 row is judged once, so a changed reader would not re-cut it; it would make two flights
  of one build differ from two flights of the next, which is what a rule version exists to name.)
- The equal parts are pinned equal by a test over shared cases instead, so a later divergence is a
  visible, deliberate change (section 7.3).

A source gate pins the frozen bodies, and per-fixture row pins forced to versions 2 and 3 pin their
behaviour (section 7.3, step 1), so "frozen" is checked by a machine and not by review.

### 1.5 The dispatch edits version 4 cannot avoid

Version 4 keeps the version-2 environment and body rules and replaces the version-3 burn cuts. The
version gates are written as "version or later", so a version-4 row would run the version-3 cuts
unless these lines change. Each edit is behaviour-identical for a row stamped 1, 2 or 3 (a row
stamped 4 is today held verbatim by the forward gate, `IsSplitRuleVersionNewerThanBuild`), proven by
the step-1 row pins, and each is listed in section 9:

| Site | Today | Version 4 |
|---|---|---|
| `UsesBurnCutRules`, BurnCuts.cs:138-144 | `SplitRuleVersion >= SplitRuleVersionBurnCuts` | `== SplitRuleVersionBurnCuts` |
| `SplitRuleVersionCurrent`, SplitRules.cs:34 | `= SplitRuleVersionBurnCuts` (3) | new `SplitRuleVersionManeuverCuts = 4`, current = 4 |
| `StampSplitRulesAtCommit`, SplitRules.cs:149 | stamps the current version | also sets `SplitPending` on a version-4 row (1.6) |
| `RunOptimizationPass`, CommittedListOptimizer.cs:50-105 | merge + split rounds, spawn stamps, tail trim | an organized version-4 row (1.6) is skipped by every step; the pending rows get the judgment (3.9) first; `SplitPending` is cleared at the end |
| `FindSplitCandidatesForOptimizer`, RecordingOptimizer.cs:931-1040 | v2 predicate with the v3 burn map | for a pending v4 row: v2 predicate with no burn map; when it returns `NotABoundary` AND the boundary is in the pass's cut set for the row's line, a version-4 cut. Never an OR |
| `IsSplittableEnvOrBodyBoundary`, RecordingOptimizer.cs:500-505 | v2 for v2 and later | unchanged; takes the row and the section index only (no committed list); the version-4 cut-set test sits in the scan |
| `CanAutoMerge`, RecordingOptimizer.cs:26; `SplitRulesKeepApart` / `WouldSplitRulesCutJoin`, SplitRules.cs:108-134, 620-655 | join view re-run of v2/v3 | refuse when either row is an organized v4 row; for two pending v4 rows refuse a join across the pass's cut set, AND keep the v2 join view (no burn map) |
| `AssignSplitRoles` / `ReReadRowRoles`, CommittedListOptimizer.cs:508-517, 530-553 | v3 role resolvers; v2 content re-read | pending v4 rows: the candidate's rule role (3.8); organized v4 rows: never re-read |
| `TrimBoringTailsForOptimization`, CommittedListOptimizer.cs:652 | trims idle tails | organized v4 rows skipped |
| `MoveChainSpawnStampsToTip`, RecordingOptimizer.cs:1208 | moves the spawn stamp to the chain tip, heals old saves | organized v4 rows: only at a chain extension (5.4) |
| `TryUnionFlownAgainCopy` / `SplitPieceFoldRefusal`, TreeCommitService.LiveFlownCopy.cs:221, CommittedListOptimizer.cs:1022 | fold the covered pieces into the live copy, replace the committed copy | organized v4 rows: append, never fold or replace (5.4) |

The version-3 hook inside `IsSplittableBoundaryV2` (SplitRules.cs:428-432) stays as written; it
fires only when the scan attached a burn map, and the scan attaches one only for
`UsesBurnCutRules` rows. The "AND" matters: a version-4 cut never overrides a version-2 refusal (Q9,
inside a pass, a graze, the pad). The judgment keeps no candidate where the version-2 line view
refuses (3.6), and a candidate the scan still finds refused is dropped and logged.

### 1.6 The mechanism: a version-4 row is organized once

Adopted from the review's principle "a version-4 boundary is a stored fact, not something
recomputed", in the simplest form the governing rule allows: the stored fact is the row itself,
plus one per-row state.

- `SplitPending` (in memory a bool; on disk the key `splitPending = True`, written only while
  true). `StampSplitRulesAtCommit` sets it when it stamps a row version 4 at the commit append, the
  Re-Fly provisional and the direct commit (RecordingStore.cs:580, :658, TreeCommitService.cs:43).
  The commit's optimization pass organizes every pending row (3.9) and clears the flag at its end.
  A committed version-4 row WITHOUT the flag is ORGANIZED.
- An organized row is skipped by everything the pass does: merge, split, role re-read, tail trim
  (1.7). `CanAutoMerge` refuses any join that involves one, reading the two rows alone.
- The pass only ADDS boundaries, inside pending rows, deciding from the row's line up to the
  nearest fence (3.2); the past it reads includes organized rows, read-only.
- Nothing removes or moves an organized boundary. The cut set is computed once per line per pass
  and kept in memory for that pass only; no per-boundary key is stored, because nothing after the
  pass can touch the rows.
- A row stays pending only when the commit's pass skipped it: its tree is held by a live copy
  (`HoldLiveCopiesForOptimizer`, TreeCommitService.LiveFlownCopy.cs:93), or it is a route source.
  The next pass that reaches it organizes it, whatever triggered that pass (a cold load included).
- The flag is inverted (pending, not organized) for the downgrade: an older build drops unknown keys
  on save (6.3), so a dropped flag reads as organized, and a row that was pending simply keeps its
  uncut rows. Nothing is ever re-cut by losing the key.

What this does to each step of today's pass for version-4 rows:

- `RunMergeSplitToFixedPoint` (CommittedListOptimizer.cs:117): pending rows only. The fixed point is
  reached inside the commit's pass (round 1 makes every cut of the cut set, merges refuse joins
  across it, round 2 changes nothing for the version-4 part; the version-2 part stays bounded by the
  16 rounds). Later passes find no pending row and do nothing.
- `ReReadRowRoles` (:530): pending rows get their role in the pass (3.8); organized rows are never
  re-read (R-NAMES).
- The tail trim: pending rows are trimmed in the commit's pass as today; organized rows never.
- The cold-load pass: nothing to do on organized rows; it organizes a row left pending.

### 1.7 Every place today's code modifies a committed row, and what version 4 rows do there

Versions 1 to 3 keep today's behaviour at every site below.

| Site | What it changes today | Version-4 row |
|---|---|---|
| The optimization pass on a cold load, after every tree commit, after a Re-Fly merge (`RunOptimizationPass`, CommittedListOptimizer.cs:50) | merges and splits chain pieces (new ids), re-reads roles, moves spawn stamps, trims idle tails | organized: skipped entirely; pending: organized once (1.6) |
| The flown-again union (`TreeCommitService.TryUnionFlownAgainCopy`, TreeCommitService.LiveFlownCopy.cs:221; `FindCoveredCommittedOnlySplitPieces` :384; `SplitPieceFoldRefusal`, CommittedListOptimizer.cs:1022; `ReabsorbSplitPieceIntoLiveCopy` :949; `ReindexChain`) and the commit's same-id replace-in-place it leads to (`ReplaceCommittedAt`) | folds committed-only split pieces back into the live recording, replaces the committed copy with the live one | never folds or replaces an organized row; the later flight is appended as new rows (5.4) |
| Re-Fly: `RecordingTreeSplitter.SplitOriginAtRewindUT` (Rewind/RecordingTreeSplitter.cs:428), `SupersedeCommit`, the Re-Fly union (`UnionActiveReFlyTreeIntoCommittedForMerge`), `MergeJournalOrchestrator`, `LoadTimeSweep` (stray `SupersedeTargetId`) | cuts the origin into HEAD and TIP, supersedes TIP, flips merge states | the exception: 5.3 says exactly what may change |
| Load normalization: `EnsureCheckpointSectionsForTopLevelOrbitSegments` (RecordingSidecarStore.cs:2107 at load; RecordingOptimizer.cs:968 in the scan, :1654 and :2327 in the splits) | adds checkpoint sections for top-level orbit segments | runs at the commit's pass before the judgment (3.9); on an organized row a later run must find nothing to add (it is idempotent); the byte-equality cell of 7.3 step 4 pins that |
| The in-flight tree save (`StampSplitRulesForSave`, ParsekScenario.Save.cs:472 and :873) | stamps an unset rule version on the pending and active trees | not a committed row; unchanged |
| The quickload resume trim (`ParsekScenario.TrimForQuickloadResume`) | trims the restored active tree at the resume UT | not a committed row; unchanged |
| The spawn stamp move (`MoveChainSpawnStampsToTip`, RecordingOptimizer.cs:1208) | moves the stamp to the chain tip after a split, heals older saves | organized rows: only when a later flight extends the chain (5.4), as part of the link |
| Vessel names (`VesselNameStore.ApplyAll`, called by the pass) | rewrites `VesselName`, a derived display copy, from the player's name decisions | unchanged: a player decision about the vessel, not the optimizer organizing rows |
| The loop sync index (`PopulateLoopSyncParentIndices`, CommittedListOptimizer.cs:1104) | a runtime index on debris rows (not saved) | unchanged; debris are not version 4 |
| Ledger retags, route-source holds, player settings (loop, group, hide), the background map | ledger rows and runtime or player state, not the row's trajectory or boundaries | unchanged |

The list comes from reading `RunOptimizationPass`, the commit service and the Re-Fly path. Any other
writer is caught by the cell of 7.3 step 4: every organized version-4 row serialized before and
after a cold load, a later commit of another tree, and a later flight of the same ship, byte-equal
apart from the named link fields of 5.4.

A consequence, stated plainly: evidence that arrives only after the commit (a later on-rails
checkpoint, a later SOI change, a terminal orbit written by a later finalization) is never used
for the committed rows. A burn whose kind the commit could not tell keeps its row uncut forever,
even when the next flight of the ship would settle it. Measured in section 2.2.

## 2. The gap today, by kind of edge (measured 2026-12-03)

A scratch probe (in the worktree's test project for the run only, deleted before the commit)
loaded each of the 79 committed fixture saves with trees, built the Profile the way the window
does, and joined every phase edge with the row boundaries of its line at a 2 s tolerance: the
committed rows, every row forced to version 2, every row forced to version 3 (each then run
through `RunOptimizationPass`), and a model of version 4 that implements section 3 as written: the
maneuvers of 3.1 (120 s grouping, broken by fences), the orbit facts with the tiers of 3.1 and the
terminal-orbit checks of 5.1, REACHES as the encounter test of 3.1 over a stock ephemeris table,
the candidate table of 3.4, the guards G1 to G3 of 3.6 run as written, 45 s spacing against the
line-level version-2 view, and the 5 s halves. It judges each whole fixture line at once (2.2 says
what that means for flights committed in several parts). It has no measured tier (4.8.1 is not
merged) and found no A6 candidate (no fixture brakes into a kept orbit on the way home). The Profile
build has the maneuvers of 4.8.2 but not yet the 4.8.3 rules or the measured tier, so the Profile
edges will move again and Phase 0 repeats the count (7.2). 4.9 counted 80 fixtures plus the owner's
operator-local Minmus III flight, which this machine does not have; the totals differ by that.

Two guard variants were measured, because the review's sibling shapes split on them (3.6, 8.1):

- variant A, the design default: G1 also keeps whole a departure whose coast leaves onto a clear
  path around the parent that meets nothing yet (G1a), and G2 keeps whole every maneuver around the
  parent after arriving from a child unless its coast after falls (G2a);
- variant W: G1 to G3 exactly as first written, with G2 testing the coast before AND after M.

Totals: 146 drawn non-EVA lines, 394 phase edges, 355 maneuvers (30 with a side still unknown; 2
groups broken by a fence that the 120 s rule alone would have joined).

The encounter test (3.1) predicts 66 of 66 actual SOI entries into a child body in the fixtures
from the last stored conic before them. The terminal orbit decided 26 candidates; none fails the
checks of 5.1 (same body as the last flown sample, epoch at or after the last burn and at or
before the last flown sample).

| | edges on a row boundary |
|---|---|
| committed rows | 97 of 394 (25 %) |
| every row under version 2 | 119 (30 %) |
| every row under version 3 | 210 (53 %) |
| version 4, variant W, without the snapshot tier | 233 (59 %) |
| version 4, variant A (default), without the snapshot tier | 214 (54 %) |
| version 4, variant A, with the snapshot tier (2.1) | 220 (56 %) |
| version 4, variant W, with the snapshot tier | 239 (61 %) |

The sibling-transfer tag (the Profile's hindsight reading: a transfer that leaves one child of a
body for another child of the same body, or one planet for another) marks 72 candidates. Variant A
keeps all 72 whole and also keeps 2 non-sibling candidates whole (below). Variant W keeps 55 whole
and cuts 17; all 17 are departures that escape onto a clear path around the parent and are aimed
at the target by a later burn there (the "escape, then aim" shape of 3.6): Kerbin 7 (duna-direct,
duna-ike, duna-ike-career, dres, eeloo, moho, and the duna-park injection), Laythe 4, Vall 2, Jool
1, Minmus 1, Mun 1, Tylo 1. Each of those cuts is a re-aim loss of the kind version 3's Phase 0
measured (5.6).

By kind of edge (v4 columns without the snapshot tier; the last column with it):

| Edge (from > to) | edges | committed | v2 | v3 | v4 W | v4 A | v4 A + snapshot | v4 A misses (with the snapshot) |
|---|---|---|---|---|---|---|---|---|
| Orbit > Transfer | 68 | 1 | 1 | 36 | 52 | 35 | 35 | sibling 26 (ruling), staging inside the burn 2, encounter correction 4, G1a 1 |
| Transfer > Orbit | 53 | 1 | 1 | 17 | 26 | 25 | 25 | sibling 27 (ruling), G2a 1 |
| Prelaunch > Ascent | 47 | 0 | 0 | 0 | 0 | 0 | 0 | 47 pad time (rule 5b) |
| Ascent > Circularization | 44 | 29 | 44 | 44 | 44 | 44 | 44 | |
| Circularization > Orbit | 44 | 1 | 1 | 39 | 35 | 35 | 41 | 2 no candidate, 1 spacing |
| Prelaunch > Flight | 20 | 0 | 0 | 0 | 0 | 0 | 0 | 20 pad time |
| Prelaunch > SuborbitalHop | 19 | 0 | 0 | 0 | 0 | 0 | 0 | 19 pad time |
| Flight > SurfaceStay | 15 | 11 | 11 | 11 | 11 | 11 | 11 | 4 v2 surface rules (rover fixtures) |
| SuborbitalHop > Reentry | 13 | 7 | 13 | 13 | 13 | 13 | 13 | |
| Transfer > Reentry | 11 | 11 | 11 | 11 | 11 | 11 | 11 | |
| Orbit > Rendezvous | 8 | 0 | 0 | 0 | 0 | 0 | 0 | 8 no causal rule (3.5) |
| Rendezvous > Docked | 8 | 8 | 8 | 8 | 8 | 8 | 8 | |
| Docked > Flight / Orbit | 15 | 15 | 15 | 15 | 15 | 15 | 15 | |
| Transfer > Transfer | 7 | 0 | 0 | 0 | 0 | 0 | 0 | 7 moon-to-moon via the planet (ruling) |
| Prelaunch > Docked, SurfaceStay > Docked | 8 | 8 | 8 | 8 | 8 | 8 | 8 | |
| Ascent > Orbit | 4 | 0 | 0 | 0 | 0 | 0 | 0 | 3 a child line whose edge is 1.3 s after its start; 1 SOI change (Q9) |
| Orbit > Deorbit, Orbit > Descent | 3 | 0 | 0 | 2 | 3 | 3 | 3 | |
| Deorbit / Reentry / Descent > next | 5 | 4 | 5 | 5 | 5 | 5 | 5 | |
| Ascent > Injection | 1 | 1 | 1 | 1 | 1 | 1 | 1 | |
| Injection > Transfer | 1 | 0 | 0 | 0 | 1 | 0 | 0 | 1 sibling (duna-park, G1a) |

Version 4 A with the snapshot tier against version 3: 15 edges gained (Transfer > Orbit 8, Orbit >
Transfer 4, Circularization > Orbit 2, Orbit > Descent 1), 5 lost. The losses, each named (the
Phase 0 threshold of 7.2 asks for exactly this):

- Orbit > Transfer, 2: the Mun shuttle of interbody-route (6655237, 6625989). A stage separates 6 to
  8 s after the departure burn STARTS, so the fence splits the burn: the part before it is judged
  O -> O (the snapshot at the separation shows the parking orbit, apoapsis 546 and 358 km), and the
  part after it is an L1 cut 6 to 8 s after the Profile's edge, beyond the 2 s join. A row boundary
  next to the edge in practice; a miss by the measure.
- Orbit > Transfer, 2: jool-laythe and jool-tour at 28811540. With the encounter test the Jool
  capture ellipse after the earlier kick at 27815115 already meets Laythe, so the burn at 28811540
  is a correction of that leg (R -> R, small, did not go around) and the cut sits at 27815115,
  inside the Profile's `Jool orbit`. The Profile's band test calls the kick's coast "reaching" by a
  different measure; section 4.4 and section 9 item 4.
- Orbit > Transfer, 1: jool-return's Laythe departure at 28818168: the coast leaves Laythe onto a
  clear Jool orbit and the line ends on the way, so G1a keeps it whole. The Profile reads it as a
  departure to Kerbin. The cost of variant A (8.1).

Misses of variant A with the snapshot tier, summed (174 = 394 - 220): pad time 86 (by ruling),
sibling guards 61 (by ruling, 3.6; the two non-sibling ones above included), rendezvous 8 (no causal
rule, 3.5), staging inside a burn 4 (the two above and two at 63828953 and 63966876, which version 3
missed too), encounter correction 4 (two of them were not v3 cuts either), the child line's 1.3 s
edge 3 and Q9 1 (no maneuver), rover surface rules 4, no candidate 2 (depot-route: an unknown side),
spacing 1.

Candidates of variant A by rule, without the snapshot tier (total; lost to a fence; dropped by
spacing; held by a guard; kept; tagged sibling by hindsight):

| Rule | total | fence | spacing | guard | kept | hindsight sibling |
|---|---|---|---|---|---|---|
| A1 insertion / raise | 55 | 6 | 4 | 1 | 44 | 1 |
| A2 capture | 51 | 0 | 0 | 27 | 24 | 26 |
| A4 injection | 1 | 0 | 0 | 1 | 0 | 1 |
| L1 departure | 90 | 4 | 0 | 47 | 41 | 46 |
| L2 deorbit / periapsis lowering | 11 | 0 | 0 | 0 | 11 | 0 |

The snapshot tier turns the 6 fence-lost A1 into kept cuts (2.1). Halves refused 0. Guard reasons,
variant A: G1a 19, G2a 21, G3 27, G1 9 (a sibling met by the encounter test). Variant W: G2 20, G3
27, G1 9. The time from a cut to the evidence that decided it: median 64 s, 90th percentile 30,680
s, 56 over an hour (departures decided at the coast's own SOI change).

### 2.1 Snapshot reading at a fence

Ten candidates were lost to a fence without tier 5. Their fences were re-read from the ghost
snapshot sidecars (`<id>_ghost.craft`, PSN0: a 25-byte header, then raw deflate) of the vessels that
start at the separation, decoded from the fixture files directly (the test load path leaves
`GhostVisualSnapshot` unset, so the probe's own reading found no snapshot; the in-game judgment
reads the loaded snapshot). Each ORBIT node's epoch lies within 1.4 s of the separation and its
`sit` is ORBITING:

| Fixture, cut | Separation | Snapshot (recording) | Reading | Result |
|---|---|---|---|---|
| bdock-recorded and -career, A1 at 381 | 382.25 | b07cfd6c, periapsis 102 km, apoapsis 117 km | O | A1 kept (2 edges v3 missed) |
| bdock-recorded, -career, -second-dock, A1 at 692 | 692.81 | 500c0ba9, periapsis 84 km, apoapsis 95 km | O | A1 kept (3 v3 edges back) |
| bdock-second-dock, A1 at 9256 | 9257.36 | 138f33c0, periapsis 84 km, apoapsis 95 km | O | A1 kept (1 v3 edge back) |
| interbody-route, L1 at 6655237 | 6655243 | 2b28d602, periapsis 153 km, apoapsis 547 km | O (mid-burn) | the burn is split by the fence; 2.0 |
| interbody-route, L1 at 6625989 | 6625997 | fdb510bf, periapsis 156 km, apoapsis 358 km | O (mid-burn) | same |
| interbody-route, L1 at 63828953 | 63828958 | 5ca48c99, periapsis 151 km, apoapsis 252 km | O (mid-burn) | same |
| interbody-route, L1 at 63966876 | | none within 20 s | | no cut |

In the bdock cases the separation is under 1.4 s after the insertion burn's end, and the line's own
recording continues through it (the released vessel is the new recording), so the separation is no
row boundary of the line and the A1 cut 1 s before it passes the 5 s halves and the 45 s spacing
(3.6). The stored source exists for every bdock fence, so tier 5 is in (8.0 row 6).

### 2.2 Evidence after the commit

The governing rule (1.3) means a version-4 cut is decided once, at the commit that adds its row,
from what that commit holds. The probe counts how many modelled cuts would need evidence that
arrives after the row's own commit.

Method. The fixtures carry no commit times, so the probe uses the only later-session marker a
stored tree has: a line piece whose parent branch point is `VesselSwitchContinuation`
(`Core/BranchPoint.cs:27`), the shape a later Fly / Switch-To session appends to a committed
line. A kept candidate counts as after-commit when its deciding evidence (the decision UT in 3.2)
lies at or after such a piece's start, while its edge lies before it.

Result: 0 of 120 kept variant-A candidates, and that 0 says little, because no line in the
fixture set has a switch continuation start (0 lines). Every fixture tree was flown in one session
and committed once, so all its evidence was in the one commit by construction. The probe cannot
measure the case that matters: a ship flown again in a later session, whose new flight could
explain an old coast. The design closes that case by rule, not by measurement:

- the commit's pass reads only the recordings that commit holds (3.9). A later commit's evidence
  is never read for an earlier row (R-LATER, 1.3), and an organized row is never judged again
  (1.6);
- a candidate whose deciding evidence the commit does not hold has no cut. The terminal orbit
  stands in only when 5.1's checks pass, and those checks read the committing recording's own
  data;
- Phase 0 (7.2 item 6) adds a fixture with a switch continuation (one flight, a Switch-To away,
  a later Fly back that burns). It is cut once at the first commit and again with both commits
  together, and the first commit's rows must be byte-equal in both runs.

## 3. The rule set

### 3.1 Terms

- LINE: one vessel's history in its tree, in time order, as the effective walk reads it
  (`EffectiveState.EffectiveTipRecordingId`: HEAD -> chain -> TIP -> supersede -> fork): its
  optimizer chain pieces (`ChainId`, `ChainIndex`), the same vessel across a branch point that
  leaves the line open (`RecordingTree.IsVesselLineEnd` false: the same-pid child, a
  `ParentContinues` breakup), and a switch continuation. A dock ends the line's forward walk (the
  merged leg is another vessel). A piece named as `OldRecordingId` by any supersede row is NOT on
  the line (the TIP of a Re-Fly and everything else on the Old side): the walk passes over it to
  the row's New side. So after a Re-Fly the line is HEAD, then the fork and what follows the fork.
  The pieces are read from the committed list the optimizer is handed plus the supersede rows,
  never from the ERS caches. 5.3 has the real HEAD shape.
- FENCE: an instant on the line after which the future may not be read by a decision before it.
  Four kinds:
  - a structural split at which a rewind point can be authored: a split of a type other than EVA
    with at least two non-debris vessels after it (the line's own continuation counts). These are
    the splits `ParsekFlightSplitBrancher` and `BackgroundRecorder` hand to `RewindPointAuthor`
    (ParsekFlightSplitBrancher.cs:838 and :931 through `SegmentBoundaryLogic.IdentifyControllableChildren`;
    BackgroundRecorder.SplitDetection.cs:557). The test is structural because
    `BranchPoint.RewindPointId` is cleared by the reaper (`RewindPointReaper.cs:358,377`) and the
    discard purge, and a cut must not move when that happens. A stage separation that drops only
    debris is not a fence. A cell pins that the fence set covers every split that gets a rewind
    point (7.3 step 3).
  - every undock;
  - the start of a fork (the New side of a supersede row on this line);
  - a COMMITTED END: where the organized rows of the line end and its pending rows begin (the end of
    an earlier commit that a later flight of the ship extends). Before it the rows are organized and
    read-only; after it the maneuvers are new.
  A fence is a decision boundary, not a row boundary: the line's recording may continue through it.
- BURN: a run of physics-frame `ExoPropulsive` sections on one body, engine-off gaps up to 10 s
  merged, firings under 0.5 s dropped as taps (version 4's own copies of the run builder and the
  analyzer's tap filter). Predicted sections (`TrackSectionSource.Predicted`) and predicted orbit
  segments are never read as burns or coasts; the one predicted datum version 4 may read is the
  terminal orbit, under the checks of 5.1.
- MANEUVER: burns of one line on one body at most 120 s apart (4.8.2, own constant pinned equal to
  `MissionPhaseAnalyzer.ManeuverGapSeconds`, MissionPhaseAnalyzer.Burns.cs:21), transitive; an SOI
  change, a floor span (atmosphere, approach band, surface), a dock and ANY FENCE between two burns
  breaks it, and a fence inside one burn splits that burn. A maneuver never spans a fence.
- COAST: the stretch between two maneuvers (or a maneuver and the line's start or end, or a fence).
  The coast AFTER maneuver M runs from M's last burn end to the first of: the next maneuver's first
  burn start, a fence, a dock, the line's end. A coast never spans a fence.
- ORBIT FACTS of a coast, on the two axes of 4.3: energy (bound / escaping) and periapsis (clear /
  in the air / under the surface). The tier set is FIXED for version 4, in this order:
  1. stored: a non-predicted on-rails checkpoint's elements in the coast (version 4's own copy of
     the coast element finder);
  2. terminal: the recording's terminal orbit, only at the line's end (not a branch point, not a
     fence), under the checks of 5.1;
  3. held altitude: a physics coast whose altitude holds (version 4's own copy of the Profile's
     Inferred tier, MissionPhaseAnalyzer.Facts.cs:511-535 at the time of the copy);
  4. structural: a floor exit at the coast's start reads falling; a floor entry at its end reads
     falling; a coast that did not go around and ends on the ground with no exit back to space
     reads falling, whatever its elements say ((iv) of 4.8.3); a maneuver whose previous item is a
     floor span with no coast between (a burn that starts while leaving the atmosphere) reads
     Before = falling, as version 3 does (BurnCuts.cs:651-660);
  5. snapshot at a fence: when the coast is cut short by a fence of the split kind, the ORBIT node
     of the ghost snapshot taken at the split, of the line's own continuation when the line changes
     recording there, else of the other non-debris vessel that starts there (the vessel the line
     released, whose state at the separation is the line's own), when its epoch lies within 2 s of
     the split and its `sit` is ORBITING, SUB_ORBITAL or ESCAPING (2.1).
  The measured tier of 4.8.1 joins this set only if it is merged before build step 4 (7.3);
  otherwise it is version 5. Recorded point velocities are never read.
- REACHES, the encounter test (replaces the band test of the first draft): the coast's conic, from
  the tier that decided its kind, is propagated over one period (bound; 50 days for an escape, 30
  times that around the Sun) in fixed steps, stopping at the SOI edge, against the conics of the
  other children of the coast's body from a frozen stock ephemeris table (each body's parent, semi-
  major axis, eccentricity, inclination, LAN, argument of periapsis, mean anomaly at epoch 0, SOI
  radius); the coast reaches child K when its distance to K falls under K's SOI radius. For the
  parent, the coast reaches it when it is escaping or its apoapsis radius is at least 0.9 of the
  SOI radius. The coast's own SOI change into a body is the strongest form and needs no table. The
  table is version 4's own constant; a body whose name, radius or SOI radius does not match it
  (a modded system) is reached only by an actual SOI change. Measured 66 of 66 (section 2).
- WENT AROUND: the coast alone counts 0.75 revolutions or more (4.8.3).
- KIND of a coast, five values: F falling (bound, periapsis in the air or under the surface); O in
  orbit (bound, clear, reaches nothing); R reaching (bound, clear, reaches a child or the parent);
  E escaping (periapsis clear); EF escaping aimed at the ground (periapsis in the air or under the
  surface). Unknown when no evidence decides.

### 3.2 Causality: what a decision may read

Every candidate cut c sits on a maneuver M. Its CUT INSTANT t(c) is M's first burn start (a leaving
cut) or M's last burn end (an arriving cut), always on a section boundary (`SplitAtSection`).

The decision about c may read:

- everything on the line BEFORE M (the past is fixed; crossing a fence backwards is allowed, since a
  re-flight from that fence supersedes every piece after it, c's own piece included);
- M itself;
- the coast after M, as defined in 3.1: up to the next maneuver, the next fence, a dock or the line's
  end, whichever is first. Its own end event counts (the SOI change it ends in, the floor entry, the
  touchdown) when it lies before the fence.

It may never read beyond that: no later maneuver, no later coast, no dock that ends a later coast,
no landing after a later burn, no arrival after an SOI change into a body that is then left, no
other line (the released vessel's snapshot of tier 5 is the state at the split, which every future
of the line shares). This is the formal form of "no hindsight": a later choice of the player (the
next burn) never decides an earlier cut. The decision is made once, at the commit (1.3); a fact
that arrives later is never read for it (1.7).

THE FENCE RULE: a fence breaks every maneuver and every coast (3.1). When the evidence before the
fence (tiers 1 to 5) does not decide the kind, there is no cut, even when the evidence after it
would.

TRUNCATION PROPERTY, pinned as a test (7.3 step 3): for every fence f on a line, the judgment of
the maneuvers before f on the whole line equals the judgment on the line in the shape a Re-Fly from
f leaves it (5.3: HEAD built by `RecordingTreeSplitter.SplitOriginAtRewindUT` on that fixture, not a
hand truncation), including the synthetic shape of a maneuver that spans f (a burn ending 30 s
before a staging and one starting 40 s after it: two maneuvers on the whole line, the first one
alone on the truncated line, same verdict) and of a burn that f splits. Organized rows are never
judged again, so this property is not what keeps HEAD's rows still (immutability does); it is what
makes HEAD's rows the rows the line would have had if the flight had ended at f, so the fork's
rows join them the way a first flight's rows would.

A line that a later flight of the same ship continues (a flight appended to a committed tree, a
switch continuation) never changes any row before its committed end: those rows are organized, the
end is a fence, and only the new span is judged (R-LATER).

Shapes, and what decides each:

| Shape | Decided by |
|---|---|
| Departure in several kicks, one per revolution, the last meets the Mun | each kick whose own coast meets the target (encounter test) is an L1 candidate, unless it is a correction (3.4); a kick whose coast only crosses the target's band and meets nothing is O -> O, no cut. The Profile's "Transfer starts at the last burn" needs the next kick, which v4 may not read; a kick that already meets the target and is followed by another kick gives a row inside the orbit section, accepted by ruling R-KICKS |
| Transfer burn, trim 5 min later | the trim's coast before already meets the target, did not go around, and the trim is small: a correction, no cut |
| Deorbit, then a burn back to a clear orbit (an undone fall) | the deorbit is an L2 candidate by its own coast (falling); the raise is an A1 candidate. Two cuts inside the orbit section; the Profile reads two `Orbit change`s; the rows keep `deorbit` (R-NAMES) |
| Escape burn, then a burn back to a clear orbit before the SOI exit | the escape is an L1 candidate (E); the burn back is an A2 candidate. Two cuts inside the orbit section |
| Escape from a moon onto a clear path around the planet, then an aim burn at another moon | G1a keeps the escape whole; G2 keeps the aim burn whole; G3 keeps the arrival whole: one row, as version 3. The owner question of 8.1 |
| Mun to Minmus with a direct departure that already meets Minmus | G1 (the coast's first evidence in Kerbin's SOI meets Minmus) |
| Kerbin to Duna | G1 or G1a at the departure, G2 for burns around the Sun, G3 at Duna: one row, as version 3 |
| Return from the Mun, braking burn, then the orbit is kept | A6 (3.4): the past says the line arrived by SOI change; the burn's own coast says bound and clear and the burn is large |
| Rendezvous approach (phasing, approach burns, dock) | same-kind maneuvers: no cut. Knowing that a dock follows is hindsight (3.5) |
| Insertion burn, then a payload released 1 s later (a fence), no stored orbit before it | the snapshot at the separation (tier 5) decides; with no usable snapshot, no cut |
| A stage separates in the middle of the departure burn | the fence splits the burn into two maneuvers; the part before is judged with the snapshot (often O -> O), the part after gets the L1 cut at its start |
| Circularize, commit while still in physics, fly the vessel again, burn within minutes | at the commit the terminal orbit decides the insertion (A1, cut); the rows are organized. The later flight is appended (5.4); its burn is a new maneuver after the committed end |

### 3.3 Not candidates

- A maneuver whose Before or After kind is unknown.
- A maneuver that keeps the kind: plane change, phasing, a kick that reaches nothing, a correction
  on a falling or escaping path, approach and landing burns, a powered flyby.
- An SOI change (ruling Q9, kept: the version-2 rule SplitRules.cs:436-440 runs unchanged).
- Anything inside an atmosphere pass (version 2, unchanged).
- The launch: the pad time stays with the ascent (rule 5b, `IsLaunchSiteDepartureBoundary`,
  RecordingOptimizer.cs:564, unchanged).
- A rendezvous (3.5).
- A maneuver inside an organized row (it was judged at its commit).

### 3.4 Candidates

Before -> After is the kind of the coast before M and of the coast after M (3.1).

| Id | Before -> After | Player term | Cut at | Tail role |
|---|---|---|---|---|
| L1 | O -> R or E; R -> R or E when not a correction | departure | first burn start | transfer |
| L2 | O or R -> F | deorbit, periapsis lowering | first burn start | deorbit (atmosphere body) or descent (airless) |
| L4 | E or EF -> F, airless body | direct descent | first burn start | descent |
| A1 | F -> O or R | insertion, raise out of aerobraking | last burn end | orbit |
| A2 | E or EF -> O or R | capture | last burn end | orbit |
| A3 | E or EF -> F, atmosphere body | capture into the atmosphere | last burn end | aerobraking |
| A4 | F -> E or R, after an ascent | injection | last burn end | transfer |
| A6 | O or R -> O or R, arrival context, large | arrival maneuver (braking into a kept orbit on the way home) | last burn end | orbit |

- CORRECTION (for L1's second form, the 4.8.3 (i) test, causal): the coast before M already meets
  (encounter test) the same body the coast after M meets, did NOT go around, M changes the semi-
  major axis by at most 25 % (own constant, pinned equal to `BurnCorrectionRelSma`), and M is not
  the first maneuver since the last arriving cut or the line's start. All four are facts of the
  past and of M. 4.4 states what this does to the Profile's (i) case.
- ARRIVAL CONTEXT (A6): the line entered this body's SOI by an SOI change, and no arriving cut has
  been made since (on this line: the organized rows' cuts and the pass's own). Large: the semi-major
  axis changes by more than 25 %. This is 4.8.3 (ii)'s arrival maneuver without the "stay is real"
  test, which reads the future; a candidate whose stay is not real is a cut inside the return leg.
- A4 needs an ascent behind it (the line's last floor exit, no arriving cut since): a falling path
  pushed straight onto a reaching or escaping one.
- Inside a LEG (the last cut on the line was L1, A4 or L4, no arriving cut since), an L2, A1 or A4
  candidate is a cut with the tail role `transfer` (it is most often a correction; the Profile
  names it so when it is). mun-landing has two such cuts inside its transfer to the Mun (4.3).

The tap filter, the 120 s grouping and the frozen tiers move version 4 past the three blind spots
of 4.9: B1 (firings a few seconds apart) is the grouping; B2 (terminal orbit older than the last
burn) is the date check of 5.1; B3 (the walk back stopping at a 10 s physics coast) does not exist,
because version 4 has no walk back.

### 3.5 What version 4 deliberately does not do, and why

- Rendezvous (8 edges). The Profile reads a Rendezvous back from the dock (4.5). The phasing burn
  keeps the orbit kind (O -> O), and what makes it the start of a rendezvous is a dock several
  maneuvers later. No causal fact names it (8.0 row 4).
- The SOI exit into a kept orbit (1 edge here; more once 4.8.3 (ii) lands). Ruling Q9 keeps an SOI
  change in one row (8.0 row 1).
- Re-reading a cut later. A cut, once made, stays, even when the Profile later calls it a
  correction (1.3).

### 3.6 Guards

The default is variant A (section 2); variant W is the other answer to the owner question of 8.1.

- G1, departure toward a sibling. An L1 or A4 candidate on body C whose coast after M leaves C's SOI
  for the parent body P (its own SOI exit, before any fence), and whose first orbit evidence in P's
  SOI (same coast, before any fence) meets another child of P by the encounter test, is not cut.
  When that evidence is missing, the candidate is not cut either (the conservative side: a whole
  transfer row is the by-design shape). This replaces version 3's reading of the whole chain line
  after the departure (`IsInterplanetaryTransferCut`, BurnCuts.cs:750, via `ResolveBurnLineContext`
  :201), which is hindsight.
- G1a (variant A only), escape before aim. An L1 or A4 candidate whose coast after M leaves C's SOI
  onto a path around P that is clear (periapsis above P's atmosphere and surface) and meets no child
  of P is not cut. A clear path around the parent from a child is how a sibling trip starts when
  the aim burn comes later; a trip home falls into P's atmosphere and is not held by G1a. Measured:
  19 candidates held, 17 of them sibling transfers by hindsight, 1 the jool-return case of section 2.
- G2, maneuvers around the parent between two children. A candidate on body P, when the line
  entered P's SOI from a child C1 with no floor contact and no arriving cut since, and the coast
  before M OR the coast after M meets another child C2, is not cut (heliocentric corrections; the
  aim burn of a Mun to Minmus trip in Kerbin's SOI).
- G2a (variant A only). In the same context, any candidate whose coast after M does not fall is not
  cut. Measured: 21 held, 20 of them sibling legs by hindsight, 1 the Duna capture after arriving
  from Ike (A2 at 70960682, which the Profile reads as an arrival at Duna).
- G3, arrival at a body reached from a sibling. Any arriving candidate (A1, A2, A3, A4, A6) and L4
  at a body C2 the line reached from a sibling C1 through their parent, with no landing or
  splashdown since, is not cut. Past-only; the same reading as version 3.
- G1 to G3 apply to children of any body, moons included, as version 3 does (8.0 row 2).
- Spacing. A candidate under 45 s (own constant, pinned equal to `BurnCutMinRowSeconds`) from
  another row boundary of the LINE is dropped: the line's start and end, every place where the line
  passes from one recording to another (a branch point the line crosses, an organized row's edge),
  every boundary the version-2 predicate names on the line's join view (the view
  `WouldSplitRulesCutJoin` builds, run without a burn map, so the spacing does not depend on how the
  pending rows are cut today), and every kept candidate. A fence where the line's recording
  continues is no row boundary and does not count (the bdock insertions of 2.1 sit 1 s before one).
  Order: those boundaries first, then the candidates in UT order. Measured: 4 candidates, 1 edge.
- Version-2 agreement. A candidate at a boundary the version-2 join view does not call
  `NotABoundary` is not kept (the AND of 1.5).
- Halves. `CanAutoSplitIgnoringGhostTriggers` (RecordingOptimizer.cs:257; 5 s halves, payload on
  both sides) still applies at the scan. With 45 s spacing a refusal can only come from the payload
  test; such a candidate is dropped and logged. Measured: 0.
- Exclusions. EVA kerbals keep version 1, debris keeps the version-2 environment rules only (both
  as today). Background-recorded vessels and parent-anchored controlled children are judged like
  any line, on the data they have (an on-rails background span has no burn).

### 3.7 With the version 1 to 3 environment and body rules

The version-2 rules run unchanged on a pending version-4 row (`IsSplittableBoundaryV2` without a
burn map): the seam short-circuit, Q9, the body change, the Q8 brief touchdown, the Surface rules and
5b, the atmosphere passes (first entry only), step 6, the graze. Version 4 only adds the boundaries
of its cut set, at boundaries version 2 calls `NotABoundary`, so no boundary is named by both.

The version-2 pass reading names a pass row by how the pass ends (final descent or braking) and
accepts a braking pass's FIRST TOUCH PER ROW. A version-4 cut between two braking passes (an A1
raise out of aerobraking) starts a new row, and the next pass's first touch is then accepted in it:
a version-2 aerobraking cut that version 2 alone would not have made. It happens inside the commit's
pass, so it is organized with the rest; it names a real aerobraking pass, so it is accepted. Phase 0
counts how many such cuts version 4 creates (R11). That part of version 2 reads ahead inside the
pass and depends on the row; it is frozen and inherited as it is (section 9 item 8).

### 3.8 Roles

Rule (ruling R-NAMES, "Keep the name from the cut", 2026-12-03): a version-4 row's `SegmentRole` is
CAUSAL. The tail role is the candidate rule's role (3.4); the head keeps its role unless it is
unclassified (`space` or none), as under version 3; an uncut pending row gets its start role, and
pass rows get the version-2 pass roles. The Profile's hindsight name for the same stretch is a
DISPLAY label only (the section header of 4.9), never written to `SegmentRole`. So an undone fall
shows `Kerbin deorbit` in the phase column under a `Kerbin orbit` header; the header is the
hindsight reading and the row is what was known when the cut was made. Roles are set in the commit's
pass and never re-read (1.6).

The role set does not grow (`orbit`, `transfer`, `deorbit`, `descent`, `circularization`,
`injection`, `aerobraking` and the version-2 pass roles), so no new role string reaches a save. New
`SplitBoundaryReason` members (`ManeuverCut`, `ArrivalManeuverBurnEnd`, `SuppressedManeuverFence`,
`SuppressedManeuverSibling`, `SuppressedManeuverShortRow`, `SuppressedManeuverCorrection`) are
in-memory only.

### 3.9 The commit's pass for version-4 rows: judgment, scan, merge, cost

At the start of `RunOptimizationPass`, before the merge and split rounds, the JUDGMENT runs for
every line that has a pending version-4 row (and that no live copy holds):

1. Normalize every pending piece of the line first (`EnsureCheckpointSectionsForTopLevelOrbitSegments`,
   which the scan does per row at RecordingOptimizer.cs:968; a piece not yet normalized shows fewer
   section boundaries and stored orbits).
2. Build the maneuvers and coasts of the whole line (3.1): organized rows read as past, the
   committed end between organized and pending rows a fence.
3. Decide the maneuvers inside pending version-4 rows only (an older piece on the line, a version-3
   row or an organized version-4 row, is past and never cut): kinds, candidates (3.4), guards,
   version-2 agreement, spacing (3.6).
4. Keep the result as the line's CUT SET, in memory, for this pass: a list of (UT, rule). Log one
   line per candidate (3.10).

The split scan (`FindSplitCandidatesForOptimizer`), for a pending version-4 row and a boundary s:
version 2 first; when it returns `NotABoundary` and s's UT is in the cut set, the boundary is a
version-4 cut (reason `ManeuverCut`). `PlaceSplitOutsideDiscontinuity` (RecordingOptimizer.cs:834-881)
may move it to the nearest window edge with a usable section boundary (owner ruling Q18); the cut set
entry moves with it, so the merge guard reads the placed UT. When the placement refuses, or
`CanAutoSplitIgnoringGhostTriggers` refuses, the entry is dropped and logged. The scan computes
nothing about the line: it reads the cached cut set.

The merge guard. `CanAutoMerge` refuses when either row is an organized version-4 row. For two
pending version-4 rows it refuses a join at a UT in the cut set, and keeps the v2 join view
(`WouldSplitRulesCutJoin` without a burn map) for the version-2 part. Different versions or roles
are refused already (`SplitRulesKeepApart`).

Fixed point and bound. Round 1 makes every cut of the cut set (one split per recording per scan,
scans until no candidate, ruling Q19); merges refuse joins across it; round 2 changes nothing for
the version-4 part. Every entry sits on a distinct section boundary, so the split loop stays inside
`ComputeSplitSafetyBound` (CommittedListOptimizer.cs:491). A cell forced to version 4 with a
correction cut inside a time-jump window (the placement moves it) proves the rounds settle and that
a second pass, which finds no pending row, changes nothing (7.3 step 4).

The end of the pass: the spawn stamp move, the tail trim and the role assignment run on the pending
rows as today; then `SplitPending` is cleared on every pending row the pass reached, and the rows are
organized.

Cost. The scan runs once per split (the split loop calls `FindSplitCandidatesForOptimizer` again
after every split, CommittedListOptimizer.cs:375-392), so nothing about the line is computed there.
The judgment builds each line at most once per pass, only for lines with a pending row, and caches it
for the pass keyed by the line's first piece id. A cold load with no pending row (every load after
the commit) builds nothing for version 4 and skips every organized row in every step.

### 3.10 Logs

`Maneuver cut: line= body= man=[a,b] burns=n Before -> After (Rule) cut|<reason> at sec= ut=
decided-by=<stored|terminal|held|structural|snapshot|soi> fence=<ut|none>` once per judged
candidate; `Maneuver cut placed: rec= ut= rule= placed=<ut>|dropped reason=` at the scan; in the
judgment summary `rules=v4 lines= pending= maneuvers= unjudged= kept= fence= sibling= shortRow=
correction= v2refused=`; and `Organized: rows=n` at the end of the pass. Verbose, bounded by the
maneuver count of the judged lines, plus the summaries.

## 4. Harmony with the Profile and the table headers

### 4.1 Per edge kind

| Edge | A v4 boundary is |
|---|---|
| Docked, undocked, a tree split | guaranteed (tree structure, every version) |
| Atmosphere entry or exit, ground contact, body change other than Q9 | guaranteed by the version-2 rules, except the cases they keep whole (pad 5b, Q8 touch and go, the graze, inside a pass) |
| Orbit > Transfer, Orbit > Deorbit, Orbit > Descent, Aerobraking from a periapsis lowering | a candidate whenever both sides of the maneuver have evidence before the next fence and at the commit; not cut for a sibling transfer (G1, G1a) |
| Circularization > Orbit, Transfer > Orbit, capture into the atmosphere | a candidate on the same terms; not cut at a body reached from a sibling (G3) |
| Return leg > orbit at a braking burn | a candidate (A6); at an SOI exit with no burn, never (Q9) |
| Prelaunch > anything | never (5b) |
| Orbit > Rendezvous | never (3.5) |
| Anything decided only by hindsight (a stay that is real, a fall that ends on the ground several maneuvers later) | the causal candidate is cut; the Profile chooses |

"Guaranteed" means: given the evidence. A maneuver with an unknown side has no candidate (30 of 355
maneuvers in the fixtures; a later tier is version 5).

### 4.2 Cuts that are not edges

The headers of 4.9 group by instants that are both a phase edge and a row boundary. A version-4 cut
that is not an edge simply puts two (or more) rows under one header: `Transfer to Mun` over three
rows when two corrections changed the orbit kind on the way. No header is repeated inside a row and
no row is split, so nothing in 4.9 changes for version 4.

### 4.3 Worked shapes from committed fixtures (variant A, snapshot tier)

T+ seconds from the line's start; rows are the version-3 and the version-4 boundaries; headers are
the 4.9 grouping under version 4.

| Fixture (line) | Profile sections | v3 rows cut at | v4 rows cut at | v4 headers |
|---|---|---|---|---|
| minmus-orbit-recorded | Prelaunch 0, Ascent 5, Circularization 178, Kerbin orbit 264, Transfer to Minmus 409, Minmus orbit 276989 | 178, 266, 410, 276990 | 178, 264, 409, 276989 | one header per row after `Prelaunch - Ascent`. Equal to v3 |
| mun-landing-recorded | ... Kerbin orbit 264, Transfer to Mun 1836, Mun orbit 21557, Descent 21739, On the surface 23108 | 178, 265, 1837, 22937, 23108 | 178, 264 (A1), 1836 (L1, its coast meets the Mun), 4861 (L2), 7929 (A1), 21557 (A2), 21739 (L2), 22937, 23108 | `Transfer to Mun` over 3 rows (two corrections that changed the kind, tail role `transfer`); `Mun orbit`; `Descent` over 2 rows. v3 needed `Transfer to Mun - Mun orbit - Descent` over two rows |
| duna-ike-recorded | ... Kerbin orbit 345, Transfer to Duna 1756, Duna orbit 4506711, Transfer to Ike 4518138, Ike orbit 4527944 | 178, 346, 4518139, 4527945 | 178, 345, 4518138, 4527944 | `Kerbin orbit - Transfer to Duna - Duna orbit` over one row (G1a at the Kerbin escape, G3 at Duna). Equal to v3. Variant W cuts the Kerbin escape |
| jool-tour-recorded | 13 sections: Kerbin, Transfer to Jool, Jool orbit, Laythe, Laythe to Vall through Jool, Vall, Vall to Tylo, Tylo | 198, 1690, 28811514, 28816820 | 198, 1689 (A1), 27815115 (L1: a kick in Jool orbit whose coast meets Laythe), 28816819 (A2 at Laythe); the Laythe and Vall departures held by G1a, the legs by G2a / G3 | `Laythe orbit` gets its own header start; `Jool orbit - Transfer to Laythe` is cut at the kick, not at the Profile's edge 28811540 (4.4); the moon-to-moon legs stay combined |
| bdock-recorded (interceptor) | Prelaunch 0, Ascent 1, Circularization 177, Kerbin orbit 301, Rendezvous 7353, Docked 8558, Kerbin orbit 8560 | 177, 302, 8558, 8560 | 177, 301 (A1, decided by the snapshot of the station released at 302), 8558, 8560 | `Circularization`, `Kerbin orbit - Rendezvous`, then one header per row. Equal to v3 |
| interbody-route-recorded (Mun shuttle) | ... Kerbin orbit 839, Transfer to Mun 2352, Mun orbit 28015, Rendezvous 81863, Docked 85354 | 273, 841, 2353, 28016, 85354, 85422 | 273, 839, 2358 (L1 after the staging inside the departure burn), 28015, 85354, 85422 | `Kerbin orbit` ends 6 s before its row; the 4.9 join of the header and the row is the place that decides whether 6 s counts |
| kerbin-splashdown-recorded | Prelaunch 0, Suborbital hop 5, Reentry 819 | 178, 819 | 178, 819 | `Prelaunch - Suborbital hop` over two rows (the v2 atmosphere-exit cut), `Reentry`. No maneuver candidate (both burns have an unknown side) |
| air-circuit-recorded | Prelaunch 0, Flight 25, On the surface 362 | 362 | 362 | `Prelaunch - Flight`, `On the surface`. Planes have no maneuvers |
| refly-a-recorded (the dropped upper stage) | Ascent 0, Kerbin orbit 1 | none | none | one row. The edge 1.3 s after the line's start cannot be a row |

### 4.4 The 4.8.3 (i) correction case

The Profile's REACHES is the band test (design-mission-profile.md:738-744), and its (i) steps over a
correction when the coast before reaches by the band and did not go around (:785-799). Version 4
uses the encounter test instead (3.1), because a band says "the apoapsis is as high as the moon's
orbit", not "this coast meets the moon": in a multi-kick departure an early kick crosses the band
and meets nothing (the reviewer's first shape, a named cell in 7.3; ruling R-KICKS asks for a row
only at a kick that truly heads there).

Effect, measured: with the encounter test a kick whose coast misses the target is O -> O (no cut)
and the burn that then makes it meet is O -> R, an L1 cut; the Profile, with the band, calls the kick
the departure and the later burn its correction. The other direction happened in the fixtures: in
jool-laythe and jool-tour the kick at 27815115 already meets Laythe by the encounter test, so the
burn at 28811540 is a correction (R -> R, small, did not go around) and gets no cut, while the
Profile puts the Orbit > Transfer edge at 28811540. Both are a disagreement about one fact, whether
a coast meets a body, and the row cannot follow the Profile's band without reading the band's
false positives. Recommendation (section 9 item 4): the Profile's REACHES adopts the same encounter
test, so the Profile and the rows read one fact.

## 5. Harmony with the finalizer and Re-Fly

### 5.1 The predicted tail and the terminal orbit

The finalizer adds predicted orbit segments, a `Predicted` atmosphere section and the terminal data,
only in the last piece of a line (4.9). Burns come only from flown sections and coasts skip
predicted segments and sections. Version 4 reads predicted data in ONE place: the terminal orbit.
The terminal orbit can itself come from a predicted segment
(`IncompleteBallisticSceneExitFinalizer.cs:1141`, `RecordingFinalizationTerminalOrbit.FromSegment`
of the last appended segment; `RecordingFinalizationCacheApplier.cs:115-130` and :836-848), and
`Recording.TerminalPredicted` (Recording.cs:325-334) is set only for some terminal kinds, so it
cannot be the test. Version 4 reads the terminal orbit only when:

- the line ends there (not a branch point, not a fence);
- its body is the body of the last flown sample;
- its epoch is at or after the last burn's end (the date check B2 of 4.9 lacks today) and at or
  before the last flown sample (plus 1 s). A conic whose epoch is the last flown sample is the
  flown state at the end, whichever segment carries it; a conic dated later describes a predicted
  future.

Measured: 26 candidates decided by the terminal orbit, 0 fail these checks.

No version-4 boundary lies inside a prediction. The version-2 environment rules never read
`TrackSection.source` (neither SplitRules.cs nor BurnCuts.cs does; BurnCuts.cs:485 skips only
predicted orbit segments), so whether a version-2 atmosphere-entry cut can land on a predicted
descent is a Phase 0 check (R9); in the fixtures no row boundary sits in a predicted tail (refly-a's
dropped stage keeps its 1,270 s prediction in one row). When the Profile learns to read the
predicted tail (todo PROFILE-PREDICTED-TAIL-BLIND), its edges in that tail have no row boundary; the
header combines them, by design (rows hold flown data).

### 5.2 Superseded stretches

The split scan skips superseded rows (`FindSplitCandidatesForOptimizer`) and the line excludes
every Old-side piece (3.1), so no judgment reads one.

### 5.3 Re-Fly, the one exception

The governing rule names Re-Fly as the case "in which we replace". What it may change, and nothing
else:

- the ORIGIN row that spans the rewind UT gets the ONE cut the Re-Fly itself makes:
  `RecordingTreeSplitter.SplitOriginAtRewindUT` (Rewind/RecordingTreeSplitter.cs:428) cuts it with
  `RecordingOptimizer.SplitAtUT` (:744), outside the rules, at
  `cutUT = ResolveDiscontinuitySafeCutUT(origin, rewindUT)` (:471, :1549): the rewind UT, or the
  start of a time-jump window that contains it;
- the TIP (the origin's second half) and everything after it on the Old side are superseded: the
  `TIP -> fork` supersede row, the merge-state flips of `SupersedeCommit`, hidden from the timeline;
- the FORK is new: new rows, stamped version 4 and pending (`StampSplitRulesAtCommit` on the Re-Fly
  provisional, RecordingStore.cs:658), organized by the pass right after the Re-Fly merge.

HEAD keeps every boundary it had; apart from the one `SplitAtUT` cut it is untouched. The shape the
cut leaves:

- HEAD is the origin's first half. It ends at cutUT, with NO `ChildBranchPointId` (moved to TIP,
  :801-817) and no terminal fields (`SplitAtSection` moves them to the second half,
  RecordingOptimizer.cs:2131-2190). Between HEAD's end and the fork's start lies at most a
  time-jump window, which holds no burn. HEAD stays organized (the cut copies the flag state to both
  halves).
- TIP keeps HEAD's `ChainId` (:777), gets `SupersedeTargetId = null` (:799) and is the Old side of
  the `TIP -> fork` supersede row; later branch points are repointed to TIP.
- `CanAutoMerge`'s supersede-row guard (RecordingOptimizer.cs:26-60) keeps HEAD and TIP apart, and
  HEAD is organized, so no pass would merge it anyway.

The line that owns HEAD is the fork's line: HEAD, then (TIP excluded) the fork from the rewind UT
on. The fork's start is a fence. HEAD's end is not a line end, so no terminal orbit is read there.
The fork's judgment reads HEAD as its past and decides only the fork's maneuvers. The R4 cell runs
on this structure, built by the real splitter on a fixture (7.3 step 3).

### 5.4 A later flight of the same ship (append, never fold)

Today, when the player flies a committed vessel again, the live copy continues the same recording id
and `TreeCommitService.TryUnionFlownAgainCopy` (TreeCommitService.LiveFlownCopy.cs:221) folds the
committed-only pieces the live copy covers (`FindCoveredCommittedOnlySplitPieces`, :384) back into
it: `SplitPieceFoldRefusal` (CommittedListOptimizer.cs:1022: newer rules, different versions, a
supersede row naming the piece, a route source) then `ReabsorbSplitPieceIntoLiveCopy` (:949,
context `flown-again-reabsorb`), then `ReindexChain`; the commit then replaces the committed copy of
that id with the live one. `HoldLiveCopiesForOptimizer` (:93) keeps the optimizer off the committed
tree while the live copy exists. Versions 1 to 3 keep all of that.

For an organized version-4 row (R-LATER, "Never"):

- `SplitPieceFoldRefusal` refuses: "organized under split rules v4". No organized piece is folded.
- The union does not replace an organized committed recording with its live copy. The live copy's
  data up to the committed end of that recording is the clone's copy of the committed data; it is
  dropped (a cell asserts it equals the committed data on the flown-again fixtures; if it does not,
  the union keeps the committed rows, Warns, and appends from the committed end anyway). The live
  data after the committed end becomes a NEW recording with a fresh id, appended to the chain after
  the last committed piece (same `ChainId`, the next `ChainIndex`), stamped version 4 and pending.
  Every reference the later flight made to the live id after the committed end moves to the new id
  with the bookkeeping an optimizer split does for its second half (ledger actions after the cut,
  branch points and their parent ids, rewind points authored during the later flight, the
  background map), so nothing of the later flight points into an organized row.
- The link: the old tip gives up its tip-only fields (the terminal state and orbit, the spawn
  stamp), which the new tip carries from its own finalization, exactly as a split's head gives them
  up (RecordingOptimizer.cs:2131-2190) and `MoveChainSpawnStampsToTip` moves the stamp. That is the
  only write to the old tip; its boundaries, sections, points, events, version and role stay
  byte-equal. ("We just extend and add links to the chain.")
- The commit's pass organizes the new recording, judging its maneuvers with the organized rows as
  past and the committed end as a fence (a burn 30 s after the committed end is a new maneuver, not
  part of the last one before it).

The reviewer's flight is a named cell (7.3 step 3): circularize, commit while still in physics (no
on-rails checkpoint after the burn; the terminal orbit decides A1), fly the vessel again, burn within
two minutes of the committed end. Assertions: the first commit's rows are byte-equal after the second
commit apart from the old tip's link fields; the A1 row boundary is still there; the new burn is a
separate maneuver in a new row; no piece was folded.

### 5.5 Loops

The split scan skips loop-range rows and `CanAutoMerge` refuses rows with user loop settings,
unchanged. Version 4 cuts at commit, before a loop can be set, so a loopable phase row (the reason
rows exist per phase, `docs/dev/research/optimizer-meaningful-split-rule.md`) comes out at least as
fine as under version 3.

### 5.6 Re-aimed transfers

Version 3's Phase 0 found that cutting the departure or the capture of a transfer between two
children of one body cost 16 of 21 re-aimable fixture trees their re-aim or loiter cut, because
`ReaimClassifier` needs the parking orbit, the coast and the arrival in one member. Variant A keeps
all 72 hindsight-sibling candidates whole; variant W cuts 17 escape departures, which is the
version-3 Phase 0 loss again. Version 4 may still cut a KICK inside the destination's orbit section
after a long stay (jool-tour 27815115, 28,000 s after the Jool capture), which ends the transfer row
later than the capture. Re-aim needs the arrival in the row, which it still is; Phase 0 runs the
version-3 harness `OptimizerBurnCutsPhase0Tests` forced to version 4 to prove it, plus the two
reviewer shapes as synthetic re-aim cells (7.2).

### 5.7 The map and the Tracking Station

Before 4.10 a row cut is a hard break in a drawn line, so extra cuts inside a section would add
breaks. After 4.10 the map groups by section and only a body change and an orbit-changing maneuver
cut a group further, so a version-4 cut inside a section no longer shows. 4.10 is built before
version 4 for this reason too.

## 6. Save format

### 6.1 Keys

- `splitRuleVersion` (existing optional key, written only above 1, RecordingTreeRecordCodec.cs:
  299-301, read :928-930): version 4 writes `4`.
- `splitPending` (new, written only as `True`, only on a version-4 recording the commit's pass has
  not organized yet; read next to `splitRuleVersion`, absent = false). Additive under the save
  format policy (a new optional key): no format or generation bump, no `SaveFormat.cs` step, no
  `FormatGolden` folder.
- Roles keep the existing string set.
- `SplitRuleVersionCurrent` goes from 3 to 4, so new commits, the Re-Fly provisional and the
  in-flight tree save stamp 4.

### 6.2 Golden data

A committed fixture with organized version-4 rows (one re-harvest of an existing lane, 7.3 step 5);
a codec round trip of a version-4 tree with a pending row; the forward-gate cell with version-5 rows.

### 6.3 Older builds

Parsek 1.0.3 is released (GitHub release v1.0.3, 2026-11-26; `CHANGELOG.md` `## 1.0.3`) and carries
split rule version 3 and the forward gate (SplitRules.cs:31-34, `IsSplitRuleVersionNewerThanBuild`).
So the downgrade is real:

- 1.0.3 holds a version-4 row verbatim in the optimizer's sense: never split, merged, trimmed or
  folded, its version written back. Its codec reads known keys by name and writes only the fields it
  knows (the one held-verbatim value is a newer `terminalState`, RecordingTreeRecordCodec.cs:
  695-705), so on its first save `splitPending` is dropped.
- Back on a version-4 build, a row that was organized is still organized (no key = organized). A row
  that was pending (only a tree held by a live copy at the time) now reads organized and keeps its
  uncut rows: fewer rows, never a re-cut. That is why the flag is inverted.
- A 1.0.3 flight of a version-4 ship (the flown-again union in 1.0.3) refuses to fold a version-4
  piece (`SplitPieceFoldRefusal`: newer rules) and keeps it beside the live recording, as 1.0.3
  already does for any newer piece.
- Builds 1.0.0 to 1.0.2 read every row as version 1 (the accepted one-way downgrade versions 2 and
  3 already have).
- The 1.0.4 CHANGELOG section ("Not released yet") is where the version-4 line goes.

## 7. Risks, Phase 0 and build order

### 7.1 Risks, each with its measurement

| Id | Risk | Measurement or test |
|---|---|---|
| R1 | An edit to a frozen body re-cuts version-2 or 3 rows | the frozen-body source gate and the per-fixture v2 and v3 row pins of 7.3 step 1, unchanged through every step |
| R2 | The fence rule loses edges version 3 cuts | the snapshot tier (2.1: all 4 bdock losses back); the 2 staging-inside-a-burn losses named; count per fixture in Phase 0 |
| R3 | A cut depends on its row | the cut set is computed from the line once per pass; cell: the cut set equal before and after cutting at every entry, over every fixture |
| R4 | The fork's rows do not join HEAD's the way a first flight's would | the truncation cell on the real splitter shape (5.3), with a fence-spanning maneuver and a fence inside a burn |
| R5 | Re-aim lost on a fixture | `OptimizerBurnCutsPhase0Tests` forced to version 4: every tree that re-aims under version 2 re-aims with the same verdict and loiter cuts; the two reviewer shapes as synthetic cells |
| R6 | Too many rows (off-edge cuts) | count per fixture |
| R7 | A misleading row name (`deorbit` for an undone fall) | accepted by ruling R-NAMES; count of off-edge cuts by role in Phase 0 |
| R8 | The pass gets slower on a large career | the judgment summary times the step; compare forced v3 and forced v4 over every fixture, and a second load (nothing pending) |
| R9 | A version-2 cut inside a predicted tail | Phase 0 scan of every fixture for a row boundary inside a `Predicted` section or after the last flown section |
| R10 | The model differs from the code | Phase 0 implements the judgment first as the real pure function and re-runs section 2 on it |
| R11 | Version-4 cuts create version-2 braking-pass cuts (3.7) | count per fixture in Phase 0 |
| R12 | Something writes an organized row after its commit | the byte-equality cell of 7.3 step 4 (cold load, another tree's commit, a later flight of the ship) |
| R13 | A burn's kind is settled only after the commit and stays uncut (1.7) | 2.2 measured; Phase 0 recounts on the real judgment |

### 7.2 Phase 0, before any production code

1. Wait for 4.8.3, 4.8.1 (to decide whether the measured tier is in, 1.4) and the predicted-tail
   reading of the Profile; re-run the edge count then (the edges move).
2. Write the judgment as pure code in the Recording module with its unit cells, but call it only
   from a measurement test: per-kind counts, fence losses, spacing drops, off-edge cuts by rule,
   decision delays, R11, R13, the snapshot tier read through the loaded snapshot.
3. Re-aim: `OptimizerBurnCutsPhase0Tests` forced to version 4 (variant A, and variant W for the
   owner question of 8.1); the two reviewer shapes as synthetic cells.
4. R3 and R4 over every fixture, R4 on a fence-spanning maneuver and on the real supersede shape
   (5.3).
5. The predicted-tail scan (R9).
6. The two-session shape (2.2): a synthetic tree with a switch continuation that burns after the
   first commit, cut at the first commit alone and again with both commits together.

Thresholds, each a gate for the build:

- No Profile edge kind has fewer row boundaries under version 4 than under version 3 unless every
  lost edge is named with its reason in the PR, as section 2 does: Orbit > Transfer 35 against 36 is
  two stagings inside a departure burn, two encounter corrections and one G1a hold, against four
  gains; Circularization > Orbit is 41 against 39 with the snapshot tier and 35 against 39 without it
  (the four bdock insertions whose payload separates 1 s after the burn).
- Re-aim stays green on every fixture tree and on the synthetic shapes.
- R3 and R4 green on a fence-spanning maneuver and on the real supersede shape.
- The first commit's rows of the two-session shape (item 6) are byte-equal in both runs.

Report the numbers in the PR; any change to a rule here goes back through review.

### 7.3 Build order, each step its own commit with its proof

1. Frozen proof, no behaviour change: a source test that hashes the comment-stripped bodies of the
   version-1 to 3 members and the six named helpers, red on any change; AND committed per-fixture row
   pins forced to version 2 and to version 3 (every fixture's rows after `RunOptimizationPass`:
   ids, start and end UT, role, written down), which must stay byte-equal through every later step.
2. The version-4 fact layer: burn runs with the tap filter, maneuvers broken by fences, coast orbit
   facts with the fixed tiers (stored, terminal with the 5.1 checks, held altitude, structural,
   snapshot at a fence; measured only if 4.8.1 has merged), the encounter test with its frozen
   ephemeris table, revolutions. Frozen copies, pinned equal to the version-3 helpers and the
   Profile readers on shared cases.
3. The judgment: every row of 3.4 and every guard of 3.6 as unit cells over synthetic sections, each
   shape run twice through the real pass. Named cells: the multi-kick departure whose early kicks
   cross a sibling's band (no cut at those kicks; a cut at a kick that meets the target, R-KICKS);
   the escape followed by an aim burn in the parent's SOI (one row under variant A); a maneuver that
   spans a fence and a fence inside a burn (R4); the real supersede shape (R4); the reviewer's
   later-flight flight (5.4); the fence set covers every split that gets a rewind point (a cell over
   the three `RewindPointAuthor` call sites' split types).
4. Dispatch behind `SplitRuleVersionManeuverCuts = 4`, still not current: the edits of 1.5, the
   `splitPending` key in the codec, the append path of 5.4, committed per-fixture row pins forced to
   version 4, the repeat-pass cell with a correction cut inside a time-jump window, and the
   byte-equality cell (R12: every organized row serialized before and after a cold load, another
   tree's commit and a later flight of the same ship); the step-1 pins unchanged.
5. Flip `SplitRuleVersionCurrent` to 4. Codec round trip, the forward-gate cell, one CHANGELOG line
   under 1.0.4 ("New flights also split at every maneuver that changes the orbit; older flights keep
   theirs."), the todo entry. Live proof: fly BDOCK-1, B46-minmus-mun-transfer and a Mun landing
   lane, harvest, and pin the produced rows against the Profile edges with the probe's join turned
   into a committed test (`SplitRuleV4FixtureAlignmentTests`), plus `CLAUDE.md`'s split-predicate
   paragraph (version 4, organized once, mirrors copied).

## 8. Owner decisions

### 8.0 Defaults taken from rulings (no question)

| # | Topic | Default | From |
|---|---|---|---|
| 1 | Leaving a moon's sphere into a high orbit you then keep | no row change at the sphere change; the Profile's `Kerbin orbit` starts inside the return row | ruling Q9 |
| 2 | Moon to moon and planet to planet trips | one row from the departure to the arrival (G1 to G3, moons included) | version 3, 14.1 (re-aim) |
| 3 | Several kicks before a departure | a row change at every kick whose own coast meets the target (encounter test); a kick that only raises the orbit is no cut; one Transfer header above the rows | ruling R-KICKS, "A row per kick that heads there" (2026-12-03) |
| 4 | Rendezvous | no row change at the first burn of a rendezvous; the header shows `Kerbin orbit - Rendezvous` over the row | no causal fact names it (3.5) |
| 5 | Row names | the role is what was known when the cut was made; the Profile's name is on the header only | ruling R-NAMES, "Keep the name from the cut" (2026-12-03) |
| 6 | A separation right after a burn | the orbit stored in the snapshot at the separation decides (tier 5) | the state at the separation is shared by every future of the line, so it is not hindsight; a stored source exists for every such fixture fence (2.1) |
| 7 | A later flight of the same ship | its earlier rows keep their cuts exactly; the later flight is appended | ruling R-LATER, "Never", and the governing rule (2026-12-03 22:11Z) |

### 8.1 The one question: escaping before aiming

When you leave a moon (or a planet) on a path that does not yet meet anything, and aim at the next
moon (or planet) with a later burn, should the Recordings table start a new row where you leave?

- (a) No. The whole trip, from the parking orbit to the arrival, stays one row, as today. Cost: in
  the rare trip HOME that leaves on such a path (not falling into the planet's air) the departure
  also gets no row change (1 case in the fixtures, jool-return), and the capture at a planet right
  after arriving from its moon stays in the arriving row (1 case, a Duna capture after Ike).
- (b) Yes. A new row at every escape burn. 17 trips in the fixtures get the extra row; those trips
  lose the loop re-aim, which needs the parking orbit, the coast and the arrival in one row
  (version 3 measured 16 of 21 re-aimable trips lost that way).

Recommendation: (a).

Taken as (a) by the supervisor on 2026-12-03 and told to the owner the same evening ("a trip that
leaves a moon first and aims at the next one with a later burn stays one row, as today, because
cutting it breaks loop re-aim"); no objection so far. An owner answer of (b) reopens it before
Phase 0.

## 9. Where the rulings meet frozen behaviour or each other

1. The version gates read "version or later": `UsesBurnCutRules` (RecordingOptimizer.BurnCuts.cs:138-144)
   would give a version-4 row the version-3 cuts. Version 4 must edit that line (to `==`) or route
   around it: an edit inside frozen code, behaviour-identical for versions 1 to 3 (1.5), proven by
   the step-1 row pins.
2. The other dispatch sites of 1.5 (RecordingOptimizer.cs:26, 500-505, 931-1040 and 1208,
   RecordingOptimizer.SplitRules.cs:34, 108-134, 149 and 620-655, CommittedListOptimizer.cs:50-105,
   508-553, 652, 949 and 1022, TreeCommitService.LiveFlownCopy.cs:221) are shared by every version.
3. Causal cuts against whole transfers. Version 3 keeps a sibling transfer whole by reading the chain
   line AFTER the departure (`IsInterplanetaryTransferCut`, BurnCuts.cs:750; `GoesBetweenSiblings`,
   :797), and walks back from a later SOI change over later burns (`LeavingByLookahead`, BurnCuts.cs:98,
   430-448, 561): both hindsight. 4.9 conclusion 3 asks for both causality and "Version 4 keeps every
   by-design exception". G1, G1a, G2a and G3 are the causal stand-in; the hindsight tag measures how
   well (variant A: 72 of 72 held, 2 non-sibling held; variant W: 55 of 72). The owner question
   8.1 is where the two meet.
4. The Profile's REACHES (band test, design-mission-profile.md:738-744) and version 4's (encounter
   test, 3.1) disagree on whether a coast meets a body, and the 4.8.3 (i) correction rule reads that
   fact (4.4). One question for the Profile, not for the owner: adopt the encounter test there too.
   Recommendation: yes, as part of 4.8.3; until then the rows and the Profile can place a transfer's
   start on different burns (2 Jool edges in the fixtures).
5. Q9 (an SOI change in space is one row, RecordingOptimizer.SplitRules.cs:436-440) against 4.8.3
   (ii) (design-mission-profile.md:748-784: a stay that starts at the SOI exit when the orbit is
   simply kept). 8.0 row 1.
6. Q8 (a Surface run under 30 s between air or approach runs is a graze, SplitRules.cs:40 and 319)
   against 4.8.3 (iii) and 4.8.5 (design-mission-profile.md:803 and 920: a touch and go is Descent,
   `On the surface`, Ascent). Version 4 inherits Q8; a touch and go stays one row. None in the fixtures.
7. Rule 5b (the pad time stays with the ascent, RecordingOptimizer.cs:564) against the Profile's
   Prelaunch > Ascent edge: 86 edges, by ruling.
8. The version-2 pass rules read ahead inside an atmosphere pass (the pass role from how it ends) and
   accept a braking pass's first touch per ROW (SplitRules.cs, pass map): non-causal and
   row-dependent, frozen, inherited by version 4 inside the commit's pass; a version-4 cut can create
   such a cut (3.7, R11).
9. Neither SplitRules.cs nor BurnCuts.cs reads `TrackSection.source`; the finalizer's predicted
   atmosphere section (`RecordingFinalizationCacheApplier.AppendPredictedDescent`) is skipped by the
   Profile (MissionPhaseAnalyzer.Facts.cs:115) but not by the version-2 environment rules. Phase 0
   check (R9).
10. The Profile's own reading of a child line that starts at the atmosphere exit puts an edge 1.3 s
   after the line's start (refly-a, 3 edges): no row rule can match an edge closer than 5 s to a
   recording's end (`CanAutoSplitIgnoringGhostTriggers`).
11. Row names: the role of a causal cut (3.4) can contradict the Profile's hindsight name for the same
   burn; ruling R-NAMES settles it: the header, not the row, carries the Profile's name.
12. The governing rule against today's later-flight path: versions 1 to 3 fold and replace on a later
   flight (5.4); version 4 appends. Two behaviours for one player action, by version, as Q5 asks.
13. The governing rule against the 4.9 harmony goal: a burn whose kind only a later flight settles
   (1.7, 2.2) keeps its row uncut, so its Profile edge has no row boundary forever.

## 10. Revision record (2026-12-03)

The eight blocking problems of the review and where each is answered:

1. Sibling transfers with causal G1 to G3 really run: section 2 (both variants measured, encounter
   test 66 of 66, the escape-then-aim shape found in all 17 W cuts), 3.6, 4.4, 8.1, the named cells
   of 7.3 step 3.
2. A fence breaks every maneuver and coast: 3.1 (MANEUVER, COAST), 3.2 (truncation property with a
   fence-spanning maneuver).
3. The line on the real post-Re-Fly structure: 3.1 (LINE excludes the Old side), 5.3 (HEAD's real
   shape, which line owns it).
4. The merge guard: 1.6 and 3.9 (refuse an organized row; across the cut set inside the pass; keep the
   v2 join view), the repeat-pass cell of 7.3 step 4.
5. A committed line end is a fence: 3.1 (FENCE), 1.6, 5.4 (append; the reviewer's flight as a cell).
6. Frozen fact readers and a fixed tier set: 1.4, 3.1 (ORBIT FACTS), 7.3 steps 2 and 4.
7. The terminal orbit can be predicted: 5.1.
8. Frozen proof: 1.5 (AND, never OR), 7.3 step 1 (per-fixture v2 and v3 row pins).

The owner's rulings of 22:08 to 22:11Z (1.3) replaced the per-boundary stamps of the first revision
by the organized-once state of 1.6.
