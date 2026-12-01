# Parsek Mission Rewatch - Design Document

*Design specification for Mission Rewatch mode: watching a committed mission again from its launch, or from a row of its Profile window, in a throwaway ghost-only world, then coming back to exactly where the player was.*

*Parsek is a KSP1 mod for time-rewind mission recording. Players fly missions, commit recordings to a timeline, rewind to earlier points, and see previously recorded missions play back as ghost vessels alongside new ones. This document is step 5 of the far-watch plan; it designs step 6 (Mission Rewatch mode) and the seam that step 7 (watch lanes) uses.*

**Status:** DESIGN, nothing built (2026-12-01). Built on far watch steps 0 to 4 and their follow-ups, all merged.
**Authority:** the owner-approved player design "Watching any ghost from launch to end" (rev 45, 2026-11-27) holds the player rules; this note cites them as "ruled". Owner rulings made since are marked "owner, <date>". This note changes no ruling. Where it fills a gap the rulings leave, it says "decided here" and gives the reason (17).
**Out of scope:** the drone and live follow (`docs/dev/design-far-watch.md`, whose section 15 lists what this note relies on); modded installs; multiplayer (a rival's recording plays the same way, later).
**Related docs:** `docs/dev/design-far-watch.md`, `docs/dev/design-load-restores-the-save.md` (load kinds), `docs/dev/design-mission-profile.md` (Profile rows), `docs/dev/design-save-format-policy.md`, `harness/README.md` -> "Watch lanes".
**Evidence base:** Parsek `origin/main` at `324250522`; KSP 1.12.5 `Assembly-CSharp` decompiled (`logs/decompile/spawnmap/full/`, umbrella root). Line numbers below are at that commit.

---

## 1. What the player sees

The player rules, restated as game rules (ruled unless marked):

| Situation | What happens |
|---|---|
| Missions window at the Space Center | Each mission's Watch button reads **Rewatch** and is enabled. Click: a loading screen, then a flight scene at the mission's launch moment, the camera on the launch vehicle on the pad. |
| Missions window in flight, a vessel of the mission is flying now | The button reads **Watch** and follows it live (far watch, unchanged). |
| Missions window in flight, nothing of the mission is flying | The button reads **Rewatch**. Greyed while this flight is being recorded, with the hover "Go to the Space Center to rewatch" (ruled; in practice every flight is recorded, so Rewatch is a Space Center action). |
| Profile window of a mission | Clicking a row's Time cell starts a rewatch a few seconds before that phase, burn or event, the camera on the mission vessel that row belongs to (owner, 2026-11-27: a rewatch starts at launch or at a Profile row; the click target is decided here, 17.2). |
| Tracking Station | No Rewatch (owner, 2026-11-27). |
| What is in the rewatched world | No real vessels: nothing to fly, switch to, recover, rename, dock with or target. The mission's own vessels are ghosts: every piece after each separation, its kerbals on EVA, its debris. Vessels it meets (a station it docks with) are ghosts. Every other flight of that time flies past as a ghost, as scenery (owner, 2026-11-24 and 2026-11-27: show all other ghosts around). |
| What plays | Every recording plays once, at its own time, as the Recordings list shows it today (Re-Fly results included). Loops do not repeat: a looping mission shows its original run (ruled, rev 45). Nothing spawns when a recording ends; no flags are planted (the ghost's flag still shows); no alarms fire; no asteroids or comets appear (ruled). |
| What you can do | Move the camera, toggle its mode with V, warp, pause, open the map, step between the mission's vessels, leave. |
| The W key | Steps to the next vessel of THIS mission that is flying at that moment, in the order the Missions window lists them; debris and partner vessels are skipped (owner, 2026-11-27). The W buttons in the Recordings tab and the Timeline, and Watch on a ghost's map icon, work for this mission's vessels only, and are greyed for the rest with "Not part of the mission you are rewatching". |
| A watched vessel's flight ends | The camera holds a few seconds, as today. If the vessel goes on as something else (the docked pair), the camera follows it; otherwise it moves to the next mission vessel still flying (ruled). |
| The mission reaches its end | The camera stays on the last vessel's final scene and time warp drops to 1x, until you leave (owner, 2026-11-24). |
| Overlay at the top | `Rewatching: <mission>, <vessel>, T+<time>` (T+ from the mission's launch) and the hint `W next vessel  \|  [ ] leave  \|  V camera`. F2 hides it (ruled). |
| Locked | Quicksave, quickload and autosave: off. Parsek's Rewind, Fast-forward, Re-Fly, Warp to, Loop, include boxes, renames, groups, Real Spawn Control and Settings: greyed with "Not available while rewatching". Recording: off. Career: frozen (contracts, milestones, funds, science, supply routes and mission loops do not run for Parsek). Parsek windows other than Missions close on entry (ruled). |
| Leaving | The mission's W* button, `[` or `]`, or any pause-menu exit (Space Center, Tracking Station, Revert, Main Menu, Quit). A loading screen, then you are back in the scene and at the moment you started from, with your save exactly as it was (ruled). |
| The game closes or crashes mid-rewatch | Your save is as it was when you entered. The next start checks for an unfinished rewatch and puts the return point back before any save is read (ruled). |
| When a rewatch cannot start | During a Re-Fly or while a merge is being finished; while a flight waits for its Merge or Discard choice; while this flight is being recorded; while the game cannot save; when the disk has too little free space for the return point (decided here, 17.2). The button is greyed with the reason. |

---

## 2. Worked example

Career save `c1` at UT 2,000,000, the player at the Space Center. Mission "Mun Express" (one tree) launched at UT 1,200,000: ascent (recording A), booster drop at UT 1,200,140 (debris D1), transfer and landing of the lander (A continues, chain piece A2), the transfer stage burns up later (B, a controlled child). Last recording ends at UT 1,450,000.

```
UT 2,000,000 (KSC)  Missions window: Mun Express [Rewatch]. Click.
  1. Gates pass (no Re-Fly, no merge journal, no pending tree, not recording, can save, disk ok).
  2. Return point: SaveGame("persistent"), then copy saves/c1/ (except Backup/) to
     GameData/Parsek/PluginData/Rewatch/c1/, digest written into the marker last.
     [Rewatch] Return point saved folder=c1 files=412 bytes=41.8MB digest=9f..
  3. World: read the just-written persistent.sfs, UT := 1,199,990 (launch - 10 s),
     every VESSEL removed, one drone VESSEL added (parked orbit of Kerbin),
     activeVesselIdx := 0, alarms removed. Arm RewatchLoadIntent.
     FlightDriver.StartAndFocusVessel(world, 0)  -> loading screen.
  4. ParsekScenario.OnLoad: kind RewatchWorld -> identity re-set, early return
     (no sweep, no reaper, no collector, no ledger recalc, no tree reload).
  5. Flight ready: the far watch adopts the drone, Following on A from its first
     point. Overlay "Rewatching: Mun Express, Mun Express, T-0:10".
UT 1,200,140  Booster drop. Camera stays on A. W -> B? B is not separate yet;
              D1 is debris, skipped. W does nothing new (one flying vessel).
UT 1,213,000  B separates (controlled child). W -> B; W again -> A.
UT 1,450,000  A2 lands. No later member: end hold on the lander, warp 1x,
              overlay "... T+69:26:40  mission ended".
[ ]           Leave: restore compares saves/c1/ to the return point:
              [Rewatch] Return restore folder=c1 restored=0 deleted=0 unchanged=412
              cold reload armed (reason rewatch-return) -> LoadScene(SPACECENTER)
UT 2,000,000 (KSC)  Cold OnLoad of the untouched save. Same funds, same everything.
```

---

## 3. Terminology

| Term | Meaning |
|---|---|
| Rewatch session | One visit: from the click to the end of the return load. Owned by `RewatchSession` (new, module Controllers). |
| Return point | A byte copy of the save folder taken at entry, plus a marker file, outside `saves/`. |
| Rewatch world | The in-memory `Game` the visit runs in: the current save with the clock set back, every vessel replaced by the drone. Never written anywhere. |
| Mission members | The mission's own recordings (its trees in `MissionStore`), as the Missions window's vessel rows list them. Debris and partner (foreign dock) recordings are members for drawing, not for W. |
| Scenery | Every other recording that draws at that time. Drawn, never selectable. |
| Start UT | Launch (the mission root's StartUT, `MissionsWindowUI.ResolveMissionRootRecordingIndex`, `MissionsWindowUI.Interact.cs:448`) or a Profile row's UT, minus a lead (10 s for launch, 5 s for a row). |

---

## 4. Mental model

Three firewalls, each sufficient on its own for one class of leak, so a miss in one is caught by the next:

1. **Memory firewall: the return is a Cold load.** Whatever the visit does to Parsek's static state (playback latches, spawn flags, ledger caches, staged lists) is thrown away, because the return load resets every save-scoped store and re-reads it from disk (`ResetSaveScopedSessionState`, `ParsekScenario.SessionReset.cs:56-138`; the inventory is gated by `SaveScopedSessionResetTests` and `scripts/arch/lifetimes.toml`). This is why the return is not an in-session load (rev 45 reviews).
2. **Disk firewall: nothing writes into the save folder during the visit.** A Harmony prefix refuses every `GamePersistence.SaveGame` overload (stock's flight-start save, autosave, quicksave, the exit saves, an unloaded-vessel switch, an alarm Jump, recovery), and Parsek's own writers are fenced at their chokepoints (9).
3. **Backstop: the return point.** On leaving, and at the first main menu after a crash, the folder is compared with the return point and put back file by file. With 2 holding, the compare finds nothing to restore; the log line says so, and the lanes require `restored=0 deleted=0` as the proof that firewall 2 held.

### 4.1 States

```
          click / seam                     flight ready, drone adopted
  Idle ---------------> Preparing -> Entering ----------------------------> Watching
   ^                      |  (refusal)  |  (load failed)                     |    |
   |                      v             v                                    |    v
   |<------------------ Idle <------- Restoring <-------- leave -------------+  Ended (end hold)
   |                                    |                                         |
   |                                    +----------- cold return load ------------+ (leave)
   +----------------- return scene ready (KSC or flight) <---- Returning <-------+
```

- `Preparing`: gates, entry save, copy, marker. Any failure returns to Idle with a screen message and nothing changed (the copy is deleted).
- `Entering`: `RewatchLoadIntent` armed, `StartAndFocusVessel` called. A failed load goes to `Restoring` (the folder may already have been touched by a stock path the prefix missed).
- `Watching` / `Ended`: in the world. `Ended` is the end hold.
- `Restoring`: compare and restore, delete the marker LAST.
- `Returning`: cold return load in flight; ends at the return scene's ready event, then Idle.

`RewatchSession.Active` is true from `Entering` to the end of `Returning`. Every fence in 9 reads it.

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
| FLIGHT and `FlightGlobals.ClearToSave() != CLEAR` | stock's own reason text |
| A watch (near or far) is running | ended first, not refused (the click means "rewatch instead") |
| Free disk below 2x the folder size + 200 MB | "Not enough free disk space to rewatch" |
| The mission has no member with a trajectory | "Nothing of this mission was recorded" |
| A rewatch marker from an earlier visit is still present | "A previous rewatch is still being undone" (should never show: 11 restores it first) |

### 5.2 Return point

1. `GamePersistence.SaveGame(HighLogic.CurrentGame, "persistent", folder, SaveMode.OVERWRITE)`: the save the player would get from an ordinary scene change. In flight this needs `ClearToSave` (5.1). This is the last write the visit makes to the real folder.
2. Copy `saves/<folder>/` to `<KSP>/GameData/Parsek/PluginData/Rewatch/<folder>/`: every file except under `Backup/` (stock's backup history, which can be large and which nothing in the visit may add to; its file NAMES are listed so a new one is deleted on return). `PluginData` is never scanned by KSP's GameDatabase and is not under `saves/`, so the copy never appears in the Load menu (decided here, 17.2).
3. Write `rewatch-marker.cfg` beside the copy, last: `saveFolder`, `processSessionId` (`ParsekProcess.ProcessSessionId`), `startedUtc`, the return target (`scene = SPACECENTER | FLIGHT`, and for FLIGHT the active vessel's pid and guid), the mission tree ids, the drone pid and guid (6.1), and a per-file digest list (relative path, size, SHA-1). A marker with no digest list is incomplete and is treated as "no rewatch" (the copy is then deleted).

Size: a career save measured 30 to 45 MB (umbrella `Kerbal Space Program/saves/`), a copy takes well under a second on the operator PC. Measured on the first lane (`[Rewatch] Return point saved ... ms=`).

### 5.3 The world builder (pure `RewatchWorldBuilder.Build(ConfigNode game, RewatchWorldSpec spec)`)

Input is the ConfigNode of the persistent.sfs just written (read back from disk, so it is exactly the return point). Edits, all on a copy:
- `GAME/FLIGHTSTATE/UT` := start UT (reuses `RewindLauncher.WindBackFlightStateUT`, `RewindLauncher.cs:929-955`).
- Remove every `FLIGHTSTATE/VESSEL` (reuses `StripRewindSaveVessels`, `:959-1010`), then add the drone node (6.1) and set `activeVesselIdx = 0`.
- `SCENARIO name=AlarmClockScenario`: drop every alarm child (no alarm fires for a vessel that is not there).
- Crew: every kerbal whose vessel was removed is set Available in the world copy, so stock's roster check at load does not mark them Missing (decided here; the world is thrown away, this only keeps stock quiet).
- Everything else, the PARSEK node included, is kept as is: Parsek does not read it in the world (7), and keeping it means nothing in Parsek sees a "missing" node.

The builder is pure and unit-tested on fixture saves: vessel count 1, the drone index, UT, alarms 0, the PARSEK node byte-identical.

### 5.4 The load

`RewatchLoadIntent.Arm(sessionId)` (load-transition lifetime), then `GamePersistence.LoadGameCfg(worldNode, "persistent", true, false)` to build the `Game` in memory, and `FlightDriver.StartAndFocusVessel(world, 0)`. FLIGHT is the one scene start that does not re-read `persistent.sfs` from disk (`FlightDriver.cs:1135-1141`, `:197`), so the world never touches the folder on the way in. From flight, the scene request goes through `SceneExitInterceptor`'s bypass token (`SceneExitInterceptor.cs:925-940`) so the flight-exit handling (`SafeWritePersistent`, the merge flow) does not run on the way out of the player's flight: the flight was just saved in 5.2 and nothing was recording. The new call site is registered in `LoadReconcilePolicy.KnownLoadInitiators` (`LoadReconcilePolicy.cs:246-285`).

---

## 6. In the world: the drone and the follow

### 6.1 The drone in the world file

`CameraDrone.TryBuild` (`CameraDrone.cs:356`) builds and loads a drone at runtime beside the ship. The world needs it in the node before the load, so lines 371-380 are split into a pure `CameraDrone.BuildDroneVesselNode(body, orbit, ut)` that `TryBuild` and the world builder both call (same `ApplyDroneNodeFlags`, `BuildDiscoveryNode`, `DescribeNodeProblems`). The world's drone is parked on a circular orbit of the start body clear of its atmosphere and terrain (Kerbin: 120 km) and moved to the ghost by the first follow write (6.3). Its pid and guid are fixed when the node is built and written into the marker.

`CameraDroneIdentity.ClearOnLoad` runs on every OnLoad (`ParsekScenario.cs:1066`). For the RewatchWorld kind it is followed at once by `CameraDroneIdentity.SetDrone(pid, guid)` from the session, before any vessel loads, so `GhostVesselLoadedInertPatch` makes the drone inert and the `GoOffRails` belt holds it (`GhostVesselLoadPatch.cs:536-541`). Live check (17.3): that `ScenarioModule.OnLoad` runs before stock loads the active vessel at flight start; if it does not, the inert patch also accepts the session's pid and guid directly.

The flight-ready leftover-drone check (`ParsekFlight.cs:2296`, `LogDronesLeft`) skips the session's drone.

### 6.2 Adoption, no ship

New entry `FarWatchController.AdoptRewatchDrone(memberIndex)`: from Idle straight to Following with `ship = null`, no Spawning, no HandoverOut, no autosave stop (saves are refused by 9 anyway), no ship camera capture. A `rewatch` flag on the controller changes the ship-dependent paths, each named in the far-watch code map:

| Path | Far watch | Rewatch |
|---|---|---|
| `EvaluateAdmission`, `CheckReturnAndRecheck`, `CheckShipStructure`, the 150 km hand-back (`FarWatchController.cs:209`, `:354`, `:1023`, `:1399-1410`) | ship checks | skipped (no ship) |
| `RequestEnd` -> `BeginHandoverBack` (`:1662`, `:1693`) | back to the ship | `RewatchSession.Leave(reason)` (8) |
| `UpdateHandoverBack` (`:862`, returns at once with no ship) | | never entered |
| `ResolveAbort` (`:1906`) | waits for the scene exit with no ship | `Leave(Aborted)` |
| `HandBackThenNearWatch`, `MissionCopyStep.HandBackNear` (`FarWatchController.Gaps.cs:707`), `ShouldHandBackForDistance` | near watch takes over | never (the drone is the only vessel; a near watch would park the camera beside it) |
| `ArmEndSpawnSwitch`, `TryHoldForEndSpawn`, `UpdateMissionCopyAfterHold`, `TryCycleToNewerMissionCopyInFarWatch` | | off (nothing spawns, loops do not repeat) |
| `FarWatchPlayerVessel.Resolve` (`Recording/FarWatchPlayerVessel.cs:15`) | the ship | null; its 19 callers already handle null as "no ship" (the overlay drops the distance; the end-spawn blocker check finds nothing) |

### 6.3 Follow

Unchanged from far watch: the drone follows the watched ghost by recording state and effective UT, across SOI changes, above terrain, holds past a recording's end, coasts a gap (design-far-watch 6.3, 13 #16, the gap coast). The first write moves the drone from its parking orbit to the ghost; it is the "first write's jump" the follow already logs apart. Live check: whether the scene shows a frame of the parked drone before the first write (17.3); if it does, the camera is attached only after it.

---

## 7. Parsek's load in the world: kind RewatchWorld

`LoadReconcilePolicy.ClassifyEarly` gains a first-ranked kind, `RewatchWorld`, true while `RewatchLoadIntent` is armed for the current session; it is consumed (scene-checked FLIGHT) by that OnLoad. `ParsekScenario.OnLoad` for this kind:
1. Classifies and logs (`[LoadPolicy] Load classified: RewatchWorld`).
2. `CameraDroneIdentity.ClearOnLoad`, then the session's `SetDrone` (6.1).
3. Returns, the way the inert path returns (`ParsekScenario.cs:1049-1059`).

Nothing else runs: no prologue backup or staging-dir sweep, no crew / group / rewind staging load, no handoff step A or B, no tree load, no ledger recalc or KSP patch, no optimizer, no collectors, no sweeps, no reaper, no journal finisher, no test-batch reconcile, no `VesselNameStore.ApplyAll`, no `GameStateRecorder` baseline. Memory is the source of truth for playback; the recordings, missions and names are already in memory (Cold loads read sidecars eagerly, `ParsekScenario.TreeLoad.cs:28`). `LoadReconcilePolicy.Decide` gets a RewatchWorld cell for every state category: "Memory, untouched". `LoadReconcilePolicyTests` cover the new kind's rank and table row.

`ParsekScenario.OnSave` in the world writes the node it was loaded with, verbatim (`WriteInertGameModeNode` shape, `ParsekScenario.cs:494-505`), and nothing else. It never runs, because stock's saves are refused (9), but if a path calls it, it writes nothing new.

The in-session handoff captured by the player scene's `OnDestroy` on the way in is dropped by the RewatchWorld load (reason `rewatch-world`), and the world's own `OnDestroy` capture is dropped by the Cold return.

---

## 8. Leaving

### 8.1 Triggers

All funnel into `RewatchSession.Leave(reason)` (`RewatchLeaveReason`: PlayerStop, MissionButton, PauseMenuExit, Revert, Recover, Quit, Aborted, Seam):
- `[` `]` (`ParsekFlight.HandleInput`, `ParsekFlight.cs:2669`, routed to Leave in rewatch).
- The mission's W* button (`MissionsWindowUI.PressMissionWatch`, `MissionsWindowUI.Interact.cs:160`).
- Pause menu: Space Center, Tracking Station, Revert (both), Main Menu, Quit. Patched like the far watch's pause menu (`Patches/FarWatchPauseMenuPatch.cs`): in rewatch their click calls Leave instead of the stock action; Save and Load are greyed with "Not available while rewatching". Main Menu restores the folder (8.2), clears the marker and goes to the main menu (the main-menu transition already makes the next load Cold); Quit restores, clears the marker and quits. Both end the visit without a return load (decided here, 17.2).
- The far watch's abort (drone destroyed, ghost gone with no member left): Leave(Aborted).

### 8.2 Restore (pure decision `RewatchRestorePlan.Compute(markerDigests, currentListing)`, I/O shell `RewatchReturnPoint.Restore`)

1. List the save folder (the same walk as the copy, `Backup/` names included).
2. For each file in the marker: missing or a different size or SHA-1 -> copy back from the return point. Same -> leave it (no write, mtime kept).
3. Each file not in the marker -> delete it.
4. One log line: `[Rewatch] Return restore folder=<f> restored=<n> deleted=<m> unchanged=<k>` (Warn when n + m > 0, naming the first 5 paths; that is a fence miss and a defect).
5. Delete the copy, then the marker, last. A crash in 1 to 5 leaves the marker, so the next start repeats the restore (idempotent).

### 8.3 Cold return load

The return is Cold by construction, not by luck: the session sets the main-menu reset's flags (`initialLoadDone = false`, `lastSaveFolder = null`, the clears `OnMainMenuTransition` does, `ParsekScenario.SceneTransitions.cs:257-293`) through one shared helper, with a new cold reason `rewatch-return` (`LoadReconcilePolicy.ResolveColdReason`, `:343-358`). Then:
- Return to KSC: `HighLogic.LoadScene(SPACECENTER)` through the interceptor bypass; `SpaceCenterMain.Start` reads the restored `persistent.sfs` from disk, its OnLoad is Cold, and its own save afterwards is the ordinary KSC save.
- Return to FLIGHT: `GamePersistence.LoadGame("persistent", folder, true, false)`, then `FlightDriver.StartAndFocusVessel(game, idx)` with idx the vessel whose pid and guid the marker names (the active vessel at entry); OnLoad is Cold. Registered in `KnownLoadInitiators`.

`Returning` ends at the return scene's ready event (`OnFlightReady` / KSC `Start`) with `[Rewatch] Returned scene=<s> coldReason=rewatch-return`.

---

## 9. Fences while Active

| What | Fence | Precedent |
|---|---|---|
| Every stock save (flight start `FlightDriver.PostInit` `FlightDriver.cs:888-904`, autosave `FlightAutoSave.cs:210`, F5 `QuickSaveLoad.cs:644`, pause exits `PauseMenu.cs:1781-1785`, unloaded switch `FlightGlobals.cs:2689`, alarm Jump, recovery) | Harmony prefix on the `GamePersistence.SaveGame` overloads: refuse while Active, one rate-limited Info line per caller | none (new); far watch stops autosave instead |
| F9 / quickload / pause Load | refused, greyed "Not available while rewatching" | far watch 9.2-9.3 |
| Parsek file writes | one check `RewatchSession.RefuseWrite(site)` at `FileIOUtils.SafeWriteConfigNode` / `SafeWriteBytes` / `SafeMove` / `CopyDirectory` / `DeleteSaveSidecarLoadMeta` (`LogIO/FileIOUtils.cs`), `SidecarFileCommitBatch` commit and `TryDeleteUnretained`, `ParsekFileCollector.Run`, `RecordingFileJanitor`, `ParsekSettingsPersistence` save; the return point's own I/O uses a separate writer that is the one exemption | GUI mock write-set gate |
| Source gate | `scripts/grep-audit-rewatch-writes.ps1`: every `File.`, `Directory.`, `SaveGame(` site under `Source/Parsek` is a fenced chokepoint or in `scripts/rewatch-writes-allowlist.txt` with a reason; run by `GrepAuditTests` (managed fallback on Linux) | `grep-audit-ers-els.ps1` |
| Real vessels | early return in `ParsekFlight.SpawnVesselOrChainTipFromPolicy` (`ParsekFlight.cs:3592`), `GhostPlaybackLogic.SpawnFlagVesselsUpToUT` (`GhostPlaybackLogic.PartEvents.cs:1481`), `ParsekFlightSpawnHost.EvaluateAndApplyGhostChains` (`:64`), `CleanupOrphanedSpawnedVessels` (`:353`), `SpawnTreeLeaves` (`:257`), `CoexistingTreeSiblingSpawn`, and the Warp-to / Fast-forward / Real Spawn Control / time-jump entry points (already greyed for a far watch, `CameraDroneIdentity.NotWhileWatchingFarText`). The early return comes before any `rec.VesselSpawned` / `SpawnedVesselPersistentId` write. | far watch greying |
| Playback scope | `ParsekFlightPlaybackHost.cs:1674-1690`: in rewatch every recording counts as in replay scope (BUG-B's `PlaybackScopeTracker` latch is bypassed, never written), so a station launched before the start UT and a mission's earlier legs at a Profile-row start both draw | |
| Loops | every recording plays once at its own time: loop and mission loop-unit playback off while Active (the rewatched mission included) | rev 45 |
| Career | `GameStateRecorder` handlers drop events while Active (belt; the Cold return discards memory anyway); contracts and milestones keep the far-watch drone fences (`FarWatchCareerFencePatches`); route ticks and mission loops do not run (`ParsekScenario.cs:384-419` checks Active) | far watch 10 |
| Recording | `FlightRecorder` start refused while Active (the drone is not recordable; belt) | far watch 7.4 |
| Asteroids and comets | prefix on `ScenarioDiscoverableObjects`' spawn while Active (17.3 checks the member name) | |
| Parsek UI | every action control greyed with "Not available while rewatching" (the far-watch greying sites, `CameraDroneIdentity.cs:27`, read Active too); Parsek windows other than Missions close on entry | far watch 12.2 |

---

## 10. Stepping, end hold, overlay

### 10.1 Which vessels W reaches

Pure `RewatchDecisions.NextMember(members, flying, current)`:
- `members`: the mission's vessel rows in Missions window order (`MissionVesselRowBuilder`), each mapped to the recordings that carry it; debris rows and foreign partner rows excluded.
- `flying`: members with an active ghost now. Any body, any distance (the drone goes there).
- W picks the next flying member after the current one, wrapping. One flying member: W does nothing (no message).
- The same filter, `RewatchSession.IsSelectable(recordingIndex)`, is ORed into `ParsekFlight.HasActiveGhost` / `IsGhostOnWatchableBody` / `IsGhostWatchableAtRange` / `CanFarWatch` (`ParsekFlight.cs:2849-2992`), so the Recordings and Timeline W buttons, the map Watch and the marker menu reach members only and grey the rest. In rewatch every W maps to `FollowInFarWatch`.
- `WatchModeController.CycleToNextWatchable`'s eligibility (`WatchModeController.cs:2569-2583`) uses `NextMember` in rewatch instead of the same-body and visual-range terms.

### 10.2 When a watched vessel's flight ends

The far watch's own end handling (the hold past a recording's end, a chain or switch continuation followed, the gap coast) runs unchanged. When it would end the watch (`EndFarWatchOnWatchExit`, `ParsekFlight.cs:3030`; the no-target exit, `WatchModeController.cs:3256`), in rewatch it instead asks `NextMember`: a flying member -> follow it; none flying but a member starts later -> hold on the final scene (warp allowed) until it starts, then follow it; none left -> Ended.

### 10.3 End hold

`Ended`: the drone holds at the last vessel's final scene (`HoldPastRecordingEnd`, `FarWatchController.Gaps.cs:575`), time warp is set to 1x once and the far watch's warp ceiling keeps it at 1x (`FarWatchController.Warp.cs`), the overlay adds "mission ended". The player leaves with `[` `]`, W* or a pause exit. Mission end = the largest end UT over the members, debris included (a ghost still falling is part of the final scene).

### 10.4 Overlay

`WatchModeController.BuildWatchOverlayTitleLines` (`WatchModeController.cs:1223`): in rewatch the head is `Rewatching: <mission>, <vessel>, T<sign><h:mm:ss>` (T+ from the mission's launch UT, T- before it), no distance; the hint line (`:1188`) reads `W next vessel  |  [ ] leave  |  V camera`; the far clause (`ParsekFlight.BuildFarWatchOverlayClause`, `:3015`) shows only the warp-limit reason. F2 hides the overlay and Parsek's windows while Active (stock's `GameEvents.onHideUI` / `onShowUI`; decided here that this applies to rewatch only, as ruled; far watch is unchanged).

---

## 11. Crash and quit recovery

`RewatchRecoveryAddon` (`[KSPAddon(Startup.MainMenu, false)]`; precedent `SaveFileLoadIntentAddon`, `SaveFileLoadIntent.cs:147`): at every main menu, any marker under `PluginData/Rewatch/` whose `processSessionId` differs from this process, or any marker at all once the session is Idle, is an unfinished visit. It runs the restore of 8.2 for that folder, logs `[Rewatch] Recovered unfinished rewatch folder=<f> restored=<n> deleted=<m>`, deletes copy and marker, and shows one screen message ("Your save was put back as it was before the rewatch"), an event that changed something. A marker whose save folder no longer exists is deleted with a Warn. A marker with no digest list (a crash during 5.2) only deletes the partial copy: the real folder was not touched after the entry save.

The main menu runs before any save can be loaded, so no load reads a folder the visit touched. With firewall 2 holding, the folder is already identical and the restore writes nothing.

---

## 12. UI changes (existing controls only)

| Control | Change | Rule check |
|---|---|---|
| Missions window, a mission's Watch button (`MissionsWindowUI.Interact.cs:126-211`) | At the Space Center: the greyed "Watch" placeholder (`:128-136`) becomes an enabled **Rewatch**. In flight with nothing of the mission flying: "Watch" greyed becomes **Rewatch**, greyed with the gate's reason. While rewatching: the rewatched mission's button is **W\*** (click leaves); every other mission's button is greyed "Not available while rewatching". | relabel and enable of an existing control (D1) |
| Profile window, a row's Time cell (`MissionProfileWindowUI.cs:537`) | Drawn as a label-styled button; click starts a rewatch from that row; the row's existing hover strip gains "Click the time to rewatch from here". Rows with no UT (NaN) stay labels. | an interaction on an existing cell, not a new surface; the owner ruled the Profile row as an entry (2026-11-27). Flagged for the owner in 17.1. |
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
- `Entering mission=<id> start=<launch|row:key> member=<rec>`.
- `Adopted drone=<pid> member=<rec> first write jump=<m>`.
- `Step from=<rec> to=<rec> via=<W|end|continuation>`; `End hold member=<rec> endUT=<ut>`.
- `Save refused caller=<method>` (rate-limited per caller), `Write refused site=<site> path=<rel>` (Warn: a Parsek writer tried to write; a defect unless the site is the return point's).
- `Spawn refused site=<site> rec=<id>` (Verbose, batch-counted per frame).
- `Leave reason=<r>`; `Return restore folder=<f> restored=<n> deleted=<m> unchanged=<k>`; `Returned scene=<s> coldReason=rewatch-return`.
- `Recovered unfinished rewatch ...` (11).

---

## 14. Tests

### 14.1 Unit tests (xUnit, headless)

`RewatchDecisions.EvaluateEntry` (every refusal and its order); `RewatchWorldBuilder.Build` on two fixture saves (vessel count, drone index and node problems none, UT, alarms 0, crew Available, PARSEK node byte-identical); `RewatchRestorePlan.Compute` (same, changed size, changed hash, missing, extra, `Backup/` extra); marker codec round trip and the incomplete-marker rule; `NextMember` (order, wrap, debris and partners skipped, one member, none flying); start UT for launch and for a Profile row (row to line to piece); `LoadReconcilePolicy` new kind rank, table row and the `rewatch-return` cold reason; `CameraDrone.BuildDroneVesselNode` equals what `TryBuild` loaded before the split; the overlay text; the log lines.

### 14.2 Source gates

The rewatch write gate (9); `LoadReconcileWiringGateTests` for the two new `LoadGame`/`StartAndFocusVessel` sites; `TooltipEchoBudgetTests` for the new strings; the arch ratchets re-pinned where the new module edges move them.

### 14.3 In-game tests (category `Rewatch`, FLIGHT)

Run inside a rewatch world by the lanes: only the drone is loaded; `GamePersistence.SaveGame` is refused and the folder digest is unchanged after a forced `SaveGame` attempt; a flag event plays with no Flag vessel; a recording whose start is before the start UT draws; `RefuseWrite` refuses a `FileIOUtils` write to the save folder. And at the main menu (category `RewatchRecovery`, MAINMENU): a planted marker from another process session with one changed and one extra file is restored and removed.

### 14.4 Automated lanes (ids MRW-*, provisional; check open PR branches before claiming)

- **MRW-1** rewatch from launch at the Space Center (seam `Rewatch op=start tree=<handle> at=launch`): requires `Entering`, `Adopted`, a `Step` by W to a second member, `Leave reason=Seam`, `restored=0 deleted=0`, `Returned scene=SPACECENTER coldReason=rewatch-return`; ledger oracle and save parse unchanged against the pre-entry save.
- **MRW-2** end hold: the mission's last member ends; requires `End hold`, warp 1x, no `Leave` until the seam asks.
- **MRW-3** Profile-row start: `at=row:<key>` mid-mission; requires the row's member followed and an earlier leg drawn.
- **MRW-4** recovery: enter, then the seam's `Rewatch op=abandon` exits the process without leaving (Application.Quit with the leave path bypassed, test-only); the next boot's main menu requires `Recovered unfinished rewatch ... restored=0` and the save parse unchanged. Needs a two-boot lane shape; if the harness has none, the in-game `RewatchRecovery` test is the proof and the lane is owed.
- **MRW-5** rewatch from a flight with nothing recording: returns to FLIGHT on the same vessel (`Returned scene=FLIGHT`), vessel pid and position unchanged.
- Fixture: a committed mission with at least two flying members (a controlled child) and debris. Candidates are read from the committed fixture set at build time; a derived fixture if none fits.

### 14.5 Mutation checks

Break the SaveGame prefix (the lane's digest compare must red as `restored>0`), the RewatchWorld early return (a sweep line appears in the world), the spawn gate (a spawned vessel appears), the restore's delete step (the extra-file unit cell reds).

---

## 15. Implementation phasing (step 6 and 7)

Step 6 lands as two PRs, each with a clean review and green lanes:
- **6a, the session core.** `RewatchSession` and its states; gates; return point, marker and restore; world builder; `CameraDrone.BuildDroneVesselNode`; RewatchWorld load kind and the early return; the SaveGame prefix and the file fences with the source gate; drone adoption with no ship and the `rewatch` far-watch flag; scope and loop rules; spawn fences; Leave by `[` `]` and seam; the cold return; recovery addon; seam `Rewatch op=start|stop|status|abandon`. Lanes MRW-1 (with a plain W step), MRW-4, MRW-5.
- **6b, the player surface.** Missions button relabel, Profile Time cell, W member stepping and the button filters, end hold, overlay text, greyed controls and hover strings, pause-menu exits, windows closing, F2. Lanes MRW-2, MRW-3, and MRW-1 re-flown through `via=missions`.

Step 7 (watch lanes): `harness/lib/watchlane.py` gains a `rewatch` setup that replaces `MissionConfig` / `StartLoopPlayback` / the warps with `Rewatch op=start tree=<handle> at=<launch|row:<key>|ut:<UT>>` followed by `WarpToUT` to the scene's UT, and `make_watch_lane.py --rewatch`. Scenes past 200 km or at another body come from the far watch the rewatch already uses. A docking view is then a rewatch at the docking row. Proven by a generated lane flown unattended (screenshot and map dump) and one `--hold` on the operator's PC.

---

## 16. Edge cases

1. **The mission has a docking partner with no recording of its own** (a vessel from before Parsek, an asteroid). It is not in the world (every vessel is removed) and not a ghost; the docking ghost docks with nothing. Accepted: rewatch shows what was recorded (decided here; rev 45 left it open, 17.1).
2. **The start UT is before the save's career start, or the mission was recorded in another save copy.** The world is built from today's save; bodies are where they were at that UT by their orbits. Nothing else is needed.
3. **A Re-Fly superseded part of the mission.** Playback shows the effective recordings, as the Recordings list does (rev 45).
4. **Warp above 50x.** Ghost models hide as today; the map shows the ghost. Unchanged.
5. **The mission's first member starts on another body** (a mission launched from the Mun). The drone's parking orbit is around that body.
6. **The player clicks Rewatch twice.** The second click finds `Preparing` and is ignored.
7. **The entry save fails** (disk full mid-copy). Preparing deletes the partial copy and refuses with a screen message; the folder holds the entry save, which is an ordinary save of the current state.
8. **A stock path writes the save despite the prefix** (a mod calling a private writer). The restore puts the file back and logs a Warn naming it; the lane fails on `restored>0`.
9. **Modded installs** add their own scenario modules that may write files during the visit. Checked after step 7 on the modded installs; the restore is the backstop.
10. **Multiplayer**: a rival's mission is a mission like any other; later.
11. **A ghost needing a part that is not installed** has holes; the mission's hover adds "N parts not installed" (ruled, rev 45; 6b).
12. **The player opens the map before the first follow write.** The map camera is pointed at the watched ghost's marker on adoption (far watch 12.1).

---

## 17. Open questions

### 17.1 For the owner (V)

1. **Starting from a Profile row: the click target.** Recommended: clicking the row's Time cell (hover "Click the time to rewatch from here"). Alternatives: a click anywhere on the row; or no Profile start in step 6 (launch only). Built on the recommended default unless V says otherwise.
2. **Rewatch from flight returns to the same flight by a full reload of that flight** (a loading screen, the vessel back where it was, its scene state as at the entry save). Recommended: yes, as ruled ("back to the scene and moment you started from"). The alternative, returning to the Space Center from a flight start, is simpler but not what was ruled.
3. **A docking partner with no recording of its own** (16.1): recommended, not shown.

### 17.2 Decided here (with reason)

- The return point lives in `GameData/Parsek/PluginData/Rewatch/`, not under `saves/`: a folder under `saves/` with a `persistent.sfs` shows in the Load menu, and a copy inside the save folder would be walked by Parsek's own file collector.
- The restore is a per-file compare, not a blind copy-back: an untouched folder stays untouched (mtimes kept), and the compare's counts are the proof that the fences held.
- `Backup/` is not copied, only listed: stock's backup history can be large and nothing in the visit may add to it.
- Disk refusal at 2x the folder size + 200 MB: the copy plus headroom for KSP's own logs.
- The world's crew are set Available in the world copy only, to keep stock's roster validation quiet.
- Main Menu and Quit from the pause menu end the visit without a return load: restore, clear the marker, then do what the player asked.
- F2 hides the rewatch overlay and Parsek's windows (ruled for rewatch, rev 45); the far watch is unchanged.

### 17.3 Live checks (the first 6a flight answers them)

1. `ScenarioModule.OnLoad` order relative to the active vessel's load at a `StartAndFocusVessel` flight start (6.1).
2. Stock accepts a Discovery-None Debris vessel as the active vessel of a fresh flight start, with the GoOffRails belt refusing its unpack.
3. A frame of the parked drone before the first follow write (6.3).
4. `ScenarioDiscoverableObjects`' spawn member name for the prefix (9).
5. `FlightGlobals.ClearToSave` with the drone active (only matters for the greyed stock buttons; saves are refused anyway).
6. The copy and compare time on a 40 MB career save.
