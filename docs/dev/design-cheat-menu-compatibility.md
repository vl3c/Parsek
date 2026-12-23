# Design: the stock cheat menu (Alt+F12) in a Parsek game

Status: built 2026-12-07 (1.0.5), branch `claude/project-thread-edq3ug`. Owner request 2026-12-07
("check exhaustively the compatibility of debug / cheat menu actions with Parsek, and block anything
that could break the Parsek systems, ledger, recording consistency, saves"), owner rulings
2026-12-07 (decision cards: a rewind undoes every cheat change; Hack Gravity is refused; "every
cheat gain and loss gets its own ledger row, so everything is consistent"). Amended by owner
ruling 2026-12-11 (todo CHEAT-REAPPLY-ON-TIMELINE-TRAVEL): a cheat is re-applied from the timeline
after Parsek's own time travel instead of undone by it (rules 1, 2 and 4); mission and mod income
follows the same rule and is counted once against a repeat of its reason (owner ruling 2026-12-11
"keep it, count it once", todo MOD-INCOME-KEEP-COUNT-ONCE; design
`docs/parsek-game-actions-and-resources-recorder-design.md` 3.15 item 9). Audit write-up with the
full findings tables: the project doc "Parsek vs the stock cheat menu (Alt+F12)".

## 1. Game rules for the player

1. **A cheat belongs to the moment you used it.** Every change the cheat menu or the debug console
   makes to funds, science or reputation, up or down, is one ledger row at that moment, shown as
   `Income (Cheating)` or its loss counterpart in the Actions window. A Rewind to Launch, Warp to
   game start or Warp back, a Re-Fly start or a Discard Re-fly to before that moment keeps it on
   your timeline: it is applied again when the clock reaches it (owner ruling 2026-12-11).
   Loading a save made before you used it (a quickload, the Load Game menu) or a stock revert of
   the flight you used it in undoes it. Both go by when the cheat was made, never by its date: a
   cheat a rewind kept is in every save written after the rewind and in the target of a later
   revert, so a revert to a launch dated before it, or a load of such a save, keeps it (review of
   9e5c19a4e7). A cheat that took money
   or science away stops at 0 when it is applied again, and nothing is held back for it in
   advance (owner ruling Q3). The
   Timeline shows a run of them as one pink Overview row, `Cheat: +100000 funds +100 sci +10 rep`
   (owner request 2026-12-09, `docs/parsek-timeline-design.md` 4.4).
2. **A contract completed from the debug menu is a cheat too.** Its rewards follow rule 1: after
   a rewind to before it the contract stays Active until the clock reaches the click and is then
   completed, once. A strategy leg its reward drives (a Patents Licensing share) is not a cheat
   loss: it stays an ordinary cost row, held for like any committed cost and netted against the
   reward at the same moment. A contract whose result your timeline already holds (completed, failed or
   cancelled by a committed flight later, or by a debug completion a rewind kept) cannot be
   completed from the debug menu.
3. **Regenerate contracts does nothing while an Active contract has a result your timeline
   already holds.** The same blocked dialog and reason as the stock Cancel button say why. Its
   cancels are not judged against the money held for later costs (owner ruling 2026-12-09, as for
   the Cancel button): a penalty that takes money a later cost needs is carried as a debt.
4. **A kerbal made with Create kerbal is a free hire at that moment.** A rewind (the rule 1 load
   kinds) to before it keeps that kerbal on your timeline: he comes back when the clock reaches his
   creation (owner ruling Q2 2026-12-11), exactly as made (trait, level, courage, stupidity,
   veteran, badass), also when stock's applicant pool has since offered someone with the same
   name: that applicant becomes the made kerbal. Loading a save made before you created him, or a
   stock revert of the flight you created him in, removes him, unless a committed flight carried
   him.
5. **Hack Gravity is not available in a Parsek game.** The toggle and slider do nothing and a
   screen message says so; gravity that was already hacked when the game loads is put back.
6. **`/switch <name>` follows the same rules as every other way to change vessel:** it never
   opens a ghost or the camera drone, never opens a vessel a committed future flight claims,
   opens the vessel you named, and in flight asks Merge / Discard first when you are recording,
   whatever the far-switch option says (the alarm Jump the same). In the moments while a flight
   loads or switches, `/switch` says to try again instead of reloading the flight.
7. **Rendezvous never parks you beside a ghost or the camera drone.** Real targets work as in
   stock.
8. **Kill all comets leaves alone any comet a committed future flight grabs.**
9. **A player's Set Orbit, Set Position or Rendezvous (and the console `/rendezvous`) asks
   first and takes the game off the Parsek timeline** (owner request 2026-12-08,
   `design-teleport-test-mode.md`): nothing after it is recorded, and loading the return save
   comes back. A teleport another caller makes (a mod, Parsek's own tools) is still marked in
   the recording: a seam section where it leaves the vessel without a recorded state until the
   unpack, so no split lands inside the jump and split rules 1 and 2 never cut beside it; and,
   across bodies, a `CrossBodyTeleport` segment event, so split rule 4 never reads the body
   change as a transfer (section 6). Only another mod's direct call can move the recorded
   vessel to another body: Parsek's own movers (`PlaceBeside`, a Real Spawn Control placement)
   stay on one body; the automation seam's `CheatTeleport op=orbit-direct` stands in for such a
   mod (lane CHEAT-3).
10. Every other action of the menu is allowed as stock does it (section 3).

## 2. Traced scenarios

- **Cheat gain then rewind.** Day 10: +100,000 funds from the menu. Ledger row `FundsEarning`,
  `incomeReason = Cheating`, live-only. Rewind to day 5: the loaded save has the old funds and the
  row is kept (`LiveOnlyIncome.ShouldDropOnLoad`, one `kept N cheat row(s) after it` Info line);
  the loaded save's pool reference never counted it, so when the clock reaches day 10 the patch
  writes it into the pool once, and a committed day-12 purchase it paid for is still paid for.
  Loading a save written before day 10 drops the row instead (the save's own ledger lacks it).
  A stock revert drops it only when the cheat was made during the reverted flight, and then the
  pool reference forgets it, so no update re-adopts it as an adjustment.
- **Cheat kept by a rewind, then a revert.** After that rewind to day 5 the player launches on
  day 6 and reverts to the launch. The row is dated day 10, after the revert's day 6, but the
  revert target (the ledger at the launch) already held it, so it stays and is applied on day 10
  as before; a cheat the player made during that flight is dropped. A backwards in-session load
  judges the same way against the loaded save's own `GAME_STATE/LEDGER`
  (`ParsekScenario.ResolveRowsHeldByLoadedState`, `LiveOnlyIncome.IsKeptCheat`). A cheat loss applied again where the pool is lower
  than when it was made stops at 0 (`FundsModule.IsLiveOnlyFundsLoss`, stock's zero clamp).
- **Console `/funds 0` with 12,345.67 funds.** One live-only `FundsSpending` row of 12,345.67
  (source `LiveOnly`). It is always affordable (a float rounding above the walk balance is not a
  debt and logs no WRN) and it never becomes a `StockPoolAdjustment`. Before 1.0.5 a loss or a set
  became a permanent adjustment that survived rewinds.
- **Regenerate after a rewind.** A contract is Active on day 20 and a committed flight completes
  it on day 40. Regenerate on day 20 used to cancel it (penalty charged) and the ledger then zeroed
  the day-40 reward as "explicitly resolved": earned value reduced retroactively. Now the click
  is refused and nothing changes.
- **`/switch` at the Tracking Station.** Stock saves (the file holds no ghosts) and focuses the
  vessel by its index in the live list (which does). Two ghosts listed before the target used to
  open the vessel two places later. Now the ghosts are stripped before stock takes the index, the
  Fly intent is armed and a claimed vessel is refused, as for the alarm Jump (GC-13).
- **Create kerbal, rewind, applicant with the same name.** Day 10: the menu makes Jeb2 Kerman
  (Pilot, level 3); a flight on day 12 carries him and is committed. Rewind to day 5: Jeb2 is not
  on the loaded roster, so stock's applicant generator, which shares the Create screen's name
  generator and avoids only names on the roster now, may offer an Engineer level 0 Jeb2. When the
  clock reaches day 10 the reached-hire pass promotes that applicant and gives him the creation
  row's stats (`KerbalsModule.PromoteReachedCommittedHires`, `restoreMadeStats`), so the day-12
  flight's Jeb2 is the Pilot he was made as. If the player hires that applicant before day 10 the
  hire is a live action by name: the later-captured hire owns the name (`PurchaseStateRule`), the
  day-10 row is "already owned" and charges and makes nothing. The made stats go only to the row
  the clock reached when that row is the creation row (`KerbalsModule.ReachedCreationRow`; the
  crossing hands the reached rows, not their names, to the hire pass), so a load of a day-6 save
  that crosses the player's day-7 hire keeps his Engineer, never the made Pilot.
- **Mining with Infinite propellant on, then a supply route.** Stock's `ResourceConverter`
  skips its whole input check under Infinite propellant (and the ElectricCharge input under
  Infinite electricity), so an ISRU makes fuel from no ore. The recorder marks every harvest
  window open while either cheat is on (`RouteHarvestWindow.FreeInputsCheat`, sparse key
  `freeInputsCheat`, not hashed), and the route analysis credits none of that window's harvest
  nor a boundary it bridges (`RouteHarvestAnalysis.ComputeHarvestedTotals`). The gain then has no
  witnessed source, so the route is refused as cargo gained with no recorded source, the detail
  saying a harvest made with the cheat on is not counted. The flight, its ghost and its
  recording are untouched.
- **Kill all comets at the Space Center.** A committed flight grabs comet C on day 30; it is
  still live in its pre-claim form today. Killing it would destroy C and the day-30 spawn would
  bring it back: a time paradox. Now C is kept (`ClaimedVesselDisposalGate.IsHeldLive`, the GC-2
  predicate) and every other comet dies.

## 3. Every action and its handling

Career and ledger: menu funds / science / reputation +/- (rule 1), console `/funds` `/science`
`/reputation` and `/b4d455` (rule 1; its tech, facility and progress parts as below), Max tech
(free tech rows, existing `FreeTechUnlockCapturePatch`; stock rewrites every already researched
node with no part bought, so the same patch puts its bought parts back, todo
CHEAT-MAX-TECH-PRELEDGER-PARTS), Max facility (free upgrade rows, existing
facility capture and its committed-rebuild refusal), Max XP (live-only by construction: the
roster comes from the save), Max progress / early progress (zero-reward milestone rows; stock
pays nothing), Fix repairable parts (recorded as repair part events), Difficulty toggles (earlier
rulings, ksp-settings-vs-parsek Q1), Create kerbal (rule 4), contract Accept / Decline / Cancel
(existing backstops), Complete (rule 2), Remove finished / Clear finished / Clear current / Add /
Reset weights (allowed; Clear current heals at the next ledger pass), Regenerate (rule 3),
`/waypoint` `/ksc` (allowed).

Flight, recording, ghosts and saves: Pause on unpack (does nothing outside the Unity editor),
Unbreakable joints / No crash damage / Ignore max temperature / Infinite propellant / Infinite
electricity (allowed: a ghost replays what was recorded; a harvest made with either on is not
credited to a supply route, section 2), biomes / part clipping / loose
attachment / EVA construction and inventory limits (allowed), Set Orbit / Set Position (player
presses: the teleport test mode, rule 9), Rendezvous (rule 7, rule 9), Hack Gravity (rule 5), spawn comet and comet visuals
(allowed), Kill all comets (rule 8), Object thrower (allowed: not vessels), physics sliders
(allowed), Database reload (allowed; button disabled in flight and the editor; at the Space
Center live KSC ghosts survive the prefab rebuild and later ghosts build from the new prefabs,
proven live by lane `CHEATDB-1` `2026-12-08_2155`, section 5), Missions screens
(Parsek is off in mission mode), `/switch` (rule 6), `/targetv` (allowed: ghosts are targetable
by design), `/rendezvous` (rule 7), `/time` `/info` `/vessels` `/help` `/comment` `/stacktrace`
`/settingsload` `/settingssave` (read-only).

## 4. Where it lives

| Rule | Code |
|---|---|
| 1 | `GameActions/CheatLedgerScope.cs`, `GameActions/LiveOnlyIncome.cs` (`FileCheatCurrencyChange`, filed from the three Changed events; the currency-query door skips `Cheating`; `ShouldDropOnLoad` / `IsTimelineTravelLoad` keep a cheat on Parsek's own time travel, `IsKeptCheat` / `IsHeldByLoadedState` keep one the loaded state held on a revert or a backwards load), `Controllers/ParsekScenario.RevertLedgerSnapshot.cs` (`ResolveRowsHeldByLoadedState`: the revert target's rows or the loaded save's ledger), `Controllers/LoadReconcilePolicy.cs` (category `LiveOnlyLedgerRows`), `FundsModule.ProcessFundsSpending` (live-only loss always affordable), `FundsModule.IsLiveOnlyFundsLoss` / `ScienceModule.IsLiveOnlyScienceLoss` (no cost row: floor-limited, zero-clamped, not projected), `KscActionExpectationClassifier` (live-only rows carry no purchase expectation) |
| 2 | `Patches/ContractDebugCompletePatch.cs` |
| Max tech | `Patches/FreeTechUnlockCapturePatch.cs` (`BuildPrefixState`, `RestorePurchasedParts`) |
| 3 | `Patches/ContractCancelPatch.cs` (`ContractSystemRebuildContractsScopePatch`, `FindRebuildBlockers`) |
| 4 | `Crew/CheatKerbalCreation.cs`, `Patches/KerbalCreateCapturePatch.cs` (additive `KerbalHire` keys), `Crew/KerbalsModule.Roster.cs` (`PromoteReachedCommittedHires`: made again, or a same-named applicant given the made stats) |
| 5 | `Patches/HackGravityPatch.cs`, `Recording/GravityHackDetector.cs`, load restore in `ParsekScenario.OnAwake`; gravity changed by another path: `GravityHackDetector.CheckBodyGravity` at every recording start (`FlightRecorder.StartRecording`), log only |
| 6-8 | `Patches/DebugCheatMenuPatches.cs` (`ConsoleSwitchCommandPatch` reusing `AlarmJumpSwitchPatch.DecideLive`, `CheatRendezvousTargetPatch`, `CheatCometKillPatch`) |
| 3 (Infinite propellant / electricity) | `Recording/FlightRecorder.cs` (`MarkOpenHarvestWindowIfFreeInputsCheat`), `Logistics/RouteHarvestCapture.cs` (`ShouldMarkFreeInputsCheat`), `Logistics/RouteHarvestAnalysis.cs` (`ComputeHarvestedTotals`, `FreeInputsCheatDetailNote`) |
| 9 | `Controllers/CheatTeleportTestMode.cs`, `Patches/CheatTeleportTestModePatches.cs` (player teleports); `Recording/FlightRecorder.CheatTeleport.cs` (`CheatTeleportDecision.ArmsSeam`, `CrossBodyTeleportMarker`, other callers); `Recording/SplitRuleV4.cs` (`TeleportFences`) |

Parsek's own automation uses some of the same stock entry points and stays working: the
`PlaceBeside` verb calls `SetShipOrbitRendezvous` with real targets only (RSQ-5), the part-parity
lanes set `CheatOptions.InfinitePropellant`, and `CycleVessel forceGhost=true` proves the ghost
switch refusal. Every new patch is behind `ParsekGameModeGate`.

## 5. Proof

xUnit: `CheatCurrencyLedgerTests`, `LiveOnlyIncomeTests`, `CheatKerbalCreationTests`,
`CheatReapplyOnTimelineTravelTests` (every load kind x every live-only row kind, the walk funding a
later committed upgrade, the pool reference applying a kept row once, the kept debug completion as
committed future, the zero floor, a revert or a backwards load keeping a cheat the loaded state held
and dropping one made after it), `LoadReconcilePolicyTests.LiveOnlyLedgerRowsCells_*`,
`LoadReconcileWiringGateTests.InSessionLiveOnlyPass_PassesTheRowsTheLoadedStateHeld`,
`DebugCheatMenuPatchesTests`, `GravityHackDetectorTests`, `CheatTeleportRecorderTests` (with the
cross-body marker cells), `SplitRuleV4JudgmentTests.Teleport.cs` (the teleport fence),
`OptimizerBurnCutsTests.CrossBodyTeleportMarker_DoesNotChangeVersion3`, `MissionControlCancelBlockTests`, `ClickReservationTests` (the Regenerate reserve),
`FreeTechUnlockCaptureTests` (Max tech keeps bought parts), `ParsekGameModeGateTests`. In game: category `CheatMenuBlocks`
(every patch bound on real KSP, funds / science / reputation cheats each file one live-only row
and no adjustment, the Hack Gravity widget leaves gravity alone, the Regenerate decision over the
live index, Rendezvous with a ghost refused in flight), flown by lane `CHEAT-1-cheat-menu-blocks`.
The re-apply after a Rewind to Launch (owner ruling 2026-12-11): lane
`RW-28-cheat-rows-kept-on-rewind` (live-proven 2026-12-12, `2026-12-12_0210` PASS; `KscAction cheat-currency` and
`debug-complete-contract` drive the menu's own calls) gates the kept line, the pool after the
rewind, a VAB upgrade only both cheats fund, and the warp past them re-applying both once.
In game, category `CheatMenuFollowUps` (SPACECENTER): a home-body `GeeASL` changed outside Hack
Gravity is reported by the recording-start check, and stock's Database reload run step for step
with a KSC ghost alive raises no Parsek exception, error or warning, keeps every ghost renderer's
mesh and material, and the KSC ghosts rebuild after a teardown; flown by lane
`CHEATDB-1-database-reload-ksc-ghosts` (live-proven 2026-12-08, `2026-12-08_2155` PASS 2 / 0
after the first flight's PARSEK-FAIL on the cell's own problem count; todo
CHEAT-DATABASE-RELOAD-KSC-GHOSTS closed). The Infinite propellant / electricity
route refusal has no lane yet: it needs a harvest flight (a MINE-5a / MINE-5b or H38 host) flown
with the cheat on, then a route analysis that reads `harvest-free-inputs-cheat`.
The recorded cross-body teleport (rule 9, the `CrossBodyTeleport` marker): lane
`CHEAT-3-crossbody-teleport-marker` (live-proven 2026-12-09, `2026-12-09_2209` PASS) moves the recorded vessel
from Kerbin orbit to a Mun orbit with `CheatTeleport op=orbit-direct` and gates the marker on the
active tree recording and the commit pass's `Teleport fence:` line.

## 6. Known limits

- A teleport to another body has the shape of an SOI change: a zero-time body change between two
  sections. The seam section (`isBoundarySeam`) the off-rails and on-rails-to-non-coast outcomes
  write is read only by the version-1 / 2 boundary predicate (`IsSplittableEnvOrBodyBoundary`,
  `IsSplittableBoundaryV2`); split rules 3 (`RecordingOptimizer.BurnCuts.cs`) and 4
  (`SplitRuleV4*.cs`) never read it, and the on-rails coast-to-coast outcome
  (`CrossBodyHandledBySoi`) writes no seam at all. So until 2026-12-09 every cross-body teleport,
  seam or not, could be read by rules 3 and 4 as a reach of the new body: a burn before it judged
  as leaving the orbit, a `transfer` row that never flew. Since 2026-12-09 (todo
  CHEAT-TELEPORT-ONRAILS-CROSSBODY-SPLIT-V4, owner choice "Fix it with a teleport marker") the
  recorder writes a `SegmentEventType.CrossBodyTeleport` marker on every recorded cross-body
  outcome (`CrossBodyTeleportMarker`, on rails and off), and rule 4 reads it as a teleport fence
  (`design-split-rule-v4.md` 3.1 FENCE): no SOI reach, no fact read across it. The writer in
  practice is another mod calling `FlightGlobals.SetShipOrbit*` on the active vessel. A Real
  Spawn Control placement never writes it: `TimeJumpPlacement.EvaluateGates` refuses a body change
  at the click, and `TimeJumpManager.Placement` passes the reference body it has already set on
  the orbit as `oldBody`, so the recorder never sees a body change there. Rule 3 is frozen
  and every new recording is stamped 4, so it never sees the marker; recordings made before the
  marker carry none and keep their judgment. The Mission Profile reads the marker too: no SOI
  event, transfer or encounter at it, and the map line groups cut there on a section edge, not
  an SOI one (todo CHEAT-TELEPORT-CROSSBODY-PROFILE-SOI-EVENT, `design-mission-profile.md` 3.2).
- Gravity changed by something other than Hack Gravity (a mod writing a body's `GeeASL` or
  `PhysicsGlobals.GravitationalAcceleration`, or stock's legacy IMGUI debug toolbar, which sets the
  current body's `GeeASL` to 0.01 but is added to no scene) is not refused, since it may be a
  mod's own design: each recording start compares every body's `GeeASL` with the planetary
  system prefab's and the constant with stock's 9.80665, and logs one `[GravityHack]` WRN per
  distinct change (`Gravity differs from the stock planetary system`). A planet pack that edits
  the prefab at load reads as unchanged. Stock's physics cfg cannot change gravity: `gravParameter`
  is recomputed from those two every frame and the constant is never read from a cfg.
