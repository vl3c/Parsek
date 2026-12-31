# Split rule version 4: causal maneuver cuts (design)

Status (2026-12-07): BUILT and live-proven. `SplitRuleVersionCurrent` is 4, so every flight
committed since 2026-12-06 is cut by these rules (since 1.0.7 a flight in a system that is not stock's
is cut by version 5, the same rules with that system's own bodies: section 13); the three proof lanes passed on 2026-12-07 and
the fixture `mun-landing-recorded-v4` is harvested and pinned (7.3 step 5, "Flown").
CS-7 and KSS-1 still owe their first version-4 flight, CS-5 a green one on its corrected count (todo
PROFILE-SECTION-EDGE-UNKNOWN-ORBIT).
Design status: Phase 0 measured 2026-12-04 (section 11: the judgment as pure code called only from
measurement tests, nothing dispatched; gates: edge kinds PASS, re-aim PASS for variant A, R3 PASS,
R4 on the real Re-Fly shape FAIL by the snapshot tier at a fork fence, two-session PASS).
Revision 3 the same day (10.1, re-run 11.5): the fork fence reads its separation, the stay test
releases A6 under variant A; R4 102 of 108 equal with the cut set equal on all 108, the 6 left one
named shape (spacing against halves), every other gate as before.
Revision 4 the same day (10.2, re-run 11.6), after a second review (five blocking findings): the
canonical reading is what the commit saw (a committed end reads the terminal tier and the stay as
the line's end did); same-instant fences are one cluster; a fence clips the sections it cuts;
pending rows stated for the Re-Fly provisional and live copies; G2a releases every arriving
candidate whose stay is real (owner ruling 2026-12-04). R4 and the two-session gate are re-gated on
the production reading: R4 108 of 108 kept cut sets equal before the committed end, two sessions
A == B' on the synthetic shape and on the one fixture switch join. Review again before step 1.
Revision 5 the same day (10.3, re-run 11.7), after a third review (three blocking findings): the
pending flag is set at a row's FIRST version-4 stamp, the in-flight tree save included (1.6); the
judgment takes a list of commit ends, separate from the organized end, and a commit end beside a
split, an undock or a fork reads that fence (3.1); the R4 gate is the verdict column from the
organized end on, with three named spacing differences (3.2), and it fails under the reviewer's
mutation; cells for the pieces no cell guarded; the old tip's terminal fields read as commit
evidence only (5.4). No verdict on a fixture moved (every Phase 0 table byte-equal to revision 4).
Revision 6 the same day (10.4), after a diff review of revision 5 (one blocking gap, three notes):
the commit ends come from a stored marker (`splitCommitEnd`, set at each commit on its lines' last
pending pieces) and are derived from the loaded rows alone (3.9); EVA and debris rows are flagged
and cleared by the pass that covered them (1.6); a split, undock or fork at a commit end counts
only when the commit's own rows recorded it (3.1); the 5.4 link's writes listed in full and its
readers gated on version 4. The two keys are in the codec now, set by nothing (6.1). Phase 0
tables unchanged (11.8).
Revision 7 the same day (10.5), after a re-review of revision 6 (one blocking gap, four notes):
one pure merge guard refuses an organized row, a join at a stored commit end and a join at the
cut set, held over two commits, a pass and a load (3.9); a Re-Fly's HEAD is organized before the
split (the pass runs first) or at it (5.3); a superseded row loses both keys; the appended piece
starts without the marker. Phase 0 tables unchanged (11.9).
Revision 8 the same day (10.6), after a re-review of revision 7 (one blocking gap, three notes),
the last design round: the commit marks every row kind that ends its own path, EVA kerbals and
debris included, from the walk the lines read, and is the marker's one writer (1.6); a judged row
reached only from debris starts its own line (3.1); a source-order gate pins the Re-Fly order;
section 12 lists everything carried into the build; the line invariant holds in every cell and
over every fixture. Phase 0 verdicts unchanged, one fork line added (11.10).
First draft 2026-12-03; revised the same day after a clean review (eight blocking problems, section
10) and four owner rulings (1.3). Review before any code.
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
- Changing the recorder or a sidecar. The save gains two additive keys (section 6).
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
| `StampSplitRulesAtCommit`, SplitRules.cs:149 | stamps the current version on a row with none | also sets `SplitPending` when it stamps version 4, on every row it stamps, EVA and debris included (`SplitRuleV4.PendingAtFirstStamp`; 1.6, revision 6) |
| `StampSplitRulesForSave`, SplitRules.cs:167 | stamps the current version on every row with none of an in-flight tree | the same (1.6, revisions 5 and 6) |
| the commit (`TreeCommitService` commit of a tree, the direct commit and the Re-Fly merge; after the stamps, before the pass) | nothing | NEW call: `SplitRuleV4.MarkCommitEnds` marks `SplitCommitEnd` on every pending version-4 row of the committed tree that ends its own path (no successor in `SplitRuleV4.PathSuccessors`, the walk the lines read; not the Old side of a supersede row), EVA kerbals and debris included (3.9, revisions 6 and 8); the one place the marker is written |
| the version copies: `Recording` copy, Recording.cs:1276; the split halves, RecordingOptimizer.cs:1885, CommittedListOptimizer.cs:644 | copy `SplitRuleVersion` | a NEW line beside each copies `SplitPending`; `SplitCommitEnd` goes to the second half only, as the terminal fields do (`SplitAtSection` moves them, RecordingOptimizer.cs:2131-2195), and so does the Re-Fly splitter's TIP (the existing lines stay) |
| `RunOptimizationPass`, CommittedListOptimizer.cs:50-105 | merge + split rounds, spawn stamps, tail trim | an organized version-4 row (1.6) is skipped by every step; the pending rows get the judgment (3.9) first; at the end `SplitRuleV4.ClearPendingAfterPass` clears `SplitPending` and `SplitCommitEnd` on the rows it judged and on the EVA and debris rows its rounds covered |
| `FindSplitCandidatesForOptimizer`, RecordingOptimizer.cs:931-1040 | v2 predicate with the v3 burn map | for a pending v4 row: v2 predicate with no burn map; when it returns `NotABoundary` AND the boundary is in the pass's cut set for the row's line, a version-4 cut. Never an OR |
| `IsSplittableEnvOrBodyBoundary`, RecordingOptimizer.cs:500-505 | v2 for v2 and later | unchanged; takes the row and the section index only (no committed list); the version-4 cut-set test sits in the scan |
| `CanAutoMerge`, RecordingOptimizer.cs:26; `SplitRulesKeepApart` / `WouldSplitRulesCutJoin`, SplitRules.cs:108-134, 620-655 | join view re-run of v2/v3 | NEW version-4 branch calls the pure `SplitRuleV4.MergeRefusal(first, second, cutSet)` (revision 7): refuse when either row is an organized v4 row, when the first of two pending v4 rows carries `SplitCommitEnd` (a join at a commit end), or a join at a UT of the pass's cut set; AND keep the v2 join view (no burn map) |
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
  true). It is set WHEREVER A ROW IS FIRST STAMPED VERSION 4 (revision 5), and only there. A version
  is stamped only on a row that has none (`SplitRuleVersionUnset`), so each row is stamped once, by
  the first of five call sites it meets: `StampSplitRulesAtCommit` at the commit append, the
  Re-Fly provisional and the direct commit (RecordingStore.cs:580, :658, TreeCommitService.cs:43),
  and `StampSplitRulesForSave` at the pending tree save and the active tree save
  (ParsekScenario.Save.cs:472, :873). Both helpers set the flag, on every row they stamp version
  4, EVA kerbals and debris included (`SplitRuleV4.PendingAtFirstStamp`, revision 6): those rows
  are never judged (no line starts on them, 3.6 Exclusions), but the commit's pass must still run
  the version-1 rules on an EVA row and the version-2 environment rules on a debris row once, and
  an unflagged row would read organized and get neither. Revision 4 named the first helper
  only, and that was wrong (review finding 1, verified): every F5, every scene-change save and the
  flight-exit save before a commit at the Space Center stamp the live trees, so at the commit
  `StampSplitRulesAtCommit` returns at SplitRules.cs:151 (`SplitRuleVersion != Unset`) and stamps
  nothing; with the flag only there, most version-4 flights would read organized with no cut. The
  same holds for every recording of a Re-Fly session saved during the session (the provisional is
  stamped and flagged by `AddProvisional`; the others by the save). Nothing else writes a version:
  the codec reads a stored one (RecordingTreeRecordCodec.cs:928), the copy and the split halves
  copy it (and copy the flag beside it), the join views carry one for a read-only check
  (SplitRules.cs:626, SplitRuleV4.cs:755), and the test hook forces one (SplitRules.cs:194). The
  flag rides the save as its key, so a flight saved, loaded and then committed is still pending at
  its commit. A committed row resumed by a later flight keeps its version, so the stamp skips it
  and an organized row gets no flag. The commit's optimization pass organizes every pending row it
  judges (3.9) and clears their flag at its end. Build cell (7.3 step 4, and the gate for step 5):
  a flight's active tree saved through the real save stamp and the codec round trip, loaded,
  committed, and the pass run: the row is pending at the pass, the version-4 cut exists, the flag
  is cleared; the same for a Re-Fly provisional saved during its session and then merged.
  A committed version-4 row WITHOUT the flag is ORGANIZED.
- `SplitCommitEnd` (revision 6; in memory a bool, on disk `splitCommitEnd = True`, written only
  while true): on a pending row, its end was its path's end at the commit that added it. Set at
  each commit, after the stamps and before the pass, by `SplitRuleV4.MarkCommitEnds` on every
  pending version-4 row of the committed tree that ends its own path: no successor in
  `SplitRuleV4.PathSuccessors`, the one walk `BuildLines` also reads (chain step, same-vessel
  child, switch continuation, supersede Old -> New), and not an Old side; for a judged row that
  is exactly the last piece of its line. EVA kerbals and debris are marked too (revision 8,
  review blocking gap of revision 7): no line starts on them, but a later flight is appended
  after one as after any row (5.4), and `MergeRefusal` reads the marker on the row itself, so a
  marker written only on line ends left an EVA or debris pair with neither refusal while today's
  code merges EVA chain pieces (`CanMergeContinuousEvaAtmoSurfaceBoundary`). It is the ONE
  writer: the 5.4 append writes no marker (the old tip carries the one its own commit wrote; if
  that commit's pass ran, the old tip is organized and needs none), and a switch continuation
  across two commits, which is no append, reads the same marker. Cleared with the flag. It is the stored fact a later pass reads a COMMIT END from (3.1, 3.9): two commits with
  no pass between them leave two pending stretches on one line, and nothing else that survives a
  save and load tells where the first one ended. No existing fact is exact. The 5.4 link is "same
  `ChainId`, the next `ChainIndex`" with no branch point, and "a pending piece with a chain
  successor that kept its terminal fields" misses a commit whose line ended with no terminal state
  (the fixture interbody-route's switch parent ffffab0a has none, 5.4), so tier 2 would read
  nothing there and the line would run on through the commit end. A vessel-switch continuation
  arises inside one commit as well as across two, and the switch builder stamps a terminal state
  and orbit on the background origin of an in-commit switch (ParsekFlightSwitchContinuation.cs
  :1217), so neither the branch point nor the terminal fields tell the two apart. The key is an
  additive optional key under the save-format policy
  (`docs/dev/design-save-format-policy.md`: a new optional key needs no format or generation bump,
  no `SaveFormat.cs` step and no golden folder). Its downgrade is the flag's (6.3).
- An organized row is skipped by everything the pass does: merge, split, role re-read, tail trim
  (1.7). `CanAutoMerge` refuses any join that involves one, reading the two rows alone.
- The pass only ADDS boundaries, inside pending rows, deciding from the row's line up to the
  nearest fence (3.2); the past it reads includes organized rows, read-only.
- Nothing removes or moves an organized boundary. The cut set is computed once per line per pass
  and kept in memory for that pass only; no per-boundary key is stored, because nothing after the
  pass can touch the rows.
- A pass clears `SplitPending` only on a row it JUDGED in that pass (revision 4). A row the pass
  skipped keeps the flag, whatever the reason: NotCommitted, superseded, a player loop range, a
  route source, a tree held by a live copy. "The pass reached the row" is never enough. A row a
  Re-Fly supersedes is the one exception: `SupersedeCommit` clears both keys on it, since no pass
  ever judges it again (5.3, revision 7). An EVA or
  debris row has no line to judge: the pass clears its flag when its merge and split rounds
  covered it, under the same skip list (revision 6; before it, both stayed pending forever, review
  note 1). One pure function does both (`SplitRuleV4.ClearPendingAfterPass`), and clears
  `SplitCommitEnd` with the flag; cell
  `Pending_EvaAndDebris_ClearedByThePassThatCoveredThem_NeverLineStarts`.
- A row stays pending only when the commit's pass skipped it: its tree is held by a live copy
  (`HoldLiveCopiesForOptimizer`, TreeCommitService.LiveFlownCopy.cs:93), it is a route source, or
  it is a NotCommitted Re-Fly provisional. The next pass that judges it organizes it, whatever
  triggered that pass (a cold load included).
- The Re-Fly provisional (revision 4). `RecordingStore.AddProvisional` stamps it at the session's
  start (`StampSplitRulesAtCommit`, RecordingStore.cs:658), so it is pending while NotCommitted.
  Passes do run during the session: the ghost-only auto-commit with reason `re-fly-active`
  (ParsekScenario.AutoCommit.cs:430) and a cold load (ParsekScenario.cs:2381); the in-flight commit
  skips its pass while a marker or journal is live (ParsekFlightMergeFlow.cs:980). The split scan
  skips a NotCommitted row (RecordingOptimizer.cs:990-997), so no such pass judges it, and by the
  rule above none clears its flag. It is organized by the first pass after its merge
  (`MergeJournalOrchestrator.RunPostMergeOptimizationPass`, the merge or the finisher), or by the
  next cold load when that pass was skipped. A discarded provisional is removed, flag and all.
- A pending row held by a live copy (revision 4): the player flies the vessel again before any
  pass judged its rows. At that later flight's commit the pending row is judged as it stands, its
  own end being a commit end (3.1), exactly as an organized row would have been at its own
  commit; the later flight is then appended after it (5.4), never folded into it. So a committed
  row is judged on what its commit recorded, whether its pass ran at the commit or later.
- A pending route source stays pending while it is one (the pass never judges a route source); it
  is organized by the first pass after it stops being one, on its rows as they stand.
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

Versions 1 to 3 keep today's behaviour at every site below, with two later exceptions (todo
COMMITTED-ROW-IMMUTABILITY-GAPS, 2026-12-10): a resume of a version 1 to 3 row continues in a new
segment instead of in place, and a merge, trim or split refusal a player setting made on such a row
is kept as a settings hold after the setting is undone (`docs/parsek-flight-recorder-design.md`
14.1).

| Site | What it changes today | Version-4 row |
|---|---|---|
| The optimization pass on a cold load, after every tree commit, after a Re-Fly merge (`RunOptimizationPass`, CommittedListOptimizer.cs:50) | merges and splits chain pieces (new ids), re-reads roles, moves spawn stamps, trims idle tails | organized: skipped entirely; pending: organized once (1.6) |
| The flown-again union (`TreeCommitService.TryUnionFlownAgainCopy`, TreeCommitService.LiveFlownCopy.cs:221; `FindCoveredCommittedOnlySplitPieces` :384; `SplitPieceFoldRefusal`, CommittedListOptimizer.cs:1022; `ReabsorbSplitPieceIntoLiveCopy` :949; `ReindexChain`) and the commit's same-id replace-in-place it leads to (`ReplaceCommittedAt`) | folds committed-only split pieces back into the live recording, replaces the committed copy with the live one | never folds or replaces an organized row; the later flight is appended as new rows (5.4) |
| Re-Fly: `RecordingTreeSplitter.SplitOriginAtRewindUT` (Rewind/RecordingTreeSplitter.cs:428), `SupersedeCommit`, the Re-Fly union (`UnionActiveReFlyTreeIntoCommittedForMerge`), `MergeJournalOrchestrator`, `LoadTimeSweep` (stray `SupersedeTargetId`) | cuts the origin into HEAD and TIP, supersedes TIP, flips merge states | the exception: 5.3 says exactly what may change |
| Load normalization: `EnsureCheckpointSectionsForTopLevelOrbitSegments` (RecordingSidecarStore.cs:2107 at load; RecordingOptimizer.cs:968 in the scan, :1654 and :2327 in the splits) | adds checkpoint sections for top-level orbit segments | runs at the commit's pass before the judgment (3.9); on an organized row a later run must find nothing to add (it is idempotent); the byte-equality cell of 7.3 step 4 pins that |
| The in-flight tree save (`StampSplitRulesForSave`, ParsekScenario.Save.cs:472 and :873) | stamps an unset rule version on the pending and active trees | the first version-4 stamp of most new rows: it sets `SplitPending` too (1.6, revision 5; revision 4 called it "not a committed row; unchanged", which missed that the commit then stamps nothing) |
| The terminal-spawn supersede marks (`MarkSupersededTerminalSpawnsForContinuedSources`, TreeCommitService.SupersedeTerminalSpawn.cs:15; `...ForCommittedContinuations`, :77) | mark an older recording's terminal spawn as superseded when a newer tree continues its vessel | allowed on an organized row: spawn metadata, not the trajectory, boundaries, role or terminal fields. Named in the byte-equality cell's exception list beside the spawn stamp of 5.4 |
| The merge partner take-over (`TakeOverPredictedEndingsOfMergePartners`, TreeCommitService.SupersedeTerminalSpawn.cs:360, called from TreeCommitService.cs:251; owner ruling Q1b) | at a dock or boarding with a vessel of an earlier mission, drops the partner's predicted ending at the merge, ends it Docked or Boarded, sets its explicit end at the merge, re-derives its crew rows | on an organized LINE END (the new tip, or a tip nothing extended): changes the predicted part, the ending and the end only (the boundaries, sections and role stay), and nothing re-judges an organized row, so no cut moves; allowed, named in the byte-equality cell's exception list (a ruled ending change, like Re-Fly's). Never on an old tip a later flight extended: its finder (`FindCommittedPredictedMergePartner`, :460) skips a recording with a child branch point but not one with a chain successor, and the 5.4 append adds no branch point, so an old tip that kept a predicted ending would match. Step 4 adds to the finder a skip of the recordings `SplitRuleV4.IsLinkedOldTip` names (version 4 AND a chain successor); a version 1 to 3 recording is matched exactly as today, so the edit rests on no claim about their chain middles (revision 6, review note 3; cell `LinkedOldTip_OnlyAVersion4PieceWithAChainSuccessor`, and the finder's own cell in step 4, 5.4) |
| The live take-over drop (Q1b at a switch, a restore or a merge with an in-flight leaf: `DropPredictedEndingForLiveTakeover`, ParsekFlight.TreeRestore.cs:2369, called from TreeRestore.cs:461, RecorderSession.cs:399, PostSwitchAutoRecord.cs:1111, SplitBrancher.cs:3418, SwitchContinuation.cs:555 and :1002; the restore's direct `PredictedEndingTakeover.DropPredictedEndingForTakeover`, TreeRestore.cs ~2428) | drops the predicted ending of the vessel the player takes over | acts on the live tree's recording: the copy-on-write clone of a committed tree (TreeRestore.cs ~2425: "The committed copy keeps it until the clone is committed over it") or an in-flight leaf. 5.4 never commits a clone over an organized row (the clone's data up to the commit end is dropped), so the drop never reaches one; the later-flight case of the byte-equality cell (7.3 step 4) pins it. The old tip's own predicted tail is handled by the link (5.4, revision 5) |
| The crew end states (`KerbalsModule.PopulateCrewEndStates` -> `InferCrewEndState`, KerbalsModule.CrewEndStates.cs:997) | derive each crew member's end state from the recording's terminal state | a version-4 old tip that a later flight extended keeps its terminal fields (5.4) and must not read as an ending: it gets what a version-1 to 3 chain middle gets (no terminal: Unknown), never Aboard. Rule and cell in 5.4 |
| The quickload resume trim (`ParsekScenario.TrimForQuickloadResume`) | trims the restored active tree at the resume UT | not a committed row; unchanged |
| The spawn stamp move (`MoveChainSpawnStampsToTip`, RecordingOptimizer.cs:1208) | moves the stamp to the chain tip after a split, heals older saves | organized rows: only when a later flight extends the chain (5.4), as part of the link |
| Vessel names (`VesselNameStore.ApplyAll`, called by the pass) | rewrites `VesselName`, a derived display copy, from the player's name decisions | unchanged: a player decision about the vessel, not the optimizer organizing rows |
| The loop sync index (`PopulateLoopSyncParentIndices`, CommittedListOptimizer.cs:1104) | a runtime index on debris rows (not saved) | unchanged: a runtime index, not a row's trajectory or boundaries (debris rows are stamped version 4 and flagged, never judged, 1.6) |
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

- LINE: one vessel's history in its tree, in time order: its optimizer chain pieces (`ChainId`,
  `ChainIndex`), the same vessel across a branch point that leaves the line open
  (`RecordingTree.IsVesselLineEnd` false: the same-pid child, a `ParentContinues` breakup), and a
  switch continuation, also one hung on a chain head rather than on the chain's tip (revision 4:
  in interbody-route the `VesselSwitchContinuation` branch point sits on the chain head, whose
  successor is a chain step; the continuation is read after the chain's tip when the tip has no
  successor and the child starts at or after the tip's end). A dock or a board ends the line's
  forward walk (the merged leg is another vessel). A piece named as `OldRecordingId` by any
  supersede row is NOT on the line (the TIP of a Re-Fly and everything else on the Old side): the
  walk passes over it to the row's New side. So after a Re-Fly the line is HEAD, then the fork and
  what follows the fork. The pieces are read from the committed list the optimizer is handed plus
  the supersede rows, never from the ERS caches. 5.3 has the real HEAD shape. LINE STARTS
  (revision 8): a row is reached when a predecessor lies on a line. A judged row does; an EVA or
  debris row only when it is reached itself (no line starts on one); an Old side never does (the
  walk passes over it). A judged row nothing on a line reaches starts a line, and a fork that
  several Old sides resolve to starts one line. THE LINE INVARIANT: no judged row lies on two
  lines, every judged row that is not an Old side lies on exactly one, and no Old side lies on a
  line (a row on two lines is judged twice in one pass against one cut set; a judged row on none
  is never judged and stays pending forever). Three shapes broke it before revision 8: a debris
  piece past its lifetime continued as a plain segment
  (`SwitchSegmentBuilder.InheritDebrisIdentityFromParent`) left the segment on no line; with
  only judged predecessors counted, a vessel whose continuation is debris, continued again as a
  plain segment, put the segment on two lines (the confirm review's probe `lines=vv,vd,vs | vs`);
  and a Re-Fly that superseded a whole chain (both pieces Old sides naming one fork, the fixture
  refly-autopilot-recorded) left the fork on no line, counted as reached from the line's head, an
  Old side. Cells `BuildLines_AJudgedRowReachedOnlyFromDebris_StartsItsOwnLine`,
  `BuildLines_ARowAfterDebrisOnALine_StaysOnThatLineOnly`,
  `BuildLines_AForkThatSupersededTheWholeChain_StartsTheLineOnce`; every judgment cell builds its
  lines through the invariant (`CheckedLines`), and `Phase0_LineInvariant_EveryJudgedRowOnExactlyOneLine`
  asserts it over every fixture (11.10).
  Relation to `EffectiveState.EffectiveTipRecordingId` (EffectiveState.cs:176-306; revision 4
  decision): version 4 keeps its own walk and does not call it. The effective walk answers one
  question, the slot's tip: it jumps to the chain's tip, follows only the tip's child branch point
  (switch continuation, its own EVA, a same-vessel Board, owner ruling 2026-09-27), then the
  supersede hop, logs each hop and returns one id read from `RecordingStore`'s statics. The line
  needs every piece in order with its flags, the supersede resolution at every piece, a stop at
  Board and at an EVA (the kerbal is not the vessel), and only the list the pass was handed. The
  two agree on the hop predicates they share (chain step, same-pid continuation, switch
  continuation, supersede Old -> New); step 3 of 7.3 adds a cell that runs both on every fixture
  tree and requires the line's last piece to be the effective tip wherever no Board or EVA hop is
  taken, with the case below listed by tree id until it is settled. The one fixture where they
  differ today is the chain-head switch continuation above:
  the effective walk jumps to the tip, whose child branch point is a decouple, and misses the
  continuation (filed for the effective walk's owner as an open question, 8.2). No ERS allowlist
  entry is needed: `SplitRuleV4*.cs` names neither `CommittedRecordings` nor `Ledger`, and the
  wired call will sit in `CommittedListOptimizer.cs`, already allowlisted
  (`scripts/ers-els-audit-allowlist.txt`).
- FENCE: an instant on the line after which the future may not be read by a decision before it.
  Six kinds (the commit end and the organized end since revision 5, the teleport since 2026-12-09):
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
  - the start of a fork (the New side of a supersede row on this line). A fork fence that starts
    within 2 s after a split fence of the line (the latest such) starts AT that separation and
    carries its snapshots for tier 5 (revision 3): production writes a breakup's rewind point
    0.5 s after the split (`CrashCoalescer.DefaultCoalesceWindow`), an undock's at the split;
  A branch point counts for the line when its parent is a piece of the line OR the Old side of one
  of the line's forks at or before that fork's start (revision 3): the splitter re-parents a branch
  point at or after the cut to TIP (`SplitParentLinks.BelongsToTail`, 1e-4 s), so a separation at
  the rewind instant hangs off the Old side, and it is still the past the fork shares with it. A
  child that a supersede row replaced by a piece of the line is the line's continuation there (its
  id is resolved through the supersede rows), and its own snapshot is the one read. The fences at
  one instant (within 0.05 s) are one CLUSTER, read as a set (revision 4; revision 3 ordered them
  Split, Undock, Fork, CommittedEnd and read only the adjacent one, so on the production Re-Fly
  line the committed end stood between the fork and its first coast and hid the separation's
  snapshot; revision 5 keeps the order with OrganizedEnd last). No tier depends on the order inside a cluster; a cell judges the same line with the
  order reversed and requires the same verdicts;
  - a COMMIT END (revision 5; revision 4's "committed end"): the line's end at a past commit whose
    rows this line holds, one per such commit, so a line can hold several (the rows of two commits
    no pass judged: an in-flight commit skips its pass while a Re-Fly marker or merge journal is
    live, ParsekFlightMergeFlow.cs:973-987, and the ship is flown again before any pass runs; a
    pending row a live copy held, 1.6). The input is the LIST of commit ends (`LineInput.CommitEnds`),
    derived from the stored commit marker by `SplitRuleV4.LoadCommitFacts` (3.9 step 2, revision 6).
    THE LINE READS EACH COMMIT END AS ITS COMMIT DID: for everything before it, the coast that runs
    into it reads the terminal tier of the piece that ends there, when that piece's end read as a
    line end at its commit (no branch point there, or the switch continuation the later flight
    hung on it), checked only against the burns and flown sections before it; a maneuver that ends
    there reads its after-side the same way; the stay test of 3.6 G2a reads it as the line's end;
    spacing reads it as the line's end (no interior-boundary exemption: a cut exactly at a commit
    end is dropped, as the commit dropped it at its line end; the rows are the same either way,
    because the append boundary is there); the version-2 row boundaries between two commit ends
    are read on the view of the later one's commit (the pieces that end at or before it), those
    after the last on the whole view. A commit end reads as a line end ONLY when no split, undock
    or fork OF THE COMMIT'S OWN ROWS stands in its cluster: where one does, the commit read that
    fence there (a line that ended at a split read the split), and so does the line now (review
    answer 2b). A fence is the commit's own when the recording it was recorded on started before
    the commit end (`Fence.RecordedFromUT`: for a split or an undock the earliest start of its
    branch point's parents, for a fork the fork's own start). A later flight's split, undock or
    fork within 0.05 s of the commit end was recorded on the later flight's recording, which
    starts at the commit end (5.4 moves every reference after the commit end to the new
    recording; a switch continuation's child starts at or after it), so it is not one the commit
    saw: every reading from before the commit end drops it from the cluster (`CommitsOwn`: the
    terminal tier, the after-side of a maneuver, the stay test and the snapshot tier), and
    commit 1's reading stays the one taken right after commit 1 (revision 6, review note 2;
    cells `CommitEnds_ALaterFlightsSplitAtTheCommitEnd_LeavesCommit1sReadingUnchanged` and
    `CommitEnds_AnUndockOrAForkAlone_OfTheCommitsRows_IsReadNotTheLineEnd`, one case each for a
    split, an undock and a fork alone). A reading from after the commit end sees the whole
    cluster;
  - an ORGANIZED END (revision 5): where the organized rows of the line end and its pending rows
    begin (`LineInput.OrganizedUntilUT`, a separate input). Before it the maneuvers are not judged:
    their cuts are the prior cuts (3.6). The organized end reads nothing; it is a decision
    boundary and a row boundary. For a line a later flight extends it coincides with that commit's
    end; for a Re-Fly it is HEAD's end, the fork's start, which is NOT a commit end: the commit that
    organized HEAD saw the separation there, not a line end (so the fork's first coast and HEAD's
    last maneuver read the separation's snapshot, as the whole line does).
    After either kind the line reads as after any fence.
  - a TELEPORT (amendment 2026-12-09, todo CHEAT-TELEPORT-ONRAILS-CROSSBODY-SPLIT-V4, owner choice
    "Fix it with a teleport marker"): a `SegmentEventType.CrossBodyTeleport` segment event on any
    piece of the line (`SplitRuleV4.TeleportFences`, one fence per marker instant, read whatever
    `Options.IgnoreFences` says because it is recorded data, not a tree decision boundary; Verbose
    `[SplitRuleV4] Teleport fence:` per fence). The recorder writes the marker on every recorded
    teleport of the active vessel to another body (`CrossBodyTeleportMarker`,
    `FlightRecorder.CheatTeleport.cs`: a stock `FlightGlobals.SetShipOrbit*` call outside the
    teleport test mode's player scope, in practice another mod's), on rails and off. A Real Spawn
    Control placement never writes it: `TimeJumpPlacement.EvaluateGates` refuses a body change
    at the click, and the placement hands the recorder the reference body it has already set on
    the orbit as the old body, so no body change reaches the recorder. A teleport
    spans no flown time, so its body change has exactly the shape of an on-rails SOI change and
    nothing else in the data tells them apart; the seam section the off-rails outcome writes is
    read by the version-1 / 2 boundary predicate only. Read as a fence, the body change is not an
    SOI event of either coast beside it (no `ApplySoiEvents` reach, no excluded-parent encounter),
    and no tier reads across it, so a burn before a teleport is judged on its own coasts and is
    never a transfer the vessel did not fly. The fence reads nothing and carries no snapshot;
    `FenceKind.Teleport` sorts last at one instant, so the order of every existing cluster is
    unchanged. No recording made before the marker carries one, so no committed row's judgment
    moves (the row pins `SplitRulePins/rows-v4.txt` and every fixture cell unchanged); versions 1
    to 3 never read it (cell `OptimizerBurnCutsTests.CrossBodyTeleportMarker_DoesNotChangeVersion3`).
    A new fence kind inside version 4 does not breach "a rule change is a new version": it acts
    only on a marker no earlier build wrote, so the judgment of every existing recording is
    byte-identical (and version 4 was not yet released when the kind was added).
    Cells: `SplitRuleV4JudgmentTests.Teleport.cs`.
  A fence is a decision boundary, not a row boundary: the line's recording may continue through it.
- BURN: a run of physics-frame `ExoPropulsive` sections on one body, engine-off gaps up to 10 s
  merged, firings under 0.5 s dropped as taps (version 4's own copies of the run builder and the
  analyzer's tap filter). A fence inside an engine-off gap ends the run there: the gap merge never
  crosses a fence (revision 3; MANEUVER below already says a maneuver never spans one, and a burn
  merged across a fence would carry the post-fence firing's start back before the fence). Predicted sections (`TrackSectionSource.Predicted`) and predicted orbit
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
     fence) or at a commit end that reads as a line end (the piece that ends there, FENCE above;
     revisions 4 and 5), under the checks of 5.1;
  3. held altitude: a physics coast whose altitude holds (version 4's own copy of the Profile's
     Inferred tier, MissionPhaseAnalyzer.Facts.cs:511-535 at the time of the copy). A section a
     fence cuts is CLIPPED at the fence on both sides, and so is the last section before a fork
     (HEAD's, whose stored extremes `RecordingOptimizer.SplitAtUT` copies from the whole
     straddling section to both halves, RecordingOptimizer.cs:2584-2607); a clipped section is
     read from its own samples inside its span, never from its stored extremes, and its
     checkpoints that start at or after the clip are not read (revision 4);
  4. structural (only when no fence stands between the coast and the floor): a floor exit at the
     coast's start reads falling; a floor entry at its end reads
     falling; a coast that did not go around and ends on the ground with no exit back to space
     reads falling, whatever its elements say ((iv) of 4.8.3); a maneuver whose previous item is a
     floor span with no coast between (a burn that starts while leaving the atmosphere) reads
     Before = falling, as version 3 does (BurnCuts.cs:651-660);
  5. snapshot at a fence: when a fence cluster that bounds the coast (at its start, then at its
     end; revision 4: the fork's first coast reads the separation the fork starts at, on the whole
     line and on the Re-Fly line alike) holds a fence of the split kind, or a fork fence that starts
     at a separation (FENCE above; revision 3), the ORBIT node of the ghost
     snapshot taken at the split, of the line's own continuation when the line changes recording
     there (the continuation read through the supersede rows: a superseded child's own snapshot),
     else of the other non-debris vessel that starts there (the vessel the line released, whose
     state at the separation is the line's own), when its epoch lies within 2 s of the split (not
     of the fork's start) and its `sit` is ORBITING, SUB_ORBITAL or ESCAPING (2.1). An undock that
     also releases a non-debris vessel is a split for this tier; a plain undock and a fork that
     starts at no separation carry no snapshot.
  The measured tier of 4.8.1 is in this set (built 2026-12-05, a frozen copy in
  `Recording/SplitRuleV4.Measured.cs`). It is read after the terminal orbit and before the
  held altitude; it has no orientation, so it cannot run the encounter test, and its coasts reach a
  child only by an SOI change (reading adopted in revision 3). Recorded point velocities are never
  read.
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
  FOUND 2026-12-28: the code compares the name alone (`SplitRuleV4.BodyOf`), so a rescaled Kerbin is
  read with stock numbers. Version 4 stays as it is; version 5 closes it for new flights (section 13).
- WENT AROUND: the coast alone counts 0.75 revolutions or more (4.8.3).
- KIND of a coast, five values: F falling (bound, periapsis in the air or under the surface); O in
  orbit (bound, clear, reaches nothing); R reaching (bound, clear, reaches a child or the parent);
  E escaping (periapsis clear); EF escaping aimed at the ground (periapsis in the air or under the
  surface). Unknown when no evidence decides. A coast entered from the parent's SOI (an SOI change
  down into this body) with no other evidence reads escaping with an unknown periapsis (EAny), not
  E and not EF (reading adopted in revision 3).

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
of the line shares). ONE EXCEPTION (revision 3; every arriving candidate since the owner ruling
of 2026-12-04): the stay test of an arriving candidate under variant A (3.6 G2a) reads forward
from M over the same body's coasts and the maneuvers that keep the path
bound, up to the next fence, floor, SOI change, unknown side, or the line's end. It never crosses
a fence; a commit end counts as the line's end, as it did for the commit that ended there
(revision 4; revision 3 read it as a fence that ends the stay unreal, so the same return committed
in two sessions was held by G2a while the first commit alone cut it), unless a split, an undock or
a fork stands at the same instant (revision 5: the commit read that fence there). Its cut is decided at the
instant the stay became real (counted in the decision delay). This is the formal form of "no
hindsight": a later choice of the player (the
next burn) never decides an earlier cut. The decision is made once, at the commit (1.3); a fact
that arrives later is never read for it (1.7).

THE FENCE RULE: a fence breaks every maneuver and every coast (3.1). When the evidence before the
fence (tiers 1 to 5) does not decide the kind, there is no cut, even when the evidence after it
would.

THE CANONICAL READING (revision 4): a committed row is judged on what its commit saw. Four readings
of one line are named, because the gates compare them:

- A, the commit alone: the line as it stood at the commit, ending at its commit end.
- B, production: A's line continued by the later flight, the past commits' ends as commit ends, the
  organized rows' cuts handed to the judgment as prior cuts (`PriorCuts`: they keep the arrival
  context and the legs of 3.4 and are spacing boundaries) and the organized end where those rows
  stop (`OrganizedUntilUT`); the maneuvers before the organized end are not judged again. B is the
  belt production wears, and no gate depends on it.
- B', the gate: the same continued line with the commit ends and nothing else (no organized end, no
  prior cuts), every maneuver judged. B' == A is the property: reading each commit end as the commit
  read its line end (FENCE, tier 2, the stay test, spacing) makes the judgment before it the one
  the commit made, without being told. With two or more commit ends (revision 5), the judgment
  between two of them equals the later commit judged alone.
- C, one session: the same flight with no commit in the middle, one line, no commit end.

ONE SESSION AGAINST TWO. A and B' are equal; C can differ, and that is accepted: C reads a line
that continues where A's ended, so the coast that ran into A's end has no terminal orbit and no
stay to the line's end. The rows a player gets depend on whether he committed in the middle; each
commit's rows are the ones its own flight justified. Measured (11.6): on the synthetic two-session
shape A and B' cut the insertion at 310 by the terminal tier, C reads it unknown-side and makes no
cut; on the fixtures one switch join exists (interbody-route, the chain-head continuation of 3.1)
and A, B' and C keep the same cut set, while C reads one more verdict (the later session's
evidence decides an A2 Duna capture that G3 then holds; A and B' read it unknown-side).

TRUNCATION PROPERTY, pinned as a test (7.3 step 3): for every fence f on a line, the kept cuts
before f on the whole line equal the kept cuts before f on the line a Re-Fly from f leaves (5.3:
HEAD built by `RecordingTreeSplitter.SplitOriginAtRewindUT` on that fixture, not a hand
truncation) READ AS PRODUCTION READS IT: HEAD organized, its cuts the prior cuts, the organized end
at the fork's start (revision 4; revision 3 compared a HEAD left pending, a reading no production
path produces; revision 5: HEAD's end is the organized end, not a commit end). It includes the synthetic shape of a maneuver that spans f (a burn ending 30 s
before a staging and one starting 40 s after it: two maneuvers on the whole line, the first one
alone on the truncated line, same verdict) and of a burn that f splits. Organized rows are never
judged again, so this property is not what keeps HEAD's rows still (immutability does); it is what
makes HEAD's rows the rows the line would have had if the flight had ended at f, so the fork's
rows join them the way a first flight's rows would.

The comparison runs at the rewind instant of the fence and 0.5 s after it (the coalescer's rewind
point, snapped to the first sample at or after it, since `SplitAtUT` interpolates a boundary sample
through a Unity call the headless host cannot run). THE GATE (revision 5) is the column that does
not lean on the prior cuts: where the fork repeats the origin's flight (fork=same, 54 runs), the
verdicts from the organized end on are equal on 51 (11.7), and the 3 others are named and accepted:
one shape in interbody-route-recorded (an L1 under 45 s after the Re-Fly cut, at 6625997.2 at the
rewind instant and 0.5 s after it, and at 6655243.0 0.5 s after it), which the whole line keeps
and the Re-Fly line drops by spacing, because there the Re-Fly cut is a real row boundary (HEAD
ends there). Any other difference fails the gate. (Since 2026-12-24 the sweep reads 94 such runs, 90 equal, and
a fourth accepted one of the same shape: minmus-dock-ship-recorded, a burn 2 s after the Re-Fly cut
at 455.0. A maneuver that ends with the fork itself is left out: the piece after it, which only the
whole line has, decides it.) The kept cut set at or before the organized end
(108 of 108) is printed as a sanity line only: it is circular, because the prior cuts handed in
are the whole line's own (review finding 3: with the fence cluster read only from the adjacent
fence it still printed 108 of 108, while the gate column fell to 34 of 54). That is the weakest true property: THE KEPT CUT SET BEFORE EVERY FENCE IS EQUAL; AFTER
IT, A CUT MAY BE REFUSED BY A ROW-SHAPE RULE (spacing, halves) THAT READS A ROW BOUNDARY THE RE-FLY
MADE. The row-shape rules read the rows as they are; no kind decision reads past f. The old
reading (HEAD pending, no prior cuts, no organized end) is still reported beside it, not gated.

A line that a later flight of the same ship continues (a flight appended to a committed tree, a
switch continuation) never changes any row before its commit end: those rows are organized, the
end is a fence, and only the new span is judged (R-LATER).

THE VERSION-2 VIEW (revision 5). The version-2 cut set, which spaces candidates, is read per commit:
between two commit ends on the view of the later commit's pieces, after the last on the whole view
(the later flight can turn the end of a commit into a graze, and then the whole view has no cut
where the commit had one; cell `CommitView_TheVersion2CutsBeforeACommitEnd_AreTheCommitsOwn`). The
version-2 agreement of a candidate (3.6: refused unless `NotABoundary`) reads the whole view: that
answer depends only on the two sections at the cut (seam flags, raw classes, bodies; the view is
stamped version 2, so no burn map, and a brief touchdown is caught before the effective classes are
compared), and before a commit end both views hold the same two sections. Revision 4 read it per
commit (`ViewAt`); no input could change that answer, so no cell could guard it (review gap), and
it is gone.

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
| Return from the Mun, braking burn, then the orbit is kept | A6 (3.4): the past says the line arrived by SOI change; the burn's own coast says bound and clear and the burn is large. Under variant A, G2a does not hold it when the stay is real (3.6, revision 3), nor any other arriving candidate with a real stay (owner ruling 2026-12-04) |
| Rendezvous approach (phasing, approach burns, dock) | same-kind maneuvers: no cut. Knowing that a dock follows is hindsight (3.5) |
| Insertion burn, then a payload released 1 s later (a fence), no stored orbit before it | the snapshot at the separation (tier 5) decides; with no usable snapshot, no cut |
| A stage separates in the middle of the departure burn | the fence splits the burn into two maneuvers; the part before is judged with the snapshot (often O -> O), the part after gets the L1 cut at its start, which is the first firing after the separation (the engine-off gap around the staging is no burn, BURN in 3.1). Revision 3 keeps this: a cut at the burn's real start would need the coast after the separation, which no decision before the fence may read. Cost: 2 Orbit > Transfer edges of interbody-route (11.5) |
| Circularize, commit while still in physics, fly the vessel again, burn within minutes | at the commit the terminal orbit decides the insertion (A1, cut); the rows are organized. The later flight is appended (5.4); its burn is a new maneuver after the commit end |

### 3.3 Not candidates

- A maneuver whose Before or After kind is unknown, and O, R or F -> escaping with an unknown
  periapsis (EAny) (`unknown-periapsis-after`; reading adopted in revision 3, 0 in the fixtures).
  As a Before kind, EAny counts as escaping in the table of 3.4 (the "E or EF" rows).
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
  axis changes by more than 25 %. The candidate is 4.8.3 (ii)'s arrival maneuver without the "stay
  is real" test; under variant A that test is G2a's release (3.6, revision 3), read up to the next
  fence. Under variant W no stay test runs, and a candidate whose stay is not real is a cut inside
  the return leg.
- A4 needs an ascent behind it (the line's last floor exit, no arriving cut since): a falling path
  pushed straight onto a reaching or escaping one; F -> R after an ascent is A4, not A1 (reading
  adopted in revision 3).
- Order of the rows of the table: R -> R that is not a correction is L1, and A6 is tested only on
  what L1 leaves (reading adopted in revision 3).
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
  cut, EXCEPT an ARRIVING candidate (A1, A2, A3, A4, A6) whose stay is real (owner ruling
  2026-12-04, below; revision 3 released A6 only). THE STAY IS REAL (the Profile's 4.8.3 (ii),
  read only up to the next fence): read forward from M's end over the coasts on M's body and over
  the maneuvers whose coast after is O or R; real when those coasts add up to 0.75 revolutions, or
  the stretch reaches the line's end or a commit end with no split, undock or fork beside it (a dock
  ends a line; revisions 4 and 5 for the commit end, 3.2), or it ends at a maneuver whose coast after falls or escapes (F, E, EF, EAny:
  the ship took one more burn to leave the orbit); not real when it first meets another fence, a
  floor span, an SOI change, or a maneuver with an unknown side. The cut is decided at the instant
  the stay became real (3.2's one exception). Revision 2 held every A6 under A, so the return-home
  braking burn the owner ruled a Capture burn was never cut under the default variant (11.3 item 2).
  OWNER RULING 2026-12-04 (decision card, "YES, at every such braking burn"): leaving a moon and
  braking into an orbit the ship then keeps starts a new row everywhere, not only at home. G2a exists
  to keep a sibling trip's aim steps whole; a braking burn into a real stay is not an aim step.
  The release is the rule; the measurement keeps a test-only switch
  (`Options.ReleaseArrivalsWithARealStay`, false = revision 3) only to report what the ruling moves.
  G2a still holds: every leaving rule (L1 aim steps, L2 into a kept path); an arriving candidate
  whose stay ends at a fence before it goes around, or at an SOI change (an aim step of a sibling
  leg that leaves for C2), or at a floor. A released candidate still meets G3 and the row-shape
  rules. Cells: kept by the line's end, by going around before a later fence, by a deorbit burn
  after it (all cut); an A2 capture into a kept orbit after arriving from a child released by the
  switch on and held by G2a with it off; held at a fence before going around, at an SOI change; a
  second braking pass after a kept first is no candidate (the arrival context ended); braking that
  still falls is no arrival maneuver (L2 or nothing). Measured on the fixtures (11.6): the ruling
  moves no kept cut on any of the 177 lines; its one fixture candidate, the A2 Duna capture of
  duna-one at 70960683.3, is released from G2a and held by G3 (arrived at Duna from Kerbin), so G2a
  holds 0 and G3 29.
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
  An edge between two chain pieces of a pending row is no row boundary either (the pass may merge
  it; reading adopted in revision 3). Every fork start is a row boundary like any other (revision
  4 removes revision 3's rule that counted the Re-Fly cut only for the maneuvers after it: that
  rule served only a reading in which HEAD is judged again, which no production path does). A
  candidate whose cut coincides (within 1 ms) with an interior boundary of the line is not spaced
  against that boundary: it is the same row boundary, not a second one (revision 4; a cut at a
  piece edge, `AtPieceEdge`). Not a commit end (revision 5): a cut exactly at a commit end is
  spaced against it, as A spaced it against its line end (cell
  `CommitEnds_ABurnThatEndsAtTheCommitEnd_ReadsTheTerminal_AndIsSpacedAsTheLineEnd`). Order: those boundaries first, then the candidates in UT order.
  Measured: 7 candidates dropped (11.6).
- Organized maneuvers (production reading, 3.2). A maneuver that starts before the organized end is
  not judged again; it reads "organized", and the prior cuts the organized rows hold keep the arrival
  context and the legs (3.4). Each prior cut belongs to one maneuver only: a leaving cut (L1, L2,
  L4) to the maneuver it starts, an arriving cut to the one it ends (revision 4; without it the
  maneuver before a separation and the one after it could both claim one cut, and the leaving cut
  at a Re-Fly cut was given to HEAD's last maneuver).
- Version-2 agreement. A candidate at a boundary the version-2 join view does not call
  `NotABoundary` is not kept (the AND of 1.5); the whole view answers as a commit's own would
  (3.2, THE VERSION-2 VIEW, revision 5).
- Halves. `CanAutoSplitIgnoringGhostTriggers` (RecordingOptimizer.cs:257; 5 s halves, payload on
  both sides) still applies at the scan. With 45 s spacing a refusal can only come from the payload
  test; such a candidate is dropped and logged. Measured: 0. A cut at a piece edge needs no halves
  test (it moves no data). Revision 3's rule that tested a cut on HEAD joined with its Old side is
  removed (revision 4): HEAD is organized and never cut again, so the rule served only the
  measurement's pending-HEAD reading.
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
`injection`, `aerobraking` and the version-2 pass roles), so no new role string reaches a save. The
one new `SplitBoundaryReason` member, `ManeuverCut`, is in-memory only. A candidate that is not cut
carries its reason as text on the judgment (for example `correction`, `halves`,
`short-row near <UT>`, `fence-place`).

### 3.9 The commit's pass for version-4 rows: judgment, scan, merge, cost

At the start of `RunOptimizationPass`, before the merge and split rounds, the JUDGMENT runs for
every line that has a pending version-4 row (and that no live copy holds):

1. Normalize every pending piece of the line first (`EnsureCheckpointSectionsForTopLevelOrbitSegments`,
   which the scan does per row at RecordingOptimizer.cs:968; a piece not yet normalized shows fewer
   section boundaries and stored orbits).
2. Build the maneuvers and coasts of the whole line (3.1): organized rows read as past, the
   past commits' ends as commit ends and the organized end between organized and pending rows as
   fences (3.1, revision 5). Both come from stored facts only, so a pass after any number of saves
   and loads reads what a pass right after the commits would (revision 6): ONE pure function,
   `SplitRuleV4.LoadCommitFacts(line)`, over the line's recordings:
   - the commit ends are the ends of the line's pending version-4 pieces that carry
     `SplitCommitEnd`, except the line's last piece (its end is the line's end). The marker is
     written at each commit by `SplitRuleV4.MarkCommitEnds` on every pending version-4 row that
     ends its own path (1.5, 1.6; for a judged row, the last piece of its line), so a piece carries
     it exactly when its end was a line end at a commit that no pass has organized yet. After a 5.4 link drops the old tip's
     predicted part, its end is its last flown instant, where the later flight starts, and that
     is the commit end read;
   - the organized end is the end of the last piece that is not pending and comes before a
     pending piece (NaN when none): a pass judges a whole line, so a line's pending pieces follow
     its organized ones. For a later flight that is the old tip's end; for a Re-Fly, HEAD's end;
   - the prior cuts stay empty (the measurement reports organized maneuvers from them; the pass
     never decides one).
   Cell `StoredCommitFacts_TwoCommitsNoPass_ThroughTheCodec_Commit1ReadsAsRightAfterCommit1`: two
   commits with no pass between them, the rows through the real codecs (`RecordingTree.Save` /
   `Load` and the trajectory text codec), the commit ends derived from the loaded rows alone;
   commit 1's verdicts equal those taken right after commit 1, and differ from the reading with
   the commit end lost.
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

The merge guard (revision 7). `CanAutoMerge`'s version-4 branch (new code) calls ONE pure
predicate, `SplitRuleV4.MergeRefusal(first, second, cutSet)`, which reads the two rows and the
pass's cut set alone and refuses, in order:

- "organized": either row is a version-4 row without `SplitPending`;
- "commit-end": `first` carries `SplitCommitEnd`, so the join would be at a commit end and put a
  later commit's flight inside an earlier commit's row (1.6, 5.4);
- "cut-set": the join is at a UT of the line's version-4 cut set.

It keeps the v2 join view (`WouldSplitRulesCutJoin` without a burn map) for the version-2 part,
and different versions or roles are refused already (`SplitRulesKeepApart`). Revision 6 refused
only the cut set and the version-2 view, and a commit end is neither: a later flight that coasts
on from the commit end leaves it a fixed boundary only (the review's probe on the stored-facts
cell: `ce=340 kept= fixed=0,5410,340,150`), and no other check of today's `CanAutoMerge` refuses
the join (same chain, consecutive, no child branch point, one phase, version and role, no
trigger, loop or group difference), so the merge round could have glued commit 2's row onto
commit 1's. Which rule holds when:

- from a commit to the end of the pass that judges its line, the rows are pending and the marker
  stands on the earlier commit's last row: "commit-end". The pass clears the marker only after its
  merge and split rounds (3.9, the end of the pass), so no round of that pass sees it gone;
- after that pass, on every later pass and every cold load, both rows are organized, a stored
  fact (version 4 with no `splitPending` key): "organized". A commit whose pass ran before the
  later flight was appended is the same: its rows are organized, the appended row pending;
- a pass judges a whole line, so a line never holds an organized row after a pending one that
  the guard would have to read differently. The predicate still checks the second row too: that
  half is unreachable today and errs toward refusing, so it stays (revision 8, one comment line
  in the code). Losing the keys (6.3) makes the rows organized, which refuses too;
- the same holds for EVA kerbals and debris (revision 8): the EVA or debris row is marked by its
  own commit when it ends its path (1.6), so a later walk or a later stretch of the same debris
  piece appended after it is refused "commit-end" until the pass that covers both, and
  "organized" after it, although no line ever starts on either row.

Cell `MergeGuard_TwoCommitsCoastingAcrossTheCommitEnd_RefusedAfterCommit2_AfterAPass_AndAfterALoad`:
commit 1 ends coasting, commit 2 appended at the commit end coasts on (the commit end is not in
the cut set); the join is refused "commit-end" right after commit 2, "organized" after the pass
that judged both, and "organized" after that pass plus a save and a load through the real codecs;
inside one pending commit only a cut-set join is refused. Revision 8 cell
`MergeGuard_ARowFlownAgainAcrossTheCommitEnd_EveryRowKind_RefusedAtTheCommitEndOnly` (an EVA
kerbal, a debris row, a vessel): commit 1's tip, held by a live copy so no pass ran, is marked by
its commit; commit 2 appends two pieces of one later flight; right after commit 2 and through a
save and a load the join at the commit end is refused "commit-end" and the join between the later
flight's own pieces is not refused (a join AT the commit end is told from one after it, review
note 1); after the pass and after the pass plus a save and a load, "organized".

