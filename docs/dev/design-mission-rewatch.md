# Parsek Mission Rewatch - Design Document

*Design specification for Mission Rewatch mode: watching a committed mission again from its launch, or from a row of its Profile window, in a throwaway ghost-only world, then coming back to exactly where the player was.*

*Parsek is a KSP1 mod for time-rewind mission recording. Players fly missions, commit recordings to a timeline, rewind to earlier points, and see previously recorded missions play back as ghost vessels alongside new ones. This document is step 5 of the far-watch plan; it designs step 6 (Mission Rewatch mode) and the seam that step 7 (watch lanes) uses.*

**Status:** DESIGN rev 2, nothing built (2026-12-01). Rev 2 folds in two clean reviews (save safety and the load path; rules and far-watch integration). Built on far watch steps 0 to 4 and their follow-ups, all merged.
**Authority:** the owner-approved player design "Watching any ghost from launch to end" (rev 45, 2026-11-27) holds the player rules; this note cites them as "ruled". Owner rulings made since are marked "owner, <date>". This note changes no ruling. Where it fills a gap the rulings leave, it says "decided here" and gives the reason (17.2); where a gap needs the owner, it is in 17.1 with a recommended default that step 6 builds until he says otherwise.
**Out of scope:** the drone and live follow (`docs/dev/design-far-watch.md`, whose section 15 lists what this note relies on); modded installs; multiplayer (a rival's recording plays the same way, later).
**Related docs:** `docs/dev/design-far-watch.md`, `docs/dev/design-load-restores-the-save.md` (load kinds), `docs/dev/design-mission-profile.md` (Profile rows), `docs/dev/design-save-format-policy.md`, `harness/README.md` -> "Watch lanes".
**Evidence base:** Parsek `origin/main` at `324250522`; KSP 1.12.5 `Assembly-CSharp` decompiled (`logs/decompile/spawnmap/full/`, umbrella root). Line numbers below are at that commit; decompile lines are approximate (`~`).

---

## 1. What the player sees

The player rules, restated as game rules (ruled unless marked):

| Situation | What happens |
|---|---|
| Missions window at the Space Center | Each mission's Watch button reads **Rewatch** and is enabled. Click: a loading screen, then a flight scene a few seconds before the mission's launch, the camera on the launch vehicle on the pad. |
| Missions window in flight, a vessel of the mission is flying now | The button reads **Watch** and follows it live (far watch, unchanged). |
| Missions window in flight, nothing of the mission is flying | The button reads **Rewatch**. Greyed while this flight is being recorded, with the hover "Go to the Space Center to rewatch" (ruled; in practice every flight is recorded, so Rewatch is a Space Center action). Also greyed while stock's Revert is still offered for this flight (17.1 #2). |
| Profile window of a mission | Clicking a row's Time cell starts a rewatch a few seconds before that phase, burn or event, the camera on the mission vessel that row belongs to (owner, 2026-11-27: a rewatch starts at launch or at a Profile row; the click target is 17.1 #1). Rows that belong to another mission (a docking partner's line) and rows with no time are not clickable. |
| Tracking Station | No Rewatch (owner, 2026-11-27). |
| What is in the rewatched world | No real vessels: nothing to fly, switch to, recover, rename, dock with or target. The mission's own vessels are ghosts: every piece after each separation, its kerbals on EVA, its debris. Vessels it meets (a station it docks with) are ghosts. Every other flight of that time flies past as a ghost, as scenery (owner, 2026-11-24 and 2026-11-27: show all other ghosts around). |
| Ships that had already landed or parked before that moment | A ship whose recording had ended by then (a station in orbit, a base on the Mun) shows as a ghost where its recording ended, until a later recording of it takes over (17.1 #3; this is how "a station it docks with is shown" holds when the station was launched long before). |
| What plays | Every recording plays once, at its own time, as the Recordings list shows it today (Re-Fly results included). Loops do not repeat: a looping mission shows its original run (ruled, rev 45). Nothing spawns when a recording ends: a ship that would become a real ship stays as a ghost where it ended. No flags are planted (the ghost's flag still shows); no alarms fire; no asteroids or comets appear (ruled). |
| What you can do | Move the camera, toggle its mode with V, warp, pause, open the map, step between the mission's vessels, leave. |
| The W key | Steps to the next vessel of THIS mission that is flying at that moment, in the order the Missions window lists them; debris and partner vessels are skipped (owner, 2026-11-27). The W buttons in the Recordings tab and the Timeline, and Watch on a ghost's map icon, work for this mission's vessels only, and are greyed for the rest with "Not part of the mission you are rewatching". |
| A watched vessel's flight ends | The camera holds a few seconds, as today. If the vessel goes on as something else (the docked pair), the camera follows it; otherwise it moves to the next mission vessel still flying (ruled). If none flies but one starts later, the camera waits on the scene until it starts. |
| The mission reaches its end | The camera stays on the last vessel's final scene (the ghost stays where it ended) and time warp drops to 1x, until you leave (owner, 2026-11-24). |
| Overlay at the top | `Rewatching: <mission>, <vessel>, T+<time>` (T+ from the mission's launch) and the hint `W next vessel  \|  [ ] leave  \|  V camera`. F2 hides it (ruled). |
| Locked | Quicksave, quickload and autosave: off. Parsek's Rewind, Fast-forward, Re-Fly, Warp to, Loop, include boxes, renames, groups, Real Spawn Control and Settings: greyed with "Not available while rewatching". Recording: off. Career: frozen (contracts, milestones, funds, science, supply routes and mission loops do not run for Parsek). Parsek windows other than Missions close on entry (ruled). |
| Leaving | The mission's W* button, `[` or `]`, or any pause-menu exit (Space Center, Tracking Station, Revert, Main Menu). A loading screen, then you are back in the scene and at the moment you started from, with your save exactly as it was (ruled). Quit closes the game with the save put back (17.1 #4). |
| The game closes or crashes mid-rewatch | Your save is as it was when you entered. The next start checks for an unfinished rewatch and puts the return point back before any save is read (ruled). |
| When a rewatch cannot start | During a Re-Fly or while a merge is being finished; while a flight waits for its Merge or Discard choice; while this flight is being recorded; while the game cannot save; when the disk has too little free space for the return point (decided here, 17.2). The button is greyed with the reason. |

---

## 2. Worked example

Career save `c1` at UT 2,000,000, the player at the Space Center. Mission "Mun Express" (one tree) launched at UT 1,200,000: ascent (recording A), booster drop at UT 1,200,140 (debris D1), the lander separates from the transfer stage at UT 1,213,000 (controlled child B, the stage burns up later), the lander lands on the Mun (A continues, chain piece A2). Last recording ends at UT 1,450,000. A station "Kerbin Hub" (recording S, an earlier mission) ended in a 100 km orbit at UT 900,000 and became a real ship.

```
UT 2,000,000 (KSC)  Missions window: Mun Express [Rewatch]. Click.
  1. Gates pass (no Re-Fly, no merge journal, no pending tree, not recording, can save, disk ok).
  2. Return point: stub marker (phase=Copying), SaveGame("persistent") (stock's
     refreshing overload), copy saves/c1/ (except Backup/ contents) to
     GameData/Parsek/PluginData/Rewatch/c1/, digests, marker phase=Ready.
     [Rewatch] Return point saved folder=c1 files=412 bytes=41.8MB digest=9f..
  3. World: the just-written persistent.sfs, UT := 1,199,990 (launch - 10 s),
     every VESSEL removed, one drone VESSEL added (parked orbit of Kerbin),
     activeVesselIdx := 0, alarms removed. RewatchLoadIntent armed (session id, TTL).
     FlightDriver.StartAndFocusVessel(world, 0)  -> loading screen.
  4. ParsekScenario.OnLoad: kind RewatchWorld -> drone identity re-set, the staged
     Re-Fly lists read from the world's PARSEK node, node stashed, early return.
  5. Flight ready: the far watch adopts the drone (state Following, pre-start hold
     at A's first point). Overlay "Rewatching: Mun Express, Mun Express, T-0:10".
     S is drawn as a stand-in ghost on its end orbit (ended at 900,000).
UT 1,200,000  A's ghost appears on the pad; the follow starts.
UT 1,200,140  Booster drop. Camera stays on A. D1 is debris: never on W.
UT 1,213,000  B separates. W -> B; W again -> A.
UT 1,236,000  B burns up (not spawnable): its ghost goes as today.
UT 1,450,000  A2 lands (spawnable end): its ghost stays landed as a stand-in.
              No member left to start: End hold on A2, warp set to 1x once,
              overlay "... T+69:26:40  mission ended".
[ ]           Leave: marker phase=Restoring; compare saves/c1/ to the return point:
              [Rewatch] Return restore folder=c1 restored=0 deleted=0 unchanged=412
              marker phase=Restored; copy deleted; marker deleted.
              Cold reset (reason rewatch-return), fences lifted -> LoadScene(SPACECENTER)
UT 2,000,000 (KSC)  Cold OnLoad of the untouched save. Same funds, same everything.
```

---

## 3. Terminology

| Term | Meaning |
|---|---|
| Rewatch session | One visit: from the click to the return load's OnLoad. Owned by `RewatchSession` (new, module Controllers). |
| Return point | A byte copy of the save folder taken at entry, plus a marker file, outside `saves/`. |
| Rewatch world | The in-memory `Game` the visit runs in: the current save with the clock set back, every vessel replaced by the drone. Never written anywhere. |
| Mission members | The mission's own recordings (its trees in `MissionStore`), as the Missions window's vessel rows list them. Debris and partner (foreign dock) recordings draw but are not W targets. |
| Scenery | Every other recording that draws at that time. Drawn, never selectable. |
| Stand-in ghost | A ghost kept at its recording's end (landed pose or end orbit) because its ending would have made a real ship, until a later recording of the same vessel starts or the visit ends (9.2). |
| Start UT | Launch (the mission root's StartUT, `MissionsWindowUI.ResolveMissionRootRecordingIndex`, `MissionsWindowUI.Interact.cs:448`) or a Profile row's UT, minus a lead (10 s for launch, 5 s for a row). |

---

## 4. Mental model

Three firewalls, each sufficient on its own for one class of leak, so a miss in one is caught by the next:

1. **Memory firewall: the return is a Cold load.** What the visit does to Parsek's save-scoped static state (playback latches, spawn flags, ledger caches, staged lists) is thrown away, because the return load resets every save-scoped store and re-reads it from disk (`ResetSaveScopedSessionState`, `ParsekScenario.SessionReset.cs:56-138`; the inventory is gated by `SaveScopedSessionResetTests` and `scripts/arch/lifetimes.toml`). This is why the return is not an in-session load (rev 45 reviews). Statics outside that inventory (about 529 untagged in `scripts/arch/lifetime_pins.toml`, e.g. 51 on `GhostMapPresence`, `TimeJumpManager`'s pending placements) are scene-scoped or rebuilt on scene load; 6a audits the ones the world can write and resets any that are not in the return helper (15).
2. **Disk firewall: nothing writes into the save folder during the visit.** A Harmony prefix refuses all four `GamePersistence.SaveGame` overloads (the internal one included; every stock save-folder writer in the decompile goes through them, `.loadmeta` included), and Parsek's own writers are fenced at their chokepoints (9.1).
3. **Backstop: the return point.** On leaving, and at the next start after a crash, the folder is compared with the return point and put back file by file. With 2 holding, the compare finds nothing to restore; the log line says so, and the lanes require `restored=0 deleted=0` as the proof that firewall 2 held.

### 4.1 States

```
          click / seam                      flight ready, drone adopted
  Idle ---------------> Preparing -> Entering -----------------------------> Watching
   ^                      |  (refusal)   |  (bounce, TTL, wrong scene)         |    |
   |                      v              v                                     |    v
   |<----------------- Idle <-------- Restoring <---------- leave -------------+  Ended
   |                                     |                                          |
   |                                     +-- cold return load (fences lifted) <-----+ (leave)
   +---------------- return OnLoad started <-------------- Returning
```

- `Preparing`: gates, stub marker, entry save, copy, digests, marker Ready. Any failure returns to Idle with one screen message; the partial copy and marker are deleted; the folder holds only the entry save, which is an ordinary save of the current state.
- `Entering`: `RewatchLoadIntent` armed, `StartAndFocusVessel` called. Watchdog: if the world's OnLoad does not consume the intent, or a scene other than FLIGHT loads, or `Watching` is not reached within 60 s real time, the session goes to `Restoring` with `Leave(Aborted)`. Stock's own bounce (`FlightDriver.Start` returns to SPACECENTER for a flight state with no vessels or an incompatible one, `FlightDriver.cs ~246-255`) lands here.
- `Watching` / `Ended`: in the world. `Ended` is the end hold.
- `Restoring`: marker phase Restoring, compare and restore, re-digest, marker phase Restored, delete the copy, delete the marker (8.2).
- `Returning`: the cold reset is armed and the fences are LIFTED at the moment the return scene's OnLoad starts (after the world scene's teardown), so the Cold load's own sweeps and stock's KSC / flight-start save run normally. A re-digest at that moment, before lifting, catches any write made during the world's teardown (Warn, and the restore runs again).

`RewatchSession.Active` is true from `Entering` until the return OnLoad starts. Every fence in 9 reads it.

---

## 5. Entry

### 5.1 Gates (pure `RewatchDecisions.EvaluateEntry`)

Refuse, in this order, with the hover reason on the button:

| Condition | Reason text |
|---|---|
| Not KSC and not FLIGHT | (no button: Tracking Station has no Missions window) |
| A Re-Fly session marker is live, or the merge journal has an unfinished phase | "Finish the Re-Fly first" / "A merge is still being finished" |
| A pending tree waits for Merge or Discard | "Merge or discard your last flight first" |
| FLIGHT and a recording is live (`FlightRecorder.IsRecording`, or an active tree) | "Go to the Space Center to rewatch" (ruled) |
| FLIGHT and stock offers a revert for this flight (`FlightDriver.CanRevertToPostInit` or `CanRevertToPrelaunch`) | "Go to the Space Center to rewatch: coming back would lose Revert" (17.1 #2) |
| FLIGHT and `FlightGlobals.ClearToSave() != CLEAR` | stock's own reason text |
| A watch (near or far) is running | ended first, not refused (the click means "rewatch instead") |
| Free disk below 2x the folder size + 200 MB | "Not enough free disk space to rewatch" |
| The mission has no member with a trajectory | "Nothing of this mission was recorded" |
| A rewatch marker for this folder is still present | "A previous rewatch is still being undone" (should never show: 11 handles it first) |

### 5.2 Return point (`RewatchReturnPoint`, the one writer exempt from the fences)

1. Write a stub marker `rewatch-marker.cfg` in `<KSP>/GameData/Parsek/PluginData/Rewatch/<folder>/`: `phase = Copying`, `saveFolder`, `processSessionId` (`ParsekProcess.ProcessSessionId`), `startedUtc`. A crash from here on leaves a marker that 11 can find.
2. `GamePersistence.SaveGame("persistent", folder, SaveMode.OVERWRITE)`: the string overload, which runs `HighLogic.CurrentGame.Updated()` first (`GamePersistence.cs ~13-33`), so every scenario module's OnSave runs and the file holds the current state, exactly like a stock scene-change save. (The `Game` overload would write the scenario nodes as of the last refresh and lose what changed since.) In flight this needs `ClearToSave` (5.1). This is the last write the visit makes to the real folder.
3. Copy `saves/<folder>/` into `.../Rewatch/<folder>/copy/`: every file except the contents of `Backup/` (stock's backup history can be large, and nothing in the visit may add to it; the `Backup/` file NAMES are listed so a new one is deleted on return, and a listed one that disappears is a Warn, not a copy-back, since stock's own OVERWRITE rotation deletes old backups, `GamePersistence.cs ~226`).
4. Rewrite the marker with `phase = Ready`, the return target (`scene = SPACECENTER | FLIGHT`, and for FLIGHT the active vessel's pid and guid), the mission tree ids, the drone pid and guid (6.1), and a per-file digest list (relative path, size, SHA-1), the entry `persistent.sfs` digest among them.

`PluginData` is never scanned by KSP's GameDatabase and is not under `saves/`, so the copy never appears in the Load menu (decided here, 17.2). Size: a career save measured 30 to 45 MB (umbrella `Kerbal Space Program/saves/`); the copy time is measured on the first lane (`[Rewatch] Return point saved ... ms=`).

### 5.3 The world builder (pure `RewatchWorldBuilder.Build(ConfigNode game, RewatchWorldSpec spec)`)

Input is the ConfigNode of the persistent.sfs just written (read back from disk, so it is exactly the return point). Edits, all on a copy:
- `GAME/FLIGHTSTATE/UT` := start UT (reuses `RewindLauncher.WindBackFlightStateUT`, `RewindLauncher.cs:929-955`).
- Remove every `FLIGHTSTATE/VESSEL` (reuses `StripRewindSaveVessels`, `:959-1010`), then add the drone node (6.1) and set `activeVesselIdx = 0`.
- `SCENARIO name=AlarmClockScenario`: drop every alarm child.
- Crew: every kerbal whose vessel was removed is set Available in the world copy, so stock's roster check at load does not mark them Missing (decided here; the world is thrown away, this only keeps stock quiet).
- Everything else, the PARSEK node included, is kept as is.

The builder is pure and unit-tested on fixture saves: vessel count 1, the drone index, UT, alarms 0, crew Available, the PARSEK node byte-identical.

### 5.4 The load

`RewatchLoadIntent.Arm(sessionId)` (load-transition lifetime, with a 60 s real-time TTL and the session id; consumed by the NEXT OnLoad of any scene, and any scene but FLIGHT aborts the visit, 4.1), then `GamePersistence.LoadGameCfg(worldNode, "persistent", true, false)` to build the `Game` in memory, and `FlightDriver.StartAndFocusVessel(world, 0)`. FLIGHT is the one scene start that does not re-read `persistent.sfs` from disk (`FlightDriver.cs:1135-1141`, `:197`), so the world never reads the folder on the way in. From flight, the scene request goes through `SceneExitInterceptor`'s bypass token (`SceneExitInterceptor.cs:925-940`), so the flight-exit handling (`SafeWritePersistent`, the merge flow) does not run on the way out of the player's flight: the flight was just saved in 5.2 and nothing was recording. `LoadReconcileWiringGateTests` today keys on `GamePersistence.LoadGame(` text; its pattern is extended to `LoadGameCfg(` and `StartAndFocusVessel(`, and the two new sites (entry and FLIGHT return) are registered in `LoadReconcilePolicy.KnownLoadInitiators` (`LoadReconcilePolicy.cs:246-285`).

---

## 6. In the world: the drone and the follow

### 6.1 The drone in the world file

`CameraDrone.TryBuild` (`CameraDrone.cs:356`) builds and loads a drone at runtime beside the ship. The world needs it in the node before the load, so lines 371-380 are split into a pure `CameraDrone.BuildDroneVesselNode(body, orbit, ut)` that `TryBuild` and the world builder both call (same `ApplyDroneNodeFlags`, `BuildDiscoveryNode`, `DescribeNodeProblems`). The world's drone is parked on a circular orbit of the start body clear of its atmosphere and terrain (Kerbin: 120 km) and moved to the ghost by the first follow write (6.3). Its pid and guid are fixed when the node is built and written into the marker.

`CameraDroneIdentity.ClearOnLoad` runs on every OnLoad (`ParsekScenario.cs:1066`). For the RewatchWorld kind it is followed at once by `CameraDroneIdentity.SetDrone(pid, guid)` from the session. `Game.Load` runs the scenario modules' OnLoad (`ScenarioRunner.SetProtoModules`) before `flightState.Load()` (`Game.cs ~1933-1937`), so the identity is set before the drone's `Vessel.Load`, and `GhostVesselLoadedInertPatch` makes it inert and the `GoOffRails` belt holds it (`GhostVesselLoadPatch.cs:536-541`).

The flight-ready leftover-drone check (`ParsekFlight.cs:2296`, `LogDronesLeft`) skips the session's drone.

### 6.2 Adoption, no ship

New trigger `RewatchAdopt` and transition `Idle -> Following` in `FarWatchTransitions` (today there is none, `FarWatchTransitions.cs:167-168`), entered by `FarWatchController.AdoptRewatchDrone(memberIndex)`: `ship = null`, no Spawning, no HandoverOut, no autosave stop (saves are refused by 9 anyway), no ship camera capture; it DOES set the far watch's input lock (`FarWatchController.cs:806`, mask `:16`) and hides the staging stack (far watch 12.1), for the whole visit, between members included. New row `Following + EndRequested` -> `Leave` in rewatch (today -> HandoverBack, `:185`).

Pre-start hold: before the first member's ghost exists (a launch start 10 s early; a Profile-row start whose piece begins at that row), the drone holds at the member's first point and the watch entry goes through the pending-entry path (`pendingWatchEntryIndex`), retried every frame until the ghost exists (`ResolveGhostActivationStartUT`), instead of the one-shot direct far start that ends the watch on failure (`FarWatchController.cs:759-763`).

A `rewatch` flag on the controller changes the ship-dependent paths:

| Path | Far watch | Rewatch |
|---|---|---|
| `EvaluateAdmission`, `CheckReturnAndRecheck`, `CheckShipStructure`, `CheckTakeover` (190 km), the 150 km hand-back (`FarWatchController.cs:209`, `:354`, `:404`, `:1023`, `:1399-1410`) | ship checks | skipped (no ship) |
| `RequestEnd` -> `BeginHandoverBack` (`:1662`, `:1693`) | back to the ship | `RewatchSession.Leave(reason)` (8) |
| `UpdateHandoverBack` (`:862`) | | never entered |
| `ResolveAbort` (`:1906`) | waits for the scene exit with no ship | `Leave(Aborted)` |
| `FarWatchDecisions.DecideWatchRequest` (`FarWatchDecisions.cs:146-165`), `HandBackThenNearWatch`, `MissionCopyStep.HandBackNear` (`FarWatchController.Gaps.cs:707`), `ShouldHandBackForDistance` | near watch takes over when the ghost is near the ship (measured from the drone when there is no ship, `ParsekFlight.cs:2937-2946`) | a rewatch branch in the pure decision: always `FollowInFarWatch`, own test cell |
| `ArmEndSpawnSwitch`, `TryHoldForEndSpawn`, `UpdateMissionCopyAfterHold`, `TryCycleToNewerMissionCopyInFarWatch` | | off (nothing spawns, loops do not repeat) |
| Warp ceiling (`FarWatchWarpLimits.CeilingRateIndex`, return-time term `:205-209`) | return time | no return term (NaN with no ship), the ghost-place terms stay |
| `FarWatchPlayerVessel.Resolve` (`Recording/FarWatchPlayerVessel.cs:15-21`) | the ship; with no ship set it falls back to `FlightGlobals.ActiveVessel` | returns null while a drone exists with no ship (today it would return the DRONE). Its 19 production callers (crew reservation `CrewReservationManager.cs:102/580/618/758/1104`, `VesselSpawner.SourceIdentity.cs:251`, `ChainTipStaleVessel.cs:912/963`, the overlay `WatchModeController.cs:1153`, ...) are audited for null in 6a and their `scripts/arch/far_watch_sites.toml` entries updated in the same commit |
| Missions window W* (`MissionsWindowUI.Interact.cs:144`, keyed on the watched recording) | | keyed on the rewatch session, so it reads W* between members too |

### 6.3 Follow

Unchanged from far watch: the drone follows the watched ghost by recording state and effective UT, across SOI changes, above terrain, holds past a recording's end, coasts a gap (design-far-watch 6.3, 13 #16, the gap coast). The first write moves the drone from its parking orbit to the ghost; it is the "first write's jump" the follow already logs apart. Live check: whether the scene shows a frame of the parked drone before the first write (17.3); if it does, the camera is attached only after it.

---

## 7. Parsek in the world: load kind RewatchWorld, flight ready, save

### 7.1 OnLoad

`LoadReconcilePolicy.ClassifyEarly` gains a first-ranked kind, `RewatchWorld`, true while `RewatchLoadIntent` is armed for the current session and the scene is FLIGHT. `ParsekScenario.OnLoad` for this kind:
1. Classifies and logs (`[LoadPolicy] Load classified: RewatchWorld`), consuming the intent.
2. `CameraDroneIdentity.ClearOnLoad`, then the session's `SetDrone` (6.1).
3. Reads the Re-Fly staged lists (rewind points, supersede rows, retirements, tombstones) from the world's PARSEK node into this instance (the read half of `LoadRewindStagingState`, `ParsekScenario.RewindStaging.cs:134-155`, with no marker validation, file action or journal step). They live on the scenario instance, not in a static store (`ParsekScenario.cs:46-49`), and `EffectiveState` reads them from `ParsekScenario.Instance` (`EffectiveState.cs:936`, `:1057`, `:2115`); without them a superseded recording would draw beside its replacement. The node equals the return point, so this is memory's state too.
4. Stashes the loaded node (`StashInertGameModeNode`) for 7.3.
5. Drops the in-session handoff the player's scene captured (reason `rewatch-world`).
6. Returns, the way the inert path returns (`ParsekScenario.cs:1049-1059`).

Nothing else runs: no prologue backup or staging-dir sweep, no crew / group load, no handoff step A or B, no tree load, no ledger recalc or KSP patch, no optimizer, no collectors, no sweeps, no reaper, no journal finisher, no test-batch reconcile, no `VesselNameStore.ApplyAll`, no `GameStateRecorder` baseline, no main-menu hook registration (8.1 does not rely on it). Memory is the source of truth for playback: the recordings, missions and names are already in memory (Cold loads read sidecars eagerly, `ParsekScenario.TreeLoad.cs:28`). `LoadReconcilePolicy.Decide` gets a RewatchWorld cell for every state category ("Memory, untouched", except the staged lists: "Node, read only"). `LoadReconcilePolicyTests` cover the new kind's rank and table row; `ParsekScenarioOnLoadStepOrderTests` pins its step table.

### 7.2 Flight ready

`ParsekFlight.OnFlightReady` (`ParsekFlight.cs:2277` on) runs paths that consume one-shots a normal OnLoad produces. In rewatch each is gated off with one Verbose line: `ScheduleActiveTreeRestoreOnFlightReady`, `TryRestoreCommittedTreeForSpawnedActiveVessel` (it would look at the drone), `RestoreRewindVesselHolds`, `RestoreReFlyInvokeHoldsFromMarker`, `SwapReservedCrewInFlight`, `DispatchConsumeIntentIfArmed`, `CleanupOrphanedSpawnedVessels`, the auto-record arming. 6a's audit lists the full set from the code, not from this note.

### 7.3 OnSave in the world

OnSave DOES run in the world: `FlightDriver.PostInit` builds `new GameBackup(HighLogic.CurrentGame.Updated())` before (and whatever) its refused save (`FlightDriver.cs ~897`), and `Updated()` runs every module's OnSave; the string `SaveGame` overloads (F5, autosave) also run `Updated()` before reaching the prefix. So the world branch is load-bearing: the FIRST statement of `ParsekScenario.OnSave`, before the `ParsekGameModeGate` check (`ParsekScenario.cs:497`), writes the stashed node verbatim (the `WriteInertGameModeNode` shape, `:494-505`) and returns. No `SaveTreeRecordings`, no `FilesDirty` cleared, no strip.

---

## 8. Leaving

### 8.1 Triggers

All funnel into `RewatchSession.Leave(reason)` (`RewatchLeaveReason`: PlayerStop, MissionButton, PauseMenuExit, Revert, Recover, MainMenu, Quit, Aborted, Seam):
- `[` `]` (`ParsekFlight.HandleInput`, `ParsekFlight.cs:2669`, routed to Leave in rewatch).
- The mission's W* button (`MissionsWindowUI.PressMissionWatch`, `MissionsWindowUI.Interact.cs:160`).
- Pause menu: Space Center, Tracking Station, Revert (both), Main Menu: patched like the far watch's pause menu (`Patches/FarWatchPauseMenuPatch.cs`); in rewatch their click calls Leave and returns to the scene the visit started from (ruled). Save and Load are greyed with "Not available while rewatching".
- Quit: restores the folder (8.2), deletes the marker and lets the game close; no return load is made for a game that is closing (17.1 #4).
- The far watch's abort (drone destroyed, ghost gone with no member left): Leave(Aborted).

### 8.2 Restore (pure decision `RewatchRestorePlan.Compute(markerDigests, currentListing)`, I/O shell `RewatchReturnPoint.Restore`)

1. Marker phase := Restoring.
2. List the save folder (the same walk as the copy, `Backup/` names included).
3. Each file in the marker: missing or a different size or SHA-1 -> copy back from the return point. Same -> leave it (no write, mtime kept). A listed `Backup/` file that is missing is a Warn only.
4. Each file not in the marker -> delete it.
5. Re-digest; a mismatch is an Error and the marker stays (the next start retries).
6. One log line: `[Rewatch] Return restore folder=<f> restored=<n> deleted=<m> unchanged=<k>` (Warn when n + m > 0, naming the first 5 paths: a fence miss and a defect).
7. Marker phase := Restored. Then delete the copy, then the marker. A leftover copy with no marker, or a marker in phase Restored, is only swept (11); it never restores.

### 8.3 Cold return load

The return is Cold by construction, not by luck: one shared helper `RewatchSession.ArmColdReturn()` sets the flags the main-menu transition sets (`initialLoadDone = false`, `lastSaveFolder = null` and the clears `OnMainMenuTransition` does, `ParsekScenario.SceneTransitions.cs:257-293`), with a new cold reason `rewatch-return` (`LoadReconcilePolicy.ResolveColdReason`, `LoadReconcilePolicy.cs:336`), plus the resets 6a's static audit adds (4). Main Menu and Quit call the same helper. Then:
- Return to KSC: `HighLogic.LoadScene(SPACECENTER)` through the interceptor bypass; `SpaceCenterMain.Start` reads the restored `persistent.sfs` from disk, its OnLoad is Cold, and its own save afterwards is the ordinary KSC save (the fences are lifted by then, 4.1).
- Return to FLIGHT: `GamePersistence.LoadGame("persistent", folder, true, false)`, then `FlightDriver.StartAndFocusVessel(game, idx)` with idx the vessel whose pid and guid the marker names; OnLoad is Cold. Revert is not offered after this return; 5.1 refuses a flight start while it is (17.1 #2).

`[Rewatch] Returned scene=<s> coldReason=rewatch-return` at the return scene's ready event.

---

## 9. Fences while Active

### 9.1 Saves and files

| What | Fence | Precedent |
|---|---|---|
| Every stock save (the four `GamePersistence.SaveGame` overloads: flight start `FlightDriver.cs:888-904`, autosave `FlightAutoSave.cs:210`, F5 `QuickSaveLoad.cs:644`, pause exits `PauseMenu.cs:1781-1785`, unloaded switch `FlightGlobals.cs:2689`, alarm Jump `AlarmClockMessageDialog.cs:212`, recovery `VesselRetrieval.cs:120/154`, `DestructibleBuilding`, `FlightLogger`) | Harmony prefix on all four overloads, the internal one included: refuse while Active, one rate-limited Info line per caller | none (new); far watch stops autosave instead |
| F9 / quickload / pause Load | refused, greyed "Not available while rewatching" | far watch 9.2-9.3 |
| Parsek file writes | one check `RewatchSession.RefuseWrite(site)` at `FileIOUtils.SafeWriteConfigNode` / `SafeWriteBytes` / `SafeMove` / `CopyDirectory` / `DeleteSaveSidecarLoadMeta` (`LogIO/FileIOUtils.cs`), `SidecarFileCommitBatch` commit and `TryDeleteUnretained`, `ParsekFileCollector.Run`, `RecordingFileJanitor`, `ParsekSettingsPersistence` save; the return point's own I/O is the one exemption | GUI mock write-set gate |
| Source gate | `scripts/grep-audit-rewatch-writes.ps1`: every `File.`, `Directory.`, `SaveGame(` site under `Source/Parsek` is a fenced chokepoint or in `scripts/rewatch-writes-allowlist.txt` with a reason; run by `GrepAuditTests` (managed fallback on Linux) | `grep-audit-ers-els.ps1` |
| ParsekScenario.OnSave | the world branch, 7.3 | the inert path |

### 9.2 Playback in the world

| What | Rule |
|---|---|
| Playback scope | `ParsekFlightPlaybackHost.cs:1674-1690`: in rewatch every recording counts as in replay scope (BUG-B's `PlaybackScopeTracker` latch is bypassed, never written), so a recording that started before the start UT (the mission's earlier legs at a Profile-row start, a station in flight) draws. |
| Loops | every recording plays once at its own time: loop and mission loop-unit playback off while Active, the rewatched mission included. |
| Endings that would spawn | `finalNeedsSpawn` is forced false in rewatch at `GhostPlaybackLogic.ComposeFlightFinalNeedsSpawn` (`ParsekFlightPlaybackHost.cs ~1712`), so playback takes the no-spawn completion branch (auto-follow, the continuation coast, the watch hold) and never reaches the held-ghost or ghostless spawn-retry paths (`ParsekPlaybackPolicy.cs:1034-1092`). Such a recording's ghost becomes a stand-in (next row). |
| Stand-in ghosts | A recording whose ending is spawnable (`GhostPlaybackLogic.IsSpawnableTerminal`) keeps a ghost at its end state (landed pose, or its end orbit through the existing end-orbit placement, `DecideWatchedHoldPlacement` / the continuation coast) from its end until a later recording of the same vessel starts (identity through `VesselIdentity`) or the visit ends. A recording that ended before the start UT draws its stand-in from the first frame (the station a mission docks with). Stand-ins follow the usual distance zones, so far ones cost nothing (17.1 #3). |
| Real vessels | belts, each with a Warn when reached: early return in `ParsekFlight.SpawnVesselOrChainTipFromPolicy` (`ParsekFlight.cs:3592`), `GhostPlaybackLogic.SpawnFlagVesselsUpToUT` (`GhostPlaybackLogic.PartEvents.cs:1481`), `ParsekFlightSpawnHost.EvaluateAndApplyGhostChains` (`:64`), `SpawnTreeLeaves` (`:257`), `CoexistingTreeSiblingSpawn`, and the Warp-to / Fast-forward / Real Spawn Control / time-jump entry points (already greyed for a far watch, `CameraDroneIdentity.NotWhileWatchingFarText`). Each early return comes before any `rec.VesselSpawned` / `SpawnedVesselPersistentId` write. The flag event still draws on the ghost. |
| Ghost map ProtoVessels | `GhostMapPresence` keeps building its map ProtoVessels for ghosts (they are its own, stripped from every save, and the world's saves are refused anyway); the drone stays out of the map (far watch 12.1). |

### 9.3 Career, recording and UI

| What | Fence |
|---|---|
| Career | `GameStateRecorder` handlers drop events while Active (belt; the Cold return discards memory anyway); contracts and milestones keep the far-watch drone fences (`FarWatchCareerFencePatches`); route ticks and mission loops do not run (`ParsekScenario.cs:384-419` checks Active). |
| Recording | `FlightRecorder` start refused while Active (the drone is not recordable; belt). |
| Asteroids and comets | prefix on `ScenarioDiscoverableObjects`' spawn while Active (17.3 names the member). |
| Parsek UI | every action control greyed with "Not available while rewatching" (the far-watch greying sites, `CameraDroneIdentity.cs:27`, read Active too); Parsek windows other than Missions close on entry. |

---

## 10. Stepping, end hold, overlay

### 10.1 Which vessels W reaches

Pure `RewatchDecisions.NextMember(members, flying, current)`:
- `members`: the mission's vessel rows in Missions window order (`MissionVesselRowBuilder`), each mapped to the recordings that carry it; debris rows and foreign partner rows excluded.
- `flying`: members with an active ghost now that is not a stand-in. Any body, any distance (the drone goes there).
- W picks the next flying member after the current one, wrapping. One flying member: W does nothing.
- The filter `RewatchSession.IsSelectable(recordingIndex)` is ANDed into the watch-button predicates (`ParsekFlight.CanFarWatch` and the Watch-button enable path, `ParsekFlight.cs:2849-2992`), so the Recordings and Timeline W buttons, the map Watch and the marker menu reach members only and grey the rest; the global `HasActiveGhost` used by the seam's ghost listings (`ParsekTestCommandAddon.FarWatch.cs:240`, `EnterWatchMode.cs:161`) is left alone.
- `WatchModeController.CycleToNextWatchable`'s eligibility (`WatchModeController.cs:2569-2583`) uses `NextMember` in rewatch instead of the same-body and visual-range terms.

### 10.2 When a watched vessel's flight ends

The far watch's own end handling runs (the hold past a recording's end, a chain or switch continuation followed, the gap coast; reachable because nothing spawns, 9.2). Where it would end the watch (`EndFarWatchOnWatchExit`, `ParsekFlight.cs:3030`; the no-target exit, `WatchModeController.cs:3256`), in rewatch it asks `NextMember` instead: a flying member -> follow it; none flying but a member (debris included) starts later -> hold on the final scene (warp allowed) until it starts, then follow it if it is a W target, else keep holding; nothing left -> Ended.

### 10.3 End hold

`Ended` begins when no member, debris included, is still flying and none starts later (mission end = the largest end UT over all members). The drone holds at the last followed vessel's final scene (`HoldPastRecordingEnd`, `FarWatchController.Gaps.cs:575`), whose ghost is a stand-in when its ending was spawnable (9.2); time warp is set to 1x once (the player may warp again); the overlay adds "mission ended". The player leaves with `[` `]`, W* or a pause exit.

### 10.4 Overlay

`WatchModeController.BuildWatchOverlayTitleLines` (`WatchModeController.cs:1223`): in rewatch the head is `Rewatching: <mission>, <vessel>, T<sign><h:mm:ss>` (T+ from the mission's launch UT, T- before it), no distance; the hint line (`:1188`) reads `W next vessel  |  [ ] leave  |  V camera`; the far clause (`ParsekFlight.BuildFarWatchOverlayClause`, `:3015`) shows only the warp-limit reason. F2 hides the overlay and Parsek's windows while Active (stock's `GameEvents.onHideUI` / `onShowUI`; ruled for rewatch, rev 45; far watch unchanged).

---

## 11. Crash and quit recovery

`RewatchRecoveryAddon` (`[KSPAddon(Startup.MainMenu, false)]`, doing all its work synchronously in `Awake`, so it finishes before any load, the seam's `LoadGame` included; there is no MainMenu-startup addon in Parsek today, the `Startup.Instantly` `SaveFileLoadIntentAddon`, `SaveFileLoadIntent.cs:147`, is the nearest precedent). For each marker under `PluginData/Rewatch/`:
- Phase Restored, or a copy with no marker: sweep (delete copy and marker), Verbose.
- Phase Copying (a crash during 5.2): the real folder holds at most the entry save, an ordinary save of the current state; sweep, Info.
- Phase Ready or Restoring, `processSessionId` differs from this process (or the session is Idle in this process): an unfinished visit. Before restoring, check that the folder is still the visit's: every file that differs from the marker's digests or is not in the marker has a modified time at or after `startedUtc`. If yes, run 8.2 steps 2 to 7, log `[Rewatch] Recovered unfinished rewatch folder=<f> restored=<n> deleted=<m>` and show one screen message ("Your save was put back as it was before the rewatch"), an event that changed something. If not (the player restored a backup, or made a new career with the same name), Warn, keep the copy, do nothing.
- A marker whose save folder no longer exists: Warn, sweep.

With firewall 2 holding, the folder is already identical and the restore writes nothing. The harness's staging clears `PluginData/Rewatch/` when it stages a fresh save (so a lane killed mid-rewatch cannot restore its return point over the next lane's fixture), except in the two-boot lane shape (14.4), which keeps it on purpose.

---

## 12. UI changes (existing controls only)

| Control | Change | Rule check |
|---|---|---|
| Missions window, a mission's Watch button (`MissionsWindowUI.Interact.cs:126-211`) | At the Space Center: the greyed "Watch" placeholder (`:128-136`) becomes an enabled **Rewatch**. In flight with nothing of the mission flying: "Watch" greyed becomes **Rewatch**, greyed with the gate's reason. While rewatching: the rewatched mission's button is **W\*** (click leaves); every other mission's button is greyed "Not available while rewatching". | relabel and enable of an existing control |
| Profile window, a row's Time cell (`MissionProfileWindowUI.cs:537`) | Drawn as a label-styled button; click starts a rewatch from that row; the row's existing hover strip gains "Click the time to rewatch from here". Rows with no UT (NaN) and rows of another mission (`MissionProfileRows.cs:69`, `IsOtherMission`) stay labels. | an interaction on an existing cell, not a new surface, but CLAUDE.md's Mission Profile exception says "read-only tree": its text is amended in the same commit once the owner agrees (17.1 #1) |
| W buttons, Recordings tab and Timeline; map Watch; marker menu | members only while rewatching; greyed reason for the rest | existing controls |
| Every Parsek action control | greyed, "Not available while rewatching" | the far-watch greying sites |
| Pause menu Save / Load | greyed, same text | the far-watch pause patch |
| Watch overlay | rewatch text (10.4) | the existing overlay |

Every new hover string is inside `TooltipEchoBudgetTests`' budget for its surface.

---

## 13. Diagnostic logging

Tag `Rewatch` (new; `scripts/arch/log_tags.json` refreshed). Every transition and refusal logs one line:
- `Entry refused reason=<r> mission=<id>` (Info, rate-limited per reason).
- `Return point saved folder=<f> files=<n> bytes=<b> ms=<t> digest=<short>`.
- `World built startUT=<ut> lead=<s> vesselsRemoved=<n> alarmsRemoved=<n> drone=<pid>`.
- `Entering mission=<id> start=<launch|row:key> member=<rec>`; `Entering aborted reason=<bounce|ttl|scene>`.
- `Adopted drone=<pid> member=<rec>`; `Pre-start hold member=<rec> startUT=<ut>`.
- `Step from=<rec> to=<rec> via=<W|end|continuation|wait>`; `Stand-in ghost rec=<id> from=<ut> until=<ut|visit-end>` (Verbose, batch-counted per frame); `End hold member=<rec> endUT=<ut>`.
- `Save refused caller=<method>` (rate-limited per caller), `Write refused site=<site> path=<rel>` (Warn: a Parsek writer tried to write; a defect unless it is a belt that is expected to fire).
- `Spawn refused site=<site> rec=<id>` (Warn: a belt behind the forced no-spawn branch).
- `Leave reason=<r>`; `Return restore folder=<f> restored=<n> deleted=<m> unchanged=<k>`; `Fences lifted`; `Returned scene=<s> coldReason=rewatch-return`.
- `Recovered unfinished rewatch ...`, `Recovery skipped folder=<f> reason=<folder-changed-since|no-folder>` (11).

---

## 14. Tests

### 14.1 Unit tests (xUnit, headless)

`RewatchDecisions.EvaluateEntry` (every refusal and its order); `RewatchWorldBuilder.Build` on two fixture saves (vessel count, drone index and node problems none, UT, alarms 0, crew Available, PARSEK node byte-identical); `RewatchRestorePlan.Compute` (same, changed size, changed hash, missing, extra, `Backup/` extra and missing); the marker codec and every phase of the recovery decision (11), including "folder changed since" and "phase Copying"; the `RewatchLoadIntent` TTL and scene rules; `NextMember` (order, wrap, debris and partners skipped, stand-ins skipped, one member, none flying); the stand-in decision (spawnable end, later recording of the same vessel, ended before start UT); start UT for launch and for a Profile row (row to line to piece, other-mission rows refused); `LoadReconcilePolicy` new kind rank, table row and the `rewatch-return` cold reason; `FarWatchTransitions` new rows; `FarWatchDecisions.DecideWatchRequest` rewatch cell; `FarWatchPlayerVessel.Resolve` null with a drone and no ship; `CameraDrone.BuildDroneVesselNode` equals what `TryBuild` loaded before the split; the world OnSave writes the stashed node; the entry save uses the refreshing overload (a Parsek-only change made since the last save survives the round trip); the overlay text; the log lines.

### 14.2 Source gates

The rewatch write gate (9.1); `LoadReconcileWiringGateTests` with its pattern extended to `LoadGameCfg(` / `StartAndFocusVessel(` and the two new sites; `ParsekScenarioOnLoadStepOrderTests` for the RewatchWorld step table; `scripts/arch/far_watch_sites.toml` for the changed far-watch sites; `TooltipEchoBudgetTests` for the new strings; the arch ratchets re-pinned where the new module edges move them.

### 14.3 In-game tests (category `Rewatch`, FLIGHT)

Run inside a rewatch world by the lanes: only the drone is loaded; `GamePersistence.SaveGame` is refused and the folder digest is unchanged after a forced attempt through each overload; a flag event plays with no Flag vessel; a recording whose start is before the start UT draws; a superseded recording does not draw; a stand-in ghost exists for a recording that ended before the start UT; `RefuseWrite` refuses a `FileIOUtils` write to the save folder. And `RewatchRecovery` (MAINMENU): a planted Ready marker from another process session with one changed and one extra file is restored and removed; a planted marker whose folder changed before `startedUtc` is left alone.

### 14.4 Automated lanes (ids MRW-*, provisional; check open PR branches before claiming)

- **MRW-1** rewatch from launch at the Space Center (seam `Rewatch op=start tree=<handle> at=launch`): requires `Entering`, `Adopted`, `Pre-start hold`, a `Step via=W` to a second member, `Leave reason=Seam`, `restored=0 deleted=0`, `Returned scene=SPACECENTER coldReason=rewatch-return`; ledger oracle and save parse unchanged against the pre-entry save.
- **MRW-2** end hold: the mission's last member ends; requires `End hold`, a stand-in for a spawnable end, warp 1x, no `Leave` until the seam asks.
- **MRW-3** Profile-row start: `at=row:<key>` mid-mission; requires the row's member followed and an earlier leg drawn.
- **MRW-4** crash recovery (rev 45 requires it for step 6): a two-boot lane. Boot 1 enters a rewatch and ends the process without leaving (seam `Rewatch op=abandon`, test-only: `Application.Quit` with the leave path bypassed). Boot 2 starts the same install with the same save and the marker left in place; requires `Recovered unfinished rewatch ... restored=0` (or the restored count the lane planted with a deliberate write) and the save parse unchanged. 6a adds the two-boot lane shape to `run.py` (a second launch without re-staging); if that proves too large for 6a, it moves to its own PR before 6a merges, and the owner is told the proof is pending.
- **MRW-5** the bounce: a world whose drone node is invalid on purpose (seam test hook) bounces to the Space Center; requires `Entering aborted reason=bounce`, `restored=0`, saves working afterwards.
- A flight-start rewatch is not laned while 5.1 refuses a flight with Revert offered; a flight with nothing recording and no revert (a vessel loaded from the Tracking Station, auto-record off) is laned in 6b as MRW-6 if a fixture can produce it.
- Fixture: a committed mission with at least two flying members (a controlled child), debris, and a spawnable end; and a docking partner launched earlier for MRW-2's stand-in. Candidates are read from the committed fixture set at build time; a derived fixture if none fits.

### 14.5 Mutation checks

Break the SaveGame prefix (the lane's compare must red as `restored>0`), the world OnSave branch (a fenced write or a Warn appears), the RewatchWorld early return (a sweep line appears in the world), the forced no-spawn (a spawn-belt Warn appears), the restore's delete step (the extra-file unit cell reds), the recovery's folder-changed check (its unit cell reds).

---

## 15. Implementation phasing (step 6 and 7)

Step 6 lands as two PRs, each with a clean review and green lanes:
- **6a, the session core.** `RewatchSession` and its states with the Entering watchdog; gates; return point, marker phases and restore; world builder; `CameraDrone.BuildDroneVesselNode`; RewatchWorld load kind, the staged-list read, the world OnSave branch, the flight-ready gates; the SaveGame prefix and the file fences with the source gate; drone adoption with no ship, the pre-start hold and the rewatch rows of the far-watch tables (6.2), `FarWatchPlayerVessel.Resolve` null with its callers audited; scope, loop and forced no-spawn rules; member stepping by W (10.1, the pure part and the key); Leave by `[` `]` and seam; the cold return with the static audit (4); recovery addon; harness staging clearing `PluginData/Rewatch/` and the two-boot lane shape; seam `Rewatch op=start|stop|status|abandon`. Lanes MRW-1, MRW-4, MRW-5.
- **6b, the player surface.** Missions button relabel and W*, Profile Time cell (after 17.1 #1), button filters, stand-in ghosts, mission waits and end hold, overlay text, greyed controls and hover strings, pause-menu exits, windows closing, F2. Lanes MRW-2, MRW-3, and MRW-1 re-flown through `via=missions`.

Step 7 (watch lanes): `harness/lib/watchlane.py` gains a `rewatch` setup that replaces `MissionConfig` / `StartLoopPlayback` / the warps with `Rewatch op=start tree=<handle> at=<launch|row:<key>|ut:<UT>>` followed by `WarpToUT` to the scene's UT, and `make_watch_lane.py --rewatch`. Scenes past 200 km or at another body come from the far watch the rewatch already uses. A docking view is then a rewatch at the docking row. Proven by a generated lane flown unattended (screenshot and map dump) and one `--hold` on the operator's PC.

---

## 16. Edge cases

1. **A docking partner with no recording of its own** (a vessel from before Parsek, an asteroid) is not in the world and has no ghost; the docking ghost docks with nothing. Accepted: rewatch shows what was recorded (decided here; rev 45 left it open).
2. **The start UT is before the save's career start, or the mission was recorded in another save copy.** The world is built from today's save; bodies are where they were at that UT by their orbits. Nothing else is needed.
3. **A Re-Fly superseded part of the mission.** Playback shows the effective recordings, as the Recordings list does (rev 45; 7.1 step 3 supplies the rows).
4. **Warp above 50x.** Ghost models hide as today; the map shows the ghost. Unchanged.
5. **The mission's first member starts on another body** (a mission launched from the Mun). The drone's parking orbit is around that body.
6. **The player clicks Rewatch twice.** The second click finds `Preparing` and is ignored.
7. **The entry save or the copy fails** (disk full). Preparing deletes the partial copy and the marker and refuses with a screen message; the folder holds the entry save, an ordinary save of the current state.
8. **A stock path writes the save despite the prefix** (a mod calling a private writer). The restore puts the file back and logs a Warn naming it; the lane fails on `restored>0`.
9. **Modded installs** add their own scenario modules that may write files during the visit. Checked after step 7 on the modded installs; the restore is the backstop.
10. **Multiplayer**: a rival's mission is a mission like any other; later.
11. **A ghost needing a part that is not installed** has holes; the mission's hover adds "N parts not installed" (ruled, rev 45; 6b).
12. **The player opens the map before the first follow write.** The map camera is pointed at the watched ghost's marker on adoption (far watch 12.1).
13. **A stand-in whose vessel the player later flew without recording** (impossible today: auto-record is always on) would show at its recorded end, not where it is now. Accepted.

---

## 17. Open questions

### 17.1 For the owner (V)

Each has a recommended default that step 6 builds until he says otherwise.

1. **Starting from a Profile row: the click target.** Recommended: clicking the row's Time cell (hover "Click the time to rewatch from here"), with CLAUDE.md's Mission Profile exception amended from "read-only tree" to allow it. Alternatives: a click anywhere on the row; or no Profile start for now (launch only).
2. **Rewatch from a flight while stock still offers Revert to Launch or to the VAB.** Coming back reloads the flight, and stock then no longer offers those reverts. Recommended: greyed with "Go to the Space Center to rewatch: coming back would lose Revert". Alternative: allowed, and the reverts are lost (Parsek could try to carry stock's revert state across, but that is fragile).
3. **Ships that had already landed or parked before the moment you rewatch** (a station in orbit, a base on the Mun), and a vessel's last scene at the mission's end. Recommended: shown as ghosts where their recording ended, until a later recording of them takes over (this is what makes "a station it docks with is shown" and "the camera stays on the last vessel" work, since nothing becomes a real ship in the rewatch). Alternative: only ships actually flying at that moment are shown, so a docking station launched long before is missing and a landed lander disappears a few seconds after landing.
4. **Quit from the pause menu during a rewatch.** Recommended: the save is put back and the game closes (no loading screen into a scene you are leaving anyway). Alternative: come back to the starting scene first, then quit.

### 17.2 Decided here (with reason)

- The return point lives in `GameData/Parsek/PluginData/Rewatch/`, not under `saves/`: a folder under `saves/` with a `persistent.sfs` shows in the Load menu, and a copy inside the save folder would be walked by Parsek's own file collector.
- The restore is a per-file compare, not a blind copy-back: an untouched folder stays untouched (mtimes kept), and the compare's counts are the proof that the fences held.
- The marker has phases (Copying, Ready, Restoring, Restored) and a recovery restores only Ready or Restoring, and only when the folder is still the visit's: a half-finished clean-up can never roll back later play.
- `Backup/` is not copied, only listed: stock's backup history can be large and nothing in the visit may add to it.
- Disk refusal at 2x the folder size + 200 MB: the copy plus headroom for KSP's own logs.
- The world's crew are set Available in the world copy only, to keep stock's roster validation quiet.
- A docking partner with no recording is not shown (16.1).

### 17.3 Live checks (the first 6a flight answers them)

1. Stock accepts a Discovery-None Debris vessel as the active vessel of a fresh flight start, with the GoOffRails belt refusing its unpack.
2. A frame of the parked drone before the first follow write (6.3).
3. `ScenarioDiscoverableObjects`' spawn member name for the prefix (9.3).
4. `FlightGlobals.ClearToSave` with the drone active (only matters for the greyed stock buttons; saves are refused anyway).
5. The copy and compare time on a 40 MB career save.
