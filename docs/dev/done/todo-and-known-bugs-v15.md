# TODO & Known Bugs - archive volume 15

Entries of the multiplayer line (1.1.0) moved out of `docs/dev/todo-and-known-bugs.md` on 2026-12-27, when main's tidy of that file (#3859) was merged into the branch `multiplayer`. Each says itself that it is done, fixed or closed and names nothing still owed; they are verbatim and in their original order. "Above" and "below" point at the live file as it was then. An entry that is built but still owes a flight or a look stayed in the live file.

---

## ~~W1-LOOP-CLOCK-PATTERN-TOO-NARROW: lane W1-watch-distance-cutoff is red on a loop clock reading a tenth of a second later~~ [FILED 2026-12-22 during the merge of main into the multiplayer line; lane only, no product fault known; FIXED 2026-12-24 on `multiplayer`]

- What: the lane requires `Chain-loop unit owner=0 (...) at loopUT=434\.5` for probe A; the game logs `loopUT=434.61`. The jump goes to UT 21984, loop clock 434.575, and the first evaluation lands a few physics frames after it, so the decimals depend on the frame.
- Fix: widen the pattern a little, to `434\.[5-9]`. The member it names stays pinned, and its window (212.20 to 853.72) is far wider. The seed line beside it already accepts `434\.[0-9]`.
- Main at 8dfecaa848 does not have the fix; the same line there merges cleanly later.

---

## ~~RACE-0-ALT-PIN-FROM-ONE-FLIGHT~~: RACE-0's confirming flight read PARSEK-FAIL on a launch-site altitude window sized from one flight [FILED 2026-11-17 from run `2026-11-17_0317` (PC, scratch build ca454c963, PARSEK-FAIL(expectation)). FIXED 2026-11-17, branch `mp/t-07c-race-0-widen-alt-windows`; harness spec only, not a Parsek defect; third flight `2026-11-17_0340` PASS; low]

The one failing row was `listhandles sites launchSite index=4 name='Crater_Launch_Site' ...
alt=169\.(7[8-9]|8[0-7])[0-9]`: the flight read `alt=169.751`, the first flight `2026-11-17_0035`
read 169.834. Every other row matched. Cause: the RACE-0 windows were pinned from that one first
flight with about +-0.05 m on the altitude, and the stock values of the two flights differ by a
few centimetres. Stock fills each spawn point's cache (`src=cache`) in `LaunchSite.SpawnPoint.SetSpawnPointLatLonAlt`,
called from `PQSCity.Orientate` / `PQSCity2.Orientate`, as `body.GetLatLonAlt` of the spawn
point's float32 `Transform.position`; Orientate writes the site's `localPosition` as a float32
vector about 600 km long (step 0.0625 m) under the rotating body, so each value carries a few
float32 roundings whose sum depends on the body's rotation at that instant (up to about 0.15 m).
Measured between the two flights: altitude up to 0.083 m (Crater), ground position up to 0.10 m
(the space center's longitude). The terrain heights (PQS height in double at fixed lat / lon)
were byte-identical.

Fix: every `alt=` window (spaceCenter and the eleven spawn points) is now the midpoint of the two
flights +-0.30 m, snapped outward to the centimetre; the GlacierLake and MahiMahi longitude
windows (1e-4 deg there is only 0.30 m / 0.68 m on the ground) are the midpoint +-0.5 m on the
ground. Every other lat / lon window kept its pin (margin to both flights at least 3.8 times their
spread and 0.33 m on the ground); the terrain rows are unchanged. Checked offline through
`hlib.evaluate_expectations` with both flights' lines: both PASS (the old spec reproduced the PC's
one red row on 0317); every altitude row moved 1 m either way, both widened longitudes moved 1 m on
the ground, a renamed site and two sites trading places all red, 60 of 60 mutations.

Third flight (PC, same install and build as 0317): `2026-11-17_0340` PASS attempt 1, 52 s
(`flight_efficiency.py` total 45 s: boot 24.4 s, seam steps 6.1 s, post-quit tail 9.3 s). It read
every site value byte-identical to 0317. So two boots of one provisioned install did NOT move the
values; only 0035 (an earlier provisioning, another build) differs from them. The float32 chain
above explains the size of the difference, but "moves between boots" is not what was observed, and
what changed between 0035 and the later pair is not established. Open question, no action owed: if
a later flight on a new provisioning reads a third set of values, record it here.

---