Fixed point and bound. Round 1 makes every cut of the cut set (one split per recording per scan,
scans until no candidate, ruling Q19); merges refuse joins across it; round 2 changes nothing for
the version-4 part. Every entry sits on a distinct section boundary, so the split loop stays inside
`ComputeSplitSafetyBound` (CommittedListOptimizer.cs:491). A cell forced to version 4 with a
correction cut inside a time-jump window (the placement moves it) proves the rounds settle and that
a second pass, which finds no pending row, changes nothing (7.3 step 4).

The end of the pass: the spawn stamp move, the tail trim and the role assignment run on the pending
rows as today; then `SplitRuleV4.ClearPendingAfterPass` clears `SplitPending` and `SplitCommitEnd`
on every pending row the pass JUDGED and on every pending EVA or debris row its rounds covered, and
those rows are organized; a row the pass skipped keeps both (1.6, revisions 4 and 6).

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
  `SupersedeCommit` also clears `SplitPending` and `SplitCommitEnd` on every row it supersedes
  (`SplitRuleV4.ClearOnSupersede`, revision 7, review note 4): a superseded row is never on a line
  again and the pass skips it, so nothing else would clear the marker the split moved to TIP;
- the FORK is new: new rows, stamped version 4 and pending (`StampSplitRulesAtCommit` on the Re-Fly
  provisional, RecordingStore.cs:658), organized by the pass right after the Re-Fly merge.

