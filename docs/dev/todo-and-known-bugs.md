# TODO & Known Bugs

This file holds only work still to do. Finished entries move to an archive volume in `docs/dev/done/`; look an older id up there:

- `done/todo-and-known-bugs-v1.md`: before bug #272 (225 bugs, 51 todos).
- `done/todo-and-known-bugs-v2.md`: #272 to #303.
- `done/todo-and-known-bugs-v3.md`: up to #461, the v0.8.2 bug fixes. Archived 2026-04-18.
- `done/todo-and-known-bugs-v4.md`: #462 to #569, v0.8.3 and v0.9.0. Archived 2026-04-25.
- `done/todo-and-known-bugs-v5.md`: #570 to #640, v0.9.1 and v0.9.2. Archived 2026-05-10.
- `done/todo-and-known-bugs-v6.md`: v0.9.3 and the first half of v0.10.0. Archived 2026-06-05.
- `done/todo-and-known-bugs-v7.md`: v0.10.1 to v0.10.3 (logistics, missions, the map rewrite). Archived 2026-07-09.
- `done/todo-and-known-bugs-v8.md`: v0.10.4 and the automated testing build-up. Archived 2026-08-29.
- `done/todo-and-known-bugs-v9.md`: v0.10.5 (stock screen reservations, the window refresh). Archived 2026-10-06. A full snapshot.
- `done/todo-and-known-bugs-v10.md`: v0.10.6 (load restores the save, Re-Fly ledger rules). Archived 2026-10-24. A full snapshot.
- `done/todo-and-known-bugs-v11.md`: v0.10.7 to 1.0.1 (the 1.0 save format, the ledger's event identity). Archived 2026-11-06 and 2026-11-07. A full snapshot; it also holds the parked plans PLAYER-LOOPING-REMOVAL and GLOOPS-EXTRACTION.
- `done/todo-and-known-bugs-v12.md`: 1.0.1 to 1.0.5. Archived 2026-12-14.
- `done/todo-and-known-bugs-v13.md`: the todo close-out. Archived 2026-12-22 and 2026-12-23.
- `done/todo-and-known-bugs-v14.md`: the 1.0.6 work on loops, routes, watches, the map and mods. Archived 2026-12-26.
- `done/todo-and-known-bugs-v15.md`: the finished entries of the multiplayer line (1.1.0). Archived 2026-12-27.

An entry that is only partly done stays here with what is left, and its full text is in the volume it names. Small cases left by finished entries are collected at the end, under LEFTOVERS-OF-FINISHED-ENTRIES-2026-12-26.

On the branch `multiplayer` its own entries (MP-, RACE- and the few beside them) stand as one block after main's, before the leftovers. BUILT there means merged into that branch; what an entry still owes is in its text.

---

## BREAKUP-EXPLODES-THE-WHOLE-SHIP-EACH-STEP: a replayed ship that breaks up piece by piece explodes whole at every step and appears again smaller [FILED 2026-12-26 from the same log; recorder and ghosts, visual, medium; OPEN]

- Seen: the Poll probe over Jool. Its recordings of 9, 8 and 6 parts (1f78f54f, e5c6c9ac, 34dbbcc7) end Destroyed one after the other within 3 s, each with an explosion of all its parts, and then 8, 6 and 5 parts are drawn again. One or two parts were really lost each time.
- Cause: when the root part is lost KSP makes the remains a new vessel with a new id. The old vessel counts as destroyed, although its split point says that the parent goes on (`parentContinues = True`).
- Way out: at such an end explode only the parts that no piece starting at the same moment carries on. The recordings hold what is needed (the pieces' part ids), so old flights would profit too.

---

## REWATCH-RETURN-READS-EVERY-RECORDING: coming back from a rewatch reads all recordings again, and so does the save after it [FILED 2026-12-26 from the same log; rewatch, performance, medium; OPEN, not part of SAVE-FREEZE-MANY-RECORDINGS]

- Seen with 667 recordings: 24 s to come back, of which 13.6 s is the load and 11.7 s of that reads recordings that the restore had just reported as unchanged. The next save took 6.7 s because it checked every file again.
- Cause: the return counts as a cold load (`coldReason=rewatch-return`), and the change of save folder there and back clears the stamps of files already checked (`DetectSaveFolderChange`, `SidecarVerifiedStamps`).
- Way out: keep the recordings in memory, or at least the stamps, for the files that the restore left alone.

---

## FAR-WATCH-PICTURE-ROLLS-IN-CLOSE-FLYBYS: the picture rolls when a watched ship passes close to a moon and again when it leaves [FILED 2026-12-26 from the same log; far watch, visual, low; the owner's choice, OPEN]

- Seen: at Bop the picture turned by 90 degrees and 1.8 s later by 96 back; at Laythe by 132 and 175, at Vall by 34.
- It is the written rule (`design-far-watch.md`, taken from stock): below half the body's radius the picture is level with the horizon, above it with the stars.
- Way out, if the owner wants it: stay on the stars for a pass that meets neither the air nor the ground.

---

## FALSE-MISSING-SCIENCE-ON-A-SECOND-COMMIT: a flight that goes on from a committed one logs an error about missing science that is not missing [FILED 2026-12-26 from the owner's Duna flight; career log only, no value changes, low; OPEN]

- Seen (`logs/flights/steam-2026-12-26_1644/KSP.log` on the owner's PC, 16:30:14): `Earnings reconciliation (sci): store delta=104.1 vs ledger emitted delta=0.0` and an ERROR dump, for the recording 97621382 of "Duna 6 - RL Probe". The check after the ledger walk in the same frame found no mismatch, and the science total stood right.
- Cause: the flight went on from the committed recording, so its tree was committed a second time. The recording's three transmissions (32.9, 21.9 and 49.3) were already in the ledger, so this commit added no row for them. `ReconcileEarningsWindow` still counts their events on the one side and only the rows of this commit on the other.
- Way out: count an event whose row is already in the ledger for the same recording on both sides, or skip a recording that this commit kept whole.

---

## TIMELINE-FIRST-ROW-NUMBERS-CUT-OFF: the Timeline's first readable row can lack Funds and Science [FOUND 2026-12-26 in the LLS-1 pictures; GUI, display only, low; older than 1.0.6; OPEN]

- The first row in view prints both numbers also when they equal the row above. A row counts as in view from half a pixel on, so while only a few pixels of it show, the numbers stand where they cannot be read.
- Fix: count a row as the first one only when its text can be read (`VisibleRowWindow.Row`, `AtFirstRowInView`).

---

## LIST-WINDOW-HITCH-EVERY-5-S: one frame of about 130 ms every 5 seconds or so with the Missions window open [FOUND 2026-12-26 in the MWS-1 flight; GUI, frame rate, low; cause not proven; OPEN]

- MWS-1 on the fix: `passMsMax` 128 to 130 in each of three 5 s windows, `frameMsMax` 139 in 600 frames, everything else at 17 ms.
- Likely the game's memory clean-up: `gcGen0=1` in that reading and in main's (120 frames, longest 81.5 ms), none with the window closed, on a heap of about 2.4 GB. Unity's own GUI calls take memory for every control on every pass.
- The `Missions tab:` line and its three siblings now say the memory a pass takes (`passKbAvg`) and how many clean-ups ran inside one (`passGcs`). Read them in the LLS-1 flight before changing anything.

---

## EMPTY-REFLY-LEAVES-A-ROW: a Re-Fly merged before it recorded anything stays as an empty second row of the ship [FOUND 2026-12-26 by lane RF-25; the same in 1.0.5; Re-Fly merge, low]

- After such a merge the Recordings tab shows a closed block, `<ship> (2)`, with the ship's own row (and its `Fly`) inside and a recording with no points beside it. Its span runs from UT 0 to the merge. The attempt replaced nothing, and the Rewind Point and `Fly` stay.
- Cause: `PruneZeroPointLeaves` takes the empty attempt out of the tree, and `MergeJournalOrchestrator.MigrateActiveReFlyForkIntoCommittedTree` puts it back 0.2 s later, because the attempt is still in the committed list. It also gets one crew row in the ledger, for UT 0 to the merge.
- Fix: conclude a retired empty attempt through `SupersedeCommit.ConcludeRetiredProvisional`, as when it is missing from the committed list, instead of the journaled merge. That changes which steps the merge runs, so it waits for the version after 1.0.6. Then RF-25 expects four recordings and can read the button after act 3.

---

## MISSIONS-ROW-OF-A-MAIN-SHIP-HAS-NO-FLY: in the Missions tab a main ship that goes on as a new recording after the separation shows no Fly and Seal [FOUND 2026-12-26 by lane RF-25; the same in 1.0.5 for Stash; Missions tab, low]

- Seen on the injected B9 split: the upper stage is drawn on the launch's row, `B9 Stack`, and that row asks for the buttons of the launch's first recording (`MissionVesselRow.InteractHeadId`), which is no slot of the Rewind Point. The Recordings tab has the ship's own row and shows both buttons.
- Not affected: a launch that keeps its recording through the separation, also when it was cut in pieces. An undock at another mission's station already hands the row to the ship's own run. By the code a crashed main ship of this shape has the same gap.
- To decide: point the row at the run it ends on, and check first which real separations record this way.

---

## LOOP-BURN-PLACE-BY-ROUNDING: where a looped ship burns for the next moon can be picked by the last digits, thousands of seconds apart [FILED 2026-12-25 from the 1.0.6 release trial; mission loops and supply routes, low; computed, not looked at in the game; OPEN]

- `MoonBends.Aimed` tries several places on an orbit for the corrected burn and keeps the cheapest. On a round, level orbit they all cost about 0 m/s, so the rounding picks one.
- Seen on a made-up flight of `StationOnTheWayTests`: the first launch's piece ends at 221,101 s on Windows .NET and at 226,484 s on mono, two passes of its station apart. Both keep the rules: the ship meets its station either way.
- Partly built 2026-12-26 on main: `MoonBends` takes a later place only when its burn is 0.1 m/s cheaper. Open: `MoonWay` (`TryFlyStraight` and the two like it) still takes the stretch of the coast with the least burn, however small the difference. The same limit there may move burns of many flights, so the moon and station lanes would fly again.

---

## FORGED-FLIGHT-TIMES-BY-ROUNDING: the last digits can decide when a made-up test flight burns, up to hours apart [FOUND 2026-12-26 by the full Windows suite; test tooling only, no player sees it; FIXED for `tylo-vall-laythe-landing`, OPEN for the others]

- `FlightForge.Search` looks for the cheapest times by steps. An orbit points the right way once a lap, so a burn wanted a little earlier or later is often the same burn, and the two costs differ only in their last digits (1e-11 m/s). Which one is taken decides where the search goes on. The game's own planning has no part in it: with another solver in place of the game's the same step appears, and its plan for the same flight moves by under 1e-9 s.
- ~~Fix:~~ `ForgedFlights.Entry.TakesLevel` takes such a step always (up to 1e-7 m/s dearer). Set for `tylo-vall-laythe-landing`, whose times stay as they were (FFL-26 flies them). Before, a change of 1e-14 in the solver's input moved its end by 151 s.
- Open: a dozen other flights depend on the digits the same way, among them `kerbin-station-mun-ground-and-back` (5,040 s), `kerbin-station-mun-base-and-back` (9,134 s), `kerbin-mun-minmus-landings-and-home` (2,897 s) and `kerbin-station-mun-ground-kerbin-station` (2,590 s). The rule for all of them would move about ten flights for good, so the waits of FFL-25 and FFL-57 and the tables would have to be read again.

---

## LOAD-SLOW-MANY-SAVES: loading a career of 648 recordings and 92 saves takes Parsek 6 to 13 s [FILED 2026-12-26 from the owner's play log; performance only; open]

- `OnLoad` 12.3 s at the first load of a run, 13.0 and 6.3 s at two loads from disk later, 4.4 s entering the Tracking Station with a commit.
- First load: 5.6 s read the 648 recordings (8.6 ms each), 6.1 s read all 92 save files of the career to see which kept file versions they still name (`ParsekFileCollector.ScanReferrers`). The second part is remembered while the game runs (1.4 s with 7 changed saves), not between runs.
- Ideas, not decided: keep the list of names per save file on disk, next to its length and time; read the recordings of finished flights only when something needs their path.

---

## TAIL-SEED-ZUP-TURN-ON-THE-MAP: a ghost's map orbit made from its last recorded frames may be turned by the world axes' own angle [FILED 2026-12-26, found with TAIL-SEED-ROTATION-DRIFT-AT-SPAWN; map and Tracking Station, low; read from the code only, not seen]

- `OrbitReseed.TryFromHistoricalLatLonAltAndRecordedVelocity` lifts the last frames to the frame of their own moment (longitude plus the body's rotation angle), which is already the frame stored orbits use. It hands them to stock's `Orbit.UpdateFromStateVectors`, which takes positions in the world axes of now and turns them by `Planetarium.Zup` once more. The node is then off by `Planetarium.InverseRotAngle`, which is zero only until the first flight below a body's inverse-rotation altitude in a session.
- Readers: the map-presence tail seed (`TailSeedUse.MapPresence`) and the orbit-raise gap glide. No real ship.
- Fix idea: `BallisticExtrapolator.CreateSegmentStoredFrame` over the same lifted pair, as the spawn seed does now. First measure it: compare the drawn orbit with the frames in a session that has flown below 100 km over Kerbin.

---

## SPAWN-WITHOUT-ANY-STORED-ORBIT-DRIFTS: an Orbiting recording with no terminal orbit spawns where its last point is, whatever the time [FILED 2026-12-26, found with TAIL-SEED-ROTATION-DRIFT-AT-SPAWN; spawn, low; read from the code only]

- Such a recording does not take the orbit route (`ShouldUseRecordedTerminalOrbitSpawnState` needs a terminal orbit). It spawns at its last point's latitude and longitude at the moment of the spawn, so a wait puts it off by the whole way it would have flown.
- Three of the committed fixtures' 262 Orbiting recordings are like that, all `b9-upper-b` copies in the refly-midsession-saved family.
- Fix idea: let the last coast frames give the orbit there too.

---

## LOOP-BASE-AND-BACK-WITH-A-PROBE-NOT-A-TOUR: a loop to a base on another planet and back that lets a probe go is not timed as a flight there and back [FILED 2026-12-26, computed; mission loops, low; OPEN]

- KSC to a Duna base and back flies one ship at every window. When it lets a probe go on the way, `MissionTour.Place` takes the line of the ship that does not come back as the flight, so the way home is not read. The loop then launches as before that fix.

---

## GHOST-MAP-SITUATION-FLIPS-WHILE-ITS-LINE-IS-FADED: a looped ghost on an open orbit whose map line is faded out changes its situation about ten times a second [FILED 2026-12-25 from FFL-97 `2026-12-25_1648`; map, low, nothing seen by the player]

- The log shows 445 `Ghost map vessel situation owned` lines in 12 s for the Pol probe after its pass, SUB_ORBITAL and ESCAPING in turn. The situation is read from the orbit of the ghost, and that has two writers while the line is held faded out (`lineRule=held-faded-out`): the icon stands on a carrier orbit made for its place (`Placed reseed`, below the ground of Jool, so SUB_ORBITAL), and every tenth of a second the segment update puts the real, open orbit back (ESCAPING).
- No event is fired (the policy writes both fields), the icon stays where it belongs. From the code it is not new with the probes: it needs only an open orbit and a faded line (not looked for in older logs). The real orbit is put aside and restored when the line shows again.
- Seen again 2026-12-26, wider than the title: in the owner's Jool rewatch (`logs/flights/steam-2026-12-26_1850-jool-rewatch-done/KSP.log` on the owner's PC) it made 35,965 log lines, on ghosts whose line was not faded too. A second cause: when the game draws more than one frame in a physics tick, the time step is zero, the velocity taken from two places comes out as zero (`GhostIconPlacedWriter.FiniteDifferenceVelocity`) and is replaced by 0.5 m/s eastward (`GhostIconPlacement`), so about every second frame the ghost has a wrong orbit. The icon stands right.
- Way out: let the segment update leave a placed carrier alone, or log and resolve the situation from the orbit put aside. For the second cause: keep the last velocity when the time did not move on.

---

## LOOP-RELEASED-SATELLITES-LEAVE-EARLY: in a loop, satellites released from one carrier leave the map long before the carrier [FILED 2026-12-25 from lane SAT-1; loops, question for the owner, after 1.0.6]

- What happens: SAT-1 lets go of four satellites at UT 420.8 and commits at UT 900. The commit cuts each satellite's quiet coast 10 s after its last event (`TrimBoringTail: trimmed 'Kerbal X Probe' ... from endUT=900.0 to 430.9`, run `2026-12-25_1413`). The carrier keeps its whole recording to UT 900.
- What the player sees: in each run of the loop the satellites are drawn from 2.8 s to 12.9 s after its start; the carrier flies on alone to the end, 8 minutes. After a rewind all five become real ships in the right place, so nothing is lost there.
- Question: should a released ship stay on the map in a loop for as long as the mission's run lasts?

---

## LOOP-MOON-OF-A-MOON-LANDING-JUMPS: a loop from a moon of a moon to a landing on another moon jumps before it comes down [FILED 2026-12-25; loops, low, Outer Planets only]

- `tal-ground-polta-landing` (Tal goes round Wal) leaves Wal up to 0.44 of its sphere off, and jumps up to 1.7 km where its last orbit round Polta ends and the recorded way down begins: the ground of Polta is up to five degrees off there (`TransitedBodyRotationMode.Loose`). It launches every 6.06 million seconds, where the stricter mode left 21 years between two launches.
- No tour covers a start from a moon of a moon (`MoonTour`), so whole periods time it.
- A way out was built and measured, and left out as no other flight of the matrices needs it: pin the launches to what the ship touches and turn the way in to the ground (commit b15c299c80 of PR 3739, `MissionLoopUnitBuilder.WayIn.cs`).

---

## LOOPS-SHIP-AT-EVERY-WINDOW: a flight between planets that is longer than its window skipped windows [BUILT 2026-12-24 for loops and supply routes, every lane green; OPEN: the small cases below; loops and supply routes, low]

- The first build of a loop that starts on slowly turning ground (Moho) takes about 0.33 s for each ship, once per session (6 s for 19 ships), and the Missions window's next launch as much again once.
- One made-up flight (`minmus-station-bop-station`): the fourth ship finds no turn on its window, leaves on whole orbits of Minmus and steps 158 km just after the undock.
- Rare: a save loaded while a route's start station is off its orbit has no kept clock, so a dock due in the next weeks is lost, and the window count can shift by one.
- By design: a flight past several planets keeps one ship, and everything round one planet keeps one ship at a time.

Full history: `done/todo-and-known-bugs-v14.md`.

---

## LOOPS-FOLLOW-STATIONS: looped missions leave when their stations are where the flight needs them [BUILT 2026-12-24 and 25, every lane green; OPEN: the cases below; mission loops, low]

- With a ghost for one station only the other should be timed, and with two the loop may leave at any time (owner, 2026-12-24 11:16). Such a loop still leaves at the launches of the recorded orbits.
- Small: a loop whose station was moved while a ship was under way finishes that run on its old clock, but a load in the middle of the run forgets it and the ship moves once (2,043 s on LSD-25's first flight, `2026-12-25_0117`). Keep the launch in the air over a load, as a route does, or accept the one move.
- Not covered: a flight that starts at a station and only lands, when that station was moved along its orbit since; it is left where the recording had it.
- Keep the older timing: pairs tilted alike by 1.5 degrees or more, and a loop with a ship on the ground or in the air, or another ship that has to be somewhere while this one waits docked.
- On to a third station has no lane on a recorded flight: the stations of `station-trio-recorded` line up too rarely (FFL-105 flies a made-up one).
- Chosen by us, the owner may change it: an interval nobody set (10 s, Auto 30 s) asks for no copies (`MissionLoopUnitBuilder.UntouchedIntervalAsksForCopies`).

Full history: `done/todo-and-known-bugs-v14.md`.

---

## LOOP-STATIONS-OF-TWO-PLANETS: looped missions and supply routes between planets leave and meet the real stations [BUILT 2026-12-24, lanes FFL-34 to FFL-38, IR-16 and IR-18 green; OPEN: the shapes below; mission loops and supply routes, low]

Still at the edge of the other planet, or not timed:

- a station there on an orbit more than about 2.5% stretched (`station-off-the-turn`): most launches jump at the edge;
- a start at a station on an orbit more than about 2.5% stretched: it leaves on whole laps, and more than half of the launches jump by the whole space of the launch planet at its edge. The same for some launches from a station tilted by more than about 60 degrees that the ship turned hard away from;
- a third station at the other planet;
- a flight that comes up from the ground to a station first and docks twice before it leaves the planet, comes down there again, has its way up and way on in one recording, or goes to a station that passes too rarely over its site: the log says which, and it keeps its older timing.

Full history: `done/todo-and-known-bugs-v14.md`.

---

## LOOP-MAP-MARKER-OFF-A-GUIDED-WAY-IN: near a station of another planet that the recording did not see, the map shows the looped ship up to 12 km from where it is drawn [FILED 2026-12-25 from `MarkerMatrixTests` with LOOP-STATIONS-OF-TWO-PLANETS; map view and Tracking Station, low; OPEN]

- Only for the last quarter of a lap before the dock (about 15 minutes at Duna), and only when the recording holds no station beside the ship. In flight the ship is led onto the real station (`StationApproachGuide`); the map's line, icon and marker stay on the ship's own turned orbit and end at the dock.
- `BesideStationPaths` moves recorded samples, but most of such a way in is a coast, which the map draws as an orbit. Moving the few samples between the coasts alone would make the marker step 10 km there and back, so nothing is moved.
- Fix: a coast on a guided way in is drawn from samples made for it, placed along the live station's orbit as the flight scene places the ship.

---

## MAP-ICON-BESIDE-A-TRIMMED-RECORDING: a ship recorded beside a station or probe gets no map updates once the other one's recording has ended [FILED 2026-12-26 from lane FFL-123's first flight `2026-12-26_1254`; replays, loops and routes on the map, low; OPEN]

- The recording of a ship that only coasts is cut to about its first 10 s (`RecordingOptimizer.TrimBoringTail`), also when another ship's recording is written relative to it for longer. The map pass then finds no place for the anchor (`relative-anchor-unresolved: reason=anchor-out-of-recorded-range`, `update-state-vector-skip ... reason=anchor-not-found`) and skips the update.
- Real recordings have it: after the undock from a station in `station-direct-recorded` (98 s), `station-phasing-recorded` (100 s), `station-stay-recorded` (69 s), `station-trio-recorded` (165 s and 71 s), `interbody-route-recorded` (13 to 36 s). FFL-123: 48 s, on both launches.
- What the player sees, read from the code and not looked at in the game: the icon should not stand still. A skipped update leaves the map ghost on the orbit it had (`UpdateGhostOrbitFromStateVectors`), and it coasts on along it. It can be wrong when the ship burns in those seconds (the icon stays on the old orbit until the section ends), and missing when the map ghost is first made in them (`CreateGhostVesselFromStateVectors` finds no place either). The ship in the flight view is drawn from its body-fixed samples and is not touched.
- Fix: in `ResolveStateVectorWorldPosition`, when the anchor does not resolve, take the section's own `bodyFixedFrames`, as is done for parent-anchored debris and sections beside another tree's ship.

---

## LOOP-LEAVES-A-STRETCHED-STATION-ACROSS: a looped ship that undocks from a slightly stretched station drifts 25 to 38 km across to its own path [FILED 2026-12-24 with LOOP-STATIONS-OF-TWO-PLANETS from its unit tests; computed, not looked at in the game; mission loops, low; OPEN]

- The same at the station the flight starts from or goes up to: 27 to 34 km across about 10 s after the undock, from one stretched by 1 to 2% or tilted by 1 degree.
- On an orbit 2% stretched the station stands lower or higher than the turned recording has it. The approach takes that up before the dock; after the undock `StationLeaveBlend` spreads it over the recorded stretch beside the station, which is short. Same cure as LOOP-LEAVES-ITS-SECOND-STATION-WITH-A-STEP.

---

## LOOP-LEAVES-ITS-SECOND-STATION-WITH-A-STEP: a looped ship steps onto its own path when it undocks from the second station of its flight [the 7 to 50 km FIXED 2026-12-25 (1.0.6), lane FFL-44 green; OPEN: the smaller steps below; mission loops, low]

- 230 to 600 m on `station-direct-recorded`, `station-phasing-recorded` and `station-trio-recorded`: the real station's orbit is not quite the recorded one, and these flights recorded nothing beside the station to spread the difference over. Rows: `LeavesB` in `SituationMatrixTests`.
- 0.3 to 3.2 km sideways in ten seconds from a station tilted by 0.1 degree or more (FFL-44): the station's plane is not turned with the flight. A made-up third station tilted by 20 degrees: up to 96 km.
- 54 km round Eve (eccentricity 0.01) and 131 km round Kerbin (0.03) from a stretched second station; measured 2026-12-24, not looked at again since.
- 52 to 84 km on most launches of a loop from a Bop base to a station 1,000 km over Tylo, about 10 s after the undock; not traced.
- With the station moved or lost, the recorded docked pair steps by the changed stay in the middle of it (12 km on `station-trio-recorded`).
- Rare: with near-identical orbits, where no launch meets the third station, a rebuild can choose another next launch (`LadderEvaluatePin` falls back to `LadderSearchLeg`). A run in the air that lasts years can be dropped when its station is moved (`LoopTryLaunchIn` skips its era).

Full history: `done/todo-and-known-bugs-v14.md`.

---

## B9-SXT-VEN-PARTS: support B9 Aerospace, SXT Continued and Ven's Stock Revamp [DONE for the player 2026-12-25, PP-58 to PP-61 green; OPEN: two faults of the picture sweep, one part unchecked; mods, ghosts, low]

- The sweep's: the two standing pictures of Ven's parachute docking port (`ParaDockingPort`) are not taken (`state-timeout`). The check just before the picture (`PartParityAirContext`, the `Observe` after `DecideCanopy`) still counts the bumper clip held at speed 0 as playing; give it the `AnimationMoves` answer the wait uses.
- The sweep's: `ctl-real-vs-real` of Ven's label can make PP-58 INVALID on single pixels of colour noise (18 seen, 8 allowed, `RealVsRealColorNoisePx`). Judge the control by connected patches, as the parts are.
- `SXTAlouetteI` has four solar panel modules; those with a clip of their own are recorded since SECOND-DEPLOYABLE-NOT-RECORDED, not checked on this part.
- Not looked at: the landing gear of B9 Legacy, which exists only beside KSPWheel, and the unofficial B9 6.6.1.
- Known limits of the replayed parts are listed in the archived text and `docs/dev/mod-compatibility-notes.md`.

Full history: `done/todo-and-known-bugs-v14.md`.

---

## USI-FOUNDRIES-PARTS: support the parts of USI Exploration Pack, Freight Transport Technologies, Karbonite and Kerbal Foundries [BUILT, PP-66 to PP-69 and PP-77 green 2026-12-25; OPEN: small differences in the pictures; recording and ghosts, low]

- The head of Karbonite's detection array (`KA.DetectionArray.01`), which the model's own animation turns with no module behind it, stands still on the ghost.
- One rod of the folded `KA.SolarCollector` leans in a little on the ghost; cause not looked for.
- Karbonite's generator keeps its red lamp and dim vents while it runs (GHOST-STOWED-LAMP-LENS-LIT, same cause).
- Left out by choice: spring bounce, dust, the repulsors' effects, the power unit's smoke, Textures Unlimited recolours, a slider moved in flight, and more than 24 separate thrusters on one part (`MiniSub.Pod`).

Full history: `done/todo-and-known-bugs-v14.md`.

---

## FAR-WATCH-CAMERA-WAITS-AT-A-RECORDING-END: the far watch stood still for about two steps where one recording ends and the next begins [FILED 2026-12-26; seen once in lane FFL-104, not measured; low]

- What was seen: run `2026-12-26_0040`, launch 1, at 10x: `maxGhostDevM` rose from 0.5 m to 591.2 m as the followed recording ended (36.8 km over Moho, 1,508 m/s). The log has `follow past the recording end: drone hold=BodyFixed` and the re-key to the next recording 0.017 s later. Launch 0 crossed the same change with 0.7 m.
- Likely cause (read from the log, not proven): the camera is held at the end of the recording for the step or two until the watch goes over to the next one, while the ship flies on: 1,508 m/s for 0.4 s is 603 m.
- Not a matter of the ship's path. Fix: go over to the next recording of the same ship in the step the first one ends, before the hold is taken.

---

## LOOP-STEP-AT-JOOLS-EDGE: one launch steps by 63 km as it comes into Jool's space [FILED 2026-12-26 from the simulator's trips; mission loops, low, computed]

- `Gilly station > Vall base`, the fifth launch. Every other step at an edge is below 58 km (a tilt of 0.025 degrees at Tylo) or one of the jumps the owner accepts.
- Cause: the calculation that turns both ends of the flight stops after 3 passes, and this one, with a turn near 180 degrees, had not settled (`OrbitArrivalTurn.Fold.cs`). With up to 12 passes the step is about 20 km.
- Jool's space is 2.46 million km wide, so it cannot be seen. Not worth a change of its own.

---

## LOOP-TILTED-MOON-AND-PLANET-STATIONS: a station of Minmus or Gilly and one of its planet, then another planet: the loop is not timed [FILED 2026-12-26 out of LOOP-STOP-NEAR-HOME-BEFORE-ANOTHER-PLANET; mission loops and supply routes, low]

- What the player sees: a loop or route from a station round Minmus to one round Kerbin and on to Duna (or first Kerbin's, then Minmus'; the same with Gilly and Eve) misses its docks near home by hundreds of km and jumps at the edges.
- Cause: the way between the two stations is turned about the planet's pole as far as the moon has gone round. A moon on a tilted orbit is on that way only when it is as high over the equator as it was, and with both stations in place too that comes once in 5 Kerbin years at Minmus, up to 13, and never in the time looked through at Gilly.
- Fix: one burn on the way between the moon and its planet, as a flight between the two alone has (`StationHop`, `MoonLaunchAim`), instead of a turn alone. Then only the two stations have to fit.

---

## SEVERAL-MOON-STATIONS-DOCKED-WAIT: a flight that docks with steeply tilted stations round several moons of another planet seldom meets them all [FILED 2026-12-25 from computed flights, small; loops and supply routes; no game crash or lost cargo]

A flight from Kerbin that docks with stations round Laythe, Vall and Tylo finds all three in place at each of 24 windows when they are level (0 to 0.2 degrees), at 22 when each is tilted by 1 degree, at 15 by 2 degrees and at none by 5. Its docked times are fixed, so tilted stations have to line up by themselves. A loop meets the first station and as many others as it can. A supply route skips a launch that would miss one; where fewer than a third of the windows find three stations (two: fewer than two windows in 20 years) it flies as before, timed to the moons alone (`MoonsArrivalAim.FindsAllStationsWithin`). So does one to four stations or more (level ones round Laythe, Vall, Tylo and Bop leave up to 26 years between two ships), and one to stations round Tylo, Bop and Pol: they are in place at every window, but the search asks 269,000 turns, 5 s at the first build and 8 s at the first look at the launches (the others at most 12,000, under 1 s), so it stops at 50,000 (`MostTurnsAsked`).

**Plan.** The owner's rule for this is there already (2026-12-20 14:43: a ship from A to B to C waits docked at B until C is in place, without a limit). Build it for a launch from another planet:
1. Two waits per launch, one docked at each station but the last. `GhostPlaybackLogic.SecondWaitAtTarget` holds one docked wait of a launch today; the clock of the unit (`WithSecondWait`, `TryGetSecondWait` and their readers) needs a list of them, each with its recorded instant and its seconds per launch.
2. `MoonsArrivalAim` aims the first station alone, then for each later one asks, from the undock on, for the first whole lap of the present station at which the next moon and its station can be flown to (`MoonTour` with the one coast between them). The docked ship goes round with its station, so the path after it turns as `OrbitWaitArrivalAim.WayOnExtraDegrees` does.
3. The room: the waits come to about 59 and 40 Kerbin days on average by a first estimate, and all have to fit between the end of the flight and the next launch of the same ship. Without room, one more ship and a wider spacing, as for Pol.
4. The map and the watch show the ship docked meanwhile, as in the wait docked at a station of the planet itself (`AimFromTheStation` in `MissionLoopUnitBuilder.StationArrival.cs`).
5. Then drop the launches left out, and the least share of windows (`ShareWithMoreStations`): every window sends a ship.

---

## LOOP-MOON-TOUR-DRIFTS: a looped flight between two moons left one of them further behind on every launch [BUILT 2026-12-24 and 25, with stations and bases and from another planet, every lane green; OPEN: the limits below; mission loops and supply routes, low]

- 10 of 20 Jool tours come in from the far side of Jool (`not-inbound`): the ship arrives at the right time, but its icon jumps at the edge to the turned way in. So do a few launches of a tour's further ships.
- A tour keeps the old wait when a lap of its slowest moon does not fit between two launches (Kerbin to Bop, then a landing on Tylo), when it touches the air or ground of the planet itself, or when it starts at a moon.
- Station tours: (1) a start at a station tilted by more than a few degrees finds few launches (at 3 degrees about 1 lap in 50); a way out is to let the coast start from the station's real plane. (2) Two stations round one moon, a station and the ground of the same moon, a station round the planet itself and a third station after the destination are refused and keep their windows. (3) The later docked waits of such a run are not cut. (4) The dearer burns after 20 years without a launch are rated for 40 Kerbin years only. (5) Working out such a route again takes 0.2 to 0.4 s.
- From another planet, a stretched or tilted second station can leave long pauses (FFL-45's route sends 3 of its first 9 ships): SEVERAL-MOON-STATIONS-DOCKED-WAIT.
- Some tours stop launching for good once their moons are too far out of line: Laythe, Vall and Tylo after about 320 Kerbin years, Tylo to Vall, Bop and Pol after 138, all five moons of Jool after 168. The loop then shows no ship.
- Still on the old timing: a flight between a moon and the moon of a moon (Outer Planets, Tal to Polta).

Full history: `done/todo-and-known-bugs-v14.md`.

---

## TURNED-APPROACH-NOT-LED-AT-A-LATER-DOCK: an older flight comes in to a station of a later stop in its last seconds alone [FILED 2026-12-25 from the review of LEAVING-SHIP-RECORDED-ON-ITS-OWN-PATH point 6, by reading; loops and supply routes, low; OPEN]

- Only the first dock's approach gets an aimed coast or the way along the station's orbit (`MissionLoopUnitBuilder.AddLaterApproach` gives neither). At a later dock of a flight recorded the old way round, a station that is some km from its recorded place is reached in the last 8 to 28 s. No recorded flight shows it: at the second docks of the fixtures the ship comes in to 1 to 4 m.
- The same where the docking recording starts at the approach, so that there is no coast to aim (`minmus-station-recorded` closes its last kilometre in 20 s).
- Also by reading: a flight that lands on a moon and docks in orbit round it turns its aim by where the moon runs ahead of its mean place (`MoonMeeting.TurnRadians`), and the path there is drawn without that. Nothing at the Mun; up to some 400 m at Minmus, whose orbit is tilted.

---

## LEAVING-SHIP-RECORDED-ON-ITS-OWN-PATH: a ship the player keeps flying is recorded on its own path when it leaves a station, and the station relative to it [FIXED 2026-12-24 and 25 for the undock, the docked stay and the way in, every lane green; OPEN: points 4 and 5 and three leftovers; recorder, loops and supply routes, low]

- (4) A station with neither crew nor a command part gets no recording of its own at the undock (`ParsekFlight.ShouldRecordAsOwnBranch`), so the leaving ship stays on its own path.
- (5) By reading, not seen: a mission trimmed to start at the undock has two members with the same start, and `MissionLoopUnitBuilder` takes the one with the lower committed index as the owner, whose orbits the parking-lap correction reads. That can be the station.
- A loop that starts at a station 200 m to 50 km from its recorded place, its first stretch cut in two by the optimizer, goes over to its own path in one frame (`StationLeaveBlend.StretchStartUT` reads one recording). No recorded flight has it.
- A flight with no place beside the station at all (timing only) does not show the ship while it is docked; the log says so once per launch.
- A loop launch that runs late skips its last seconds at the dock and jumps onto the port (5 km in `kerbin-ground-station-stretched`, 1.2 km and 250 m in two more made-up flights).

Full history: `done/todo-and-known-bugs-v14.md`.

---

## LOOP-START-STILL-WAITS-AT-THE-EDGE: a few looped launches from the ground still wait beside their planet [FILED 2026-12-24 with step 5.1 of `plan-one-launch-planner.md`; mission loops and supply routes, low; OPEN]

- What the player sees: the ship lifts off up to a day early and stands beside its planet, just inside its edge, until the window. The owner wants no such wait (2026-12-24 11:12 and 11:15). A start straight from the ground no longer does it: it lifts off at the hour that points it the right way (`Reaim/GroundLaunch.cs`, `plan-reaim-moon-launch.md` 19).
- Left, each named in the log (`ground launch ... keeps whole days: reason=`): a flight that meets a station in orbit (`launch-station`; a base on the ground is none since 2026-12-25, nor a probe of its own since 2026-12-26) or passes a moon (`launch-moon`) of the launch planet on its way out, one with something recorded there after the ship left (`launch-data-after-exit`), one with a dropped stage that still falls when the mission ends (`fall-past-span`), and one that would skip a window for want of the day of room it needs (`no-room`). A flight from Moho's ground with its big burn round the Sun is not aimed at all (`loop=refused reason=launch-launch-day`). The run an older loop still finishes keeps its old times by rule.
- Fix: the first needs the station or the moon in the choice of the hour (as the starts at two moons have it), the last a stage that falls on past the end of the mission.
- Tests: `GroundLaunchTests.AStartThatCannotTurnWithItsHour_KeepsWholeDays_AndSaysWhy`.

---

## SEAM-CENSUS-LATE-FRAME-ON-A-LONGER-WINDOW: the log can call a clean start from Moho a jump under warp [FILED 2026-12-24 from FFL-27's dry flight; log only, low; OPEN]

- What happens: nothing the player sees. The `seam-crossing` line reads the gap on the frame after the edge. The ship turns a corner there (14 to 63 degrees from Moho), so the gap grows by up to 2.8 km a second; read 180 s late it is 0.03 to 0.05 of the sphere and the line says `verdict=jump`.
- Cause: `SeamCrossingTracker.MeasureReaimed` goes back to the instant of the edge only on a launch that does not arrive later than its even step (`ArrivesLater`). That guard is meant for the target's edge, where the clock stands; it also holds at the start.
- Fix: ask it only at the edge of the target. FFL-27 crosses the edge at 1x and is not affected.

---

## LONG-DOCKED-STAY-IN-ORBIT-NOT-CUT: a looped or supply ship stays docked at a middle station for as long as the player did [FILED 2026-12-24 from the situation tests; computed, not looked at in the game; mission loops and supply routes, low; OPEN]

- What the player sees: a ship that was docked for 60 hours before it flew on to the next station stays docked for 60 hours on every launch.
- Rule (section 15 of `route-and-loop-rules.md`): a loop stays about one lap of the station, a route 10 seconds; more only where the next station needs it.
- Size, loops: `havous-station-long-stay` 242,181 s, `slate-station-long-stay` 230,000 s, `kerbin-station-long-stay` 240,000 s (recorded: 216,000 s); `zore-three-stations` waits 226,772 s in orbit for its third station.
- Size, routes: `havous-station-long-stay` 11,791 s, `slate-station-long-stay` 6,250 s, `kerbin-station-long-stay` 5,360 s, `zore-three-stations` 26,519 s. A route already leaves out whole laps, so this is what is left.
- Rows: owner `S5Stay` (`plan-one-launch-planner.md` 4.3 item 6). Stops of a route in orbit are planned in ROUTE-DOCKED-TIME-IN-RUN; loops have no plan of their own yet.

---

## LANDING-FROM-ORBIT-WAITS-TOO-MANY-LAPS: a looped ship circles two to three laps before it lands, where one is enough [FILED 2026-12-24 from the situation tests; computed, not looked at in the game; mission loops, low; OPEN]

- What the player sees: a ship in a level low orbit flies the recorded laps again on every launch before it comes down.
- Rule (owner, 2026-12-23 23:15Z): from a level orbit it lands within one lap, on the first pass over the landing place.
- Size: `ervo-orbit-landing` 9,430 s (2.7 laps), `kerbin-orbit-landing` 4,780 s (2.4), `mun-orbit-landing` 5,470 s (2.0), `tekto-orbit-landing` 7,330 s (2.0). The landing place itself is met.
- Rows: owner `S5Landing` (`plan-one-launch-planner.md` 4.3 item 12).

---

## LOOP-FROM-AN-OVAL-PLANET-TIME-DOES-NOT-FIT: a looped trip home from Plock loses its path at the fourth launch [FILED 2026-12-24 from `plock-ground-kerbin-orbit`; computed, not looked at in the game; Outer Planets Mod and Minor Planets Expansion, low; OPEN]

- What the player sees: three launches, 24 years apart, are aimed. By the fourth Plock is much farther from the Sun than on the recorded date, the ship would need a path out of the Sun's system to be home in the recorded time, and the window falls back to the recorded path: 1,700 spheres off.
- Cause: the time of a trip is held within 6 to 20% of the recorded one, by how oval the TARGET's orbit is. The start is not looked at, and a trip that takes longer is not drawn later either: letting the start widen the band moves the jump from Plock to Kerbin and closes nothing.
- The rule it waited for is there (G7, 2026-12-24: within 20% of the flown time, at a limited price). What is left are windows without any path: two of the first five to Geito. In a trial they all had one when the loop had one window more between its launches.
- Rows: `OvalPlanet` in `OuterPlanetsMatrixTests` and in `MinorPlanetsMatrixTests`. In the second the TARGET is the odd one: Geito (stretched by 0.967, going round backwards). Crokslev is met at every launch since each window chooses its own path, and Ervo on the way there. The ways home from Geito and from Ervo miss Kerbin at their fifth launch (45 and 855 of its spheres) since a start from the ground leaves at the hour of its ground (#3719): that launch flies the recorded path, unaimed.

---

## OPM-MOON-OF-A-MOON-NOT-TIMED: looped flights to and from Tal, the moon of a moon of the Outer Planets Mod [BUILT 2026-12-24 (1.0.6), every lane green; OPEN: the shapes below; Outer Planets Mod, low]

- A flight from Tal that also touched the ground or the air of Wal is not aimed and keeps the steps at both edges.
- A flight from a moon of one planet down to a moon of a moon of another is refused (`air-or-ground-part-after-the-moon`), so it is not timed; no recorded or computed flight does it.
- A station round Wal met on the way out from Tal is not timed, and not refused either.
- A station round Tal: both moons are waited for, the station is not (`MoonStationLock` times a station only where its one moon is all the arrival waits for).

Full history: `done/todo-and-known-bugs-v14.md`.

---

## STATION-GROUND-STATION: a flight from one station by the ground to another round the same body [BUILT 2026-12-24 and 25 (1.0.6), lanes FFL-41 and FFL-43 green; OPEN: the shapes below; mission loops and supply routes, low]

- A Station A that stands still over the ground, or nearly (within about 300 m of the synchronous orbit), keeps the timing it had: a loop jumps up to 6,900 km there and a route lands 340 km beside its place. Proposed: turn the whole flight with Station A and let it wait in its low orbit before the landing (`LandingAfterLaps`).
- With another ship of the mission left in orbit during a wait on the ground the flight keeps the timing it had (`another-ship-in-orbit`; a made-up route docks 5.5 km beside Station B on one launch of four and jumps 369 km). A flight that parted from a ship by an undock no dock was recorded for is not read at all (`undock-without-recorded-dock`).
- A Station A on a slightly stretched or tilted orbit passes the recorded place up to 870 m off, and the ship steps by that at the undock when nothing was recorded beside the station.
- A landing after B, in a loop, ends its wait up to 4 km beside its way down when the last orbit is stretched (LOOP-LANDING-WAIT-ENDS-WITH-A-SMALL-STEP).
- Not timed when the flight meets a third station.

Full history: `done/todo-and-known-bugs-v14.md`.

---

## LONGER-LOW-ORBIT: a flight from the ground to a high, stretched or tilted station waits in the low orbit it flew [BUILT 2026-12-24 (1.0.6), lane FFL-40 green; OPEN: the shapes below; loops and supply routes, low]

- A flight that goes on to another station.
- A low orbit tilted by more than 2 degrees, which keeps its launches.
- Another ship of the mission that burns or docks in orbit during the wait.

Full history: `done/todo-and-known-bugs-v14.md`.

---

## LOOP-STEP-AT-SARNUS-EDGE: some launches from the launch site to Slate's station and an Eeloo base step into Sarnus' space [FILED 2026-12-26 from the simulator's example of Outer Planets; mission loops and supply routes, low, computed]

- Of the first five launches of "KSC, Slate station, Eeloo base" two reach the edge of Sarnus' space 4.7 and 5.2 million km (1.7 and 1.9 spheres) from where they go on inside it, with a corner of 116 and 145 degrees. The three others are within 3 m. All docks and landings are met.
- What the log says: `every window flies the recorded flight time on the even step reason=no-room`. The mission is longer than its windows and keeps the recorded flight time of 4.9 Kerbin years at each, and the arrival is turned to when Slate and Eeloo can both be reached. Not looked into further: whether another flight time in those windows meets the turned arrival.
- The owner accepts steps at these edges where no better way was found (2026-12-26).

---

## ROUTE-SHIP-MOVES-WITH-A-PUSHED-MOON-STATION: a supply route's ship under way between two moons jumps when a station round one of them is moved [FILED 2026-12-26 from the tests of MOON-TO-MOON-STATION-SELDOM; supply routes, low, OPEN]

- What was seen, with no game: Minmus station to Mun base and Mun station to Minmus station, a station moved on by 60 degrees of its orbit in the middle of a run. The drawn ship stands up to 3,900 and 7,700 km from where it was. Deliveries are not touched: a launch that has left keeps its time and its number.
- Cause: the part of the flight at such a moon is turned by the station's orbit as it is read now (`MoonTour.StationClock`), also for a launch that has left. A loop finishes its run on the reading it left by (`FinishesItsRun`); a route has no such run beside its cursors.
- Likely fix: keep the readings of the stations with the launches a route has under way, and turn those launches by them.

---

## TILTED-MOON-STATION-FEW-LAUNCHES: loops and routes to a station on a slightly tilted orbit round a moon launched once in days or weeks [FIXED 2026-12-25, seven lanes green; OPEN: the shapes below; mission loops and supply routes, low]

- The map ghost of the leg that leaves is made 10.9 km to the side (`create-state-vector-done`) and put right by its next update 0.1 s later (LSD-24's log); the create seems to read the recorded sample, not the turned one.
- A station round a moon and then the same moon's ground (`kerbin-ground-minmus-station-base`: every 50 h level, 153 h at 2 degrees, 299 h at 5). The turn into the station's orbit would have to end before the landing, in the low orbit (`LowOrbitWait`, which takes only level ones).
- A start at a station round the planet itself tilted by more than some 2 degrees (`kerbin-station-mun-station` 98 h at 5 degrees, `kerbin-station-minmus-station` 299 h from 5 on).
- Tours between two stations that are both tilted by 60 degrees and more leave every 110 Kerbin days and up. `mun-minmus-stations-and-home` leaves more seldom from 3 degrees on.

Full history: `done/todo-and-known-bugs-v14.md`.

---

## MOON-TURN: a flight between a planet and its own moon launches whenever the two stand as recorded [BUILT 2026-12-24 to 26 (1.0.6), stations and bases at both ends and on the way included, every lane green; OPEN: the shapes below; mission loops and supply routes, low]

Not timed, or not exact:

- From Kerbin's ground to a station, down to a base on Kerbin and up to a second station (made up, 150 and 300 km): the loop jumps 1,589 km and the route comes 1,718 km beside the second station.
- From one station round a moon to its ground and on to another round the same moon (made up, Mun 50 and 200 km; planned with the one-launch planner).
- Two stations round the planet between two visits to the moon, three on one way, or two at the same height. With the first of two tilted by over some 2 degrees, or met from a tilted moon, only the first is timed.
- A second visit to the Mun with a landing on Kerbin in between; a round trip between two stations that began on Kerbin's ground or in an orbit round Kerbin; one that lands on Minmus and docks again after it is back.
- A way to a high station of the planet with no low orbit flown meets it only where it stood in the recording (from Vall's ground to a Jool station at 20,000 km first after 32 days, at 60,000 km after 79).
- Two steeply tilted stations line up only every few years; the rule's limit, the closest launch of 20 years (rules file section 3), is not built here.
- By design, on their old windows: a landing on a moon whose ground turns by itself, a moon that all but hangs over the planet's ground (Karen), and a loop that flies several ships at once from orbit.

Steps that are left:

- Up to 3 km as the ship leaves a Mun station after a docked stay and a landing (`kerbin-ground-mun-station-base`: the stretch beside the station ends at a recording cut 10 s after the undock, so `StationLeaveBlend.TryFindHandOver` finds no place).
- 50 to 78 km right after the undock on some launches from a station tilted by some 3 degrees with no level low orbit after it, or stretched by 0.3 to 0.4.
- Up to 1.4 km where a wait in a tilted orbit ends (LOOP-LANDING-WAIT-ENDS-WITH-A-SMALL-STEP). Without a low orbit before the landing the path is bent by up to 44 degrees at the edge of Minmus' space.

Full history: `done/todo-and-known-bugs-v14.md`.

---

## LOOP-LANDING-WAIT-ENDS-WITH-A-SMALL-STEP: a looped ship that waits in orbit for its landing place steps up to 14 km as its way down begins [FILED 2026-12-24 from the flight matrix with LONGER-LOW-ORBIT; computed, not looked at in the game; loops and supply routes, low; OPEN]

- Cause: `LandingWait` turns the way down about the planet's axis. That does not turn the tilt of the last orbit, 0.1 degrees for one flown level from the space center, so at the end of the wait the ship is beside its path: up to 2.3 km for one flown level (700 km from the planet's center), up to 14 km after a station on a tilted orbit (measured). The limit in the code is 2% of the orbit's radius (14 km). The landing itself is exact.
- Fix idea: take the step out over the first coast of the way down, as `StationApproachCoast` aims the last coast before a dock.
- Rows: `LandingStep` in `ForgedMatrixTests` (`kerbin-ground-orbit-stretched-station-landing`, loop; since 2026-12-25 `kerbin-ground-minmus-station-base`, both, 606 m, and the flights from a Minmus station to its ground and on, up to 433 m; once that station was pushed, up to 1.8 km on some launches, `MovedStationsOfAMoonTests`).

---

## REWATCH-UNEXPLAINED-SHORT-STALLS: 63 stalls of 0.1 to 0.35 s in an 11 minute rewatch that no log line explains [FILED 2026-12-23 from the log of WATCH-MAP-ZOOMS-OUT-AT-SOI; cause unknown; the log names the side since 2026-12-24 (1.0.6); OPEN: read the next rewatch log; performance, low]

- Seen: about 4 to 5 a minute on the owner's modded install, with and without a test copy of KSP running (`logs/2026-12-23_1747_steam-duna-landing-rewatch` on his PC). The long freezes of that rewatch belong to other mods (Parallax, EVE, Scatterer).
- Read 2026-12-24: no periodic Parsek work that could cost 50 ms was found, but every slow-pass line started above these stalls (flags pass 250 ms, log write 1 s, frame gap 2 s).
- Built 2026-12-24: the `Frame gap:` line also reports a frame over 0.1 s that is at least 3 times the usual frame (one per 5 s, the rest counted), with the time `ParsekFlight` itself took (update, playback, late update, windows), and `Log write stalled` starts at 0.1 s.
- Read 2026-12-26 in the owner's Jool rewatch (`logs/flights/steam-2026-12-26_1850-jool-rewatch-done/KSP.log` on the owner's PC): the long stalls are EVE loading its clouds (1.6 s at Jool, 1.2 s at Laythe), the regular ones of 0.11 s, about every 14 s, are garbage collections. Two stay unexplained: 0.28 s at 18:40:47 and 0.44 s at 18:46:04.
- Left: read those lines in the next rewatch log. Large `parsekFlight` numbers name the Parsek part; small ones with no `Log write stalled` line and no slow ledger walk mean stock, another mod or the PC, and this closes.

---

## GHOST-HEAT-GLOW-LIGHTS-CABIN-WINDOWS: the windows of a mod pod shine white while its ghost burns [FILED 2026-12-25 from PP-73's pictures; ghost visuals, low; OPEN]

- What the player sees: during a replayed reentry the cabin windows of Bluedog's Apollo pod are lit bright white (`firefly-apollo-entry.png`). The same with stock-style flames, since the glow is older than Firefly's flames.
- Cause: the ghost's heat glow raises `_EmissiveColor`, and the pod's emissive map is its windows. Stock heats a hull through another property. Pods whose cabin light is a colour changer are left alone already (`DecideReentryGlowMaterial`).
- Proposed: glow such a material by its tint alone.

---

## GHOST-STOWED-LAMP-LENS-LIT: the lens of a folded lamp shines on its ghost [FILED 2026-12-25 from PP-75; ghost visuals, low; OPEN]

- What the player sees: Bluedog's Apollo EVA floodlight, folded and off, has a dark lens; its ghost's lens is white. Deployed it matches (PP-35).
- Cause: the part's one clip turns the arm and also drives the lens colour. A clip that moves transforms is left to the pose sampling (`skippedMovesTransforms=1`, `colorsWritten=0`), so the folded lens colour is never written and the ghost keeps the model's own. Not from Firefly.
- Also seen 2026-12-25 (PP-67): Karbonite's generator (`KA.Generator.250.01`), whose `Toggle` clip turns a lever and lights a green lamp and the vents; its ghost turns the lever and keeps the red lamp and the dim vents.
- Proposed: write the colours of such a clip at rest too, and move them with the pose.

---

## HARNESS-LANE-BOOT-COST: every lane pays about 60 s outside its own work [FILED 2026-12-21; three parts built and flown 2026-12-22, no tier uses the shared boot yet; test harness, medium]

- Measured (December 2026 runs): KSP boot 31 s, each verifier `dotnet test` 18 s, an injected or ledger-seeded lane 15 to 19 s more before launch.
- Built: kRPC's documentation XML hidden for the boot (`harness/lib/krpcdocs.py`, expected 4 s a boot); the three `dotnet test` scripts discover only the class they run (`PARSEK_TEST_ONLY_CLASS`); several lanes in one KSP process behind `run.py --shared-boot`, default off (`harness/lib/sharedboot.py`).
- Also fixed there: a verifier script whose test filter matched nothing exited 0 and read as a pass; the scripts now fail on it.
- Flown 2026-12-22 on the PC, two other KSPs running: the analyzer and log verifiers took 8.5 s and 8.2 s (18.0 and 17.4 in December). Eight lanes in one KSP all PASS in both orders, with the same recording counts shared and alone and no leak suspect: 317 s and 258 s of wall, 16 to 26 s for a lane that joins the running KSP against 59 to 102 s alone. KSP's working set peaked at 3.96 GB with no steady growth.
- The first try timed out on 9 of 14 menu returns. The menu was up in about 1 s, but its "main menu settled" line, where the harness cuts KSP.log, stayed in stock's write buffer; the seam now flushes the log at that line.
- By design VN-7 flies again alone when an earlier lane of the boot printed a line it forbids.
- Owed: a boot time on a quiet PC, then a wider shared-boot flight over the eligible lanes (`docs/dev/plans/plan-harness-shared-boot.md` section 8) before a tier uses the flag.

---

## LANE-REVIEW-LEFTOVERS: small items the 2026-12-22 lane review left [FILED 2026-12-23; OPEN: six report-only save blocks; test lanes, low]

- Done 2026-12-24: the census lanes GUI-9 (`2026-12-24_1208`) and GUI-10 (`2026-12-24_1211`) are green at `windows=13` and MRW-6 is green (`2026-12-24_1157`); 23 save blocks of 17 lanes gate now, each off two matching runs named in its spec (green, except that SPL-1's `2026-12-22_2117` was red on its recording count alone).
- Left, report-only: DBR-1, LFH-1 and PHC-0 have one green reading each; the structure blocks of ASR-3, ASR-4 and ASR-8 were last read before split rule 4. Compare `observed` in the next green result with the block, then set `gating = true` and add the lane to `ARMED_ALLOWLIST`. No flight of their own is needed.
- The results archive misses some flights: about 35 `.<runId>.archive-tmp` folders since 5 December are copies whose rename Windows refused. `run.py` now tries six times; `archive_results.py --from <results>` copies an older run in.
- Boot sharing between batch lanes is HARNESS-LANE-BOOT-COST.

---

## PARTPARITY-FOLDED-RADIATOR-END-STRIP: one strip of a folded radiator is brighter on the ghost in one picture of one run [FILED 2026-12-25 from PP-1 `2026-12-25_1958`; part parity sweeps, low; the lane accepts it]

- `foldingradmed` stowed, from below: `colorBlobPx` 213 against 7 to 16 in the baseline and 99 at most in the earlier runs. The only one of the sweep's 3200 pictures over its old maximum by more than 40 px; the total colour noise did not move.
- It is one end strip of the folded top panel, 3 to 5 px thick: mean colour 211, 203, 190 on the real part and 245, 238, 221 on the ghost. Shape (IoU 0.9999), structure and materials are the same. In the three earlier runs whose pictures are kept the strip has two shades, each time the same on both sides. The small radiator's folded pictures move the same way, less.
- Likely, not proven: two panel faces in one plane, and a rounding difference decides which is drawn. `accepted.toml` waives this one picture's colour (`noisy`); shape, structure and the other views still gate. If it shows again on a run with pictures, compare the two sides' panel positions there.

---

## DESIGN-REVIEW-2026-12-23: the review of the design docs and gameplay rules, and what it filed [PAUSED by the owner 2026-12-23; 20 bugs and the full-station rule FIXED and merged; every open rule NEEDS THE OWNER'S DECISION, see `docs/dev/plans/plan-design-review-2026-12-23.md`]

- Every design doc was read against main 141c21762 as a player would live it, and each finding was checked a second time by a reviewer who did not write it. Write-ups and second checks: project files, `design-review-2026-12-23/` (`findings/`, `verify/`; `verify/` wins where they differ). Ids below are theirs. Paths are under `Source/Parsek`.
- Decided or known already, do not file again: a landed depot replaced by a newer ship (S7-G6), the Log follows the loop checkboxes (S9-G5), no ghost switch in Basic (S12-G2), reserved money cannot pay for the same upgrade earlier (S3-G4) nor for a launch after a rewind, also when the timeline could repay it (S3-G3; owner ruling 2026-12-23: no purchase or launch takes funds below 0), and the price of a rolled-out ship that a rewind removes stays charged (X2-G3: a saved purchase is never taken off the timeline).

Bugs that wait for an answer of the owner

- X2-G1: a Re-Fly can save a kerbal who has already flown again, so he is in two places and the later ship comes back with an empty seat. The 2026-11-30 seal is built for vessels only (`Rewind/SlotInteractionSeal.cs`); that ruling names contacts only, so sealing on "has flown again" is the owner's to decide.
- S2-G2, second half: a lander whose spot is taken near the player is not placed at all (its path is too short to walk back). Side step instead. It is the same placement function and the same rulings (2026-09-23, 2026-10-01) as the base-module question under Rules.

Left by bugs that are fixed and archived (small)

- S4-G5: the crew shown in the Missions window and the Mission Profile still names the owner, not the stand-in; the names must be handed to the mission model, which may not read the crew module.
- S3-G1: a lab visit the player discards by hand, or flies with nothing recording, is still paid again after a rewind.
- S2-G1: partial damage (recorder design 12.9.6) and the crew holds of the lost base; a base whose last piece is destroyed in a later stay in flight is not written as lost, and a put-back one can then come back beside its piece; the recovery and termination rows find a put-back copy only while its spawn pid is known.
- S14-G1: a rescue pod with missing parts is dropped from its hold.
- S1-G1: a lone kerbal on EVA flown again from the Tracking Station still starts no recording.
- X1-G1: a route already stopped before the rewind stays stopped; the message when a surface end's own ship is back still says "X not found, now delivering to X"; a looped mission may still say its station is gone while it is held.
- S12-G5: "Recording discarded - idle on pad" can still be lost.
- S11-G2: a hop of over 3 s, likely in low gravity, still takes the Drive rows on both sides of it.
- S8-G2, second half, needs the owner's decision (plan row 32): a linked route still waits for a partner that is held by a full or empty station.
- S7-G1: no committed fixture has a stop that receives stored parts only; no lane pauses a route between two stops.
- No lane finds the lost ship of S2-G1 in a save that holds an older copy of it, nor a base that loses its last piece; X1-G1 has no lane in orbit; S4-G4 and S4-G5 have unit tests only.

Rules: the game does what was decided; the owner chooses. NONE of the open ones below is approved. The numbered questions, with today's behaviour, the proposed rule, what speaks against it and the code it touches, are in `docs/dev/plans/plan-design-review-2026-12-23.md` (38 items, X2-G1 and the second half of S2-G2 included); write his answers there and here.

- X1-G2 a rewind empties tanks routes had filled; S2-G3 time jumps make no ore, fuel or lab science for ships that are really there (a ship that appears during the jump keeps the ruling of 2026-10-17); S5-G1 a cargo flight is not offered while its tanker could be re-flown; S5-G2 your own ship is listed as left behind after a station visit; S9-G1 a loop starts with 20 copies; S9-G2 flying a looped ship again stretches its loop; X1-G3 and X1-G4 alarms across rewinds and jumps; S11-G1 a docked trip is one "Docked" section; S4-G2 and X1-G5 when a stand-in is given and at what level; S7-G2 a route comes back paused; S2-G2 base modules moved 15 m apart; S14-G2 ghost kerbals do not move their limbs; S8-G5 closed tanks; S6-G2 a revert after a test teleport stays off the timeline.
- Low: S1-G2, S2-G4, S4-G3, S5-G4, S5-G7, S8-G4, S9-G3 (the typed period of a window-locked loop cannot be edited), S8-G6 (one drift limit for both checks), S10-G3, S11-G6, S15-G1, X1-G6, X2-G4.

Texts, small: S2-G6, S4-G6, S5-G5, S5-G8, S6-G3, S7-G4, S9-G7, S10-G2, S11-G4, S11-G5, S12-G3, S12-G4, S12-G6 (red only), S13-G1, S13-G2.

The flights that proved the fixes: `done/todo-and-known-bugs-v14.md`.

---

## PROJECT-REVIEW-2026-12-22: the whole-project review and what it filed [FILED 2026-12-22 on the owner's request; tracking entry, OPEN until the small items are done or dropped]

- 28 areas were read at main 43cb1a1 and the serious findings checked again, many with a failing headless test. Nothing was flown, no fix was built. The write-ups (`findings/`), the second checks (`verify/`, they win where the two differ) and one failing-test patch per tested id are kept on the owner's PC in `docs/handoff/done/project-review-2026-12-22/`. "Test `X`" below is `verify/X.patch`, which fails on main. Paths are under `Source/Parsek`, line numbers are about, at 43cb1a1.
- Filed as entries: CLOCK-JUMP-SKIPS-OTHER-SHIPS-SOI, DOCK-MARK-SURVIVES-UNDONE-DOCK, CLAW-GRAB-OF-HEAVIER-SHIP-NOT-RECORDED, TWO-OTHER-SHIPS-DOCK-ENDS-RECORDING, BG-RELATIVE-FRAME-LOST-AT-ENV-CHANGE, LEFT-SHIP-CRASH-PREDICTED-LATE, SAVE-LOCKED-FILE-DROPS-FLIGHT, LOAD-UNREADABLE-FILE-DROPS-RECORDING, FOLDER-NAME-DOUBLE-SLASH, REFLY-DIALOG-ESC-LOCKS-CONTROLS, MERGE-DIALOG-ESC-EMPTIES-VESSEL-IDS, TS-FLY-SKIPS-SCENE-SETUP, LOOK-AT-SHIP-STOPS-ITS-RECORDING, FLY-INTENT-EXPIRES-ON-SLOW-LOAD, SPAWN-BELOW-ZERO-ALTITUDE, CREWLESS-EVA-SPAWN, SPAWN-BOX-IGNORES-ROTATION, ROUTE-SHORT-PART-PICKUP, LOOP-TIMED-FROM-REPLACED-ATTEMPT, SPLIT-FILES-FALSE-VESSEL-BUILD, ONE-DEATH-PENALTY-PER-FLIGHT, PRE-PARSEK-SCIENCE-FORGOTTEN, CLEANUP-RECOVERY-PAYS-PLAYER, CONTRACT-CLOSE-SKIPS-CLEANUP, WARP-LOSES-DEADLINE-PENALTY, REWIND-LOSES-OPEN-CREW-XP, REWATCH-COPY-EDGE-CASES, MISSING-MOD-DISABLES-REWIND-POINT, REWIND-SAVES-REREAD-EACH-MINUTE, CONTRACT-SNAPSHOTS-LEFT-BEHIND, REWIND-FAILURE-LEFTOVERS, SECOND-REFLY-SHOWS-FIRST-ATTEMPT, DATE-LINE-LONGITUDE-AVERAGED, CUT-BRINGS-BACK-REMOVED-PARTS, EDIT-FIELD-CLICK-AWAY, LOGISTICS-LOCKS-CAMERA, TIMELINE-ROWS-NOT-FOUND, PLAYER-TEXTS-DEVELOPER-WORDS, WATCH-CAMERA-ON-NEWEST-COPY, MAP-COPY-BOOKKEEPING, MAP-COPIES-ON-NEWEST-ORBIT, REAIM-MAP-LEG-TURN-LEFTOVERS, TS-MARKER-CLICK-DOES-NOT-FOCUS, LOOP-RESET-KEEPS-OLD-COLOURS, PER-FRAME-COSTS-2026-12-22, RECORDINGS-WINDOW-SLOW-REFLY.
- Wrong or intended, do not file again: REC1-4 (stock puts the saved throttle back at unpack), GUI-10 (a refused jump says nothing: the no-message-for-a-no-op rule), REC4-5's player impact (no reader shows it; `RecordingFinalizationCacheApplier.cs` 797 is worth a test). Already accepted: REC2-4 (see PART-ACTION-RECORDING-COVERAGE).
- Correction to LAUNCH-SITE-WOUND-LONGITUDE (done v12, a frozen file): the 2,686 fixture longitudes "outside 180" are metres of Relative sections, not degrees; no wound longitude is known. Its wrap is harmless; do not extend it.

Closed 2026-12-23, the reasons and tests are in `done/todo-and-known-bugs-v13.md` under this id: PAT-2, PAT-5, SCN-5, GPE1-4, GPE2-3, MAP1-6, MAP2-5 and GAP4-1 fixed (PAT-5: `S0.14` drives that switch and must stay green); LED2-5, LED2-6, REC1-2, SCN-4, RWD2-5, GPE2-4, REC2-7, PERF-8, REC1-3, FLT-5, GUI-7 and PERF-4 not worth it.

Closed 2026-12-24: GPE1-7 (the loop-anchor walk of a debris ghost allocates nothing per frame) and GUI-14 (a typed loop period no longer lands on another recording when the rows move) fixed; the eight route findings LOG1-1 to LOG1-4 and LOG2-1 to LOG2-4 fixed by the supply route PRs, each with its own archived entry; SCN-2 (a throw in an in-session load skips the restore loop) not worth it, no input that throws there is known; REC1-5 seen in the game (`Recording started on rails on the surface (sit=LANDED)` right after a save was loaded, QL-4 `2026-12-24_1213`).

Small items, listed only here ("once" = read once, not checked again):

- Left by small items that are fixed and archived
  - Engine burns across a recording seam (GAP3-1): split rule 4's `EngineFirings` keeps its unstable sort, which is frozen; it waits for a rule version 5.
  - Seen in the game on 2026-12-25: FLT-2 (EVA-26 `_2008`), REC2-5 (COL-1 `_2010`), REC2-6 (DKN-10 `_2012`), SCN-1 (CI-15 `_2001`), PAT-4 (KSG-1 `_2008`), GPE2-5 and PAT-6 (KSG-2 `_2015`). REC2-3 rests on its unit tests: COL-1 has both ships shed pieces in one physics step and each piece recorded once, but which ship breaks first inside a step is the physics engine's choice, so no lane can make one ship find the other's piece.
- Windows and upkeep
  - From GUI-14: the 26 px period field of a looped mission needs a look in the game; `RecordingsTableUI.ScrollToRecording` has only test callers and goes with the dead code.
  - ARC-3 (once): the old flight preview can never start; see DEAD-CODE-TEST-ONLY-METHODS-PARKED. ARC-4 (once): this file and `autotest-status.md` need a scripted rotation. Refactors: `findings/ARC.md`.

---

## REALCHUTE-SUPPORT: RealChute canopies on replays [OPEN: two canopies on one part, a repack; one canopy proven in a recorded flight 2026-12-25, lane RCH-1]

- FLIGHT, done: RCH-1 (`2026-12-25_0158`, PASS, 249 s, `modded-realchute`) flew B1's pad hop with its Mk16 as a RealChute part. The recorder wrote the canopy's semi event at 15.07 km, the full one at 1007 m and a cut at the touchdown, and the rewatch ghost built and opened the canopy. Its first flight (`2026-12-25_0129`) was INVALID: kRPC 0.5.4's deploy does nothing on a RealChute part (it looks for "Deploy chute", the event is "Deploy Chute"), so the lane opens the chute by staging.
- Left: two canopies on one part, a repack, and a cut seen on the replay (xUnit only today; needs a craft with the two-canopy cone), and the read of a loaded dropped stage, row ABANDONED-STAGE-REALCHUTE-LOADED (lane ASR-11 written, owes its first flight).

Full history: `done/todo-and-known-bugs-v13.md`.

---

## CHUTE-LANDING-ESTIMATE-WHILE-OPENING: a stage left in the seconds its canopies open to full is predicted to crash [FILED 2026-12-25 from RCH-1 `2026-12-25_0158`; OPEN; recordings, low]

- Seen: at the full opening of a RealChute canopy the prediction read `canopy=Deployed startAlt=1006.7 verticalSpeed=-207.55 terminal=Destroyed`; the ship landed at 9 m/s. The prediction is only an ending when Parsek stops watching the ship in those seconds, so an abandoned stage then ends as a crash where it would have landed. RCH-1's own recording is right.
- Cause, by code reading: `ParachuteDescentPlanner.EstimateFullCanopyRate` scales the measured fall speed by open area now over full area, and `ParachuteProtoModuleRead.TryReadRealChuteCanopyArea` counts a DEPLOYED canopy as fully open at once. RealChute grows its drag from the half open area to the full one over `deploymentSpeed` seconds (6 on the Mk16; `Parachute.UpdateParachute`, decompiled), so the first second's 207 m/s is taken as the landing speed. With the half open area (0.8 m against 20.7 m across) the same estimate gives about 8 m/s.
- Stock chutes are counted the same way (`OpenChuteTally.AccumulateChuteDrag` takes `fullyDeployedDrag` as soon as the state is DEPLOYED); check in the decompiled `ModuleParachute` how its drag grows before deciding for them.
- Fix idea: while a canopy is opening, read its drag now as the share it has reached (time since its full event over its opening time), and let the predicted path slow down over that time instead of keeping the measured speed to the ground. The planner's rules are owner rulings (Q4, Q11, 2026-11-21), which this keeps: the landing speed is still the full canopies' speed.

---

## REAIM-LATER-PIECE-TURN: a ship parked at the target and flown again later is not turned with a looped arrival [the landing half BUILT and flown green, V3L2 `2026-12-22_0006` and `2026-12-23_1105`; OPEN: the re-fly half and a Moho lane; re-aim, loops, map, medium]

- Since 2026-12-24 a later row that holds orbits alone turns with the arrival (`OrbitArrivalTurn.HoldsOrbitsAlone`): the last orbit of a flight that was cut, or a parked ship that only coasted.
- Left: the re-fly use with samples is off (`ParkedReflyPieceSwitch`, owner Q5: wait for a recorded flight). Before it goes on, a re-fly piece's point velocities must turn with its longitude (a state-vector reseed from a shifted point would build a wrong orbit).
- Left: a Moho lane. It needs a Moho landing that departs from a Kerbin orbit (or the multi-rev solar park rule) and a transfer stage that stays at Moho or is not recorded leaving it.

Full history: `done/todo-and-known-bugs-v13.md`.

---

## REAIM-LANDING-ARRIVAL-TURN: some looped arrivals still jump about one SOI radius where they enter the target [direct landings, moons, stations round a moon and waits in orbit BUILT 2026-12-20 to 25, every lane green; OPEN: the arrivals below; re-aim, loops, medium]

These arrivals do not turn and keep today's look:

- a landing after a parking path round the Sun in an older loop or a route (A3), or at a station;
- a landing on a moon of the target that turns less than twice per lap without keeping one side to it (`moon-spins`; none in stock), a flight to several moons with no room for a lap of the slowest between two launches (`several-moons`), or one that also touches the air or ground of the target itself (`touches-target`);
- a wait in a round orbit of the target for a moon that turns by itself or together with a station round that moon (both need a second wait), and with another ship of the flight left in that orbit;
- a landing on a moon together with a station round it (`station-and-ground`: only the moon is timed), or a station and a second moon (only the moons are);
- a landing whose other ship the turn does not reach: it visits a moon of the target, came to the target by itself, or leaves it again;
- several ships that all stay in orbit at the target (`member-at-target`, `debris-at-target`). Measured 2026-12-26 on a made-up flight that lets a probe go in its orbit round Duna: every launch jumps by the size of Duna's sphere (47,922 km). The ship's rows after the undock hold samples, which the turn does not reach while the re-fly half of REAIM-LATER-PIECE-TURN is off (owner Q5);
- a low pass over a planet with no air, a pass of a moon of the target, and a flight straight from the Mun or Minmus that touches air or ground at the target;
- one of the first ten launches of `ike-station-recorded` (the sixth, computed): the path chosen for that window meets Duna 3.3 degrees out of the flown plane (`reason=tilt-repin`); it docks all the same.

By the owner's ruling a landing at Moho, or one where waiting costs more than 100 m/s, has a corner at the edge, or one jump where the path would pass through the planet's space.

The ship stands still at the target through its burns only in two cases now: a landing on a planet whose ground is not lined up because the wait is for a station there (`duna-station-landing-recorded`), and a launch whose capture is moved in time (`captureShiftSeconds`, a parking path round the Sun in a route or an older loop). Where the recording of the whole trip also holds the last way to a low station, the ship is not drawn for that last stretch (150 s in the test flight to Slate; plan step 5.2).

Full history: `done/todo-and-known-bugs-v14.md` and `-v13.md`.

---

## REAIM-SUN-STAY-CUT: a looped flight that waited whole turns round the Sun before its big burn waited them again on every launch [BUILT 2026-12-24 (1.0.6), every lane green; OPEN: the cases below; re-aim, loops and routes, low]

- A wait with a small course correction in it flies up to two part turns.
- Waits round one planet are not cut.
- A ship left behind with no orbit round the launch planet (a probe at the Mun) still moves at the cut (LEFTOVERS-OF-FINISHED-ENTRIES-2026-12-26, LEFT-BEHIND-SHIPS-MOVE-AT-A-LAP-CUT).

Full history: `done/todo-and-known-bugs-v14.md`.

---

## FLYBY-SEAM-CENSUS-MISSES-JUMPS: some looped trips past another body are still not aimed and jump at each planet [the census, trips with one big burn round the Sun, slingshots, trips there and back, open paths and stations round the Sun BUILT 2026-12-22 to 25, every lane green; OPEN: the shapes below; re-aim, map render tracer, medium]

- Step 8 of `docs/dev/plans/plan-reaim-two-arc-trips.md`; then the crossing census can gate the lanes that loop these shapes. Test set: the owner's Moho, Dres and Jool-Tylo fly-bys of 2026-12-19 (evidence on his PC only, `logs\analysis\2026-12-19_w1-flyby\report.md`, never upload it).
- Past a moon of the planet it starts from, computed for `sarnus-past-tekto-havous` (Outer Planets Mod and Minor Planets Expansion): Tekto is met 2 of its spheres off, the trip leaves every sixth window and can take 2.8 times the flown time, far over the 20% of rule G7. Rows `PastAMoon` in `MinorPlanetsMatrixTests` and `OuterPlanetsMatrixTests`.
- Past the Mun and on to Gilly (`TourPlan.OneTimeSuitsTheArrival`); a moon that has to be met together with a ground or another moon (Ike up to 0.36 of its sphere).
- One moon passed before a dock round its planet: not with a station tilted by more than about 1.4 degrees, nor when the flight comes back to that moon after the dock.
- Docks on such a flight: docked time trimmed by a route; a station with a landing or another station at one planet, or on a tilted orbit with a moon there; a station round a moon on the way.
- A station round the Sun: a flight that starts in an orbit round the Sun and goes to such a station and to no planet (`starts-round-the-sun`), two such stations in one visit, and a docked time that a route's Trim changes.
- The launches found are searched again after each load.

Full history: `done/todo-and-known-bugs-v14.md` and `-v13.md`.

---

## REAIM-MOON-LAUNCH: a looped mission or supply route from the Mun or Minmus to another planet [BUILT 2026-12-23 and 24, V49M, V49K, V50M and V49G green; OPEN: recorded flights of two ends; missions, re-aim, low]

- A recorded flight from a moon that ends in a landing, and one that ends at a station, with their lanes. No committed fixture has either; the made-up ones are green.
- Two moons of Jool drift apart after about 9 launches from a moon, which a wait cannot mend (`route-and-loop-rules.md` section 7).

Full history: `done/todo-and-known-bugs-v14.md` and `-v13.md`.

---

## ROUTES-FINISH-1-0-6: finish and prove supply routes as a complete game mechanic [FILED 2026-12-16 from the owner's messages of 11:40Z and 12:14Z; every build step but the ones below is in 1.0.6 and flown green; OPEN: the list below and the owner's own play; logistics, medium]

The owner's rulings of 2026-12-16 to 12-25, the build steps and the flights are in the archived text; the rulings are also in `docs/dev/supply-routes-index.md` section 5 and `docs/dev/route-and-loop-rules.md`. The order of what is left, loops and routes together, is `docs/dev/plans/plan-one-launch-planner.md` section 4.

Still to build

- Docked time left out at a stop in orbit, and the waiting cuts of loops (item A4 / C5): ROUTE-DOCKED-TIME-IN-RUN.
- A re-dock at the depot the flight starts docked to is not folded into the origin; it stays a pickup or delivery stop there.
- A single dock flown from the station's half stays as recorded: no second window tells which half is the ship.
- A station moved while a run is under way and put back before that run docks does not give the run back; the route is timed anew from there (`RouteOrchestrator.ReconcileCursorClock`).
- After the destination was moved and comes back, up to 8 runs of a two-station route still leave from where the start station was recorded (about 3 km off the live one), by design of plan 4.6 item 3.
- The Space Center draws an approaching ship without the approach correction.
- A landing on a moon that turns by itself is counted with one lap when a planet-to-planet route asks for room, although it waits longer when its arrival may not turn.
- A save flown in 1.0.6, then 1.0.5, then 1.0.6 again makes the ship under way jump once (known limit, not to be fixed).

Still to test

- B8: a true linked pair, A to B and B back to A, dispatching in turn. IR-16 links two routes of one save, but no fixture holds two flights between the same two stations in opposite directions, so it needs a recording.
- B9: routes on the modded installs beyond MC-6 and the Outer Planets lanes, and on the copy of the owner's own game.
- A flight that qualifies only once it is trimmed, really flown (`rover-relay-c-trimmed-only` is made up; RVR-26 green).
- A start station with a tank for the ship's fuel, so that the circling fuel is charged in the game (Station A of the LSD fixtures has no monopropellant tank).
- A recorded flight with a ground dock before a launch to a station (LSD-15's fixture is derived).
- A career twin of the inter-body fixture.

Small, from section D

- A look in the game at the Logistics rename field losing focus (D7); a lane whose transport refines on the way to a depot stop (D12); a lane for a trimmed leg that ends just short of its last dock, and an untrimmed route of that shape is still created (D13); RVR-26's pin on `Endpoint named by a recording` (D14); a forced stop (`FlightRecorder.ForceStop`) forwards no harvest windows its recorder still holds, code read only (D3).
- D4: rebuild the logistics design PDF on the PC (`python scripts/build-design-pdfs.py parsek-logistics-supply-routes-design`).

Limits that are final for 1.0.6: no crew delivery; one route per recorded flight; ElectricCharge is never route cargo; a deleted route loses the cargo it has taken; a run in flight cannot be cancelled; a route connects by docking port or claw only.

Done when: the list above is done and the owner has flown routes at stations, between moons and to another planet in his career without filing a new route bug.

Full history: `done/todo-and-known-bugs-v14.md`.

---

## PART-MOD-SUPPORT-PRIORITY: support the next popular part mods, in the owner's order [FILED 2026-12-16 from the owner's request; ranks 1 to 12 built or checked by 2026-12-25; OPEN: Textures Unlimited; more mods only on the owner's word; mods, ghosts, low]

- The ranked list, per-mod gaps and the owner's rulings are in `docs/dev/plans/part-mod-support-priority.md`. KIS is not supported (owner ruling 2026-12-16: "we will stay close to the stock systems").
- Left of the list: Textures Unlimited (rank 11). Kerbal Atomics, Cryo Engines and Cryo Tanks of rank 5 followed on 2026-12-25 (NERTEA-PARTS-2, archived).
- Gap in what the sweeps measure: `PartParityStateRules` plans stock deploying modules and their subclasses only, so the mods' own modules (`ModuleDeployableHabitat`, `ModuleDeployableCentrifuge`, `ModuleAdjustableLeg`, `ModuleCurvedSolarPanel`, `ModuleMultiJettison`, `WBIPropSpinner`, `ModuleDeployableEngine`, `ModuleMultiStateEngine`, `ModuleAdvancedColorChanger`) get no state case and no exclusion line; the `ModPartModules` cells of PP-23 cover those the ghost replays.

Full history: `done/todo-and-known-bugs-v14.md`.

---

## LAUNCH-SITE-MOD-SUPPORT-PRIORITY: support launch-site, build-anywhere and colony mods, in the owner's order [FILED 2026-12-16 from the owner's request; ranks 1 and 2 (Kerbal Konstructs, KSC Switcher) BUILT 2026-12-22, lanes KKS-1 and KSW-1 green; the rest waits for the owner; mods, launch sites, logistics, medium]

- The ranked list, per-mod gaps and the owner's rulings are in `docs/dev/plans/launch-site-mod-support-priority.md`. Left, in order: 3 Extraplanetary Launchpads and Simple Construction, 4 colony mods (MKS / Konstruction, Pathfinder, Kerbal Colonies), 5 Kerbal Konstructs facilities, 6 Ground Construction, 7 3D printing.
- Not measured: a Kerbal Konstructs site that is a runway, a site pack with many sites (KerbinSide Remastered), and Real Solar System with KSC Switcher.
- Next step when it resumes: rank 3, one test install with Simple Construction and a lane for a build at a base followed by a rewind.

Full history: `done/todo-and-known-bugs-v14.md`.

---

## ROUTE-DOCKED-TIME-IN-RUN: time docked at a middle stop is replayed by a supply route and counted in one run's length and its cadence [FILED 2026-12-13 from owner ruling R15; ground stops DONE 2026-12-22 and 23 for routes and looped missions, every lane green; stops in ORBIT OPEN; logistics and missions, medium]

- Stops in orbit (step 3 of `docs/dev/plans/plan-route-instant-docks.md`): cut whole station orbits, so the ship meets the station at the same phase, for routes and looped missions (LONG-DOCKED-STAY-IN-ORBIT-NOT-CUT is what the player sees).
- Kept as recorded, each with its reason in the log: a ground stop between two flights (`flight-before-and-after`), one whose run before it cannot be read (`run-before-unread`), re-aimed routes and station ladders; for looped missions also a mission that ends docked, a stop before a flight on a loop with no launch window, and a loop whose copies overlap (`overlapping-copies`). Rows `BaseStay` of the flight matrices.
- A stage dropped before a stop and still falling while the docked time is left out jumps ahead in its fall by that time.
- No flown recording has a ground dock before a launch to a station (LSD-15's fixture is derived), so the docked pair on the ground is not seen there.

Full history: `done/todo-and-known-bugs-v14.md`.

---

## DOCKED-PARTNER-OF-A-DROPPED-FLIGHT-READS-DELETED: a craft predicted to touch down could be recorded as destroyed after the flight that docked with it is discarded [FILED 2026-12-25 from the review of STAGE-OF-A-DROPPED-FLIGHT-STAYS-CRASHED; from the code, not seen in a flight; recording, low]

- While the live flight holds the dock, `PredictedCrashReconcilerHost.IsMergePartnerOfLiveTree` keeps the crash and touchdown checks off the partner. Discarding the flight drops that evidence. When the partner was the vessel the dock merged away, no vessel carries its launch guid any more, and with a `StockHeldVesselUT` the touchdown check ends in `StockDeleted` (Destroyed, crew dead) although the craft is part of the docked ship.
- It could happen before at the next commit or FLIGHT entry; since the owner trigger it can come about 2.5 s after the discard.
- To do first: check in the decompiled dock code which of the two vessels keeps its `Vessel.id`, then show it with a test or a lane.

---

## PLANET-MOD-SUPPORT-PRIORITY: support planet packs, other star systems and interstellar engines, in a ranked order [FILED 2026-12-16 from the owner's request; Outer Planets Mod, calendar mods and Minor Planets Expansion DONE; the rest waits for the owner; mods, medium]

- The ranked list is `docs/dev/plans/planet-mod-support-priority.md`. Next on it: RSS alone with KSC Switcher, then GPP and rescales. Bottom: interstellar engines that change an orbit while on rails (PersistentThrust, Alcubierre warp), which break the on-rails recording model.
- Ghost solar panels and smoke lighting read `Planetarium.fetch.Sun`, wrong in another star system; a few "Kerbin" fallbacks remain.
- Read what RSS DateTimeFormatter prints.
- Not flown: a recording made around a body of Minor Planets Expansion.
- Outer Planets Mod (rows and stored points only, no replay stands wrong): `SplitRuleV4.BodyOf` / `IsParentOf` (`Recording/SplitRuleV4.Facts.cs`) read a frozen stock table, so a burn around a body of the pack is never cut and an SOI change into or out of one does not count; the same table keeps Eeloo as a planet of the Sun. A fix is a new rule version.
- Next step: the owner reviews and reorders the list; then the small fixes.

Full history: `done/todo-and-known-bugs-v14.md` and `-v13.md`.

---

## NEXT-TESTS-TO-BUILD-2026-11-11: the ranked list of tests worth building [OPEN: one optional test; no known defect]

- Without KSPCommunityFixes, done 2026-12-25 on the install `stock-nofixes`: NCF-1 `_2013` (40 passed, 2 skipped, as S1.4), NCF-2 `_2015` (9 passed, 1 skipped, as L3) and NCF-3 `_2016` (the reload of the parts database, no Parsek problem). The three stay operator lanes.
- Career reward sliders: the behaviour is fixed and ruled (REPLAY-AUDIT-T2-TOP-UP), but no lane changes a slider. Left, optional: a lane plus a seam step that sets a career multiplier.
- The route row of the list is item B8 of ROUTES-FINISH-1-0-6 and the looped mission work, not here.

Full history: `done/todo-and-known-bugs-v13.md`.

---

## ARCH-GHOSTMAPPRESENCE-SPLIT: GhostMapPresence is the biggest type left, one static class over 16 files with 63 static fields [FILED 2026-11-14 from the Atlas opportunity row 5 ("GhostMapPresence: source-resolver type, then the static state"). PARKED by the owner 2026-11-14 as later work, not part of the refactor pass (closed 2026-11-15 after the folder move, the cold load leftovers, the six-edge ledger cut, the really-dead removal and the positioner file cut); re-measure planned mid-December 2026. Architecture debt, no behavior defect]

Measured at main 24abf0dba (2026-11-14, Debug): `GhostMapPresence` is 16 files, 16,575 lines,
408 methods, 34,331 IL instructions, and 63 static fields that are not constants (27
reassignable, 36 `static readonly` collections whose contents change; the IL facts of
`scripts/arch/ilfacts.py`). The Atlas row calls it the largest hub inside the residue after the
ledger and the type with the most static fields; its size estimate is 3 to 5 PRs.

Done already, all in place (no new type), on main since 1.0.2:

- W5a (2026-11-07): the static-state map,
  `docs/dev/research/ghostmappresence-static-state-map-2026-11-07.md` (every field with its
  writers, readers, reset paths and lifetime; the 13 index-keyed stores all shifted by
  `ShiftIndexKeyedPresence`; outside production code writes two fields and reads three).
- W5c / W5c2 (2026-11-08): `ResolveMapPresenceGhostSource` (603 lines) and the flight map
  deferred-create and orbit-reseed passes split into named units in the same files, each pinned
  first by a characterization golden (`MapPresenceSourceResolveCharacterizationTests`,
  `FlightMapPassCharacterizationTests`).
- W5d1 / W5d2 (2026-11-10): `RefreshTrackingStationGhosts` (484 -> 25 lines) and
  `UpdateGhostOrbitFromStateVectors` (410 -> 87), pinned by
  `TrackingStationRefreshCharacterizationTests` and `StateVectorOrbitUpdateCharacterizationTests`.
- W5b (a separate source-resolver type) was dropped on 2026-11-08: a plain MOVE raises the
  replayed residue by one (263 -> 264 then), because the resolver's call set reaches five members
  of the knot (`ParsekFlight.BodyFixedPrimaryCoversPlaybackUT`,
  `GhostPlaybackEngine.ShouldUseLoopAnchoredDebrisChain`, `EffectiveState.EffectiveTipRecordingId`,
  `ParsekScenario.Instance`, `RecordingStore.CommittedRecordings`).

Still open: (1) the source-resolver type as a DECOUPLE, the five knot answers passed in as
delegates or values, plus a decision on the `TrackingStationGhostSource` enum that 25 files spell
as `GhostMapPresence.TrackingStationGhostSource` (the static map's count); (2) the static state:
moving the stores into holders or owner types, keeping the two lifetimes the map records (the
ghost-pid and Tracking Station stores die with the ghosts, the flight per-frame stores only in
`ClearFlightMapPresenceState`), the re-entrancy depth counters inside one try / finally, and the
index-keyed stores on the committed-list contract.

Proof: a characterization golden before each step, `il_compare.py --fold` for any pure move, the
semantic ratchet for the residue, then map flights. Lanes whose specs pin `[GhostMap]` lines
(measured by grep at 24abf0dba): CI-2, CN-5, GUI-6, GUI-9, V5-ts-loop-arrival, V6T, V7T. The
map picture lanes TP-1..TP-9 and the standalone-loop map lanes SLM-1, SLM-1T and SLM-2 fly
ghost map presence too.

Multiplayer (2026-11-14): not needed for multiplayer. `RivalMapPresence` (R3W-18) is a new type
built only on the `GhostMapVessels` primitive that P3-01..P3-05 carve out
(`docs/dev/plans/multiplayer/r0b-prep-map-watch-codec.md`); everything keyed by recording index,
chain, overlap cycle or own render state stays in `GhostMapPresence`, and rivals never run it.
Leave this parked for multiplayer's sake. If it is done anyway: make P3-01..P3-05 its first PRs
so the primitive is not extracted twice, land P3-02 after P2a-07 (both touch
`GhostMapPresence.StateVectors.cs`), and never run it concurrently with P3.

---

## SEAM-REFUSED-LOAD-KEEPS-SAVE-FOLDER: after a refused `LoadGame` the harness saves the running game into the refused save's folder [FILED 2026-12-23 from the space center test flights; test seam only, no player path; S; OPEN]

`NewSaveStarter.LoadSave` sets `HighLogic.SaveFolder` to the asked save before it loads, and `RaceLoadGatePatch`
can turn the start back afterwards (another race's site table, a changed Kerbin). The running game then goes on
under the refused save's folder, so its next save lands there. A player's refused load goes back to the main
menu, where no game runs. Fix: the seam's `LoadGame` puts the old folder back when the start is refused. No
committed lane loads a refused save while a game runs.

---

## EDITOR-LOAD-FREEZE-SITES-3: KSP froze once while opening the VAB in a race save [FILED 2026-12-23, seen once, cause unknown; OPEN]

- Seen: `2026-12-23_0636_SITES-3-launch-rules`, KILLED on the step budget (build 6c68fcfaf, stock-tree copy 2, two
  other games flying). The first `GoToEditor` of the lane never answered: the game wrote nothing for 178 s and the
  harness killed it. No exception, no error line, no crash folder, no Windows hang event.
- Where: after stock's `HighlightingSystem : Framebuffer depth data is not available` warning and before
  `[UiApp] Awake: EngineersReport`. The same build passed that gap in 3 ms on each of SITES-1's four editor loads
  minutes earlier, and neither green run logs a Parsek line in it. Parsek's race sync starts later (`[RaceSync] own mirror`).
- Not seen again: 13 editor loads on b583515ce the same day (SITES-3 three times, SITES-1 once), one flight beside two
  other games with 2.2 GB of RAM free. A watcher stood by to dump the thread stacks; run it beside SITES-3 again
  when the lane flies next. On 777fd0ede (2026-12-23) SITES-3 and SITES-1 went through again, watcher beside SITES-3, no stall.
- Two of those SITES-3 flights logged stock's `[AlarmClockUIAddPane]: There are no alarm types loaded` and a
  NullReferenceException while the toolbar apps started, the step after the point where the frozen run stopped.
  Stock says so while no `AlarmClockScenario` runs yet. Both flights went on; no link shown.
- Not known: whether stock, Parsek or the machine stood still. KSP.log ends about 60 lines before Player.log, which
  has the real end.

---

## MP-HOST-FILTERED-SKIP: a neutral skip reason for an entry its host leaves out, `HostFiltered` [BUILT 2026-12-22, branch `mp/r3w-01-host-filtered-skip`; multiplayer R3W-01; no player-visible change, no host sets it until R3W-09]

`GhostPlaybackSkipReason.HostFiltered = 20` (token `host-filtered`): the engine counts the skip and
destroys a live ghost in the slot, and reports nothing about the flight. `PlaybackDisabled` could not
serve: it is the player hiding a ghost and still reports the hidden past-end completion. The enum is
never saved; 20 was free on main (d3bea0520) and on `multiplayer` (9f2caeade).

The frame summary line prints `hostFiltered=N` only when N is not 0, so the committed-recording host's
line keeps its exact text. There is no per-entry cause in the flags: `skipReasonDetail`, which the plan
names, was removed with PLAYBACK-ZERO-GHOST-SPIKES-1207 because nothing read it. The filtering lane logs
its own cause when its decision changes (R3W-07).

Gate: `GhostPlaybackSkipReasonTests` (its `EveryReason_HasADistinctValueAndToken` also reds when a merge
of main puts a second member on 20).

---

## MP-R0B-P2C: the playback engine writes its diagnostics through a sink and reads a shareable spawn budget [FILED 2026-11-16 by the multiplayer plan `docs/dev/plans/multiplayer/r0b-prep-playback.md`, prerefactor P2c (tasks P2c-01 to P2c-04); single-player behavior unchanged; architecture work, no defect]

So a second `GhostPlaybackEngine` can later run beside the player's own, the engine stops
writing the static `DiagnosticsState` and its spawn throttle reads a budget object two engines
can share. Close this entry when P2c-01 and P2c-04 have both landed.

- ~~P2c-01~~ (`LoopSyncParentIdx` read-only on `IPlaybackTrajectory`): done 2026-11-16, branch
  `mp/p2c-01-loop-sync-readonly`. The interface declares only the getter; `Recording` keeps its
  setter for `CommittedListOptimizer`, the one production writer.
- ~~P2c-02~~ (health counters through `IGhostPlaybackDiagnosticsSink`): done 2026-11-16, branch
  `mp/p2c-02-engine-diagnostics-sink`. The six `DiagnosticsState.health` increments moved
  verbatim into `GlobalGhostPlaybackDiagnosticsSink`, which the one-argument engine constructor
  builds per engine; `GhostPlaybackEngineDiagnosticsSourceGateTests` keeps the counters out of
  `GhostPlaybackEngine*.cs`. Owed: in-game `Diagnostics` category on lane H27 (nightly).
- ~~P2c-03~~ (frame budget, history and threshold through the sink): done 2026-11-16, branch
  `mp/p2c-03-engine-diagnostics-budget`. The sink gained `ClearPlaybackBudget`,
  `PublishPlaybackBudget`, `AppendPlaybackFrame` and `CheckPlaybackBudgetThreshold`; the global
  bodies are the three early-return resets, the six `DiagnosticsState.playbackBudget` writes, the
  `playbackFrameHistory` append and the `DiagnosticsComputation` threshold call, verbatim and in
  the same order. The source gate now forbids every `DiagnosticsState.` and
  `DiagnosticsComputation.` token in `GhostPlaybackEngine*.cs` and pins the publish, append,
  check order. The two P2c-02 destroy tests now stub the Unity resource teardown (they threw
  `SecurityException` on the Windows test host). Owed: in-game `Diagnostics` on lane H27.
- ~~P2c-04~~ (`GhostSpawnFrameBudget`): done 2026-11-16, branch `mp/p2c-04-spawn-budget`. The
  per-frame spawn cap is now a `GhostSpawnFrameBudget` object (`Used`, `MaxPerFrame`, `Consume`,
  `ResetForFrame`). A third engine constructor takes an optional shared budget; the existing two
  chain to it with null, so the single-player engine builds and owns its budget and resets it in
  `ResetPerFramePlaybackCounters` as before, while a budget passed in is never reset by an engine
  (its owner, R3W-09, resets it once per frame). `frameSpawnCount` stays the engine's own count for
  its frame log lines; the throttle line prints the budget's numbers with unchanged text. Tests:
  `GhostSpawnFrameBudgetTests`. In-game `GhostPlayback` (lane S1.4) passed on 2026-12-22; owed:
  `GhostLifecycle` (LT-5).

---

## MP-P2A-PLAYBACK-CATALOG, P2a-06 as built: the production anchor world-frame resolver reads the catalog [DONE 2026-11-16, branch `mp/p2a-06-anchor-world-frame-catalog`; refactor, no product change; part of MP-P2A-PLAYBACK-CATALOG below]

`ProductionAnchorWorldFrameResolver` (`Source/Parsek/Rendering/`) holds an `IPlaybackCatalog`
from a trailing optional parameter of its one modelled-world constructor (null reads
`RecordingPlaybackCatalog.Own`; the parameterless constructor and both construction sites,
`AnchorPropagator` and `RenderSessionState`, pass nothing). The relative-boundary context
builder takes the focus tree from `catalog.TryFindFocusTree(rec.RecordingId, rec.TreeId, ...)`
(the L4 order: committed trees, then pending, id-or-containment) and the pending tree from
`catalog.PendingTree`; the private `TryFindFocusTree(Recording)` copy is deleted. Proof: two
fake-catalog cells in `ProductionAnchorWorldFrameResolverTests` (a tree only the catalog holds
resolves; a tree only the store holds fails `focus-tree-missing`). Owed on the PC: in-game
`MapRender`, lane S1.7 (`GhostMap`, S1.6 and H44, passed on 2026-12-22).

---

## MP-P2B-PLAYBACK-LANE: the per-engine ghost playback state moves off `ParsekFlight`, so a second engine for rivals can run beside the player's own [FILED 2026-12-22 for the multiplayer prerefactor P2b (`docs/dev/plans/multiplayer/r0b-prep-playback.md`, P2b-01 to P2b-10). DONE 2026-12-22, lanes owed: P2b-02 to P2b-06 on branch `mp/p2b-02-playback-lane`, P2b-07 and P2b-08 on `mp/p2b-07-lane-late-update`, P2b-09 and P2b-10 on `mp/p2b-09-lane-resets`; refactor, no product change]

`ParsekFlightPlaybackLane` (`Source/Parsek/Controllers/`, reached as `ParsekFlight.Lane`) holds what
one playback engine positions its ghosts with:

- P2b-02: the seven log-once sets (`loggedOrbitSegments`, `loggedOrbitRotationSegments`,
  `loggedRelativeStart`, `loggedRecordedRelativeStart`, `loggedRelativeBodyFixedPrimaryStart`,
  `loggedAnchorNotFound`, `unknownFrameTagWarned`).
- P2b-03: the orbit cache and its twin `orbitCacheSources` (same keys), which move together: a cache
  entry is only reused while its own source elements match.
- P2b-04: `GhostPosEntry`, the entry list, `AddOrReplaceGhostPosEntry`, the two re-apply frame stamps,
  and `ShortRecordingId` from the positioner. The compiled lane then names neither `ParsekFlight`
  nor the positioner, which keeps it out of the semantic residue (`scripts/arch/test_semantic.py`).
  `GhostPosMode` and `RelativeAnchorPoseSnapshot` stay nested in `ParsekFlight`.
- P2b-05: `cachedLoopUnits`, the one set the engine, the positioner and the map readers share
  (`ParsekFlight.CurrentCachedLoopUnits` forwards it). `builtLoopUnits` stays on the playback host.
- P2b-06: `ParsekFlightGhostPositioner(host, lane, catalog)` holds its lane as a field, and every
  `host.Lane.` read in it became `lane.`; the proof adds
  `--alias-field Parsek.ParsekFlightGhostPositioner::lane=host`.
- P2b-07: the late-update re-apply and the terrain clamp take the lane, and the re-apply also the
  positioner built on that lane (its attitude seams, catalog and log-once sets decide the pose, so
  another engine's entries must not go through `ParsekFlight.Positioner`). The attitude seam ease
  (`AttitudeSeams`, was on the playback host) moves to the lane: it follows one watched ghost and
  caches coast plans by recording id. The two late-update in-game categories (`GhostReapplyFrame`,
  `ChainTipBlockedGhost`) already fly in LT-5.
- P2b-08: the positioner's watch and ghost reads go through the lane: `Watch` (`IGhostLaneWatch`: the
  watched ghost's anchor for the render distance, the watched ghost object for the attitude hand-off,
  and the zone rendering with its watch cutoff and protection) and `GhostWorlds`
  (`IGhostWorldLookup`: a ghost's position by recording id, for the trace). `ParsekFlight` implements
  both for its own lane. The positioner now reads nothing but `Log` from its host.
- P2b-09: the recording catalog (`IPlaybackCatalog`) is the lane's `Catalog`: the own lane is built with
  `RecordingPlaybackCatalog.Own`, the positioner reads `lane.Catalog` and takes no catalog of its own,
  and the playback host's Re-Fly anchor candidates read `host.Lane.Catalog`. A lane has no default
  catalog, so a second engine cannot fall back to the player's timeline by leaving it out.
- P2b-10: the lane owns its resets. `ClearForTeardown(reason)` (scene teardown,
  `DestroyAllTimelineGhosts`) drops the orbit cache and the seven log-once sets,
  `ClearIndexKeyedState(reason, index)` (a committed recording removed or inserted, the manual
  preview's stop) the orbit cache and the two orbit sets, `ClearOrbitCache()` is the lane half of
  `Positioner.ClearOrbitPlaybackCaches()`. The first two log one line. No reset touches the position
  entries, the loop units or the attitude seams, as before: the first two are renewed every frame and
  the seams prune themselves. Kept as it was: `loggedRelativeStart` and `loggedAnchorNotFound` are
  built from a recording index too but are not dropped when the list shifts, so one diagnostic line can
  be missing or repeated after an optimizer cut. `ParsekFlightPlaybackLaneTests` holds each reset to its members, a
  second lane to keeping everything, and a new lane member to being in a reset or named as kept.

Proof per step: `scripts/refactor/il_compare.py --fold Parsek.ParsekFlight=Parsek.ParsekFlightPlaybackLane`
reports no moved-body difference; P2b-07 replaces field reads with parameters, which no fold covers,
so its bodies are compared with those reads normalized to one token, and so are P2b-09's; P2b-10
changes only the bodies at the clear sites. Lanes are owed once for the whole series, after P2b-10
(section 6.4 of the plan).

---

## MP-CHEATS-OFF: KSP's cheats are off in a multiplayer game, and its creator chooses whether teleport test mode is allowed [BUILT 2026-12-26, branch `mp/r7-03-no-cheats`; multiplayer R7-03, design 7.2, 7.12; not seen in game]

Owner: "we need to block these in multiplayer games, they're game breaking" and "this should be a toggle when creating the
multiplayer game". Every scene of the save switches off what is on (`ParsekRaceCheatHold.Sweep`), and the debug menu's controls
are refused there (`Patches/RaceCheatBlockPatches.cs`). As built: `docs/dev/plans/multiplayer/r7-owner-review.md`, R7-03.
- Open: a physics value changed in the debug menu before the load is not put back; the content check compares it.
- Open: another mod that writes a cheat switch during a flight is not stopped until the next scene; the flight carries the mark.
- Open: the content check does not compare `SolarLuminosityAtHome`, `SolarInsolationAtHome`,
  `ApplyDragToNonPhysicsPartsAtParentCoM` and the EVA material (`RaceWorldValues.Settings`), so a change of those is not seen.

---

## MP-RIVALS-LOOPS: a rival's loops and supply routes fly in the other players' games [BUILT 2026-12-27 in 5 parts, lanes RACE-43 to RACE-48 green; OPEN: the shapes below; multiplayer R7-12, design 4.3, 6.1, 7.7]

Owner: "ghosts and map icons + trajectories should be rendered for these also". Built: loops round one planet with no dock, one ship at a
time (`Missions/PlainLoops.cs`, `RaceCore/StandingCodec.Loops.cs`, `RaceWorld/RivalPlaces.cs`). As built:
`docs/dev/plans/multiplayer/r7-owner-review.md`, R7-12.
- Built too (part 2, 2026-12-27): loops to moons and from an orbit round the Sun, launch by launch (`Missions/LaunchList.cs`,
  `RaceCore/LoopLaunches.cs`, drawn by `RaceWorld/RivalFlight.Launch.cs`). A loop with an orbit round a body this install has not is counted as
  `notLooped[orbit]` and shows its flight once.
- Built too (part 2, 2026-12-27): loops from one planet to another, each of the ships that are under way at once with its own row.
- Found in the own game: in `interbody-route-recorded`, looped, nothing was recorded from the edge of one body to the next, and where the clock
  waits there (125,000 s in one launch) the ship is drawn on the line between two samples over two bodies, 8.7 million km from Duna. Not changed; a rival is not told such a launch.
- Built too (part 3, 2026-12-27): loops from the ground to a station in space round Kerbin, told beside the rival's station (`RaceCore/StandingLoopBeside.cs`,
  `RaceWorld/RivalFlight.Beside.cs`).
- Built too (part 4, 2026-12-27): supply routes, launch by launch while they send ships (`RaceExport/RaceExportSource.Routes.cs`,
  `RaceCore/LoopDepartures.cs`).
- Built too (part 5, 2026-12-27): launches turned into the tilted orbit of a station (Mun, Minmus, Duna, Jool; `tilt` in a `LAUNCH`). With it 75 of the 167 routes that the committed
  and forged flights offer are told, and each of their launches but about one of twenty to a station round Kerbin that meets it up to 3 s early or late (`launch left out:`
  `faster-or-slower-to-its-station`). Open: see part 6.
- Built too (part 6, 2026-12-27): loops and routes that start at a station. 90 of the 167 routes and 51 of the 76 committed loops are told.
- Built too (part 7, 2026-12-27): routes to and from bases on the ground, and routes that dock more than once (`HIDES` in a `LOOP`). 146 of the 167 routes are told.
- Built too (part 8, 2026-12-27): ships that stay docked for long (`RivalFlight.KeepNear`). 150 of the 167 routes are told. Open: 2 routes with two turns at one body (`tilted-turn`), 6 led along the station's orbit, 2 that fly beside another ship (`station-stay`, a made-up one), 2 tours. A launch from a base that was moved since is left out.
- Built too (part 9, 2026-12-27): ships that fly faster or slower to meet their station (`hurry` in a `LAUNCH`, `Core/StationHurry.cs`, `RaceWorld/RivalFlight.Hurry.cs`). 154 of the 167 routes and 56 of the 76 committed loops are told. No lane shows one yet.
- Open: loops whose ship is led along the station's orbit (Duna, Ike: 4). RACE-49 (a station round the Mun) is green in KSP. RACE-50 (a long stay docked) is green in KSP. RACE-51 (a base) is written and not flown. RACE-46 (a ship docks
  with its rival's station and comes home) is green (run 2026-12-27_1351), and RACE-47 (a supply route) too (run 2026-12-27_1422).
- Open: loops launched again before they are over round one planet, and tours (part 2). Until then each shows its
  flight once, and the owner's log says `loop not shared: tree= reason=` or, for one launch alone, `launch left out: tree= at= reason=`.
- RACE-44 (a loop to the Mun) is LIVE-PROVEN 2026-12-27 on 50e6feb9b3. RACE-45 on d9c884bf6d (thirty loops cost
  0.18 to 0.53 ms a frame on its first flight, which was red by counts the lane had wrong).
- Open: a loop turned off keeps no date in the own save, so its row ends at the first sync that sees it, not at the click.

---

## MP-NOT-SCORING-IN-WINDOW: the Space Race window says which dates, players and installed parts do not score [BUILT 2026-12-23, branch `mp/r3e-15b-race-facts`; multiplayer R6-12, design 7.2, 7.8, 7.12, 7.13]

A date flown with a part that does not count, or after a mark on the whole save, reads "0 points", and its
hover says why. A player whose tech tree, physics settings or planets are not the game's, or whose game has come to a mark
on the save, reads "not scoring", and the header counts the installed parts that do not count. The debug actions that mark a save are MP-DEBUG-TOOLS. As built:
`docs/dev/plans/multiplayer/r4-r6-board-and-rules.md`, R6-12.

---

## MP-UNCOUNTED-IN-STANDING: a shared flight says which of its parts keep it from scoring [BUILT 2026-12-23, branch `mp/r3e-15b-race-facts`, the import check branch `mp/r3e-25-import-check`; multiplayer R3E-25, design 7.12; not seen in game]

Each flight a player shares lists the four earliest parts on the way to its vessel that are outside the race's
part sets or have changed values, each from its first date (`RaceCore/UncountedPathWalk.cs`,
`RaceExport/RaceExportSource.Uncounted.cs`). A flight recorded while the tree, the physics settings or the
planets differ carries a `ContentDiffers` tool use, and a node bought under another tree marks the save.
Single player records none of it. As built: `docs/dev/plans/multiplayer/r3-export-and-exchange.md`, R3E-25.
A rival's game walks the same way over the files it copied (`RaceCore/RivalImport.Parts.cs`,
`RaceExport/PayloadPathNodes.cs`). When they show a part before the first date the standing lists for that flight,
the standing is withdrawn and the player gets the "files were changed" note until the next right share.
- Not seen by that check: stowed parts, replaced flights, changed values, and the craft of a flight whose chain of
  recordings is not all there. The plan names each case.
- Open: a launch clamp of a mod whose module is not named `LaunchClamp` counts as a part of the ship in the list,
  though the warning before the flight knows it by its class.

---

## MP-SUIT-CHOICE-BLOCKED: in a race save stock's suit window offers no other suit [BUILT 2026-12-23, branch `mp/r5-14-suit-picker`; multiplayer R5-14, design 7.4]

The window opens as always and the helmet, neck ring and suit light stay the player's. The suit buttons
are grey, stock's suit label says "Your suit in this game", and a choice that gets
through anyway is refused (`RaceSuitPickerPatches`). Opening the window also no longer puts a race
kerbal who has never been outside in the first suit of the list, which stock does by itself.

Gates: `RaceSuitPickerPatchTests`; in game `RaceLooks` `SuitChoiceIsBlockedInARaceSaveOnly`
(RACE-9, green 2026-12-23). Owed: one look at the label's second line in the window.

---

## MP-OWN-CREW-SUITS: in a race save the player's own kerbals wear his suit, `RaceLooks` [BUILT 2026-12-23, branch `mp/r5-11-own-suits`; multiplayer R5-10 and R5-11, design 7.4]

Every crew kerbal is put in the player's race look when a scene loads, and every later one as he joins
the crew (`RaceLooks`, owned by the race session). Applicants, tourists and kerbals waiting for rescue
keep their suit until they join. Nothing is kept in the save. Without the look's expansion the crew
wears stock's blue or orange base suit (MP-RIVAL-DRESSER), the blue one dyed in the player's color when
the kerbal goes outside (`RaceSuitDyePatch`, 2026-12-23).

Gates: `RaceLookDressTests`; in game `RaceLooks` `OwnCrewWearsTheLook`, passed on the PC on 2026-12-23 with and without the expansions
(RACE-9 hosts it from now on).

**Open: the inside view.** Stock shows the white suit in the cockpit and on the crew portrait for every
base suit, so without the expansion those views do not match the kerbal outside. A postfix on
`Kerbal.SetupKerbalModel` could paint the material, if the model inside is laid out like the one
outside; that has to be looked at in the game first. Stock's own expansion suits do not match inside
either (vintage: orange sleeves, future: white-gray; seen 2026-12-23), so this is stock's habit.

---

## MP-RIVAL-DRESSER: a rival's ghost kerbals wear the rival's suit, `RaceLookDresser` [MERGED 2026-12-23 (PR 3492); multiplayer R5-08 and R5-12, design 7.4; no player-visible change, nothing calls it in play until R5-09]

- **Colors (S3a).** Light purple (0xE0B0FF) for the white base suit (owner, 2026-12-23; white before), green (0x4FA83A) for the slim suit, whose cloth is a dark
  olive gray, orange for the vintage one, blue for the future one (owner, 2026-12-23; swapped that evening). Kept apart
  in hue. Light purple is close to the blue for a red-blind player, so a rival's
  name stands beside the color.
- **The suits match since the same evening:** stock's kerbal parts come in a light blue vintage and an orange
  future suit; the race puts on stock's orange vintage (`vintage_<gender>_0`) and blue future one
  (`future_<gender>_1`), on ghosts and on the player's own kerbals.
- **Without an expansion** the vintage look is stock's orange base suit and the future look stock's blue
  one (`default_<gender>_0`, `_3`). Seen on the PC on 2026-12-23 on a copy without the expansions: stock
  lists both and the base game holds their textures. No art is made, nothing ships.
- **The blue one is dyed** in the player's blue since 2026-12-23 (branch `mp/r5-12-blue-suit`): stock's own is
  mostly white from the front. The future suit itself, where Breaking Ground is installed, is not dyed. The owner can still choose the undyed one (card of 2026-12-23): `ReplacementIsDyed` in
  `RaceLookTable` turns it off.
- **The dresser** builds any recorded kerbal as the look's own part where it is installed, else as the
  base part with that suit's main texture and bump map on a copy that goes with the ghost.

- **Bug fixed on the way: a ghost with a Vintage or Future kerbal threw without the expansions.** Stock
  still lists those four kerbals there, found by name and with a prefab, but never sets them up, so the
  ghost builder's first module search threw (`GhostVisualBuilder.AccumulateAttitudeAxisContribution`, S3
  flight of 2026-12-23). The builder's part lookup (`FindSetUpPart`) now counts such a part as absent:
  the build skips it like any missing part, and the dresser puts on the replacement suit. `main` has
  the same bug in single player (a recorded spacewalk in such a suit, played after the expansion is
  removed) until this change reaches it.

Gates: `RaceLookTableTests`, `RaceLookDresserDecideTests`; in game `RaceLookPartsMatchStock` also holds
the part lookup against stock's own expansion check. H15 at `total=9`
(`EvaGhostDressedForEachLook`) passed on the PC on 2026-12-23, with and without the expansions. Owed:
the owner's look at the dyed blue suit and the orange one beside the real ones.

---

## MP-RACE-LOOK-TABLE, R5-07 as built: the four race looks as data [BUILT 2026-12-22, branch `mp/r5-07-look-table`; no player-visible change; final colors and stock replacement suits since 2026-12-23, see MP-RIVAL-DRESSER]

`RaceCore/RaceLookTable.cs` holds the four looks (design 7.4): the suit, the expansion it needs, the
kerbal part per gender, the stock suit worn without that expansion and the player's color, with the
part name rules. The part names are the ones stock's `ProtoCrewMember.GetKerbalEVAPartName()`
returns. A look number outside the table reads as look 0 with a `[RaceLooks]` warning.

Nothing in the mod reads it yet. It lands on its in-game cell (README rule 2), `GhostVisuals`
`RaceLookPartsMatchStock` on lane H15: the table's part is the one stock picks for each suit and
gender, the base-game parts are loaded, and the name rules match exactly the loaded parts that carry
a `KerbalEVA` module. First readers: R5-08 (parts), R4-10 and R5-09 (colors), R3W-21 (the part rule).

---

## MP-A5-MAP-VESSEL-STYLE, R5-04 as built: a ghost map vessel's name takes a style [DONE 2026-12-22 for the name, branch `mp/r5-04-map-style`; no product change; the orbit color lands with R3W-18]

`GhostMapPresence.ComposeGhostVesselName(name, style)` replaces `BuildGhostProtoVesselName(name)`:
the style's label prefix, then the name (`Ana: Kerbal X`; until 2026-12-23 `Ghost: Ana - Kerbal X`), and `Ghost: ` before the
name without a style. Every own site
passes null and gets the text it had: the ghost ProtoVessel build, the in-place refresh after a
rename, and the Tracking Station's focus target, whose first name was a literal of its own. A rival's
map vessel is in none of the collections the refresh walks, so a rename cannot strip its prefix.

Open, in R3W-18's pull request (its tick is the first caller): `GhostMapVessels.ApplyOrbitStyle`,
`NeedsOrbitColor`, their xUnit cells and the in-game `GhostMap.StyledGhostMapVesselKeepsColor`.
Decompiled KSP 1.12.5 for that task: `OrbitRenderer.Start` is the only stock code that colors a
vessel's own orbit renderer (0.71 grey), `OrbitRendererBase.SetColor` keeps the color on that
renderer (`nodeColor` for the icon, half of it for the line) and touches no material, so coloring one
map vessel cannot tint another.

---

## MP-P3-GHOST-MAP-VESSELS, P3-04 as built: the ghost ProtoVessel mechanics live in `GhostMapVessels` [DONE 2026-11-17, branch `mp/p3-04-proto-mechanics-to-service`; refactor, no product change; part of the P3 track of `docs/dev/plans/multiplayer/r0b-prep-map-watch-codec.md`]

Moved verbatim from `GhostMapPresence.ProtoVesselLifecycle.cs` / `.TargetingAndSelection.cs` into
`Source/Parsek/Ghost/GhostMapVessels.cs`: `BuildGhostProtoVesselNode` (now handed the finished
name), `EnsureDefensiveVesselNodes`, `ResolveVesselType`, `HardenGhostVesselPartPhysics`,
`MakeLoadedGhostVesselPhysicsInert`, `LogGhostVesselMadeInert`,
`NormalizeGhostOrbitDriverTargetIdentity`, `BuildGhostOrbitDriverIdentity`, `IsVesselRegistered`,
`RemoveGhostProtoVessel`, `StripFromSave`, `FindBodyByName`, plus `IsSameVessel` (Normalize calls
it) and the `FindBodyByNameForTesting` seam (cleared by `GhostMapVessels.ResetForTesting`), so
the service reads nothing of `GhostMapPresence`. `BuildAndLoadGhostProtoVesselCore` keeps its
signature and callers: it names the vessel (`BuildGhostProtoVesselName`), calls
`TryLoadGhostProtoVessel(..., GhostMapVesselOwner.OwnTimeline, ...)` (node build through the type
restore, its own Error lines and cleanup) and keeps the "Created ghost vessel" line and the
`GhostCreated` trace; an exception after a good load still removes the ProtoVessel with the same
Error line, which is why `GhostMapVesselLoad` also carries `ProtoVessel`. Forwarders stay on
`GhostMapPresence` for the members called from elsewhere (`StripFromSave`, `ResolveVesselType`,
`FindBodyByName`, `HardenGhostVesselPartPhysics`, `MakeLoadedGhostVesselPhysicsInert`,
`NormalizeGhostOrbitDriverTargetIdentity`, `BuildGhostOrbitDriverIdentity`, `IsVesselRegistered`,
`IsSameVessel`). Proof: `scripts/refactor/il_compare.py` with `--fold
Parsek.GhostMapPresence=Parsek.GhostMapVessels` against a build of 3df7e0dc6: eleven bodies equal;
`StripFromSave` and its lambda differ only by reading `Pids` instead of the
`ghostMapVesselPids` getter; `BuildGhostProtoVesselNode` only by the name parameter; the core is
the split. `GhostMapVesselsTests` gains a source gate that `RemoveAllGhostVessels` tears down
through `UnregisterAllOwnTimeline` (both `Pids.Clear()` mutants red it) and cells for the moved
headless members. Pins unchanged (uncalled 374, cross-type static writes 55, no lifetime or layer
change); `lifetimes.toml` notes for `Pids` / `foreignOwners` now say the own teardown keeps foreign
pids. Owed on the PC: in-game `GhostMap`, `MapPresence`, `MapRender`, `MapView`, `GhostMapOrbits`
in FLIGHT and TRACKSTATION; lanes H44 and S1.6 (both passed on 2026-12-22), GC-4, GUI-9, CN-5, RF-7M, RF-8, FAR-1, V14T, V21T,
V23T. Plan note: P3-04 says the positioner calls `GhostMapPresence.FindBodyByName`; it has its own
`FindBodyByName(List<CelestialBody>, string)`, and the forwarder stays for the presence partials.

---

## MP-LAUNCH-RULES: a race launches from the player's own space center, and from the other sites only when it was made with them [BUILT 2026-12-23, PR #3489; multiplayer R2-08, design 7.3; proven in game the same day]

In a race created without Making History's four launch sites, stock's "Allow Other Launch Sites" option
is held off: at every load, and when the difficulty window closes. Its switch in that window is grey
with the reason as tooltip. In every race the launch lists of the editor and the Space Center show only
the sites the race uses, and a launch from any other is refused with one message and a `[Race] Launch
rules: launch refused site=.. reason=..` line. Refused in every race: the four sites stock offers after a
visit (they favor whoever lives nearest, design 7.3) and a site another mod adds (the other players may
not have it). The rule goes by the race mark, so it holds while Parsek is off in the save.
`RaceCore/RaceLaunchRules.cs` decides, `Controllers/ParsekRaceLaunchHold.cs` holds the option,
`Patches/RaceLaunchGuardPatch.cs` guards the launch and the lists. Proof: xUnit `RaceLaunchRulesTests`.
The in-game category `RaceLaunch` (two Space Center cells, one editor cell) passed by hand on the PC on
2026-12-23; lane SITES-3 (R2-14) hosts it, green on its first flight the same day.

---

## MP-PROGRESSION-HELD: the nine progression settings of a race stay as it was created [BUILT 2026-12-23, branch `mp/r1-21-progression-held`; multiplayer R1-21, design 7.12; in-game cell never flown]

The three reward multipliers, the entry purchase bypass, resource abundance, the two part upgrade
switches, kerbal experience and immediate level-up are set back to the race's values at every load of a
race save and when stock's difficulty window closes. The ones that window shows in a running game are
grey there, with the reason after their stock tooltip; one that still changed is set back with one
message. The rule goes by the race mark, so it holds while Parsek is off in the save. The other
settings stay the player's own. `RaceCore/RaceDifficultyHold.cs` names them,
`Controllers/ParsekRaceDifficultyHold.cs` holds and greys, `RaceSession.ReadDifficulty` reads the values
from the save's `race.cfg` and refuses a copy that does not match the mark's difficulty digest; then
nothing is set back (`[Race] Difficulty not held` line) and the controls are grey all the same. Proof:
xUnit `RaceDifficultyHoldTests`. Owed on the PC: in-game `RaceMode` at the Space Center of a race save
(`ProgressionSettingsHeld`, on lane RACE-9), in a career for the sliders, and `RaceLaunch`, whose switch now goes grey
through the same helper.

Open: Alt+F12 can change a setting between two scene loads; the next load sets it back.

---

## MP-RACE-SITES: which space center stands when, `RaceSites` and the site table [BUILT 2026-12-22, multiplayer R2-01 (#3466), R2-03 (#3473), R2-04 (#3474), R2-06 (#3479), R2-07 (#3482), R2-05 (branch `mp/r2-05-home-position`), R2-09 and R2-11 (#3506) and R2-02 (#3507), design 7.3; open for the items at the end]

What: at every scene request `ParsekRaceBoot` compares the sites that stand with the ones the game
being entered wants and logs `[RaceSites] Reconcile: scene=.. applied=.. wanted=.. action=..`
(nothing while Kerbin is stock and stays so). `RaceCore/SiteTable.cs` holds the four rows of
`kerbin-equator-1`, `RaceCore/RaceSitesPlan.cs` the pure decision, `RaceWorld/RaceSites.cs` the state,
which outlives every save. Since R2-03 the decision is carried out: `RaceCore/RaceSitesSequence.cs` runs
the steps, `RaceWorld/RaceSitesWorld.Terrain.cs` lays a copy of the stock KSC's ground patch at sites 1 to
3 in every race save and takes them away again, `RaceWorld/RaceSitesWorld.Move.cs` stands the working
space center at the player's own site and back (R2-04); `Sites applied` / `Sites restored to stock` say so.

Decided in it:

- **The game announced in the same frame.** A Space Center save quickloaded in game (F9, the load
  dialog) and a revert to the editor ask for the scene while `HighLogic.CurrentGame` is still the old
  game (decompiled `QuickSaveLoad`, `KSCPauseMenu`, `FlightDriver.RevertToPrelaunch`). Both fire
  `onGameStatePostLoad` with the new one in the same call, so the race gate reads that first. It
  matters for a save file copied by hand from another save's folder: a single-player game loaded that
  way would have been built at the race's site.
- **The folder is read at the request, never at the announcement.** Every Resume from the main menu
  fires `onGameStatePostLoad` while `HighLogic.SaveFolder` still names the previous save (decompiled
  `MainMenu.OnLoadDialogPipelineFinished`), and whether Parsek is off in a save goes by its folder. So
  only the race mark and the game mode are kept from the announcement.
- **A net.** After each load a Warn `Loaded game wants other sites` says that a scene was built for the
  wrong game; the next scene change puts it right. One way in is known: a Space Center save copied by
  hand from another save's folder and loaded in flight. When Parsek drops an unchanged recording on the
  way out (`SceneExitInterceptor.SafeWritePersistent`), it writes the flight's own game over the
  `persistent.sfs` stock has just written, so the flight's game is the one that loads.
- **A race save never loads on stock Kerbin (R2-02).** `Patches/RaceLoadGatePatch.cs`, a prefix on
  `Game.Start`, sets the sites up before the save's first scene is asked for. When a step fails (what was
  laid is taken back), when Kerbin is not the stock one (`RaceCore/KerbinFingerprint.cs`: size, turn,
  gravity, the KSC's placement numbers, ground heights at the pad and at eight points far from every
  site; or Kopernicus or KSC Switcher is loaded. Hack Gravity left on from a game Parsek does not manage
  is put back first (`ParsekRaceBoot.RefuseStart`, `ParsekRaceSetup.ReadInstall`): `ParsekScenario.OnAwake`,
  which does it for every game, comes later, and it would read as a mod's gravity), or when the race mark is
  a newer build's or damaged, the
  load is turned back: the player stays at the main menu with one message, `[Race] Race load refused:
  reason=.. path=.. save=..`. Vessels parked at the home site would otherwise be destroyed. Create and
  join ask the same (`kerbin-changed <difference>`).
- **No terrain restart.** Stock starts the terrain for every Space Center and flight after the request and
  reads its patches then (decompiled `PQS.StartSphere`, `SetupMods`); a restart of our own costs 1.3 s and
  can leave two terrain update loops.
- **A race's patch answers on its own side of Kerbin only** (`RaceSitePatch`). Stock's
  `PQSMod_MapDecalTangent.OnVertexBuildHeight` has no such test, so about 13 to 16 km from a space center
  the altitude above ground would have been the opposite site's.
- **The move is three numbers.** Stock places its KSC object from them at every terrain start. Its copies
  of the place (`SpaceCenter`, the launch points, `CommNetHome`) are turned by the same amount; reading them
  from the objects again is wrong in a flight near another planet, by hundreds of metres.
- **The Space Center camera** is lowered in every scene at a higher site, and placed at once: its own update
  does not run while the dialog after a recovery holds it.
- **Parts stock holds outside its KSC object** (R2-02). While a Space Center is open, stock takes the carrier
  of the camera out of the object and puts it back at the scene request. The sites of a race save are set up
  before that request, so a load straight from one Space Center to a race's left the camera about 120 m low
  (lane flight of 2026-12-23). `RaceSitesWorld.ReturnLooseParts` puts such parts back before the move.
  Flown the same day: 458 m over the space center after each of four such loads.
- **An unknown site table** is a refused load too, with nothing changed.
- **A scenery copy (R2-06, `RaceWorld/RaceScenery.cs`)** is the KSC at its top level with every stock
  behaviour, tag and trigger taken off. It is drawn only as near as stock draws the real one: above the
  height where Kerbin's terrain is drawn, nothing would hide a copy on the far side. R2-07
  stands one at every site but the player's (`RaceSitesWorld.Scenery.cs`), site 0 included when the player is
  elsewhere, whether or not a seat is taken.
- **The grass plates (R2-16, `RaceWorld/RaceSitesWorld.Grass.cs`)** under the buildings are part of their
  models and pale beside the darker ground of sites 1 to 3. Their materials (shader `Diffuse Ground KSC`) hold
  the grass colour apart from the paving's, so each site's row carries a factor for it, measured on daylight
  pictures as ground over plate, divided by the same ratio at the stock KSC. It is laid over the material per
  renderer and material slot, never written into a stock material; the plates of a building stock loads or
  upgrades later get it when stock says so (`OnUpgradeableObjLevelChange`). Flown at the three
  sites on 2026-12-23: ground over plate reads within 0.02 of the stock KSC's own ratio at each. Left as it is:
  stock's glow under the mouse skips a coloured plate, because a slot's own property block replaces the
  renderer's (decompiled `SpaceCenterBuilding.HighLightBuilding`); the buildings themselves glow.

**Flown 2026-12-23** by a throwaway spec per site (race, single player, race again): the in-game categories
`RaceSites`, `RaceSitesFlight`, `RaceSitesTrackingStation` and `RaceSitesStock` pass at sites 1, 2 and 3, with
pictures of the space center, both launch areas and every copy; a race save with an unknown site table is
turned back at the main menu. Lanes that host them: RACE-9 and SITES-2 (R2-13, green on its first flight `2026-12-24_0051`);
RACE-10 and RACE-11 will. Lane
SITES-1 (R2-12), green the same day, launches, recovers and visits the Space Center at all four sites.

S1b's scan of the same day moved site 3 from 162.3 W to 166.56 W, 716 m, after those flights; sites 1 and 2
stay. The whole round passes at the new place too (2026-12-23), and the pictures show no step at the edge of
the levelled ground.

---

## MP-RIVAL-FLIGHT: a rival's flight as the ghost engine reads it, `RivalFlight` [BUILT 2026-12-22, branch `mp/r3w-02-rival-flight`; multiplayer R3W-02, design 15.5; no player-visible change, nothing plays it until R3W-09]

What: `RaceWorld/RivalFlight.cs` (first file of the module `RaceWorld`) implements
`IPlaybackTrajectory` for one flight of another player. The header comes from the rival's tree file
at construction; the payload (points, segments, sections, part events, ghost snapshot) is attached
once. It is sealed, not a `Recording`, and has no conversion to one.

Decided in it:

- **Id.** `IPlaybackTrajectory.RecordingId` answers `<recording id>/<player id>`; the bare id is
  `Header.RecordingId`. A copied save carries the same recording ids, and playback looks ids up in the
  own store and per-recording caches (`RecordedRelativeAnchorPoseResolver.TryFindFocusRecording`, the
  smoothing splines).
- **Coast holes.** `CoastBridgePlayback` bridges a `Recording` only. `RivalCoastHoles` runs the same
  pure scan at attach and puts the bridges into the flight's own `OrbitSegments`, which every
  positioner and map reader already uses. A hole with no fitting conic keeps the straight line only
  where that line stays out of the body; the rest is a not-drawn window (`IsNotDrawnAt`). An own ghost
  still draws the line there.
- **Relative sections** are refused at attach.

The payload loader (MP-RIVAL-PAYLOAD-LOADER) flattens relative stretches before it attaches. Owed:
The map reads `IsNotDrawnAt` too (R3W-18).

Gates: `RivalFlightTests`; `TrajectoryRecordingCastGateTests` lists every production cast back to a
`Recording` with what a rival gets there (accepted losses: a part held in hand, nozzle glow carried
over from an earlier piece of the flight, a placed ground part before its first sample). In-game
cell `RaceRivalLane.RivalFlightFromOwnRecording`, passed on the PC on 2026-12-22 in two builds. Its
recording had no orbit segments in either, so the bridge has its own
cell, `RaceRivalLane.RivalCoastIsBridged` (multiplayer T-47), not flown yet.

---

## MP-RIVALS-IN-FLIGHT: a rival's flight plays as a ghost in the flight scene [BUILT 2026-12-23, branch `mp/r3w-09-flight-rival-lane`; multiplayer R3W-09 and T-20, design 7.7, 15.6]

What: `ParsekFlightRivalLane` runs a second ghost engine beside the player's own, over the flights of the
race's `RivalStore`. A flight's files are opened before it starts (60 s of game time plus 5 s of real time at the
current warp), one flight at a time and one small step a frame (R3W-10, branch `mp/r3w-10-lazy-open`), so that
a big craft makes no visible stall; a scene opens at most 300.
The two engines share the frame and, in a race, the spawn budget.
Over each ghost in view stands `Ana: Kerbal X` in the color of the rival's look, by stock's rules for a
ship's own label (R3W-15 and R3W-16, branch `mp/r3w-15-rival-style`).
A scene that already holds `RivalGhostRoom.MaxGhosts` ghosts, the player's own included, builds no further
rival's ghost; the player's own are never refused (R3W-14, branch `mp/r3w-14-ghost-budget`).
On the map a rival's ship has one icon from its pad to its landing, in the rival's name and color, with its
orbit line while it is on an orbit (R3W-18, `RivalMapPresence`, branch `mp/r3w-18-rival-map`). It can be
focused and targeted; flying, deleting, recovering or renaming it is refused with a text that names it as a
rival's (R3W-19, branch `mp/r3w-19-whose-ghost`).
The Tracking Station shows the same icons and lists the rivals (R3W-20, `ParsekTrackingStationRivalLane`, same branch).
A rival's row in that list has its icon in the player's color too (owner ruling 2026-12-23, `GhostTrackingRowColorPatch`);
own icons keep stock's grey. The white suit's player color is light purple, since white icons were close to that grey, and a
rival's name stands in place of the word Ghost (`Ana: Kerbal X`; both owner rulings of 2026-12-23, design 7.4). A player's name
has at most 8 characters (same ruling; design 7.2): MP-PLAYER-NAME-LENGTH.

Decided in it:

- **A fault in one rival's flight costs that flight only** (2026-12-23, branch `mp/t-26-rival-lanes`, the rivals' half of
  GPE2-5): on the map it is off for 10 s and then tried again, its files are not opened, its flag is left out for the scene;
  a map vessel whose build fails half way is taken down again, so no save can write it as a ship of the player's (that
  half is shared with the own ghosts and open on main). In the flight scene the pause is the engine's own (main's PR 3553;
  `RivalPlaybackPolicyTests.AFlightThatThrows_LeavesTheOtherRivalsTheirFrame`); a fault outside the flights (name labels,
  the late placement, the teardown) still stops the rivals for the scene. Never the player's own flight. Log: `map tick threw player=P rec=R, off the map for 10 s: ...`, `flag threw player=P rec=R`,
  `distance threw player=P rec=R` (warnings).
- **Two engines, two log memories**: `ParsekLog.EnterLane`. Every line of the rival engine ends in
  ` | lane=rival`.
- **Nothing of a rival is watched, spawned or counted** in the player's diagnostics.

Log: `[RivalLane] lane built flights=N`, `lane verdict player=P rec=R a->b`, `ghost created player=P rec=R`,
`stopped for this scene: ...` (error), `opening player=P rec=R`, `Payload loaded: ... steps=N longestStepMs=X`,
`no more flights are opened in this scene` (warning), `map vessel built / removed player=P rec=R pid=N`,
`map vessel not built` (warning), and once in ten seconds `lane cost: flights=N ghosts=N ... meanMs=X longestMs=Y`. Seam: `ListHandles kind=rivals`. Gate: `RivalLaneFrameTests`,
`RivalLaneWiringGateTests` (what the lane's files must never name, R3W-28), `RivalMapPresenceDecideTests`, `ParsekLogTests.Lane_*`, `RecordingPlaybackCatalogTests.None_*`, `TestCommandRivalsReadbackTests`. In-game cell
`RaceRivalLane.RivalFlightPlaysAsGhost` passed on the PC on 2026-12-23 on two saves (once with a mesh, 40 km away, in
its hidden first frames; once 110 km away, where no ghost has one); `LazyOpenAtWindow` (R3W-10) passed too; `RivalMapVesselIsGuarded` and
`GhostMap.StyledGhostMapVesselKeepsColor` (R3W-18) passed the same day, and so did its R3W-19 checks and
`RaceRivalLaneTrackingStation` (R3W-20). `RivalLaneFrameCost` (R3W-32) passed too: 1.746 ms for the median
frame with 24 rival ghosts and 218 open flights, on a PC at 92 to 98 % of its processor and with the lane still
opening flights; the cell now waits until none is left to open, and that number is not taken yet.
A rival's kerbals wear the suit of the rival's look, whatever suit they flew in (R5-09, branch
`mp/r5-09-rival-looks`, `RivalStyleSource` with `RaceLookDresser`); its cell `RivalEvaGhostInRivalLook` is not flown. A rival whose orbit dips below the ground has an icon and no
line: stock's line is held there for every ghost, and the path an own ghost draws instead is the recording's. Owed: a
flight in which a rival's ghost of many parts is built to the end and seen (RACE-3), suits and colors on the ghosts
(R5-09), the lanes RACE-3 and RACE-10 (T-26, T-35).

---

## MP-RIVAL-LEFTOVERS: the stations and landers a rival left behind are shown [BUILT 2026-12-23, branch `mp/r3w-23-rival-flags`; multiplayer R3W-11 and R3W-12, design 7.3, 7.7]

What: a craft that a rival's flight left in orbit or on the ground stays visible from the flight's end until the date the
rival's own game gives. On the map and in the Tracking Station it has its icon at once, of the type its owner
gave it, with no file opened; in flight its files are opened within 80 km. Nothing left in a launch area is
shown: the pads and runways of the four space centers and stock's other four launch sites, in every race.
`RivalLeftover` decides, `RivalFlight` carries it, `RivalLeftoverRange` opens it, `SiteTable.IsInLaunchArea` keeps the pads clear.

Log: `[RivalStore] built ... leftovers=N notLeft[reason]=N`; lane verdict `far`. Gates: `RivalLeftoverTests`, `RivalStoreBuildTests`, `RivalFlightLoaderPayloadTests`.
In-game cells `RaceRivalLane.LeftoverStaysInOrbit` and `LeftoverStandsOnSurface`: red on their first flight
(2026-12-23), both on what the cells expected (a mesh at 80 km, a new ghost visible in its first frame); corrected,
both passed the same day, the ghost and the icon within 0.1 m of their place.

Known limits, each minor:

- A craft that leaves a planet's or moon's reach is gone at its edge, where its owner's game shows it go on. An
  encounter with a moon is not seen either: the craft stays on the old orbit. Next: follow it with
  `BallisticExtrapolator`, once, when the store is built.
- The two airfields' circles hide what a rival parked up to 2 km from the strip. Next: measure the strips' ends in the
  game and use strips, as for the runways.
- Above 50x warp, a lander left on the ground counts as a moving ghost, so with more than three ghosts near the
  player it is hidden with them until the warp is over (`GhostPlaybackLogic.IsSurfaceStationaryAtPlaybackUT` knows
  a parked ghost by its track section, and a leftover is past its last one).
- At most 300 leftovers of one rival are shown (`notLeft[too-many]`).

---

## MP-RIVAL-FLAGS: a rival's flags stand in the player's game and can be read [BUILT 2026-12-23, branch `mp/r3w-23-rival-flags`; multiplayer R3W-23 to R3W-25, design 7.7]

What: a flag of a rival's shared file is drawn within 2.5 km of the active vessel, from the date it was planted until the
date it was taken away. It is a copy of the stock flag's model with no vessel, no collider and nothing in the save. A left
or right click within 50 m opens stock's own plaque dialog, which ends with who planted it, for which player and on what
day and time (owner 2026-12-23). `RivalFlag` reads it and cleans its texts, `RivalStore.Flags`
holds it, `RivalFlags` draws it and reads the pointer.

Log: `[RivalStore] built ... flags=N notPlanted[no-body|no-place|launch-area|too-many]=N`, `[RivalFlight] flag up` and
`plaque opened`. Gates: `RivalFlagRecordTests`, `RivalStoreBuildTests`. In-game cells `RaceRivalLane.RivalFlagRecordsFromStanding`,
`RivalPlaqueOpensStockDialog` and `RivalFlagIsNotAVessel` (red on its first flight: it wanted a flag taller than stock's
1.4 m; corrected), all three passed on 2026-12-23.

Known limits, each minor:

- A flag stands at the height it was recorded at. Where the two players' terrain detail settings differ, it can stand a little too
  high or too low.
- A rival's own flag picture shows only where this install has a picture at the same path; else it is stock's default flag.
- At most 40 flags are drawn at once, the nearest ones, and 300 of one rival are kept.

---

## GHOST-ROW-MET-FROM-BUILD: a ghost's Tracking Station row counts its mission time from the moment its icon was built [OPEN, minor; seen on a rival's row, 2026-12-23; read in the code to hold for the player's own ghosts too]

The row of a flight minutes old says `MET: 3s`. The node of a ghost map vessel (`GhostMapVessels.BuildGhostProtoVesselNode`)
has no launch time, so stock's `Vessel` starts the count when it is built. Next: give the node the flight's
launch time; for a later piece of a flight that is the start of its first piece. The builder is shared with main.

---

## MP-GHOST-STEP-GROWS: each ghost costs more when there are many of them [OPEN, minor; found by multiplayer spike S11, 2026-12-23]

With ghosts of a 73-part ship beside the player, Parsek's step per ghost is 0.26 ms at 8 ghosts, 0.30 at 16, 0.40 at
32 and 0.44 at 64 (`docs/dev/plans/multiplayer/r0-spikes.md`, S11), in single player too. Other games started on the PC
during the test, so part of it may be noise. Next: the per-phase budget lines of `UpdatePlayback` at 16 and 64 ghosts.

---

## MP-RIVAL-TAIL-LIFT: a rival's landed ghost is not lifted onto this PC's ground [OPEN, minor; found in R3W-09's first flight, 2026-12-23]

An own recording that ended landed is raised over its last seconds when the ground here is higher or lower than
where it was recorded (`ResolveTailLiftPlan`, for another terrain detail). The plan looks the recording up in the
own list, so a rival's flight logs `TailLift inactive: ... reason=recording-missing` and is drawn at its recorded
height: a rival with another terrain detail setting can stand a little in or over the ground. Fix: build the plan from
the trajectory (`TerminalStateValue`, `TerrainHeightAtEnd`, the last point), not from a `Recording`.

---

## MP-RIVAL-ORBIT-JOIN: a rival's ship far out can jump a few hundred metres where its points end and its orbit begins [OPEN, minor; found joining main 1.0.7 into `multiplayer`, 2026-12-27]

Main joins an orbit to the points recorded beside it (`OrbitPointJoin`, PROBE-JUMPS-300M-FROM-ITS-STAGE), but only for a
`Recording`: `ParsekFlightGhostPositioner.OrbitJoinOf` casts the trajectory, and a rival's flight is a `RivalFlight`. Near
Kerbin nothing is seen; round the Sun and at Jool the jump was about 300 m. Fix: let `OrbitJoinRequest` carry an
`IPlaybackTrajectory` (it reads the sections, the points, the end and the names).

---

## MP-RIVAL-CONTINUATION-COAST: a rival's ship is not drawn between two of its flights [OPEN, minor; found joining main 1.0.7 into `multiplayer`, 2026-12-27]

An own ship whose recording ended in orbit coasts on until the recording that takes it over begins (`ContinuationCoast`,
the policy of the own lane). A rival's ship in orbit is a leftover between its flights: on the map and in the Tracking Station at once, and
near by only once the leftover is built (`RivalLeftover`), so a short blank is possible where one flight ends and the
next begins. The link from one flight to the next is there since MP-RIVAL-SEAM-BLANK (`RivalSeams`).

---

## ~~MP-RIVAL-SEAM-BLANK: a rival's next ghost appears a moment late at a chain seam and after a kerbal leaves a seat~~ [FIXED 2026-12-27, multiplayer R7-12; found building R3W-07, R3W-09]

A rival's ship was gone for a few frames where one recording ends and the next begins: at a cut in the flight, a
landing, a dock, an undock, an EVA. Its next ghost was built only then and settled hidden first.

**Fix:** `RivalFlightHeader` carries the chain and the branch points of the shared tree file, and `RivalSeams` tells the
rival engine what the own lane tells its own: a piece of the same craft takes over the ghost (`PairOf`,
`GhostSeamHandover`), at a dock or an undock the ending ghost is drawn on until the next ones are built
(`seamSuccessors`, `SeamCarry`). `RivalPlaces` keeps its slots in order of time, so the ending one comes first.
Looped ships go on in their own launch. A loop has no place for the recording of two docked ships and draws its ship
through the stay, so that recording is looked through (`GoesOnIn`): the ship leaves its station without a gap too. A pause of over half a second in a chain is still blank (the own lane holds the
ship there), under a fast warp a dock may be, and a piece that the ghost limits refuse in its first frame blinks (the own
lane has a bridge). Tests: `RivalSeamsTests` (the same answers as `SeamCarry.BuildLinks`), `TheShipGoesOn_*` in
`Race46/49/50/51LaneLogTests`. Lane: RACE-51 watches a landing and a dock frame by frame.

---

## MP-RIVAL-SCENE-CALLS: a scene reads the rivals' flights when it begins and drops them when it ends [BUILT 2026-12-23, branch `mp/r3w-08-rival-scene-calls`; multiplayer R3W-08 and R3W-27, design 15.5, 15.6; no player-visible change, no scene calls it until R3W-09]

What: `RaceRuntime.SceneReady` builds the `RivalStore` from this PC's own files, `SceneExit` drops it, and
`IsRivalShown` answers from the `SHOW` rows of `local.cfg`. The gate `GrepAuditTests.RivalStore_*` keeps the
types of a rival's flight in the files of `scripts/rival-store-allowlist.txt`.

Decided in it:

- **Shown unless a row says otherwise**: `SHOW { RIVAL { playerId show } }`, and a row that does not read
  shows the rival.
- **A hidden rival is left out** of the scene before any file of his flights is read (R3W-13); shown again, he is
  back in the next scene.
- **The gate guards names.** Code that reaches a flight through `var` alone gets past it; the ban on the
  writers and the recorders in the race files is the second wall.

Log: `[RivalStore] scene ready scene=S flights=M hiddenRivals=H`, `scene exit, dropped flights=M`. Gate:
`RaceRuntimeTests`. In-game cell `RaceRivalLane.RaceRuntimeSceneCalls`, not flown. Owed: the flight scene
calls it (R3W-09), the switch that writes the rows (R4-10).

---

## MP-RIVAL-STORE: every rival's flights from this PC's own files, `RivalCache` and `RivalStore` [BUILT 2026-12-23, branch `mp/r3w-05-rival-store`; multiplayer R3W-05, design 6.3, 7.7, 15.5; no player-visible change, nothing builds one in play until R3W-08]

What: `RivalCache.ReadVerdicts` (`RaceCore/RivalCache.cs`) says from `Parsek/Race/rivals/` alone which
standing of each rival is in effect; `RivalStore.Build` (`RaceWorld/RivalStore.cs`) makes the list of their
flights from it. Neither writes, opens a trajectory or a ghost, or touches a store of the save.

Decided in it:

- **The newest standing that was not refused counts.** A refusal holds for the bytes it was made for (the
  number and the proof), so the same number with other bytes is judged anew. Every `REFUSED` row that is
  there marks the player, whatever its number; the import takes a settled one away.
- **A file damaged on this PC is passed over without a mark**: a mark accuses the other player.
- **A flight is left out while one of its files is on its way**, and appears at a later scene load. One that
  this install cannot play is in the list with its reason and needs no files.
- **The order is player id, start, recording id**, so an index means one flight for as long as a store lives.
- **Names are made safe to show in the reader** (`RaceText.Clean`), once, for every user of a verdict.
- **At most 32 MiB of one rival's mission files are read at a scene load** (`too-much` past that).

Log: `[RivalStore] built rivals=N flights=M unplayable=K ms=T keptOut[<reason>]=J`. Gates:
`RivalStoreBuildTests`, `RivalCacheBuilderTests`. In-game cell
`RaceRivalLane.RivalStoreBuildsFromScratchCache`, not flown. The import writes
`rivals/index.cfg` (MP-IMPORT) and the `REFUSED` rows (MP-WITNESS).

---

## MP-RIVAL-POLICY: what happens when a rival's flight is over, `RivalPlaybackPolicy` [BUILT 2026-12-22, branch `mp/r3w-06-rival-policy-and-frame`; multiplayer R3W-06, design 7.7; no player-visible change, nothing constructs it in play until R3W-09]

`RaceWorld/RivalPlaybackPolicy.cs` listens to its engine's created, destroyed and completed events. A
completion destroys the ghost; nothing is spawned, held, handed to a next piece or looped, so
`IsGhostHeld` and `ResolveChainNextIndex` are null, which the engine reads as "nothing" and "none".
Each of the three events writes one `[RivalLane]` Verbose line with the player and the recording.

There is no watch query: rival ghosts cannot be watched in the first build. R3W-26 adds the query
together with the exit from the watch, which has to come before the destroy.

Gate: `RivalPlaybackPolicyTests`. In-game cell `RaceRivalLane.RivalPolicyOnTestEngine`, passed on the PC on 2026-12-23.

---

## MP-RIVAL-LANE-FRAME: which rival flights a frame plays, leaves out and opens, `RivalLaneFrame` [BUILT 2026-12-22, branch `mp/r3w-06-rival-policy-and-frame`; multiplayer R3W-07; no player-visible change, nothing calls it in play until R3W-09]

`RaceWorld/RivalLaneFrame.cs`, pure. One verdict per flight: play, unplayable, hidden, window, pending or
not-drawn (`RivalFlight.IsNotDrawnAt`). Every verdict but play is `HostFiltered` for the engine; the cause
is logged by this file, one line when a flight's verdict changes and one summary for flights judged the
first time. `SelectOpens` picks the pending ones, flights under way first, then the soonest to start.

An opened flight past its end is NOT skipped. A `HostFiltered` skip destroys the ghost with no ending and
no completion, so a rival that crashed would vanish without its explosion and the policy would never run.

A flight the rival flew on from keeps its predicted crash in the tree file. `RivalFlightHeader.EndIsLinkedOldTip`
carries that to the engine (`endIsLinkedOldTip`), which then plays no explosion there. The reason for every
other flag of the own lane that stays at its default is in `ComputeFlags`. Two of them are losses: at a cut
between two pieces of one flight, and where a kerbal leaves a seat, the next rival ghost appears after a
short blank, because the header names no previous piece.

R3W-03 (`MP-RIVAL-HEADER-LOADER`) fills `EndIsLinkedOldTip`.

A payload that fails to load makes its flight unplayable (`RivalFlight.MarkUnplayable`), so it leaves the
open queue to the flights behind it.

Gate: `RivalLaneFrameTests`. In-game cell `RaceRivalLane.RivalFrameFlagsAndOpens`, passed on the PC on 2026-12-23.

---

## ~~RACE-OVERLAY-WRITER: the race overlay's files have no writer yet, so no lane can use `[fixture.raceOverlay]`~~ [DONE 2026-12-23, branch `mp/t-41-t-42-lanes`, multiplayer T-48's second half; harness]

`Source/Parsek.Tests/Generators/RaceOverlays.cs` makes each overlay through the mod's own start over
(`RaceJoinPlan`) and codecs, as a test game; `RaceOverlayTests` compares the committed files with a fresh
write (`PARSEK_WRITE_RACE_FIXTURES=1` writes them). First users: RACE-15, RACE-16, RACE-17, all three
green on their first flights (2026-12-24). An overlay names the content table by its id in the writer, so a newer table moves none.

Owed: slots 0 and 1 over `cs-career-mc1`, with T-53.

---

## MP-RIVAL-PAYLOAD-LOADER: reads a rival's files into a `RivalFlight` and makes its relative stretches body-fixed, `RivalFlightLoader.TryLoadPayload` [BUILT 2026-12-22, branch `mp/r3w-04-rival-payload`; multiplayer R3W-04, design 7.7; no player-visible change, nothing loads one in play until R3W-10]

`RaceWorld/RivalFlightLoader.Payload.cs`: decode the `.prec`, check every number, flatten, read the ghost,
blank the parts this install lacks, attach. `RaceWorld/RivalRelativeSections.cs` does the flattening.

- **Flattening.** A Relative section becomes an Absolute one over its body-fixed copy, before the attach,
  so the coast bridges see the same holes an own flight's do. A copy of fewer than two samples cannot
  place the stretch: it is not drawn. The end of a section, where the last sample comes up to a sample
  interval early, is computed (0.5 s at most) or takes the next section's first sample (8 s at most);
  otherwise it is not drawn.
- **End samples one physics frame off.** See RELATIVE-END-SAMPLE-ONE-FRAME-OFF. At the ends of a section
  beside a recorded anchor the loader moves a sample that is exactly one frame of the craft's motion
  behind. One that is a frame ahead is left as it is: no fixture has one there.
- **Decoupled pieces** (`Header.ParentAnchored`, which R3W-03 must fill) play the copy as recorded and are
  not drawn where an own ghost of theirs is hidden: the loader asks the engine's own rule.
- **Refusals.** missing-file, too-large, newer-format, unreadable, wrong-recording, bad-number,
  missing-body, empty, no-parts, too-much-work. Each logs one line and makes the flight unplayable; none
  throws.
- **Work budget** (`RivalWorkBudget`, 3 million visits a load). The holes are sorted and joined and the
  points swept once, so that part grows with the file. Two steps still multiply: a decoupled piece's
  sections against its own times, and the flat points against the Relative sections. Each question and
  each search charges what it is about to cost, and a file over the budget is refused as too-much-work.
  The most a recording of the committed fixture saves takes is 0.1 million (0.15 million for the longest
  tour, asked as if it were a decoupled piece). The
  decoder's own repairs of a stored flat list (`TrajectoryTextSidecarCodec`) run before any limit on
  spans, so they are linear too: they once walked every section, or the rest of the list, for each point.
- **Orbits stock cannot solve** are refused as bad-number: `StockOrbitLimits` (module Trajectory) derives
  the range from the uncapped loops of the decompiled `Orbit` (a negative eccentricity, one within 1e-6
  above or 1e-9 below 1, an axis of the wrong sign or under 1 m, an endless mean anomaly), and an open
  orbit may not lie beyond 1e18 m at the times it is asked for. It covers the
  file's segments, its checkpoints and the header's terminal orbit; the header loader (R3W-03) asks it
  about the same terminal orbit.
- **Known edge, not handled:** a craft at rest within about 260 m of a pole of Kerbin has an eccentricity
  within 1e-9 of 1, so a flight that stored an orbit there is refused. No committed recording has one.
- **Numbers in the ghost file.** Only the values the ghost is placed or shaped by are looked at
  (`DropBadPlaces`), so a ship named Infinity or 1e20 plays.
- **What a procedural part is shaped by** (Procedural Parts, Procedural Fairings, B9 Procedural Wings) goes to
  the mod's own code, which builds whatever number is saved in one call: ten million segments of a fairing
  would hang the reader's game. Such a value above 100000 is left out, and one of the six that count
  pieces (`numSegs`, `numSideParts`, `baseConeSegments`, `noseConeSegments`, `cornerCount`, `nbRods`)
  outside 1 to 100; the part then falls back to its own (`RacePayloadLimits.HoldsBadShapeNumber`, asked by the
  loader and by the one who shares).
- **Text limits.** Stock's `ConfigNode` parser overflows the stack on deep nesting and takes minutes over a
  few hundred kilobytes of blank lines, shared brace lines or values in one node.
  `SnapshotSidecarCodec.TryReadUntrusted` measures the text first; an own file is read as before.
- **Missing parts** keep their place in the list (the others name their parent by position) and lose name
  and modules. A kerbal on EVA always stays. The flight keeps their names (`RivalFlight.MissingParts`, R3W-21) and
  one `[RivalLane] Missing parts:` line lists them.

Cost (mono, cloud machine, main thread): 40 to 60 ms for the largest committed flight (92 parts, 171
sections), 30 ms of it stock's parse of the ghost, which an own ghost pays too; 14 to 20 ms for a 14-part
craft with 3000 points. A trajectory file inside every limit costs about a second at the worst, most of it
decoding half a million points; the stretches that are not drawn are kept in order and joined, so a frame
finds its own with one search however many there are. The text
of a hostile ghost file is held by the limits above, not by the budget. The plan pins no number; S11 measures the first open
on the PC.

Owed: R3W-10 calls it, one flight a frame. 42 of 737 committed recordings have no `_ghost.craft` because
the ghost looks like the vessel; the exporter must write one for those.

Gates: `RivalFlightFlattenTests` (nine committed saves: within 0.5 m of the own ghost, 0.05 m a frame at
contact, rotation 2.5 degrees), `RivalFlightLoaderPayloadTests`. In-game cell
`RaceRivalLane.RivalPayloadFromScratchCache`, passed on the PC on 2026-12-23 on
flown recordings. (On H15's corpus it had picked a synthetic debris whose relative stretch has no
body-fixed copy, which loads without points; it now picks a flight that can be drawn.)

---

## RELATIVE-END-SAMPLE-ONE-FRAME-OFF: the first or last body-fixed sample of a section, Relative or Absolute, can hold the place of the physics frame before its time [FILED 2026-12-22 by multiplayer R3W-04 from the committed fixture saves. OPEN in the recorder; low: beside an anchor an own ghost is drawn from the offset, which is right]

The sample taken as a dock, an undock or a load starts or ends a section carries a body-fixed position
0.02 s of the craft's motion behind, 41 to 45 m in low Kerbin orbit (depot 0c8ec58d, bdock-redock
1902b5ea and 1533a138, interbody 3700f40e, station-phasing bb1348c6). `RivalRelativeSections.RepairStaleEnds`
moves it forward for a rival's flight, in a section beside a recorded anchor only.

Absolute sections have it too, nearly always at their start: jool-tour e8a83295 section 17 of 171 (32 m),
depot 3a881d7e section 0 (42 m), 71 ends in all over the committed saves, against 16 Relative ones. There
the own ghost is drawn from the bad sample, so it jumps that far in one sample interval, and a rival's
ghost does the same: the loader leaves these as they are.

A miss of one frame AHEAD exists in one recording only (cs-career-mun2 to mun4 23e74057, Absolute section
39, 10 m) and in no Relative section, so nothing repairs it.

Seen by the player in one committed save: in station-phasing-recorded the ANCHOR's recording (station
9bd8f7a1) holds such samples after an undock, so the own ghost is drawn up to 41 m from where the craft
flew for about 2 s, beside its station. A rival's craft is drawn where it flew and its station where the
stale samples put it, so the pair stands about 40 m apart for those 2 s. In bdock-redock-transfer-recorded the same happens to
1902b5ea for the last 0.06 s of its first section.

Fix: stamp the position and the time of the boundary sample from the same physics frame in the recorder.

---

## MP-RACE-READ-SIDE: Parsek reads a race's files and its four seats [BUILT 2026-12-22, branch `mp/r1-08-race-read-side`; multiplayer R1-08 and R1-09, design 6.1, 7.3, 7.4, 15.3, 15.7; no player-visible change]

What: a save with an active race mark gets a `RaceSession` per scene (`RaceWorld/RaceSession.cs`),
attached by `ParsekRaceScenario.OnLoad` and detached in its `OnDestroy`. It reads this PC's
`local.cfg`, the local `race.cfg` copy and, when `local.cfg` does not read, this player's own
`own/player.cfg` for the name and look. `RaceRuntime` is the facade; its one reader is the seam
verb `RaceCommand action=status`, which also reads the shared folder's seats (`RaceSlots`,
`RacePlayerFolders`). A single-player save opens no session and reads no file.

Decided in it:

- **The session follows the gate.** The race host's correction after the load
  (`ParsekRaceBoot.ReconcileSession`) opens or drops the session too, because Parsek can turn
  itself off or on after the race module loaded.
- **Stock's cfg parser never sees a raw file.** `RaceCfgText` checks size, text, layout and depth
  first: stock takes half a file for a whole one, cuts a value at `//`, splits it at a brace and
  recurses once per brace. Every refusal has a reason and is logged once per scene.
- **No name from a file reaches a path unchecked** (`RacePathRules`, `RaceIds`, both on
  `SafeFileId`), and only a folder named exactly like a player id is opened.
  A shared folder path with a brace is refused where it is typed, because the `local.cfg` that
  holds it would not read again.
- **No path is logged or sent over the seam.**

~~Owed by R1-11: a refused player folder may be a record still arriving, so its site and look are not
free yet.~~ Done, MP-RACE-JOIN below. (What the writers owed is in MP-RACE-CREATE.)

Gates: `RaceCfgTextTests`, `RaceManifestCodecTests` and its sibling classes, `RaceSlotsTests`,
`RaceFolderTests`, `RaceSessionTests`, `RaceInertTests`, `TestCommandRaceCommandTests`, harness
`RaceCommandSourceSyncTests`. The in-game proof rides on lane RACE-1 (T-13).

---

## MP-SETTINGS-HEIGHT: Settings did not fit a 1280x720 screen in a multiplayer game [FIXED 2026-12-23, branch `mp/r1-settings-height`; found in the pictures of RACE-19's flights; look in the game owed]

What was wrong: in Advanced the window was 807 px tall, about 155 of them the Multiplayer section, so
everything below `Run Diagnostics Report` was off the screen, `Defaults` and `Close` included. In single
player (about 650 px) the same happened at UI scale 1.5 and 2.

Fix: the sections scroll when the window is taller than the screen, and only then; the help strip and the
two buttons stay in view (`SettingsWindowPresentation.AdvanceScroll`, `design-gui-inventory.md` 3.8). A
window that fits is untouched.

In the same change:
- with no shared folder, the section's own line says that the name and color cannot be changed. The
  button stays grey: a free name and a free suit can only be told from the folder. Its hover already
  said `Set the shared folder first.`;
- on every setup page a message ("Type the whole path of the folder...") goes when a field is typed in,
  not only at Check or Next;
- `UiAction op=state window=settings key=scrollY`, and RACE-19 takes 14 pictures.

Gates: `SettingsWindowHeightFitTests`, `RaceSetupDialogTests`, `SettingsWindowTextTests`,
`TestCommandUiWindowStateTests`, `Race19LaneLogTests`; in game `RaceSetupMenu` (RACE-21) checks the
message. Owed: RACE-19 again, for its `r19-settings-*` pictures, and RACE-21.

---

## MP-PLAYER-NAME-LENGTH: a player's name has at most 8 characters [BUILT 2026-12-23, branch `mp/r1-player-name-8`; owner ruling 2026-12-23, design 7.2]

What: `RaceText.MaxPlayerNameLength` is 8; the game's name keeps 64 (`MaxGameNameLength`). The name field of
Create, Join and Settings stops there, the empty field and the Settings page say so, and
`RaceNames.CheckPlayer` refuses a longer new name for the pages and the seam alike
(`display-name-too-long`). Characters count as KSP's text field counts them, so a rocket sign is two, and
none is ever cut in half.

A longer name from before the ruling is never refused. `RaceManifestCodec.TryReadPlayerName` is the one
reader of a player's name (`player.cfg`, `local.cfg`, a standing's LOOK) and cuts it; no file of another
player is written. The player's own `local.cfg` and next standing get the short name when they are written
next; his join record is written once, at the join, and keeps the long one.

Two players whose names are alike in the first eight characters stay two players: seats, looks, ticks and
points go by the player id. Both read the same, told apart by color and column, until one of them takes
another name in Settings. Nobody new can take a name that is shown already.

No new name reads `Ghost` in any case (`RaceNames.Reserved`, `display-name-reserved`; Create, Join, Settings and the
seam), as the player's own replays are labelled `Ghost: <ship>` and a rival's `<name>: <ship>`. `<Ghost>` is refused too,
as labels leave the brackets out. A file that has the name is shown as it stands, and its player can change his color
without a new name.

Which call for which text: `CleanName` / `TypedName` for a player's name, `CleanGameName` /
`TypedGameName` for the game's, `CleanTitle` for a mod, a part or a tech node. The cleaned ones also drop
the backslash: a stock screen message goes through `Localizer.Format`, which makes a line break of `\n`
and a character of `\u0041` (decompiled KSP 1.12.5). A player with no printable name is "no name".

Gates: `RaceTextTests`, `RaceNameLengthTests`, `PlayerManifestCodecTests.ALongName_IsCut_InEveryFile`,
`RaceSlotsTests.TwoWithTheSameCutName_StayTwoPlayers`, `RaceCreatePlanTests`, `RacePlayerSettingsTests`; in
game `RaceSetupMenu` (RACE-21). Owed: RACE-21 again, for the hint in the name field.

---

## MP-SETTINGS-SECTION: the Multiplayer section in Settings [BUILT 2026-12-23, branch `mp/r1-18-settings-section`; multiplayer R1-18, design 7.2; in-game proof owed]

What: in a running race the Settings window has a Multiplayer section (`UI/SettingsRaceSection.cs`),
in Basic and Advanced: the shared folder with Check and Change, what the last look at it found, the
player's name with Change, his color and suit. Both Change buttons open a page of the race setup
dialog (`UI/RaceSetupDialog.Settings.cs`), the second with the same suit pictures as Join. A
single-player save asks one flag per draw and shows nothing.

`RacePlayerSettings` is the one validator, for the pages and for `RaceCommand action=set-folder`:
- the folder: this race; this player's own folder without the race file (the file is put back);
  no race and no players (the race moves there after a stock confirmation); anything else is refused.
  Files go only where they are missing, the race file last, and are taken back when a step fails;
- the name and the look: one nobody else has, read from the folder again at Save. Only `local.cfg`
  changes; the join record in the folder stays as it is, so the others see it with the next standing
  (R3E), not before.

The folder is read only when a button is pressed. "Not checked yet." stands there in each new scene.

After its review, 2026-12-23:
- a `local.cfg` that an interrupted save left under its backup name is put back when the race session
  opens (`IRaceFolder.RepairReplace`), not while `RaceFreeze` holds writes;
- a `local.cfg` of a newer format is neither read nor replaced: every change is refused with
  `local-format-newer` and says so. A change reads the file again and keeps the keys and nodes this
  build does not know, and what the exchange noted there since;
- `local.cfg` may lack the name and the look, so a save that lost both its files takes the folder
  again (the join record there gives the name and look; without one the player sets them next).

Gates: `RacePlayerSettingsTests`, `RaceSetupFlowTests`, `RaceSetupDialogTests`, `SettingsWindowTextTests`,
`SettingsSectionGateWiringTests`, `GrepAuditTests.RaceGateReaders`. Owed: the in-game category `RaceMode`
in a race save (`SettingsPagesOpenAndClose`, with a picture of both pages) and a look at the section
itself; then T-43 (flown green, MP-SETUP-SCREENS-LANE).

---

## MP-SETUP-SCREENS-LANE: a lane walks the multiplayer setup screens [BUILT 2026-12-23, branch `mp/t-43-setup-screens-lane`; multiplayer T-43; test tooling, no player-visible change; flown green 2026-12-23]

What: `UiAction op=setup` (`TestCommandUiSetup.cs`, `ParsekTestCommandAddon.UiSetup.cs`) drives the
Start New window and the Create, Join, Continue and Settings pages by name and text, at the main menu
too, and checks the input locks with every page. `op=state window=settings` reads the section's folder,
status and player. `ExitToMainMenu` also leaves the Space Center. The harness step `raceSave` spoils a
race save for the Continue page. Lane RACE-19-setup-screens walks all of it and makes a real race.
The lane opens Parsek's main window before Settings, in both visits: the seam refuses a window behind a
closed main window, and `Race19LaneLogTests` asks the seam's own rule (`mp/r1-followups`, 2026-12-23).

~~Known limit: a race save that lost its WHOLE `Parsek/Race/` folder opens from Continue, but Settings
cannot take a folder for it, because nobody knows the player's name then.~~ Fixed 2026-12-23
(MP-SETTINGS-SECTION): the folder is taken first, the name comes from the player's join record in it,
and without one he sets it afterwards.

Gates: `TestCommandUiSetupTests`, `SettingsRaceButtonTests`, `Race19LaneLogTests`, harness
`GuiCensusSeamVerbTests`, `RaceSaveHarnessStepSpecTests`, `RaceSaveHarnessStepTests`. First flight of
RACE-19-setup-screens: `2026-12-23_0802`, PASS, 113 s. Its picture steps came later (MP-SETTINGS-HEIGHT).
The line on the sharing and `Sync now` came with R4-09's second half: `RaceSettingsText.Sync`, `RaceSyncDriver.RequestSyncNow`.

---

## MP-CREATE-JOIN-PAGES: create or join a multiplayer game from the main menu [BUILT 2026-12-22, branch `mp/r1-15-create-join-pages`; multiplayer R1-15 and R1-17, design 7.2; pages flown green in lane RACE-21, 2026-12-23]

What: the Create pages of the setup dialog (`UI/RaceSetupDialog.Create.cs`) over a pure form
(`RaceCore/RaceSetupForm.cs`) and one text for each reason of a refusal (`RaceCore/RaceSetupText.cs`).
The two Join pages (`UI/RaceSetupDialog.Join.cs`, `RaceCore/RaceJoinForm.cs`) show the game in a shared
folder and the seat, or start over in a player's seat. The checks, the create and the join are
`ParsekRaceSetup`'s.

Decided in it:

- **The suit row says "Your color and suit" and shows four pictures** (owner, 2026-12-22): photographs
  of a kerbal in the race's suits, taken in the main menu as stock's suit window takes its own (owner,
  2026-12-23, over the crew list's icons). Without an expansion the picture shows the suit worn instead.
- **Next on the first page runs every check of the create but the mods, which are the second's,** so the third has nothing that can
  be wrong but a folder that changed meanwhile.
- **Stock's difficulty panel stands in the page's place,** and the settings that count are the ones it
  hands back. If it cannot open, its four presets stand on the page.
- **In Join a taken suit is greyed and says who has it,** worked out as the join itself does it. The
  form refuses to pick it (`RaceJoinForm.Pick`), whatever Unity's toggle group turns on.
- **A player whose files are still arriving is not a refusal:** the page says so and Join waits for a
  tick.
- **Starting over asks first,** in stock's confirmation dialog, and says what the others lose. The
  folder is read again before the question, since the player can have shared a flight meanwhile.
- **Every button reads the fields first,** the difficulty button too. A field without a hint gets a
  blank one: stock would show the text it opened with, so a cleared field looked filled in.
- **The colors come from `RaceLookTable` alone,** each with a dark edge: light purple and green show on
  a light tile as on a dark one.
- **The first page of Create and of Join begins with how to connect and how a first is won** (owner, 2026-12-26;
  multiplayer R7-02), and so does the user guide's chapter "Play Multiplayer". Owed on the PC: RACE-21 and RACE-19, with their pictures.
- **A pasted folder path corrects itself** (owner, 2026-12-26: "string should auto correct"; multiplayer R7-01):
  quotes, blanks, `file:///` and a separator at the end go, a link to a network folder becomes `\\nas\race`, and the field shows what was taken. Owed on the PC: RACE-9, RACE-21.
- **A page higher than the screen scrolls, its buttons do not.**
- **A label stands level with its input box or its first choice, and the text in a box or beside a choice
  is in the middle of it** (owner, 2026-12-23: "make sure input boxes and text align properly"). Stock puts a
  label at the top of its row and the text of a box one unit above the middle. `RaceSetupMenuTests.CheckRows`
  measures every such row of every page at UI scale 1, 1.5 and 2 (RACE-21, and RACE-9 for the two pages in
  the game); at most 1 unit, 0.00 as flown.

- **"Allow play without scoring"** is a choice of two on the page of the gameplay mods since 2026-12-24
  (MP-GAMEPLAY-MODS), and the Join page says what the creator picked.

Left, small: in a 1280x720 window at UI scale 2, stock's top bar in the game covers the title of "Your Name, Color
and Suit" (its fields and buttons are free). Left: the tree and part check (R1-20). Owed on
the PC: RACE-21, once also on an install without expansions (the color blocks), and stock's panel at
UI scale 1.5 and 2 stays stock's own fault.

Gates: `RaceSetupFormTests`, `RaceJoinFormTests`, `RaceSetupTextTests`, `RaceSetupFlowTests`; in game `RaceSetupMenu`.

---

## MP-UNCOUNTED-PARTS-WARNING: a flight with parts that do not count says so while Revert still works [BUILT 2026-12-23, branch `mp/r1-20-content-check`; multiplayer R1-22, design 7.12; live since the content table `race-content-1` (2026-12-23); in-game proof owed]

What: `RaceCore/UncountedParts.cs` sorts a vessel's parts into the ones outside the game's part sets and
the counted ones with other values; `RaceWorld/UncountedPartsWarning.cs` posts one screen message with
up to three part titles as the player's vessel leaves the launch site and when a dock or an engineer
brings another such part. An engineer's part is heard by stock's attach event (2026-12-23): the kerbal
who builds is the active vessel, so the ship's own change was passed over. Stowed parts are read as well, launch clamps never.

Not told: a game whose tech tree differs says so before it loads (MP-RACE-CONTENT-CHECK), so its flights
do not repeat it; and what a kerbal carries in his own inventory is not read, like in the design's
rule, which goes by the ghost snapshot.

Proven live: RACE-15 `2026-12-24_0053` (a launch with an uncounted part). Owed: a dock with another such
part, which no lane has.

Gates: `UncountedPartsTests`, `UncountedPartsWarningTests`, `SinglePlayerInertnessTests`.
- A kerbal in a command seat is a part of the ship and has no row in `race-content-1`: stock's kerbal parts and
  the flag count by name (`UncountedParts.IsBuiltIn`), so driving off with one no longer says the flight will not score.

---

## MP-GAMEPLAY-MODS: the creator ticks the gameplay mods of a multiplayer game, and who has exactly those scores [BUILT 2026-12-24, branch `agent/project-thread-bm2k0n`; multiplayer R1-28, design 7.2; its lanes green 2026-12-24]

What: a page between the two of Create (`UI/RaceSetupDialog.Create.cs`) lists the gameplay mods of this KSP with a
checkbox each. A game with ticked mods has a content table of its own, `content.cfg` beside `race.cfg`, made from the
shipped one and the creator's tree, resources and parts, so those score. The same page has the choice for a KSP that lacks a
ticked mod or has a gameplay mod that is not ticked: it can play without scoring (asked before create, join, start over and
load, the flights marked, the reason in the Space Race window), or it cannot play.

Decided in it (the owner's rulings and the rest are in design 7.2 and plan R1-28, "As built"):

- **A mod is its folder in `GameData`.** `RaceCore/RaceModCatalog.cs` lists the known ones; a folder in no list is judged
  by the configs it has loaded and the ones it patches.
- **The choice is the old "Allow play without scoring"** in other words, so it covers the tech tree and the parts too.
- **A creator who ticks some of his gameplay mods has to tick or remove the rest** (`mods-mixed`), because what an unticked one
  added would be in the game's table and nobody with exactly the ticked mods would score. He can leave all of them unticked.
- **What Parsek cannot judge is held against nobody:** a mod that is only a dll and in no list is named as before.
- **A few patches of parts are not a gameplay mod,** since players keep such files of their own. What one changes in a
  counted part is R1-20's to find.
- **MechJeb keeps nobody out while the test automation is armed,** because the harness has it on every install.

Limits: ReStock changes a few stock parts, so where a ticked mod patches one of those, players with and without ReStock do
not both score with it. A `content.cfg` that alone is deleted from the shared folder is put back only when a player who has it confirms
the folder in Settings. Physics files are read as in R1-20.

Found by the first flight of RACE-21 and fixed: the page was too tall at UI scale 1.5 on a 720 px screen. The list takes the
height the rest of the page leaves (`RaceSetupDialog.ModListHeight`), and below 120 units its rows stand in the page's own scroll list. Its pictures showed that at UI scale 2 the reason of a refused Next was
scrolled out of sight; a page that scrolls shows it above the buttons now.

Flown green 2026-12-24: RACE-29, RACE-17, RACE-19, RACE-21 and SITES-2.

Owed: the page seen on a KSP with many mods (the
list's scrolling, the time of `Mods read: ... ms=`); a real part pack flown for points. An install without Kopernicus and
with a part pack does not exist among the harness profiles.

Gates: `RaceModsTests`, `RaceGameTableTests`, `RaceModdedGameTests`, `Race29LaneLogTests`, `RaceSetupFormTests`,
`RaceSetupDialogTests`, `TestCommandRaceSetupTests`; the harness's `test_racefolder.py` and `test_raceoverlay.py`.

---

## MP-RACE-CONTENT-CHECK: a multiplayer game knows whether this KSP's tree, parts, physics and planets are its own [BUILT 2026-12-23, branch `mp/r1-20-content-check`; multiplayer R1-20, design 7.2, 7.3; live since the content table `race-content-1` (2026-12-23); the refusal and the question owe their in-game proof]

What: `RaceCore/RaceContentCheck.cs` compares the tech tree, upgrades, experiments, science
multipliers, resources and counted parts that `RaceWorld/ContentProbe.cs` reads, once per process, with
the table the game names. It is asked before a create or a join makes anything and before a save's
first scene. Where play without scoring is allowed the player is asked in stock's confirmation dialog,
with the first three differences; where it is not, the game is refused. `RaceSession.ContentDiff` has
the accepted difference for the launch warning (R1-22) and the export (R3E-25).

Decided in it:

- **A question answers later, so the start is asked twice.** `ParsekRaceContentGate` turns the start
  back, and Continue starts the same game with a pass that lives for that one call.
- **What a player lacks is no difference:** a counted part, an upgrade or an experiment that is not
  installed. Without an expansion they are missing, and there is less to score with.
- **Only the main menu asks.** A race save loaded from inside another game (no stock button does it)
  is turned back to the main menu with a message that says to open it there. F9 and the pause menu's
  Load never pass `Game.Start`, so they are not asked either.
- **The Create page's `Check` and `Next` do not judge the content:** whether the game allows play
  without scoring is on the third page.
- **If the dialog cannot be built, the save loads** and the text is a screen message.
- **What could not be read keeps nobody out of his save** (the lead, 2026-12-23): a failed read is not
  held, the next question reads again, and at load it is a warning whatever the setting, with a text that
  says the game could not be compared. Create and Join still refuse when unscored play is off.
- **The physics settings and the planets count as well** (2026-12-23, branch `mp/r1-followups`): `Physics.cfg`
  and stock's debug menu change every part's drag, heat and strength at once. `WorldValuesProbe` reads the
  loaded values at every question, `RaceContentCheck.WithWorld` compares within 0.1 percent, in Sandbox too.
  Not caught: drag shapes edited in `PartDatabase.cfg`, terrain, a slider moved during a flight (spike S9).

Flown: RACE-9 with `ContentProbeMatchesRnD` and `PhysicsChangeIsNamed` (`2026-12-23_1139`), the check at
`result=pass differences=0` against `race-content-1` there and in RACE-1, on stock and with ReStock and ReStock+.
On an install that differs, SITES-2 (`2026-12-24_0051`) proved the second `Game.Start` after Continue at the main menu.
RACE-17 proved the refused load (`2026-12-24_0045`). Both lanes changed for the gameplay mods (MP-GAMEPLAY-MODS) and
were not flown since. Owed: the
question on the Create and Join pages (a step of RACE-19 on an install that differs).

Gates: `RaceContentCheckTests`, `RaceWorldValuesTests`, `RaceContentGateTests`, `RaceContentSetupTests`, `RaceSetupDialogTests`.

---

## MP-START-NEW-WINDOW: Start New asks Singleplayer or Multiplayer, and the multiplayer pages behind it [BUILT 2026-12-22, branch `mp/r1-14-start-new-window`; multiplayer R1-14 with the Continue page of R1-26, whose notes came 2026-12-23 on `mp/r1-26-continue-notes`, design 7.1, 7.2; lane RACE-21 flown green 2026-12-23, `2026-12-23_1011`]

What: `Controllers/ParsekRaceMenu.cs` puts `UI/RaceSetupDialog.cs` behind the main menu's Start New.
Singleplayer calls what the button called before; Multiplayer opens the setup dialog's first page.
Which page follows which button is pure (`RaceCore/RaceSetupFlow.cs`), and so is the list on the
Continue page (`RaceCore/RaceSaveListing.cs`; `RaceWorld/RaceSaveScan.cs` reads one save per frame).

Decided in it:

- **A failure opens stock's window.** Every new single-player game now passes through this one, so a
  page that cannot be built is logged and the kept callback runs.
- **One input lock for all pages, given back in `Press`,** because stock's `OnDismiss` runs on Escape
  only. A window something else closes gives it back too.
- **A button whose page has not landed is greyed** by the flow itself: `RaceSetupFlow.Next` answers
  the same page. Built since: Create (R1-15), Join (R1-17).
- **The window logs under `StartNew`, not `Race`.** Every harness lane boots through the main menu, and
  a race line in a single-player lane reds `run_index.py race-leaks` and RACE-20. Only the Continue
  page logs under `Race`.
- **Continue calls the private code behind Resume Saved** (`MainMenu.OnLoadDialogFinished`). A game
  version without it greys `Load` and points at Resume Saved.
- **Names are shown as they were typed, never read as text styles,** on every page and in Settings:
  `RaceText.TypedName`, for labels with rich text off. `RaceText.CleanName` stays for the others.

Fixed after the review and the first flight of RACE-21 (`2026-12-22_2300`, PARSEK-FAIL "locks after
Cancel", build c09702588), flown green since (`2026-12-23_0648`):

- A greyed save could be loaded: Unity's `ToggleGroup.Start` turns its first toggle on when none is,
  greyed or not. A row that does not load is never picked, and a group with nothing picked stays so.
- With no or one folder in `saves/` the search ended inside stock's `SpawnPopupDialog` (it updates the
  new window before it returns it) and left a window whose buttons were dead. It now waits for the
  window's next update.
- The search window stayed open when the list after it could not be built.
- A window stock failed to finish stayed on the screen: stock names it last, so closing it by name found
  nothing. It is closed by the object now, the two questions' too, and RACE-21 asserts after every way
  out that no window of ours is left.
- The list opened part way down: stock scrolls a new list to its top before the rows have their size.
- The red itself was the test's: it counted stock's own lock `MenuNavigation`, which every window with
  keyboard navigation shares and removes when it closes, stock's new game window too. The cell now
  compares the names of the locks without that one and `applicationFocus`, and prints them.

Fixed on `mp/r1-picture-flaws` (2026-12-23) from the pictures of RACE-21 `2026-12-23_0648`:

- "Check again" touched both edges of its button: stock never widens a button that has a width. Each
  button now grows to its text and a margin, a player's name is cut inside its own, and RACE-21
  measures every button on every page.
- Join's second page counted the players twice: the answer of the first page came along. A page's
  answer is now dropped when the page changes, so an old one is not there on a later visit either.
- Create and Join showed no answer beside "Check" at UI scale 1.5 because the test never pressed Check
  there; the one at scale 2 was the old answer of the visit before. The test now presses it.
- Join showed "Mun or bBust/b" for a name typed "Mun or <b>Bust</b>".
- Singleplayer / Multiplayer stood 72 further right than stock's game types, which have the flag column
  beside them. RACE-21 compares the two.
- `r114-start-new-singleplayer` showed the choice another cell had picked, which the window remembers.

The rest of R1-26 (2026-12-23, branch `mp/r1-26-continue-notes`):

- **The page itself picked the save without its files** (RACE-19 and RACE-21, `2026-12-23_1007` and
  `_1011`): it took the last played save that loads. It takes the last played one without a note, or none.
- **It also picked a save whose shared folder is gone** (RACE-21, 2026-12-23): it picked before the folders
  answered, and the pick stayed. It picks again after the last answer, unless the player has picked a row
  himself (`RaceSetupDialog.AskFolder`; `RaceSetupDialogTests`). In-game proof: RACE-21, re-flight owed.
- **Two notes joined:** the shared folder is not found, and two saves of the same game and player. The
  folder is asked for once per row, one a frame, after the rows are up. No file says which of two such
  saves is the copy, so each names the other; the paused sharing is R3E-20's.
- **A folder on a network is not asked for and gets no note.** Windows can hold the question for many
  seconds, Parsek starts no thread, and the plan allows none before Q-18 is answered. Windows is asked what
  that one drive letter is (`GetDriveTypeW`): Mono's `DriveInfo` asks every drive first, also one whose PC
  is off, and throws for a letter nothing has, so that save looked in order. RACE-21's save with the missing
  folder now names a free letter.
- **"Check again" still had about 3 px a side:** 8 is what stock leaves on both sides together. A button
  now gets the room stock's Cancel has around its word, and RACE-21 compares the two.
- **A save cut off while `local.cfg` was swapped is read right:** the old file is read under its `.bak.`
  name, and only the started game puts it back.
- **Texts about the multiplayer game say "game", not "race".** "Space Race" stays the window's name.

Owed: a flight of RACE-19 and RACE-21 with the new checks. The last sync beside "Last played" shows once
the sync driver writes `lastSyncRealTime`.

Gates: `RaceSetupFlowTests`, `RaceSetupDialogTests`, `RaceSaveListingTests`; in game the category
`RaceSetupMenu` (RACE-21).

---

## MP-RACE-CREATE: Parsek creates a race and the save it is played in [BUILT 2026-12-22, branch `mp/r1-10-create-race`; multiplayer R1-10, design 6.1 to 6.5, 7.2 to 7.4; no player-visible change: only the seam verb `RaceSetup action=create` reaches it until the setup dialog (R1-15)]

What: `Controllers/ParsekRaceSetup.cs` makes a race from a `RaceCreateRequest`, a game mode and the
difficulty panel's `GameParameters`. `RaceCreatePlan` (pure) checks everything and builds the bytes
of `race.cfg`, `player.cfg` and `local.cfg`; `Run` writes them.

Decided in it:

- **All or nothing.** The new save first (stock's `GamePersistence.CreateNewGame`, the three local
  files, the race mark, `persistent.sfs` read back), then the shared folder, `race.cfg` last because
  it is what makes the folder a race. A step that fails removes the save and this create's own shared
  files; `left-behind` is added to the reason when it could not, a drive or share that dropped
  included. A lock a sync program holds for a moment is waited out on the main thread, which stands
  still for at most 150 ms per rename and per undo (the main menu, never a flight).
- **What a crash of the game leaves**, because nothing undoes it. Before our write of
  `persistent.sfs`: an ordinary save with no race. After it: a race save whose race is not in the
  folder (`no-race:not-found`); the player deletes it, or creates again under another name. After the
  shared `player.cfg` too: this player's record in `players/` as well, and Create then refuses that
  folder (`folder-has-players`) until he empties it or names another one.
- **Two players create in one synced folder at the same moment: both creates succeed,** because
  neither PC sees the other's files yet. The sync program keeps one `race.cfg`. The player whose file
  stays plays on and sees nothing of the other: `player.cfg` carries the `raceId`, so the other
  record takes no seat, site, look or name in his race. The other player has a save whose folder
  holds another race (`other-race`): nobody can join his race; he deletes that save and joins the
  one in the folder. A record with no `raceId` counts as this race's.
- **Nothing existing is touched.** A save folder or a race that is there is refused, shared files are
  created and never replaced, and an undo removes only what the same call wrote.
- **Every write asks `RaceFreeze`.**
- **A name reads back exactly as typed**, or the create is refused. One with an invisible character
  (zero-width, direction mark, joiner, so a family emoji too) is refused as `race-name-invisible` or
  `display-name-invisible`.
- **Forty-three stock settings are the race's difficulty** (`RaceDifficulty`), quickload, revert to
  launch and revert to editor among them; a test compares the list with the stock classes.
- **The part sets offered are the creator's installed ones** (owner, 2026-12-22): a request that
  names none gets them.
- **No path is logged or sent over the seam.**

Gates: `RaceCreatePlanTests`, `RaceSetupRunTests`, `RaceFolderCheckTests`, `RaceInstallCheckTests`,
`RaceManifestWriteTests`, `RaceDifficultyTests`, `RaceFolderWriteTests`, `TestCommandRaceSetupTests`,
harness `RaceSetupSourceSyncTests`. Owed: the in-game proof, lane RACE-1 (T-13).

---

## MP-RACE-TEST-GAME: a race the test tools make is a test game and says so [BUILT 2026-12-22, branch `mp/t-13-race-1-lane`; multiplayer R1-23, design 7.12; no player-visible change until a lane's folder is shared]

What: `race.cfg` has the key `testGame`, fixed at creation; a file without it is a normal game, so
the golden race and every race made before it stay normal. `RaceSetup action=create` sets it,
nothing else in the mod does, and a join copies the file. `RaceManifest.Title` puts ` - Test game`
after the name, on the Continue page and the Join page (R1-17); the Space Race window (R4-09) will
use the same member. The rule that needs it, scoring a flight the test tools flew, is R6-01.

Gates: `RaceManifestWriteTests`, `RaceCreatePlanTests`, `RaceSaveListingTests`,
`FormatGoldenRaceTests`, `GrepAuditTests.RaceTestGame_*`. Owed: the first flight of lane
RACE-1-setup-create-join (T-13, authored 2026-12-22), which reads it in the game.

---

## MP-RACE-SET-FOLDER: a running race's shared folder can be named again [BUILT 2026-12-22, branch `mp/t-13-race-1-lane`; multiplayer T-12, design 6.1, 7.2; the player reaches it through MP-SETTINGS-SECTION]

What: `RaceWorld/RacePlayerSettings.TrySetFolder` checks the path with the setup dialog's rules, wants
a folder that takes a write and holds this very race, and writes `local.cfg` whole in place of the old
one. The running session uses the folder at once. Whatever is refused changes nothing.

Gates: `RacePlayerSettingsTests`, `RaceFolderWriteTests`, `TestCommandRaceCommandTests`, harness
`RaceCommandSourceSyncTests`. Owed: the first flight of lane RACE-1-setup-create-join (T-13).

---

## MP-RACE-CALENDAR: the race's dates are shown in its creator's calendar, a planet pack's too [BUILT 2026-12-22, branch `mp/r4-01-calendar-ladder`; multiplayer R4-01, design 6.6; no player-visible change until the board (R4-07, R4-10)]

What: `race.cfg` and the race mark carry `calendar`, read from `ParsekTimeFormat.Calendar` when the
race is created: `KERBIN`, `EARTH`, or a mod's lengths of a minute, an hour, a day and a year in whole
seconds (`60 3600 36000 15768000`). `RaceCore/RaceCalendar.cs` writes and reads it, and the install
check, which a create and a join both run, refuses a race whose calendar it cannot read
(`calendar-unknown`).

Decided in it:

- **Dates are compared as seconds of game time**, never through a calendar, so neither the race's
  calendar nor a player's own clock setting can change who is first.
- **The lengths travel in the file**, not the name of a mod: a player without the creator's calendar
  mod still reads the same days. Equal lengths are one text, stock's name first.
- The second Create page says which days the dates count in; a planet pack's by their lengths
  (`RaceSetupText.DaysOf`), since the file carries no name of them.

Gates: `RaceCalendarTests`, `RaceInstallCheckTests`, `RaceJoinPlanTests`, harness `RaceSetupSourceSyncTests`.

---

## MP-SPACE-RACE-WINDOW: the board of a multiplayer game on screen [BUILT 2026-12-23, branch `mp/r4-04-board`; multiplayer R4-09 to R4-13, design 7.13; first look in the game owed]

What: `Parsek - Space Race`, opened from a `Space Race` button in the main Parsek window of a running
multiplayer game. Since 2026-12-27 in three tabs (R7-06 to R7-08, branch `mp/r7-06-ranking-timeline`): Ranking, Timeline with the
launches, and Milestones, with words in place of the one-letter marks (R7-09, branch `mp/r7-09-words`): the board of MP-RACE-BOARD, a block per player with points, frontier and space center, a hover that says why a date counts or not and how to see that flight, and per rival a switch that
shows or hides that rival's flights. It wears the look of stock's own dialogs
(`UI/StockSkin.cs`, as spike S6 proved it, with the on/off switch taken from stock's prefab). What
each part shows: `docs/dev/design-gui-inventory.md` 3.7d.

Points for the later places (R7-13, 2026-12-26, branch `mp/r7-13-later-places`; owner ruling, design 7.8, 7.11): 2nd, 3rd and 4th
get 75, 50 and 25% of a row, whole points, a half up. Under "no retakes" an overtaker stands behind every date it had seen. Level
dates share the points of the places they take. Two choices there are the builder's and easy to change: the rounding, and that two
level firsts share 1st and 2nd place's points (21 each of a row of 24) and not 1st place's alone (12 each, as before).

Owed:
- a look at it in the game (the copied skin, the switch, long names at the smallest width): the
  pictures of GUI-4, and the cells `SpaceRace` (RACE-9) and `SpaceRaceFlight` (RACE-10, T-35);
- the show or hide choice does nothing until rivals' flights are drawn by it (R3W-13);
- the rivals' dates (see MP-RACE-BOARD).

Gates: `RaceBoardPresentationTests`, `StockSkinTests`, `RacePlayerSettingsTests`, `TooltipEchoBudgetTests`,
`ParsekUIWindowSetCharacterizationTests`, `EscapeCloseTests`, harness `GuiCensusSeamVerbTests`.

---

## MP-RACE-MESSAGES: a message when a rival takes a first, or loses one to you [BUILT 2026-12-23, branch `mp/r4-07-messages`; multiplayer R4-07, design 7.8]

What: after a run of the exchange that could take the rivals' results in, `RaceMessages.Since` compares the
board with what this player was last told (`TOLD` in the save's `local.cfg`) and
`RaceSyncDriver.Post` says what is new, once: "Bogdan took Mun Landing: day 30 beats your day 42".

The player's rules it builds:

- A change of hands is worth a message when the first is or was yours, and is or was a rival's.
- Since 2026-12-26 (R7-10, branch `mp/r7-10-first-messages`) so is another player's first date for any milestone, in their color:
  "Bogdan: Mun Landing, day 31 (2nd)". One date is told once, and never again after a load, a rewind or a new flight.
- What changed while the game was closed is told at the next Space Center or Tracking Station, once. A
  newcomer is told nothing about how things stood when they came.
- More than two at once are one message for each player. During a flight there is none.
- A rival whose files cannot be read now has lost nothing.

- A message that comes while a scene loads is shown once the scene stands, but not in the main menu.

Log: `[RaceBoard] Holder changed: milestone=.. from=.. to=.. ut=..` for every change (20 a run, then a
count), `[RaceBoard] First reached: milestone=.. player=.. ut=.. place=..` for every first date of another player, and
`[RaceSync] Message posted: .. color=#..`.

Owed: the next flight of RACE-7 (T-32), which has the colors and a first date since R7-10.

Gates: `RaceMessagesTests`, `RaceSyncTickTests`.

---

## MP-RACE-BOARD: who holds each first, and the points, worked out from the shared standings [BUILT 2026-12-23, branch `mp/r4-04-board`; multiplayer R4-03 to R4-06 and T-30, design 7.8; shown by MP-SPACE-RACE-WINDOW]

What: at the end of every run of the exchange `RaceBoard.Compute` reads each player's newest usable
standing and gives, per row of the ladder, everybody's dates, which one counts, who holds the row and
what each holder gets. The session keeps the last one (`RaceRuntime.Board`), the log says `[RaceBoard]
Board computed: players=N rows=M held=K` when it changed, and `ListHandles kind=board` reads it back.

The player's rules it builds:

- The earliest date holds the first, compared in whole seconds of game time. Players in the very same
  second share its points exactly (counted in twelfths).
- A date counts only while the player shares a flight of that mission that was being recorded at that
  moment, up to a second outside it. Else it is shown at 0 points and the next date holds.
- A player on a newer Parsek counts as stated, marked "not checked here". A body this game does not have
  is marked and counts all the same.
- With a ladder or a race file this build cannot read there is no board; sharing goes on.

Owed: no rival's standing is read before R3E-18, so in a game the board holds only the player's own
dates until then (MP-MILESTONE-DATES); the messages (MP-RACE-MESSAGES) wait for the same.

Gates: `RaceBoardTests`, `TestCommandBoardReadbackTests`, `RaceSyncExportTests`, harness
`ListHandlesSourceSyncTests`.

---

## MP-OTHER-MODS-AND-SETTINGS: the Space Race window names what a player's game differs in [BUILT 2026-12-23, branch `mp/r3e-15-disclosure`; multiplayer R3E-15 and R6-05, their mods and settings; design 7.12]

The player's rules it builds:

- Every share says which mods the player's game has and what its difficulty settings are now.
- "other settings" stands under the name of a player whose difficulty settings are not those the multiplayer game was
  made with (R7-09), and the hover names them and other mods. It blocks nothing and changes no points.
- Only stock's difficulty settings count, never those of Parsek or another mod.
- A game in which Parsek's own test tools ever ran says so there too. A rewind to before they ran keeps
  the mark; loading an older save of that time has none, as that game never saw them (branch
  `mp/r3e-15b-race-facts`).

The milestones completed from the debug menu came with MP-DEBUG-TOOLS.

Gates: `RaceFactsNodeSaveRoundTripTests`, `RaceScenarioChildTests`, `RaceDisclosureTests`, `RaceSyncExportTests`, `StandingCodecTests`, `RaceDifficultyTests`.

---

## MP-RACE-END: the Space Race window and a message name the winner when the end date has passed [BUILT 2026-12-23, branch `mp/r6-07-final-board`; multiplayer R6-07, R6-08, design 7.10, 7.13]

What: the window shows the real time left. After the end it opens on the final board, with the winner or the joint
winners above it, and `Now` shows the present one. "The game has ended: Ana wins" is said once per
player, also weeks late; a share from before the end that arrives later is told only when it changes who holds
what. A first that changes hands after the end sends no message.

Owed: a look at both sample boards in the game (GUI-4, RACE-9), a race that ends on two PCs (T-57).

Gates: `RaceMessagesTests`, `RaceBoardPresentationTests`, `RaceSyncPruneTests`.

---

## MP-RACE-NOTES: the board says what is wrong with a player's shared files, and what came late [MERGED 2026-12-23, PR 3574; multiplayer R6-04, R6-06, design 7.10, 7.12, 7.15]

What: in the hover of a player's name (the first also as "files changed" under it): files in the folder were changed and how it was noticed, who saw another version of
whose share, a newer Parsek, and the parts this game lacks (`RaceCore/RacePlayerNotes.cs`, `UI/SpaceRaceText.cs`). In a date's hover
after the end: that it was shared before it and seen here more than an hour after it (`RaceFinal.NoteShares`).

Decided in it:

- **Nothing here moves a point.** A late share counts, and so does the last good share of a changed folder.
- **The sentence names the folder, never a culprit** (7.15).
- **Two games of one race can differ in who came late**: it says what this PC saw, so `SameFilesSameBoardPropertyTests` leaves it out.
- **The missing parts are those of the flights opened here in this visit of the save** (`SyncMemory.MissingParts`): the shares
  carry no part list.
- In the 248 characters of the hover the changed files come first. The names of settings, mods and parts shorten to a count before
  a disagreement or a newer Parsek is left out.

Owed: a look at it in the game (GUI-4's board after the end has a late date and, since this branch, the blocked retake it was meant to show).

Gates: `RacePlayerNotesTests`, `RaceFinalTests`, `TooltipEchoBudgetTests`, `TestCommandBoardReadbackTests`.

---

## MP-NO-RETAKES: the house rule "no retakes" and the board at the end of a race [BUILT 2026-12-23, branch `mp/r6-02-no-retakes`; multiplayer R6-02, R6-03, design 7.10, 7.11]

The player's rules it builds:

- In a game with "No retakes", a date first shared after the player's game had seen a rival's real, clean
  flight to the same first is worth nothing. A date flown before that keeps counting, and flying an
  earlier one never takes it away.
- When the end date has passed, each player's last share from before it counts. The highest share number says which
  is the last one, not the clock. Everybody with the most points wins; nobody does without a first.
- What is first shared after that still shows on the board, as "after the end".

Who had seen what is in the shares since MP-WITNESS. "Arrived late" is MP-RACE-NOTES. The window and the
messages: MP-RACE-END.

Gates: `NoRetakesTests`, `RaceFinalTests`, `KeepRuleTests`, `RaceSyncPruneTests`, `TestCommandBoardReadbackTests`,
`TooltipEchoBudgetTests`.

---

## MP-TOOL-MARKS: a flight flown with a cheat, debug or test tool scores nothing [BUILT 2026-12-23, branch `mp/r6-01-tool-marks`; multiplayer R6-01 with R3E-10, design 7.12]

The player's rules it builds:

- From the moment a tool was first used, every milestone the mission reaches is on the board with
  "0 points", also after the tool is switched off. What the mission had reached before still counts.
- Such a date does not hold the first either: the next player with a clean date gets it.
- In a test game the test tools alone take nothing away. Any other tool does there too.
- A tool only a newer Parsek knows counts as a tool.

The tools are noted by MP-TOOL-CAPTURE and MP-DEBUG-TOOLS, which also leaves out the milestones completed from
the debug menu.

Gates: `FlightToolsTests`, `RaceExportSourceTests`, `RaceSyncExportTests`, `TestCommandBoardReadbackTests`,
`TooltipEchoBudgetTests`, harness `ListHandlesSourceSyncTests`.

---

## MP-STAND-WINDOWS: what a player shares says which vessels and flags each flight left and until when [BUILT 2026-12-23, branch `mp/r3e-14-leftovers`; multiplayer R3E-14, design 6.1, 7.7; no player-visible change until rivals' leftovers are shown (R3W-11, R3W-23)]

What: a standing holds one row per vessel a shared flight left in the world (`LEFTOVERS { L { recordingId
fromUT untilUT vtype } }`) and one per flag planted in one (`FLAGS { F { ... ut pickupUT } }`).
`StandWindowQuery` tells the vessels; `[RaceSync] exported ... leftovers=N flags=N` counts both.

The player's rules it builds:

- A lander, station, rover, base or probe that a flight ended with stands until it is flown again, another
  flight docks to it, boards or grabs it, or it is recovered, deleted or lost. Debris, kerbals and parts
  placed on the ground are not told.
- The dates are those of the whole timeline, so a rewind changes none of them: only a flight taken back does.
- A flag stands until a kerbal picks it up, or it is recovered or deleted in the Tracking Station, or it is
  knocked over in a flight that is shared. Its texts are shared as typed.
- A mission that cannot be shared right now keeps its vessels and flags as they were last shared, and a
  vessel or flag that was shared as gone does not come back meanwhile.

Known limit: a vessel that ends while no flight is recorded and that Parsek only finds missing later has
the date it was found missing (`VesselEnded`, R3E-13).

Gates: `StandWindowQueryTests`, `RaceExportStandsTests`, `RaceSyncExportTests`, `StandingCodecTests`,
`StandingCodecRoundTripTests`, `StandingDigestTests`.

---

## MP-MILESTONE-DATES: what a player shares says when each milestone was reached [BUILT 2026-12-23, branch `mp/r3e-11-milestones`; multiplayer R3E-11, design 6.1, 7.8, 7.11; the Space Race window shows the player's own dates by it]

What: a standing holds one row per date a once-ever stock milestone was reached at
(`MILESTONES { M { id ut recordingId since } }`), on the race's ladder or not. `MilestoneTable` makes them
of the effective ledger rows and the shared flights; `[RaceSync] exported ... milestones=N withoutFlight=N
leftOut=N` counts them.

The player's rules it builds:

- After a rewind and an earlier flight that got there again both dates are shared; the board takes the
  earlier one that counts.
- A date the ledger books to no flight takes the flight that was being recorded then. One reached while
  Parsek was not installed never does, and scores nothing. Nor does one of a flight that was discarded:
  a race save marks such a ledger row (`flightGone`), else a landing the player threw away would score as
  the landing of an earlier flight that was still under way.
- A date goes with its flight: while a mission waits for its files, or after it was taken back, its dates
  are not shared either.
- **Since when a date is shared stays.** Looking into yesterday's save takes the later dates out of the
  next standing and coming back puts them in again with the number they had, so nobody loses a first
  under "no retakes" by that. Every standing the player keeps is asked, not the newest alone.

Tried on four real career ledgers (T-52, `RealLedgerBoardTests`): every ladder step they flew scores,
and the five dates of the largest one that name no flight stay without one.

Owed: a mission shared as it was last shared (R3E-27) has to bring its dates along.

Open (MP-MILESTONE-UNREADABLE-FLIGHT): the mark is not set when a mission is dropped at a cold load
because the file of its first or active flight cannot be read while the save names the mission twice
(committed and active). `KeepRowsOfRecordingsThatFailedToLoad` clears the flight from the rows while the
race-only facts are still off (`FactCapture`, armed after `ParsekScenario.OnLoad`), so another flight that
covers the date can take it. Rare, and it needs a damaged file. A fix has to know during `OnLoad` that
the save is a running race, which `RaceGate` does.

Gates: `MilestoneTableTests`, `RaceSyncExportTests`, `RaceExportSourceTests`, `StandingCodecTests`,
`GameActionSaveRoundTripTests`, `StandingCodecRoundTripTests`, `StandingDigestTests`.

---

## MP-RACE-LADDER: the milestones a race is scored by, as data [BUILT 2026-12-22, branch `mp/r4-01-calendar-ladder`; multiplayer R4-02, design 7.9; no player-visible change until the board (R4-04)]

What: `RaceCore/LadderStandard1.cs`, each row the stock milestone ids that reach it: 93 rows and 4560 whole points,
one per 1,000 funds stock pays (R7-04, 2026-12-26; 89 rows and 488 points before; the counts below are of then).
`Kerbin/Docking` counts in orbit only. The install check refuses a race with another ladder (`ladder-unknown`).

Every row can be judged from the ledger. Read in the decompiled stock code and in
`GameStateRecorder.OnProgressComplete`, and every step has been booked in a flown lane or fixture
(Landing, SurfaceEVA, FlagPlant and ReturnFromSurface on the Mun by lane CS-7; a splashdown on Kerbin
only). The ledgers of the committed fixtures hold 29 of the 89 rows: most flybys and orbits, a landing on
the Mun and on Duna, the return from Mun orbit. The other 60 use the same stock nodes at another body and
have never been booked in one: every kerbal on the surface, every return but the Mun's from orbit, and
all of Minmus, Moho, Eve, Dres, Jool and Eeloo past the flyby. What a player may not expect, and what
R3E-11 has to handle:

- **A crew that changes ships in orbit does not earn "return from the surface".** Stock reads the log of
  the parts that touch down on Kerbin, and the lander that holds the landing stayed behind.
- **A flyby can happen with no flight running**: a ship coasting into a sphere of influence while the
  player is in the Tracking Station. The row then names no flight, and R3E-11 has to find one that covers
  the date, or it stays unverified at 0 points. Its own test case there; the other steps need a flight.
- **Another ship's flyby during a flight names the flight being flown**, not the ship that did it.
- R3E-11 reads a flight's range from `Recording.StartUT` / `EndUT`. The save's `explicitEndUT` alone ends
  before the moon rows of the seven Jool, Duna and Eve moon-hop fixtures.

Gates: `LadderStandard1Tests`, `RaceInstallCheckTests`, `RaceJoinPlanTests`, harness `RaceSetupSourceSyncTests`. Owed: the
in-game cell `SpaceRace.LadderMembersExistInStock` (Space Center, any save), on lane RACE-9-sc-batch
(T-29, authored 2026-12-23, not flown).

---

## MP-RACE-JOIN: a player joins a race, or starts over in his seat [BUILT 2026-12-22, branch `mp/r1-11-join-race`; multiplayer R1-11, design 6.1 to 6.5, 7.2 to 7.4; no player-visible change: only the seam verb `RaceSetup action=join` reaches it until the setup dialog (R1-15)]

What: `ParsekRaceSetup.Join` makes the save of a race that is already in the shared folder.
`RaceJoinPlan` (pure) picks the seat, site and look, refuses with one reason or builds the bytes;
the write order and undo are the create's (`RaceSavePlan` is the shared half).

Decided in it:

- **All or nothing.** The save first, then the one shared write, `players/<id>/player.cfg`. Then the
  players are read again; when somebody who joined at the same moment holds that seat, everything is
  undone and the join runs again with what is free now, three times at most.
- **Who has a seat is `RaceSlots.RacePlayers`:** the player at site 0 always (the creator; his seat
  is kept while his record is not there, and a fast clock costs him nothing), then whoever has
  shared, then join time, then player id. Shared means `standings/` holds a file; a listing that
  fails counts as shared. All of it lies in the shared folder, so every PC seats the same four, and a
  late record with an early join time never pushes out a player who has shared.
- **Of two on one site the later one moves before his first launch** (owner, 2026-12-22). The rule
  is `RaceSlots.Settle`: join time, then player id; whoever has flown stays. A launch that is not
  shared yet is known to the player's own PC only: it ends his own move and changes no seat.
  `moveToSlot` of `RaceCommand action=status` tells it. The move is MP-LATER-JOINER-MOVES.
- **A join never ends as the second player at a site.** Somebody who was there first, or who has
  shared from it, keeps it: the joiner is undone (`seat-taken`) and tries the next free site, and
  with none left he is refused (`race-full`).
- **A `race.cfg` without `PART_SETS` is refused** (`race-unreadable missing:PART_SETS`): it would read
  as a race with no extra parts.
- **A player folder that does not read keeps its seat**, and so does a creator whose record has not
  come. A join is then refused (`players-arriving`) unless the player says to join anyway, and site 0
  is never handed out.
- **Starting over keeps the seat, the site, the look and the name.** It writes nothing to the shared
  folder, always makes a new save, and never deletes a file of any player.
- **The record names its race** (`raceId` in `player.cfg`), and a record of another race has no seat,
  site, look or name here: a creator whose race lost its folder joins the one that stayed under his
  own name. A record that names no race counts.
- **Install differences are told by name** and refuse nothing, except Making History when the race
  uses the other launch sites.

- **A player in the shared folder is who his newest standing says** (since MP-LATER-JOINER-MOVES): the name,
  look and site of a seat come from it (`RacePlayerFolders.Read`), from `player.cfg` where none reads.

~~A joiner to a "no retakes" game reads "The others have already flown", also when nobody has: every game shares an empty
standing soon after it starts.~~ Done 2026-12-23: the note says "The others may have flown already". A joiner stays late as
soon as somebody has shared, because `late` is only text and a word in the log; the points go by what a player had seen
(design 7.4, "What a late joiner gets"). RACE-1 pins `late=true`.

Owed: the in-game proof, lane RACE-1 (T-13).

Gates: `RaceJoinPlanTests`, `RaceJoinRunTests`, `RaceSlotsTests`, `RaceTextTests`, `RaceModDiffTests`,
`RaceDifficultyTests`, `TestCommandRaceSetupTests`, harness `RaceSetupSourceSyncTests`.

---

## MP-LATER-JOINER-MOVES: of two who joined at the same moment on one site, the later one moves [BUILT 2026-12-23, branch `mp/r1-27-later-joiner-moves`; multiplayer R1-27, design 7.3; in-game cell never flown]

What: two rivals who join before either's file has reached the other can get the same space center. At the
first look at the shared folder that shows it, the later one (join time, then player id) gets the first free
one and is told so: `Ana joined at the same moment and has space center 3. Yours is now space center 2, from the
next scene on.` The numbers are those of the join page. Once he has launched both stay, and each is told once.

How it is made:

- **Flown decides, not shared.** Everybody writes an empty standing right after the join, before he can know of
  the other, so "has shared" would have pinned both. For another player it is a flight in his newest standing
  (`PlayerManifest.HasFlown`). For the player himself it is that, a committed or held-back flight, or a craft of
  his in the world (`ParsekRaceBoot.HasOwnVessel`). In the editor the game's saved world is asked, because
  stock has no live vessels there (`Game.Load` loads them only into a scene with a planetarium); when
  neither can be read he does not move. While a mission is flown or waits for its merge the import
  does not conclude, and in a rewatch nothing is written, so nothing moves then.
- **The move is one note, `MOVED { playerId siteSlot }` in `local.cfg`**, written by the driver
  (`RaceSyncDriver.Move`) before the message and the standing. When it cannot be written nothing has happened
  and the next poll finds the clash again.
- **One place puts it into a mark: `RaceSession.MarkNow`.** Whoever takes a mark from a game asks it:
  the gate at each scene request, at a game's start and after the load, and the race scenario, which saves the
  mark with the new site from then on. The scene that stands stays as it was built.
- **A quickload to before the move opens at the new site**, without a second message and without another
  standing: no load takes `local.cfg` back, and everybody else has been told the new site. The mark in
  the old save is not used for the site again. A note of another player id (a file copied by hand) is ignored.
- **Not while the shared folder has more of him than this save** (he started over): the save cannot tell
  then whether he has launched.
- A same look is settled in the same pass, and one standing says both.

When the files arrive one by one, who gets which free site can depend on the order; nobody ends on a taken one.
From the same files every PC gives the same answer. Left as it is: a rocket launched and recovered with recording
off leaves nothing behind, so its player still moves, and the others do not know of a craft without a flight.

Gates: `RaceSlotsTests`, `RaceSessionTests`, `RaceSitesTests.AfterAMove_EveryWayIn_LeadsToTheNewSite`,
`RaceSyncImportTests`, `RaceSyncSimulatorTests` (five told cases, and the drawn runs of `SimShape.Race`, whose
players join on one site in one look), `RaceJoinPlanTests.WhoeverMoved_CountsWhereHeIsNow`. In-game cell
`RaceExchange.AMoveCountsFromTheNextScene` on RACE-9, and `RaceEditor.ACraftInTheWorldCountsInTheEditor` on
SITES-3, where a rocket without a recording stands on the pad.

Owed: RACE-9 and SITES-3 with them; two real PCs that join at once.

---

## MP-RACE-FORMATS: the race formats are registered and frozen in a golden folder [BUILT 2026-12-22, branch `mp/r1-11-join-race`; multiplayer R1-12; no player-visible change]

What: `SaveFormat.All` has the rows `race-link` (the race mark) and `race-exchange` (`race.cfg`,
`player.cfg`), both at 1, and `Fixtures/FormatGolden/v4/` is a race creator's save as this build
writes it. The single-player folders `v1` to `v3` are untouched.

Until the branch is merged the folder may still be renumbered or rewritten with
`PARSEK_WRITE_FORMAT_GOLDEN=v4` (main may take the number first); after that it is frozen. A key added
later (`testGame`, R1-23) is additive and needs no new folder.

Gates: `FormatGoldenRaceTests`, `SaveFormatGoldenGateTests`, `RaceFormatPinTests`, `SaveFormatTests`.

---

## MP-FACT-CAPTURE: the switch for the facts only a race reads, `FactCapture` [BUILT 2026-12-22, branch `mp/r3e-06-fact-capture`; multiplayer R3E-06, design 7.12, 15.4; no player-visible change; its first readers are MP-TOOL-CAPTURE's]

What: `Config/FactCapture.cs`, one bool. The coming capture sites (which tools a flight used, what
happened to a vessel outside its recording) are ordinary Parsek code and ask `Armed`, so a
single-player save records none of it. `[FactCapture]` logs a change and nothing else.

Decided in it:

- **It follows `RaceGate.IsRaceActive`, not `HasRaceMark`.** The mark's answer is for what the race
  fixed in the player's world and stays true while Parsek is off. Recording facts is something the
  race does, and while Parsek is off (teleport test mode, a load fault, a failed backup) it records
  nothing and writes its scenario node back as loaded, so a fact noted then could not be kept.
- **One arm call, in `ParsekRaceBoot.ReconcileSession`, before every way out of it.** The Cold
  reset disarms, and it can run after the race module's own load. The host's pass one frame after
  the load then keeps the session it finds, so an arm tied to opening a session would leave a
  running race disarmed.
- **What each way through a game does.** A single-player save after a race: the Cold reset
  disarms, and so does the host's pass, which also covers a save Parsek stays out of (its `OnLoad`
  returns before the reset). The main menu disarms at the scene request. A revert or an in-session
  quickload in a race changes nothing and logs nothing. During a Mission Rewatch it stays armed;
  the return is a Cold load of the save made before the visit.

The command seam, armed before any save is loaded, is settled by MP-TOOL-CAPTURE; the facts restored before
the Cold reset by R3E-15 (`ParsekRaceBoot.TakeFactsOfSave`, asked again after the load).

Gates: `FactCaptureTests` (with the order in the source), `SaveScopedSessionResetTests`,
`GrepAuditTests.RaceNoWriter_EverySaveLifetimeTypeIsDenied`.

---

## MP-TOOL-CAPTURE: a race flight keeps which cheat, debug and test tools it used [BUILT 2026-12-23, branch `mp/r3e-08-tool-capture`; multiplayer R3E-08, design 7.12, addition A3; no player-visible change, nothing shows it until the board does]

What: in a race save the recording being flown gets one `ToolUse` per tool and detail at its first
date: changed gravity (read at the recording's start), a teleport of the recorded vessel by another
mod's direct call, a currency change under the debug menu's reason, and Parsek's own test tools (the
command seam, the in-game test runner, the autorun hook). `[FactCapture] Tool used in this flight` is
logged once per entry. In a single-player save every site returns at `FactCapture.Armed`: `ToolUses`
stays null and the saved node is byte-identical.

Decided in it:

- **A test tool marks the save for good and a flight only while it is live.** What is live (the armed
  seam, the running batch) is process state in `FactCapture`; the save's mark `TestToolingUsed` is set
  from it when a race save arms the switch, so a tool armed before the save loads is not missed,
  whichever scenario module stock loads first.
- **The stock teleport buttons mark nothing** (teleport test mode, owner 2026-12-08), nor does a Real
  Spawn Control time jump.
- **A cut takes its tools with it.** The quickload trim and the tail trim drop the uses first made
  after the new end. The optimizer's trim member was re-pinned in `SplitRulePins` without a new rule
  version: no recording had a `ToolUses` list before this change, so no committed row is cut otherwise.
- **A mark is compared at a recommit and kept by a sidecar repair**; both dropped it before.

The single-player half of the in-game category `RaceFacts` is green on RACE-20 (`2026-12-24_0143`). Owed: the race half
(RACE-10, not yet written). The stock cheat switches and the debug actions are
MP-DEBUG-TOOLS. R3E-15 keeps `TestToolingUsed` in the save.

Gates: `ToolUseDecisionTests`, `ToolUseCaptureTests`, `FactCaptureTests`, `ToolUseFactTests`,
`TreeCommitServiceUnitTests`, `SplitRuleFrozenProofTests`.

---

## MP-DEBUG-TOOLS: KSP's cheat switches and debug menu keep a multiplayer flight from scoring [BUILT 2026-12-24, branch `mp/r3e-09-debug-tools`; multiplayer R3E-09 with the debug completions of R6-01 and R6-05, design 7.12]

The player's rules it builds:

- A flight flown with a cheat switch on (infinite propellant, no crash damage and the like), or during which a button of
  KSP's debug menu was pressed that changes something, scores nothing from that moment on. Part clipping, the biome
  overlay, free attachment and "pause on unpack" cost nothing.
- Max Tech, Max Facilities, Max XP, Max Progression and the console's `b4d455` pressed with no flight running mark the
  whole save from that date, and so does money, science or reputation from the debug menu. A rewind to before such
  money takes its mark back too.
- A milestone that the debug menu completed is not on the board at all and blocks nobody. The player's hover says how
  many were left out.
- A difficulty setting changed in KSP's own settings window is no tool. The same one changed from the debug menu is.
- What was switched on in teleport test mode is off again after it, so practice costs nothing.

Single player looks at none of it and saves none of it. As built, with what is not seen:
`docs/dev/plans/multiplayer/r3-export-and-exchange.md`, R3E-09.

The two new `RaceFacts` cells are green in single player (RACE-20, `2026-12-24_0143`) and in a race (RACE-10, `2026-12-24_0236`). Owed:
a press of a comet button, which no copy we have can show.

Gates: `DebugActionTests`, `DebugCompletionTests`, `FactCaptureTests`, `RaceExportSourceTests`, `RaceSyncExportTests`,
`RaceFactsNodeSaveRoundTripTests`, `StandingCodecRoundTripTests`, harness `test_racefolder`.

---

## MP-VESSEL-END: a race save keeps when a leftover was destroyed outside a recording [BUILT 2026-12-23, branch `mp/r3e-13-unrecorded-end`; multiplayer R3E-13, design 6.2, 7.7, addition A2; no player-visible change, its reader is R3E-14]

What: in a race save a vessel a committed flight left behind, destroyed by stock while no recording
covers it, gets one `VesselEnded` ledger row (cause `Destroyed`) naming that flight.
`Patches/VesselEndCapturePatch.cs` sits on stock's `Vessel.Die`, `VesselEndCaptureDecision` holds the
rules, `LedgerOrchestrator.AddVesselEndedRow` writes, `ParsekScenario.ReconcileVesselEndsAtLoad`
takes back. In a single-player save the patch returns at `FactCapture.Armed`: no row, no line, no
changed byte. The Tracking Station's delete keeps main's `VesselTerminated` row; `VesselEndCause.Deleted` stays unwritten.

Decided in it:

- **Main's own row comes first.** `VesselDestroyed` (#3513) already files most such losses in every
  save, so a loss main has filed, or the running flight holds as an event, gets no second row, and a
  ship a piece of which stands is only damaged. `VesselEnded` keeps the rest: a ship lost right after
  Parsek put it back and not put back again.
- **In doubt there is no row.** A false row ends the leftover in every rival's world while it still
  stands in the owner's; a missing one leaves a ghost standing too long. Refused: ghosts and the
  camera drone, a rewind, a vessel Parsek removes itself, a Re-Fly that loads or runs, a vessel being
  recorded, kerbals, flags, deployed parts, asteroids, debris, a vessel with a recovery, delete or
  end row already, one a committed later flight covers, one Parsek spawns again after the loss.
- **A revert takes the row back** by a pass of its own, since the revert prune reaches only rows with
  no recording. Parsek's own time travel keeps it, as it keeps a recovery row.

Known limits, none of them a false row:

- Stock removes a vessel with a broken orbit (`OrbitDriver.updateFromParameters`) without `Die` and
  with no event that a scene unload does not fire too, so its leftover stands on.
- A vessel lost during a Re-Fly gets no row, also when the Re-Fly is merged (a recovery made there is
  written at the merge, `RecordMergedSessionRecovery`).
- A ship docked outside any recording to a vessel that is then lost, or grabbed by a claw, has no end
  of its own.
- After a rewind to before the row the vessel stands on in the owner's own world, while the row still
  ends its leftover for the rivals. R3E-14 reads the row and has to say whether that is right.

The two new `RaceFacts` cells and `RaceFactsTrackingStation` are green in single player (RACE-20, `2026-12-24_0143`)
and in a race (RACE-10, `2026-12-24_0236`).

Gates: `VesselEndCaptureTests`, `VesselEndedRowTests`, `LoadReconcilePolicyTests`,
`LedgerRowWriterClassificationTests`.

---

## IR-6B-QUIT-EXCEPTION-PATTERN: lane IR-6b goes red on stock exceptions thrown while the game quits [FILED 2026-12-22 from the PC proof of the merge of main into `multiplayer` (1982e0536, PARSEK-FAIL(expectation)). OPEN; harness spec only, not a Parsek defect and not from the merge; low; the fix belongs on main]

`IR-6b-route-warp-runs-folded` forbids `NullReferenceException` anywhere in the log. In that flight
the pattern hit two stock exceptions logged after the quit line, from `CrewHatchController` and
`KnowledgeBase`, with no Parsek code in either stack. Everything the lane measures had passed.

Fix, on main: ignore everything after the quit line. The harness's exception scan already counts
those apart (`hlib.UNITY_QUIT_MARKERS`, `after_quit`), but a `logContracts.forbidden` pattern reads the
whole log. No other spec forbids the bare exception name.

---

## MP-EXCHANGE-VOCABULARY: names, hashes and the standing of the race exchange, and the scan of one's own [BUILT 2026-12-22, branch `mp/r3e-01-exchange-vocabulary`; multiplayer R3E-01, design 4.1, 6.1, 6.3, 7.15; no player-visible change]

What: `RaceHash` (the 64-bit name, the SHA-256 proof), `RaceFileNames` (the strict names of
standings and payload files, and the rule for an id that comes from a shared file), `RacePaths`,
`Standing` with `StandingCodec`'s read side, and `OwnMirror`, which reads the player's own copies of
what they shared and checks the chain between them. `RaceSyncDriver` runs that scan once per session
and logs it (`[RaceSync] own mirror: ...`). `IRaceFolder` can now also list, ask, move and delete.

Decided in it:

- **A standing is used whole or not at all**: one bad id, number, hash or row refuses the file with
  one reason. Unknown keys and blocks are passed over, and a kind of mark is kept as text, so a later
  block needs no change here. At most 20000 rows and 16 MB.
- **A lower stamp than the standing before it is a good chain**, and a missing one is a gap, not a
  fault (old standings are pruned). Only a file that is there with other bytes breaks the chain.
- **The number of a file that does not read counts as given out**: the next standing goes after it.
- **Race files are no longer parsed by stock** (`RaceCfgText`): the time stock's reader takes grows
  with the square of the length. The text's layout was checked before; it is now built from that.
- **The scan runs when the scene's load is over**, not when the race's scenario loads: stock loads the
  scenarios in the save's own order.

Gates: `RaceFileNamesTests`, `StandingCodecTests`, `OwnMirrorTests`, `RaceFolderWriteTests`,
`RaceCfgTextTests`. In-game cell `RaceExchange.LocalFolderAndShortIds` (lane RACE-9, green 2026-12-23).

---

## MP-PUBLIC-STATE: what a player shares in a race, read from their own flights [BUILT 2026-12-22, branch `mp/r3e-01-exchange-vocabulary`; multiplayer R3E-02, design 4.3, 6.1, 7.5; no player-visible change: nothing writes it anywhere until R3E-04]

What: the new module `RaceExport`. `RaceExportSource` reads the effective recordings and their
missions into a `PublicState`; `RaceTreeProjection` makes each mission's public tree file;
`RaceSyncDriver` logs what it found once per session (`[RaceExport] public state: ...`). The hash an
unchanged state is known by is `StandingCodec.Digest` since R3E-04.

Decided in it:

- **The writer of the save works on copies.** `RecordingTree.Save` and `SaveRecordingInto` stamp the
  tree and the recordings they write (order, generation, snapshot mode, folder ids), and a share may
  change nothing. The copies hold only what is shared; the output is then cut to one list of keys
  and nodes (`RaceCore/RaceTreeFile.Shared`, which the rival loader reads by too), so a key a later
  build adds stays private.
- **A kerbal's name never goes out.** A kerbal outside is a vessel with the kerbal's name, so such a
  recording is shared as "Kerbal on EVA", also when only its snapshot or its start situation says
  that it is one. A mission or vessel that carries a kerbal's name goes out the same way and keeps
  its number ("Kerbal on EVA #2"). The names come from every recording of the shared missions (crew
  end states, recovered crew, both snapshots) and from the stand-ins, whom the end states do not name.
  Stock names the ship of a rescue contract after its kerbal ("Rayvan's Shipwreck"); it goes out as
  "Kerbal's Shipwreck", and its debris likewise. A ship the player named after a kerbal keeps its name.
  Not recognized: a rescue ship named in another game language than the one now set, and one whose
  kerbal was in no shared mission (picked up unrecorded, the empty pod flown later).
- **Only an open Re-Fly holds everything back.** A flight with unsaved changes, no content hash, files
  that could not be read, an unsafe id or a time that is no number holds back its own mission, whole; a mission this build could
  not read at load is named with the reason `inert`.
- **When the first recording of a mission is not shared**, the earliest shared one is written as the
  root: the reader drops a tree whose root is missing.

R3W-03 added five keys to the list, those `LinkedOldTip` asks about: `splitRuleVersion`,
`parentBranchPointId`, `childBranchPointId`, `vesselPersistentId`, `switchSegmentSessionId`.

Owed: `recordedVesselGuid` (R3E-25).

Gates: `RaceExportSourceTests` (a fully filled recording and the largest career fixture against a
second copy of the key list; every key the save writes is named shared or private),
`StandingDigestTests`, `OwnMirrorTests`.

---

## MP-PUBLIC-GHOST: the look of a flight as rivals get it [BUILT 2026-12-22, branch `mp/r3e-03-public-payload`; multiplayer R3E-03, design 4.3, 6.3, 7.6; no player-visible change: nothing writes it anywhere until R3E-04]

What: `PublicGhostProjection` makes the shared `_ghost.craft` from the snapshot the ghost is drawn
from. `PublicPayloadJob` does it in small steps, `PublicPayloadPass` runs the jobs of every flight
without a name, the own index (R3E-04) keeps the names, and `RaceExportSource` says them
(`PublicRecording.GhostName`). `PortableDeflate` compresses.

Decided in it:

- **A list of what is kept, not of what is cut.** The keys the ghost builder reads, one list for all
  modules (it finds many by the class of the prefab's module, which a mod may rename), plus the fields
  in `ModPartModuleTable` for those modules. Every module stays with its name: the n-th of a name in the
  snapshot is the n-th of the prefab. A new snapshot reader in `Ghost/` must add its key;
  `PublicGhostProjectionTests` reds when the fixtures hold the key.
  The test sees a module's own keys only, not those of a node inside it, and no part pack's: no fixture
  has their modules, so the keys of main's #3493 were added by hand (`ThePartPacksChoices_ReadTheSame`).
- **A kerbal's inventory is kept as part names, a craft's is not** (2026-12-23, with main's backpacks on
  replayed kerbals): the packs he wears follow from what he carries. Kept too since then: the joint and
  size fields of Infernal Robotics parts (`InfernalRoboticsServo`).
- **The craft's name is not in the file.** It can be a kerbal's, the ghost is not built from it, and a
  renamed craft keeps its file.
- **The source is the save's file with the hash the recording names**, never the snapshot in memory,
  which play changes. A ghost that equals its craft has no file, so the craft's is read.
- **Text to text.** Stock's `ConfigNode` reader takes 30 ms for a large craft in one piece.
- **An own compressor.** `DeflateStream` gives other bytes with another zlib: 35 of 716 fixture ghosts
  came out different on Linux. A file's name is the hash of its bytes. `PortableDeflate` is about 2 %
  larger. The save's own files are written as before.
- **What a rival's loader refuses is not written.** `RacePayloadLimits` is the one set of limits, and
  `RivalFlightLoader` reads it too. Such a flight holds back its mission with a reason. A flight with
  neither snapshot does too (`no-ghost`). The load budget (3 million units, R3W-04) is split: a craft may
  have 150 different parts, and the trajectory gets the other half. A flight past either is not shared.

Gates: `PublicGhostProjectionTests`, `PublicPayloadRoundTripTests` (every fixture flight through the real
loader), `PortableDeflateTests`, `SnapshotSidecarCodecTests`, `RaceExportSourceTests`. In-game cell `RaceExchange.SharedFilesAreDerivedInSteps`, never flown (lane
RACE-9; its save needs a committed flight or the cell skips itself).

---

## MP-PUBLIC-TRAJECTORY: the path of a flight as rivals get it [BUILT 2026-12-22, branch `mp/r3e-03-public-payload`; multiplayer R3E-26, design 4.3, 6.1, 7.6; no player-visible change: nothing writes it anywhere until R3E-04]

What: `PublicTrajectoryJob` decodes the save's `.prec`, `PublicTrajectoryProjection` takes out what is
private, and the job encodes a new file. `PublicRecording.PrecName` is its name.

- **No funds, science or reputation**, in the flat points and in both sample lists of every section. All
  are zeroed before the encode, because the writer leaves out flat points that its reader can rebuild.
- **Always layout 2 and save counter 0.** A flight that was saved again has other bytes at home and the
  same file outside. The save's own file is only read.
- **Text of events** stays for the five kinds a replay reads (time jump, flag taken down, teleport, held
  part twice). A crew transfer's text names the kerbal, so it goes; the event stays. A flag keeps who
  planted it (design 7.6).
- **Held back, with a reason:** a value that is no number or above 1e18, an orbit stock cannot solve
  (`StockOrbitLimits`; an orbit after the end that it cannot solve is left out of the tree file instead,
  RACE-PAD-PROBE-NEVER-SHARED), a sample without a
  body, over 5000 sections and orbits, no sample at all, and a flight dearer to load than a rival's Parsek
  pays for (`LoadWork`, never less than the loader's own count).

Gates: `PublicTrajectoryProjectionTests`, `PublicPayloadRoundTripTests` (the loaded flight plays as the one
loaded from the save's own files; every number field of every row is judged alike by writer and loader).

---

## MP-RACE-CAMPAIGN: two scripted careers in one race, lanes RCA-k and RCB-k [GENERATOR AND THE FIRST THREE LANES BUILT 2026-12-23, LIVE-PROVEN 2026-12-24, branch `mp/t-50-campaign-generator`; multiplayer T-50, T-53; test only, no player-visible change]

`harness/tools/build_race_campaign.py` writes the lanes and their ladder from a schedule and the CS
specs (`harness/README.md` "The race campaign"). Ana orbits Kerbin on day 3, Bob on day 2, so both
rows of that flight change hands, and Ana reads it at the start of her Mun flyby.

Owed:

- ~~**The flights (T-53)**~~: done 2026-12-24, all three green on their first flight, 47 minutes in all
  (`_0054`, `_0110`, `_0127`, at 2a847a267). Bob's money and science at site 2 were enough, and the capsule
  gave as many recordings as at the stock site.
- ~~**The structure facets**~~: armed 2026-12-24 for RCA-1, RCB-1 and RCA-2 after their second clean reading
  (`armStructure` in the schedule); each player has one standing from the start and one per flight. The
  later seven lanes are armed after their own second reading.
- ~~**A capsule lost on the way home from the Mun (mission script, not Parsek)**~~: RCA-2 `2026-12-24_0630` lost
  its pod at 52 km and landed the next one (`_0641_a2`); the only loss in 34 archived returns. After the
  service stage is dropped nothing held the pod's attitude, so it met the air nose first (166 degrees off)
  and lived only when the air turned it in time: 120 degrees off at 52.06 km in the lost run, 48 degrees at
  51.8 km in the landed one. Every Mun return (CS-5, CS-6, CS-6c, CS-7 and their RCA / RCB lanes) now turns
  the heat shield forward above the atmosphere, before the first hop down, and holds it to the chute
  (`B4Params.shield_forward`). Flown green by CS-5 `2026-12-24_0915` (a shallow return) and
  RCA-2 `_1042` (periapsis 19 km, as steep as the lost one): at most 1.0 degrees off the airflow from 70 km down.
- ~~**The later lanes:** RCB-2 to RCB-5 and RCA-3 to RCA-5 (T-57)~~: written and flown 2026-12-24, the whole
  ladder green in 3.2 hours on one leased stock-tree copy (`mun-1`, f3c1382f7). The last board: Ana six rows
  and 13 points, Bob two rows and 2 points. T-56's rewind and Re-Fly
  are lanes of their own (RACE-25 to RACE-27) and no rows of the schedule.

---

## MP-RACE-INTEGRATION-LANES: nine single-player lanes flown again inside a race, RCI-1 to RCI-9 [BUILT 2026-12-24, ALL GREEN; multiplayer T-55; test only, no player-visible change]

`harness/tools/build_race_campaign.py` writes them from `campaigns/integration/rival-campaign.toml` and
the RW, SWS and H79 specs: the same steps and pins, with a rival's flights in the game, exchanges with
the shared folder between the steps, and silence while a Re-Fly runs (`harness/README.md`, "The race
campaign").

Owed:

- ~~**A merged Re-Fly that cuts a flight is not read by any structure facet.**~~ Done 2026-12-24 (T-56): the
  facet `cutFlights` counts the flights the newest standing ends earlier than one before it did, and
  RACE-27 declares it. RCI-3 to RCI-5 can declare it too. The merge keeps the old id
  for the part before the rewind and gives the replaced rest a new id, which no share ever held, so
  `supersededShared` (the replaced ids) reads 0 there whatever the exporter does. RCI-4's `2026-12-24_0239`
  did it right: the kept flight went from 185796.93 to 185786.73 in the next standing, beside the Re-Fly.
- The structure facets report until each lane has two clean readings.

---

## MP-RACE6-SECOND-FORM: the lane in which two players' saves exchange a flight, RACE-6 [FIRST FORM AND THE MILESTONE BUILT 2026-12-23, LIVE-PROVEN 2026-12-24, branch `mp/t-28-race-6`; multiplayer T-39 and T-19's `sync`; test only, no player-visible change; SECOND FORM (T-28) BUILT AND LIVE-PROVEN 2026-12-24]

`RACE-6-two-saves-in-turn` lets the game's own exporter feed its own importer for the first time: Ana
commits a flight in which stock pays her the first orbit of Kerbin, Bob joins, receives it and has her date on
his board, Ana loads her save from before the flight and plays on, and the flight and the date leave the race.
`RaceCommand action=sync` waits for the exchange instead of a dwell. `Race6LaneLogTests` plays the lane on two
saves and a shared folder on the disk. When the Space Center shares Ana's flight twice, the second share finds
its files copied already (`files=0 of=3`): the lane takes both, and the first must have copied them all.

She gets to orbit by `CheatTeleport op=orbit-direct`, 10 s instead of the ten minutes of a flown ascent. The price: the
date carries the teleport's mark, so nobody holds the row and it gives no points.

**Flown:** `2026-12-24_0014` PASS, with every structure facet at its declared value; with the rewatch `2026-12-24_0450` PASS.

**The second form (T-28).** What it asked for, and where each part is held now:

- The other player's ghost in flight (`ListHandles kind=rivals`): RCB-1, RCA-2 and the RCI lanes.
- A row that somebody holds, with its points: RCB-1 and RCA-2 (two flown careers over one folder); one that changes hands: RACE-7.
- The ledger against stock's own save (`RunTests LedgerGroundTruth`): the RCA, RCB and RCI lanes.
- A Mission Rewatch in Ana's save (R1-25): in this lane since 2026-12-24. She rewatches the flight she has
  just shared; the exchange stops with `frozen:rewatch`, and after the
  return the same share stands. (A `RaceCommand` step in it is refused by the seam's far watch guard, `2026-12-24_0410`.)
- ~~The structure facets of the race evaluator (T-21)~~ Armed 2026-12-24 after two reading runs
  (`2026-12-24_0014`, `2026-12-24_0205`). The host save, which is in no race, no longer counts as a save that could not be read (`raceparse._structure_of`).
- ~~`RaceCommand action=offline|online` (T-19's other half) is not built~~ Built 2026-12-23 on
  `mp/t-26-rival-lanes`; RACE-8 (T-25) and RACE-4 (T-27) use it.

---

## MP-RACE8: the lane of a shared folder that is away and of damaged files in it, RACE-8, and the exchange check in the game [BUILT 2026-12-24, branch `mp/r3e-24-exchange-check`, LIVE-PROVEN 2026-12-24, #3615; multiplayer T-25, T-19 and R3E-24; test only, no player-visible change]

`RACE-8-export-self-heal-offline`: a flight committed while the folder is cut off is shared into the player's own mirror
and copied out when the folder is back; a changed share, a changed join record and the flight's deleted files are put
back after two polls, with one message. `RaceExchange.WhatIsSharedIsWholeForItsReader` shares the save's flights into a
temporary folder and reads them as another player's game does. `Race8LaneLogTests` plays the lane with a save and a
folder on the disk. Contracts: `docs/dev/design-autotest-command-seam.md` (`#### RaceCommand`), `harness/README.md`
(`raceFolder`).

First flight `2026-12-24_0207`: every pattern matched, INVALID on the armed leak scan, which has no rival to look for in a
race of one player and only reports now. RACE-9 is green with its twenty-second cell (`2026-12-24_0209`), RACE-8 since `2026-12-24_0309`,
again `2026-12-24_0412`. Its structure facets read as declared in all three runs and gate since 2026-12-24.

---

## MP-SYNC-TICKS: a flight goes out as soon as it is committed, and a look at an old save changes nothing [BUILT 2026-12-23, branch `mp/r3e-17-sync-ticks`; multiplayer R3E-17, design 7.5; no player-visible change: race saves only, and no rival is shown yet]

What: `RaceSyncDriver` works for as long as a scene of a race save lasts. It shares at the scene's start,
within a second after a commit, once a minute (not in flight), and for up to 2 s when the player leaves a flight for the main
menu. Before, it ran once per scene and never in a flight.

Decided in it:

- **A look at an older save changes nothing for the others; playing on in it does.** The game keeps a number
  made of the content of the loaded save (`IPublicStateSource.ChangeToken`: the flights that count with their
  ends, and the ledger rows). While that is the same, a standing with other flights than the last one, all of
  them shared before, is held (`[RaceSync] not shared: reason=withdrawal`): a look takes nothing back and puts nothing back. Only
  loading a save sets the number anew, never a scene change. A mission that the save was loaded with
  is a doing also when the player discards it, which leaves the number as it was (`PendingTreeSlot.DiscardsByPlayer` counts
  his discards and reverts). When Parsek drops it by itself, an unchanged visit or a craft idle on the pad, it is still a look;
  before, a look at a quicksave made beside a station took every later flight out of the race.
  A flight taken back in the newest save is shared at once; before, it waited for the next new flight.
- **While the file of the newest own standing does not read and rivals can have it, nothing is shared that could
  take a flight from them** (`own-newest:<file>`): not in a save that is as it was loaded, nor while a mission cannot be
  read. The file is read again at every run. Before, one locked file and one unreadable mission withdrew a flight.
- **A flight that waits for its files goes out within a second after the save that writes them** (`HasUnsavedFlight`), also in a flight,
  which has no polls. The content number does not move with it: a look at an older save can write files too.
- **A flight writes the own mirror only**, in parts of 2 ms a frame, and touches nothing of the shared folder.
  In the first scene after the main menu even that waits (`not-asked`): the folder may hold a newer number.
- **What a rival sent may not be taken in before the own flight is out** (`SyncResult.ImportHold`,
  `[RaceSync] import held: reason=...`): a mission is flown or not merged, a Re-Fly is open, files are not written yet. A
  file that is damaged or missing does not hold it, or the rivals would stay away for good.
- **The last run before the main menu hangs on the race scenario's own handler** of the scene request. Stock
  destroys the scenario modules in a handler of the same event, and the race host's is older than that.
- **A kept flight stays shared after a save in flight** and after a reload, both of which take its mark off
  (`EffectiveState.HasFlightKeptForMerge` also counts what the newest standing lists).
- A state is logged once per scene and then when it changes, or a poll a minute would fill the log.

Known limits: when the game ends within a second after a discard, the next start holds that withdrawal until
the player does something new. A look at an older save that holds a flight which could never be shared passes for playing on. Both would
end with the number of the newest standing kept in the save. An own standing that is damaged for good holds the
sharing for as long as a mission is unreadable for good too. The largest mission's tree file is made in one frame (7 ms of the 11 ms for 110
recordings, on the build machine).

Owed: R4-09 (Sync now, the
status text, the last sync's time, which is in `local.cfg` as `lastSyncRealTime`); R6-10 (the minute); S8a and the
first race lane (that the handlers run in this order in the game, and what a frame of a flight costs there).

Gates: `RaceSyncTickTests`, `RaceSyncCopyOutTests`, `RaceExportSourceTests` (the token, the parts, the kept flight, a
flight discarded in its quicksave, twelve ends of a loaded mission by the player and by Parsek, and where his discards are
counted), `RaceSyncSimulatorTests` (rules `look` and `vanished`).

---

## MP-SELF-HEAL: a player's files in the shared folder are put back when somebody changes or deletes them [BUILT 2026-12-23, branch `mp/r3e-20-heal`; multiplayer R3E-20, design 6.3, 7.15, 8 cases 3 and 3a, 9; no change outside a race save]

What: each poll holds this player's subfolder of the shared folder against the own mirror (`RaceSync.Heal.cs`, `OwnHeal.cs`). A kept
file that is gone or has other bytes goes there again, and so do the join record and a missing `race.cfg`. A standing that another
computer wrote in this player's name is followed by a fresh one at once (note `replaces <a>..<b>`), and an own one whose number
was taken before it went out gets a later number. A copy of the save under another name on the same PC shares nothing.

Decided in it:

- **Two polls, 45 seconds apart, have to find the same** before a file is put back, and none is while the folder is still filling.
- **A file is read only when its size or write time changed** (`RequestProof`, `rightAt` in `own/index.cfg`), and one
  that is kept online is never opened for it.
- **Two computers on one seat come to an end:** a file put back twice and wrong again within ten polls each time stops the
  sharing until the player presses Sync now or loads the save again (`two-computers`). One message says so, and how to go on.
- **An own number that rivals can have seen is never given to another standing.**
- **While the player has done nothing in a loaded save and this game has written no standing, an unknown newer one is its own
  history** when it goes on from the newest own one that was here at the first look, or from a later one, however late and in
  whatever order it comes: an older backup must not withdraw what came after it.
  One that goes on from an older one, or from another file, is another computer's and is answered at once.
- **Own standings get other numbers with the newest first**, so a game that is killed in between keeps its newest content newest.
- **An own standing that was passed over and whose number is taken stays behind** when a later one is out.
- **An unknown standing that is there at the load and does not fit the own history** holds the sharing (`shared-newer:`), as
  before. It can be the player's own newer one.
- **`race.cfg` put back is a log line, no message**: every player's game does it.

Log: `put back into the shared folder: files= first=`, `own standings renumbered: from= to= because=`,
`sharing stopped, two computers write as this player: file=`, `own shared file is gone or changed and cannot be put back: file= reason=`,
`own standings not renumbered: file= reason=`, `this save is a copy, nothing is shared from it: of=`, `this save has a new name: before=`,
`sharing goes on after the stop for two computers`, `this save is no copy any more: of=`.

Known limits: a file that is kept online and has wrong bytes stays wrong until the sync program brings it to this PC. A damaged
`race.cfg` holds the sharing and is not written over. A standing that went out in a game that was killed before it noted that, and
was changed since, is taken for another computer's: the own one gets a second number. When both computers of a seat stop, sharing
goes on with the next load. A rival who took the other computer's file of a number goes by the right ones again from the second
standing after it.

~~Seeds 460 and 517 of `LongRace` (`clutter`: `rivals/<id>/incoming/<seq>.pstd` of a second look that was cut off
stays)~~: fixed 2026-12-23 by the import (MP-RIVAL-CLEANUP); both seeds run in `WhateverHappens_TheRulesHold` and pass.

~~Seeds 3292 (`look`) and 6574 (`vanished`) of `Meddled`~~ FIXED 2026-12-24 (branch `mp/fix-older-save-look`): the player looked at an
older save while this PC's own copy of an earlier standing was damaged. That standing alone said that the flights of the older save
had been out, so the game took the look for playing on: a flight that was taken back was shared again, or a later one left the
game, until the player loaded the save of today. Now `own/index.cfg` keeps the flights of every standing that went out, no longer only of
those that were deleted (`OwnMirrorIndex.NoteFlights`; one that never went out is not noted, because it has to be shared again; the
dates stay as they were, because the number a date is known since changes when its standing gets another one).
Tests: `RaceSyncCopyOutTests.AnOlderStandingThatDoesNotRead_StillSaysWhatWasOut` and the two after it. Four more seeds were slips of the simulator's checks, not of
the game: 1765 of `LostDirectory`, 12694 and 20325 of `Meddled`, 60176 of `TwoPcsOneSeat`.

Not measured: what the write times of the own subfolder's listing cost on KSP's mono in a long race.

Sync now (`RaceSyncDriver.EndPauses`) ends the stop, and in a copy says that this is the save to go on with: `local.cfg` gets its
name. The line in Settings says both pauses (`RaceSettingsText.Waits`).

Owed: R1-26 (the Continue page's note for a copy); a green flight of its lane (MP-RACE8); ~~T-37~~ (`TwoMachineChangedFileTests`).

Gates: `RaceSyncHealTests`, `RaceMainThreadTransportTests.ThePort_SaysWhetherAFileIsRight_AndWritesOverOneOnlyWhenTold`,
`RaceSyncLoopbackTests.ATakenOrChangedFile_IsPutBackByItsPlayersGame_AndTheMarkGoes`, `RaceSyncSimulatorTests` (all shapes; what people changed
is no longer put back by hand), `harness/lib/test_harvest.py` (`saveFolder` leaves a harvested save).

---

## MP-WITNESS: a changed file in a rival's folder is noticed, marked and not used [BUILT 2026-12-23, branch `mp/r3e-19-witness`; multiplayer R3E-19, design 6.1, 7.15, edge cases 3, 7b, 7c; shown by MP-RACE-NOTES; no player-visible change outside a race save]

What: the import notes in `Parsek/Race/rivals/<short>/witness.cfg` the SHA-256 of every standing it took
(`RaceCore/WitnessLog.cs`, `RivalImport.Witness.cs`) and holds the shared folder against it. A changed file, two versions
of one number, a chain that does not connect and a newest standing that is gone leave the last good one in effect and mark
the player with `files-changed:<how>`. The refusal outlives the game, and ends when the file is right again. Each own
standing says in `SEEN` which standing of each rival its player had; what a rival's `SEEN` says otherwise is a disagreement.

Decided in it:

- **Nothing counts before three polls in a row found the same**, except a standing that contradicts one that was seen. For wrong
  bytes and the chain they are at least 45 seconds apart, however many scenes the player goes through. A folder that is
  missing or not listed is no evidence.
- **A later standing does not make up for a bad file it names too**: it is refused as well, until the file is right. One that gives the
  file another proof is not: then the proof was edited, not the file.
- **An older standing that is gone is "history incomplete"**: a log line, no mark.
- **Two standings that do not connect, neither seen before: neither is used**, the one before them is.
- **Who took a changed file while a receipt named another takes the real one** when it is back (`otherProof`). Who saw the
  real one is moved by no receipt.
- **No mark moves a point, and no reason accuses anybody.**
- **What a taken standing is worth is asked once in a visit of the save**, by a copy: at most four of a rival in a poll.

Log: `rival's standing refused: ... reason=`, `rival's standing withdrawn: ... file=... reason=`, `rival's mark cleared: ...`,
`rival's history is incomplete: ...`, `receipt disagrees: ...`, `rival's witness log not used: ...`, each once per game.

Known limits: an edit made during a visit after the check is noticed at the next load. In a race of two, a game that joined on a changed
file keeps it, unmarked, until the writer has shared once or twice more: nobody else has a receipt. A download that stops half way for
minutes, under the file's own name, marks its player until the rest is there.
In a race with an end date, a game that took an edited standing as its first sight of that number keeps the marks `two-versions` and
`chain` after the repair, beside the right newest standing: the walk goes on to the last standing before the end and finds the pair again.
That last one is then the edited one, so the final board of that game stays another one than everybody else's (found by T-37). It takes a
game whose first look falls between the edit and the repair, and nobody's receipt for that number: with one, the real standing is taken and
no mark is left, with an end date too (`TwoMachineChangedFileTests`, both cases).

Owed: ~~R3E-20 (the writer's game puts the file back)~~ (MP-SELF-HEAL; its `RequestProof` can spare the copies); R3E-21 (nothing is pruned from
`rivals/`); ~~T-37 (the changed-file scenario on the simulator)~~ (`TwoMachineChangedFileTests`); T-21 (windows to
arm the `witness` facet of `raceparse.py`, report-only today).

Gates: `RaceSyncWitnessTests`, `RaceSyncLoopbackTests`, `RaceSyncImportTests` (all faults, each read twice from the cache alone),
`RaceSyncSimulatorTests` (rule `accused`), `test_raceparse.WitnessFacetTests`.

---

## MP-IMPORT: the rivals' standings come into the save's race folder, and the race's messages are posted [BUILT 2026-12-23, branch `mp/r3e-18-import`; multiplayer R3E-18 and R3E-22, design 6.3, 7.3, 7.5, 7.6, 7.15; no player-visible change outside a race save]

What: after its own share the exchange goes through the other players' folders. For each it takes the
highest standing that is complete, copies it into `Parsek/Race/rivals/` and then the files it names, the
tree files first and then the newest flights (`[RaceSync] rival's standing applied: ...`, `rivals' files:
receiving done=... of=...`, `rival: player=... outcome=...`). `RaceSyncDriver.Post` is the race's one
place that puts a message on the screen (`[RaceSync] Message posted: ...`).

Decided in it:

- **A bad file costs its owner alone.** It is refused by its own reason, never gets a name in the cache, and
  the last good standing stays in effect. All 59 faults of `RaceFolderBuilder` have their row in
  `RaceSyncImportTests.Expected`.
- **A file has its name in the cache only with the SHA-256 its owner wrote down**, once it is on the disk.
  Each is proven again once in a game, after everything new and in the transport's 8 ms a frame, and a damaged
  one is copied again (`[RaceSync] kept file is damaged, it is copied again: file=...`).
- **A folder that goes away in the middle of a poll changes nothing:** each poll reads the cache first, so
  the index and the verdicts keep every rival, and `KeptPrevious` waits for a poll that got its answer.
- **A wrong file withdraws its standing after the same wrong bytes in three polls**; one that still
  changes is still arriving.
- **A game that just joined shares nothing before it has every rival's newest complete standing**
  (`first-import`). A half-sent one does not hold it, one kept online does until it is here, and a
  folder that cannot be read does for three polls.
- **The fifth player shares nothing** (`no-seat`) and is told once.
- **A look that an earlier joiner has is changed**, in `local.cfg` and in the next standing. A shared space
  center is only told, once nobody will move.
- **"N shared flights left the game" counts missions**, so a Re-Fly is none, also while its new files are not
  ready.

- **Nothing is taken in while `ImportHold` says no** (MP-SYNC-TICKS). An answer that comes then is dropped and
  asked for again; what was copied stays. A newcomer (`first-import`) and a fifth player (`no-seat`) wait for the
  import themselves, so their own flights do not hold it.
- **The board and the race's news come after the import**, once per look at the folder (`RaceSync.ImportSome`): a
  board from before it could call a first new that a rival had taken by then. In between it stands on the cache.

A withdrawal outlives the visit of the save, and a changed file marks its player, since MP-WITNESS.

Owed: ~~R3E-21 (nothing is pruned from `rivals/`, part files included)~~ (MP-RIVAL-CLEANUP); R4-09 (a reader of the
driver's last `SyncResult`, "receiving n of m"); R6-06 (the
milestones of a newer-format standing); with MP-RIVAL-STORE, whoever shows a verdict cleans its names or
takes `RivalCache.ReadVerdicts`.

Gates: `RaceSyncImportTests`, `RivalFileTests`, `RaceFolderBuilderTests`, `RaceMainThreadTransportTests`.

---

## MP-COPY-OUT: a player's standings go to the shared folder [BUILT 2026-12-23, branch `mp/r3e-16-copy-out`; multiplayer R3E-16, design 6.3, 7.5, 15.3, 15.9; no player-visible change: only a race save with a shared folder set touches one]

What: `IRaceTransport` is the way between the shared folder and the save's race directory while a game is
played, and `RaceMainThreadTransport` does it on the main thread, 8 ms a frame and 50 ms a poll for files
a sync program keeps online. `RaceSync.CopyOut` sends each own standing, the oldest first, after every
file it names (`[RaceSync] copied out seq=...`, `shared folder: state=...`).

Decided in it:

- **Nothing in the shared folder is ever written over, and a copy is there whole or not at all.** It is written to a
  `.parsek-part` file, checked against its proof (without one, against the hash in its name), flushed and
  then renamed.
- **What is out is read from the folder at every tick**, with a mark in the own index to spare the comparing. So a
  copy that is cut off anywhere goes on from what is there.
- **A new standing is held** while the folder has a higher number of this player than the own mirror
  (`shared-newer:`), and while an older save is only looked at (`withdrawal`, MP-SYNC-TICKS). The own mirror
  does not get it either. Only one written while the folder was away can have a number that is taken.
- **Another race's folder, and one that says nothing of the race or of this player, gets nothing.** An unplugged
  drive is `offline`, one WARN, and is never made anew as an empty folder, also when it goes away in the
  middle of a copy.
- **A file kept online is opened in the fourth poll that finds it so** (one a minute, and one at each scene
  start), counted over scenes: a scene that ends drops the requests and not the count.
- **No file of the shared folder is open during a flight:** every scene request stops the exchange.
- The setup keeps its own port (`IRaceSharedFolder`); the plan had folded the two.

Owed: ~~R3E-29 (the end of `shared-newer:`
for a save that lost its history)~~ (MP-OWN-HISTORY); ~~R3E-20 (`conflict:`, a second
computer, a file that was changed there while its name stayed)~~ (MP-SELF-HEAL); R4-09 (the status text); S8a (whether KSP's mono passes the
"always keep on this device" bit to Windows, and which programs obey it).

Gates: `RaceSyncCopyOutTests`, `RaceMainThreadTransportTests`,
`RaceExportSourceTests.ASave_GoesOutToTheSharedFolder_ThroughTheHost`.

---

## MP-OWN-HISTORY: a save that lost its race folder gets the player's own history back [BUILT 2026-12-23, branch `mp/r3e-21-keep-prune`; multiplayer R3E-29, design 7.2]

What: a player moves the save to a new PC without `Parsek/Race/`, deletes it, or goes back to an older backup. Before
anything is shared, their own standings come back from the shared folder, with the flights' files and the race file.
Without them every date would look as if it had been reached that day. While the folder is away nothing is
exported (`own-history`), and while a new PC's sync program still brings the files too, for three days at most: the save
itself remembers how many standings were in the shared folder (`SHARED` in the race scenario node), and an older
save learns it from the folder.

Left: a player whose files are gone from the shared folder too begins anew after these three days, with new dates: nobody has the old ones. Another PC on
the same save is MP-SELF-HEAL's.

Gates: `RaceSyncRebuildTests`; the simulator's `LostDirectory` runs have to agree at rest like any other.

---

## MP-RIVAL-CLEANUP: old files of the rivals do not pile up in the save [BUILT 2026-12-23, branch `mp/r6-07-final-board`; multiplayer R3E-21, design 6.3, 7.6; no player-visible change]

What: the save's copy of a rival's shares keeps what the rival's own shared folder keeps: the last 20, every one that a
date was first shared in, the one that counts at the race's end, and the flights' files of the 3 newest and of that
one. The rest is deleted once per look at the shared folder, never in a flight, at most 100 files at a time.
Nothing of a rival goes while one of the shares that decide cannot be read. The board gets the older shares
with it, which "no retakes" and the final board read. A PC that never had them fetches them.

A share that got here as the scene or the game ended was never judged, and nothing asked for it again: it stayed in
`rivals/<id>/incoming/` for good. It goes at the next look now (2026-12-23, branch `mp/r3e-21-incoming`).

Log: `[RaceSync] rival's old files deleted: player=.. standings=N others=M first=..`, `rival's stray copy deleted: player=.. file=..`.

Gates: `RaceSyncImportTests`, `SameFilesSameBoardPropertyTests`; the simulator's `LongRace` runs, in which weeks pass, look for old files on every PC.

---

## MP-TWO-MACHINES: several simulated PCs exchange a race in the tests [BUILT 2026-12-23, branch `mp/t-18-two-machines`; multiplayer T-18, design 6.3, 7.5, 7.6; no player-visible change: tests, and one repair in the export of a race save]

What: `RaceSim.Run(shape, seed)` plays one race on two to four PCs over a synced folder in memory, with the real
`RaceSyncDriver` on each: delay, wrong order, half files, files kept online, no connection, a folder that is
away, a full disk, a game killed at any write, older saves, wrong clocks, people who change files. The rules
of the exchange are asked after every frame, and at rest all PCs have to agree. The number in a failure
repeats the run.

Repaired in it: with the file of the newest own standing damaged, `RaceSync.Export` compared with an older one.
A standing that had not gone out was never said again, and a flight taken back since stayed with the
rivals, both under `state=UpToDate`. Now the digest in `local.cfg` stands in for the damaged file, and one
that never went out is written again under the next number. What that could take from the rivals: `own-newest:` in
MP-SYNC-TICKS.

~~Found and left: a save that keeps `local.cfg` and loses `own/` before its first standing went out says
`nothing new` and `UpToDate`, though the shared folder has nothing of the player, until his next change.~~
Fixed in MP-OWN-HISTORY.

Since MP-WITNESS `RaceSim.Rival` answers with the import's own verdict.

Owed: ~~R3E-20 (one seat on two PCs)~~ (MP-SELF-HEAL).

Gates: `RaceSyncSimulatorTests` (with nine planted defects that the rules have to find; since 2026-12-24
also "receiving n of m" and no import while an own flight is not out), `FakeSyncedStoreTests`,
`RaceSyncCopyOutTests.ADamagedNewestStanding_IsSaidAgain_OnlyWhenItNeverWentOut`.

---

## MP-STANDING-EXPORT: a player's flights are written as a standing beside the save [BUILT 2026-12-22, branch `mp/r3e-04-write-standing`; multiplayer R3E-04 and R3E-28, design 6.1, 6.3, 6.5, 7.5; no player-visible change: only a race save writes, into its own `Parsek/Race/own/`; what leaves the PC is MP-COPY-OUT]

What: `RaceSync.Run` is one run of the exchange. Its export stage writes the shared files of new
flights, then the tree files with their `PROOFS`, then the standing that names them.
`StandingCodec.Write` makes the text and its last line, which proves the rest. `RaceSyncDriver` runs it when a
scene's load is over and derives about 2 ms a frame (`[RaceSync] exported seq=...`, `nothing new`,
`not shared: reason=...`).

Decided in it:

- **A standing never names a file that is not there.** A flight has names only while the own index knows
  its files, the index only knows files the folder lists, and a file enters it after its write. A game that
  ends anywhere leaves files the next export uses.
- **What was shared last is read from the newest own standing**, and from `local.cfg` only when that file is
  gone or damaged.
- **A mission that was shared and is not ready is never left out**, or rivals would read it as
  withdrawn: MP-SHARED-STAYS.
- **A mission that waits for its merge is `not-merged`.** Flown on, or quickloaded into, it takes its committed
  flights out of the effective ones until the merge. What is exported in flight: MP-SYNC-TICKS.
- **The stamp is when the newest change was first seen**, never before the standing it repeats, unless that one is
  ahead of the clock. More than 5 minutes ahead of it, a standing with the note `clock-set-right` follows.
- **A failure that lies in a file's bytes is final** for those bytes; a file that was missing, held or
  could not be written is tried again at the next poll. Each is a WARN once.

Owed: R3E-21 (a `.tmp` file that a crash leaves stays; every own standing is read in one frame at each scene load,
about 2 s for 150 large ones; a `local.cfg` lost between the two renames of a fallback swap is not put back
from its `.bak`, see `FileIOUtils.SweepStaleSafeWriteTemp`).

Gates: `RaceSyncExportTests`, `StandingCodecRoundTripTests`, `OwnMirrorIndexTests`, `StandingDigestTests`,
`RaceExportSourceTests`, `FormatGoldenRaceExchangeTests` (golden `v5`).

---

## MP-SHARED-STAYS: a flight that cannot be read stays as it was last shared [BUILT 2026-12-23, branch `mp/r3e-27-carry-shared`; multiplayer R3E-27, design 6.3, 7.5; no player-visible change: race saves only, and nothing leaves the PC until R3E-16]

What: a mission that is not ready and that the newest own standing lists goes into the next standing with
its rows as they were (`RaceSync.Carry.cs`), whatever the reason: a file that is locked, missing or damaged
for good, a mission that waits for the next save or for its merge. The other flights are shared as usual.
Before, one such file stopped all sharing (`[RaceSync] carried trees=N reasons=...`).

Decided in it:

- **Only the own model says that a flight is gone**, never the state of a file. A held mission names the
  flights that are left (`PublicTreeNotReady.FlightIds`), so one that a merged Re-Fly replaced or that an older
  save does not have leaves although another file of its mission is damaged. A mission that waits for its
  merge cannot tell, and is carried whole.
- **A carry is no change**: it dates nothing, and a state that is carried whole is not written again.
- **A standing still never names a file that is not there.** The files of the last share are checked, name and
  bytes, before they are named again; a missing or damaged one holds the export
  (`shared-tree:<reason>:<file>:<fault>`).
- An open Re-Fly holds the whole export, as before.

A file of the own mirror that is gone comes back from the shared folder at the next load (MP-OWN-HISTORY). One that is damaged
does not: it and an unreadable mission together stop this player's sharing.

Owed: R3E-11 and R3E-14 (their blocks' rows of a carried
flight).

A save made while a mission is flown on holds that mission twice, and a load that cannot read an older file drops
the flight from the committed copy alone (`ParsekScenario.ResolveUnreadableSidecarSetAside`). While the other
copy keeps it for the merge, which reads the file again, the mission is `not-merged` and carried whole
(`EffectiveState.HasFlightKeptForMerge`), also after a save in flight (MP-SYNC-TICKS). Before, one standing withdrew the flight and a later one added it
back with a new date.

Known limit: a flight that both copies drop leaves the race although nobody discarded it. That is one whose file is
still damaged at the merge, and at the load the mission's first flight or the one that was being flown
(`ParsekScenario.ShouldKeepUnreadableRecordingOnRestore`). The save has lost it too.

Gates: `RaceSyncExportTests` (`RaceSyncExportTests.Carry.cs`), `RaceExportSourceTests` (a locked, a damaged and
a missing trajectory file, from the load to the race's files, and one lost from the committed copy alone).

---

## CS-LADDER-CHAIN-PINS: a campaign-chained replay of the scripted career cannot yet fly CS-0 to CS-7 unbroken [FILED 2026-11-16 by multiplayer T-49 (the campaign chain runner, branch `mp/t-49-campaign-chain-runner`), by reading the CS specs against the ladder `harness/campaigns/cs-career.toml`. OPEN; harness, no product change; low (the committed fixtures still fly every lane alone)]

`tools/campaign_runner.py` stages each CS lane from the previous lane's fresh save instead of its
committed fixture. Three gaps keep a full replay from chaining every edge:

- CS-0 -> CS-3 and CS-3 -> CS-3b are declared `handover = "fixture"`. A genuine New Game offers
  random contract GUIDs, and CS-3 accepts FIRSTLAUNCH and SCIENCE by the GUIDs of the committed
  `cs-career-new`; CS-3b accepts the RT-10 PartTest by a GUID stock offered during CS-3's own
  committed flight and hires Verhat Kerman, an applicant added to `cs-career-contracts` by hand.
  Fix: T-58's accept-by-type selector, plus an applicant seed step; then drop the two fixture
  edges from the ladder.
- Past CS-6 the pins were read off the committed host: CS-6b pins `recordings.count` to exactly
  21 (CS-6 allows 20-22) and its advRocketry `observedAfter=science=5.5`, while CS-6 pins no
  science, so a chained CS-6 that recorded 20 or 22, or earned other science, reds CS-6b. CS-6c
  (33-35) and CS-7 (49-55) are windows that a chained run is likely to meet. Fix: widen CS-6b's
  count to CS-6's window and regex its science value, or pin CS-6's science.
- Verified by the PC replay of 2026-11-16 (`cs-replay-1`, CS-3 to CS-4b on stock-tree, 4 of 4
  stages green on attempt 1): CS-4b's `observedAfter` science values (27.5, 9.5) held when CS-4b
  was staged from a re-flown CS-4, which was itself staged from CS-3b's save. That replay's
  harvest asked for a `"cs-career-ts1" = ["Jumping Flea"]` row in
  `harness/fixtures/shared-ships.toml`; it was not added, and whether a chained stage needs it
  is open.
- The same runner under a copy lease (`run --lease`, multiplayer T-60): `cs-lease-1`, CS-4 to CS-4b,
  both stages green on 2026-12-22. Left from its review, all small: a second leased campaign in one
  worktree writes its run folder before it refuses; a retry after a lost lease is recorded INVALID;
  `resume --lease` marks the plan as leased for good; a campaign resumed after a new provision can
  span two DLLs without saying so.

Done 2026-11-16 on the same branch: CS-4b's and CS-6b's `GuidDiffers` lines no longer pin the
committed predecessor's own Flea guid and UT (they are regexed), so a chained CS-4b / CS-6b can
pass.

---

## LEFTOVERS-OF-FINISHED-ENTRIES-2026-12-26: the small cases that finished entries left behind [FILED 2026-12-26 from the todo tidy; each entry's full text is in `done/todo-and-known-bugs-v14.md` under its id; ghosts, map, mission loops, supply routes, low]

None of these was reported by the owner. Most were found by made-up flights or by reading the code. A line that is taken up gets its own entry.

**Replayed ships and the watch**

- REWATCH-SWITCH-TO-COASTING-PROBE-FAILS: a ship switch in a rewatch that fails for another reason comes back with the default view, not the player's (`NoteViewForLostWatch`).
- PROBE-JUMPS-300M-FROM-ITS-STAGE: a re-aimed loop launch is not joined at the separation; a real ship can appear up to a few hundred metres from its ghost far out round the Sun; one probe's first sample stands 229 m aside for one frame. Found by review, seen in no recording: a place query over a hole that a coast bridge spans, and a ship recorded beside one that was on rails.
- REMOVED-SEPARATOR-EXPLODES-IN-REPLAY: the ship the player flies, when a mod removes it whole.
- CHAIN-PAUSE-COAST-ON-A-DROPPED-PREDICTION: a pause that crosses into another sphere of influence is coasted on one orbit, so the ghost steps at the start of its next piece.
- SHIPS-BLINK-AT-DOCK-SEAM: a mission relaunched before it is over still shows the short gap; between two pieces a short pause apart the old ghost can step back for a frame or two. No case seen.
- SHIP-GONE-IN-A-CHAIN-PAUSE: on the ground or in the air a pause over 5 s still hides an unwatched ship that is not looped.
- GHOST-STANDS-STILL-AT-A-SECTION-END: a recording's own last section holds its last sample to its end (1 to 3 s in about 40 fixture recordings), and a stretch of 8 s or more without samples before an orbit is held (one old debris recording, 22 s).
- LOOP-SHIP-HIDDEN-BETWEEN-TWO-RECORDINGS, to be shown to the owner one by one: a ship docked with no recorded place beside the station; the short moments at a dock, undock or EVA on the map, at the Space Center and for the further ships; the mother ship during a landing that waits for its ground.
- Not flown: a hull camera inside the far watch of a current flight and one that zooms (HULLCAM-CAMERAS-IN-WATCH); the Trajectories mod in a far watch from a flight, and one of its keys pressed in a watch (TRAJECTORIES-OFF-IN-WATCH).
- FRAME-COST-MANY-RECORDINGS: 11 ms spent once in `endSpawn` in the owner's career; the cause is likely, not proven.

**Map**

- MAP-KEEPS-THE-OLD-ORBIT-AFTER-A-JUMP: a coast at the end of a recording that is reached from a flown path shows no line, only the icon.
- GHOST-ICON-WRONG-CLOCK-WHEN-PLACED-AGAIN: a ghost the Director does not seed in that frame is still driven at loop time, off by the body's rotation.
- LOOP-MAP-MARKER-OFF-BESIDE-A-STATION: beside a station the map draws the recorded place and flight the live one: 48 m, 7.8 km and 11 km apart on the three recorded flights.

**Loops and routes, near home**

- LOOP-HOME-TO-A-DEPOT-NOT-AIMED: from the ground to two stations of the planet and home, the way down keeps whole periods.
- LOOP-BACK-TO-THE-SAME-STATION: a route that ends at the second dock can stop drawing its ship 12 to 16 s early, 165 to 316 m short of the station.
- LOOP-DOCK-WITH-OWN-STATION-NOT-LINED-UP: a late ship is hidden for its last seconds (28 s on one made-up flight), and until the dock the station's recorded piece is drawn beside the live one (up to 11 km on `depot-route-recorded`).
- LOOP-DOCK-AT-A-BASE-UNTIMES-THE-FLIGHT: a route from a station round Minmus to a Mun base steps by 12.7 of the Mun's spheres.
- TWO-STATION-LAPS-BESIDE-A-LANDER: a loop from a station that lands on the way to another station is not timed (`station-not-usable`).
- ROUTE-ENDS-BEFORE-ITS-DOCK: a looped mission with one station still takes the timing error to both sides.
- MOON-TO-PLANET-STATION-ONCE-A-LAP: a flight from a moon to such a station and back (Minmus base, every 50 days) needs the same tie at both ends (`MoonRoundTrip`).
- STATIONS-OF-TWO-MOONS-SELDOM: every 42 days on average; about 5 to 9 with the circling the owner decided (at most 2% fuel, rules file section 7), not built.
- EVE-TO-GILLY-BASE-SELDOM: a flight from a tilted low orbit to a station round a moon does not use the wait yet (every 54 hours, 48 with it).

**Loops and routes, between planets**

- LOOP-WINDOWS-FLY-THEIR-OWN-PATH: a start on a moon or at a station, a burn or stop round the Sun, a landing timed from a parking orbit, and a flight against the planets or over one lap keep the recorded time at the average window. A long trip that starts again soon after it ends can cost far more than the recorded one (home from Lint Mikey: 2.55 times). A stage left round the Sun stands still while a longer flight holds the clock. How laps are cut before a landing depends on the day of the first arrival (`DestinationLoiterTrim`).
- LOOP-WINDOW-PATH-ARRIVAL-SIDE: a window with no path from the right side still steps (one of the first six from Edas).
- LOOP-MOHO-LANDING-FROM-THE-WRONG-SIDE: not for a landing with a burn round the Sun on the way or a start at a station or moon. 8 of 21 launches of the recorded Moho flight still jump, by the owner's limits. For the owner: a corrected window costs more fuel than the cheapest one, up to G7's limit.
- LOOP-TILTED-STATION-THEN-GROUND: its list "Left as it is".
- LOOP-STATION-THEN-ITS-MOON: a station tilted by more than 2 degrees or stretched by more than 2%, two moons, a moon passed before the dock, the ground of a moon that turns by itself, a flight that also touches the planet's air or ground; with a second station round the moon, a landing there as well or a third station.
- LOOP-TWO-STATIONS-THERE: a tilted or stretched station of the two, two on one orbit, a flight that comes back to the first or comes down to the planet's ground.
- LOOP-PROBES-LET-GO-ON-THE-WAY-MISS-THEIR-MOONS, as recorded with one log line each: ships that part round the Sun and dock again, a ship let go where the first ship does not go, a supply route with several such ships. A pass of a moon after which the ship leaves for the Sun is not aimed at that moon.
- LOOP-CUTS-A-LANDING-BESIDE-ITS-MOTHER-SHIP: a ship left in orbit that is never met again steps along its orbit where laps are left out.
- LEFT-BEHIND-SHIPS-MOVE-AT-A-LAP-CUT: a ship left with no orbit round the launch planet (a probe at the Mun); points recorded between two pieces of one orbit after a cut; loops that are not aimed anew; a loop clock that stands stops every ship; a stage whose predicted fall spans a whole cut.
- LOOP-FIRST-LAUNCH-TO-A-DUNA-STATION: Bop base to Duna station waits 18 minutes at Duna's edge on its first launch and comes in at 90 degrees. KSC to Tal station steps by 0.14 to 0.52 radii at Wal's edge on 11 of 12 launches, and launches 5 and 6 jump by one radius as they leave Kerbin.
- LOOP-ONE-LAUNCH-LEAVES-UNTURNED: one launch from the Bop base comes in at Dres at 101 degrees; the owner's rule of 2026-12-23 allows it.
- LOOP-STATION-ROUND-A-MOON-LEAVES-UNTURNED: a station tilted by more than about 30 degrees turns sharply at the moon's edge on some launches; a level station far out round a moon still jumps on some; after a small push of a tilted station the ship under way steps once by up to 6 km; a station round a moon of a moon (Tal) keeps its older timing.
- LOOP-THERE-AND-BACK-TO-A-FAR-MOONS-STATION-JUMPS: a Gilly base and home jumps on 3 of the first 12 launches; a moon's station together with another station or a landing at the same planet or its moons is as recorded (`a-station-and-more-in-one-piece`).
- LOOP-LAUNCH-FROM-A-SLOW-PLANET: a stop at a station or moon of that planet, a dropped stage whose orbit cannot turn with the ship, and a slow planet other than Moho in a recorded flight.
- ROUTE-ARRIVAL-LEFT-OUT-LAPS: on a transfer window route the shown arrival does not count a lap cut from the parking orbit or a wait at the target's edge.
- ROUTE-COUNTDOWN-IGNORES-EARLY-LAUNCH: a save loaded in the hours between an early launch and its nominal time, with the route turned into a ladder before its first tick; no committed route changes that way.

**Recordings nobody has flown yet, so no lane covers the fix in the game**

- ROUTE-GROUND-SECOND-STATION-NOT-TIMED: from the pad to a station at about 150 km, dock, give something, stay docked for more than one lap (about 40 minutes), undock, dock at a second station 100 km or more higher and give something. The lane is then a copy of LSD-18.
- ROUTE-GROUND-PAUSE-PER-DOCK: the same two ships docking twice on the ground at one stop (the archived text has the lane's steps).
- LOOP-EXTRA-LAPS-MOVE-A-LATER-LANDING: launch, dock, undock, at least one orbit on rails and a landing at home, as a supply route.
- ROUTE-STATION-FLOWN-IN-THE-RECORDING-READS-MOVED: a real push of the docked pair during the recorded flight.

**The unit tests**

- TEST-SUITE-SLOW-LOOP-TABLES: the aim at a moon (`MoonBends.TryRead`) is worked out several times for one loop unit, a third of the time of `LoopTimingHandOverTests` and `ReaimMoonLaunchTests`. Finished after this list was made.
