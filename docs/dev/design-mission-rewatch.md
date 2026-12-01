# Parsek Mission Rewatch - Design Document

*Design specification for Mission Rewatch mode: from the Space Center, watch a committed mission again from its launch, in watch-only mode, then come back to exactly where you were.*

*Parsek is a KSP1 mod for time-rewind mission recording. Players fly missions, commit recordings to a timeline, rewind to earlier points, and see previously recorded missions play back as ghost vessels alongside new ones. This document is step 5 of the far-watch plan and designs Mission Rewatch, built bottom up in three steps (8).*

**Status:** DESIGN rev 4, nothing built (2026-12-01). Rev 4 replaces revs 1-3 (a throwaway all-ghost world built from today's save), which the owner rejected on 2026-12-01 01:45Z ("i don't like this design for rewatch as an alternate universe in which everything is a ghost; especially if ghosts go missing after real vessels are spawned"). Rev 4 follows the owner's own model of 2026-12-01 10:23Z and his answers that morning (9).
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
| Press Rewatch | Your save is copied. Loading screen: the mission's launch save, as Rewind-to-Launch loads it, then a flight scene 10 seconds before liftoff, like a countdown: the mission's launch vehicle stands on the pad as a ghost (drawn at its first recorded pose) with the camera on it (owner, 2026-12-01 10:29Z). Far watch is on from the start: there is no ship of yours, so there is no near watch and nothing to hand back to. |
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

New far-watch entry `FarWatchController.AdoptRewatchDrone(rootIndex)` with a new transition `Idle -> Following` (trigger `RewatchAdopt`): `ship = null`, no hand-over out, the input lock set, the staging stack hidden. The session sets the clock to the root's start UT minus 10 s on entry (Rewind-to-Launch's own lead is 15 s, `RecordingStore.RewindToLaunchLeadTimeSeconds`, and time passes at the rewound Space Center), and until the start UT the root's ghost is drawn standing at its first recorded point, with the drone on it: the countdown (owner, 2026-12-01 10:29Z; log `Countdown startUT=<ut> holdFrom=<ut>`). If the ghost cannot be drawn yet, the entry retries every frame (the direct far start's one-shot failure path ends the watch, `FarWatchController.cs:759-763`, so it is not used). With `rewatch` set, every ship path is off and every "end the watch" path goes to `RewatchSession.Leave` instead of the hand-back: the admission and return checks, the 190 km takeover and 150 km hand-back, `BeginHandoverBack`, `ResolveAbort`, the near-watch hand-back decision (`FarWatchDecisions.DecideWatchRequest` gets a rewatch cell: always follow), the end-spawn switch (a spawned real craft does not take the camera). `FarWatchPlayerVessel.Resolve` returns null while a drone exists with no ship (today it returns the drone), and its callers are checked for null (`scripts/arch/far_watch_sites.toml` updated with them).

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

Tag `Rewatch`: `Entry refused reason=<r> mission=<id>` (Info, rate-limited); `Return point saved folder=<f> files=<n> bytes=<b> ms=<t>`; `Rewinding mission=<id> root=<rec> save=<name>`; `Entering drone=<pid> body=<b>`; `Adopted drone=<pid> member=<rec>`; `Pre-start hold member=<rec> startUT=<ut>`; `Step from=<rec> to=<rec> via=<W|end|continuation>`; `Switch refused target=<name> via=<route>`; `End hold member=<rec> endUT=<ut> leaveIn=10s`; `Leave reason=<r>`; `Return restore ...` (6.2); `Returned scene=SPACECENTER coldReason=rewatch-return`; `Recovered unfinished rewatch folder=<f> restored=<n> deleted=<m>`; `Aborted phase=<p> reason=<r>`.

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

Earlier answers that still hold (01:40Z): launch start only (no Profile-row start); Quit puts the save back and closes. Superseded by the model: rewatch from flight (now not offered at all), the docking-partner question (real ships of that moment are there now).

---

## 10. Edge cases

1. **A mission recorded across several launch saves** (a tree with chain pieces): the rewind owner is the tree root (`RecordingStore.GetRewindRecording`), as for Rewind-to-Launch.
2. **A spawned real craft near the watched ghost**: shown, never switchable (step 2).
3. **The world writes the save during the visit** (the rewind's persistent write, the flight start, autosave, spawns): expected; 6.2 puts everything back and logs how much.
4. **Disk full during the copy**: Preparing fails before the rewind starts; the save holds only the entry save.
5. **A modded install's own save-folder files**: covered by the folder copy; checked on the modded installs later.
6. **Warp above 50x**: ghost models hide as today.