## MP-P2A-PLAYBACK-CATALOG: playback looks recordings up by id through one port, so a second playback lane can answer from its own data [FILED 2026-11-16 for the multiplayer prerefactor P2a (`docs/dev/plans/multiplayer/r0b-prep-playback.md`, P2a-01 to P2a-07). DONE 2026-12-22, all six tasks built: P2a-05 (branch `mp/p2a-05-anchor-resolver-catalog`), P2a-03 done (branch `mp/p2a-03-positioner-catalog`), P2a-04 done (branch `mp/p2a-04-tail-lift-catalog`), P2a-06 done (branch `mp/p2a-06-anchor-world-frame-catalog`), P2a-07 done (branch `mp/p2a-07-map-state-vectors-catalog`), P2a-02 done (branch `mp/p2a-02-engine-catalog`); refactor, no product change]

`IPlaybackCatalog` and its own-timeline `RecordingPlaybackCatalog.Own` (both in
`Source/Parsek/Recording/`) carry each lookup family as a named variant that keeps its search
order. P2a-05 added the pending read, the focus-tree lookup and the
trees-then-pending-then-list recording lookup, and routed `RecordedRelativeAnchorPoseResolver`
through them (trailing optional catalog; null reads `Own`). Proof: `RecordingPlaybackCatalogTests`
(truth table, plus a sweep that drives verbatim copies of the deleted resolver lookups and the
catalog over the same 14 fixtures), fake-catalog cells in
`RecordedRelativeAnchorPoseResolverTests`. In-game `GhostMap` (lane H44)
and `Pipeline-Anchor` (H11) passed on 2026-12-22. P2a-03 added the committed-first containment tree lookup
(`TryFindTreeHolding`, `CatalogTreeOrder.CommittedFirstContainsKey`) and the committed-list
recording scope (`CatalogRecordingScope.CommittedListOnly`), and routed the flight positioner
through them: a `catalog` field from a trailing optional constructor parameter (null reads `Own`),
the relative-anchor focus tree, the Trace-Sep parent lookup, and the pending tree of
`BuildFlightRelativeAnchorResolverContext` (now a catalog parameter). Proof: truth-table rows and
sweeps against verbatim copies of the replaced lookups, a fake-catalog positioner cell. Owed on
the PC: in-game `PlaybackFidelity`, lane H36 (H11 passed on 2026-12-22, LT-1 on 2026-12-24). P2a-04
routed the tail-lift recording lookup (`ParsekFlightGhostPositioner.ResolveRecordingById`)
through `CommittedListOnly` inside its try/catch; `ResolveTailLiftPlan` and
`ParsekFlight.ResolveEffectiveAltitudeWithTailLift` take a trailing optional catalog (null reads
`Own`) and the positioner's three tail-lift calls pass its own. The preview fallback and the
plan caches (keyed by recording id, shared by every catalog) are unchanged, and the tail-lift
file left the ERS allowlist (its last raw read moved into the catalog). Proof: a sweep of the
production lookup against a verbatim copy of the removed walk over 16 fixtures, fake-catalog
plan cells and a source gate on the three calls in `FlightRecorderTerrainTests`. In-game
`GhostPlayback`, lane S1.4, passed on 2026-12-22. P2a-02 (last) is below.

---

## MP-P2A-PLAYBACK-CATALOG, P2a-02 as built: the ghost playback engine reads the catalog [DONE 2026-12-22, branch `mp/p2a-02-engine-catalog`; refactor, no product change; closes MP-P2A-PLAYBACK-CATALOG above]

`GhostPlaybackEngine` holds an `IPlaybackCatalog` from a fourth constructor the others chain to
with `RecordingPlaybackCatalog.Own`. The loop-anchored debris chain takes its tree from
`TryFindTreeHolding(id, CatalogTreeOrder.PendingFirstNonNull, ...)` (pending tree first, then the
committed trees, a non-null value under the id), and the two private lookups in
`GhostPlaybackEngine.SectionPositioning.cs` are deleted. The static coverage helpers around it take
a trailing optional catalog (null reads `Own`, which is what the KSC, map and watch callers want);
every engine instance call and the flight positioner's four calls pass their own.

Three reads of the player's committed trees by tree id stay outside the catalog
(`GhostPlaybackLogic.GetNozzleGlowSplitParent`, `GetHeldDismountTree` / `GetSeatDismountParent`,
`IsCommittedTreeActiveRecording`). The engine reaches the first two for any trajectory at spawn, but
only through `ResolveNozzleGlowHistoryRecording`, which answers null for a trajectory that is no
`Recording`; the others take a `Recording` from the player's own committed list. A rival flight is
no `Recording` (plan R3W-02), so it gets the no-tree answer. A type that made another timeline's
flight a `Recording` would have to revisit them, and `RecordingChainQueries.GetChainPredecessor`
beside them.

