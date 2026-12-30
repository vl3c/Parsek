# Mission Profile window (design)

Status: P1a built and live-proven; the P1b core (analyzer, lines, builder, row model) built
2026-11-22 and the window, buttons, seam op, gallery states and census captures built 2026-11-23
(sections 10.1, 10.2); GUI-4 captured it and set the mirror epochs the same day. The section
edges of 4.8 (owner request 2026-12-03) are built: maneuvers, stays and legs, descents read back
from the landing, the Rendezvous read back from the dock and the measured orbit tier (10.3, 10.4).
Built on the same plan: the Recordings table section headers (4.9, 2026-12-03), the map and
Tracking Station lines by section (4.10, 2026-12-04, `design-map-lines-by-section.md`) and split
rule version 4 for new flights (4.9 conclusion 3, `design-split-rule-v4.md`, current since
2026-12-06). Roadmap Phase 17, first
deliverable. Mockup: the "Parsek Profile Mockup" HTML page published with this doc (three missions
from committed fixtures). Inputs: `docs/dev/done/research/mission-profile-foundation-notes-2026-11-21.md`
(Fable review F1-F6), the split rule versions 2 / 3 (`RecordingOptimizer.SplitRules.cs`,
`RecordingOptimizer.BurnCuts.cs`, design section 14 / 14.1 of
`docs/dev/done/plans/optimizer-persistence-split.md`), the Mission Log (`StructureListWindowUI`,
`MissionStructureListBuilder`), a web survey of real mission profiles (section 13), and two design
reviews (Opus and Fable, 2026-11-22, section 15).

Owner ruling (Vlad, 2026-12-16): the graphic profile (P4) will not be built; the text profile is
useful enough. P4 is dropped. P2 and P3 are closed as done by other work (the measured tier of
10.4, split rule version 4, `docs/dev/design-split-rule-v4.md`); nothing further is scheduled
(roadmap Phase 17).

## 0. Owner request and the UI-surface exception

Owner request (Vlad, 2026-11-22): "it will be in the Missions window, a button to the left of Log
(per mission), and it will open a window similar to mission log called Profile, which will contain
the tree like list of the elements of the Profile; I want to see a design first of what the Profile
will look like".

This is an owner ruling for a new window, an exception to the `.claude/CLAUDE.md` rule "No new
player-facing UI surfaces", in the same shape as the Route History window: the Profile is a log-table
window built from the Mission Log's chrome (`StructureListWindowUI`: the same table styles, column
header row, body box, row style, single-line hover strip and Close button), opened only from a
button on a mission row. It is not a precedent for other new windows. The exception is
listed in `.claude/CLAUDE.md` next to the Route History one, and its full ruling is
`docs/dev/design-gui-inventory.md` section 8.

Owner design note (2026-11-22): the classifier cannot be a simple conditional forward pass, because
a phase depends on more than the span in front of it; coming from deep space and touching the
atmosphere for the first time can be an orbital capture, a trajectory adjustment, the start of a
skip, or a direct descent. Section 4 is built around that.

## 0.1 What earlier plans and rulings already decided

A sweep of the roadmap, the design docs, `docs/dev/research/`, `docs/dev/done/` plans, the open and
archived todo volumes, `docs/dev/autotest-roadmap.md` and the umbrella `docs/handoff/` folders for
"mission profile", "profile", "Phase 17", "profile generator" and related terms (2026-11-22). The
todo volumes and autotest docs use "mission profile" only for harness flight scripts, and
`docs/parsek-logistics-supply-routes-design.md:1668` only in passing; neither decides anything
here. What does decide something:

