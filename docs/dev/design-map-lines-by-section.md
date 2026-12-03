# Map and Tracking Station lines by Mission Profile section

Status: DESIGN, not built (2026-12-03). Todo MAP-LINES-BY-PROFILE-SECTION. Owner ruling of
2026-12-03 (`design-mission-profile.md` 4.10). Replaces, once built, the draw-window clause of
`design-map-ts-render-architecture.md` Appendix A ("a later orbit or transfer appears only once the
ghost is on it") and its "NEXT, not built" section.

This file says what the map and the Tracking Station draw for a ghost under the new rule, in terms
of the mechanisms that exist today, and in which order to build it. It adds no line, no colour, no
marker and no UI; it moves where existing lines start and stop.

File and line references are against `origin/main` at 39f404bc.

## 1. Goal, non-goals, the ruling

### 1.1 The ruling, quoted

From `design-mission-profile.md` 4.10 (owner, 2026-12-03, then the card "One Profile section at a
time"):

> "from launch to after circularization burn.. thats one renderable trajectory; then comes first
> orbit + burn to change orbit; then comes new orbit; then when we get to the start of the transfer
> burn.. we have all the trajectory up to SOI exit; then in Minmus SOI we have the trajectory up to
> when we have an ellipse orbit (at the end of the capture burn)"

> "do you think we should hide segments where the ghost passed, so its cleaner? I tend to say yes..
> people care about where the ghost is going, not where it has been"

The exception, stated back to him and confirmed ("absolutely"): an orbit the ghost stays in keeps
its full ellipse, as stock draws every ship, with the maneuver that ends it drawn ahead on it.

Restated as rules (R1 to R7 are referenced through this file):

| # | Rule |
|---|------|
| R1 | The map draws one Mission Profile section at a time: a GROUP. |
| R2 | A section is cut further only at a change of body and, inside an orbit section, where a maneuver changes the orbit. |
| R3 | A maneuver that LEAVES an orbit belongs to the group after it: that group opens at the maneuver's first burn's start. |
| R4 | A maneuver that ARRIVES in an orbit belongs to the group before it: that group closes at the maneuver's last burn's end. |
| R5 | Only the part of the group AHEAD of the ghost is drawn; an open arc is drawn from the ghost forward. |
| R6 | Exception to R5: an orbit the ghost stays in keeps its full ellipse, with the maneuver that ends it drawn ahead on it. |
| R7 | Nothing of the next group is drawn. No new line, colour, marker or UI. |

It replaces one clause of the 2026-12-01 rule: a transfer or escape arc now shows from the start of
its own departure burn (the burn and the arc are one group). "Never a future orbit" still holds
between groups (R7).

### 1.2 Goal

A player looking at the map or the Tracking Station sees, for every ghost, where that ghost is
going in the part of the flight it is in now (the climb, this orbit and its next change, the whole
transfer to the SOI edge, the descent to the ground), cut where the Mission Profile cuts the flight,
not where time warp started or a recording row ended.

### 1.3 Non-goals

- No change to which ghosts get a stock map vessel or a Tracking Station entry
  (`IsTerminalStateEligibleForMapPresence`), to marker authority, to the debris rule, to dock and
  undock edges or to the below-surface rule for a conic.
- No change to loops, re-aimed arrivals, overlap copies or supply route units (5.1 to 5.3, 5.8):
  they keep today's window until looked at on their own.
- No "full path for the watched or selected ghost" (Fable's option D, todo line 274): not built.
- No change to the Profile window, the Recordings table or any recording, save or split rule.
  Groups are computed when drawn and stored nowhere.
- No change to the Director's own phase labels (5.11).

## 2. The group model

### 2.1 Source: the shared lookup

`design-mission-profile.md` 4.9 builds one shared pure function in the Missions module from a
recording to its Profile sections, first for the Recordings table section headers. This design
ASSUMES that function exists, with at least:

```
MissionProfileSections.ForRecording(recordingId) -> ProfileSectionLine
ProfileSectionLine.Sections[]: StartUT, EndUT, Kind (ProfilePhaseKind), Body, TargetBody
```

and that it returns the sections of the whole vessel LINE the recording is a piece of (a line spans
pieces, `MissionProfileLine.Pieces`), not only the recording's own span. If 4.9 lands with a
narrower shape, step 1 of section 7.4 widens it additively.

How the lookup is built for the map (decisions, each with its reason):

| Decision | Reason |
|----------|--------|
| Per committed TREE, the whole tree as the mission (`MissionProfileRequest.Mission = null`). | The map draws every committed recording; a recording is in at most one tree; a mission's include set is a Profile-window choice, not a fact about the flight (open question Q7). |
| No `ExcludedSpans`. | Same reason: an excluded span is still flown by the ghost and still drawn. |
| Recording ids are ERS-effective (`EffectiveState.ComputeERS()`). | A superseded recording draws nothing; the lookup must not read raw `CommittedRecordings` (the ERS / ELS grep gate). |
| Body facts filled by the caller from the live bodies, through the existing `RecordingOptimizer.BodyFacts`. | `MissionPhaseAnalyzer` names no live type; Missions is a headless module and stays one. |

### 2.2 What the map needs added to the lookup

All additive; the table reads none of it. Each section gains:

| Field | Meaning | From |
|-------|---------|------|
| `Maneuvers[]` | `FirstBurnStartUT`, `LastBurnEndUT`, `BurnKind`, `BeforeKind`, `AfterKind` (`ProfileOrbitKind`) | The analyzer's private `Maneuver` (`MissionPhaseAnalyzer.Burns.cs:26`), exported read-only as `PhasePlan.Maneuvers` |
| `SoiChanges[]` | `UT`, `FromBody`, `ToBody` | The plan's `SoiExit` / `SoiEntry` events |
| `IsStay` | The section is an orbit the ship stays in (Orbit, Docked; see G2) | Phase kind plus the maneuver kinds |
| `StayPeriodSeconds` | One revolution of the stay's orbit: from stored or measured elements, else the circular period at the held altitude; NaN when unknown | `ProfilePhase.FirstOrbit` / `LastOrbit` |

and the line gains `LineStartUT`, `LineEndUT`, `Usable` and `FallbackReason` (one of `eva`,
`hidden`, `partner`, `tiling`, `no-line`, `not-effective`; logged, 7.1).

### 2.3 Groups from sections

A pure function `MapLineGroups.Build(ProfileSectionLine) -> MapLineGroup[]` in
`Source/Parsek/Display/MapLineGroups.cs` (Display reads Missions; both are in the features layer, so
no backward layer pair). A group is `{ StartUT, EndUT, Kind, Body, IsStay, StayPeriodSeconds,
OpenedBy, ClosedBy, SectionIndex }`, half-open `[StartUT, EndUT)`.

| Rule | Sections | Groups |
|------|----------|--------|
| G1 | Prelaunch, Ascent, Circularization or Injection, in that order on one body | ONE group, from the line's start to the end of the circularization (or injection) maneuver's last burn (R4). The ruling names "launch to after circularization burn" as one; the Profile lists Ascent and Circularization as two phases (`ProfileElementKinds.cs:12-13`). SuborbitalHop and Flight are one group each. |
| G2 | Orbit, Docked (and Rendezvous, see Q8) | Stays. Cut at the last-burn END of every maneuver inside the section whose `AfterKind` is InOrbit (an orbit change: R2 and R4). A maneuver whose `AfterKind` is Falling or Leaving leaves the orbit and opens the next section's group (R3), so it is never inside a stay group. Each piece is `IsStay = true`, except one entered by a maneuver that left it falling and then burned back (fall-and-burn-back): that piece is open. |
| G2b | Inside a stay, two adjacent stored conics with no maneuver between them that are not the same orbit (`TrajectoryMath.AreOrbitSegmentsEquivalentForMapDisplay` false) | An implicit cut at the second conic's start. Needed for burnless shapes (the FRM-2 preset, 4.7) and for a stay whose maneuver the analyzer could not read. |
| G3 | Transfer, Flyby, Escape-like legs | One group per body: cut at every SOI change (R2). Corrections stay inside (they are not orbit sections). The arriving capture maneuver closes the last one (R4). |
| G4 | Deorbit, Descent, Reentry, Aerobraking, AtmosphericFlyby, AtmospherePass | One group each. Consecutive Deorbit, Descent and Reentry on one body are ONE group, to touchdown, splashdown or the line's end (recommended answer to Q3). |
| G5 | SurfaceStay, Drive | One group each. |
| G6 | Unclassified | One open group (never a stay). |
| G7 | EVA lines (`PhasePlan.IsEva`), a plan with `TilingProblem`, any `FallbackReason` | No groups: the recording keeps today's window (2.5). |

Edges:

- A group's `StartUT` is its first section's start, or the first burn's start of the leaving
  maneuver that opens it (R3), whichever the Profile already used: 4.8.2 and 4.8.3 put the section
  edge exactly there, so the map takes the section edge as it is and adds only the G2 / G2b / G3
  cuts.
- A group's `EndUT` is clamped to the line's data end (the chain's last data UT, predicted tail
  included; 5.4).
- A head exactly on an edge belongs to the NEXT group (half-open), so the hand-over happens once.
- A head before `LineStartUT` finds no group: the forward pass's `BeforeDataStart` path is unchanged
  (FRM-1).
- A head past `LineEndUT` finds the last group (the ghost holds its last state).

`MapLineGroups.Find(groups, headUT) -> index` is a binary search over the start UTs.

### 2.4 Chains

A chain run (several member recordings of one vessel line, `CollectChainRunMembers`) shares one
group list: the lookup is per line, so every member returns the same groups, and a group may cross
a member boundary. The forward pass already concatenates the members' segments
(`chainRunConcatScratch`), so a group end inside a later member clips that member's legs and arcs
the same way.

### 2.5 Recordings with no plan

A recording whose line has no usable plan keeps today's window exactly: `ResolveDrawFromUT`,
`ResolveDrawStopUT`, the IconOnClosedOrbit early return, the whole head leg, the arc patch's
`[segment]` clip. This is the fallback, and section 6 check C8 holds it byte-identical.

## 3. The draw rule in today's mechanisms

### 3.1 The window: what replaces `ResolveDrawFromUT` / `ResolveDrawStopUT`

Today (`GhostTrajectoryPolylineRenderer.cs:3021-3037`): `winStart = ResolveDrawFromUT(runStart,
head) = max(runStart, head)` (`ForwardRenderWindow.cs:385`), `winStop = ResolveDrawStopUT(...)`
(`GhostTrajectoryPolylineRenderer.ForwardArcs.cs:59-90`: the first non-equivalent, above-surface
conic after the head, else the run stop), and `if (!window.HasForwardRange) return;` (line 3012),
which includes the icon on a full-loop closed orbit (`ForwardRenderWindow.cs:297-313`).

New, one pure function:

```
MapDrawWindow ResolveMapDrawWindow(MapLineGroup? group, double headUT,
                                   double fallbackFrom, double fallbackStop)
  group == null  -> { From = fallbackFrom, Stop = fallbackStop, Stay = false, Src = fallback }
  group.IsStay   -> { From = headUT, Stop = group.EndUT, Stay = true,  Src = profile }
  otherwise      -> { From = headUT, Stop = group.EndUT, Stay = false, Src = profile }
```

- `ComputeForwardWindow` still runs: it feeds the fallback, `curIdx`, the logging and the
  `BeforeDataStart` skip.
- With a group, the early return on `IconOnClosedOrbit` does not fire: the stay's ellipse is still
  drawn by stock, and the pass goes on to draw the maneuver ahead on it (R6). Without a group it
  fires as today.
- The C4 descent clamp (the re-aim descent-trigger member cap) still applies after, as a `min`;
  for a grouped line it never binds, because a chain with a descent-trigger member falls back (5.2).

### 3.2 The head-gated leg pass: draw from the head on

Today the head's leg is drawn whole: `ShouldDrawLegAtHeadUT` (`LegDraw.cs:86-88`) gates it, and
`TryDrawLeg` sets `drawStart = 0, drawEnd = m - 1` (`LegDraw.cs:305-307`). Legs ahead are added by
the forward pass when `ShouldDrawForwardLeg` (`ForwardArcs.cs:35-45`) puts them in the window.

New: `PendingLegDraw` gains `ClipFromUT` / `ClipToUT` (NaN = whole leg, today). `TryDrawLeg` keeps
filling `points3` and `scratchScaledSpace` for ALL `m` samples and only narrows the VectorLine's
window:

```
(drawStart, drawEnd) = ResolveLegDrawIndexRange(recordedUTs, clipFrom, clipTo)
  drawStart = index of the last sample at or before clipFrom, clamped to [0, m - 2]
  drawEnd   = index of the first sample at or after clipTo, clamped to [drawStart + 1, m - 1]
```

| Leg | ClipFrom | ClipTo |
|-----|----------|--------|
| The head's leg, open group | head | group end |
| A leg ahead, inside the group | NaN (its start) | group end if it straddles it, else NaN |
| A stay drawn from POINTS (hand-flown, no stored conic) | `s` | `min(group end, s + P)` with `P = StayPeriodSeconds`, `s = clamp(head, groupStart, groupEnd - P)`; when the group is no longer than `P`, `[groupStart, groupEnd]`; unknown `P`: `[head, groupEnd]` |
| No group | NaN | NaN (today) |

Why the full fill stays:

- The marker ride: `TryAnchorMarkerToPolyline` (`Anchoring.cs:537-647`) lerps `scratchScaledSpace`
  between the bracket samples by `recordedUTs` and requires `lastDrawnFrame == frame`. A partial
  draw still sets `lastDrawnFrame` and leaves every sample valid, so the marker rides the line at
  the ghost exactly as today, and the bracket at the head is inside `[drawStart, drawEnd]` by
  construction (drawStart is the sample at or before the head).
- Ownership: `drewNonOrbitalLegRecordings` is published on will-draw (`WillLegDraw` = body and
  `pointCount >= 2`); the clamp keeps at least two drawn samples, so a partial draw is still a draw
  and the icon floor reads it the same way.
- The parity oracle (S1.6) compares the filled arrays, which do not change.

The Director's owned legs draw through the same `TryDrawLeg` (`TracedPathTreatment.TryDrawOwnedLeg`),
so the clip travels in `PendingLegDraw` and the Director needs no change of its own.

### 3.3 `GhostOrbitArcPatch`: the clip starts at the later of segment start and head

Today `GhostOrbitArcPatch.Prefix` (`GhostOrbitLinePatch.cs:1395` onward) reads the visible bounds
from `TryGetVisibleOrbitBoundsForGhostVessel`, keeps stock's full ellipse when the orbit is not
hyperbolic and the span is at least one period (line 1470), else samples
`OrbitArcSampler.SampleSegmentArc(orbit, start, end)` (line 1498) and falls back to stock, the full
ellipse, when the sample is not `Sampled` (line 1499).

New, a pure decision called ONLY from the arc Prefix:

```
ArcClip ResolveArcClip(segStart, segEnd, headUT, MapLineGroup? group, period, hyperbolic)
  group == null              -> today: [segStart, segEnd] (full ellipse when span >= period)
  group.IsStay               -> full ellipse (stock), whatever the span       (R6)
  head outside [segStart, segEnd) -> today: [segStart, segEnd]
  otherwise (open group)     -> from = max(segStart, head), to = min(segEnd, group.EndUT)
                                from = min(from, to - max(1 s, (to - from0) / 180))
```

- The bounds helper `TryGetVisibleOrbitBoundsForGhostVessel` is NOT changed: it is shared with the
  icon drive (`GhostOrbitLinePatch.cs:217`) and with `GhostOrbitArcCheck`; clipping there would move
  the icon and the line visibility. The head clip lives in the arc Prefix only (check C2).
- The minimum span keeps the sampled arc from degenerating as the ghost reaches the segment's end:
  a degenerate sample returns stock (line 1499), which is the FULL ellipse, a one-frame flash of
  everything R5 hides.
- The full stay: an elliptic segment of a stay group is drawn as stock's full ellipse even when its
  span is under one period (Q2). An open (hyperbolic, or escaping, or falling) segment is never
  forced full.
- The drawn-arc tap for the `DumpMapGeometry` verb records what was drawn, so map-geometry dumps
  follow without change.

### 3.4 Forward arcs: the transfer arc while the ghost is on its burn

Today `SelectForwardArcSegmentIndices` (`ForwardArcs.cs:287-309`) picks conics inside
`[winStart, winStop]` other than the head's, and the renderer draws each cached arc whole
(`GhostTrajectoryPolylineRenderer.cs:3240-3266`); `ShouldForwardDrawCurrentArc` (`ForwardArcs.cs:272`)
adds the head's own conic for a ghost with no map vessel.

New:

- Selection runs over `[head, group.EndUT]`. On a transfer burn leg the transfer conic(s) up to the
  SOI change are in the head's group (R3), so they are selected and drawn ahead of the burn. This is
  the one clause of the 2026-12-01 rule the ruling replaces. A conic in the next body is in the next
  group and is never selected (R7).
- Cached arcs keep, beside their points, the UT of each sample, computed once at sampling. A
  partial draw sets the arc line's `drawStartIndex` by binary search on those UTs (the forward arcs
  already use `drawStartIndex` / `drawEndIndex`, `GhostTrajectoryPolylineRenderer.cs:3755-3756`);
  the cache key (`BuildForwardArcKey`) is unchanged, so no re-sampling per frame.
- The current arc of a ghost with no map vessel (Destroyed and other ineligible terminals): open
  group, drawn from the head; stay group, sampled once as one full revolution (the stock ellipse has
  no stock line to come from).

### 3.5 Seam bridges

`DecideSeamBridges` keeps its rules; `IsBridgeConicOutsideDrawWindow(segStart, segEnd, head,
drawStop)` (`SeamBridges.cs:433-438`) receives the group's end as `drawStop`. So the bridge from the
transfer burn leg to the transfer conic is armed (both are in the group), and a bridge into the
next group's conic is not. A full-loop closed orbit is still skipped by `DecideSeamBridges` (it is
stock's).

### 3.6 Group edges: the hand-over

At the frame the head crosses a group edge, the old group's last piece leaves the window and the
new group's pieces enter it. The design adds no proto line toggle of its own:

- A stock line's visibility is decided by the same branches as today (the bounds helper is
  unchanged); only the SHAPE of a visible line changes (clip start, or full ellipse for a stay).
  `MapRenderTrace.IsLineBlink` (`MapRenderTrace.cs:1115-1152`) measures toggles through the pinned
  `RecordLineIntent` stamp sites, so a shape change is invisible to it, and no stamp site is added
  (check C5).
- The leg-to-conic and conic-to-leg hand-overs inside a group are today's, already covered by the
  `offWindowCovered` exemption; the conic-to-conic hand-over at an SOI change is today's
  `bodyChanged`. The other two exemptions (`windowTransitionExempt`, `tracedPathHandoffExempt`) are
  untouched.
- Polylines (legs, forward arcs) are Parsek's own VectorLines, not stock lines, and are outside the
  blink detector; they move from one group to the next in one frame because the window is computed
  once per frame from one head UT.
- Under high time warp a frame can jump over whole groups; skipped groups are never drawn, and the
  change line counts them (`skipped=n`, 7.1).

The architecture doc's section 14 says `line-blink` carries THREE exemptions
(`design-map-ts-render-architecture.md:734`); the code has four (`MapRenderTrace.cs:1115-1149`).
Fix the doc in step 8, not here.

## 4. Worked shapes

What is drawn at each moment, today and after. "Today" is what the rules of section 3's "today"
paragraphs produce for the shape, not a flight reading; the fixture profiles are the ones in
`design-mission-profile.md` Appendix A, and the synthetic shapes are written out here. Times are
mission elapsed (T+) for fixtures and seconds for synthetic shapes. "Arc" is a stock line clipped by
`GhostOrbitArcPatch`; "leg" is a traced polyline; "ellipse" is stock's full orbit.

### 4.1 Shape A: launch to orbit (mun-landing-recorded, Appendix A.2)

Profile: Ascent from T+0:00:04, circularization burn T+0:03:57 (27 s), Kerbin orbit T+0:04:25 to
T+0:30:37, transfer burn T+0:30:37 (25 s). Groups: G-A1 launch to the circularization burn's end;
G-A2 the Kerbin orbit stay to T+0:30:37 (the transfer burn leaves it, R3).

| Moment | Today | After |
|--------|-------|-------|
| T+0:01:00, climbing | The ascent leg whole (from the pad, passed part included) and every leg ahead up to the first orbit conic | The ascent from the ghost to the end of the circularization burn |
| T+0:04:10, on the circularization burn | The burn leg whole; the parking orbit not drawn (next orbit) | The burn from the ghost to its end; the parking orbit not drawn (next group) |
| T+0:15:00, in the parking orbit | If its stored segment spans a full period: the ellipse, nothing ahead (icon on a closed orbit). Otherwise the arc of the segment and the transfer burn leg ahead | The full ellipse; nothing ahead (the transfer burn is the next group's; Q1) |

### 4.2 Shape B: a parking orbit with a plane change

Synthetic: Kerbin, `a = 700 km` circular (period about 1,958 s), stored conic `[0, 3000)`, a
plane-change burn `[3000, 3040)` (InOrbit to InOrbit), stored conic at 6 degrees from 3040 on. Groups:
G-B1 `[0, 3040)` stay (the plane change arrives in an orbit and closes it, R4); G-B2 from 3040,
stay.

| Moment | Today | After |
|--------|-------|-------|
| 1000, before the burn | The ellipse (span 3000 s over one period); nothing ahead | The ellipse and the plane-change burn leg ahead on it (R6) |
| 3020, on the burn | The burn leg whole; the old line hides (its bounds no longer hold the head); the new orbit not drawn | The burn from the ghost to its end; the new orbit not drawn (next group); the old ellipse hides as today (Q6) |
| 3500, after | The new ellipse if its segment spans a period, else its arc | The new ellipse |

Fixture form: cs-career-mun4 (Appendix A.1), Mun orbit from T+8:46:46, orbit changes at T+9:59:29
(8 s) and T+10:38:16 (8 s), return burn T+11:13:05. Groups: stays `[8:46:46, 9:59:37)`,
`[9:59:37, 10:38:24)`, `[10:38:24, 11:13:05)`; the return opens the next group. At T+9:30:00 the map
shows the first Mun ellipse and the first orbit-change burn ahead; today it shows the ellipse alone
(or the arc and the burn, if the segment is shorter than a period).

### 4.3 Shape C: transfer, SOI change, capture (mun-landing-recorded, Appendix A.2)

Profile: transfer burn T+0:30:37 (25 s), corrections T+1:21:02 (19 s) and T+2:12:07 (1 s), Mun SOI
entry T+4:33:10, capture T+5:58:54 (23 s), Mun orbit from T+5:59:18 for 3m1s, Descent from T+6:02:19,
landing burn T+6:24:11 (51 s), touchdown T+6:25:08. Groups: G-C1 `[0:30:37, 4:33:10)` Kerbin side of
the Transfer; G-C2 `[4:33:10, 5:59:17)` Mun side to the capture's end; G-C3 Mun orbit stay to
T+6:02:19; G-C4 the descent to touchdown; G-C5 surface.

| Moment | Today | After |
|--------|-------|-------|
| T+0:30:50, on the transfer burn | The burn leg whole; the transfer conic not drawn (next orbit) | The burn from the ghost, the transfer conic(s) with the correction legs, up to the SOI exit |
| T+1:00:00, on the first coast | The coast's arc from its segment start, the correction leg ahead, stop at the next conic | The coast from the ghost, both corrections and the later conics, up to the SOI exit; nothing in the Mun SOI |
| T+5:00:00, inside the Mun SOI | The hyperbola's arc (segment bounds) and the capture leg ahead | The hyperbola from the ghost and the capture leg to its end; the Mun orbit not drawn |
| T+6:00:30, in the 3-minute Mun orbit | The short arc (span under a period) and, since a below-surface descent conic does not stop the line, the whole descent to touchdown ahead | The full Mun ellipse (Q2); the descent not drawn (next group, R3) |
| T+6:10:00, descending | The descent leg whole (passed part included) | The descent from the ghost to touchdown |

### 4.4 Shape D: hand-flown orbit, descent, landing, no time warp

Synthetic: Mun, held altitude 20 km (circular period at `a = 220 km` about 2,540 s), all points,
no stored conic, 3,800 s in orbit, a 30 s deorbit burn, 600 s of descent, touchdown. The Profile
needs 4.8.1 (the measured orbit tier) or the held-altitude reading to call the first part an orbit
stay; until then it may read it as one leg (and the map then shows that leg from the ghost on).

| Moment | Today | After |
|--------|-------|-------|
| 500, orbiting | The whole recorded leg (if one leg: all 4,400 s of orbit and descent) | One loop: `[500, 3040)` |
| 3,500, the last loop | Same | The last loop `[1260, 3800)`, ending at the deorbit burn's start (Q4) |
| 3,900, descending | Same | From the ghost to touchdown |

### 4.5 Shape E: rendezvous and dock (bdock-recorded, Appendix A.3, second tree)

Profile: Circularization ending T+0:05:01, Kerbin orbit to T+2:22:38, Rendezvous from T+2:02:33
(phasing burn 8 s), Approach burns (3) from T+2:17:16 (20 s), Docked T+2:22:38, undock T+2:22:39,
End Orbiting. Groups (Q8: rendezvous read as orbit stays): stay to the phasing burn's end; stay to
the approach burns' end; stay to the dock; the docked second; the final stay.

| Moment | Today | After |
|--------|-------|-------|
| T+1:00:00, parking | Ellipse alone, or arc plus phasing leg (by segment span) | Ellipse and the phasing burn ahead |
| T+2:10:00, after phasing | Ellipse alone, or arc plus the approach legs | Ellipse and the approach burns ahead |
| T+2:20:00, closing | The approach legs whole as the head reaches them | Ellipse; the remaining approach burn from the ghost |
| After the undock | Stock's ellipse (Orbiting terminal) | Stock's ellipse (final stay) |

The dock and undock edges are not moved (check C6).

### 4.6 Shape F: crash with a predicted tail (refly-a-recorded-replay-scope pod)

Pod `8da7c2c2...` (the chain head `32ca5546...` is the launch): predicted coast `[1078.05,
2186.58]`, atmospheric descent `[2186.58, 2348.55]`, Destroyed, no map vessel. Groups: one falling
group to 2348.55 (G4 with Q3's answer; the coast's periapsis is below the surface).

| Moment | Today (FW-23 / RF-7M readings) | After |
|--------|-------------------------------|-------|
| 1500, on the coast | The current arc drawn whole by the forward pass (`arcs=1`, `[1078.05, 2186.58]`), the descent leg ahead, `drawStop=Infinity` | The arc from the ghost to 2186.58, the descent leg ahead, `drawStop` at the group end |
| 2250, descending | The descent leg whole; `runArcs+=0 drawFrom=<head>` | The descent from the ghost to the impact |

### 4.7 Shape G: the FRM-2 burnless preset (`frm-passed-orbits`)

Synthetic (`SyntheticRecordingTests.cs:8716-8840`): ascent points to 281.16, then four burnless
Kerbin conics `[281.16, 581.16)` `a = 700 km`, `[581.16, 881.16)` 720 km, `[881.16, 1781.16)`
8,000 km e 0.9, `[1781.16, 2681.16)` 8,200 km e 0.88; Orbiting. All bound and clear, no maneuver.
Groups by G2b's implicit cuts: four stays.

| Moment | Today | After |
|--------|-------|-------|
| 400, first conic | Its arc `[281.16, 581.16]`, `drawStop=581.2`, `runArcs+=0` | Its full ellipse; `drawStop=581.2`, `runArcs+=0` |
| 1200, third conic | Its arc, `drawStop=1781.2` | Its full ellipse; `drawStop=1781.2` |

If the Profile reads no usable plan for this preset, the recording falls back to today's window, and
FRM-2's pins hold the same way (7.3).

## 5. Interactions and exclusions

| # | Area | Decision | Reason |
|---|------|----------|--------|
| 5.1 | Loops (loop units, loop-shifted bounds) | Fallback: today's window | The Profile's UTs are recording UTs; a loop cycle shifts them, and the bounds helper's loop shift (`GhostMapPresence.OrbitLines.cs:495-626`) is not something a group should second-guess. Ruling: loops keep their own rules until looked at (Q5). |
| 5.2 | Re-aim and descent-trigger members (`IsDescentTriggerMember`, `ForwardArcs.cs:169`; the C4 clamp) | Fallback for a chain with any re-aimed or descent-trigger member | A re-aimed conic is not the recorded one the Profile read; the C4 clamp stays the guard. |
| 5.3 | Overlap copies | Fallback | They are loop playback (5.1). |
| 5.4 | The predicted tail | Part of the last group: a group's end is clamped to the chain's data end, predicted tail included; if the Profile line ends before the tail, the last group extends over it | The tail is the authored surface past the last section (rulings Q1a / Q2); the endpoint ends it where it ends. |
| 5.5 | Ghosts with no map vessel | Same rule; the forward pass draws what stock would (3.4): open arc from the head, stay as one sampled revolution | Destroyed ghosts must read the same as eligible ones; no new ProtoVessel (check C1). |
| 5.6 | The Tracking Station | Same rule, same code | The renderer and the arc patch already serve both scenes (FRM-2 flies in the Tracking Station); the ruling names both. |
| 5.7 | Far watch and Mission Rewatch | Same rule; no special case for the watched ghost | The ruling has no exception for it; option D stays a possible follow-up. A rewatch replays committed recordings at their own UTs, so groups apply as is. |
| 5.8 | Supply routes | Fallback | A route run is re-timed like a loop unit (5.1); the route overview line is retired (Appendix A). |
| 5.9 | High time warp | Groups the head jumps over are never drawn; the hand-over is one frame; counted in `skipped=` | R5 and R7 leave nothing to catch up. |
| 5.10 | Performance with many ghosts | Per drawn recording per frame: one dictionary lookup and one binary search; per proto ghost in the arc Prefix: one lookup; zero per-frame allocations. Groups are rebuilt only when `RecordingStore.StateVersion` or the ERS version moves, lazily, at most one tree per frame, with today's window until a tree is ready | The rule draws fewer lines than today; the analyzer run is the only cost and it is bounded and cached. |
| 5.11 | The Director's phase labels (`PhaseKind`: Ascent, DepartureLoiter, SoiDeparture, ...) | Unchanged; groups do not read them and they do not read groups | They are cosmetic, outside the parity set; making one depend on the other ties two vocabularies together for no player gain. A later pass may rename them after the Profile kinds. |
| 5.12 | EVA kerbals | Fallback | The Profile's EVA lines group differently (`GroupEva`) and their lines are short; nothing in the ruling names them. |
| 5.13 | Debris | Fallback unless the debris recording has its own usable line | Debris has no mission line of its own in most trees; the debris rule is not moved. |

## 6. What must not move (checks)

| # | Check | How it is held |
|---|-------|----------------|
| C1 | Map vessel and Tracking Station entry eligibility (`IsTerminalStateEligibleForMapPresence`) is unchanged; no new ProtoVessel. | Existing cells; no edit to `GhostMapPresence`. |
| C2 | `TryGetVisibleOrbitBoundsForGhostVessel`, the icon drive and `GhostOrbitArcCheck` are unchanged. | A source gate: the head clip is called from `GhostOrbitArcPatch.Prefix` only. |
| C3 | Marker authority (`ShouldDrawNonProtoMarkerForGhost`, the icon floor, `ghostsWithSuppressedIcon`, `IsIconSuppressed`) is unchanged; the marker rides the leg at the ghost. | `points3` and `scratchScaledSpace` stay full; existing anchoring cells. |
| C4 | `drewNonOrbitalLegRecordings` is published on an actual draw only; a partial draw keeps at least two samples. | `ResolveLegDrawIndexRange` cells. |
| C5 | No new `RecordLineIntent` stamp site; `IsLineBlink`'s four exemptions untouched; no `line-blink` on the non-loop lanes RF-7M, RF-7T, RF-8, S1.6-render-parity, V1-map-dwell-mun-orbit, VN-13. | `LineBlinkWindowExitExemptionTests`; the lanes fly in step 6. |
| C6 | The debris rule, dock and undock edges, and the below-surface conic rule (`IsOrbitSegmentBelowSurface`) are unchanged. | Existing cells. |
| C7 | Loops, re-aim, overlap copies and routes are byte-identical. | They take the fallback; the existing loop cells pass unchanged. |
| C8 | A recording with no group draws exactly today's window. | Every existing `ResolveDrawStopUT_*`, `ResolveDrawFromUT_*`, `RunDrawWindow_*`, `IsBridgeConicOutsideDrawWindow_*`, `ShouldDrawLegAtHeadUT_*`, `ShouldDrawForwardLeg_*`, `SelectForwardArcSegmentIndices_*`, `PredictedTail_*` cell passes unchanged, plus `MapGroupWindowTests.NoGroup_IsTodaysWindow`. |
| C9 | Nothing draws before a recording starts. | FRM-1; `FutureRecordingMap_DrawsNoRunBeforeItsStartAndOneAfter`. |
| C10 | No new line, colour, marker, window, setting or screen message. | Review; `design-gui-inventory.md` tallies unchanged. |
| C11 | No save, recording or split-rule change; groups stored nowhere. | No codec edit; `SaveFormatTests` unchanged. |
| C12 | The parity oracle reads the same arrays. | S1.6-render-parity flies in step 5. |
| C13 | The Director's ownership is unchanged. | `PolylineDriverWalkDeleteGateTests`; the clip goes through `PendingLegDraw`. |
| C14 | Architecture: no new backward layer pair, no new headless leak, no new untagged mutable static (the group cache is an instance field of the renderer). | `scripts/arch` suites (layers, headless, lifetimes). |

## 7. Logging, tests, lanes, build order

### 7.1 Logging and tracing

All on the existing `[Parsek][...][Polyline]` / map tags, InvariantCulture where a test reads them.

- `Render run:` gains, after `drawStop=`: `group=<kind> groupStart=<ut> groupEnd=<ut> stay=<0|1>
  groupSrc=<profile|fallback:<reason>>`. Appended at the end, so the pinned prefixes (FRM-1, FRM-2,
  FW-23, RF-7M) still match.
- `Map group:` (VerboseOnChange per recording): `rec= idx=k/n kind=Leg|Stay phase=<ProfilePhaseKind>
  body= span=[a,b] openedBy=<start|maneuver:<BurnKind>|soi|implicit> closedBy=<...> src=
  skipped=<n>`.
- `Map groups built:` (Verbose, one per tree build): `tree= lines= recordings= groups=
  fallbackLines= ms=`.
- The arc patch's clip line gains `clipFrom=segment|head clipTo=segment|group`; a stay logs `Arc
  full stay: pid= rec= span= period=` (rate-limited per pid).
- `Leg clipped: rec= leg= drawStart= drawEnd= m=` and `Forward arc clipped: rec= key= from=`
  (VerboseRateLimited, per-recording keys).
- Tracer (`mapRenderTracing`): a Tier-B `map-group` EmitOnChange key per pid (group index, kind,
  span, src). Optional Tier-C `group-leak`: a drawn line whose span reaches past the head's group
  end; it needs a `LogContractTests` entry before any lane may forbid it.

### 7.2 Tests (xUnit)

New classes and cells:

- `MapLineGroupsTests`: `Build_LaunchToOrbit_IsOneGroupToTheCircularizationEnd`,
  `Build_OrbitWithOrbitChange_CutsAtTheLastBurnEnd`, `Build_TransferAcrossSoi_OneGroupPerBody`,
  `Build_LeavingManeuver_OpensTheNextGroupAtItsFirstBurn`, `Build_FallAndBurnBack_IsOpen`,
  `Build_StayBurnless_ImplicitCutAtANewConic`, `Build_Docked_IsAStay`,
  `Build_DeorbitDescentReentry_IsOneGroup`, `Build_Eva_FallsBack`, `Build_TilingProblem_FallsBack`,
  `Build_LoopMember_FallsBack`, `Find_HeadOnEdge_IsTheNextGroup`, `Find_BeforeLineStart_IsNone`,
  `Find_PastLineEnd_IsTheLastGroup`.
- `MapGroupWindowTests`: `NoGroup_IsTodaysWindow`, `OpenGroup_DrawsFromTheHeadToTheGroupEnd`,
  `StayOnAClosedOrbit_DrawsTheManeuverAhead` (no IconOnClosedOrbit return),
  `PointsStay_ShowsOneRevolution` (three cells: group shorter than P, head early, head late),
  `PointsStay_UnknownPeriod_DrawsFromTheHead`.
- `GhostTrajectoryPolylineBuildTests` additions: `ResolveLegDrawIndexRange_HeadInsideTheLeg`,
  `_HeadOnTheLastSample_KeepsTwoSamples`, `_GroupEndInsideTheLeg`, `_NaN_IsTheWholeLeg`;
  `RunDrawWindow_GroupedTransfer_DrawsTheTransferArcFromTheBurnStart`;
  `RunDrawWindow_GroupedTransfer_DrawsNothingInTheNextBody`;
  `IsBridgeConicOutsideDrawWindow_GroupEnd_ArmsTheBurnToArcBridge`.
- `GhostOrbitArcClipTests`: `ResolveArcClip_NoGroup_IsTheSegment`,
  `_Stay_IsTheFullEllipseUnderOnePeriod`, `_Open_StartsAtTheHead`, `_Open_StopsAtTheGroupEnd`,
  `_HeadOutsideTheSegment_IsTheSegment`, `_NeverDegenerate` (head one tick before the end),
  `_Hyperbolic_NeverFull`.
- Forward arc sample UTs: `ForwardArcSampleIndex_Elliptic_BinarySearch`,
  `ForwardArcSampleIndex_Hyperbolic_BinarySearch`, `ForwardArcCurrentStay_SamplesOneRevolution`.
- Fixture lookup cells (`MissionProfileSectionsMapTests`, over the committed fixtures, no live
  KSP): mun-landing-recorded (groups of 4.1 and 4.3), cs-career-mun4 (the three Mun stays of 4.2),
  bdock-recorded (4.5), the refly-a pod (one group to 2348.55, 4.6), the FRM-2 preset (four stays or
  a fallback, 4.7), and the FRM-3 preset (7.3).
- `LogContractTests` entries for `Map group:`, `Map groups built:` and the appended `Render run:`
  tokens (and `group-leak` if built).
- A source gate: `TryGetVisibleOrbitBoundsForGhostVessel` and the icon drive name no group type
  (check C2).

### 7.3 Lanes

| Lane | Change | Expected |
|------|--------|----------|
| FRM-2-map-draws-no-passed-segments | None at first; add `groupSrc=` pins after a flight | Green unchanged: G2b's implicit cuts give the same `drawStop=581.2` / `1781.2` and `runArcs+=0`, and a fallback gives today's tokens. Its forbidden `curIdx=[0-2] ... runArcs+=[1-9]` holds. |
| FW-23-far-watch-predicted-tail-rendered | Re-pin: the `Forward pass draws the current arc ... arcs=1` line stays; add a `Forward arc clipped: rec=8da7c2c2...` token on the coast mark | The descent mark's `runArcs+=0 drawFrom=2(...)` pin (line 155) holds. |
| RF-7M-predicted-tail-map-render | Re-pin line 291: `drawStop=Infinity` becomes the group end (pre-registered `drawStop=2348\.[56]`, read from the first flight before arming) | The leg census `runLegs+=[1-9]` holds. |
| FRM-1, RF-7T, RF-8, S1.6-render-parity, V1-map-dwell-mun-orbit, VN-13 | None | Must fly green, with no `line-blink` (C5, C9, C12). |
| NEW FRM-3-map-lines-by-section | New | See below. |

FRM-3 (check `harness/scenarios/` on every open PR branch for the id before claiming it; only FRM-1
and FRM-2 exist on `origin/main` at 39f404bc):

- Tier `operator` (as FRM-2), Tracking Station, host save `gloops-airshow` (FRM-2's host, its
  injection step reused), one injected, non-looped single-recording tree from a new preset
  `profile-sections-map` in `SyntheticRecordingTests`.
- The preset is physically shaped and has burns the analyzer can read (engine ignition and shutdown
  part events on every burn leg): ascent points (0 to 180 s), circularization burn (180 to 210 s),
  Kerbin parking stay `a = 700 km` over one period, plane-change burn (30 s), second parking stay,
  transfer burn (140 s), a Kerbin transfer conic to the SOI change, a Mun hyperbola, capture burn
  (30 s), a Mun orbit stay over one period, Orbiting. Its numbers are fixed in step 1 and a cell
  (`ProfileSectionsMap_ProfileReadsTheIntendedSections`) runs the real analyzer on it and pins the
  groups, so the lane never reads a preset the Profile disagrees with.
- Marks, each by an explicit-UT `WarpToUT` and a minimal dwell (one `Render run:` emission):
  `frm3-on-parking` (`group=Orbit ... stay=1`, `runLegs+=1` for the plane change ahead);
  `frm3-on-transfer-burn` (`group=Transfer`, `runArcs+=1` for the transfer conic, the clause the
  ruling replaces); `frm3-on-transfer-coast` (`clipFrom=head`; forbidden: a run arc in the Mun
  group); `frm3-in-mun-soi` (`clipFrom=head`, `runLegs+=1` for the capture); `frm3-on-mun-orbit`
  (`Arc full stay`, `runLegs+=0 runArcs+=0`).
- Forbidden: `[ERROR]`, `line-blink`, and a `Render run:` whose `groupEnd` is past the mark's group.
- Written to the fast-lane checklist (`harness/README.md` -> "Authoring a fast lane"): reuse a
  host's flight, explicit-UT waits, minimal dwells, fail fast, tight count windows, tier by measured
  p50, a `flight_efficiency.py` check after the first green flight. `harness/tools/lane_catalog.py`
  and the `autotest-status.md` row in the same commit.

### 7.4 Build order (small, shippable, each with its proof)

| Step | What | Proof |
|------|------|-------|
| 0 | The 4.9 recording-to-sections lookup (prerequisite, its own design) | Its own cells and lanes. |
| 1 | Additive exports: `PhasePlan.Maneuvers`, the section fields of 2.2, the line fields; the `profile-sections-map` preset | `MissionProfileSectionsMapTests` over the fixtures; the analyzer's existing cells unchanged. |
| 2 | Pure functions, not wired: `MapLineGroups.Build` / `Find`, `ResolveMapDrawWindow`, `ResolveLegDrawIndexRange`, `ResolveArcClip`, the arc sample index | 7.2's new cells. |
| 3 | Wired LOG-ONLY: the group cache, `Map group:`, `Map groups built:`, the `Render run:` tokens; nothing drawn differently | FRM-2, FW-23, RF-7M fly green with the new tokens; their readings set the pre-registered values of steps 4 to 7. |
| 4 | The forward-pass window and the seam bridges use the group (3.1, 3.5) | FRM-2 green; RF-7M re-pinned; C8 cells. |
| 5 | The partial leg draw (3.2) | S1.6-render-parity, RF-7T, RF-8, VN-13 green; the marker ride cells. |
| 6 | The arc patch clip and the full stay (3.3) | V1-map-dwell-mun-orbit and the C5 lanes with no `line-blink`; `GhostOrbitArcClipTests`. |
| 7 | The forward current arc clip and the stay revolution (3.4) | FW-23 re-pinned; FRM-3 first flight, then armed. |
| 8 | Docs: replace the draw-window clauses of `design-map-ts-render-architecture.md` Appendix A and its "NEXT" section, fix its "THREE exemptions" line, close the todo, update the 2026-12-01 todo entry (line 274), CHANGELOG | Doc-spec sync cells. |

Each step is its own PR; steps 4 to 7 can each be reverted alone because the fallback is today's
window.

## 8. Open questions and ambiguities

### 8.1 Open questions (player terms)

| # | Question | Options | Recommendation |
|---|----------|---------|----------------|
| Q1 | When a ghost sits in its parking orbit before leaving for the Mun, should the map already show the burn that will take it out? | (a) No: it appears when the ghost reaches it, together with the whole transfer. (b) Yes, drawn ahead on the ellipse. | (a). The ruling puts a leaving burn in the group after it; (b) would show the start of the next group. |
| Q2 | An orbit the ghost stays in for less than one full lap (a short parking orbit before a landing): full ellipse, or only the part it will fly? | (a) Full ellipse. (b) Only the part ahead. | (a). It is an orbit, and stock draws every orbit full; a part-ellipse would read as a transfer. |
| Q3 | Deorbit, the fall and the reentry: one line to the ground, or three? | (a) One. (b) One per Profile section. | (a). The ghost is going to the ground; three short lines would hide where it lands until late. |
| Q4 | A hand-flown orbit with no time warp has no stock orbit to draw. Show one lap ahead of the ghost? | (a) One lap from the ghost. (b) The whole time in orbit. | (a). It reads like the stock ellipse; (b) overdraws the same circle many times. |
| Q5 | Looping ghosts and supply route ships: keep today's look for now? | (a) Yes. (b) Apply the rule per loop cycle. | (a). The ruling leaves them out; per-cycle timing needs its own look. |
| Q6 | During a burn that changes an orbit, should the old orbit stay on screen until the burn ends? | (a) No, it hides as today. (b) Keep it. | (a). Today's behaviour; keeping it needs a stock line the bounds helper does not hold, and the new orbit appears right after. |
| Q7 | If a mission hides a vessel in its Profile, should the map still draw that vessel's ghost line by section? | (a) Yes, the map ignores the mission's include set. (b) Fall back to today's look. | (a). The include set is a Profile-window choice; the ghost still flies. |
| Q8 | While closing on a target in orbit, does the map show the orbit and the next approach burn, or the path to the target? | (a) The orbit and the next burn. (b) Everything to the dock. | (a). The ship is orbiting; the Profile calls rendezvous a leg, but the ruling's stay exception fits what is on screen. |

### 8.2 Where the ruling and today's code or pinned contracts disagree

| # | Where | What |
|---|-------|------|
| A1 | `ForwardRenderWindow.cs:297-313` with `GhostTrajectoryPolylineRenderer.cs:3012-3025` | The icon on a full-loop closed orbit ends the pass: nothing ahead. R6 draws the maneuver that ends the stay ahead on it. |
| A2 | `GhostTrajectoryPolylineRenderer.ForwardArcs.cs:59-90` (`ResolveDrawStopUT`) and the comments at `GhostTrajectoryPolylineRenderer.cs:3033-3037` | The line stops before the next new orbit, so a transfer arc never shows while the ghost is on its burn. R3 shows it from the burn's start. |
| A3 | `GhostTrajectoryPolylineRenderer.LegDraw.cs:86-88` and `:305-307` | The head's leg is drawn whole, its passed part included. R5 draws it from the ghost. |
| A4 | `GhostTrajectoryPolylineRenderer.ForwardArcs.cs:16-45` | Comment and rule "the current leg drawn in full". |
| A5 | `GhostOrbitLinePatch.cs:1470` and `:1498-1499` | The arc is clipped to `[segment]` and is full only when the span is a period or more; a degenerate sample returns stock's full ellipse. R5 clips from the head (needs the minimum span), R6 makes every stay full. |
| A6 | `GhostTrajectoryPolylineRenderer.ForwardArcs.cs:287-309` with `GhostTrajectoryPolylineRenderer.cs:3240-3266` | Forward arcs are cached and drawn whole; no per-sample UT. |
| A7 | `design-map-ts-render-architecture.md` Appendix A (lines 1035-1054) and `todo-and-known-bugs.md:274` | The pinned 2026-12-01 player rule ("a later orbit or transfer appears only once the ghost is on it"). |
| A8 | `ForwardRenderWindow.cs:90-97` | The `ForwardWindow` comment ("past + current + future ... persist") is stale even for today. |
| A9 | `design-map-ts-render-architecture.md:734` vs `MapRenderTrace.cs:1115-1149` | The doc says three `line-blink` exemptions; the code has four. |
| A10 | `design-mission-profile.md` 4.10 (last paragraph) | "A span of a full period or more keeps the stock ellipse" (today's arc rule) vs R6 "an orbit the ghost stays in keeps its full ellipse" (every stay). This design follows R6 (Q2). |
| A11 | `ProfileElementKinds.cs:12-13` | Ascent and Circularization are separate phases; the ruling makes launch to after the circularization burn one group (G1). |
| A12 | The ruling's own two clauses | "The maneuver that ends it drawn ahead" vs "a leaving maneuver belongs to the group after it". Read here as: an orbit-to-orbit maneuver (after-kind InOrbit) ends the stay and is drawn ahead on it; a maneuver that leaves the orbit (falling or leaving) is the next group's and is not (Q1). An orbit change both leaves an orbit and arrives in one; R4 wins. |
| A13 | `MissionPhaseAnalyzer.Burns.cs:26` | `Maneuver` is a private class; the map needs it exported (2.2). |
| A14 | `MissionProfileBuilder.BuildProfile` (`MissionProfileRequest.Mission`, include set) | The Profile is per mission and include set; the map is per recording over all committed trees (2.1, Q7). |
| A15 | `SyntheticRecordingTests.cs:8761-8768` | The FRM-2 preset has no burns, so the Profile may read no orbit edges there; G2b's implicit cut (or the fallback) keeps FRM-2's pins. |
| A16 | `harness/scenarios/RF-7M-predicted-tail-map-render.toml:291` | Pins `drawStop=Infinity`; a group end is finite. |
| A17 | `GhostOrbitLinePatch.cs:217` | The visible-bounds helper is shared with the icon drive; the head clip must not go there (C2). |
| A18 | `design-mission-profile.md` 4.8.3 | Rendezvous is a LEG in the Profile; the map draws it as orbit stays (Q8). |