Proof: truth-table rows and a 16-fixture sweep against a verbatim copy of the deleted lookup
(`RecordingPlaybackCatalogTests`), fake-catalog cells in `GhostPlaybackEngineTests`, and
`PlaybackCatalogEngineTests` (an IL gate that no engine or positioner call leaves the catalog out,
and the no-tree answer of the three reads). In-game `GhostPlayback` and `Pipeline-Anchor`, lanes
S1.4 (42/40/0/2) and H11 (7/7), passed on the PC on 2026-12-22.

---

## MP-A5-TRAJECTORY-STYLE, R5-03 as built: the ghost playback engine takes build options and a style per trajectory [DONE 2026-12-22, branch `mp/r5-03-engine-build-options`; seam only, no product change]

The engine's last constructor takes two optional sources after `catalog`:
`IGhostBuildOptionsSource` (`Ghost/GhostBuildOptions.cs`) and `IPlaybackStyleSource`
(`Core/PlaybackTrajectoryStyle.cs`, which also holds the style: a color and a label prefix; null is
no style). The player's own engine passes neither, so its ghosts are built and coloured as before.

The options are asked once, when a build begins, and stay on `PendingGhostVisualBuild` for the
frames the build takes. A dropped or unloaded build is never resumed (`DestroyGhostResources` frees
it), so the next one begins anew and asks again; a ghost handed over at a chain seam keeps the
options it was built with. The style is asked only when the fallback sphere is made. Neither is
asked per frame (`PlaybackTrajectoryStyleTests` gates it over the IL). Nothing implements the two
sources yet: the rival lane does (plan R3W-15, R5-09), and R5-04 is the style's next reader.
S1.4 (42/40/0/2), S1.6 (29/17/0/12), H15 (7/7) and H44 (29/10/0/19) passed on the PC on 2026-12-22 on
this branch's build.

---

## MP-A5-MAP-OVERLAY-STYLE, R5-05 as built: Parsek's map markers and trajectory lines can take a style [DONE 2026-12-22, branch `mp/r5-04-map-style`; seam only, no product change]

`MapMarkerRenderer.DrawMarker` / `DrawMarkerAtScreen` and the two line builders of
`GhostTrajectoryPolylineRenderer` (`BuildContinuousMapLine`, `RebuildLineForMode`) take an optional
`PlaybackTrajectoryStyle`. No caller passes one, so in the flight map, the Tracking Station and a
Mission Rewatch an own ghost's icon, label and lines are drawn as before. With a style the icon, the
fallback diamond and the label take its color, the label its prefix (worded like
`ComposeGhostVesselName`), and a line takes half its color as stock does for an orbit line, so both
match the styled ghost's own map vessel.

Nothing colored is shared: a line's color is on its own vertices (decompiled Vectrosity
`VectorLine.SetColor` writes the line's `m_lineColors` and no material), and a marker sets the GUI
color and the label style's color again for each draw. A mode flip destroys a line and builds a new
one, so a caller with a style passes it to `RebuildLineForMode` too. Whether anything ever passes a
style is open: the plan gives a rival its map vessel's own icon (R3W-33, R3W-18) and no path line.

---

## MP-P2A-PLAYBACK-CATALOG, P2a-07 as built: the map's body-fixed anchor pid lookup reads the catalog [DONE 2026-11-16, branch `mp/p2a-07-map-state-vectors-catalog`; refactor, no product change; part of MP-P2A-PLAYBACK-CATALOG above]

`GhostMapPresence.TryFindRecordingByIdForBodyFixedAnchorPid` (`GhostMapPresence.StateVectors.cs`,
L6) keeps its own `IsNullOrWhiteSpace` guard and then calls
`RecordingPlaybackCatalog.Own.TryFindRecording(id, TreesThenPendingThenList, ...)` (committed
trees with a non-null value, then the pending tree, then the flat committed list); its copy of
that walk is deleted. The file stays in `scripts/ers-els-audit-allowlist.txt`: the two
active Re-Fly suppression reads (create time and `TrySuppressStateVectorUpdateForActiveReFly`)
of `CommittedTrees`, the pending tree and `CommittedRecordings`, which the plan leaves for P3,
remain. Proof: three cells in
`GhostMapPresenceTests` pinning the order through `ResolveBodyFixedPrimaryAnchorPid`. In-game
`GhostMap`, lanes H44 and S1.6, passed on the PC on 2026-12-22.

---

