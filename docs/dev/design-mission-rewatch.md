# Parsek Mission Rewatch - Design Document

*Design specification for Mission Rewatch mode: from the Space Center, watch a committed mission again from its launch, in watch-only mode, then come back to exactly where you were.*

*Parsek is a KSP1 mod for time-rewind mission recording. Players fly missions, commit recordings to a timeline, rewind to earlier points, and see previously recorded missions play back as ghost vessels alongside new ones. This document is step 5 of the far-watch plan and designs Mission Rewatch, built bottom up in three steps (8).*

**Status:** DESIGN rev 4; step 1 (the loop) BUILT 2026-12-01 on branch `rewatch-step1`, lane MRW-1 first flown green on `698570a02` (`2026-12-01_1159` PASS), re-flown green on the save-safety fixes of 11.12-11.14 (`2026-12-01_1312` PASS on edd297fe3); see 11 for what was built differently. Rev 4 replaces revs 1-3 (a throwaway all-ghost world built from today's save), which the owner rejected on 2026-12-01 01:45Z ("i don't like this design for rewatch as an alternate universe in which everything is a ghost; especially if ghosts go missing after real vessels are spawned"). Rev 4 follows the owner's own model of 2026-12-01 10:23Z and his answers that morning (9).
**Authority:** the owner's model and answers of 2026-12-01 (9), then the far-watch rulings that still apply (`docs/dev/design-far-watch.md` section 15). This note changes no ruling.
**Out of scope:** starting at a Profile row; rewatch from flight or the Tracking Station; multiplayer; modded installs.
**Related docs:** `docs/dev/design-far-watch.md` (the camera drone and far watch), `docs/parsek-rewind-to-separation-design.md` and `Rewind/RewindLauncher.cs` (Rewind-to-Launch), `docs/dev/design-load-restores-the-save.md` (load kinds).
**Evidence base:** Parsek `origin/main` at `324250522`; KSP 1.12.5 `Assembly-CSharp` decompiled. The two clean reviews of rev 1 (save safety; rules and far-watch integration) still inform sections 5 and 6.

---

## 1. The idea in one paragraph

Rewatch is a Rewind-to-Launch that lands in flight in watch-only mode, then comes back. Parsek already has everything for the middle part: Rewind-to-Launch loads the mission's own launch save (taken on the pad, with every real ship of that time), removes only the mission's own vessel so it replays as a ghost, and from there every committed recording plays as a ghost and spawns its real craft as normal Parsek does. Rewatch adds three things around it: a copy of the save taken when the player presses Rewatch (the return point), an invisible camera drone that is the flown vessel so far watch can follow the mission from the first moment, and a way back that puts the copy back and loads it fresh into the Space Center.

---

## 2. What the player sees (owner, 2026-12-01)

| Situation | What happens |
|---|---|
| Missions window at the Space Center | Each mission's Watch button reads **Rewatch**. Greyed with Rewind-to-Launch's own reason when the mission has no launch save (deleted, or recorded before launch saves existed), and while a Re-Fly or a merge is unfinished or a flight waits for Merge or Discard. |
| In flight or in the Tracking Station | No Rewatch. (The in-flight Missions button stays the live Watch of far watch.) |
| Press Rewatch | A confirm dialog first (owner, 2026-12-01 16:48Z: a rewatch takes time to load and set up, and the confirm keeps a misclick from starting one): "Confirm: Rewatch Mission", "Rewatch "<mission>" from its launch? The game saves now, loads the launch and plays the mission back as a ghost. Leaving brings you back to current time with your save as it is now." (the owner's wording, 16:52Z), buttons Rewatch and Cancel. Cancel does nothing. |
| Confirm Rewatch | Your save is copied. Loading screen: the mission's launch save, as Rewind-to-Launch loads it, then a flight scene 10 seconds before liftoff with the camera on the mission's launch vehicle standing on the pad, like a countdown (owner, 2026-12-01 10:29Z: the root's ghost is drawn at its first recorded point for those 10 s, then plays from its start). Far watch is on from the start: there is no ship of yours, so there is no near watch and nothing to hand back to. |
| What is in the world | Exactly what Rewind-to-Launch gives: the real ships of that moment, every committed recording playing as a ghost at its time and spawning its real craft when it ends, flags, everything Parsek normally does. |
| What you can watch | Only this mission's vessels. W steps to the next vessel of the mission that is flying, in the order the Missions window lists them; debris is skipped. The W buttons and the map's Watch reach only this mission's vessels. |
| What you cannot do | Switch to any vessel: not by `[` `]`, not from the map (Switch To, Focus-and-fly), not by an alarm's Jump, not to a spawned real craft. No quicksave or quickload. Parsek's Rewind, Fast-forward, Re-Fly, Warp to and Real Spawn Control are greyed, "Not available while rewatching". |
| Leaving | `[` `]`, the mission's W* button in the Missions window, or any pause-menu exit. Loading screen, then the Space Center at the moment you pressed Rewatch, your save exactly as it was. Nothing that happened during the rewatch is kept. |
| The mission ends | When the mission's last recording ends, warp drops to 1x, the camera holds the final scene for 10 seconds, then the rewatch leaves by itself (owner, 2026-12-01). |
| Quit from the pause menu | The save copy is put back and the game closes. |
| The game crashes mid-rewatch | The next start puts the save copy back before any save can be loaded. |

---

## 3. Worked example

Career `c1` at UT 2,000,000, the player at the Space Center. Mission "Mun Express", root recording A launched at UT 1,200,000 from the pad, launch save `parsek_rw_A`. A station "Kerbin Hub" was a real ship in orbit at UT 1,200,000.

```
UT 2,000,000 (KSC)  Missions window: Mun Express [Rewatch]. Click.
  1. Gates pass (Rewind-to-Launch's CanRewind on A, no Re-Fly / journal / pending tree).
  2. Return point: SaveGame("persistent") (stock's refreshing overload), copy saves/c1/
     (except Backup/ contents) to GameData/Parsek/PluginData/Rewatch/c1/, marker Ready.
  3. RewindLauncher.InitiateRewind(A), unchanged: launch save loaded, A's vessel
     stripped, UT wound back by the lead time, persistent written, Space Center.
  4. At the Space Center of the rewound world (session phase Entering): the drone is
     added to the game's flight state on a parked orbit of Kerbin and focused:
     FlightDriver.StartAndFocusVessel -> loading screen -> flight.
  5. Flight ready: far watch adopts the drone with no ship; pre-start hold at A's
     first point. Kerbin Hub is a real ship in orbit; other ghosts fly as usual.
UT 1,200,000  A's ghost on the pad; the drone follows it.
...           W steps between A and its controlled child B; [ ] would leave.
UT 1,450,000  A's last piece lands: warp 1x, 10 s on the final scene.
+10 s         Leave(MissionEnded): put the copy back file by file
              ([Rewatch] Return restore folder=c1 restored=7 deleted=3 unchanged=402),
              marker Restored, cold reset -> Space Center.
UT 2,000,000 (KSC)  Cold load of the restored save. Everything as before the click.
```

`restored` is not zero here, unlike rev 3: the rewind and the flight start write the save on purpose, and putting it back is the design.

---

## 4. States

```
  Idle -> Preparing -> Rewinding -> Entering -> Watching -> Ending (10 s) -> Restoring -> Returning -> Idle
                |           |            |           |                         ^
                +-----------+------------+-----------+--- leave / abort -------+
```

- `Preparing` (KSC): gates, entry save, copy, marker. A failure returns to Idle with one screen message; the partial copy and marker are deleted.
- `Rewinding`: `RewindLauncher.InitiateRewind(root)` running; ends at the rewound Space Center's ready event. A failed rewind (it returns false) goes straight to `Restoring`.
- `Entering`: drone added and focused, flight loading; ends at flight ready with the drone adopted. Watchdog: not in FLIGHT with the drone adopted within 60 s of real time, or a scene other than FLIGHT loads -> `Restoring`.
- `Watching`: far watch on the mission. `Ending`: the 10 s end hold.
- `Restoring`: put the copy back (6.2). `Returning`: the cold load into the Space Center; ends when its OnLoad starts.

`RewatchSession` (new, module Controllers) owns the state; it survives scene changes as a static with lifetime `load-transition` and is never written into any save. Every state change logs one `[Rewatch]` line (7).

---

## 5. Entry

### 5.1 Gates (pure `RewatchDecisions.EvaluateEntry`)

Scene is SPACECENTER; the mission's root recording passes `RewindLauncher.CanRewind` (launch save present, its reasons reused); no Re-Fly session marker, no unfinished merge journal (`RewindLauncher.IsMergeJournalUnfinished`), no pending tree; no rewatch marker present for this save folder; free disk at least 2x the folder size + 200 MB. The button's hover shows the first failing reason.

### 5.2 Return point (`RewatchReturnPoint`)

1. Stub marker `GameData/Parsek/PluginData/Rewatch/<folder>/rewatch-marker.cfg`: `phase = Copying`, `saveFolder`, `processSessionId`, `startedUtc`.
2. `GamePersistence.SaveGame("persistent", folder, SaveMode.OVERWRITE)`: the string overload, which runs `Game.Updated()` first, so every scenario module's OnSave runs and the file holds the current state (the `Game` overload would write stale scenario nodes; review finding of rev 1).
3. Copy the save folder into `.../Rewatch/<folder>/copy/`, every file except the contents of `Backup/` (whose names are listed only).
4. Marker `phase = Ready` with a per-file digest list (path, size, SHA-1).

`PluginData` is not scanned by KSP's GameDatabase and is not under `saves/`, so the copy never shows in the Load menu. A career save measured 30 to 45 MB.

### 5.3 Rewind, then flight

The rewind is `RewindLauncher.InitiateRewind(root)` with no change to its body: the launch save, the owner strip, the lead-time windback, the rewind OnLoad (`PlainRewind`), the persistent write, the Space Center. `RewatchSession` waits for that Space Center to be ready, then:
- builds the drone ProtoVessel through a pure `CameraDrone.BuildDroneVesselNode(body, orbit, ut)` split out of `CameraDrone.TryBuild` (same flags and discovery node), parked on a circular orbit of the launch body clear of atmosphere and terrain;
- adds it to `HighLogic.CurrentGame.flightState`, sets the drone identity (`CameraDroneIdentity.SetDrone`), and calls `FlightDriver.StartAndFocusVessel(game, droneIndex)`; FLIGHT is the one scene start that does not re-read `persistent.sfs`;
- registers that call site in `LoadReconcilePolicy.KnownLoadInitiators` (and `LoadReconcileWiringGateTests`' pattern).

The flight start's OnLoad is an ordinary in-session load. `CameraDroneIdentity.ClearOnLoad` runs on every OnLoad, so the session re-sets the drone identity in that OnLoad right after the clear (OnLoad runs before stock loads the vessels, `Game.Load` ~1933), and the flight-ready leftover-drone check skips the session's drone.

### 5.4 Far watch on the drone

New far-watch entry `FarWatchController.AdoptRewatchDrone(rootIndex)` with a new transition `Idle -> Following` (trigger `RewatchAdopt`): `ship = null`, no hand-over out, the input lock set, the staging stack hidden. Before the root's start the drone holds at the root's first point, where the root's ghost is drawn (the countdown, as built: the flight starts at the root's start minus 10 s and the engine draws the held root at its first point, 11), and the watch-mode entry retries every frame (the direct far start's one-shot failure path ends the watch, `FarWatchController.cs:759-763`, so it is not used). With `rewatch` set, every ship path is off and every "end the watch" path goes to `RewatchSession.Leave` instead of the hand-back: the admission and return checks, the 190 km takeover and 150 km hand-back, `BeginHandoverBack`, `ResolveAbort`, the near-watch hand-back decision (`FarWatchDecisions.DecideWatchRequest` gets a rewatch cell: always follow), the end-spawn switch (a spawned real craft does not take the camera). `FarWatchPlayerVessel.Resolve` returns null while a drone exists with no ship (today it returns the drone), and its callers are checked for null (`scripts/arch/far_watch_sites.toml` updated with them).

---

## 6. Leaving

### 6.1 Triggers

`RewatchSession.Leave(reason)`, reasons PlayerStop, MissionButton, PauseMenuExit, MissionEnded, Quit, Aborted, Seam:
- `[` `]` in rewatch call Leave (they never switch vessels).
- The rewatched mission's Missions button reads W* and calls Leave.
- Pause menu: Space Center, Tracking Station, Revert, Main Menu call Leave (Main Menu then goes to the main menu after the restore); Save and Load greyed; Quit restores and quits (no return load).
- The far watch's abort paths, and the Entering watchdog, call Leave(Aborted).
- The end: when no mission recording, debris included, is still flying and none starts later, set warp to 1x, hold 10 s of real time, Leave(MissionEnded).

### 6.2 Restore (pure `RewatchRestorePlan.Compute`, I/O `RewatchReturnPoint.Restore`)

Marker `phase = Restoring`; list the save folder; copy back every marker file that is missing or differs (size or SHA-1); delete every file not in the marker (a listed `Backup/` file that is gone is a Warn only); re-digest; marker `phase = Restored`; delete the copy, then the marker. Log `[Rewatch] Return restore folder=<f> restored=<n> deleted=<m> unchanged=<k> verified=<bool>`. A leftover marker in phase Restored, or a copy with no marker, is only swept, never restored.

### 6.3 Cold return

One helper `RewatchSession.ArmColdReturn()` sets what the main-menu transition sets (`initialLoadDone = false`, `lastSaveFolder = null` and the clears in `OnMainMenuTransition`) with cold reason `rewatch-return`, then `HighLogic.LoadScene(SPACECENTER)` through `SceneExitInterceptor`'s bypass token, so the flight-exit handling (merge flow, persistent write) does not run on the rewatch flight. `SpaceCenterMain.Start` reads the restored `persistent.sfs` from disk and its OnLoad is Cold, so every Parsek store is rebuilt from the restored files. `[Rewatch] Returned scene=SPACECENTER coldReason=rewatch-return`.

### 6.4 Crash and quit recovery

`RewatchRecoveryAddon` (`KSPAddon(Startup.MainMenu)`, all work synchronous in `Awake`, before any save can load): a marker in phase Ready or Restoring whose `processSessionId` is not this process's is an unfinished rewatch; if the folder is still the visit's (every file that differs from the digests, or is not in them, was modified at or after `startedUtc`), run 6.2 and show one screen message, "Your save was put back as it was before the rewatch"; otherwise Warn and keep the copy. Phase Copying (a crash during 5.2) or Restored: sweep. The harness's staging clears `PluginData/Rewatch/` of the instance when it stages a fresh save, except in the two-boot lane shape.

---

## 7. Logging

Tag `Rewatch`: `Entry refused reason=<r> mission=<id>` (Info, rate-limited); `Confirm dialog shown mission=<name> tree=<id>`, `Confirm dialog confirmed ...`, `Confirm dialog cancelled ...`, `Confirm dialog confirmed but the entry gate now refuses ... reason=<r>` (11.15); `Return point saved folder=<f> files=<n> bytes=<b> ms=<t>`; `Rewinding mission=<id> root=<rec> save=<name>`; `Entering drone=<pid> body=<b>`; `Adopted drone=<pid> member=<rec>`; `Pre-start hold member=<rec> startUT=<ut>`; `Step from=<rec> to=<rec> via=<W|end|continuation>`; `Switch refused target=<name> via=<route>`; `End hold member=<rec> endUT=<ut> leaveIn=10s`; `Leave reason=<r>`; `Return restore ...` (6.2); `Returned scene=SPACECENTER coldReason=rewatch-return`; `Recovered unfinished rewatch folder=<f> restored=<n> deleted=<m>`; `Aborted phase=<p> reason=<r>`.

---

## 8. Build order (each step its own PR; the owner tests after each)

| Step | Delivers | Proven by |
|---|---|---|
| 1. The loop | Rewatch button at the Space Center with its gates; return point; the unchanged Rewind-to-Launch; the drone into flight; far watch on the root from the pad with the pre-start hold; `[` `]` and the W* button leave; restore and cold return; recovery at the main menu; quicksave / quickload off; seam `Rewatch op=start tree=<handle>|stop|status|abandon` | xUnit for every pure decision (gates, marker codec and phases, restore plan, recovery decision, adoption transition); lane MRW-1: start at the Space Center, the drone follows the root ghost off the pad, stop, `Return restore ... verified=true`, `Returned scene=SPACECENTER`, the save parse and ledger equal the pre-entry save |
| 2. Mission-only | W steps through the mission's flying vessels; W buttons, map Watch and the marker menu reach mission vessels only; every switch route refused (`[` `]`, map Switch To, Tracking Station is not reachable, alarm Jump, spawned craft); Parsek actions greyed | xUnit for `NextMember` and the switch-refusal decision; lane MRW-2: W to a second member, a map Switch To refused |
| 3. Finish | Overlay "Rewatching: <mission>, <vessel>, T+<time>" and its hint line, F2 hides it; the 10 s end and automatic leave; pause-menu exits; Quit; the two-boot crash lane | lanes MRW-3 (end and automatic leave), MRW-4 (two boots: abandon mid-rewatch, restart, `Recovered unfinished rewatch`) |

Watch lanes (`make_watch_lane.py`) gain a rewatch scene after step 3.

---

## 9. Owner rulings (2026-12-01)

Model, 10:23Z: "rewatch is a feature accessible from the KSC view (not from flight mode); we save the game time when the user pressed rewatch and we return to that time, back to KSC view, when the user exits rewatch; selecting rewatch on a mission should take the player in flight mode at the launch pad and it should work just like far-watch mode from the start (no user-selected anchor vessel, so we bypass near-watch mode); the user can only see switch the anchor to vessels from the current mission, they cannot watch any other vessels in this mode, they cannot switch to other vessels (not even from map view); around the rewatched mission vessels, we can render all other ghosts and real craft and spawn real craft just like regular Parsek does - but we just can't switch to them". Build bottom up, simplest working version first, more features after he tests.

Countdown, 10:29Z: "start the rewatch on the pad, with the ghost visible on the pad, 10 seconds before launch - so its like a countdown".

Answers, 10:3xZ: return by putting back the saved copy (not by fast-forwarding the rewatch world); a mission with no launch save is greyed; keep the automatic leave 10 s after the mission's last recording ends.

Confirm dialog, 16:48Z: "we need to add a confirmation dialog when clicking rewatch, its a complex feature that needs some time to load and set up so the player should confirm they want to rewatch, to prevent misclicks also". Its body, 16:52Z: "Rewatch <mission> from its launch? The game saves now, loads the launch and plays the mission back as a ghost. Leaving brings you back to current time with your save as it is now." This is an owner ruling for a new dialog: the no-new-UI-surfaces rule yields to it, and it is not a precedent for other dialogs (11.15).

Earlier answers that still hold (01:40Z): launch start only (no Profile-row start); Quit puts the save back and closes. Superseded by the model: rewatch from flight (now not offered at all), the docking-partner question (real ships of that moment are there now).

---

## 10. Edge cases

1. **A mission recorded across several launch saves** (a tree with chain pieces): the rewind owner is the tree root (`RecordingStore.GetRewindRecording`), as for Rewind-to-Launch.
2. **A spawned real craft near the watched ghost**: shown, never switchable (step 2).
3. **The world writes the save during the visit** (the rewind's persistent write, the flight start, autosave, spawns): expected; 6.2 puts everything back and logs how much.
4. **Disk full during the copy**: Preparing fails before the rewind starts; the save holds only the entry save.
5. **A modded install's own save-folder files**: covered by the folder copy; checked on the modded installs later.
6. **Warp above 50x**: ghost models hide as today.

---

## 11. As built, step 1 (2026-12-01, branch `rewatch-step1`)

Where the build differs from sections 2 to 8, and why. Files: `Controllers/RewatchDecisions.cs` (pure), `Missions/RewatchContracts.cs`, `RewatchSession.cs`, `RewatchReturnPoint.cs`, `RewatchMarker.cs` (marker codec, restore plan, recovery decision), `RewatchRecoveryAddon.cs`, `FarWatchController.Rewatch.cs`, `Ghost/GhostPlaybackEngine.PreStartHold.cs`, `TestCommands/TestCommandRewatch.cs` and its applier; xUnit `MissionRewatchTests`; lane `MRW-1-rewatch-the-loop`.

1. **The countdown (owner, 2026-12-01 10:29Z).** The flight starts at the root's activation start minus 10 s: the clock is set through the started game's `flightState.universalTime` (stock's flight start runs `Planetarium.SetUniversalTime` from it before the load), so the rewound Space Center's own clock (the lead time plus the seconds spent there) never decides it; `[Rewatch] Entering ... clockFrom= clockTo=` logs the move. The engine draws the root's ghost standing at its first point before its start (`GhostPlaybackEngine.IsPreStartHeld`, set by the flight host to the far watch's rewatch root; the in-range render with the clock pinned at the activation start and visual effects off; window 60 s, `[Engine] Pre-start hold:` once), and the drone reads the same first point (`RewatchDecisions.ClampToMemberStart`). `[Rewatch] Countdown startUT=<root start> holdFrom=<flight start UT>` is logged at the adoption. This replaces the empty pre-start hold of 5.4.
2. **The drone into the flight (5.3).** Stock's `Game.Updated()` at the rewound Space Center gives the game; the drone ProtoVessel (built from `CameraDrone.BuildRewatchDroneNode`, the node split out of `TryBuild` as `BuildDroneVesselNode`) is inserted at index 0 of its flight state (so no other entry's removal can move the focus index), `activeVesselIdx = 0`, then `FlightDriver.StartAndFocusVessel(game, 0)` (decompiled: the RESUME_SAVED_CACHE start loads that game, sets the clock from it and focuses `FlightGlobals.Vessels[0]`). The drone identity is NOT set at the Space Center: it is set only in the flight start's OnLoad, right after `ClearOnLoad` (`CameraDroneIdentity.SetRewatchDrone`), so no Space Center save between the two can strip the drone out of the cached flight state. Stock's flight start sets that drone active, so the far-watch switch token lets a switch whose target is the rewatch drone through (`CameraDroneSwitchTokenPatch.ShouldRefuseSwitch(..., targetIsRewatchDrone)`).
3. **Saves during the visit.** A rewatch drone has no ship (`RewatchNoShip`): every save in the visit's flight (the flight start's own, autosave until the adoption stops it) strips the drone with no ship repair and never refuses, like a lost ship (design-far-watch.md 9.1 step 5), and the strip's "no ProtoVessel carries the ship" line is an Info there, not the far watch's Error. The folder is put back anyway. `FarWatchPlayerVessel.Resolve` returns null while a drone exists with no ship; its nineteen callers were read and each handles null (no player ship: nothing to swap crew into, no distance to a ship, no active-vessel match).
4. **The load-initiator gate (5.3).** `FlightDriver.StartAndFocusVessel` is not a `GamePersistence.LoadGame` call, so it has its own table, `LoadReconcilePolicy.KnownFlightStartInitiators` (every call site in Source/Parsek with its count and load kinds), gated by `MissionRewatchTests.EveryFlightStartCallSiteIsADeclaredInitiator`. The visit's flight start classifies InSessionOther.
5. **Leaving in step 1 (6.1).** `[` `]`, the W* button (queued to the next Update, never run inside the GUI draw), the seam's stop, a far-watch abort and the watchdog leave. A far-watch end of the followed vessel's flight (`WatchExit`, `GhostGone`) leaves at once with reason MissionEnded until step 3's 10 s end hold. A switch request in a rewatch is refused (`[Rewatch] Switch refused target= via=`) instead of leaving. F5 / F9 are refused by the far watch's input lock (QUICKSAVE / QUICKLOAD) and a pressed key logs one rate-limited line; the pause menu's exits stay greyed by the far watch's own pause-menu patch until step 3 makes them leaves.
6. **The restore runs in the flight, before the cold load (6.2, 6.3).** The scene change from the flight is expected to write nothing: stock's `LoadScene` does not save, the Space Center load is let through the scene-exit interceptor's bypass token (no merge dialog, no interceptor persistent write), and the flight's own scene-change handler finds no tree to commit (nothing records in a rewatch). So the restored folder should be the one `SpaceCenterMain.Start` reads; this is a claim from reading the code, not yet observed. MRW-1's `verified=True` and its careerCompare are the live check.
7. **The cold return (6.3).** `ParsekScenario.ArmColdReturnForRewatch` sets what the main-menu transition sets for a game that stays loaded (`initialLoadDone`, `committedTreeStateLoaded`, `lastSaveFolder`, the pending cleanup sets, the replay-scope latches, the route escrow) and leaves the main-menu transition's other clears (the warp request, the save-file intent, the staged handoff) to the Cold load itself (its classification, `ResetSaveScopedSessionState`, the cold-load handoff drop): those three are pinned to their existing callers by source gates. The armed flag is consumed by the next OnLoad's classification (`LoadReconcilePolicy.ResolveColdReason(..., rewatchReturnArmed)`).
8. **The seam.** `Rewatch op=start` also returns `startUT=<root start>` (a lane's WarpToUT reads it). Start and stop budgets are 240 s. `op=abandon` answers OK and quits through the seam's own deferred quit.
9. **The entry gate (5.1)** also refuses a running session and a mission with no root recording; its hover strings are budgeted with the other Missions hovers (`DisabledHoverEchoTests`). The disk check reads a cache refreshed at most every 5 s (the button draws every frame).
10. **Code shape.** The far watch and the Missions window reach the session only through `RewatchHooks` (`Missions/RewatchContracts.cs`, with `RewatchLeaveReason` and `RewatchEntryVerdict`), which the session installs from its static initialiser: the session calls the stores, the rewind launcher and the flight back, so a direct call from those two would put it in the type knot past the scenario cut and raise the semantic residue ratchet, which may not rise. The session reaches the far watch and the scene-exit interceptor through the flight controller (`ParsekFlight.AdoptRewatchDroneForSession`, `LoadSpaceCenterPastTheSceneExitInterceptor`).
11. **MRW-1's host.** No committed fixture may carry a launch save (`CommittedFixtureRewindSaveTests`), so MRW-1 flies B1's pad hop on `b1-pad-craft` first (auto-record writes the launch save, the Space Center exit auto-merges), then rewatches it.
12. **No restore before the flight's first save (4, 6.2; review fix, branch `rewatch-step1-fix`).** Stock's flight start saves "persistent" from `FlightDriver.PostInit` once `framesBeforeInitialSave` (15) frames have passed since its `Awake`, then fires `onFlightReady` (decompiled `FlightDriver.cs` PostInit). A restore before that save would be overwritten by the rewound game, and the cold return would load it. So the session marks a flight start's first save pending (`flightInitialSavePending`) from just before `StartAndFocusVessel` (and at any FLIGHT OnLoad while a rewatch runs) until `ParsekFlight.OnFlightReady`; a non-FLIGHT OnLoad clears it (no flight scene is left to save). A leave in that window (`RewatchDecisions.DecideLeave` -> Defer) logs `Leave deferred reason=<r>` and runs at flight ready (`Running the deferred leave`). The Entering watchdog counts its 60 s from the visit's flight's own OnLoad, never the loading screen, with an outer bound of 300 s from Entering's start for a flight that never loads (`DecideEntering(otherScene, flightLoaded, secondsSinceFlightLoad, secondsSinceEnteringStart)`), and fires once per visit. Either timeout means the first save is long past or never coming, so it overrides a deferred leave and restores at once (`Entering timeout: ... the deferral is overridden`). Stock's flight start can give up before its first save: `FlightDriver.Start` has three early exits (incompatible flight state, no vessels, no ship) that call `LoadScene(SPACECENTER)` and return before `flightStarted = true` and `StartCoroutine(PostInit())`; a Space Center load asked for in Entering while in FLIGHT with `FlightDriver.flightStarted` false is let through as the abort's cold return (`Aborted phase=Entering reason=flight-start-gave-up`: the folder is put back first and the load is armed cold), and a failed restore there refuses it and holds.
13. **The scene-load gate (6.1; review fix).** The `HighLogic.LoadScene` prefix asks the session first, through `RewatchHooks.AllowSceneLoad`, before its bypass token (`RewatchDecisions.DecideSceneLoad`): the rewatch's own loads pass (the flight start by a one-shot token, the cold return because it runs in Returning, the rewind's loads in Rewinding); any other load in the visit (Entering, Watching, Ending) is refused and becomes `Leave(SceneChange)` from the next Update (`Scene load refused dest=<s> state=<st>: the rewatch leaves instead`). During the rewind wait (Rewinding) the rewind's own Space Center load passes by a one-shot token set around `InitiateRewind`, and any other load (Esc to the main menu, then a save) is refused and aborts the rewatch from the next Update (restore, cold return; no flight, so no flight first save, can be pending there), so the rewound folder is never played on with this process's marker left behind. While a restore could not be done (Restoring) every load but the main menu is refused (11.14). A load that reaches the visit past the gate (an OnLoad in Watching or Ending) also leaves. The Timeline's Warp to time is greyed while a rewatch runs ("Not available while rewatching", `RewatchHooks.NotWhileRewatchingText`); Rewind, Fast-forward and Re-Fly were already greyed by the far watch's drone check (`CameraDroneIdentity.Exists`), and the mission Warp to is an in-place jump with no scene change (greyed in step 2).
14. **A failed restore never loads the folder (6.2, 6.4; review fix).** A leave tries the restore up to 3 times (`RestoreAttemptsPerLeave`); if none is verified the folder is not loaded: in the visit the session goes back to the state it left (one screen message: leave again to retry, or quit and the next start puts it back), a new leave waits 5 s, and after 5 failed leaves none is tried in this process; outside the visit (the rewind wait's abort, a refused rewind) the session holds in Restoring, where the scene-load gate refuses every load. The copy and the marker stay. After a failed restore the main menu is the way out (`RewatchDecisions.IsMainMenuExitOpen`): the scene-load gate lets MAINMENU through (in the visit the session then holds in Restoring), the far watch's pause-menu block keeps Quit and Main Menu open (`FarWatchPauseMenuPatch.ExitStaysBlocked`), and every other load stays refused ("no save can load now. Quit the game: the next start puts it back"), so stock's Quit on the main menu is the exit. A leave swallowed by the 5 s wait says so once on screen. The main-menu recovery never restores a marker this process wrote, whether or not a session runs (`RewatchRecovery.Decide` -> LeaveToSession): only a marker from another process, which cannot have returned (a return happens only after a verified restore, which deletes the marker), is put back.
16. **The first view (owner approval 2026-12-01 17:14Z; V's Steam rewatch `logs/2026-12-01_1904_steam-rewatch-test`).** The flight started on the drone on its parking orbit (about 2 s of an empty orbit after the loading screen, from `all systems started` to flight ready, where the far watch adopts the drone), then the drone's first follow write jumped it 714 km to the pad (about 0.2 s of stock's framing of the invisible drone), then the watch's canonical framing (12 deg, 0 deg, 50 m). Two choices were weighed for the orbit flash. Building the drone at the root's first point instead of the parking orbit was not taken: the drone is a collider-less FLYING vessel (made inert at `Vessel.Load`), nothing holds it before the adoption at flight ready, so for those seconds it falls under gravity at the pad beside the real launch site, and the player would still see stock's framing of an invisible drone there. The view is covered instead: a black curtain (`FarWatchController.DrawRewatchCurtain`, first in `ParsekFlight.OnGUI`) from the visit's first flight frame (`RewatchSession.State` Entering or Watching) until the pad framing is written and 3 frames have passed for stock to place the camera, the visit ends, or 20 s of real time pass (pure `RewatchEntryView.Decide`; `rewatch entry curtain raised state=...`, `rewatch entry curtain lifted reason=<framed|visit-ended|timeout> shownS= framesAfterFraming=`, a Warn on timeout). The framing is stock's own first view of a vessel on the pad (decompiled 1.12.5 `FlightCamera`: `startDistance = 30`, `camPitch = 0.2f`, `camHdg = 0.3f` radians in the AUTO mode's FREE frame `FoRModes.SRF_NORTH` for a landed vessel): `ApplyRewatchPadFraming` writes that view around the root's ghost through the far watch's camera carry (`TryWriteCarriedView`: the angles in the frame stock reads for the drone, its frame blend skipped, since the drone's AUTO mode changed from ORBITAL on the parking orbit to FREE at the pad), logged as `far watch camera carry: at=rewatch-pad ... stockPadPitchRad=0.2 stockPadHdgRad=0.3` and checked 3 frames later (`far watch camera carry check: at=rewatch-pad ... deltaDeg=`). The watch camera's stationary basis and eased turns are design-far-watch.md 7.7.
15. **The confirm dialog (owner rulings 2026-12-01 16:48Z and 16:52Z, 2 and 9).** The Space Center Rewatch button opens `Confirm: Rewatch Mission` (popup `ParsekMissionRewatchConfirm`, `MissionsWindowUI.ShowMissionRewatchConfirmation`, built like the Missions window's `Confirm: Warp to Launch`: centred, `HighLogic.UISkin`, not persistent), body from the pure `BuildMissionRewatchConfirmMessage` (the owner's wording with the mission's name, "this mission" with none), buttons `Rewatch` and `Cancel`. Cancel only logs. Rewatch runs `ConfirmMissionRewatch` inside the dialog's callback: it reads the entry gate again (`RewatchHooks.CallEvaluateEntry`, the pure `ShouldStartRewatchOnConfirm`), because a Re-Fly, a pending tree or a lost launch save can appear while the dialog stands; a closed gate starts nothing and logs one line with the same token and hover the greyed button shows, and a passing one calls `PressMissionRewatch`, which queues the start for the next Update (`RewatchSession.RequestStart`'s field is read by the scenario's Update and reset by no window draw, so a callback may set it; `TryStart` reads the gate a third time). The seam's `Rewatch op=start` calls `PressMissionRewatch` directly and never sees the dialog, so MRW-1 is unchanged (`MissionRewatchConfirmDialogTests.Wiring_TheSeamStartBypassesTheDialog`). The popup name carries the `Parsek` prefix, so `UiAction op=dialog` reports it and, once main's dialog-front fix (`ParsekDialogGate`, PR #2959) is merged into this branch, the Parsek windows give way while it stands. No `UiAction op=raise` row reaches it yet, so it is not photographed.
