# Split rule version 4: causal maneuver cuts (design)

Status: design only, nothing built (2026-12-03). Review before any code. Build after the 4.8 steps
of the Mission Profile, the Recordings table section headers (design-mission-profile.md 4.9) and
the map lines by section (4.10), in that order (owner's go, decision card of 2026-12-03, S5).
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

- Re-cutting any existing flight. A recording keeps the rule version it was committed under.
- Changing the Profile. The Profile reads with hindsight and decides which cuts are edges; version
  4 only supplies candidate cuts.
- The section headers in the table (4.9) and the map lines (4.10): built before version 4, for old
  flights too, and they work without it.
- Changing the recorder, a sidecar or the save shape.
- Cutting the by-design exceptions 4.9 lists: the pad time (rule 5b), whole sibling and
  interplanetary transfers, anything inside an atmosphere pass.
- EVA kerbals and debris: they keep the version-2 rules, as under version 3.

### 1.3 Owner rulings this design implements (2026-12-03)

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

### 1.4 What stays frozen, and why version 4 gets its own helpers

The bodies of the version-1, 2 and 3 rules stay byte for byte: `IsSplittableEnvOrBodyBoundary`,
`IsSplittableBoundaryV2` and the pass map, the burn cut code of `RecordingOptimizer.BurnCuts.cs`
and, by name, the helpers both 4.8.2 and 4.9 list: `IsBurnSection` (BurnCuts.cs:325),
`ExtendBurnRun` (:387), `BurnMergeGapSeconds` (:33), `BurnCorrectionRelSma` (:40),
`FindCoastElements` (:475), `OrbitAlreadyReaches` (:533).

Version 4 calls none of the version-3 helpers, even where its own copy is equal today:

- The optimization pass runs on every cold load over every committed row. Any edit to a helper a
  version-3 row reads re-cuts that row on the next load, which ruling Q5 forbids. A helper version 4
  shares is a helper someone will fix for version 4 (B1 to B3 of 4.9 are exactly such fixes).
- Version 4 needs different behaviour in most of them: the tap filter (sub-0.5 s firings are not
  burns), the 120 s maneuver grouping over the 10 s staging merge, the terminal-orbit date check,
  the measured orbit tier, and no walk back over later burns.
- The equal parts are pinned equal by a test over shared cases instead, so a later divergence is a
  visible, deliberate change (section 7.3).

A source gate pins the frozen bodies (section 7.3, step 1), so "frozen" is checked by a machine and
not by review.

### 1.5 The dispatch edits version 4 cannot avoid

Version 4 keeps the version-2 environment and body rules and replaces the version-3 burn cuts. The
version gates are written as "version or later", so a version-4 row would run the version-3 cuts
unless these lines change. Each edit is behaviour-identical for a row stamped 1, 2 or 3 (a row
stamped 4 is today held verbatim by the forward gate), and each is listed in section 9 as a place
where the rulings meet frozen code:

| Site | Today | Version 4 |
|---|---|---|
| `UsesBurnCutRules`, BurnCuts.cs:138-144 | `SplitRuleVersion >= SplitRuleVersionBurnCuts` | `== SplitRuleVersionBurnCuts` |
| `SplitRuleVersionCurrent`, SplitRules.cs:34 | `= SplitRuleVersionBurnCuts` (3) | new `SplitRuleVersionManeuverCuts = 4`, current = 4 |
| `FindSplitCandidatesForOptimizer`, RecordingOptimizer.cs:1006-1015 | v2 predicate with the v3 burn map | v2 predicate with no burn map, OR the boundary is in the line's version-4 cut set |
| `IsSplittableEnvOrBodyBoundary` dispatch, RecordingOptimizer.cs:504-505 | v2 for v2 and later | same, plus the cut-set test for v4 |
| `SplitRulesKeepApart` / `WouldSplitRulesCutJoin`, SplitRules.cs:108-134, 620-655 | join view re-run of v2/v3 | for two v4 rows: refuse when the join instant is in the cut set |
| `AssignSplitRoles`, CommittedListOptimizer.cs:508-517 | v3 role resolvers | v4 role table (3.8) |
| `ReReadRowRoles`, CommittedListOptimizer.cs:530-553 | v2 content re-read | v4 rows keep cut roles (3.8) |

The version-3 hook inside `IsSplittableBoundaryV2` (SplitRules.cs:428-432) stays as written; it
fires only when the scan attached a burn map, and the scan attaches one only for
`UsesBurnCutRules` rows.

## 2. The gap today, by kind of edge (measured 2026-12-03)

A scratch probe (outside the repo, deleted after the run) loaded each of the 79 committed fixture
saves with trees, built the Profile the way the window does, and joined every phase edge with the
row boundaries of its line at a 2 s tolerance, four times: the committed rows, every row forced to
version 2, every row forced to version 3 (each then run through `RunOptimizationPass`), and a model
of version 4 (the candidate table of 3.4 over the Profile's own maneuvers and orbit readings, then
the guards of 3.6: fences, sibling transfers, 45 s spacing). The model reads the Profile's orbit
facts, whose encounter fact is the coast's own SOI change (allowed by 3.2); it has no measured tier
and found no A6 candidate (no fixture brakes into a kept orbit on the way home). This build has the maneuvers of 4.8.2
(10.3); it does not yet have the 4.8.3 rules or the measured tier, so the Profile edges will move
again and Phase 0 repeats the count (7.2). 4.9 counted 80 fixtures plus the owner's operator-local
Minmus III flight, which this machine does not have; the totals differ by that.

Totals: 146 drawn non-EVA lines, 394 phase edges, 353 maneuvers (26 with a side still unknown).

| | edges on a row boundary | row boundaries on an edge |
|---|---|---|
| committed rows | 97 of 394 (25 %) | 93 of 146 |
| every row under version 2 | 119 (30 %) | 115 of 175 |
| every row under version 3 | 210 (53 %) | 206 of 267 |
| version-4 model, before guards | 292 (74 %) | |
| version-4 model, with guards | 239 (61 %, see note) | about 238 of 318 |

Note: the probe tags a sibling transfer by the Profile phase's body and target. The Jool tour reads
Laythe to Vall as `Transfer Laythe>Jool` then `Transfer Jool>Vall`, which the tag misses; the causal
guard of 3.6 would keep it whole as version 3 does. So up to 14 of the 239 (the 7 `Transfer>Transfer`
edges, all in the Jool fixture family, and the arrivals after them) are optimistic: 225 to 239.

By kind of edge:

| Edge (from > to) | edges | committed | v3 | v4 | where the edge sits | v4 misses |
|---|---|---|---|---|---|---|
| Orbit > Transfer | 68 | 1 | 36 | 45 | first burn start | 21 sibling transfer (ruling), 2 fence |
| Transfer > Orbit | 53 | 1 | 17 | 31 | last burn end | 22 sibling transfer (ruling) |
| Prelaunch > Ascent | 47 | 0 | 0 | 0 | atmosphere / pad | 47 pad time (rule 5b) |
| Ascent > Circularization | 44 | 29 | 44 | 44 | atmosphere exit (v2) | |
| Circularization > Orbit | 44 | 1 | 39 | 37 | last burn end | 6 fence, 1 short row |
| Prelaunch > Flight | 20 | 0 | 0 | 0 | runway | 20 pad time |
| Prelaunch > SuborbitalHop | 19 | 0 | 0 | 0 | pad | 19 pad time |
| Flight > SurfaceStay | 15 | 11 | 11 | 11 | surface (v2) | 4 v2 surface rules (rover fixtures) |
| SuborbitalHop > Reentry | 13 | 7 | 13 | 13 | atmosphere entry (v2) | |
| Transfer > Reentry | 11 | 11 | 11 | 11 | atmosphere entry (v2) | |
| Orbit > Rendezvous | 8 | 0 | 0 | 0 | first burn start | 8 no causal rule (3.5) |
| Rendezvous > Docked | 8 | 8 | 8 | 8 | dock (tree) | |
| Docked > Flight / Orbit | 15 | 15 | 15 | 15 | dock, undock (tree) | |
| Transfer > Transfer | 7 | 0 | 0 | 7 (0 to 7) | first burn start | moon-to-moon via the planet, see note |
| Prelaunch > Docked, SurfaceStay > Docked | 8 | 8 | 8 | 8 | dock (tree) | |
| Ascent > Orbit | 4 | 0 | 0 | 0 | atmosphere 3, SOI 1 | 3 a child line whose edge is 1.3 s after its start; 1 SOI change (Q9) |
| Orbit > Deorbit, Orbit > Descent | 3 | 0 | 2 | 3 | first burn start | |
| Deorbit / Reentry / Descent > next | 5 | 4 | 5 | 5 | atmosphere, surface (v2) | |
| Ascent > Injection, Injection > Transfer | 2 | 1 | 1 | 1 | atmosphere; last burn end | 1 sibling transfer |

What the misses are, summed: pad time 86 (by ruling), sibling transfers 44 (by ruling: 38
interplanetary, 6 moon-to-moon: minmus-mun, vall-tylo, the Jool tour), rendezvous 8 (no causal
rule), fence 8, rover surface rules 4, the child line's 1.3 s edge 3, Q9 1, 45 s spacing 1. Six of
the eight fence misses are edges version 3 does cut (section 6, risk R2).

Candidate cuts of the model by rule (on an edge / off an edge, i.e. inside a section; kept after
the guards):

| Rule | on an edge | kept | off an edge | kept |
|---|---|---|---|---|
| A1 insertion / raise | 46 | 38 | 3 | 0 |
| A2 capture | 51 | 30 | 0 | 0 |
| A4 injection | 1 | 0 | 8 | 8 |
| L1 departure | 75 | 52 | 26 | 4 |
| L2 deorbit / periapsis lowering | 3 | 3 | 8 | 8 |

So version 4 adds about 20 cuts inside sections (corrections inside a leg that change the orbit
kind, kicks before a departure, falls that were undone), against 123 cuts on edges. The time from a
cut to the evidence that decided it (on-edge candidates, the model's reading): median 61 s, 90th
percentile 30,680 s, 43 over an hour; long ones are departures decided at the coast's own SOI change.

## 3. The rule set

### 3.1 Terms

- LINE: the recording's vessel line in its tree, in time order: its optimizer chain pieces
  (`ChainId`, `ChainIndex`), the same vessel across a branch point that leaves the line open
  (`RecordingTree.IsVesselLineEnd` false: the same-pid child, a `ParentContinues` breakup), and a
  switch continuation. A dock ends the line's forward walk (the merged leg is another vessel).
  Version 4 reads the pieces the optimizer is handed (the committed list), never the ERS; a
  superseded piece is always after a fence (3.2), so no decision reads one.
- FENCE: a branch point on the line at which the future can be flown again: a split of a type other
  than EVA with at least two non-debris vessels after it (the line's own continuation counts), and
  every undock. These are the splits `RewindPointAuthor` can put a rewind point on (multi-controllable
  splits, `IsReFlySplitType`); the test is structural because `BranchPoint.RewindPointId` is cleared
  by the reaper (`RewindPointReaper.cs:358,377`) and the discard purge, and a cut must not move
  when that happens. A stage separation that drops only debris is not a fence.
- BURN: a run of physics-frame `ExoPropulsive` sections on one body, engine-off gaps up to 10 s
  merged, firings under 0.5 s dropped as taps (version 4's own copies of the run builder and the
  analyzer's tap filter). Predicted sections (`TrackSectionSource.Predicted`) and predicted orbit
  segments are never read.
- MANEUVER: burns of one line on one body at most 120 s apart (4.8.2, own constant pinned equal to
  `MissionPhaseAnalyzer.ManeuverGapSeconds`), transitive; an SOI change, a floor span (atmosphere,
  approach band, surface), a dock or an undock between two burns breaks it.
- COAST: the stretch between two maneuvers (or a maneuver and the line's start or end, or a fence).
  The coast AFTER maneuver M runs from M's last burn end to the first of: the next maneuver's first
  burn start, a fence, a dock, the line's end.
- ORBIT FACTS of a coast, on the two axes of 4.3: energy (bound / escaping) and periapsis (clear /
  in the air / under the surface), from evidence in tier order: stored (a non-predicted on-rails
  checkpoint's elements in the coast), measured (4.8.1, when built), the terminal orbit (only at a
  line end that is not a branch point, and only when its epoch is at or after the last burn's end:
  the date check B2 of 4.9 lacks today), structural (a floor exit at the coast's start reads
  falling; a floor entry at its end reads falling; (iv) of 4.8.3: a coast that did not go around
  and ends on the ground with no exit back to space reads falling, whatever its elements say).
  Recorded point velocities are never read.
- REACHES (a copy of 4.8.3's band test): the coast's apoapsis radius is at least a child's
  periapsis radius minus its SOI radius AND its periapsis radius at most the child's apoapsis radius
  plus its SOI radius; or, for the parent, the coast is escaping or its apoapsis radius is at least
  0.9 of the SOI radius. The coast's own SOI change into a body is the strongest form.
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
  touchdown).

It may never read beyond that: no later maneuver, no later coast, no dock that ends a later coast,
no landing after a later burn, no arrival after an SOI change into a body that is then left, no
other line. This is the formal form of "no hindsight": a later choice of the player (the next
burn) never decides an earlier cut.

The FENCE RULE is the part that makes the cut stable under Re-Fly: the coast after M is cut short
at the first fence. When the evidence before the fence does not decide the kind, there is no cut,
even when the evidence after it would. Property, pinned as a test over every fixture (7.3): for
every fence f on a line, the cuts before f are the same on the whole line and on the line truncated
at f in the shape `RecordingTreeSplitter` leaves (HEAD ends at f; HEAD's end is a branch point, so
no terminal orbit is read there).

A line that a LATER commit continues (a switch continuation appended to a committed tree) can gain
a cut on its old last coast, because that coast is longer now; it never loses one (rows are sticky:
3.9). A re-flight can do neither.

Shapes, and what decides each:

| Shape | Decided by |
|---|---|
| Departure in several kicks, one per revolution, the last reaches the Mun | each kick is a candidate when its coast reaches (and is not a correction, 3.4); the kicks whose coast reaches nothing are not. Off-edge cuts in the orbit section, the last kick on the edge. The Profile's "Transfer starts at the last burn" needs the next kick, which v4 may not read, hence cut all |
| Transfer burn, trim 5 min later | the trim's coast before already reaches, did not go around, and the trim is a correction by size: no cut |
| Deorbit, then a burn back to a clear orbit (an undone fall) | the deorbit is a candidate by its own coast (falling); the raise is an A1 candidate. Two cuts inside the orbit section; the Profile reads two `Orbit change`s |
| Escape burn, then a burn back to a clear orbit before the SOI exit | the escape is a departure candidate (E); the burn back is a capture candidate. Two cuts inside the orbit section |
| Mun to Minmus with a large burn in Kerbin's SOI | the sibling guard G2 (3.6), from the past (entered Kerbin's SOI from the Mun) and the burn's own coast before |
| Kerbin to Duna | G1 at the departure (the coast's own heliocentric orbit reaches Duna's band), G2 for burns around the Sun, G3 at Duna: one row, as version 3 |
| Return from the Mun, braking burn, then the orbit is kept | A6 (3.4): the past says the line arrived by SOI change; the burn's own coast says bound and clear and the burn is large |
| Rendezvous approach (phasing, approach burns, dock) | same-kind maneuvers: no cut. Knowing that a dock follows is hindsight (3.5) |
| Deorbit, then a staging that releases a lander (a fence) 5 s later | no evidence before the fence: no cut |

### 3.3 Not candidates

- A maneuver whose Before or After kind is unknown.
- A maneuver that keeps the kind: plane change, phasing, a kick that reaches nothing, a correction
  on a falling or escaping path, approach and landing burns, a powered flyby.
- An SOI change (ruling Q9, kept: the version-2 rule SplitRules.cs:437-440 runs unchanged).
- Anything inside an atmosphere pass (version 2, unchanged).
- The launch: the pad time stays with the ascent (rule 5b, `IsLaunchSiteDepartureBoundary`,
  RecordingOptimizer.cs:814, unchanged).
- A rendezvous (3.5).

### 3.4 Candidates

Before -> After is the kind of the coast before M and of the coast after M (3.1).

| Id | Before -> After | Player term | Cut at | Head / tail role |
|---|---|---|---|---|
| L1 | O -> R or E; R -> R or E when not a correction | departure | first burn start | orbit / transfer |
| L2 | O or R -> F | deorbit, periapsis lowering | first burn start | orbit / deorbit (atmosphere body) or descent (airless) |
| L4 | E or EF -> F, airless body | direct descent | first burn start | transfer / descent |
| A1 | F -> O or R | insertion, raise out of aerobraking | last burn end | circularization (or the aerobraking row) / orbit |
| A2 | E or EF -> O or R | capture | last burn end | transfer / orbit |
| A3 | E or EF -> F, atmosphere body | capture into the atmosphere | last burn end | transfer / aerobraking (the version-3 role reading) |
| A4 | F -> E or R, after an ascent | injection | last burn end | injection / transfer |
| A6 | O or R -> O or R, arrival context, large | arrival maneuver (braking into a kept orbit on the way home) | last burn end | transfer / orbit |

- CORRECTION (for L1's second form, the 4.8.3 (i) test, causal): the coast before M already reaches
  the same body the coast after M reaches, did NOT go around, M changes the semi-major axis by at
  most 25 % (own constant, pinned equal to `BurnCorrectionRelSma`), and M is not the first maneuver
  since the last arriving cut or the line's start. All four are facts of the past and of M.
- ARRIVAL CONTEXT (A6): the line entered this body's SOI by an SOI change, and no arriving cut has
  been made since (on this line, by this rule set, which is row-independent: 3.9). Large: the
  semi-major axis changes by more than 25 %. This is 4.8.3 (ii)'s arrival maneuver without the
  "stay is real" test, which reads the future; a candidate whose stay is not real is a cut inside
  the return leg.
- A4 needs an ascent behind it (the line's last floor exit, no arriving cut since): a falling path
  pushed straight onto a reaching or escaping one.
- Inside a LEG (the last cut made on the line was L1, A4 or L4, no arriving cut since), an L2, A1 or
  A4 candidate is a cut with the tail role `transfer` (it is most often a correction; the Profile
  names it so when it is). Measured: 16 of the 20 off-edge cuts are deorbit or injection
  candidates, the two in mun-landing among them, inside its transfer to the Mun.

The tap filter, the 120 s grouping and the measured tier move version 4 past the three blind spots
of 4.9: B1 (firings a few seconds apart) is the grouping; B2 (terminal orbit older than the last
burn) is the date check; B3 (the walk back stopping at a 10 s physics coast) does not exist, because
version 4 has no walk back.

### 3.5 What version 4 deliberately does not do, and why

- Rendezvous (8 edges). The Profile reads a Rendezvous back from the dock (4.5). The phasing burn
  keeps the orbit kind (O -> O), and what makes it the start of a rendezvous is a dock several
  maneuvers later. No causal fact names it. Open question 8.2.
- The SOI exit into a kept orbit (1 edge here; more once 4.8.3 (ii) lands). Ruling Q9 keeps an SOI
  change in one row. Open question 8.1.
- Re-reading a cut later. A cut, once made, stays (3.9), even when the Profile later calls it a
  correction.

### 3.6 Guards

- G1, departure toward a sibling. An L1 or A4 candidate whose coast after M leaves for the parent
  body P (its own SOI exit, before any fence), and whose first orbit evidence in P's SOI (in the same coast, before any fence)
  reaches another child of P, is not cut. When that evidence is missing, the candidate is not cut
  either (the conservative side: a whole transfer row is the by-design shape). This replaces
  version 3's reading of the whole chain line after the departure (`IsInterplanetaryTransferCut`,
  BurnCuts.cs:750, via `ResolveBurnLineContext` :201), which is hindsight.
- G2, maneuvers around the parent between two children. A candidate on body P, when the line
  entered P's SOI from a child C1 with no floor contact and no arriving cut since, and the coast
  before M reaches another child C2, is not cut (heliocentric corrections; a Mun to Minmus burn in
  Kerbin's SOI).
- G3, arrival at a body reached from a sibling. Any arriving candidate (A1, A2, A3, A4, A6) and L4 at
  a body C2 the line reached from a sibling C1 through their parent, with no landing or splashdown
  since, is not cut. Past-only; the same reading as version 3.
- G1 to G3 apply to children of any body, as version 3 does (moons included). Whether moon-to-moon
  transfers need them is open question 8.4.
- Spacing. A candidate under 45 s (own constant, pinned equal to `BurnCutMinRowSeconds`) from a kept
  cut or from the line's start or end is dropped. Order: the version-2 environment and body cuts
  are kept first; then the candidates in UT order. Measured: 1 edge.
- Halves. `CanAutoSplitIgnoringGhostTriggers` (5 s halves, payload on both sides) still applies.
- Exclusions. EVA kerbals keep version 1 (as today), debris keeps the version-2 environment rules
  only (as under version 3). Background-recorded vessels and parent-anchored controlled children are
  judged like any line, on the data they have (an on-rails background span has no burn).

### 3.7 With the version 1 to 3 environment and body rules

The version-2 rules run unchanged on a version-4 row (`IsSplittableBoundaryV2` without a burn map):
the seam short-circuit, Q9, the body change, the Q8 brief touchdown, the Surface rules and 5b, the
atmosphere passes (first entry only), step 6, the graze. Version 4 only adds the boundaries of its
cut set. A boundary both rule sets name is cut once; the version-2 reason wins in the log.

The version-2 pass reading names a pass row by how the pass ends (final descent or braking) and
accepts a braking pass's first touch per row. That part reads ahead inside the pass and depends on
the row; it is frozen and inherited as it is (it only names rows and picks the first entry, which is
also the Profile's edge). Section 9 lists it.

### 3.8 Roles

The tail role comes from the candidate table (3.4); the head keeps its role unless it is
unclassified (`space` or none), as under version 3. The role set does not grow (`orbit`,
`transfer`, `deorbit`, `descent`, `circularization`, `injection`, `aerobraking` and the version-2
pass roles), so no new role string reaches a save. `ReReadRowRoles` gives an uncut version-4 row its
start role and re-reads pass roles, as for version 2; it never re-reads a role a version-4 cut gave.
New `SplitBoundaryReason` members (`ArrivalManeuverBurnEnd`, `SuppressedManeuverFence`,
`SuppressedManeuverSibling`, `SuppressedManeuverShortRow`, `SuppressedManeuverCorrection`) are
in-memory only.

The phase column reads the role (`RecordingSegmentLabels.GetSegmentPhaseLabel`). A cut the Profile
later reads as an `Orbit change` (an undone fall) shows `Kerbin deorbit` in that column; the section
header above it says `Kerbin orbit`. Open question 8.3.

### 3.9 Merge side, fixed point and bound

The version-4 cut set C(line) is a function of the LINE, not of its rows: no fact may come from a
field the optimizer writes at a cut (a piece's terminal orbit, end UT, role or phase label), and the
terminal orbit is read only at the line's end (3.1). So:

- No re-glue. `CanAutoMerge` refuses two version-4 rows when the join instant is in C(line) (the
  version-4 form of `WouldSplitRulesCutJoin`: no join view, no start-context guess). Rows of
  different versions or roles are refused already (`SplitRulesKeepApart`).
- Sticky. The join guard reads only the line, so a version-4 boundary is never merged back; most
  cuts also give their two rows different roles (3.4), which `SplitRulesKeepApart` refuses on its
  own. Inside a leg both rows can be `transfer`; there the join guard alone keeps them apart.
- Fixed point. Round 1 makes every cut of C (one split per recording per scan, scans until no
  candidate, ruling Q19); merges never undo one; round 2 changes nothing for the version-4 part.
  The version-2 part keeps its own row-dependent reading, which `RunMergeSplitToFixedPoint`
  (16 rounds) already bounds for versions 2 and 3.
- Bound. Every cut sits on a distinct section boundary, so the split loop stays inside
  `ComputeSplitSafetyBound` (at least the section count plus the recording count).
- Cost. C(line) is computed once per line per scan and cached (the burn-chain cache of version 3
  does the same).

### 3.10 Logs

`Maneuver cut: line= body= man=[a,b] burns=n Before -> After (Rule) cut|<reason> at sec= ut=
decided-by=<stored|measured|terminal|soi|floor|ground> fence=<ut|none>` once per candidate, and in
the split summary `rules=v4 maneuvers= unjudged= kept= fence= sibling= shortRow= correction=`.
Verbose, one line per candidate (bounded by the maneuver count of the line), plus the summary.

## 4. Harmony with the Profile and the table headers

### 4.1 Per edge kind

| Edge | A v4 boundary is |
|---|---|
| Docked, undocked, a tree split | guaranteed (tree structure, every version) |
| Atmosphere entry or exit, ground contact, body change other than Q9 | guaranteed by the version-2 rules, except the cases they keep whole (pad 5b, Q8 touch and go, the graze, inside a pass) |
| Orbit > Transfer, Orbit > Deorbit, Orbit > Descent, Aerobraking from a periapsis lowering | a candidate whenever both sides of the maneuver have evidence before the next fence; not cut for a sibling transfer (G1) |
| Circularization > Orbit, Transfer > Orbit, capture into the atmosphere | a candidate on the same terms; not cut at a body reached from a sibling (G3) |
| Return leg > orbit at a braking burn | a candidate (A6); at an SOI exit with no burn, never (Q9) |
| Prelaunch > anything | never (5b) |
| Orbit > Rendezvous | never (3.5) |
| Anything decided only by hindsight (a stay that is real, a fall that ends on the ground several maneuvers later) | the causal candidate is cut; the Profile chooses |

"Guaranteed" means: given the evidence. A maneuver with an unknown side has no candidate (26 of 353
maneuvers in the fixtures; the measured tier is meant to take most of them).

### 4.2 Cuts that are not edges

The headers of 4.9 group by instants that are both a phase edge and a row boundary. A version-4 cut
that is not an edge simply puts two (or more) rows under one header: `Transfer to Mun` over three
rows when two corrections changed the orbit kind on the way. No header is repeated inside a row and
no row is split, so nothing in 4.9 changes for version 4. Measured: about 20 such cuts over the
fixtures, against about 60 the version-2 rules already make inside sections (hop and flight
atmosphere exits, tree structure).

### 4.3 Worked shapes from committed fixtures

T+ seconds from the line's start; rows are the version-3 and the version-4-model boundaries;
headers are the 4.9 grouping under version 4.

| Fixture (line) | Profile sections | v3 rows cut at | v4 rows cut at | v4 headers |
|---|---|---|---|---|
| minmus-orbit-recorded | Prelaunch 0, Ascent 5, Circularization 178, Kerbin orbit 264, Transfer to Minmus 409, Minmus orbit 276989 | 178, 266, 410, 276990 | 178, 264, 409, 276989 | `Prelaunch - Ascent`, then one header per row. Equal to v3 |
| mun-landing-recorded | ... Kerbin orbit 264, Transfer to Mun 1836, Mun orbit 21557, Descent 21739, On the surface 23108 | 178, 265, 1837, 22937, 23108 | 178, 264, 1836, 4861, 7929, 21557, 21739, 22937, 23108 | `Transfer to Mun` over 3 rows (two corrections that changed the kind); `Mun orbit`; `Descent` over 2 rows. v3 needed `Transfer to Mun - Mun orbit - Descent` over two rows |
| duna-ike-recorded | ... Kerbin orbit 345, Transfer to Duna 1756, Duna orbit 4506711, Transfer to Ike 4518138, Ike orbit 4527944 | 178, 346, 4518139, 4527945 | 178, 345, 4518138, 4527944 | `Kerbin orbit - Transfer to Duna - Duna orbit` over one row (kept whole by ruling), then one header per row. Equal to v3 |
| jool-tour-recorded | 13 sections: Kerbin, Transfer to Jool, Jool orbit, Laythe, Laythe to Vall through Jool, Vall, Vall to Tylo, Tylo | 198, 1690, 28811514, 28816820 | adds 27815115 (a kick in Jool orbit that reaches Laythe's band, inside `Jool orbit`) and 28818139 (the Laythe departure); Laythe to Vall and Vall to Tylo kept whole (G2, G3) | `Laythe orbit` gets its own header (v3: combined with everything after it); `Kerbin orbit - Transfer to Jool - Jool orbit` stays one header over two rows; the moon-to-moon legs stay combined |
| bdock-recorded (interceptor) | Prelaunch 0, Ascent 1, Circularization 177, Kerbin orbit 301, Rendezvous 7353, Docked 8558, Kerbin orbit 8560 | 177, 302, 8558, 8560 | 177, 8558, 8560 | `Circularization - Kerbin orbit - Rendezvous` over one row: the insertion cut is LOST to a fence (the station separates 6 s after the burn, before the first stored orbit). A regression against v3 (R2) |
| interbody-route-recorded (Mun shuttle) | ... Kerbin orbit 839, Transfer to Mun 2352, Mun orbit 28015, Rendezvous 81863, Docked 85354 | 273, 841, 2353, 28016, 85354, 85422 | 273, 839, 28015, 85354, 85422 | `Kerbin orbit - Transfer to Mun` over one row: the departure is lost to a fence in the model (decided at the SOI change 20,325 s later; a rule that reads the first stored orbit of the coast may decide before the separation, Phase 0) |
| kerbin-splashdown-recorded | Prelaunch 0, Suborbital hop 5, Reentry 819 | 178, 819 | 178, 819 | `Prelaunch - Suborbital hop` over two rows (the v2 atmosphere-exit cut), `Reentry`. No maneuver candidate (both burns have an unknown side) |
| air-circuit-recorded | Prelaunch 0, Flight 25, On the surface 362 | 362 | 362 | `Prelaunch - Flight`, `On the surface`. Planes have no maneuvers |
| refly-a-recorded (the dropped upper stage) | Ascent 0, Kerbin orbit 1 | none | none | one row. The edge 1.3 s after the line's start cannot be a row; the insertion candidate at 860 is within 45 s of the line's end |

## 5. Harmony with the finalizer and Re-Fly

- The predicted tail. The finalizer adds predicted orbit segments, a `Predicted` atmosphere section
  and the terminal data, only in the last piece of a line (4.9). Version 4 reads none of it: burns
  come from flown sections, coasts skip predicted segments and sections, and the terminal orbit is
  date-checked and read only at a real line end. So no version-4 cut lies inside a prediction. The
  version-2 environment rules never read `TrackSection.source` (neither SplitRules.cs nor
  BurnCuts.cs does; BurnCuts.cs:485 skips only predicted orbit segments), so whether a version-2
  atmosphere-entry cut can land on a predicted descent is a Phase 0 check; in the fixtures no row
  boundary sits in a predicted tail (refly-a's dropped stage keeps its 1,270 s prediction in one
  row). When the Profile learns to read the predicted tail (todo PROFILE-PREDICTED-TAIL-BLIND), its
  edges in that tail have no row boundary; the header combines them, by design (rows hold flown
  data).
- A cut inside a stretch that is later superseded. The split scan skips superseded rows
  (`FindSplitCandidatesForOptimizer`) and every superseded piece lies after a fence on its line
  (3.1), so no cut before the fence read it. Cuts made in it before the supersede stay with it,
  hidden with it.
- HEAD and TIP at the rewind point. `RecordingTreeSplitter.SplitOriginAtRewindUT` cuts with
  `SplitAtUT` directly, outside the rules, and the supersede-row guard of `CanAutoMerge` keeps HEAD
  and TIP apart. The rewind UT is a fence, so every version-4 cut on HEAD was decided from evidence
  before it: the truncation property of 3.2 says HEAD's cuts are the cuts the line had before the
  rewind. HEAD's end is a branch point, so no terminal orbit is read there.
- The fork. It is a new recording stamped version 4 (`StampSplitRulesAtCommit` on the Re-Fly
  provisional); its own maneuvers are judged on its own line, reading HEAD as its past.
- Loops. The split scan skips loop-range rows and `CanAutoMerge` refuses rows with user loop
  settings, unchanged. Version 4 cuts at commit, before a loop can be set, so a loopable phase row
  (the reason rows exist per phase, `docs/dev/research/optimizer-meaningful-split-rule.md`) comes
  out at least as fine as under version 3.
- Re-aimed transfers. Version 3's Phase 0 found that cutting the departure or the capture of a
  transfer between two children of one body cost 16 of 21 re-aimable fixture trees their re-aim or
  loiter cut, because `ReaimClassifier` needs the parking orbit, the coast and the arrival in one
  member. Version 4 keeps those transfers whole with G1 to G3, which give the same verdict on all 44
  sibling edges of the fixtures (38 interplanetary, 6 moon-to-moon). One shape differs: version 4
  may cut a KICK inside the destination's orbit section after a long stay (jool-tour: 27815115,
  28,000 s after the Jool capture), which ends the transfer row later than the capture and earlier
  than version 3's Laythe departure. Re-aim needs the arrival in the row, which it still is; Phase 0
  runs the classifier on every resulting member to prove it (7.2).
- The map and the Tracking Station. Before 4.10 a row cut is a hard break in a drawn line, so the
  extra cuts inside a section (about 20) would add breaks. After 4.10 the map groups by section and
  only a body change and an orbit-changing maneuver cut a group further, so a version-4 cut inside a
  section no longer shows. 4.10 is built before version 4 for this reason too.

## 6. Save format

- Additive. `SplitRuleVersion` is an existing optional key (`splitRuleVersion`, written only above
  1, RecordingTreeRecordCodec.cs:299-301, read :928); version 4 writes `4`. Roles keep the existing
  string set. No format, generation or layout changes; `SaveFormat.cs` needs no step and no
  `FormatGolden` folder (the policy asks for those only for a shape change).
- `SplitRuleVersionCurrent` goes from 3 to 4, so new commits, the Re-Fly provisional and the
  in-flight tree save stamp 4.
- An older build that carries the forward gate (`IsSplitRuleVersionNewerThanBuild`) holds a version-4
  row verbatim: never split, merged, trimmed or folded, its version written back. A build before
  split rule versions existed reads the rows with the version-1 rules (the accepted one-way
  downgrade versions 2 and 3 already have).
- Golden data: a committed fixture with version-4 rows (one re-harvest of an existing lane, 7.3 step
  5) and a codec round trip of a version-4 tree; the forward gate gets a cell with version 5 rows.

## 7. Risks, Phase 0 and build order

### 7.1 Risks, each with its measurement

| Id | Risk | Measurement or test |
|---|---|---|
| R1 | An edit to a frozen body re-cuts version-3 rows | the frozen-body source gate; `OptimizerRepeatPassSweepTests` forced to version 3 before and after, identical rows |
| R2 | The fence rule loses edges version 3 cuts (6 in the model: bdock and the Mun shuttle) | count per fixture in Phase 0 with the first-stored-orbit-first reading and the measured tier; owner question 8.5 if any remain |
| R3 | A cut depends on its row (a cut appears or vanishes after another cut) | row-independence cell: C(line) equal before and after cutting at every candidate, over every fixture |
| R4 | A cut moves after a Re-Fly | truncation cell: for every fence, cuts before it equal on the whole and on the HEAD-shaped line |
| R5 | Re-aim lost on a fixture | the version-3 Phase 0 harness (`OptimizerBurnCutsPhase0Tests`) forced to version 4: every tree that re-aims under version 2 re-aims with the same verdict and loiter cuts |
| R6 | Too many rows (off-edge cuts) | count per fixture; the model says about 20 over 146 lines |
| R7 | A misleading row name (`deorbit` for an undone fall) | count of off-edge cuts by role in Phase 0; question 8.3 |
| R8 | The pass gets slower on a large career | the split summary already times the pass; compare forced v3 and forced v4 over every fixture |
| R9 | A version-2 cut inside a predicted tail | Phase 0 scan of every fixture for a row boundary inside a `Predicted` section or after the last flown section |
| R10 | The model differs from the code | Phase 0 implements the cut set first as the real pure function and re-runs this measurement on it |

### 7.2 Phase 0, before any production code

1. Wait for 4.8.3, 4.8.1 and the predicted-tail reading of the Profile; re-run the edge count then
   (the edges move).
2. Write the cut-set function as pure code in the Recording module with its unit cells, but call it
   only from a measurement test: per-kind counts, fence losses, spacing drops, off-edge cuts by
   rule, decision delays.
3. Re-aim: the version-3 Phase 0 harness forced to version 4, and the same with G1 to G3 lifted for
   children of planets only (question 8.4).
4. The two causality properties (R3, R4) over every fixture.
5. The predicted-tail scan (R9).
Report the numbers in the PR; any change to a rule here goes back through review.

### 7.3 Build order, each step its own commit with its proof

1. Frozen-body gate: a source test that hashes the comment-stripped bodies of the version-1 to 3
   members and the six named helpers, red on any change. No behaviour change.
2. The shared flight-facts layer of 4.9 conclusion 2, if the Profile steps have not built it: burn
   runs with the tap filter, maneuvers, coast orbit facts with tiers and the date check, reaches and
   revolutions. Version 4's copies pinned equal to the version-3 helpers on shared cases.
3. The cut set C(line): every row of 3.4 and every guard of 3.6 as unit cells over synthetic
   sections, each shape run twice through the real pass; the 4.8.5 shapes that have a causal
   reading; the row-independence and truncation properties.
4. Dispatch behind `SplitRuleVersionManeuverCuts = 4`, still not current: the edits of 1.5, forced-
   version-4 fixture pins (every fixture's rows written down), the repeat-pass sweep forced to 4 (a
   second pass changes nothing), the frozen sweep forced to 3 unchanged.
5. Flip `SplitRuleVersionCurrent` to 4. Codec round trip, the forward-gate cell, one CHANGELOG line
   ("New flights also split at every maneuver that changes the orbit; older flights keep theirs."),
   the todo entry. Live proof: fly BDOCK-1, B46-minmus-mun-transfer and a Mun landing lane, harvest,
   and pin the produced rows against the Profile edges with the probe's join turned into a
   committed test (`SplitRuleV4FixtureAlignmentTests`), plus `CLAUDE.md`'s split-predicate
   paragraph (version 4, mirrors copied).

## 8. Open questions for the owner

Each in player terms, with a recommendation.

8.1 Coming home from the Mun into a high orbit you then keep: should the row change where you
leave the Mun's sphere? Today a sphere change never starts a row (your ruling Q9).
(a) No, keep Q9: the Profile's `Kerbin orbit` starts inside the return row, the header shows
`Return to Kerbin - Kerbin orbit`. (b) Yes, for an exit into a clear orbit around the planet only:
one more row per return. Recommendation: (a). One such edge in the fixtures; revisit after 4.8.3
(ii) is built and counted.

8.2 Rendezvous: should the row change at the first burn of a rendezvous? Knowing a burn starts a
rendezvous needs the dock that comes later, which rows may not read. (a) No row change; the header
shows `Kerbin orbit - Rendezvous` over the row. (b) A row change at every same-orbit burn within some
hours before a dock (reads ahead to the dock; safe against Re-Fly only because the reading stops at
the next separation). Recommendation: (a). 8 edges.

8.3 When a burn drops you toward the ground and you climb back to orbit, the row after it is named
`deorbit` in the phase column, while the Profile calls both burns orbit changes and the header says
`Kerbin orbit`. (a) Accept the name (the header is right). (b) Name version-4 rows after the Profile
section they start in (rows are named with hindsight; the cut stays causal; costs a Profile read per
line on every load). Recommendation: (a) now, (b) as a later change once the headers are in players'
hands.

8.4 Moon to moon (Mun to Minmus, Laythe to Vall): should those legs keep one row, as transfers
between planets must for the loop re-aim? (a) Keep them whole, as today. (b) Cut them like a trip
to a moon, if Phase 0 shows re-aim never needed them. Recommendation: (a) unless Phase 0 shows no
re-aim cost; 6 edges.

8.5 A separation right after a burn (a payload released the moment the orbit is reached) can cost
that burn its row change, because the separation is where a Re-Fly could start and the row may not
read past it. (a) Accept it. (b) Read the orbit at the separation itself, which both futures share.
Recommendation: (a) for the first build; (b) if Phase 0 still shows losses after the measured tier.

8.6 Several kicks to raise an orbit before a transfer: the Profile starts the transfer at the last
kick; rows will also change at each kick that already reaches the target, because rows cannot know
which kick is the last. (a) Accept the extra rows (they sit under the `Kerbin orbit` header).
(b) No cut until a kick's own coast leaves the planet's sphere or meets the moon (later, and lost to
any separation on the way). Recommendation: (a).

## 9. Where the rulings meet frozen behaviour or each other

1. The version gates read "version or later": `UsesBurnCutRules` (RecordingOptimizer.BurnCuts.cs:138-144)
   would give a version-4 row the version-3 cuts. Version 4 must edit that line (to `==`) or route
   around it: an edit inside frozen code, behaviour-identical for versions 1 to 3 (1.5).
2. The other dispatch sites of 1.5 (RecordingOptimizer.cs:504-505 and 1006-1015,
   RecordingOptimizer.SplitRules.cs:34, 108-134 and 620-655, CommittedListOptimizer.cs:508-517 and
   530-553) are shared by every version.
3. Causal cuts against whole transfers. Version 3 keeps a sibling transfer whole by reading the chain
   line AFTER the departure (`IsInterplanetaryTransferCut`, BurnCuts.cs:750; `GoesBetweenSiblings`,
   :797), and walks back from a later SOI change over later burns (`LeavingByLookahead`, BurnCuts.cs:98,
   430-448, 561): both hindsight. 4.9 conclusion 3 (design-mission-profile.md:1054-1065) asks for both
   causality and "Version 4 keeps every by-design exception". G1 is the causal stand-in; it agrees on
   all 44 fixture edges, and keeps a transfer whole when its heliocentric coast has no evidence
   before a fence, where version 3 might cut.
4. "Cut at every maneuver that COULD be an edge" against "keep whole sibling transfers": the
   departure and the capture of such a transfer ARE edges (`Orbit > Transfer`, `Transfer > Orbit`),
   44 of 394 (11 %), and version 4 does not cut them, by the re-aim constraint.
5. Q9 (an SOI change in space is one row, RecordingOptimizer.SplitRules.cs:437-440) against 4.8.3
   (ii) (design-mission-profile.md:748-784: a stay that starts at the SOI exit when the orbit is
   simply kept). Question 8.1.
6. Q8 (a Surface run under 30 s between air or approach runs is a graze, SplitRules.cs:40 and 319)
   against 4.8.3 (iii) and 4.8.5 (design-mission-profile.md:803 and 920: a touch and go is Descent,
   `On the surface`, Ascent). Version 4 inherits Q8; a touch and go stays one row. None in the fixtures.
7. Rule 5b (the pad time stays with the ascent, RecordingOptimizer.cs:814) against the Profile's
   Prelaunch > Ascent edge: 86 edges, by ruling.
8. The version-2 pass rules read ahead inside an atmosphere pass (the pass role from how it ends) and
   accept a braking pass's first touch per ROW (SplitRules.cs, pass map): non-causal and
   row-dependent, frozen, inherited by version 4 for roles and first entries only (3.7).
9. Neither SplitRules.cs nor BurnCuts.cs reads `TrackSection.source`; the finalizer's predicted
   atmosphere section (`RecordingFinalizationCacheApplier.AppendPredictedDescent`) is skipped by the
   Profile (MissionPhaseAnalyzer.Facts.cs:115) but not by the version-2 environment rules. Phase 0
   check (R9).
10. The Profile's own reading of a child line that starts at the atmosphere exit puts an edge 1.3 s
   after the line's start (refly-a, 3 edges): no row rule can match an edge closer than 5 s to a
   recording's end (`CanAutoSplitIgnoringGhostTriggers`).
11. Row names: the role of a causal cut (3.4) can contradict the Profile's hindsight name for the same
   burn (question 8.3); the 4.9 ruling that each row stays one recording means the header, not the
   row, carries the Profile's name.