## MP-FOREIGN-MAP-POSE: a foreign lane's ghost shows its map icon where its lane says it is [DONE 2026-12-22, multiplayer R3W-33, branch `mp/r3w-33-foreign-map-pose`; no change in single player; flown green on the PC the same day]

The icon placement pass finds a ghost's pose through its committed recording, and a rival's ghost has
none, so off a drawable orbit (pad, ascent, below the atmosphere top, landed) it was always refused
and shown nowhere. `GhostMapVessels` now holds one pose provider (`IForeignGhostPose`, registered and
unregistered by the lane, cleared by `RemoveAllGhostVessels(sceneTeardown: true)` at every scene
exit). `GhostIconPlacementPass.ResolvePose` asks it first, for a pid with a foreign owner only: for an
own ghost that is one lookup in the empty owner table and no allocation. The answer (before start,
recorded, on the orbit tail, past the end; a body and a position) goes through the same mode rules,
Placed writer and record as an own pose; an answer with no body or a position that is not finite is a
refusal, and a foreign ghost with no provider is refused as before.

`GhostMapVessels.BuildLanded` (R3W-17) is deleted with its node builder, its refusal check and
`GhostMapVesselsLandedTests`. A LANDED vessel cannot hold a placed pose: stock `ProtoVessel.Load` puts
its orbit driver in IDLE, so the icon drive that re-applies the pose never runs, and
`VesselPrecalculate.SetLandedPosRot` re-positions it from its own latitude and longitude every tick
(decompiled KSP 1.12.5). Without the landed state it needs a real orbit to propagate, which is
`TryLoadGhostProtoVessel` on a carrier orbit, as the own whole-life ghosts are built. The unused
builder was reachable from one in-game test only.