| Source | Decision | Used here |
|---|---|---|
| `docs/roadmap.md:651-662` (Phase 17, PR #2717) | Read every recording of a mission from launch to its last ending; a NASA / Apollo-style profile, first as a text report, later as a graph with a phase diagram. Contents: phases in order, a mission-elapsed-time sequence of events (staging, engine start / cutoff, fairing and decoupler separations, docking, EVAs, parachutes, crashes), burns (time, duration, engine, delta-v, orbit before / after), a delta-v budget (planned versus used), the vessel and stage tree with how each piece ended, key numbers (max altitude, speed, max-Q / heating if recorded, duration). | The window is the text report; the graph is P4. Phases, burns, orbit before / after, the vessel tree, the mission clock and the duration are in. Where this design narrows the roadmap list it says so in the open questions (Q3, Q8-Q10), not silently. |
| `docs/dev/done/research/mission-profile-foundation-notes-2026-11-21.md:26-38` (F1) | Optimizer rows cannot be the profile elements: route sources, loop ranges, superseded / held / version-1 rows are never cut; no rendezvous row; the capture burn sits inside the transfer row. Phase 17 must classify a whole vessel line from sections, branch points and part events. | Section 4: the analyzer never reads rows or roles. |
| same file `:42-44` (F1), `:45-48` (F2), `:57-60` (F4) | One pure analyzer returning the ordered elements, the cut list and the role per piece; one vessel-line walker on `VesselIdentity` / `EffectiveState` (ReaimClassifier to use it); one role registry, `space` kept as "unclassified space". | Sections 4.1, 5, 10. The cut list is NOT produced in P1 (review finding, section 15); `In space` is the unclassified phase. |
| same file `:49-56` (F3), `:61-62` (F5), `:63-64` (F6) | Burns with delta-v and orbit before / after are not derivable from today's data near a planet; one sidecar format bump with an extension block is the fix; aerobraking vs aerocapture naming can wait. | Superseded for delta-v by the owner's 2026-11-22 decision: the game's own delta-v is recorded as additive snapshots (8.1, no format bump); the orbit stamps of F3 stay P2; the profile names aerocapture itself (rows keep `aerobraking`). |
| same file `:66-83` (orbit-kind model) | Stock's own situations (falling / in orbit / leaving), judge a burn in the body where it ends, never cut at an SOI line, staging gaps up to 10 s, a burn broken by on-rails time is two burns, unknown means no claim, lookahead changes rows when a flight is flown again. | Section 4.3 stage 1 facts; the hindsight note in 4.2. |
| `docs/handoff/recording-split-review/atmosphere-pass-analysis.md:95-98` (owner, 2026-11-20) | Rows must read like the elements of a mission profile, in the Phase 17 vocabulary (ascent, coast, capture, descent + landing). | The phase names match the row roles where both exist. |
| same file `:46-70` and `docs/dev/done/plans/optimizer-persistence-split.md:989-998` (version 2) | An atmosphere pass is classified by how it ENDS: on the ground = final descent from its first entry; back in space for over 2 minutes = a braking pass; hops out under 2 minutes belong to the same pass (a skip). An aerobraking campaign is one element; aerocapture is arrival / capture. | Section 4.3 stratum (c) uses the same 2-minute hop and the same "how it ends" reading. |
| same file `:99-127` and `:128-167`, answered `:121-127`, `:219-221` (owner, 2026-11-20) | Ascent ends at the atmosphere exit, then a distinct circularization element; a departure burn opens the transfer, the capture burn closes it (transfer = departure burn + coast + capture burn); deorbit element on every body ("Yes, deorbit row"); airless descent from the deorbit burn; reentry from the first atmosphere touch; an SOI change is never a boundary (ruling Q9). | Phase kinds 3.1 (`Circularization`, `Transfer`, `Deorbit`, `Descent`, `Reentry`), SOI changes as events. |
| same file `:197-198` (Fable second opinion) | Drag cannot lift the low point out of the atmosphere, so an aerocapture or aerobraking element runs until the raise burn ends. | Stratum (c) ends braking phases at the raise burn. |
| `docs/dev/done/plans/optimizer-persistence-split.md:1010-1047` (version 3) | Orbit kind evidence order (the coast's own SOI change, on-rails checkpoint elements or the terminal orbit, an SOI crossed with no burn, atmosphere / ground boundaries); point velocities never read; a burn with no evidence on both sides is never judged; a burn is a run of physics `ExoPropulsive` sections with gaps up to 10 s, ended by an on-rails gap or an SOI change. | Stage 1 facts and the burn definition reuse the BurnCuts helpers (section 4.3). |
| `.claude/CLAUDE.md` "No new player-facing UI surfaces" and its Route History exception | New windows need an owner ruling; the Route History reuses the Log's template and is not a precedent. | Section 0: the owner's 2026-11-22 request is that ruling, recorded the same way. |
| `docs/handoff/recording-split-review/STATUS.md:122-126` (owner, 2026-11-21) | The profile feature, its analyzer, line walker and format bump were deferred out of the split task into this feature. | This doc owns them; P1 builds the analyzer and the line view, P2 the format bump. |

## 1. Goal and non-goals

Goal: for one mission, show WHAT THE FLIGHT DID as a short tree of named elements, the way a real
mission profile reads (Apollo by the Numbers: Ascent Phase, Earth Orbit Phase, Translunar Phase,
Lunar Orbit Phase, Transearth Phase, Recovery): phases (spans with a body, a start and a duration)
that contain events (instants and burns: separations, docking, EVA, SOI changes, touchdown), with
the key numbers per row (orbit, delta-v, duration).

The Mission Log stays what it is: the flat, complete, chronological event list (every staging,
dock, undock, EVA, terminal). The Profile is the structured summary over the same flight. The two
can be open at once.

Non-goals for this feature:
- No change to rows, cuts or roles, and nothing the replay reads. The one recording change is the
  additive delta-v snapshot node (8.1); the window itself reads committed data only and writes nothing.
- No optimizer cut list or role output (P3, with its own causal-evidence contract, section 10).
- No graphic phase diagram (the roadmap's later "graph with visuals"); the analyzer below is the
  data it will need.
- No planning (what a burn should be), only what was flown.
- No change to the map or the Tracking Station by the window itself. A separate change makes their
  lines follow the sections (owner ruling 2026-12-03, 4.10, built 2026-12-04); it reads the same
  plan.
- No actions. Every row control stays on the Missions tab: Fly and Seal per vessel, the
  include checkboxes (vessel, interval, chapter, partner journey) and Go to on a docked partner. The
  Profile cannot take the include checkboxes over: its phases are cut at burns and atmosphere passes,
  the include keys at separations and docks, so a phase checkbox would need a new saved key kind
  (Missions-tree analysis 2026-11-22, `missions-tree-vs-profile.md` in the session notes).

## 2. What the player sees

### 2.1 The Profile button

Owner decision (2026-11-22): "Profile above, Log under it (if they don't fit, otherwise Profile to
the left)", refined after the variants mockup: "the Clone / Delete and Profile / Log buttons can have
the same width, and Warp to... can be larger so Loop .. fits under it".

- Basic: the same column as Advanced: `[Profile]` right-aligned on line 1, `[Log]` under it on line 2
  (owner decision 2026-11-22, "for the basic view, i think we can place Log button under Profile
  also"), both at the column C width (72 px), so the two modes put the buttons in the same place.
  Line 2 of a route-bound bar has a `[Route]` button (column C width) to the left of Log, in
  both modes (owner request 2026-12-12; it opens the Logistics window on the route).
- Advanced (layout A, as built 2026-11-23 after the Clone / Delete removal of PR #2781 took
  column A): two columns,
  - line 1: `[B: Warp to...] [C: Profile]`
  - line 2: `[B: Loop [x] every [10] sec] [C: Log]`
  - column C is 72 px (`LoopGridColumnCWidth`, the same in Basic), column B 150 px
    (`LoopGridColumnBWidth` = `LoopCellWidth`) so the whole loop row fits under Warp: "Loop" 28,
    the checkbox slot 20, "every" 34, then the period slot (`LoopPeriodSlotWidth` 68: value field
    26, gap 4, unit button 38); a locked period is one label of the period slot. 4 px gap
    (`LoopGridGap`); 226 px in all. On a route-bound tree column B holds only the `Route` button,
    at its right edge.
    `MissionsTabColumnSequenceTests` pins the widths and that Profile and Log are drawn outside
    the Advanced branch.

Tooltip (an existing-tooltip-shaped addition, budgeted by `TooltipEchoBudgetTests`):
"The mission's phases: orbits, burns, transfers, landings, docking and EVA, with the numbers."
Click: `ParsekLog.Info("UI", "Mission Profile button: tree=... mission=... name='...'")`, then
`parentUI.OpenProfileWindowForMission(treeId, missionId, name)`.

### 2.2 The window

- Title: `Parsek - Profile: <mission name>` (bare `Parsek - Profile` when untargeted), built by the
  same pure `BuildWindowTitle(prefix, name)` the Log uses.
- Scenes: wherever the Missions window draws (FLIGHT, SPACECENTER). Like the Log, it does not
  survive a scene change: `ParsekUI` is rebuilt per scene (`ParsekFlight.cs:1240`,
  `ParsekKSC.cs:167`) and the window state is instance fields.
- First open: to the right of the main window, cascaded 80 px down / right of the Log's default
  rect so both can be open without covering each other. Default 1160 x 640 (wide enough that the
  Summary's Career line shows to the end of its reputation value), min 480 x 160, resizable from the
  corner like the Log.
- Body: the log table (boxed column header row, scroll view, row style), then the single-line hover
  strip (`TooltipEchoBox`), then `Close`. Read-only.
- Reopening it from another mission's `Profile` retargets it (one Profile window at a time, like
  the Log).
- Empty state (no recorded flight, or every interval excluded): one muted row,
  "This mission has no recorded flight." (the Log's text).
- Follows KSP UI Scale through `ParsekUiScale.Window` inside the host scope; takes a camera input
  lock while hovered (its own lock id); logs its position changes through `LogWindowPosition`.

### 2.3 Columns

| Column | Width | Content |
|---|---|---|
| Time | 130 | First row: the launch date (the Log's first cell, through the same date-formatter delegate `FormatStepTimes` takes, so the pure builder never calls `KSPUtil`). Every other row: the elapsed time from the mission start (`StructureTimeFormatter.FormatElapsed`, floored): `T+0:03:00`, `T+5:00:00`, from a day on `T+40d 0:00:00`, from a year on `T+2y 371d 1:51:18`, zero parts kept, in the game's calendar, stock's Kerbin or Earth one or a calendar mod's (owner report 2026-12-21, "a normal readable mission elapsed time" for `T+7655:51:18`; owner ruling 2026-12-22 (card)). The builder is headless, so the calendar comes in on the request (`MissionProfileRequest.Calendar`, default Kerbin's). Child lines keep the mission clock (Apollo GET / MET). |
| Element | expands | The tree: indent + caret (phases and vessel headers) + the element label (section 3). |
| Location | 150 | Where it happens, never a repeat of the label; on an event only when it differs from its phase's location or names a site or biome (owner decision 2026-11-22): `Kerbin, Launch Pad`, `Kerbin`, `Mun`, `Kerbin, Shores`, `Kerbin -> Mun` for a transfer (the Log's `StructureLocationFormatter` words). An orbit phase is labelled `Kerbin orbit` and located `Kerbin`. |
| Duration | 80 | Phases and burns: `3m 52s`, `2h 26m`, `4d 2h`, `2y 371d` (the top two units, same calendar as Time). Instant events: empty. |
| Spent (header `Spent \u0394v`, the Greek capital delta) | 80 | Drawn in the house orange, a new palette entry `ParsekUI.StatusColorKind.Orange` = (1, 0.6, 0.25), #ff9940, between the countdown amber #ffcc66 and the error red (owner decision 2026-11-22: "use an orange color for the spent deltav values"); the `~` of an estimate in the same orange. Delta-v spent: per burn, per phase (the sum of its burns, ascent and landing included) and per vessel line, from the game's own delta-v recorded at each step (section 8.1). A phase or a vessel with an engine burn whose Spent was not recorded reads `-`, never the sum of the rest. Flights recorded before that: burns only, `~` estimate (4.6) or `-`. |
| Left (header `Left \u0394v`) | 80 | Delta-v left after the burn, at the phase end, at a staging that dropped fuel, and at the line's end (8.1). Empty for flights recorded before that. |

There is no `Orbit / result` column any more (owner report 2026-12-21: "I'm not sure if the last
column with orbit / result brings any value - the entry title text is rather clear about what is
going on"; owner ruling 2026-12-22 (card); Q13). Element takes its 190 units, and
what the column said is in the row's hover (2.4). The builder still fills `MissionProfileRow.Result`:
the orbit a coast holds or a burn produced, `83 x 77 km, 0.1 deg` (Ap x Pe above the surface,
inclination); hyperbolic, `escape, Pe 38 km`; an encounter, `Mun encounter, Pe 229 km`; the surface,
`landed 3,854 m`; an ending, the outcome. The hovers are built from it, the tests hold every hover
to it, and the column comes back as three lines in the window.

Units: km above 10 km, m below; delta-v in m/s, whole numbers; inclination one decimal; the in-game
cell prints the degree sign (stock KSP does; this doc writes "deg" to stay ASCII). All numbers
InvariantCulture (a unit test reads them).

### 2.4 Hover text

Every row carries a one-line tooltip shown in the strip: the full sentence behind the clipped cells
and, for an orbit no recorded conic gives, that it was inferred or measured. Every timed row's hover starts
with the game date and time the row happened at, to the second (`Y1, D32, 03:22:15 - Touchdown...`;
owner request 2026-12-01: the calendar time of a touchdown should not need the Timeline). The Log's
hover does the same. Examples (date prefix left out):

- burn: `Transfer burn: 29 s at 82 km on the LV-T45, 862 m/s spent, 1,022 m/s left. Orbit after: Ap 11,524 km, Pe 82 km, 0.9 deg; Mun encounter, Pe 229 km.`
- burn group: `Landing burns (4): 1m 8s of engine time over 2m 58s, 211 m/s spent. Open it to see each burn. Orbit after: ...` (the last burn's orbit, when known)
- phase: `Mun orbit: 2h 26m, 229 x 229 km then 45 x 30 km, 2 burns, 2 EVAs.`; a transfer says where it arrives (`..., into Mun orbit, 2 burns.`), an orbit left on an escape or an encounter says so
- SOI change, touchdown: `Entered Mun SOI: Pe 140 km.`, `Touchdown: landed 3,854 m.`
- inferred: `Capture burn: 23 s at periapsis. Orbit after inferred from the altitude holding at 140 km; no orbit sample, so no delta-v.` (the last half only when the hover shows no delta-v figure; owner, 2026-12-29)
- data gap: `Orbit after the burn is unknown: the vessel stayed in physics range and no orbit sample was recorded.`
- unknown span: `In space: 8m 20s, orbit unknown.` Why no phase rule could name it is said once (owner, 2026-12-29);
  it used to stand there twice.
- vessel header: `Kerbal X Probe: separated (decoupled) at T+0:05:01; 1 phase; ends Orbiting Kerbin. Aboard: probe x1.`
  (the line's final composition, the Missions tab's `Aboard:` label of the vessel row's last interval;
  a re-flown line reads the fork's row; an EVA line has none)
- re-flown: `Flown again from here (Re-Fly at T+0:05:01). The first attempt is not shown.`
- excluded: `Part of this span is not in the mission: excluded on the Missions tab (Advanced).` The
  cut applies in Basic too, as the Log and Watch already apply it (default taken 2026-11-22, owner may
  override); only the wording names where it was set.

### 2.5 Collapse

Phase rows and vessel-line headers have a caret; events have none, except a burn group (2.6) and an
event a child line hangs under. A row nothing hangs under (a phase with no events, an event whose child
line drew nothing) has no caret, only the empty slot that keeps its label aligned (owner report
2026-12-09: a caret there folds nothing; `MissionProfileBuilder.DropChildlessCarets`). Collapse
state lives in the window for the session (keyed by mission id and element key), is not saved, and
survives a rebuild when the element key still exists. Everything is expanded on open (owner decision
2026-11-22) except burn groups, which open closed (owner request 2026-12-01): the window keeps the
carets the player flipped, and a row is collapsed when it was flipped XOR it starts closed.

### 2.6 Engine burns: one row per burn, close burns grouped (owner request 2026-12-01)

Players switch engines on and off a lot (an orbit trim is a dozen taps), and both windows used to list
every switch. The rule, in player terms:

- **Log.** An engine switched on and later off is ONE row, `Engine running 34s (LV-303 'Pug' Liquid
  Fuel Engine)`, at the time it was switched on, with how long it burned. Engines lit and cut together
  (a cluster, one action group) are one row (`(LV-T30 x4)`). An engine that was still burning when its
  stage dropped away or its recording ended burned until then. A burn that crosses a recording cut
  (the vessel's flight continued in a new segment) is still one row, on the segment it started in.
- **Grouping.** Burns of the same engines with less than two minutes of coast between one's end and
  the next one's start are one row: `Engine running 1m 5s in 5 burns (Pug)`, the engine time summed.
  Its caret, closed when the Log opens, lists each burn as its start time and length (`Burn 45s`).
- **Profile.** Burns of the same kind in the same phase (two landing burns, two unnamed burns) with less
  than two minutes of coast between them and no other row of the phase between them are one closed
  group row, `Landing burns (4)`: its time is the first burn's, its Duration the summed engine time,
  its Spent the summed delta-v (marked `~` if any part is an estimate, `-` if any is unknown), its
  Left and Result those of the last burn. Opening it shows each burn row as before. Approach burns keep
  their own 10-minute collapse (`Approach burns (3)`), which counts as that many burns in a group.
- **Unchanged.** An "on" with no "off" (the engine still burning at the end with no close-out) keeps
  its `Engine on` row, a lone "off" its `Engine off` row. The recorded part events and every save are
  untouched; this is how the two windows read them. Constants:
  `MissionStructureListBuilder.EngineRunGroupGapSeconds` (120 s, both windows) and
  `EngineClusterMomentSeconds` (0.5 s); code: `MissionStructureList.EngineRuns.cs`,
  `MissionProfileBuilder.Rows.cs` (`BurnRunLength`, `EmitBurnGroup`).

## 3. The profile model

A mission profile is a TREE. Its first row is a collapsible `Summary` (owner decision 2026-11-22)
with one row per fact: bodies visited and landing / splashdown sites with biome; crew per vessel with
EVA count and total EVA time and each kerbal's outcome; career results (science, funds and
reputation from the ledger rows tagged to the mission's recordings, through ELS); craft facts (part
count and stage count at launch, the vessels the mission produced and how each ended, the debris
count). Speed, max-Q and heating are out (owner decision). Below the summary, three row kinds:

1. Vessel line (header row): one physical vessel through the mission (section 5). Label: the vessel
   name, then the crew in parentheses (`Kerbal X (Jebediah, Bill, Bob)`), an EVA kerbal as
   `EVA: Jebediah Kerman`. The mission's first launched vessel is the root line.
2. Phase: a span of one line, on one body (or body to body for a transfer), with a start, a
   duration and the burns and events inside it. Phases of one line tile its time with no gaps and no
   overlaps AT EACH LEVEL: a sub-phase (a Flyby inside a Transfer, a Drive inside a Surface stay)
   tiles inside its parent phase.
3. Event: an instant or a burn inside a phase.

A child vessel line is nested under the EVENT that created it (separation, undock, EVA), one indent
deeper, followed by its own phases (owner decision 2026-11-22). It keeps the mission clock, so the
Time column steps back while reading a child; the indent and the caret carry the reading.

Short EVAs collapse: an EVA kerbal line whose only content is a board back into the same vessel
within 2 minutes is one event row, `EVA: Jebediah Kerman (2s), boarded`, not a child line. Debris
never becomes a line (as in the Missions tab).

Rows that would only repeat their parent are left out (Steam play test 2026-12-19, owner approval
of rules R1 and R3 the same day; lines, plans and logs keep every line and phase, only the row
emitter `MissionProfileBuilder.Rows.cs` changes):

- R1, a quiet placed part is one row. A ground part an EVA kerbal placed whose line is one
  `On the surface` stay with no sub-phase, no event but its End, a Landed or Splashed end, nothing
  clipped or flown again, no other mission's dock and no drawn line under it
  (`MissionProfileBuilder.IsQuietPlacedPart`) is drawn as its `Part placed: <part>` event row alone:
  no caret, Result the part's outcome (`Landed`; `Landed, <body>` only when the part ended on
  another body than the phase the row sits in), hover the event's followed by that outcome and `It stays where it
  was placed.` The row stays on the kerbal's line, so its `>>>` in a rewatch keeps watching the
  kerbal. A part that did anything after its placement (moved, flew, was destroyed) keeps its own
  line under the row. The part's 13 s line in the play test was the recording stopping, not the
  part ending, so its header, phase and End row said nothing the event row does not.
- R3, a kerbal line's lone phase is left out. When a kerbal's line is exactly one `EVA` or
  `On the surface (EVA)` phase (no sub-phase, not clipped; `MissionProfileBuilder.LoneGenericEvaPhase`;
  the surface phase since R4, Steam rewatch 2026-12-20), that phase row would repeat the header
  (same start, span and body, empty result), so the phase's events hang directly under the header
  one indent deeper. The header then stands in for that row: its hover counts no phase and carries
  the phase hover's extras (burn, EVA and flag counts, the predicted-time sentence), and it takes the
  phase's inferred mark and, where the line has none, its Spent / Left. For the surface phase the
  header's Location names the body and its hover adds `On the surface the whole EVA.`
  (`MissionProfileBuilder.SurfaceEvaSentence`). `Jetpack flight` is kept: its result (the height
  reached) says what the header does not, and the analyzer only names one between two surface
  stays, so it is never a line's only phase.
- R4, one row per EVA (owner approval 2026-12-20, todo PROFILE-EVA-ONE-ROW). The EVA event on the
  ship's line and the kerbal's header both read `EVA: <name>` at the same instant, so for a kerbal
  line (and only a kerbal line) the header is drawn in the event's place and stands for both: a Line
  row (key `line:<kerbal line>`, bold, the kerbal's line id) at the event's depth under the ship's
  phase, with the EVA's time, the header's Location, Duration, Result, Spent and Left, and the
  header's hover (plus the predicted sentence when the EVA event was predicted). With R3, a long
  EVA on the surface that was three rows (event, header, `On the surface (EVA)`) is one row with its
  flags, placed parts and board under it. Separations, undocks and breakups keep their event row
  and the child line's header (rule R2 of the 2026-12-19 report, which folded those too, stays
  unapproved: it would change the worked example of Appendix A.3). The build log counts the folds
  as `evaFolded=N`.
- R5, a ship that breaks up as it is destroyed is one `Breakup` row (owner 2026-12-26: "i think it
  got destroyed and the profile thought there was a separation"; todo PROFILE-FLYBY-GROUPS-AND-BREAKUP).
  KSP splits each piece off as a vessel of its own, so a probe burning up was recorded as two
  separations and drawn as `Separated`, a header, `Flight` and `End: Destroyed` per piece. A
  destroyed line's separations of its last second are its break-up when every vessel they split
  off, and every vessel those split off, was destroyed too within 10 s of the first split
  (`MissionProfileBuilder.FindBreakup`). They are drawn as one event row `Breakup (n pieces)`
  (vessels and debris counted), hover `the ship came apart as it was destroyed, and no piece
  survived`, followed by the line's one `End: Destroyed`; the pieces draw no line and are not in the
  Summary's vessel list. A watched piece marks the `Breakup` row, whose `>>>` watches the ship.
  Every row stays when the ship flew on for more than a second, or when any piece survived, lasted
  longer, was flown again, was clipped or docked, or let a kerbal out. A kerbal who left the ship
  itself in that second keeps the EVA row. Only the rows change: the recordings, their ghosts and the lines'
  plans stay as they are. The build log counts `breakups=N breakupLinesFolded=N`.

### 3.1 Phase kinds

| Kind | Label | Starts | Ends |
|---|---|---|---|
| Prelaunch | (folded into Launch) | recording start on a launch site; a launch that drove (a Drive below) and docked or ended without taking off, a rover, is a Surface stay instead, and so is what follows an undock | liftoff, or a dock |
| Ascent | `Ascent` | liftoff | atmosphere exit (atmosphere body); on an airless body the low-band exit, or the burn that reaches orbit when it ends inside the band |
| Circularization | `Circularization` | the ascent's end with the orbit still falling | end of the burn that reaches orbit |
| Injection | `Injection` | the ascent's end | end of the burn that leaves the SOI or makes an encounter with no parking orbit (v3 role `injection`) |
| Orbit | `<Body> orbit` | an orbit is reached (the end of a circularization, capture or raise maneuver; after an SOI exit into a bound clear orbit: the end of the arrival maneuver, or the SOI exit itself, and only when the ship then goes around, docks with a partner it flew to, the line ends there, or an arrival maneuver put it there and it took a further burn to leave, 4.8.3 ii) | the start of the maneuver that leaves it (4.8), or the line's end |
| Transfer | `Transfer to <Body>` / `Return to <launch body>` / `<Body> free return` / `Escape from <Body>` (4.8.4) | start of the departure maneuver out of an orbit (the LAST one when the orbit was raised over several revolutions, owner ruling 2026-12-03, 4.8.3) or end of an injection | the end of the capture maneuver (burn or aerocapture), a direct entry, on an airless body the braking maneuver of a straight-down arrival or else the low band, or, after an SOI exit into a bound clear orbit, the point where that orbit becomes a stay (4.8.3 ii) |
| Flyby (sub-phase) | `<Body> flyby` | SOI entry with no capture before the SOI exit, however low the pass went (the low band and the air are part of it) | the exit from that body's SOI, moons included: a moon passed on the way is a flyby of its own INSIDE the planet's, and so is an `Atmospheric flyby` inside its body's. Its result is how low it went over its own body (`closest 10 km`; below, 4.6). A body the line never left again (it fell in, was captured, or the recording stopped) has no flyby |
| Rendezvous | `Rendezvous with <partner>` | the first burn of the earliest maneuver the walk back from the dock reaches, never before the partner is in the SOI (section 4.5) | the dock |
| Docked | `Docked to <partner>` / `Docked: <partner> aboard` | a dock made in a stay (an orbit, the end of a Rendezvous, the ground); one made in a leg is an event of that leg (4.5) | the undock, where the joined ships leave the stay (4.5), or the line's end |
| Deorbit | `Deorbit` (atmosphere body) | start of the maneuver that drops Pe into the atmosphere from an orbit the ship was staying in (4.8.3) | first atmosphere entry |
| Descent | `Descent` (airless body) | start of the maneuver that drops Pe below the surface, or after which the ship reaches the ground before one more revolution, out of an orbit or straight down from an arrival (4.8.3 iii, iv); with no such maneuver, the transfer's arrival at the low band | touchdown |
| Reentry | `Reentry` | first atmosphere entry of the final descent (skip dips fold in as `Skip` events) | touchdown, splashdown, or destruction |
| Aerocapture | `Aerocapture` | first atmosphere entry on an escaping orbit | end of the raise burn that lifts Pe out of the atmosphere (or the next phase) |
| Aerobraking | `Aerobraking` (one event per pass) | start of the `Periapsis lowering` maneuver out of a clear orbit (4.8.4); else the first braking pass from a bound orbit with Pe in the atmosphere | end of the raise burn, or the final pass's entry (then Reentry) |
| Atmosphere pass | `Atmospheric flyby` / `Atmosphere pass` | a pass that exits still escaping, or whose orbit after nothing decides | atmosphere exit |
| Surface stay | `On the surface` | touchdown, or a recording start or an undock on the ground | liftoff, a dock, or the line's end |
| Drive (sub-phase) | `Drive` | surface motion over 30 s and 50 m inside a Surface stay; a roll that touches the landing before the stay or the takeoff after it is not a drive, one that starts at the launch or an undock or ends at a dock is; stop-go runs within 60 s merge | stop |
| Flight | `Flight` | takeoff on an atmosphere body that never reaches space | landing |
| Suborbital hop | `Suborbital flight` | liftoff that reaches space (or, airless, leaves the low band) but never an orbit, with no injection | landing or entry |
| EVA | `EVA`, `On the surface (EVA)`, `Jetpack flight` | the EVA kerbal line's start | boarding, or the line's end (EVA lines use their own small rule set, 4.3) |
| Unclassified space | `In space` | any space stretch no rule can claim | next phase (logged, section 9) |

### 3.2 Event kinds

| Kind | Label | Source |
|---|---|---|
| Launch | `Launch` (location: the launch site) | recording start with `LaunchSiteName` / Prelaunch |
| Liftoff / Takeoff | `Liftoff` | first leave-surface boundary |
| Stage separation | `Stage separation (n pieces)`; the hover names each piece's ending (crashed, burned up, landed, in orbit) from its debris recording's terminal state, and the delta-v the dropped fuel took with it (owner decision 2026-11-22) | JointBreak / Breakup branch points whose children are all debris, grouped per batch (the Log's batching; `debrisCount`) |
| Separation | `Separated: <vessel>` | branch point to a controlled child (a child line opens) |
| Breakup | `Breakup (n pieces, m vessels)` | a Breakup branch point with controlled survivors (their lines open); `Breakup (n pieces)` when the ship and every piece were destroyed (section 3, R5) |
| Burn | named by what it did (4.4, plain names: owner decision 2026-11-22) | the burn definition of 4.3 |
| Atmosphere exit / entry | `Atmosphere exit` / `Atmosphere entry` | env boundary (physics sections) or the conic crossing the atmosphere top (on-rails sections) |
| SOI change | `Entered Mun SOI` / `Left Mun SOI` | body change between sections; never at a cross-body teleport (below). An event sits in the deepest sub-phase that holds it, and an exit in the transfer or flyby it ends (`Left Jool SOI` is the last row of `Jool flyby`, not the first of `Sun orbit`); an exit that ends neither (the ship left with no burn) opens the phase after it |
| Docking / Undocking | `Docked: <partner>` / `Undocked: <partner>` | Dock / Undock branch points (partner names via the Log's partner resolver) |
| Docked by another mission | `Docked: <partner> (mission '<other mission>')` / `Undocked: <partner> (mission '<other mission>')` | a dock another mission recorded onto this mission's vessel: it lives in the other tree, so the line builder reads it from the same source the Missions tab's `Docked partner` rows read; named, never expanded (default taken 2026-11-22, owner may override). Built: `MissionCrossTreeDock.FindLinks` plus the partner journey walk for the undock, over the request's `CommittedTrees` / `TreeMissionName` (filled by the UI; null: none); placed at its UT in the deepest phase covering it, or after the line's End row with the hover `<label>: docked by another mission after this recording ended; not recorded here.` when this recording had stopped; an excluded interval drops it; a Board claim reads `Boarded: <kerbal> (mission '<m>')` |
| Switched to | `Switched to <vessel>` | the first recording of a vessel that joined the tree at a vessel switch (`VesselSwitchContinuation`); its line starts there, top level unless its identity already has a line, which it then continues |
| EVA / Board | `EVA: <kerbal>` / `Boarded: <kerbal>` | EVA / Board branch points |
| Ground parts | `Part placed: <part>` / `Inventory transfer` | `GroundPartPlaced` / `InventoryTransfer` branch points, on the EVA line that made them; a part that only stayed where it was put is this row alone with its outcome (`Landed`), a part that did more keeps its own line under it (section 3, R1) |
| Flag planted | `Flag planted: <flag name>` (`Flag planted` with no name); hover `Flag planted: <name>, by <kerbal> on <body>.` | `Recording.FlagEvents` of the line's recordings (owner request 2026-12-09): the kerbal's line, or, for a short EVA drawn as one row (section 5), the vessel it left; a plant on two of a line's recordings is one event. The Summary lists the flags (`Flag planted: <name> (<body>)`), a phase hover counts them, and in a rewatch the row is a jump target with the ordinary 5 s lead |
| Parachutes | `Parachutes deployed` | first `ParachuteSemiDeployed` / `ParachuteDeployed` of a reentry |
| Touchdown / Splashdown | `Touchdown` / `Splashdown` | surface boundary at the end of a descent / reentry (splashdown when the terminal or the boundary point says splashed) |
| Re-flown | `Flown again from here` | the rewind UT of a supersede bridge (section 5) |
| Recovery | `Recovered` | terminal Recovered |
| End | `End: Orbiting Kerbin`, `End: Escaping Sun`, `End: Landed`, `End: Destroyed` | terminal state (the Log's `FormatEndLabel` words; a SubOrbital ending whose last orbit ahead leaves its body reads `Escaping`, `EscapingEnding`, owner report 2026-12-27); none for a leg that ends Docked / Boarded into a line that continues |

Fairing jettison, landing gear, lights, solar panels, antennas, RCS, throttle and robotics are Log
material, never profile rows (Q10, Q14).

**A teleport is not an SOI change** (todo CHEAT-TELEPORT-CROSSBODY-PROFILE-SOI-EVENT, 2026-12-10).
Player rule: when something moved the ship to another body without flying there (another mod's
direct orbit set; Parsek's own cheat teleports leave the timeline and record nothing), the
Profile shows no SOI change, no transfer and no encounter for it; the ship's story simply starts
over on the new body, as if the recording began there. Mechanism: a body change between two space
items with a `CrossBodyTeleport` segment event in the gap (0.05 s snap; the same marker split rule
4 reads as a fence) is `MissionPhaseAnalyzer.IsTeleportAt`. There `AddBoundaryEvents` writes no
event, `MarkDirectEncounters` marks no encounter, `BuildVisits` opens the new visit without
`EnteredByExit` (rule (ii) reads no arrival), and grouping opens the new body's phase from the
first item's orbit (`BeginFromOrbit`, rule `teleport`) instead of `OnSoiChange`; a burn straight
after the teleport has no known orbit before it (`BurnBeforeOrbit`) and opens the phase from
the orbit after it. The map line groups then cut there on the section edge (`section:<phase>`, not
`soi`), since they take their SOI cuts from the Profile's SOI events. A recording without the
marker reads as before.

## 4. Deriving the elements (the phase analyzer)

### 4.1 Contract

One pure static analyzer, `MissionPhaseAnalyzer.Analyze(VesselLineInput line) -> PhasePlan`, in the
Recording module (model layer, next to the BurnCuts helpers it reuses, so a later optimizer change
can call it without a backward layer edge). Input:

- one vessel line's pieces in UT order (section 5), each with its `TrackSections`, its `PartEvents`,
  its terminal state, its terminal orbit with `TerminalOrbitEpoch`, `StartSituation`,
  `LaunchSiteName`, `StartBodyName`, `EndBiome`, and the line's branch points (type, UT, cause,
  partner, debris count);
- the UT spans excluded by the mission's include set (section 5);
- a body-facts provider: the existing `RecordingOptimizer.BodyFacts` (radius, atmosphere depth, SOI
  radius, gravitational parameter), filled from the live `CelestialBody` by the caller and from the
  stock table headless, so the analyzer itself names no live type.

Output: the ordered phases with their sub-phases, events and burns, the orbit facts, and for every
element the rule that named it and the evidence tier it used (stored / inferred, 4.3), plus the data
gaps (4.7). No Unity calls, no statics, no store reads, no logging inside the core (the caller logs
one summary from the plan). No cut list and no roles (P3).

The analyzer NEVER reads `SegmentRole`, `SegmentPhase` or row boundaries (F1). The same flight as one
version-1 recording and re-cut into rows produces the same plan (row independence, 11.2).

### 4.2 Why not a forward pass

A span's meaning often depends on what comes AFTER it, so a conditional forward pass that labels each
stretch as it arrives is wrong by construction. The owner's example: a vessel coming from deep space
touches an atmosphere for the first time. That one touch can be an orbital capture (it climbs out
bound), a trajectory adjustment (a braking pass on an orbit already bound, or a pass that leaves it
still escaping), the first dip of a skip entry (it hops out for under 2 minutes and comes back down),
or the start of a direct descent (it never climbs out). Only the rest of the line decides which, and
the same holds elsewhere: a burn in orbit is a phasing burn only if a dock follows in that orbit; an
SOI pass is a flyby or an arrival depending on a later capture; a takeoff is a launch or a flight
depending on whether the vessel reaches space; a transfer ellipse whose periapsis is under the
surface is an encounter, not a descent, when an SOI change comes first; a descent ends in a landing
or an impact.

Committed recordings are complete, so the profile reads each line with full hindsight. The optimizer
cannot: its cuts must not move when a flight's future is flown again (a Re-Fly replaces everything
after the rewind point, and missions store interval keys on rows). So hindsight is allowed in the
profile's LABELS, and the day the optimizer reads anything from this analyzer (P3), it reads a
separate boundary layer computed from causal evidence only, with a test that truncating a line never
moves an earlier boundary (section 10).

The same idea stated as a method (owner, 2026-12-03): start from how a stretch ENDS and walk back.
The rules that do so: the pass groups of 4.3 (c); flyby or arrival; a takeoff as launch, hop or
flight; the Transfer start (back from the encounter over corrections to the last kick, 4.8.3 i);
the arrival stay (4.8.3 ii); the Descent, Deorbit and Reentry (back from the ground, 4.8.3 iii);
the Rendezvous (back from the dock, 4.5). Three consequences. The line's END must be right before
anything is read back from it, so the predicted tail and the terminal orbit are inputs, not
decoration (4.9 conclusion 5). The last phase of a flight that is not over is provisional: a ship
left on a fall reads Descent, and orbit maneuvering if a later piece burns back up. And the rows
cannot follow: see 4.9 conclusion 3 for what version 4 does instead.

### 4.3 Three stages: segment, interpret, group

Stage 1, segmentation into neutral spans. The line's sections become a sequence of spans with facts
only and no meaning. Pieces that share an instant (a chain boundary, a parent and a continuation) are
de-duplicated by UT, the later piece winning. Facts:

- Regime: `Surface` (SurfaceMobile / SurfaceStationary), `Air` (Atmospheric), `Low` (Approach),
  `Coast`, `Burn`. A physics section takes its regime from its environment. An on-rails
  `OrbitalCheckpoint` section is always a coast (a packed vessel cannot thrust), and its Air / Coast
  split comes from its conic against the atmosphere top, never from its environment label, because a
  background on-rails span carries one fixed label (`packedInsideAtmosphere`, CLAUDE.md "On-rails BG
  vessels"). A bounce is ground (`ReadGroundHops`): stock calls a vessel flying as soon as nothing
  of it touches the ground, so an `Air` or `Low` stretch of at most 3 s between two `Surface` ones,
  or at the line's start before one, is read as `Surface` (a wheel over a bump, the jolt of an
  undock). The recorder's landing debounce is taken off a stretch that opens a recording. A stretch
  with no sample at all counts up to 10 s, because nothing in it shows a flight, and so does one
  between two `Surface` stretches in which no engine or RCS fired (`IsUnpoweredHop`, S11-G2): a
  rover thrown over a crest in low gravity is still on its drive, however far it flew. A LOW HOP is
  ground too (owner ruling 2026-12-26, "Leave low hops out"; `IsLowHop`): between two `Surface`
  stretches, under 60 s, its recorded body-fixed heights within 5 m, never 50 m or more from where
  it left the ground (`DriveMinMeters`: a drive that long has a row of its own). A lander hopping on
  its engines stays `On the surface`, with no Liftoff and Touchdown for each hop. A firing lit in
  such a stay has no `Landing burn` row and its delta-v is the stay's Spent (`AddHopSpent`); a
  launch whose engines only lifted it that far is a stay, since a Prelaunch has no row. Any other
  hop, longer, higher or farther, is a Flight, a vessel lost in the air keeps its liftoff, and a kerbal's
  jump keeps the EVA rules. Only the Profile's reading changes, never the recorded section or where
  a row is cut.
- Body: from the section's first checkpoint (`checkpoints[0].bodyName`) or first frame point
  (`frames[0].bodyName`), the optimizer's own rule (`RecordingOptimizer.cs:2954`); `TrackSection` has
  no body field.
- Points read, and only these: the first frame point of each section (body), the frame points at a
  burn's start and end (altitude for the hover), the first and last point of a Surface run (drive
  distance, biome fallback, splashed or landed), the point at each touchdown, and two frame points
  of a thrust-free physics coast, 60 s or more apart, for the measured orbit (positions only,
  4.8.1). Never point
  velocities (surface-relative near the planet, F3). Per-section min / max altitude is used only as a
  bound: `SplitAtUT` copies a whole section's values to both halves (`RecordingOptimizer.cs:2569`,
  `:2591`).
- Burns, with ONE definition shared with BurnCuts (reuse its run builder, `ExtendBurn`): a run of
  physics `ExoPropulsive` sections plus engine ignite / shutdown part events in `Air` and `Low`, gaps
  up to 10 s merged, ended by an on-rails gap or an SOI change; a burn continuous across the
  atmosphere exit stays one burn. A firing lit on the ground or during the climb (only floor spans
  between it and the surface) belongs to the Ascent, whose Spent is the fall in Left across it: its
  burn row starts where the space run does (the atmosphere exit, or the low-band exit on an airless
  body), so no engine time is counted in two phases (review finding 2026-11-22: a pad-to-orbit
  firing was filed in Prelaunch and counted there and again in the Ascent). Burn time is engine time (ignite to last shutdown); the section span
  is used only when no engine event exists (RCS-only, old data). Under 0.5 s and 1 m/s is an RCS tap,
  dropped.
- Orbit facts at each span end, two axes instead of one kind (the review's fix for "every orbit
  after an aero pass reads falling"):
  - energy: `bound` (closed, Ap inside the SOI) or `escaping` (open, or Ap beyond the SOI);
  - periapsis: `clear` (above the atmosphere top, or the surface on an airless body), `in-air`
    (inside the atmosphere), `sub-surface` (below the surface);
  - plus `encounter` (hindsight): the coast ends in an SOI change before it reaches periapsis or the
    atmosphere. Encounter beats any periapsis reading, so a Mun transfer ellipse with Pe under
    Kerbin's surface is a transfer, not a descent (mun-landing-recorded's corrections leave Pe at
    -201 km and -229 km).
  - Stock's three kinds map onto these: in orbit = bound + clear; falling = in-air or sub-surface
    without encounter; leaving = escaping or encounter. `ClassifyOrbitKind`
    (`RecordingOptimizer.BurnCuts.cs:577`) gains the axes as a richer result; the optimizer keeps
    reading its three-kind projection, unchanged.
- Evidence tiers, strongest first:
  - stored: elements of a non-predicted on-rails checkpoint in the span (`isPredicted` segments are
    extrapolations, never flown facts, and are skipped as the optimizer does,
    `RecordingOptimizer.BurnCuts.cs:476`); the terminal orbit only when `TerminalOrbitEpoch` is at
    or after the end of the line's last burn (bdock-recorded's root carries the phasing burn's
    elements as its terminal orbit while three approach burns follow);
  - measured (built last, 4.8.1): the orbit through two recorded positions of a thrust-free
    physics coast a minute or more apart; semi-major axis, eccentricity and inclination only, and
    every threshold tested on it needs a 1 % margin;
  - structural: the line's own boundaries (an SOI change, an atmosphere or ground entry, an
    atmosphere exit implies the orbit was falling there), and an altitude that holds within 2 % for
    longer than a quarter of the circular period at that radius, or within 0.1 % for two minutes
    (bound and clear, inferred);
  - none: unknown.
- Boundary facts between spans: SOI change, atmosphere entry / exit, low-band entry / exit,
  touchdown / liftoff, the branch points at that UT, and the excluded spans.

Row cuts, roles and recording boundaries are not facts; they never reach stage 2.

Stage 2, interpretation over the whole line. Rules are applied in STRATA; each stratum reads only the
stage-1 facts and the results of lower strata, never its own output, so nothing is circular and
nothing is order-dependent inside a stratum:

- (a) Orbit resolution: fill every span end's orbit facts from the strongest tier available, in both
  directions (an unknown coast between two known ones with no burn between takes their common
  reading); record the tier. The same stratum groups close burns into maneuvers (4.8.2), counts
  each coast's revolutions, decides per visit whether an arrival became a stay and marks the
  coasts that were only on the way somewhere (4.8.3 ii, then i).
- (b) Anchors: liftoff, touchdown, splashdown, SOI changes, atmosphere entries and exits, dock,
  undock, EVA, board, separation, breakup, terminal. These are fixed instants every later stratum
  hangs on.
- (c) Atmosphere passes. A PASS is an atmosphere stretch entered from space; hops back out under
  2 minutes belong to the same pass (the version-2 rule, so a skip is one pass); a run of passes with
  only coasts between them and no burn is a GROUP. Drag cannot lift the low point out of the
  atmosphere, so after a braking pass the periapsis stays in-air until a burn raises it. A group is
  read by the energy before its first pass and by how it ENDS:

  | Rule | Before the first pass | How the group ends | Reads as |
  |---|---|---|---|
  | direct-entry | any | one pass, no exit: touchdown, splashdown, destruction | Reentry from the first entry |
  | skip-entry | any | every hop out under 2 minutes, then the ground | Reentry from the first entry, each hop a `Skip` event |
  | aerocapture | escaping | exits bound (stored, measured with its margin, or structural: the next pass recurs with no burn), then a raise burn or the line's end in space | `Aerocapture` from the first entry to the end of the raise burn, then `<Body> orbit` |
  | aerobraking | bound, Pe in-air (a capture burn or an earlier pass put it there) | exits bound, passes recur, then a raise burn | `Aerobraking` (one `Pass n` event each) to the end of the raise burn, then `<Body> orbit` |
  | brake-then-land | escaping or bound in-air | passes with long hops out, the last one has no exit | `Aerocapture` / `Aerobraking` for the passes before the last, Reentry from the last entry |
  | braking-flyby | escaping | exits still escaping | `Atmospheric flyby` (sub-phase of the transfer) |
  | unknown-pass | any | exits, orbit after unknown, nothing later decides | `Atmosphere pass` (neutral) |

  The owner's example reads directly off this table: the first touch coming from deep space is a
  capture (aerocapture), an adjustment (braking-flyby, or aerobraking when the orbit was already
  bound), the start of a skip (skip-entry) or of a direct descent (direct-entry); only the end of its
  group decides.
- (d) Burns: each burn is named from the resolved orbit facts on the two sides of its MANEUVER
  (4.8.2) and the anchors around it (table 4.4), including the hindsight cases (a burn followed by a dock in the same orbit is a
  phasing or approach burn; a burn whose coast ends in an encounter or escape is an injection).
- (e) Grouping (stage 3, below).

Inside a stratum, rules are tried in a fixed priority order; length breaks a tie only between two
rules of the SAME priority (the longer match wins). A span claimed by a rule is not claimed again. A
totality check runs after (e): every span is claimed exactly once, else the leftover becomes
`In space` with a logged reason. Rules are data (one table of rule objects: name, stratum, priority,
`Match(facts, i)`, `Apply`), each unit-tested alone, and every claim records rule and evidence tier
for the log.

Stage 3, grouping into phases (stratum e). Interpreted spans merge into the phases of 3.1: a launch's
Surface + Air spans become Ascent; consecutive braking passes become one Aerobraking phase with one
event per pass; skip dips fold into the Reentry; a transfer collects its injection, corrections,
flyby sub-phases and SOI changes up to its end; burns and the events of 3.2 are placed in the phase
that covers their UT. Phases tile the line at each level. Endings that are not a landing: a line
destroyed during ascent or descent ends that phase with `End: Destroyed`; a
breakup with survivors is an event whose survivors' lines open there.

The line's two ends. The first phase reaches back to the line's start only over a recorder start gap
of at most 2 s (a child line's first half second before its first section); a longer lead, such as a
points-only ascent before the first conic, stays outside it. A recorded conic past the last section
with no section of its own (the coast a takeover made recorded history when a later mission docked
with the vessel) is read as an on-rails coast section, as its predicted conic was before the takeover:
only an on-rails vessel follows a conic. The last phase then reaches on to the line's end unless flown
data (in practice flat points) lies more than 2 s past the last section: such a tail is flown time no
section carries and becomes its own `In space` phase, and its own map line group, so a stretch flown
after the parking orbit is never shown as part of the orbit. A dock inside that tail still opens a
`Docked` phase up to its undock or the line's end, and a `Docked` phase begun before the tail runs on
to its undock; the rest of the tail is `In space`. A tail with no data stays the last phase's however
long it is: a line's end is often stamped past its data (a vessel destroyed while on rails, a landed
chain piece with no samples), and the vessel was still doing what its last section shows. Neither end
reaches over an excluded span (todo FRM-2-FIRST-ORBIT-GROUP-START-MOVED,
PROFILE-LAST-PHASE-SWALLOWS-POINTS-TAIL).

EVA lines skip strata (c) and (d): a kerbal is not a vessel the orbit rules describe (versions 2 and
3 of the split rules exclude EVA for the same reason). Their own rules: `EVA` in space, `On the
surface (EVA)` from a touchdown, `Jetpack flight` for a surface-to-surface hop, then `Boarded:
<vessel>` or the end. Ground-part and inventory branch points are events on that line.

### 4.4 Naming burns

| Before -> after (resolved facts) | Label |
|---|---|
| falling -> bound clear, after an ascent | `Circularization burn` |
| bound clear -> encounter / escaping (the coast after it reaches the target, alone or after corrections, 4.8.3) | `Transfer burn` (out to another body), `Return burn` (back toward the launch body), `Escape burn` (no encounter) |
| falling -> encounter / escaping, after an ascent | `Injection burn` |
| inside a transfer (any SOI it crosses), no stay reached | `Correction` |
| escaping / encounter -> bound clear, after an SOI entry | `Capture burn` |
| bound clear -> bound clear, the arrival maneuver that ends a leg after an SOI exit to the parent (4.8.3 ii) | `Capture burn` |
| escaping -> bound in-air | `Capture burn (aerobraking orbit)` |
| bound in-air -> bound clear, after an atmosphere pass | `Periapsis raise` (ends an aerocapture / aerobraking phase) |
| bound clear -> bound clear | `Orbit change`; `Plane change` when inclination moves over 2 deg and the Ap / Pe RADII (from the body's centre, not the altitudes: a 0.5 to 6.0 deg burn at 80 km failed the test on altitudes) move under 5 %; `Phasing burn` / `Approach burn` inside a Rendezvous (several approach burns within 10 minutes collapse into one row, `Approach burns (3)`) |
| bound clear -> falling, the ship comes down on that pass | `Deorbit burn` (every body; `Descent burn` on an airless body until 2026-12-03, too close to `Landing burn`) |
| bound clear -> bound in-air, braking passes recur after it | `Periapsis lowering` (opens the Aerobraking phase) |
| bound clear -> falling, then a maneuver back to bound clear before the ground (the ship never came down) | `Orbit change`, both maneuvers, in the orbit phase (owner ruling 2026-12-03, 4.8.3 iii) |
| inside a Descent, or in the reentry, after the deorbit maneuver; also the braking maneuver that opens the Descent of a straight-down arrival on an airless body (4.8.3 iii) | `Landing burn`, whatever the height |
| inside a Deorbit, before the atmosphere entry, staying on a falling path | `Correction` |
| one side unknown and no structural fact decides | `Burn` |

A maneuver's burns all take the maneuver's name (4.8.2), so several firings of one deorbit read
`Deorbit burns (4)` through the 2.6 group row.

### 4.5 Rendezvous and docking

A Dock branch point involving this line makes stratum (d) look back inside the Orbit phase that ends
with the dock: the Rendezvous starts at the first burn in that phase after the partner exists in the
same SOI (its own line's start, or its launch UT for a cross-tree partner). When no burn exists (the
partner came to us), there is no Rendezvous, only the Docking event. Known limit: an unrelated orbit
change between the partner's arrival and the dock folds into the Rendezvous; the walk back from
the dock (below) narrows it.

Read back from the dock (owner ruling 2026-12-03 22:07Z, decision card "Only when it reaches the
target": a Rendezvous section exists only if it ends in a dock or arriving beside the target;
phasing or approach burns that lead nowhere are plain orbit changes; built with 4.8 step 2). It is
rule (i) of 4.8.3 with a ship as the target. From the dock the walk goes back over the maneuvers of the Orbit phase while the coast
BEFORE each one already reaches the partner's orbit: its Ap is at or above the partner's Pe radius
and its Pe at or below the partner's Ap radius, each widened by 5 % of the partner's semi-major
axis, the partner's orbit read from its own line at that time. The Rendezvous starts at the first
burn's start of the earliest maneuver the walk reaches, never before the partner exists in the
SOI. A phasing wait in a lower orbit that does not touch the partner's therefore stays in the
orbit phase and the Rendezvous opens at the burn up to the partner (the mirror of "after a phasing
wait the Transfer starts at the trim", 4.8.3 v); an unrelated orbit change earlier in the phase
stays an `Orbit change`. With an unknown coast in the walk, or no orbit for the partner, the rule
above stands. The 5 % was checked against the docking fixtures at step 2 (`RendezvousReachFraction`,
10.3): every coast the walk steps over reaches the band with it, the narrowest by 23 km
(depot-route, whose first phasing coast misses the partner's unwidened band by about 12 km); no
walk there moves a phase. A Rendezvous opens once per dock: the way to a second ship is a Rendezvous
of its own, flown alone or still docked to the first. A burn of joined ships that undock before that
second dock only moves them, and opens none. "Arriving beside the target" with no dock is not built: the line knows its
target only from a Dock branch point, so a rendezvous with no dock reads as orbit changes.

The partner's line is every controlled, effective (not superseded) recording of the partner
vessel (the co-parent of a two-parent dock, else the vessel the branch point claims) that starts
before the dock: in this tree its pid with a launch guid not conclusively another launch; in the
other committed trees only a recording whose launch guid positively names the partner's identity,
since a pid alone repeats on every launch of the craft (a partner of unknown guid reads its own
tree only; todo PROFILE-STEP2-REVIEW-LEFTOVERS item 4). Its orbit at a time is a stored (never predicted) orbit whose span holds it; between its
pieces, the terminal orbit of the latest piece that ended before it orbiting that body (the
partner sits in it until its next piece starts); a hyperbolic terminal orbit stamped Orbiting is
the stale stamp of TERMINAL-ORBIT-OLDER-THAN-LAST-BURN and reads as no orbit (the interbody-route
Mun dock, which keeps the first rule).

At the dock, either ship can be the one KSP keeps. The merged recording takes the DOMINANT vessel's
identity (`VesselIdentity.cs:150-170`): in bdock-recorded the mission's own Kerbal X is absorbed into
the partner (its leg ends `terminalState = Docked`; the merged leg carries the partner's pid and
guid). The profile follows the mission's own ship either way: its line shows `Docked to <partner>`
(own ship absorbed) or `Docked: <partner> aboard` (partner absorbed) until the undock, and resumes
after it (the two ends of `Docked` below) on the side `VesselIdentity` links to the own ship (identity edge 6, the re-pidded undock
continuation; `MissionStructureListBuilder.ResolveUndockOwnChild` gives the same side). The partner's
side after the undock is named, never expanded, when it belongs to another mission. Which ship KSP kept is the
game's bookkeeping, so the rows and hovers do not say it (owner, 2026-12-29).

The two ends of `Docked` (design review 2026-12-23, S11-G1; owner, 2026-12-29: "sounds right"; built the
same day). `Docked` is a stay like an orbit, so the rules of 4.8.3 hold for it. In player words:

1. Two ships that dock in orbit, and stay there, are `Docked` until they undock.
2. When they fly on together, `Docked` ends where the leg begins: a lander and a command ship that
   dock in Kerbin orbit and go to the Mun read `Docked`, `Transfer to Mun`, `Mun orbit`. The undock is
   then an event of the section it happens in, and that section goes on after it.
3. The same at every other end the flight has without the dock: a rendezvous with a third ship, a
   descent, a landing, a liftoff, a new body, and the orbit that ships reach which docked while falling.
4. A small orbit change of joined ships, by a tug say, stays inside `Docked`.
5. A dock on the way (in a Transfer, an Ascent, a Descent) is an event of that leg. It opens no
   `Docked`, and the leg goes on.
6. The hover of a section that is not `Docked` says who flew along: `Flown docked together with
   Lander.`, or `Docked together with Lander for part of it.` With two ships docked, one that
   docked later and leaves again keeps the first named; when the first leaves, neither is named, because
   the later one may have left with it.

In analyzer terms (`MissionPhaseAnalyzer.Docks.cs`, `ApplyDockMarks`): the line's phases are read as if
it had never docked, and each dock is laid over them. A dock in a Transfer, Injection, Ascent,
Circularization, Deorbit, Descent, Reentry, air pass, Flight or hop lays nothing. Any other dock opens
`Docked`, which ends at the first of the undock, the next dock, and the first phase start that is one
of those legs, a Rendezvous, on another body, the ground after a dock in space, or the orbit after a
dock on a falling path. When the undock comes first, the phase flown there
resumes (a Rendezvous as the orbit, a Prelaunch as the surface). A dock past the line's last section
opens `Docked` as before (4.3). No recording is cut anew: the split rules do not read phases.

### 4.6 Numbers

- Orbit: Ap and Pe above the body's surface (equatorial radius), inclination, from stored elements
  or a measured orbit (4.8.1, printed the same, the hover adds `measured from the flight path`);
  an inferred orbit prints `about 140 km` and no elements.
- Burn duration: engine time (4.3). The hover names the engines that fired (part titles via the same
  resolver delegate the Log uses).
- Delta-v: recorded figures first (section 8.1): spent per burn = left before - left after (vacuum
  figures), per phase and per line the sum of their burns, left read straight from the snapshot. For
  flights recorded before 8.1 exists (every committed recording and fixture today) the fallback is an
  estimate per burn: when the orbit just before and just after a burn are both STORED (not inferred)
  and the burn is shorter than 120 s, propagate both conics to the burn's midpoint UT and take the
  magnitude of the velocity difference (impulsive approximation; a few percent at most for the burns
  this applies to). Propagation goes through `TwoBodyOrbit.TryCreateFromSegmentStoredFrame`, which
  reads no live `Planetarium.Zup`; a velocity-difference magnitude does not depend on the frame, so
  the core stays pure. CLAUDE.md names `TrajectoryMath.BoundaryFrame` as that variant's only reader;
  the build adds this reader to that sentence. Estimates show `~`, carry no Left value and are never
  summed (a total without ascent and landing would read as the mission's delta-v); `-` with a reason
  where neither source exists.
- Mission summary: the Summary block of section 3 (bodies and landing sites, crew and EVA time,
  career results, craft facts) plus the total duration in the root row. Maximum altitude appears only
  as the result of a phase that shows no orbit: a suborbital flight, an aircraft flight, an aborted
  ascent, an atmospheric flyby (`reached 85 km`; owner decision 2026-11-22), from the frame points
  at the per-section maximum. A flyby of a body shows its closest approach instead
  (`closest 10 km`, `ProfilePhase.ClosestAltitude`; owner decision 2026-12-27, which replaces
  the one of 2026-11-22 for a flyby of a body: its maximum altitude is
  only where the sphere of influence begins): the lowest recorded point over that body, and the low
  point of each orbit it flew on rails or has predicted ahead when that stretch passes through it.
  The Summary's bodies include the ones passed in a flyby.

### 4.7 Data gaps

The analyzer names what it could not read instead of guessing: `orbit unknown (no orbit sample)`,
`orbit measured from the flight path`, `orbit inferred from altitude`,
`delta-v unknown (no stored orbit on one side)`, `section missing`.
The cell shows `-` or the inferred wording, the hover the reason, and the build summary counts them.

### 4.8 Section edges on burns: stays, legs and maneuvers (owner request 2026-12-03)

Owner request (2026-12-03, on the Profile of a Minmus landing): the injection burn belongs to the
START of the Transfer; course corrections belong to the Transfer even inside the departure SOI; the
burn that makes the path suborbital starts the Descent, and earlier burns that keep the craft
orbiting belong to the orbit section.

3.1 and 4.4 already said so. The first build missed it for ONE reason, measured on that flight with
the real analyzer: an edge on a burn needs the orbit on BOTH sides of that burn, the only orbit
evidence was an on-rails checkpoint (stored) or a held altitude (structural), and a player who
burns, looks at the map and trims leaves no on-rails span between the firings. Six of the nine burns
before the landing came out `unknown-burn`, no mark was placed, and the phases fell back to the next
hard fact: `soi-exit` for the Transfer (36 hours late, 1,014 m/s of burns filed under `Kerbin
orbit`) and `low-band-arrival` for the Descent (8 minutes late, 111 m/s under `Minmus orbit`). Todo
PROFILE-SECTION-EDGE-UNKNOWN-ORBIT.

Three additions, in build order. None changes a recording, a save or a split rule, and old flights
read correctly as soon as the build has them.

- Maneuvers (4.8.2). Firings under two minutes apart are judged as one maneuver, by the orbit before
  the first and after the last. This alone repairs the reported flight: its transfer burn has a
  stored orbit before it and its trim 15 s later a stored orbit after it, and the four deorbit
  firings sit between a stored orbit and the fall to the ground. On the eight-fixture burn map of
  the 4.9 measurement, 16 of 47 burns have an unknown side as single firings; grouped, 2 of 36
  maneuvers do, and both only because that map stops at the end of a recording piece, which the
  Profile reads across (4.1).
- Stays and legs (4.8.3) and the names (4.8.4): the rules that say which maneuver opens or closes a
  section in the cases the first build left to chance.
- An orbit measured from the flight path (4.8.1), for what the first two leave: two maneuvers more
  than two minutes apart with nothing but hand-flown coast between them (burn, three minutes at the
  map, trim, and no time warp anywhere near).

The revision was reviewed before any code (2026-12-03, a clean-context review with its own numeric
checks). It showed that the first form of 4.8.1 (a 10 s chord) missed its own accuracy gate and
that the first form of 4.8.3 contradicted itself on arrivals; the text below is the corrected
design, and the review's measurements are quoted where they decide something.

#### 4.8.1 The measured orbit tier (built last)

A new evidence tier, `measured`, between stored and structural. For a coast with no stored elements
the orbit is worked out from two recorded POSITIONS and the time between them, the classical
two-position problem, solved with the universal-variable solver the re-aim feature already has
(`UvLambert`, single revolution; it moves from the Reaim folder to the Trajectory folder, pure math
with no behaviour change, because the Recording module may not call up into Reaim).

- A frame point (lat, lon, alt) at UT `t` lowers to an inertial position with radius `R + alt`,
  latitude `lat` and inertial longitude `lon + 360 t / rotationPeriod` (the sign of
  `TrajectoryMath.BoundaryFrame` and `FrameTransform.LiftToInertial`; reuse that pure core, not a
  second copy). The body's constant initial rotation is dropped: it turns the whole frame about the
  polar axis, which moves the node and nothing the analyzer reads.
- The pair is the two thrust-free points of the coast that are farthest apart in time, at most
  300 s and at least 60 s apart, each at least 2 s from the coast's ends and from any engine, RCS,
  decouple, undock or dock part event (a tap under the 1 s thrust debounce never leaves the coast
  label; a decoupler's ejection force, a port's push and the mass a dock joins move the vessel off
  the coast's conic the same way, todo PROFILE-STEP3-REVIEW-LEFTOVERS item 4), and never inside a
  firing span: an engine or RCS module fires from its start to its stop, and a steady firing writes
  events only at its start, a throttle change and its stop, so an RCS burn that never leaves the
  coast label (an RCS firing does not make a section `ExoPropulsive`) would otherwise put its
  middle in the pair (todo MEASURED-ORBIT-COUNTS-STEADY-RCS-BURN, the rules in 10.4). The coast's points
  are read as one de-duplicated list over the whole line, across piece and section boundaries, so a
  re-cut row cannot change the pair (row independence, 4.1). By 4.8.2 every coast that needs a
  measurement is at least 120 s long, so the 60 s are there unless events eat them. On a coast
  whose usable points span more than 300 s the pair is the last usable point and the earliest one
  within 300 s before it (the orbit the next maneuver starts from); when the span is over 600 s a
  second pair is taken the same way from the coast's start (the orbit the previous maneuver left),
  filling the `FirstElements` / `LastElements` slots a stored coast fills. Otherwise one
  measurement serves both. With two pairs, one under 60 s is dropped and the other is still
  tried (supervisor decision 2026-12-04); when only one slot is measured it serves both, as one
  checkpoint does on a stored coast.
- A firing inside the coast (an RCS burn never leaves the coast label) can make two orbits of it, so
  it cuts the measurement (todo MEASURED-COAST-HOLDS-A-FIRING, the rules in 10.4): the start orbit
  is read before the first firing and the end orbit after the last one, and a side that cannot be
  read is unknown, never the other side's.
- The solver's velocity at the first point, with that point, gives the semi-major axis, the
  eccentricity and the inclination.

Never a point VELOCITY: F3 stands (the stored point velocities are up to 9 m/s off the checkpoint
conic at Minmus on the owner's flight).

Why not a short chord. The first form took two points 10 s apart and a mean velocity. Measured by
the review on the committed fixtures (644 comparisons against a stored checkpoint next to the
physics span): medians fine (50 m on Kerbin, 9 m on the Mun), but about 36 outside the gate, and the
worst exactly where the rules read them, an eccentric transfer orbit near its periapsis: the Minmus
transfer of `minmus-orbit-recorded` (e = 0.973) read 4,761 km low at apoapsis, under the reach
threshold; a Mun transfer read 359 km low, and its semi-major axis moved by a third with the choice
of pair inside one 12 s section. Even on exact synthetic positions the chord is 336 km off at 10 s
and 1,310 km at 20 s on that Minmus orbit. Two causes: the chord's truncation, and noise (5 m of
altitude, or one physics frame between a point's position and its time stamp, moves that apoapsis
by hundreds to thousands of km over a 10 s baseline). The two-position solve has no truncation, and
a long baseline divides the noise.

Refusals. Each falls through to the next tier; nothing is guessed:

- only Absolute-frame physics points of a `Coast` span, outside any atmosphere and the low band. A
  Relative-frame section (next to another ship) is measurable only from its `bodyFixedFrames`; its
  anchor-local `frames` are never read as lat / lon / alt (CLAUDE.md, the Relative contract);
- the frame-speed guard. The points are body-fixed, so one frame of time-stamp skew shifts the
  inertial position by the frame's own speed at that radius. Refuse when
  `(2 pi r / rotationPeriod) * 0.1 s / baseline > 0.001 * sqrt(mu / r)`, with `r` the larger of
  the pair's two radii. Near a body this never
  bites (low Kerbin orbit, 120 s baseline: 0.17 m/s against 2.3 m/s); far out it does (585,000 km
  from Jool the frame moves at 103 km/s, and the unguarded solve was 4 to 29 % off in `1 / a`
  there and up to 140 % around the Sun);
- the consistency check. When a usable point lies at least 20 s from both ends of the pair (the
  one nearest the middle is taken), the two half arcs are solved too and must agree with each
  other within 0.5 % in `1 / a` (a near-parabolic coast can fail this; refusing it is safe);
- the solver did not converge, a value is not finite, the body's facts or rotation period are
  unknown, the transfer angle is not under 180 degrees, or a point is under the body's surface.

Margins. A measured orbit is good to a fraction of a percent, not to a metre, so every threshold a
rule tests on it (periapsis against the floor, apoapsis against an SOI or a reach band, the period
for a revolution, the correction ratio) must hold with the tested radius moved either way by the
larger of 1 % and 2 km (supervisor decision 2026-12-04: the accuracy gate's own floor, which a low
orbit's 1 % is under) (for the period and the correction ratio: with each measured semi-major axis
moved 1 % either way; a stored one stays put).
Otherwise that one fact is unknown and the rule behaves as it does for an unknown orbit. Two
readings refine this (todo PROFILE-STEP3-REVIEW-LEFTOVERS items 1 and 2):

- On a body with air, a periapsis inside the surface's margin is under the atmosphere top either
  way (under the surface or in the air). It reads `UnderFloor`: the kind is falling, the depth
  unknown. No rule that reads an in-air periapsis (the aerobraking pass, `Periapsis lowering`, the
  in-air dip of 4.3 c) takes it. On an airless body the surface is the floor, so inside its margin
  the periapsis stays unknown.
- Open or closed is the sign of `1 / a`, and near a parabola that sign is noise: the 2 km radius
  floor moves `1 / a` by `2 * 2000 / rp^2` (vis-viva at the periapsis). Inside that band around
  zero the orbit is escaping only when even the band's closed end (`1 / a` plus the band) puts the
  apoapsis past the SOI with its margin; otherwise the energy is unknown. Around the Sun (no SOI
  edge) a near-parabolic solve is therefore unknown, never escaping or bound on the noise; around a
  body with an SOI the band's closed end is far past the SOI except at a very low periapsis of a
  very small body, so a near-parabolic solve still reads escaping there.

`RecordingOptimizer.BodyFacts` gains `RotationPeriod` (sidereal seconds; the caller fills it from
`CelestialBody.rotationPeriod`, the headless stock table carries it). The field is additive: no
split rule reads it.

Measured elements carry no node, no argument of periapsis and no anomaly, so they never feed the
delta-v estimate of 4.6 (stored on both sides stays the rule; the recorded figures of 8.1 are not
affected) and never reach `CreateSegment` or placement. In the window a measured orbit prints like a
stored one (Ap, Pe, inclination) and the hover adds `measured from the flight path`.

Code: `Source/Parsek/Recording/MeasuredOrbit.cs`, pure static and unit-tested alone; `FindElements`
calls it when the stored tier found nothing.

Accuracy gate (fixture test, written and green BEFORE the tier is wired into `FindElements`): on
every committed fixture line, wherever a physics coast span next to a stored checkpoint, with no
burn between them, passes the refusals above, the measurement agrees with the checkpoint: apsis
radii within the larger of 2 km and 0.5 %, inclination within 0.05 deg. A script run of the same
solve, baseline and guard over the fixtures on 2026-12-03 gave 59 comparisons (Kerbin 46, Mun 5, Duna 3, Eve 3,
Minmus 1, Vall 1), the worst 0.15 % in an apsis radius and 0.003 deg in inclination, and no refusal
of a good measurement by the consistency check. The script took its pair from the one physics
section beside the checkpoint, 1 s in from its ends, with no event windows, so the C# count will
differ from 59 for those reasons; the worst case should not. The test prints its own count and
worst case; if the worst case is not of this order, the tier is not wired in until the difference
is understood.

#### 4.8.2 Maneuvers (built first)

Burns of one line on one body with at most `EngineRunGroupGapSeconds` (120 s, the gap the 2.6
group row already uses, same comparison; the analyzer keeps the number in the Recording module,
which may not read the Missions constant, and a test pins the two equal) of coast between one's
end and the next one's start are ONE MANEUVER. The gap is game time (UT), like every time in a
recording: a pause does not split a maneuver, and a time warp of even one revolution between two
burns is far more than the gap. Grouping is transitive (five firings 100 s apart are one
maneuver). An SOI change, a floor span (atmosphere,
low band, surface), a dock or an undock between two burns breaks it; a stage separation or any part
event does not.

- The maneuver's Before is the orbit before its first burn, its After the orbit after its last.
- Every burn of the maneuver takes the maneuver's name (4.4): `Deorbit burns (4)` through the 2.6
  group row. The window's grouping itself does not change: an event row between two burns of one
  maneuver (a stage separation half way through a transfer burn) still splits the group in two, and
  both parts carry the maneuver's name. Each burn row's own Result still shows the orbit after that
  burn where one is known.
- A phase edge sits on the maneuver, never on one firing: a leaving edge (transfer, deorbit,
  periapsis lowering) at the first burn's start, an arriving edge (circularization, injection,
  capture, raise) at the last burn's end. An injection lands the ship on the path it then keeps, so
  it is an arriving edge like a circularization. An ascent firing that runs past the atmosphere
  exit and a circularization at most 120 s after it are one maneuver: `Circularization burns (2)`,
  and the ascent tail's delta-v counts in the Circularization phase.
- The coasts inside a maneuver decide nothing: no stay, no kind, no mark. A burn out and a burn
  back within two minutes is one maneuver that ended in orbit: an `Orbit change`.
- Approach burns inside a Rendezvous keep their own 10-minute collapse (4.4); a maneuver's time to
  the dock is measured from its last burn's end.

Naming, the phase marks and the pass raise check read the maneuver's sides, so the `next item is a
burn: unknown` early return of `BurnAfterOrbit` no longer decides a name. It stays for the burn's
OWN side, which the burn row's Result and hover show (the orbit after that firing, unknown when the
next firing follows with no orbit between).

The burn-run helpers the version-3 split rule also calls (`IsBurnSection`, `ExtendBurnRun`,
`BurnMergeGapSeconds`, `BurnCorrectionRelSma`) are NOT edited: maneuvers are a layer over the burn
runs they return. Changing one of them would re-cut version-3 rows on the next cold load (owner
ruling Q5).

#### 4.8.3 Stays and legs

The phases of 3.1 are STAYS (an orbit, the surface, docked) joined by LEGS (ascent, transfer,
descent, rendezvous). In player words, as the owner read them:

1. A burn that keeps you in the stay belongs to the stay (orbit change, plane change, phasing).
2. The maneuver that takes you out of a stay opens the next leg, at its first burn's start.
3. A leg ends when you reach the next stay: the end of the capture maneuver, touchdown, the dock
   (owner ruling 2026-11-20: transfer = departure burn + coast + capture burn).
4. Everything in between belongs to the leg, wherever it happens: corrections, SOI changes, flybys.
5. Burns under two minutes apart are one maneuver (4.8.2).
6. An orbit is a stay only if the ship meant to be there: a circularization or capture put it
   there, or it went around. A path the ship is only passing along is still the leg.

Owner ruling 2026-12-03 (decision card): when an orbit is raised in several kicks, one per pass, the
Transfer starts AT THE LAST BURN, the one that reaches the target; the kicks are `Orbit change`s in
the orbit section. It is rule 1 again: burns that keep the craft orbiting belong to the orbit.

In analyzer terms. A VISIT is a line's time around one body between two SOI changes (or the line's
ends). Facts per coast, computed in stratum (a) from the resolved orbit:

- REVOLUTIONS: a bound clear coast's FLOWN duration over its own period (stored or measured
  elements; a held-altitude coast uses the circular period at that radius). The predicted span of
  a coast that merges flown and predicted time does not count, on every tier (todo
  PROFILE-STEP2-REVIEW-LEFTOVERS item 2). Unknown orbit: zero. A coast WENT AROUND when it alone
  counts 0.75 or more.
- REACHES its encounter body. For a child of the coast's body, the optimizer's band test
  (`OrbitAlreadyReaches`, in a copy of the analyzer's own): apoapsis radius at least the child's
  periapsis radius around that body minus its SOI radius, AND periapsis radius at most the child's
  apoapsis radius plus its SOI radius. Both halves matter: with the apoapsis half alone every orbit
  outside the target "reaches" it (a 15,000 km station orbit and the Mun; every return from Duna to
  Kerbin). For an exit to the parent: the coast is escaping, or its apoapsis radius is at least 0.9
  of the SOI radius (`BodyFacts.OrbitSma`, `OrbitEcc`, `SoiRadius`).

The rules, in the order they apply. (ii) is decided for a visit before (i) looks at it.

- (ii) Arrival by SOI change into a bound, clear orbit (an exit to the parent; today's
  `soi-into-orbit`, always a stay). Read the visit forward from the SOI change to the first of: an
  SOI change, a floor entry, a maneuver that leaves the path escaping or falling, a dock, the
  line's end. A dock ends the stretch, except one two ships made on their way: before it there is no
    candidate arrival maneuver (next point), no 0.75 REVOLUTIONS and no burn that moved the
    semi-major axis by more than 5 % (`DockApproachRelSma`: a ship that flew to its partner's orbit).
    Such a dock is read past, unless what follows shows a stay after all: 0.75 REVOLUTIONS before the
    arrival maneuver found later (laps flown docked count), an arrival maneuver that widens the orbit
    (it left the partner; an arrival brakes), or a burn over 5 % between the dock and
    the next body.
  - The candidate start of the stay is the end of the first maneuver in that stretch that changes
    the semi-major axis by more than `BurnCorrectionRelSma` (elements on both sides; it leaves the
    orbit bound and clear, or the stretch would have ended at it): the arrival maneuver. With no
    such maneuver the candidate is the start of the stretch.
  - The stay is real when, from the candidate on, one of these holds: the coasts add up to 0.75
    REVOLUTIONS or more; the stretch ends at a dock or at the line's end; or the candidate is an
    arrival maneuver and the stretch ends at another maneuver (the orbit it made took one more
    burn to leave: rule 6, a capture put the ship there).
  - Real: the leg ends at the candidate, and an arrival maneuver is named `Capture burn` (only
    now: a candidate whose stay is not real is a `Correction` like the rest). Maneuvers before it
    are `Correction`s; maneuvers after it belong to the stay (orbit changes, a rendezvous, later
    the departure by (i)).
  - Not real (the stretch ends in an encounter, an SOI exit, an atmosphere entry or the ground
    before the ship went around; or it ends at a maneuver and no arrival maneuver came before
    it): there is NO stay in this visit. The leg continues across it, every
    maneuver in it is a `Correction` whatever its size, (i) places no edge in it, and the open
    Transfer is not opened a second time on the new body; its label follows the body where the leg
    finally ends.
  - Read again. A stretch that ended at a maneuver leaving the path falling or escaping is not the
    whole visit when a LATER maneuver makes the path bound and clear again before any floor entry
    or SOI change (Pe lowered into the air half way home, then raised again, then a braking burn
    and three revolutions). A new stretch starts at the end of that later maneuver and (ii) is
    read on it the same way; when its candidate is its own start, that maneuver is the arrival
    maneuver. "No stay in this visit" holds only when no stretch of the visit is real.
  So: back from the Mun with the low point already in the air is `Return to Kerbin`, then
  `Reentry` (a burn on the way that drops the low point into the air is a `Correction`; today: a
  `Kerbin orbit` and a `Deorbit` phase). Back from the Mun, a braking burn at the low point, then
  three revolutions, or a deorbit burn a third of a revolution later: `Return to Kerbin` ends at
  the end of that `Capture burn` (not at the SOI exit a day earlier, which would be the
  departure's lateness mirrored), and `Kerbin orbit` follows. Back from the Mun into a
  high orbit that is simply kept: the stay starts at the SOI exit, as today. Mun to Minmus with a
  large burn in Kerbin's SOI is one `Transfer to Minmus`; Kerbin to Duna is one transfer from the
  ejection maneuver, the burns in solar orbit corrections.
- (i) Departure (`MarkEncounters`), inside a visit that has a stay. The walk back from the coast
  that ends in the SOI change runs over the maneuvers since the stay began. It steps over a
  maneuver only when all of these hold: the maneuver passes the correction test
  (`BurnCorrectionRelSma`, elements on both sides, unchanged: one side unknown is not a
  correction); the coast before it REACHES the encounter body; that coast did NOT go around; and
  the maneuver is not the first one of the stay. The walk only marks coasts as on the way; the
  maneuver it stopped at opens the Transfer when it then reads as a departure by table 4.4 (its
  Before bound and clear). If that maneuver's Before is unknown it reads `Burn`, and the Transfer
  falls back to `soi-exit` as today; the walk's position alone never places an edge. With no maneuver in the stay at all (a capture ellipse that already meets a moon)
  the Transfer starts at the SOI change, as today. The walk steps over maneuvers, not single
  burns, and never past the start of the stay, so an arrival maneuver is never read as a
  departure. So: kick orbits went around, and the walk stops at the last burn (the ruling above); a
  trim five minutes after the transfer burn is a `Correction` inside the Transfer (the coast
  between reaches and did not go around); a small transfer burn out of a high orbit does not drag
  the orbit change before it into the Transfer (the coast between does not reach, by the band).
- (iii) Deorbit and descent are read BACK FROM THE LANDING (owner ruling 2026-12-03 18:50Z).
  - A Descent, a Deorbit and a Reentry exist only for a fall that ENDS ON THE GROUND: a Surface
    floor item after it (a touchdown or splashdown, however short: a touch and go is Descent,
    `On the surface`, Ascent), a line that ends Destroyed inside the fall's floor run, or a line
    that ends while still on the fall (nothing brought the ship back up). From that end the read
    walks back over the final fall, over its floor run and the coasts and `Landing burn`s on it,
    to the maneuver that put the ship on it: Before bound and clear (or, straight down from a leg,
    the arrival path), After falling. That maneuver's first burn's start is the edge. On an
    atmosphere body the walk goes back through the final atmosphere stretch (the Reentry, from its
    first entry) to the maneuver that lowered the low point into the air (the `Deorbit burn`,
    which opens the Deorbit); passes before the final one that came back out are Aerobraking
    (4.8.4), and with no such maneuver the edge is the final entry. A path that is still an orbit
    by its elements when the last maneuver ends and is brought down by the air alone is read the
    same way: the walk starts at the ground, not at the elements.
  - A fall that does NOT end on the ground is orbit maneuvering, however low the ship went. A
    maneuver that leaves the path falling, followed before the ground by a maneuver back to a
    bound clear orbit, opens no Descent and no Deorbit: both are `Orbit change`s in the orbit
    phase, and a low-band run between them with no ground contact stays inside that phase (the
    low-band fallback already asks for a Surface item after it). An atmosphere dip that exits
    again keeps its pass reading (4.3 c). There is no `(aborted)` descent.
  - The low band (the recorder's Approach altitude on an airless body: stock's 100x warp limit,
    25 km at the Mun, 12 km at Minmus; never tagged while the ship is in orbit) is a backstop
    only. It places the edge when no maneuver does: an arrival already aimed at the ground with
    burns only inside the band, or no usable orbit around the burns.
  - From a stay, the forward reading gives the same maneuver: Before bound and clear, After
    falling, and the ship comes down on that fall (the reading that already tells `Deorbit burn`
    from `Periapsis lowering`, 4.4). It opens the Deorbit (atmosphere) or the Descent (airless) at
    its first burn's start. Burns before it that leave the low point clear are `Orbit change`s (a
    two-step descent: lower to a few km, coast, brake: the Descent starts at the braking maneuver).
  - Straight down from a leg, airless body only (never in orbit there): the first maneuver after
    the SOI entry whose After is falling and not known to be escaping (a braking maneuver; the
    ground follows with no revolution) opens the Descent at its first burn's start and is a
    `Landing burn` (there was no orbit to leave). A maneuver that leaves the path escaping stays a
    `Correction`, even when it aims the path at the ground. With no such maneuver the Transfer runs
    to the low band, as today. This is the owner's "the burn which changes the trajectory to
    suborbital starts the Descent" applied to an arrival; it also matches the version-3 rows, which
    already cut a direct descent at that burn's start.
  - Straight in on an atmosphere body: unchanged. The leg's burns are `Correction`s and the edge is
    the atmosphere entry.
- (iv) The ground beats a periapsis. A coast that did not go around and ends at a floor entry whose
  floor run ends ON THE GROUND with no exit back to space (a stage-1 fact; the same three ground
  ends as (iii): a Surface item, or the line ending inside the floor run, Destroyed or not, todo
  PROFILE-STEP2-REVIEW-LEFTOVERS item 3) is falling, whatever its elements say (a low point a few hundred metres over the reference radius, then a hill). The
  maneuver before it is then judged by (iii). An atmosphere pass that exits again is not touched:
  aerobraking and aerocapture keep their own reading. A coast that went around keeps its elements,
  and the descent falls back to the low band.
- (v) Forward, nothing new: a maneuver out of a stay that leaves the orbit bound and clear and is
  not the departure by (i) keeps the stay (rule 1), however large it is. A transfer burn split in
  two halves more than two minutes apart therefore reads `Orbit change`, then `Transfer burn`: the
  last burn starts the leg, as ruled. After a phasing wait (raise to the target's height, wait
  some revolutions, trim into the encounter) the Transfer starts at the trim for the same reason.

Fallbacks are unchanged: with no usable orbit on either side of a maneuver the Transfer still
starts at `soi-exit` and the Descent at `low-band-arrival`, and the burns read `Burn`.

A child line that starts in space (released from its parent mid-leg) opens inside the leg by the
rules above when its own recording shows where it went: a visit with no stay that ends in the SOI
change is the leg. When it does not (the child's recording ends in mid-coast), it opens in the
PARENT line's phase at the separation instant if that phase is a leg and the child's first coast
has not gone around; otherwise as today. The analyzer reads one line at a time, so the builder
analyzes a parent line before its children and hands the child that one fact (the leg's kind and
target at the separation instant).

A child released from an ORBIT stay gets that orbit the same way (`MissionPhaseAnalyzer.ParentOrbitAt`,
2026-12-26): when its first coast shows no orbit of its own (all of it flown beside the ship that
released it), it is on the orbit the parent was staying in, since a separation adds a few m/s at
most. Without it a probe that burned soon after its release read `In space` and `Burn`. The child's
own orbit always wins, and nothing is handed over in the middle of a parent's maneuver.

#### 4.8.4 Names and smaller rules

- `Deorbit burn` on every body (4.4). Inside a Descent every later burn until touchdown is a
  `Landing burn`, whatever the height; inside a Deorbit, before the atmosphere entry, a later burn
  that stays on a falling path is a `Correction`.
- `Capture burn` also names the arrival maneuver of (ii): the braking burn that ends a return leg
  in the orbit the ship then keeps.
- Three names are decided by 4.8.3 and go ABOVE the priorities of table 4.4, which would otherwise
  read them from the orbits alone: the `Correction` of a visit with no stay (by the orbits it
  looks like a departure, a deorbit or an orbit change, because its Before is bound and clear);
  the `Capture burn` of (ii) (it must beat `Phasing burn` and `Approach burn` when a dock
  follows); and the `Landing burn` that opens a straight-down Descent. The naming pass's
  in-transfer flag cannot stand for "no stay reached": any burn that ends bound and clear resets
  it. The fact comes from (ii).
- `Periapsis lowering`: bound clear to bound in-air, with an aerobraking group after it (4.3 c). It
  opens the Aerobraking phase at its first burn's start; today it sits in the orbit section. When
  the ship comes down on that pass it is the `Deorbit burn`.
- No aborted legs (owner ruling 2026-12-03 18:50Z): no phase or burn carries an `(aborted)` or
  `Abort` name. A fall that does not end on the ground opens nothing (4.8.3 iii). The same reading back from the outcome holds for
  leaving: a departure whose After is escaping, followed in the same SOI by a maneuver back to a
  bound clear orbit with no SOI change between, is two `Orbit change`s in the orbit phase. A
  transfer that never reached an encounter and never escaped is an `Orbit change` as before.
- `<Body> free return`: a leg that leaves an orbit, crosses a child's SOI with no capture and comes
  back to an entry or a stay at the body it left: the phase after it is, at that body, an orbit,
  circularization, rendezvous, docked, surface, deorbit, descent, reentry or atmosphere phase, or
  the line stops on the leg with its last orbit falling at that body. Any other such leg (one that
  ends hyperbolic in the body's SOI, say) is a bare `Transfer` (todo PROFILE-STEP2-REVIEW-LEFTOVERS
  item 1). The `<Body> flyby` sub-phase inside it keeps its name. A leg out of an orbit of the STAR
  is never one: past a planet the ship is always round the star again, so it reads `Transfer to
  <the last planet it passed>` (2026-12-26; three probes past Jool read `Jool free return`).
- `Escape from <Body>`: a departure with no encounter. By (ii) it ends where a stay around the
  parent becomes real (the SOI exit when the ship then simply orbits the Sun or the recording ends
  there; the end of a later arrival maneuver), and `Sun orbit` follows.
- Plane change is judged on apsis radii, not altitudes (4.4).
- No new row kind.
- The rewatch's `>>>` rows follow the new starts (design-mission-rewatch.md 13): the jump to
  `Transfer to Minmus` arrives shortly before the transfer burn, not at the SOI entry.

#### 4.8.5 Worked cases (each is a unit test over synthetic sections)

| Case | Reads |
|---|---|
| Transfer burn, trim 60 s later, encounter | one maneuver, `Transfer burns (2)`; Transfer from the first firing |
| Transfer burn, trim 5 min later (coast reaches, no revolution), encounter | `Transfer burn` opens the Transfer; trim is a `Correction` |
| Three kicks one revolution apart, then the burn that reaches the Mun | three `Orbit change`s in `Kerbin orbit`; Transfer from the last burn |
| The same with a last kick small enough to pass the correction test | the same: the kick orbit went around |
| High orbit, small raise, 15 min, small burn that reaches the Mun | raise is an `Orbit change` (its coast does not reach); Transfer from the second burn |
| 15,000 km orbit, small orbit change, 15 min, burn that lowers Pe to the Mun | the same: the coast between is outside the Mun's band, so it does not reach |
| Transfer burn in two halves 5 min apart | `Orbit change`, then `Transfer burn` |
| Capture in two firings 90 s apart | one capture maneuver; Transfer ends at the second firing's end |
| Capture, trim an hour later | trim is an `Orbit change` in the orbit phase |
| Capture into an ellipse that crosses a moon's band, small burn at Ap, encounter with the moon | `<Planet> orbit` from the capture's end; the small burn is the `Transfer burn` (first maneuver of the stay) |
| Deorbit in four firings inside two minutes, airless | `Deorbit burns (4)`; Descent from the first firing |
| Lower Pe to 3 km, coast half a revolution, brake | `Orbit change`; Descent from the braking maneuver |
| Pe left 300 m over the reference radius, touchdown before a revolution | the last maneuver is the `Deorbit burn` (iv) |
| Arrival at an airless body, braking maneuver before the low band, never in orbit | Transfer ends and Descent starts at the braking maneuver; `Landing burn`s |
| Arrival path already aimed at the ground of an airless body, burns only in the low band | Transfer to the low band, then Descent with `Landing burn`s (unchanged) |
| Arrival at an airless body, far-out burn that aims the path at the ground and leaves it escaping | `Correction` in the Transfer |
| Deorbit, then a burn back to a clear orbit, never on the ground | two `Orbit change`s; the orbit phase never ends (owner ruling) |
| The same, the fall dipping into the low band of an airless body before the burn back | the same; the low-band run stays in the orbit phase |
| Burn to suborbital, burn back to orbit, one revolution, burn to suborbital, touchdown | two `Orbit change`s; Descent from the last maneuver |
| Deorbit on an airless body, the ship is destroyed on the way down | Descent from the deorbit maneuver, to the destruction |
| Deorbit on an airless body, the recording ends during the fall | Descent from the deorbit maneuver, to the line's end |
| Touch and go on an airless body (ground contact for a second, then up) | Descent, `On the surface`, Ascent |
| Escape burn, then a burn back to a clear orbit before the SOI exit | two `Orbit change`s |
| Return from the Mun, Pe lowered into the air half way home | `Correction` in `Return to Kerbin`, then Reentry |
| Return from the Mun into a clear Kerbin orbit, two revolutions, deorbit | Return ends at the SOI exit; `Kerbin orbit`; `Deorbit` |
| Return from the Mun into a clear Kerbin orbit, recording ends | Return ends at the SOI exit; `Kerbin orbit`; `End: Orbiting Kerbin` |
| Return from the Mun, small correction, braking burn at Pe, three revolutions | correction is a `Correction`; Return ends at the end of the `Capture burn`; `Kerbin orbit` |
| Return from the Mun, braking burn into low orbit, deorbit burn a third of a revolution later | Return ends at the `Capture burn`; a short `Kerbin orbit`; `Deorbit burn` opens `Deorbit` |
| Return from the Mun, braking burn, 0.4 revolution, phasing burn, 0.5 revolution, dock | Return ends at the `Capture burn`; `Kerbin orbit` with the Rendezvous inside it |
| Two ships dock in Kerbin orbit, fly to the Mun together, undock there | `Docked` to the transfer maneuver, `Transfer to Mun`, `Mun orbit` with the undock in it (4.5) |
| Two ships dock on the way to the Mun, or half way to Duna | one Transfer with the dock in it (4.5) |
| Two docked ships land together, undock on the ground | `Docked`, `Descent`, `On the surface` with the undock in it (4.5) |
| Mun to Minmus with a large burn in Kerbin's SOI | one `Transfer to Minmus`; the large burn is a `Correction`; no second Transfer |
| Clear orbit, Pe lowered into the air, four braking passes, raise | `Periapsis lowering` opens `Aerobraking` |
| Around the Mun and back, no capture | `Mun free return` from the departure maneuver to the entry, `Mun flyby` inside it |
| From a Sun orbit past Jool, with a moon of Jool on the way, back round the Sun | `Transfer to Jool`; `Jool flyby` in it holds `Entered Jool SOI`, `<Moon> flyby` with the moon's own entry and exit, and `Left Jool SOI` |
| From a Sun orbit past a moon of Jool, then down into Jool | `Transfer to Jool` with `Entered Jool SOI` and `<Moon> flyby`, no `Jool flyby`; then `Reentry` |
| A probe burns up and KSP splits it in pieces, all destroyed within seconds | `Reentry` with `Atmosphere entry`, `Breakup (n pieces)`, `End: Destroyed` |
| Escape burn, recording ends in solar orbit | `Escape from Kerbin`, then `Sun orbit` |
| Kerbin to Duna with a mid-course burn, large or small | one `Transfer to Duna`; the burn is a `Correction` |
| A burn out and back inside two minutes | one `Orbit change` |
| Two burns 30 s apart on a flight with no on-rails span between them | one maneuver, named from the orbits outside it |
| Two maneuvers 5 min apart, hand-flown coast between, no on-rails span (before 4.8.1 is built) | the coast between is unknown: `Burn`s and the fallback edges, as today |
| The same once 4.8.1 is built, near a body | the coast between is measured; both maneuvers named |
| The same 500,000 km from Jool | the frame-speed guard refuses; as today |
| Burn beside another ship (Relative sections, no body-fixed shadow) | not measured; the maneuver rule and the next stored orbit decide, else `Burn` as today |
| Probe released during the transfer coast, its recording reaches the SOI change | its line opens in `Transfer to <Body>` |
| Probe released during the transfer coast, its recording ends in mid-coast | its line opens in the parent's `Transfer to <Body>` |

The owner's Minmus III flight is the end-to-end check (operator-local fixture `minmus3-c1`, never
committed): `Kerbin orbit` from T+0:10:28 with 234 m/s (the plane change); `Transfer to Minmus` from
T+0:59:43 with 1,014 m/s (`Transfer burns (2)`: the trim starts 15.5 s after the transfer burn
ends, so they are one maneuver; then the capture); `Minmus orbit` from T+40:05:25 with 0 m/s;
`Descent` from T+180:42:14 with 322 m/s. Step 1 alone must produce these four starts.

#### 4.8.6 Build order

1. Maneuvers (4.8.2). No rule of 4.8.3 changes yet. Fixtures are re-read and every phase that
   moves is checked one by one; the owner's flight gives the four starts above; the count of burns
   with an unknown side, before and after, is printed over all fixtures and kept in the PR.
2. The rules of 4.8.3 (ii), (i), (iii), (iv) and the names of 4.8.4, each with its 4.8.5 cases;
   the Rendezvous read back from the dock (4.5); the predicted tail as the line's end (4.9
   conclusion 5); fixtures re-pinned and Appendix A re-derived from them; the rewatch jump lane
   MRW-6 flown again, because its jump targets move.
3. The measured tier (4.8.1): the solver's move, `MeasuredOrbit`, `BodyFacts.RotationPeriod`, the
   accuracy gate first, then the tier in `FindElements` with the margins, the hover wording.

After these three: the Recordings table section headers (4.9), then the map and Tracking Station
lines by section (4.10), then split rule version 4 (4.9 conclusion 3), each as its own change.

Order as run (2026-12-03): after the owner's "can we parallelize more?" the table headers were
built beside step 2 instead of after step 3. They are derived at draw time from the Profile's plan
and stored nowhere, so a header shows the section edges of whichever steps the build holds and
sharpens by itself as steps 2 and 3 land; nothing in them needs rebuilding.

### 4.9 Recordings, the optimizer, the finalizer and the Profile (measured 2026-12-03)

Owner guidance (2026-12-03): each Recordings table entry stays ONE individual recording (a chain
link, the result of the optimizer and finalizer passes); grouping those rows the way the Profile
groups its sections is wanted; and the pieces the optimizer and the finalizer make should be good
building blocks for the Profile sections: "they should all work in harmony".

Measured, not argued. A scratch probe built the Profile the way the window does for all 80 committed
fixtures with trees plus the owner's Minmus III flight (151 vessel lines, 398 phase edges, 389
burns) and joined every phase edge with every recording boundary of its line at a 2 s tolerance,
twice: on the committed rows, and after forcing split rule version 3 on every row and running the
optimization pass.

| | phase edges on a row boundary | row boundaries on a phase edge |
|---|---|---|
| committed rows (what players have) | 102 of 398 (26 %) | 96 of 138 (70 %) |
| every row under version 3 | 215 of 398 (54 %) | 209 of 258 (81 %) |

The Profile itself does not move when rows are re-cut (398 edges and 389 burns in both passes; the
row-independence rule of 4.1 holds on real data).

Where the two still differ under version 3:

- Edges inside a row, by design (136 of 183, plus about half of the 28 below): the launch (87:
  the pad time is never cut off its ascent, optimizer rule 5b), and departures and captures inside
  a transfer row (49: a transfer between two children of one body, or between planets, stays ONE
  recording because re-aim needs the parking orbit, the coast and the arrival together; cutting it
  broke re-aim on 16 fixture trees).
- Edges inside a row, no rule (16): rendezvous phasing and approach (8), and edges inside an
  atmosphere pass, which version 2 never cuts (8).
- Edges inside a `space` row (28): about half are whole sibling or interplanetary transfers again
  (by design); the other half, with the owner's late Transfer edge, are DEFECTS: the three blind
  spots below, the same evidence gap as 4.8 seen from the optimizer.
- Row boundaries inside a section (49): the atmosphere exit of a suborbital hop or a plane flight
  (27; versions 1 and 2 cut where the Profile sees one hop or one flight), tree structure (11: a
  dock or undock on the line, by design) and 11 single cases where a burn cut and its Profile edge
  disagree about which side of a short burn the edge is (`circularization|transfer`,
  `transfer|approach`, `approach|circularization` and the like).

The three blind spots, each on real data:

- B1, firings a few seconds apart. Burn runs merge only across gaps up to 10 s
  (`BurnMergeGapSeconds`, one constant, both tools). On the owner's flight the departure is two
  firings 15.4 s apart and the deorbit four firings 17.4, 10.9 and 10.2 s apart; the physics coast
  between holds no checkpoint, so neither tool has an orbit there, neither names the burns and
  neither cuts. 68 of the 389 burns have an unknown side. Fixed for the Profile by 4.8.2 (4.8.1
  covers what grouping leaves).
- B2, a terminal orbit older than the last burn. 15 recordings that end Orbiting store a
  hyperbolic terminal orbit dated BEFORE their capture burn (ike-orbit: `tOrbEcc = 1.138`,
  `tOrbEpoch = 9180825.03`, the epoch of the last on-rails checkpoint; capture burn at 9181418).
  The optimizer reads it with no date check (capture: leaving to leaving, no cut). The analyzer
  refuses it (4.3) and falls back to a held altitude; on laythe-orbit that fails too and the line
  ends inside `Transfer` although the ship is orbiting Laythe. The measured tier covers the read
  side where the last coast is long enough and near enough to its body (4.8.1); the stamp is a
  recorder defect of its own (todo TERMINAL-ORBIT-OLDER-THAN-LAST-BURN).
- B3, the optimizer's walk back from an SOI change stops at a 10 s physics coast with no elements
  and never sees the departure to a moon as leaving (ike, gilly, laythe-orbit). The analyzer names
  the same burn correctly because its walk accepts a burn as the next item and drops sub-0.5 s
  ticks, which the optimizer judges as burns.

The finalizer. It adds predicted orbit segments (to `Recording.OrbitSegments` only, never to a
section's checkpoints), a `Predicted` atmosphere section for a predicted descent, the end UT and the
terminal data. In the fixtures its content sits only in the LAST piece of a line (7 pieces), never
fills a whole piece and never overlaps a later one: as a building block it is sound. The Profile is
blind inside it: it skips predicted sections and segments by rule (4.3, flown facts only), yet its
last phase runs to the predicted end, so refly-a's dropped stage reads one `Suborbital flight` of
2,315 s whose last 1,270 s are the predicted coast, entry and crash, with no `Reentry` edge (todo
PROFILE-PREDICTED-TAIL-BLIND). Built in step 2 (conclusion 5 below).

The burn logic is written twice and the copies differ: burn timing (the optimizer cuts on a section
boundary, the analyzer times from engine events, so every burn cut sits 1.0 s from its Profile
edge), the RCS-tap filter (analyzer only), the terminal-orbit date check (analyzer only), the
encounter walk (B3), the low band as a floor exit (analyzer only), and the 120 s pass constant (two
literals).

Conclusions, which the rest of the design follows:

1. The pieces ARE usable building blocks: under the current rules four row boundaries in five are
   section edges, and almost every by-design difference is a row that covers a RUN of whole
   sections. Of the 49 row boundaries that fall inside a section, 27 are the hop and flight cuts
   of the old rules, 11 are tree structure and 11 are single burn-side disagreements; none is a
   pattern that makes rows unusable under sections.
2. The misses that are not by design all come from orbit evidence, not from the rules. So the
   repair is one shared flight-facts layer in the Recording module that both tools read: burn runs
   with the tap filter, maneuvers (4.8.2), orbit evidence with its tiers (stored, measured 4.8.1,
   structural) and the terminal-orbit date check, the revolution and reaches facts and the
   encounter walk (4.8.3). The analyzer reads it with hindsight. A split rule reads only its causal
   part: 4.2 stands, a cut must not move when the flight's future is flown again. The layer WRAPS
   or copies the members versions 1 to 3 call today (`IsBurnSection`, `ExtendBurnRun`,
   `BurnMergeGapSeconds`, `BurnCorrectionRelSma`, `FindCoastElements`, `OrbitAlreadyReaches`); it
   never edits them, because an edit re-cuts version-3 rows on the next cold load.
3. Split rule versions 1 to 3 are frozen and keep their own code byte for byte (owner ruling Q5: a
   rule change never re-cuts an old flight). Rows gain the shared evidence only through a NEW
   version 4, for flights committed after it ships. Version 4 keeps every by-design exception
   above (pad time, whole sibling and interplanetary transfers, no cut inside a pass). Owner's go
   given 2026-12-03 (decision card, S5 in section 14): built after the 4.8 steps and the table
   headers, with its own design section and review first. Its principle: a row is cut when the
   flight is committed and may not move when the future after it is flown again (4.2), so
   version 4 cannot read back from the end. It cuts on causal evidence at every maneuver that
   COULD be a section edge (the orbit kind changes across it), and the Profile, reading back from
   the end, says which cuts are edges. A cut inside a section costs nothing (two rows under one
   header); an edge with no cut is the only miss. The version-4 design measures itself by that:
   the share of phase edges of each kind that have a candidate cut. Built, current since
   2026-12-06: `docs/dev/design-split-rule-v4.md`.
4. The Recordings table groups rows by section without touching a row (below), for old flights
   too. Owner's go given on the same card: built after the 4.8 steps, before version 4.
5. The predicted tail should be read by the Profile as what it is: phases from the predicted conic
   and the terminal state, marked predicted in the hover, never mixed into flown facts (todo
   PROFILE-PREDICTED-TAIL-BLIND). It moves into 4.8 step 2, because 4.8.3 (iii) reads the
   Descent back from the line's end: a dropped stage whose recording stops mid-fall has its end
   only in the finalizer's prediction.
   As built (step 2, `MissionPhaseAnalyzer.AppendPredictedTail`): past the last flown section the
   analyzer appends the last piece's `Predicted` sections and its predicted conics, clipped to
   start at the flown end and to end at the piece's end, as spans marked predicted. On a line that
   ends on the ground (Destroyed, Landed, Splashed) a conic is a coast down to its first
   descending crossing of the atmosphere top (the conic's own radius, so no frame enters) and an
   atmosphere span from there to its end; on any other ending it stays one coast, so a stable
   prediction that dips into the air is no pass. On an airless body a ground ending whose conic
   has its periapsis under the surface makes the last coast falling (structural tier). Nothing
   flown is read from the prediction: its elements stay out of the stored tier (no orbit numbers,
   no delta-v estimate), its altitudes are not a phase's numbers, and an engine still lit when the
   recording stopped burns to the flown end only. `PhasePlan.PredictedFromUT` is the flown end;
   each phase carries how much of its end is predicted (`PredictedSeconds`) and each event at or
   after the flown end `Predicted`; the hover adds "Predicted: the recording stopped before this;
   read from the orbit predicted then." for a wholly predicted span or event and "The last <time>
   is predicted: ..." for a partly predicted span. refly-a's dropped stage reads its flown hop and
   a predicted `Reentry` from the predicted entry to the crash.

Grouping rows by section (owner's go 2026-12-03, built the same day, as built below). Inside one
vessel's block of the Recordings table (`DrawChainBlock`: a header, then one row per recording), section headers go
between the block header and the rows. A table block is not exactly a Profile line: blocks key on
the tree and vessel pid or on the chain, while a Profile line follows `VesselIdentity` (across a
dock the merged leg carries the partner's pid, and an undock re-pids, 4.5). So the headers are
looked up per RECORDING: each row takes the phases of the Profile line that contains its recording
id, over the row's own UT range. A group boundary is an instant that is BOTH a phase edge and a
row boundary (2 s tolerance, because of the 1.0 s offset above). It is the coarsest cutting the two
agree on, never the union of their boundaries: no row is ever split, and no header is repeated
inside a row. Every group then holds one or more whole rows and one or more whole sections:

- one section, one row: the header is the section's name (`Minmus orbit`);
- one section, several rows: the same header over those rows (a hop cut at the atmosphere);
- several sections, one row: a combined header, first to last (`Kerbin orbit - Transfer to
  Minmus`), which is honest about a row the rules keep whole or an old flight cut late.

Rows, their order, their columns and every row action stay as they are; the headers are derived at
draw time from `MissionProfileBuilder`'s plan for that line and stored nowhere. The owner's flight
would read: `Ascent`, `Circularization`, `Kerbin orbit - Transfer to Minmus` (one old row),
`Minmus orbit`, `Descent`, `On the surface`.

As built (2026-12-03). The lookup is `Missions/RecordingSections.cs`, pure and Unity-free. Per
committed TREE it builds the Profile's own lines and plans with the whole tree as the mission (no
mission, so no include set and no excluded span: the table lists every recording and the map draws
every committed recording, so a mission's checkboxes never move a header), through
`MissionProfileBuilder.BuildAnalyzedLines` (the first half of `BuildProfile`), over the
ERS-effective recording ids the Profile window uses (`StructureListWindowUI.BuildSectionRequest`).
`RecordingSectionCache.ForRecording(treeId, recordingId)` returns a `RecordingSectionSlice`, never
null: its `Line` (`RecordingSectionLine`: the line id and EVERY section of the whole vessel line,
shared by all its pieces, for a consumer that draws a whole line) and its own `Sections` (those
covering the recording's UT range); or a none answer whose `NoneReason` says why (`not-on-a-line`
for debris and ids no line holds, `partner-leg`, `collapsed-to-event`, `merged-into-another-line`,
`hidden-line`, `no-plan`, `line-has-no-section`, `tree-not-committed`, `build-failed`). A
`RecordingSection` carries its line id, index, start and end UT, the Profile window's label
(`ProfileLabels.PhaseLabel`), kind, body and target body; a Prelaunch phase folds into the section
after it, as the window folds it into Launch (a rover's drive off its launch site is a Surface stay,
3.1, and so its own section). A recording that is a piece of several drawn lines (a
docked leg) reads the line whose pieces share its vessel pid most. A tree is built on its first
question after an invalidation and every later question is a dictionary read; every tree is
dropped together when the key moves: `RecordingStore.StateVersion`, the supersede version
(`EffectiveState.CurrentSupersedeStateVersion`) and `DisplayNames.Version` (a vessel or mission
rename moves no StateVersion, and labels carry partner names). A section covers a row when it
overlaps it by more than the 2 s tolerance or by more than half its own length, so a section that
pokes up to 2 s past a row boundary does not join the next row's header (strictly more, so an edge
exactly 2 s off a row boundary, which the grouping counts as on it, never also puts that section
under both headers); a row no longer than the tolerance takes the section its middle sits in.

The grouping is `Missions/RecordingSectionGrouping.cs`, pure: rows are cut in time order, a row
with no sections or of another line always closes the group, and two rows of one line part only
where a phase edge lies within 2 s of their boundary. A row is judged against the open group's
row that reaches furthest in time, never merely the row before it, so a row wholly inside another
does not move the boundary the next row meets. Rows that meet or leave a gap have one boundary,
the span between them; rows that overlap (two recordings of one line flown at once, as in
`interbody-route-recorded`) have the second's start, and the first's end only when it ends inside
the second. A combined header lists the group's sections first to last with adjacent equal
labels read once. Headers are drawn only when the drawn order keeps every group together: the
default launch-time sort, either direction; a sort by name or duration that would put one group's
rows apart shows no headers (`order-splits-a-group`), because a header must never repeat over its
own rows. In the table (`UI/RecordingsTableUI.SectionHeaders.cs`) a header is one row in the
table's row style: blank Enable and # cells, then the header in the Name column, bold, no tooltip
and no control. It is drawn inside a chain or grouped block between the block header and the rows,
and in a mission folder over the launched vessel's flattened rows (the folder absorbs that vessel's
block, so the folder row is its block header). The header takes the level its rows had (their
indent) and the rows of its group move one tree level in, under it; a row
whose group has no drawn header (no sections, another line, or headers not shown for that block)
keeps its place. Without that step a header sat at its rows' own level and nothing closed the last
one, so the folder's later children (another vessel's row, the `Debris (N)` group, `STASH (N)`) and
a section-less row closing a group read as part of the last header. The Recordings tab draws no
tree connectors (owner request 2026-12-04): a level is its indent alone, 14 px per level as in the
Profile window, folder names bold, leaf names regular, section headers bold; every row is one
default-size button high, with no vertical margins on its cells. A header is
drawn only before a drawn row of its group, so a group whose rows are all hidden shows no header.
One pure helper (`PlanSectionLayout`) makes that decision for the mission folder and both block
kinds. A block's grouping is cached by block key and its drawn member order, dropped with the lookup's key,
and each rebuild logs one Verbose line `Recordings section headers rebuilt: block=... rows=N
groups=N headers=N shown=true|false reason=... [header xN | ...]` (tag `UI`); the lookup logs one
`Recording sections built: tree=...` line per tree build (tag `Profile`). Nothing is written to a
save.

### 4.10 Map and Tracking Station lines follow the sections (owner ruling 2026-12-03, built 2026-12-04)

Built in PRs #3021, #3025, #3031 and #3038 (status and the as-built rule:
`docs/dev/design-map-lines-by-section.md`). The text below is the ruling and the design as
written before the build.

Measured the same day (the comparison lives outside the repo; its points are restated here). The
map and the Tracking Station draw a ghost's path in pieces that follow how the flight was RECORDED:
a stock orbit arc for every stretch spent on rails, a traced line for every stretch flown in
physics (and for a conic whose periapsis is below the surface), a hard break at a change of body
and at a row cut. What is on screen at one moment is the piece the ghost is on plus the traced
lines after it, stopping before the next new orbit, a change of body or a full-loop ellipse (the
preview ruling of 2026-12-01, `ResolveDrawStopUT`); a piece the ghost has passed hides. So a
transfer burn is drawn with the parking orbit before it, the transfer arc appears only once the
ghost is on it, and a traced line starts where time warp was left, a few seconds before its burn.

Owner ruling (20:51 local, then the card "One Profile section at a time"): "from launch to after
circularization burn.. thats one renderable trajectory; then comes first orbit + burn to change
orbit; then comes new orbit; then when we get to the start of the transfer burn.. we have all the
trajectory up to SOI exit; then in Minmus SOI we have the trajectory up to when we have an ellipse
orbit (at the end of the capture burn)". The map groups by Profile section, and cuts a section
further only where a map line needs it:

- at a change of body, because every drawn piece lives in one body's frame (a Transfer is one group
  per SOI);
- inside an orbit section, where a maneuver changes the orbit: the orbit and the maneuver that
  ends it are one group, the changed orbit is the next.

The edges are the Profile's own (4.8.2): a maneuver that leaves an orbit opens its group at its
first burn's start, a maneuver that arrives in an orbit closes its group at its last burn's end.
A group is one continuous line ("each group is one clean line the map can draw whole"; his answer:
"right") and nothing of the next group is drawn. Of the group, only the part AHEAD of the ghost is
drawn (21:55 local: "do you think we should hide segments where the ghost passed, so its cleaner? I
tend to say yes.. people care about where the ghost is going, not where it has been"; agreed and
stated back with one exception): a path that goes somewhere (the climb, a transfer, a flyby, a
descent) starts at the ghost and shrinks as it flies; an orbit the ghost stays in keeps its full
ellipse, as stock draws every ship (the owner on the exception: "absolutely"). An orbit-change
maneuver (orbit to orbit) belongs to the orbit before it and is drawn ahead on it. A maneuver that
ends in a fall or a departure (deorbit, transfer, escape, injection) belongs to the group after it
and is not drawn on the orbit. Every stay with known bound elements keeps its full ellipse,
whatever its length. This replaces one clause of
the 2026-12-01 preview ruling: a transfer or escape arc is drawn from the start of its own
departure maneuver, because the two are one group; "never a future orbit" still holds between
groups.

What does not move: which ghosts get a stock map vessel and a Tracking Station entry
(`IsTerminalStateEligibleForMapPresence`), the debris rule, dock and undock edges, the
below-surface rule for a conic, loops and re-aimed arrivals (their units keep their own rules until
looked at separately). No new line, colour or marker: only where existing lines start and stop.

Build (after the Recordings table headers, with its own short design and a clean review, because
`GhostTrajectoryPolylineRenderer`'s draw window is guarded by lanes): the recording-to-sections
lookup of 4.9 is one shared pure function in the Missions module (built with the table headers:
`RecordingSectionCache.ForRecording`, whose slice carries the whole line's sections and a none
reason; the map adds its own fields, per section its maneuvers, SOI changes and an is-stay flag,
per line a usable / fallback reason, to those types when it is built), the table and the map both read
it, and the map's draw window becomes the current group's span in place of the head-to-next-orbit
span. The Profile follows one mission's chosen vessels and the map draws every committed recording,
so the lookup is per recording (as for the table) and a recording no mission plan covers keeps
today's window. Old flights follow too: groups are computed when drawn, nothing is stored. Drawing
an open arc from the ghost forward (the owner's example: a ghost between Kerbin and Minmus on one
on-rails coast) needs no new line: `GhostOrbitArcPatch` already clips the stock orbit line to the
segment's start and end by eccentric anomaly, so for an open piece (falling or leaving) the clip's
start becomes the later of the segment start and the ghost's own time; a bound stay keeps the full
ellipse whatever its span, and a span of a full period or more keeps it too.

The map-side design (groups, draw window, checks, lanes, build order) is
`docs/dev/design-map-lines-by-section.md`.

## 5. Vessel lines

Lines are built on the model the Missions tab already uses, so the Profile's lines agree with the
tab's vessel rows and include keys, and no second "same vessel" rule exists. The line builder
starts from `MissionVesselRowBuilder.Build` (one row per physical vessel / EVA kerbal, depth =
separation lineage, own-side undocks, docked partner rows and the interval keys already resolved)
rather than a second walker, and a fixture test pins that the Profile's line set equals the tab's
vessel-row set on every committed mission fixture (Missions-tree analysis 2026-11-22). Underneath,
that builder uses:

- `MissionStructure` (`MissionStructureBuilder.Build(tree)`, the controlled-leg graph), the through
  line from `MissionThroughLineBuilder.ContinuationSuccessor` (it follows `IsBranchContinuation`, the
  recorder's child order), and `VesselIdentity.Resolve` with the link rows and `partnerLegIds` from
  `MissionVesselNaming` (whose legs are a partner's, not ours). The UI asks for these the way the
  Log does (`GetMissionView` returns `(MissionStructure, MissionThroughLineView)`).
- A line is one identity component in time order: chain pieces (the next piece is the next HIGHER
  `ChainIndex` of the chain branch, holes tolerated), continuations past branch points
  (`ParentContinues` and its inference), switch continuations, and the dock / undock handling of 4.5.
- Re-Fly: the UI computes the effective recording id set where ERS reads are allowed and passes it
  in, with the supersede rows (TIP -> fork). The line builder bridges HEAD to the fork through those
  rows and puts a `Flown again from here` event at the rewind UT. `EffectiveState.WalkSlotVessel` is
  not a line source (it stops at dock, undock and breakups and does not follow supersede,
  `EffectiveState.cs:1359-1398`). The Missions module never calls `ComputeERS` itself
  (`ParsekScenario.Instance` would be a headless leak).
- During an active Re-Fly session, ERS hides the re-flown subtree (`SessionSuppressedSubtree`,
  `EffectiveState.cs:21`), while the Log reads the raw tree and still shows it. The Profile follows
  the Log during the session (the committed attempt) and shows only the flown-again path after the
  merge (owner decision 2026-11-22), so the id set the UI passes ignores the session suppression.
- Include set: per INTERVAL and non-cascading, exactly the Missions contract
  (`MissionVesselRows.cs:25`, `MissionIntervalSelection.cs:14`): an excluded interval removes the
  events inside it and clips the phases that overlap it (the clipped phase's hover says so); a phase
  entirely inside excluded intervals is dropped; a line with nothing left is dropped. A child line is
  not dropped because its parent's interval is.
- A line's recordings are the legs its row's composition run walked (`MissionCompositionNode.RunLegIds`)
  that the row's own intervals overlap. A Dock / Board merged piece belongs to the run that reached it
  first, so the other parent's line ends at the merge (a kerbal's line with a `Boarded` anchor, a
  docked-in ship's line at its dock) even though its last recording can run on past the branch
  point (lanes MRW-7 / MRW-12, todo PROFILE-PERSON-LINE-TAKES-BOARDED-VESSEL: a recording made before
  todo BOARD-POINT-AT-STALE-SAMPLE put the Board / Dock point at the boarding kerbal's last sample,
  seconds before he boarded; a new merge point sits at the board itself).
  The line that reached it first continues through the merge, as its Missions row does: usually the
  boarded or docked-to vessel's, and the kerbal's own when his run is walked before that vessel's (one
  `Profile line stops at a merge:` Verbose line per piece left, and `mergedPiecesLeft=` on the build
  summary).
- Debris lines are dropped (they appear as Stage separation counts). Cross-tree partners (the tab's
  `Docked partner` rows) are named, never expanded: their own mission has its own Profile.

`ReaimClassifier` moving to this line model (todo REAIM-CLASSIFIER-FRAGILE-TO-MEMBER-SPLITS) is a
later change.

## 6. Window behaviour

- Build: on open, and on a Layout event when the change signature moves: `RecordingStore.StateVersion`,
  the ERS cache key (store + supersede version), `DisplayNames.Version`, the mission's name and include
  set (the Log's `ComputeChangeSignature` plus the ERS term). Never per frame. A rebuild logs
  `Profile window rebuilt on change: ... rows=a->b`.
- Cache: none; a rebuild re-analyses. The planned per-line `PhasePlan` cache (key: ordered piece ids
  plus `StateVersion`) is dropped (2026-11-24): the analyzer reads section endpoints and part events,
  never trajectory points, and the six GUI-4 flights measured 0.4 ms for a repeat build (25 to 28 ms
  for the first). That key was also wrong: the analyzer reads the line's `ExcludedSpans`, so an
  include toggle would have served a stale plan. Unmeasured on a large career: `BuildProfileRequest`
  (structure, launch index, ELS career sums), which such a cache would not have covered.
- A target tree that no longer exists closes the window with an Info line (the Route History's
  deleted-route rule). A scene change closes it (2.2).
- Loops, clones and supply routes: the Profile describes the recorded flight once and says
  nothing about its loop.
- Basic and Advanced: the same window and columns.

### 6.1 The rewatch's row action (2026-12-02, owner rulings 2026-12-01)

An extension of the owner-ruled window, not a new surface: during a Mission Rewatch of THIS
window's mission (and only then) the window gains a first column headed `Warp to...` with one button cell per row (the
skin's default button height, like the Missions window's buttons; owner 2026-12-02 20:43Z), and
the rewatch's F key opens and closes the window on the rewatched mission (owner, 2026-12-01: "maybe
F should open the profile window so the player can choose what to fast forward to"; "F is good").
A row ahead of the clock carries a `>>>` button, which warps there through a real time warp and arrives 5 s
before the row's moment (30 s before a touchdown, splashdown or dock); the running warp's row
carries `1x` (stop: the warp drops to 1x; owner 2026-12-10, centred in the button); rows behind the clock carry a greyed `>>>` ("Already passed. Time only moves
forward in a rewatch"); the row the mission is at now (the deepest moment of the watched line whose cell has greyed:
a phase, a sub-phase, an event or a single burn, or the closed group holding it; owner 2026-12-13) is drawn bold in the house green
(`StatusColorKind.Green`; every main phase is bold, so bold alone would not mark it); while the rewatch enters or
ends, and while it counts down to the next mission ship (design-mission-rewatch.md 14), every cell is greyed
("Not available now"). The warp's slowdown into the arrival steps down the warp ladder one rung at a time, each
eased and held about 1 s, silently (owner 2026-12-03). Summary rows, the End row, clipped spans, instants
after a line's end and other missions' docks have no cell. A quiet placed part's row (section 3,
R1) is the kerbal's row, so its jump watches the kerbal, never the part; when the camera watches
the part itself (`[` / `]` can land on it while it is flying), its line draws no row, so the current
mark falls back to that Part placed row (`MissionProfileRow.FoldedLineId`, read by
`RewatchJumpRows.FindCurrentRowKey`); a kerbal line whose lone
`EVA` or `On the surface (EVA)` phase row is left out (R3) marks its header as the current row
until one of its events has passed. Since R4 the EVA moment is the kerbal's folded header row: its
jump watches the kerbal (as the header's always did), and while the camera watches the ship the
mark stays on the ship's phase, since the ship's line no longer has an EVA event row. At the Space Center, in a normal flight
or watch, and in a rewatch of another mission the window is exactly as sections 2 to 6 describe.
The rules are pure (`Missions/RewatchJumpRows.cs`), the press goes to the rewatch session through
`RewatchHooks` and runs from its next Update; the warp itself is `docs/dev/design-mission-rewatch.md`
section 13. In the visit the window also draws with the Parsek main window closed, since F opened
it. A start at a row from the Space Center ("Rewatch from this moment") is the owner's next step,
not built.

## 7. Seams for automation and the gallery

- `UiAction op=target window=profile mission=<id>` opens it on a mission and reports the row count
  (the Log's `op=target` contract, `StepCountForTesting`).
- A gallery state `profile-mun-return` built from the real model types fed through the real analyzer
  over a synthetic recording (`UI/Gallery/`, no store reads), plus `profile-empty`.
- The GUI census lanes (GUI-1 / GUI-2) photograph it opened on their densest mission; the window is
  added to the seam's window table, `TestCommandUiAction.cs` vocabulary and `hlib` (the
  `GuiCensusSeamVerbTests` byte-equality cells move in the same commit).
- The GUI mirror (`harness/tools/gui_mirror.py`, `docs/dev/design-gui-mirror.md`) is updated in P1b
  (owner request 2026-11-22): `LAYOUT_EPOCHS` gets a `profile` entry and a new `missions` instant (the
  button column changes), the census lanes are re-flown so the mirror shows the Missions tab with the
  new buttons (Basic and Advanced) and the Profile window opened on a mission, the gallery states
  `profile-mun-return` / `profile-empty` are photographed as mocked captures, and the page is rebuilt
  from that census. The screenshots and the rebuilt page are sent to the owner with the P1b PR.

## 8. Derived versus stored

Apart from the delta-v snapshots (8.1), everything is derived at view time from data already committed: sections, checkpoints, part
events, branch points, terminal state and orbit, launch site, biomes, names, and the few point reads
listed in 4.3. No format bump, no ledger row, nothing the replay reads.
The collapse state is window memory only.

Not built (P2 is closed, owner ruling 2026-12-16). The plan was: one trajectory sidecar format bump adding an extensible
per-section extension block (raw osculating Pe / Ap / inc / ecc and the stock patch-end transition at
space-section open and close; delta-v expended and mass per powered section), with the upgrade step
and a new `FormatGolden` folder per `docs/dev/design-save-format-policy.md`. That is a separate design
and PR; the Profile was to read the stamps when present and fall back to 4.6 when not.

Cost: sections, checkpoints, part events and a handful of points per section. A 6-hour Mun flight is
about 60 sections and 300 part events: microseconds, once per build.

### 8.1 Recorded delta-v (owner decision 2026-11-22)

Owner: "we should record how much delta-V the vessel and stages had at every step (launch, before
burn, after burn etc.) and use the real figures provided by the game". So the recorder stores the
game's own delta-v readout (the stock Delta-V app, `Vessel.VesselDeltaV`) as snapshots:

- When: at recording start (prelaunch, or the first frame of a continuation, which names the split,
  merge, switch or resume that started it), at each burn start and end (the recorder's own
  any-engine-thrusting edge, read from the engine set its ignite / shutdown polling keeps; the
  Profile groups these edges into burns by the definition of 4.3), at each staging
  (`onStageActivate`), at each separation, dock, undock, EVA and board (the focused child's start),
  and at the recording's end. Event-driven, a few dozen per flight, never per frame (the recording
  design principle). The game recomputes delta-v a few frames after a change, and after a vessel
  event only once `GameSettings.DELTAV_VESSEL_EVENT_DELAY_SECS` (of `Time.time`) has passed, so a
  snapshot that describes the vessel AFTER an event waits that delay plus 0.25 s and then for
  `VesselDeltaV.IsReady` with no simulation running before it reads (members checked with
  `ilspycmd`: `TotalDeltaVVac`, `TotalDeltaVASL`, `TotalDeltaVActual`, `SimulationRunning`,
  `OperatingStageInfo` of `DeltaVStageInfo` with `stage`, `deltaVinVac`, `stageBurnTime`), records
  the UT it was taken, and is written as unknown 3 s after that wait. The recorder also keeps its
  LAST READY READING of the focused vessel (the totals and stages, re-read on every physics tick on
  which stock is ready; one reading in memory, nothing stored per frame). A snapshot that describes
  the vessel BEFORE an event is written from it at once when it is at most 1 s of game time older
  than the event (`DeltaVSnapshotTracker.CachedReadingMaxAgeSeconds`), stamped with the reading's
  own UT and logged `source=cached age=Ns`. The bound bridges the few ticks while stock's simulation
  runs (the reading is normally one tick old) and stays under stock's event delay, so a reading from
  before an EARLIER event whose figures are still pending is refused; past it nothing is written.
  Three reads use it: a staging writes a `PreStaging` snapshot from it (only from it: without a
  recent reading, or while an earlier staging's settled read is still pending, none is written)
  next to the settled `Staging` read about 1.25 s later, so a staging drop is the pair's difference
  and never the fuel burned since an older snapshot (review finding 2026-11-22: DV-1's run
  `2026-11-22_1918` staged at UT 49.36, wrote its Staging read at 50.62, and the snapshot before it
  was the Start at 36.54); a burn start is written from the reading of the tick before ignition, and
  waits for the first ready tick only when no recent reading exists; the end reads live and falls
  back to the kept reading when stock is not ready at the stop tick (the chain-boundary stop right
  after a staging read Unknown in that run). A fresh recording start, which follows no vessel
  event, reads on the first ready tick (a launch ignites in the same second, and a settled read
  would describe the vessel after that burn: DV-1's first flight read Start 0.8 s after the first
  burn start); a burn start that arrives while a burn end is still
  pending withdraws that end and files nothing (a throttle flicker, not a new burn: DV-1's first
  flight wrote four burn starts inside one second at MechJeb's cut-off); the end reads at once (there is no later frame) and takes the last computed figures without the
  `FlightGlobals.ready` gate, because stock clears that flag in `FlightGlobals.OnSceneChange` on the
  same `onGameSceneLoadRequested` that stops the recorder at scene exit (review finding, 2026-11-22). A request of a kind already pending keeps the
  first. `GameSettings.DELTAV_CALCULATIONS_ENABLED` off means no snapshots. As built (P1a): an end
  written at a chain-boundary stop that resumes as a false alarm (a debris-only split) is removed
  again, and requests still pending at that stop complete after the resume; a vessel switch or the
  move to the background recorder ends the focused span with no end snapshot (stock has no figures
  for a vessel the player is not flying; the switch back starts a new span); at most 400 snapshots per
  recording (one Warn when reached). End marks a stop, not the recording's last snapshot: a resumed
  committed recording keeps its earlier End and adds a Resume after it. The boring-tail trim moves
  snapshots past the new end onto it (no burn happens in a trimmed tail) instead of dropping the End.
  Code: `Recording/DeltaVSnapshot*.cs`,
  `Recording/FlightRecorder.DeltaV.cs`.
- What: UT, the trigger kind, total vacuum delta-v, total delta-v at the current pressure, and per
  stage the stage number with its vacuum delta-v (and burn time). Vacuum figures drive Spent and Left,
  because the at-pressure figure changes with altitude while no fuel is spent; the at-pressure total
  is stored and nothing shows it.
- Which vessels: every recorded vessel the game computes delta-v for (owner decision). Decompiled
  fact (KSP 1.12.5, `VesselDeltaV.FixedUpdate`): the stock calculation returns early unless the vessel
  is `FlightGlobals.ActiveVessel`, loaded and `FlightGlobals.ready`, so in practice only the vessel
  the player is flying has figures. The focused recorder (`FlightRecorder`) takes the snapshots; a
  background-recorded vessel takes none until the player switches to it (its switch continuation is
  then focused). Debris and EVA kerbals record none. A separated probe flown later gets real figures
  for the part flown; its first span shows the estimate or `-`.
- Spent and Left: Left is the snapshot after an element; a burn's Spent is the vacuum left before
  minus after, less the drops of the stagings between the two reads; a staging that drops fuel
  lowers Left without anything being spent, and the `Stage separation` row shows that drop in its
  hover. A drop is the `PreStaging` read minus the `Staging` read after it (every pair of a batched
  row summed); it still holds the fuel burned in the second or two between them. A staging with no
  complete pair (flights recorded before the pre-staging read, an Unknown or late settled read, a
  separation fired outside staging) has an unknown drop, and every Spent across it is unknown (`-`,
  gap `delta-v unknown (no reading just before a staging)`) rather than a split of the fall in Left
  between burned and dropped fuel; a burn then falls back to the estimate of 4.6. A total is never
  the sum of the readable parts alone: a phase with an engine burn whose Spent is unknown (or an
  ascent, a flight or a suborbital hop that fired an engine and has no reading at one of its ends)
  is `-`, and so is the vessel's total. Estimates are not added into either. A phase that fired no
  engine spent nothing: its cell stays empty and it never makes the total unknown (RCS alone counts
  as no engine, because the game's figures leave RCS out). The stock Delta-V app can be switched off in
  the game settings; then no figures exist and the Profile falls back to the estimate of 4.6.
  The game reads 0 for a ship whose current-stage engine is switched off, tanks full or not
  (`DeltaVStageInfo` skips an engine that is not ignited). The Profile puts such readings right when
  it is built and never in the recording (`DeltaVSnapshotList.WithoutEngineOffZeros`): a 0 with no
  burn, staging, separation, dock, undock, EVA, board or moved part since the last reading takes that
  reading's figures; a 0 that starts a new stretch and is followed by a higher reading with no such
  event between them is unknown. A 0 read after a burn stays 0 (empty tanks). Known limit: a ship
  flown only with its engine off since its last dock or undock still shows 0.
  Known limit: an engine with two modes (the RAPIER) changes the game's vacuum figure when it
  switches mode, with no fuel used and no reading taken at the switch, so the change counts as Spent.
- Storage: an optional `DELTAV` child node of each recording's metadata node, one `SNAPSHOT` value
  line per snapshot (`ut,trigger,Ok,vacuum,seaLevel,actual,stage:vacuum:burnTime;...` or
  `ut,trigger,Unknown`, invariant culture). A new optional child node is ADDITIVE under
  `docs/dev/design-save-format-policy.md` (no format bump, no golden folder; older builds ignore it and
  drop it on their next save, which is acceptable for display data). It is small (a few dozen short
  lines per recording), which keeps the `.sfs` metadata light. Optimizer splits and merges carry the
  snapshots with the UT range they fall in (`SplitAtUT` copies each snapshot to the half that holds its
  UT; a merge concatenates), so rows stay independent of the profile.
- Old flights: no snapshots; the Profile uses the estimate (owner decision). Snapshots never change
  what is replayed: ghosts, spawns and the ledger do not read them.

This is the one part of the feature that changes what is recorded, so it lands first (phase P1a,
section 10): every flight flown after it ships carries real figures.

## 9. Logging

- `[UI]` Info: button click (tree, mission, name), window opened (tree, mission, lines, rows, title),
  rebuilt on change (rows before -> after), closed, closed for a deleted tree.
- `[Profile]` Verbose, one summary per build: `lines=N phases=N events=N burns=N dvEstimated=a/b
  inferred=N orbitUnknown=N unclassified=N reflown=N clippedByInclude=N` (batch counters), and since
  4.8.6 the maneuver and measured-orbit counts (10.3, 10.4), `mergedPiecesLeft=N` (section 5), and
  `quietParts=N lonePhasesDropped=N evaFolded=N breakups=N breakupLinesFolded=N` (section 3, R1, R3
  to R5), and
  `measureBurnPoints=N` (4.8.1: points left out of a measured coast only because they lie in a
  firing span) and `measureCutCoasts=N` (coasts with a firing inside, each side read apart).
- `[Profile]` Verbose per merged piece a line leaves to the run that reached it first (section 5):
  `Profile line stops at a merge: line= owner= piece= origin= pieceStart= rowEnd=`.
- `[Profile]` Verbose per line (bounded by the line count, under 20 in practice): line id, pieces,
  first and last UT, phase kinds in order with the rule that named each, gaps by reason, and the
  recorded Spent total (`spent=<m/s>`, `none`, or `unknown(<phases>)` naming what has the hole),
  and the bounces read as ground (`groundHops=N`, 4.3).
- `[Profile]` InfoRateLimited when a line has an `In space` phase, keyed by line id and reason.
- Recorder: one `[DeltaV]` Verbose line per snapshot (recording id, trigger, UT, vacuum total,
  stage count, ready or timed out) and one Info summary per recording at commit (snapshots, unknowns).
- Analyzer core: no logging (pure). The new `Profile` and `DeltaV` tags go into `scripts/arch/log_tags.json`
  (`python scripts/arch/logtags.py ... --write`) in the build PR.

## 10. Code layout and phases

| Piece | File | Module / layer |
|---|---|---|
| Phase analyzer, pure (stage 1 facts, strata, grouping) | `Recording/MissionPhaseAnalyzer.cs` (+ `.Facts.cs`, `.Passes.cs`, `.Burns.cs`, `.Grouping.cs`, `.Placement.cs`) | Recording / model |
| Element kinds and phase classes (F4's seed, no player words) | `Recording/ProfileElementKinds.cs` | Recording / model |
| Measured orbit, pure (4.8.1; solver `Trajectory/UvLambert.cs`, floor) | `Recording/MeasuredOrbit.cs` | Recording / model |
| Player labels for the kinds | `Missions/ProfileLabels.cs` | Missions / features |
| Line builder over `MissionStructure` + through line + `VesselIdentity` | `Missions/MissionProfileLines.cs` | Missions / features |
| Profile builder: lines + plans -> rows with depth, cells, hovers | `Missions/MissionProfileBuilder.cs` (+ `.Rows.cs`, `.Summary.cs`); row model `Missions/MissionProfileRows.cs` | Missions / features |
| Window | `UI/MissionProfileWindowUI.cs` (chrome shared with `StructureListWindowUI` through a small extracted helper, not a third mode of that class: the tree, carets and six columns would branch every draw method) | UI / presentation |
| Button | `UI/MissionsWindowUI.MissionRows.cs` | UI |
| Gallery builder | `UI/Gallery/GuiMock.Profile.cs` | UI |

The Missions code receives body facts, the effective id set, a date formatter and a part-title
resolver from the UI, so it adds no headless leak (`scripts/arch/headless_pins.toml`).

Phases (P1a and P1b are built; P2 and P3 are closed and P4 is dropped, owner ruling 2026-12-16):
- P1a (lands first): delta-v snapshots in the recorder and the `DELTAV` node (8.1), with its unit
  tests, the generator support and one harness lane that flies to orbit and checks the snapshots.
- P1b: analyzer, line builder, profile builder, window, buttons, tests, docs. Reads snapshots when
  present, the estimate otherwise.
- P2: F3 recorder orbit stamps (format bump): raw osculating elements and the stock patch-end
  transition per space section, so orbits after physics-range burns are stored rather than inferred,
  and a closest approach for the Rendezvous; F5 terminal state from the stamp.
- P3: the optimizer reads a CAUSAL boundary layer from the analyzer (no hindsight; truncation test),
  loopability and labels read the F4 table; ReaimClassifier uses the line model. A split-rule version
  bump, its own design.
- P4: the graphic profile (Apollo-style phase diagram) from the same `PhasePlan`.

### 10.1 As built: the P1b core (2026-11-22)

The pure core is built (todo MISSION-PROFILE-P1B): the analyzer, the line builder, the profile
builder and the row view model the window draws. The window, the buttons, the seam op, the gallery,
the census lanes and the mirror are not. The one seam the window calls is
`MissionProfileBuilder.BuildProfile(MissionProfileRequest)`: the request carries the mission, the
tree, the window's cached structure / through line / vessel rows / vessel names / partner legs (each
built the tab's way when absent), the ERS id set and the supersede rows, the body facts, the date
formatter, the part-title and merge-partner resolvers and the ELS career totals. It returns a
`MissionProfile` whose `Rows` are `MissionProfileRow`s (kind, depth, collapse key and parent key,
caret, the seven cells as strings, the hover sentence, and the flags `HasSpent`, `SpentIsEstimate`,
`IsInferred`, `IsClipped`, `IsReflown`, `HasDataGap`, `IsUnclassified`), the Summary row first.

Where the build reads the design differently, against the real fixtures:

- Files: the analyzer has a fifth partial, `.Placement.cs` (event placement, include clipping,
  totality, counts); the row model is `Missions/MissionProfileRows.cs`; the builder is split into
  `.Rows.cs` (cells) and `.Summary.cs` (hovers and the Summary block).
- The burn definition is shared by making `RecordingOptimizer.ExtendBurn` a wrapper over a new
  `ExtendBurnRun(IList<TrackSection>, int)` (and `IsBurnSection` internal), so the analyzer runs the
  same run builder over a whole line's sections. Burn times are engine times (ignite to last
  shutdown), so a burn row starts up to a second before its powered section.
- Held altitude (4.3): besides the 2 % for a quarter period, an altitude that holds within 0.1 % of
  its radius for two minutes is inferred bound and clear. mun-landing-recorded's capture coast holds
  140 km to 8 m for three minutes, a sixth of the quarter period the looser rule asks for.
- Periapsis raise (4.4) needs the last floor contact to be an atmosphere pass; otherwise bound
  in-air -> bound clear is the circularization of a launch whose ascent coast dips in the air.
- A line that starts in space on an orbit with Pe in the atmosphere reads by its energy: escaping is
  a Transfer, bound is an Orbit (it only dips in); an orbit that is truly falling and has no ascent or
  deorbit before it stays `In space` (logged).
- A launch destroyed in the air before reaching space is an Ascent with rule `aborted-ascent`
  ("reached N km"), not a Flight; a line that starts airborne with no space after it is a Flight.
- A surface stay under 10 s at a line's end folds into the phase before it (a recovery right after
  touchdown: A.1's Touchdown and Recovered sit in the Reentry).
- Rendezvous (4.5) starts at the first in-orbit burn of the orbit phase that ends with the dock; the
  partner's own start UT is not an input yet, so no partner-exists check.
- The Docked phase row stands for the dock instant (no separate `Docked:` event row at its start);
  the undock is its closing event, unless the joined ships had left the stay before it (4.5, since
  2026-12-29).
- Encounter wording: a burn reads `<Body> encounter, Pe N km` only when its own coast ends in that
  SOI; a burn that leaves the body for its parent reads `escape, Pe N km`; a coast whose encounter
  comes through later corrections reads its own Ap / Pe.
- The `Docked by another mission` event of 3.2 reads the request's `CommittedTrees` (null: none) and
  names the other tree's docking vessel; bdock-recorded's first mission shows the second mission's
  dock and undock after its End row.
- The tab and the Profile build their vessel rows through one entry,
  `MissionVesselRowBuilder.BuildForMission`; the fixture tests derive the tab's rows from the tab's
  own inputs and compare a full row signature, and a source gate pins both callers.
- Review fixes (2026-11-22): table 4.4's predicates are named methods (`MatchesCircularization`,
  ...) with the name as data (`BurnRule.Kind`, `NameFrom` only for departure and deorbit), so
  `BurnRules` is at complexity 16 instead of 54. A staging drop is read only from the
  `PreStaging` / `Staging` pair of 8.1 (`DeltaVSnapshotList.TryGetStagingDrop` over the batch's
  UT span; the stage batch anchor carries its last decouple as `EndUT`), and every Spent is the
  fall in Left between two reads less the paired drops between them (`SpentBetween`), unknown when
  a staging between them has no pair. An ascent firing carried into space starts its burn row at
  the exit (4.3), and the Ascent ends there when that burn circularizes or injects with no coast
  between (`CloseAscentAtBurn`). Known limit: with no snapshot at the atmosphere exit, the split of
  Spent between the Ascent and that burn is only as fine as the snapshots (the total is right).

Appendix A was hand-written before the build and is now derived from the built rows (re-derived
at step 2 of 4.8.6). How the built rows read the first hand tables: the event rows follow Q14
(Liftoff, Atmosphere exit and Atmosphere entry are rows; an event's Location is blank unless it
differs from its phase's or names a biome); stagings are rows (Q3), not folded into the Ascent
label; Duration uses KSP 6-hour days as 2.3 says; EVA lengths are floored (`1s`, not `2s`);
inclinations print on burn rows too; times floor about a second earlier than the hand values. The
estimates (11.1, stored-frame vectors) match the hand values within 2 % except A.1's first
Correction (~35 m/s against the hand ~14: the burn has a radial part). A.2's first Correction reads
`Ap 11,100 km, Pe -201 km` (the encounter belongs to the coast after the second Correction), and its
deorbit firing is a `Deorbit burn` (4.8.4, step 2; the hand table and step 1 read `Descent burn`).
A.3's approach burns and final orbit read the stored terminal orbit (`117 x 102 km`) instead of
`-` / `about 117 km`, and its final Kerbin orbit is 0.9 s (`0s`).

### 10.2 As built: the window, buttons, seam and gallery (2026-11-23)

- Window: `UI/MissionProfileWindowUI.cs`, one instance in `ParsekWindowSet`, reached by `ParsekUI`
  through `IMissionProfileWindow` (`UI/ParsekUIWindowContracts.cs`), drawn from
  `DrawStructureWindowIfOpen` after the two Log instances. The frame (rect seed, resize, opaque
  style, `ParsekUiScale.Window`, position log, camera lock while hovered) is
  `UI/LogTableWindowFrame.cs`, which the Mission Log / Route History now draw through too; each
  window keeps its own table, hover strip and Close. Not in the Basic close set, like the Log.
- Rebuild: on open and on a Layout event when `ComputeChangeSignature` moves (the Log's signature
  over `StateVersion`, the mission, its name and include set and `DisplayNames.Version`, plus
  `ParsekScenario.SupersedeStateVersion`); a deleted tree closes the window with an Info line. A
  rebuild re-analyses every line (no cache, section 6; one `[Profile]` summary per rebuild, never
  per frame).
- The request the window fills: structure, vessel names and partner legs the Log's way, the
  effective ids as the tree's visible recordings with the session suppression ignored
  (`EffectiveRecordingIdsOf` over `EffectiveState.IsVisible`), the scenario's supersede rows, live
  body facts (`RecordingOptimizer.ResolveBodyFacts`), the Log's date formatter, part-title and
  dock-partner resolvers, the committed trees and their mission names, and the career totals summed
  from ELS rows tagged to the effective ids (`SumCareer`: science, funds and reputation earnings,
  spendings, penalties, milestones and contract results).
- Draw: the columns of 2.3 (seven as built then); the Element cell carries the depth indent and a caret slot (a
  clickable glyph on a row other rows hang under); Summary, line headers and each line's main phases bold
  (`IsStrongRow`, owner 2026-12-03: "all main profile sections should be in bold text"; a sub-phase
  hangs under a phase row and stays in the body style), the Empty row muted,
  Spent in `StatusColorKind.Orange` whenever the row has a figure (`DrawsSpentInOrange`, the `~`
  included); every cell carries the row's hover for the single-line strip. Collapse state per
  mission id + row key, cleared on open, kept across rebuilds.
- Seam: `UiAction op=target window=profile mission=<name or id>` (`TestCommandUiAction.ProfileWindow`,
  table row after `routehistory`; `steps=` is the row count), plus open / close / rect / find on
  the window like the Log. Gallery: `UI/Gallery/GuiMock.Profile.cs`, states
  `profile.mission.mun-return` (one detached recording through the real builder with recorded
  delta-v snapshots) and `profile.mission.empty`, installed by `op=mock window=profile`.
- Census: GUI-1 and GUI-4 capture the Profile in Advanced and Basic; GUI-4 also photographs the
  two gallery states; the mirror's `missions` and `profile` epochs are GUI-4's runs of
  2026-11-23.

### 10.3 As built: maneuvers, build step 1 of 4.8.6 (2026-12-03)

- Code: `MissionPhaseAnalyzer.Burns.cs`. `BuildManeuvers` runs at the end of stratum (a), after
  the burn sides are read, and joins a burn to the open maneuver when the coast from the previous
  burn's end to its start is at most `ManeuverGapSeconds` (120 s of game time, equal to
  `MissionStructureListBuilder.EngineRunGroupGapSeconds` by `ManeuverGap_EqualsTheWindowsGroupGap`),
  the body is the same, only coasts on that body lie between, and no dock or undock anchor falls in
  the gap. A staging or any other part event is no item, so it never breaks one. The maneuver's
  Before is the first burn's own Before, its After the last burn's own After; the coasts inside are
  marked and decide nothing (`ReachesOrbitOrLeaves` steps over them).
- Naming (`NameBurns`) runs once per maneuver over its sides (`FactsOfManeuver`: hindsight from
  the last burn, the pass before from the first, the time to the dock from the last burn's end)
  and gives every burn the result. Stage 3 (`OnBurn`) places a leaving mark only on the first burn
  (at its start) and an arriving mark, the default orbit-reached mark included, only on the last
  (at its end). The pass table's raise check reads the maneuver's After.
- Kept per burn: each burn's own Before / After (the row's Result and hover, the delta-v estimate,
  which therefore stays unknown on a firing with no orbit beside it; the recorded figure covers it).
  A burn event's evidence tier is the weaker of the maneuver's two sides. The burn-run helpers, the
  window's `BurnRunLength` and the Approach collapse are unchanged.
- The plan counts the maneuvers of two or more burns and the burns they hold; the `[Profile]`
  summary line gains `... rows=N maneuvers=M maneuverBurns=K ...` (step 3 adds the measured
  counts after them, 10.4).
- Interim guard (`IsDepartureGroupedInLeg`): a maneuver of two or more burns flown while the line
  is in transfer, which the table would name a departure (`Transfer`, `Return`, `Escape`), is named
  `Correction` with the rule `correction-grouped-in-leg`. Joining the firings gives such a
  mid-course maneuver known outer sides (a clear orbit of the parent before, an encounter after),
  and without the leg rules the departure row would open a second Transfer inside the first
  (duna-park, minmus-mun). A single burn keeps the table's reading, and the in-transfer flag still
  follows the maneuver's After. Step 2 replaces the guard with 4.8.3 (ii): whether the leg ends at
  that maneuver is decided by the stay rules, so a mid-course burn of any size inside one leg is a
  `Correction` and no new leg opens there.
- Left for step 2 at the time (built since, below): the names of 4.8.4 and 4.8.3 (i) / (ii). The
  rewatch lane MRW-6's descent jump row key carries the burn kind; step 1 re-pinned it from
  `Unknown` to `Descent` (text only, not flown).
- Measured over the committed fixtures: space burns named `Burn` went from 55 to 46. The owner's
  Minmus III flight gives the four starts of 4.8.5.

**As built: step 2 of 4.8.6 (2026-12-03).** Each part with its unit tests:

- Stays and legs (4.8.3 (ii), (i); `MissionPhaseAnalyzer.Stays.cs`, `MissionPhaseStayTests`): a
  visit entered by an SOI exit into a bound clear orbit is read forward by stretches for where the
  stay starts; a visit with no stay keeps the leg open and every maneuver in it is a `Correction`
  (`correction-in-leg`), so the interim `correction-grouped-in-leg` guard is deleted. The departure
  walk steps back over whole maneuvers only on the correction test, a coast that reaches the
  encounter body and did not go around, never past the stay's first maneuver. Labels `Escape from
  <Body>` and `<Body> free return` (4.8.4).
- Descents (4.8.3 (iii), (iv); `MissionPhaseAnalyzer.Descents.cs`, `MissionPhaseDescentTests`): a
  fall or escape taken back to a bound clear orbit is an `Orbit change`; a fall that ends on the
  ground is walked back to the maneuver that put the ship on it, a `Deorbit burn` on every body
  (`ProfileBurnKind.Descent` is gone), or straight down from a leg on an airless body to the
  braking `Landing burn`; `Periapsis lowering` opens Aerobraking. MRW-6's deorbit group row key
  moves from `Descent` to `Deorbit` (re-pinned in three places, text only); the lane is owed a
  flight on the PC, which a cloud session cannot fly.
- The Rendezvous read back from the dock (4.5, owner ruling 2026-12-03 22:07Z "Only when it
  reaches the target"; `MissionPhaseAnalyzer.Rendezvous.cs`, `MissionPhaseRendezvousTests`), and
  the step 1 review leftovers (the dock lookup reads a maneuver's After; an anchor inside a firing
  does not break a maneuver; a named maneuver's inner firings add no `orbit unknown` gap). Not
  built: a Rendezvous that ends arriving beside the target with no dock (the line knows a target
  only from a Dock branch point).
- The predicted tail as the line's end (4.9 conclusion 5; `MissionPhasePredictedTailTests`).
- The child line released on a leg (4.8.3, last paragraph): `MissionProfileBuilder.BuildAnalyzedLines`
  (the half the Profile window and the Recordings table section lookup share, so both read the
  same plan) analyzes the lines in pre-order and hands a controlled child `MissionPhaseAnalyzer.ParentLegAt(parent plan,
  separation UT)`, the parent's top-level Transfer at that instant or null
  (`VesselLineInput.ParentLeg`). A child line that ends in mid-coast (nothing but coasting on the
  body it was released over, no coast that went around) opens in that leg (`Transfer`, rule
  `parent-leg`, the leg's target, escape and free-return body copied; `NameLegs` leaves it alone);
  a line with a maneuver, an atmosphere or ground stretch or an SOI change of its own shows where
  it went and reads as before. An EVA line is grouped on its own and is handed nothing. `MissionPhaseChildLineTests`,
  `MissionProfileBuilderTests.ChildReleasedOnTheLeg_EndsMidCoast_OpensInTheParentsTransfer`.

Measured over the committed fixtures (the builder run the way the window runs it): 14 vessel lines
of 150 change their phases, every change a rule of this step: two Transfers through a crossed SOI
become one leg (jool-laythe-bop, laythe-tylo, tylo-bop, vall-transfer, mun-minmus, kerbin-return,
and Laythe to Vall in jool-tour); a stay in the parent's SOI ends a leg (jool-return, vall-tylo,
Vall to Tylo in jool-tour); the Eve orbit before the Gilly transfer lasts to the last maneuver
before the encounter (eve-gilly, gilly-orbit); refly-a's dropped stage gains its predicted
`Reentry` (in its three fixtures). Space burns named `Burn` stay 46 of 376 (step 1: 55 -> 46). One fixture pin moved:
A.2's `Descent burn` row is `Deorbit burn`. Appendix A is re-derived from the built rows. The
owner's Minmus III flight keeps the four starts of 4.8.5. Left for step 3: the measured tier
(4.8.1).

As built: measured orbit core (not yet wired), part of build step 3 of 4.8.6 (2026-12-03).

- The solver moved: `UvLambert` is `Trajectory/UvLambert.cs`, namespace `Parsek` (floor layer),
  so the Recording module calls it without an upward edge; the re-aim seam calls the same code.
- `Recording/MeasuredOrbit.cs`, pure static, no Unity or live KSP call, no logging (every refusal
  is a stable reason string the caller logs): `TryMeasureCoast(points, coastStartUT, coastEndUT,
  eventUTs, BodyConstants, out CoastMeasurement)` with `BodyConstants` = radius, gravitational
  parameter, sidereal rotation period. It keeps the usable points (2 s clear of the coast's ends
  and of every engine or RCS event, de-duplicated by UT, the later entry winning), picks the pair
  or pairs of 4.8.1, lowers each point through `BoundaryFrame.BodyFixedCartesian` with
  `lon + 360 ut / rotationPeriod`, and solves the short way with `UvLambert`. Refusals:
  `body-unknown`, `rotation-period-unknown`, `no-usable-points`, `span-too-short`,
  `span-too-long`, `under-surface`, `frame-speed`, `transfer-angle` (the path's swept angle,
  summed over consecutive points, is 180 degrees or more), `no-convergence`, `not-finite`,
  `half-arc-no-convergence`, `half-arcs-disagree`. Output per slot (`First` / `Last`): semi-major
  axis, eccentricity, inclination, periapsis and apoapsis radius (+infinity when open), closed.
  The margins are pure helpers there too: `CompareRadius` (Above / Below / Unknown with the
  radius moved either way by `RadiusMargin`, the larger of 1 % and 2 km), `TryPeriodBounds`,
  `TryRelativeChangeBounds` (moves only the measured side; a stored value stays put).
- The caller's half is the wiring step below.
- Accuracy gate (xUnit `MeasuredOrbitTests`, green): over the committed fixtures 77 comparisons
  (Kerbin 53, Mun 10, Eve 5, Duna 3, Jool 2, Minmus 2, Vall 2), none outside the gate, worst
  0.152 % in an apsis radius (minmus-mun-recorded, Minmus) and 0.0035 deg in inclination
  (gilly-orbit-recorded, Eve): the order of the 2026-12-03 script run. Refused there: 1,048 slots
  with fewer than two usable points, 522 under 60 s, 16 by the frame-speed guard. Synthetic
  conics (twelve families: low, eccentric, inclined, polar, retrograde, the Minmus and Mun
  transfers near periapsis, a hyperbolic Mun escape, Duna, Eve) at 60, 120, 180 and 300 s: exact
  positions recover the conic to 1e-10; 5 m of altitude noise, with or without a one-frame skew on
  every point, stays inside the gate (worst 0.153 %, the Minmus transfer's apoapsis at 60 s,
  72 km; 49 km at 300 s); a one-frame skew on the last point only is inside the gate (worst
  0.19 %) or refused by the half-arc check (the two transfers near periapsis, the escape at 60 s).
  A flipped rotation sign reds both the fixture gate and the exact-position cells.
- `RecordingOptimizer.BodyFacts.RotationPeriod` (2026-12-04): sidereal seconds, filled by the
  stock table and by the live reader (`CelestialBody.rotationPeriod`, NaN for a body that does not
  rotate, which the core refuses as `rotation-period-unknown`). It is the one edit in a
  `RecordingOptimizer*.cs` file: `BodyFactsRotationPeriodGateTests` reds when the comment-stripped
  optimizer text names the field anywhere but its declaration, the stock table's helper and the
  live reader, and pins the stock table to the periods the accuracy gate uses.
- Review decisions applied before the wiring (2026-12-04): `RadiusMargin` is the larger of 1 %
  and 2 km (`MarginFloorMeters`), so the margin is never narrower than the accuracy gate under a
  200 km radius; `TrySelectPairs` drops only the pair that is under 60 s, so a usable span over
  600 s whose last pair is short still measures its first pair (`span-too-short` only when both
  are dropped); `SelectUsable` keeps the analyzer's sorted points in one linear pass and finds the
  events near a point by binary search.

### 10.4 As built: the measured tier wired in, build step 3 of 4.8.6 (2026-12-04)

- Where: `MissionPhaseAnalyzer.ResolveOrbits` calls `MeasureCoast` for a coast whose stored tier
  (`FindElements`) found nothing, at most once per coast, before the held altitude, which now runs
  only when the measurement is refused. The points are the coast's flown physics points on its
  body: an Absolute section's `frames`, a Relative section's `bodyFixedFrames` (never its
  anchor-local `frames`), each section clipped to the span the line's de-duplication kept; never
  an on-rails, `Predicted`-source or predicted-tail span. The event UTs are the line's engine,
  RCS, separation and dock part events (ignite, shutdown, throttle, RCS start, stop, throttle,
  decoupled, undocked, docked), sorted once per line and cut to the coast's window by binary
  search. One measured slot serves both ends when only one
  pair was measured (a coast is thrust-free).
- Firing spans (2026-12-21, todo MEASURED-ORBIT-COUNTS-STEADY-RCS-BURN): the line's engine and RCS
  events are also read once into firing spans (`MeasuredOrbit.BuildFiringSpans`, `Ctx.FiringSpans`)
  and every point inside one is dropped, both ends included, however far from its events
  (`TryMeasureCoast` / `SelectUsable` optional `firingSpans`). A module is keyed by kind, part and
  module index; an engine fires from an `EngineIgnited` or `EngineThrottle` at a positive throttle
  to an `EngineShutdown` or a zero throttle, an RCS module from an `RCSActivated` at a positive
  power to an `RCSStopped` (or a zero `RCSThrottle`). An `RCSThrottle` never opens a span: the
  current recorder writes it only inside an activated firing, and an older recorder's
  `RCSActivated` at power 0 (the RCS action group going on) and 0.05-step powers say when a burst
  began, never when it ended (fixture mun-landing-recorded's pod). A span with no closing event
  ends at its module's last event: a part that leaves the vessel while firing (a stage dropped
  before burnout) gets no stop event, and the module stays "on", so every later optimizer cut
  writes its activation again (`RecordingOptimizer.BuildTransientStateSeeds`). An activation of a
  module already left on is therefore a restatement: it neither opens a span nor moves the end of
  one, and a cut never changes the spans (row independence, 4.1). In player terms: dropping a
  stage that is still burning never costs a later coast its orbit. Split rule version 4 keeps its own frozen copy
  (`SplitRuleV4.Measured.cs`), which does not read spans. In a recording from 1.0.0 to 1.0.3 (the
  toggle-based RCS recorder) an `RCSActivated` with power whose firing faded under the 0.05 step
  stays open to the module's next throttle or stop event: points are dropped and a measurement may
  be refused, never misread. A part that leaves while firing and docks back later can do the same.
- A firing inside the coast (2026-12-22, todo MEASURED-COAST-HOLDS-A-FIRING;
  `CoastMeasurement.CutByFiring`, `TryMeasureSide`). Each side is read (1) from the firing-free
  stretch at that end, a firing under way at the end itself belonging to the maneuver beside it;
  else (2) from a pair of the coast read as a whole, when no more than
  `MaxTapSecondsBesidePair` (2 s at full power, each firing at its peak power) of RCS and no engine
  fired between that end and the pair. Rule 2 keeps the orbit of a docking approach with taps all
  along it (`bdock-redock-transfer-recorded`, the tug's coast from UT 640 to 958); a firing inside
  such a pair is judged by the pair's half-arc check. Otherwise the side is refused
  (`across-a-firing`) and falls to the held altitude and the structural tier. The analyzer keeps a
  flag per side (`Item.HasMeasuredFirst` / `HasMeasuredLast`); without a firing one measured slot
  still serves both. Split rule version 4 is unchanged (its frozen copy reads no spans).
- Tier: `ProfileEvidenceTier.Measured` sits between `Inferred` and `Stored` (a burn's tier is the
  weaker side). `ProfileOrbit` carries `HasMeasured` / `Measured` (no node, argument of periapsis
  or anomaly, so it never stands in for `Elements`), `HasShape` (stored or measured: the row prints
  Ap / Pe / inclination) and `IsMeasuredOnly`. `CoastOrbit` reads stored, then measured
  (`FromMeasured`), then held, then structural.
- The margins are applied where a measured value meets a threshold, so a reading inside one acts
  as an unknown orbit does:
  - `FromMeasured`: energy (open, or Ap above the SOI radius: escaping; Ap below it: bound; else
    unknown; inside the near-parabolic band `NearParabolicInvSmaBand`, escaping only when the
    band's closed end puts Ap past the SOI, else unknown) and periapsis (below the surface:
    sub-surface; above the atmosphere top or the airless floor: clear; above the surface and below
    the top: in the air; inside the surface margin and below the top of an atmosphere:
    `UnderFloor`, read as falling; else unknown), each through `CompareRadius`.
    `ProfileOrbit.Kind` is `Unknown` for a measured orbit whose periapsis is unknown, so table 4.4, the descents, the passes and the grouping, which read the
    kind, energy and periapsis, inherit the margin with no change of their own.
  - `Revolutions` / `WentAround` (4.8.3 (ii), (iii), (iv) and the child line's mid-coast test):
    `MeasuredRevolutions` counts the flown time only (to `PredictedFromUT`) over the longest
    period the margin allows (the semi-major axis moved 1 % up), and zero when bound or clear is
    inside the margin. The stored and held tiers count the same flown time only.
  - `Reaches` (the departure walk): `ReachesMeasured`, each band comparison through
    `CompareRadius`; parent: open, or Ap above 0.9 of the SOI radius.
  - The correction test (`IsCorrection` -> `SmaWithinCorrection`) and the stay candidate test
    (`ChangesSemiMajorAxis` -> `SmaChangeBeyondCorrection`): the ratio over every corner of the
    measured values moved 1 % (a stored value stays put); a correction must hold at the highest
    corner, a change at the lowest.
  - The Rendezvous walk: `MeasuredReach` is three-valued; inside the margin the walk stops with
    `fallback-unknown-coast`.
  - The pass table's exit test (`ExitsBound`) takes a measured orbit as it takes a stored one;
    its energy carries the margin.
  - Not given a measured path: the plane-change test (4.8.1 defines no inclination margin, so a
    plane change still needs stored elements on both sides) and the delta-v estimate (it needs
    the stored conics' velocity vectors).
- Rows: a measured orbit prints like a stored one (`120 x 100 km, 3.0 deg`); its hover says
  `(measured from the flight path)` (`ProfileLabels.MeasuredWording`) on the Orbit after line and
  on SOI entry / exit hovers.
- Counters: the plan counts the coasts handed to the solver (`MeasureAttempts`), the ones measured
  (`Measured`) and the refusals by reason (`MeasureRefusals`); the `[Profile]` summary line ends
  `... maneuvers=M maneuverBurns=K measured=N/A measureRefused=<reason:n,...|none> ms=...`. No
  per-coast line.
- Tests: `MissionPhaseMeasuredTests` (each margin site just inside and just outside its margin,
  through the pure helpers and through whole lines: the departure walk, the arrival stay, the
  Rendezvous walk, a deorbit and an aerocapture on measured coasts; a stored coast is never
  measured; a Relative section is read through its body-fixed shadow; predicted points never feed a
  measurement and predicted time never counts as a revolution; every refusal the analyzer can meet
  reaches its counter; the hover and the summary). `span-too-long` cannot reach the analyzer (the
  pair rules never pick a pair over 300 s), nor can `not-finite` (a converged solve between two
  points that are not collinear has a non-zero angular momentum).
- Measured over the committed fixtures (150 drawn lines): 76 coasts handed to the solver, 30
  measured, 46 refused (`span-too-short` 41, `no-usable-points` 5). Five lines change phases,
  each by a rule above: the two `depot-route-recorded` lines (Kerbal X) read Ascent,
  Circularization and Orbit instead of one suborbital hop (the burn near 1292 s was `Burn`, now a
  circularization), and `kerbin-return-recorded`, `laythe-orbit-recorded` and
  `tylo-orbit-recorded` end their Transfer at the capture and gain the Orbit section (the burn
  was `Burn`, now the capture). Space burns named `Burn`: 46 to 41 of 376; Unclassified lines: 4
  to 4; rows changed: 82 of 2376 in 28 of 118 trees (the A.2 pins follow). The
  `MissionProfileFixtureTests` class runs 9.7 s with the tier and 9.7 s without it (three runs
  each), so the cost is inside the run-to-run noise.
- Follow-ups of 2026-12-08 (todo PROFILE-STEP2- and PROFILE-STEP3-REVIEW-LEFTOVERS): the
  `UnderFloor` reading and the near-parabolic band (4.8.1), the separation and dock events in the
  usable-point clearance (4.8.1; the `depot-route-recorded` Kerbal X coast that straddled a
  decouple is now refused, 30 -> 28 measured of 77 coasts over the fixtures), revolutions on
  flown time on every tier, (iv)'s ground ends equal to (iii)'s, the free return rule of 4.8.4,
  the partner's line read through the effective state and the launch guid (4.5), and the first
  phase reaching back to the line's start over a recorder start gap of at most 2 s (a child
  line's first half second before its first section; a longer lead, such as a points-only ascent
  before the first conic, stays outside the first phase, todo FRM-2-FIRST-ORBIT-GROUP-START-MOVED),
  and its mirror at the line's end: flown data more than 2 s past the last section is its own `In
  space` phase, while a tail with no data stays the last phase's and a recorded conic with no
  section (a takeover's kept coast) is read as a coast section (4.3, "The line's two ends"; todo
  PROFILE-LAST-PHASE-SWALLOWS-POINTS-TAIL). `BodyFactsRotationPeriodGateTests` reads the compiled IL.

## 11. Tests

### 11.1 Unit (xUnit, pure)
- Each stage-2 rule alone, positive and negative: the atmosphere-pass table row by row (direct entry,
  skip entry with hops under and over 2 minutes, aerocapture with stored and structural evidence,
  an aerobraking campaign of several passes ending in a raise burn and one ending in a landing,
  braking flyby, unknown pass); encounter beating a sub-surface periapsis; phasing vs orbit change (a
  dock follows or not); flyby vs arrival; an SOI exit into a bound orbit; launch vs flight vs hop on an
  atmosphere body and an airless one; landing vs impact; crash during ascent; breakup with survivors.
- Strata: no stratum reads its own output (a rule table check), priority before length, totality (every
  span claimed once) over every synthetic line and every committed fixture.
- Evidence: terminal orbit ignored when its epoch is before the last burn; predicted segments skipped;
  on-rails sections classified by their conic, not their label; inferred orbit from a held altitude.
- Burns: the shared definition (10 s gap, on-rails gap ends a burn, SOI change ends a burn, continuous
  across the atmosphere exit, engine time, RCS tap dropped); labels per table 4.4.
- Delta-v: values computed by the code over stored-frame conics pinned against independent
  hand-checks (circularization, Hohmann leg, capture, a radial correction), the `~`, the 120 s cap,
  `-` on inferred sides; InvariantCulture under `de-DE`.
- Lines: chain holes, ParentContinues and its inference, switch continuation, supersede bridge with
  the re-flown event at the rewind UT, own ship absorbed at a dock and resumed at undock (and the
  partner absorbed case), per-interval include clipping, debris dropped, cross-tree partner named.
- EVA lines: short EVA collapse, EVA in space, surface EVA, jetpack hop, part placed; R1 (a quiet
  placed part is one row on the kerbal's line, a part that moved or was destroyed keeps its line)
  and R3 (a kerbal line's lone `EVA` or `On the surface (EVA)` phase row left out, a line with a
  jetpack hop keeping its phases), R4 (the EVA event folded into the kerbal's header: one
  `EVA: <name>` row, a Line row the rewatch jumps and marks on), and the fixture sweep's checks that
  no rule leaves a row behind and that no row repeats its parent at the same instant.
- Builder: row order and depth, collapse keys stable across a rebuild, location never equal to the
  label, hover sentences, empty state, title.
- Log assertions on the summary, the per-line line and the rate-limited unclassified line.

- Delta-v snapshots (P1a): trigger set (start, burn start / end, staging, separation, dock, undock,
  end), the settle wait and its timeout (unknown), background loaded vs unloaded, debris and EVA
  excluded, the `DELTAV` node round trip, an older reader ignoring the node, `SplitAtUT` and merge
  carrying snapshots by UT, Spent / Left arithmetic including a staging that drops fuel, the
  Delta-V-app-off fallback; generators (`RecordingBuilder`) can write snapshots.

### 11.2 Fixture (xUnit over committed saves)
- `cs-career-mun4` (CS Mun Science), `mun-landing-recorded` (Kerbal X), `bdock-recorded` (Kerbal X #2):
  the expected element list of Appendix A, pinned as text.
- Row independence: one recording (mun-landing-recorded's single version-1 Kerbal X) analysed whole
  and re-cut inside the test with `RecordingOptimizer.SplitAtUT` at every version-3 cut and at points
  inside a burn and inside a coast with checkpoint evidence spanning the cut: identical plans. (The
  committed `mun-orbit-recorded` / `-v3` pair are different flights and cannot serve.)
- Atmosphere passes on real data: every committed recorded fixture with an atmosphere entry from
  space (cs-career-mun4's reentry is one; candidates to read at build time: `duna-direct-recorded`,
  `kerbin-return-recorded`, the Eve / Laythe fixtures, and flights from the `graze-*-probe-stack`
  hosts), each pinned to the rule that claimed it. Where no committed fixture holds a skip entry, an
  aerocapture or an aerobraking campaign, a harness lane records one (a new fixture): synthetic lines
  alone would test the rules against our own assumptions.
- A sweep over every committed recorded fixture: no throw, totality holds, the unclassified and
  inferred counts reported (report-only at first, a ceiling once read).

### 11.3 UI and gates
- Source gate: `Profile` is drawn immediately before `Log` in `DrawMissionNameCell` and opens
  `OpenProfileWindowForMission`; `MissionsTabColumnSequenceTests` re-pinned for the new loop-grid column.
- `BuildWindowTitle` / default rect / min size cells (the `StructureListWindowTitleTests` shape).
- `ParsekUiScaleTests` covers the new window's `ParsekUiScale.Window` call.
- `TooltipEchoBudgetTests` covers the button tooltip.
- Architecture: the headless pins and layer pins stay unchanged (or are re-pinned with a reason).
- No in-game test (the planned `MissionProfile` category is dropped, 2026-11-24): GUI-4 opens the
  real window on a committed host in both modes and pins its open line at 2 lines and 28 rows, and
  the gallery captures carry a draw-produced read-back (`readback=ok witness=`). Not gated anywhere:
  that the drawn rows equal the built rows, and that the first-open rect is on screen (GUI-4 sets
  its own rect); both show in the census screenshots and GUI dumps.
- Harness: the GUI census lanes capture the window; one P1a lane flies a launch to orbit and asserts
  the `DELTAV` snapshots (count window, Left falling at each burn, a staging drop); plus the new
  atmosphere-pass recording lane(s) of 11.2 if no fixture holds those shapes.

## 12. Docs that move with the build

`CHANGELOG.md` (one player line: "New Profile window on each mission: the flight's phases, burns,
orbits, docking and EVA."), `docs/dev/todo-and-known-bugs.md` (Phase 17 P1 entry and the P2 / P3
follow-ups), `docs/dev/design-gui-inventory.md` (14 windows, the button, the tooltip),
`.claude/CLAUDE.md` exception bullet + the `TryCreateFromSegmentStoredFrame` reader sentence +
`AGENTS.md`, `docs/roadmap.md` Phase 17 status (and its delta-v budget line: "spent and left", no
"planned", owner decision), `scripts/arch/log_tags.json`, the design PDF table if
this doc joins it.

## 13. Research notes (2026-11-22)

- Apollo by the Numbers splits each mission into phase pages (Ascent, Earth Orbit, Translunar, Lunar
  Orbit / Surface, Transearth, Recovery) whose tables carry Event, GET, altitude, event duration,
  velocity change, apolune, perilune; the mission timeline itself is flat with vehicle prefixes
  (S-IVB, CSM, LM, CSM/LM). The flight plan uses parallel lanes per vehicle; the Apollo Flight Journal
  splits by phase and moves the LM surface stay to its own journal. (nasa.gov SP-4029 Apollo 11
  Summary, Lunar Orbit Phase, Timeline; archives.gov flight plan; apollojournals.org AFJ index.)
- Artemis I uses one flat table keyed by flight day, with burns, separations, entry and splashdown,
  some rows carrying duration and delta-v (blogs.esa.int/orion; nasa.gov Artemis I timeline).
- KSP tools are flat logs (The Kaptain's Log: launch, staging, dock, orbit closed / escaped, SOI
  change, landed, EVA, recovered) or planners (Flight Plan, maneuver planners); none shows a phase
  tree across several vessels.
- Taken from it: phases contain events; one row per burn with duration and delta-v (not ignition /
  cutoff pairs); the mission clock everywhere; child vessels as branches anchored on the event that
  made them; a mission summary; leave out low-value log events.

## 14. Owner decisions and open questions

Interview of 2026-11-22 (owner answers, quoted where the wording matters):

| # | Question | Decision |
|---|---|---|
| Q1 | Button placement | "Profile above, Log under it (if they don't fit, otherwise Profile to the left)"; after the variants: layout A with equal widths for Clone / Delete / Profile / Log and a wider Warp column; Basic puts Log under Profile in the same column (2.1). |
| Q2 | Delta-v | "record how much delta-V the vessel and stages had at every step ... and use the real figures provided by the game" (8.1), for every recorded vessel the game computes it for; old flights show the `~` estimate. |
| Q3 | Stage separations | Event rows. |
| Q4 | Re-Fly | Like the Log during a session; the flown-again path after the merge. |
| Q5 | Child vessels | Nested under the event that made them. |
| Q6 | Default collapse | All expanded. |
| Q7 | Names | Plain: Transfer burn, Capture burn, Return burn, Correction (4.4). |
| Q8 | Delta-v budget | Spent and left; no "planned" figure, to be removed from the roadmap. |
| Q9 | Debris | Each piece's ending in the stage separation hover. |
| Q10 | Key numbers | Speed, max-Q and heating are out ("not relevant"). |
| Q12 | Summary contents | Bodies and landing sites, crew and EVA time, career results, craft facts. |
| Q13 | Columns | Time, Element, Location, Duration, Spent, Left, Orbit / result. Reopened by the owner 2026-12-21: `Orbit / result` left out (owner ruling 2026-12-22 (card)), its text in the hover (2.3). |

| Q11 | Maximum altitude | Only as the result of a phase that shows no orbit (4.6). |
| Q14 | Redundant elements | Remove `Landing legs down` rows; events show a Location only where it differs from their phase or names a site or biome. Liftoff, Atmosphere exit and the vessel row's Spent / Left stay. |

No questions remain open for P1a / P1b.

Section edges (owner request and answers of 2026-12-03, section 4.8):

| # | Question | Decision |
|---|---|---|
| S1 | Which section owns the injection burn, the corrections and the deorbit burn | "a Minmus injection burn is done in Kerbin orbit, but in my mind it belongs logically to the start of the Transfer section"; corrections belong to the Transfer "even if they're done in Kerbin SOI"; "a burn which changes the trajectory from orbital to suborbital belongs to the start of the Descent section; previous burns which keep the craft orbiting belong to Orbital section" (4.8.3). |
| S2 | A departure made in several kicks, one per pass | The Transfer starts at the last burn, the one that reaches the target; the kicks are orbit changes in the orbit section (decision card, 4.8.3 i). |
| S3 | Bold rows | "all main profile sections should be in bold text" (built: 6.1, 10.2). |
| S4 | Recordings table rows | Each row stays ONE individual recording (a chain link, the result of the optimizer and finalizer passes); grouping the rows the way the Profile groups its sections is wanted; the optimizer, the finalizer and the Profile "should all work in harmony" (4.9). |
| S5 | How the Recordings table follows the sections | "Headers, then new cut rules" (decision card, 18:15Z): section headers in the Recordings table first, every row still one recording; then a new split rule version for NEW flights only, old flights never re-cut (4.9 conclusions 3 and 4). |
| S6 | Descents, and a fall that is undone (18:50Z) | The owner confirmed the readings below (parking-orbit transfer burn, the braking burn of a return into a kept orbit) and added: on an airless body the burn that takes the path from orbital to suborbital starts the Descent; "this should be analyzed by starting from the landing and working back through the recordings"; with an atmosphere "a descent can start from a trajectory which is still an orbit, which passes through the atmosphere, and later atmo braking makes it suborbital", which is why the read starts at the landed state; and a burn to suborbital followed by a burn back to orbit "is not a descent maneuver, no matter how close the vessel gets to the ground, if it does not land, its part of orbital maneuvering" (4.8.3 iii, 4.8.4). The term "injection burn" is not used for the transfer burn out of a parking orbit (his word came from an Apollo documentary's TLI): it is the `Transfer burn`. |
| S7 | Where else to read from the end (18:56Z) | "think about which other cases could use the idea of starting from the end and working our way back to better understand the chain and section". Answer given the same day (4.2, last paragraph): most rules already do; added the Rendezvous read back from the dock (4.5; owner ruling 2026-12-03 22:07Z, decision card "Only when it reaches the target"), the predicted tail as the line's end (4.9 conclusion 5, moved into step 2), and the version-4 principle that rows cut causally at every candidate edge while the Profile picks the edges (4.9 conclusion 3). |
| S8 | How the map and Tracking Station lines relate to the sections (19:09Z to 19:53Z) | "have a subagent analyze the grouping of the trajectory lines renderer in map-view and TS-view ... that system I think should also be synced with this work where possible". After the comparison and a worked flight he described the grouping he wants (quoted in 4.10) and chose "One Profile section at a time" on the card: the map draws the whole section the ghost is in, cut at body and orbit changes, the transfer arc shown from the start of the transfer burn. It replaces one clause of the 2026-12-01 preview ruling (4.10). Built after the table headers. |

Defaults stated to the owner on 2026-12-03 and not objected to (4.8.4): `Deorbit burn` on every
body; every burn of a Descent after the deorbit maneuver is a `Landing burn`; a maneuver's burns
share one name; a measured orbit prints like a stored one with a hover note; plane change on radii;
the names `Periapsis lowering`, `Escape from <Body>`; the rewatch jump rows follow the
new starts.

Readings taken by the design after the 2026-12-03 review, each derived from S1 and told to the
owner in the thread the same day. He confirmed the first and the third (S6) and answered the
second with the read back from the landing (4.8.3 iii), which gives the same edge; the fourth
stands uncommented:

- "Injection burn" in S1 is the transfer burn out of a parking orbit (it is what his flight shows).
  The `Injection` phase of 3.1, a launch that goes straight into the transfer with no parking
  orbit, is unchanged: it ends at the end of its burn and the Transfer follows.
- A straight-down arrival on an airless body: the braking maneuver starts the Descent (4.8.3 iii),
  because it is the burn that makes the path suborbital. A far-out aim correction does not.
- Coming back into the parent's SOI and braking into an orbit the ship then keeps: that braking
  maneuver is a `Capture burn` and ends the return leg (4.8.3 ii), the mirror of S1 on the arrival
  side and of the 2026-11-20 ruling (transfer = departure burn + coast + capture burn).
- A free return reads `<Body> free return`, with the `<Body> flyby` sub-phase inside it.

## 15. Review record (2026-11-22)

The 4.8 / 4.9 revision has its own record in 15.1.

Two independent reviews of the first draft (Opus, Fable). Every finding was checked against the code
and folded in; where a reviewer's point is a preference rather than a defect it became an open
question.

| Finding | Where fixed |
|---|---|
| One-axis orbit kind makes every post-pass orbit "falling", so aerobraking / aerocapture never match and a campaign reads as a skip (Fable 1) | 4.3 two axes + stratum (c) |
| No encounter kind: Mun transfer ellipses with sub-surface Pe read as descents (Opus 2) | 4.3 `encounter` beats periapsis |
| Stage 2 circular and two tie-breakers with no precedence (Fable 2) | 4.3 strata, priority then length, totality check |
| Hindsight analyzer emitting the optimizer's cut list (Fable 3) | 4.1 / 4.2 / 10: no cut list in P1; P3 causal layer + truncation test |
| Dock model wrong: the own ship is the absorbed side in bdock-recorded; a new walker would disagree with the Missions tab (Opus 1, Fable 4) | 4.5, 5: lines on `MissionStructure` / through line / `VesselIdentity` |
| Terminal orbit is not end-of-line evidence when burns follow it (Opus 3) | 4.3 evidence tiers |
| ERS hides the session's subtree; the Log reads the raw tree; `ComputeERS` from Missions is a leak (Opus 4) | 5 (UI passes the id set), Q4 |
| Body facts and the date formatter are leaks in Missions (Opus 5) | 4.1, 10 |
| `TrackSection` has no body; points are read (Opus 6, Fable 5) | 4.3 exact point reads |
| On-rails environment label unreliable (Opus 7) | 4.3 regime from the conic |
| Include set is per interval, non-cascading (Opus 8) | 5 |
| Row-independence fixture pair are different flights (Opus 9) | 11.2 re-cut one recording in the test |
| Two burn definitions (Opus 10) | 4.3 one definition shared with BurnCuts |
| Loop grid has no room (Opus 11) | 2.1, Q1 |
| Log does not keep its target across scenes (Opus 12) | 2.2, 6 |
| Live-Zup conic API, predicted segments, `BodyFacts`, reuse `ClassifyOrbitKind` (Fable 5) | 4.3, 4.6 |
| Delta-v totals misleading; A.2 capture `~277` with no orbit after (Fable 6, Opus minor) | 2.3, 4.6, Appendix A |
| Missing cases: SOI exit into orbit, `Return to` keyed on launch body, structural tier, airless ascent / hops, burn across the atmosphere exit, drive vs roll, EVA bypass, ground-part branch points, crash, breakup, flyby tiling (Fable 7) | 3.1, 3.2, 4.3 |
| Minor: re-flown mark at the rewind UT, Location repeating the label, phase vs burn double numbers, short EVA rule, EVA leg ending Boarded prints no End, `MissionView` type, split pieces' copied altitudes, labels in the model layer, `[Profile]` tag, appendix arithmetic (stage pieces, T+ flooring, landing burn) | 2.3, 3, 3.2, 4.3, 5, 9, 10, Appendix A |

### 15.1 Review of 4.8 and 4.9 (2026-12-03)

One clean-context review of the first form of 4.8 / 4.9 (commit 113a6501), with its own numeric
checks over the committed fixtures. Verdict: not ready to build. The supervisor re-ran its
measurement scripts before accepting them. What changed:

| Finding | Where it went |
|---|---|
| The 10 s chord measurement misses its own gate on 36 of 644 fixture comparisons, worst on eccentric transfer orbits near periapsis (4,761 km at apoapsis); the owner's flight does not need the tier | 4.8.1 rewritten: two-position solve over 60 to 300 s, frame-speed guard, consistency check, 1 % margins, gate re-derived (59 comparisons, worst 0.15 %); built last; maneuvers first (4.8.6) |
| REACHES tested the apoapsis only, always true for a target inside the orbit | 4.8.3: the optimizer's two-sided band test |
| (i) and (ii) contradicted each other (a large burn in a crossed SOI opened a second Transfer) | 4.8.3: (ii) is decided per visit before (i); a visit with no stay has no departure edge and only `Correction`s |
| An arrival into the parent's SOI put a day of return coast into the orbit phase; "run" undefined | 4.8.3 (ii): forward stretch, arrival maneuver (`Capture burn`), the stay real only on a revolution, a dock, the line's end or, after an arrival maneuver, a later maneuver that leaves the orbit; read again per stretch (re-check finding A) |
| (iv) made every atmosphere pass a deorbit and read a higher stratum | 4.8.3 (iv): only a floor run that ends on the ground |
| Case rows and the end-to-end check did not follow from the rules (a 30 s coast is inside a maneuver; the owner's trim is 15.5 s after the burn) | 4.8.5 rows and the end-to-end text corrected |
| A straight-down arrival filed its braking burn under the Transfer | 4.8.3 (iii): the braking maneuver opens the Descent on an airless body (section 14 readings) |
| A pair "from one section" broke row independence | 4.8.1: the coast's points as one list across pieces and sections |
| "One maneuver is one group row" is not what the window does when an event row sits between two burns | 4.8.2: the window's grouping is unchanged; both parts carry the name |
| A child line whose recording ends in mid-coast opened in an orbit phase | 4.8.3: it opens in the parent's leg |
| The walk could make a capture the departure | 4.8.3 (i): never past the start of the stay, never over the stay's first maneuver |
| A shared facts layer built by editing members version 3 calls would re-cut old rows | 4.8.2 and 4.9 conclusion 2: wrap or copy, never edit |
| 4.9 wording: "common refinement", "never a random slice", a miscount, "DEFECTS (the rest)", table block is not a Profile line | 4.9 corrected; headers are looked up per recording id |

A re-check of the reworked text by the same reviewer (commit 31799035) walked every 4.8.5 row
through the rules as written and found them produced, declared step 1 (maneuvers) ready to build,
and named one defect in (ii) (a visit was decided from its first stretch only; fixed by "Read
again") and seven wording points about code facts (both orbit helpers read across a maneuver; an
injection edge sits at the last burn's end; the three descriptions of the arrival stay now agree;
the `Capture burn` name waits for the stay to be real; the capture row says bound clear; the walk
marks and the naming places the edge; three names sit above the table's priorities). All are in
the text above.

Sound as first written, per the review: the rotation sign and the dropped initial rotation, the
kicks with the revolution stop, a capture in two firings, a capture with a later trim, a deorbit in
four firings, the two-step descent, the abort (removed afterwards by owner ruling S6), the escape into a solar stay, the exit test for a
parent, every 4.9 number and the B2 recorder defect (engine events after the terminal orbit's
epoch in all 13 distinct recordings checked).

## Appendix A. Worked profiles from committed fixtures

Derived from the built rows (re-derived at step 2 of 4.8.6, 2026-12-03, after the stays and
legs, the descents, the Rendezvous, the predicted tail and the child-line rule): each table is the
window's row list for the fixture, built the way the window builds it
(`MissionProfileFixtureTests.BuildLikeTheWindow`), in order, and `MissionProfileFixtureTests`
pins these rows (`AppendixA1_*`, `AppendixA2_*`, `AppendixA3_*`). The first written tables were hand estimates made
before the build; section 10.1 lists how the built rows read them. Conventions: a leading `- ` per
level below the phase rows marks the tree depth (events and burns inside a phase, a child line
under its separation); the header row's time is the game's date (the fixture test formats it as
`UT <seconds>`); a day is a 6-hour Kerbin day (`1d 2h` is 8h 37m); since 2026-12-21 the Time cells
from six hours on read days (2.3: `T+18:22:02` below is drawn `T+3d 0:22:02`), which the tables do
not repeat; the window draws `deg` as the
degree sign. The fixtures predate 8.1, so Spent shows the estimate fallback on burns only and Left
is empty; the estimates are the build's stored-frame vector computation (11.1), `-` where a burn
has no orbit on one side. Each fixture's Summary block follows its table as one line.

The `Orbit / result` column of the tables is `MissionProfileRow.Result`: the window stopped drawing
it on 2026-12-21 (2.3, Q13) and says it in the row's hover.

### A.1 CS Mun Science (`cs-career-mun4`): Mun orbit, two EVAs, return, recovery

| Time | Element | Location | Duration | Spent | Left | Orbit / result |
|---|---|---|---|---|---|---|
| Y1, D06, 03:13 | CS Mun Science (Jebediah) | Kerbin, Launch Pad | 3d 0h |  |  | Recovered |
| T+0:00:01 | Ascent | Kerbin | 3m 52s |  |  | to 70 km, Ap 80 km |
| T+0:00:01 | - Liftoff |  |  |  |  |  |
| T+0:01:10 | - Stage separation (2 pieces) |  |  |  |  |  |
| T+0:02:40 | - Stage separation (1 piece) |  |  |  |  |  |
| T+0:03:53 | - Atmosphere exit |  |  |  |  |  |
| T+0:03:53 | Circularization | Kerbin | 1m 47s |  |  | 83 x 77 km, 0.1 deg |
| T+0:05:23 | - Circularization burn |  | 18s | ~362 |  | 83 x 77 km, 0.1 deg |
| T+0:05:41 | Kerbin orbit | Kerbin | 4m 1s |  |  | 83 x 77 km, 0.1 deg |
| T+0:09:43 | Transfer to Mun | Kerbin -> Mun | 1d 2h |  |  | Mun orbit |
| T+0:09:43 | - Transfer burn | Kerbin | 28s | ~861 |  | Ap 11,524 km, Pe 82 km |
| T+2:29:22 | - Correction | Kerbin | 3s | ~35 |  | Mun encounter, Pe 229 km |
| T+7:03:27 | - Entered Mun SOI | Mun |  |  |  | Pe 229 km |
| T+8:46:34 | - Capture burn | Mun | 11s | ~220 |  | 229 x 229 km, 1.0 deg |
| T+8:46:45 | Mun orbit | Mun | 2h 26m |  |  | 45 x 30 km, 1.0 deg |
| T+8:47:48 | - EVA: Jebediah Kerman (1s), boarded |  |  |  |  |  |
| T+9:59:28 | - Orbit change |  | 7s | ~64 |  | 229 x 30 km, 1.0 deg |
| T+10:38:15 | - Orbit change |  | 7s | ~67 |  | 45 x 30 km, 1.0 deg |
| T+10:38:26 | - EVA: Jebediah Kerman (1s), boarded |  |  |  |  |  |
| T+11:13:04 | Return to Kerbin | Mun -> Kerbin | 1d 1h |  |  | Pe 27 km |
| T+11:13:04 | - Return burn | Mun | 11s | ~262 |  | escape, Pe 38 km |
| T+12:51:59 | - Stage separation (1 piece) | Kerbin |  |  |  |  |
| T+12:51:59 | - Left Mun SOI | Kerbin |  |  |  | Ap 10,820 km, Pe 27 km |
| T+18:17:32 | Reentry | Kerbin | 4m 30s |  |  | direct entry |
| T+18:17:32 | - Atmosphere entry |  |  |  |  |  |
| T+18:20:11 | - Parachutes deployed |  |  |  |  |  |
| T+18:22:02 | - Touchdown | Kerbin, Shores |  |  |  | landed 1,072 m |
| T+18:22:03 | - Recovered |  |  |  |  |  |

Summary block: Bodies: Kerbin, Mun / Landings: Kerbin, Shores / Crew of CS Mun Science: Jebediah Kerman (2 EVAs, 3s on EVA, recovered) / Vessels: CS Mun Science (Recovered) / Debris: 4 pieces.

### A.2 Kerbal X (`mun-landing-recorded`): Mun landing

| Time | Element | Location | Duration | Spent | Left | Orbit / result |
|---|---|---|---|---|---|---|
| Y1, D01, 00:00 | Kerbal X (Jebediah) | Kerbin, Launch Pad | 1d 0h |  |  | Landed, Mun |
| T+0:00:04 | Ascent | Kerbin | 2m 52s |  |  | to 70 km, Ap 80 km |
| T+0:00:04 | - Liftoff |  |  |  |  |  |
| T+0:00:13 | - Stage separation (2 pieces) |  |  |  |  |  |
| T+0:00:29 | - Stage separation (2 pieces) |  |  |  |  |  |
| T+0:00:48 | - Stage separation (2 pieces) |  |  |  |  |  |
| T+0:02:57 | - Atmosphere exit |  |  |  |  |  |
| T+0:02:57 | Circularization | Kerbin | 1m 26s |  |  | 84 x 76 km, 0.1 deg |
| T+0:03:56 | - Circularization burn |  | 27s | ~737 |  | 84 x 76 km, 0.1 deg |
| T+0:04:24 | Kerbin orbit | Kerbin | 26m 12s |  |  | 84 x 76 km, 0.1 deg |
| T+0:30:36 | Transfer to Mun | Kerbin -> Mun | 5h 28m |  |  | Mun orbit |
| T+0:30:36 | - Transfer burn | Kerbin | 24s | ~855 |  | Ap 11,480 km, Pe 77 km |
| T+1:21:01 | - Correction | Kerbin | 19s | ~120 |  | Ap 11,100 km, Pe -201 km |
| T+1:21:06 | - Stage separation (1 piece) | Kerbin |  |  |  |  |
| T+2:12:06 | - Correction | Kerbin | 2s | ~9 |  | Mun encounter, Pe 140 km |
| T+4:33:10 | - Entered Mun SOI | Mun |  |  |  | Pe 140 km |
| T+5:58:53 | - Capture burn | Mun | 23s | - |  | 140 x 140 km, 0.8 deg |
| T+5:59:17 | Mun orbit | Mun | 3m 1s |  |  | 140 x 140 km, 0.8 deg |
| T+6:02:18 | Descent | Mun | 22m 49s |  |  |  |
| T+6:02:18 | - Deorbit burn |  | 3s | - |  | Ap 140 km, Pe -20 km |
| T+6:24:11 | - Landing burn |  | 51s | - |  |  |
| T+6:25:08 | - Touchdown |  |  |  |  | landed 3,854 m |
| T+6:25:08 | On the surface | Mun | 1m 54s |  |  |  |
| T+6:27:03 | - End: Landed |  |  |  |  |  |

Summary block: Bodies: Kerbin, Mun / Landings: Mun / Crew of Kerbal X: Jebediah Kerman (aboard) / Vessels: Kerbal X (Landed, Mun) / Debris: 7 pieces.

### A.3 Kerbal X #2 (`bdock-recorded`, second tree): probe separation, rendezvous, docking

The probe separates in Kerbin orbit, not on a leg, so its line opens by its own coast (4.8.3, last
paragraph); the Rendezvous opens at the phasing burn, the first maneuver of the orbit the dock ends
whose coast reaches the partner's orbit (4.5).

| Time | Element | Location | Duration | Spent | Left | Orbit / result |
|---|---|---|---|---|---|---|
| Y1, D01, 00:06 | Kerbal X (Bill, Bob, Valentina) | Kerbin, Launch Pad | 2h 22m |  |  | Orbiting Kerbin |
| T+0:00:00 | Ascent | Kerbin | 2m 56s |  |  | to 70 km, Ap 90 km |
| T+0:00:00 | - Liftoff |  |  |  |  |  |
| T+0:00:13 | - Stage separation (2 pieces) |  |  |  |  |  |
| T+0:00:28 | - Stage separation (2 pieces) |  |  |  |  |  |
| T+0:00:47 | - Stage separation (2 pieces) |  |  |  |  |  |
| T+0:02:57 | - Atmosphere exit |  |  |  |  |  |
| T+0:02:57 | Circularization | Kerbin | 2m 3s |  |  | 95 x 84 km, 0.1 deg |
| T+0:04:37 | - Circularization burn |  | 22s | ~592 |  | 95 x 84 km, 0.1 deg |
| T+0:05:00 | Kerbin orbit | Kerbin | 1h 57m |  |  | 95 x 84 km, 0.1 deg |
| T+0:05:01 | - Separated: Kerbal X Probe |  |  |  |  |  |
| T+0:05:01 | - - Kerbal X Probe | Kerbin | 2h 17m |  |  | Orbiting Kerbin |
| T+0:05:02 | - - - Kerbin orbit | Kerbin | 2h 17m |  |  | 95 x 84 km, 0.1 deg |
| T+2:22:40 | - - - - End: Orbiting Kerbin |  |  |  |  |  |
| T+2:02:32 | Rendezvous with Kerbal X (mission 'Kerbal X') | Kerbin | 20m 5s |  |  |  |
| T+2:02:32 | - Phasing burn |  | 9s | ~17 |  | 117 x 85 km, 0.1 deg |
| T+2:17:15 | - Approach burns (3) |  | 20s | - |  | 117 x 102 km, 0.1 deg |
| T+2:22:38 | Docked to Kerbal X (mission 'Kerbal X') | Kerbin | 1s |  |  |  |
| T+2:22:39 | - Undocked: Kerbal X (mission 'Kerbal X') |  |  |  |  |  |
| T+2:22:39 | Kerbin orbit | Kerbin | 0s |  |  | 117 x 102 km, 0.1 deg |
| T+2:22:40 | - End: Orbiting Kerbin |  |  |  |  |  |

Summary block: Bodies: Kerbin / Crew of Kerbal X: Bill Kerman (aboard); Bob Kerman (aboard); Valentina Kerman (aboard) / Vessels: Kerbal X (Orbiting Kerbin); Kerbal X Probe (Orbiting Kerbin) / Debris: 6 pieces.