HEAD keeps every boundary it had; apart from the one `SplitAtUT` cut it is untouched. The shape the
cut leaves:

- HEAD is the origin's first half. It ends at cutUT, with NO `ChildBranchPointId` (moved to TIP,
  :801-817) and no terminal fields (`SplitAtSection` moves them to the second half,
  RecordingOptimizer.cs:2131-2190). Between HEAD's end and the fork's start lies at most a
  time-jump window, which holds no burn. HEAD is organized (the cut copies the flag state to both
  halves, and the origin is organized when the splitter runs). WHY THE ORIGIN IS ORGANIZED THEN
  (revision 7, review note 1, verified in code): the Re-Fly merge is `MergeDialog`'s merge, which
  commits the tree, runs `CommittedListOptimizer.RunOptimizationPass` (MergeDialog.Commit.cs:140),
  and only then calls `TryCommitReFlySupersede` (:157), whose journal runs the split
  (`MergeJournalOrchestrator.RunMerge`, the Split phase at :266); `RunMerge` has no other
  production caller, and the load-time finisher resumes a journal that was begun after that pass.
  That pass sees no supersede row yet, so it builds the origin's line as its own commit left it
  and organizes it, whatever kept it pending before (a live copy since committed, an earlier
  skipped pass): the origin is judged
  on its own commit's line. THE RESIDUAL CASE: that pass skipped the origin's line (a route
  source, a live copy still held, such as the saved pending tree of an active-tree restore). Then
  HEAD would stay pending with no marker, and `LoadCommitFacts` would give the fork's line
  neither an organized end nor a commit end at HEAD's end, so HEAD would be judged again with the
  fork, a line its commit never saw (R4's old reading, 11.6: 77 of 108 equal). Instead the
  splitter organizes HEAD as it stands (`SplitRuleV4.OrganizeHeadAtSplit`: flag and marker
  cleared; HEAD is the origin's own object, so a marker the split copied to TIP without moving it
  would otherwise stay on HEAD and in the save, review note 2 of revision 7, asserted in the cell):
  HEAD keeps the rows it had, uncut, and the fork's line reads HEAD's end as its
  organized end. Fewer rows, never a reading the commit did not have. Cell
  `ReFlyHead_OrganizedBeforeTheSplit_OrAtTheSplit_AndTheSupersededTipCleared`.
- TIP keeps HEAD's `ChainId` (:777), gets `SupersedeTargetId = null` (:799) and is the Old side of
  the `TIP -> fork` supersede row; later branch points are repointed to TIP.
- `CanAutoMerge`'s supersede-row guard (RecordingOptimizer.cs:26-60) keeps HEAD and TIP apart, and
  HEAD is organized, so no pass would merge it anyway.

The line that owns HEAD is the fork's line: HEAD, then (TIP excluded) the fork from the rewind UT
on. The fork's start is a fence. HEAD's end is not a line end, so no terminal orbit is read there.
The fork's judgment reads HEAD as its past and decides only the fork's maneuvers. The R4 cell runs
on this structure, built by the real splitter on a fixture (7.3 step 3).

What the splitter does to a separation at the rewind instant (revision 3, verified in code): a
branch point at or after `cutUT - 1e-4` is re-parented to TIP (`SplitParentLinks.BelongsToTail`,
`BoundaryEpsilonSeconds`), so a Re-Fly from a rewind point AT the split (an undock, or a rewind
UT equal to the split's) moves the separation off HEAD. A production breakup rewind point is
written 0.5 s after the split (`CrashCoalescer.DefaultCoalesceWindow`; the fixtures read 0.50 to
0.52 s), so the separation stays on HEAD there. The vessels the split released keep their
snapshots either way (they are not superseded and TIP stays in the tree). So the line reads, after
a Re-Fly (revision 4, the production reading of 3.2): HEAD organized, its cuts the prior cuts; at
the fork's start one fence cluster of the separation (through the Old side, 3.1 FENCE), the fork
and the organized end (HEAD's end is not a commit end, revision 5), read as a set, so the fork's first coast reads the separation's snapshot
(tier 5) whatever the order; HEAD's last section clipped (tier 3, the extremes `SplitAtUT` copied);
no terminal tier at HEAD's end (`SplitAtSection` moved the terminal fields to TIP); and the Re-Fly
cut as an ordinary row boundary. Revision 3's two measurement-only rules (the Re-Fly cut counted
only after it, halves on HEAD joined with TIP) are removed (3.6).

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
  data up to the commit end of that recording is the clone's copy of the committed data; it is
  dropped (a cell asserts it equals the committed data on the flown-again fixtures; if it does not,
  the union keeps the committed rows, Warns, and appends from the commit end anyway). The live
  data after the commit end becomes a NEW recording with a fresh id, appended to the chain after
  the last committed piece (same `ChainId`, the next `ChainIndex`), stamped version 4 and pending,
  and marked by its own commit when it ends its path then (3.9). This holds for every row kind:
  an EVA kerbal or a debris piece flown again is appended the same way, and the old tip carries
  the marker its own commit wrote (1.6, revision 8). It STARTS WITHOUT the commit marker
  (`SplitRuleV4.StartAppendedPiece`: version 4, pending, `SplitCommitEnd` false; revision 7,
  review note 3): it is made from the live copy, and once the copy line of 1.5 exists a deep clone
  of the live copy carries the old tip's marker; a piece carrying it when a later piece of the
  same flight follows it on the line would have its end read as a commit end its commit never
  made. Its own commit marks the path's last piece; the append itself writes no marker.
  Every reference the later flight made to the live id after the commit end moves to the new id
  with the bookkeeping an optimizer split does for its second half (ledger actions after the cut,
  branch points and their parent ids, rewind points authored during the later flight, the
  background map), so nothing of the later flight points into an organized row.
- The link (revision 4): the old tip KEEPS its terminal state and terminal orbit, because the
  line reads a commit end through them (3.1 FENCE, tier 2). A recording with terminal fields
  that is not its chain's tip exists today: in the fixture interbody-route the switch parent
  ffffab0a, a chain head, keeps its terminal orbit (`tOrbBody`, `tOrbSma`) beside its
  continuation branch point (it has no `terminalState`, so tier 2 reads nothing at that committed
  end, which is why A reads that line's last maneuver unknown-side, 11.6). THE LINK WRITES THE OLD
  TIP IN EXACTLY THREE WAYS (revision 6 lists them all; revision 5 still called the spawn stamp
  "the only write", review note 3), each in the byte-equality cell's exception list: the spawn
  stamp moves to the new tip (`MoveChainSpawnStampsToTip`); the predicted part after the commit
  end is dropped (THE PREDICTED PART below); and an old tip that was not yet a chain piece gets the
  chain's `ChainId` and `ChainIndex` 0 (the link has no other way to name its successor). Its flown
  boundaries, sections, points and events, its version, role, terminal fields and commit marker
  stay byte-equal, and the new tip carries its own terminal fields from its own finalization.
  ("We just extend and add links to the chain.") Revision 3 had the old tip give up its terminal fields as a split's head does
  (RecordingOptimizer.cs:2131-2190); then B' could not read what A read (3.2).
- Flying on with a ship from a saved mission adds a new piece after the saved one and links the
  saved one to it; nothing else of the saved piece changes. When the new flight is a recording of
  its own (a Tracking Station Fly, a switch continuation branch point) the saved row has no later
  data to cut, and the link is its `ChildBranchPointId`: the commit keeps the committed row and
  takes the value its live copy holds (`TreeCommitService.KeepLiveChildLinks`, todo
  SWITCH-LINK-LOST-AT-COMMIT), unless a supersede row names the row as replaced. With the link
  the kept row drops its predicted part after its commit end when the link's child flies its ship
  on and starts before the row's end (`TreeCommitService.DropPredictedPartPastContinuation`, the
  same `SplitRuleV4.DropPredictedPartAtLink` write the chain append makes; todo
  PREDICTED-DROP-LOST-AT-COMMIT-SELF-SUPERSEDE): the take-over dropped it on the live copy only,
  and the commit keeps the committed row. Only with the link the commit writes: a row that already
  holds its link is organized and stays as it is (14.1). Its terminal fields stay as commit
  evidence, and the row is a linked old tip to every reader (`LinkedOldTip`: a version-4 row with
  an ending whose child at its child branch point flies its ship on, beside the chain-successor
  form), so its ending plays no explosion, touchdown, spawn or crew ending. The drop clears the
  row's crew answer (`TreeCommitService.ClearLinkedOldTipCrewAnswer`, the helper the chain
  append's old tip uses too) only when it dropped a predicted ending: it retires the
  `KerbalAssignment` rows that ending decided
  (`LedgerOrchestrator.RetireLinkedOldTipPredictedEndingCrewRows`) and clears the crew end
  states, since the commit keeps the committed row, so no replace retires them, and the ledger
  commit after it files the row's crew again as a chain middle's. A death the recording itself
  carries (`KerbalsModule.CollectRecordedCrewDeaths`, read from the end snapshot only: gone from it
  with no split child taking him, or the part it names as his seat destroyed) keeps its row and
  reads Dead on that old tip (`KerbalsModule.IsTakenOverPredictedEnding`; an ordinary chain middle
  keeps the chain middle's read); a kerbal-death penalty is never retired (it is filed only from a loss stock really
  applied); the death respawn stamp goes only with the retired deaths. On the chain append the
  cut of the live copy has already moved the death rows and their penalty past the commit end
  onto the appended piece (the split's ledger retag), so the retire covers that piece too and a
  kept row goes back to the old tip. A link to
  a staging inside the row is replaced, as the live writer always did. The kept row also keeps its recorded
  pid, so a reader of the link never asks for a child with the same pid
  (`RecordingTree.ChildFliesVesselOn`). A save 1.0.5 wrote gets the link it dropped back on load
  (`LostSwitchLinkRepair`, owner card 2026-12-18 "Build the safe repair"; todo
  SWITCH-LINK-LOST-AT-COMMIT-OLD-SAVES) where the answer is the one a 1.0.6 commit of the same
  flight stores and no kerbal, Re-Fly offer or past event changes: exactly one later flight, no
  supersede row, no kerbal aboard either flight, no Re-Fly offer opens (the classifier's offers
  with the link set are among those without it) and an offer closes only where 1.0.6 closes it. A
  crewed ship keeps the lost link. This is the one write into an old committed row's link that
  the parsek-flight-recorder-design.md 14.1 rule allows.
- THE OLD TIP'S TERMINAL FIELDS ARE COMMIT EVIDENCE, NOT AN ENDING (revision 5, review answer 2a).
  Version 4's tier 2 reads them at that commit end; nothing that acts on an ending may. On a
  version-4 recording that has a chain successor (a later piece of its `ChainId`;
  `SplitRuleV4.IsLinkedOldTip`, which is false for every version 1 to 3 recording, revision 6),
  every reader of the terminal state reads it as a chain middle's, which in versions 1 to 3 has no terminal: no
  spawn, no ending, no take-over, crew end states Unknown. Readers, per the review:
  already tip-aware, pinned with one cell each on the appended shape: the spawn readers
  (`SpawnDecision.cs:788`, `TrackingStationLifecycle.cs:1401`), `TryDecideSuccessorTookOverPastEnd`,
  `UnfinishedFlightClassifier`. Not tip-aware today, each with its rule and a cell:
  1. Crew end states (`KerbalsModule.PopulateCrewEndStates` -> `InferCrewEndState`,
     KerbalsModule.CrewEndStates.cs:997, re-run at the commit, at load and in the ledger batch): a
     version-4 recording with a chain successor gets Unknown for every crew member, as a chain
     middle does today, never Aboard from its kept terminal. The value is derived (recomputed, not
     authored), so the byte-equality cell names it as the one derived field that changes at the
     link (from its value as the tip to the chain-middle value), and its cell asserts Unknown.
  2. The merge partner take-over (1.7): skips a recording `IsLinkedOldTip` names (version 4 only:
     a version 1 to 3 recording is matched as today, revision 6); cell: a later
     mission docks with the ship after the append, the old tip kept a predicted ending, the
     take-over takes the new tip or nothing, the old tip byte-equal.
  3. The live take-over drop (Q1b, 1.7): acts on the live tree only, and 5.4 drops the clone's copy
     of the committed data, so it never reaches the old tip; the later-flight case of the
     byte-equality cell pins it.
  THE PREDICTED PART: the old tip can keep a predicted tail after its last flown sample (the
  finalizer's predicted orbit segments and `Predicted` section, 5.1), which would overlap the later
  flight. The link DROPS THE PREDICTED PART ONLY: the predicted orbit segments and sections after
  the commit end, as the Q1b take-over drops them from the clone today. The real data, the
  boundaries, the role and the terminal fields (state and orbit) stay: tier 2 reads only the
  terminal orbit fields, which describe the flown state at the end (5.1), never a predicted
  segment, so B' still reads what A read. Named in the byte-equality cell's exception list; cell:
  an old tip with a predicted tail, appended: the tail is gone, every flown byte equal, B' == A.
  RISK for build step 4: a consumer that takes "has terminal fields" to mean "is the chain's tip"
  would now see two in one chain. Step 4 lists the readers of the terminal fields on a non-tip
  chain piece (a grep of `TerminalStateValue` / `TerminalOrbit` readers that do not first resolve
  the chain tip) and pins one cell per reader on the appended shape. FALLBACK if a reader cannot be
  made tip-aware: the old tip gives the fields up as revision 3 said, and the commit stores the
  terminal orbit it read as one optional key on the old tip (`v4CommittedEndOrbit`, written only on
  an appended chain, read only by version 4), so B' still reads what A read. The fallback is a
  save-format addition (additive, no bump) and is taken only on that evidence. Done in build step 4: "5.4 reader
  audit" below (no reader needed the fallback).
- The commit's pass organizes the new recording, judging its maneuvers with the organized rows as
  past, the old tip's end a commit end and the organized end there (a burn 30 s after the commit
  end is a new maneuver, not part of the last one before it).

The reviewer's flight is a named cell (7.3 step 3): circularize, commit while still in physics (no
on-rails checkpoint after the burn; the terminal orbit decides A1), fly the vessel again, burn within
two minutes of the commit end. Assertions: the first commit's rows are byte-equal after the second
commit apart from the old tip's link fields; the A1 row boundary is still there; the new burn is a
separate maneuver in a new row; no piece was folded.

#### 5.4 reader audit (build step 4, 2026-12-06)

The RISK grep above, done. Every production read of `TerminalStateValue` / `TerminalOrbit*` under
`Source/Parsek` (141 files, about 1,340 lines; the 32 files under `InGameTests/` are test code and
not classified) was assigned to its method and given one verdict. The predicate is
`LinkedOldTip.Is(rec, rows)` (`Recording/LinkedOldTip.cs`: a version-4 row with a later piece of
its `ChainId` and branch; `SplitRuleV4.IsLinkedOldTip` and `RecordingChainQueries.IsLinkedOldTip`,
the committed-list form, forward to it). It lives outside the judgment so the pure ending deciders
can ask it without depending on `SplitRuleV4`. Every gate asks it over the rows its reader already
reads (the tree's recordings, the effective set it was handed, or the committed list where the
reader already walks it), and it is false at once for a version 1 to 3 row, so those readers are
byte-identical. The flight engine names no `Recording`, so the playback host computes the flag
`TrajectoryPlaybackFlags.endIsLinkedOldTip` and the engine reads it.

GATED (read the kept fields as the vessel's ending; now read a linked old tip as a chain middle,
or follow its chain to the tip). One cell each in `SplitRuleV4JudgmentTests.OldTipReaders.cs`,
every cell over the appended shape at version 4 and again at version 3 (unchanged answer):

| Reader | Cell (`OldTipReader_...`) |
|---|---|
| `GhostPlaybackEngine.HandlePastEndGhost` (Completion.cs: explosion) and `EvaluateGhostSplash` (Splash.cs: the Destroyed end splash), flag set in `ParsekFlightPlaybackHost` | `EnginePastEnd_PlaysNoEndingAtTheSeam` |
| `GhostPlaybackEngine.TriggerExplosionIfDestroyed` (the sink of the loop cycle, the loop pause, the expiring copy), `TryHandleEarlyDestroyedDebrisCompletion`, `ParsekPlaybackPolicy` watched completion hold and its explosion (`WatchHoldSecondsForEnd`) | `EngineEndingSinkAndWatchHold_PlayNoEndingAtTheSeam` |
| `ParsekKSC.TriggerExplosionIfDestroyed` (every KSC explosion site) | `KscEnd_PlaysNoEndingAtTheSeam` |
| `PredictedEndingRecovery.SelectRecoveryTargets` | `PredictedEndingRecovery_LeavesTheOldTip` |
| `PredictedCrashReconciler.EvaluatePass` (`linkedOldTips=` in the pass line) | `PredictedCrashReconciler_SkipsTheOldTip` |
| `PredictedTouchdownStockFate.EvaluatePass` (`linkedOldTips=` in the pass line) | `PredictedTouchdownStockFate_SkipsTheOldTip` |
| `ParsekPlaybackPolicy.ShouldRetainMapPresenceForTerminalRealSpawn` | `TerminalRealSpawnMapRetention_RefusesTheOldTip` |
| `GhostMapPresence.ResolveGhostProtoPresenceTerminal` (TS, flight map and polyline presence; was `ResolveMapPresenceEligibilityTerminal` before map icons step 9) | `MapPresenceEligibility_ReadsTheOldTipAsAMiddle` |
| `RecordingTree.AreAllLeavesTerminal` and `AreAllActiveCrashBlockersDebris` (one line-end rule) | `DestructionGate_SkipsTheOldTip` |
| `PredictedTakeoverLeaf.ResolveInTree` | `PredictedTakeoverLeaf_PicksTheTip` |
| `MissionEventDigest.AddTerminalRows` | `MissionEventDigest_WritesNoEndAtTheSeam` |
| `MissionStructureListBuilder.IsCloseOut` | `MissionLogCloseOut_KeepsTheActionAtTheSeam` |
| `TimelineRowHover.ResolveLaunchEnd` (`IsLaterEnd`) | `TimelineLaunchEnd_EndsAtTheTip` |
| `RecordingsTableUI.GetGroupStatus` | `GroupStatus_IgnoresTheOldTipEnding` |
| `RecordingsTableUI.ResolveRecordingStatusText` / `GetStatusOrder` and `RecordingsTableFormatters.FormatEndPosition`, only for an ending the ship flew past (predicted, or Destroyed: `RecordingChainQueries.EndingWasFlownPast`; added 2026-12-27) | `TableRow_ShowsNoEndingTheShipFlewPast` |
| `SeamCarry.BuildLinks` (does the ship go on; added 2026-12-27) | `SeamCarryTests.GoesOn_AfterAPredictedCrashThatWasFlownPast` |
| The camera at a loop copy's end (`GhostPlaybackEngine.LoopPlayback` / `.LoopFalls`: no explosion hold; added 2026-12-27) | `LoopFallEndTests.Watch_CrashThatWasFlownPast_GoesOnToTheNextRow` |
| `GhostPlaybackLogic.ComesDownBy` (the arrival cut shift; added 2026-12-27) | `LaunchCutShiftTests.TheDecisionAtTheTarget_NamesWhyItDeclines` |
| `ParsekScenario.IsTerminalEventTarget` (the pending-tree recovery / destruction stamp, `InFlightRecoveryRequest`, `RecoveryDispatchScope.ResolveOwner`) | `TerminalEventTarget_IsTheTipNotTheOldTip` |
| `RewindInvoker.ResolveInPlaceContinuationDebrisToKill` | `InPlaceDebrisKill_SparesTheOldTipVessel` |
| `MissionProfileLineBuilder.JoinEndings` (`DebrisLineTerminal`: the chain tip's ending) | `ProfileDebrisEnding_ReadsTheChainTip` |

Gated by the 5.4 text itself (cells in `SplitRuleV4JudgmentTests.Append.cs`): crew end states,
the merge partner take-over, `MoveChainSpawnStampsToTip`.

TIP-AWARE already (resolve the chain tip, or refuse a chain middle, before reading; a linked old
tip on branch 0 is a chain middle to `IsChainMidSegment`):
- The spawn decision and everything behind it: `GhostPlaybackLogic.SpawnDecision`
  (`TryRejectSpawnForTreeShape`, `ShouldSpawnAtKscEnd`, `IsSpawnSettledUnspawnable`,
  `IsNearbySpawnCandidateEligible`), `TrackingStationLifecycle`'s spawn gate, `VesselSpawner.*`
  (end of recording, terminal orbit, validation, rotation, crew roster, KSC retirement),
  `TerminalOrbitSpawnSafety`, `SpawnWarpOutcome`, `TimeJumpManager.Placement.TryResolveReadyEnd`,
  `ParsekFlightSpawnHost` (`SpawnTreeLeaves`, the chain-tip spawn and map vessel),
  `ParsekPlaybackPolicy` (spawn death checks, deferred spawns, held ghosts),
  `ParsekKSC.SpawnAtKscEnd`, `VesselGhoster` and `GhostExtender`, `ChainTipBlockedGhost`,
  `ChainTipStaleVessel`, `ChainTipRouteCargo` (`IsFinalSpawnSegment`), the blocked chain tip and
  held orbit ghosts in `ParsekFlightPlaybackHost`, `SelectiveSpawnUI.ComputeDepartureInfo`
  (candidates pass the spawn decision), `InFlightCommitOptimization` (chain tips),
  `CoexistingTreeSiblingSpawn` (the blocker is moved to its latest segment, the spawning row is a
  tip), `FarWatchController.EndSpawnTerminalOf`, `ParsekScenario.VesselStrip`.
- Past-end map ownership: `GhostMapPresence.TryDecideSuccessorTookOverPastEnd` (and the TS
  refresh removal), `ParsekPlaybackPolicy.ShouldRetainMapPresenceForContinuationHold`
  (`hasFutureSegment`).
- Chain walks: `GhostChainWalker` (`IsTreeFullyTerminated` skips `HasNextChainSegment`,
  `ResolveTermination` reads the tip), `MissionStructureListBuilder.AddTerminalSteps` and
  `AddDataAboardSteps` (`ContinuesInChain`), `TimelineBuilder`'s spawn entry (`isMidChain`),
  `ParsekFlight.IsCommittedSpawnedRecordingRestorable` (`HasNextChainSegmentInTree`),
  `ParsekPlaybackPolicy.HandlePlaybackCompleted` (mid-chain return, spawn only off the chain) and
  the continuation coast it reaches, `UnfinishedFlightClassifier`, `SupersedeCommit`,
  `UnfinishedFlightSealHandler` / `StashHandler` and the `Inv12SplitClosedSlot` rule (the slot
  or chain tip), `MissionPhaseAnalyzer` (the line's last piece; the rendezvous returns before its
  `ended` read when a later piece covers the instant), `MissionComposition`,
  `MissionProfileBuilder.Summary`, `MissionProfileLines.AddEndAnchor`,
  `RewatchJumpRows.WatchedLineEndUT` (all the line's last piece).
- The optimizer: an organized version-4 row is never trimmed, split, merged or folded
  (`IsOrganizedRow`, `MergeRefusal`, the fold refusal), so `RecordingOptimizer*` and
  `CommittedListOptimizer` read version 1 to 3 rows and pending ones; `SplitRuleV4.TerminalOf` /
  `BuildJoinView` are tier 2, the reader the kept fields are kept for.

OWN END (the fields as the flown state at the row's own end, inside its own span; the link
dropped the predicted part and clamped `ExplicitEndUT`, so no predicted span is left to read; a
version 1 to 3 split head can carry the state at its cut the same way, as
`MissionStructureListBuilder.AddTerminalSteps` notes): the ghost positioner's landed clearance and
tail lift, `GhostMapPlacementResolver.TryGetSurfaceHoldUT`, `GhostPlaybackLogic.TailPosition`,
`RecordingEndpointResolver`, `OrbitSeedResolver`, the rest of `GhostMapPresence` (the terminal
orbit and endpoint tail sources, the ProtoVessel, TS and flight map lifecycles, overlap instances),
`GhostCommNet` / `GhostCommNetManager`'s held source (held until the next piece takes over at the
seam), `FarWatchController.HoldPastRecordingEnd`, `ParsekFlight.PadEvidence`,
`LaunchSiteOnlyGhost` (every point must stay in the zone anyway), `ReaimedTrajectory` (forwards),
and the per-row displays: the recordings table row status and end position when that ending was
flown (a predicted one is gated above since 2026-12-27), the TS ghost popup's "End state" (`GhostTrackingStationPatch` ->
`ParsekTrackingStation.BuildGhostPopupText`; gated the same way since 2026-12-31).

FINAL (keyed on an ending an old tip cannot carry: Recovered, a flown Destroyed, Disassembled,
Docked and Boarded end the vessel, so no later flight continues it; or excluding every row that
has a terminal, which leaves the old tip out as it should): `InFlightRecoveryRequest`'s lab
science sum, `ForeignInventoryTransfer`, `LedgerOrchestrator.AddVesselRecoveryCostActions`,
`RecoveredRecordingEvidence`, `EffectiveState.RecoveredRecordingIndex`, `ReFlyInvokeHold`
(recovery rows after the cut are retagged to the new piece), `TryClearRecoveredSpawnClaim`,
`MissionProfileLines` dock and EVA anchors, `ReFlyAwardTagging`, `VesselIdentity.IsOpenLiveLeg`,
`RecordingTree.IsBackgroundMapEligible`, the `GhostPlaybackLogic.Visibility` predicates (their
effects run through the gated sinks).

LIVE / WRITER (the recorder, finalizers, merge flow, scene exit, switch continuation and the Q1b
restore drop write or read the live recording; a linked old tip is a committed row, and its live
clone, when a later flight restores the tree, is dropped at the commit because 5.4 keeps the
committed instance): `ParsekFlight.Finalization` / `.TerminalOrbit` / `.TerminalEvents` /
`.RecorderSession` / `.SplitBranching` / `.MergeFlow`, `ParsekFlightMergeFlow`,
`ParsekFlightSwitchContinuation`, `BackgroundRecorder.*`, `IncompleteBallisticSceneExitFinalizer`,
`RecordingFinalizationCache*`, `EscapeTrajectoryTerminal`, `PredictedEndingTakeover` (5.4 item 3),
`PredictedTouchdownStockFate.ApplyFlightSceneLeave`, `SwitchSegmentBuilder`,
`SwitchSegmentNoOpClassifier`, `ReFlyAutoSealPreview`, `ParsekScenario.QuickloadDiscard` /
`.Trim`, `SessionMerger`, `RewindLauncher`. `ParsekFlightPlaybackHost`'s manual preview explosion
is unreachable (`previewRecording` is never set).

CODEC / COMPARE / LOG: `RecordingTreeRecordCodec`, `RecordingSidecarStore`, `Recording` (copy,
stamp, forwards), `RecordingTree.LoadRecordingFrom`, `ParsekScenario.HydrationRepair` and
`LoadSteps`, `TreeReplaceDiff` and `LedgerOrchestrator.CommitRows`' replace refresh (an organized
version-4 row is never replaced by a later flight, 5.4), the log-only reads (`ParsekKSC`
cadence and spawn lines, `ParsekTrackingStation` markers, the polyline renderer, the engine's unit
line end, `LedgerOrchestrator.Recovery`, `MergeDialog.Commit`, `TimelineBuilder`), and the GUI
gallery's synthetic models.

COMMIT (`TreeCommitService.CommitTree` / `CommitTreeCore`, the append's one caller; filed as
CODEC / COMPARE before the step-4 review, which found it a writer): the append runs only for a
commit that is a flight. Three callers commit a deep clone of a committed tree on purpose, to
rewrite a committed ending, and no flight happened: `ParsekScenario.ApplyRecoveryOfCommittedPredictions`
(a recovery of a predicted ending, owner ruling Q13), `PredictedCrashReconciler.ApplyContradiction`
(a predicted ending stock contradicted) and `PredictedCrashReconciler.ApplyStockDeletion` (a
predicted touchdown stock deleted, P-STOCK / Q4d). Run through the append, the first two lost their
rewrite (the committed row swapped back into the clone, the replace gate saw no difference and
refused the commit as a duplicate) and the third appended the clone's predicted descent samples as
a flown chain piece. The rule: a commit names its kind (`TreeCommitKind`, a parameter of
`CommitTree`); those three pass `EndingRewrite`, and `TreeCommitService.ShouldRunLaterFlightAppend`
runs the append only for `Flight` (a copy of a committed tree, outside a Re-Fly session on it), so
an ending rewrite replaces the committed rows as under split rules 1 to 3 (one Verbose line). The
other production callers are flights: the scene-exit commit of the active tree
(`ParsekFlightMergeFlow`, the live copy a restore or a resumed committed vessel flew on) and the
pending-tree commit (`CommitPendingTree`). The in-game tests commit fresh trees. The caller list
and each kind are pinned by `SplitRuleV4JudgmentTests.CommitCallers_EveryProductionCommitTreeCall_IsClassified`,
so a new commit caller is classified when it lands. The link's writes on the old tip (chain fields,
the predicted part, the crew end states) are planned by the append and made only once the commit
is certain to go through (`ApplyLaterFlightLinks`, behind the same pure predicates the replace gate
and the flown-again union read, which the link's writes do not move), so a refused commit leaves
the committed row as it was. Not deferred: the cut of the live copy itself, whose split bookkeeping
retags the live recording's ledger actions, events and pending science after the commit end to the
new piece's id; on a refused commit (a copy that lacks a committed recording and carries no
flown-again evidence, so the later flight is dropped as a duplicate anyway) those rows name a piece
that never reaches the timeline. Cells: the three rewrite twins at version 4 beside their version 3
cells (`RecoveryOverridesPredictedCrashTests`, `PredictedTouchdownStockFateTests`), the commit-kind
pair and the refused-commit cell in `SplitRuleV4JudgmentTests.CommitKind.cs`, with source gates on
the two playback wirings of a linked old tip (`endIsLinkedOldTip` stamped in
`ParsekFlightPlaybackHost`, the past-end explosion behind `ShouldPlayEndingEffectsAtPastEnd`).

