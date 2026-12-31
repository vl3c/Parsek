# Design: the cheat teleport leaves the Parsek timeline (test mode)

Status: built 2026-12-08 on branch `claude/project-thread-edq3ug` (section 6 says where
the code is); lane CHEAT-2 live-proven `2026-12-08_2031`, PR 3093. Owner request
2026-12-08 16:32Z: "some players use teleporting as a testing mode, so lets make sure we don't
block it, but selecting teleport vessel shows a Parsek confirmation dialog that clearly states
that anything that happens after that moment is not recorded by Parsek (nothing - no flight data,
no milestones or ledger events etc.)", and "have a fable agent ... analyze any edge cases, to make
sure we don't break Parsek saves" (Fable analysis 2026-12-08, summarized in section 5). Replaces
rule 9 of `design-cheat-menu-compatibility.md` for the player's own teleports.

## 1. Game rules for the player

1. **A teleport asks first.** In a Parsek game, Set Orbit, Set Position (the middle-click cheat
   too) and Rendezvous in the Alt+F12 cheat menu, and the console's `/rendezvous`, open
   "Teleport and leave the Parsek timeline?". It says that nothing after this moment is recorded
   by Parsek (no flight data, no milestones, no funds, science or reputation, no contracts, no
   kerbal changes), that Parsek first saves the game as the return save, and that loading the
   return save, or any save from before now, takes you back. In a game whose difficulty options do not
   allow quickloading it adds that they must be switched on first, or the game will not load that save
   (owner, 2026-12-29). Buttons: Teleport / Cancel. Cancel
   changes nothing.