Proof: `ForeignGhostPoseTests`. Passed on the PC on 2026-12-22: the new GhostMap cell
`ForeignPoseIsDrawn` (S1.6 at 29/17/0/12, with H44's scene skip at 29/10/0/19) and
`RaceRivalLane.LandedMapVesselIsInert`, rebuilt on the orbit build.

---

## RACE-RUNWAY-START-AFTER-UPGRADE: a plane left on a lower-level runway's start spot at a race's site 1 to 3 comes back as a real ship once the runway is fully built [FILED and FIXED 2026-12-23, branch `mp/r2-17-runway-starts`, multiplayer; proven in flight, CLOSED]

- Found by reading when main's fix for the stock KSC (PR 3560, archived as RUNWAY-CIRCLE-MISSES-LOWER-LEVEL-START-SPOTS) was
  merged. That fix knows the first and second level's spots at the stock position alone. On a moved space center the runway circle
  followed the spawn point stock has now, so on the fully built runway it stood 150 m (119 m) west of the planes that had started on a lower level.
- Also wrong before the upgrade: a plane that landed or taxied onto the first level's spot was put away in a race and
  stays in a single-player game.
- Fix: a race's space center is the stock one turned about Kerbin's axis. `LiveHomeSpaceCenter.Resolve` recognises that (pad at
  stock's latitude, runway start on one of the three levels' spots, all turned by one angle, 10 m), keeps the angle in
  `HomeSpaceCenter.TurnedEastDegrees`, and takes the fully built runway's start at every level, as for the stock KSC;
  `LaunchSiteExclusionZones.WithOwnRunwayStart` turns the two lower spots with it. A KSC Switcher site at another latitude or
  heading is as before: the circle is the start spot of the level that stands.
- Tests: `KscPadRetirementTests.Evaluate_RunwayStart_OnATurnedSpaceCenter_IsJudgedAsOnTheStockOne`,
  `ModdedLaunchSiteTests.TurnedStockKsc_TakesTheFullRunwaysStart_AtEveryLevel`. Lane: SITES-3's runway part at site 1.
- Flown 2026-12-23 (stock-tree, SITES-3): `2026-12-23_1654` on the build before the fix (25dcbf77a, DLL sha256 prefix bd3f5826)
  PARSEK-FAIL(expectations) as expected, the plane came back 8 s after the upgrades; `2026-12-23_1707` with it (048de04d4,
  02cc3404) PASS, the plane put away, one space center version through both upgrades.

---

## MP-SNAPSHOT-UNPACK-LIMIT: a snapshot file cannot unpack to more than its header says [DONE 2026-12-22, multiplayer R3E-30, branch `mp/r3e-30-unpack-limit`; no player-visible change]

`SnapshotSidecarCodec` checked a `.craft` sidecar's length only after the whole stream was in
memory, so a small file that declared 1 KB could unpack to gigabytes. In a race such a file comes
from another player. `TryInflate` now fills one buffer of the declared length (16 MiB at most, the
cap the header and the writer already had) and reads one byte more; a stream with fewer or more
bytes is refused with the same reason as before, `uncompressed length mismatch`. No limit was
lowered: a file loads exactly when its declared length is its real one, which was the rule already.
`TrajectorySidecarV2` stops the same way and is unchanged. Proof: `SnapshotSidecarCodecTests` (a
64 MiB bomb behind 1 KB, a length off by one, a cut file, a stream of short reads, a payload of
exactly 16 MiB, and every
snapshot of the committed fixture saves equal to an unbounded read). The rival loader (plan R3W-04)
turns the refusal into an unplayable flight.

---

## MP-RIVAL-HEADER-LOADER: a rival's flights are read from the shared tree file alone [MERGED 2026-12-23 (PR 3503); multiplayer R3W-03, design 7.7; no player-visible change, `RivalStore` calls it (MP-RIVAL-STORE)]

What: `RivalFlightLoader.TryReadHeaders` (`RaceWorld/RivalFlightLoader.cs`) takes the bytes of one tree
file and the standing that names it, and gives one `RivalFlightHeader` for every flight the standing
lists under that tree. It opens no file and adds nothing to a store. The save's own tree reader does
the reading.

Decided in it:

- **One list of keys** (`RaceCore/RaceTreeFile.Shared`): the exporter cuts what it writes to it, the
  loader cuts what it reads to it, so no key outside it reaches the save's reader.
- **A flight this install cannot play costs itself alone** and keeps its row with a reason:
  `newer-format`, `older-format`, `missing-body`, `bad-number`, `bad-time`, `bad-orbit`, `unsafe-id`,
  `duplicate`, `not-in-tree`, `unreadable`. A file that is of no use as a whole (`unreadable`, `too-large`,
  `wrong-tree`, a tree of another format) gives every flight of it that reason.
- **The root and the branch points are not handed to the reader.** It drops a whole tree whose root it
  refuses, and no header asks for either.
- **A flight that does not read still counts as "flown on"**, so the flight before it plays no crash.
- **`bad-orbit`**: the terminal orbit is asked of `StockOrbitLimits`, the same check the flight's own
  files go through.
- **`unsafe-id`**: an id Windows cannot use as a file name (reserved, a dot at the end, a path) is refused
  here again, though the standing's reader refuses a standing that holds one.
- **At most 2000 flights in one mission**, because the reader's time grows with their square.
- **No text over 256 characters** goes to the save's reader (the vessel name, cut to 100, never does): it
  logs some ids whole. Such a flight is `unreadable`, and so is one with a node in a key's place.

Gates: `RivalFlightLoaderHeaderTests` (every committed fixture career through the exporter and back).
In-game cell `RaceRivalLane.RivalHeadersFromScratchTree`, passed on the PC on 2026-12-23. RACE-24
`2026-12-26_2302` was red on it: it still asked for every flight's end orbit, which the file names since
2026-12-24 only for a flight that may leave a ship in space. The cell now asks for none after another ending.

---

## ~~MP-WINDOWS-ONLY-TEST-FAULTS~~: ten tests red on the owner's PC and green in CI [FIXED 2026-12-23, branch `mp/r1-player-name-8`; tests only, but for two Unity calls moved into helpers of their own]

- a decimal comma: `RaceExportSourceTests.TheFlightsThatCount_AndNoOther` prints its numbers invariantly, and
  so do two more that a run of the race classes under a Romanian culture found, in `StandingCodecTests` and
  `RaceExportStandsTests`;
- `RaceLaunchRulesTests.RaceScenarioLoad_SwitchesTheOptionOff` made a `GameParameters`, whose static
  constructor calls Unity: `ParsekRaceLaunchHold.DifficultyOverrideForTesting` gives the settings instead;
- `Race19LaneLogTests` reads `raceoverlay.py` with either line end;
- `SinglePlayerInertnessTests` runs `RaceSitesWorld.TintNewBuilding`, whose Unity calls now sit in a
  `NoInlining` helper. A scan of every method the race classes compile, on the Release build, found one more
  race method that calls Unity itself, `RaceSetupDialog.ReadFields`: the same cure;
- `test_dock_neighbours_fixtures.py`: Windows and Linux round sine and cosine differently, so the six orbit
  elements are compared within 1e-9 and every other byte exactly (`same_bytes_but_rounding`).

---

## ~~SEAM-NEWGAME-BEFORE-START-SAVE: the test tools changed saves before stock had saved the new game~~ FIXED 2026-12-23 [branch `mp/r1-19-content-table`; test tools only, no player-visible change]

RACE-1 read `PARSEK-FAIL(expectations)` twice on 2026-12-23 (`2026-12-23_1138`, `2026-12-23_1140`; logs on the
PC under `logs/flights/RACE-1-2026-12-23_1138` and `_1140`), with four mismatches of one cause: the single-player
save loaded after B's new race save came up with B's race mark. Stock's `SpaceCenterMain.Start` (decompiled, KSP
1.12.5) waits 10 frames in the first Space Center of a save with no flight state and then saves "persistent" into
`HighLogic.SaveFolder`. The `RaceSetup` verb answered after 3 frames, the next `LoadGame` changed the folder inside
that wait, and stock wrote B's game over the single-player save. The flight of 06:26 that day was 27 ms on the
right side of it. A player has to open the pause menu and pick another save within the same 10 frames.