Needs an owner decision: none. No reader needed the old tip to give its fields up, so the
`v4CommittedEndOrbit` fallback is not taken.

### 5.5 Loops

The split scan skips loop-range rows and `CanAutoMerge` refuses rows with user loop settings,
unchanged. Version 4 cuts at commit, before a loop can be set, so a loopable phase row (the reason
rows exist per phase, `docs/dev/done/research/optimizer-meaningful-split-rule.md`) comes out at least as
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
- `splitCommitEnd` (new, revision 6; written only as `True`, only on a pending version-4 recording
  whose end was its line's end at its commit, 1.6; cleared with `splitPending` by the pass that
  judges the row, and on a row a Re-Fly supersedes by `SupersedeCommit` (5.3), so no superseded
  row keeps either key; absent = false).
  Additive under the same rule.
- Both keys are in the codec and the `Recording` fields exist since revision 6
  (RecordingTreeRecordCodec.cs, beside `segmentRole`), written only while true and set by no
  production path until step 4, so no save changes before then; the field round-trip gate
  (`RecordingSaveRoundTripTests.Recording_EveryMetadataFieldSurvivesSaveAndLoad`) covers both.
- Roles keep the existing string set.
- `SplitRuleVersionCurrent` goes from 3 to 4, so new commits, the Re-Fly provisional and the
  in-flight tree save stamp 4.

### 6.2 Golden data

A committed fixture with organized version-4 rows (one re-harvest of an existing lane, 7.3 step 5);
a codec round trip of a version-4 tree with a pending row (revision 6 has one: the stored-facts
cell of 3.9 saves and loads two pending commits through the real codecs); the forward-gate cell
with version-5 rows. The fixture exists since 2026-12-07: `harness/fixtures/saves/mun-landing-recorded-v4`,
B13's flight `2026-12-07_0054` (7.3 step 5).

### 6.3 Older builds

Parsek 1.0.3 is released (GitHub release v1.0.3, 2026-11-26; `CHANGELOG.md` `## 1.0.3`) and carries
split rule version 3 and the forward gate (SplitRules.cs:31-34, `IsSplitRuleVersionNewerThanBuild`).
So the downgrade is real:

- 1.0.3 holds a version-4 row verbatim in the optimizer's sense: never split, merged, trimmed or
  folded, its version written back. Its codec reads known keys by name and writes only the fields it
  knows (the one held-verbatim value is a newer `terminalState`, RecordingTreeRecordCodec.cs:
  695-705), so on its first save `splitPending` and `splitCommitEnd` are dropped. The marker is
  read only on a pending row, so dropping both together leaves nothing half read.
- Back on a version-4 build, a row that was organized is still organized (no key = organized). A row
  that was pending (only a tree held by a live copy at the time) now reads organized and keeps its
  uncut rows: fewer rows, never a re-cut. That is why the flag is inverted.
- A 1.0.3 flight of a version-4 ship (the flown-again union in 1.0.3) refuses to fold a version-4
  piece (`SplitPieceFoldRefusal`: newer rules) and keeps it beside the live recording, as 1.0.3
  already does for any newer piece.
- Builds 1.0.0 to 1.0.2 read every row as version 1 (the accepted one-way downgrade versions 2 and
  3 already have).
- Steps 1 to 4 of 7.3 change nothing a 1.0.3 build could see: the `==` edit of 1.5 keeps versions
  1 to 3 identical, their rows are pinned, and no version-4 row exists before step 5 (version 4
  is not current until then). From step 5 on, 1.0.3 holds version-4 rows verbatim but drops
  `splitPending` on its first save (above).
