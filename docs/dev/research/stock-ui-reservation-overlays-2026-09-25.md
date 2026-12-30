# Explaining paradox-prevention blocks on the stock KSP screens

**Date:** 2026-09-25. **Status:** owner rulings taken 2026-09-25 (section 11); the section 12 claims are settled by unit cells in `Source/Parsek.Tests/StockUiReservationVerificationTests.cs`. Implemented steps of section 10: step 1 (PR 1, the committed-future index and explanations); step 2 (PR 2a R&D and the Astronaut Complex, PR 2b Mission Control); step 3 (PR 3, the Cancel block and Active rows); step 4 (PR 4, contract slots); step 5 (PR 5, strategies); step 7 (PR 6, the VAB/SPH crew dialog); the facility-menu half of step 8 (PR 7); step 9 (PR 8, part purchases). See the status notes in sections 3, 4, 7, 10 and 12. The EDITOR currency tooltip half of step 8 shipped on 2026-10-24; 6, 10 and 11 are out of this program's scope. First in-game census 2026-09-25 (GUI-28 run `2026-09-25_2055`): findings and fixes are listed in the todo entry `STOCK-UI-RESERVATION-OVERLAYS-2026-09-25`; the greyed look of a blocked button is `StockUiGreyedButton` (a button whose own transition draws no disabled state is tinted, originals restored per graphic). Live behavioural proof after a rewind (the control greyed with the explanation, the stock call behind it refused with the blocked dialog carrying the same text, nothing charged or recorded): F3 by `KB-2-ksc-repair-block-after-rewind` (`2026-09-27_1024`); T1, F1, K1 and C1 by `KB-3-ksc-click-blocks-after-rewind` (reading `2026-09-27_1238`, armed `2026-09-27_1240`).

**This document is the single reference for:**
- where Parsek explains a reservation or block to the player
- whether each block is actually enforced
- what text explains it
- which Parsek window state moves out as a result

The follow-up todo entries point here: #640, #430 and `STOCK-UI-RESERVATION-OVERLAYS-2026-09-25`.

**Inputs:**
- A code read of the overlay layer, the Harmony patches, the ledger modules, `MilestoneStore` and `KerbalsModule`.
- A KSP 1.12.5 `Assembly-CSharp.dll` decompile (`vl3c/ksp-refs`, ilspycmd) for every stock hook named here.
- The reference mods RP-1, Contract Configurator (CC), Strategia, KSPCommunityFixes (KSPCF) and Crew R&R.