Fix: `TestCommandNewGame.MinReadyPolls` is stock's 10 frames plus 2, for `NewGame` and `RaceSetup` alike
(`TestCommandNewGameTests.Poll_Starting_AnswersOnlyAfterStocksOwnStartSave`).

---

## MP-RACE-CONTENT-TABLE: what counts as a stock part in a race [DONE 2026-12-23, branch `mp/r1-19-content-table`; multiplayer R1-19, design 6.1, 7.2, 7.15; the table is `race-content-1`; no player-visible change]

What: a race can name a table of the stock tech tree and of every countable part with its gameplay
values. `RaceCore/GameplayFingerprint.cs` reads the values, `RaceContentTable` / `RaceContentTables`
hold the tables embedded in the DLL, the in-game `RaceDevTests.DumpRaceContent` (lane RACE-22) dumps an
install and `scripts/race/build_content_table.py` makes the table from three dumps.

Decided in it:

- **Every known version of a part counts** (owner, 2026-12-22, Q-27): stock's, ReStock's, ReStock+'s,
  each taken whole. A module missing from a part is a change, and so is one more of a kind it
  has; a module of a new kind is only named.
- **A race made before the first table names none** and is compared with nothing, for good. Every race
  made since names `race-content-1`, which is frozen.
- **A variant listed twice with the same values counts once** (ReStock+ does it in five structural
  tubes); two of one name with different values are refused by the script.
- **Drag shapes stay in the value list.** ReStock's models give 52 stock parts others, so most of its 79
  second versions are only that, and both versions count.
- **Dumps hold numbers and hashes, no config text:** they are committed and the repository is public.
- **Only KSP's own modules are in a table,** or the tools of the dumped install would be asked of
  every player.

Made from three RACE-22 dumps of build 422c41a58b (stock, with ReStock, with ReStock+), as the plan's
"Making the table" says (`docs/dev/plans/multiplayer/r1-mode-and-setup.md`, R1-19): 63 nodes, 10
resources, 598 parts with 690 versions, 145 KB. These joined the list of values since the first build: an engine's
propellants and a gimbal's range (2026-12-22), and the flow, lift, parachute, heat shield, decoupler and
antenna values and the upgrade blocks (2026-12-23), then, on `mp/r1-19b-value-list` after a review, how a
part holds heat, breaks, floats and passes fuel, intakes, radiators, motors, command modules, what a part
uses, experiments, the base variant, and the stock resources. A changed resource makes every part that
holds or uses it changed. On `mp/r1-followups` (2026-12-23) a panel's `sunTracking`, an experiment's
`scienceValueRatio` and the rate of an SAS unit that stands alone joined, and a key written twice counts
as stock reads it: first line or last, key by key (the plan lists them). `ModuleEnginesFX` counts as `ModuleEngines` (so for RCS), or a visual mod that
renames the one to the other would cost its player every engine. What stays unread, with the reasons, is
in the plan. Last, the same day, what stock reads of an engine's `minResToLeave` and an SAS unit's `RequireCrew`
joined (a resource's `varyTime` did not: only the editor's text reads it), then the `DumpExcess` of what a converter makes, and KSP's physics settings
and nine numbers of every planet (`RaceWorldValues`, dump format 3). **With that the list is frozen.**
The comparison at Create, Join and load is R1-20 (MP-RACE-CONTENT-CHECK).

Gates: `GameplayFingerprintTests`, `RaceContentTableTests`, `scripts/race/test_build_content_table.py`.

---

## ~~MP-LOAD-RULE: in a multiplayer game F9 and Load open only a flight that is not merged yet~~ [DONE 2026-12-24, PR 3722; multiplayer R1-29, design 7.16; lane RACE-28 green]