- 1.0.3's same-id replace (revision 5, review point 6): a version-4 TIP flown again on 1.0.3 is
  continued under its own id by the live copy, and 1.0.3's commit replaces the committed copy with
  it (`ReplaceCommittedAt`); the forward gate keeps 1.0.3 from cutting it. So the old tip and the
  1.0.3 flight end up one row, version 4, unflagged: back on a version-4 build it reads organized
  and is never cut. Fewer rows, never a re-cut; the accepted cost of a downgrade.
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
   (5.3), R4 read as production reads it (3.2: HEAD organized, its cuts the prior cuts, the
   organized end at the fork's start; revisions 4 and 5), the old pending-HEAD reading reported
   beside it.
5. The predicted-tail scan (R9).
6. The two-session shape (2.2): a synthetic tree with a switch continuation that burns after the
   first commit, cut at the first commit alone (A) and judged again on the continued line with the
   commit end alone (B', no prior cuts; revision 4), plus every fixture switch join the same
   way; the one-session reading (C) reported beside it. Revision 5: two commit ends with pending
   rows between them, each stretch judged as its commit alone (a synthetic cell).

Thresholds, each a gate for the build:

- No Profile edge kind has fewer row boundaries under version 4 than under version 3 unless every
  lost edge is named with its reason in the PR, as section 2 does: Orbit > Transfer 35 against 36 is
  two stagings inside a departure burn, two encounter corrections and one G1a hold, against four
  gains; Circularization > Orbit is 41 against 39 with the snapshot tier and 35 against 39 without it
  (the four bdock insertions whose payload separates 1 s after the burn).
- Re-aim stays green on every fixture tree and on the synthetic shapes.
- R3 and R4 green on a fence-spanning maneuver and on the real supersede shape; R4 on the
  production reading (revision 5): where the fork repeats the flight, the verdicts from the
  organized end on equal on every run but the three named spacing differences (3.2), and the gate
  fails when the fence cluster is read from the adjacent fence only (the reviewer's mutation). The
  kept cut set before the organized end is a sanity line, not a gate (it is handed in).
- Two sessions: A == B' (the kept cuts and the verdicts before the commit end) on the synthetic
  shape and on every fixture switch join, and the first commit's rows byte-equal. The gate never
  feeds A's cuts to B' (revision 4: revision 3's gate passed A's own cuts as prior cuts and so
  compared A with itself).

Report the numbers in the PR; any change to a rule here goes back through review.

### 7.3 Build order, each step its own commit with its proof

1. Frozen proof, no behaviour change: a source test that hashes the comment-stripped bodies of the
   version-1 to 3 members and the six named helpers, red on any change; AND committed per-fixture row
   pins forced to version 2 and to version 3 (every fixture's rows after `RunOptimizationPass`:
   ids, start and end UT, role, written down), which must stay byte-equal through every later step.
   BUILT 2026-12-05 (`SplitRuleFrozenProofTests`): the source pin hashes every member of
   `RecordingOptimizer.SplitRules.cs` (31) and `RecordingOptimizer.BurnCuts.cs` (60, the six named
   helpers asserted among them) and the version-1 predicate family of `RecordingOptimizer.cs` (13),
   comment stripped by a lexer (literals kept whole) and whitespace collapsed, into
   `Source/Parsek.Tests/SplitRulePins/frozen-members.txt`; a new, removed or moved member reds too.
   The row pins `rows-v2.txt` / `rows-v3.txt` hold every row of 82 fixture saves after one real
   `RunOptimizationPass` forced to that version (tree, id or `new` for a row the pass made, start
   and end UT, role). Mutations: a comment added inside `IsBurnSection` stays green; 10.0 -> 10.5 in
   `BurnMergeGapSeconds` reds the source pin and the version-3 row pins, not the version-2 ones.
   Re-pin only for a deliberate change: `PARSEK_SPLIT_PINS_WRITE=1`. The dispatch members of 1.5
   that step 4 edits (`UsesBurnCutRules`, the two stamps) re-pin there, with both row pins unchanged
   as the proof. Step 4 re-pinned exactly `SplitRuleVersionCurrent`, `StampSplitRulesAtCommit`,
   `StampSplitRulesForSave` and `UsesBurnCutRules`, and added `SplitRuleVersionManeuverCuts`.
2. The version-4 fact layer: burn runs with the tap filter, maneuvers broken by fences, coast orbit
   facts with the fixed tiers (stored, terminal with the 5.1 checks, held altitude, structural,
   snapshot at a fence; measured only if 4.8.1 has merged), the encounter test with its frozen
   ephemeris table, revolutions. Frozen copies, pinned equal to the version-3 helpers and the
   Profile readers on shared cases.
   BUILT 2026-12-05. 4.8.1 is on main, so the measured tier is in the fixed set:
   `Recording/SplitRuleV4.Measured.cs` holds frozen copies of `MeasuredOrbit` (`MeasuredCopy`),
   `UvLambert` (`LambertCopy`), a feed of a coast (`MeasureCoast`, flown physics points of the
   coast's body, thrust events of the coast's own recordings within 60 s; NOT the Profile's
   private feed, which takes events within 2 s from every piece of the line) and the margin reading
   (`ReadMeasured` = `MissionPhaseAnalyzer.FromMeasured`), generated from those sources; the
   frozen ephemeris gains the rotation period; `FixedTierOptions` is the tier set (variant A,
   the snapshot tier, the frozen measured tier; the other knobs are Phase 0's).
   `SplitRuleV4FactLayerPinTests` pins, on shared cases: every constant of both copies equal to
   its source; the measured result equal to the live `MeasuredOrbit` + `FromMeasured` on the same
   feed on every fixture coast (`MeasuredTier_FrozenCopyEqualsTheLiveMeasurementOnEveryFixtureCoast`,
   reworded after the step-3 review: it does not run the Profile's own feed) and on synthetic
   coasts and Lambert pairs (refusals included); the margin reading equal to
   `FromMeasured` at and around every threshold; the rotation periods equal to
   `StockBodyFacts`; `IsBurnSec` and `ExtendRun` equal to `IsBurnSection` and `ExtendBurnRun` on
   every fixture recording read alone; the stored-conic kind equal to `ClassifyOrbitKind` where
   both define it. Not pinned against the Profile: the held altitude and the revolution count
   (the Profile's are private and version 4's clip at a fence by design, 3.2); the existing
   judgment cells hold them. Phase 0 now measures through the frozen copies: every table
   byte-equal. Mutations: the copy's `MarginFloorMeters` 2000 -> 2500 reds the constant and the
   margin cells (no fixture coast sits within 500 m of a threshold); `IsBurnSec` without the
   on-rails test reds the burn-run cell (237 differences).
3. The judgment: every row of 3.4 and every guard of 3.6 as unit cells over synthetic sections, each
   shape run twice through the real pass. Named cells: the multi-kick departure whose early kicks
   cross a sibling's band (no cut at those kicks; a cut at a kick that meets the target, R-KICKS);
   the escape followed by an aim burn in the parent's SOI (one row under variant A); a maneuver that
   spans a fence and a fence inside a burn (R4); the real supersede shape (R4); the reviewer's
   later-flight flight (5.4); the fence set covers every split that gets a rewind point (a cell over
   the three `RewindPointAuthor` call sites' split types).
   BUILT 2026-12-05 (`SplitRuleV4JudgmentTests.Build.cs`, test-only; nothing dispatches, so "the
   real pass" is read as follows, a deviation from the step's wording: each shape is committed to
   the store and run through the real `RunOptimizationPass` forced to version 2, the part version
   4's scan runs first (3.9), twice; the judgment of the pass's rows, with the fixed tier set,
   equals the judgment of the shape as one row after both passes, the second pass moves no row,
   and cutting the pass's rows at every kept entry (the real `SplitAtSection`) leaves the cut
   set unchanged; the kept cuts are pinned per shape). 35 shapes: every row of 3.4, every guard
   of 3.6 under variant A, the multi-kick departure (R-KICKS, a cut only at 123060), the escape
   then aim (one row), the fence inside a burn (three forms) and the maneuver spanning a fence,
   the snapshot, terminal and held tiers, spacing. A line here never ends in a physics coast: the
   pass's boring-tail trim (`TrimBoringTailsForOptimization`) shortens one, and on the trimmed
   rows the held tier and G1-missing changed verdict; production judges before that trim (3.9),
   so step 4 must keep the judgment ahead of it. Further cells: the reviewer's later flight
   (`ReviewerLaterFlight_...`, driving the pieces that exist: the stamps, `MarkCommitEnds`,
   `LoadCommitFacts`, `SplitAtSection`, `ClearPendingAfterPass`, `StartAppendedPiece`,
   `SplitPieceFoldRefusal`; commit 1's rows byte-equal after commit 2 and through the codecs, the
   A1 boundary at 310 kept, the burn 60 s after the commit end its own maneuver in the appended
   row); the truncation property on a burn a staging splits (`Truncation_ABurnTheFenceSplits_...`,
   the production shape: the line continues in the same vessel's child; the fixture run of 3.2
   stays `Phase0_R4_TruncationAtEveryFence_OnTheRealSplitterShape`, gated since Phase 0); the
   fence set (`FenceSet_*`: an undock, the coalescer's two JointBreak causes and a Breakup each a
   fence when a second non-debris vessel follows, none for debris alone except an undock, no
   fence at a type `Begin` refuses, the EVA among them; a source pin of the types the three
   authoring sites hand `Begin`); the line against `EffectiveTipRecordingId`
   (`Line_LastPieceIsTheEffectiveTip_OnEveryFixtureTree`, rows as loaded and after a version-3
   pass). R3 over every fixture is now gated (`Phase0_R3_...`: the cut set equal after cutting at
   every entry, 53 lines with cuts; the version-2 / version-3 row shapes stay reported). Existing
   cells keep the 7.3 step 3 R4 items: the synthetic fence-spanning maneuver
   (`R4_FenceSpanningManeuver_...`) and the real supersede shape (`F1_ProductionReFly_...`,
   `ReFly_ProductionReading_...`). Mutations: Breakup dropped from the fence types reds the fence
   cell.
   MEASURED 2026-12-05, a correction of 3.1 LINE: the effective walk does not take a separation's
   continuing child (the line's "same vessel's child at a branch point other than a dock or a
   board"), so 22 of 178 lines differ when compared whole (21 separation hops). Compared stretch
   by stretch between those hops (the hops the two share: chain step, switch continuation,
   supersede Old -> New), 177 of 178 agree and the one difference is the chain-head switch
   continuation of interbody-route-recorded (tree 54c5efe5ab1942fda6f53ffdfe8d4ce5), as 3.1
   predicted; the cell lists it by its line key and the recording its stretch ends on (narrowed
   from the tree id after the step-3 review), and reds when it is settled. A finding for step 4: a
   kept cut snaps to the nearest section boundary of its recording (`ResolveCutPlace`), so where
   one recording flies through a fence with no section boundary there (the background-split
   shape), the cut of the maneuver after the fence lands before it (pinned: 3000 for a maneuver
   that starts at the fence, 3010); where the line continues in a child (production's active
   split) the cut is the fence. Step 4's placement should not move a cut across a fence.
   DECIDED in step 4: such a maneuver keeps NO cut. The judgment marks a snap that lands before
   the maneuver's fence (or after its far fence) and gives the candidate the guard `fence-place`
   (`CutCandidate.PlaceCrossesFence`), and the scan's own placement refuses the same move
   (`SplitRuleV4.PlacePassCut`, reason `across-fence`). Why no cut rather than another place: the
   only other boundaries of that recording on the maneuver's side lie inside or past the burn, so
   no place both precedes the burn and follows the fence; and a cut before the fence would put
   the maneuver's decision into rows the fence's past owns, so a Re-Fly from that fence (which
   truncates there, 3.2) would change those rows' cuts, the property 3.2 forbids. The pin of
   `fence-inside-a-burn-with-snapshot` moved from `L1@3000.0:transfer` to no cut; the fence where
   the line continues in a child (the production shape) is unchanged.
4. Dispatch behind `SplitRuleVersionManeuverCuts = 4`, still not current: the edits of 1.5 (the
   stamps setting `SplitPending`, the commit calling `MarkCommitEnds`, the pass calling
   `LoadCommitFacts` and `ClearPendingAfterPass`, `CanAutoMerge`'s version-4 branch calling
   `MergeRefusal`, the splitter calling `OrganizeHeadAtSplit` on HEAD and `SupersedeCommit`
   calling `ClearOnSupersede`; both keys are in the codec since revision 6), the append path of
   5.4 (the appended recording made through `StartAppendedPiece`, so it starts without the
   marker, with a cell: a live copy cloned from a marked old tip, appended, unmarked until its
   own commit), THE SOURCE-ORDER GATE (required, revision 8: the Re-Fly merge runs the
   optimization pass before `TryCommitReFlySupersede`, MergeDialog.Commit.cs:140 before :157, and
   no other production path runs the journal merge or the supersede commit; 5.3 rests on it; the
   cell exists since revision 8, `ReFlyMerge_RunsThePassBeforeTheSplit_SourceOrder`, and the
   build keeps it green or replaces it with an equal gate when it moves that code), committed
   per-fixture row pins forced to version 4, the repeat-pass cell with a correction cut inside a time-jump window, and the
   byte-equality cell (R12: every organized row serialized before and after a cold load, another
   tree's commit and a later flight of the same ship; its exception list: the spawn stamp and the
   terminal-spawn supersede marks, the predicted part the link drops, the chain fields an
   unchained old tip gets at the link, the derived crew end states,
   a ruled ending change of the merge partner take-over); the step-1 pins unchanged. Revision 5
   adds: THE SAVED-BEFORE-COMMIT CELL (1.6: an active tree saved through `StampSplitRulesForSave`
   and the codec, loaded, committed, the pass run: pending at the pass, the version-4 cut made,
   the flag cleared; the same for a Re-Fly provisional saved during its session, then merged); the
   flag copied by the copy and the split halves; the three old-tip readers of 5.4 (crew end states
   Unknown, the take-over skipping a chain middle, the live drop on the clone only) and the
   predicted-part drop at the link.
   PARTLY BUILT 2026-12-05 (`Recording/SplitRuleV4.Pass.cs`, cells in
   `SplitRuleV4JudgmentTests.Dispatch.cs`). The test force: `SplitRuleVersionCurrent` is now a
   property that reads `SplitRuleV4.CurrentVersionForTesting` when it is above 0 (0 in every
   player build; set only by tests, reset by `OptimizerRepeatPassSweepTests.Reset`), so the
   frozen constants stay where they are and the cells run the real stamps, commit and pass at
   version 4. Built: the 1.5 edits (`UsesBurnCutRules` reads `==`, `SplitRuleVersionManeuverCuts
   = 4`, both stamps set `SplitPending` through `PendingAtFirstStamp`; re-pinned in
   `frozen-members.txt` with `rows-v2.txt` / `rows-v3.txt` byte-equal, and backed by synthetic
   cells that every version 1 to 3 shape passes unchanged with version 4 current, that the burn
   map attaches at version 3 only and that the stamps flag only a version-4 first stamp);
   `MarkCommitEnds` on the tree commit (`FinalizeTreeCommit`, which every tree commit and the
   Re-Fly merge's union end in) and on the direct commit (the row alone when it has no committed
   tree, `MarkCommitEndAlone`); the pass runs `SplitRuleV4.BeginPass` (load normalization,
   `LoadCommitFacts`, the judgment with the fixed tier set, the per-line cut set) before its
   merge and split rounds and the boring-tail trim, the scan turns a "not a boundary" candidate
   on a cut-set hit into `ManeuverCut`, places it through `PlaceSplitOutsideDiscontinuity` and
   then `PlacePassCut` (never across a fence, never into a discontinuity), and `EndPass` calls
   `ClearPendingAfterPass` with the judged rows and the covered EVA and debris rows; held trees
   (a route source, a live copy), NotCommitted rows, the loop range and superseded rows keep
   their flag; `CanAutoMerge`'s version-4 branch calls `MergeRefusal` after the version-2 join
   view; organized rows are skipped by the scan, the role re-read and the trim; the cut's role
   (and the head's `HeadRoleAt`) is stamped at the split; `OrganizeHeadAtSplit` on HEAD and
   `ClearOnSupersede` in `SupersedeCommit.AppendRelations`; the copies (`DeepClone` through
   `ApplyPersistenceArtifactsFrom`, both fields; the split halves copy the flag and MOVE the
   marker to the second half, the splitter's TIP through the same `SplitAtSection`); the logs
   of 3.10. Cells: the 35 shapes twice through the real version-4 pass (the kept cuts plus the
   version-2 boundaries and nothing else, every row organized, the second pass byte-equal, the
   cut's role); the judgment ahead of the trim (a line ending in a physics coast: trimmed
   first it keeps no cut, the real pass cuts at 260; mutation: the trim moved before
   `BeginPass` reds it); the real `CanAutoMerge` for a vessel, an EVA and a debris row (commit
   end, organized, cut set); the merge survivor (the real merge round: survivor organized, no
   marker); the skipped rows; R-NAMES (a deorbit later undone still reads `deorbit`, A3 reads
   `aerobraking`, after a later pass and after a cold load through the codec); the
   saved-before-commit cells, an active tree through `StampSplitRulesForSave`, the codec and
   the real `TreeCommitService.CommitTree`, and a Re-Fly provisional stamped by `AddProvisional`,
   saved in session and merged through the real `MergeJournalOrchestrator.RunMerge` (the
   superseded origin's flag cleared by the supersede commit); `rows-v4.txt` (every fixture's
   rows after the real pass forced to version 4, every row flagged pending and every tree's
   ends marked first) and the second pass changing nothing on any fixture.
   `ReFlyMerge_RunsThePassBeforeTheSplit_SourceOrder` stays green (the code it reads did not
   move). Review notes of steps 1 to 3 taken here: the fixture sort on a `/`-normalised path;
   the `FrozenSource` lexer reads interpolation holes (a `//` or a quote inside a hole no longer
   hides the rest of the line), with cells, and every existing hash unchanged.
   BUILT 2026-12-06, except the 5.4 RISK grep over every terminal-field reader (below). Cells
   in `SplitRuleV4JudgmentTests.Append.cs`, all over the real commit, merge and pass with version 4
   forced: `LaterFlight_ThroughTheRealCommitAndPass_CommitOnesRowsByteEqual_TheLaterFlightAppended`
   (the reviewer's flight, commit 1 and commit 2 through the real `TreeCommitService.CommitTree`:
   every row of commit 1 the same object and byte-equal, the A1 boundary kept, the later deorbit
   cut in the appended rows, all organized, a second pass byte-equal; the later-flight case of
   R12), `R12_OrganizedRows_ByteEqualAfterAnotherTreesCommitAndAColdLoad` (another tree's commit
   and pass, then both trees through the codecs, the load normalization finding nothing and the
   pass), `Link_UnchainedOldTipWithAPredictedTailAndASpawnStamp_WritesOnlyTheListedFields` (the
   old tip equals its commit-1 bytes with exactly the listed edits; the live copy's own Q1b drop
   never reaches it), `Append_FromAMarkedClone_TheNewPieceUnmarkedUntilItsOwnCommit`,
   `CrewEndStates_LinkedOldTip_ReadAsAChainMiddle_Version4Only`,
   `MergePartnerFinder_SkipsALinkedOldTip_Version4Only`,
   `FoldRefusal_AnOrganizedVersion4Piece_Refused_OthersNotByThisRule`,
   `TipAwareReaders_OnTheAppendedShape_ReadTheOldTipAsAChainMiddle` (the spawn decision the
   flight, KSC and Tracking Station gates read, the past-end map ownership rule and the slot
   walk the unfinished-flight classifier reads), `ForkAtACommitEnd_TheRealReFlyMerge_MakesNone`
   (the proof over the real commit path), `TimeJump_ACorrectionCutInsideAWindow_MovedToItsEdge_RoundsSettle_SecondPassUnchanged`
   and `TimeJump_ADepartureCutInsideAWindowWithNoBoundaryAtItsEdges_Dropped` (the version-4
   `PlaceSplitOutsideDiscontinuity` cell). Mutations, each red in its cell and restored: the
   append call removed from the commit, `StartAppendedPiece` replaced by a plain stamp, the
   partner finder's skip and the crew rule disabled, the placement reading the unplaced UT, and
   both HEAD marker clears (the split's move and `OrganizeHeadAtSplit`) removed together.
   As built (decisions where the text left a choice; versions 1 to 3 byte-identical throughout):
   - The append (`TreeCommitService.LaterFlightAppend.cs`, called from `CommitTreeCore` when an
     incoming tree shares a committed tree's id, before the union / replace decision, and not when
     a live Re-Fly marker names the tree, 5.3, nor for an ending rewrite, `TreeCommitKind.EndingRewrite`,
     "5.4 reader audit", COMMIT) covers every committed version-4 row, organized or
     pending: a pending row held by a live copy is judged as it stands (1.6). A version-4 row
     whose live copy has no data past the commit end (`ResolveRecordedEndUT`, 1 ms tolerance)
     keeps its committed instance: the clone, a clone-only Q1b drop included, never replaces it.
   - The kept rows are left out of the commit's session re-merge and its forced dirty mark (they
     join `CollectUnchangedRouteSourceIds`' set), which R12 needs.
   - The cut lands at the first section boundary at or after the commit end, else at the commit
     end itself (`CommittedListOptimizer.SplitLaterFlightOffLiveCopy`, the optimizer split's
     second-half bookkeeping: ledger retag, awaiting stock payout, body names, the child branch
     point, `SplitParentLinks.RepointToTail`, the tree's active recording). The split code lives
     in `CommittedListOptimizer` because a call from `TreeCommitService` to `SplitParentLinks`
     would be a backward layer edge.
   - Degraded paths, each one Warn: a head mismatch keeps the committed rows and appends anyway
     (as written); an old tip that already has a chain successor keeps the committed instance and
     appends nothing (a live copy of a non-tip row); a cut that cannot be made falls back to the
     version 1 to 3 replace (the flight is kept, the row changes).
   - The link, written only once the commit is certain to go through (`ApplyLaterFlightLinks`):
     the chain fields of an unchained old tip (`ChainId` of the live copy, index 0);
     the predicted part (`SplitRuleV4.DropPredictedPartAtLink`: predicted orbit segments past the
     commit end removed or clipped, sections past it made only of predicted checkpoints removed,
     the predicted descent removed, an `ExplicitEndUT` past the commit end clamped to it, so the
     old tip ends at its last flown instant); the spawn stamp moves at the pass
     (`MoveChainSpawnStampsToTip` treats a linked old tip as a chain middle); the derived crew end
     states are cleared at the link and re-derived Unknown by the next population. Crew end
     states already written to ledger rows by commit 1 are not re-derived.
   - The fold refusal reads "organized under split rules v4 (a later flight is appended, never
     folded)"; it does not refuse a pending version-4 piece (its own commit's pass organizes it).
   - The fork at a commit end: no such fork is made; the Re-Fly split moves the origin's marker
     to TIP and `OrganizeHeadAtSplit` clears HEAD, so HEAD's end (the fork's start) is never a
     commit end, and the supersede commit clears TIP.
   - The repeat-pass cell's correction cut is an L2 inside a transfer leg (role `transfer`);
     its burn start lies inside the window and moves to the burn end.
   BUILT 2026-12-06 (second hand-off): the 5.4 RISK grep, every production reader of
   `TerminalStateValue` / `TerminalOrbit*` classified in "5.4 reader audit" (5.4). Seventeen
   readers that took a linked old tip's kept fields for the vessel's ending are gated on
   `LinkedOldTip.Is` (`Recording/LinkedOldTip.cs`) or the playback flag built from it, one cell
   each in `SplitRuleV4JudgmentTests.OldTipReaders.cs` (version 4 against version 3 on the
   appended shape); every other reader is tip-aware already, reads the row's own end, keys on an
   ending an old tip cannot carry, reads the live recording, or is a codec or a log line. No
   reader needed the `v4CommittedEndOrbit` fallback.
5. Flip `SplitRuleVersionCurrent` to 4. NOT BEFORE the saved-before-commit cell of step 4 exists
   and passes (revision 5, review finding 1: without it most version-4 flights would read organized
   with no cut). Codec round trip, the forward-gate cell, one CHANGELOG line
   under 1.0.5 ("New flights also split at every maneuver that changes the orbit; older flights keep
   theirs."), the todo entry. Live proof: fly BDOCK-1, B46-minmus-mun-transfer and a Mun landing
   lane, harvest, and pin the produced rows against the Profile edges with the probe's join turned
   into a committed test (`SplitRuleV4FixtureAlignmentTests`), plus `CLAUDE.md`'s split-predicate
   paragraph (version 4, organized once, mirrors copied).
   As built 2026-12-06 (branch `v4-step5`; everything that needs no KSP):
   - The precondition held: `SavedBeforeCommit_ActiveTree_SaveStampCodecCommitPass_TheCutMade` and
     `SavedBeforeCommit_ReFlyProvisional_SavedInSessionThenMerged_TheCutMade` pass, before and after
     the flip.
   - `SplitRuleVersionCurrent` reads 4 (RecordingOptimizer.SplitRules.cs). The test hook
     `SplitRuleV4.CurrentVersionForTesting` stays: zero in a player build, and a cell that pins the
     version-3 stamps now forces 3 through it. The frozen source pin re-pinned one member,
     `SplitRuleVersionCurrent`; the row pins of versions 2, 3 and 4 are unchanged.
   - Codec round trip: `OptimizerSplitRulesV2Tests.Codec_VersionAndRole_RoundTrip_AbsentKeyIsVersionOne`
     now covers a pending version-4 row with its commit-end marker and an organized one (no key for
     either flag). The forward-gate cells (`NewerSplitRuleVersion_*`) build their rows at
     `SplitRuleVersionCurrent + 1`, so they are the version-5 cells of 6.2 now; the merge mirror
     moved to version 3, the last version whose rows still merge (an organized version-4 row never
     does).
   - R8 (11.4): the judgment summary carries `ms=`; measured in
     `SplitRuleV4FixtureAlignmentTests.R8_PassTime_ForcedVersion3AgainstVersion4AndASecondPass`.
   - `SplitRuleV4FixtureAlignmentTests`: the join of the Phase 0 probe (`SplitRuleV4Phase0Tests.ProfileLines`,
     2 s) over every fixture save that carries `splitRuleVersion = 4` (none yet: the cell asserts each
     such row organized after its commit's pass) and over the hosts of the three lanes forced to
     version 4 (the prediction), pinned in `SplitRulePins/alignment-v4.txt`. Forced, `mun-landing-recorded`
     puts 6 of its 7 Mun edges on a row (the pad time is the miss, rule 5b) with two off-edge cuts
     (4896.5, a correction before the core drops; 22971.7, the approach band); `minmus-mun-recorded`
     stays one row (0 of 2, sibling transfer by ruling); `bdock-recorded` 5 of 9 (pad time twice,
     the station's circularization end, the rendezvous: no causal rule, 3.5).
   - Lane clauses, pre-registered from xUnit (`LaneCountWindows_HoldTheVersion4RowsOfTheirLastProducedSave`
     reads each spec's count window against the version-4 row count of the save the lane last
     produced; `LaneLogTokens_PinnedInTheSpecs_MatchTheVersion4PassLog` matches each version-4 token
     against the log of that pass): B13 count 13 -> 16 and four tokens (the judgment summary, the
     organized line with `still-pending=0`, a placed maneuver cut, a row named `descent`); B46 the
     summary and the organized line required, any placed maneuver cut forbidden; BDOCK-1 the summary
     (its window 19 to 22 holds 22, its version-3 count too). The flip also moves two other exact windows
     whose produced save's version-3 count equals their window: B11 12 -> 13 and CS-5 16 -> 17,
     pre-registered the same way. Review follow-up: the cell reads a lane as its produced save with
     the template's own trees at their stamped version and the lane's flight forced to version 4,
     plus an analog form for a lane with no produced save; from it B5 11 -> 12 (analog CS-5, the
     transfer | transfer L2 cut at the course correction that every Mun flight of the `b5_decide`
     machine among the fixtures carries), KSS-1 13 -> 16 and CS-6 25 -> 26, with B12, B16, B17,
     B19 to B22 and CS-6c held exact. Every fixture's version-3 against version-4 count, with its
     snapshots loaded (`RowCounts_ForcedVersion3AgainstVersion4_EveryFixtureWithItsSnapshots`), and
     the lanes a flight may still move (B14, B6, B7, B15, V3C, CS-7, RF-21) are in the todo entry.
   - Flown 2026-12-07 (copy lease, stock-minimal; todo PROFILE-SECTION-EDGE-UNKNOWN-ORBIT): B46
     `2026-12-06_2346` PASS (one row, no maneuver cut) and BDOCK-1 `2026-12-07_0013` PASS (22 rows)
     on `496c94ba8`. B13 `2026-12-06_2324` read 15 rows against the pre-registered 16: its Mun park
     lasted 60 s, under the 120 s maneuver gap, so the capture and the descent burn are one maneuver
     (one L4 cut at the capture's start, no parking-orbit row; the fixture's flight parked 181 s).
     That is rule 3.4, so B13 and KSS-1 take 15 to 16. B13 re-flown `2026-12-07_0054` PASS at 15
     (`fdadfceaa`, C# source = `496c94ba8`), the park again 60 s.
   - Harvested: B13's produced save is the fixture `mun-landing-recorded-v4` (6.2), 15 rows, every one
     `splitRuleVersion = 4` and none pending. Re-pinned with it alone: the row pins of versions 2 to
     4 (the same 15 rows under each) and the organized section of `alignment-v4.txt` (every row
     organized after the cold-load pass; 5 of its 6 Mun line edges on a row, the pad time the miss;
     off-edge 4897.3, the L2 course correction, and 22843.0, the approach row). B13's lane keeps
     `mun-landing-recorded` as its host: the lane cells replay a commit by forcing the host's rows
     pending, which over an already-cut save re-judges pieces and places no cut; the forced section
     keeps that host's prediction beside the harvest.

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
Phase 0. Settled: the owner's rulings for version 4 list "escape-then-aim stays one row" with the
other rulings of 2026-12-03, so (a) is the rule, as built.

### 8.2 Ruled 2026-12-04, and one open question

- Braking into a kept orbit after leaving a moon (decision card answered 2026-12-04): "YES, at
  every such braking burn. Leaving a moon and braking into an orbit the ship then keeps starts a
  new row everywhere, not only at home." Taken into 3.6 G2a as the rule: every arriving candidate
  whose stay is real is released from G2a. On the fixtures it moves no kept cut (11.6).
- Open, for the owner of `EffectiveState` and not for version 4 (3.1 LINE): in interbody-route the
  switch continuation hangs on a chain head, so `EffectiveTipRecordingId` jumps to the chain's tip,
  finds a decouple there, and never reaches the continuation. Version 4's line follows it. Whether
  the effective walk should is a separate fix with its own consumers (slot tips, Re-Fly).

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

### 10.1 Revision 3 (2026-12-04)

Two contradictions Phase 0 found (11.3 items 1 and 2), and one rule the design implied but the
code lacked. Each change, before -> after, its reason, and where it is measured (11.5):

1. FENCE through the Old side (3.1). Before: a branch point counted only when its parent was a
   piece of the line. After: also when its parent is the Old side of one of the line's forks, at or
   before that fork's start. Reason: the splitter re-parents a branch point at the rewind instant
   to TIP (`SplitParentLinks.BelongsToTail`), so the separation vanished from the Re-Fly line.
2. The continuation through a supersede row (3.1). Before: the line's continuation at a split was a
   child that is a piece of the line. After: also a child whose supersede row leads to a piece of
   the line; its own snapshot is read. Reason: a Re-Fly that supersedes the continuing child.
3. Tier 5 at a fork that starts at a separation (3.1). Before: a fork fence carried no snapshot.
   After: a fork fence within 2 s after a split fence of the line carries that split's snapshots,
   the epoch tested against the split. Reason: the truncation property (3.2); the fork and the Old
   side share the separation, and production rewind points sit 0.5 s after a breakup.
4. Fence order at one instant (3.1): Split, Undock, Fork, CommittedEnd. Reason: the maneuver before
   a separation and a fork at the same instant reads the separation.
5. The Re-Fly cut and spacing (3.6). Before: every fork start was a row boundary. After: only for
   maneuvers that start at or after it. Reason: a maneuver before it was judged on the rows it had
   before the Re-Fly.
6. Halves on HEAD (3.6). Before: on HEAD alone. After: on HEAD joined with its Old side. Same reason.
7. A burn run ends at a fence (3.1 BURN). Before: the run builder merged an engine-off gap that held
   a fence, then the fence split the merged burn. After: the run ends at the last firing before the
   fence. Reason: 3.1 MANEUVER already says a maneuver never spans a fence; the merged run carried
   the post-fence firing's start back to the fence instant. This moved 3 verdicts (duna-park A1 cut
   2547281412.6 -> 2547281409.6, the burn's real end; the two interbody-route stagings, 11.5).
8. G2a and A6 (3.6, 3.2, 3.4). Before: under variant A, G2a held every candidate after arriving
   from a child whose coast after does not fall, A6 included. After: an A6 whose stay is real is
   released. Reason: owner ruling, braking into a kept orbit at home ends the Return (the Capture
   burn). 3.2 gains its one bounded exception (the stay test reads to the next fence).
9. The 11.3 item 3 readings, adopted into the text as they are, except the tier 5 reading (changed
   by items 1 to 3 above): the EAny reading (3.1 KIND), `unknown-periapsis-after` (3.3, now worded
   O, R or F -> EAny, as the code does), F -> R after an ascent is A4 and R -> R not a correction is
   L1 before A6 (3.4), chain piece edges are not spacing boundaries (3.6), the measured tier's order
   (3.1).
10. The staging inside a departure burn (3.2 shapes): kept as written; the cut is at the first
   firing after the separation. Cost 2 edges.

Not changed: the R4 comparison (verdicts, not only cut sets), the gates of 7.2, every owner ruling
of 1.3, `SplitRuleVersionCurrent` (3), every optimizer and splitter file.

### 10.2 Revision 4 (2026-12-04)

A second review found five blocking problems: two measured readings production never produces,
and three stated properties false against counter-examples. Each was reproduced as a permanent
cell in `SplitRuleV4JudgmentTests` before the fix. Before -> after, and where:

1. Fence order (review finding 1; 3.1 FENCE, tier 5; cell
   `F1_ProductionReFly_TheForksFirstManeuverReadsTheSnapshot_WhateverTheFenceOrder`). Before: the
   fences at one instant were ordered Split, Undock, Fork, CommittedEnd and a coast read only the
   adjacent one, so on the production Re-Fly line the fork's first maneuver read
   `? -> R (-) unknown-side` (the review's shape). After: a cluster read as a set; in the cell's
   shape (a deorbit after the separation) the fork's first maneuver reads
   `O -> F (L2) cut ... decided-by=snapshot/stored`, the same with the order reversed and the same
   as on the whole line.
2. The two-session gate and a committed end (finding 2; 3.1 FENCE, tier 2, 3.2, 7.2; cell
   `TwoSessions_TheFirstCommitsRowsAreByteEqual`). Before: the gate compared A with B, which was
   handed A's own cuts; B' read `F -> ? (-) unknown-side ... decided-by=stored/none fence=650.0`.
   After: a committed end reads the terminal orbit of the piece that ends there; B' reads
   `F -> O (A1) cut at sec=3 ut=310.0 decided-by=stored/terminal fence=650.0 cut`, and the gate is
   A == B' without prior cuts. 3.2 names the four readings and states one session against two.
3. The stay at a committed end (finding 3; 3.2, 3.6 G2a; cell
   `F3_TheStayAtACommittedEnd_ReadsAsTheLineEndDid`). Before: the line's end made a stay real and a
   committed end did not: B' `Guard:G2a:stayReal=False`. After: B' equals A,
   `Kept:cut:stayReal=True`; one session (C) still reads `Guard:G2a`, the stated difference.
4. The held tier past a fence (finding 4; 3.1 tier 3; cells `F4_HeldTier_ReadsNothingFromAfterAFence`
   and `F4_HeadsLastSection_CopiedExtremes_AreNotRead`). Before: a section straddling a fence gave
   the near side its stored extremes (whole `A1 cut decided-by=stored/held fence=270` against the
   Re-Fly line's unknown side), and HEAD's last section kept the extremes `SplitAtUT` copies to both
   halves. After: a fence clips the section on both sides, the section before a fork is clipped,
   and a clipped section is read from its own samples: both lines read
   `F -> ? (-) unknown-side ... decided-by=stored/none fence=270.0`, and on the splitter shape both
   read `F -> O (A1) cut ... decided-by=stored/held fence=2000.0`.
5. Pending rows (finding 5; 1.6). Stated: a pass clears the flag only on a row it judged; the
   NotCommitted Re-Fly provisional is pending from `AddProvisional` and organized by the first pass
   after its merge; a pending row held by a live copy is judged as it stands at the later
   flight's commit, with its end a committed end; a pending route source stays pending. No code
   (nothing is wired).
6. Re-gating (decision 5; 3.2, 7.2, 11.6): R4 and two sessions are gated on the production reading;
   the old reading is a second column. Removed as measurement-only: the Re-Fly cut counted for
   spacing only after it, and halves on HEAD joined with TIP (3.6). Added because the production
   reading needs them: a cut coinciding with an interior boundary is not spaced against it, and
   each prior cut is claimed by one organized maneuver (3.6).
7. G2a (decision 6, owner ruling 2026-12-04; 3.6, 8.2): every arriving candidate whose stay is real
   is released (revision 3: A6 only). Rows moved on the fixtures: none (11.6).
8. The line walk (decision 7; 3.1 LINE): a switch continuation on a chain head is followed after
   the chain's tip (fixture interbody-route, the one fixture switch join); the relation to
   `EffectiveTipRecordingId` and the ERS allowlist is stated; v4 keeps its own walk.
9. 5.4: the old tip keeps its terminal fields (the committed end reads them), with the risk for
   build step 4 and its fallback.

The non-blocking items of the review:

1. The 2 s fork-at-separation window stays a heuristic: production writes a breakup's rewind point
   0.5 s after the split and an undock's at it (11.5 measured 0.50 to 0.68 s after the snap); a
   structural link through the rewind point is not used because the reaper clears
   `BranchPoint.RewindPointId`.
2. Spacing against the line's end reads a row boundary that lies after the fence; under the
   production reading the row boundaries it reads are the rows as they are (the Re-Fly cut, the
   committed end), so 3.2 states the truncation property for kind decisions and lets the row-shape
   rules read the rows (the 3 R4 differences of 11.6).
3. The line against `EffectiveTipRecordingId` on Board and EVA hops: by design (3.1 LINE); a
   comparison cell in 7.3 step 3 pins every other hop.
4. `PlaceSplitOutsideDiscontinuity` (RecordingOptimizer.cs:834): the judgment does not model the
   time-jump windows, so the edge counts are an upper bound; a burn edge is a physics instant and
   lies inside a window only if a jump starts during a burn. Not measured (11.4); the version-4 row
   pins through the real scan (7.3 step 4) will show any cut the placement moves or refuses.
5. The two interbody-route staging edges and the jool-return G1a edge: unchanged and named in 11.1;
   on the production Re-Fly line from those stagings the fork's L1 is also dropped by spacing
   against the Re-Fly cut (the 3 R4 differences of 11.6).

### 10.3 Revision 5 (2026-12-04)

A third clean review of revision 4 found three design-blocking problems and small gaps. Each was
reproduced before its change (a failing cell or a mutation); the changes are text and measurement,
not new cut rules, and no verdict on any fixture moved (11.7).

1. The pending flag at the first stamp (finding 1; 1.5, 1.6, 1.7, 7.3). Before: 1.6 set
   `SplitPending` only in `StampSplitRulesAtCommit` and called the in-flight tree save "not a
   committed row; unchanged". Verified in code: every in-flight save stamps the live trees
   (ParsekScenario.Save.cs:472, :873), so at the commit `StampSplitRulesAtCommit` stamps nothing
   (SplitRules.cs:151) and the row would read organized. After: the flag is set wherever a row is
   first stamped version 4, by both helpers (all five call sites listed), copied beside the version
   by the copy and the split halves; the saved-before-commit cell is a step-4 cell and step 5 waits
   for it.
2. Several commit ends (finding 2; 3.1 FENCE, 3.2, 3.6, 3.9; `SplitRuleV4.LineInput`). Before: one
   `CommittedEndUT` meant both "the commit's line end" and "the organized rows end here", and
   `JudgeOrganized` re-judged everything before it; a line holding two commits that no pass judged
   could not be read (reachable: an in-flight commit skips its pass while a Re-Fly marker or merge
   journal is live, then the ship is flown again). After: `CommitEnds` (a list, each a line end for
   what is before it) and `OrganizedUntilUT` (separate; `JudgeOrganized` is gone, B' is simply no
   organized end). Cell `CommitEnds_TwoCommitEnds_PendingRowsBetween_EachReadAsItsCommitAlone`:
   with one commit end only, commit 2's deorbit reads `None:KeepsKind:keeps-kind`, with both
   `L2:Kept:cut:1180`, equal to commit 2 alone.
3. The Re-Fly's end and a commit end beside a split (review answer 2b; 3.1, 3.6, 5.3). Before: the
   Re-Fly's HEAD end was a committed end, and a committed end read as a real end whatever stood
   beside it, so an A6 whose orbit the Re-Fly cut short was kept (B' `cut`) where the whole line
   holds it (`G2a`). The reading was wrong: the commit that organized HEAD saw the separation
   there, not a line end. After: HEAD's end is the organized end, not a commit end; and a commit
   end reads as a line end only when no split, undock or fork stands in its cluster. Cell
   `CommitEnds_ACommitEndBesideASplitAndAFork_ReadsTheSplit` (reproduced on revision 4:
   `Expected: G2a Actual: cut`). F1's head side now reads the separation's snapshot (it read HEAD's
   own terminal orbit under revision 4).
4. The R4 gate (finding 3; 3.2, 7.2). Before: the gated column compared kept cuts handed in as
   prior cuts with themselves (108 of 108 under any mutation). After: the gate is the verdict column
   from the organized end on where the fork repeats the flight, the 3 interbody-route spacing
   differences named and accepted, anything else failing; 108 of 108 is a labelled sanity line.
   Under the reviewer's mutation (the fence cluster read from the adjacent fence only) the gate
   fails: `verdicts from the organized end on equal 34 of 54; ... not accepted 20`.
5. Cells for the pieces no cell guarded (each mutated once, 11.7): the checkpoint clip, the
   per-commit version-2 cut set, a maneuver's after-side terminal at a commit end, a cut exactly at
   a commit end (decided: spaced, as A spaces it at its line end; 3.6), the chain-head
   continuation of `BuildLines`. `ViewAt` in the version-2 agreement is removed: no input can
   change its answer (3.2, THE VERSION-2 VIEW).
6. The old tip's terminal fields (review answer 2a; 1.7, 5.4). They are commit evidence, not an
   ending: on a version-4 recording with a chain successor, crew end states are Unknown, the merge
   partner take-over skips it (its finder only skips a child branch point today), the live
   take-over drop never reaches it; the link drops its predicted part only. Rows and cells in 1.7,
   5.4 and 7.3 step 4. 1.7 also lists the terminal-spawn supersede marks.
7. The 1.0.3 downgrade facts of review point 6 (6.3): steps 1 to 4 change nothing 1.0.3 can see;
   after step 5, 1.0.3 drops `splitPending`, and its same-id replace of a flown-again version-4
   tip makes one uncut row (accepted).

Not changed: review point 5 (`EffectiveTipRecordingId` on interbody-route jumps to a chain tip and
misses the switch continuation on the head): not reproducible on current code (a split moves a
branch point at or after the cut to the second half), most likely an older build's shape; its
consequence is a stale slot tip, not a version-4 question.

### 10.4 Revision 6 (2026-12-04)

A diff review of revision 5 (02ddd8582) found one blocking gap and three notes. One line each:

1. BLOCKING, the commit ends had no production source (1.5, 1.6, 3.1, 3.9, 5.4, 6.1): a stored
   marker `splitCommitEnd` (additive optional key, no bump) set at each commit by `MarkCommitEnds`
   on each line's last pending version-4 piece, read back by the one derivation
   `SplitRuleV4.LoadCommitFacts` (commit ends and the organized end from the stored keys alone;
   no existing fact is exact, 1.6 says why); both keys and fields are in the codec, set by nothing
   until step 4; cell `StoredCommitFacts_TwoCommitsNoPass_ThroughTheCodec_Commit1ReadsAsRightAfterCommit1`.
2. Note 1, EVA and debris pending forever (1.5, 1.6, 1.7): the stamp flags them (the pass must
   still run their version 1 and 2 rules once) and `ClearPendingAfterPass` clears them when the
   pass's rounds covered them; 1.7 no longer says debris are not version 4; cell
   `Pending_EvaAndDebris_ClearedByThePassThatCoveredThem_NeverLineStarts`.
3. Note 2, Undock and Fork unguarded: one theory case each for a split, an undock and a fork
   alone at a commit end (`CommitEnds_AnUndockOrAForkAlone_OfTheCommitsRows_IsReadNotTheLineEnd`).
4. Note 2, the fence not bound to the commit (3.1): a split, undock or fork counts against a
   commit end only when the recording it was recorded on started before the commit end
   (`Fence.RecordedFromUT`, `CommitsOwn`), and every reading from before the commit end drops a
   later flight's fence; cell `CommitEnds_ALaterFlightsSplitAtTheCommitEnd_LeavesCommit1sReadingUnchanged`.
5. Note 3, 5.4 contradicted itself: the link's writes to the old tip are listed in full (the spawn
   stamp, the predicted part, the chain fields of an unchained old tip), and 7.3 step 4's
   exception list gains the chain fields.
6. Note 3, the finder edit ungated (1.7, 5.4): gated on version 4 through `IsLinkedOldTip`, false
   for every version 1 to 3 recording; cell `LinkedOldTip_OnlyAVersion4PieceWithAChainSuccessor`.

Phase 0 tables unchanged (11.8).

### 10.5 Revision 7 (2026-12-04)

A diff re-review of revision 6 (e0de02a72) found one blocking gap and four notes. One line each:

1. BLOCKING, the merge guard could glue commit 2's appended row onto commit 1's (1.5, 3.9): the
   pure `SplitRuleV4.MergeRefusal`, called from `CanAutoMerge`'s version-4 branch, refuses a join
   with an organized row (the stored fact after the judging pass, every later pass and every cold
   load), a join whose first row carries `SplitCommitEnd` (from the commit to the end of that
   pass, which clears the marker only after its rounds) and a join at the cut set; cell
   `MergeGuard_TwoCommitsCoastingAcrossTheCommitEnd_RefusedAfterCommit2_AfterAPass_AndAfterALoad`.
2. Note 1, a Re-Fly of a pending HEAD (5.3): the code order was read (`MergeDialog` runs the pass
   at MergeDialog.Commit.cs:140 before `TryCommitReFlySupersede` at :157, whose journal splits),
   so the origin is organized as its own commit's line; the residual case (a skipped line) is
   closed by `OrganizeHeadAtSplit` in the splitter; cell
   `ReFlyHead_OrganizedBeforeTheSplit_OrAtTheSplit_AndTheSupersededTipCleared`.
3. Note 2, two cells read a commit end at the organized end: `CommitEnds_TwoCommitEnds_...` and
   `TwoSessions_...` now take their production readings from `LoadCommitFacts` over stored rows
   (an organized end, never a commit end, where the earlier commit's pass ran).
4. Note 3, the appended piece and the marker (5.4, 7.3 step 4): it starts with `SplitCommitEnd`
   false (`StartAppendedPiece`; a DeepClone of the live copy would inherit it), asserted in the
   merge-guard cell.
5. Note 4, a superseded TIP kept a moved marker (5.3, 1.6, 6.1): `SupersedeCommit` clears the
   flag and the marker on every row it supersedes (`ClearOnSupersede`), asserted in the Re-Fly
   cell.

Phase 0 tables unchanged (11.9).

### 10.6 Revision 8 (2026-12-04)

A re-review of revision 7 (5c648149c) found one blocking gap and three notes. One line each:

1. BLOCKING, an EVA or debris pair had neither refusal (1.5, 1.6, 3.9, 5.4): `MarkCommitEnds` now
   marks every pending version-4 row that ends its own path (`PathSuccessors`, the walk
   `BuildLines` reads; not an Old side), whatever its kind, and is the only writer (the 5.4
   append writes none); cell `MergeGuard_ARowFlownAgainAcrossTheCommitEnd_EveryRowKind_RefusedAtTheCommitEndOnly`
   (EVA, debris, vessel); the two-commits-no-pass and stored-facts cells read the same commit
   ends as before (their trees hold vessels only).
2. Found while closing it (3.1 LINE): a judged row whose only predecessor is debris (a debris
   piece past its lifetime continued as a plain segment) lay on no line and stayed pending
   forever; it starts its own line; cell `BuildLines_AJudgedRowReachedOnlyFromDebris_StartsItsOwnLine`.
3. Note 1, a join at the commit end told from one after it: the new cell appends two pieces of
   one later flight; the join between them is not refused.
4. Note 2, HEAD's marker (5.3): `OrganizeHeadAtSplit` clears it (it did), now asserted with a
   marker on HEAD.
5. Note 3, the source-order gate (7.3 step 4): required, and written now as a test-only source
   cell, `ReFlyMerge_RunsThePassBeforeTheSplit_SourceOrder`.
6. The dead half of "organized" (the second row): kept, it errs toward refusing; one comment line
   in `MergeRefusal` and a sentence in 3.9.
7. Section 12, the list carried into the build.
8. Fix-up after the confirm review (3.1 LINE STARTS): an EVA or debris predecessor reaches only
   when it lies on a line, an Old side never does, a fork starts one line; the line invariant is
   asserted in every judgment cell and over every fixture, where it found the whole-chain Re-Fly
   fork of refly-autopilot-recorded on no line (now its own line, no maneuver on it).

Phase 0 verdicts unchanged; one fixture line added (11.10).

## 11. Phase 0 results (2026-12-04)

Phase 0 of 7.2, run on the branch that carries the Mission Profile steps 4.8.1 to 4.8.3. The
judgment is pure code in the Recording module (`Recording/SplitRuleV4.cs`, `SplitRuleV4.Facts.cs`)
with its unit cells (`SplitRuleV4JudgmentTests`); only the measurement test
(`SplitRuleV4Phase0Tests`) and those cells call it. No dispatch, save key, version stamp or
`SplitRuleVersionCurrent` changed; `RecordingOptimizer*.cs` and `CommittedListOptimizer*.cs` are
unchanged. Every number below is over the committed fixtures only. The measurement writes its
tables only when `PARSEK_SPLITV4_PHASE0_DIR` is set and asserts only that it ran (at least 50
fixtures, the judgment deterministic per line).

### 11.1 The edge count again (section 2 re-run)

The Profile's 4.8 steps moved the edges: 146 lines, 402 edges (394 before). Row boundaries within
2 s of an edge:

| Rows | 2026-12-03 (section 2) | 2026-12-04 |
|---|---|---|
| committed | 97 | 99 |
| version 2 | 119 | 121 |
| version 3 | 210 | 211 |
| version 4, variant W, no snapshot tier | 233 | 235 |
| version 4, variant A, no snapshot tier | 214 | 216 |
| version 4, variant A, snapshot tier | 220 | 222 |
| version 4, variant W, snapshot tier | 239 | 241 |
| version 4, variant A, snapshot and measured tiers | - | 224 |
| version 4, variant W, snapshot and measured tiers | - | 243 |

By kind of edge (gates are judged against the new version-3 column):

| Edge | edges | committed | v2 | v3 | W | A | A + snap | W + snap | A + snap + meas | W + snap + meas |
|---|---|---|---|---|---|---|---|---|---|---|
| Orbit > Transfer | 70 | 1 | 1 | 35 | 56 | 37 | 37 | 56 | 37 | 56 |
| Transfer > Orbit | 59 | 1 | 1 | 17 | 23 | 23 | 23 | 23 | 25 | 25 |
| Prelaunch > Ascent | 49 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
| Ascent > Circularization | 46 | 31 | 46 | 46 | 46 | 46 | 46 | 46 | 46 | 46 |
| Circularization > Orbit | 46 | 1 | 1 | 39 | 35 | 35 | 41 | 41 | 41 | 41 |
| Prelaunch > Flight | 20 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
| Prelaunch > SuborbitalHop | 17 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
| SuborbitalHop > Reentry | 16 | 7 | 13 | 13 | 13 | 13 | 13 | 13 | 13 | 13 |
| Flight > SurfaceStay | 15 | 11 | 11 | 11 | 11 | 11 | 11 | 11 | 11 | 11 |
| Transfer > Reentry | 11 | 11 | 11 | 11 | 11 | 11 | 11 | 11 | 11 | 11 |
| Docked > Flight | 8 | 8 | 8 | 8 | 8 | 8 | 8 | 8 | 8 | 8 |
| Orbit > Rendezvous | 8 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
| Rendezvous > Docked | 8 | 8 | 8 | 8 | 8 | 8 | 8 | 8 | 8 | 8 |
| Docked > Orbit | 7 | 7 | 7 | 7 | 7 | 7 | 7 | 7 | 7 | 7 |
| Prelaunch > Docked | 5 | 5 | 5 | 5 | 5 | 5 | 5 | 5 | 5 | 5 |
| Ascent > Orbit | 4 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
| SurfaceStay > Docked | 3 | 3 | 3 | 3 | 3 | 3 | 3 | 3 | 3 | 3 |
| Deorbit > Reentry | 2 | 2 | 2 | 2 | 2 | 2 | 2 | 2 | 2 | 2 |
| Orbit > Deorbit | 2 | 0 | 0 | 2 | 2 | 2 | 2 | 2 | 2 | 2 |
| Reentry > SurfaceStay | 2 | 2 | 2 | 2 | 2 | 2 | 2 | 2 | 2 | 2 |
| Ascent > Injection | 1 | 1 | 1 | 1 | 1 | 1 | 1 | 1 | 1 | 1 |
| Descent > SurfaceStay | 1 | 0 | 1 | 1 | 1 | 1 | 1 | 1 | 1 | 1 |
| Injection > Transfer | 1 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
| Orbit > Descent | 1 | 0 | 0 | 0 | 1 | 1 | 1 | 1 | 1 | 1 |

Variant A with the snapshot tier against version 3: 14 edges gained (Transfer > Orbit 6 captures
at bop, gilly, ike, laythe-bop, mun-landing and pol; Orbit > Transfer 5; Circularization > Orbit 2
at depot-route and its career twin; Orbit > Descent 1 at mun-landing), 3 lost, each named:

- Orbit > Transfer, interbody-route at 6625989 and 6655237: a stage separates 6 to 8 s after the
  departure burn starts; the part before the fence is O -> O by the snapshot, the L1 cut sits at
  the fence (6625997.2, 6655243.0), beyond the 2 s join. Predicted by section 2.
- Orbit > Transfer, jool-return at 28818168: G1a holds the Laythe departure onto a clear Jool
  orbit. Predicted by section 2 (the cost of variant A, 8.1).

Variant A without the snapshot tier loses 4 more Circularization > Orbit edges (the bdock
insertions whose payload separates about 1 s after the burn), as section 2 says.

Candidates of variant A with the snapshot tier (373 maneuvers on 178 judged lines; 31 with an
unknown side, 73 keeping their kind, 53 corrections):

| Rule | total | lost to a fence | spacing | guard | v2 refused | halves | kept |
|---|---|---|---|---|---|---|---|
| A1 | 54 | 2 | 7 | 1 | 0 | 0 | 46 |
| A2 | 50 | 0 | 0 | 28 | 0 | 0 | 22 |
| L1 | 97 | 2 | 0 | 52 | 0 | 0 | 45 |
| L2 | 15 | 0 | 0 | 0 | 0 | 0 | 15 |
| all | 216 | 4 | 7 | 81 | 0 | 0 | 128 |

Guards, variant A with the snapshot tier: G1 9, G1a 22, G2 21, G2a 1, G3 28 (variant W: G1 9, G2
21, G3 29, 149 kept). Deciding tiers: snapshot 18, terminal 24, held 8; with the measured tier,
measured 11 and held 0 (the measured tier is read before the held altitude, so it answers the
same 8 coasts and 3 more). The snapshot tier gains 7 candidates a fence had lost. Decision delay
of a kept cut: median 28 s, 90th percentile 6261 s, 16 over an hour. Off-edge kept cuts (R6): 24
(A1 orbit 4, L1 transfer 8, L2 transfer 12). R11 (a version-2 cut that exists only because of a
version-4 cut): 0. R13 (evidence after a switch-continuation start): 0, and no fixture line has a
switch-continuation piece with a burn, so the count says little (2.2). R9: no row boundary inside
a predicted section, at the flown / predicted seam or after the last flown section, for the
committed rows (88), version 2 (117), version 3 (209) and the version-4 cuts (128).

### 11.2 Gates

| Gate (7.2) | Result |
|---|---|
| No edge kind fewer boundaries than version 3 unless each loss is named | PASS: no kind is below version 3 under variant A with the snapshot tier (Orbit > Transfer 37 against 35, Transfer > Orbit 23 against 17, Circularization > Orbit 41 against 39); the 3 individual losses are named in 11.1 |
| Re-aim green on every fixture tree and the synthetic shapes | PASS for variant A: 21 trees re-aim under version 2 (82 fixtures, 120 trees) and all 21 keep the same verdict and loiter cuts. Variant W loses 5 (dres, eeloo, eve-gilly, eve-orbit, moho: the escape-then-aim departures of 8.1). The two reviewer shapes are not re-aim missions even under version 2 (`ReaimClassifier` returns faithful for both), so that cell is equal by construction; the judgment cells pin their verdicts instead (escape then aim: one row under A with G1a, G2:Minmus, G3:Mun; the escape cut at 3000 under W; multi-kick: one cut, at the kick that meets the Mun) |
| R3 and R4 green on a fence-spanning maneuver and the real supersede shape | R3 PASS: 53 lines with cuts, the cut set equal before and after cutting at every entry. R4 synthetic fence-spanning maneuver and fence inside a burn PASS. R4 on the real splitter shape FAIL: 68 fence runs (44 through `RecordingTreeSplitter.SplitOriginAtRewindUT`, 24 at a recording change), 35 equal, 33 different, all 33 splitter runs and all one cause (11.3 item 1). The 4 committed supersede rows (refly-a and its two variants, refly-split-crewed-merged) are equal, but neither side holds a candidate there. Revision 3 (11.5): 102 of 108 equal, cut set 108 of 108, still FAIL as compared, 6 differences of one named shape |
| Two-session first-commit rows byte-equal | PASS: the first commit's rows cut alone and cut with both commits (committed end as a fence, the first commit's cut as an organized prior cut) are byte-equal; the second flight's burn is judged as new. Revision 4: this gate compared A with itself (B was handed A's cuts); re-gated as A == B' in 11.6 |

### 11.3 Where a rule as written gave a result the design did not predict

1. The snapshot tier against the truncation property (3.1 ORBIT FACTS tier 5, 3.2, 5.3). Tier 5
   reads only at "a fence of the split kind". On the Re-Fly shape the split's branch point moves
   to TIP and the line's fence there is the fork start, which is not of the split kind, so the
   maneuver that ends at the separation loses its snapshot evidence: decided on the whole line,
   unknown on the HEAD + fork line. All 33 R4 differences are this: bdock (382.2, 692.8, 9257.3),
   depot-route (1303.3, 2554.2), duna-one 63966890.8, duna-park 2547281412.6, interbody-route
   (6625997.2, 6655243.0, 42875327.9, 63828957.5); whole-line verdicts A1 kept 18, A1 spacing 6,
   keeps-kind 9, all Unjudged on the Re-Fly line. The design states both rules; it does not say
   whether the fork fence at a separation reads that separation's snapshot. Not changed.
2. Variant A and A6 (3.2 shape row "Return from the Mun, braking burn, then the orbit is kept",
   3.4 A6, 3.6 G2a). After arriving from a child, G2a holds every candidate whose coast after does
   not fall, so the A6 braking burn of that row is never cut under A; only W cuts it. The revision-2
   cell `A6_ReturnFromTheMun_BrakingIntoAKeptOrbit_VariantWCuts_VariantAHoldsByG2a` pinned the
   behaviour as written (revision 3 replaces it, 10.1 item 8). No fixture has an A6 candidate.
3. Readings taken where the text allows more than one (each pinned by a cell): tier 5 reads at a
   split fence and at an undock that is also a split, not at a plain undock or a fork; a coast
   entered from the parent's SOI reads escaping with an unknown periapsis; O or R -> escaping with
   an unknown periapsis is not a candidate (`unknown-periapsis-after`, 0 in the fixtures); F -> R
   after an ascent is A4; R -> R that is not a correction is L1 before A6 is tested; chain piece
   edges are not row boundaries for spacing; the measured tier (when on) is read after the terminal
   orbit and before the held altitude, and it has no orientation, so it cannot run the encounter
   test (its coasts reach a child only by an SOI change).
4. Three judgment errors found and fixed during Phase 0, none a rule change: the coast after a
   departure now runs across the planet's own moons on the way out (3.1 COAST; eve-orbit and
   eve-gilly pass the Mun, and G1a then holds them, which keeps their re-aim); the terminal orbit
   is read when the line's last recording only released other vessels at an earlier branch point
   (5.1 "the line ends there"; seven captures at duna-ike, duna-ike-career, eve-gilly, jool-bop,
   jool-laythe, jool-pol and jool-vall moved from unknown to decided); sections are read in time
   order across pieces (interbody-route, a chain head that also holds the instant its later switch
   continuation starts).

Items 1 and 2 are changed by revision 3 (10.1) and re-measured in 11.5; item 3's readings are
adopted into section 3 (10.1 item 9).

### 11.5 Revision 3 re-run (2026-12-04)

The same measurement, same fixtures, after the changes of 10.1. Old numbers are 11.1 to 11.3.

R4 on the real splitter shape, verdicts compared as before (rule, status, cut instant of every
maneuver before the fence; not loosened). The splitter now runs at two rewind instants: the
fence's own (as before) and 0.5 s after it (production's breakup rewind point), snapped to the
first sample at or after it (offsets min 0.500, median 0.660, max 0.680; 4 runs skipped, one
fixture with no sample within 2 s).

| | revision 2 (11.2) | revision 3 |
|---|---|---|
| fence runs compared | 68 | 108 (112 attempted, 4 skipped) |
| recording change | 24 / 24 equal | 24 / 24 equal |
| splitter at the fence | 44 runs, 11 equal, 33 different | 44 runs, 41 equal, 3 different |
| splitter at +0.5 s | not run | 40 runs, 37 equal, 3 different |
| all | 35 equal, 33 different | 102 equal, 6 different |
| kept cut set before the fence equal | not reported | 108 of 108 |
| committed supersede rows | 4 / 4 equal | 4 / 4 equal |

Attribution at the fence's own instant: changes 1 to 4 of 10.1 alone leave 20 different (18 A1
spacing against the Re-Fly cut: bdock 692.8 x6, 9257.3 x2, depot-route 1303.3 and 2554.2 x8,
duna-park x2; and the two interbody-route staging spans); changes 5 to 7 remove 17 of them.
The 6 left are one maneuver at both offsets on three fixtures (bdock-recorded, its career twin and
bdock-second-dock-recorded, line a32f62f5, A1 362.9 to 382.2, fence 382.2): the whole line drops
it by spacing against the line's end at 387.0 (4.8 s after the fence), the Re-Fly line by the
halves (TIP ends at 387.0). Same cut set (none), different refusal: the weakest true property of
3.2. GATE: FAIL as compared (6 different), with every difference named and the cut set equal.

Edge table: every total and every kind is identical to 11.1 (402 edges; committed 99, version 2
121, version 3 211, W 235, A 216, A + snap 222, W + snap 241, A + snap + meas 224, W + snap + meas
243). The 3 named losses and 14 gains are the same edges; one loss moved its cut: interbody-route
6625989 now has its L1 cut at 6626001.0, the first firing after the staging (was 6625997.2, the
fence), still beyond the 2 s join; interbody-route 6655237.3 and jool-return 28818168.0 (G1a) as
before. Three verdicts moved, none an edge: duna-park A1 cut 2547281412.6 -> 2547281409.6 (its L1,
G1a, now starts 2547281415.1); interbody-route line 400394 maneuver [6625990.1, 6625992.9]
keeps-kind, L1 cut 6626001.0; line 3daf0cff maneuver [63828954.5, 63828956.0] keeps-kind, L1 G1a
at 63828959.7.

Candidates and guards (variant A, snapshot tier): identical to 11.1 (all 216, lost to a fence 4,
spacing 7, guard 81, v2 refused 0, halves 0, kept 128; G1 9, G1a 22, G2 21, G2a 1, G3 28). G2a's
one hold is the A2 Duna capture after Ike, with a real stay after it; A6 candidates released by a
real stay: 0. Deciding tiers snapshot 18, terminal 24, held 8; decision delay median 28 s, 90th
percentile 6261 s, 16 over an hour; R6 24 off-edge (A1 4, L1 8, L2 12); R11 0; R13 0: all as
11.1.

Other gates, old beside new: re-aim A 0 regressions (was 0), W 5 (same five), 21 re-aimable trees
(same); R3 79 fixtures, 178 lines, 53 with cuts, cut set equal at every entry (same; the extra
version-3-rows reading still differs on 5 lines); R9 0 in every column (88 / 117 / 209 / 128, same);
two-session first-commit rows byte-equal (same); the reviewer shapes unchanged.

### 11.6 Revision 4 re-run (2026-12-04)

The same fixtures after the changes of 10.2. Every table was written twice, before and after the
last change (the section before a fork clipped), and the two runs are byte-identical.

R4 on the real splitter shape, production reading (HEAD organized, the whole line's cuts at or
before the committed end as prior cuts, the committed end at the fork's start), with the old
reading beside it:

| | production reading (gated) | old reading (HEAD pending; reported) |
|---|---|---|
| fence runs compared | 108 (112 attempted, 4 skipped: no sample within 2 s) | 108 |
| kept cut set at or before the fence equal | 108 of 108 | 77 of 108 |
| verdicts before the fence equal | organized, not judged again | 77 of 108 (recording change 24 / 24, splitter at the fence 31 / 44, at +0.5 s 22 / 40) |
| fork = same flight: verdicts from the committed end on equal | 51 of 54 | - |

The 3 production differences are one shape on interbody-route: a staging inside the departure
burn is the fence, and the fork's L1 cut (whole line: kept at 6626001.0 for the fence 6625997.2 at
both offsets; kept at 6655243.0 for the fence 6655243.0 at +0.5 s) lies under 45 s after the Re-Fly
cut, a real row boundary on that line, so spacing drops it (`short-row near 6625997.2`,
`near 6625997.9`, `near 6655243.7`). The old reading lost 31 runs because revision 4 removed the
two measurement-only rules (10.2 item 6): with HEAD judged again, the Re-Fly cut now spaces its
own last maneuver (bdock 692.8, 9257.3, depot-route 1303.3 and others), and without the halves
rule on HEAD joined with TIP the bdock 382.2 maneuver is kept on the Re-Fly line where the whole
line drops it by spacing; production judges neither. GATE: PASS on the production reading (kept
cut sets 108 of 108).

Two sessions:

| | A == B (prior cuts) | A == B' (committed end only) | A == C (one session) |
|---|---|---|---|
| synthetic shape (2.2), verdicts and rows | True | True | False: C reads the insertion at 310 `F -> ? unknown-side` |
| fixture switch joins (1: interbody-route ffffab0a, committed end 49217516.4), kept cuts | - | 1 of 1 | 1 of 1 |
| same, verdicts before the committed end | - | 1 of 1 | 0 of 1: C reads the A2 Duna capture 49217480.2-49217512.2 decided and held by G3 (Kerbin); A and B' read it unknown-side |

GATE: PASS (A == B' everywhere, the first commit's rows byte-equal). The fixture join needed the
chain-head continuation of 3.1; before it, the fixtures held 0 switch joins and the gate was only
synthetic.

G2a, the owner ruling of 2026-12-04, against the revision-3 setting (A6 only): 177 lines, 0 lines
whose kept cuts differ. The one candidate it touches is duna-one's A2 Duna capture at 70960683.3
(line 1ccdb192/5d68d429): revision 3 held it by G2a; now its real stay releases it and G3 holds it.
Guards, variant A with the snapshot tier: G1 9, G1a 22, G2 21, G2a 0, G3 29 (revision 3: G2a 1,
G3 28).

Everything else is as in 11.5: the edge table (every kind and every total: 402 edges; committed 99,
version 2 121, version 3 211, W 235, A 216, A + snap 222, W + snap 241, A + snap + meas 224,
W + snap + meas 243; the same 3 named losses and 14 gains); candidates (216, lost to a fence 4,
spacing 7, guard 81, v2 refused 0, halves 0, kept 128); deciding tiers snapshot 18, terminal 24,
held 8; decision delay median 28 s, 90th percentile 6261 s, 16 over an hour; R6 24 off-edge; R11
0; R13 0; R9 0 in every column; re-aim A 0 regressions, W 5, 21 re-aimable trees; the reviewer
shapes. One count moved: the judged lines are 177 (were 178), because the chain-head switch
continuation of interbody-route now joins the line it continues; R3 177 lines, 53 with cuts, cut
set equal at every entry (the version-3-rows reading still differs on the same 5 lines).

### 11.7 Revision 5 re-run (2026-12-04)

The same fixtures after the changes of 10.3 (scratchpad directory splitv4-rev5). The edge table,
R3, the re-aim table, R9, the two-session fixture table and the G2a table are byte-equal to
revision 4's; r4.md differs only in its gate lines.

R4 on the real splitter shape, production reading (HEAD organized to the fork's start, its cuts the
prior cuts; no commit end at HEAD's end):

| | count |
|---|---|
| GATE: fork = same flight, verdicts from the organized end on equal | 51 of 54 |
| accepted differences (an L1 spaced from the Re-Fly cut, interbody-route-recorded: fence 6625997.2 at the rewind instant and +0.5 s, fence 6655243.0 at +0.5 s) | 3 |
| not accepted | 0 |
| sanity, circular (the whole line's cuts handed in): kept cuts at or before the organized end equal | 108 of 108 |

Under the reviewer's mutation (`FenceCluster` reads the adjacent fence only): `verdicts from the
organized end on equal 34 of 54; accepted differences 0 ...; not accepted 20`, the sanity line
still 108 of 108; the test fails `Expected: 0 Actual: 20`. GATE: PASS, and it bites.

Two sessions: fixtures 79, switch joins 1, A == B' 1 of 1 (kept cuts and verdicts), A == C kept
1 of 1, verdicts 0 of 1 (as 11.6). Synthetic: A == B == B' rows byte-equal; two commit ends: each
stretch equals its commit alone.

Mutations, one line each, `SplitRuleV4JudgmentTests` (71 cells):

| Mutation | Failing cell, line |
|---|---|
| a commit end beside a split, undock or fork read as a line end (revision 4) | `CommitEnds_ACommitEndBesideASplitAndAFork_ReadsTheSplit`: `Expected: Guard:G2a Actual: Kept:cut`; F1: `Expected: Snapshot Actual: Terminal` |
| only the first commit end read as a line end | `CommitEnds_TwoCommitEnds_...`: `Expected: L2:Kept:cut:1180 Actual: None:KeepsKind:keeps-kind:0` |
| the checkpoint clip removed | `CheckpointClip_...`: `Expected: G2a Actual: cut` |
| the version-2 cuts before a commit end read from the whole view | `CommitView_...`: `Expected: A1:Spacing:short-row near 150.0 Actual: A1:Kept:cut` |
| the maneuver after-side terminal at a commit end removed | `CommitEnds_ABurnThatEndsAtTheCommitEnd_...`: `Expected: A1 Actual: None` |
| a cut at a commit end exempt from spacing (revision 4) | the same cell: `Expected: A1:Spacing:short-row near 260.0 Actual: A1:Kept:cut`; F1 |
| the chain-head continuation of `BuildLines` removed | `BuildLines_ASwitchOnAChainHead_ContinuesTheChainsTip`: two lines (`h,t(chain)` and `k`), `Sequence contains more than one element` |

### 11.8 Revision 6 re-run (2026-12-04)

Every Phase 0 table (edge table, R3, R4, R9, re-aim, two-session fixtures, G2a switch) is byte-equal
to revision 5's (scratchpad directory splitv4-rev6). R4, production reading: 51 of 54, accepted
differences 3, not accepted 0; under the fence-cluster mutation `34 of 54; accepted differences 0;
not accepted 20` and the test fails `Expected: 0 Actual: 20`.

Mutations, one line each, `SplitRuleV4JudgmentTests` (78 cells):

| Mutation | Failing cell, line |
|---|---|
| `FenceKind.Undock` removed from `TryCommitLineEnd` | `CommitEnds_AnUndockOrAForkAlone_...(kindValue: 1)`: `Expected: Not Terminal Actual: Terminal` |
| `FenceKind.Fork` removed from `TryCommitLineEnd` | the same cell, `(kindValue: 2)`, same line |
| `CommitsOwn` off (a later flight's fence counted) | `CommitEnds_ALaterFlightsSplitAtTheCommitEnd_...` and the three theory cases: `Actual: None:Unjudged:unknown-side:0:stored/none` |
| the marker not read by `LoadCommitFacts` | the stored-facts cell `Expected: [340] Actual: []`; the later-flight cell `Expected: [260] Actual: []` |
| the marker not written by the codec | the stored-facts cell `Expected: True Actual: False` |
| EVA and debris never cleared | `Pending_EvaAndDebris_...`: `Expected: 2 Actual: 0` |
| `IsLinkedOldTip` without the version gate | `LinkedOldTip_...`: `Expected: False Actual: True` |
| a split's `RecordedFromUT` not set | `CommitEnds_ALaterFlightsSplitAtTheCommitEnd_...` |

### 11.9 Revision 7 re-run (2026-12-04)

Every Phase 0 table (edge table, R3, R4, R9, re-aim, two-session fixtures, G2a switch) is byte-equal
to revision 6's (scratchpad directory splitv4-rev7). R4, production reading: 51 of 54, accepted
differences 3, not accepted 0; under the fence-cluster mutation `34 of 54; accepted differences 0;
not accepted 20` and the test fails `Expected: 0 Actual: 20`.

Mutations of the revision 7 code, one line each, `SplitRuleV4JudgmentTests` (80 cells):

| Mutation | Failing cell, line |
|---|---|
| `MergeRefusal` without the "organized" refusal | `MergeGuard_...`: `Expected: organized Actual: (null)` |
| `MergeRefusal` without the "commit-end" refusal | `MergeGuard_...`: `Expected: commit-end Actual: (null)` |
| `StartAppendedPiece` keeps the marker | `MergeGuard_...`: `Expected: False Actual: True` |
| `OrganizeHeadAtSplit` a no-op | `ReFlyHead_...`: `Expected: 2000 Actual: NaN` |
| `ClearOnSupersede` a no-op | `ReFlyHead_...`: `Expected: False Actual: True` |
| `LoadCommitFacts` yields no organized end | `TwoSessions_...`, `CommitEnds_TwoCommitEnds_...`, `ReFlyHead_...`: `Expected: 650 Actual: NaN`, `Expected: 2000 Actual: NaN` |

### 11.10 Revision 8 re-run (2026-12-04)

Every Phase 0 table is byte-equal to revision 7's (scratchpad directory splitv4-rev8), so the line
start change of 3.1 moves no fixture line. Two new uncalled methods are pinned (`PathSuccessors`,
`CoveredId`; bound 482 to 484).

Fix-up (scratchpad directory splitv4-rev8b). The line invariant over every fixture
(`Phase0_LineInvariant_EveryJudgedRowOnExactlyOneLine`, table line-invariant.md): 79 fixtures, 116
trees, 178 lines, 289 judged rows checked as loaded and 410 after a version-3 pass, 0 violations.
Before the Old-side rule it found one, on both readings: refly-autopilot-recorded
`rec_c54a110cecb542e5b848e4e9d7fbd920` on 0 lines (a Re-Fly fork whose rows name both chain
pieces as Old sides). That fork now starts its own line. Tables: r9-predicted, reaim and
two-session-fixtures byte-equal; edge-table, g2a-switch, r3 and r4 differ only by the line count
(177 to 178, the determinism checks 177 to 178) and one r4 listing entry for the new line
(`pieces=[rec_c54a(fork)] ... EQUAL`, no verdict); maneuvers 373, every kept cut, verdict and gate
line unchanged, R4 51 of 54, 3 accepted, 0 not accepted. No fixture holds the debris-then-plain
shapes.

| Mutation (fix-up) | Failing cell, line |
|---|---|
| the fix removed (an EVA or debris predecessor never reaches) | `BuildLines_ARowAfterDebrisOnALine_...`: `line invariant: vdsc/vs on 2 lines` |
| debris always reaches | `BuildLines_AJudgedRowReachedOnlyFromDebris_...`: `line invariant: dsc/ds on 0 lines` |
| an Old side reaches | `BuildLines_AForkThatSupersededTheWholeChain_...`: `wsc/wf on 0 lines`; the fixture invariant: 2 violations (`rec_c54a... on 0 lines`) |
| one line per Old side | `BuildLines_AForkThatSupersededTheWholeChain_...`: `wsc/wf on 2 lines` | R4, production reading: 51 of 54, accepted differences
3, not accepted 0; under the fence-cluster mutation `34 of 54; accepted differences 0; not
accepted 20` and the test fails `Expected: 0 Actual: 20`.

Mutations of the revision 8 code, one line each, `SplitRuleV4JudgmentTests` (85 cells):

| Mutation | Failing cell, line |
|---|---|
| `MarkCommitEnds` on judged rows only (the revision 7 reach) | `MergeGuard_ARowFlownAgain...(kindValue: 0)` and `(kindValue: 1)`: `Expected: 1 Actual: 0`; `Pending_EvaAndDebris_...`: `Expected: 4 Actual: 1` |
| "commit-end" read from the second row | `MergeGuard_ARowFlownAgain...`, all three kinds: `Expected: commit-end\|(null) Actual: \|commit-end` |
| `OrganizeHeadAtSplit` leaves the marker | `ReFlyHead_...`: `Expected: False Actual: True` |
| a row reached from any row (the revision 7 line start) | `BuildLines_AJudgedRowReachedOnlyFromDebris_...`: `Expected: ["ds"] Actual: []` |
| `MarkCommitEnds` marks an Old side | `ReFlyHead_...`: `Expected: False Actual: True` |
| the pass moved after `TryCommitReFlySupersede` (MergeDialog.Commit.cs) | `ReFlyMerge_RunsThePassBeforeTheSplit_SourceOrder`: `Expected: True Actual: False` |

### 11.4 Not measured

- R8 (pass time) was not timed. Timed at step 5 (2026-12-06, mono test host, verbose log captured,
  `SplitRuleV4FixtureAlignmentTests.R8_PassTime_ForcedVersion3AgainstVersion4AndASecondPass`) over
  83 fixture saves, every row of every tree pending at once (a worst case: a commit judges only its
  own tree's lines): the pass forced to version 3 took 829 ms in all, forced to version 4 7647 ms, of
  which the judgment 6708 ms over 189 lines (35 ms a line; slowest save interbody-route-recorded,
  539 ms; then jool-tour 346 ms, jool-laythe-bop 267 ms); a second version-4 pass (a later load,
  nothing pending) 6 ms in all and no judgment. Two runs agreed within 2 %. In the game the
  summary's `ms=` gives the same number per commit.
- `PlaceSplitOutsideDiscontinuity`: the judgment's cuts are not passed through the scan's time-jump
  placement, so a cut it would move or refuse still counts in 11.1 (10.2, non-blocking item 4).
- The line against `EffectiveTipRecordingId` on every fixture tree (3.1 LINE): written 2026-12-05
  (7.3 step 3): compared stretch by stretch between separation hops, 177 of 178 lines agree, the
  one known difference as 3.1 predicted; compared whole, 22 differ, because the effective walk
  does not take a separation's continuing child (dated note in 7.3 step 3).
- The version-2 and version-3 row shapes were also fed to the judgment as an extra R3 reading:
  version-2 rows give the same cut set; version-3 rows differ on 5 lines (bdock x4, interbody-route
  x1). In the traced bdock line a version-3 row starts at the version-4 A1 instant (692.8) and the
  candidate is refused by the 5 s halves on the piece before it; the other four were not traced. Version 4 never judges version-3 rows, so this is not a gate.

## 12. Carried into the build

Everything the five review rounds (revisions 4 to 8) left for build steps 1 to 5 (7.3), in one
list. All five steps are built (2026-12-06); each item names where the design states it.

Step 1 (frozen proof):
- DONE 2026-12-05 (7.3 step 1, `SplitRuleFrozenProofTests`): the source hash of the version-1 to 3
  bodies and the six named helpers, and the per-fixture row pins forced to versions 2 and 3,
  byte-equal through every later step (1.4, 7.3).
- MOVED TO STEP 4 (supervisor, 2026-12-05): the one frozen-code edit version 4 needs:
  `UsesBurnCutRules` reads "version or later" (RecordingOptimizer.BurnCuts.cs:142-148), edited to
  `==` or routed around (9 item 1). Steps 1 to 3 need neither: no row is stamped 4 and nothing
  dispatches. The step-1 pins name it (`RecordingOptimizer.BurnCuts.cs|UsesBurnCutRules`).

Step 2 (fact layer):
- DONE 2026-12-05 (7.3 step 2, `SplitRuleV4FactLayerPinTests`): frozen copies of the fact readers with the fixed tier set, pinned equal to the version-3 helpers
  and the Profile readers on shared cases; the measured tier of 4.8.1 only if it merged first
  (3.1 ORBIT FACTS).

Step 3 (judgment cells through the real pass):
- DONE 2026-12-05 (7.3 step 3, `SplitRuleV4JudgmentTests.Build.cs`; "through the real pass" read
  as the version-2 pass twice, stated there): The named cells of 7.3 step 3, the truncation property test (3.2), the reviewer's later-flight
  flight (5.4), the fence set against the three `RewindPointAuthor` split types, and the line
  against `EffectiveTipRecordingId` on every fixture tree (3.1 LINE, 11.4).

Step 4 (dispatch, the production calls, each with its cell over the real pass, commit or union):
- DONE 2026-12-06, the 5.4 RISK grep included (7.3 step 4 lists the cells and the as-built
  decisions; the classification is "5.4 reader audit"). Done 2026-12-05: the fence placement (decided: no cut, 7.3 step 3), the judgment
  ahead of the trim, both stamps, the commit ends on the tree commit, the direct commit and the
  Re-Fly merge, the pass calls, `CanAutoMerge`'s branch, the splitter and supersede calls, the
  copies, the merge survivor cell, the 3.10 logs, the saved-before-commit cells, the version-4
  row pins and the shapes through the real version-4 pass. Done 2026-12-06: the 5.4 append and
  its refusals, the old-tip readers, the fork-at-a-commit-end proof, R12, the repeat-pass
  time-jump cell, the version-4 `PlaceSplitOutsideDiscontinuity` cell and the later flight
  through the real version-4 pass, and the classification of every terminal-field reader (5.4
  RISK, 17 readers gated with a cell each, no fallback).
- From step 3 (2026-12-05): keep the judgment ahead of the pass's boring-tail trim (3.9 order; on
  trimmed rows the held tier and G1-missing read differently); do not let the scan's placement
  move a cut across a fence (`ResolveCutPlace` snaps to the nearest section boundary, which can lie
  before the fence when one recording flies through it); re-run the step 3 later-flight and
  through-the-pass cells over the real version-4 pass.
- `StampSplitRulesAtCommit` and `StampSplitRulesForSave` set `SplitPending` through
  `PendingAtFirstStamp` on every row they stamp version 4, EVA and debris included (1.6).
- The commit (the tree commit, the direct commit, the Re-Fly merge), after the stamps and before
  the pass, calls `MarkCommitEnds`, the marker's only writer (1.6, revision 8); a cell over every
  fixture tree: every judged line's last pending piece marked, no other judged row marked.
- The pass builds each judged line's facts with `LoadCommitFacts` (3.9 step 2) and, after its merge
  and split rounds, calls `ClearPendingAfterPass` with the judged rows and the covered EVA and
  debris rows (1.6).
- `CanAutoMerge`'s version-4 branch calls `MergeRefusal` AND keeps the version-2 join view (1.5,
  3.9); cells over the real `CanAutoMerge`, including the EVA join
  (`CanMergeContinuousEvaAtmoSurfaceBoundary`) and a debris join across a commit end.
- `RecordingTreeSplitter` calls `OrganizeHeadAtSplit` on HEAD; `SupersedeCommit` calls
  `ClearOnSupersede` on every row it supersedes (5.3).
- The 5.4 append makes the new piece through `StartAppendedPiece` (no marker; cell: a live copy
  cloned from a marked old tip, appended, unmarked until its own commit), moves every later-flight
  reference to the new id, and writes the old tip only in the three listed ways (spawn stamp,
  predicted part, chain fields of an unchained old tip); `SplitPieceFoldRefusal` refuses an
  organized piece and the union never replaces one (1.7, 5.4).
- The copies: `Recording` copy (Recording.cs:1276; `DeepClone`, Recording.cs:1450, through
  `ApplyPersistenceArtifactsFrom`) copies both fields; the optimizer split halves
  (RecordingOptimizer.cs:1885, CommittedListOptimizer.cs:644) copy `SplitPending` to both and
  MOVE `SplitCommitEnd` to the second half only (cleared on the first, as `SplitAtSection` moves the
  terminal fields); the Re-Fly splitter's TIP gets the marker the same way (1.5).
- The merge round's survivor (REQUIRED cell): `MergeInto` (RecordingOptimizer.cs:1315) keeps the
  first row's id, takes the second's end and moves the terminal fields, but not the marker today.
  The design expects every such merge to run in a pass that then clears both rows; the build adds
  the cell over the real merge round that proves it, and if a merge can run in a pass that leaves
  the survivor pending, copies the second row's marker to it in the version-4 path.
- The fork that starts exactly at a commit end recorded by that commit's own rows (3.1, revision
  6, argued impossible and never given a cell): the build adds the cell, or the proof over the real
  commit path that no such fork is made.
- The line invariant of 3.1 stays asserted: in every judgment cell (`CheckedLines`), over every
  fixture, and in the build's cells over the real pass.
- The old-tip readers gated by `IsLinkedOldTip`: crew end states Unknown, the merge partner
  finder's skip, the live take-over drop on the clone only, the predicted-part drop at the link,
  and one cell per terminal-field reader that does not first resolve the chain tip (the grep of
  5.4 RISK); the `v4CommittedEndOrbit` fallback only on that evidence.
- The source-order gate `ReFlyMerge_RunsThePassBeforeTheSplit_SourceOrder` stays green, or an
  equal gate replaces it when the build moves that code (5.3, 7.3).
- The per-fixture row pins forced to version 4, the repeat-pass cell with a correction cut inside a
  time-jump window, the version-4 cuts through `PlaceSplitOutsideDiscontinuity` (11.4), the
  byte-equality cell R12 with its exception list, and the saved-before-commit cell (1.6, 7.3).
- The logs of 3.10.

Step 5 (flip):
- BUILT 2026-12-06 (7.3 step 5, "As built"): the flip, the codec and forward-gate
  cells, R8, `SplitRuleV4FixtureAlignmentTests` with its pins and the lane pre-registrations, the
  CHANGELOG line, the todo entry and the `CLAUDE.md` paragraph. FLOWN 2026-12-07: the three lane
  flights PASS (B13 on its widened 15 to 16 window) and the fixture with organized version-4 rows
  (6.2), `mun-landing-recorded-v4`, harvested from B13's flight and pinned. Other lanes owe their
  first version-4 flight the next time their tiers fly (todo entry).
- Only after the saved-before-commit cell passes: `SplitRuleVersionCurrent` to 4, the codec round
  trip, the forward-gate cell, the CHANGELOG line and todo entry, the live proof lanes with
  `SplitRuleV4FixtureAlignmentTests`, a committed fixture with organized version-4 rows (6.2), the
  pass time R8 (11.4), and the `CLAUDE.md` split-predicate paragraph (7.3 step 5).

## 13. Version 5: the same rules with the system's own bodies (2026-12-28)

Built 2026-12-28 for 1.0.7 (owner, 2026-12-28, card "Shall I build the rest of the support for JNSQ and
rescales?": "Yes, both parts"; todo RESCALED-SYSTEMS-SUPPORT). Proven in the 2.5 times larger test install
of `docs/dev/plans/planet-mod-support-priority.md` section 6 by lane PP-136 (`2026-12-28_1931`).

**The game rule.** A flight is divided into rows by what its burns did in the system it was flown in. The same
flight in a system 2.5 times larger is divided at the same places. In the stock system nothing changes, and a flight
that is already saved keeps the rows it has.

**What was wrong.** Version 4 reads body sizes, orbits and SOIs from a frozen stock table and finds a body by its name
alone. In JNSQ and in a rescale the bodies keep the stock names, so a larger Kerbin was read with stock numbers: a
climb whose lowest point was still deep under the ground counted as an orbit (any point more than 670 km from
the centre is above stock's air), and a coast to the Mun met nothing. A body a pack adds was not known at
all, so a burn around one was never cut.

**What version 5 is.** Every rule, number and step of version 4, with one difference: the judgment asks the
running game for the bodies (`SplitRuleV4.Bodies.cs`). All other limits (120 s between burns, 45 s rows, 0.75
revolutions, 0.9 of an SOI) are times of a flight or shares, so they stay.

- **Which version a new row gets** (`SplitRuleV4.VersionForNewRows`): 4 when the running system is stock's, 5 when it
  is not. It is stock's when it has the same bodies with the same parents, each within 1% of its size, air, SOI,
  gravity and day, and on the same orbit within 1% of its size, 0.01 of its eccentricity and one degree of its
  tilt and of its place at UT 0. So a pack that adds planets and leaves the stock ones alone gives version 5 too. With
  no game to ask it is 4.
- **When the bodies are read:** once, by the pass that judges the rows of a commit. A row is judged once (1.6), so the
  numbers are not saved with the recording; a later change of the planet pack changes no saved row.
- **When they cannot be read** the tree is held for that pass and its rows stay pending.
- **A line with pending rows of both versions** (a flight under way when 1.0.7 was installed) is judged by the
  running game's bodies. Its settled rows of version 4 stay as they are.
- **A ship flown on** gets its new piece at the version of the running system, beside its older rows, whatever
  version those have. Rows of two versions are never merged.
- Everything said of a version-4 row elsewhere in this document (pending and organized rows, commit ends, the append of a
  later flight, linked old tips) holds for a version-5 row: `SplitRuleV4.IsCausalVersion`. The one exception is the repair
  of links lost by 1.0.5 (5.4): that version wrote no version-5 row.

**Older builds** (1.0.3 to 1.0.6) hold a version-5 row as they hold any newer one (6.3): shown as it is, never cut
or merged, and a ship flown on gets a new piece.

**Proof** (`SplitRuleV4JudgmentTests.OwnBodies.cs`): which version stock, stock 2.5 and 10 times larger, JNSQ and stock
with one planet more give; seven flights at stock size and 2.5 times larger through the real commit and pass, with the same
rows, starts and roles; by the stock numbers at least three of the seven come out different; bodies that cannot be
read; a row stamped 4 before stays 4.