**Prior art:**
- `docs/dev/done/plans/game-state-ui-overlays.md` (PR #721, the v1 overlay layer)
- todo #640 (overlay v2)
- todo #430 (the "why is this blocked" explainer)
- `docs/dev/design-gui-inventory.md`
- `docs/dev/done/research/gui-feature-exposure-2026-09-11.md`

**Legend.** Claims are confirmed from source unless marked *(inferred)*. Section 12 lists every claim that was inferred at first, with its verification result.

---

## Summary

This summary is the analysis of 2026-09-25, before the work. The status line above says what was built.

1. **An overlay layer already exists** (PR #721), on R&D, the Astronaut Complex and Mission Control. It says *what* and *when* in raw UT, never *why*. It uses a custom-drawn badge, loses its Mission Control badges on a tab switch, and is switched off by Contract Configurator (section 3).
2. **Every stock screen has a native way to say "disabled, and here is why".** The plan is to use those mechanisms instead of Parsek-drawn badges (section 5). Examples:
   - `Strategy.CanBeActivated(out reason)`
   - `Contract.CanBeDeclined` / `CanBeCancelled`
   - `CrewListItem.SetButtonEnabled(false, reason)`
   - the node and part tooltips
3. **Several blocks are missing.** Strategies, contract slots, Decline, Cancel and part purchases can each break or double-charge committed history today (section 4, verified in section 12). Under the pairing rule, an overlay can only ship together with its block. Part purchases also need a state patch: today a committed purchase is charged but never applied.
4. **"Rewind before that flight" frees nothing.** Rewinding is what creates the committed future. The honest "way out" is *when the item frees up*. The exceptions are recovering an Aboard vessel, stopping a loop and a Re-Fly of the flight that holds it (section 6).
5. **Decline and Cancel, recommended:**
   - Block Decline on an offer the committed future accepts.
   - Block Cancel only when a committed row later completes, fails or cancels that contract (section 7).
6. **The Career window becomes redundant** once Mission Control and Administration carry the annotations and stock strategy state is patched from the ledger. The Kerbals window can return to Advanced once the VAB crew dialog shows reserved kerbals (section 8).
7. **The "No new player-facing UI surfaces" rule needs one bounded exception** for annotating stock controls (section 9).

---

## 1. The problem and the owner's rulings (interview, 2026-09-25)

Each surface covers a different kind of state:
- The Timeline window shows PAST states of the career systems, and that is fine.
- The stock screens show CURRENT state, and that is also fine.

The unsolved problem is explaining WHY an action on a stock screen is blocked, when the cause is a reservation made on behalf of a future state. Parsek's timeline is append-only, and the blocks exist to prevent paradoxes. Today that explanation is either in the wrong place, a Parsek table the player must cross-reference, or it arrives as a surprise popup after the click.

| Question | Owner ruling |
|---|---|
| Problem | "Wrong place" and "surprise blocks". The core is explaining the paradox rule, not listing state |
| Overlay depth | Mark plus why. The why states the fact, the append-only rule and the way out. No jump links |
| VAB/SPH crew dialog | Show reserved kerbals marked (greyed, with a reason) instead of hiding them |
| Scope | Also audit whether the blocks themselves are complete |
| UI rule | Propose an explicit amendment |
| What stays in Parsek windows | Undecided at the interview. This document recommends (section 8) |
| Existing overlay layer | The owner had forgotten it; the analysis starts from it |

## 2. Principle: which surface owns which question

| Question the player asks | Owner surface |
|---|---|
| What happened, and when? | Timeline window (unchanged) |
| What do I have right now? | Stock screens, already patched to the ledger by `KspStatePatcher` (strategies are the exception, section 4 row S1) |
| Can I do this, and if not, why not? | **The stock control the player is about to click** |
| What is scheduled ahead of me? | Timeline window, as dated future rows (unchanged) |

The third row is what this document places. The answer always sits on the control itself: its disabled state, its existing stock tooltip, or stock's own reason field.

**The pairing rule** (the PR #721 invariant, carried forward): for every clickable kind, the mark and the click-block read **the same predicate helper**.
- A mark with no block misleads the player.
- A block with no mark is the surprise block the owner wants removed.

## 3. What exists today, and what is wrong with it

`StockUiOverlayController.cs` (`[KSPAddon(SpaceCentre)]`) attaches an 18x18 `OverlayBadge` to stock rows. The badge is a uGUI `RawImage` showing the stock alarm icon, and its tooltip box is drawn in IMGUI. Separate Harmony prefixes refuse actions with `CommittedActionDialog.ShowBlocked`, a popup titled "Action Blocked" with an OK button.

| Stock screen | Mark today | Tooltip today | Block today |
|---|---|---|---|
| R&D tech tree | gold badge on a node a committed future researches | `Committed at UT 183420 - recording 'Mun Lander 3' (+1 more committed)` | `TechResearchSpendPatch` / `TechResearchPatch`: "already committed on your timeline at UT n". Also refuses when projected science is short |
| Astronaut Complex | badges: future-hired, future-retired, reserved, lost, retired stand-in | `Reserved - held by a committed flight (Parsek)`, `Lost on a committed flight (Parsek)`, `Will be hired at UT n` | `KerbalHirePatch`, `KerbalDismissalPatch` |
| Mission Control | blue badge on an Offered contract a committed future accepts | `Will be accepted at UT n` | `ContractAcceptPatch` (+ `MissionControl.OnClickAccept` pre-block) |
| Funds / Science widgets | none; the widget hover shows a tooltip | `Total / Reserved / Short by` (`CurrencyReservationOverlay.cs`; SPACECENTER and FLIGHT only) | science enforced; funds advisory (P15 / D7) |
| KSC facility menu | none | none | `FacilityUpgradePatch` / `FacilityUpgradeSpendPatch` (the dialog prints the raw facility id) |
| VAB/SPH crew dialog | reserved kerbals **silently hidden** (`CrewDialogFilterPatch`) and swapped (`CrewAutoAssignPatch`) | none | the hiding is the block |
| Administration | none | none | **none** |
| Part list / purchase | none | none | **none** |

Defects:

1. **No why.** No text states the append-only rule or the way out. The text also uses raw UT where every Parsek window uses `KSPUtil.PrintDateCompact`, and contains em dashes, against the house style.
2. **The badge is custom-drawn and hover-only.** Its IMGUI tooltip box is a Parsek-drawn surface on a stock screen, and it uses none of the stock "disabled with reason" mechanisms.
3. **Mission Control loses its badges on a tab switch.** `MissionControl.RebuildContractList()` destroys every row on each tab change, filter change, accept, decline and `onContractsListChanged`. The controller decorates only at spawn and on `OnTimelineDataChanged`. The v1 plan accepted this as edge case E6.
4. **Contract Configurator switches the Mission Control path off.**
   - CC builds its own rows (`PrfbMissionListItem`, with a `ContractContainer` in `Data`), so the row lookup returns null and the overlay disables itself.
   - CC also replaces the Accept listener, bypassing the `OnClickAccept` pre-block, so only the `Contract.Accept` backstop refuses.
   - Read from CC source; not reproduced in game.
5. **An Astronaut Complex opened from the VAB/SPH is undecorated.** `CrewAssignmentDialog.onOpenACProceed` fires `onGUIAstronautComplexSpawn` in the EDITOR scene, and the addon runs in SpaceCentre only.
6. **Marks and blocks go stale.**
   - The committed-future slice is `MilestoneStore`'s unreplayed range (`LastReplayedEventIndex + 1 ..`). Only a rewind or revert load resets it (`MilestoneStore.cs:464-467`), and nothing advances it as the clock passes an event. Its only writes are creation (`:144`), restore-from-save (`:456`), reset (`:467`) and removal decrements.
   - Tech and contracts: this is mostly cosmetic, because the item changes state anyway.
   - Facilities: `FacilityUpgradePatch.TryBlockFacilityUpgrade` reads only `facility.id` against `GetCommittedFacilityUpgrades()`, a set with no level and no UT, and the `SetLevel` prefix only checks `lvl > current`. After a rewind or revert the committed 1->2 upgrade's milestone sits at index -1, and the next save writes -1 back, so a later 2->3 upgrade stays refused for good. Only a purge of that milestone event lifts it. Confirmed by `F1_CommittedOneToTwoUpgrade_BlocksEveryLaterUpgradeOfThatFacility_AfterRewind_DocumentsDefect`. On the timeline that recorded the upgrade nothing is blocked, because `CreateMilestone` marks every event replayed (`F1_FreshlyCreatedMilestone_IsFullyReplayed_DoesNotBlock`).
7. **Invisible to the GUI census.** uGUI plus hover-only means neither the GuiTree recorder nor a screenshot captures the layer (todo `GUI-INVENTORY-STOCKUIOVERLAY-BADGES-ARE-INVISIBLE-TO-BOTH-CENSUS-INSTRUMENTS`). Moving to stock mechanisms does not fix that by itself.

**Status after PR 1 (2026-09-25):**
- Defect 1 (text): fixed. `ReservationExplanation.cs` builds the section 6 text; the badge hover and the `CommittedActionDialog` refusal show the same body, with calendar dates, no raw UT and no em dashes. The facility dialog names the building through `FacilityDisplayNames`.
- Defect 6 (stale marks and blocks, F1): fixed. Every mark and click-block reads one `CommittedFutureIndex` (`CommittedFutureIndex.cs`) over the effective ledger, keyed by UT. The `MilestoneStore.GetCommitted*` / `FindCommittedEvent` queries are deleted. The committed-dismissal mark, which read milestone `CrewRemoved` events through a narrow fallback, now reads a `KerbalDismissal` ledger row like every other kind and also blocks Dismiss and crew assignment (todo KERBAL-DISMISSAL-ON-THE-TIMELINE, game-actions design section 9.12.1).
- Defect 7, partly: every decoration pass now logs `decorate screen=<S> tab=<T> items=N marked=M blocked=B` plus one Verbose line per decorated item with its `why` text (`StockUiDecorationQuery.cs`), so KSP.log records what each screen showed. Defects 2-5 and the badge itself are section 10 step 2.

**Status after PR 7 (2026-09-25):** the KSC facility menu row of the table above now has a mark and a why. Upgrade is greyed out, with the explanation in a stock tooltip, for a facility the committed timeline upgrades later; the refused click (`FacilityUpgradeSpendPatch`) is no longer a surprise. Details in section 10 step 8.

**Status after PR 2a (2026-09-25):** defects 2 and 5 are fixed for R&D and the Astronaut Complex (stock mechanisms, scene-independent postfixes); Mission Control (defects 2, 3, 4) is fixed by PR 2b (section 10 step 2). No stock screen carries a Parsek badge any more and `OverlayBadge.cs` is deleted. The per-screen pass lines are now written by the postfixes: once per `RDTechTree.RefreshUI` (and once after the tree spawns) and once per `AstronautComplex.UpdateCrewCounts`.

**Status after PR 6 (2026-09-25):** the VAB/SPH crew dialog row of the table above is replaced. A reserved kerbal is listed with stock's inactive look and the locked-with-reason tooltip instead of being hidden, every seat path refuses him through the old filter's own predicate, and the pass line is written once per `BaseCrewAssignmentDialog.CreateAvailList` (`decorate screen=CrewAssignment tab=Available ...`). Details in section 10 step 7.

## 4. Block audit: is every reservation actually enforced?

Verdicts:
- **BLOCKED:** refused today.
- **SAFE:** the ledger walk reconciles the conflict.
- **HOLE:** committed history can be broken or double-charged.
- **ADVISORY:** shown but not enforced.

| Id | Player action now, against a committed future | Verdict | Mechanism / evidence |
|---|---|---|---|
| T1 | Research the same tech node | BLOCKED while the later row has no capture number; live-proven after a rewind (KB-3 `2026-09-27_1238`). Since owner ruling 2026-12-06 a numbered row, paid or a free unlock (23:32: a later free action does not block paying earlier), leaves it ALLOWED EARLIER (xUnit `PurchaseEarlierThanCommittedTests`) | `TechResearchPatch`, predicate `IsTechResearchBlocked` over `HoldsEarlierPurchase`. Allowed earlier: charged now from free science (the science check `IsScienceShort` runs on that path), the later row `PurchaseAlreadyOwned`; the node tooltip and side panel carry the note `Researched on <date> on timeline. You can research earlier: the later research is then not charged.`, or for a free later row `Researched on <date> on timeline at no cost. You can research earlier, but you pay for it now.` |
| T2 | Research a different prerequisite path | SAFE | `PatchTechTree` unlocks the committed node at its UT regardless |
| S1 | Activate a strategy the future activates; deactivate one it relies on; fill slots it needs | BLOCKED (PR 5); the Accept and Cancel buttons and the CanBeActivated primitive live-proven after a rewind (KB-4 `2026-09-28_2031`) | `StrategyCanBeActivatedPatch`, `AdministrationSetSelectedStrategyPatch`, `AdministrationButtonBackstopPatch`; see "S1" below |
| C1 | Accept the same contract | BLOCKED; live-proven after a rewind (KB-3 `2026-09-27_1238`) | `ContractAcceptPatch` |
| C2 | Accept other contracts until the slots the future needs are full | **HOLE**, blocked in PR 4; live-proven after a rewind (KB-4 `2026-09-28_2031`) | See "C2" below |
| C3 | Decline an offer the future accepts | **HOLE**, blocked in PR 2b; live-proven after a rewind (KB-4 `2026-09-28_2031`) | Silently overridden; section 7.2 |
| C4 | Cancel a contract the future completes, fails or cancels | **HOLE**, blocked in PR 3; live-proven after a rewind (KB-4 `2026-09-28_2031`) | Completion zeroed with a possible cascade; penalties charged twice; section 7.3 |
| C6 | Complete now (a present-day flight) a contract the future fails or cancels | Not blockable (world-driven); ledger FIXED (branch `fix-reservation-ledger`) | The completion is credited now. The committed fail or cancel penalty used to be charged later as well (the 7.5 ledger defect); the walk now marks a fail / cancel of an already-resolved contract ineffective, so it charges nothing (`ChargeOnceLedgerTests.C6_*`) |
| C5 | Complete now (another flight) a contract the future completes | SAFE | Earliest wins; the later completion is `Effective=false` (`ContractsModule.cs:393-450`) |
| F1 | Upgrade a facility the future rebuilds, upgrades through a row with no capture number, or whose destruction a committed repair covers (since owner ruling 2026-12-06 an ordinary numbered committed upgrade no longer holds it) | BLOCKED (over-block fixed in PR 1); live-proven after a rewind (KB-3 `2026-09-27_1238`); the future-Rebuild half (owner ruling 2026-10-07) and the covering-repair half (todo `FACILITY-UPGRADE-FREE-REPAIR-REWRITES-COMMITTED-REPAIR`), both branch `facility-rebuild-block`, are xUnit only | By facility id at any level; after a rewind it is never lifted by the clock (section 3 item 6, verified). Since 2026-10-07 a committed Rebuild row (a `FacilityUpgrade` marked `FacilityDowngrade`) is indexed as a level change, so it holds Upgrade too. Stock's `UpgradeFacility` runs the same free `ResetStructures` repair as the Rebuild and leaves Upgrade clickable on an out-of-service facility, so a committed repair covering the current destruction holds Upgrade as well: the Upgrade and the Rebuild read the same rows (`FacilityLevelChangeBlockers`). **Owner ruling 2026-12-06 (todo FACILITY-UPGRADE-EARLIER-THAN-COMMITTED):** after a rewind the player may buy a level earlier than the timeline does, paid from free money now (the reserved floor still counts the later row, so money reserved for it cannot pay); the later row of the level then owned is not counted (purchase state rule, design 3.15 step 6). The Upgrade now reads only the level changes `StockUiReservationPredicates.HoldsFacilityUpgrade` keeps (a Rebuild, or an upgrade row with `CaptureSequence <= 0`) plus the covering repairs (`FacilityUpgradeBlockers`); the Rebuild still reads every level change. xUnit `FacilityUpgradeEarlierThanCommittedTests`; lane `RW-27-facility-upgrade-earlier`, never flown |
| F2 | Rebuild (Left Ctrl "Rebuild lvl N", a paid downgrade) before a committed level change of the same facility, or while a committed repair covers its destruction | BLOCKED (owner ruling 2026-10-07, branch `facility-rebuild-block`); xUnit only, not flown | Was a HOLE once #2042 booked the Rebuild as a level-change row: levels are absolute, so a Rebuild before a committed upgrade turned it into a two-level jump at one step's price, and the Rebuild's free `ResetStructures` repair made a committed covering repair ineffective (`FacilityAlreadyIntact`). Now `FacilityRebuildBlock` refuses `SpaceCenterBuilding.DowngradeFacility` and the facility menu greys Rebuild; see section 10 step 8. The Upgrade's same free repair is held the same way (F1) |
| F3 | Repair a facility the future repairs | Was BLOCKED (operator ruling 2026-09-26, branch `fix-ksc-repair-block`); live-proven after a rewind (KB-2 `2026-09-27_1024`). Since owner ruling 2026-12-06 (23:32 for a free one) a covering repair of any cost, numbered or not, leaves Repair ALLOWED EARLIER: charged now, the later repair finds the building intact (`FacilityAlreadyIntact`), the menu carries the note (`... at no cost. You can repair earlier, but you pay for it now.` for a free row); only the click reservation still greys Repair. Upgrade and Rebuild stay held by a covering repair of any cost (xUnit `FacilityRepairEarlierThanCommittedTests`) | Was a funds HOLE: every repair row charges `FacilityCost` (`FundsModule.cs:165`) without checking the building was destroyed. `FacilityRepairBlock` refused `SpaceCenterBuilding.RepairFacility` and the facility menu greyed Repair (section 10 step 8) until the 2026-12-06 ruling deleted that refusal; it now logs the allow line only. The walk also stopped charging a repair of a building its own rows already have intact (branch `fix-reservation-ledger`, `FundsModule.ShouldChargeFacilityRepair`); a repair with no row for its building still charges |
| P1 | Purchase a part (entry cost) the future purchases | **HOLE** (verified), closed by PR 8; the R&D part purchase and purchase-all live-proven after a rewind (KB-4 `2026-09-28_2031`). Since owner ruling 2026-12-06 a numbered row, paid or free, leaves the single purchase ALLOWED EARLIER (the later row `PurchaseAlreadyOwned`, the tooltip note `Purchased on <date> on timeline. You can purchase earlier: ...`, or `... at no cost. You can purchase earlier, but you pay for it now.`); a row with no capture number still blocks; R&D purchase-all still skips the part (it checks no total against free funds), naming it `Purchased on <date> on timeline, buy it on its own to purchase it earlier.`; the same for part upgrades (xUnit `PurchaseEarlierThanCommittedTests`) | No block. A purchase is only a `FundsSpending` row (`FundsSpendingSource.Other`, `DedupKey` = part name). Stock purchased state is rebuilt only in bypass-entry-purchase mode (`KspStatePatcher.cs:920-930`), where purchases are free. With bypass off, the committed row is charged at its UT but nothing marks the part purchased, and buying it now charges the entry cost a second time. See "P1" below. **Closed by PR 8** (block + state patch, section 10 step 9) |
| K1 | Assign / hire / dismiss a reserved or committed kerbal via VAB, SPH or Astronaut Complex | BLOCKED; the hire live-proven after a rewind (KB-3 `2026-09-27_1238`), the Astronaut Complex dismiss and the VAB crew-dialog seat (KB-4 `2026-09-28_2031`) | Since PR 6 the crew dialog lists the kerbal greyed and refuses every seat path (click, Fill, drag-drop) through `KerbalsModule.ShouldFilterFromCrewDialog`, the predicate the old hiding filter used; `CrewAutoAssignPatch` swaps or empties a seat a manifest already gives him (PR 6 closed its empty-replacement-map skip, which left him seated when no stand-in existed at all); hire / dismiss patches |
| K2 | EVA / crew-transfer / rescue a reserved kerbal already aboard a live non-active vessel | BLOCKED (branch `overlay-gaps`); the EVA backstop and the portrait grey live-proven (KB-5 `2026-09-28_2033`); the transfer and the hatch dialog have no seam path and stay headless-proven | Was a HOLE: no `onCrewTransferred` / `onCrewOnEva` guard, and no swap on a `[` / `]` vessel switch, so the spawn-time crew dedup (`VesselSpawner.RemoveDuplicateCrewFromSnapshot`) emptied the seat in the recorded flight. Now the portrait EVA button and the hatch dialog's EVA / Transfer are greyed with the reason, and `FlightEVA.spawnEVA` / `CrewTransfer.Create` refuse, for a kerbal a committed flight holds aboard a vessel that continues no committed flight; see section 10 step 10 |
| Sc1 | Collect science on a subject the future credits | SAFE | See "Sc1" below |
| M1 | Achieve a milestone the future achieves | SAFE | Earliest wins (`MilestonesModule.cs:54-114`); records stay effective by design |
| $1 | Spend funds the future needs | ADVISORY | The walk can go negative; the stock bar shows the projected minimum, so stock's own affordability checks gate KSC purchases; `CanAffordFundsSpending` has no caller (P15 / D7) |

**S1: strategies.**
- `StrategyLifecyclePatch` is capture-only postfixes.
- A second activation of the same id overwrites with a Warn (`StrategiesModule.cs:103-107`) and charges the setup cost again (`FundsModule.cs:171`).
- `StrategiesModule.GetAvailableSlots` (`:199`) has no production caller.
- No production code writes stock `StrategySystem` or calls `Strategy.Activate()` / `Deactivate()`. The only caller is the automation-only command seam (`TestCommandKscAction.cs:982`, `:1040`, armed by `PARSEK_TEST_COMMANDS`). So after a rewind a committed activation is charged, but the stock strategy never switches on.
- `docs/parsek-game-actions-and-resources-recorder-design.md:322/340` claims a "UT=0 reservation ... blocks new strategy activations entirely", which no code does.
- All four bullets were re-checked 2026-09-25. The overwrite and the double setup charge are pinned by `S1_SecondActivationOfTheSameStrategy_OverwritesAndChargesSetupAgain_DocumentsHole`.
- **Status: fixed by PR 5** (branch `stock-ui-strategies`). The walk is unchanged (the cell above stands); the duplicate activation is refused at the stock control. Rules, in `StrategyReservationPredicates.cs`:
  - Activation of S is refused when a committed StrategyActivate row for S is still ahead, or when a peak walk (stock's active set now + S, then the committed future activations and deactivations of every strategy in UT order, deactivations first at one UT, an on-and-off pair of one strategy at one UT holding its slot only for that moment, the limit raised at each committed Administration upgrade) exceeds the slot limit at a committed activation. An overflow at now alone is stock's own check.
  - The same walk refuses S when, at a committed activation of another strategy X with S still active, stock's conflict rule would refuse X with S and allow it without S. The rule is `StrategySystem.HasConflictingActiveStrategies(string[] groupTags)`, which `Strategy.CanBeActivated` calls with `GroupTags` (`Config.GroupTags`, the comma-split `groupTag`). `StrategyReservationPredicates.StockHasConflictingActiveStrategies` mirrors its IL line for line, including a stock quirk: the final pass indexes the FULL strategy list with the active list's positions, so it reads the first activeCount strategies in list order, active or not.
  - Stock-first precedence (ruling 2026-09-25 after the GUI-28 census, finding F7; the same rule as Mission Control's slot block): every refusal here applies only when stock's own `CanBeActivated` (for Cancel, `CanBeDeactivated`) allows. When stock already refuses for its own reason, the `CanBeActivated` postfix leaves stock's result and reason untouched, the Cancel refusal is not applied, and the `BtnInputAccept` backstop lets stock handle the click (`StrategyReservationGate.TryRefuseActivation(id, stockAllows, ...)`; the one-argument overload asks stock with the postfix standing aside). Before this, with 1 of 1 slots used, "a committed activation needs this slot" replaced stock's slot-full reason on every inactive strategy. Follow-up (branch `overlay-gaps`): when stock refuses and a committed StrategyActivate of the SAME strategy is still ahead, the postfix appends that activation's fact after stock's reason, on its own line in the same stock reason field (`StrategyReservationPredicates.AppendCommittedActivationToStockReason`); stock's result is untouched, so stock's refusal stays the block.
  - The Accept / Cancel button (`UIStateButton`) has no disabled picture: `Enable(false)` only clears `interactable`, so a refused button looked enabled, for stock's own refusals too (census finding F1). While a PARSEK refusal disables it the button's image is tinted with its own `ColorBlock.disabledColor` (half alpha when neutral), and the captured stock colour is restored on the next unblocked selection (`StockUiAdministrationDecoration`, `SetSelectedStrategy` and `UpdateStrategyStats` postfixes).
  - A PLAYER deactivation of S is refused while a committed StrategyActivate or StrategyDeactivate row for S is still ahead. No other committed row depends on S being active: `StrategiesModule.TransformContractReward` is an identity no-op and the conversion rows replay as captured, without a strategy id.
  - `KspStatePatcher.PatchStrategies` (`StrategyStatePatcher.cs`) writes the walk's active set into `StrategySystem` through `Strategy.Load` / `Unregister` + `isActive` (no charge, refund or capture), leaves strategies the ledger never activated alone, and does not apply an activation dated after now or a deactivation the committed timeline makes only later.
  - KSPCF auto-expiry is not blocked (`CanBeDeactivated` is unpatched) and is captured as a StrategyDeactivate row, so the patch never re-activates an expired strategy the ledger has recorded.
  - A ledger state stock's conflict rule would not allow (reachable only through some other path) is applied as the ledger has it and warned once per distinct set; the patch never switches one off, which would re-activate on the next patch.
  - Load timing (verified with ilspycmd): `StrategySystem.OnLoad` only starts `OnLoadRoutine`, which yields one frame, clears the list and fills it in the private `LoadStrategies(List<ConfigNode>)`. The ksp-load recalc runs synchronously inside `ParsekScenario.OnLoad`, before that (and possibly before stock's module is even added, with `StrategySystem.Instance` null). A patch that finds no loaded list therefore applies nothing, logs at Verbose and leaves a one-shot request holding a snapshot of the walk's state; `StrategySystemLoadStrategiesPatch`, a postfix on `LoadStrategies`, runs it once the list exists. Only in Career; dropped when a newer recalc starts, when it was made for another `StrategySystem` instance (scene change) or another save.
  - A patch that switches a strategy on after its `ActivateUT + LongestDuration` hands KSPCF an already-expired strategy: stock's next tick expires it and records a real StrategyDeactivate row at now. Benign and one-shot.
  - Not covered: a KSPCF expiry that replays after a rewind appends a second StrategyDeactivate row the walk ignores with a Warn (pre-existing; filed as `STRATEGY-EXPIRY-REPLAY-DUPLICATE-DEACTIVATE-ROW`; fixed 2026-09-25 with option c: a `Strategy.Update()` prefix applies the committed deactivation before stock's expiry check, `StrategyExpiryGate`).

**C2: contract slots.**
- `ContractsModule.GetAvailableSlots` has no caller.
- `KspStatePatcher.PatchContracts` restores committed accepts with no slot check (`ContractsModule.cs:565`: "can be negative if over-subscribed").
- **Status: blocked in PR 4** (branch `stock-ui-slots`, section 10 step 4). Accept of an Offered contract the committed timeline does not accept is refused when a new accept now would leave a committed accept without a slot. `GetAvailableSlots` still has no caller and `PatchContracts` still has no slot check; with the block in place only a committed history that was already over the limit reaches it.
- **Pairing interpretation for C2.** The slot block has no per-row mark: it applies to every non-committed Offered contract at once while the committed timeline needs every free slot, so marking each row would say nothing row-specific. The annotation is the reason in the detail panel (`Accept is unavailable` + the explanation), written by the same decision that greys Accept and refuses in the backstops. The pairing rule reads here as: the slot-refused set == the greyed-Accept set == the backstop and CC `CanAccept` refusals (`ContractSlotReservationTests.Pairing_*`).

**P1: part purchases** (verified 2026-09-25).
- Capture: stock `PartListTooltipController.onPurchaseProceed` (EDITOR) and `RDTech.PurchasePart` (R&D) add the part to `ProtoTechNode.partsPurchased` and fire `GameEvents.OnPartPurchased`. Stock `Funding.onPartPurchased` deducts `entryCost` from that event unless bypass is on. `GameStateRecorder.OnPartPurchased` (`GameStateRecorder.Handlers.cs:367`) records `PartPurchased` (key = part name, `cost=` 0 under bypass), and `ConvertPartPurchased` (`GameStateEventConverter.cs:569`) turns it into a `FundsSpending` row. `Ledger.AddAction` does not dedupe.
- (a) After a rewind before a committed purchase, the part shows unpurchased, because the rewind quicksave predates the purchase. With bypass off, **nothing marks it purchased at the committed UT**. `PatchTechTree` keeps an already-available node's proto as found, and `EnsureAvailableProtoTechNode` gives a newly unlocked node an empty `partsPurchased`, rehydrating parts only under bypass (`KspStatePatcher.cs:901-930`). The committed row is still charged at its UT, so the player pays and never gets the part.
- (b) Buying it now adds a second row, and the walk charges both. Pinned by `P1_BuyNowPlusCommittedPurchase_ChargesTheEntryCostTwice_DocumentsHole` and `P1_PartPurchase_BecomesAFundsOnlyRowKeyedByPartName`. With bypass on, both rows cost 0, so there is no hole (`P1_BypassEntryPurchase_PurchaseIsFree_NoDoubleCharge`).
- (c) Tech research, the closest analogue, pairs a block with a state patch. `TechResearchPatch` / `TechResearchSpendPatch` refuse a node in the committed slice, and `PatchTechTree` unlocks the committed node at its UT on every current-UT recalc. Part purchases have neither half.
- Reference mods: Contract Configurator's `UnlockPart` behaviour writes stock purchased state directly (`ptn.partsPurchased.Add(part)` + `SetTechState`, only when bypass is off). That is the pattern for the state half. KSPCF has no purchase gating. RP-1 is not in the local mods tree; its `Harmony/PartListTooltip.cs` greyout is cited from the earlier read.
- `PartPurchased` is a milestone event (not in `IsMilestoneFilteredEvent`), so the stale `MilestoneStore` slice could key a block today. It must not: it has the same never-lifts defect as F1.

**Sc1: science subjects.**
- The ledger's cap walk sets `EffectiveScience = min(awarded, max - credited)`, earliest first (`ScienceModule.cs:242-256`).
- `ScienceSubjectPatch` reads the cutoff walk and does not see future credits. It is not the safety mechanism.

**What this means for overlays:**
- **Blocks that must ship with their overlays:** S1 (shipped in PR 5), C2, C3, C4 and P1. P1 also needs a state patch (section 10 step 9).
- **Ledger or flight defects with no control to mark:** the unconditional double penalty behind C4 and C6 (section 7.5). File these as bugs. F3 was later ruled a block at the Repair control (2026-09-26), and K2 a block at the stock EVA / Transfer controls (branch `overlay-gaps`, section 10 step 10).
- **Silent ledger dedupe is rejected** (D4 / D5, owner ruling 2026-09-25). The ledger is an append-only record that is recalculated, and whether a duplicate is legitimate depends on WHEN it happened. So P1 gets a visible block at the stock control, like T1. The double penalties stay ledger bugs outside this program. F3 was later ruled the same way as P1 (operator ruling 2026-09-26): a visible block at the facility menu's Repair control.

## 5. Where each annotation goes, screen by screen

Common technique:
- Postfix the method that BUILDS or REFRESHES each stock row or button, never "decorate once at spawn": stock rebuilds rows and resets button state constantly.
- Text goes into the stock tooltip or reason field.
- Prefer postfixes: RP-1 replaces several of these methods with false-returning prefixes, and CC replaces listeners.
- Predicates are cached and invalidated on `LedgerOrchestrator.OnTimelineDataChanged`. `CanAffordScienceSpending` runs a full recalc, so it may not run per row or per frame. Since PR 1 the predicates read `CommittedFutureIndexCache.Current`, which is rebuilt only when the effective ledger, the effective recording set or the committed milestones change (or on an explicit invalidation), and each decoration pass fetches it once.

| Screen | Mark | Why | Block at the control | Reference | Difficulty |
|---|---|---|---|---|---|
| **R&D tech tree** | postfix `RDNode.UpdateGraphics`, tint via `graphics.SetIconColor` (runs after `SetButtonState`, which resets the colour) | postfix private `RDNode.GetTooltipCaption`, append to the stock node tooltip | postfix `RDController.UpdatePanel`: `actionButton.Enable(false)` + reason (it re-enables Research whenever a node is shown) | RP-1 `Harmony/RDNode.cs`, `RDController.cs`. `RDController.nodes` is public, so the current reflection is unneeded | easy |
| **Administration** | stock greys the row (`#bdbdbd`, state "na") | stock prints the reason in orange atop the description | ONE postfix on `Strategies.Strategy.CanBeActivated(out string reason)`; it also refuses `Activate()`, which checks `CanBeActivated`. Bypass while `GameStateRecorder.IsReplayingActions` is set. **Deactivation needs care:** stock `Strategy.Update()` auto-expires an active strategy once `dateActivated + LongestDuration <= now` by calling `Deactivate()`, which is gated on `CanBeDeactivated` (`Strategy.cs:1289`, `:1609`). A blanket `CanBeDeactivated` postfix would stop the expiry and re-post the stock expiry message every frame. Refuse only on the player path (Administration's button state and its deactivate confirmation), or bypass whenever the stock expiry condition holds | Strategia `CanActivate(ref reason)`; RP-1 `Harmony/Administration.cs` | easy; needs the S1 predicate |
| **Mission Control: Available** | the row's own stock label: a prefix on `MissionControl.AddItem(Contract, bool, string label)` supplies `label` (drawn by `MCListItem.Setup`), so every rebuild re-applies it (fixes the tab-switch loss). For CC: a cheap row-count change check while open, resolving `Data` as `MissionSelection`, then `Contract`, then any object with a `Contract`-typed `contract` field | postfix `UpdateInfoPanelContract`, append to `contractText` (as KSPCF `ShowContractFinishDates` does) | Accept: postfix `RefreshUIControls`, `btnAccept.interactable = false`; slot reason (C2). **Under CC this is not enough:** CC's `OnSelectContract` calls `UpdateInfoPanelContract` and then OVERWRITES `btnAccept.interactable = ContractConfigurator.CanAccept(...) && ...` (`MissionControlUI.cs:1268-1271`), so also postfix `ContractConfigurator.CanAccept(Contract)` when CC is loaded. Decline: section 7.4 | CC `MissionControlUI.cs`; RP-1 `Harmony/MissionControl.cs` | moderate |
| **Mission Control: Active** | the same `label` prefix: `<title> - completes / fails / cancelled on <date> on your committed timeline` (done in PR 3) | the same detail-panel postfix | Cancel: section 7.4 | - | moderate |
| **Astronaut Complex** | postfix `AddItem_Applicants` / `_Available` / `_Assigned` / `_Kia`: `CrewListItem.SetLabel("Reserved until Y2 D114")` | postfix `CrewListItem.SetTooltip`, append to `TooltipController_CrewAC.descriptionString` | `SetButtonEnabled(false, title, caption)` (stock "locked with reason"); re-apply in a postfix on `UpdateCrewCounts`, which re-unlocks applicants. Also covers the EDITOR-opened complex (defect 5) | RP-1 `Harmony/AstronautComplex.cs`, `CrewListItem.cs`; Crew R&R `SetLabel`. Hazard: Enhanced Astronaut Complex clones rows | easy-moderate |
| **VAB/SPH crew dialog** (owner: show marked) | replace `CrewDialogFilterPatch`'s hiding with a postfix on the `AddAvailItem(pcm, out CrewListItem, ...)` overload, applying stock's `crew.inactive` look: `disabledCrewListSprite`, greyed name, `UIDragPanel.dragEnabled = false`, `MouseoverEnabled = false` | `SetButtonEnabled(false, "Reserved", "<why>")` | keep `CrewAutoAssignPatch`'s swap, so a reserved kerbal never lands in a seat | RP-1 `Harmony/BaseCrewAssignmentDialog.cs`. Do NOT copy Crew R&R's `rosterStatus = 9001` trick | moderate |
| **KSC facility menu** | - | attach a stock `TooltipController_Text` with `RequireInteractable = false` | postfix protected `KSCFacilityContextMenu.OnFacilityValuesModified` (re-runs on structure events): `UpgradeButton.interactable = false` (private; `AccessTools.FieldRefAccess`). `onFacilityContextMenuSpawn` fires before the buttons fill, so do not decorate there. Fix the raw facility id via `FacilityDisplayNames` | RP-1 `Harmony/KSCFacilityContextMenu.cs` | easy |
| **Part list / purchase** (P1) | skip per-icon badges: `EditorPartIcon` is rebuilt on every refresh and KSPCF transpiles those paths | postfix `PartListTooltip.Setup` (both overloads): reason in `textGreyoutMessage` | disable `buttonPurchase` and `buttonPurchaseRed`. NOT `EditorPartList.GreyoutFilters`, which makes the part unusable rather than unpurchasable. Backstop: prefixes on the private `PartListTooltipController.onPurchaseProceed` and on `RDTech.PurchasePart(AvailablePart)`. An `OnPartPurchased` hook is too late, because stock `Funding.onPartPurchased` deducts on that event. The R&D part list has the same need | RP-1 `Harmony/PartListTooltip.cs`; CC `UnlockPart` for the state patch | moderate |
| **Funds / science widgets** | - | keep the `CurrencyReservationOverlay` tooltip; extend its scene gate to the EDITOR, where funds are spent (todo `RESERVATION-OVERLAY-GAPS` (a)) | funds gate per P15 / D7 | - | easy |

Not worth it:
- **Tracking Station vessel list:** `TrackingStationWidget.Update()` rewrites its text every frame, and no reservation decision is taken there.
- **Science subjects:** SAFE via the cap walk (Sc1); nothing to block, so nothing to mark.
- **Game modes:** Science mode has no contracts or strategies, so only R&D, Astronaut Complex, VAB and facility annotations apply. Sandbox has no committed career state.

### 5.1 Hook corrections from the decompile pass (2026-09-25)

Every hook above and in section 7.4 was re-checked against the KSP 1.12.5 decompile and the local CC / KSPCF source. The per-member record is `docs/dev/research/stock-ui-hooks-decompile-2026-09-25.md`. Where it disagrees with the table above, it wins. The changes that alter the plan:

1. **Decline / Cancel button state goes in `MissionControl.UpdateInfoPanelContract`, not on `Contract.CanBeDeclined` / `CanBeCancelled`.** Fourteen stock contract types (FinePrint, Sentinel, the construction and repair contracts) override both without calling base, and `ExplorationContract` refuses both outright, so a base-method postfix misses most contracts. `UpdateInfoPanelContract` is the only stock reader and CC's select handler calls it too. The backstop prefixes on the non-virtual `Contract.Decline()` / `Cancel()` stay. `ContractSystem.RebuildContracts()` also calls `Cancel()`, so the Cancel prefix must not refuse that path.
2. **The per-contract Accept block goes in the same `UpdateInfoPanelContract` postfix.** `RefreshUIControls` sets `btnAccept` from the slot count for all contracts and does not run on row selection; its postfix only re-applies the block for the selected contract.
3. **Stock strategy auto-expiry is dead code without KSPCF.** Stock's duration getters read fields that are never set and return 0; expiry and the minimum-duration gate exist only through KSPCF's `StrategyDuration` fix (installed in the dev and harness instances). Refuse deactivation on the PLAYER path only: a postfix on `Administration.SetSelectedStrategy` plus a prefix on the cancel-confirm path. `Strategy.Load(ConfigNode)` activates without charging and can serve the ledger-to-stock state patch.
4. **CC rows never go through `MissionControl.AddItem`.** The `label` prefix covers stock rows only, and a non-empty label replaces the whole title (colour and Archive prefixes included), so the prefix must build the full title. CC also removes the stock button listeners, so `MissionControlAcceptPatch` never runs under CC.
5. **An editor part purchase bypasses `RDTech.PurchasePart`.** The P1 backstop is `PartListTooltipController.onPurchase` plus the R&D "purchase all" branch of `RDController.ActionButtonClick`.

Smaller corrections:
- `AstronautComplex.AddItem_*` return `void`.
- The Astronaut Complex tooltip append hooks `TooltipController_CrewAC.SetTooltip` and sets `showTooltip = true`, because `SetButtonEnabled` rebuilds the text through the controller.
- R&D `actionButton` doubles as "purchase all parts" on researched nodes, so the `UpdatePanel` postfix checks the node state.
- A tint on a FADED node survives the next refresh, so the postfix resets the colour when the mark clears.
- A `TooltipController_Text` added from code has no `prefab` and draws nothing until one is copied from a stock controller.
- There is no shared "one-shot Warn on target resolution failure" helper: each patch's `TargetMethod()` warns and returns null, and `ParsekHarmony.Awake` logs per patch class.

## 6. The "why" text: fact + rule + way out (superseded by 6.1)

**Finding: for most blocks, the obvious way out does not exist.**
- **Rewind (R) frees nothing.** It reloads the launch quicksave and re-applies every committed action as the timeline replays (`docs/user-guide.md`, "Rewind / Fast-Forward"). Rewinding is what CREATES the committed future.
- **Re-Fly (Rewind-to-Separation)** frees only recording-scoped rows of the superseded subtree. Null-scoped KSC rows (tech, facility, strategy, part, hire, KSC-side accepts) are never tombstoned (`TombstoneEligibility.cs:55-120`). It is also offered only at split Rewind Points.
- **Deleting a committed recording has no player UI**, apart from the ghost-only "X". Mission Delete removes cloned missions only.
- **Todo #430's planned "Revert to launch" shortcut** in the blocked dialog would unblock nothing. Re-scope it to the explanation alone.

**Genuine way-outs that do exist, all for kerbals:**
- An Aboard or Unknown hold ends when the kerbal is recovered from a real vessel continuing that flight (`KerbalsModule.cs:814-825`, `ResolveRecoveryClosureUT`).
- A Recovered hold ends at the flight's recovery UT.
- (Superseded 2026-09-27: the loop is visual only, so a looping chain no longer makes any hold open-ended; the bullets below record the behaviour verified on 2026-09-25.) A hold made open-ended by a looping chain ended only if the loop stopped, because a chain with a looping segment kept `+inf` (`KerbalsModule.cs:808-812`). The loop toggle is an Advanced-only control (`design-ui-basic-advanced.md` section 4.5). Verified 2026-09-25:
  - Turning the loop off releases a **Recovered** hold, which drops to the flight's EndUT (`LoopHold_TurningLoopOff_ReleasesARecoveredHoldOnTheNextWalk`).
  - An **Aboard** or Unknown hold stays open-ended until a recovery closure (`LoopHold_TurningLoopOff_LeavesAnAboardHoldOpenEnded`).
  - The toggle writes `Recording.LoopPlayback` (`RecordingsTableUI.cs:2354`) and runs no recalc itself. `KerbalsModule.PrePass` re-reads the flag on the next ledger walk.
  - The looping segment itself holds no one (`KerbalsModule.cs:783`).

The honest third part is therefore **when it frees up**, plus the kerbal-specific actions above:

| Kind | Proposed text |
|---|---|
| Tech | `Researched on Y2 D114 by the committed flight 'Mun Lander 3'.` `Parsek's timeline is fixed once committed, so this cannot happen earlier or twice.` `It unlocks on that date.` |
| Contract accept / decline | `Accepted on Y2 D114 by the committed flight 'Mun Lander 3'.` + rule + `It becomes active on that date.` |
| Contract cancel | `Completed on Y1 D40 by the committed flight 'Mun Lander 3'.` + rule + `It completes and frees its slot on that date.` (or `Fails ...` / `Cancelled ...`) |
| Contract slots | `A committed flight accepts a contract on Y2 D114 and needs this slot.` + rule + `A slot frees when one of your active contracts ends.` |
| Strategy | `Activated on Y2 D114 on your committed timeline.` + rule + `It becomes active on that date.` |
| Facility upgrade | `Upgraded to level 2 on Y2 D114 on your committed timeline.` + rule + `The upgrade happens on that date.` |
| Kerbal hire | `Hired on Y2 D114 on your committed timeline.` + rule + `They join the roster on that date.` |
| Kerbal on a flight | `Flies 'Mun Lander 3' on your committed timeline.` `A kerbal on a committed flight cannot be used or risked before it ends.` `Free after Y2 D130.` / `Free once 'Mun Lander 3' is recovered.` (the two looping-chain "Held while ... loops" variants were removed 2026-09-27: the loop is visual only) |
| Part purchase | `Purchased on Y2 D114 on your committed timeline.` + rule + `It is purchased on that date.` |
| Kerbal lost | `Lost on the committed flight 'Mun Lander 3'.` `That flight is fixed history.` + the Kerbals window's `If that mission has a rewind point, re-flying it can undo the loss.` A Re-Fly merge tombstones the recording-scoped death row, so by the rule below this is a genuine way out (corrected in PR 1; this row first read "no way out") |
| Kerbal dismissal (informational) | `Dismissed on Y2 D114 on your committed timeline.` + rule + `They leave the roster on that date.` Worded "Dismissed" because the Kerbals window's `Retired` is a stand-in whose seat went back to its owner (added in PR 1) |

Wording rules:
- Use the Kerbals window's crew vocabulary (Kerbals design ruling 19, "one crew vocabulary").
- Dates go through `KSPUtil.PrintDateCompact`.
- Plain ASCII, no em dashes.
- ONE pure `ReservationExplanation` builder per kind feeds the tooltip, the reason field and the backstop `CommittedActionDialog`, so a hover and a refused click say the same thing.
- Add `Re-Fly that flight to change it.` only where a Re-Fly genuinely releases the item.
- Parsek's text is English; stock reason fields are localized. This matches every other Parsek string today.

### 6.1 The owner's wording of 2026-09-27 (supersedes the table above)

The fact + rule + way-out composition above is retired. Every player-facing reservation text (element hover, button hover and caption, refused-click dialog, row label) is ONE short sentence: the participle, the exact date and time (the compact date with hour and minute, `Y1, D06, 14:05`), then `blocked by timeline until then.` No append-only rule sentence, no way-out sentence, never "committed", "your timeline" or "the timeline" (a flight's name may appear). `ReservationExplanationTests.EveryText_FollowsTheOwnersWording_AndNeverSaysYourTimeline` pins it over every builder and the dismissal texts.

| Kind | Text |
|---|---|
| Tech node | `Researched on Y1, D06, 14:05, blocked by timeline until then.` |
| Part | `Purchased on Y1, D06, 14:05, blocked by timeline until then.` |
| Contract accepted later (Accept, Decline) | `Accepted on Y1, D03, 01:53, blocked by timeline until then.` |
| Active contract (Cancel) | `Completed on ...` / `Failed on ...` / `Expired on ...` (deadline expiry) / `Cancelled on ...`, `blocked by timeline until then.` Row label: `- Completed on Y1, D07` (the detail panel's form without the time of day) |
| Contract slot starved (Accept) | `Slot needed from Y1, D03, 01:53 for 'Survey Kerbin' (Zaltonic Electronics), blocked by timeline.` |
| Strategy | `Activated on Y1, D08, 06:00, blocked by timeline until then.` / active: `Deactivated on ...` or `Activated again on ...` |
| Strategy slot | `Slot needed from Y1, D08, 06:00 for 'Outsourced R&D', blocked by timeline.` |
| Strategy conflict | `Conflicts with 'X' from DATE [until DATE], blocked by timeline.` |
| Stock refuses a strategy timeline activates later (gap 2) | stock's own reason, then on its own line `Activated on DATE, blocked by timeline until then.` |
| Facility | `Upgraded to level 2 on Y1, D12, 09:15, blocked by timeline until then.` (several: `to level 2 on A and to level 3 on B`); a Rebuild row `Rebuilt to level 1 on ...`, mixed rows each with their own participle (`Upgraded to level 3 on A and rebuilt to level 2 on B`); repair `Repaired on ..., blocked by timeline until then.`; the Upgrade and Rebuild buttons name every blocking row, level changes and covering repairs, earliest first (`Repaired on A and upgraded to level 2 on B`) |
| Applicant / dismissal | `Hired on ...` / `Dismissed on ...`, `blocked by timeline until then.` |
| Reserved kerbal (label hover, Dismiss, crew dialog, EVA / Transfer) | `Reserved by timeline for 'Mun Lander' until Y1, D09, 18:40.`; open-ended: `... until it is recovered.`; a stand-in held in another's seat: `... in Jebediah Kerman's seat ...` |
| Active stand-in (Dismiss) | `Standing in for Jebediah Kerman, reserved by timeline for 'Mun Lander' until Y1, D09, 18:40.` (the owner's hold end; dropped when open-ended) plus the seat-sharing sentence where it was |
| Displaced chain member (Dismiss) | `Kept as a stand-in for Jebediah Kerman, reserved by timeline for 'Mun Lander' until Y1, D09, 18:40.`; no owner known: `Kept as a stand-in for a reserved kerbal, blocked by timeline.` |
| Retired stand-in | `Retired after standing in for Jebediah Kerman, kept off new crews by timeline.`; its Dismiss: `Retired after standing in for Jebediah Kerman in 'Mun Lander' until Y1, D09, 18:40, blocked by timeline.` (his own flight that ends last) |
| Returned owner (Dismiss) | none once he is home: he may be dismissed (owner, 2026-12-29). While he is aboard a ship: `Aboard a ship, blocked by timeline.` |
| Kerbal whose next flight closes a Re-Fly (crew dialog row, live, text only; rewind design 1.8 rule 10, owner 2026-12-29) | Trait line `Pilot, closes a Re-Fly`; hover title `Closes a Re-Fly`, text `Jebediah Kerman was aboard Kerbal X, which can still be flown again from its separation on Y1, D06, 14:05. Once a new flight with Jebediah Kerman is saved, that Re-Fly is closed.` (several: `(and 2 more flights)`, `those Re-Flies are closed.`) |
| Lost kerbal | `Lost on 'Mun Lander' on Y1, D09, 18:40.`; pending respawn: `..., back on DATE.` (the Re-Fly remedy sentence stays in the Kerbals window only) |
| R&D science short | `Reserved for later research, blocked by timeline.`, detail `Needs 45.0 science, 12.0 free.` |

Presentation conventions (owner decisions K1-a, K2-a, K3-a, 2026-10-04):
- **Colour.** Every block reason is in stock's own reason orange `#f97306` (`StockUiText.ReasonColored`, `StockUiText.ReasonColorHex`): the R&D node tooltip and description, the facility description, the Astronaut Complex and crew dialog lock captions, and the Mission Control detail-panel heading and reason. The Mission Control row status is the one blue mark (`#8fd3ff`, `MissionControlStockAnnotation.StatusColor`): an informational dated fact, not a block.
- **One date per hover.** A crew hover's bold title (stock's `<b>title</b>` above the caption) is the state without its date (`ReservationExplanation.UndatedTitle`: `Reserved`, `Lost`, `Hired later`, `Dismissed later`); the caption sentence carries the date.
- **Crew dialog row.** A greyed row in the VAB / SPH crew dialog shows its status in place of the trait line, dated without the time (`Reserved until Y1, D07`, `Reserved`, `Lost`, `Retired`; `StockUiCrewDialogDecoration.TraitLineStatus`); the trait stays in stock's hover title `Name (Trait)` and comes back when the block lifts.
- **No mod name.** No stock text names the mod: the dismiss lock of an unmarked kerbal is titled `Kept on the roster`, a retired stand-in's record reads `Retired stand-in`.
- **Science shortage.** Stock never greys Research for science (`RDController.UpdatePanel` enables it for every researchable node; `RDTech.ResearchTech` refuses at the click). Parsek refuses only a TIMELINE shortage: the live pool covers the cost but the effective free science does not (`TechResearchPatch.IsScienceShort` / `IsTimelineScienceShortage`). The same predicate greys the side-panel Research button with the shortage reason on its tooltip, so the refusal has a mark. A plain shortage (the live pool below the cost) is stock's own refusal: no grey, no tooltip, no Parsek dialog. The affordability check is a read-only probe over module clones (`RecalculationEngine.ProbeModuleAtCutoff`), so asking never moves the live modules.
- **Tech title.** A refusal names the tech by stock's title, else the tech tree's title for the id (`ResearchAndDevelopment.GetTechnologyTitle`), localized; the id only when neither resolves.

### 6.2 Coverage: the sentence on the element AND on every disabled button (owner, 2026-09-27)

| Screen | Element: where the state sentence shows | Disabled button: where the reason shows |
|---|---|---|
| R&D tech tree | node tint + the node's stock tooltip + the side-panel description (on select) | Research / Purchase-all: greyed, the reason on a stock tooltip on the action button (`StockUiReasonTooltip`; purchase-all lists each blocked part) |
| R&D and VAB part list | the part tooltip's greyout message | Purchase / Purchase (red) inside the same tooltip: disabled, the greyout message beside them |
| Mission Control | the row's own label (`- Accepted on Y1, D03` / `- Completed on Y1, D07`) + the detail-panel text with the heading | Accept / Decline / Cancel: greyed, the reason on a stock tooltip on each button (and in the panel) |
| Mission Control slot block | no row mark by design (section 4 C2): the detail-panel text | Accept: greyed, tooltip |
| Administration | the stock reason line of the description panel when selected (the list item has no stock hover) | Accept / Cancel: greyed, the reason on a stock tooltip on the button; stock's own refusals keep stock's reason, plus the committed activation fact (gap 2) |
| KSC facility menu | the menu's stock description text (one line per distinct reason; a line two buttons share stays until neither shows it) | Upgrade / Repair / Rebuild: greyed, the reason on a stock tooltip (Rebuild only while stock shows it) |
| Astronaut Complex | the row's own label / trait line (`Reserved until ...`, `Hired on ...`, `Stand-in for ...`) + the crew tooltip | Hire / Dismiss: stock's locked-with-reason (`SetButtonEnabled(false, title, why)`) |
| VAB/SPH crew dialog | the row greyed with stock's inactive look | the seat move: stock's locked-with-reason tooltip on the row |
| Flight crew hatch dialog (K2) | the row's own name label `Name (Reserved until ...)` | EVA / Transfer: greyed, the reason on a stock tooltip |
| Flight crew portrait (K2) | none: the portrait's crew tooltip is stock's `TooltipController_CrewAC`, not annotated | EVA: greyed, the reason in stock's own `evaTooltip` |

Live reading: `GUI-28-census-stock-screens` run `2026-09-28_1827` (PASS) shows the new sentence on the R&D, Mission Control, Administration, facility-menu and Astronaut Complex captures, the button tooltips logged per surface, and Administration's selected Outsourced R&D reading stock's "cannot support more than 1 active strategies" followed by `Activated on Y1, D08, 02:26, blocked by timeline until then.` (gap 2).

Left without text: the Mission Control slot-refused rows (no row mark by design, C2); the portrait element (only its EVA button speaks). `StockUiReasonTooltip` needs a stock tooltip prefab: on an install with none it logs one Warn and the button keeps only its greyed look, with the reason still on the element.

## 7. Decision analysis: Decline and Cancel on contracts the committed future relies on

### 7.1 Facts

**Stock KSP, from the 1.12.5 decompile:**
- `MissionControl.OnClickDecline` calls `Contract.Decline()`, and `OnClickCancel` calls `Contract.Cancel()`. Neither asks for confirmation.
- `Decline()` costs `Career.RepLossDeclined` reputation, a difficulty setting that can be zero.
- `Cancel()` runs `PenalizeCancellation()`: funds and reputation interpolated from the advance to the full failure penalty, by the fraction of time elapsed towards the deadline. Cancelling early is cheaper than failing.
- `Contract.CanBeDeclined()` / `CanBeCancelled()` are virtual and return true. `MissionControl` sets `btnDecline` / `btnCancel.interactable` from them, so this is a native disable hook.
- Contract Configurator overrides both (`ConfiguredContract`, from its `declinable` / `cancellable` config) and replaces both listeners with handlers that call `Contract.Decline()` / `Cancel()`.

**Parsek:**
- `ContractDeclined` is not a ledger action (`GameStateEventConverter.cs:331`). A committed later accept is restored anyway by `KspStatePatcher.PatchContracts`.
- `Cancel()` becomes a `ContractCancel` row now. A later committed `ContractComplete` then becomes `Effective=false` and loses its funds, reputation and science (`ContractsModule.cs:414-420`).
- Fail and cancel penalties are charged **unconditionally**, whatever the Effective flag (`FundsModule.cs:454-470`), so a later committed fail or cancel is charged again.
- Deadline expiry is not a committed row; the walk derives it (`ContractsModule.cs:470-497`).
- An unaffordable committed tech unlock is refused and marked `UnaffordableRunningScience`, with a Warn reading "possible bug or data corruption" (`ScienceModule.cs:294-321`). Contract completions can award science.

### 7.2 Decline an Offered contract that a committed flight accepts later

| Option | Effect | Verdict |
|---|---|---|
| A. Allow silently (today) | The offer vanishes, reputation may drop, and at the committed UT the contract reappears as Active unexplained. The row is marked while Decline stays live, breaking the pairing rule | reject |
| B. Allow, annotate | The same no-op plus penalty, now explained | reject |
| **C. Block** | Decline greyed, reason in the detail panel, backstop refusal. The offer stays listed until stock expires it or the committed UT arrives; either way it becomes active then | **adopt** |
| D. Honour the decline | Tombstones a committed action, leaves the flight's completion with no accept, contradicts append-only | reject |

Option C reuses the Accept block's predicate (`StockUiReservationPredicates.IsContractAcceptBlocked` since PR 1; `GetCommittedContractAcceptIds` before) on the same row. The stale slice cannot bite here: after the committed UT the contract is Active, so Decline is unreachable.

**Implemented in PR 2b (branch `stock-ui-mc`, 2026-09-25).** Hooks as corrected in section 5.1, each target verified against the 1.12.5 decompile:
- **One decision.** `MissionControlStockAnnotation.Decide` (pure) is `StockUiDecorationQuery.ForMissionControl` for one row, so the row mark, the greyed buttons, the Accept block, the Decline block and the CC `CanAccept` refusal are one set (`MissionControlStockUiTests.Pairing_*`). Marked == blocked == Offered and a committed future accept after now.
- **Row label.** Prefix on `MissionControl.AddItem(Contract contract, bool isAvailable, string label)`: for a marked row the label becomes stock's full title (`<color=#fefa87>Title</color>`, or the label stock passed) plus ` <color=#8fd3ff>- Accepted on <date></color>`, the date in stock's compact form without the time of day (`Y1, D03`): the three-line row clips a time of day, and the detail panel carries it. `RebuildContractList` runs it for every row on every tab switch and list change; a prefix / postfix pair on `RebuildContractList` fetches the index once per pass and logs the pass (`decorate screen=MissionControl tab=<T> ...`).
- **Detail panel.** Postfix on `UpdateInfoPanelContract(Contract contract)` (null-guarded): appends `\n\n<b><color=#f97306>Accept and Decline are unavailable</color></b>\n<color=#f97306><why></color>` to `contractText` and sets `btnAccept` / `btnDecline.interactable = false`. Postfix on private `RefreshUIControls()` re-asserts both for `selectedMission.contract`, because it rewrites `btnAccept` from the slot count. Stock writes `btnAccept` ONLY in `RefreshUIControls` (never on select, deselect or `UpdateInfoPanelContract`), so a Parsek disable would outlive the blocked selection: when an unblocked Offered contract is shown next, the postfix restores stock's Accept rule (slot count, plus CC's `CanAccept` when loaded), and only if Parsek greyed the button (`MissionControlStockUi.ResolveAcceptWrite`). Undoing only its own write keeps stock's and any other mod's Accept state authoritative for contracts Parsek does not block; CC's select handler overwrites Accept right after with the same rule, so the two agree.
- **Decline backstop.** Prefix on the non-virtual `Contract.Decline()` (`ContractDeclinePatch`): Offered + blocked returns false and shows `CommittedActionDialog` with the accept explanation; bypassed while `GameStateRecorder.IsReplayingActions`. A whole-assembly IL scan found three callers, all player actions (`MissionControl.OnClickDecline`, the debug toolbar's contract list and `ScreenContractExistingItem.OnRightButtonClicked`); offer expiry and withdrawal use `SetState`, so no automatic path needs a bypass (unlike `RebuildContracts` for Cancel).
- **Timeline change while open.** `StockUiOverlayController` keeps only the open/closed tracking and calls `MissionControlStockUi.RefreshOpenScreen`, which relabels the listed rows in place and re-evaluates the selected contract's panel (restoring stock's Accept rule, and CC's `CanAccept` when loaded, if a block lifted).
- **Contract Configurator** (resolved by type name; every CC patch class's `Prepare` answers false without CC, so nothing logs above Verbose): postfix `ContractConfigurator.ContractConfigurator.CanAccept(Contract)` returns false for a blocked contract (Info once per contract per Mission Control open); postfix `MissionControlUI.SetContractTitle(MCListItem, ContractContainer)` (selection, the All tab, offered and accepted rows) and postfix `OnClickAvailable(bool)` / `OnClickAll(bool)` (CC's inline Available rows) apply the same row label, reading the contract from `ContractContainer.contract`. CC's `OnSelectContract` calls stock `UpdateInfoPanelContract`, so the detail text and greyed Decline need nothing more, and CC's `OnClickDecline` reaches the backstop. Not covered under CC: CC clears its info panel before calling `Decline()`, so a refused Decline (reachable only if something re-enables the button) leaves an empty panel over an Offered row. Verified against CC's source shape only; CC is installed on no Parsek instance.
- **Tests.** xUnit `MissionControlStockUiTests` (target resolution + Harmony parameter binding for every patch, CC absent and CC source-shape resolution, pure label / detail builders, pairing); in-game `StockUiOverlay` cells `MissionControlAvailableRowLabelSurvivesTabSwitchAndRebuild`, `MissionControlDetailPanelDisablesAcceptAndDeclineWithReason`, `MissionControlStockAnnotationsLeakNothingOverOpenCloseCycles` (H45 pin `total=7`, interim until flown).

### 7.3 Cancel an Active contract

| Case | What the committed timeline does later | Cancelling now, today |
|---|---|---|
| X1 | completes it | Cancel penalty now; the completion's funds, reputation and science are zeroed; the ghost still completes it on screen. Downstream committed spending becomes unaffordable, and a committed tech unlock it funded is refused: the node leaves the patch target set, so it never unlocks at its UT (if it is already researched live, the re-lock guard keeps it and WARNs). **A paradox cascade into committed history.** Since LEDGER-EVENT-IDENTITY step 6 (2026-10-26) the tech is charged into a science debt and stays researched (verified: `X1_CancelBeforeCommittedCompletion_ZeroesTheCompletion_TechGoesIntoDebt_BuildUnaffordable`) |
| X2 | fails it (recorded) | Cancel penalty now **plus** the committed fail penalty: **charged twice** (verified: `X2X3_CancelNowPlusCommittedFailOrCancel_ChargesBothPenalties_DocumentsDefect`; ledger fixed, the cell flipped to `..._ChargesOnlyTheFirstPenalty_Fixed`) |
| X3 | cancels it (recorded) | Two cancel penalties |
| X4 | nothing, or only the derived deadline expiry | No committed row is affected. Cancelling early for the cheaper penalty is legitimate stock play |

| Option | Result | Verdict |
|---|---|---|
| A. Allow silently (today) | X1 cascades; X2 and X3 double-charge | reject |
| B. Allow, annotate | The same outcomes, now explained; breaks the pairing rule | reject |
| **C. Block X1-X3, allow X4** | No cascade, no double charge. Cost: the slot cannot be freed before the committed UT, but committed history already occupies it until then | **adopt** |
| D. Block X1 only | X2 and X3 still double-charge; a harder rule to state | reject |
| E. Confirmation popup | A new popup type (forbidden by the UI rule), and it cannot state the cascade without a full recalc per click | reject |

**Rule:** Cancel is refused when the committed timeline has a later explicit completion, failure or cancellation row for the contract. Derived deadline expiry does not count. Contracts the committed future leaves open stay cancellable.

### 7.4 Implementation

As implemented (PR 2b for Decline, PR 3 for Cancel), following the hook corrections of section 5.1. The first draft of this section put the button state in postfixes on `Contract.CanBeDeclined` / `CanBeCancelled` plus CC's `ConfiguredContract` overrides; the decompile pass refuted that (fourteen stock contract types override both without calling base), so it is superseded:
- **Predicate.**
  - Decline uses the accept helper (`StockUiReservationPredicates.IsContractAcceptBlocked`).
  - Cancel uses `StockUiReservationPredicates.CommittedContractResolutionAfter`: a pure query over the PR 1 `CommittedFutureIndex` returning the earliest committed `ContractComplete` / `ContractFail` / `ContractCancel` row after now (kind, UT, recording; a UT tie resolves Complete, Fail, Cancel). `IsContractCancelBlocked` and `ExplainContractCancel` wrap it. The index is UT-keyed and committed-filtered, so it is free of the stale slice and a live or Re-Fly tree reserves nothing.
  - The Active-row annotation reads the SAME helper, through `StockUiDecorationQuery.ForMissionControl` (kind `ContractResolution` on the Active tab) and `MissionControlStockAnnotation.Decide`.
- **Button state.** The `MissionControl.UpdateInfoPanelContract` postfix: stock sets `btnCancel.interactable = contract.CanBeCancelled()` there on every Active selection (and nowhere else; `RefreshUIControls` never writes it), and the postfix then sets it false for a blocked contract and appends `Cancel is unavailable` plus the explanation to `contractText`. The `RefreshUIControls` postfix re-asserts it for the selection, and a timeline change while the screen is open re-evaluates the selection and restores `CanBeCancelled()` when the block lifts. CC's select handler calls stock `UpdateInfoPanelContract` and never writes `btnCancel`, so this holds under CC too. The PR 2b Accept restore (`ResolveAcceptWrite`) reads only the accept block, so a Cancel-blocked Active selection neither greys Accept nor consumes a pending restore.
- **Row label.** The PR 2b `MissionControl.AddItem` label prefix, now also for Active rows: `<stock title> - Completed on <date>` (or `Failed` / `Expired` / `Cancelled`, the participles of the 2026-09-27 wording; stock's date without the time of day, owner decision K1-a). A committed fail that is the deadline running out reads `Expired` (branch `overlay-gaps`): the index stamps the fail row `DeadlineExpiry` through the Timeline's own `GameActionDisplay.IsExpiredContractFail` against the accept it closes. Only contracts with a committed resolution row are labelled; a deadline alone is not (stock already shows it). Under CC the Active and Archive tabs stay stock, and CC's `SetContractTitle` seam applies the same label to its own rows.
- **Backstop.** `ContractCancelPatch`, a prefix on the non-virtual `Contract.Cancel()`, refusing an Active contract with the section 6 text via `CommittedActionDialog`; bypassed while `GameStateRecorder.IsReplayingActions` is set. Callers (whole-assembly IL scan of `call(virt) Contracts.Contract::Cancel()` in KSP 1.12.5): `MissionControl.OnClickCancel`, `DebugToolbar.ContractsActive` and `ScreenContractExistingItem.OnRightButtonClicked` (player actions, refused) and `ContractSystem.RebuildContracts()`, reached only from the debug toolbar's regenerate buttons, which cancels every Active contract and then clears and regenerates the whole list. A refusal there would not keep the contract, only drop it without its stock end state, so `ContractSystemRebuildContractsScopePatch` (prefix + finalizer on `RebuildContracts`) marks that scope and the Cancel prefix lets it through. CC's `OnClickCancel` and kRPC's `Contract.Cancel` are refused like the player button. `PatchContracts` writes state directly and calls neither (`KspStatePatcher.cs:2506`), and no Parsek path calls `Cancel()`. Not added: a pre-block on `MissionControl.OnClickCancel`, because the greyed button makes it unreachable; a refused Cancel reached another way leaves stock clearing the panel and rebuilding the list, with the contract still Active.
- **Tests.**
  - Pairing cells: decline vs the accept mark (`MissionControlStockUiTests.Pairing_*`), and the Active-row mark, the greyed Cancel and the Cancel backstop as one set with the same text (`MissionControlCancelBlockTests.Pairing_ActiveRowMark_PanelCancelBlock_CancelBackstop_AreOneSet_WithTheSameText`).
  - A pure cell for each of X1-X4 (`MissionControlCancelBlockTests.X1_*` .. `X4_*`). The section 12 X1 / X2X3 cells pin the LEDGER outcome of a cancel and are unchanged: this PR blocks the player path into them, it does not change the walk.
  - Target-resolution and Harmony-binding cells for `Contract.Cancel()` and `ContractSystem.RebuildContracts()`, and the CC `CanAccept` postfix cells (PR 2b).
  - In-game `StockUiOverlay` cell `MissionControlActiveRowLabelAndCancelBlockedWithReason` (H45 pin `total=10`, interim until flown). It needs a host with an Active contract and never accepts one, because a SPACECENTER batch restores `persistent.sfs` on disk only; H45's `career-earned-ksc` has none, so it skips there.
- **Strategy tests (step 5)** include a cell that stock auto-expiry still deactivates a strategy the committed timeline keeps active.

### 7.5 Not covered by this decision

- **A world-driven failure now:** a present-day flight loses the vessel a committed completion relied on, and stock fires `Contract.Fail`. This cannot be blocked. It takes the X1 path. Record it as the one known path where present play overrides a committed contract outcome, and point the "possible bug or data corruption" Warn at this cause.
- **The unconditional double penalty** is a ledger defect in its own right. It covers X2, X3, the world-driven failure path above, and C6: a present-day completion followed by a committed fail or cancel. A fail or cancel on an already-resolved contract should not charge again. **Fixed** (branch `fix-reservation-ledger`): `ContractsModule` marks a fail / cancel of a contract whose current lifecycle already ended earlier in the walk `Effective=false`, and the funds and reputation modules, the projection, the post-walk reconciler and the commit-window deltas skip it; the first resolution stays the terminal outcome. A deadline expiry and a pre-ledger accept still charge (only positive knowledge skips). Pinned by `ChargeOnceLedgerTests`.

## 8. What leaves the Parsek windows

### 8.1 The Career window becomes redundant

**DONE 2026-09-27 (owner decision, branch `remove-career-window`): the window is removed.** Its
one unique fact, the slots the committed future reserves, moved into the EXISTING hover of the
Timeline's `Contracts` and `Strategies` view buttons in Career mode (`CareerSlotSummary`,
contracts through the shared `ContractSlotReservation` forecast, strategies through the moved
peak walk): `Contract slots: 4 of 7 free now (2 active, 1 reserved for later).` The deadline
of a contract the timeline accepts later was dropped as not important. GUI-15 was repointed to
the Timeline's Contracts view and its hover; GUI-1 / GUI-5 / GUI-6 dropped their Career
captures (GUI-8 and GUI-14 had none left). The table below is the analysis that decided it.

The window was `UI/CareerStateWindowUI.cs`, PR #1796, inventory section 3.5.
- It is read-only, Advanced-only, and shown in Career games in the KSC and FLIGHT scenes.
- It has two tabs, Contracts and Strategies. Each tab shows:
  - `Active now: N of M slots`
  - the active rows
  - a `Pending in timeline (n) - N of M slots at timeline end` fold
  - a `Timeline end` column
- Name cells link into the Timeline's Career view.

| Career window element | Stock screen today | With the section 5 annotations | Timeline Career view |
|---|---|---|---|
| `Active now: 2 of 3 slots` (contracts) | **yes**: `MissionControl.textMCStats` (`#autoLOC_468173`), orange when full | the Accept reason names a held slot (C2) | no |
| Active contract rows | **yes**: Active tab | - | accept rows |
| `Accepted` date | **yes** (corrected 2026-09-27): the Mission Control detail panel shows `Accepted: Year 1, Day 1` | - | **yes** |
| `Deadline` + `(in 12d)` | **yes**: detail panel (`PrintDate` / `PrintDateDeltaCompact` on `DateDeadline`) | - | no |
| `Timeline end` on an active contract | no | **new**: the Active-row annotation (section 5) | **yes**: dated rows, future dimmed |
| Pending fold: contracts the future accepts | only while still Offered | the accept mark + Accept / Decline blocks | **yes**, including contracts no longer offered |
| `N of M slots at timeline end` | no | not needed: blocking depends on peak concurrent slots before each committed accept (the C2 reason), not the end count | no |
| `Active now: N of M` (strategies) | **yes**: `Administration.activeStratCount` (`#autoLOC_439627`) | the `CanBeActivated` reason names a held slot | no |
| `Activated` date | no (stock keeps `Strategy.DateActivated` but does not show it) | no | **yes** |
| `Flow` | **yes**: the Administration description | - | no |
| `Timeline end` on an active strategy | no | the deactivation reason in the description, Cancel disabled (PR 5: `SetSelectedStrategy` postfix, not `CanBeDeactivated`) | **yes** |
| Pending fold: strategies the future activates | no | the `CanBeActivated` reason | **yes** |
| Mode banner `(timeline ends <date>)` | no | - | **yes**: rows after the "now" divider |
| Available in FLIGHT | stock screens are KSC-only | - | **yes**; no contract or strategy decision is taken in flight |

- **Genuinely lost:** the one-screen roll-up of "what is active and what the committed future does to it". That is a planning convenience for Advanced players only; Basic players never had the window.
- **What the window was covering up:**
  - **Strategies:** the tab reads the ledger (`ComputeELS()`), but stock `StrategySystem` is never patched from it (S1). Retiring the window without a `KspStatePatcher` strategy patch would hide that divergence, not fix it.
  - **Mission Control:** Decline and Cancel are unblocked (C3, C4); only the `Timeline end` column hinted at the consequence.

**Conditions for retiring the window:**
1. **Mission Control:**
   - Available rows: mark, reason, and Accept + Decline blocked.
   - Active rows: annotated, with Cancel blocked per section 7.3.
   - The C2 slot reason on Accept.
   - All of it survives tab switches and CC, including CC's own Accept state (the `ContractConfigurator.CanAccept` postfix).
2. **Administration:** (shipped in PR 5)
   - `CanBeActivated` reason; the deactivation reason on the player path.
   - Stock strategy state patched from the ledger.
3. **The Timeline's Career view stays as it is.**
4. **One retirement PR** after 1 and 2. It removes:
   - the window and its launcher
   - the `career` census vocabulary (`op=tab window=career`, `pending:` keys)
   - the GUI-1 / GUI-5 / GUI-8 / GUI-14 / GUI-15 captures
   - `UI/Gallery/GuiMockCareerStates.cs`
   - the gate key and the inventory and Basic/Advanced rows

   Mind the `CommittedBatchTallySourceSyncTests` / census source-sync cells that read those vocabularies.

Retiring the window before conditions 1 and 2 ship would leave Advanced players with no in-place explanation, which is the owner's "wrong place" problem.

### 8.2 The other windows

| Window / tab | Recommendation |
|---|---|
| Timeline > Career view | Keep everything: dated past and future rows are its job |
| Kerbals > Roster | Keep as the full roster reference. Once the VAB crew dialog shows reserved kerbals marked, the 2026-09-22 reason for showing this window in Basic ("the only surface explaining why a reserved kerbal is missing") is gone, so consider returning it to Advanced (D3; closed 2026-11-07, it stays in Basic) |
| Kerbals > Outcomes | Keep (history) |

## 9. Amendment to the "No new player-facing UI surfaces" rule

**Adopted 2026-09-25 (D1).** The exception below is now a nested bullet under the rule in `.claude/CLAUDE.md` / `AGENTS.md`.

Current text (`.claude/CLAUDE.md`, Hard rules):
> No new player-facing UI surfaces (windows, popups, badge counters, persistent "issues" panels). When information seems to
> need surfacing, the only options are extra wording in an EXISTING hover tooltip ..., a one-shot `ParsekLog.ScreenMessage`
> for an EVENT ..., or nothing ...

Proposed addition:
> **Exception: stock-control annotation.** Parsek may annotate a STOCK KSP control the player can act on, to explain a Parsek
> block on that exact control. It may use only stock's own mechanisms:
> - the control's disabled or greyed state
> - text appended to that control's existing stock tooltip or description
> - stock's own reason field (`CanBeActivated` reason, `CrewListItem.SetButtonEnabled` caption)
> - the row's own stock status or label text (`CrewListItem.SetLabel`, the `MissionControl.AddItem` label)
> - a tint of the control's existing icon
>
> An annotation on a CLICKABLE action is paired with a click-block that reads the same predicate. An informational
> annotation (a committed completion on an Active contract, a lost or stand-in kerbal) is allowed only on the row's own
> status or label text. There are no Parsek-drawn boxes, badges, counters or panels on stock screens.

**Consequences:**
- `OverlayBadge`, a custom icon with a Parsek-drawn IMGUI box, does not meet the amended rule. Migrate it rather than grandfather it.
- The Active-row contract annotation and the Astronaut Complex status labels for lost or retired stand-ins are informational kinds that no stock button acts on. They are allowed on the row's own label text; the pairing rule applies to clickable kinds, as in the v1 plan.
- `CurrencyReservationOverlay` draws its own IMGUI hover over the stock funds and science widgets and explains an advisory reservation, not a block. It is outside this exception. D1 decides whether it stays as the one existing Parsek-drawn hover or is removed. Extending it to the EDITOR (section 10 step 8) depends on that ruling. **Ruled 2026-10-24 (owner):** it stays, and it is extended to the EDITOR (`CurrencyReservationOverlay.ShowsCurrencyTooltipInScene`); it remains the one Parsek-drawn hover on a stock screen, not a precedent for others.
- The rule text itself is changed only in `.claude/CLAUDE.md` + `AGENTS.md` (byte-identical) and only on the owner's ruling (D1).

## 10. Sequencing

Each step is one PR; each pairs a mark with its block.

1. **Wording and predicates, no new screens.**
   - The `ReservationExplanation` builder (section 6) feeds the dialog and the existing badges.
   - Replace the stale `MilestoneStore` slice with a UT-keyed committed-future index over the effective ledger, read by BOTH the marks and the blocks.
   - Fix the facility over-block (F1, confirmed in section 12; the F1 `_DocumentsDefect` cell flips).
   - **Status: done in PR 1** (branch `stock-ui-predicates`). `CommittedFutureIndex.cs` (index + cache), `ReservationExplanation.cs` (texts), `StockUiDecorationQuery.cs` (click-block predicates + per-screen decoration queries + pass logging). Committed means: in the effective ledger AND KSC-origin or tagged to a recording in the Effective Recording Set (so the live / pending tree and a Re-Fly provisional never reserve). Future means `row.UT > now`; a row at the current UT has already been applied by the walk. The index also carries ContractComplete / Fail / Cancel, StrategyActivate / Deactivate and part-purchase (`FundsSpending`, `Other`) rows for steps 3, 5 and 9.
2. **Migrate R&D, the Astronaut Complex and Mission Control to stock mechanisms.** This fixes defects 2-5. The Decline block (section 7.2, C3) ships in this step, because the Available-row mark it re-draws is otherwise a marked row with a live Decline, which breaks the pairing rule. The CC Accept hook ships here too.
   - **Status: R&D and the Astronaut Complex done in PR 2a** (branch `stock-ui-rnd-ac`, stacked on PR 1). R&D: `RDNode.UpdateGraphics` postfix tints the icon (and resets a stale FADED tint), `RDNode.GetTooltipCaption` and `RDController.ShowNodePanel` postfixes append the explanation to the node tooltip and the side-panel description, `RDController.UpdatePanel` disables Research in the research state only, and `RDTechTree.RefreshUI` logs the pass. Astronaut Complex: `AddItem_*` postfixes (row = the tab list's last item, else by name) and an `UpdateCrewCounts` postfix set the row label and `SetButtonEnabled(false, title, why)`; `TooltipController_CrewAC.SetTooltip` appends the why for the clickable kinds (future hire, held kerbal) and forces `showTooltip`. Informational kinds change the label only. The block audit missed one hole, fixed here: stock's Available-row Dismiss calls `KerbalRoster.SackAvailable`, which never reaches `KerbalRoster.Remove`, so `KerbalDismissalPatch` never refused it; `AstronautComplex.Xbutton_AvailableCrew` (pre-UI) and `SackAvailable` now read the same predicate the greyed button does. Code: `StockUiRnDDecoration.cs`, `StockUiAstronautDecoration.cs`, `StockUiLiveSnapshot.cs`, `Patches/RnDStockDecorationPatches.cs`, `Patches/AstronautComplexDecorationPatches.cs`. The crew tooltip postfix also runs in the VAB/SPH crew assignment dialog, which shares `TooltipController_CrewAC`: it appends and forces `showTooltip` only for a kerbal with a future-hire or held-by-a-committed-flight mark (`StockUiAstronautDecoration.ShouldAnnotateCrewTooltip`), so an unreserved kerbal's tooltip there is untouched, and the reserved kerbals were hidden from that dialog by `CrewDialogFilterPatch` until step 7 (PR 6).
   - **Astronaut Complex census follow-up** (GUI-28 run `2026-09-25_2055`, branch `stock-ui-fixes-b`): the applicant prefab hides `CrewListItem.label` (stock's own "For Hire" never shows), so an applicant's "Hired on <date>" now goes to the row's trait line (`StockUiAstronautDecoration.ChooseStatusSurface`, applicants only, restored when the hire is gone); an active stand-in is its own kind (`KerbalStandIn`) with the Kerbals window's row label `Stand-in for <owner>`, and every dismissal-blocked row's record carries the refusal text the dismiss tooltip draws (`AstronautComplexContext.DismissalRefusal`, the dismissal block's own predicate).
   - **Seat count and the split with the Kerbals window** (todo `STAND-INS-EXCEED-THE-CREW-LIMIT`, owner ruling 2026-09-26: option (a)): `KerbalRoster.GetActiveCrewCount` counts a held owner and his active stand-in as one seat (`Patches/ActiveCrewCountPatch.cs`, `StandInSeatCount`), so the header, the hire lock and the hire cost read what they read before the hold, and that stand-in's dismiss tooltip says it shares the owner's seat. The split: the Astronaut Complex shows only what changes a hire / dismiss / use decision (row labels, locked buttons and their reason); the Kerbals window keeps the chains and the flight history.
   - **Status: Mission Control done in PR 2b** (branch `stock-ui-mc`): the Available-row label, the detail-panel why, greyed Accept and Decline, the Decline backstop (C3) and the CC hooks; defects 3 and 4 fixed, defect 2 fixed for Mission Control (section 7.2 implementation notes). The Mission Control badge path is removed from `StockUiOverlayController`. With PR 2a merged no screen uses a badge any more, so `OverlayBadge.cs` is deleted.
3. **Mission Control Cancel block + Active-row annotations** (section 7.3). Closes C4.
   - **Status: done in PR 3** (branch `stock-ui-cancel`, stacked on `stock-ui-mc`): the Cancel block and backstop, the Active-row label and the detail-panel why, all over `CommittedContractResolutionAfter` (section 7.4). The ledger double penalty (7.5) stays open as a ledger bug.
4. **Contract slots:** a committed-slot predicate on Accept (C2).
   - **Status: done in PR 4** (branch `stock-ui-slots`, stacked on `stock-ui-cancel`).
   - **The query** (`ContractSlotReservation.cs`, next to `CommittedFutureIndex.cs`; pure): `ContractSlotReservation.Forecast(CommittedFutureIndex index, IEnumerable<ContractSlotHolder> activeNow, int limitNow, double currentUT, Func<int, int> slotsForLevel = null)` (a holder is the contract key, its accept UT and its deadline; an `IEnumerable<string>` overload treats every active contract as having no deadline) returns a `ContractSlotForecast` with `LimitNow`, `ActiveNow`, `PeakCommitted`, `ReservedForLater` (`PeakCommitted - ActiveNow`), `FreeSlotsForNewAcceptNow`, `FirstStarvedAccept`, `BlocksNewAccept(double newContractReleaseUT)` and `BlocksNewAcceptNow` (the same for a new contract with no deadline). The wrappers `FreeSlotsForNewAcceptNow(...)` / `ReservedForLater(...)` take the same arguments; `SlotReleaseUT(acceptUT, deadlineUT)` and `NewAcceptReleaseUT(...)` give the release rule below; `ForecastNow()` reads the live career (the cached index, now, stock's contract list and slot rule) and returns null when stock's contract state is unavailable.
   - **The model.** From now to the last committed accept: contracts active now (stock's count: Active, not auto-accepted) hold a slot until the earlier of their first committed ContractComplete / Fail / Cancel after now and their deadline, or throughout; each committed ContractAccept after now adds its contract until the earlier of its first committed resolution at or after the accept and its accepted deadline (the row's `DeadlineUT`), and a committed accept whose contract is a stock auto-accept contract (its accept snapshot, `GameStateStore.GetContractSnapshot`, says `autoAccept = True`; stock's `GetActiveContractCount` skips those) is not counted. **Deadline release** is the ledger walk's own rule: the slot frees AT the deadline UT (`ContractsModule.HasContractDeadlineElapsed`, the `CheckDeadlines` test; stock's `Contract.Update` expires at `GameTime >= dateDeadline`), and a NaN deadline or an implausible one (`ContractsModule.IsImplausibleContractDeadline`: not strictly after the accept) is open-ended (`ContractSlotReservation.SlotReleaseUT`). The Career window (PR #1822) uses the same release-at-deadline rule. On a UT tie removals come first, then a committed Mission Control upgrade, then accepts (a contract accepted and resolved at one UT still holds its slot at the accept). The limit starts at stock's `GameVariables.GetActiveContractsLimit` at the current Mission Control level (1.12.5: below 0.25 -> 2, below 0.5 -> 4, below 0.75 -> 7, else `int.MaxValue`; stock's three tiers are 0, 0.5, 1, so 2 / 7 / unlimited) and rises at each committed Mission Control `FacilityUpgrade` to stock's limit for that level (`(level - 1) / 2` normalized; the virtual getter, so a mod's override is honoured). `FreeSlotsForNewAcceptNow` = the minimum over now and each committed accept of limit minus count (with no upgrade ahead, `LimitNow - PeakCommitted`; negative when committed history is over the limit).
   - **The block.** A new contract accepted now holds its slot until its own deadline (`NewAcceptReleaseUT`, following stock's `Contract.Accept`: Floating -> now + `TimeDeadline`, Fixed -> the offer-time `DateDeadline`, None -> never; then the same implausible-is-open-ended rule). `BlocksNewAccept(release)` = `ActiveNow < LimitNow` and the earliest starved committed accept comes strictly before that release (a release at the same UT frees the slot first): stock would allow the accept now, but a committed accept later would find no slot while the new contract still holds one. A full Mission Control NOW is stock's own rule and is not reported again. A contract the committed timeline accepts itself keeps the C1 accept block (kind `ContractAccept`), never both. An auto-accepted contract (stock's `ContractSystem` generation path, the only automatic `Contract.Accept()` caller) is never slot-checked.
   - **Tests.** xUnit `ContractSlotReservationTests` (the peak model: removals first on a tie, actives without a resolution counted throughout, a committed upgrade raising the limit, uncommitted recordings ignored, the UT boundary; the decision; the text; pairing; the Accept restore). In-game `StockUiOverlay` cell `MissionControlSlotNeededByCommittedAcceptGreysAcceptWithReason` (committed-accept ledger fixture rows fill the free slots; it asks the backstop for its decision instead of calling `Contract.Accept`, so no stock state changes; H45 pin `total=11`, interim until flown).
   - **Controls.** `MissionControlStockAnnotation.Decide` (kind `ContractSlot`, Blocked, not Marked) feeds the `UpdateInfoPanelContract` postfix (Accept greyed, `Accept is unavailable` + the why; Decline stays stock's), the `RefreshUIControls` re-assert, the timeline-change refresh, `ResolveAcceptWrite` (so the Accept restore after a slot-blocked selection is the PR 2b path, proven leak-free by `ContractSlotReservationTests.AcceptRestore_*`), the `Contract.Accept` / `MissionControl.OnClickAccept` backstops (same text, replay bypass) and the CC `CanAccept` postfix. The rebuild-pass log counts slot-refused rows as blocked and summarizes them in one line.
5. **Strategies:**
   - the S1 predicate + `CanBeActivated` / `CanBeDeactivated`
   - a `KspStatePatcher` strategy-state patch
   - correct the design-doc claim
   - **Status: done in PR 5** (branch `stock-ui-strategies`). `StrategyReservationPredicates.cs` (activation / slot-peak / deactivation predicates), `ReservationExplanation.StrategyActivation` / `StrategySlot` / `StrategyDeactivation`, `Patches/StrategyReservationPatch.cs` (a `Strategy.CanBeActivated` postfix; the deactivation refusal on the player path only, as an `Administration.SetSelectedStrategy` postfix plus a `BtnInputAccept` backstop, never on `CanBeDeactivated`), `GameActions/StrategyStatePatcher.cs` (the state patch, last in `PatchAll`). Cells: `StrategyReservationTests.cs`. The design doc's UT=0 claim is corrected (the reputation-reservation note, Layer 3, and the Strategies Module's 11.3 / 11.6 / 11.7 subsections).
6. **Retire the Career window** (section 8.1). **Done 2026-09-27.**
7. **VAB/SPH crew dialog: show marked** (section 5). Then re-rule the Kerbals window's Basic visibility (D3).
   - **Status: done in PR 6** (branch `stock-ui-crew-dialog`, stacked on PR 2a). `CrewDialogFilterPatch` (the hiding prefix) is deleted. Mark: a postfix on `BaseCrewAssignmentDialog.AddAvailItem(ProtoCrewMember, out CrewListItem, UIList, ButtonTypes)` (the 3-argument overload forwards to it; `CrewAssignmentDialog` overrides neither) applies stock's `crew.inactive` look member for member and `SetButtonEnabled(false, title, why)`. Refresh: a postfix on the private `CreateAvailList(VesselCrewManifest)` re-derives every available row per build (grey it, or restore a look Parsek set, from captured stock state) and logs the pass. Rows are instantiated per build and destroyed by `scrollListAvail.Clear(destroyElements: true)`, and no backstop reads a row's look, so a stale look cannot unlock anything. Predicate: `KerbalsModule.ShouldFilterFromCrewDialog`, exactly what the old filter hid by. Text: the Astronaut Complex's held / lost explanation, or a new retired-stand-in text (`ReservationExplanation.KerbalRetiredStandIn`). Seat paths:
     - drag: the inactive look turns dragging off; a `DropOnCrewList` prefix refuses a drop from the available list.
     - click-to-assign: the inactive look turns hover off (`UIHoverPanel.DisableHover` hides the hover objects; that the assign button is one of them is *(inferred)*: it lives in the row prefab, not in the decompile); a `MoveCrewToEmptySeat` prefix refuses either way.
     - Fill: stock's `ButtonFill` always takes the TOP available row, so a greyed kerbal there would stop it. A `ButtonFill` prefix, only when a refused kerbal is listed, runs the same loop over the first assignable row through the virtual `MoveCrewToEmptySeat` (the editor override still updates the ship manifest and rebuilds).
     - a manifest that already seats him (saved craft, stock auto-assign): `CrewAutoAssignPatch` on `RefreshCrewLists`, which runs before every list build and on the launch path (`EditorLogic` launch -> `GetManifest` -> `RefreshCrewAssignment`).
     - the Astronaut Complex opened from the dialog: it has no seat action; its hire / dismiss are the PR 2a blocks, and closing it fires `Refresh`, which rebuilds and re-marks.
     A refused click or drop shows the `CommittedActionDialog` with the row's own text. No in-game cell: `NoEditorSceneTestsExistContract` forbids EDITOR-scene cells (EDITOR batches isolate DiskOnly). D3 closed 2026-11-07: the Kerbals window stays in Basic.
8. **KSC facility menu** (section 5). Currency tooltip in the EDITOR, subject to D1 (section 9).
   - **Status: the facility menu done in PR 7** (branch `stock-ui-facility`); the EDITOR currency tooltip shipped on 2026-10-24.
     - Hook: a postfix on the protected `KSCFacilityContextMenu.OnFacilityValuesModified` (`Patches/FacilityMenuDecorationPatch.cs`). Stock fills the buttons there from `CreateWindowContent` and again on every structure collapse / repair, and sets Upgrade interactable unless the facility is at its top level. The postfix sets the private `UpgradeButton` (Harmony `FieldRefAccess`) non-interactable when `StockUiDecorationQuery.ForFacilityMenu` says blocked.
     - Why: a stock `TooltipController_Text` on the Upgrade button with `RequireInteractable = false` and the `ReservationExplanation` facility text (`StockUiFacilityDecoration.cs`). A controller added from code has no `prefab`, so one is copied from a stock `TooltipController_Text` (the menu, else the scene, else the loaded UI assets; cached, logged once). A stock controller already on the button keeps its text with the explanation appended. With no prefab anywhere, the explanation is appended to the menu's `descriptionText` instead (one Warn). The level text is not used: hovering Upgrade rewrites it (`PreviewNextLevel`).
     - Pairing: the refusal (`FacilityUpgradePatch.TryBlockFacilityUpgradeFor` over the facility's buildings, run by the `UpgradeFacility` prefix; the `SetLevel` backstop reads level changes only through `TryBlockFacilityUpgradeById`, since `SetLevel` runs no structure reset) and the greyed button (`StockUiDecorationQuery.ForFacilityMenu`, whose buildings parameter is mandatory) read the same rows and text, with the same replay bypass. Pinned by `FacilityMenuStockUiTests`, including the F1 case (both lift once the clock passes the committed UT), and `FacilityRebuildBlockTests` for the repair half.
     - Lifetime: stock instantiates a menu per right-click and destroys it on dismiss, so nothing carries to another facility's menu. Inside one menu, stock re-sets Upgrade on every fill, so a lifted block only needs its reason removed (tooltip disabled, or a pre-existing stock tooltip restored). `StockUiOverlayController` tracks open menus through `onFacilityContextMenuSpawn` / `Despawn` and re-runs stock's fill on a timeline change. A clock that passes the committed UT while the menu stays open is picked up on the next fill or open; the refusal reads the live clock either way.
     - Logs: one Info per fill, `decorate screen=FacilityMenu facility=<id> marked=<b> blocked=<b>`, plus one Verbose line with the why or the reason the menu is left stock.
     - Repair (F3, operator ruling 2026-09-26, branch `fix-ksc-repair-block`): the same postfix greys the protected `RepairButton` (stock sets its interactable state last in `OnFacilityValuesModified`) with the same tooltip mechanism, when a destroyed building of the facility has a committed future `FacilityRepair` row and no committed `FacilityDestruction` of that building comes first (so the committed repair repairs the destruction the player sees; a destruction made live after a rewind to before the committed one is not covered). The index keys both kinds by the destructible building id (`CommittedFutureKind.FacilityRepair` / `FacilityDestruction`); predicate `StockUiReservationPredicates.IsFacilityRepairBlocked`, text `ReservationExplanation.FacilityRepair`, decoration `StockUiDecorationQuery.ForFacilityMenuRepair` (kind `FacilityRepair`, tab `Repair`). The click refusal `FacilityRepairBlock.TryBlockFacilityRepair` runs first in the existing `SpaceCenterBuilding.RepairFacility(bool)` prefix (`FacilityRepairScopePatch`), before stock's affordability check and funds debit, so a refused repair charges and repairs nothing; the same replay bypass. Logs: a marked Repair writes the pass's item line `decorate screen=FacilityMenu tab=Repair item=<id> kind=FacilityRepair ...` (Verbose, after the Upgrade lines); an unmarked one a plain `Repair left to stock` sentence; the refusal `[FacilityRepairPatch] Blocking facility repair: ...`. Pinned by `FacilityRepairBlockTests`. Not proven in game: the live proof needs a GUI-28-style stock-screen census flight over a fixture rewound between a destruction and its committed repair. **Superseded by owner ruling 2026-12-06:** no covering repair holds the Repair any more (the predicate, its text, the `FacilityRepair` decoration kind and the refusal are deleted); `ForFacilityMenuRepair` only carries the allowed-earlier note, and `FacilityRepairBlock.LogRepairAllowed` writes `Allowing facility repair: ...` in the same prefix.
     - Rebuild (F2, owner ruling 2026-10-07, branch `facility-rebuild-block`): "If a rebuild is reserved to get triggered later as recorded, no rebuild before it is allowed". A Rebuild row (`FacilityUpgrade` + `FacilityDowngrade`, booked since #2042) is indexed under the level-change kind `CommittedFutureKind.FacilityUpgrade`, the entry's `FacilityDowngrade` giving the direction, so any committed future level change holds Rebuild, and until owner ruling 2026-12-06 held Upgrade (F1) alike; since then an ordinary numbered upgrade row holds only the Rebuild. The kind's other consumers read the direction: the contract and strategy slot walks set the limit to the lower level's at a Rebuild (`ContractSlotReservation.LimitAfterLevelChange`), the text names a Rebuild `Rebuilt to level N`, the Timeline row hover says `Holds Upgrade and Rebuild on this facility`. The Rebuild's free `ResetStructures` repair would also rewrite a committed repair that covers the current destruction, so the Rebuild is held by those too (`CommittedRepairsCoveringFacility`, the Repair block's predicate). Predicate `StockUiReservationPredicates.IsFacilityRebuildBlocked` over `FacilityLevelChangeBlockers` (UT ascending; the buildings-aware Upgrade block reads the same rows, see the next item), text `ReservationExplanation.FacilityRebuild`, decoration `StockUiDecorationQuery.ForFacilityMenuRebuild` (kind `FacilityRebuild`, tab `Rebuild`). The same postfix greys the private `DowngradeButton` with the same tooltip mechanism, only while stock shows it (`StockUiFacilityDecoration.DecideRebuild`), so the description never explains a hidden button; the Upgrade, Repair and Rebuild reasons share the description and a shared line is removed only when no button still shows it. The click refusal `FacilityRebuildBlock.TryBlockFacilityRebuildFor` runs first in the `DowngradeFacility(bool)` prefix (`FacilityDowngradeSpendPatch`), before stock's affordability check, its debit and the downgrade capture scope; the prefix passes `__state` to the finalizer, which closes only a scope that call opened; the same replay bypass. Logs: the item line `decorate screen=FacilityMenu tab=Rebuild item=<id> kind=FacilityRebuild ...`, an unmarked `Rebuild left to stock` sentence, the refusal `[FacilityRebuildPatch] Blocking facility rebuild: ... earliest=<upgrade|rebuild toLevel=N|repair> ut=...`. Pinned by `FacilityRebuildBlockTests`. Not proven in game.
     - Upgrade's free repair (todo `FACILITY-UPGRADE-FREE-REPAIR-REWRITES-COMMITTED-REPAIR`, the owner ruling's principle applied on the same branch): decompiled KSP 1.12.5 `SpaceCenterBuilding.UpgradeFacility` debits, then runs `ResetStructures()` unconditionally (each `DestructibleBuilding.Reset()` sets the building intact, so it repairs only a facility with a destroyed building), then `SetLevel(level + 1)`; `OnFacilityValuesModified` sets Upgrade interactable below the top level whether or not the facility is operational. So the Upgrade is held by the Rebuild's rows: `StockUiReservationPredicates.IsFacilityUpgradeBlocked(index, id, buildings, now)` over `FacilityUpgradeBlockers` (= `FacilityLevelChangeBlockers`; none for an empty id). The refusal `FacilityUpgradePatch.TryBlockFacilityUpgradeFor` runs in the `UpgradeFacility(bool)` prefix (`FacilityUpgradeSpendPatch.BlockOrOpenScope`) over the buildings it reads, before stock's debit and the upgrade scope; `ForFacilityMenu` reads the menu host's buildings. A level change alone keeps the exact Upgrade sentence (KB-3 matches it); a covering repair alone reads the Repair sentence (`Repaired on ..., blocked by timeline until then.`); mixed rows are named earliest first. Logs: the block line gains ` repairs=N` after ` rebuilds=N`; a repair-only block reads `Blocking facility upgrade: '<id>' - no committed future level change; N committed future repair(s) cover a destruction ... first building='<id>' ut=...`. KB-2's host (dish down, repair at UT 80000, upgrade at 90000) now reads its Upgrade as `Repaired on ... and upgraded to level 2 on ...`; KB-2 pins only the Repair lines. Pinned by `FacilityRebuildBlockTests`. Not proven in game.
     - Raw facility id: the refusal title names the building through `FacilityDisplayNames` (done in PR 1); the explanation carries no id. Both are pinned.
     - In-game: `FacilityMenuUpgradeDisabledWithReasonAndRestored` (`StockUiOverlay`, H45) opens two facility menus with a no-op dismiss callback over an in-memory committed row, so the SPACECENTER batch changes no career state.
9. **Part purchases (P1).** Needs both halves, like tech research:
   - **Block predicate:** the committed future holds an effective `FundsSpending` row with `FundsSpendingSource.Other`, `DedupKey` = this part (any amount: a zero-cost row is an identical part stock bought free with a paid sibling, and the timeline still acquires it then), after now, and the part is unpurchased in stock. Read it from the UT-keyed index of step 1, never from the `MilestoneStore` slice.
   - **When the predicate applies:** only with `BypassEntryPurchaseAfterResearch` off. With bypass on, a purchase is free and every part of a researched node is rehydrated.
   - **Controls:** the `PartListTooltip` greyout, plus the section 5 backstops.
   - **When it lifts:** at the committed row's UT.
   - **State patch (required):** `KspStatePatcher` adds the part to its node's `partsPurchased` once the walk passes an effective purchase row (the CC `UnlockPart` pattern). The patch is additive only and runs after `PatchTechTree`, because a node newly unlocked there gets an empty list. Without the patch the block lifts onto a part that is still unpurchased: the player then pays twice, or has paid for nothing.
   - **Status: done in PR 8** (branch `stock-ui-parts`).
     - Keying: the capture stores `AvailablePart.name` (the runtime dot form, e.g. `mk1pod.v2`) as the row's `DedupKey`; the tooltip, the backstops and the state patch read the same field, so no underscore / dot conversion happens anywhere.
     - Block: `StockUiReservationPredicates.IsPartPurchaseBlocked` / `CommittedPartPurchaseAfter` (earliest future row, zero-cost included), text `ReservationExplanation.PartPurchase`, live side `StockUiPartPurchase.cs`, patches `Patches/PartPurchaseBlockPatches.cs`.
     - Controls: a postfix on the part overload of `PartListTooltip.Setup` disables `buttonPurchase` and `buttonPurchaseRed` (stock never writes their `interactable`, so Parsek gives back only the buttons it took; the upgrade overload's postfix only gives them back, since it sells an upgrade, not an entry purchase). The reason goes in `textGreyoutMessage` from a postfix on the private `PartListTooltipController.CreateTooltip`, because `CreateTooltip` runs `Setup` and THEN enables that label with an empty text for a normal icon (so a `Setup` postfix would be wiped) or writes stock's greyout message for a greyed icon (appended to). The label is enabled by stock in the purchase state, so it is not hidden there (decompile read; not seen in game).
     - Backstops, same text: prefix on `PartListTooltipController.onPurchase` (both scenes, before stock destroys the tooltip; reads the private `partInfo`), prefix on `RDTech.PurchasePart`. R&D "purchase all" (`RDController.ActionButtonClick("purchase")`): buys every unblocked part and skips the blocked ones, with ONE dialog naming each skipped part and its date; the `UpdatePanel` postfix greys the button when every remaining part is blocked. Chosen over refusing the whole batch because every part it buys is one the player could buy individually, so refusing would only cost clicks, and the dialog keeps the skip visible. Known cosmetic gap: stock's caption total still includes the skipped parts.
     - State patch: `KspStatePatcher.PatchPurchasedParts`, called by `PatchAll` right after `PatchTechTree` under the same suppression. Writing `ProtoTechNode.partsPurchased` fires no `OnPartPurchased`, so nothing is charged or recorded. Add-only and idempotent; a tech not researched in stock is skipped with a WARN, never forced; an unknown part is skipped. Cutoff: the tech cutoff, else the walk cutoff, clamped to the live clock whenever the clock is ready (the block reads the same clock, so a part is marked exactly when its block lifts); a `double.MaxValue` / non-finite cutoff counts as none. The clamp is load-bearing twice: when the clock passes the LAST committed row the KSC ledger cursor runs a cutoff-less walk (which skips `PatchTechTree`), and `RecalculateAndPatchAfterTombstones` passes `techPatchCutoff = double.MaxValue` with no walk cutoff after retiring a ScienceSpending row, which unclamped would mark every FUTURE purchase for good (review blocker on PR #1825). Load order: every OnLoad recalc runs inside `ScenarioRunner.LoadModules`. A cold load repeats it a frame later (`DeferredSeedAndRecalculate`); a warm load (scene change, revert, rewind) returns from `ParsekScenario.OnLoad` before that coroutine is scheduled, so it works only because `ResearchAndDevelopment` precedes `ParsekScenario` in SCENARIO order. `PatchTechTree` relies on the same order. Clock: stock pauses `Planetarium` in the VAB/SPH (`PSystemSetup.SetEditor` sets `Planetarium.fetch.pause = true`), so a purchase row's UT cannot pass in the editor; at the Space Center the KSC ledger cursor recalculates in the frame the clock reaches the next committed row.
     - Not proven in game: EDITOR in-game tests are forbidden, and a SPACECENTER cell would have to buy a part in the career under test.
10. **Bugs, independent of the UI:**
    - the unconditional contract penalty double charge (7.5)
    - the facility repair double charge (F3): done as a control block, not a ledger fix (operator ruling 2026-09-26; section 10 step 8)
    - the EVA / transfer reservation path (K2): done as a control block (branch `overlay-gaps`). Predicate `StockUiFlightCrewDecoration.IsMoveRefused` = the crew dialog's `ShouldFilterFromCrewDialog` (live Re-Fly carve-out included) AND a kerbal a committed flight holds now (`ReservedActive`; a retired stand-in's flights are over, and refusing would strand him) AND a vessel that continues no committed flight (`CrewReservationManager.ActiveVesselIsParsekSpawned` over the ERS, the flight-ready swap's exemption) AND no Re-Fly session active (design 3.3.1 leaves EVA and transfer free during a re-fly; the origin's rows stay effective until the merge and the crew dialog's carve-out knows only the provisional vessel's pid, so rather than scope the re-fly's live tree the block stands down for the session and the merge settles the holds). Stock surfaces (KSP 1.12.5 decompile + whole-assembly IL scan): the crew portrait (`KerbalPortrait`, EVA only; its `Update` rewrites `evaButton.interactable` and `evaTooltip.textString` every hovered frame, so a postfix re-applies the grey and puts the reason in that stock tooltip, after stock's locked reason when stock also refuses) and the hatch dialog (`CrewHatchDialog.CreateList` builds one `CrewHatchDialogWidget` per kerbal; the postfix greys `btnEVA` / `btnTransfer`, adds a stock `TooltipController_Text` with the reason to each and the status to the row's `textCrewName`). Backstops: `FlightEVA.spawnEVA` (the portrait reaches it through the static `SpawnEVA(Kerbal)`) returns null, stock's own no-EVA result; `CrewTransfer.Create` (only caller: the hatch dialog) returns no host. The cockpit hatches of FreeIva and RasterPropMonitor start an EVA without `spawnEVA`; they are refused through stock's own `GameEvents.onAttemptEva` and `FlightEVA.overrideEVA` (`AttemptedEvaGuard`, 2026-12-28, todo COCKPIT-HATCH-SKIPS-THE-KERBAL-HOLD). Not blocked: boarding from EVA (`KerbalEVA.BoardPart`), which would strand an already-EVA kerbal. Pass log: `decorate screen=FlightCrew tab=CrewHatch ...`; portrait transitions log once per change. Cells: `StockUiFlightCrewTests`.
11. **Tooling:** a uGUI capture path for the GuiTree recorder, plus pointer parking for tooltips, so the census can see stock-screen annotations.

## 11. Decision register

| Id | Decision | Status |
|---|---|---|
| R1 | The problem is explaining paradox blocks at the stock control; the Timeline keeps history | owner-ruled 2026-09-25 |
| R2 | Explanation depth: mark + fact + rule + way out; no jump links | owner-ruled |
| R3 | VAB/SPH crew dialog shows reserved kerbals marked, not hidden | owner-ruled |
| R4 | Audit block completeness alongside overlay placement | owner-ruled |
| D1 | Adopt the section 9 rule amendment; migrate `OverlayBadge` | owner-ruled 2026-09-25: approved. The rule text lands in its own PR |
| D2 | Way out: "committed is permanent, the text says when it frees" vs building a real un-commit for KSC-origin actions | owner-ruled 2026-09-25: the text says when the item frees up; no un-commit path |
| D3 | Kerbals window back to Advanced once the crew dialog shows reserved kerbals | closed 2026-11-07, no work: the window stays in Basic on its own merits (`docs/dev/design-ui-basic-advanced.md` section 4) |
| D4 | Part purchases: block, or dedupe in the ledger | owner-ruled 2026-09-25: **block** with an explanation at the stock control, like tech research (T1). Dedupe rejected: "we can't hide decisions from the player"; whether a purchase is a duplicate depends on WHEN it was made, and the ledger is a recalculated, append-only action log. P1 is in scope (section 10 step 9) |
| D5 | Prefer making duplicates harmless in the walk over blocking wherever possible (P1, F3, the S1 setup cost) | owner-ruled 2026-09-25: **rejected** as a general preference. the double penalties (7.5) stay separate ledger bugs outside this program; F3 was later ruled a control block (2026-09-26) |
| D6 | Retire the Career window after the section 8.1 conditions | **decided 2026-09-27 (owner): removed**; the reserved-slot counts moved into the Timeline's Contracts / Strategies button hovers (section 8.1) |
| D7 | Block Decline on committed accepts; block Cancel when a committed row later resolves the contract | owner-ruled 2026-09-25: approved. Decline is blocked on committed accepts; Cancel is blocked only when a committed row later completes, fails or cancels the contract (section 7) |
| S1 | Strategies in scope | owner-ruled 2026-09-25: in scope. Block via `CanBeActivated`, a deactivate refusal on the player path only (never the stock auto-expiry), and a `KspStatePatcher` strategy-state patch (section 10 step 5) |

## 12. Verification results (2026-09-25)

All cells live in `Source/Parsek.Tests/StockUiReservationVerificationTests.cs`. A cell ending in `_DocumentsDefect` / `_DocumentsHole` asserts today's wrong value on purpose; the fix PR flips it.

| Claim | Where | Result | Evidence |
|---|---|---|---|
| F1 facility over-block after the committed upgrade replays | section 3 item 6, section 4 | **Confirmed.** The predicate keys on facility id only: no level, no UT. The committed slice (`LastReplayedEventIndex + 1 ..`) is set only by `CreateMilestone` (all replayed), `RestoreMutableState` (saved index, or -1 for milestones newer than the loaded save on rewind / revert) and the removal decrements. Nothing advances it as the clock passes an event. After a rewind the 1->2 milestone is -1 for good (the next save writes -1), so every later upgrade of that facility is refused | `F1_CommittedOneToTwoUpgrade_BlocksEveryLaterUpgradeOfThatFacility_AfterRewind_DocumentsDefect`, `F1_FreshlyCreatedMilestone_IsFullyReplayed_DoesNotBlock`; `FacilityUpgradePatch.cs:22,41-60`, `MilestoneStore.cs:144,456,467,643-663`, `ParsekScenario.cs:4015,4715`. **Fixed in PR 1:** the cell flipped to `F1_CommittedOneToTwoUpgrade_AfterRewind_BlocksOnlyUntilItsUT_Fixed`, with `F1_BeforeTheCommittedUpgrade_Blocked`, `F1_AtAndAfterTheCommittedUpgrade_Allowed`, `F1_TwoCommittedUpgrades_BlockedUntilTheLaterOnePasses` and `F1_AnotherFacilitysCommittedUpgrade_DoesNotBlock` (the fresh-milestone cell went with the slice query) |
| P1 part purchase double charge | section 4 | **Confirmed, and wider than stated**, with bypass off only: (a) nothing marks the part purchased at the committed UT, so the committed row charges for a part the player never gets; (b) buying it now charges the entry cost twice. With bypass on there is no hole | `P1_PartPurchase_BecomesAFundsOnlyRowKeyedByPartName`, `P1_BuyNowPlusCommittedPurchase_ChargesTheEntryCostTwice_DocumentsHole`, `P1_BypassEntryPurchase_PurchaseIsFree_NoDoubleCharge`; `KspStatePatcher.cs:901-930`, section 4 "P1". **Fixed in PR 8** (both halves, no dedupe): the hole cell flipped to `P1_BuyNowWhileTheCommittedPurchaseIsAhead_IsRefused_Fixed`, with `P1_CommittedPurchase_IsMarkedPurchasedAtItsUT_Fixed` (hole a) and `P1_TwoPurchaseRows_AreBothCharged_TheLedgerIsNeverDeduped` (the D4 ruling pinned); predicate, text, state-patch, pairing and target cells in `PartPurchaseReservationTests.cs` |
| CC switches off the Mission Control overlay and bypasses the Accept pre-block | section 3 item 4 | **Code-read confirmed, not reproduced.** CC removes and replaces the Accept / Decline / Cancel listeners (`MissionControlUI.cs:397-402`) and overwrites `btnAccept.interactable` (`:1271`). A unit cell cannot settle the null row lookup: it needs CC's uGUI rows in a live Mission Control | CC `MissionControlUI.cs` |
| Turning a loop off releases a looping chain's kerbal hold | section 6 | **Partly.** A Recovered hold drops to the flight's EndUT on the next ledger walk. An Aboard or Unknown hold stays `+inf` until a recovery closure. The toggle itself runs no recalc | `LoopHold_TurningLoopOff_ReleasesARecoveredHoldOnTheNextWalk`, `LoopHold_TurningLoopOff_LeavesAnAboardHoldOpenEnded`; `KerbalsModule.cs:673,783,808-812`, `RecordingsTableUI.cs:2354` |
| X1 cascade reaches a refused committed tech unlock | section 7.3 | **Confirmed, then changed by step 6.** The completion goes `Effective=false` ("explicitly resolved"). The tech unlock it funded was refused (`Affordable=false`, `UnaffordableRunningScience=0`, WARN "possible bug or data corruption"), so it left `BuildTargetTechIdsForPatch`'s target set and landed in the re-lock-refusal map. Since LEDGER-EVENT-IDENTITY step 6 (2026-10-26) it is charged into a science debt and stays in the target set. A committed vessel build funded by the reward also goes unaffordable | `X1_CancelBeforeCommittedCompletion_ZeroesTheCompletion_TechGoesIntoDebt_BuildUnaffordable`, control `X1_Control_CommittedCompletionFundsTheLaterTechAndBuild`; `ContractsModule.cs:414`, `ScienceModule.cs:294-321` |
| X2 / X3 double penalty | sections 7.3, 7.5 | **Confirmed.** `FundsModule.ProcessContractPenalty` is unconditional | `X2X3_CancelNowPlusCommittedFailOrCancel_ChargesBothPenalties_DocumentsDefect`; `FundsModule.cs:461`. **Fixed** (branch `fix-reservation-ledger`): the cell flipped to `X2X3_CancelNowPlusCommittedFailOrCancel_ChargesOnlyTheFirstPenalty_Fixed` |
| S1 bullets (second activation overwrites and charges setup again; `GetAvailableSlots` has no caller; nothing writes stock `StrategySystem`) | section 4 "S1" | **Confirmed.** The only `Strategy.Activate` / `Deactivate` caller is the automation-only command seam. **PR 5:** the duplicate activation is now refused at the stock control (the walk cell stands, pinning the walk), and `StrategyStatePatcher` writes `StrategySystem`; see `StrategyReservationTests.cs` | `S1_SecondActivationOfTheSameStrategy_OverwritesAndChargesSetupAgain_DocumentsHole`; `StrategiesModule.cs:103-107,199`, `ContractsModule.cs:567`, `FundsModule.cs:171,514`, `TestCommandKscAction.cs:982,1040` |

## Sources

- **Parsek, overlay layer:**
  - `StockUiOverlayController.cs`
  - `OverlayBadge.cs`
  - `CurrencyReservationOverlay.cs`
  - `CommittedActionDialog.cs`
- **Parsek, Harmony patches:** `Patches/`
  - `TechResearchPatch`
  - `ContractAcceptPatch`
  - `KerbalHirePatch`
  - `KerbalDismissalPatch`
  - `FacilityUpgradePatch`
  - `CrewDialogFilterPatch`
  - `CrewAutoAssignPatch`
  - `StrategyLifecyclePatch`
  - `FacilityRepairCapturePatches`
- **Parsek, stores and ledger:**
  - `MilestoneStore.cs`
  - `KerbalsModule.cs`
  - `TombstoneEligibility.cs`
  - `GameActions/`: `StrategiesModule`, `ContractsModule`, `FundsModule`, `ScienceModule`, `MilestonesModule`, `KspStatePatcher`, `GameStateEventConverter`
- **Parsek UI:** `UI/CareerStateWindowUI.cs`, `UI/KerbalsPresentation.cs`
- **Docs:**
  - `docs/dev/done/plans/game-state-ui-overlays.md`
  - `docs/dev/todo-and-known-bugs.md`: #640, #430, `RESERVATION-OVERLAY-GAPS`, the census badge gap, `GUI-P15-D7`
  - `docs/dev/design-gui-inventory.md`
  - `docs/dev/design-ui-basic-advanced.md`
  - `docs/dev/design-gui-kerbals-window.md`
  - `docs/parsek-game-actions-and-resources-recorder-design.md`
  - `docs/user-guide.md`
- **KSP 1.12.5 decompile:**
  - `RDController`, `RDNode`, `RDNodePrefab`
  - `MissionControl`, `MCListItem`
  - `Contracts.Contract`
  - `Administration`, `Strategies.Strategy`
  - `AstronautComplex`, `CrewListItem`, `BaseCrewAssignmentDialog`
  - `KSCFacilityContextMenu`
  - `PartListTooltip`, `EditorPartList`
  - `TrackingStationWidget`
- **Reference mods:**
  - RP-1 `Source/RP0/Harmony/` (RDNode, RDController, MissionControl, Administration, AstronautComplex, CrewListItem, BaseCrewAssignmentDialog, KSCFacilityContextMenu, PartListTooltip, EditorPartIcon)
  - CC `MissionControlUI.cs`, `ConfiguredContract.cs`
  - Strategia `StrategiaStrategy.cs`
  - KSPCF `QoL/ShowContractFinishDates.cs`
  - Crew R&R `Interface/SpaceCenterModule.cs`