2. **Teleport saves, reloads once, then teleports.** Parsek writes the return save
   (`Parsek - before teleport.sfs` in the save folder, listed by stock's Load dialog), the flight
   reloads from it with Parsek off, and the teleport you asked for runs with the values you
   entered.
3. **Off the timeline, Parsek does nothing.** No ghosts, no recording, no ledger rows, no blocks
   or marks on stock screens, no spawns, no supply routes, no Parsek window. Stock plays as stock,
   cheats included (Hack Gravity works there).
4. **Every save made off the timeline stays off.** Loading one keeps Parsek off and says once:
   "Parsek is off in this save (it was made after a cheat teleport). Load 'Parsek - before
   teleport' or an older save to return to your timeline." A Revert to Launch that stays off says it
   once too (owner, 2026-12-29). When that file is no longer in the
   save folder, it says to load any save from before the teleport instead.
5. **Loading the return save, or any save from before the teleport, puts you back on the
   timeline exactly as that save was.** Nothing from the test session comes along: not its
   money, milestones, contracts, kerbals or vessels. The flight you were in resumes from the
   return save as after a quickload.
6. **Teleporting again off the timeline asks nothing** and writes no return save.
7. **A teleport is refused, with a one-line reason, while** a Re-Fly is running, a Mission
   Rewatch or far watch is on, a time jump is placing vessels, a Merge / Discard question is
   open (or a flight waits for one), Parsek is finishing a merge or restoring the flight's
   recording, or an in-game test batch runs; also when no vessel is in flight, and where stock
   itself would refuse a quicksave (moving over the ground, on a ladder, about to crash). Finish
   or leave that first.
   In a multiplayer game every teleport is refused ("Teleporting is off in multiplayer games. Try it in a single-player
   sandbox game."; owner, 2026-12-29; `design-competitive-multiplayer.md` 7.12).
8. There is no "rejoin the timeline from here": it would bring test-world money and milestones
   onto the timeline.

## 2. Traced scenarios

- **Teleport, play, come back.** Funds 50k, flight "Mun 3" recording. Set Orbit to Minmus:
  dialog, Teleport. `Parsek - before teleport.sfs` holds funds 50k and Mun 3's active tree. The
  reload lands in flight with Parsek off; the vessel goes to Minmus. The player lands, earns a
  Minmus milestone (+20k), recovers, goes to the Space Center (stock writes `persistent.sfs`,
  marked). Load `Parsek - before teleport`: Cold load, funds 50k, Mun 3 in flight and recording,
  no Minmus milestone row, the ledger as before.
- **Quit after the teleport.** Next boot, Resume Saved loads the marked `persistent.sfs`: Parsek
  stays off with the note naming the return save.
- **F9 onto an old quicksave.** A quicksave made before the teleport is unmarked: the load is
  Cold and the game is back on the timeline. A quicksave made after the teleport is marked:
  Parsek stays off.
- **Revert.** On a resumed flight stock offers Revert to Launch only for a vessel on the pad.
  A revert lands on a marked state (stays off) or on the original launch's pre-launch state
  (unmarked, so a Cold return). The dialog therefore never promises revert, and a Revert to Launch
  that stays off posts the rule 4 notice once; a revert to the editor posts none (owner, 2026-12-29).
- **Teleport from a Re-Fly.** Refused: "Teleport is not available during a Re-Fly: finish or
  discard it first."

## 3. Save shape

A marked save's PARSEK node:

```
SCENARIO
{
    name = ParsekScenario
    offTimeline = True
    offTimelineReturnSave = Parsek - before teleport
    offTimelineSinceUT = <ut of the teleport>
    OFF_TIMELINE_HELD
    {
        <the return save's PARSEK node, verbatim, minus name / scene>
    }
}
```

The held child keeps the timeline's node in every test-world save, so `ParsekFileCollector`
(which finds `RECORDING` nodes at any depth) still counts the recordings as referenced.
Additive keys and child: no format bump (`design-save-format-policy.md`).

An older build (1.0.3, 1.0.4) loading a marked save does not see an empty game: the marked node
has no `GAME_STATE` child, so it reads the timeline's game-state files from
`saves/<save>/Parsek/GameState/` and patches the test-world career with them, then saves an
unmarked node without the held child. The timeline itself survives in the return save, which
carries its own `GAME_STATE` node. That downgrade is not supported and nothing is added for it.

## 4. How it works

- **Hooks (player paths only):** prefixes on `KSP.UI.Screens.DebugToolbar.Screens.Cheats.SetOrbit`
  `OnSetOrbitClick` / `OnRendezvousClick`, `SetPosition.OnSetPositionClick` and
  `ConsoleCommands.OnRendezvousCommand` open a scope; a prefix on `FlightGlobals.SetShipOrbit` /
  `SetShipOrbitRendezvous` / `SetVesselPosition` inside that scope captures the arguments stock
  validated, skips the call and opens the dialog. Direct callers (Parsek's `PlaceBeside` verb,
  `TimeJumpManager`, other mods) are outside the scope and keep the recorded behaviour
  (`CheatTeleportDecision`: a seam section where the teleport waits for the unpack, and since
  2026-12-09 a `CrossBodyTeleport` segment event on every teleport to another body, which split
  rule 4 reads as a fence, `design-cheat-menu-compatibility.md` section 6).
- **Entry:** Teleport -> refusal gates (rule 7) -> `GamePersistence.SaveGame` of the return save
  (a full on-timeline OnSave; a failure refuses the teleport and stays on the timeline) -> arm the
  entry intent (save folder, captured arguments, target vessel by `Vessel.id`) -> load the return
  save and start the flight on its active vessel (stock's quickload shape; the call site is
  registered in `LoadReconcilePolicy.KnownLoadInitiators`). The confirm only queues the entry;
  it runs on the scenario module's next `Update`, the frame after the dialog callback, as
  `RewindInvoker` and Mission Rewatch run their loads.
- **The entry intent is stamped** with `ParsekProcess.ProcessSessionId`, the save folder, the
  return save's name, the arm frame and real time (logged only), and the `Game` the entry's
  `LoadGame` returned.
  Stock's `FlightDriver.StartAndFocusVessel(Game)` runs `Game.Load` on that object, which sets
  `HighLogic.CurrentGame` before the scenario modules load, so the entry reload's OnLoad sees it as
  the current game and no other load does. The next OnLoad consumes the intent only for that load
  (pure `CheatTeleportTestMode.EvaluateEntryIntent`: this process, this folder, FLIGHT, the return
  save's game; no time limit, so a slow flight load of a large or modded save still consumes it);
  any other load drops it with a Warn naming the verdict (`StaleCrossRun`, `OtherSaveFolder`,
  `NotFlight`, `NotTheReturnSaveLoad`), so a stale intent never takes a later load off the
  timeline. A dropped intent, or a reload that threw, posts the entry-failure message (queued for
  the settled scene when it happens inside OnLoad), so the player knows the teleport did not run.
- **OnLoad:** ahead of the game-mode gate, a node carrying `offTimeline`, or the armed entry
  intent, sets the off-timeline state for that save folder and stashes the marked node (for the
  intent: the loaded node nested under `OFF_TIMELINE_HELD` plus the marker keys), then takes the
  existing inert branch. `ParsekGameModeGate` reads the state as a third inert reason (its own log
  line), so every gated entry point, `ParsekFlight.Start`, the UI and the patches go quiet.
- **OnSave:** the existing inert pass-through writes the stashed node. OnSave decides from the live
  gate AND from what its own instance loaded (`DecideOnSaveRoute`): an instance whose OnLoad went
  off the timeline keeps writing its marked node after the main-menu transition clears the global
  state while it still lives (its memory holds the timeline, the game it saves is the test world),
  and an instance whose OnLoad ran on the timeline never writes a marked node. Guard: inert in an
  active game mode with no stash logs a Warn and never writes an empty node; off the timeline it
  writes the marker keys alone, so the save still reads as off, unless that instance loaded on the
  timeline (then nothing, with the Warn).
- **Teleport replay:** at flight ready after the entry load, the captured call runs once under a
  bypass flag (Set Orbit and Set Position also reset the terrain shader offset as stock does).
  It first waits for stock's revert snapshot: `FlightDriver.PostInit` captures
  `FlightDriver.PostInitState` a few frames after the flight starts, and a replay before it would
  make Revert to Launch return to the teleported spot. The replay remembers the snapshot the
  entry OnLoad saw (the previous flight's) and runs only once stock replaced it, logging the
  capture once. Then it waits for the reloaded vessel to unpack (at most 10 s, then runs anyway)
  and gives up after 60 s without a started flight. One message says it ran or why not (a Rendezvous target no longer in
  the save); the player can click again (no dialog off the timeline).
- **Exit:** an OnLoad of an unmarked node in an off-timeline save folder clears the state, arms a
  Cold return (as Mission Rewatch's `ArmColdReturnForRewatch`, cold reason `off-timeline-return`),
  re-runs the Hack Gravity restore, and loads Cold. The entry OnLoad records the committed
  recording, tree and ledger row counts still in memory (the timeline the return save was written
  from); the Cold return's OnLoad logs `Off-timeline return timeline check: ... equal=` against
  what it loaded (a Warn when they differ; `unknown` for a marked save loaded later, with no entry
  counts).
- **Messages:** the refusal messages, the entry-failure messages and the marked-save load notice
  (at most once per load event that puts a save off the timeline: an OnLoad of a marked node in a
  folder already off stays quiet) are covered by the owner request that approved the dialog; the
  replay outcome is an event message. The state is keyed by save folder and cleared
  at the main menu, so it never leaks into another save.
- **Files:** nothing under `saves/<save>/Parsek/` is written while off (every writer hangs off a
  gated entry point after the inert load).

## 5. Fable edge-case analysis (2026-12-08), what it changed

- Flipping the gate mid-flight would make the next save write an empty PARSEK node (OnSave
  branches on the gate, the stash is empty for a normally loaded instance): entry goes through a
  load instead.
- One scene change rewrites `persistent.sfs` marked; without a return save a player with no
  quicksave would have no way back: Parsek writes the return save first.
- A revert is classified in-session (memory authoritative); after test mode memory is not the
  timeline: every exit is Cold.
- `ParsekFlight` reads the gate only in `Start`, the state recorder subscribes in the load
  prologue and nothing under `GameActions/` reads the gate: a half-off Parsek is the result of an
  in-place flip.
- An older build would read a flat verbatim node as the live timeline and adopt test-world pools:
  the node is nested.
- Hack Gravity used off the timeline would survive the return (OnAwake skips the restore while
  inert): the exit restores it.
- Entry with an open Merge / Discard question would auto-commit the tree in the return save's
  OnSave (`SafetyNetAutoCommitPending`): refused.

Second pass (save safety, 2026-12-08): the main-menu transition clears the off state while the
inert instance lives, and OnSave read only the gate, so a save in that window (another mod's) would
write the timeline unmarked over the test world: OnSave now reads what its instance loaded. The 60 s
real-time window on the entry intent dropped a slow load silently: removed, and a drop now tells
the player. The marked-save notice could name a deleted return save: it checks the file. The
section 3 claim about older builds was wrong and is corrected there. Revert to VAB from a pad
vessel after the teleport is a Cold load from stock's in-memory pre-launch snapshot, whose node no
file may still hold: left as is (todo entry).

## 6. Where the code is

- `LogIO/OffTimelineMode.cs`: the state (keyed by save folder), the marker node, the pure load
  decision. `Patches/ParsekGameModeGate.cs` reads it as the third inert reason.
- `Patches/CheatTeleportTestModePatches.cs`: the player scope, the four scope prefixes and the
  three intercept prefixes (priority Low, after the ghost-target Rendezvous refusal).
- `Controllers/CheatTeleportTestMode.cs`: the refusal table, the dialog
  (`ParsekCheatTeleportConfirm`), the entry (return save, intent, reload) and the replay, ticked
  from the scenario module's `Update`, which runs while Parsek is inert.
- `Controllers/ParsekScenario.OffTimeline.cs`: the OnLoad step ahead of the gate and the live
  refusal facts. The step runs in OnLoad, which stock calls from `Game.Load` before
  `ParsekFlight.Start` reads the gate, so a load that enters or leaves the mode is seen by the
  flight it opens. `ParsekScenario.OnAwake` runs before OnLoad (its gravity restore is skipped on
  the return load while the save still reads as off), which is why the exit restores gravity.

## 7. Proof

Owner calls left as built:

- Loading a marked save left from a test session after the return takes Parsek off again: that
  is the player's choice of save, as loading any older save is, so the only help is the notice,
  which names the return save only while it is still in the save folder.

- The difficulty settings `CanQuickSave` / `CanQuickLoad` are not consulted (closed 2026-12-22,
  owner rulings Q1 / S7). Parsek writes the return save itself, so a game that disables
  quicksaving can still teleport. The way back is stock's own Load menu, which refuses while
  quickloading is off (the Hard preset): the player first allows it in the difficulty options,
  which the question says since 2026-12-29 (`CheatTeleportTestMode.ReadQuickloadAllowed`).
  Stock's F5 rule (`QuickSaveLoad.QuickSaveClearToSave`) is consulted.
- `ExecuteEntry` runs from the scenario module's `Update` (the `RewindInvoker` / Mission Rewatch
  precedent: a confirm queues, the next frame loads). A next-frame coroutine on a non-scenario host
  was not simple: the one such host, `WarpToTimeConsumer.RunNextFrame`, runs its action at once
  when its instance is missing, which would run the save and the reload inside the dialog
  callback, and a second host would add a second entry path and a facts-reader edge.


xUnit: the entry refusal table, marker round trip (OnSave off = stash; null stash writes nothing
and warns), the off-to-on Cold classification, `ParsekGameModeGate` third reason and folder
keying, the collector counting a nested node, the exit gravity restore, the hook scope (a direct
call opens no dialog). In game (`CheatMenuBlocks`): the hooks are bound; a direct
`SetShipOrbitRendezvous` opens no dialog. Lane: teleport round trip (commit a flight, launch,
teleport, earn money and a milestone, visit the Space Center, load the return save, ledger and
recordings equal the pre-teleport state, sidecars unchanged). Built: the xUnit cells
(`CheatTeleportTestModeTests`) and the two in-game cells (`CheatTeleportTestModeInGameTests`,
CHEAT-1 pins them), the stale-intent table (`EvaluateEntryIntent`), the replay's wait for stock's
revert snapshot (`DecideReplayStep`, `IsPostInitCaptured`), and real headless OnLoad cells
(`ParsekScenarioOnLoadStepOrderTests.OffTimeline.cs`): the return load of an unmarked node is a
full Cold load that leaves the mode and runs the timeline check; the entry reload goes inert, holds
the loaded node under the marker and pends the replay; a marked save with no state goes inert,
keeps its node and announces once per load event; a marked or unmarked save of another folder; a
marked save whose return save is gone points at any save from before the teleport; an instance
that loaded off the timeline still writes its marked node after the main-menu clear, and one that
loaded on the timeline never writes a marker (`DecideOnSaveRoute`, `DecideInertSaveWrite`); a slow
entry reload still consumes the intent, and a dropped intent posts the entry-failure message.
Lane `CHEAT-2-teleport-round-trip` (nightly, stock-minimal, `ike-orbit-recorded`), through the
automation-only seam verb `CheatTeleport op=orbit body= sma= confirm=1` (it opens the player scope
and calls stock's `SetShipOrbit`, so the dialog opens as for the button, and presses Teleport):
teleport, the Space Center while inert, load the return save, `equal=true`. Flown green `2026-12-08_2031` PASS attempt 1. The
lane does not earn money or a milestone off the timeline: no seam verb runs a stock action while
Parsek is inert that the return could be shown to drop, so "the off-timeline gains are gone" has
xUnit proof only.

## 14. Practice flights of KRASH

KRASH (linuxgurugamer) flies a ship from the editor as a practice: it saves the game first and puts
that save back when the practice ends. Owner decision 2026-12-28 18:27Z, on the card "Should Parsek
support KRASH practice flights?": "Yes, after the current bug fixes", on the terms "Parsek switches
off during a practice flight, and only KRASH's price stays in your career". A practice is the second
cause of the off-timeline state above; sections 1 (rules 3 and 5) and 3 hold for it too.

**Game rules for the player**

1. **A practice flight is off the timeline from its launch to its end**, also after KRASH's Restart
   Simulation. Parsek records, books, replays and blocks nothing in it. It asks nothing and says
   nothing: the player pressed KRASH's own button.
2. **When the practice ends the timeline is as it was before it**: recordings, funds, science,
   reputation, contracts, kerbals, ships and the date. Only the price KRASH takes stays, dated by the
   career's own clock.
3. **The price is a cost the player chose**, "KRASH: practice flight" in the Career window. It is
   charged in full and stays after a rewind; two practices are two costs. When it eats money the
   timeline spends later, nothing is refused or taken back afterwards: the later spending stands, and
   nothing is left to spend until new income covers the gap.
4. **Quitting or losing KSP in the middle of a practice costs nothing.** KRASH puts its save back when
   the game is opened again, and Parsek returns with it. KRASH has forgotten its price by then.
5. **A save made during a practice stays a practice save.** Loading it later keeps Parsek off and says
   so once, naming `KRASHRevert` while that file is there, else any save from before the practice.
   Loading a save from before the practice brings Parsek back by itself. The same holds when KRASH was
   removed or its own save is gone.
6. **Nothing of the real timeline is cleaned up or rewritten while Parsek is off**: recording files,
   rewind points and the timeline's own data in the save stay as they were.

**How it works**

- `KrashPractice.IsRunning` reads `shelterSimulationActive` from the loaded game's `KRASHPersistent`
  scenario node, by name; Parsek has no reference to the mod. KRASH launches from a save that carries
  the flag with Parsek's node still unmarked, so the first OnLoad marks it (`EnterPractice`,
  `offTimelineCause = practice`, return save `KRASHRevert`); every later save carries the mark.
- The end is KRASH's load of an unmarked save in the same folder: the Cold return of section 4. The
  return check does not compare ledger rows for a practice (`equal=` judges recordings and trees):
  KRASH writes its save before it pays the ship's price in, so memory holds rows the save rightly lacks.
- The return goes to the editor, where stock never sets the clock from the loaded save (`Game.Load`
  loads the flight state only in the flight, Space Center and Tracking Station scenes).
  `KrashPractice.RestoreEditorClock` does, before anything of that load dates a row. It reads
  `Planetarium.time` itself: with KSPCommunityFixes `GetUniversalTime` answers from the save in the
  editor, while the clock under it still stands at the practice's end for the Space Center's OnLoad.
  Since 2026-12-30 it runs on every load into the editor, because stock's Revert to VAB / SPH leaves the
  same late clock (todo EDITOR-CLOCK-LATE-AFTER-REVERT); a step under 1 s is a Verbose line.
- A game opened on a practice queues its notice, and the notice is dropped when KRASH has put its save
  back before the scene settles (`OffTimelineMode.IsNoticeCurrent`).
- `KrashPriceScopePatch` opens the money scope around the frame in which KRASH takes its price
  (`KrashCompat.WillCharge` transcribes the mod's own condition), one id for each practice. A KRASH of
  another shape is named in one warning, and its price then becomes a nameless adjustment.
- Accepted: a practice started from inside a leftover practice save, with KRASH's own save replaced by
  it, returns to that practice save.

**Proof.** `KrashPracticeTests`, `ParsekScenarioOnLoadStepOrderTests.KrashPractice.cs`, lane
`KRASH-1-practice-flight-stays-off-the-timeline` on the install `modded-krash` (two game starts),
through the automation verb `KrashPractice`, which makes the calls of KRASH's own buttons.