The owner's ruling of 2026-12-24: a load of an older state takes back flights, flags and firsts that the
others already have, so "allowing loading and quick loading only if it's done from the current unmerged
session". Design 7.16 has the rule, the reasons and every case.

How it is made: `RaceCore/RaceLoadRule.cs` compares the parsed save with the running game: the same race
and player, made in a flight, and every merged recording of the running game in it as merged, by id and end.
`Patches/RaceSaveLoadGuardPatch.cs` asks it in the two stock methods in which F9 and the Load windows end,
before stock has changed anything. Nothing new is saved. Rewind, Re-Fly, Revert and the main menu do not come
through there. The harness's own `LoadGame` does not either, so RACE-6 still plays on from an older save, as a
player who swaps the file by hand could.

Proof: xUnit `RaceLoadRuleTests`, `Race28LaneLogTests`; in game RACE-28-older-saves-refused (category
`RaceSaveLoad`), green on its first flight `2026-12-24_2210`.

---

## ~~RACE-PAD-PROBE-NEVER-SHARED: a mission that let a part go on the pad was never shared~~ [FIXED 2026-12-24, found by RCI-4 and RCI-3 on their first flights, `2026-12-24_0217` and `2026-12-24_0220`; race saves only]

A probe decoupled on the pad that stays there is committed as SubOrbital with an end orbit of semi-major
axis 0 (`CaptureTerminalOrbit` stores what the vessel's orbit holds). The save's own ghosts read that as no
orbit. The exporter asked it of `StockOrbitLimits`, called it `bad-orbit` and held the whole mission for
good: no rival ever got it, and nothing told the player.

**Fix:** `RaceTreeProjection` leaves out an end orbit that stock cannot solve, and the flight is shared
without it. No reader could have drawn it. The reader still refuses one that arrives. Gate:
`RaceExportSourceTests.AnEndOrbitNobodyCanSolve_IsLeftOut_AndItsMissionIsShared`.

---

## ~~RACE-SHARE-GIVEN-UP-IN-FLIGHT: a share whose files a save rewrote waited for the end of the flight~~ [FIXED 2026-12-24, read in RCI-3's green flight `2026-12-24_0242`; race saves only]

A commit in flight starts a share, and the game's own save right after it can write the same recordings
anew. The files just made then belong to an old content hash, the exchange found them missing, gave up and
waited for the next change of the timeline. In a flight there is no poll, so a mission committed in flight
could wait until that flight ended (11 s in RCI-3, where a discard came next). **Fix:** `RaceSyncDriver`
looks again a second later. Gate: `RaceSyncTickTests.FilesThatAreMissingInAFlight_AreMadeAtTheNextLook`.

---

## ~~RACE-LEFTOVER-AT-THE-REWIND: after a merged Re-Fly and a load, a share told rivals of a ship that never stood~~ [FIXED 2026-12-24, read in RCI-5's green flight `2026-12-24_0246`; race saves only]

A merged Re-Fly keeps the flight up to the rewind and replaces the rest. `StandWindowQuery` looked for a
later piece of that flight among the effective recordings only, did not see the replaced one, and took the
kept part for a flight's end. In the session of the merge the kept part has no vessel snapshot and nothing
came of it; after a load it has one, and the next share named a ship left standing for the 1.4 s until the
Re-Fly's first sample (and was a share more than needed). **Fix:** it asks for later pieces among all
recordings of the mission, as the end spawn does. Gate:
`StandWindowQueryTests.AFlightCutByAReFly_LeavesNothingAtTheRewind`.

RCI-5's next flight, `2026-12-24_0258`, shared a mission twice for a second reason: a cold load works out
the end orbit of a predicted crash from its last segment, and the shared tree file named it from then on.
**Fix:** the file names an end orbit only for a flight that may leave a ship in space, the only one a reader
uses it for. Gate: `RaceExportSourceTests.TheEndOrbit_IsSharedWhereAShipMayStayInSpace`.

RCA-1's flight `2026-12-24_0324` did it once more, for a middle piece of a flight: such a piece has no ending,
and a load gives it an end orbit too. **Fix:** a piece without an ending counts only when its mission does not
fly the vessel on (`StandWindowQuery.GoesOnInItsMission`). Gate:
`RaceExportSourceTests.TheEndOrbitOfAPieceWithoutAnEnding_IsSharedOnlyWhenItIsTheLast`.

---

## MP-RACE6-FINDINGS: a message in flight about flights that have not left yet, and a saved flight that waits [FIXED 2026-12-23, branch `mp/r3e-20-heal`, #3581; found with RACE-6; multiplayer R3E-17, R3E-22; race saves only]

Both were fixed in #3581: `SyncMemory.Left` keeps what left until the flight is over, and `HasUnsavedFlight` shares a
flight a second after its files are saved (`RaceSyncImportTests.WhatLeftDuringAFlight_IsSaidAfterIt` and
`AFlightWhoseFilesAreSavedLater_IsSharedASecondAfterTheSave`). As found:

1. **"N shared flights left the game" is shown in a flight.** `RaceSync.Export.cs` adds it whenever a new own
   standing without them is written, and `RaceSyncDriver.Post` shows every message in every scene. A player who
   loads a quicksave in flight and commits there reads it during the flight, while the shared folder still has
   the flights until the flight scene ends. Design 7.5: told once, after the load.
   **Fix:** keep it in the result until a run outside a flight, or until the standing is copied out.
2. **A commit whose files are saved later waits.** `EffectiveState.ContentToken` reads ids, ends and ledger
   rows, not `Recording.FilesDirty`. A flight held as `files-dirty` is therefore not looked at again when the save
   clears it: at the Space Center it waits for the next minute's poll, and holds the import so long
   (`own-flight:files-dirty`); in a flight, which has no polls, until something else changes or the scene ends.
   It loses nothing. **Fix:** let the token count the unsaved flights.

Three more were found and are right in the joined code, each now with a test there: a newcomer or a fifth player
who flew before the first import still gets it, an import that a scene cut off does not keep `Leave` busy, and a run
without an import keeps the rivals on the board.

---

## ~~RECORDING-ID-CHECK-OS-DEPENDENT~~: the recording id check depended on the operating system [FILED 2026-11-16 from the multiplayer analysis (section 10) and plan `docs/dev/plans/multiplayer/r0b-prep-small.md` P7-01, by code reading. FIXED 2026-11-16, branch `mp/p7-01-id-check-floor`; xUnit; no lane needed; low (no producer or committed save carries such an id)]

`RecordingPaths.ValidateRecordingId`, which guards every sidecar and rewind-point path built
from an id, refused the chars `Path.GetInvalidFileNameChars()` reports: 41 on Windows, only NUL
and `/` on Mono for Linux and macOS. So `rec:id` passed on Linux and failed on Windows, and an id
read from a file written elsewhere was judged by the reader's platform.

Fix: the pure check moved to `Core/SafeFileId.cs` (`Check`, `IsInvalidChar`) with a fixed set,
the 41 Windows chars (NUL, 1 to 31, `" < > | : * ? \ /`), plus the `..` rule; it calls no
`System.IO` and compares ordinally. `ValidateRecordingId` keeps its name, callers, log texts and
levels and maps the verdict. Nothing changes on Windows; a space, a dot and non-ASCII letters
still pass. Tests: `SafeFileIdTests` (each verdict, all 41 chars, the set exact over every char,
`:` refused on any host, the produced shapes, culture independence, and every recording and
rewind-point id in the committed fixtures accepted); `RecordingPathsLoggingTests` pins `:`.

## ~~MP-DEBRIS-LIMIT: a multiplayer game does not fill up with debris~~ [DONE 2026-12-26, PR 3848; multiplayer R1-30, design 7.12]

The owner's ruling of 2026-12-26: debris may not pile up in a long multiplayer game, "100 for everyone".
Stock's "Max Persistent Debris" does it, but it is a setting of each player's KSP and can be turned off.

Fix: in a race save `FlightStateGhostBudgetPatch` holds the number to `RaceDebrisLimit.MaxVessels` for the one
build of the save state and restores the player's afterwards; the map ghosts are added on top as before. Only
debris is dropped, the oldest first, and no recording changes.

The review found that stock then flies the wrong vessel: Fly, a far Switch-To, the alarms and the launch site's
"go to" save first and pass the vessel's place in the live list, where the debris left out of that save still
counts (decompiled 1.12.5, `FlightDriver.StartAndFocusVessel` and its callers; stock does it at its own 250).
`RaceVesselFocusPatch` looks the vessel up in the saved list, in a race save only, and keeps a debris piece that
is itself flown or about to be.

Proof: xUnit `FlightStateGhostBudgetPatchTests`, `RaceVesselFocusTests`; in game RACE-28-older-saves-refused, which
runs with stock's limit off and requires the line `race debris limit, MAX_VESSELS_BUDGET -1 -> 100` (green
with the focus fix, `2026-12-26_2302`), and the new cell `FlyReachesItsVesselPastTheDebrisLimit` on
RACE-24-rival-cells-orbit (green `2026-12-26_2316`).

