# Parsek — Game Actions & Resources System Design

*Comprehensive design specification for Parsek's game resource tracking system — covering science, funds, reputation, milestones, contracts, kerbals, facilities, and strategies across the rewind timeline.*

*Parsek is a KSP1 mod for time-rewind mission recording. Players fly missions, commit recordings to a timeline, rewind to earlier points, and see previously recorded missions play back as ghost vessels alongside new ones. This document specifies how the game's resource state (everything except vessel trajectories) is tracked, reconciled, and kept consistent across rewinds.*

**Version:** kept current with each change. The ledger engine (Phases 1-8) was completed in 0.6; later releases added the items listed under Status, the stock-screen reservation layer (section 14) and the pre-Parsek save backup (section 4.6). Section 3.15 (event identity, ruled 2026-10-26) is built through build order step 8, with the live-only income of item 9.
**Status:** All phases implemented and tested. Full ledger-based recalculation engine with 8 resource modules (Science, Funds, Reputation, Milestones, Contracts, Facilities, Strategies, Kerbals; the Routes module was removed in 0.10.6 when route events left the ledger). KSP state patching for all resource types including contract restoration from ConfigNode snapshots and milestone reversal via reflection. Kerbal lifecycle management with reservation chains, stand-in generation, and retirement is fully integrated into the engine walk via IResourceModule (T42 complete): KerbalsModule is a registered first-tier module that consumes KerbalAssignment in ProcessAction and builds the replacement chains + retired set in PostWalk. Shipped since the earlier draft: contract deadline-expiry penalties (ContractsModule injects a synthetic ContractFail with funds + reputation penalties at the deadline UT), contract-completion science crediting (ScienceModule credits TransformedScienceReward), rescue detection, warp facility-visual patching, and MIA respawn override. Verification tooling is shipped: the ledger ground-truth harness (CareerSaveParser / LedgerGroundTruthDiff / in-game LedgerGroundTruthHarness) diffs recalc output against the on-disk save, and the event-driven LedgerTrace tracer instruments the apply boundary. The re-fly work binds ledger state to recording lifecycle via EffectiveState ERS/ELS routing, RecordingSupersedeRelation rows, and recording-scoped LedgerTombstones.
**Numbering:** the small headings of chapters 5 to 13 print numbers from an earlier order. A reference such as "section 8.2" means the heading printed with that number; 15.1, 15.2, 15.3 and 15.6 are each printed twice, so a reference to one of them also names its subject.
**Out of scope:** Vessel recording system, DAG structure, ghost rendering, distance zones. See `parsek-flight-recorder-design.md` (recording, recording trees / DAG, playback, distance zones) and `parsek-ghost-trajectory-rendering-design.md` (ghost rendering) for those.

---

## 1. Introduction

This document specifies how Parsek tracks everything on the timeline that is not a vessel trajectory: science experiments, funds, reputation, milestones, contracts, kerbals, KSC facilities, and strategies. It covers:

- What happens to your science, funds, and reputation when you commit a recording and when you rewind
- How the system prevents time-travel paradoxes (duplicate kerbals, overspending, double science credit)
- The reservation system that locks resources committed to future recordings
- Kerbal identity management across rewinds (replacement chains, stand-ins, retirement)
- KSC spending (tech nodes, facility upgrades, kerbal hiring) and how it interacts with the timeline
- Contract and strategy slot management across rewinds
- How KSP's internal state is patched to stay consistent with the timeline

### 1.1 What happens when you fly a mission

During flight, Parsek silently captures every resource-relevant event: science experiments transmitted or recovered, milestone achievements, contract completions, and kerbal assignments. Most of them are held in memory until the flight is committed. A few are written at once, because stock applies them at once: the rollout cost, recoveries, events only the clock causes, and income no channel names (sections 3.6, 3.14 and 3.15 item 9).

When you leave the flight, the recording is **committed** and all captured events are added to the timeline's ledger. The system recalculates everything from the beginning of time: science subject caps are applied, fund balances are recomputed, milestone credit is assigned to whichever recording achieved it first, and KSP's internal state (R&D science, fund balance, reputation, facility levels, crew roster) is patched to match.

### 1.2 What happens when you rewind

Rewinding loads an earlier save state, but all committed recordings survive. The system recalculates the full timeline up to the rewind point. You may see different numbers than before — if you committed a new recording to the past, it gets chronological priority for science subjects and milestones, reducing credit for later recordings. Fund balances shift accordingly.

Resources committed to future recordings are **reserved**. If you rewound to before a vessel launch, that future launch still constrains the spendable funds shown now; you cannot spend money that the projected future cashflow still needs. Kerbals assigned to future missions are reserved and replaced by temporary stand-ins. Contract and strategy slots committed in the future are held from the start.

### 1.3 What the player sees

| Situation | What happens |
|-----------|-------------|
| Commit a recording | Science, funds, milestones, kerbal XP from that mission join the timeline. KSP state updates immediately. |
| Rewind to earlier point | All committed data survives. Balances recalculated. Reserved resources reduce what you can spend. Stand-in kerbals fill reserved crew slots. |
| Two recordings collect the same science | Chronologically first recording gets full credit. Later recording's effective science is reduced (subject cap). Total never exceeds the cap. |
| Kerbal used in a committed recording | Reserved from the start of time until recovery. While he is at home and booked for a later saved flight (after a rewind), a free stand-in fills his roster slot, until he is real again (9.4.1). Nobody stands in for a kerbal who is away: hire. |
| Tech node unlocked at KSC | Science cost is reserved against the future science cashflow. Can't unlock if the projected science balance would dip negative. |
| Facility upgraded at KSC | Fund cost reserved. After a rewind the building changes when the clock reaches the upgrade's date. |
| Contract accepted | Active from its accept UT. After a rewind, Mission Control refuses an accept that would leave a later committed accept without a slot (section 8.2). |
| Revert inside a rewound timeline | Only the reverted flight's own career events are removed. Balances show what the clock has reached; the committed future applies once when the clock crosses it (section 3.13). |
| KSP load (hard reset) | Everything returns to the loaded save: the save carries its own ledger, events and committed flights, and Parsek reads them from it (a cold load, `docs/dev/design-load-restores-the-save.md`). Anything committed after the save is gone. This is the only destructive operation. |

### 1.4 The three layers of paradox prevention

Parsek prevents time-travel paradoxes through three complementary layers, all working by prevention rather than detection:

**Layer 1: No-delete invariant.** Recordings can only be added to the timeline, never removed. Total earnable resources never decrease. Existing spendings that were valid when committed cannot become invalid. Re-Fly is the one operation that rewrites past events; it keeps this layer by only ever retiring losses (`parsek-rewind-to-separation-design.md` section 2.12).

**Layer 2: Spending reservation.** Committed spendings (past, present, and future) are reserved against the resource cashflow. New spendings (vessel builds, tech nodes, facility upgrades, kerbal hires) are blocked if they would create a deficit at any point on the timeline. Applies to science and funds. The owner rulings of 2026-10-21 extend it to reputation and stop a loss nobody could reserve at the reserved floor, with the rest carried as a debt (section 3.13, built in 0.10.6). Open contracts' fail penalties are not held ahead of time (owner ruling 2026-12-09).

**Layer 3: UT=0 reservation and stock-control blocks.** Kerbal identity is locked from the start of time. Kerbals used in any recording are reserved as a continuous block - no gaps, no reuse until all recordings resolve. Contract and strategy slots are not reserved from UT=0: Mission Control and the Administration building refuse an accept or activation that would leave a committed one without a slot (sections 8.2, 11.3, 14). This prevents duplicate kerbals, slot overflow, and resource diversion conflicts.

The player never sees a broken state. If something goes truly wrong, KSP load (the hard reset) is always available.

### 1.5 Resource modules at a glance

| Game mode | Module | What it tracks | Earnings | Spendings |
|-----------|--------|----------------|----------|-----------|
| All modes | Kerbals | Crew identity, assignments, XP, death/rescue | Assignment, XP gain, death/MIA | Hiring cost (career only) |
| Science+ | Science | Per-subject experiment credit, tech tree | Experiments (transmit/recover) | Tech node unlocks |
| Career | Funds | Monetary balance | Contracts, recovery, milestones | Vessel builds, facility upgrades, hires |
| Career | Reputation | Global score affecting contracts | Contracts, milestones | Contract failures, strategies |
| Career | Milestones | World Firsts (once-ever per save) | Achievement triggers (fund + rep + science awards) | - |
| Career | Contracts | Accept/complete/fail/cancel lifecycle | Advance payments, completion rewards | Penalties on fail/cancel |
| Career | Facilities | KSC building levels and destruction state | — | Upgrade cost, repair cost |
| Career | Strategies | Resource conversion policies | Conversions and modifiers on stock payments (section 11.5) | Setup cost |

"All modes" means SANDBOX, SCIENCE_SANDBOX and CAREER. In MISSION, MISSION_BUILDER, SCENARIO and SCENARIO_NON_RESUMABLE games Parsek is inert (owner ruling S9, 2026-09-26; `ParsekGameModeGate`): no ledger capture, no state patching, no stock-control blocks, and a `ParsekScenario` node such a save carries is written back verbatim.

### 1.6 Example: a career Mun landing

A complete Mun landing and return in Career mode, showing every game action the ledger tracks:

```
UT=0 (KSC, frozen time)
  CONTRACT    Accept "Explore the Mun"                      +0 funds advance
  CONTRACT    Accept "Collect science from Mun surface"     +2,000 funds advance
  FUNDS       Vessel build "Mun Lander I"                   -18,000 funds
  KERBAL      Assign Jeb to command seat
  KERBAL      Assign Bill to crew cabin

UT=100 (launch)
  MILESTONE   First launch (if first ever)                  +2,000 funds, +5 rep

UT=300 (Kerbin orbit)
  SCIENCE     crewReport@KerbinInSpaceLow                   earned 5
  MILESTONE   First orbit of Kerbin (if first)              +5,000 funds, +10 rep

UT=2000 (Mun SOI)
  SCIENCE     evaReport@MunInSpaceHigh                      earned 8
  MILESTONE   First flyby of the Mun                        +5,000 funds, +10 rep

UT=5000 (Mun orbit)
  SCIENCE     crewReport@MunInSpaceLow                      earned 8
  MILESTONE   First orbit of the Mun                        +7,000 funds, +12 rep

UT=8000 (Mun surface, Midlands)
  SCIENCE     surfaceSample@MunSrfLandedMidlands            earned 30
  SCIENCE     crewReport@MunSrfLandedMidlands               earned 10
  SCIENCE     evaReport@MunSrfLandedMidlands                earned 8
  MILESTONE   First landing on the Mun                      +10,000 funds, +15 rep
  MILESTONE   First EVA on the Mun                          +5,000 funds, +8 rep
  CONTRACT    "Explore the Mun" completed                   +40,000 funds, +15 rep
  CONTRACT    "Collect Mun surface science" completed       +12,000 funds, +8 rep

UT=15000 (Kerbin recovery)
  SCIENCE     (onboard experiments returned at full value)
  FUNDS       Vessel recovery (% of cost by distance)       +12,000 funds
  MILESTONE   First Mun return (if tracked)                 +8,000 funds, +10 rep
  KERBAL      Jeb gains XP (Mun landing + return)
  KERBAL      Bill gains XP (Mun landing + return)

UT=15000 (KSC, frozen time — post-recovery)
  SCIENCE     Tech node "landing" seq=0                     -45 science
  SCIENCE     Tech node "survivability" seq=1               -45 science
  FACILITY    Upgrade tracking station lvl 2                -150,000 funds
  KERBAL      Hire Valentina                                -25,000 funds
```

If you then rewind to UT=0 and fly a different mission, every action above participates in the recalculation — science subject caps, milestone once-ever flags, fund balance checks, kerbal reservations — all reconciled against whatever the new recording contributes.

---

## 2. Design Philosophy

These principles govern every design decision in the game actions system. They are listed here because they inform every section that follows.

### 2.1 Timeline Model

1. **Commit is permanent.** Once a recording is committed, its resource data is part of the timeline. The timeline is additive — recordings can be added but never deleted through Parsek. Like a Git commit.

2. **Rewind is non-destructive.** All committed data survives a rewind. Derived values (effective science, running balances, kerbal status) are recomputed from scratch. Like `git checkout` — you move the pointer, not the history.

3. **KSP load is the hard reset.** Loading a save discards everything not in that save. The ledger is pruned to match. This is the only destructive operation, and it's KSP's native behavior — Parsek accepts it rather than fighting it. Like `git reset --hard`.

4. **Immutable recordings, derived state.** Raw values from KSP (science awarded, fund amounts, milestone triggers) are written once and never changed. All computed values (effective science, running balances, affordability, kerbal status) are recomputed from scratch on every timeline change.

### 2.2 Paradox Prevention

5. **Prevention, not detection.** Every constraint works by making paradoxes structurally impossible, not by detecting them after the fact.

6. **Spending reservation locks resources globally.** Committed spendings (past and future) are reserved against projected cashflow. The player can only add new spendings if the projected minimum balance covers them. Open contracts' fail penalties are not reserved (owner ruling 2026-12-09), a committed outcome cannot be moved earlier, and a loss that cannot be reserved stops at the reserved floor (section 3.13, owner rulings 2026-10-21).

7. **Identity reservation locks from UT=0.** Kerbals are reserved from the start of time as continuous blocks. No gaps, no reuse until resolved. Contract and strategy slots are checked against the committed timeline at the stock control instead (sections 8.2, 11.3).

8. **Conservative over precise.** Where Parsek's model diverges from KSP's exact mechanics (e.g., hard cap vs diminishing returns curve for science), it errs on the side that prevents overcredit.

### 2.3 Player Experience

9. **Leaving a flight commits it.** A flight joins the timeline when the player leaves it, by any exit that saves the game, the main menu included (owner ruling 2026-11-01). To keep it off the timeline, use stock's own Revert, load an older save or quit without saving. A visit that changed nothing is dropped by itself, and a Re-Fly still ends with its own dialog. The harshness of permanent consequences (kerbal death, resource commitment) is the same as in stock: revert, or live with it.

10. **The player never sees a broken state.** No manual resolution needed, no unresolvable deficits, no duplicate kerbals. If something goes truly wrong, KSP load is the escape hatch.

11. **Available balance shows what you can spend.** KSP's fund and science displays are patched to show the spendable balance after cashflow-aware reservations, not the gross running balance. No surprises at launch time.

---

## 3. Architecture Overview

The game actions system is a **standalone module** that tracks every resource-related event on the timeline. It is completely separate from the vessel recording system. It does not know about trajectories, DAGs, ghosts, or flight recordings. The vessel recording system does not know about science, funds, or tech nodes.

### 3.1 Coupling between systems

The original coupling between the two systems was a single field: `recordingId` on earning actions. When a recording is committed, its associated earning actions join the timeline. The recording system doesn't know about science values. The ledger doesn't know about trajectories. They share a key.

The re-fly work broadened this coupling beyond that one field. Ledger reads of committed recordings and ledger actions now route through `EffectiveState.ComputeERS` / `ComputeELS` (effective-recording-set / effective-ledger-set) rather than the raw stores, so ledger-derived state follows recording visibility. Re-fly also writes `RecordingSupersedeRelation` rows keyed by recording id and builds `LedgerTombstone`s scoped to superseded recording subtrees, so a recording's lifecycle (supersede, subtree closure) directly shapes which ledger actions are effective. See `SupersedeCommit.cs` and `LedgerTombstone.cs`.

### 3.2 API between systems

**Recording system → Ledger:**

- `OnRecordingCommitted(recordingId, startUT, endUT)`

There is no deletion event. Parsek doesn't delete recordings. KSP load handles removal natively by not including the recording in the loaded save.

**Ledger → Recording system:**

- `GetAvailableResources(ut)` → current balances at a point in time
- `GetRecordingDeltas(recordingId)` → list of game actions for UI display

**Implementation (v0.4):** The actual API is `LedgerOrchestrator.OnRecordingCommitted(recordingId, startUT, endUT)` for the commit trigger, plus `NotifyLedgerTreeCommitted(RecordingTree)` for batch commits across a recording tree. `GetAvailableResources` and `GetRecordingDeltas` are not yet implemented as named methods — module query methods (`FundsModule.GetAvailableFunds()`, `ScienceModule.GetAvailableScience()`, etc.) provide this data. Additional API: `OnSave()`/`OnLoad()`, `OnKspLoad(HashSet<string>, double)`, `OnKscSpending(GameStateEvent)`, `CanAffordScienceSpending(float)`, `CanAffordFundsSpending(float)`, `HasFacilityActionsInRange(double, double)`.

### 3.3 Three kinds of game actions

**Flight actions** carry the ID of the recording that caused them: science collected during a mission, funds from a recovery, reputation from milestones, kerbal assignments, and the ship's own build cost. They leave the timeline only with a load of an older save, or when a Re-Fly replaces the flight, which can retire losses only (3.5). Parsek has no delete operation.

**Unassigned actions** carry no recording: Space Center purchases (tech, parts, upgrades, hires), events only the clock causes (3.14), what a discarded visit already earned or paid, and money from missions, other mods and cheats (3.15 item 9). They stay on the timeline and are removed only by loading a save made before them or by a stock revert of the flight they happened in.

**System-generated actions** are created by Parsek itself in response to earning or spending actions. Kerbal stand-in generation is the primary example — when a kerbal is at home but booked for a later committed flight (9.4.1), Parsek generates a replacement kerbal to maintain roster stability. These are not player actions and have no UT on the timeline, but they do modify KSP's game state (roster entries).

### 3.4 Timeline operations

| Operation | Effect on game actions |
|-----------|----------------------|
| COMMIT    | Add the recording's actions to the timeline, trigger recalculation |
| HIDE      | Stop ghost playback; game actions remain on timeline |
| UNHIDE    | Restore ghost playback; no change to game actions |
| REWIND    | Non-destructive jump to a recording's launch point; all actions survive, trigger recalculation |
| LOAD      | Destructive reset to save state (KSP native); Parsek rebuilds from save contents |

There is no delete button. No deficit system is needed. Load is the only destructive path.

### 3.5 The no-delete invariant

Because recordings can only be added to the timeline (never removed by the player through Parsek), the total earnable resources can only stay the same or increase over time. A retroactive commit can redistribute credit between recordings but cannot reduce the total credited amount for any capped resource. This means **existing** spending actions that were valid when created cannot be retroactively invalidated by normal play.

However, the invariant does not prevent the player from adding **new** spendings after a rewind that would exceed the available budget. Each new recording adds a vessel build cost (funds), and the player can unlock new tech nodes (science) or hire kerbals (funds) at KSC. Without further protection, these new spendings could create a deficit downstream.

The **reservation system** ("Reservation system" in the Funds section and 12.5 "Science reservation system") covers this gap: committed spendings — past, present, and future — are reserved against projected cashflow. The player can only add new spendings if the projected minimum balance is sufficient. Together, the no-delete invariant protects existing spendings, and the reservation system prevents new overspending.

**STASH / Re-Fly interaction:** Re-Fly supersede keeps old ledger rows physically append-only but may tombstone reviewed, recording-scoped career actions from the superseded subtree so they leave ELS. Superseded recording events remain in `Ledger.Actions` for audit/recovery, while recalculation consumes only the post-tombstone ELS and patches stock KSP state for removed science, contracts, facilities, and safe roster-created kerbals. Null-scoped KSC/system rows, initial seeds, already-paid rollout costs, and unknown future action types remain preserved until reviewed.

Tombstoning a credit is exactly the retroactive invalidation this section rules out: the credit may already have paid for a later committed spend, which the recalculation then charges into a negative balance (funds) or refuses (a tech node never unlocked). From 2026-05-06 (the broad tombstone scope) until the 2026-10-19 rulings the Re-Fly path did this. The rulings (`parsek-rewind-to-separation-design.md` section 2.12, built) restore this section's invariant for Re-Fly: a slot can be re-flown only when every row its merge would retire is a loss (crew deaths and bookkeeping, crew-death and vessel-loss reputation, building damage); any gain, contract outcome or flight-tagged spend seals the slot. A merge therefore only ever raises a balance, and a dominance check before the merge refuses any that would not. Other operations that still retire committed credit (a quickload trim that keeps later KSC spends, revert-to-launch pruning, a recording that fails to load, route credits after a rewind) are tracked as todo `LEDGER-RETIREMENT-PATHS-OUTSIDE-REFLY`; the owner ruled every one of them on 2026-10-21 (section 3.13).

### 3.6 Recalculation triggers

| # | Trigger |
|---|---------|
| 1 | Recording committed |
| 2 | Rewind (load Parsek quicksave) |
| 3 | The clock reaches a committed row, at normal speed or in warp (Space Center, Tracking Station, flight) |
| 4 | Save loaded (KSP load — Parsek rebuilds from save contents) |

A live KSC or flight event written straight to the ledger (a science subject, a recovery payout, a hire, a contract action) recalculates too, at the event's UT (`LedgerOrchestrator.RecalculateAndPatchForLiveTimelineEvent`). Inside one stock vessel recovery (`RecoveryDispatchScope`) those requests share one walk, run when the recovery closes: the last request's walk, after all the recovery's rows are in, which is the walk the per-request sequence ended with (`LiveRecalcBatch`, todo LEDGER-RECOVERY-RECALC-PER-SUBJECT). One payment of the mod Kerbin Environmental Institute, which hands in the science of every space center area at once, shares one walk the same way (todo KEI-SCIENCE-RECALC-PER-RESULT). Any other walk inside the recovery runs the held one first (a clock advance before it expires the held-through floor), a load resets a batch left open, and a request walks at once while a once-per-save capture (the currency, progress and subject seeds, the contract adoption, an uninstall gap takeover) is still owed, so moving the walk never moves a capture.

A row stock pays only after Parsek's handler returns (a progress node, a hire, a part purchase, a strategy conversion, live-only income) puts its recalculation off by one frame. Rows of one stock call therefore queue one request each for the same frame, and the first walk of that frame answers the rest: a deferred request is skipped when the deferred walk just before it, in the same frame, read the same ledger and the same recordings to the same cutoff with no other walk since (`DeferredLiveRecalc`, todo MAX-PROGRESSION-RECALC-STORM). A walk that filed a row itself is followed by one more, as before. The debug menu's Max Progression queues 1176 requests in one click.

### 3.7 Sort order for the unified walk

All game actions across all resource modules are collected and sorted for the recalculation walk. The sort key is:

| Priority | Field | Notes |
|----------|-------|-------|
| Primary | UT ascending | When the action occurred on the timeline |
| Secondary | Type: earnings before spendings | At the same UT, credits before debits |
| Tertiary | Capture sequence `cseq` | Real capture order at the same UT (e.g. a Rebuild then an Upgrade, or several tech unlocks, at one frozen KSC UT) |
| Fallback | Sequence index | Order between rows with no `cseq`, or with the same one |

Built (section 3.15 step 2): `cseq` is the tie key, so KSC rows written at one frozen UT keep their real click order. A row with no `cseq` (0 from an older save, or -1 when converted from an event an older build captured) sorts before every sequenced row at its UT, because it was captured before this build stamped anything; this also keeps an older save's same-UT order unchanged. Two such rows fall back to the sequence index. The sort is stable, so rows equal on every key keep their input order.

`RecalculationEngine.CompareWalkOrder` is the one comparer. Every reader that must agree with the walk on which of two rows comes first reads it: the committed-future index (first / last committed row of a key, so the click gates and marks pick what the walk picks), the facility destruction fold, the KSC reputation-curve reconcile, the Re-Fly dominance check and the Timeline. The cashflow projection and the reserved floor read the walk's own sorted list.

### 3.8 Recalculation model

On any timeline change (commit, rewind, the clock reaching a committed row, KSP load), every resource module recalculates its derived state from scratch by walking all actions from UT=0 forward. No module retains cached state between recalculations - the ledger is the sole input, the derived state is the sole output.

The general pattern is:

```
RecalculateAndPatch():
  0. Seed initial balances (once per session):
     - SeedInitialFunds from Funding.Instance.Funds
     - SeedInitialScience from ResearchAndDevelopment.Instance.Science
     - SeedInitialReputation from Reputation.Instance.reputation
     Capture the pre-ledger progress seed (once per save, once ProgressTracking
     has loaded; see 4.5).
     Capture the pre-ledger subject seed (once per save, once R&D has
     loaded; see 4.5).
     Update slot limits from current facility levels.
  1. Reset all derived state to zero/default.
  2. Collect all game actions from the ledger.
  3. Sort by (UT, type, sequence).
  4. Walk forward from UT=0:
     For each action:
       Dispatch to the appropriate module.
       Module updates its derived state (running balances, caps, reservations, visual state).
  5. Derived state at the end of the walk = current state.
  6. Patch KSP state to match derived state.
  7. PostWalk: modules finalize derived state (e.g. KerbalsModule builds chains/retired set).
```

Each module owns its portion of the walk:

- **Science**: tracks per-subject credited totals and running science balance. Applies subject caps.
- **Funds**: tracks running funds balance. Validates affordability.
- **Reputation**: tracks running reputation balance.
- **Milestones**: tracks once-ever flags. Chronologically first recording gets credit.
- **Kerbals**: computes reservations, chain occupancy, XP totals.
- **Facilities**: derives building level and visual state (upgraded/destroyed/repaired).

**Dependency ordering.** Some modules produce values that other modules consume. The recalculation respects a priority order:

| Tier | Modules | Role |
|------|---------|------|
| First (independent) | Science, Milestones, Contracts | Determine what was earned, achieved, or assigned. Compute effective values. |
| Transform | Strategies | Track which strategies are active. Changes no reward: stock applied the strategy before the capture (11.4 note). |
| Second (dependent) | Funds, Reputation | Aggregate effective (and transformed) earnings and spendings from first-tier modules. |
| Parallel | Facilities | Derives building state and feeds repair/upgrade costs into Funds. |
| First tier | Kerbals | Reservation/chains from KerbalAssignment actions. PrePass reads RecordingStore for mutable recording metadata. PostWalk builds replacement chains and retired set. ApplyToRoster called by orchestrator after engine walk. |

First-tier modules run their walk and produce effective values. The Strategies tier changes no reward (11.4 note). The milestone and contract fund/reputation awards then flow into the Funds and Reputation running balances in the second tier. This means a single recalculation pass walks all actions from UT=0 forward, but within each UT, first-tier modules resolve before second-tier modules consume the results.

Modules remain isolated in logic — they don't call each other. The dependency is purely data flow: first-tier modules write effective values onto actions, second-tier modules read those values during their portion of the same walk.

Events on the timeline are locked once committed — their immutable values never change. But the **derived** values are recomputed on every recalculation. Adding a new recording to the past can change derived values on future events (e.g. a retroactive science collection reduces a later collection's effective credit). The events themselves are fixed; only the interpretation changes.

### 3.8.1 Implementation Notes (Post-Build)

**Derived field reset:** Before each walk, the engine resets all derived fields on every action to defaults (`Effective=true`, `EffectiveScience=0`, `Affordable=false`, `EffectiveRep=0`, `TransformedFundsReward=FundsReward`, etc.). This prevents stale values from a previous recalculation from leaking into the next walk. Critical for idempotency — calling Recalculate twice on the same actions must produce identical results.

**PrePass phase:** Between Reset and the walk, the engine calls `PrePass(actions)` on every module. `ScienceModule` and `FundsModule` use this to compute committed spendings for the current walk. In a full-ledger walk that is the whole timeline; in a UT-cutoff walk it is only the visible/current action scope. Cutoff availability is then installed from a separate full-timeline cashflow projection. `ContractsModule` resolves deadlines there (it adds the fail rows of deadlines that pass), `StrategiesModule` marks the rows a takeover repeats, and `KerbalsModule` reads the recordings' crew data. `MilestonesModule`, `FacilitiesModule` and `ReputationModule` have no-op PrePass implementations.

**Strategy transform mechanism:** The walk keeps `TransformedFundsReward`, `TransformedScienceReward` and `TransformedRepReward` as derived fields beside the persisted `FundsReward`/`ScienceReward`/`RepReward`, and second-tier modules read the derived ones. Today they always equal the persisted values, because stock applied the strategy before the capture (11.4 note). This prevents data corruption if the ledger is saved between recalculations.

**Orchestration:** `LedgerOrchestrator` (not in the original design) coordinates the full pipeline: creates module instances, registers them with the engine, converts `GameStateEvent` data to `GameAction` entries at commit time, and invokes the recalculate-then-patch sequence on all four triggers.

**Event conversion bridge:** `GameStateEventConverter` maps `GameStateEvent` entries from `GameStateStore` to `GameAction` entries for the ledger. This replaces the design doc's "extract from sidecar" flow — game actions are captured by `GameStateRecorder` into `GameStateStore` during flight, then converted to `GameAction` entries at commit time. No sidecar involvement for game actions.

### 3.9 Spending reservation pattern

Any resource that has both earnings and spendings requires a **spending reservation system** to prevent the player from adding new spendings that would create a deficit at any point on the timeline.

When the player rewinds to an earlier UT, the visible game state is recomputed only through that UT, while committed future spendings still constrain what can be spent now. The player can only add a new spending if the projected resource balance would stay non-negative from the current UT through the future committed ledger.

```
currentBalance(ut) = balance after replaying actions with action.UT <= ut
projectedBalance starts at currentBalance(ut)
for each future earning/spending in chronological order:
  projectedBalance += futureDelta

available(ut) = max(0, min(currentBalance(ut), every future projectedBalance))
```

This applies to:

- **Science**: available science is the minimum projected science balance from the current UT through future science earnings and spendings. Future science earnings cannot make more science spendable now than the current balance, but they can cover later committed tech unlocks before those unlocks happen.
- **Funds**: available funds are the minimum projected fund balance from the current UT through future fund earnings and spendings (vessel builds, facility upgrades, hires, etc.). Future earnings cannot inflate current spendability above the current balance, but they can cover later committed fund spendings before those spendings happen.

**Reputation gets a reservation too (owner rulings 2026-10-21, section 3.13, built in 0.10.6).** Stock holds nothing back in reputation: it can go negative without blocking any player action, and the only reputation spending that requires a minimum balance is strategy activation, which stock gates on the live reputation itself (`Strategy.CanBeActivated`). Parsek reserves the reputation that committed costs still need (an open contract's penalty is not held, owner ruling 2026-12-09): a strategy setup or a Mission Control Decline that would dig into that reservation is greyed with the reason and refused, and any other reputation loss stops at the reserved floor, the rest carried as a debt. The pool itself still shows the real value (section 3.13, part 2).

**available(ut) at every UT (the Timeline's Funds / Science columns, owner request 2026-12-12).** Every engine walk installs on the funds and science modules a `SpendableCurve` (`GameActions/SpendableCurve.cs`): `available(ut)` for ANY ut, not only the walk's cutoff. Before the cutoff `currentBalance(ut)` is the visible walk's own running balance after the last row at or before ut (recorded per row through the walk's `afterAction` hook, so stock's 0 clamp and the debt floor are in it); after the cutoff it is the cutoff balance moved by the counted deltas since. The future dips are the projection's counted deltas (`TryGetProjectionDelta` over the projection walk's rows, seeds, synthetic deadline fails and live-only losses left out, the same rows `ProjectAvailability` reads), so at the cutoff the curve equals the module's `GetAvailable*()` exactly. One suffix-minimum pass makes each lookup a binary search. Because a later dip is held from the start, the curve never falls as ut grows: a spend lowers the running balance and the hold together.

The reservation pattern is analogous to the kerbal reservation system — future committed events lock resources retroactively.

**The no-delete invariant protects existing spendings.** Adding a recording can only add new earnings (and for funds, a vessel cost). It cannot remove existing earnings. For science, subject caps mean the total credited science is stable — redistribution happens, but the total doesn't decrease. So existing spendings that were valid when committed remain valid.

**The reservation system protects against new spendings.** Even though existing spendings stay valid, the player could attempt to add new spendings (tech nodes, facility upgrades) at a UT where the running balance cannot support them alongside existing future cashflow. The reservation blocks this.

Together, the two mechanisms keep new player spendings from making science or funds negative anywhere on the committed timeline. Section 3.13 extends the protection to reputation and to losses a new flight adds after a rewind (built in 0.10.6); with no committed cost ahead reputation can still go negative, as in stock.

### 3.10 Three layers of paradox prevention

Parsek prevents time-travel paradoxes through three complementary design layers:

**Layer 1: No-delete invariant.** Recordings can only be added to the timeline, never removed. This guarantees that total earnable resources never decrease. Existing spendings that were valid when committed cannot become invalid — there is no scenario in normal play where an earlier-valid spending becomes unaffordable due to a new recording being added. Re-Fly, the only operation that rewrites past events, keeps the layer by retiring losses only and refusing any merge that would lower a balance (section 3.5, `parsek-rewind-to-separation-design.md` section 2.12).

**Layer 2: Spending reservation.** Committed spendings (past, present, and future) are reserved against projected cashflow. The player can only add new spendings (vessel builds, tech nodes, facility upgrades, kerbal hires) if the projected balance never dips negative. This prevents the player from creating new deficits after rewinding to an earlier UT. Applies to science and funds; the 2026-10-21 rulings extend it to reputation and add the reserved floor with a debt for losses nobody can reserve, a failed contract's penalty included; open contracts' fail penalties are not held ahead of time (owner ruling 2026-12-09, section 3.13).

**Layer 3: UT=0 reservation and stock-control blocks.** Kerbal identity is locked from the start of time when committed anywhere on the timeline. Kerbals used in a recording are reserved from UT=0 as a continuous block - no gaps, no reuse until all recordings resolve. Contract slots are NOT reserved from UT=0: Mission Control refuses an accept that would leave a committed future accept without a slot (section 8.2). Strategies are NOT reserved from UT=0 either: the Administration building refuses an activation the committed timeline makes later, an activation that leaves no slot for a committed activation, and a player deactivation while a committed row for that strategy is still ahead (section 11.3). This prevents duplicate kerbals, slot overflow, and resource diversion conflicts that could cascade into downstream paradoxes.

**Core philosophy: conservative by design.** Every restriction exists to prevent a specific paradox. The tradeoff is reduced gameplay flexibility — kerbals can't be reused freely across rewinds, a strategy can't be activated earlier or cancelled before its committed timeline changes it, available funds may show zero at early UTs because the budget is fully committed to future events. But the player never sees a broken timeline, never encounters an unresolvable deficit, and never needs to manually fix inconsistencies. If a situation becomes truly stuck, KSP load (the hard reset) is always available as the escape hatch.

### 3.11 Resource modules

Each resource type is an independent module with its own earning/spending rules. All modules feed into the same unified timeline walk, which dispatches each action to its module. The modules are, ordered by game mode and increasing complexity:

| Game mode | Module | Earnings | Spendings |
|-----------|--------|----------|-----------|
| Sandbox | Kerbals | Assignment, XP gain, death/MIA | — (free creation) |
| Science | Science | Experiments (transmit/recover) | Tech node unlocks |
| Science | Kerbals | Assignment, XP gain, death/MIA | — (no funds) |
| Career | Funds | Contracts, recovery, milestones | Vessel builds, facility upgrades |
| Career | Reputation | Contracts, milestones | Contract failures, strategies |
| Career | Milestones | World Firsts triggers (award funds + rep + science) | - |
| Career | Contracts | Accept/complete/fail/cancel (award/penalize funds + rep) | — |
| Career | Kerbals | Hiring, assignment, XP gain, death/MIA | Hiring cost (funds) |
| Career | Facilities | — | Upgrade cost (funds), gates capabilities |
| Career | Strategies | Ongoing resource conversion rates | Setup cost |

**Supply routes are not a ledger module** (0.10.6, todo LOGISTICS-WITHOUT-MONEY). Routes carry no money (phase 1: no route funds gate, dispatch charge or recovery credit; a Space Center route dispatches free in every mode), and their events are not ledger rows (phase 2): every dispatch, debit, pickup, delivery, pause, resume, hold and endpoint-lost event goes to the route-owned `RouteEventLog`, persisted as `ROUTE_EVENT_LOG` with the route store in the PARSEK scenario node, and the former `RouteModule` is deleted. The ledger therefore holds committed history only. `GameActionType` ids 23 to 30 and 36 stay reserved and no build writes them; a row of those types found in a ledger is kept verbatim as unreadable (`GameAction.ClassifyUnreadableActionNode`, reason `type-reserved`): never recalculated, written back on save, with one Info line per load naming the count. The route system (logistics milestones M1-M6) has its own design spec: see `docs/parsek-logistics-supply-routes-design.md` (section 10.6 for the real-time rule).

### 3.12 Module documentation template

Each resource module chapter should follow this structure when fully designed:

1. **Status** and **Game mode applicability** — which modes the module is active in and how behavior varies.
2. **KSP mechanics** — how the vanilla game handles this resource (the ground truth Parsek must model).
3. **Earning action schema** — fields stored in the ledger for incoming resources.
4. **Spending action schema** — fields stored for outgoing resources (if applicable).
5. **Recalculation logic** — how the unified walk processes this module's actions, including caps, constraints, and priority rules.
6. **Verified scenarios** — worked examples showing correct behavior under normal play and edge cases (retroactive commits, rewinds, paradox prevention).
7. **Edge cases** — known tricky situations and how the system handles them.
8. **Open questions** — unresolved design decisions for future work.

### 3.13 The committed-value rule (owner rulings 2026-10-21)

**Status: ruled 2026-10-21 (ledger rulings interview, todo `LEDGER-RETIREMENT-PATHS-OUTSIDE-REFLY`), open-penalty scope ruled 2026-10-22 and removed 2026-12-09 (open contracts hold nothing, todo `CONTRACT-PENALTY-HOLD-REMOVED`); built in 0.10.6 (all four parts, the stock-money paragraph and the revert and failed-load rules below). Implementation plan: `docs/dev/done/plans/committed-value-rule-implementation.md`.** This section is the authority for the rule; the module sections point here.

The goal: no committed purchase is ever left unpaid, and no pool (funds, science, reputation) drops below what committed costs still need. Layer 1 (section 3.10) protects committed spends against operations that remove rows; this rule also protects them against losses a new flight adds after a rewind, and extends Layer 2 to reputation. It has four parts, applied to funds, science and reputation alike:

1. **Committed outcomes do not move earlier.** An outcome the committed timeline already holds cannot be changed before its UT. A new flight cannot fail a contract whose completion, failure or cancellation is committed: stock's fail is refused and logged. Completing it earlier stays allowed, because that only moves the reward earlier (the same direction as Re-Fly Rule 4, rewind design section 2.12), with one exception (owner ruling 2026-11-30): a rescue or part-recovery contract (stock `RecoverAsset`) whose completion is committed cannot be completed earlier, because the kerbal or part it recovers belongs to the committed flight that recovers it (its fate is sealed on the timeline; after a rewind the stranded vessel is a ghost until that flight's pickup, rewind design section 10.13). Stock's `SetState(State.Completed)` is refused while a committed completion of that contract lies ahead, unless the completing recording is the one a live Re-Fly replaces (`ContractEarlyFailPatch.DecideRecoveryCompletion`); the contract stays Active and completes when the committed completion is reached. This extends ruling D7 (Cancel greyed for such a contract, section 14.4) from the button to in-flight fails. Built in 0.10.6: `Patches/ContractEarlyFailPatch.cs` prefixes stock's single fail funnel, `Contract.SetState(State.Failed)` (reached by `Fail()` and by a failed non-optional parameter), and stock's `OfferExpired` end of an Active contract whose requirements no longer hold, and stock's deadline expiry (`SetState(State.DeadlineExpired)` from `Update()`), and refuses them while the committed timeline holds a complete, fail or cancel of that contract at any UT (`StockUiReservationPredicates.CommittedContractResolution`, the any-UT form of the Cancel block's predicate). A committed outcome the clock already passed counts too: while a recorded flight lives the flight clock cursor's patch is deferred, so stock still shows the contract Active until the next applied recalculation brings the outcome in, and a fail in that window would charge a penalty for a contract the timeline already ended (todo CONTRACT-FAIL-AFTER-REACHED-COMMITTED-OUTCOME). The contract stays Active, frozen where stock left it, until the next recalculation past the committed UT applies the committed outcome. A contract with no committed outcome expires as stock decides (the committed timeline holds the same expiry). A reached outcome holds only the lifecycle it ended: it counts from the live contract's own accept date, so a contract accepted again later is not held by its earlier outcome. The other side of the same window: after a rewind to before a committed accept, the save shows the contract on offer again; once the clock has passed both the committed accept and the committed outcome, the next career update takes that offer off the board (`KspStatePatcher.PatchContracts`, todo STALE-OFFER-RE-ACCEPTABLE-AFTER-FLIGHT-PASSES-COMMITTED-RESOLUTION), so a contract the timeline already took and finished can never be accepted for a second advance.
2. **Committed costs are reserved up front.** Committed costs (section 3.9) are always reserved; only the costs on the ledger are. The fail penalties of open contracts are not held (owner ruling 2026-12-09, superseding the 2026-10-22 decision card that held them while a committed cost lay ahead): a contract that really fails pays its penalty when it fails, under the floor-and-debt rule of part 4 (worked ruling L1.2). A committed cost ahead exists only after a rewind, so a career that never rewinds plays exactly like stock. Where each reservation lives:
   - Committed funds and science costs are held out of the stock pool, as today: the stock widget shows what is available, and the Reserved tooltip shows the amount.
   - Open-contract penalties hold nothing, in the pool or at a click. Built in phase 2 (0.10.6): the funds projection leaves an open contract's synthetic deadline fail out of the pool reserve (it is told apart from ledger rows by membership; a committed fail row is still reserved). A deadline fail the walk injects itself moves contract state only, never a pool, even once its deadline has passed: stock files its own fail row when it charges one (section 8.6). The funds tooltip reads Total and Reserved (Total minus Reserved is the number on the bar), then `Short by:` or `Debt:` when one applies; the `Contract penalties:` and `Free:` lines of 2026-12-09 morning went with the hold (todo CONTRACT-PENALTY-HOLD-REMOVED).
   - Reputation has no stock affordance to hold anything in: the pool shows the real value and every reputation reservation is enforced at the clicks (part 3).
3. **A click that digs into a reservation is greyed.** It uses the stock-control annotation pattern (section 14.2): the stock button greyed, the reason on its stock tooltip, a Harmony backstop on the stock method that reads the same predicate. What a click may spend is the available pool (funds and science: `min(max(target, 0), live)`; reputation: the pool minus what committed costs still need). In the Steam career that showed the change, the bar read 78,340 and 65,987 of open penalties were held, so a click could spend 12,353; with no hold it can spend 78,340.
   - **Purchases** are refused when their cost is above that: facility upgrades and repairs, hires, part purchases (R&D and the editor's purchase prompt), tech, strategy setup costs, and every launch path (the editor Launch button and the Space Center launchpad and runway craft picker). The funds check is enforced, no longer advisory (O7; todo GUI-P15-D7-TWO-SAFETY-GATES-THAT-EXIST-AND-ARE-NEVER-ARMED). A launch is refused only for its cost, the way stock refuses an unaffordable one. No purchase or launch may take funds below 0, a launch after a rewind included, also when later income on the timeline would repay it (owner ruling 2026-12-23).
   - **Mission Control** Decline (its reputation cost) is refused only when a committed cost lies ahead in the reputation pool and the click would leave that pool below nothing to spend, or, in a pool that is already short, shorter than before. Accept is never refused for money: it only pays an advance, and the penalty it could later cost is not held. Cancel is never refused for money either, the Regenerate cheat's cancels included: its charge lands on the pool like a failure and the walk floors it into debt (part 4). A committed outcome still blocks a Cancel (part 1) and the slot rule still blocks an Accept.
   - A pool with no committed cost ahead refuses nothing, so a career that never rewinds plays exactly like stock.
   - Built in 0.10.6 (phase 4). One decision per control reads one snapshot (`GameActions/ClickReservation.cs`: the pure rules and `ClickReservationGate`, which probes the ledger once per ledger state and clock interval and reads the live pools). The greyed control and its backstop read it together: the facility menu's Upgrade, Repair and Rebuild buttons and their `SpaceCenterBuilding` methods; the Astronaut Complex Hire button and `AstronautComplex.HireRecruit`; the part tooltip, the editor purchase prompt and R&D purchase-all, with their backstops; the Administration Accept and its backstop (the setup's funds, science and reputation); the editor Launch button, the Space Center craft picker's Launch button and the per-site Launch buttons of the launch-site flyout, with stock's own `CanAffordLaunchTest` failing as the backstop of every launch path and its dialog giving the reason (the editor mark prices the ship with the crew the launch itself installs); Mission Control's Decline through the `ContractReserve` decoration kind (blocked, never marked: the detail panel carries the reason) and the `Contract.Decline` prefix. A refused purchase shows one sentence, "Reserved for later costs, blocked by timeline.", with the numbers. A refused Decline reads "Decline penalty would spend reputation reserved for later costs, blocked by timeline. Short by N reputation." A committed-row block on the same control keeps its own reason. Stock first everywhere: a click stock itself refuses (a purchase above the live pool, a contract stock will not let you decline) is left to stock, with stock's reason and no Parsek text. A reputation cost is compared after stock's curve: a strategy's reputation setup is charged through it, so the click compares what it would really take, and the reason names that amount. If the reservation itself cannot be worked out (a Parsek fault), every click falls back to stock and one warning is logged. Tech research needs nothing new: stock contracts carry no science penalty, so the science a click may spend is the pool's own target, which the research block already reads.
   - Known limits: stock's auto-hire of crew at launch is part of the launch and is not refused; reputation amounts use stock's curve at the current reputation.
   - **Part upgrades** (todo PART-UPGRADE-PURCHASE-UNRESERVED, built in 0.10.6) follow the part-purchase rules. Game rule: buying a part upgrade is a funds cost on the timeline, like buying a part. Stock sells one only from the part list tooltip (R&D and the editor) and charges its `entryCost` unless entry purchases are bypassed; Parsek books what stock charged as a `FundsSpending` row (source `PartUpgrade`, the upgrade name as its key), so the walk, the reserved floor and the click reservation count it. An upgrade the committed timeline buys later in a row that holds it (no capture number) cannot be bought again before then (it would be charged twice; a numbered row, paid or free, is left to the purchase state rule, see the next item), and one whose price would dig into what later costs need is refused with the sentence above; the tooltip's purchase button is greyed with the reason and `PartListTooltipController.onPurchaseUpgrade` refuses the click with the same decision. When the clock reaches a committed purchase, `KspStatePatcher.PatchUnlockedUpgrades` marks the upgrade unlocked again with no second charge (add-only; an upgrade the install does not define, or whose tech is not researched, is logged and skipped). Stock KSP 1.12.5 defines no part upgrades, so this matters only to mods that add them.
   - **Bought earlier than the timeline** (owner ruling 2026-12-06, section 14.4). After a rewind a tech, a part, a part upgrade, a facility upgrade or a facility repair the committed timeline buys later may be bought now, when free money (or free science) pays for it: the purchase is charged now and the later committed row is not counted (`PurchaseAlreadyOwned`, or `FacilityAlreadyIntact` for a repair, section 3.15 step 6). Part 3 still applies to the click: the reserved floor counts the later row until the walk owns it, so what the timeline reserved for that row cannot pay for the early purchase. A later row the walk could not judge holds the control as before: a tech, part, part upgrade or facility upgrade row with no capture number, and a facility Rebuild. A later row that costs nothing (a free unlock, a part bought free with a paid sibling, everything under bypass-entry-purchase, a repair that came free with a level change) does not hold it (owner ruling 2026-12-06 23:32: having the freedom to pay earlier is worth more than getting it free later, so it is the player's choice); the note says the purchase is paid now. No covering repair holds a repair, at any cost: a repair row needs no capture number, because the walk's intact rule reads walk order alone. A covering repair of cost 0 does not hold a facility upgrade either (owner ruling 2026-12-08): the upgrade's free structure reset repairs the building now, the upgrade is paid from free money, and the walk then finds the building intact at the free repair (`FacilityAlreadyIntact`) and owns the later upgrade (`PurchaseAlreadyOwned`); a paid covering repair still holds Upgrade, and any covering repair holds Rebuild. R&D purchase-all stays conservative (it checks no total against free funds), so it still skips a part with any committed purchase ahead; the single purchase buys it.
   - **Buying a ship's missing parts at launch** (owner ruling 2026-12-30, todo LAUNCH-BUY-MISSING-PARTS). Game rule: when stock refuses a launch because the ship has parts the career does not own ("Unavailable Experimental Parts"), the window offers to buy them, above "Unable to Launch". Only parts whose tech is researched are bought. When that is every part listed the button reads `Buy all parts for 12,000 funds`; when some are still locked in the tech tree it buys the others and reads `Buy 2 unlocked parts for 2,000 funds`, and the locked ones stay in the window until the player researches them. With no part to buy the window is stock's. The price counts each part once, as R&D shows it (an active strategy's discount included). The purchase is booked at the current date like one made in R&D, and the launch the player asked for goes on when nothing is missing any more. The whole price is one click under part 3: with too few funds, with funds held for later costs, or with the R&D building destroyed (stock sells no part then), the button is greyed and the window says why. A part bought later on the timeline follows "Bought earlier than the timeline" above, with one note for all of them; a part such a row holds (no capture number) is left out and named with its reason. The button is the proceed option of stock's own `PreFlightTests.ExperimentalPartsAvailable`, so it is in the editor and in the Space Center's launch pad and runway lists. Code: `UI/StockUiMissingParts.cs` (what is bought, the words), `Patches/MissingPartsPurchasePatches.cs`.
   - Every KSC purchase stock charges on its own event (hires, parts, upgrades) books its row and then runs the reconcile and recalculation one frame later, after stock's `Funding` handler has charged: `EventData.Fire` runs listeners last-added first, so Parsek's handler runs before the charge, and a recalculation in that handler patched the pool to the target and then let stock subtract the cost a second time.
   - **A committed purchase takes effect in the update that pays for it** (built in 0.10.6, todos PURCHASE-STATE-PATCH-RUNS-WHEN-THE-FUNDS-PATCH-IS-CLAMPED and CROSSED-HIRE-NEVER-MADE-AFTER-A-SKIPPED-FUNDS-PATCH). Game rule: when the clock reaches a committed part purchase, part upgrade or hire, the part unlocks, the upgrade unlocks or the kerbal joins in the same update that charges its cost, never in an earlier one that left the funds alone. A clock crossing whose funds patch is skipped leaves the row counted but unapplied in the stock pool reference, so the next update that patches funds takes the cost and makes the purchase in the same pass (`KspStatePatcher.PatchPools` runs `PatchFunds` before the add-only part and upgrade passes and holds them while a funds pool exists and its patch skipped; `LedgerOrchestrator.ResolveCommittedHiresToMake` makes the hires that pass committed). Science and Sandbox games have no funds pool, so nothing waits there.
4. **Any other loss stops at the reserved floor; the rest is a debt.** The floor is what committed costs still ahead need. A loss nobody can reserve ahead (a crew-death reputation hit, an open contract's fail, a committed repair a new destruction made chargeable) applies only down to the floor; the part below it is held as a debt and charged from the first room above the floor (above 0 once the last committed cost is paid): the reservation releasing at the committed cost's UT, or later gains. The debt is derived in the recalculation walk from existing rows, nothing about it is saved, and the funds and science tooltips show one `Debt:` line while one is outstanding.
   - **"A committed cost lies ahead of a loss"** means a cost row with a later UT that was already on the timeline when stock applied the loss, judged by real-time capture order, not by ledger order (coordinator ruling 2026-10-22). In a career that never rewinds every purchase is captured after the losses before it in time, so nothing is ever ahead of a loss and the career stays exactly stock; after a rewind the committed future's purchases were captured before every new flight's loss. The order is a capture sequence per save (`cseq`, an additive key on game-state events and ledger rows, no schema bump): stamped when an event is captured and carried onto every row converted from it, stamped at write for a row written directly, always one above every value the ledger and the event store hold. A row without one (an older save, including a row converted later from an event an older build captured) gets no floor and is ahead of nothing. The floor of a loss is what the cost rows captured before it need, and a debt is charged only from the room above what the cost rows captured before the loss or the charging row need.
   - Built in 0.10.6 (phase 3): the walk stops the loss at the floor and carries the debt; the stock pool reference steps each row by what stock applied (its effect before the floor and the debt), so the debt is never filed as a leak and stock's own 0 clamp is not counted twice. Code: `GameActions/ReservedFloorPlan.cs`, `GameActions/CaptureSequence.cs`; plan section 2.3.
   - A purchase or strategy cost is never turned into debt by a click: it is paid in full or refused at its click (part 3). A committed one the walk can no longer pay after a rewind is charged anyway and the running value goes below 0, a debt later gains repay (funds as built in phase 3; science since section 3.15 step 6), so no committed purchase is ever left unpaid or taken back.
   - With no committed cost ahead a loss applies as stock applies it: funds and science stop at 0 and the rest is forgiven, reputation can go negative. Built in phase 2 (0.10.6) for every loss, and since phase 3 for every loss with no cost captured ahead of it: a funds or science row that is not a purchase or strategy cost and would take the walk's value below 0 stops at 0 (off under stock's `AllowNegativeCurrency`), so a gain after such a loss is kept. `AllowNegativeCurrency` is locked at career start (owner ruling 2026-11-04): a switch partway through a career would re-judge the committed past, adding or removing what stock forgave (free money by toggling). `CareerSettingsLock` keeps the value the career had at its first ledger load in the LEDGER node (additive key `allowNegativeLocked`); the walk and the pool write read only it, a ledger load or a difficulty-dialog close whose live value differs sets the live value back, and the stock switch is greyed in the mid-career dialog with the reason appended to its stock tooltip (`AllowNegativeCurrencyLockPatch`). Parsek's own time travel (Rewind to Launch, Warp to game start, Re-Fly, Discard Re-fly) keeps the player's current difficulty settings rather than the rewind save's (`DifficultySettingsCarry`, owner ruling Q1 2026-11-04); a quickload, the Load menu and a stock revert restore the save's own, as stock does. A strategy's science exchange debit counts as a cost here, like its funds half, and so does the reputation leg of a strategy exchange (Bail-Out Grant, Fundraising, Unpaid Research): its paired funds or science credit pays in full, so the leg is never stopped at a floor. Where a reservation holds the pool below the walk's value, stock stops such a loss at 0 before the walk does; that forgiven part is not given back, it stays a debt in the target, and later gains repay it before the pool rises (phase 2; phase 3 adds the explicit floor, under which the walk itself stops the loss and carries the part below the floor as its debt).
   - Reputation works through stock's curve: the reservation for a strategy's reputation cost is computed at a different reputation than the one it is paid at, so at high reputation it can fall a few percent short and the strategy can leave reputation that much below 0. Accepted; nothing is left unpaid.

**Money the ledger does not know about stays as stock left it (BUILT 2026-10-22, phase 2).** An earning or a spend stock applied that the ledger holds no row for (another mod, an unmodelled stock path) is kept as stock applied it, on every later write: Parsek never takes it back and never re-creates it. A reservation that releases always comes back to the pool. A save from an older build keeps its pools: whatever separates them from the ledger at the first update is kept the same way. Parsek records such money as one `StockPoolAdjustment` ledger row per pool at the update that finds it (untagged and hidden from the Timeline), so the rebuilt pools carry it from then on and stock's 0 clamp and reputation curve apply at the real pool value. (Mechanism: plan `docs/dev/done/plans/committed-value-rule-implementation.md` section 2.4; code `GameActions/StockPoolReference.cs`, read by `KspStatePatcher.PatchFunds` / `PatchScience` / `PatchReputation` and by the affordability gate, saved in the PARSEK node as `STOCK_POOL_REFERENCE`.) The reference always describes the pools of the save that holds it: the Discard Re-fly's rewrite of `persistent.sfs` (the rewind point's pools around the session's PARSEK node) keeps the rewind point's own reference, and that load's first update takes the pools to the ledger at the loaded clock as a time-travel update, so the committed future the Re-Fly start had lifted into the pool is never read as a loss (REFLY-DISCARD-AFTER-REWIND-LOSES-COMMITTED-FUTURE). An update that finds a row the loaded reference counted gone from the ledger keeps what stock applied for it as one adjustment row naming that row (`carriedFrom`); loading the same reference again (a Re-Fly start then a Discard Re-fly, two rewinds to one save) carries it once only: a carry row the update's walk already counts is enough, and a carry row past the walk's now is replaced by the new one (STOCK-POOL-REFERENCE-CARRIED-ROWS-COUNTED-TWICE).

**A thrown-away flight.** What stock paid or took during a flight Parsek throws away stays on the ledger under no recording: the launch cost (section 15.10), completed contracts, milestones and science, and losses such as the reputation for a kerbal who died. After a rewind to before that flight each comes back once at its date, although the flight itself is gone. A kerbal who died on the pad in such a flight is then alive while the loss still comes; the owner's ruling of 2026-12-27 is that the flight is not saved (flight recorder design 14.1, todo PAD-DEATH-THROWN-AWAY-CHARGED-AGAIN).

**Changes to this rule (section 3.15, owner rulings 2026-10-26).**
- Built (section 3.15 step 5): money stock pays for an identity the ledger already credits is not money the ledger does not know about. The pool reference steps such a row by what stock paid (its walk effect plus the duplicate part), so the next write, the replay's target, takes the second payment back and nothing is adopted as an adjustment. Only for a payment a rewind made possible and only for rows captured by a build that ships it; every other repeat stock pays by its own rule is kept as before.
- Built (section 3.15 item 9): an earning stock applied under a reason no Parsek channel converts (the cheat menu, a mission reward, a mod's own reason) is filed at its own event UT as live-only income, not as an adjustment at the next update; Parsek's own time travel keeps it and re-applies it, a cheat (owner ruling 2026-12-11) and mission or mod income alike, the latter counted once against a repeat of its reason (owner ruling 2026-12-11 "keep it, count it once"); a stock revert or a quickload drops one made after the loaded state was saved. The reason `None` that pool corrections use stays on this rule. A cheat (reason `Cheating`) is filed up or down: every change, a loss and a direct set included, is its own live-only row (owner ruling 2026-12-07, below).
- Pool differences an older save brings keep this rule.

**Worked rulings.** L1.4: reputation 60, a committed strategy costing 40 reputation on day 50, a new flight's crew deaths of 30 on day 20: reputation stops at 40 on day 20 with a debt of 10, reaches 0 when the strategy is paid, and the debt is paid by the next 10 of gains. L1.2: funds 120k, an open contract with a 50k fail penalty and a committed 100k upgrade on day 50: purchases may spend 20k (the upgrade needs 100k; the penalty is not held, owner ruling 2026-12-09); if the contract fails on day 20 after nothing was spent, funds stop at 100k with a debt of 30k, the upgrade is paid, and the debt comes from later gains (spent 20k first, they stop at 100k with a debt of 50k).

**Flights are never blocked for their risk.** "Of course we should not block flights of launches" (V). The debt is the player's risk to take: "we need a way to let the player make decisions about risks of rewinding and doing new launches, so I pick debt".

**Cases that need no rule of their own.** Deadline expiry: the committed timeline already holds the same fail at the same UT and penalty (section 8.6), and the expiry is the clock's own event, filed under no flight (section 3.14). Strategy converter debits: they divert a share of the earning or penalty that causes them, and follow that case. Killing a kerbal a committed flight uses: the crew reservation keeps him out of new flights (section 11). A building a new flight destroys: its repair is a Space Center click covered by part 3 and the facility blocks of section 14.4, and a committed repair made chargeable falls under part 4.

**What the other operations keep** (same interview):
- A stock revert removes only the rows the reverted flight wrote; every committed row stays, including the committed-future rows a rewind left (ruling D2). Built in 0.10.6: Parsek remembers the ledger's row ids at the same entries stock captures its two revert targets, and the revert prune (`ParsekScenario.PruneRevertedFlightLedgerRows` over `Ledger.PruneOrphanActionsAfterUT`) removes only the untagged rows after the launch boundary that were added since the target's entry. Revert-to-Launch goes back to `FlightDriver.PostInitState`, rebuilt at every flight start, so its rows are taken at every flight-scene load that is not a revert; Revert-to-editor goes back to `FlightDriver.PreLaunchState`, rebuilt only at a fresh launch and still offered after a resume of the same vessel on the pad, so its rows are taken only at a fresh launch and kept across later loads. Stock loads the scenarios before it charges the rollout, so Revert-to-editor refunds it, after an F9 on the pad too. Game rule for a revert inside a rewound timeline: only the reverted flight's own career events are removed, the pools show what the clock has reached (the revert's walk cuts at the loaded clock while committed rows lie ahead, `ParsekScenario.RecalculateAndPatchAfterRevert`, todo REVERT-AFTER-REWIND-WALKS-PAST-THE-CLOCK), and the committed future applies once when the clock crosses it.
- A recording that fails to load, for any reason, keeps its ledger rows: it loses its ghost and playback, never its rows (extends the GC-3 ruling from schema rejects to every load failure). Built in 0.10.6: a committed tree that the schema gate rejects, wholly or in part, stays inert with its tagged rows (GC-3). Since owner ruling 2026-12-05 (todo UNREADABLE-SIDECAR-DROPS-MISSION-FOR-GOOD, which replaces this rule's drop for that case) so does a committed tree with a committed recording whose sidecar is there but cannot be read (torn or zero-filled by a power loss, locked by another program during the load, bytes other than the ones the save names): it is kept untouched, written back verbatim, and read again on the next cold load. Not when the same save also holds an active or pending node of that tree (a save written during a committed-tree restore attempt or a resumed Re-Fly session): that clone restores against the committed original, so the original loads with the unreadable recording dropped as before (a dropped root drops the tree). A missing trajectory sidecar still loads its recording empty with the named hashes. Any other committed recording the save names but the load drops (a tree that loads empty, the case just named) has its rows kept with the tag cleared before the reconcile (`LedgerOrchestrator.KeepRowsOfRecordingsThatFailedToLoad`), because the next save no longer names it. That is the shape a non-rewind discard leaves. A never-committed Re-Fly provisional is left to the load sweep.
- Supply routes are a real-time system and carry no money: every load back in time, a revert included, retires a route's cycles after its cutoff and the clock re-decides them (as built), and route cycles write no funds and no ledger rows (both built in 0.10.6; their events live in the route event log; logistics design section 10.6, plan `docs/dev/done/plans/logistics-without-money.md`, todo `LOGISTICS-WITHOUT-MONEY`). Space Center origin routes are free in every mode. Why: route money on the ledger and free interaction with route vessels are mutually exclusive, and holding route vessels as ghosts or blocking a destination's move were both rejected (logistics design section 10.6.1, which also lists every model traced).
- Discarding a flight that resumed a committed vessel keeps what stock kept from it: a contract finished, a milestone reached or science banked while flying the resumed vessel becomes an untagged row, like any non-revert discard, while the committed flight's own rows up to its recorded end stay as they were. A rewind or a load that drops such a flight keeps nothing of it, because the load reverted stock too. Built in 0.10.6 (todo RESTORE-CLONE-DISCARD-DROPS-IRREVERSIBLE-CAREER-ACTIONS).
- A Re-Fly session keeps showing the replaced flight's losses until the merge retires them (rewind design section 2.12).
- A quickload or load restores the save exactly; `docs/dev/design-load-restores-the-save.md` owns it.

### 3.14 Events the clock causes are filed under no flight (owner ruling 2026-10-24)

**Status: ruled 2026-10-24; built in 0.10.7 (PRs #2229, #2233).** V: an event no flight causes "is an independent unique ledger event, it should not be linked to any flight recording". Rewind design section 2.12 ("Awards are filed by cause") carries the Re-Fly side of the same rule.

**Game rule.** Some career events happen because the clock reached a date, whatever any flight does: an accepted contract's deadline passing, stock ending an accepted contract whose requirements no longer hold, and a strategy reaching its maximum duration (KSPCommunityFixes' StrategyDuration). Others happen because an instrument already in place works on its own: a Breaking Ground ground station transmitting its science (itself always untagged, operator ruling 2026-09-26), and a Sentinel telescope detecting a comet or an asteroid on its own scan clock. Each one, and everything stock pays or completes because of it, is filed untagged, under no flight, and written to the ledger the moment it happens, in flight too. So:

- Discarding the flight that was in progress never removes it, and a Re-Fly's merge never retires it. A revert removes it together with the reverted flight's other new rows (`ParsekScenario.PruneRevertedFlightLedgerRows`, keeping only the rows the revert target already held): the revert restores the world at launch, where the event has not happened yet, so stock fires it again when the clock reaches it and Parsek files it again, and the totals are unchanged. Keeping the row would only add a duplicate for the walk to suppress. A deadline that passes during a Re-Fly is not the attempt's loss: it never seals the slot and never refuses the merge.
- What the event charges goes with it: the contract's fail penalty, and every strategy conversion that penalty triggers, are filed with the expiry under no flight (`ContractEarlyFailPatch` opens a clock-cause scope around an allowed `DeadlineExpired` / `OfferExpired` end, inside which every capture is untagged).
- A contract a ground station's science or a Sentinel detection completes, with its reward, and a strategy's cut of ground-station science are filed under no flight the same way (`DeployedScienceSubmitScopePatch` around stock's `SubmitScienceData` for a deployed subject no vessel submits; a ground station's data a kerbal carried aboard is the carrying flight's, `SentinelDetectionScopePatch` around the comet spawn and the asteroid discovery). A Sentinel launched by the flight in progress counts as already in place: its detection is not the flight's, like a ground station the flight deployed.
- A contract a flight fails before its deadline (a failed parameter, a lost vessel) is still that flight's own row.
- The rest of section 3.13 is unchanged: a contract the committed timeline already resolves is never expired early (part 1).

**Strategies follow the committed rows exactly.** V, same day: strategies must "be precise, to not cause compounding errors". Game rule: a strategy is active exactly while the committed timeline has it active, and a strategy changes only its own rows and the Administration building's availability, never another ledger row (section 11.3).

- A committed activation switches the strategy on exactly when the clock crosses its UT, with no second setup charge and no new row (`StrategyActivationGate`, a `StrategySystem.Update` postfix).
- The active set the patcher applies is rebuilt at the current clock from the committed rows (`StrategyStatePatcher.ResolveLedgerActiveAtNow`), so a walk that reads past now never switches on a later activation early.
- A one-time exchange strategy (stock's Bail-Out Grant and the other currency exchangers, which pay once when activated and then switch themselves off) is never switched on again by the patcher or the gate, so its grant is paid exactly once across rewinds and loads (todo STRATEGY-ACTIVATION-REPLAY-REPAYS-A-ONE-SHOT-EXCHANGER).

**Status of the instrument half: built in 0.10.7** (todos CONTRACT-COMPLETED-BY-DEPLOYED-SCIENCE-TAGGED-TO-THE-FLIGHT, STRATEGY-CONVERSION-OF-DEPLOYED-SCIENCE-TAGGED-TO-THE-FLIGHT).

**Mod background sources, built in 0.10.7** (LEDGER-EVENTS-OF-MOD-BACKGROUND-SOURCES-TAGGED-TO-THE-FLIGHT, proven by unit tests only by owner ruling 2026-10-25). The same scope opens around three more causes no flight has: an `AutoAccept` contract's accept (stock's `ContractSystem` accepts it on its own refresh; Contract Configurator contracts can carry the flag), a science submission from an unloaded vessel the live flight does not record (the recorder's vessel and the active tree's background members are the flight; stock transmits only from loaded vessels, and a loaded vessel outside the tree stays the flight's because the flight's EVA kerbal can run its experiment; a recovery keeps its own owner), and a resource scan no stock scanner makes (a mod's, such as SCANsat's background coverage; a stock scanner keeps the flight's tag on any vessel, for the same EVA reason). A mod contract a timer parameter completes stays tied to the flight: no seam names its cause.

**Milestones of other ships, built in 1.0.7** (OTHER-SHIPS-MILESTONE-TAGGED-TO-THE-FLIGHT). Stock's progress nodes also answer a sphere-of-influence or situation change of an unloaded vessel. The same scope opens around those handlers (`ProgressSoiChangeScopePatch`, `ProgressSituationChangeScopePatch`) by the same rule as background science: the vessel is unloaded and the live flight does not record it. The milestone, its rewards, a strategy's cut and a contract it completes are then filed under no flight. A milestone of a ship the flight records keeps the flight's tag. During a Re-Fly session the scope does not open: Discard and Retry go back to before the milestone and remove only the rows tagged to the attempt.

**While the flown ship waits for its first change, built in 1.0.7** (AWARD-RIGHT-AFTER-AN-EVA-FILED-UNDER-NO-FLIGHT). A kerbal who has just stepped out, or a ship of the same flight just switched to, is recorded in the background until something changes (flight recorder design 5.4, row 3), and no recorder runs meanwhile. What the player earns with it in that time is the flight's: it is filed under that ship's or kerbal's recording and reaches the ledger at the commit, like any award of the flight. The scopes of this section open during the wait as they do while a recorder runs (`GameStateRecorder.LiveFlightClaimsEvents`), so a ground station's science, another ship's milestone and a mod's scan stay under no flight.

### 3.15 Event identity: the replay decides every repeat (owner rulings 2026-10-26)

**Status: ruled 2026-10-26. Build order steps 1 to 8 are built (science rows dated at their capture UT, `cseq` as the walk's tie key; capture dedup on capture identity; the identity registry and its suite gate; world records once per threshold; stock stopped first and corrected second; the purchase state rule and science debt; conversion legs, contract twins (stock id or goal key), the survey bonus and continuous producers, with the live-only income of item 9; the Re-Fly seal on credit). The guid-seeded contract types are matched by goal key (owner ruling 2026-10-27, todo `CONTRACT-TWIN-GUID-SEEDED-TYPES`; todo `LEDGER-EVENT-IDENTITY`).** This section is the authority for how the ledger tells a repeated event from a new one. The module sections point here. Where today's code differs, the module section says so and names the step below that changes it.

**Game rule.** The ledger is a list of things that happened, not a list of money movements. Each economic row says three things:
- what happened: its identity, named by the key stock itself checks before it pays;
- when it happened: the capture UT;
- what stock priced it at: the raw data.

The pools are never stored. They are recomputed by replaying the rows in time order:
- The first occurrence of an identity earns its price; for science, it earns what the subject cap leaves.
- A later occurrence earns what the identity's rule leaves, often nothing.
- A purchase is charged when the walk does not already own the item at that moment.

What stock pays live during a flight is a preview. The next update writes the pools from the replay.

Example: a committed flight recovers goo at UT 1000 (cap 3.9, stock paid 3). After a rewind, the player recovers the same goo at UT 200. The replay puts UT 200 first, and the UT 1000 run earns only what the cap leaves. This holds the never-reduce rule, because the total credited for the subject does not fall (owner ruling 2026-10-26, lane SCI-1).

**A once-only reward priced differently on two timelines tops up (owner ruling 2026-11-04, replay audit T2).** A reward slider can differ between two timelines: the player raises Science rewards to 150%, flies a committed flight, then rewinds to a save from before the change, and the save brings back 100%. Game rule: the earliest payment still wins the timing, and each later payment of the same once-only reward pays its own full value minus what the earlier payments already paid, never below 0. Example (V): 15 science earned first at T1, rewind, 10 earned at the earlier T0; T0 pays 10 and T1 pays 15 - 10 = 5, so the career total is 15, never lower. A career never rewound walks exactly as before.
- Science (`ScienceModule.ProcessEarning`): the units cap is unchanged (it governs stock's subject state). A row also pays at least its own timeline's earnings of the subject minus what the walk already credited it (`OwnTimelinePool` / `TopUpFloor`). Its own timeline is the row itself plus every walked row captured before it at or before its UT whose credit stock still held when it paid the row; a row a rewind made stock forget is left out, because that repeat is the take-back's. The cumulative form matters when the committed timeline collected a subject more than once. The cap take-back now works in pool units. Only a save with a timeline break, and only a row with a capture number, can top up.
- World-firsts (`MilestonesModule.TryTopUpOneShot`, `MilestoneTopUp`): per currency, the repeat pays its award minus the most the milestone was paid so far. It then counts through the partial-credit channel (`RecordPartlyCredited`), and the rest of what stock paid it after forgetting the first row is taken back. An id credited by the pre-ledger seed has no known amount and stays a plain repeat.
- World-record steps (`RecordThresholdBook`): the same per threshold, for named first payments zeroed as a re-crossing or a second first payment (one stock payment each, the highest interval's folded re-payments divided out). A top-up is never taken back.
- A topped-up row counts, so it seals a Re-Fly slot like any counted gain (audit Q5 a). The Timeline hover of a topped-up world-first reads "Partly counted: already reached earlier on timeline for a smaller reward, so only the difference paid."
- The harness ledger oracle (`subjectCap`) models one constant multiplier, under which the floor never binds.

**Two kinds of duplicate.**
- **Row duplicate:** one stock payment seen twice, for example through two capture channels. It is collapsed at capture and never reaches the replay.
- **Event duplicate:** the same achievement at two moments, for example on two timelines. Both rows are kept, and the replay decides which one earns.

**1. Every economic row declares an identity and a rule.** One registry names, for every `GameActionType` and source, the key and the rule below. A suite gate fails when a type or source has no entry, so a new channel cannot ship without a decision.

| Source | Identity | Rule |
|---|---|---|
| Science experiment | subject id | cap headroom, earliest first (hard cap, owner ruling 2026-10-26; stock's curve is not replayed, 12.8), plus the top-up to its own timeline's total (owner ruling 2026-11-04) |
| World-first | body-qualified progress node id | first wins (section 9); a later repeat at a higher price pays the difference (top-up, owner ruling 2026-11-04) |
| World record | node id + threshold index | each threshold once, earliest crossing first (step 4, built); a later crossing at a higher price pays the difference |
| Contract complete / fail / cancel | contract guid, one outcome ever (a re-accept does not reopen it) | first outcome wins (section 10) |
| Contract parameter | contract guid + parameter path | first wins, and only while the walk has the contract open (not completed, failed or cancelled), except a reward stock paid before that end was captured: it stays (8.3). A mod parameter stock may pay again (Contract Configurator `disableOnStateChange = false`) keys on the condition stock checks before paying. |
| Contract accept advance | contract guid + accept | once per accept |
| Orbital survey bonus | body | once per body, earliest first (step 7, built; decompile confirmed stock pays once per body) |
| Continuous producer (Kerbalism background science) | producer + subject + time slice | a slice the committed timeline already holds earns nothing (step 7, built against the row shape; no capture channel yet). A Breaking Ground station needs none of this: stock stops it at its science subject's cap, so it follows the science subject row above |
| Tech node, part, part upgrade, facility level, hire | item name; facility + exact level | purchase state rule (step 6, built) |
| Rollout cost | launch guid | as recorded |
| Vessel recovery | owner recording + launch guid | as recorded |
| Strategy setup | strategy + activation | once per activation; a one-time exchanger is never switched on again (3.14) |
| Strategy conversion leg | its cause row | follows its cause (step 7) |
| Reputation | rides its source row | nominal stored, stock's curve re-run in the walk (section 8) |
| Science lab payout | the lab part's launch flightID | as recorded on one timeline, where the lab's own data bounds it; across a rewind the payouts of one lab are counted once, the larger amount standing (2026-12-30, the count-once rule of item 9). A visit in which a lab paid science is never dropped as "nothing changed" (`SwitchSegmentNoOpClassifier`), so the payout has a saved flight behind it: a rewind holds the lab's ship until that flight's date and gives it back with the lab already emptied. A payout made in a flight the player discarded, or with nothing recording, has none: the rewind restores the lab's data and stock pays it again, which is where counting once takes effect. A payout of a saved flight, and one made before it on the same timeline, counts on every later timeline, so what the lab pays after that flight is new science. So does a saved flight that left the lab aboard without a payout of its own: it gives the lab back as that flight left it |
| Income with no ledger channel | reason + event UT | live-only (item 9): Parsek's own time travel keeps it; mission and mod income is counted once per reason and currency |
| Seeds (`*Initial`) | not events | starting value |

Built (build order step 3). `LedgerEventIdentityRegistry` (`Source/Parsek/GameActions/`) is the one place that names, for every `GameActionType`, the identity key and the rule. A type splits into one entry per source where the sources need different rules: `FundsEarningSource`, `FundsSpendingSource`, `ReputationSource`, `ReputationPenaltySource`, `StrategyConversionSource` on `StrategyScienceDebit`, a milestone's one-shot node against a world record, a lab payout against the orbital survey bonus and live-only income, and a subject's science against a continuous producer's slice. Non-economic rows (crew, destruction, deactivation, scans, recovery evidence) are `NoEconomicEffect`, and the reserved route types are `NoLedgerRow`.
- Each entry says whether the walk enforces its rule today and where, or which step of this section plans it and what the walk does until then. Enforced today: science cap headroom, a world-first's first wins, a world record's thresholds once each, a contract's first outcome, a contract parameter's first wins while the contract is open, the repair state rule, the purchase state rule for tech, parts, upgrades, facility levels and hires (step 6), conversion legs following their cause (item 7), the survey bonus once per body and a producer's slice once (build order step 7), and channel-less income as live-only (item 9). No entry is planned.
- `For(action)` returns a row's entry and `Describe()` gives a one-line text for logs. The registry changes no walk behaviour; later steps wire the modules to it.
- The suite gate `LedgerEventIdentityRegistryTests` enumerates every `GameActionType` and every value of each split source enum, and fails naming any value with no entry. A probe walk checks each enforced deciding rule against the modules.
- The one behaviour change of this step: a contract parameter row the walk reaches after its contract's credited completion is not counted (8.3).

**2. Order is time, then capture order.**
- The walk sorts on (UT, earnings before spendings, `cseq`). `cseq` replaces `Sequence` as the tie key, so two KSC clicks at one frozen UT keep their real order (3.7).
- Every row carries its capture UT as a double.
- A science earning is dated at its capture UT (built; it used to be dated at its recording's end UT, which misordered a transmission against a re-earn after a rewind).
- An older row whose capture UT survives only as a float `StartUT` ties on `cseq`.

**3. Row duplicates collapse on capture identity.** Capture dedup keys on the capture event (its `cseq` and channel), never on economic keys. A 0.1 s window over type and amount could hide a real second event; RELAUNCH-ROLLOUT-DEDUPED-AS-REVERT was one. This step lands before take-back, so a doubled capture is never read as a stock re-payment.

Built (build order step 2). Each site and what it keys on now:
- `LedgerOrchestrator.DeduplicateAgainst` (every recording commit and its preview, the discard re-home, the retired Re-Fly provisional, the recovery XP, crew-close and vessel-recovered writers): a row converted from a captured event (`GameStateEventConverter.ConvertEvent`, transient `HasEventCaptureIdentity`) collapses only onto a row with the same `cseq` and key, at any UT. A row of another capture with the same type, key and 0.1 s window is a second event and stays. Science keeps its own capture id (`ActionId`). The type + UT + key match stays the fallback when either side names no capture: rows from older saves, and rows built without an event (vessel cost, crew assignment, the death penalty, recovery rows).
- `GameStateStore.EventIdentityMatches` (event detail update, retag, remove): two events with one moment, type, key and tag are told apart by `cseq`; a copy taken before the store stamped it keeps the field match.
- Kept as they are, because they cannot hold two events: the recorder's contract and parameter re-fire debounce and the converter's contract bucket (contract guid inside 0.1 s, one outcome per accept, cleared at every scene change, one recording's events), the rollout dedup (launch guid, built by RELAUNCH-ROLLOUT-DEDUPED-AS-REVERT), the recovery funds pairing (the paired event's UT, pool values and tag), the resource-event coalescing (one pool's contiguous moves inside 0.1 s merged, the sum kept), the crew-status bounce (no ledger row). A world record's thresholds folded into one milestone row stay folded: the row names each threshold it holds (step 4), so the replay tells a re-crossing from a new one.

**4. World records pay once per threshold.** Built.
- Game rule (owner ruling 2026-10-26, "pay once per career, earliest crossing wins"): each step of a record (500 m, 2 km, 7 km... for altitude) pays once in a career. If a rewind lets a later flight reach a step again before the committed flight's crossing, the earlier crossing gets the reward and the committed one keeps only its steps that are still new. A flight that sets a record already set that far on the timeline earns nothing for it.
- A record row names the thresholds it crossed and the reward of each one (`MilestoneRecordBand`, 7.8).
- The replay credits each threshold once, earliest crossing first in walk order (`RecordThresholdBook` in `MilestonesModule`). An overlap is a repeat only on rewind evidence (a capture order the walk inverts, or two crossings of one interval), so a career on one timeline walks exactly what stock paid, stock's own re-payments included. A row whose thresholds were all credited earlier earns 0 (`RecordThresholdsAlreadyCredited`); a row with some new thresholds earns only those, in funds, reputation and science.
- The live mirror raises stock's band to the committed count at the clock (7.9).
- Rows written before the field get their positions from the cumulative count per node, in capture order, so the earliest crossing still wins for them too (7.8).

**5. Stock is stopped first and corrected second (owner ruling 2026-10-26: prevention plus take-back).**
- **Prevention.** One add-only live mirror pass generalises `CommittedMilestoneReach`. For every registered kind whose stock state can record "already paid", it sets that state at the clock without paying: subject science, world-first nodes, record bands, contract parameters, scans and purchases. The flight clock cursor fires on any registered kind, so stock does not pay a known identity in the first place.
- **Take-back.** When stock paid live for a row that the replay zeroes or caps for an identity reason, the next update takes the difference back and logs one warning naming the identity.
  - The amount comes from a stock-shadow replay: what stock paid is the captured amount, with reputation run through the curve at the shadow's own reputation and stock's 0 clamp applied.
  - It is taken back only for an identity reason (a duplicate or a cap), never for a floor or a strategy share.
  - It is applied only to rows first captured after the build that ships it.
  - It is never filed as a `StockPoolAdjustment` row, because the ground-truth check counts those separately and would hide it.
  - The player has no window to spend the duplicate first. Nothing can be spent in flight, and updates are held back while a recorder or a pending tree exists. Auto-merge (always on in shipping) commits the tree at scene exit, and the Space Center's scene-entry update runs before a click is possible. A merge dialog locks all input. A payment made at the Space Center is followed by an update one frame later. If a shortfall still appears (auto-merge off, a test setting), it becomes a debt (3.13 part 4; science the same way since step 6).
- Prevention changes the raw data the replay sees: stock pays the remainder (0.69) instead of the full first reading (3). Under the hard cap the credited total is the same.

Built (build order step 5). Game rule for the player: once the clock has passed a moment the timeline already credited (a world-first, a record step, a contract or one of its parameters, science from a subject), stock does not pay it again; and if stock pays it anyway because a rewind made it forget, the next update takes that payment back, so it is earned once. This holds across a save and its reload: the timeline breaks and the take-back era are saved with the ledger, and a loaded save's stock progress matches its own ledger, so loading never makes a world-first pay twice. A career that never rewinds ends exactly as before.
- **Prevention.** `CommittedMilestoneReach.Apply` mirrors every registered kind whose stock state records "already paid" (`IsMirroredRow`): world-first nodes and record bands as before, a subject's committed science at the clock (`CollectCommittedSubjectScienceAtOrBefore`, the walk's own cap rule; `ScienceSubjectPatch` injects the larger of it and the walk's credited total, so stock's diminishing returns count it; the mirror is replaced on every pass and cleared by a patch that is not deferred and by every load), contract parameters (the ones the walk credited, as the full patch completes them; completed without reward on their live Active contract, `KspStatePatcher.MirrorCommittedContractParameters`, sharing the full patch's planner; the contract is not handed to stock's completion path until the next full patch) and resource scans (`MirrorCommittedResourceScans`), and a contract's end (todo CONTRACT-REPAID-IN-FLIGHT-BEFORE-TAKEBACK): an Active stock contract whose counted completion, fail or cancel row is at or before the clock (`CollectCommittedContractOutcomesAtOrBefore`; a deadline fail only when stock recorded it, the witness rule below; never an end before the live contract's own accept date) is filed into stock's finished list by the full patch's own silent path (`KspStatePatcher.MirrorCommittedContractOutcomes`: no `SetState`, so no reward, penalty, message or contract event), so a flight that records past a committed completion after a rewind cannot complete the contract and be paid again. Add-only, inside the replay suppression, skipping a live Re-Fly session's suppressed subtree. `CommittedMilestoneClockCursor` fires when the flight clock passes a row of any of these kinds, and runs one seed pass when the flight scene starts with the clock already past such a row (once stock's contract list has loaded), because the load's deferred patch has no trusted clock. Purchases are not mirrored here: a committed purchase takes effect only in the update that charges it (3.13 part 3), and the flight scene that runs this pass offers no purchase, so the full patch's purchase passes already cover them.
- **When stock forgot.** A time-travel load (Plain rewind, Re-Fly start, Discard Re-fly, stock revert, an unannounced flight quickload; `StockShadowTakeBack.IsTimeTravelLoad`) keeps the in-memory ledger and loads an older stock state. `ParsekScenario.OnLoad` records it as a timeline break: the loaded UT, the capture high water at the load and the timeline the loaded state was saved on (`timelineBreak` values in the `LEDGER` node, additive, no schema bump). Every break starts a timeline: break i starts timeline i + 1, and timeline 0 is the career before any break. The save's own `LEDGER` node says which timeline it was made on: a save written after n breaks is on timeline n (`StockShadowTakeBack.ResolveSavedOnPlusOne`; its breaks must be the first ones the career knows). A plain rewind reads that node from the parsed rewind save before the scene load (`RewindContext.RewindSaveLedger`), because the node its OnLoad gets carries the session's ledger (`RevertInterceptor.SpliceLiveParsekScenarioNode`). A rewind to a save older than an earlier rewind so goes back to that older timeline, not to the one the player just left. A break that names no timeline (an older build's, or a save with no ledger of its own) reads as the timeline before it (todo TIMELINE-BREAK-FORGETS-WHICH-TIMELINE-THE-SAVE-CAME-FROM). The plain rewind's branch returns before the refined classification, so it records its own break (at the loaded game's clock, else the rewind save's); every other kind records it on the refined kind in the in-session branch (`TimelineBreakWiringGateTests` pins both calls and that no other return in OnLoad can skip them). A science row gets its capture number when its recording commits (`CaptureSequence.StampBatchIfMissing`), so for science "captured after the break" means committed after it. The capture counter never issues a number at or below a saved break's high water (`CaptureSequence.MaxBreakHighWater`, read with the ledger rows and the event store at every issue): a revert or a backwards load can delete the rows that held the highest numbers, and a cold load must still number every new row after the break. A repeat is taken back only for the part whose crediting row (its witness) is not in the repeat's past: the witness was captured on an earlier timeline, and going back from the repeat's timeline, from each loaded save to the timeline that save was made on, either never reaches the witness's timeline or passes a save made before the witness's UT (`TimelineBreak.IsOnTimeline`). Without a break nothing is taken back, so a repeat stock pays by its own rule (a mod parameter that pays again, a duplicate event) is kept as before. A contract the walk ended at its deadline is never a witness: stock keeps the contract's own deadline across a rewind, so a reward or penalty it paid past the walk's deadline is a deadline disagreement and is kept as before (a fail stock really recorded is a witness; a fail the walk synthesized at its deadline is not). A record row is the one exception: its evidence is step 4's own (below).
- **Records.** A record threshold is taken back only on the rewind evidence step 4 zeroes it on: a named first payment of an interval an earlier capture already paid as new (`RecordThresholdBook.BlockReason.SecondFirstPayment`, `RowCredit.SecondFirstPayments`). On one timeline stock's band only advances, so a second first payment proves the band was lowered in between, and no break is needed. Never taken back: a re-payment (an `r` entry, or a re-payment folded into its scope's crossing; stock pays those on one timeline), a threshold at or below the pre-ledger seed, a re-payment of a zeroed crossing, a derived row's guess, and an older row zeroed because a later capture crossed earlier (it was paid on its own timeline, and the later capture is the credit). A capture folds every award of an interval into its entry, so an entry can hold re-payments; stock re-pays only at the interval its loop stops on, the row's highest, so the row's award count less its distinct intervals is the folded re-payments and the highest entry is divided by that count plus one (`MilestonesModule.ResolveRecordTakeBack`; a count below the intervals takes nothing back). The witness names each threshold and the capture that paid it first.
- **Era.** Only rows first captured by this build: the first capture number this build issues for a save starts the era (`takeBackFromCseq`, additive), and a row below it, unsequenced, or Parsek-authored is never taken back.
- **Amounts.** The walk modules decide (a whole repeat of a world-first, a contract outcome or a parameter; one payment per second first payment of a record row; the part of a capped science row that forgotten credit covers) and the pool modules compute what stock paid beyond the walk: the captured amount, funds and science with stock's 0 clamp, reputation through stock's curve. Both the clamp and the curve run at stock's own pool when it paid the repeat (`StockShadowStart`): what the pool reference last wrote or read back (`LastWritten`, which already holds every committed row an undeferred write put back after the rewind, and sits at the projected minimum after a measured write), plus the rows stock paid live since that patch (not counted by the reference, stock-applied, captured before the repeat), each at its walk effect plus its own take-back part. A committed row the reference saw unwalked was never paid by stock and adds nothing. With no reference yet, the walk's value. A repeated fail or cancel penalty is given back the same way (a negative take-back). Never for a floor or a strategy share.
- **Applied by the write.** `StockPoolReference.Measure` steps such a row, the first time it sees it, by what stock paid, so the duplicate is no leak and the write (the replay's target) takes it back. One Warn per row names the identity, the row and the witness (`[TakeBack] Took back ...`). Nothing is filed as a `StockPoolAdjustment`. An authoritative patch writes the target anyway and logs the same line. The take-back fires once per row: the reference keeps what it took back (`StockPoolReferenceState.TakenBack`, saved as `takenBack = <id> <amount>` beside the counted rows, additive), and the save keeps every counted row, a taken-back row's included although its walk effect and step are both 0 (a repeat that crossed the clock through a write, counted at 0 and never paid by stock in that timeline, would otherwise read after a load as a payment stock just made, and be taken back from a pool that never held it; todo TAKE-BACK-AFTER-A-SAVE-OF-A-CROSSED-REPEAT). Each pool child is marked `rowsComplete = True`; a reference loaded without the marker (an older build, which dropped such rows) settles, until its first commit, an uncounted row with walk effect 0 at or before its own last patch instead of taking it back (one `[TakeBack] Settled ...` Info; TAKE-BACK-AGAIN-ON-OLD-BUILD-SAVE). When a taken-back row's walk effect rises later (its witness left the effective ledger), a measured patch does not step the rise as a stock payment, so the write credits it once (TAKEN-BACK-REPEAT-RECREDITED). A row it already took back is never taken back again, even if its counted entry is lost (a row leaving the effective ledger and coming back): the patch refuses it with one Warn (`[TakeBack] Refused a second take-back ...`). A load of a save from before the take-back carries neither fact, like the counted rows. A measured patch whose leak is minus its own take-back (the payment it took back was not in the pool) Warns `take-back found no stock payment` (TAKE-BACK-REFIRES-AFTER-EVERY-LOAD). A write whose large drawdown (#402, more than 10% of a pool above 1000) is its own take-back logs one Info line naming the taken-back rows instead of the `suspicious drawdown` Warn, and the commit's earnings reconcile counts a row's take-back amounts (what stock paid on top of the walk's credit) on the emitted side, so a repayment and its take-back read as neither a missing earning channel nor a reconcile dump; a drawdown or mismatch the take-back does not explain still Warns (todo CONTRACT-REPAID-IN-FLIGHT-BEFORE-TAKEBACK).
- **Shortfall.** If the duplicate was spent before the update (auto-merge off only), funds keep the walk's running value below 0 and the floored write leaves it as a debt repaid by later gains (3.13 part 4), with one Warn; reputation has no 0 clamp and is taken in full; science is the same debt as funds since step 6 (one Warn, "later gains repay it first").
- Tests: `StockShadowTakeBackTests`, `CommittedMirrorPreventionTests`, `TimelineBreakWiringGateTests`; the registry entries carry the stock side (`StockMirror`, `TakesBackStockRepeat`) and a gate ties every identity reason the take-back accepts to a take-back entry.

**6. Purchases follow a state rule, and science can go into debt.**
- A purchase is charged when the walk state at its (UT, `cseq`) does not already own the item: the tech researched, the part or upgrade unlocked, the facility at that exact level, the kerbal on the roster.
- A legitimate repeat charges again: rebuilding a level down and upgrading it again, re-hiring after a dismissal, activating a strategy again, accepting a contract again.
- A purchase the walk already owns is shown in the Timeline as not counted. The reservations, the reserved floor and the click gates read the same predicate.
- A hire keeps the price captured with it, even when an earlier new hire changes the roster size its price depended on (owner ruling 2026-10-26).
- A committed tech that the walk can no longer afford is charged into debt like a funds row, instead of staying researched for free (12.6; owner ruling 2026-10-26).

Built (build order step 6). Game rule for the player: after a rewind, a purchase the timeline already made earlier is not charged a second time, and the Timeline greys it with "Not counted: already bought earlier on timeline, so nothing was charged."; a committed tech the career can no longer pay for stays researched and its cost becomes a science debt that later science repays before the pool rises, the same way funds work. A career that never rewinds is charged exactly as before.
- **The state rule.** `PurchaseStateRule` (`Source/Parsek/GameActions/`) names the item a row buys (`TryGetItem`: a tech node, a part, a part upgrade, a facility at its exact level, a kerbal), and `PurchaseOwnershipBook`, fed in walk order (`RecalculationEngine.CompareWalkOrder`), records what the walk owns. A row is not charged (`PurchaseAlreadyOwned`, Effective false, one Info line naming the holder) when the walk already owns its item and the purchase that holds it was captured after this row (`IsCapturedAfter`, both `cseq` above 0): a rewind separated them. A holder captured before the row means stock itself sold the item again in real time, which happens only when the walk cannot see the step that gave it up (a dismissal writes no ledger row; an older save's Rebuild writes none), so the row charges. A row without a capture number is never judged. So in a career that never rewinds nothing is ever owned at a purchase.
- **Facility levels.** The walk holds a facility at one level, with the row that took it to each level since the last Rebuild. Only a Rebuild (a `FacilityUpgrade` row flagged `FacilityDowngrade`) takes a facility down. An ordinary upgrade row to a level at or below the held one is an old timeline's step the walk already has: it is owned when the row that took the walk to that level (or started the run above it) was captured after it, and a Rebuild is owned only at its exact level. An owned row is neither charged nor applied (`FacilitiesModule` skips it through the same book), so the level never dips below one the walk paid for.
- **Legitimate repeats.** A Rebuild ends the holding of the higher level, so raising it again charges, and a committed Rebuild after a rewind re-bought the levels still takes the facility down at its UT. A re-hire after a dismissal charges (stock's `KerbalRoster.SackAvailable` makes the kerbal an applicant again; the dismissal has no row, and the holder was captured before the re-hire). A strategy and a contract keep their own once-per-activation and once-per-accept rules and are not decided here. A hire is charged at the price captured with it.
- **A mod's facility with two levels.** ResearchBodies' Observatory has two, so stock's normalized 1.0 is its level 2 and not 3 (`StockFacilityLevels.LevelCountOf`, read by the upgrade converter, the install baseline and the event text). The facility patch never asks a building for a level above its own highest: stock stops there but fires the upgrade events each time (`FacilityStatePatcher.ResolveFacilityLevelPatch`).
- **A building another mod gave a different number of levels** (CustomBarnKit). Several of its levels share one 1..3 tier, so its upgrade row also carries `levelIndex` and `levelCount` (absent on every other building and in older saves). The patch raises the building to exactly that level when it has `levelCount` levels, so a level bought later on the timeline comes back when the clock reaches it; with any other count, or no keys, the building keeps the level it has, and before the first such row it keeps it too. It is never lowered (a level bought while Parsek was uninstalled can share the tier the ledger has, so no row names it), which also leaves a committed Rebuild of such a building to the live click only. Ownership compares two rows of the same count by the exact level and any other pair by tier, so level 5 of 5 is not taken as already bought with level 4.
- **Sites.** `ScienceModule.ProcessSpending` (tech), `FundsModule.ProcessFundsSpending` (part, part upgrade), `ProcessFacilityUpgrade`, `ProcessKerbalHire`. An owned row is removed from the prepass committed-spendings total and from `TryGetRowDelta`, so the projection, the reserved floor, the click probe and the stock pool reference leave it out; the stock-screen reservation index (`CommittedFutureIndex.Build`) skips the rows `PurchaseStateRule.CollectAlreadyOwned` returns, the same book over the same rows in the same order. An owned facility row is the exception and stays in the index as a holder of the facility's Rebuild until its UT: a Rebuild could turn it back into a level change, while nothing the player does un-owns a tech, part, upgrade or kerbal. Its Upgrade is not held by it (owner ruling 2026-12-06, section 14.4): an ordinary numbered upgrade row is left to this rule, so after a rewind the player may buy the level earlier and the later row is not counted; the index marks such an owned row `OwnedNotCounted`, and the allowed-earlier note and the Timeline hover leave it unnamed ("not counted, not named"). The same ruling leaves a numbered tech, part or part upgrade row to this rule, paid or free: the control is allowed and the later row is not counted (a free later row does not block paying earlier, owner ruling 2026-12-06). Only a row this rule cannot judge (no capture number) still holds its control. A facility repair is not a purchase here; its own rule (`FundsModule.ShouldChargeFacilityRepair`, the building already intact in walk order) gives the same answer for every covering repair, paid or free, and the index marks a repair it would not charge `OwnedNotCounted` too (`CommittedFutureIndex.CollectIntactRepairs`). An owned hire makes nobody when the clock reaches it (`LedgerOrchestrator.ComputeClockCrossing`, `CollectHireRowsNotAppliedByFunds`); an owned tech, part or upgrade is added by the add-only patch passes that already hold it from its earlier owner, so it changes nothing.
- **Science debt.** `ScienceModule.ProcessSpending` charges a tech in full; when the running science cannot cover it the running value goes below 0 (`ResolveDebtShortfall`, one Info line "Spending charged into science debt") and `Affordable` stays true, so the tech patch keeps it researched and the re-lock guard (`ShouldRefuseUnaffordableRelock`) is never armed by a walked row. The write is floored at 0 by `StockPoolReference.ResolveCurrencyWriteTarget` exactly as for funds, the tooltip shows the negative balance the same way, and step 5's science take-back shortfall Warns as the same debt (`KspStatePatcher.NoteScienceTakeBackShortfall`).
- Tests: `PurchaseStateRuleTests` (each kind already owned, the legitimate repeats, the hire price, the index and click probe, a randomized never-rewound career that walks exactly as before), `ScienceDebtTests`, `LedgerEventIdentityRegistryTests` (the purchase entries are enforced and probed).

**7. Conversion legs follow their cause.**
- A strategy conversion leg captured inside stock's currency-modifier query for a known cause row carries that cause's id. The replay scales the leg by the cause's effective share, so a zeroed duplicate takes its cut with it (11.4).
- A leg with no positive evidence of its cause stays as captured and is never taken back, because a mod may pay with a strategy reason (`StrategyOutput`, `StrategyInput`).
- Moving a cause outside a strategy's window after a rewind shifts value between currencies; the player gets the unconverted payout instead. Accepted (owner ruling 2026-10-26).

Built (build order step 7, conversion legs). Game rule for the player: when a strategy converts part of a reward (Patents Licensing, Bail-Out Grant and the other exchangers), the converted part follows the reward. If the replay does not count the reward (a duplicate after a rewind), the conversion is not counted either, and the Timeline greys it with "Not counted: the reward it came from was not counted, so nothing was converted."; if the reward counts only in part (a record's forgotten steps, a capped science result), the conversion counts in the same part; and if stock paid the conversion live after a rewind, the next update takes that payment back with the reward's. A conversion Parsek cannot tie to a reward stays exactly as paid. A strategy's discount or surcharge on a part purchase, a building repair or a contract penalty (Aggressive Negotiations, Leadership Initiative) follows that purchase, repair or penalty the same way: a part the timeline already owns, a building already intact or a contract already ended converts nothing, so a rewind and a repeat never pay the discount twice. A career that never rewinds ends exactly as before.
- **Capture.** `Patches/ConversionCauseScopePatches.cs` open a `ConversionCauseScope` around each stock award that runs the currency-modifier query: `ProgressNode.AwardProgress` (milestones and records, reason `Progression`), `Contract.AwardCompletion` / `PenalizeFailure` / `PenalizeCancellation` (`ContractReward` / `ContractPenalty`), `ContractParameter.AwardCompletion` (keyed contract guid + parameter id), the science subject submit (`ScienceTransmission`, `VesselRecovery`), `ModuleOrbitalSurveyor.CompleteSurvey`, stock's own part and part upgrade charge `Funding.onPartPurchased` / `onUpgradePurchased` (`RnDPartPurchase`, keyed `Part:<name>` / `PartUpgrade:<name>`), a strategy's setup `Strategy.Activate` (`StrategySetup`, keyed by the strategy), a hire `Funding.onCrewHired` (`CrewRecruited`, keyed by the kerbal), a tech node `RDTech.ResearchTech` (`RnDTechResearch`, keyed by the node), and the facility upgrade `SpaceCenterBuilding.UpgradeFacility` (`StructureConstruction`, keyed by the facility id; a Rebuild opens no scope). `GameStateRecorder.ResolveConversionCause` names the innermost scope's award on the query's legs only when the query's reason is one that award pays with and its input is in exactly one currency. The leg carries it as `conversionCause` (`Type|Pool|Key`, additive, no schema bump). Anything else names no cause, with one Verbose line saying why. A facility repair is one stock debit for several building rows, so the door splits its funds legs per building by cost share from the open repair scope, each naming its `FacilityRepair` row. A reputation or science leg stays one row naming the building with the largest share (ordinal id breaks a tie): stock applies the whole delta once through the non-additive granular reputation curve, so a split would walk away from stock's pool. A strategy discount is a leg wherever the funds row is a configured gross amount: contract rewards, advances and penalties, milestones, part and upgrade purchases, repairs, a strategy's setup and a hire (`StrategyConversionCapture.IsNominalChannelFundsReason`), so Aggressive Negotiations' purchase and repair discount and Leadership Initiative's penalty multiplier follow their purchase, repair or penalty, and a free repeat after a rewind (already owned, already intact, already failed) converts nothing. A rollout, a facility upgrade and an exchanger output record the observed net, so they get no funds leg (STRATEGY-DISCOUNT-ON-GROSS-ROWS-UNLEDGERED). For the same reason a kerbal's death, a declined contract and an exchanger's input, whose reputation rows copy what stock applied, get no reputation leg (`IsObservedReputationReason`).
- **Replay.** The walk runs once. When some caused leg exists, `ConversionLegBinding.Decide` binds each one to its cause row (the same type and key within 1 s, nearest by capture number; a world record falls back to its recording's latest row at or before the leg, because thresholds fold into one row; a tie or no row binds nothing and the leg stays as captured) and reads the cause's share: 0 when the walk did not count it, credited over captured for a partly credited record or a capped science row, else 1. Only when some leg moves does `RecalculationEngine.RunWalk` walk again with the legs scaled (`GameAction.ConversionShare`, derived and reset each walk); a share-0 leg is not counted (`ConversionCauseNotCounted`). So a career with no moving leg is one walk, exactly as before.
- **Take-back.** Only the part of a leg whose cause was taken back for an identity reason (step 5): the cause's take-back over its captured amount, capped at what the walk left out of the leg, in the leg's own currency. A strategy share or a floor is never taken back. Same era, witness and `[TakeBack]` Warn as step 5, the witness naming the conversion.
- **Known limit.** A leg the stock pool reference already stepped before its cause row reached the ledger is not taken back later. Updates are held while a recorder or a pending tree exists, so a flight's cause and its legs reach the ledger together.
- Tests: `ConversionLegFollowsCauseTests` (cause text and scope, binding, shares, the rewind take-back in both currencies, a randomized never-rewound career that walks exactly as before, and a discounted purchase, repair and penalty repeated after a rewind paying the discount once).
- **A mod's correction of a science award** (`GameAction.AwardCorrection`, additive key `awardCorrection`; DMagic Orbital Science replaces what stock paid for recovered asteroid science with its own figure). A hook around the mod's handler opens a correction scope (`ConversionCauseScope.OpenScienceCorrection`), so the science the mod adds or removes is a leg of that award: same flight as the award (`RecoveryDispatchScope.ResolveAwardOwnerRecordingId`), same share, gone with it after a Re-Fly. The recorder files it from the currency query and drops its ScienceChanged event, which would clear the award's own capture; no reconcile counts it against an event.

**8. Contract twins stay out of the offer pool.**
- After a rewind, stock can offer the same goal again under a new guid.
- A contract the committed future accepts stays out of the offer pool, which also covers a contract the clock accepts on its own (`AutoAccept`).
- Once-ever goals are never keyed on contract type and target alone, because that would zero repeatable contracts: part tests, tourism, rescues, Contract Configurator `maxCompletions > 1`.

Built (build order step 7; the guid-seeded types by owner ruling 2026-10-27, "check both IDs and the other identifiers"). Game rule for the player: after a rewind, Mission Control no longer offers a second copy of a contract the committed timeline accepts later when stock itself would never offer that goal twice: a part test (tested once per part, or once per body and situation), a science collection, an exploration contract ("Explore the Mun", any shared progress milestone), a pioneering plant flag (a body no crew has landed on yet) or a comet sample of the same comet. The same holds for the first Station Science contract for an experiment and planet, the one that pays that mod's first-time bonus. Stock does not accept one on its own either. Once the committed accept is past, the same goal can be offered again exactly as stock would offer it. Repeatable contracts (tourism, rescue, satellite, station, base, ISRU, asteroid, survey, construction, repair, grand tour, a commercial plant flag, a part test that repeats) are offered as before. A career that never rewinds is offered exactly as before.
- **Identity.** Two, and a match on either makes a twin (owner ruling 2026-10-27). First, stock's own uniqueness id, `Contract.ContractID` (a hash of the contract type and its and its parameters' hash strings), which `ContractSystem.GenerateContract` already refuses a new offer on while a contract with it is offered or active (decompiled KSP 1.12.5). The accept captures it (`cid=` in the ContractAccepted detail, additive key `stockContractId` on the row, `CommittedFutureEntry.StockContractId`). Second, the goal key (`ContractGoalKey`), only for a type whose id is seeded by the guid but whose goal stock offers once per career (see Scope). The accept captures it from its saved contract node (`goal=` in the detail, additive key `contractGoal` on the row, written only when set, `CommittedFutureEntry.GoalKey`); the doors read a candidate's key through its public members (`ContractGoalKeyReader`), and only when a committed future accept of the same type carries one. A key is `Type:token[,token]`; two keys match when the type is the same and they share a token. A twin is a contract of another guid that matches either identity while the committed accept is still ahead of the clock (`ContractTwinRule.FindTwinHolder`, over the shared committed-future index; the stock id names the match when both do). The rule adds the committed future to stock's own refusals and never keys on type and target alone, so a repeatable goal repeats where stock lets it. An accept row with neither identity captured (an older save) is never a holder. The rule only blocks or withdraws offers; it never zeroes a ledger row.
- **Scope.** `Contract.SetupID` hashes the type name, the contract's `GetHashString()` and each top-level parameter's type and `HashString`, after `Contract.Generate` has set a fresh `contractGuid`. The id names the goal only where every one of those is goal-level: `PartTest` with `ONCEPERPART` or `BODYANDSITUATION` repeatability and `CollectScience` (plus the Breaking Ground `CollectDeployedScience`, `CollectROCScienceArm` and `CollectROCScienceRetrieval`, which hash subject id and body). Most stock types hash `SystemUtilities.SuperSeed(this)` (guid + mission seed): `ARMContract`, `BaseContract`, `ISRUContract`, `SatelliteContract`, `StationContract`, `SurveyContract`, `TourismContract`, `CometSampleContract`, `GrandTour`, `PlantFlag`, `RecoverAsset`, `VesselRepairContract`, `OrbitalConstructionContract`, `RoverConstructionContract`; `ExplorationContract`'s `ProgressTrackingParameter` hashes `SuperSeed(Root)` plus its id; a `PartTest` with `ALWAYS` adds a seeded unique id. Those copies carry a fresh id. Per type, from each template's `Generate` / `MeetRequirements` (decompiled KSP 1.12.5, dumps in `logs/decompile/contract-id/`), a goal key is given only where stock offers one goal at most once per career:
  - `ExplorationContract`: key = its `ProgressTrackingParameter` milestones, one token `TYPE@body` each (`targetType`, `targetBody` as stock saves them). Seeds come only from incomplete progress nodes (`GetSeedMilestones` reads `progressTree.*.IsComplete`), `MeetRequirements` ends an Offered contract once any of its milestones is complete, and `AllowableContracts` caps how many are current (one outside the tutorial chain, whose seeds also skip milestones a current one holds). A milestone is paid once per career, so one shared milestone is a twin; a later copy can draw another subset of the same body's themed milestones, which is why the match is a shared token, not equal sets.
  - `PlantFlag` at Significant prestige: key = the target body. Generated only for a body reached with no manned landing (`GetBodiesProgress(LANDING, progressComplete: false, MANNED)`), at most one current per body (`AnyCurrentContracts(TargetBody)`), and completing it lands a crew there, so it is never offered at that prestige again. The Trivial plant flag picks bodies with a manned landing and drops one only while a crew is there and a flag is planted, so it is offered again: no key.
  - `CometSampleContract`: key = the comet's persistent id. Refused while a current OR a completed comet sample names that comet (`GetCurrentContracts` / `GetCompletedContracts`) or its subject has science. The comet type as a whole repeats (another comet), the same comet does not.
  - No key, repeatable: `GrandTour` (tours bodies whose flyby or landing is already complete, rarity-gated, no current or completed check), `TourismContract`, `RecoverAsset`, `SatelliteContract` (two current per body), `StationContract`, `BaseContract`, `ISRUContract`, `ARMContract` (current-only checks), `SurveyContract`, `OrbitalConstructionContract`, `RoverConstructionContract`, `VesselRepairContract` and `PartTest` with `ALWAYS`.
  - No key, the id already names the goal: `PartTest` `ONCEPERPART` / `BODYANDSITUATION`, `CollectScience` and the three Breaking Ground science contracts.
  - `StnSciContract` (the Station Science mod, read from its source, 2.6.2.1; built 2026-12-28): key = the experiment part and the body, only on the pair's first contract, which pays 30 times the funds. The mod calls it first while no completed contract of the pair is in `ContractsFinished` and refuses a second while one is offered or active, so that offer is paid once per career; its `ContractID` is random (`GetHashCode` in the parameters' hash strings). Any later contract of the pair is a repeat: no key, on the committed side and on the offered one.
  - No key: Contract Configurator contracts (`ConfiguredContract`) and any other type, so a mod's repeat is never blocked by its goal. A contract pack's own limits hold instead (below).
- **Doors.** A postfix on `ContractSystem.GenerateContract(int, ContractPrestige, Type)` fails a twin and returns null, as stock does a duplicate, so the offer loop tries the next seed; that also covers stock's `AutoAccept`, which accepts only what the loop returns. `ContractAcceptPatch` withdraws an auto-accept twin from any other generator. The contract patch withdraws an Offered twin left from before the committed accept was known (`KspStatePatcher.WithdrawOfferedContractTwins`, stock's own `Contract.Withdraw`). A player's Accept is never refused for a twin, because no twin stays in Mission Control. Each door logs one Info line naming both contracts and the identity that matched (`matched=stockId` or `matched=goal(<holder key>)`; the generation door rate-limited per holder, since one offer pass can refuse the same twin once per seed). The withdrawal judges against the patch's real clock (the walk's cutoff, else the committed-row clock) and withdraws nothing without one.
- **Contract packs** (Contract Configurator; built 2026-12-28, todo STRATEGIA-SUPPORT, owner go "Full support, contract packs first"). Game rule for the player: after a rewind, a contract the committed timeline accepts later already takes its place in its pack's own limits. A pack that allows one contract of a kind at a time does not offer another copy, or start one on its own, that would still be open when the committed one is accepted; a contract the pack allows once per career is not offered again; a value the pack uses once (one planet each) is not used again, and one it uses once at a time is not used while the committed contract with it is open. A copy that was on offer at the rewind point leaves Mission Control. What the pack itself would allow beside the committed contracts is offered as before, a repeatable contract included, and a career that never rewinds is offered exactly as before.
  - The limits are the pack's: `maxSimultaneous` (counted as the most open at one moment, from now until the judged contract's own deadline, as for a Mission Control slot in section 8.2; a committed contract counts from its accept until the row or the deadline that ends it) and `maxCompletions` (completed, open and committed ones together), each for the contract type and for each of its groups, and the values the pack marks unique: once per career (`CONTRACT_ALL`, `GROUP_ALL`), or among contracts open together (`CONTRACT_ACTIVE`, `GROUP_ACTIVE`, judged by overlap in time like `maxSimultaneous`). Only a limit that covers a committed accept is judged, after the pack allowed the contract; nothing the pack refused is ever allowed (`ContractPackRule`, `ContractPackLive`).
  - While a flight records, the contract patch waits, so an accept the clock has just passed is not in the game yet. It counts too: a pack accepts some contracts on its own in flight. A contract the game has held since the last patch or load is not waiting, also when stock dropped it from both lists (its requirements no longer hold).
  - The pack keeps its offers in its own list (`ContractPreLoader.contracts`) and its counts of completed contracts in caches it clears at a scene change. The contract patch takes the offered copy of a contract the timeline has accepted off that list (without withdrawing it, which would undo what the accepted one did), makes the pack count again (once stock has filed a contract that completed a moment ago, so a once-only contract is never offered again in between), and withdraws the offers the limits refuse, one at a time, with a real clock only (`KspStatePatcher.SettleContractPack`).
- Tests: `ContractPackRuleTests` and lane CCR-1 (contract packs); `ContractTwinRuleTests`, `ContractTwinGoalKeyTests` (goal keys per type including the types with none, a goal twin with another ContractID, a repeatable type never caught, no future or a past accept blocks nothing, the same guid, the withdrawal's real-clock guard).

**The orbital survey bonus and continuous producers (build order step 7).**

Built. Game rule for the player: after a rewind, surveying a body the timeline already surveyed earns no second bonus; the survey earlier on the timeline keeps it, and if stock pays again anyway the next update takes it back. The Timeline greys the repeat with "Not counted: this body was already surveyed earlier on timeline, so no bonus was paid.". A mod producer that pays science for a span of time earns nothing again for time the timeline already counted for the same experiment ("Not counted: this time was already counted for the same experiment, so no science was paid."), and a slice counted in part earns the rest. A career that never rewinds earns exactly as before.
- **Stock pays the survey once per body** (decompile, `logs/decompile/survey-bonus/FINDINGS.txt`): `CompleteSurvey` pays `SciBonus * RecoveryValue` unconditionally, but `PerformSurvey` is active only while `ResourceMap.IsPlanetScanned(body)` is false, and the scanned state is saved, so a rewind to before the survey forgets it. The only repeat on one timeline is a race (a second survey transmitted before the first completes).
- **Survey rule** (`ScienceModule.ProcessLabEarning`, a per-body holder in walk order): a later survey row of a body is not counted (`SurveyBodyAlreadyCredited`) only when a rewind separated it from the holder: the holder captured after it (both capture numbers known), or the holder's scan forgotten across a timeline break, in which case the whole repeat is taken back (step 5). The race is kept as stock paid it. Prevention is the resource-scan mirror: the same survey's `ResourceScanUnlocked` row unlocks the body at the clock, which turns `PerformSurvey` off. Its conversion legs follow it (item 7).
- **Producer rule** (`ProducerSliceBook`, read by `ScienceModule.ProcessEarning` before the subject cap): a `ScienceEarning` row with `producerId`, `sliceStartUT` and `sliceEndUT` (additive keys, no schema bump) earns its science times the share of its slice no earlier credited slice of the same producer and subject holds, counting only holders a rewind separated from it (captured after it, or forgotten across a break). Fully held: not counted (`ProducerSliceAlreadyCredited`). The forgotten part is taken back. Mod-only: no capture channel writes these rows yet, so the rule is built against the row shape and unit-tested only.
- Registry: `ScienceLabEarning/survey` enforced `OncePerBody` with the scan mirror; `ScienceEarning` splits into `subject` (`CapHeadroom`) and `continuous` (`OncePerSlice`). Tests: `OncePerBodyAndSliceTests` (each rule with a randomized never-rewound career that ends exactly as before).

**9. Income with no ledger channel is live-only (owner ruling 2026-10-26): Parsek's own time travel keeps it, and mission and mod income is counted once (owner rulings 2026-12-11).**
- An earning stock applied for a reason no channel converts (a mod reward, cheat funds) is filed as an untagged row at its own event UT with its reason.
- A rewind to before it dropped it (the 2026-10-26 rule): a mod whose state rolled back with the save paid it again once, a mod whose state did not roll back lost it. Replaced by the two amendments below.
- Amended by owner ruling 2026-12-11 (todo CHEAT-REAPPLY-ON-TIMELINE-TRAVEL): a debug-menu cheat (reason `Cheating`) is not dropped by Parsek's own time travel. A Rewind to Launch, Warp to game start or Warp back, a Re-Fly start and a Discard Re-fly keep it, and the walk re-applies it when the clock reaches it. Loading a save made before it (a quickload or the Load Game menu, a cold load of the save's own ledger) and a stock revert of the flight it was made in still undo it; both go by when it was made, never by its UT, so a cheat a rewind kept stays through a later revert to a launch dated before it and through a load of a save written after the rewind (review of 9e5c19a4e7).
- Amended by owner ruling 2026-12-11 21:22Z, "keep it, count it once" (todo MOD-INCOME-KEEP-COUNT-ONCE), replacing ruling Q4's drop: mission and mod income (any other reason) is kept and re-applied by the same loads and dropped by the same loads, judged the same way. Because a mod whose state rolled back may pay the same thing again on the new timeline, the walk counts it once: under one reason and one currency it credits the larger of what each timeline earned, never the sum and never a debt (`LiveOnlyIncome.DecideAbsorb`, below). Plain keeping (both payments counted) is ruled out.
- Pool differences an older save brings stay `StockPoolAdjustment` rows (3.13).

Built (build order step 7). Game rule for the player: money stock adds under a reason Parsek has no channel for (the Alt+F12 cheat menu's buttons, a Making History mission reward, a mod's own reason) counts from the moment it was earned instead of from the next update. A Rewind, Warp back, Re-Fly start or Discard Re-fly to before that moment keeps it and applies it again when the clock reaches it; only loading a save made before it (a quickload, the Load Game menu) or a stock revert of the flight it was earned in removes it. Mission and mod income is counted once (owner ruling 2026-12-11): if the mod pays the same reason again after the rewind, the career holds the larger of the two payments, never both. Paid 800 before the rewind and 500 after it: 800. Paid 800 before and 1000 after: 1000. Money Parsek's own pool writes move is unchanged. A cheat counts both ways (owner ruling 2026-12-07): every change the cheat menu or the debug console makes to funds, science or reputation, up or down, is a row at that moment, as is a contract completed from the debug menu and a kerbal the debug menu makes. A cheat is part of the player's timeline (owner ruling 2026-12-11): a Rewind, Warp back, Re-Fly start or Discard Re-fly to before it keeps it and applies it again when the clock reaches it, and only loading a save made before it (a quickload, the Load Game menu) or a stock revert of the flight it was made in undoes it. A cheat that took money or science away stops at 0 when it is applied again and holds nothing back in advance (ruling Q3, as reputation's).
- `LiveOnlyIncome` is filed by the recorder's currency-modified door: a positive input under a reason that carries no converted channel's bit becomes one untagged, stock-applied row per currency at the event UT, naming the reason (`incomeReason`, additive key): `FundsEarning` / `Other`, a nominal `ReputationEarning` / `Other` (the walk runs stock's curve) or an uncapped, subject-less `ScienceLabEarning` (registry variant `income`). The row is the gross input; a strategy's diversion of it is its own conversion leg.
- `None` is not income: it is the reason Parsek's patcher and other mods' pool corrections use. A reason with a converted channel's bit is never income either, even from a mod, because the ledger cannot tell it from stock's payment.
- A time-travel load (`StockShadowTakeBack.IsTimeTravelLoad`) drops every such row dated after the loaded UT (`LiveOnlyIncome.DropAfterTimeTravelLoad` over the pure `ShouldDropOnLoad(row, kind, loadedUT, flown)`, one Info line) and the stock pool reference forgets them, so no update re-adopts them as an adjustment. A cheat row (`LiveOnlyIncome.IsCheatRow`: reason `Cheating`, read from the row's reason, never its type, so a debug completion and its strategy legs move together) and a mission or mod income row (`LiveOnlyIncome.IsModIncomeRow`: any other reason; `IsKeptModIncome`, the same rule as `IsKeptCheat`) are kept on Parsek's own time travel (`IsTimelineTravelLoad`: `PlainRewind`, `ReFlyStart`, `DiscardReFly`) and named in one Info line each (`kept N cheat row(s) after it, re-applied when the clock reaches them: Type@UT, ...`; `kept N mission or mod income row(s) after it, re-applied when the clock reaches them and counted once against a repeat of the same reason: Type reason=R funds=A@UT id=I, ...`); the loaded save's pool reference never counted it, so the patch that reaches it applies it through the write, once. A stock revert and a backwards in-session load (`QuickloadFlight`) keep a cheat or income row the loaded state already held and drop one made after it was saved (`LiveOnlyIncome.IsKeptCheat` / `IsHeldByLoadedState` over the ids `ParsekScenario.ResolveRowsHeldByLoadedState` gives: the revert target's flight-entry rows, the set the revert prune keeps (3.13, O2), or the loaded save's own `GAME_STATE/LEDGER`); with no held set the UT decides. The policy table names the cells (`LoadReconcilePolicy`, category `LiveOnlyLedgerRows`). The plain rewind's own branch and the in-session branch each drop right after recording their timeline break; a Re-Fly start drops a second time right after `RewindInvoker.ConsumePostLoad` restores the pre-invoke reconciliation bundle (`LiveOnlyIncome.DropAfterReFlyBundleRestore`, at the loaded quicksave's clock), because that capture still holds the income earned after the rewind point. The failed-load rollback restores the same bundle only when the load never happened, so the rows stand. A cheat is not filed by this door (it files nothing for `Cheating`): `LiveOnlyIncome.CaptureCheatChange` files it from the currency's changed event at the amount stock applied (`BuildCheatChangeRow`), so a menu button, a loss and a value set directly (`Funding.SetFunds`, `ResearchAndDevelopment.SetScience`, `Reputation.SetReputation`, as the debug console does, which fires no query) are each one row: a gain as above (reputation as `ReputationEarning` / `LiveOnly`, post-curve), a loss as `FundsSpending` / `LiveOnly`, a node-less `ScienceSpending` or a `ReputationPenalty` / `LiveOnly`. A live-only funds loss is always affordable. A live-only funds or science loss is no cost row (`FundsModule.IsLiveOnlyFundsLoss`, `ScienceModule.IsLiveOnlyScienceLoss`): it is floor-limited, never stopped at a reserved floor, stopped at 0 by stock's zero clamp (a float rounding past the walk's balance included), and left out of the projected availability, so nothing is reserved for it ahead of its UT (owner ruling Q3 2026-12-11). A debug completion's strategy legs carry `Cheating` too but are not such losses: they stay ordinary cost rows, reserved like any committed cost and netted against the completion's reward at the same UT. A contract completed from the debug menu (`Patches/ContractDebugCompletePatch.cs`) is a cheat scope: its rewards file the same way, and it is refused for a contract whose result the timeline already holds. Design `docs/dev/design-cheat-menu-compatibility.md`.
- **Count it once** (`GameActions/LiveOnlyIncome.Absorb.cs`, run by `RecalculationEngine.RunWalkPass` after the pre-pass sort, before the modules). Timelines: every `TimelineBreak` starts one. A row belongs to the timeline it was captured on (the number of breaks with `CaptureHighWater` below its `CaptureSequence`) and to every later timeline whose way back, from each loaded save to the timeline that save was made on (step 5, `TimelineBreak.IsOnTimeline`), reaches that timeline with every save on the way made at or after the moment it was earned (`LedgerHeldWindow.CaptureMomentUT`): history both sides share, where a row earned after a break's UT is that break's abandoned future. The mission and mod gains (`FundsEarning`, `ScienceLabEarning`, nominal `ReputationEarning`; never a cheat, never a loss) are grouped by reason and currency and walked in walk order with one running total per timeline: a row credits the rise of the largest total and the rest is absorbed (`GameAction.LiveOnlyAbsorbed`, derived, never saved, left out by `FundsModule.CreditedFundsEarning`, `ScienceModule.ProcessLabEarning` and `ReputationModule.ProcessRepEarning`, reputation before the curve). So at every UT the pool holds the most any one timeline earned by then: a repeat after the kept row credits only its excess (kept 800, repeat 1000: 200; repeat 500: 0), a repeat before it credits first and the kept row then only what it adds (repeat 500 at an earlier UT, kept 800: 500 then 300), three timelines give their largest. A row stock paid on the current timeline (inside the take-back era, not Parsek-authored) has its absorbed part taken back by the next update (step 5, `TakeBackFunds` / `Science` / `Rep`, witness `the <reason> <currency> income another timeline earned`); a kept row of an abandoned future was never paid on this timeline, so the write simply applies less. One Info line per decision (`Counted once: reason= currency= row= ut= role=new|kept timeline= amount= ownTimelineTotal= otherTimelineTotal= credited= absorbed= takeBack=`, rate-limited per row and credit). Pure over the rows, their capture numbers and the breaks, all saved with the ledger: a re-walk and a reload decide the same, and no format changes. A career with no break is untouched. Accepted: the group has no horizon, so an unrelated later payment of the same reason and currency also fills the gap up to the old timeline's total and credits only what goes past it (todo MOD-INCOME-KEEP-COUNT-ONCE).
- **Money of a supported mod** (todo RESEARCHBODIES-SUPPORT). A mod that pays and charges under a stock reason that says nothing about it (ResearchBodies: science under `None`, research bills under `Progression`) is named by a scope: a Harmony prefix opens `ModMoneyScope` around the mod's own method, and the currency door files every funds or science input inside it, up or down, under `<mod>: <what for>` (`ResearchBodies: Duna`; `LiveOnlyIncome.CaptureModQuery`). The changed event is not emitted for it, so nothing that pairs on `Progression` meets it. Player rule: what a mod pays for a planet, and what its research costs, is counted once across a rewind, like mission and mod income. Income follows the rule above. A cost (`LiveOnlyIncome.IsModCostRow`) is a group of its own under the same rule: the walk charges the most any one timeline had paid by then, and stock's repeat of a charge is given back (a negative take-back). It is a cost the player chose, so it is a cost row like a stock purchase: kept back from spending ahead of its date and never forgiven at 0, unlike a cheat's loss. A refund (the mod's own "stop this plan", reason suffix ` (refund)`) is counted once against refunds alone: it is paid in full unless another timeline already got the refund of that plan, also when the ledger holds no bills for it (the mod refunds research a fly-by gave for free). A refund starts the cost group again at 0, so a plan started after it is a new cost with a refund of its own. Kerbal Konstructs is the second mod (2026-12-28): opening and closing a launch site under `Kerbal Konstructs: <site>`, charged by the mod under stock's `Cheating` (only a scope opened with `takesCheatReason` takes that reason), and its extra payment for a ship recovered near an open site under `Kerbal Konstructs: recovery of <ship>`, one group per ship (the reason carries the root part's `flightID`, which `ModMoneyScope.DisplayReason` leaves out on screen; the ship's own id would not do, a ship that splits off again in a Re-Fly gets a new one). KRASH is another (2026-12-28, todo KRASH-PRACTICE-JOINS-THE-TIMELINE): the price of a practice flight under `KRASH: practice flight`, one group per practice, so two practices that cost the same are two costs; everything else in a practice is off the timeline (`docs/dev/design-teleport-test-mode.md` section 14). A building of a mod is a building like stock's: its collapse and repair are rows, named by the mod (`AddedBuildings`). Tests: `ModMoneyTests`, `ResearchBodiesPatchTests`, `KerbalKonstructsTests`, `KrashPracticeTests`.
- **Money a mod pays for what a ship earned** (todo USI-KONSTRUCTION-AND-MKS, 2026-12-30). Player rule: what an MKS colony, a WOLF transport or a Wild Blue laboratory was paid is counted once across a rewind, and what it earns after a saved flight is new. The row names the ship by the launch id of one of its parts (`payerPart`, additive key), and a saved flight that ended with that part holds the payment on every later timeline, as for a science lab: the ship comes back as that flight left it. MKS pays all colonies of a planet in one sum; the scope then names each colony with what it is owed (`ModMoneyScope.Payer`), and each gets a row at its share of what stock moved, so a second colony's money is never taken for a repeat of the first's. MKS also keeps its debts by the vessel's id. A ship Parsek puts back has a new id, so the debt of the rewind save stays under the old one and is paid beside the new earnings. A row therefore says by when its money was earned (`earnedUT`, additive key): what a timeline is paid that was earned by the time of a payment it holds from another timeline is part of that payment, in whichever order the two come and also when both are held. Two payments of one timeline, or one from before the rewind date and one from after it, are never taken for the same money. WOLF surveys a biome and gives it a depot once, so those are counted by biome. A saved flight holds a payment only on the timelines where it gave its ship back: those with its end in their past, and those a rewind to before its end leads to (science labs too). Tests: `UsiColonyTests`, `ColonyPaymentHistoryTests` (random histories).
- **Strategia's direct payments** (todo STRATEGIA-SUPPORT, part 2). Player rule: what a strategy pays or takes for one thing is counted once across a rewind, and the larger amount stands; the same strategy paying for another thing is another payment. Its effects pay under `TransactionReasons.Strategies`, three stock channels in one value, so each paying method gets a money scope (`Patches/StrategiaPatches.cs`, for the original and for ReStrategia). The reason is the strategy without its level (an upgrade does not make a payment new) and, not shown to the player, what it was for: the ship that reached orbit, the biome or planet of a first science result, the science subject, the kerbal who came home and the launch he came home from, the building that fell. Free Ice Cream's months have no subject: each timeline's months add up and the larger total stands; what it takes back when it ends is a loss of its own under the same rule. Reputation inside a scope is filed from the changed event at the amount stock applied, a strategy's share included (`LiveOnlyIncome.CaptureModReputation`), because `Reputation.addReputation_discrete` runs no currency query; such a row is never curved again, its take-back neither, and no reputation leg is written beside it. Tests: `StrategiaPatchTests`, `ModMoneyTests`.
- **Mods that pay on a calendar of their own** (todo CALENDAR-MODS-MONEY). State Funding, Bureaucracy and Mission Controller 3 keep their dates in the save, so after a rewind they pay the same period again. Player rule: each budget period is a payment of its own; what the mod pays for one period is counted once across a rewind, and the larger amount stands. A cost is the same: a training fee, a refused hire, a penalty for a lost kerbal or the fee for a lost stage is taken once, at the larger amount. Money earned on the timeline is never made less by flying the period again. The mods book under `None` or under a reason of a stock channel, so each paying method gets a money scope from one table (`PayingMods.Methods`, `Patches/PayingModPatches.cs`): the mod, the kind of money and, not shown to the player, its subject (the period's number or due time, the kerbal, the science subject, the contract). A further mod of this kind is a row in the table. A strategy that takes a share of such a payment (Bureaucracy's budget comes under stock's contract reasons) changes the payment's own rows, for every mod with a money scope: they hold what stock moved, the science or funds the strategy made included, so the share is counted once with the payment and no conversion leg is written beside it (`LiveOnlyIncome.NetOfStrategies`). Money that is no payment is not filed: Bureaucracy tries its coming budget out on the real funds at every load, and its first budget takes the starting funds and pays them back. A cost beyond what the player had is filed at what was paid (`LiveOnlyIncome.CapFundsCost`). Money these mods paid before this rule stays a pool adjustment without a name; it is never matched to a named row, so an old period flown again after an update can count twice, as it did before. Mission Controller pays for a dropped stage as a vessel recovery, so the payment stays in that channel and the stage's recording ends recovered (`ParsekScenario.OnStageRecoveredByMod`); only its costs are named. Tests: `PayingModTests`; lane FMP-1.
- **Reputation for a recovered crew** (todo STRATEGIA-SUPPORT). Stock pays `GameVariables.reputationKerbalRecovery` for every kerbal aboard a recovered ship (`Reputation.onvesselRecoveryProcessing`, decompiled). The stock game sets it to 0, but a mod's CustomBarnKit settings can raise it (Strategia: 2.5). Player rule: it is an income at its own date, "Income (Crew recovered)", kept across a rewind and a Re-Fly, and one kerbal's return from one launch counts once, whatever ship brings him back. A kerbal the first try lost, and the same kerbal's next flight, are paid. The money scope is named after the kerbal and his seat's `Part.missionID` (`CrewRecoveryScope`, `Patches/CrewRecoveryPatches.cs`): a ship's id changes when a split after the rewind point is flown again. Media Circus' payment for a kerbal coming home has the same subject. With an amount of 0 nothing opens. Tests: `ModMoneyTests.CrewRecovered_*`.
- Tests: `LiveOnlyIncomeTests` (reasons, row shapes, the drop, a never-rewound career that ends at the pool the adjustment path gave), `CheatReapplyOnTimelineTravelTests` (every load kind x every live-only row kind, the walk, the pool reference, the kept debug completion, the zero floor), `ModIncomeKeepCountOnceTests` (every load kind x a mission or mod row, revert and F9 after a rewind, the count-once cases, the pool end to end, re-walk and reload).

**10. A Re-Fly seal reads credit, not presence.** A gain row seals a slot when the replay counts it, even at zero value, so a first-reached milestone with no award still seals (rewind design section 2.12). A duplicate the replay does not count does not seal, so prevention and take-back give the same slot state for the same play (owner ruling 2026-10-26). A not-counted row stays out of the seal only when its identity has a counted holder row the timeline keeps AND stock's payment of it was prevented or is taken back; any other not-counted row seals, because a payment stock kept stays as a `StockPoolAdjustment` that sits in no retire set, and a re-fly could earn it again.

Built (build order step 8). Game rule for the player: a crashed flight is still offered for Re-Fly when everything it gained after its separation was something the timeline had already credited (a world-first or record step already reached, a contract already completed, a part already bought, science from a subject already at its cap); a flight that earned anything the timeline counts, even a first milestone that paid nothing, is sealed as before. A career that never rewinds is unaffected: on one timeline every gain the replay walks is counted.
- **The predicate.** `ReplayCredit.NotCountedLabel` reads a row as a walk has just left it. A row stays out of the seal when both hold:
  - Holder: `Effective` is false with a reason that names a counted holder row (`ReplayCredit.IsNotCountedReason`: already completed, already resolved, outcome after end, milestone already achieved, parameter after completion, record thresholds already credited, purchase already owned, a conversion leg whose cause was not counted: it is taken back exactly when its cause is, so its cause is out of the seal too or seals the slot itself; a survey of a body already surveyed; a producer slice already credited), or a science earning with a positive award whose subject cap left it nothing (only when a science module took part in the walk; the holder is the earlier credit of the subject). `ContractDeadlinePassed` has no holder (the walk's deadline is synthesized, and stock keeps the reward it paid past it, which is never taken back), nor does `FacilityAlreadyIntact`; both seal. A reason added later seals until it is reviewed (gate `ReFlySealCreditTests.EveryNotCountedReason_IsReviewed`, which pins each reason's verdict).
  - Settled payment (`ReplayCredit.IsStockPaymentSettled`): the row carries no captured amount (stock was prevented and paid nothing), or the walk takes its payment back (`GameAction.HasTakeBack`, step 5), or it is a purchase already owned (what stock kept of it is a charge, the player's loss, never a credit a re-fly could collect twice). A paid repeat with no take-back seals: below the take-back era, with no timeline break between it and its holder, or the same-tick explicit resolution (a completion the pre-pass zeroes because a failure at the same UT resolved the contract; it has no witness, so nothing takes it back).
  - An `Effective` false with no reviewed reason, a partly capped science row and a zero-value first credit all count. A paid repeat captured before its holder (no take-back) seals: the safe side.
- **Which walk.** Never the flags some earlier walk left on the shared rows: a cutoff walk, a probe, or a walk of a list that held an attempt's earlier copy can leave a stale `Effective = false` on a row that holds a real counted gain. `SupersedeCommit.ResolveReplayNotCounted` runs its own full walk (no cutoff) of the ELS on clones (`RecalculationEngine.WalkBalancesOnClones`, which now reports `NotCountedByActionId`), plus the rows a commit is about to file when the gate reads them (Site A's pending rows, the merge preview's attempt rows). The ELS-only walk is cached with the gate's own cache, cleared on every ledger, store, supersede and tombstone version bump; so is the walk with a tree commit's pending rows (one walk for every gate read inside the scope, which `CommitTree` opens once per promoted slot, cleared when the scope opens or closes); any other walk with extra rows is not cached. Two rows sharing one ActionId (older saves) keep the id sealing when either copy seals. A retire set holding only loss rows runs no walk. A walk that throws, or no walk modules, leaves every non-loss row sealing (the presence rule).
- **Sites.** `SupersedeCommit.SelectSealingRows` is the one filter: the value gate `RetireSetHoldsSealingRow` (Site A, Stash, Site B-1, `RewindInvoker.CanInvoke`, the load-time value-seal sweep, the auto-seal preview) and the merge's Rule 1 re-check in `ReFlyMergeDominance.Evaluate`, which judges the retire set on its own walk of `L` plus any retire-set row the ledger has not filed yet (`ComposeCreditRows`). The merge still retires a not-counted row; that retires nothing the replay counts, and Rule 5's balance check still runs on `L` and `L'`.
- **Logs.** The gate line adds `notCounted=<n> credit=<cached|cached+extra|els|els+extra|walk-failed|none>` and names the rows it let through (`notCountedRows=[Type:ActionId(reason)]`); one `Seal credit walk` Verbose line per walk; the dominance verdict line ends `notCounted=<n>`.
- Tests: `ReFlySealCreditTests` (zero-award first milestone, counted contract outcome and spend, each taken-back or prevented duplicate, the deadline-passed completion and its merge refusal, a repeat below the take-back era or with no break, the same-tick resolved completion, a shared ActionId, losses, stale flags, cache invalidation, a walk that throws, pending rows and their shared walk, the Rule 1 re-check).

**Out of scope for the first release (owner ruling 2026-10-26).**
- Kerbal Construction Time and RP-1 charge at queue time and refund scraps as positive rollout deltas.
- Milestone rows store amounts after the difficulty multiplier, so changing difficulty mid-career shifts what an earlier copy is worth. This is a known limit.

**Ledger readers move with each step.**
- The harness ledger oracle (`once_key`) learns science remainders, thresholds and leg scaling. Built with step 8 (`harness/lib/oracle.py`, rewind-aware model): `subjectCap` gives later copies of a subject only the remainder, earliest first; a record is keyed per threshold; a purchase kind follows the state rule by capture order (`seq`); a once-shadowed or capped entry is the replay's take-back, never an adjustment entry, and stock's live payment of it still corroborates. Leg scaling waits for step 7.
- The Timeline shows each new not-counted reason.
- LedgerGroundTruth reads take-back as part of the replay, never as an adjustment. Checked with step 8: the reconstruction reads the walk's running pools, which are the replay, and only `StockPoolAdjustment` rows are left out of the comparison (`LedgerGroundTruthAfterRewindTests.TakeBack_IsPartOfTheReplay_NeverAnAdjustment`).

**Build order.**
1. Capture UT (double) on every row, and `cseq` as the tie key. Built.
2. Capture dedup on capture identity. Built.
3. The registry and its suite gate. Built: `LedgerEventIdentityRegistry`, gate `LedgerEventIdentityRegistryTests`, and the parameter-after-completion fix.
4. Records per threshold. Built: `MilestoneRecordBand`, `RecordThresholdBook`, the `CommittedMilestoneReach` band raise.
5. Stock-shadow take-back. Built: the generalised `CommittedMilestoneReach` mirror and cursor, `StockShadowTakeBack` (era, timeline breaks, witnesses), the pool modules' stock shadow, the pool reference's take-back step.
6. Science debt, then the purchase state rule. Built: `PurchaseStateRule`, `PurchaseOwnershipBook`, `PurchaseAlreadyOwned`, the science debt in `ScienceModule.ProcessSpending`.
7. Conversion legs, contract twins, the survey bonus and continuous producers. Built: `ConversionCauseScope` and its patches, `ConversionLegBinding` and the two-pass walk; `ContractTwinRule` and its three doors (the stock id, plus the goal key of the guid-seeded once-per-career types, `ContractGoalKey`, owner ruling 2026-10-27); the survey's per-body holder; `ProducerSliceBook`; with them item 9's `LiveOnlyIncome`.
8. The Re-Fly seal on credit. Built: `ReplayCredit`, `SupersedeCommit.ResolveReplayNotCounted` / `SelectSealingRows`, the dominance check's Rule 1 re-check on its own walk.

Each step ships its oracle and Timeline changes.

**Edge cases checked by hand** (simulated career, 2026-10-26): Rewind-to-Launch, then Re-Fly of a booster, then F9 inside a flight, then a second Rewind-to-Launch.
- Today's code ends that career about 8,000 funds and 12 reputation over: a contract paid twice, a record threshold paid three times, and a strategy cut kept from a zeroed parameter.
- The plan ends it exact.
- An F9 needs no rule: it is a cold load, and pools, ledger and stock state all come from the quicksave (`docs/dev/design-load-restores-the-save.md`).

### 3.16 Progress a mod keeps in its own save data (built 2026-12-23, owner ruling 2026-12-23)

**Game rule.** Some mods keep progress of their own: the maps SCANsat has scanned, the planets ResearchBodies has discovered. After a rewind that progress is back where it was at the rewind point, and every later piece returns when the clock reaches the date it was first made. It never arrives before its date, and nothing the player holds is taken away while the clock runs forward. (ScrapYard's used parts, below, can also leave again.) Making a piece earlier with a new flight is allowed; the old date then adds nothing. This is the resource scan ruling of 2026-10-06 (section 15.1) applied to mods.

**Worked example.** A satellite maps half of the Mun by day 20 and all of it by day 40. The player rewinds to day 10: the Mun map is empty. On day 20 half of it is back, on day 40 all of it, whether or not the player watches the satellite's replay. A second satellite launched on day 12 fills cells of its own as it scans; those stay, and day 20 adds only what is still missing.

**Rows.** `ModProgress` (46) holds the mod, a key (for SCANsat body and scanner type) and packed data. It carries no money, science or reputation, blocks nothing, and is no part of a recalculation: crossing its date asks for none, and a walk leaves it out, so a map row past an open contract's deadline does not end the contract. A row has a Timeline line only when the adapter gives it a text; a map has none. A mod that says which flight made a piece can file it under that flight, and then a Re-Fly that replaces the flight takes it along; a mod that does not, like SCANsat, files it under no flight (section 3.14) and it stays. A reset the player makes in the mod is a dated row as well: what was made before it does not come back after its date.

**Mechanism.** `ModProgressKeeper` polls each `IModProgressAdapter` (one per mod, inert without the mod). It compares the mod's live state with the fold of all rows up to now: what the mod has and the rows lack becomes a new row at the clock, what the rows have and the mod lacks is written into the mod, add-only except for an `IModTimelineAdapter` (ScrapYard, below). Both start from the same fold, so a repeat adds nothing.

- Before a save, a scene change and a rewind the pending remainder is filed at once.
- An undone Re-Fly (Retry, Discard from the pause menu, or a rewind out of it) reloads the rewind point, so its rows are dropped and nothing is read or written until that load. A Discard that keeps the world keeps the rows.
- F9 and the Load menu need no rule: rows and mod data both come from the save.
- Progress a save already holds when Parsek first sees it is filed at that moment, since its real date is unknown. The first look after a load covers every subject, and its rows get no Timeline line and no flight.

**ResearchBodies** (todo RESEARCHBODIES-SUPPORT). One subject per planet or moon; a row holds its whole state, found and the research percentage. The Timeline shows the find ("Discovered: Duna") and the finished research, not the monthly steps. No flight owns a find: the science it paid stays when a Re-Fly replaces the flight (3.15 item 9), so the find stays with it. Stopping a research plan is a reset row: a load past it does not give the research back. Worked example: a telescope finds Duna on day 30 and a ship arrives on day 200 (30% known). The player rewinds to day 10: Duna is hidden. On day 30 it is found again, on day 200 it is 30% known; a new telescope that finds it on day 15 is paid for the find, and day 30 adds nothing and pays nothing.

**ScrapYard** (todo SCRAPYARD-PARTS-LOST-AFTER-A-REWIND). The mod keeps the parts of recovered ships in a store for the editor and counts how often each part type was built. Unlike a map, a part can leave again. Game rule:

- A recovered part returns to the store on the date it was recovered. It is never there earlier.
- A part a later flight on the timeline is built from, or a later sale, is reserved: after a rewind it is out of the store until that date, and it comes back with the recovery of that flight. No part is ever in the store and in a ship, or in two ships. Until then the player builds from new parts.
- A build counts again from the date of its launch, on top of what was built since the rewind. A count is never lowered.
- Parts and builds of a ship the player launches after the rewind are the player's at once.
- A ship Parsek removes as a duplicate stores nothing: nobody recovered it.

Worked example. The player recovers a booster on day 10, flies it again on day 30 and recovers it on day 35. A rewind to day 20: the save has the booster in the store, but day 30 needs it, so it is held back, and a rocket built on day 22 gets a new booster. On day 35 the booster is back, with two recoveries on its record, and the type counts three builds.

A take, a sale and a build belong to no flight, as a launch's price does; a recovery's row belongs to the recovered flight, so a Re-Fly that replaces the flight takes its parts along. An adapter that also has to know the rows after the clock is an `IModTimelineAdapter`: the keeper hands it their fold whenever the timeline changes. A part's states have one order (recoveries, returns, then in before out), so the later of two rows holds whatever order they are read in. A build carries an id and its date, so two builds add up and one read twice counts once.

---

## 4. Persistence Architecture

### 4.1 File layout

The game actions system persists its data twice. Every save file carries the whole ledger in its Parsek node (`GAME_STATE`, since 2026-10-20), and a load of a save file reads it from there. A **ledger file** at a fixed path mirrors the latest save, for offline tools and for saves written before that date.

```
saves/
  savegame/
    persistent.sfs              <- KSP save file (its Parsek node carries the ledger: GAME_STATE)
    Parsek/
      GameState/
        ledger.pgld             <- mirror of the latest save's ledger
      Recordings/
        <id>.prec               <- sidecar: trajectory and part events, no career events
        ...
```

The ledger contains all game actions across all resource modules - science earnings, science spendings, fund transactions, milestones, contracts, kerbal events, facility upgrades. It is the one source of truth for recalculation.

**The save carries its own copy** (2026-10-20, `docs/dev/design-load-restores-the-save.md` 4.3): every OnSave also writes the ledger, the game-state events, the milestones, the baselines and the pending science into a `GAME_STATE` node of the Parsek scenario node, and a cold load reads them from there, so loading an older save gets that save's ledger rather than the last one written. The `Parsek/GameState/*` files stay as a mirror of the latest save (offline tools and the fallback for a save written before the node existed).

**Versions and data this build cannot read (1.0 save-format freeze, owner ruling 2026-11-04).** The `LEDGER` node's `version` (baseline 0), the `PARSEK_GAME_STATE` node's `version` (baseline 1) and the `PARSEK_MILESTONES` node's `version` (baseline 1) are rows of `SaveFormat.cs`, classified through `SaveFormat.Classify`:
- **Ledger.** Current loads. Upgradable runs the ledger's upgrade steps on a copy, then loads. Newer (or Upgradable with no registered path, a node whose read throws partway, or `GAME_ACTION` rows under a missing or unparseable `version`) is HELD: the in-memory ledger is empty, the node is kept verbatim and every save writes it back unchanged (the save's `GAME_STATE` node and `ledger.pgld` alike), one Warn. While it is held, `Ledger.IsHeldUnreadable` makes `LedgerOrchestrator.RecalculateAndPatchCore` defer every KSP state patch (cutoff walks included) with reason `ledger held unreadable`, skips the committed-science cache rebuild, and the warp-start facility patch is skipped, so the session keeps the save's funds, science, reputation, tech, contracts, facilities and strategies (the walk's roster apply is skipped too; the separate crew-reservation pass still runs on the kerbal rows the load derives from the committed recordings); rows made in that session are not saved (rate-limited Warn). A pre-baseline number, or a missing version with no rows, is a pre-1.0 ledger and starts empty (Info); every writer stamps a version, so rows under a missing one are a damaged node and are held. A row whose type id this build does not know is kept verbatim inside a readable ledger, as before.
- **Game-state events.** A `GAME_STATE_EVENT` whose `type` is missing, unparseable or not a `GameStateEventType` member (`GameStateEvent.IsUnreadableTypeNode`) is never deserialized: `GameStateStore` and each `Milestone` keep its raw node and append it after the readable events on save, so no converter, ledger, reconcile or UI path sees it; one summary count per load. An unreadable event in a save's `ATTEMPT_EVENTS` (an uncommitted flight) is not restored.
- **Milestones.** A newer `version` is held like the ledger: nothing loads from it, and the node and the scenario's `MILESTONE_STATE` nodes are written back verbatim.

### 4.2 Data flow

**During flight:** KSP callbacks (e.g. `OnScienceReceived`) fire as events happen. Event data is captured by `GameStateRecorder` into `GameStateStore` (in-memory). Most of it reaches the ledger at commit. Rows stock settles at once are written when they happen: the rollout cost, recoveries, events the clock causes, and money no channel names (sections 3.6, 3.14, 3.15 item 9).

**On commit:** `GameStateEventConverter` transforms `GameStateStore` events into `GameAction` entries and appends them to the ledger. The `GameStateStore` events are the source; no sidecar files are involved for game actions.

**On recalculation:** The ledger in memory is the sole data source. All entries are sorted and walked. No file is opened.

**Spending actions (KSC):** Tech node unlocks, facility upgrades, kerbal hires - these happen outside any flight recording. They are added to the ledger in memory the moment they happen, and reach the disk with the next save.

**Implementation divergence:** The actual data flow uses `GameStateRecorder` → `GameStateStore` (in-memory) → `GameStateEventConverter` → Ledger (at commit time). Raw events are NOT written to recording sidecar files — they are captured in memory during flight and converted to `GameAction` entries when the recording is committed. The sidecar retains trajectory/part event data only.

**Commit pipeline (v0.4):** At commit time, `LedgerOrchestrator.OnRecordingCommitted` runs a multi-step pipeline: (1) convert `GameStateStore` events to `GameAction` entries, (2) deduplicate against existing ledger entries (`DeduplicateAgainstLedger` - prevents double-adding KSC events like tech unlocks, facility upgrades, and hires that may overlap with the recording's time range), (3) hand the rollout cost row to the flight's first recording (a remaining `Recording.PreLaunchFunds` difference becomes its own cost row, 15.10), (4) create `KerbalAssignment` actions from crew snapshot data, (5) append to ledger, (6) recalculate and patch.

### 4.3 KSP load reconciliation

When KSP loads a save file, Parsek reads that save's own ledger and list of committed recordings, and reconciles the two:

1. **Seed actions** (`FundsInitial`, `ScienceInitial`, `ReputationInitial`) are never pruned — they represent the career starting state.
2. **Rows of a recording** (earnings and spendings) are pruned when their `recordingId` is not in the loaded save's recording list.
3. **Spending actions** after the loaded save's current UT are kept: after a rewind they are the committed future. They count when the clock reaches them (15.5, AS BUILT).
4. **Recalculation** runs on the pruned dataset.

After reconciliation, the ledger reflects the loaded save's state. The pruned entries are gone; no recording file holds a copy.

**Owner ruling 2026-10-21 (section 3.13, built in 0.10.6):** a recording the loaded save names but that fails to load, for any reason, still keeps its rows in step 2. It loses its ghost and playback, never its rows: an inert tree (GC-3, and since 2026-12-05 a tree held back by an unreadable sidecar) keeps them tagged, any other dropped committed recording keeps them with the tag cleared.

### 4.4 Why not ScenarioModule or sidecar-only

The first design kept the ledger only in its own file and rejected the two alternatives below. The first of them was adopted on 2026-10-20 (`docs/dev/design-load-restores-the-save.md`), because loading an older save must bring back that save's ledger. The second stays rejected:

**ScenarioModule (inside .sfs):** Would make KSP load semantics automatic (load = correct state for free), but embeds structured data inside KSP's own save format, harder to inspect and manage externally.

**Sidecar-only:** Would give a single source of truth with zero duplication, but makes recalculation depend on the file system (reading N sidecar files per recalc), creates coupling between the ledger module and recording internals, and makes the system fragile to sidecar corruption or deletion.

**Dedicated ledger file:** The first design's choice. It is self-contained for recalculation, independent from recording internals and inspectable on disk; today it is the mirror described in 4.1.

### 4.5 Initial state seeding

Some resources start at non-zero values when a career save is created. The ledger must be seeded with these initial values, extracted from the save file — not assumed from defaults, as the player may use custom difficulty settings or mods that change starting values.

All three core resources are seeded: **funds** (career starting funds vary by difficulty), **science**, and **reputation**. While science and reputation typically start at 0 in stock difficulty presets, seeding them is necessary to handle mid-career Parsek installation — without seeding, installing Parsek on an existing career save would wipe the player's accumulated science and reputation balances to 0 during recalculation.

The seeds are written to the ledger once when Parsek first initializes on a career save. They are immutable. Action types: `FundsInitial`, `ScienceInitial`, `ReputationInitial`.

**When Parsek started.** A seed row keeps ledger UT 0, so every walk applies it first. The seed read off a live pool, a career-start baseline or a confirmed zero pool also stores the moment Parsek read it (`parsekStartUT`, additive and sparse; the clock of the loaded save when the read happens inside a load, else the live clock). A refusal fallback (a seed forced to 0 because the timeline already holds rows of that resource) stores none, and neither does a seed written by a build before the key existed. The recorded start of a save is the earliest `parsekStartUT` on any seed row (`ParsekStartMoment.ResolveStartUT`). The install moment is ONE UT that both its readers take from `ParsekStartMoment.TryResolveInstallMoment`, the Timeline's start rows and the contracts adopted at install (below), so the two can never sit apart: the recorded start when it is a mid-career one (below), else UT 0, the career start (a new career, and a save whose seeds carry no stamp: an install before the stamp existed keeps Y1 D1, no stamp is made up for it); unknown while the ledger holds no seed row. It is display and dating only: no walk reads it. When it is at least one Kerbin day (21600 s) past UT 0 the career was under way when Parsek joined it, and the Timeline shows the seed rows at that moment as `When Parsek started: 1.52m funds` (science and reputation alike, the Timeline's compact number with its sign) instead of `Starting funds` at Y1 D1; they sort ahead of the contracts adopted at the same moment (below), because a same-UT run follows the walk's order and the seed rows' ledger UT is 0. A new career (no stamp, or a stamp inside the first day) shows exactly the rows it showed before.

**Contracts Active at install** (owner ruling 2026-12-18, "take them over at install"). The contracts module builds its active set only from `ContractAccept` rows, and the contract patch removes every live Active contract outside that set (8.8), so a contract accepted before Parsek was installed used to be removed by the first patch. `PreLedgerContractAdoption` takes such contracts over once per save: every contract Active in stock's `ContractSystem` when the adoption runs becomes one ordinary `ContractAccept` row, untagged (Space Center), dated at the install moment (`ParsekStartMoment.TryResolveInstallMoment`, never a clock of its own; the adoption waits while no seed row says when Parsek started and while the clock is before that moment, and the contract patch removes no Active contract meanwhile), built from the same capture the accept handler uses (`GameStateRecorder.ReadContractAcceptFacts`: title, type, absolute deadline, failure penalties, stock id, goal key) and with its restore snapshot stored like an accept's, but with NO advance: stock paid it before the install and the funds seed read off the live pool already holds it. From then on the row is an accept like any other (contract patch restore, outcome rows, deadline, the Timeline's Accept row, rewinds). Never double up: a contract any ledger row names (any type, any state) or any captured `ContractAccepted` game-state event names (the live store or the events flushed into milestones: a flight not committed yet, which the ledger is about to own) is skipped. A save written by an older build has no marker, so its first recalculation runs the adoption once; every contract Active there was accepted with Parsek running and is already named by a row or an event, so nothing is adopted.

It runs at the top of every recalculation (`PrepareRecalculationWalk`, after the seeds) and again at the start of the contract patch core, and returns at once once captured. It waits while the ledger is held unreadable, while there is no `ContractSystem` (sandbox, science mode), while stock has not loaded the save's contracts (`ContractSystem.loaded`; the patch deferred to stock's `onContractsLoaded`, which fires before that flag is set, passes that it has) and while no clock can date the rows; the patch keeps every live Active contract until it has run, and keeps a contract it adopted itself (the walk that built its active set ran before the row existed). One `[ContractAdoption]` Info line reports each run (`observed`, `adopted`, and the skips by reason: `notActive`, `ownedByLedgerRow`, `ownedByEvent`, `noGuid`, `duplicate`, `convertFailed`, with the adopted titles); a deferral logs once per reason. The marker is a child of the ledger file, additive like the progress seed, written only once captured (no node means "not run yet"); a ledger load replaces it, `Ledger.Clear()` keeps it and a test reset clears it:

```
CONTRACT_ADOPTION
{
    captured = True
    ut = 4900000
    adopted = 2
}
```

**A starting value of zero.** A career that begins at 0 funds, 0 science or 0 reputation has that 0 as its start: a rewind to before its first flight gives 0 back, whatever the flight earned. A pool that has not loaded yet also reads 0, so a zero is taken as the start only once the stock module's OnLoad has provably run (`CurrencyScenarioReadiness.IsScenarioModuleLoaded`); until then the read waits. A zero beside ledger history of that resource is not a start value: funds keep waiting, science and reputation seed career start 0.

**Reputation already inside the seed.** A reputation seed read off the live pool holds every reputation change stock has applied so far, so a ledger row for one of those changes must not be applied on top of it (the row's reputation leg is skipped, `insideRepSeed`; its funds and science legs still apply). Two cases mark a row inside: (1) the commit that files it is the one that read the seed, or the seed is still waiting for its first read (production order, never game time); (2) the seed was read while the row's recording was recorded but not yet committed, in the active tree or the pending tree a quickload restores, and the row's UT is strictly before that read. For (2) the seed row stores the uncommitted recording ids and the read's UT (`seedPendingRec`, `seedCaptureUT`, sparse); a read during a load takes the loaded save's clock, and a recording the optimizer splits keeps both halves on the list. Any award a recording earns after the read, and every row of a recording that did not exist at the read (a later flight, a Re-Fly), still counts. When in doubt a row counts: a double count is caught by the stock pool guard as an adjustment, while a row wrongly skipped would take away reputation the player earned.

**Progress seed.** Stock progress has the same mid-career problem: the milestone patch rebuilds every progress node from `MilestoneAchievement` rows, and progress earned before Parsek has no row. `PreLedgerProgressSeed` records it once per save, at the first recalculation after ProgressTracking's OnLoad has provably run (`CurrencyScenarioReadiness.IsScenarioModuleLoaded`; before that the live tree reads every node unreached). It holds (a) the qualified ids (bare at the top level, `Body/Node` in a body subtree) of one-shot nodes that are complete in the live tree and that no ledger row in any state and no captured `MilestoneAchieved` game-state event names (a row anywhere on the timeline, or a pending flight's event, means the ledger owns the node), and (b) per world-record node, the reward thresholds the live node implies stock already paid minus the crossings that node's ledger rows and pending events own, clamped at 0. Owned is what the walk counts for them (7.8): the distinct intervals named as first payments (a re-payment owns none) plus the positions of each row or event that names none. A pending event is any event that is not a row's own event: no row of its (id, recording) scope has its capture number (or, when either side has none, its UT within 0.1 s, the match the recorder's coalescing folds by). A scope can hold a committed row and a pending event at once, since a recording that keeps its id past an in-flight commit starts a new seed event that commits as its own row; each pending event becomes its own row at commit. So the seed plus the walk's count is the live band at capture, and every named crossing sits above the seed. It carries no rewards: the currency seeds already hold whatever stock paid. It is stored as a child of the ledger file, additive so older builds ignore it:

```
PROGRESS_SEED
{
    captured = True
    node = FirstLaunch
    node = Mun/Landing
    RECORD
    {
        id = RecordsAltitude
        paidCount = 3
    }
}
```

No `PROGRESS_SEED` node means not captured yet (a new save, or one saved by an older build), and the next recalculation captures it; a captured seed may be empty, which on a save that has always run Parsek is the normal case. A ledger load replaces it with the file's content and a test reset clears it; `Ledger.Clear()` keeps it, because its callers restore an action list of the same save. Until it is captured, `PatchMilestones` skips entirely, so nothing is cleared before it can be recorded. How the walk uses it is in 9 (7.7).

**Subject seed.** Per-experiment science has the same problem: `PatchPerSubjectScience` writes each subject's collected science to the walk's credited total, which only `ScienceEarning` rows build, so a subject collected partly before Parsek was installed was written down to its post-install part (the Science Archive lost it and the experiment paid again). `PreLedgerSubjectSeed` records, once per save at the first recalculation after R&D's OnLoad has provably run, per subject the live collected science minus what every `ScienceEarning` row naming it (any state, full `scienceAwarded`, no cap) and every pending captured subject (`PENDING_SCIENCE`, a flight not yet committed) credit it, clamped at 0 and dropped below 0.001 as float noise; the cap stored is the larger of the live `scienceCap` and the rows' `subjectMaxValue`. Both sides are summed generously, so a doubt makes the seed smaller: too small keeps today's write-down, too large would cap later earnings early. A save that always ran Parsek captures an empty seed, because its subjects already sit at their credited totals. `ScienceModule` starts a seeded subject's credited total at its seed (under that cap) at the subject's first earning row of the walk (`SubjectState.SeededTotal` holds the seed part), so the patch writes seed plus walked earnings and a later row earns only the headroom R&D really had; a subject whose rows all left the walk (a rewind past them, a discard) goes back to its seed instead of 0, and a subject only the seed names is not written at all. The live mirror of a committed subject row (`CommittedMilestoneReach`) starts from the same seed. The seed never creates a missing R&D subject: only a ledger-earned part does. It never becomes pool science (the `ScienceInitial` seed already holds the pool). Stored beside the progress seed, additive:

```
SUBJECT_SEED
{
    captured = True
    SUBJECT
    {
        id = crewReport@KerbinSrfLandedLaunchPad
        science = 1.5
        cap = 5
    }
}
```

The node's lifetime is the progress seed's (no node: capture again; `Ledger.Clear()` keeps it). Until it is captured `PatchPerSubjectScience` skips, so no subject is written down before it can be recorded.

### 4.6 Pre-Parsek save backup

Parsek rewrites `persistent.sfs` (patched funds, science, reputation, crew, tech, contracts, facilities, plus its own `ParsekScenario` node), so the first time it opens an existing save it keeps a copy of that save as it was before Parsek touched it (`PreParsekBackup.cs`). The backup is unconditional; its old setting was removed.

- **When.** On the first cold `ParsekScenario.OnLoad` of a save (the `!initialLoadDone` path), before Parsek's first read or recalculation and before any Parsek write, so the copied `persistent.sfs` carries no Parsek gameplay state. It is skipped when the save already has a Parsek footprint (a `Parsek/` folder or a populated `ParsekScenario` node), when the advisory done-marker `Parsek/pre-parsek-backup.txt` exists, when the save is itself a backup (sentinel file `parsek_backup_source.txt` or the `(pre-Parsek` name fragment), when it has no on-disk `persistent.sfs`, and when it parses as a brand-new empty career (no vessels, science, milestones or active contracts; an unparseable save is backed up).
- **What.** `persistent.sfs`, `persistent.loadmeta` and the `Ships/` and `Subassemblies/` craft folders, plus the sentinel. Quicksaves, `Parsek/` and KSP's own backups are not copied.
- **Where.** A sibling save folder `saves/<Name> (pre-Parsek <yyyy-MM-dd_HHmm>)/`, which KSP lists in its Load menu as an ordinary resumable save. The copy is staged in a `.parsek-backup-staging-<guid>` folder inside the source save (not under `Parsek/`, so a failed copy leaves no false footprint) and published with one directory move; orphaned staging folders are swept on the next cold load.
- **A save with no Parsek data in a folder that has some** (owner ruling 2026-12-18). An F5 or named save made before the install, or KSP's own backup of one, loaded after Parsek has written its `Parsek/` folder: the backup does not run (the folder is a footprint), and the cold load starts Parsek as on a first install from that save. The ledger starts empty and is seeded from that save's own funds, science, reputation and progress (4.5); no committed recordings load (the save names none), and nothing from the folder's `Parsek/GameState` files is applied, so the later career's Space Center rows and milestones never replay into the older save. The decision keys on the save's own Parsek node (`PreParsekBackup.IsPopulatedParsekScenarioNode`): a save an older Parsek build wrote (node with data, no `GAME_STATE`) still reads the files. `docs/dev/design-load-restores-the-save.md` 4.3 and section 6 item 15.
- **The backup stays Parsek-free** (owner ruling 2026-12-18, "Parsek stays off in backups"). A load of a save whose folder holds the sentinel `parsek_backup_source.txt` and whose own `ParsekScenario` node holds no Parsek data (`PreParsekBackup.IsPopulatedParsekScenarioNode`; `ParsekScenario.DecideBackupFolderHold`) arms the backup hold with kind `BackupFolder` (`ParsekScenario.TryEnterBackupFolderHold`, checked ahead of the game-mode gate on a load that starts a save session: the first load, a load from the main menu, another folder). The gate keeps Parsek inert there (no recording, no ledger, no patching, no `Parsek/` folder), every `OnSave` writes the loaded Parsek node back verbatim, and that load posts one settled-scene screen message, `This is the pre-Parsek backup of <save>. Parsek stays off in it so it stays as it was.` (the save name from the sentinel's `Source save:` line, else the folder name). Scene changes and quickloads inside the held save keep the hold silently; a load from the main menu clears it and checks the sentinel again, so deleting the sentinel hands the folder to Parsek. A save in a sentinel folder whose node already holds Parsek data (the player played Parsek there, or copied a Parsek save in) is no longer the backup as taken and loads normally, with one Info line saying why. Only the sentinel counts, not the `(pre-Parsek` name fragment the backup skip above also reads: a folder name is the player's to edit, and switching Parsek off in a live career named like a backup would freeze it, while skipping a second backup of such a folder is harmless.
- **Fail-open, fail-loud.** A failure never stops the load. It logs an Error, shows a one-shot screen message asking the player to back the save up by hand, deletes the staging folder and writes no marker, so the next cold load retries. A success writes the marker and shows a screen message naming the backup. After publishing, the published folder is re-read and the capture line reports whether it is gameplay-pristine (an Error if not, a Warn if it could not be checked; the folder is kept either way).

---

## 5. KSP State Patching & Warp Model

After every recalculation, the ledger's derived state may differ from what KSP's internal systems believe is true. Parsek must patch KSP's state to match. This section describes what gets patched, when, and how the warp cycle works.

### 15.1 What gets patched

Each module has a corresponding KSP internal state that must agree with the ledger's derived values at the current UT:

| Module | KSP internal state | What Parsek patches |
|--------|--------------------|-------------------|
| Science | `ResearchAndDevelopment.Instance` | Per-subject collected totals, total science balance, tech tree unlock state |
| Funds | `Funding.Instance` | Fund balance |
| Reputation | `Reputation.Instance` | Reputation balance |
| Milestones | `ProgressTracking.Instance` | Set of achieved milestones |
| Kerbals | `HighLogic.CurrentGame.CrewRoster` | Roster entries (active, reserved, retired, stand-ins), XP per kerbal, alive/dead/MIA status |
| Facilities | `ScenarioUpgradeableFacilities` | Building levels, destroyed/intact state |
| Resource scans (no module) | `ResourceMap` / `ResourceScenario` | Scanned bodies and biomes, add-only |
| Mod progress (no module, section 3.16) | the mod's own scenario module, through its adapter | What the rows up to now hold and the mod lacks, add-only |

**Implementation note: resource scans (owner ruling 2026-10-06).** A resource scan is committed career progress. Harmony prefix / postfix pairs on `ResourceMap.UnlockPlanet` (orbital survey) and `ResourceMap.UnlockBiome` (surface scanner) capture each locked-to-unlocked transition as a `ResourceScanCompleted` event (key = body name, `biome=` detail for a biome), tagged and forwarded like any other career event, which converts to a non-economic `ResourceScanUnlocked` ledger action (`scanBody`, `scanBiome`). `KspStatePatcher.PatchResourceScans` unlocks every effective row at or before the part-purchase cutoff (the supplied cutoff clamped to the live clock), add-only: stock has no re-lock, a future scan must not arrive early, and a rewind needs no re-lock because its quicksave predates every later scan. A Re-Fly supersede retires a superseded flight's scan row; it never strict-blocks. Todo RESOURCE-SCAN-UNLOCKS-NOT-LEDGERED.

**Implementation note: science lab payouts.** The Mobile Processing Lab pays its stored science out through a bare `ResearchAndDevelopment.AddScience` with no science subject (decompiled KSP 1.12.5: `ModuleScienceLab.OnTransmissionComplete` under `ScienceTransmission`, `ModuleScienceLab.RecoverScienceLabs` under `VesselRecovery`; triggered data never opens an `RnDCommsStream`, so no `OnScienceRecieved` fires). Harmony prefix / postfix pairs on those two methods read the R&D pool and the gross payout stock is about to pass (the lab's `storedScience`, or the recovered labs' summed `storedScience`) and, when the call moved the pool, emit a `ScienceLabCredited` event (key = the stock reason, value before = the pool, value after = the pool plus the gross), tagged and forwarded like any other career event, which converts to a `ScienceLabEarning` ledger action (`scienceAwarded`, `method`). `ScienceModule` credits it uncapped (there is no subject; the lab's own `scienceCap` already bounded the payout), so a rewind past the transmission re-applies it once the clock gets there again. The paired stock `ScienceChanged` stays dropped and remains the earnings reconcile's store side, which the new row now matches. The credit is the gross, like a `ScienceEarning`'s subject value: a converter strategy (Patents Licensing) takes its share inside `AddScience` and the ledger records that take as its own `StrategyScienceDebit`, so a net credit would charge it twice. A Re-Fly supersede retires a superseded flight's lab row; it never strict-blocks. A non-rewind discard re-homes a discarded flight's lab credit as an untagged row (the pool keeps it), like a completed contract. The event's detail and the row name the lab part (`lab=`, `labPart`, `GameAction.LabPartId`: the flightID it was launched with, followed back through `SpawnIdentityMap` for a ship Parsek put back), and a recovery of several labs is one event for each, so that one lab's payouts count once across a rewind (3.15, 2026-12-30). Todos LAB-SCIENCE-NEVER-LEDGERED, DESIGN-REVIEW-2026-12-23 (S3-G1). A tree with a `ScienceLabCredited` event tagged to any of its recordings is never idle on pad, so the scene-exit idle auto-discard keeps it, like a converter toggle (`ParsekFlight.TreeHasLabPayoutsForIdle`); a flight Recover pays its lab only at the Space Center, after the idle checks and untagged, so the recovery request carries the lab science read from the live vessel and keeps the tree too (`ParsekFlight.TreeHasPendingLabRecoveryForIdle`; owner ruling 2026-10-17, todo IDLE-ON-PAD-DISCARDS-LAB-PAYOUT-FLIGHT).

**Implementation note: the orbital survey bonus.** `ModuleOrbitalSurveyor.CompleteSurvey` is the one other stock payout with no science subject (decompiled KSP 1.12.5: `AddScience(SciBonus * mainBody.scienceValues.RecoveryValue, ScienceTransmission)`, then the body's resource map unlock). It rides the lab channel: a prefix / postfix pair reads the pool and that bonus and emits a `ScienceLabCredited` event whose detail starts with `survey=<body>`, which converts to a `ScienceLabEarning` row with the body in `ScanBodyName` (shown as "Orbital survey of <body>"; a lab row has none, so its key and its save shape are unchanged). It is tagged to the live flight like a lab transmission: the survey runs on a loaded vessel the flight or its EVA kerbal works. Before this the pool check kept the bonus as an untagged adjustment dated to the check. Todo ORBITAL-SURVEY-SCIENCE-NEVER-LEDGERED.

The Science Archive in the R&D building reads from `ResearchAndDevelopment.Instance`. Patching the per-subject collected totals ensures the Science Archive progress bars reflect the recalculated timeline, not KSP's stale state. A subject collected before Parsek was installed keeps that part through the pre-ledger subject seed (4.5).

**Implementation status (v0.6):** All resource types fully patched — Science (balance + per-subject collected totals), Funds, Reputation, Facilities (level + destruction/repair visual state), Milestones (`ProgressTracking`), and Contracts (`ContractSystem` with ConfigNode snapshot restoration). Kerbals are patched via `KerbalsModule.ApplyToRoster()` (called by orchestrator after the engine walk, separate from `KspStatePatcher`).

**Critical: use `SetReputation`, NOT `AddReputation`.** KSP's `AddReputation` applies a nonlinear gain/loss curve. If the recalculation engine already computed the final reputation value through the curve simulation, calling `AddReputation` with a correction delta would apply the curve TWICE, causing significant distortion. `SetReputation` directly assigns the value. This was discovered via decompilation (see spike findings).

### 15.2 Two-phase pattern

Every timeline change follows the same two phases:

```
Phase 1: RECALCULATE
  Walk ledger from UT=0 to current UT.
  Compute all derived values. Pure computation — no KSP mutation.
  Output: correct state per module at current UT.

Phase 2: PATCH
  For each module:
    Read derived state at current UT.
    Write into KSP's corresponding internal state.
  KSP now agrees with the ledger.
```

The recalculation is pure — it reads the ledger and produces derived state. The patching is impure — it mutates KSP's runtime objects. Keeping these separate means the recalculation logic can be tested without KSP running, and the patching is a thin translation layer.

**Each patch step is isolated (todo PATCH-STEP-EXCEPTION-HALF-PATCHES-STOCK).** Phase 2 runs as named steps through `KspStatePatcher.RunPatchStep`: in `LedgerOrchestrator.ApplyRecalculatedStateToKsp` the roster, the tech plan, the hire plan, `PatchAll`, the committed hires, rescues and dismissals and the trace snapshot; inside `PatchAll` the read-back guard, pools, facilities, milestones, contracts and strategies. A step that throws is caught, logged at Warn with its name and the exception (`Patch step '<step>' threw ...`), and the next step still runs; one summary Warn per pass names every failed step. So a fault in one surface leaves that surface (possibly part-applied) and never the rest of stock unpatched for the session. A failed tech plan drops the whole plan (no tech patch that pass), and a contracts step that throws before its committed-row clock resolves skips the strategies patch, which needs that clock, with a Warn.

### 15.3 Warp cycle

**Status: built, by another design than the first draft.** A clock cursor (`CareerLedgerClockCursor`) applies each committed row when the clock reaches it, at normal speed and in warp, at the Space Center, in the Tracking Station and in flight (15.5, AS BUILT). So funds, science, buildings, contracts and crew change on their dates while time warps, with one recalculation when the clock crosses a row. In flight the cursor passes a row that changes nothing (a crew assignment) without one.

While a flight records, or its tree is not committed yet, the patch of stock waits; only committed building damage and repairs show at once. In flight, warp start also patches the building levels (`KspStatePatcher.PatchFacilities`) and warp exit runs one full recalculation (`ParsekFlight.OnTimeWarpRateChanged`).

The first draft (no recalculation during warp, a queue of crossed events, one recalculation and a summary at warp exit) was not built.

### 15.4 Patching after rewind

Rewind is a special case. KSP loads a quicksave, which restores KSP state to the moment the quicksave was taken. But the timeline may have recordings committed after that quicksave was created. The quicksave doesn't know about those recordings.

```
REWIND:
  1. KSP loads quicksave (KSP state = quicksave state).
  2. Parsek recalculates full timeline from UT=0 to rewind UT.
  3. Parsek patches KSP state to match ledger's derived state at the rewind UT.
  Player takes control with research and facilities as at the rewind UT, funds and
  science at that moment's balance minus what the committed future still needs
  (the projection minimum of the funds and science reservation systems), and
  reputation at its real value. Each committed row after the rewind UT applies
  once, when the clock reaches it.
```

The quicksave is the starting point, but Parsek overrides it with the ledger's truth. This is why per-subject science totals, fund balances, and kerbal roster may differ from what the quicksave contained — the ledger accounts for recordings that were committed after the quicksave was taken.

**The lead window and the held-through UT (built 2026-10-28, todo REWIND-LEAD-WINDOW-KSC-ACTIONS-LAND-IN-THE-FUTURE).** A Rewind-to-Launch loads the save written at the launch and then winds the clock back `RecordingStore.RewindToLaunchLeadTimeSeconds` (15 s, `PreProcessRewindSave`), so the player regains control on the pad before the launch. The rewind save's world already holds every ledger row in (wound-back clock, rewind save UT]: a strategy activated, a part bought, a building demolished or repaired in those seconds is in the loaded world, while its row lies ahead of the clock. Treating those rows as committed future paid them twice: the walk read their costs as unpaid, the clock crossing applied them again when the clock reached them (a demolition knocked a repaired building down), and the KB-2 repair block read the demolition as future and let a second paid repair through. Game rule: a row the loaded world already holds is in the past for the ledger until the clock passes it; nothing is applied twice and no row is rewritten.

- `LedgerHeldWindow.HeldThroughUT` is that UT. `ParsekScenario.HandleRewindOnLoad` sets it (`ResolveAtRewind`) to the rewind save's own UT before the windback, raised to the held-through UT that save itself carries (a save written inside an earlier window), and only when it lies ahead of the wound-back clock; a rewind with no windback sets none.
- Every "now" the ledger judges past and future against goes through `LedgerHeldWindow.ResolveLedgerNowUT` (the clock raised to the held-through UT while behind it; an unknown or not-ready clock is not raised): the walk cutoffs in `LedgerOrchestrator.RecalculateAndPatchCore` (so the pools, every KSP state patch and the committed-future snapshot the clock crossings read agree with the loaded world), `CommittedFutureIndexCache.CurrentUT` (every stock-screen block and mark and the patch planners), `ParsekScenario.GetCurrentTimelineUTForLedgerRecalc`, the live building patch, the strategy patch, the affordability clock, the Space Center / Tracking Station clock cursor's next-row lookup, the cold-load reconcile clock. The rewind's own baseline prune and career walks (`HandleRewindOnLoad` and the deferred `ApplyRewindResourceAdjustment`) resolve their cutoff with `LedgerHeldWindow.ResolveRewindCutoffUT`, which raises the wound-back clock even when it is exactly 0 (a launch less than the lead time after career start clamps to 0, a known clock, not a not-ready one; todo REWIND-PRUNE-AND-WALK-AT-UT-ZERO). Rows after it stay committed future and apply once when the clock reaches them. The time-travel facts of section 3.15 read the loaded world's UT too: the plain rewind's timeline break and live-only income drop run at the rewind save's own UT raised to its carried floor (`ParsekScenario.ResolvePlainRewindWorldUT`), and the in-session break and drop and the Re-Fly bundle drop at the loaded clock raised to the floor the load installed, so income and credits stock holds from the window are neither dropped nor read as forgotten. Readers compared with recording rows keep the raw clock (the live-pool reputation seed's capture UT).
- It travels with the world: the PARSEK node value `ledgerHeldThroughUT`, written only while alive. Every load other than a plain rewind installs the loaded save's copy while that save's clock is behind it (`LoadReconcilePolicy` category `LedgerHeldWindow`), so a save or quickload inside the window keeps it and a load of an earlier save drops it. The Discard Re-fly splice keeps the rewind point's own value, and the rewind's persistent.sfs write carries the new one. A trusted clock (OnSave, the clock cursor, a forward time jump) expires it once reached.
- A NEW Space Center row captured while the clock is behind the held-through UT is dated at it (todo REWIND-LEAD-WINDOW-NEW-ACTION-SORTS-BEFORE-HELD-ROW, "what you see is what happened"): `LedgerHeldWindow.StampKscOriginRow` (pure rule `ResolveKscRowUT`, the ledger's now) runs on the three untagged doors before the row reaches the ledger: the KSC door (`OnKscSpending` and the repair batch), the untagged strategy conversion legs (so a leg still binds to its cause) and live-only income. Its capture sequence, issued at capture, orders it after every held row of its earning / spending class at that UT; a dated earning sorts before a held spending at exactly that UT (earnings first), which only makes the spending more affordable. So a repair of a held demolition made inside the window sticks and is charged once. The capture clock stays on the row as `GameAction.CapturedUT` (sparse key `capturedUT`), and every reader that pairs a row with a game-state event or a loaded clock reads `LedgerHeldWindow.CaptureMomentUT`: the KSC reconcile, milestone enrichment, the pending-recent KSC science helpers (on the raw clock), the post-walk reconcile, the load migrations' event matches and the live-only income time-travel drop; the walk order and "reached" read the UT. Rows tagged to a recording (flight rows) and the rollout row keep their UT: they belong to the trajectory's UTs. Once the clock is past the floor the stamp is the raw clock.
- Known limits: holding is by UT, not by row identity, so a row merged later from another pass of the timeline dated inside the window counts as reached early, and the time-travel break witness reads a dated row's UT; the Timeline window draws the window's rows ahead of its now line (display only); a flight launched inside the window records its rows at their raw trajectory UTs, so one can sort before a held row dated later in the window. A Re-Fly start lands at its rewind point's own clock and a time jump only moves forward, so neither has a window.

### 15.5 Patching after KSP load

KSP load is authoritative — the loaded save defines truth. Parsek reconciles the ledger (prunes entries not in the save), then recalculates and patches:

```
KSP LOAD:
  1. KSP loads save (KSP state = save state).
  2. Parsek reconciles ledger (superseded by the AS BUILT note below: it prunes rows tagged to
     recordings absent from the save and keeps committed future rows).
  3. Parsek recalculates from UT=0 to loaded UT.
  4. Parsek patches KSP state.
```

In most cases after a KSP load, the patched state will match what's already in the save. The recalculation is a verification step — it ensures consistency even if the save was edited or corrupted.

**AS BUILT (2026-10-06):** step 2 runs only on a COLD load (`LedgerOrchestrator.OnKspLoad` from the cold branch of `ParsekScenario.OnLoad`), and it prunes rows tagged to recordings absent from the save but does NOT prune future spendings and contract lifecycle rows in FLIGHT, at the Space Center or in the Tracking Station: `Ledger.Reconcile` is called with `preserveFutureTimelineActions` there (and whenever the clock is not ready yet), so committed future rows survive and the current-UT cutoff filters their effects until the clock reaches them, which is the committed-is-permanent rule (owner ruling D2, `docs/dev/research/stock-ui-reservation-overlays-2026-09-25.md`). Since 0.10.7 the VAB and SPH read the same scene predicate (todo EDITOR-LOAD-WALKS-PAST-THE-CLOCK: the in-session load, the cold-load reconcile and the deferred seed), so they keep those rows and take the cutoff too. Since 0.10.7 a stock revert (to launch or to the editor) takes it as well (todo REVERT-AFTER-REWIND-WALKS-PAST-THE-CLOCK): the revert prune removes the reverted flight's own untagged rows first, so what stays ahead of the loaded clock is committed future. The Tracking Station was aligned with FLIGHT and the Space Center on 2026-10-15 (owner ruling 2026-10-06, todo TRACKING-STATION-LEDGER-CUTOFF-ALIGN): its cold and in-session loads take the cutoff, and like the Space Center it applies a committed action when its clock reaches it during warp (`CareerLedgerClockCursor`). FLIGHT runs the same cursor since 1.0.3 (todo FLIGHT-CLOCK-CROSSING-COMMITTED-ROWS): `ParsekFlight.flightLedgerClock`, reason `flight-clock`, at 1x and in warp, so a committed row takes effect at its UT, as at the Space Center, rather than at the next warp exit, commit or spend. Every row kind the Space Center cursor applies applies in flight too (the flight warp exit already ran the same walk there). While a flight records, or its tree is uncommitted or pending, the walk's KSP patch stays deferred (#466) and the live building patch skips; the one exception is the buildings: the cursor's after-recalculate hook applies the FacilityDestruction / FacilityRepair rows of the crossing window only (`FacilityStatePatcher.PatchCrossedBuildingRowsWhileTreeLives`, rows after the previous cutoff up to now, minus rows of the active Re-Fly's suppressed subtree), under the patch suppression so stock's collapse event is not read back as the live flight's. A window never reaches back past the previous crossing, so a collapse the live flight causes after a crossed repair is never undone, which is what the commit's own patch folds later. Game rule behind the editor change: no scene shows money the committed timeline earns later (a contract advance, a reward) as available now, so entering the VAB or SPH after a rewind or a Re-Fly merge cannot make a committed future earning spendable. Known exception: during a live Re-Fly attempt the start walks the whole ledger, so the pools include the committed future until the merge or the discard takes it back out (open archived todo REFLY-ATTEMPT-LIVE-POOL-SHOWS-COMMITTED-FUTURE). An in-session load (a scene change) does not re-run this reconcile at all; a load of a save file (F9, the pause-menu or main-menu Load) is a cold load and does, at the save's own clock (below); stock Revert additionally prunes the reverted flight's untagged launch-pad rows (`Ledger.PruneOrphanActionsAfterUT`). A player's load of an earlier save (F9, the Load menu) undoes the untagged rows made after the save (owner ruling 2026-10-19, "a quickload also undoes Space Center purchases made after the quicksave", reversing the earlier QL-R2 keep for loads) because it is a cold save-file load that reads the save's own ledger, which never held them (`docs/dev/design-load-restores-the-save.md`). Phase 3 of that design deleted the in-session retire that used to do this (`RetireUntaggedRowsAfterSaveAtInSessionLoad` and the `UNTAGGED_FUTURE_ROWS` id list `OnSave` wrote; an old save still carrying the node loads with it ignored), so an in-session load no stock path announces (the `saveStamp` canary warns on one) keeps every untagged row. Route events are not ledger rows (0.10.6); the in-session route reconcile retires the route event log's events after the loaded save (always on an F9 in flight, on evidence otherwise). Rewinds, the Re-Fly loads and a cold load keep ruling D2 here. A quickload in flight that resumes a flight used to retire that flight's own abandoned future when the recorder resumed it (owner ruling OQ-2, 2026-10-06), and the committed-copy restore rule (`DecideCommittedCopyRestore`) reached the same flight from the Space Center; Phase 3 of the load design deleted both, since a save-file load reads that future out of the save. What stays is the trajectory trim (`ParsekScenario.TrimForQuickloadResume`), which leaves committed history whole: neither a recording still committed in memory nor one the quicksave itself already shows as committed history (`ParsekScenario.IsCommittedHistoryAtQuicksave`, see `QUICKLOAD-TRIM-CUTS-COMMITTED-HISTORY-OF-A-RESUMED-CLONE`; a member that had ended at the quicksave and was restamped after it, say recovered, is not history, `ParsekScenario.IsEndRestampedAfterQuicksave`). The remaining F9 consequences are tracked in `docs/dev/todo-and-known-bugs.md` (the QUICKLOAD-* entries). **Save-file loads are cold (owner ruling 2026-10-19, `docs/dev/design-load-restores-the-save.md` 4.1):** every save carries its own ledger, events, milestones, baselines and pending science in a `GAME_STATE` node of the Parsek scenario node, and a load of a save file stock announces (F9, the pause-menu Load, the main-menu Load) that is not a revert classifies `Cold` (`coldReason=save-file`) and reads them from there. Its reconcile and recalculation run at the save's own `flightState` UT: inside a Space Center or Tracking Station OnLoad the Planetarium still reads the clock from before the load (stock `Game.Load` runs the scenario modules before `FlightState.Load` sets the clock), so `ParsekScenario.ResolveColdLoadClockUT` takes the save's UT whenever the Planetarium reading is ready, and keeps the not-ready reading (the boot load) so the rules above for a clock that is not ready still hold. The in-session retires that used to stand above (the untagged-row retire, the resume reconcile, the committed-copy rule) were not reached by such a load, and QL-R1 (a discarded flight records again) and QL-R2 (Space Center purchases after the save kept) are reversed for it: the save's ledger is the ledger of its moment, and a flight in progress at the save resumes with its recording. Rewinds and Re-Fly loads keep D2. The in-session machinery stays for scene changes and stock reverts; Phase 3 of the load plan deleted what no load kind reaches.

**Passing a crew assignment (1.0.6, todo LEDGER-CLOCK-CROSSING-STALL).** Game rule: a committed career event takes effect when the clock reaches it, and passing a crew assignment alone changes nothing. A kerbal on a committed flight is reserved from the moment the flight is committed, not from its launch, so the launch instant of that flight has nothing to apply. In FLIGHT the clock therefore passes crew assignment rows with no recalculation (`LedgerOrchestrator.ClockPassesCrewRowsOnly`, asked by `CareerLedgerClockCursor`); the Space Center and Tracking Station clocks recalculate at every crew assignment as before. The recalculation is kept when the stretch also holds: any other row; the last row of the ledger (from there the walk has no cutoff, and only such a walk applies kerbal experience); a contract deadline of a contract the walk still holds open at that clock (it charges the penalty at the first clock past it; the deadline of a contract completed on time, completed by a gap takeover row (at any time), failed or cancelled by a row at or before the clock, after its accept and not tombstoned, charges nothing and passes, `LedgerOrchestrator.IsContractResolvedForDeadlineByClock`, 1.0.6 todo REWATCH-ATMO-ENTRY-RECALC); the end of a flight that rescued a kerbal; an assignment of a kerbal, or of a stand-in for a kerbal, who is not in an ordinary hold with a slot (the walk up to that clock does not know of a later committed death and makes him a slot, which is saved); a last recalculation that threw partway; or, unless a flight tree defers the stock patch now, a last recalculation whose patch was deferred or a stock pool that moved since the last patch. A crew hold that ends in flight is released at its time by its own check (`ParsekFlight.ReleaseKerbalHoldsAtFlightClock`), as at the Space Center; a release whose recalculation throws is not repeated every frame, only after another recalculation or at the next row. One slot result differs from recalculating at the row: a kerbal whom a committed flight rescues and who already has a saved slot gets his next stand-in when the rescue flight ends, not at his assignment row while he is still stranded, which is the stranded rule (nobody stands in for him until then).

**Passing a row its own event recalculated (1.0.6, todo LEDGER-RECOVERY-RECALC-PER-SUBJECT).** A deployed experiment's result is booked by a live event at the current clock, and that event recalculates at once. The clock cursor then finds the new row between its last cutoff and the clock, and used to recalculate the same ledger again. `LiveBookedRows` (memory only) marks the rows such an event books; a stretch that holds only marked rows a finished recalculation has reached since is passed, in FLIGHT together with crew assignments (`ClockPassesCrewRowsOnly`), at the Space Center and in the Tracking Station alone (`ClockPassesRecalculatedRowsOnly`). Every other row in the stretch and every other reason above keeps the recalculation, and so do: a later recalculation at an earlier clock (it took the row out again), a recalculation still held by an open batch, a ledger held-through UT still set, and the last row of the ledger unless the event's own recalculation had no cutoff and no row changed since.

**Ledger walks in a Mission Rewatch visit (1.0.6, todos LEDGER-CLOCK-CROSSING-STALL and REWATCH-ATMO-ENTRY-RECALC).** Game rule: a rewatch shows the mission, and the career it runs in is thrown away when it ends, so money, science, reputation and world firsts that other flights earned at that moment are not booked one by one while you watch. In a visit the flight clock therefore also passes the rows that only move a pool or record a world-first (`LedgerOrchestrator.ClockPassesCrewAndPoolRows`, pure `IsPoolOrWorldFirstRow`: science, funds and reputation earned, reputation lost, stock pool adjustments, milestones), and a result a deployed station sends is booked without a recalculation (`TryRecordKscScienceSubject`). The next recalculation of the visit reads the whole ledger up to its clock and applies them together; its patch reads none of them as a leak, because the stock pool reference holds a row that was ahead of the clock at the last patch as one stock never applied. Everything that changes the world keeps its own instant: a building, contract, crew, tech or strategy row, a due deadline, the end of a crew hold, the ledger's last row, a clock that moves back. Reason: in the owner's rewatch of 2026-12-23, at least 44 of 49 recalculations crossed only such rows and crew assignments, each stopping the picture for 40 ms or more. The walks that are left (a crossed row, a warp exit, a crew hold release) run the same in a rewatch visit, with the same result: every sub-step still runs (the crew rows' pass rule, the crew hold release, the crossed building rows hook). Only their per-row Verbose lines are off (`ParsekFlight.RunFlightClockLedgerWalk`, `ParsekLog.VerboseQuietScope`; Info, Warn and Error still write), because the visit's career is thrown away by the return's verified folder restore and cold load and no reader needs them. Two Info lines bound each such walk (`Mission Rewatch visit: ledger walk starts reason=...`, `... ended reason=... in X ms`): the offline ledger audit closes a walk on the start line, since the Verbose lines it otherwise reads as walk boundaries are off. Outside a rewatch the lines stay.

**Outside a rewatch every other row keeps its own recalculation (decided 2026-12-24, todo LEDGER-CLOCK-CROSSING-STALL).** That career is kept, so a pool row applied late could be seen, spent or saved: stock allows a quicksave in warp and writes its Funding, science and reputation nodes on its own schedule, so waiting for a later recalculation would need a flush ahead of every save, spend and live event. The bursts measured were all in a rewatch, so the plain rule stays: a committed row takes effect at its own instant.

### 15.6 Ledger ground-truth verification and apply-boundary tracing

Two shipped subsystems verify and observe the patch pipeline described above.

**Ledger ground-truth harness (non-circular).** `LedgerOrchestrator.RecalculateAndPatch` derives KSP state from the ledger; the ground-truth harness checks that derivation against KSP's own on-disk save rather than against live state after patching (which would be a tautology). Layer A is pure and headless-testable: `CareerSaveParser.Parse(ConfigNode)` independently parses a career `.sfs` GAME node (funds, science pool + per-subject, reputation, facility level fractions, contract guids, qualified milestone ids, per-vessel resource totals) into a `CareerSaveSnapshot`, and `LedgerGroundTruthDiff.Compare` diffs a `LedgerReconstructionSnapshot` against it per facet, producing a `LedgerDivergenceReport` (unit-tested in `LedgerGroundTruth{Parser,Diff}Tests.cs`). Layer B is the in-game `LedgerGroundTruthHarness` test (category `LedgerGroundTruth`, career + FLIGHT only): it quicksaves the live career, parses it via `CareerSaveParser`, runs a recalculation, and diffs the reconstruction against the parsed save. The seeded pools (funds/science/reputation) and guid-corroborated vessel-recovery consistency are hard-asserted; per-identity facets and phantoms are report-only by default. See `docs/dev/design-ledger-groundtruth-harness.md`.

**Ledger apply-boundary tracer (`LedgerTrace`).** Gated, event-driven observability for the code that rewrites career scalars every recalc (off by default behind the `ledgerTracing` setting). Unlike the map render tracer it has no per-frame probe: the read-back reconcile runs synchronously inside each `KspStatePatcher.Patch*`. Three tiers: a per-recalc structural snapshot (Tier A, one grep-stable `phase=Structural funds/science/rep/facilities/...` line emitted from `ApplyRecalculatedStateToKsp`); per-identity change lines (Tier B, keyed `resource|id`); and a read-back `ledger-vs-truth` anomaly (Tier C, `Warn`) via pure predicates comparing the patched-in target against the value actually read back from KSP. A monotonic `recalcSeq` stamps every line so one recalc burst is grep-sliceable. The same setting turns on the walk's own Verbose lines, one to three for each row of the career: with it off a walk prints `Ledger walk row lines off (ledgerTracing=False): rows=N` instead (`LedgerOrchestrator.RunWalkWithRowLinesGated`), because writing them was most of a recalculation's time in a long career.

---

## 6. Science Module

**Status:** Implemented (`GameActions/ScienceModule.cs`).

Science is the simplest resource module.

**Game mode applicability:** Not applicable in sandbox (all tech unlocked, no science tracking). Active in Science mode and Career mode with identical behavior in both.

### 12.1 KSP's science pipeline

1. Player uses a science instrument at a specific body + situation + biome.
2. KSP generates a `ScienceData` with a subject ID (e.g. `crewReport@MunSrfLandedMidlands`).
3. Player transmits (partial value, scaled by `transmitScalar`) or recovers the vessel (full value).
4. KSP adds science via `ResearchAndDevelopment.Instance.SubmitScienceData()`.
5. Value diminishes on repeat — the diminishing returns formula is roughly `nextValue = baseValue × subjectMultiplier × (1 − subjectScience / scienceCap)`.

### 12.2 Single subject cap

There is one `scienceCap` per subject. Both transmit and recover draw from the same pool. Transmitting depletes the subject by the awarded amount (post-scalar). Recovery depletes by the full awarded amount. There are no separate transmit and recovery budgets — all methods eat from the same cap.

The `scienceAwarded` value already has the transmit scalar baked in. It is the post-method number. No raw pre-transmit value needs to be tracked.

### 12.3 Science earning action schema

```
ScienceEarning
  ut:                double — when it happened
  recordingId:       string — which recording earned this
  subjectId:         string — full KSP subject string (e.g. "crewReport@MunSrfLandedMidlands")
  experimentId:      string — the experiment type (e.g. "crewReport")
  body:              string — e.g. "Mun"
  situation:         string — e.g. "SrfLanded"
  biome:             string — e.g. "Midlands"
  scienceAwarded:    float — what KSP actually credited (IMMUTABLE, never changes)
  method:            enum — TRANSMITTED | RECOVERED
  transmitScalar:    float — the experiment's transmission efficiency (0.0 to 1.0)
  subjectMaxValue:   float — total science this subject can yield (scienceCap)
```

`scienceAwarded` is immutable. Written once at recording time. What KSP reported. Never changes. Captured by `GameStateRecorder` during flight, converted to ledger entries on commit.

`effectiveScience` is derived. Always computed, never stored. What the ledger actually credits to the budget after applying subject caps against other recordings on the timeline. Recalculated from scratch every time the timeline changes.

Built (section 3.15 step 2): the row's `ut` is the capture UT, as a double. `GameStateEventConverter` dates each science earning at the moment stock paid it, so a transmission sorts by when it happened, not by when its recording ended. `startUT` keeps the capture moment and `endUT` the recording end. A subject with no capture UT stays at the recording end. A tagged capture after the recording's trajectory window (on-rails warp, or a tail trim that moved the end before an idle transmission) is dated at its capture UT too, with `startUT` and `endUT` collapsed onto the capture so the reconcilers read that moment; its owner is its capture tag, not its date (todo SCIENCE-AFTER-TRIMMED-ENDUT-DATED-EARLY: dated at the end it sorted before captures that really came first and could take the earliest-first subject cap from them after a rewind). Rows an older build filed at the end UT are not migrated; their capture survives only in the float `startUT`, and a tie with them is broken on `cseq` (3.7). A capture-dated row also carries `captureDated = True` (sparse, absent on an end-anchored row and on every row from before the key): the post-walk check compares such a row's science change at its own UT only. Its float span cannot say so in a late career, where one float step of `startUT` / `endUT` is 16 s at UT 2e8 and a capture-dated span collapses into the end-anchored shape, so the check would otherwise widen the window back over a neighbouring transmission of another row (todo POSTWALK-SCIENCE-WINDOW-FLOAT-SPAN).

`method` and `transmitScalar` serve the UI (showing the player "you transmitted this at 30% efficiency") but do not drive the recalculation math.

### 12.4 Science spending action schema

```
ScienceSpending
  ut:          double — frozen KSC time
  sequence:    int — order of unlock within that UT (0, 1, 2...)
  nodeId:      string — tech tree node ID (e.g. "survivability")
  cost:        float — science points spent
```

A paid research is captured from stock's `OnTechnologyResearched`. Game rule: research costs in the timeline what the game took. Stock takes the science (`RnDTechResearch`) right before that event, so an event with no such charge at the same moment is a node a mod opened for free (`RDTech.UnlockTech(true)`, for example Tree Toppler) and is filed as a free unlock, like the ones below (`GameStateRecorder.CaptureTechResearch`, todo MOD-FREE-TECH-UNLOCK-CHARGED). A node stock unlocks for free (`ResearchAndDevelopment.UnlockProtoTechNode`: a point-of-interest anomaly's tech gift, or the debug menu) fires no event, so `Patches/FreeTechUnlockCapturePatch.cs` captures it when the call takes the node from locked to Available outside Parsek's own replay, and the recorder files the same `TechResearched` event with `cost=0;free=1` (tagged to the live recording in flight, written to the ledger at once at the Space Center). The resulting row costs nothing and puts the node in every tech patch target whose cutoff reaches the gift, so the node is never lost for good when a rewind prunes the baseline holding it (todo FREE-TECH-NODE-LOST-AFTER-REWIND). Game rule: a rewind to after the gift keeps the node unlocked; a rewind to before it locks the node, like any research the clock has not reached, until the clock reaches the gift again, and then it unlocks (`BuildTargetTechIdsForPatch` takes baseline plus rows at or before the cutoff); a numbered row ahead of the clock does not block researching the node earlier (owner ruling 2026-12-06: the research is paid now, the gift is then not counted), an unnumbered one does, and the purchase state rule makes it a no-op when the walk already owns the node. A non-rewind discard of the flight re-homes the tagged free event as an untagged row (`IsIrreversibleLiveGameplayEvent`), since KSP keeps the node; a paid research is never on a flight and is not re-homed.

### 12.5 Science reservation system

Science uses the same cashflow reservation system as funds ("Reservation system" in the Funds section). Committed science spendings (tech node unlocks) — past, present, and future — constrain the amount that is spendable at the current UT. The player can only spend an amount that leaves the science balance non-negative from the current UT through the future committed ledger.

**Available science at any UT:**

```
currentScience(ut) = science balance after replaying actions with action.UT <= ut
projectedScience starts at currentScience(ut)
for each future science earning/spending in chronological order:
  projectedScience += futureScienceDelta

availableScience(ut) = max(0, min(currentScience(ut), every future projectedScience))
```

Note: this uses `effectiveScience` (post-cap derived values), not raw `scienceAwarded`. The recalculation must run an isolated full-timeline shadow walk first to compute future effective values, then the cutoff walk patches the current visible state and installs the projected available value.

**Why this is needed:** without reservation, a player who rewinds to a UT where only some earnings have accumulated could see a science balance that appears sufficient to unlock a new tech node, but existing future spendings may already need that current headroom.

```
Example without reservation:
  Recording A earns 30 at UT=500. Recording B earns 20 at UT=1000.
  Tech node at UT=1500 costs 45. Balance after walk: 5.

  Player rewinds, fast-forwards to UT=600. Running balance: 30 (only A's earnings).
  Player sees 30 science, unlocks 25-cost node. Allowed.
  Walk: UT=500 +30, UT=600 -25, UT=1000 +20, UT=1500 -45 → -20. DEFICIT.

With reservation:
  Current at UT=600: 30.
  Project future: UT=1000 +20 -> 50, UT=1500 -45 -> 5.
  Minimum from now forward is 5, so availableScience(UT=600)=5.
  A 25-cost node is blocked.

Future earnings can cover future spendings before they happen:
  Current at UT=600: 30.
  Future earning at UT=1000: +40, future tech at UT=1500: -45.
  Projected balances: 30 -> 70 -> 25.
  Minimum from now forward is 25, so availableScience(UT=600)=25.
  Future earnings did not raise available above the current 30, but they did reduce the reservation needed for the future tech node.
```

**At KSC spending time:** the ledger checks `availableScience(currentUT) >= cost` before allowing a new tech node unlock. If insufficient, the unlock is blocked.

**UI patching:** Parsek patches KSP's R&D science balance to show `availableScience(currentUT)` clamped to 0, not the raw running balance. The player sees what they can actually spend right now. Hovering the stock science widget shows the breakdown in the currency tooltip (`CurrencyReservationOverlay`): Total, Reserved, a Short by line when the committed future overdraws the balance, and a Debt line while one is outstanding.

### 12.6 Science recalculation

The timeline can have multiple recordings that collected science from the same subject. Each recording's `scienceAwarded` was computed by KSP in isolation (the player may have rewound to a fresh save state between recordings). The sum of `scienceAwarded` across recordings can exceed the subject's maximum. The recalculation prevents this.

```
RecalculateScienceTimeline():
  1. Reset every subject's creditedTotal to 0.
  2. Reset runningScience to 0.
  3. Collect ALL science actions (earnings + spendings) from ALL committed recordings.
  4. Sort by (UT, type [earning before spending], sequence).
  5. Walk forward:

     For each action in sort order:
       if EARNING:
         subject = SubjectLedger[action.subjectId]
         headroom = subject.maxValue - subject.creditedTotal
         action.effectiveScience = min(action.scienceAwarded, headroom)
         subject.creditedTotal += action.effectiveScience
         runningScience += action.effectiveScience

       if SPENDING:
         if the walk already owns the tech (3.15 step 6): not counted
         else:
           runningScience -= action.cost   (below 0 is a science debt)
           action.affordable = true        (the tech stays researched)
```

Chronological order on the timeline determines priority. Earlier recordings get full credit. Later recordings get the remainder. If a recording is added to the past (player rewinds and commits a new mission), the recalculation gives it priority and reduces later recordings' effective values. Owner ruling 2026-10-26 (lane SCI-1): this is intended, the same rule as stock's per-subject value, and it is not a retroactive loss: the never-reduce rule protects the career total (never lower, never paid twice), not which recording holds a subject's credit, and an unrecorded re-run after a rewind is paid in full by stock because the committed row is still ahead of the clock.

The `affordable` flag on a spending action means "researched by the walk": it is true on every row the walk charged, in full or into debt, and on a row it did not charge because it already owns the tech.

**Built (section 3.15 step 6, owner ruling 2026-10-26).** A committed tech the walk can no longer pay is charged into a science debt like a funds row (section 3.13 part 4): it stays researched, the running science goes below 0, the write is floored at 0, and later earnings repay the debt before the pool rises. Until step 6 such a tech was not deducted and `KspStatePatcher.ShouldRefuseUnaffordableRelock` kept it researched, so it cost nothing; that guard stays as a backstop and a walked row no longer arms it. Paths that leave a committed tech short after a rewind: credit moving between two flights of one subject now that rows are dated at capture time (step 2), a strategy's science cut moving out of its window, and take-back after a spend when auto-merge is off, a test setting (step 5). A tech the walk already owns at its (UT, `cseq`), bought by a purchase captured after it, is not charged again (`PurchaseAlreadyOwned`).

### 12.7 Verified scenarios

**Basic earning and retroactive priority:**

```
Subject: crewReport@MunSrfLandedMidlands, scienceCap = 15

Step 1: Player flies T1 at UT=1000, earns 10. Commits.
  Recalculate: T1 effective = 10. Total = 10.

Step 2: Player rewinds to UT=500. Flies T0 at UT=700, earns 10. Commits.
  Recalculate (sorted by UT):
    T0 at UT=700:  headroom=15, effective=10, credited=10
    T1 at UT=1000: headroom=5,  effective=5,  credited=15
  Total = 15.

Committing T0 retroactively reduced T1's effective from 10 to 5.
Total correctly capped at subject maximum of 15.
```

**Mixed transmit/recover:**

```
Subject scienceCap = 10

Step 1: Fly at UT=1000, transmit. KSP awards 3. Commit.
  UT=1000: headroom=10, effective=3, credited=3. Total=3.

Step 2: Rewind to UT=300, fly at UT=500, transmit. KSP awards 3. Commit.
  UT=500:  headroom=10, effective=3, credited=3
  UT=1000: headroom=7,  effective=3, credited=6. Total=6.

Step 3: Rewind to UT=100, fly at UT=200, recover. KSP awards 10. Commit.
  UT=200:  headroom=10, effective=10, credited=10
  UT=500:  headroom=0,  effective=0,  credited=10
  UT=1000: headroom=0,  effective=0,  credited=10. Total=10.

Recovery at UT=200 consumes the entire cap.
Both transmissions remain on the timeline (scienceAwarded is immutable)
but their effectiveScience drops to 0. Correct.
```

**Earnings with interleaved spending:**

```
Subject scienceCap = 10 for subjectA. Tech node costs 8.

Step 1: Fly at UT=1000, recover subjectA, earn 10. Commit. Balance=10.
Step 2: Unlock tech node at UT=1500, cost 8. Balance=2.
Step 3: Rewind to UT=100, fly at UT=200, recover same subjectA. Commit.
  Walk:
    UT=200:  effective=10, balance=10
    UT=1000: effective=0 (cap hit), balance=10
    UT=1500: affordable (10 >= 8), balance=2.
  Earnings shifted between recordings but total held. Spending still valid.
```

**Reservation blocks new spending on rewind:**

```
Recording A earns 30 science at UT=500. Recording B earns 20 at UT=1000.
Tech node at UT=1500 costs 45. Balance after walk: 5.

Player rewinds, fast-forwards to UT=600.
  Current science at UT=600: 30 (recording A only).
  Future projection: UT=1000 +20 -> 50, UT=1500 -45 -> 5.
  Available: min(30, 50, 5) = 5.
  Player cannot unlock a node costing more than 5. Correct.

Player fast-forwards to UT=1100.
  Current science at UT=1100: 50 (both recordings).
  Future projection: UT=1500 -45 -> 5.
  Available: min(50, 5) = 5.
  Player can unlock a node costing up to 5. Correct.
```

If the future earning happens before the future spending, it preserves current headroom:

```
Current UT=600. Current science: 100.
UT=1000: Future science earning +80.
UT=1500: Future tech unlock -80.

Projected balances: 100 -> 180 -> 100.
Available science at UT=600: 100.
```

### 12.8 Edge cases

**Multiple collections within one recording.** A player transmits an experiment during a mission, then recovers the vessel with the same experiment still onboard (some instruments are rerunnable, or they ran the experiment again after transmitting). KSP treats these as separate `SubmitScienceData` calls with separate awards. The ledger captures them as two `ScienceEarning` rows with the same `subjectId` and `recordingId` but different UTs. The hard-cap walk handles this naturally — they're just two entries in the sort order.

**Hard cap vs KSP's diminishing curve.** The recalculation uses a hard cap (`scienceCap`) rather than simulating KSP's asymptotic diminishing returns curve. This is conservative — it may sometimes credit slightly more than KSP's curve would in a sequential playthrough, but never more than `scienceCap`. Simulating the exact curve would require replacing the clean hard-cap walk with curve simulation across recordings, adding significant complexity for marginal accuracy. The hard cap is correct in the way that matters: no overcredit, no paradox.

**Research and Development building.** On rewind or fast-forward, Parsek patches the R&D state to the current UT. Tech nodes whose `ScienceSpending` action is after the current UT are locked again in the player-facing research tree, even though their future spending remains on the committed ledger for projection. Only technology available at or before the current UT should appear unlocked. A node researched in the loaded save that no ledger row of any state names (researched while Parsek was not installed, or by anything else stock does without a row) is kept with its purchased parts, not locked again: nothing on the timeline researches it later, so no rewind is taking it back, and only the loaded save can say when it was researched (`KspStatePatcher.ResolveTechRelockOutcome`, `KeptUnclaimed`; one Info line `PatchTechTree: kept-unclaimed-researched` per patch that keeps any). A research made during a flight is covered by the same rule without a gap in stock: stock researches only at the Space Center (written untagged, a row at once), and a free in-flight unlock (an anomaly's tech gift) is re-homed as a zero-cost `ScienceSpending` row by a non-rewind discard (`LedgerOrchestrator.IsIrreversibleLiveGameplayEvent`), while a rewind or Re-Fly discard reloads a save whose R&D does not hold the node. The one open path is mod-only: a mod that researches a PAID node during a flight files a flight-tagged `TechResearched` event, and a non-rewind discard drops it without a row, so the node stays researched while the science pool, patched from the ledger, no longer shows the spend (before the keep rule the next tech patch re-locked it). Closing it needs the discarded node ids carried to the next tech patch across a process restart (a new persisted field), so it is left open and documented here. The Science Archive tab also reflects the recalculated timeline: Parsek patches per-subject collected totals via `KspStatePatcher.PatchPerSubjectScience`, so progress bars correctly account for retroactive recordings.

---

## 7. Funds Module

**Status:** Implemented (`GameActions/FundsModule.cs`).

**Game mode applicability:** Not applicable in sandbox (unlimited funds) or Science mode (no funds tracking). Active in Career mode only.

### 5.1 KSP's funds system

Funds are the monetary currency of Career mode. They are a simple linear balance — no diminishing returns curve, no per-subject caps. +50,000 funds is always +50,000, regardless of current balance.

Career mode starts with an initial fund balance (default 25,000 at Normal difficulty, configurable). This is the seed value for the ledger.

### 5.2 Seeded balance

Unlike science (which starts at 0), funds start at a non-zero value determined by the career difficulty settings. The ledger must be seeded with the actual starting funds from the save file — this value varies by difficulty preset (Easy, Normal, Moderate, Hard) and can be customized by the player or mods.

```
FundsInitial (seed — not a player action)
  initialFunds:   double — extracted from the save file at career creation
```

The seed is extracted once when Parsek first initializes on a career save. It is immutable. Parsek must not assume a default value — it reads whatever the save file reports as the career starting funds. The three seed amounts (`initialFunds`, `initialScience`, `initialReputation`) are stored as doubles under the same keys: a float rounded a large funds pool by up to its last float step. A seed an older build wrote as a float string parses to the decimal it wrote (within half a step of its ninth significant digit, under 0.01 funds below 10M), so the funds patch moves an older save's pool by at most that once, with no guard clamp and no stock pool adjustment (seeds are not stock pool rows). The reputation walk still starts from the float stock holds.

### 5.3 Earning sources

Fund earnings come from multiple first-tier modules:

- **Milestones**: `fundsAwarded` from effective milestone achievements (first-tier, flows into funds walk).
- **Contracts**: completion rewards, advance payments on acceptance.
- **Vessel recovery**: percentage of vessel part costs returned based on distance from KSC. KSP calculates the recovery value; the ledger stores it as immutable.
- **Other**: miscellaneous KSP events that award funds.

All earning values are immutable — what KSP reported at recording time. No curve or diminishing returns.

### 5.4 Spending sinks

- **Vessel construction**: the ship's cost, charged when it rolls out. The flight's first recording takes the row over at commit (15.10).
- **Facility upgrades**: KSC building level purchases. KSC spending action.
- **Facility repairs**: repair cost after building destruction. KSC spending action.
- **Kerbal hiring**: crew recruitment costs. KSC spending action.
- **Contract penalties**: funds deducted on contract failure or cancellation.
- **Strategy costs**: the setup cost at activation, and the funds a strategy converts into something else (chapter 13).

### 5.5 Fund action schemas

```
FundsEarning (recording-associated or first-tier-derived)
  ut:             double
  recordingId:    string or NULL — NULL if derived from milestone/contract action
  fundsAwarded:   float — amount earned (IMMUTABLE)
  source:         enum — CONTRACT_COMPLETE | CONTRACT_ADVANCE | RECOVERY |
                         MILESTONE | OTHER

FundsSpending (recording-associated or KSC spending action)
  ut:             double
  sequence:       int — order within same UT (for KSC spendings)
  recordingId:    string or NULL - the flight's first recording for a committed vessel build, NULL for a rollout not committed yet and for KSC spendings
  fundsSpent:     float — amount spent (IMMUTABLE)
  source:         enum — VESSEL_BUILD | FACILITY_UPGRADE | FACILITY_REPAIR |
                         KERBAL_HIRE | CONTRACT_PENALTY | STRATEGY | OTHER

FundsInitial (seed — created once at career start)
  ut:             0 (always)
  initialFunds:   double — extracted from the save file at career creation

ScienceInitial (seed — handles mid-career Parsek install)
  ut:             0 (always)
  initialScience: double — extracted from ResearchAndDevelopment.Instance.Science

ReputationInitial (seed — handles mid-career Parsek install)
  ut:             0 (always)
  initialRep:     double — extracted from Reputation.Instance.reputation
```

### 15.6 Reservation system

Funds use a cashflow reservation system to prevent overspending when the player rewinds to an earlier UT. Committed spendings on the timeline — past, present, and future — constrain the amount spendable at the current UT. The player can only spend an amount that leaves the fund balance non-negative from the current UT through the future committed ledger.

**Available funds at any UT:**

```
currentFunds(ut) = fund balance after replaying actions with action.UT <= ut
projectedFunds starts at currentFunds(ut)
for each future fund earning/spending in chronological order:
  projectedFunds += futureFundsDelta

availableFunds(ut) = max(0, min(currentFunds(ut), every future projectedFunds))
```

The key insight: future committed spendings reserve current funds only to the extent the future cashflow would otherwise dip below the current balance. Future earnings cannot increase what the player can spend now above `currentFunds(ut)`, but future earnings that occur before future spendings can cover those spendings without reserving current funds.

**At commit time:** nothing is checked; a commit is never refused for funds (`LedgerOrchestrator.CanAffordFundsSpending` has no caller). A vessel's cost is checked before it flies instead: every launch control (the editor Launch button, the Space Center craft picker and the launch-site buttons, with stock's `CanAffordLaunchTest` as the backstop) refuses a launch whose cost would dig into the reservation (section 3.13 part 3).

**At KSC spending time:** the ledger checks `availableFunds(currentUT) >= cost` before allowing facility upgrades, kerbal hires, or other KSC purchases.

**Owner rulings 2026-10-21 (section 3.13, built in 0.10.6):** the KSC check above is enforced at the stock control (greyed with the reason, backstop refusal), launch costs included, instead of advisory; and a funds loss nobody could reserve stops at the reserved floor, with the rest carried as a debt. The 2026-10-21 hold of every open contract's fail penalty while a committed cost lies ahead was removed by owner ruling 2026-12-09: only committed costs are reserved. (A KSC supply-route dispatch funds gate built earlier that day was removed in 0.10.6 with all route money, todo LOGISTICS-WITHOUT-MONEY.)

### 15.7 Why available can appear low or zero at early UTs

After committing multiple recordings, the future cashflow may need some or all of the funds available at an early UT. This is not a bug: each spending was individually valid when committed. But viewed from an earlier UT, a future spending before the future earnings that cover it can reserve current headroom.

```
Example:
  UT=0:    Seed 25k.
  UT=100:  Earn 50k (milestone). Balance: 75k.
  UT=200:  Spend 30k (vessel). Balance: 45k.
  UT=500:  Earn 40k (contract). Balance: 85k.
  UT=600:  Spend 60k (facility). Balance: 25k.

  Player rewinds to UT=0.
    Projected balances: 25k -> 75k -> 45k -> 85k -> 25k.
    Available at UT=0: 25k.

  Player fast-forwards to UT=150 (after milestone).
    Projected balances: 75k -> 45k -> 85k -> 25k.
    Available at UT=150: 25k.

  Player fast-forwards to UT=550 (after contract).
    Projected balances: 85k -> 25k.
    Available at UT=550: 25k.

  If the facility spend at UT=600 were 100k instead:
    Projected balances from UT=0: 25k -> 75k -> 45k -> 85k -> -15k.
    Available at UT=0: 0; the timeline is overcommitted and new spendings are blocked.
```

The available value is clamped to 0 in the KSP UI. The player sees "no funds available" rather than a negative number. Hovering the stock funds widget shows why in the currency tooltip (`CurrencyReservationOverlay`): Total and Reserved (the widget shows Total minus Reserved), a Short by line when the committed future overdraws the balance, and a Debt line while one is outstanding.

### 15.8 Funds recalculation

Funds is a second-tier module. It runs after first-tier modules (Milestones, Contracts) have set their effective flags.

```
RecalculateFunds():
  runningBalance = initialFunds

  For each fund-affecting action in UT order:
    if EARNING:
      if source == MILESTONE:
        check milestone module's effective flag
        if effective: runningBalance += fundsAwarded
      else:
        runningBalance += fundsAwarded

    if SPENDING:
      action.affordable = (runningBalance >= fundsSpent)
      runningBalance -= fundsSpent                // charged either way

  // Available at a cutoff UT is derived by replaying future fund deltas from
  // runningBalance(ut) and taking the minimum projected balance.
```

The `affordable` flag says whether the balance covered the cost at that moment. On one timeline it is always true. After a rewind a new loss can leave a committed cost short: the cost is charged anyway, the balance goes below 0 as a debt that later gains repay (section 3.13 part 4), and the flag is false. That is a designed state, not a fault.

**Implementation handles more action types:** Beyond `FundsEarning` and `FundsSpending`, the walk also processes: `ContractAccept` (advance payment), `ContractComplete` (rewards, using TransformedFundsReward, see 11.4 "Transforms during recalculation"), `ContractFail`/`ContractCancel` (penalties), `FacilityUpgrade`/`FacilityRepair` (costs via FacilityCost field), `KerbalHire` (hiring cost), and `StrategyActivate` (setup cost). All spending-type actions are included in the reservation total.

### 15.9 UI patching

After every recalculation that patches KSP state, Parsek sets KSP's fund display:

- `Funding.Instance.Funds` is set to `availableFunds(currentUT)`, not `runningBalance(currentUT)`. The player sees what they can spend now, not the gross balance.
- The currency hover tooltip over the stock funds and science widgets (`CurrencyReservationOverlay`) shows the breakdown: Total, Reserved, and Short by / Debt lines when they apply. Reputation reserved for a later strategy cost is not taken off the display: the widget shows the real value and gets no tooltip, and only the clicks that would spend it are refused (section 3.13 part 2).

This means the KSP toolbar funds display always reflects what the player can actually spend on a new vessel or facility. No surprises.

### 15.10 Vessel build cost — when and how

KSP deducts the vessel cost when the ship rolls out:

- The cost goes to the ledger at that moment, as a `FundsSpending` with `source=VESSEL_BUILD`, stock's own amount and no recording.
- When the flight is committed, its first recording takes the row over.
- A discarded flight keeps the cost under no recording, because the rocket was paid for. A stock revert to the editor gives the money back and removes the row; a revert to launch keeps both, because the ship stays on the pad.
- A rewind to before the launch of a ship that still stands on its pad, never flown, takes the ship away and removes the row: nobody gets that ship, so nobody pays for it (2027-01-01).

The player doesn't choose the cost — it's determined by the parts on the vessel. KSP calculates it. The ledger stores it as immutable.

### 15.11 Vessel recovery — earning on return

Game rule: every vessel recovery pays exactly what stock paid, however small (cheap debris, an EVA kerbal, a small probe), and is filed under the recorded flight of the vessel it recovers, so rewinds, Re-Flys and merges keep it. Funds a strategy converts from recovered science (Patents Licensing) are that strategy's own entry, never counted as the recovery (`RecoveryPayoutScope`, PR #2317, archived todo SMALL-RECOVERY-FUNDS-ERASED-IN-REFLY).

When a vessel is recovered, KSP returns a percentage of the vessel's part costs based on distance from KSC (closer = higher percentage). The recovery value is:

- Captured by KSP's `OnVesselRecoveryProcessing` callback.
- Captured during the recording.
- Extracted into the ledger as a `FundsEarning` with `source=RECOVERY` on commit.
- The earning UT is the recovery UT.

The recovery percentage formula is KSP's domain — the ledger stores only the final awarded amount.

**Implementation note: which recording carries a recovery, and when (2026-09-27).** There are two producers of the `FundsEarning(Recovery)` row, and which one fires depends on whether the flight is still pending when stock recovers the vessel:

- Pending tree (manual merge: the merge dialog waits at the Space Center, so `onVesselRecovered` fires first). `UpdateRecordingsForTerminalEvent` stamps the pending leaf `Recovered`, and `CreateVesselCostActions` pairs the `FundsChanged(VesselRecovery)` event into the row at commit.
- Committed recording (auto-merge on, the shipping setting: an in-flight Recover commits the tree at the scene change with the situation terminal, usually Landed, BEFORE stock recovers the vessel at the Space Center; and every Tracking Station recovery of an older flight). Committed recordings are never re-stamped by a terminal event, so the terminal stays Landed / Orbiting. `onVesselRecovered` writes the row directly (#444, `LedgerOrchestrator.OnVesselRecoveryFunds`, tagged by `PickRecoveryRecordingId`) plus one `KerbalRecovered` row per recovered kerbal (see the 9.3 recovery note) and one `VesselRecovered` row per owning recording (next paragraph).
- A stage the StageRecovery mod recovers in the background (owner ruling 2026-12-10, todo ABANDONED-STAGE-STAGERECOVERY-DOUBLE-PAY). The mod pays the stage's value itself, through `Funding.AddFunds(..., VesselRecovery)` inside the stock deletion, and fires `onVesselRecovered`; with the mod loaded the stage's live-tree recording ends `Recovered` at that moment (finalization design edge case 28), and the commit pairs the mod's own unnamed `FundsChanged(VesselRecovery)` as the stage's recovery row, like the pending-tree producer. The stage is then no Unfinished Flight, so no Re-Fly and stock recovery of a re-flown copy can pay for it a second time. Two stages recovered in the same frame both pair the latest unnamed payment (the totals stay right). A stage already committed `Destroyed` before this, and FMRS, are left open.

Both producers read stock's `FundsChanged(VesselRecovery)` event, and only stock's payout may be taken for it. KSP 1.12.5 (decompiled) pays a vessel's recovery value in one place, `Funding.onVesselRecoveryProcessing`, with one `AddFunds(value, VesselRecovery)`; a strategy's effect on another currency's query under the same reason (Patents Licensing turning a recovered subject's or a lab's science into funds) fires its own `FundsChanged(VesselRecovery)` from `Funding.OnCurrenciesModified`, and that yield is already a `FundsEarning(Strategy)` leg. `Patches/RecoveryPayoutScopePatches.cs` scope both methods (`RecoveryPayoutScope`; only a query with no funds input of its own opens the funds-effect scope, so a mod's own `AddFunds(x, VesselRecovery)` stays a pairable payout): inside the payout, the recorder keeps a positive change of any size (`GameStateRecorder.IsFundsDeltaBelowThreshold`), so a recovery worth less than 100 (cheap debris, an EVA kerbal, a small probe) is one exact row like any other; without it the payout lived only as an untagged pool adjustment on a measured patch, and an authoritative patch (every patch of a Re-Fly session, a rewind, a merge) wrote the pool back to the ledger target and erased it (archived todo SMALL-RECOVERY-FUNDS-ERASED-IN-REFLY). Inside the funds-effect scope only, the change keeps the 100 floor and, when recorded, carries the `notPayout=strategyEffect` detail, which no recovery pairing, dedup repair or commit-time recovery row takes and which claims no payout context. Outside both scopes (a mod's own `AddFunds`, or patches that did not apply) a change is handled as before: the 100 floor, and it pairs if it is a gain. A loss never pairs (a mod's charge for a recovered part, ScrapYard with its funds setting on): it stays a pool adjustment, and the payout still gets its row. A commit that finds only such a loss writes no recovery row and does not guess one from the flight's last two points. The pairing skips only a known zero payout, and a career with no funds pool (Science, Sandbox) queues no deferred pairing request, since no payout event can follow.

**Implementation note: the Space Center's debris clean-up refund (2026-10-28, KSC-DEBRIS-CLEANUP-REFUND-UNLEDGERED).** When the Space Center loads, stock recovers debris landed in its grounds through `ProtoVessel.Clean` and pays a refund. Parsek's `onVesselRecovered` handler runs before stock's own listener on that event, so it sees no payout yet. A debris recovery with no payout is normally left unbooked (most never pay), but inside stock's recovery dispatch for that same vessel the payout is certain to follow in the same call, so Parsek waits for it and books one `FundsEarning(Recovery)` row at stock's amount; if the dispatch ends with no payout, the wait is dropped. The refund therefore belongs to the debris's own flight like any other recovery, never to an untagged pool adjustment.

**Implementation note: the launch clamps' refund (2026-12-27, LAUNCH-CLAMP-REFUND-UNLEDGERED).** Stock runs the same clean-up in the flight scene, on the clamps a launch leaves at the KSC. A vessel that no recording of the live or pending tree covers has no commit to book its refund, so inside stock's dispatch it is booked at once (`RecoveryDispatchScope.DecideOutsideTheFlight`, `ParsekScenario.ShouldBookRecoveryFundsInFlight`): one row at stock's amount, untagged unless a committed recording carries the vessel's launch guid or spawn pid. The dispatch runs inside the clock-cause scope of section 3.13, so the payout's event carries no tag and the running flight's commit check does not count it. A vessel the flight does record keeps the flight's tag and is booked by its commit. During a Re-Fly session no vessel counts as outside the flight: every attempt loads the clamps again and stock pays them again, so the payout stays tagged to the attempt and goes with it when it is cancelled.

**The same debris is paid for once (2026-12-29, REFLY-PAYS-CLEANED-UP-DEBRIS-TWICE).** Player rule: what stock pays for one clamp or one piece of debris counts once, however often the player goes back to before its clean-up; when the amounts differ the larger one stands. Every load to before the clean-up (a Re-Fly, its Discard, a plain rewind) puts the debris back, and stock pays for it again. The refund's row therefore names the piece by the `flightID` of its root part (`GameAction.RecoveredPartId`, key `recoveredPart`, an additive key), which stock draws at launch and saves with the part, so it is the same after every load; the vessel's own id and `persistentId` are not. Rows of one piece are counted once by the rule of mission and mod income (`LiveOnlyIncome.Absorb`, "Count it once" above section 4). Only debris that no recording covers gets the name: a recorded vessel's recovery belongs to its recording. A Re-Fly that is merged books the refunds of its own attempt at the merge as such untagged rows (`LedgerOrchestrator.AddUncoveredDebrisRefundActions`), so they no longer come back as a pool adjustment beside the first refund. The Timeline lists each row at the amount stock paid. Rows written before this have no name and are never matched. Tests: `LaunchClampRefundTests`.

**Implementation note: the `VesselRecovered` row (owner rulings 2026-10-03).** The funds row needs stock's `FundsChanged(VesselRecovery)`, which a sandbox save never raises, and the `KerbalRecovered` row needs crew aboard, so an uncrewed sandbox recovery of a vessel Parsek spawned left no trace and the next flight scene's `RunSpawnDeathChecks` respawned it. Every PLAYER recovery (Tracking Station, KSC marker, flight Recover, kRPC) of a vessel that continues a committed recording therefore writes one non-economic `VesselRecovered` ledger action per owner, in every game mode (`LedgerOrchestrator.OnRealVesselRecovered`, called from `ParsekScenario.OnVesselRecovered`): the owners are `CrewRecoveryReservationClose.SelectOwnerRecordings` over the committed ERS (a POSITIVE launch-guid match, a genuine Parsek spawn pid, or the link row its spawn or its resumed flight wrote; one owner per tree, the latest end at or before the recovery), so a recording the pending tree still owns gets none (its own terminal stamp records the recovery). Deduplicated per owner recording. Parsek's own programmatic recoveries run under `SuppressionGuard.Crew()` and write none, and neither do ghost-map vessels or rewind strips. The row moves no pool (not resource-impacting), never strict-blocks a supersede, is retired with its owner by a Re-Fly supersede (`TombstoneEligibility.IsSupersedeTombstoneEligible`), and gets no Timeline entry (it is spawn evidence; on a career save the funds row already shows the recovery). It is read by `RecoveredRecordingEvidence` with no UT filter, so the recording's vessel never spawns again, also after a rewind to before the recovery; and `RunSpawnDeathChecks` treats a vanished spawned vessel whose recording reads recovered as a recovery, clearing the spawn claim without counting a death.

**Implementation note: a put-back ship is found without its spawn pid (2026-12-31, S2-G1).** Player rule: *a ship Parsek put back is recovered or terminated on the record of its flight, and once.* A spawned ship has a pid and launch guid of its own, and a rewind onto a save that holds an earlier end spawn than memory's stamp keeps the ship and clears the stamp. What still ties the two is the `LINK` row the spawn wrote (names design 6.1). `VesselLaunchIdentity.PutBackFromGuid` reads that one row, a `Spawn` or `Resume` one, from the live guid to the recorded one and never further or backwards; an `UndockReturn` row does not count, since a ship that leaves a dock belongs to the flight that undocked it. The owner selection (ship, crew and termination rows) and `PickRecoveryRecordingId` (money, science, XP; `path=spawn-link`, after `launch-guid` and `spawn-pid`, before the name) both read it. The rewind hold does too: a put-back ship in the save whose flight is over and which is recovered or terminated after the rewind is held as a ghost until that date (`ReFlyInvokeHold.IsPutBackShipGoneLater`), so it is neither recovered nor paid a second time. One with no such row stays real where it stood.

**Implementation note: the `VesselTerminated` row (2026-11-17).** A Tracking Station Terminate or Delete (stock fires `onVesselTerminated` only from `SpaceTracking.OnVesselDeleteConfirm`, never from a recovery; the mod Haystack fires it from its own Terminate button, in flight and at the Space Center too) of a vessel that continues a committed recording writes one `VesselTerminated` row per owner (`LedgerOrchestrator.OnRealVesselTerminated`), built exactly like the `VesselRecovered` row above: same owners, same keys, same suppression, dedup, supersede retirement and no Timeline entry, and no pool moves. It is read by `RecoveredRecordingEvidence.IsTerminatedByLedgerRow` (no UT filter): the spawn decision rejects the recording and `RunSpawnDeathChecks` clears its spawn claim without counting a death, so the vessel is not spawned again. It is NOT recovery evidence. Its crew side is the termination closure in 9.3. Todo SPAWNED-VESSEL-TERMINATED-RESPAWNS. A vessel the running flight records in the background and has not committed gets no row: its recording ends there, Destroyed and with no snapshot (`ParsekFlight.EndTerminatedVessel`), as a flight that waits for its merge does.

**Implementation note: the `VesselDestroyed` row (2026-12-23, S2-G1).** A ship a committed recording left in the world that another flight destroys gets one `VesselDestroyed` row per owner recording, read as the same evidence as a `VesselTerminated` row (`RecoveredRecordingEvidence.IsTerminatedByLedgerRow`): never spawned again, held as a ghost until the row's UT after a rewind. Unlike the two rows above, its `recordingId` is the recording of the ship that DID it (the running flight's nearest one, not the one the player controls) and `lostRecordingId` names the lost ship's own recording, so the row follows that ship's flight: a revert or a dropped flight never files it and a Re-Fly of the ship that did it retires it. No row while a piece of the lost ship with crew or a command part stands. It comes from a tagged `VesselDestroyed` game-state event through the ordinary commit; with nothing recording and no flight awaiting its merge it is written at once (`LedgerOrchestrator.OnUnrecordedFlightDestroyedVessel`). An optimizer or Re-Fly split and a merge of the lost ship's recording move `lostRecordingId` with the piece that holds the ending (`Ledger.RetagLostRecordingId`). No Timeline entry and no pool moves. It names the crew that died with the ship and ends the crew's holds (9.3, 2026-12-30). The rule and what counts as a loss: `parsek-flight-recorder-design.md` section 12.9.6.

**Implementation note: the `VesselDamaged` row (2026-12-30, S2-G1).** A ship a committed recording left in the world that loses parts to another flight and stands on gets one `VesselDamaged` row per owner recording and hit, with the keys of the `VesselDestroyed` row and one `lostPart` key per lost part's flight id. Tagged, filed, retired and moved with the pieces of a cut recording exactly as that row is. It is no evidence that the ship is gone: it dates when the ship stops being a ghost after a rewind and names what the put-back copy lacks (`EffectiveState.LastDamageUTLive`, `LostPartUidsLive`). Its crew keys name only the kerbals who died in the lost parts, and it ends the holds of those alone (9.3). No Timeline entry and no pool moves. An older build keeps the row verbatim as an unknown type. Rule: `parsek-flight-recorder-design.md` section 12.9.6.

So the ledger, not the terminal state, is the one surface that records every recovery. Anything that asks "was this recording's vessel recovered after UT X" must accept either the `Recovered` terminal or a recovery row after X. The Re-Fly invoke hold (`ReFlyInvokeHold.Classify`, Step 3b of `RewindInvoker`, rewind design section 2.12 Rule 3) reads exactly that evidence: a vessel the Re-Fly puts back in the world whose recording (POSITIVELY the survivor's launch: pid and both launch guids) ended `Recovered` after the rewind cutoff, or carries a recovery row after it on a terminal that left the vessel in the world (not Destroyed / Docked / Boarded / Disassembled), is held back until that recovery, and its recovery rows stay. Before 2026-10-20 the same evidence drove `ResurrectionRetirementEligibility.Classify`, which tombstoned the recovery at invoke (todo REFLY-RESURRECTED-RECOVERY-STAYS-BANKED); that retirement ran outside any merge and outlived a Discard, and is gone, and the classifier with it (2026-10-31, REFLY-RETIREMENT-LEFTOVERS); `ResurrectionRetirementEligibility` now holds only the shared `VesselOutlivedTerminal` and `IsPositivelySameLaunch` predicates.

### 15.12 Verified scenarios

**Basic career with seeded balance:**

```
Seed: 25,000. 

UT=10:  Vessel build -5,000.   Balance: 20,000. ✓
UT=50:  Milestone +8,000.      Balance: 28,000.
UT=60:  Recovery +3,000.       Balance: 31,000.

Available at UT=100: 31,000 - 0 future spendings = 31,000.
Player can spend up to 31,000 on next vessel.
```

**Reservation uses the minimum projected balance on rewind:**

```
Seed: 25,000.

UT=10:  Vessel A -5,000.   Balance: 20,000.
UT=50:  Earn +8,000.       Balance: 28,000.
UT=60:  Earn +3,000.       Balance: 31,000.
UT=100: Vessel B -15,000.  Balance: 16,000.
UT=200: Earn +20,000.      Balance: 36,000.
UT=250: Earn +12,000.      Balance: 48,000.

Player rewinds to UT=50:
  Current funds at UT=50: 28,000.
  Future projection: -15,000 -> 13,000, +20,000 -> 33,000, +12,000 -> 45,000.
  Available: 13,000.
  Can build 10k vessel? Yes.
  Can build 20k vessel? No.
```

**Facility upgrade and kerbal hire interleaved:**

```
Seed: 50,000.

UT=50:  Vessel A -20,000.     Balance: 30,000.
UT=100: Earn +30,000.         Balance: 60,000.
UT=200: Vessel B -15,000.     Balance: 45,000.
UT=300: Earn +25,000.         Balance: 70,000.
UT=400: Vessel C -30,000.     Balance: 40,000.
UT=500: Earn +40,000.         Balance: 80,000.
UT=600: Hire kerbal -25,000.  Balance: 55,000.
UT=700: Facility -35,000.     Balance: 20,000.

Walk: all balances non-negative ✓.
Available at UT=0: min(50, 30, 60, 45, 70, 40, 80, 55, 20) = 20,000.
Available at UT=500: min(80, 55, 20) = 20,000.
```

**New recording adds earnings, expanding budget:**

```
Seed: 25,000. Existing timeline:
  UT=100: Earn +100,000. UT=500: Vessel -40,000. UT=1500: Facility -50,000.
  Current funds at UT=200: 125,000. Projected minimum: 35,000. Available at UT=200: 35,000.

Player rewinds to UT=200, commits rec_B (earns 30k contract, vessel costs 15k):
  New current funds at UT=300: 140,000.
  Future projection: old vessel -40,000 -> 100,000, facility -50,000 -> 50,000.
  Available at UT=300: 50,000.
  Net effect: +15,000 available (earned 30k, spent 15k).
```

### 15.13 No-delete invariant for funds

The no-delete invariant provides the same structural guarantee for funds as for other spendable resources:

- **Earnings are monotonically growing.** Adding a recording can only add earnings (and its own vessel cost). Existing earnings are never removed.
- **Spendings can grow.** Each new recording adds a vessel build cost. KSC spendings (facility upgrades, hires) are added independently.
- **Existing spendings are never invalidated.** Adding a recording may redistribute fund earnings (e.g. milestone credit shifting), but the total earned stays the same or increases. Spendings that were valid when committed remain valid.
- **New spendings are gated by the reservation system.** The player cannot add a spending that would create a deficit at any point on the timeline.

This is the same pattern as science (section 12.5). Both resources need the reservation system because the player can add new KSC spendings (tech nodes for science, facility upgrades and vessel builds for funds) that could create deficits without it.

### 15.14 Open questions

- **VAB/SPH editing sessions:** Does the ledger need to track vessel cost changes during editing (parts added/removed), or only the final cost at launch? Only the final cost at launch seems necessary — the ledger doesn't track what happened in the editor.
- **Vessel cost with recoverable parts:** If a vessel is partially recovered (some stages survived), does the recovery value need to account for which parts were recovered? KSP handles this natively — the ledger just stores the awarded recovery amount.
- ~~**Strategy conversions**~~ Built: each conversion is its own ledger row that follows the row that caused it (section 3.15 item 7, chapter 13).

---

## 8. Reputation Module

**Status:** Implemented (`GameActions/ReputationModule.cs`). The curve is stock's own, taken from the decompiled code (see "Resolved" at the end of this chapter).

**Game mode applicability:** Not applicable in sandbox or Science mode. Active in Career mode only.

### 6.1 KSP's reputation system

Reputation is a global score ranging from approximately -1000 to +1000. It affects gameplay in several ways:

- Higher reputation increases contract difficulty and rewards.
- More contract slots become available at higher rep.
- Strategy availability in the Administration building requires minimum rep thresholds.
- Low/negative rep can create a death spiral — bad contracts, low funds, hard to recover.

**Non-linear gain/loss curve.** KSP does not add reputation linearly. Gains diminish as reputation approaches the upper limit (1000) — a "+50 rep" reward might only add 45 at low rep but only 5 at high rep. Losses are asymmetrically harsher — the same magnitude of penalty has a larger impact than a gain. KSP's `AddReputation` method implements this by splitting amounts into small "grains" and tracing the curve incrementally.

The curve is in `ReputationModule.ApplyReputationCurve`, with the keyframes of stock's decompiled `Reputation` class.

### 6.2 Why the curve matters for recalculation

Unlike science (where `scienceAwarded` is the post-curve actual value), reputation rewards are context-dependent — the same nominal "+50 rep" produces different actual gains depending on the current rep level. When the timeline changes and events shift order, the running rep at each event's UT changes, which changes the effective rep for every subsequent event.

If the ledger only stored and summed nominal values, per-event effective values would be wrong. The player couldn't see "this milestone actually gave you 5 rep" vs "this one gave you 45 rep." The walk must simulate the curve to produce correct intermediate results.

### 6.3 Immutable vs derived values

**`nominalRep`** — immutable. The reward or penalty amount as defined by KSP's contract/milestone configuration. Written once, never changes. This is the number KSP would display as the reward before applying the curve.

**`effectiveRep`** — derived. The actual reputation change after applying the gain/loss curve against the running rep at that UT. Recalculated from scratch every time the timeline changes.

### 6.4 Reputation action schemas

```
ReputationEarning (recording-associated or first-tier-derived)
  ut:             double
  recordingId:    string or NULL — NULL if derived from a milestone/contract action
  nominalRep:     float — reward amount before curve (IMMUTABLE)
  source:         enum — CONTRACT_COMPLETE | MILESTONE | OTHER

ReputationPenalty (recording-associated or spending action)
  ut:             double
  recordingId:    string or NULL — NULL for KSC actions (contract decline)
  nominalPenalty: float — penalty amount before curve (IMMUTABLE)
  source:         enum — CONTRACT_FAIL | CONTRACT_DECLINE | KERBAL_DEATH | STRATEGY | OTHER
```

Note: `KERBAL_DEATH` is a recording-associated penalty — killing kerbals costs reputation. This connects the kerbals module to the reputation module.

Milestone and contract rep values flow in from first-tier modules. The reputation module does not create separate entries for these — it reads the `repAwarded` fields on `MilestoneAchievement` and contract actions, checks their `effective` flags, and applies the curve.

### 6.5 Reputation recalculation

Reputation is a second-tier module. It runs after first-tier modules (Milestones, Contracts) have set their effective flags.

```
RecalculateReputation():
  runningRep = 0
  For each rep-affecting action in UT order:

    if REPUTATION_INITIAL (seed):
      runningRep = action.initialRep

    if MILESTONE (from milestones module):
      if action.effective:
        effectiveGain = applyGainCurve(action.repAwarded, runningRep)
        action.effectiveRep = effectiveGain
        runningRep += effectiveGain

    if CONTRACT_COMPLETE (from contracts module):
      if action.effective:
        effectiveGain = applyGainCurve(action.nominalRep, runningRep)
        action.effectiveRep = effectiveGain
        runningRep += effectiveGain

    if PENALTY (contract fail, kerbal death, etc.):
      effectiveLoss = applyLossCurve(action.nominalPenalty, runningRep)
      action.effectiveRep = effectiveLoss  // negative value
      runningRep += effectiveLoss          // effectiveLoss is negative
```

`applyGainCurve(nominal, currentRep)` and `applyLossCurve(nominal, currentRep)` replicate KSP's internal curve. Both are `ReputationModule.ApplyReputationCurve`.

### 6.6 Patching

After every recalculation that patches KSP state, Parsek sets `Reputation.Instance.reputation` to `runningRep` at the current UT. Since the recalculation simulates the curve, the patched value should match what KSP would have computed natively.

### 6.7 Verified scenario

```
Assume simple gain curve: effectiveGain = nominal × (1 - currentRep / 1000)

Step 1: Recording A at UT=1000 completes contract, nominal +50 rep. Commit.
  runningRep = 0. effectiveGain = 50 × (1 - 0/1000) = 50. runningRep = 50.

Step 2: Recording A also achieves "First Mun Landing," nominal +15 rep.
  runningRep = 50. effectiveGain = 15 × (1 - 50/1000) = 14.25. runningRep = 64.25.

Step 3: Rewind to UT=500. Recording B at UT=700 achieves "First Mun Landing." Commit.
  Recalculate:
    UT=700 (B milestone):  runningRep=0. effective=true.
      effectiveGain = 15 × (1 - 0/1000) = 15. runningRep = 15.
    UT=1000 (A contract):  runningRep=15.
      effectiveGain = 50 × (1 - 15/1000) = 49.25. runningRep = 64.25.
    UT=1000 (A milestone): effective=false (already credited to B). +0.

  Total rep = 64.25 (was 64.25 before — close but not identical due to curve reordering).
```

Note: the total can shift slightly when events reorder because the curve is non-linear. This is correct behavior — the curve depends on order, and the timeline determines order.

### 6.8 Order-dependent totals and the no-delete invariant

Unlike science (where subject caps make totals stable regardless of event order), reputation totals are order-dependent due to the non-linear curve. Reordering events by adding a retroactive recording can shift the final rep value slightly, because the curve produces different effective gains at different running rep levels.

This is expected and harmless. There is no ledger-enforced invariant that depends on a minimum or exact reputation value (unlike funds, where spending affordability must be validated). Reputation affects contract offerings and strategy availability, but those are KSP-native checks at the current moment — not constraints the ledger enforces during the walk.

The no-delete invariant still holds in a weaker sense: rep-affecting events are never removed from the timeline (only added), so the set of inputs to the curve is monotonically growing. But the output of the curve (final rep) is not monotonically stable — it can shift slightly with each retroactive commit.

**Reserved floor and debt (owner rulings 2026-10-21, section 3.13, built in 0.10.6).** The rulings add the invariant the paragraph above says does not exist: reputation does not drop below what committed costs still need. The walk reserves the reputation a committed strategy activation costs, and the clicks (a strategy setup, a Decline) are refused when they would dig into it (section 3.13, part 3); an open contract's penalty is not held. A loss that would take reputation below that floor (a crew death, a vessel loss) applies only down to it; the rest is a debt the walk charges from the first room above the floor, when the reservation releases at the committed cost's UT or later gains arrive. The debt is re-derived from the existing rows on every walk; the only new saved value is each row's capture order (section 3.13), which decides whether a committed cost lies ahead of a loss. V: "reputation just can't go lower than what is reserved, no matter what happens".

### 12.9 ~~Open questions~~ Resolved

- **Exact curve formula:** RESOLVED. Extracted from decompiled `Reputation` class. Uses `addReputation_granular` with Hermite spline AnimationCurve. 5-key addition curve (gain ~2x at rep=-1000, ~1x at rep=0, ~0x at rep=+1000) and 4-key subtraction curve (loss ~0x at rep=-1000, ~1x at rep=0, ~2x at rep=+1000). Implemented in `ReputationModule.ApplyReputationCurve` with the exact keyframes. See `docs/dev/done/game-actions/game-actions-spike-findings.md` for full keyframe data.
- **Reputation floor:** Loss curve multiplier approaches ~0.0x near rep=-1000 (symmetric with gain ceiling). No hard clamp in `AddReputation`, but `SetReputation` clamps to [-1000, 1000].

---

## 9. Milestones Module

**Status:** Implemented. Covers: schema, recalculation logic, and verified scenarios.

**Game mode applicability:** Not applicable in sandbox (no progression tracking). In Science mode, milestones are tracked by KSP's Progress Tracking system but award no funds or reputation (those resources don't exist in Science mode). In Career mode, milestones award funds, reputation and sometimes science. The ledger tracks milestones in both Science and Career modes - in Science mode for progression gating, in Career mode for progression gating and resource awards.

### 7.1 KSP's milestone system

KSP's Progress Tracking / World Firsts system fires achievements for spaceflight firsts: first orbit of Kerbin, first Mun landing, first EVA on Duna, etc. Each milestone fires once ever per save. In Career mode stock pays funds, reputation and sometimes science for each milestone at that moment (`ProgressNode.AwardProgress`).

Milestones are triggered automatically during flight by game events. The player does not choose to achieve them — they happen as a consequence of what the vessel does.

### 7.2 Milestone action schema

```
MilestoneAchievement (recording-associated action)
  ut:             double — when it was achieved during flight
  recordingId:    string — which recording triggered it
  milestoneId:    string — e.g. "Kerbin/Orbit" / "Mun/Landing" / "FirstLaunch"
  fundsAwarded:   float — what KSP awarded (IMMUTABLE, career only, 0 in Science mode)
  repAwarded:     float — what KSP awarded (IMMUTABLE, career only, 0 in Science mode)
  sciAwarded:     float - what KSP awarded (IMMUTABLE, career only; saved as milestoneSciAwarded)
```

`fundsAwarded`, `repAwarded` and `sciAwarded` are immutable - written once at recording time with what KSP paid. They are 0 in Science mode.

`milestoneId` is the stock progress node id qualified by its body: every body-specific node (landing, orbit, suborbit, flight, EVA, station, ...) is `<Body>/<id>` (`GameStateRecorder.QualifyMilestoneId`), and only a top-level node with no body (`FirstLaunch`, `ReachSpace`, the records) keeps its bare id. Each body's milestone is therefore its own: a Kerbin orbit completes `Kerbin/Orbit` only, and orbiting the Mun later pays `Mun/Orbit`. (Stock declares the `body` field public on the orbit, suborbit and flight nodes and private on the others; reading only the private one filed those three bare, so the first Kerbin orbit closed every body's orbit and the game never paid them. Todo MILESTONE-ORBIT-BODY-UNQUALIFIED.)

`effective` is derived — recalculated every time. True for the chronologically first recording that achieved this milestone, false for all later duplicates. A world-record row is decided per threshold instead: it counts while any of its thresholds is new, and earns only those (7.8).

There is no spending side. Milestones are earn-only.

**Implementation note: a milestone a vessel recovery completes (2026-10-08).** Stock completes some progress nodes inside the recovery itself (`KSPAchievements.CrewRecovery`, i.e. `FirstCrewToSurvive`, completes from its own `onVesselRecovered` listener), at the Space Center or the Tracking Station where no recorder is live, and before Parsek's recovery handler or stock's payout run (`EventData.Fire` walks listeners last-added-first and the node subscribes last, when `ProgressTracking` deploys it on scenario load). Owner decision: such a milestone belongs to the recovered recording, like the recovery payout. `RecoveryDispatchScope` is opened by Harmony prefixes around the stock methods that fire `onVesselRecovered` for one vessel (`VesselRetrieval.recoverVessel`, `SpaceTracking.OnRecoverConfirm`, `ShipConstruction.RecoverVesselFromFlight`, `ProtoVessel.Clean`; not for ghost map vessels, rewind strips or Parsek's crew-suppressed housekeeping recoveries). Inside it, a `MilestoneAchieved` event, and a funds / reputation / science change keyed `Progression` (the reward's own legs, so the post-walk reconciler still pairs them), that no live recorder tags is tagged to the recovered vessel's recording, picked like the payout: a pending-tree recording that still owns the vessel (exactly one terminal target; its commit books the row), else `PickRecoveryRecordingId` (the row is written at once, tagged, through `LedgerOrchestrator.OnKscSpending(evt, recordingId)`). A vessel no recording matches keeps the untagged KSC row. The tag makes the milestone follow the payout everywhere the recording id is the key: a load of a quicksave taken before the recovery reads that save's own ledger and events, which hold neither (save-file loads are cold; the in-session abandoned-future reconcile was deleted in Phase 3 of `docs/dev/design-load-restores-the-save.md`), and a Re-Fly that supersedes the recording tombstones both. Todo QUICKLOAD-UNTAGGED-RECOVERY-MILESTONE-SURVIVES-F9.

### 7.3 Milestone recalculation

The milestone walk is a binary cap — each milestone can be credited exactly once. This is the same pattern as science subject caps, but simpler: headroom is either 1 (not yet achieved) or 0 (already achieved).

```
RecalculateMilestones():
  1. Reset all milestone flags to uncredited.
  2. Collect all MilestoneAchievement actions.
  3. Sort by UT (within same UT, order doesn't matter — 
     a recording can't trigger the same milestone twice).
  4. Walk forward:

     For each action in UT order:
       if milestoneId not yet credited:
         action.effective = true
         mark milestoneId as credited
       else:
         action.effective = false
```

This is a first-tier walk. Once effective flags are set, the milestone's `fundsAwarded` and `repAwarded` values flow into the Funds and Reputation modules' running balances in the second tier of the same recalculation pass.

### 7.4 Verified scenarios

**Basic milestone achievement:**

```
Recording A at UT=1000 achieves "First Mun Landing." Commit.
  Recalculate: effective=true. +10000 funds, +15 rep.
```

**Retroactive priority shift:**

```
Step 1: Recording A at UT=1000 achieves "First Mun Landing." Commit.
  effective=true. +10000 funds, +15 rep.

Step 2: Rewind to UT=500. Recording B at UT=700 also achieves "First Mun Landing." Commit.
  Recalculate:
    UT=700 (B):  not yet credited → effective=true. +10000 funds, +15 rep.
    UT=1000 (A): already credited → effective=false. +0 funds, +0 rep.
  Credit shifted from A to B. Total unchanged.
```

**Multiple milestones across recordings:**

```
Recording A at UT=1000: "First Mun Landing" + "First Mun EVA." Commit.
  Both effective. +10000 funds +15 rep, +5000 funds +8 rep.

Rewind to UT=500. Recording B at UT=700: "First Mun Landing" only. Commit.
  Recalculate:
    UT=700 (B):  "First Mun Landing" → effective.
    UT=1000 (A): "First Mun Landing" → NOT effective. "First Mun EVA" → effective.
  B took the landing credit. A keeps the EVA credit. Total funds and rep unchanged.
```

### 7.5 No-delete invariant for milestones

The same no-delete safety applies: adding a recording can only shift which recording gets credit for a milestone, never reduce the total number of milestones achieved. If milestone X was effective on any recording before, it's still effective on some recording after adding a new one. Total milestone rewards are monotonically stable.

### 7.6 ~~Open questions~~ Resolved

- **Milestone detection during recording:** RESOLVED. `GameStateRecorder` subscribes to `GameEvents.OnProgressComplete`. Events are converted to `MilestoneAchievement` actions via `GameStateEventConverter.ConvertMilestoneAchieved` at commit time. The event does not carry the rewards, so they are captured when stock pays them (`ProgressRewardPatch` on `ProgressNode.AwardProgress`: funds, reputation and science).
- **Science mode milestones:** In Science mode, milestones track progression but award nothing. The ledger tracks them for progression gating consistency. KSP's native Progress Tracking remains the authoritative source for milestone state.
- **Milestone list:** The ledger only tracks achieved milestones. It does not maintain a list of all possible milestones — that's KSP's domain.

### 7.7 Progress earned before the ledger

`MilestonesModule.Reset` folds the save's pre-ledger progress seed (4.5) into every walk. A seeded one-shot id starts credited, so the patch keeps its node achieved; it predates every ledger row, so a later row for the same id (stock re-awarding a node something un-achieved) is a duplicate under the first-hit rule and is not counted. A seeded world-record count N credits that node's thresholds 1 to N before any row, so a named crossing at or below N is a repeat and earns nothing (on one timeline none exists: the seed owns exactly the band stock held beyond the ledger's crossings, 4.5), and the patched band is N plus the crossings the ledger counts above it, on a normal and on an authoritative (rewind) patch alike (7.8). Nodes outside the seed are patched exactly as before. A node with a ledger row anywhere on the timeline is never in the seed, so a rewind before that row still clears it, and a rewind into a tree that lacks it does not set it.

### 7.8 World-record rows and their threshold count

Stock's four world-record nodes (`RecordsAltitude`, `RecordsDepth`, `RecordsSpeed`, `RecordsDistance`) pay a reward each time the record crosses one of `ContractDefs.Progression.RecordSplit` thresholds (500 m, 2 km, 7 km, 22 km, 70 km for altitude on Kerbin), one `AwardProgress` call per threshold, and complete the node after the award loop once the maximum is reached. `GameStateRecorder.TryCoalesceWorldRecordReward` folds every award of one (record id, recording) scope into one `MilestoneAchieved` event and one `MilestoneAchievement` row, summing the rewards. Each row also carries how many thresholds it stands for, `MilestoneRecordThresholds` (ledger key `milestoneRecordThresholds`, event detail key `thresholds`, both written only when not 1): the first award writes 1, each fold adds 1 to the event and, when the direct path already forwarded it, to that event's own ledger row (same id, scope and UT; an older committed row of the same scope is never folded into, since the event commits as its own row), and the completion event (`OnProgressComplete`, no award follows it) writes 0 and is not left pending for reward enrichment.

**Which thresholds a row holds (section 3.15 step 4, built).** Each row and event also names its thresholds, `MilestoneRecordBand` (ledger key `milestoneRecordBand`, event detail key `band`, written only when present): a comma list of `index:funds:rep:sci` entries, InvariantCulture round-trip numbers. The index is the 1-based threshold stock is paying, read in the `AwardProgress` postfix from the node's private `rewardInterval` field (`GameStateRecorder.ReadRecordRewardInterval`): the decompiled `RecordsAltitude` / `Depth` / `Speed` / `Distance.iterateVessels` loop calls `AwardProgressInterval(..., rewardInterval, RecordSplit, ...)` and only then advances `rewardInterval` with `FindNextRecord`, so inside the award the field still names the threshold paid. A fold adds an entry, or adds to the existing entry when stock pays the same index again in one scope. Stock re-pays: its award block runs on every iteration and the loop breaks without advancing after the last interval (or after a threshold rounded to the maximum or above), so while the record sits at or past that threshold below the maximum (a home body whose maximum is not a multiple of the rounding) it pays the interval again every frame until the node completes. An award of an interval the live node instance has already paid is marked a re-payment (`GameStateRecorder.NoteRecordIntervalPaid`, weak per-instance memory; the entry's index carries an `r` suffix, `5r:5000:0:0`) when it opens a scope's entry; a re-payment folded into the entry of the scope's own crossing rides that entry. The mark is exact on the timeline that paid it: a fresh node instance (a scene load) never re-pays, because its `OnLoad` sets `rewardThreshold = FindNextRecord(record)`, strictly above the record, so its first award of an interval is a crossing. The list is all or nothing: when one award's index cannot be read (no field, a value below 1, `int.MaxValue`), the event and row carry the token `-` from then on and the row is read as an older row. Additive: no schema bump; an older build ignores the key.

**The replay credits each threshold once, and one timeline walks what stock paid.** `MilestonesModule` feeds every record row in walk order to a `RecordThresholdBook`, which books each row's entries per node:
- A row that names its thresholds stands for those indices, each a crossing or a re-payment.
- An older row (no list, or `-`) is derived: it stands for `MilestoneRecordThresholds` positions counted on from a base, the highest position among the pre-ledger seed and the same node's rows that are earlier in walk order and were captured before it (`CapturedBefore` on `cseq`; a row with no capture number, 0 or -1, counts as captured before every numbered row, and two such rows keep walk order). After a rewind the re-crossing is captured later but walks first, so its base skips it and the committed older row keeps its own positions, which the re-crossing already holds. The positions are a guess: an older build's scope that stayed `-` across the upgrade may hold intervals 1 and 3 while a newer scope named 2.
- An overlap zeroes a position only on evidence that stock's band was lowered between the two payments, which one timeline never shows (the band only advances, and a fresh node resumes above its saved record):
  - the position's counted holder walks earlier but was captured after this row (`CapturedLaterWalkedEarlier`: a later timeline re-crossed it earlier);
  - both are named crossings of one interval (`SecondFirstPayment`: stock paid it as new twice, so a rewind lowered the band and the mirror did not raise it);
  - a named crossing at or below the pre-ledger seed (`PreLedgerSeed`);
  - a re-payment is zeroed only when the latest named crossing of its interval captured before it was zeroed (`RepayOfZeroedCrossing`: it rides the crossing of its own timeline, which walks before it because one timeline's UT and capture order agree).
  So a derived guess never zeroes a named row captured after it, and a re-payment in a second scope of the same session counts.
- All counted: the row counts in full with its captured amounts. None: the row is not counted (`RecordThresholdsAlreadyCredited`, Timeline hover "Not counted: this record was already set that far earlier on timeline, so no reward was paid."). Some: the row counts and earns only its counted entries in funds, reputation and science (`RecordPartlyCredited`, `RecordCreditedFunds` / `Rep` / `Science`, read through `GameAction.CreditedMilestoneFunds` / `Rep` / `Science` by the funds, reputation and science modules and the commit-window deltas; Timeline hover "Partly counted: ..."). A named row earns the rewards of its counted entries. A derived row earns its totals less, for each zeroed position, the reward the named crossing holding that position was paid (stock's price for the same threshold on the other timeline), or an even share of its totals where a derived row holds it, clamped to between 0 and its totals; its per-threshold rewards were never stored (they follow difficulty multipliers and strategies, so the summed reward cannot be split exactly). A partly counted row is skipped by the post-walk reconciler.
- A row that stands for no threshold (the completion event) stays counted with nothing to pay.
- Pinned by `NeverRewoundCareer_WalksExactlyWhatStockPaid`, which simulates stock on one timeline (bands that only advance, interleaved scopes, an old save, the step 1-3 builds, this build with lists that go `-`, re-payments, scene loads) and requires every row counted in full, the walk paying exactly what stock paid, and a count never below stock's band.

A record id's effective count is the seed N plus the counted crossings (a derived row's positions each count once; a re-payment adds nothing), and `KspStatePatcher.PatchRepeatableRecordNode` rebuilds the node's band from that count, so a flight that crossed every threshold leaves the node complete, a re-crossing never doubles a band, and on one timeline the count is never below the band stock holds, so the patch never lowers it (an older build folded re-payments into its count, the one way it can read above the band). Rows and events written before the threshold count existed read as one threshold each. A coalesced row sits at its first fold's UT, so a rewind to a UT inside the folded span keeps all of that row's thresholds and reward on the pre-rewind side.

**A record reached without pay (built 2026-12-01, owner ruling the same day, todo REPLAY-RECORD-UNPAID-REACH-LOST).** A record improved while it stands below the first threshold pays nothing, so no `MilestoneAchievement` row holds it, and before this a rewind and a fast-forward lost it (a dive under 1 m left `RecordsDepth { reached, record = 0.987 }` in the save and nothing in the ledger). Stock's record nodes fire `OnProgressReached` (a new record holder) or `OnProgressAchieved` on every improvement, before the award check; `GameStateRecorder` (`GameStateRecorder.RecordReach.cs`) records one zero-money `MilestoneRecordReached` event (type 29, detail `record=<value>`) per (record, recording) scope while the node has paid nothing (`rewardInterval` 1), is not complete and its record is strictly below the next threshold, outside the action replay and never for a camera drone. Later improvements raise that event's value and move its UT to the improvement (stock's date for the node) in place, like the award fold above: no new event, row or recalculation per frame. The commit converts it to a `MilestoneRecordReached` row (`GameActionType` 44, `milestoneId` + `milestoneRecordReach`): no pool, never a strict block, retired with its flight by a Re-Fly supersede, no Timeline entry. `MilestonesModule` keeps each record's highest walked reach and that row's UT; the record patch uses it only while the record's effective count is 0 and only strictly inside the unpaid first band (stock derives its next threshold from `record` on load, so a value at or past an unpaid threshold would stop stock paying it): an authoritative (rewind) patch takes it as the record, a same-branch patch the larger of it and the live record, and the node holding it gets the row's UT as its date. The add-only pass of 7.9 does the same at the clock for an unreached or lower unpaid node, never lowering a record or touching a paid band. A reach made before this build has no row and stays lost; a paid record's date still follows its last paying row.

Accepted limits: two older rows that both lack a capture number keep walk order and both pay (no evidence says which crossing came first). An older row partly overlapped by another older row earns an even share rather than the exact rewards of the thresholds it keeps. After a rewind whose mirror failed, a re-crossing in a `-` row captured after the committed crossing is not recognised (its derived positions sit above the committed band), so it pays.

### 7.9 A world-first the committed timeline already credits

Stock pays a once-ever world-first only while its progress node is not complete (every once-ever handler runs `if (!IsComplete) { Complete(); AwardProgressStandard(...); }`). After a rewind the loaded save has the node unreached and the committed row lies ahead of the clock. `PatchMilestones` sets the node achieved once a patch walks past the row, but every patch is deferred while a recorder lives and a flight at 1x runs no recalculation, so a later flight that earns the node again would be paid by stock while the walk zeroes its row as a duplicate (7.4): paid twice. `CommittedMilestoneReach.Apply` closes that gap: once the clock is at or past a committed once-ever row (ELS, the walk's own input), it marks the stock node reached and complete through the private fields, with no `Complete()`, no event and no reward. It is add-only (it never clears a node, so a live flight's own uncommitted progress stays), it runs from the deferred branch of the recalculation (clock: the walk's real cutoff, else the live clock only outside OnLoad and a pending rewind UT adjustment) and from the flight scene's `CommittedMilestoneClockCursor` when the clock passes the next such row, and it skips rows of a live Re-Fly session's suppressed subtree, because a merge tombstones the origin's milestone rows and the attempt must still be able to earn the node. A re-earn before the committed row's UT is untouched: the clock has not reached the row, stock pays the earlier flight, and the walk moves the credit to it (first in UT order).

**World-record bands (section 3.15 step 4, built).** Stock pays a record threshold while the node's band (`rewardThreshold` / `rewardInterval`) sits below it, so after a rewind a flight that climbs to a height the committed timeline already reached would be paid by stock again while the walk zeroes the repeat. The game rule for the player: each step of a record pays once in a career; once the clock has passed the committed flight that set a record that far, setting it again pays nothing. `CommittedMilestoneReach.Apply` therefore also raises each record node's band to the committed count at the clock: the pre-ledger seed plus the counted crossings of the ELS record rows at or before the clock (`CollectCommittedRecordCountsAtOrBefore`, the walk's own `RecordThresholdBook` over those rows in walk order), skipping a live Re-Fly session's suppressed subtree. It raises a band only when that count is above the band stock already holds (`KspStatePatcher.TryReadRepeatableRecordImpliedPaidCount`), through `TryRaiseRepeatableRecordBand` and the band patch, never lowers one, pays nothing and fires no event. The info line keeps its "marked N stock progress node(s) complete without reward" phrase and adds "raised R record band(s) without reward". `CommittedMilestoneClockCursor` also fires when the clock passes a committed record row that names or counts thresholds (`IsMirroredMilestoneRow`, part of `IsMirroredRow`, 3.15 step 5); a completion row (no threshold) is not mirrored. A re-climb before the committed row's UT is untouched: stock pays the earlier flight and the walk moves those thresholds' credit to it.

---

## 10. Contracts Module

**Status:** Implemented. Covers: state transitions, the slot forecast, once-ever completion, deadline handling, and KSP state patching.

**Game mode applicability:** Not applicable in sandbox or Science mode. Active in Career mode only. Contracts are the primary source of funds and reputation income in career.

### 8.1 KSP's contract system

Contracts are procedurally generated offers that reward the player for completing objectives. Each contract has a state machine:

```
OFFERED → ACCEPTED → COMPLETED
                   → FAILED (deadline expiration or vessel loss)
                   → CANCELLED (player choice at KSC)
                   → ENDED (requirements no longer met; stock state OfferExpired)
```

Each transition has resource effects:

- **Accept**: advance payment (funds earning), contract slot consumed. A contract pack may charge for the accept instead (a negative advance): the row carries what stock took (`acceptFeeCharged`; less than the contract's fee when the pool ran out, since stock stops at 0) and the walk charges it once, as a spending like a purchase, so after a rewind it is held back until its date. An accept row with a negative advance and no `acceptFeeCharged` (an older save) moves nothing: the stock pool reference filed its fee as an adjustment at that date. Accepting is never refused for its fee: the funds shown after a rewind already leave out what the timeline spends later, and stock stops at 0, so the fee can not take reserved funds (todo MOD-CONTRACT-FEE-SPENDS-RESERVED-FUNDS, closed).
- **Complete**: reward (funds + reputation + sometimes science earning).
- **Fail**: penalty (funds + reputation loss).
- **Cancel**: partial penalty (funds + reputation loss). Stock scales it with time: with `t` the share of the accept-to-deadline span that had passed at the cancel, the funds penalty runs from the advance (`t = 0`) to the fail penalty (`t = 1`) and the reputation penalty from the career's decline loss to the fail loss (`Contract.PenalizeCancellation`, KSP 1.12.5). A contract with no deadline is charged at `t = 0`. The ledger records exactly that amount, never the full fail penalty.
- **Ended by stock (requirements no longer met)**: no penalty. Stock's `Contract.Update()` ends an Active contract whose requirements stop holding as `OfferExpired`. The contract leaves the active list, its slot frees, and nothing is charged.

**Contracts tied to a sealed object (owner ruling 2026-11-30, `parsek-rewind-to-separation-design.md` section 1.8 rule 9).** After a rewind, a rescue or part-recovery contract whose completion is committed cannot be completed earlier: its object (the stranded kerbal, the vessel or part) is a sealed ghost until the committed flight reaches it. Every other contract can still be completed earlier than its committed completion, as before. Built 2026-11-30 (todo REWOUND-RESCUE-KERBAL-NEVER-JOINS-ROSTER, closed).

**Game rules for contract outcomes (0.10.6, todos CONTRACT-CANCEL-PENALTY-IGNORES-STOCK-TIME-LERP, CONTRACT-CANCEL-ALSO-FILES-A-FAIL-ROW, STOCK-OFFER-EXPIRED-ACTIVE-CONTRACT-NO-TERMINAL-ROW):**

1. A contract that ends has exactly one outcome row: complete, fail, cancel, or ended.
2. A cancel costs what stock charged for it, the time-scaled share above, never more.
3. An Active contract stock ends because its requirements no longer hold is ended at that moment, with no penalty. It frees its slot then, not at its deadline, and it is never rebuilt as Active.

Capture: `GameStateRecorder.OnContractCancelled` records the lerped penalty (`GameActions/ContractCancellationPenalty.cs`, stock's float-narrowed dates included). Stock's `SetState(Cancelled)` fires `onCancelled` and then `onFailed`, so `OnContractFailed` skips a fire whose contract is already Cancelled. `Patches/ContractOfferExpiredCapturePatch.cs` (prefix + postfix on `Contract.SetState`) raises the Active -> OfferExpired transition, which stock reports only through `onFinished`. The recorder files it as a ContractCancelled event with zero penalties and `ended=requirements`, converted to a `ContractCancel` row with `ContractRequirementsLost` set (serialized `requirementsLost = True`), shown as `Ended: <contract>`. A refused end (rule 1 of section 3.13) leaves the contract Active and files nothing.

Contracts are offered by KSP procedurally based on progress, reputation level, and randomness. Mission Control has a limited number of active contract slots (determined by building level). Each contract has a unique ID assigned by KSP.

### 8.2 Contract slot reservation - the committed-future slot forecast

**Correction (0.10.5, stock-UI overlay program).** An earlier draft reserved an accepted contract's Mission Control slot from UT=0 and showed the contract as accepted at every UT. That is not the shipped rule. Stock's contract state follows the clock: whenever committed rows lie after now, the recalculations that patch KSP state walk with a current-UT cutoff (a rewind passes the rewind UT to `LedgerOrchestrator.RecalculateAndPatch(utCutoff)`; a KSP load, a commit, a time jump and a live KSC event go through `RecalculateAndPatchForCurrentTimelineUT` or its `...IfFutureActions` / `ForLiveTimelineEvent` wrappers). The cutoff walk sees only rows at or before now, and `KspStatePatcher.PatchContracts` restores exactly the contracts `ContractsModule.GetActiveContractIds` holds after that walk. A contract is therefore Active in Mission Control from its accept UT to its resolution or deadline, and a contract the committed timeline accepts later is still an offer (or absent) before that date.

The committed slots are protected at the stock control instead, by a forecast over the committed future (`ContractSlotReservation`, block C2 of `docs/dev/research/stock-ui-reservation-overlays-2026-09-25.md`). It reads the contracts Active in stock now and the committed rows of the committed-future index (section 14), so a live, pending or Re-Fly tree reserves nothing:

- Every contract Active now (counted as stock counts them: Active and not auto-accepted) holds its slot until the earlier of its first committed complete / fail / cancel row after now and its deadline, or throughout when it has neither.
- Every committed `ContractAccept` ahead adds its contract at its UT, until the earlier of its first committed resolution and its accepted deadline. A stock auto-accept contract is not counted (stock's `GetActiveContractCount` skips it).
- A deadline frees the slot AT the deadline UT, the rule `ContractsModule.CheckDeadlines` uses (section 8.6). On a UT tie, removals come first, then a committed Mission Control level change (an upgrade raises the limit to stock's limit for the new level, a Rebuild sets it to the lower level's limit; on a building a mod gave its own number of levels, the limit of that exact level, not of its 1..3 tier), then accepts.

```
ContractSlotForecast (derived per query; ContractSlotReservation.Forecast)
  LimitNow:                 stock slot limit at the current Mission Control level
  ActiveNow:                contracts Active in stock now (auto-accept excluded)
  PeakCommitted:            most contracts active at once from now to the end of
                            the committed timeline, with no new accept
  FreeSlotsForNewAcceptNow: min over now and each committed accept ahead of
                            (limit at that UT - committed count at that UT)
  FirstStarvedAccept:       earliest committed accept a contract accepted now
                            would leave without a slot, or null

BlocksNewAccept(releaseUT) = ActiveNow < LimitNow
                             AND FirstStarvedAccept != null
                             AND FirstStarvedAccept.UT < releaseUT
```

A new contract holds its slot until its own deadline (`NewAcceptReleaseUT`, following stock's `Contract.Accept` deadline rules), so it is refused only when a committed accept before that release would be starved. When no slot is free now, stock's own rule already refuses the accept and Parsek adds nothing.

What Mission Control does with this (the screen side is section 14):

- **Accept of any other offer** is greyed and refused while `BlocksNewAccept` holds, with the reason `Slot needed from <date> for '<contract>' (<agent>), blocked by timeline.` Decline stays available.
- **An offer the committed timeline accepts later** has Accept and Decline greyed and refused, and its row reads e.g. `- Accepted on Y1, D03`. Accepting it early would accept it twice; declining it changes nothing (it becomes Active on the committed date anyway) but could cost reputation.
- **An Active contract the committed timeline completes, fails or cancels later** has Cancel greyed and refused, and its row reads e.g. `- Completed on Y2, D114`. A contract whose only future is its deadline stays cancellable.

The same forecast ends the Timeline's Contracts button hover in Career mode (`CareerSlotSummary`, e.g. `Contract slots: 4 of 7 free now (2 active, 1 reserved for later).`), which replaced the removed Career window.

### 8.3 Once-ever completion (like milestones)

A specific contract instance can only be completed once on the timeline. If two recordings both meet the completion conditions for the same contract, only the chronologically first one gets credit.

```
For each ContractComplete in UT order:
  if contractId not yet credited:
    action.effective = true
    mark contractId as credited
  else:
    action.effective = false  // duplicate completion, rewards zeroed
```

Effective completion rewards (funds, rep, science) flow into second-tier modules. Non-effective completions produce zero rewards but the contract is still resolved (slot freed).

**Parameter rewards.** Stock pays a contract in two parts: each `ContractParameter` that completes pays its own `FundsCompletion` / `ScienceCompletion` / `ReputationCompletion` (reason `ContractReward`) the moment it completes, and the contract then pays its contract-level reward. A World-Firsts exploration contract carries most of its money on its one "Achieve goal" parameter. Each paid parameter is its own `ContractParameterComplete` row at its own UT, credited once per (contract, parameter) and never once the walk has ended the contract (its completion, a deadline failure or an earlier explicit fail / cancel); it moves no slot and no terminal state. The capture is a Harmony prefix / postfix on `ContractParameter.AwardCompletion` (decompiled KSP 1.12.5: stock zeroes the three fields after paying them, before `onParameterChange` fires, so the event alone always reads zero). Tagging, the clock-cause scope, the direct-ledger forward, the supersede tombstone and the discard re-home follow `ContractComplete`. A leg stock skipped (a strategy's effect delta cancelling it, which leaves the field set) is not booked. Once a real clock (the walk's cutoff, else the committed-row clock; never NaN, so not during OnLoad) reaches a credited parameter row, the contract patch puts stock's live parameter in its post-payment state without paying (state Complete by reflection, rewards zeroed, disabled), so stock cannot pay it a second time when a later flight completes it again; the first row in walk order is the one counted. Built (section 3.15 build order step 3): a parameter row is also not counted once the walk has completed its contract (`ContractsModule.IsParameterAfterContractCompletion`, Timeline reason "the contract was already completed"). Stock pays a contract's parameters before its contract-level reward, so the test follows the walk order: a row at a later UT is after the completion; at the completion's UT it is after only when both rows carry a `cseq` and the parameter's is higher. A parameter row with no capture order at that UT is taken as paid before the completion and still counts. **A reward already earned stays (2027-01-02, todo PARAMETER-REWARD-LOST-BY-AN-EARLIER-END).** A rewind lets the player complete, cancel or fail a contract earlier than a committed flight that was already paid for one of its parameters. That reward still counts: both rows carry a `cseq` and the parameter's is the lower one (`ContractsModule.WasPaidBeforeTheEndWasCaptured`), so stock paid it before the contract ended, and a committed purchase may rest on it (3.5). A parameter captured after the end is the repeat this rule is for: it is not counted and its payment is taken back. A deadline keeps its own rule.

A contract (or group parameter) that silent write leaves fully satisfied is handed back to stock's own `ParameterStateUpdate` one frame later, in the recorder's clock-cause scope, so stock completes and pays it as it would have live, filed untagged; a contract the ledger already ended is never re-evaluated. Todo CONTRACT-PARAMETER-REWARDS-NOT-LEDGERED.

### 8.4 Contract action schemas

```
ContractAccept (KSC action — consumes a slot)
  ut:             double — frozen KSC time
  sequence:       int — order within same UT
  contractId:     string — KSP's unique contract instance ID
  contractType:   string — e.g. "ExploreBody", "PartTest", "TourismContract"
  title:          string — human-readable (e.g. "Explore the Mun")
  advanceFunds:   float — advance payment received (IMMUTABLE)
  deadlineAbsUT:  double or NULL — ABSOLUTE expiration UT (stock
                  `Contract.DateDeadline`), NULL if no deadline. The old
                  `deadlineUT` key (a DURATION) is not read

ContractComplete (recording-associated earning)
  ut:             double — when completion conditions were met during flight
  recordingId:    string
  contractId:     string
  fundsReward:    float — IMMUTABLE
  repReward:      float — IMMUTABLE (nominal, pre-curve)
  scienceReward:  float — IMMUTABLE (some contracts award science)

ContractParameterComplete (recording-associated earning; one paid contract parameter)
  ut:             double - when stock paid the parameter
  recordingId:    string - same tagging rule as ContractComplete
  contractId:     string
  contractParameterId: string - the parameter's index path in its contract ("0", "1.0")
  fundsReward:    float - IMMUTABLE
  repReward:      float - IMMUTABLE (nominal, pre-curve)
  scienceReward:  float - IMMUTABLE (pool credit, no subject)

ContractFail (recording-associated or timeline event)
  ut:             double — when failure occurred
  recordingId:    string or NULL — NULL if deadline expiration
  contractId:     string
  fundsPenalty:   float — IMMUTABLE
  repPenalty:     float — IMMUTABLE (nominal, pre-curve)

ContractCancel (KSC action, or stock's requirements-lost end)
  ut:             double — frozen KSC time
  sequence:       int
  contractId:     string
  fundsPenalty:   float — IMMUTABLE (the time-scaled cancel penalty stock charged; 0 when ended)
  repPenalty:     float — IMMUTABLE (nominal, pre-curve; 0 when ended)
  requirementsLost: bool — true for stock's OfferExpired end of an Active contract
```

### 8.5 Contract recalculation

Contracts are a first-tier module. The walk processes contract actions and sets effective flags. Fund and reputation effects flow into second-tier modules.

```
RecalculateContracts():
  creditedContracts = {}
  activeContracts = {}

  For each contract action in UT order:
    if ACCEPT:
      activeContracts[contractId] = action
      // advance funds flow into Funds module

    if COMPLETE:
      if contractId not in creditedContracts:
        action.effective = true
        creditedContracts[contractId] = true
        // rewards flow into Funds, Reputation, Science modules
      else:
        action.effective = false
      remove contractId from activeContracts (slot freed)

    if FAIL:
      // penalties flow into Funds, Reputation modules
      remove contractId from activeContracts (slot freed)

    if CANCEL:
      // penalties flow into Funds, Reputation modules
      remove contractId from activeContracts (slot freed)
```

### 8.6 Deadline handling

**Status: IMPLEMENTED.** Both deadline slot-freeing and penalty application are implemented. `ContractsModule.CheckDeadlines` runs on every `ProcessAction` dispatch and removes expired contracts from `activeContracts` when the deadline UT is crossed. `ContractsModule.PrePass` scans accepted contracts for deadlines that expire without a prior completion or cancellation and injects a synthetic `ContractFail` action at the deadline UT carrying the contract's `FundsPenalty` and `RepPenalty`. Since 0.10.6 (committed-value rule phase 2, section 3.13) the visible walk gives that injected row to the contracts module only: it retires the contract and moves no pool, because stock files its own `ContractFail` row when it charges a deadline penalty (the walk withholds every row not in its input list from the funds, science and reputation modules and logs `Walk withheld N injected row(s)`). The projection keeps it out of the pool reserve the same way. An explicit `ContractFail` / `ContractCancel` at or before the deadline suppresses the synthetic fail, so a contract is never double-penalized. A contract stock still holds Active whose only end is that injected row is left in stock's list by the patch until stock's own update expires and charges it (`KspStatePatcher.AddUnchargedDeadlineKeeps`): two deadlines can fall in one warp tick, and the first expiry's patch used to take the second contract away uncharged.

Contracts with deadlines generate an automatic failure event when the deadline UT is crossed. During the recalculation walk, if an accepted contract's deadline UT is reached without a prior completion or cancellation, the walk inserts a `ContractFail` event at the deadline UT.

```
During walk, for each accepted contract:
  if deadlineUT is reached AND contract still in activeContracts:
    generate ContractFail at deadlineUT (recordingId = NULL)
    retire the contract (no pool moves: stock's own fail row carries the penalty)
    remove from activeContracts
```

This means deadline failures are derived events — they don't need to be stored in the ledger. They're produced during the walk whenever an accepted contract's deadline passes without resolution.

Stock charges the deadline itself when the clock passes it, in warp too, and its own fail row is written at once (below).

**Stock's own fail row is filed under no flight (owner ruling 2026-10-24, section 3.14).** The `ContractFail` row stock writes when it charges a deadline penalty, and its strategy conversions, are untagged and written to the ledger at once, so no flight's discard, revert or Re-Fly merge can remove them. The same holds for a contract stock ends because its requirements no longer hold (the zero-penalty `ContractCancel` row with `requirementsLost`).

### 8.7 Funds reservation interaction

Contract advance payments are fund earnings — they increase the balance on accept. Contract rewards are fund earnings on completion. Contract penalties are fund losses on failure/cancel.

All of these participate in the funds reservation system ("Reservation system" in the Funds section). The advance payment increases available funds at the accept UT. Future rewards are not counted until the recording that completes the contract is committed (earnings are recording-associated).

**Committed outcomes and open penalties (owner rulings 2026-10-21, section 3.13, built in 0.10.6).** (1) A contract whose completion, failure or cancellation is committed cannot be failed before that outcome: stock's fail is refused and logged. Completing it earlier stays allowed, except a rescue or part-recovery contract (owner ruling 2026-11-30, section 3.13 rule 1). This extends D7 (section 14.4) from the Cancel button to in-flight fails. (2) An open contract's fail penalties hold nothing (owner ruling 2026-12-09, superseding the 2026-10-21 hold): a real failure pays its penalty when it happens, under the floor and debt of section 3.13 part 4. (3) Decline is greyed with the reason, and refused, when its reputation cost would leave a later committed cost unpaid; Accept and Cancel are never refused for money. A deadline expiry needs nothing more: the committed timeline holds the same synthetic fail at the same UT (section 8.6), and stock's own fail row is filed under no flight (section 3.14).

### 8.8 KSP state patching

After every recalculation that patches KSP state, Parsek patches KSP's `ContractSystem` to match the ledger's contract state at the current UT:

- **Accepted contracts**: patched into KSP as active when the walk has them active, i.e. accepted at or before the walk's cutoff and not yet resolved or expired. A contract the committed timeline accepts later is not active before its accept UT; its slot is held at the stock control by the forecast in section 8.2.
- **Contracts accepted before Parsek**: adopted once per save as untagged accept rows at the install moment with no advance (4.5); until the adoption has run the patch removes no Active contract, and it keeps a contract the adoption took over during that same patch.
- **Completed contracts**: patched as completed. KSP won't re-offer them.
- **Failed contracts**: patched as failed.
- **Cancelled contracts**: patched as cancelled.
- **Contracts ended by stock (requirements no longer met)**: not Active after their end row, so never rebuilt as Active; stock's own `OfferExpired` entry is left in place.
- **Contracts not yet on the timeline**: left to KSP's procedural generation. Parsek doesn't interfere with offerings.

This is the most complex patching operation across all modules. KSP's `Contract` objects have parameters, conditions, and internal state that must be correctly restored. Parsek stores stock's own saved `CONTRACT` node at the accept and loads it back.

### 8.9 Procedural generation across rewinds

KSP generates contract offerings procedurally. After a rewind, KSP may generate different offerings than before. Parsek handles this by patching accepted/completed/failed contracts into KSP's state — these are removed from the offering pool. New offerings are KSP's domain.

This means: if the player accepted a part test, a science collection, an exploration contract, a pioneering plant flag or a comet sample in a previous commit, it won't be re-offered after rewind because Parsek patches it as accepted and keeps its twins out. KSP generates other contracts instead. A repeatable contract (tourism, rescue, a commercial plant flag, the FinePrint station / base / satellite / survey and the rest) can be offered again, as stock would offer it.

**Contracts that ask for a new ship (built, todo DESIGN-REVIEW-2026-12-23, X2-G2).** Game rule for the player: a contract that asks for a new station, base or satellite wants one you launched after you took it, and a rewind does not change which ships those are.
- Stock counts launches, not dates. The game keeps a launch counter (`Game.launchID`, in the save), every launch stamps it on the ship's parts, the contract notes it at the accept, and a ship is new when every part's number is at least the contract's (`VesselUtilities.VesselLaunchedAfterID`). A contract the timeline accepts again comes back with the number it noted.
- So the counter never goes back with Parsek's own time travel: a Rewind to Launch, Warp to game start, a Mission Rewatch's start, a Re-Fly start and a Discard Re-fly go on from the higher of the save's counter and the one before the load (`LaunchCounterCarry`). F9, the Load menu, the return from a rewatch and a stock revert keep the save's own, as stock does.
- A ship the timeline brings back at the end of its flight keeps the launch numbers of its parts (`VesselSnapshotOps.RegeneratePartIdentities`), so a ship launched before the accept is not new and one launched after it is.
- Accepted: a ship launched after the rewind but before the contract's own date counts as new. A contract an older version already left with a number above the counter needs that many launches first.

**Twins (built, section 3.15 item 8).**
- Stock can generate the same goal again under a new guid before the committed accept's UT, either as an offer or as a contract the clock accepts on its own (`AutoAccept`).
- The committed-future contract keeps such a twin out of the offer pool.
- Identity is never keyed on contract type and target alone, because repeatable contracts (part tests, tourism, rescues, Contract Configurator `maxCompletions > 1`) legitimately pay again.
- Built: a contract is a twin when either identity matches (owner ruling 2026-10-27). Stock's own `ContractID`, the value stock already refuses a duplicate offer on, names the goal for the part test (`ONCEPERPART` / `BODYANDSITUATION`) and the science collection contract. The goal key names it for the guid-seeded types stock offers once per career: an exploration contract's progress milestones (one shared milestone is enough), a Significant plant flag's body, a comet sample's comet. A twin is refused at generation, withdrawn when offered or auto-accepted, and offered again once the committed accept is past (section 3.15 item 8). Repeatable types (grand tour, rescue, tourism, the FinePrint satellite / station / base / ISRU / ARM / survey, construction and repair, a Trivial plant flag, a part test with `ALWAYS`) and Contract Configurator contracts carry no goal key.

### 12.10 Verified scenarios

**Basic accept and complete:**

```
UT=100: Accept "Orbit Mun". Advance +5k funds. Slot consumed.
UT=500: Recording A completes "Orbit Mun". +40k funds, +15 rep. Commit.
  Slot freed. Contract resolved.
```

**Once-ever completion with retroactive priority:**

```
UT=500: Accept "Orbit Mun".
UT=1000: Recording A completes it. effective=true. +40k, +15 rep.

Rewind to UT=600. Recording B also completes "Orbit Mun" at UT=700. Commit.
  Recalculate:
    UT=700 (B): effective=true. +40k, +15 rep.
    UT=1000 (A): effective=false. +0, +0.
  Credit shifts to B. Total unchanged. Contract resolved at UT=700.
```

**Slot reservation across rewind:**

```
Mission Control: 3 slots max.

Contract A: accepted UT=100, completed UT=500.
Contract B: accepted UT=200, pending (no resolution).
Contract C: accepted UT=300, cancelled UT=400.

Player rewinds to UT=50.
  Stock state at UT=50: none of A, B, C is active yet (all accepted later). ActiveNow = 0.
  Forecast: A from 100 to 500, B from 200 on, C from 300 to 400.
  Peak committed = 3 at UT=300. FreeSlotsForNewAcceptNow = 3 - 3 = 0.
  A new contract X with no deadline, accepted now: at UT=300 the count is 4 > 3,
    so FirstStarvedAccept = C. Accept on X is greyed and refused:
    "Slot needed from <C's date> for 'C', blocked by timeline."
  An X whose deadline is before UT=300 frees its slot in time and is allowed.
  A, B or C on offer: Accept and Decline greyed, row reads "- Accepted on <date>".

Player fast-forwards to UT=450.
  The walk to UT=450: A active (completes at 500), B active, C cancelled at 400.
  ActiveNow = 2. No committed accept ahead, so no accept is starved.
  Stock's own rule applies: 3 - 2 = 1 free slot. Player can accept one more.
  Cancel on A is greyed ("- Completed on <date>"); B has no committed resolution
  and stays cancellable.
```

**Deadline failure during walk:**

```
Contract D: accepted UT=100, deadline UT=800. No completion recorded.

Recalculate walk:
  UT=100: Accept. Slot consumed.
  UT=800: Deadline reached, contract still active → derived ContractFail.
    Apply penalties. Slot freed.
```

### 12.11 Open questions

- **Contract parameter preservation:** RESOLVED. The accept stores stock's saved contract node, and the patch loads it back (8.8).
- **Contract generation seeding:** RESOLVED. The offers may differ after a rewind. Only a twin of a saved contract is kept out (8.9).
- **Contracts that reference recordings:** Some contracts require specific conditions (reach orbit, land on body) that are met during recordings. If a recording is completed but the contract completion is tied to it, and then a second recording also meets the conditions, the once-ever flag handles the duplicate — but does the contract's internal condition-tracking agree with Parsek's state?
- **Tourist contracts:** A tourist is a passenger of the flight that carried him. A tourist a committed future flight still carries is held for it (greyed in the crew dialog until that flight ends), so after a rewind he can never ride two vessels at once; a tourist never gets a stand-in or any replacement kerbal; a tourist missing from the roster when that flight's vessel spawns comes back as a tourist (KerbalType.Tourist, trait Tourist), whom stock sends home on recovery, never as a hired kerbal. When the tour ends again after a rewind (his contract is filed in stock's finished list) he leaves the roster for good, as stock sent him home the first time (owner ruling 2026-12-29: "Yes, he leaves", once his contract is done, no saved flight needs him and he is aboard no ship); if a flight still holds him or a ship carries him then, he leaves when that is over (`KerbalsModule.DecideTourDeparture`, 2026-12-29). His KerbalAssignment row carries role "Tourist" and no value. The hold half is one policy flag (`KerbalsModule.TouristsHeldByCommittedFlights`).
- **Rescue contracts:** Rescue contracts spawn a stranded kerbal. Completing the rescue adds them to the roster for free. This overlaps with the kerbals module's `KerbalRescue` action (section 9.10). The contract module records the contract completion; the kerbals module records the kerbal's addition to the roster. Both are recording-associated actions on the same recording.

---

## 11. Kerbals Module

**Status:** Implemented. Covers: the core reservation and replacement systems.

Kerbals are unique named entities with identity, state, and scarcity. They are the most complex resource module because they combine reservation (exclusive assignment), replacement (roster stability), and lifecycle management (XP, death, rescue).

**Game mode applicability:** Active in all game modes. In sandbox, kerbals are free and abundant but still have identity — the reservation system prevents the duplicate-kerbal paradox. Replacement is trivial (free, unlimited). In Science mode, kerbals exist and can die/be stranded, but there is no hiring cost (funds don't exist). In Career mode, kerbals cost funds to hire, gain XP, and are scarce — the full reservation, replacement chain, and hiring cost systems apply.

### 9.1 The duplicate kerbal problem

Parsek's rewind creates a unique problem with kerbals. Unlike science (fungible points) or funds (a number), kerbals have identity. The same kerbal cannot physically exist in two places at the same time on the timeline.

```
Without reservation:
  Recording A: Jeb launches UT=1000, stranded on Mun. Committed.
  Player rewinds to UT=500. KSP restores Jeb to roster.
  Recording B: Jeb launches UT=800, flies until UT=1500. Committed.
  Fast-forward: at UT=1000 ghost-Jeb becomes real (stranded on Mun).
  At UT=800–1500 recording-B Jeb is also real and flying.
  Two real Jebs exist from UT=1000 to UT=1500. Paradox.
```

The reservation system prevents this by construction.

### 9.2 Reservation rules

When a recording is committed with a kerbal onboard, that kerbal is **reserved from UT=0 until their latest endpoint across all recordings on the timeline.** The reservation starts at UT=0, not at the recording's launch time. This prevents any earlier mission from using the kerbal.

```
KerbalReservation (derived, per kerbal)
  kerbalName:     "Jeb"
  reservedFrom:   0 (always — invariant)
  reservedUntil:  max(endUT) across all recordings with this kerbal,
                  or INDEFINITE if any recording has DEAD, MIA, or STRANDED end state
                  (STRANDED becomes bounded when a rescue recording provides endUT)
```

**A flight holds the kerbal who flew it (2026-12-23, todo DESIGN-REVIEW-2026-12-23 S4-G1).** A stand-in's flight holds the stand-in and nobody else: the original kerbal is held by his own flights alone, so once he is home he is free, also while his stand-in is still out. A flight recorded before the seat record existed (2026-11-03, 9.5) does not say who sat in the seat and holds the original kerbal, as it always did.

The reservation is a single continuous block. There are no gaps. A kerbal is either free (after `reservedUntil`) or completely unavailable (UT=0 through `reservedUntil`). This eliminates any possibility of overlapping assignments.

**Why not gap-based reservation?** An alternative design would allow a kerbal to be used in gaps between recordings (e.g. Jeb recovers at UT=1500, next mission starts at UT=2000 — gap from 1500 to 2000 could be usable). This was rejected because the player cannot control mission duration at launch time. If a player launches Jeb at UT=1600 intending to return by UT=1900, but the mission runs long past UT=2000, it overlaps with the next recording. Enforcement would have to happen at commit time — after the player already flew the entire mission — which is unacceptable UX. The continuous block from UT=0 prevents this by making the kerbal unavailable until all recordings are resolved.

**Before the flight:** a reserved kerbal cannot be put in a crew. The VAB / SPH crew dialog greys him with the reason, every seat path refuses him, and in flight his EVA and crew transfer are refused (section 14.4). A commit is never refused because of crew.

**Held is not covered (2026-12-29).** This section says who may not be put in a crew. Whether a free stand-in takes his place is a second question, answered by 9.4.1: only for a kerbal who is at home and booked.

**On rewind:** all reservations are recomputed from scratch, just like science recalculation. Walk all committed recordings, compute reservations per kerbal. Reservation status is always derived, never stored.

### 9.3 End states and reservation duration

| End state | Reservation | Duration | Meaning |
|-----------|-------------|----------|---------|
| RECOVERED | Temporary | UT=0 → recovery UT | Kerbal returned to KSC, available after recovery |
| STRANDED  | Temporary (open-ended) | UT=0 → until rescue recording closes it | Kerbal alive but stuck, rescuable by future mission |
| DEAD      | Permanent, or temporary with stock respawn on | UT=0 → INDEFINITE (respawn off) / UT=0 → death UT + RespawnTimer (respawn on) | Kerbal gone; back after the stock respawn timer when respawn was on at the death |
| MIA       | Permanent | UT=0 → INDEFINITE | Kerbal gone, KSP may make available for rehire later |

STRANDED is temporary in principle even if long-lived in practice. The reservation stays open until a future recording rescues the kerbal (picks them up and recovers). If no rescue ever happens, it behaves like permanent reservation.

**Implementation divergence:** The actual `KerbalEndState` enum uses different values:
- `Aboard = 0` — kerbal is on a vessel that is still intact (covers design doc's STRANDED + active vessel states)
- `Dead = 1` — kerbal was killed
- `Recovered = 2` — kerbal was recovered with the vessel
- `Unknown = 3` — end state could not be determined (legacy recording, missing data; covers design doc's MIA)

The design doc's `STRANDED` is mapped to `Aboard` (crew still on vessel, open-ended reservation). `MIA` is mapped to `Unknown` (conservative: treated as open-ended temporary reservation).

**A kerbal taken out of his ship alive is free, not lost (2026-12-28).** Stock never empties a seat of a ship in flight except by an EVA, a transfer or a death. Crew mods do: Crew Manifest on the pad, Ship Manifest in orbit too; the kerbal goes back to the Astronaut Complex. The player-level rule: *such a kerbal is not lost and can fly again once that recording is over, whatever becomes of the ship he left.* The recording keeps his name and the time (`Recording.CrewTakenOutAlive`, written by `CrewTakenOutTracker`: gone from the ship, roster status Available, aboard no other ship, and nobody took his place). His end state is Unknown, not Recovered (unless the ship was recovered): a recovery is something the flight earned and would close its Re-Fly, and he earned it nothing. `CollectTakenOutClosures` ends his hold at the end of that recording, and the open holds of the earlier parts of the same flight at the moment he left. Another ship of the mission that he boarded after that keeps him, and a flight a Re-Fly replaced frees him from no other. If he is back aboard before the recording ends, the entry goes and the ship's ending decides, as always; the same when the end snapshot of a ship that is still there names him. Going back in time before he left drops the entry. A visit that only took a kerbal out is kept, not discarded as idle: nothing else would say he left. A kerbal who is missing at the end with no entry and no split child still reads as dead. The optimizer carries the list through a join and a trimmed tail; those two steps have no split rule version (flight recorder design 14.1), and the change re-organizes no older row, because no older row holds the list.

**A crew mod's windows follow the holds (2026-12-28).** The player-level rules, for Crew Manifest, Ship Manifest and TRP-Hire: *a mod's crew window refuses what the matching stock window refuses. A kerbal a later flight needs is not seated or moved, and a "fill the ship" button takes the next free kerbal instead. A kerbal your timeline knows keeps his name and his type. A kerbal the mod makes joins your timeline as a free hire on that date, under the mod's name, and is there again after a rewind. A mod's hire button never spends money a later flight needs, and a price it takes for several kerbals at once is on the timeline once, under the mod's name.* Parsek stands on the mod's own methods, found by name, never on `Part.AddCrewmember`: by then a moved kerbal has left his seat and would be lost (`CrewModCompat`, `ModCrewScope`; FreeIva's seats, `CrewFreeIvaSeatPatch`).

**Implementation note: when a temporary reservation ends (2026-09-23).** The derived reservation keeps `ReservedUntilUT` (the Recovered flight's end, or `+inf`), and every consumer asks one predicate, `KerbalsModule.IsReservedAt(name, nowUT)`: a reservation exists AND it is permanent, open-ended, or `nowUT < ReservedUntilUT`. The kerbal is free AT the recovery instant (a commit usually runs at exactly that clock); with no readable clock the last decision stands for an unchanged hold and a new or changed hold is held. A cutoff recalculation's provisional first walk (cutoff-filtered rows) records no release transitions; the whole-ledger recompute is authoritative. A returned owner can fly again, and may be dismissed once no committed flight ahead holds him (owner, 2026-12-29; 9.12). "Now" is captured once per recalculation walk: the loaded save's time while a save is loading, else the walk's cutoff (rewind, time jump, current-UT walk), else the live clock. Scene loads, commits, rewinds and flight warp exit already recalculate; time passing in the Space Center or the Tracking Station, and the crew dialog opening, trigger one recalculation when a recovery time is crossed. When the hold ends the owner reclaims his slot through the 9.4 / 9.6 displacement rules, and a rewind to before the end reserves him again from the persisted chain (reusing its names, reactivating retired stand-ins). Before this, the code never compared `ReservedUntilUT` with the clock and a Recovered kerbal stayed reserved forever (todo KERBAL-RESERVATION-NEVER-LIFTS-WITH-TIME). Open-ended (Aboard / Unknown) holds are not ended by time; a recovery bounds them (next note).

**Implementation note: a death follows the stock crew respawn (owner ruling S8, 2026-09-26).** Stock KSP marks a killed kerbal Dead and, only when `Difficulty.MissingCrewsRespawn` is on, Missing until death + `Difficulty.RespawnTimer`, then Available (decompiled `Part` death path, `ProtoCrewMember.StartRespawnPeriod` / `CheckRespawnTimer`). Parsek follows the policy AS IT STOOD AT THE DEATH: `KerbalsModule.PopulateCrewEndStates` stamps it on the recording the first time the end states record a death (`Recording.CrewDeathRespawns` / `CrewDeathRespawnSeconds`, persisted as the sparse keys `crewDeathRespawn` / `crewDeathRespawnSec`), keeps an existing stamp on every re-inference, and the optimizer split / merge carry it with the end states. The ledger `KerbalAssignment` rows are re-derived from the recording on load, which is why the recording and not the row holds it. The walk turns a Dead row whose recording is stamped ON into a temporary hold ending at the recording EndUT + the stamped timer (`KerbalReservation.DeathRespawnUT`); stamped OFF, or unstamped (deaths recorded before the stamp existed), stays permanent, and so does a death merged with an open-ended co-row that starts before the respawn (9.5); a looped segment elsewhere in the chain changes nothing (the loop is visual only, operator ruling 2026-09-27, which retired the looping-chain-death rule of 2026-09-26); the Timeline's respawn wording follows that resolved hold. While the respawn is pending the kerbal reads Lost everywhere (`KerbalsModule.IsLossHold`) and nobody is given in his place (9.5, as stock leaves a missing kerbal unreplaced); one given before the death stays while a later saved flight of his is still ahead (9.4.1 rule 3); the 9.3 time release frees him at the respawn instant. A LATER flight of the same kerbal that outlasts the respawn extends the merged hold past it (9.2: one continuous block); the loss is then decided against the walk clock (`KerbalsModule.IsLossHoldAt`, trace item G6, fixed 2026-09-27): before the respawn he reads Lost until the respawn date and nobody new is given, from the respawn on the hold is an ordinary reservation, and he is covered as 9.4.1 says. The walk records that answer on the rebuilt reservation (`KerbalReservation.LossAtWalkClock`) so the clock-free `IsLossHold` readers agree, every Lost date reads `DeathRespawnUT` (not the hold's end), and `ComputeNextReleaseUT` also returns a respawn still ahead of the clock so crossing it recalculates. A future death (after a rewind) holds him from now until its respawn, and a tombstoned death row takes its respawn window with it. The stamped timer is stock's own decision at the death when the roster shows it (career settings audit 2026-11-04, 3.6): a dead kerbal stock holds as Missing gives respawn on and `UTaR - deathUT` (`KerbalsModule.TryResolveRespawnStampFromRoster`), because the difficulty dialog is reachable from the flight pause menu and the slider at commit can differ; with no Missing kerbal the live policy is stamped as before. After the respawn the kerbal is whatever stock left him (Available), with one exception (audit 3.5): stock re-reads `MissingCrewsRespawn` when the timer runs out and kills a Missing kerbal when it is now off, which would change a committed later flight that uses him. `Patches/CrewRespawnTimerPatch` (prefix on `ProtoCrewMember.CheckRespawnTimer`) therefore respawns a kerbal whose recorded death behind the current Missing spell (its respawn at or after stock's `UTaR`; an older death he already came back from does not count) was stamped with respawn on, as stock's respawn branch does (Available plus a unique Spawn flight-log entry), once Parsek's respawn instant is reached, and keeps him Missing until then; every other case runs stock unchanged.

**Implementation note: a recovery closes an open-ended hold (2026-09-23).** A STRANDED (Aboard) or Unknown hold is closed by the recovery of the real vessel that continues the flight, which is the "rescue recording closes it" rule for the case the recording itself cannot express: with auto-merge on, stock's in-flight Recover commits the flight at the scene change BEFORE it recovers the vessel, so the committed flight ends Landed with the crew aboard, and committed recordings are never re-stamped. At `onVesselRecovered` Parsek writes one `KerbalRecovered` ledger action per recovered kerbal (under the name the mission's crew rows carry, `CrewRecoveryReservationClose.NamesInCrewRows`: his own, or the seat owner's for a stand-in no crew row names; UT = the recovery; recordingId = the committed recording the vessel continues, identified by a POSITIVE launch-guid match or as the vessel Parsek spawned from it, by spawn pid or link row). The reservation walk ends that kerbal's Aboard / Unknown holds from the owner's tree that ended by the recovery at the recovery UT, so the block becomes UT 0 -> recovery UT and the 9.3 release rule above frees him; it is derived like every other hold, so a rewind to before the recovery reserves him again. Holds from other missions, later flights (the max-end merge stands) and permanent (Dead) holds are untouched, and a hold whose vessel is never recovered stays open. A re-fly that supersedes the owner recording tombstones the action with it. Parsek's own programmatic recoveries (crew-suppressed) and rewind strips write nothing. Todo KERBAL-ABOARD-RESERVATION-OUTLIVES-THE-REAL-VESSEL.

**Implementation note: a termination closes the terminated vessel's holds (2026-11-17).** A `VesselTerminated` row ends, at its UT, the Aboard / Unknown holds of every kerbal its owner recording still carries (`KerbalsModule.CollectTerminationClosures`), scoped by the same rule as a recovery (the owner and the earlier segments of its tree that ended by then). One hold it leaves open: that of a kerbal whom a ship that came off the terminated one has aboard at its end. That ship's own recovery, termination or loss ends it (`KerbalsModule.IsShipHeLeft`, 2026-12-30, todo TERMINATED-PARENT-FREES-THE-KERBAL-IN-ITS-CABIN). Without it the terminated vessel, which no longer respawns for a later recovery, left its crew reserved forever. It is not a recovery: no `KerbalRecovered` row, no reward, never a recorded recovery for the KSC retirement rule. It is derived like every other hold, so a rewind before the row reserves the kerbal again, and a supersede that tombstones the row reopens the hold.

**The crew of a terminated ship is away as long as the first time (owner ruling 2026-12-29).** The player-level rule: *a kerbal aboard a ship you terminated is missing for the career's respawn time, or lost when crew respawn is off, also after a rewind.* Stock's Terminate makes each kerbal aboard Missing and starts his respawn time (decompiled `SpaceTracking.OnVesselDeleteConfirm`); after a rewind no stock Terminate runs again, and he was free the moment the clock passed it. The `VesselTerminated` row now carries who was aboard and the respawn setting and time of its moment (sparse keys `lostCrew`, `crewRespawn` / `crewRespawnSec`, no schema bump), as a recorded death's stamp does (S8), and the closure turns them into the same loss hold: until the termination plus that time, or permanent with respawn off (`KerbalsModule.ResolveTerminationLoss`, log line `Termination hold:`). Only a kerbal the row names is lost: the flight's own crew rows also name one who left earlier in a cabin of his own, and the owner of a seat a stand-in flew in. The one who left stays held until his cabin's own end; the owner of such a seat, and everybody else on a row without the stamp, is free at the termination, as before.

**The crew of a ship another flight destroyed (2026-12-30, S2-G1).** The same rule: *a kerbal who died with your base is away for the career's respawn time, or lost when crew respawn is off, also after a rewind; one who had left it alive is free from the loss on, unless a ship that came off it still has him aboard.* Stock's `Part.Die` kills the crew and starts the respawn time just as Terminate does. Before, no row ended the crew's holds of a lost ship, so they were reserved for good and a stand-in kept their place. The `VesselDestroyed` row carries the same three keys, read at the loss: who was aboard (stock reports a vessel's end before it kills the crew) and who of the lost ship's recording was already dead or missing then, because the part with him went first (`KerbalsModule.LostCrewNames`). `CollectTerminationClosures` closes the holds of `lostRecordingId`. The keys are written also when nobody died. A row from before them ends no hold, as before: it does not say who died, and with respawn off a dead kerbal must not come back. A `VesselDamaged` row carries the keys for the kerbals who died in the parts the ship lost, and ends only their holds: the others are still aboard.

**Implementation note: a flight retired at KSC frees its crew at its end (operator ruling 2026-09-23).** A recording whose vessel ENDS its flight parked in the KSC exclusion zone is retired and never becomes a real vessel (flight-recorder design 13.1), so nothing can ever recover it. Its aboard crew are freed at the recording's EndUT as if recovered: `KerbalsModule.PrePass` marks every committed recording for which `VesselSpawner.IsKscRetiredFinalFlight` holds (the SAME final-segment notion as the spawn side, `GhostPlaybackLogic.IsFinalSpawnSegment`, plus the same position predicate) and adds, per Aboard / Unknown `KerbalAssignment` row of that recording, an IN-MEMORY closure owned by it at its EndUT (`KerbalsModule.CollectKscRetirementClosures`). The existing closure rule above then bounds the kerbal's open-ended holds from that recording and from the earlier segments of the same tree that ended by then; a later flight and another mission keep their holds. No ledger row is written and no recovery funds are paid: the ledger stays exactly as recorded, and the reservation is re-derived on every walk, so a rewind to before the end reserves the kerbal again. Mirror guard: a recording that is materialized as a real vessel (spawned or adopted, spawned pid non-zero) or whose recorded launch still exists in the save (the real counterpart still sits on the pad; the spawn path would adopt it rather than retire it) is not treated as retired, so a kerbal aboard a real vessel is never freed by this rule. A kerbal whom a ship that came off the retired one has aboard at its end keeps his hold too, as after a termination (`KerbalsModule.IsShipHeLeft`, 2026-12-31), unless the retired ship itself has him aboard at its end. The crew side and the spawn side read the same position: a recording the spawn side has already settled as a KSC retirement is taken as is, and otherwise the evaluation re-hydrates a dropped vessel snapshot exactly as the spawn gate does (only when the trajectory endpoint lies in a circle). The live-counterpart probe here is silent (no relaunch-rejection log per walk). One row gets no synthetic closure (`CollectKscRetirementClosures`, todo KSC-RETIRED-FLIGHT-FREES-CREW-BEFORE-ITS-RECOVERY): a kerbal whose committed timeline records his recovery from this flight (a `KerbalRecovered` row in the retired recording's closure scope, `KerbalsModule.TryFindRecordedRecoveryInScope`) keeps that recovery as the bound: the vessel was real until the player recovered it, usually after the trimmed EndUT, and only becomes "retired" because a rewind removed it, so the ruling (a parked flight that never becomes a real vessel) does not apply to him. A tourist is treated exactly like crew: held until his recorded recovery when there is one (a held tourist stays Assigned after a rewind, owner ruling 2026-10-25), else closed at EndUT, so no tourist hold is left without an end.

**Implementation note: a kerbal who leaves through a split is handed off, not lost (2026-10-22).** A kerbal can leave a vessel mid-flight inside another piece of it: a crew cabin with no command module decoupled or undocked with him inside, or any split child he moved into before the split. He is in the parent recording's start crew and missing from its end crew, which on an intact flight used to read Dead (a permanent loss, though he was alive in the cabin). The rule now: a kerbal in the start crew of a child of one of the recording's own split branch points (undock, EVA, joint break, breakup; read from the child's start snapshot or its EVA kerbal, stand-ins mapped back to the owner) and missing from the recording's end crew is not Dead there; his row reads Unknown and its hold ends at the split, where the child's recording takes him over (`KerbalsModule.ApplySplitDeparture`, `CollectCrewCarriedAwayBySplit`, `ResolveMidFlightSplitHandoffUT`). The child's own end state then decides his fate: recovered frees him at the recovery, aboard keeps the open-ended hold, a death in the child is a death. A parent destroyed after he left does not kill him. The rule holds across the recording's chain: when the flight he left is later cut into segments, a later segment reads the split of an earlier one the same way. A kerbal still aboard at the parent's end, or one who left without a split child carrying him, reads as before.

**Implementation note: a Dock / Board point hands off whatever the end gap (2026-12-19).** A parent recording's open-ended (Aboard / Unknown) row ends at its own end when a child of its last branch point carries the kerbal on; at a split the parent must end within 1 s of the child's start (`KerbalsModule.ResolveSplitHandoffUT`), because a breakup-continuous parent flies on past its split. Every parent of a Dock or Board merge ends at the merge by construction, so there the pair is accepted whatever the gap (`SplitHandoff.AtMerge`): recordings made before todo BOARD-POINT-AT-STALE-SAMPLE put the merge point at the boarding kerbal's or docking ship's last sample, seconds before both parents ended, and recordings are never rewritten. New merge points sit at the recorder's stop instant (`ParsekFlight.ResolveMergeBranchUT`).

**Implementation note: another flight's claim hands an open-ended hold over (2026-10-17, cargo adoption 2026-10-23).** A kerbal left aboard a station, or standing on EVA, by a committed flight is held open-ended (Aboard / Unknown), and reservations merge by max end, so only something that ends that hold frees him. Besides a same-tree recovery, a split and a KSC retirement, a later flight in ANOTHER tree that claims his vessel ends it: a Dock or a Board into that vessel, or an EVA kerbal of the later flight moving cargo into or out of that vessel's (or that EVA kerbal's own) inventory, which adopts it as an `InventoryTransfer` member recording (flight-recorder design 4.12). The hold ends at the earliest such claim whose merged child (for a cargo adoption, the member recording) is the same launch of his vessel and carries him (`KerbalsModule.CollectDockClaims` / `ResolveDockClaimHandoffUT`); from there the claiming flight's own rows hold him until its own end. A claim on another vessel, another launch of the same craft, or one that does not carry him leaves the hold as it was. Derived like every hold: discarding or superseding the claiming flight brings the earlier hold back. Log line `Reservation bounded by cross-tree dock handoff:`. A later flight that records the vessel ITSELF claims it the same way at that recording's start (2026-10-24): a recording whose vessel joined its tree instead of coming out of it (the tree's root, a parentless recording, or the child of a post-switch Launch branch point, e.g. after a `]` switch to the station), same launch or a Spawn-linked guid, carrying him, in another tree only (`KerbalsModule.IsJoinedVesselRecording`); without it the earlier Aboard row stayed open, so a death on the later flight read as a permanent loss while stock respawned him. Log line `Reservation bounded by foreign recording of the vessel:`; todo GC6-FOREIGN-TREE-RECORDING-KEEPS-OPEN-HOLD.

**A stand-in is booked for his own recorded flight (owner ruling 2026-12-23, todo STAND-IN-NOT-HELD-FOR-HIS-OWN-FLIGHT).** The player rule: a stand-in is reserved for the flight he flew exactly like the kerbal he covers, from UT 0 to that flight's end, and while he is, another stand-in is offered in that seat (9.6). Example: Jeb flew A until UT 2000. After a rewind, Hanley fills in for him and flies B until UT 800. After another rewind to before B, Hanley is reserved until UT 800 and Kirrim fills in; B comes back with Hanley in it. This supersedes the note of 2026-11-07 (KERBALS-WINDOW-RESIDUE item 5), which held only the owner of the seat to avoid a chain of replacements. The price is one more free kerbal per such rewind, and he fills no crew place (9.13).

How it is derived: the crew row of the flight names him (9.5), so the ordinary walk holds him and every closure (split, dock claim, recovery, termination, KSC retirement) ends his hold under his own name. The holds that need the seats:
- **A row an older build filed under the owner** (every ending but a death, until 2026-12-23) is never rewritten, not on load and not on a second commit (`LedgerOrchestrator.KeepFiledSeatOwners`); it is READ as the kerbals who sat in the owner's seats of that recording (`KerbalsModule.RowsByWhoFlew`, a copy of the row per kerbal): by the crew walk, the recovery writer, the stock screens' committed-future index, the Timeline, the Re-Fly world clause and the uninstall gap take-over. When the owner was aboard too, a kerbal who has a row of his own is left to it. Old and new rows can stand side by side.
- **A flight with no seat record** stays the owner's; a stand-in it names himself (a seat of an old snapshot that kept his name) is held to the owner's end as well (`KerbalsModule.HoldStandInsNamedAboard`). An EVA always names its kerbal.
- A split or a dock whose child says nothing about the seat still closes the stand-in's earlier rows, and his row closes the owner's (`KerbalsModule.OtherNamesOfTheSeat`).

The chain exits (9.4) are decided first and do not count his open-ended holds: a dismissed stand-in leaves when his flight is over and its ship has come back (or never will), also when that flight would hold him with no end, and one who left is held for nothing. A flight that ended before another kerbal of his name was hired or rescued holds nobody. Log line `Stand-in hold: '<name>' flew recording '<id>' in the seat of '<owner>'`.

Traced (A: Jeb 1000 to 3000; B: Hanley 500 to 2500; all recovered):
- Rewind to 400: Jeb held to 3000, Hanley to 2500, Kirrim offered. Rewind again to 300: the same names in the same seats, nobody new.
- Hanley also flies C, 2600 to 2800: he is held to 2800 in one block (9.2), also in the gap between B and C.
- Kirrim flies D, 450 to 900: at 400 all three are held and a fourth is offered; at 900 Kirrim fills in again, at 2500 Hanley, at 3000 Jeb.
- Hanley flies B on EVA: the recording names him as its EVA kerbal, and he is held to its end.
- B leaves its ship in orbit with him aboard: held until that ship is recovered, like an owner. Jeb is home at 3000 and free from then on.
- Hanley dies in B: he is lost (until the stock respawn, when that is on), Kirrim fills in, Jeb is held for A alone; the same when he dies in a piece that split off B's ship.
- Hanley was dismissed at 2700 and the player rewinds to 400: he is back and held to 2500, then fills in, and leaves at 2700. Dismissed at 2000 on a timeline where he then flew B across that date: he leaves at 2500. Left aboard a ship that never comes back: he leaves on the date, though the flight's hold has no end.
- B is discarded, or a Re-Fly replaces it: Hanley is free at once.

### 9.4 Replacement system — temporary reservations

When a rewind puts the player at a time when a kerbal is at home but booked for a later saved flight, the roster would be smaller than it was on that day the first time. Parsek auto-generates a **free stand-in kerbal** to fill the slot. 9.4.1 says for whom and for how long; nobody stands in for a kerbal who is away.

Stand-in properties:
- Same class as the reserved kerbal (pilot/engineer/scientist).
- **Randomized** attributes (courage, stupidity, name). Not cloned from the original — this prevents roster homogenization over time.
- 0 XP (level 0), as with any new kerbal.
- Free — no funds cost. The reservation is a Parsek artifact, not a player choice, so Parsek covers the cost.

The stand-in stays until the original kerbal is real again: home with nothing booked, or aboard his real ship at the end of his saved flights (9.4.1 rule 2). Then:

- If the stand-in was **never used** in any recording → **deleted** from roster.
- If the stand-in **was used** in a recording -> **retired** (unassignable, but remains in KSP's roster until the player dismisses them).

**A stand-in who flew (owner ruling 2026-12-22, option "Keep, greyed out, can be dismissed"; todo STAND-IN-WHO-FLEW-IS-DELETED).** The player-level rules:
- Once the original kerbal is back, a stand-in who flew a committed mission stays in the Astronaut Complex, marked `Retired`. He is never offered for a flight, fills no crew place and does not raise the next hire's price.
- The player can dismiss him with stock's own button. The dismissal stays on the timeline like any firing (9.12.1). He leaves the roster at once: unlike any other fired kerbal he does not go back among the applicants, so he cannot be hired again. After its date he is gone for good, through every recalculation, save, load and rewind that lands after it. When the original is held again after that date, a NEW stand-in takes the seat.
- After a rewind to before that date he is back, because he had not been fired yet: he is reserved until his own recorded flights end (9.3), then stands in again and may fly. He leaves on the date. When a flight he is on crosses the date, he leaves once that flight is over, the ship it left him in has come back (or never will: its spawn was given up, or it was retired at the KSC) and he is aboard no ship.
- A stand-in who is already gone (deleted by an older build) stays gone. He is made again only when his seat needs him NOW, after a rewind to while the original is held.
- So nobody who ever stood in can become the player's own kerbal, and a flight always belongs to the kerbal who flew it (9.2). Stock can draw a new applicant with a gone stand-in's name; that is another kerbal, whom Parsek never removes or greys.

**How it is derived.** "Flew" is who sat in the seats of a flight (`KerbalsModule.NoteWhoFlew` over `ReadCrewSeats`, plus the names of the seat record `PARSEK_SEATED_STANDINS`, 9.5, of both snapshots), because the seat itself carries the owner's name; a flight with no seat record gives the names in its crew. The owner of a seat somebody else sat in did not fly; the guards that keep a kerbal in the game ask whether a flight NAMES him (`IsNamedInAnyRecording`). Nothing new is saved: per name the walk keeps the latest roster row (dismissal, hire, rescue) the ledger's now has reached, and `KerbalsModule.LeavesChain` takes a chain name out of the chain when that row is a dismissal that need not wait, or a hire or rescue (a new kerbal of the name). The dismissal also waits while a ship he was left aboard has still to appear (`VesselSpawner.FindFlightWhoseShipIsStillDue`): the recalculation that crosses the flight's end runs before the spawn, and an orbiting ship waits for the next flight scene. Every chain walk passes such a member by (`HasLeftChain`), and the chain keeps his name, so a rewind finds him again. A retired stand-in missing from the roster is not made again; `ShouldEnsureChainEntryInRoster` asks only whether the seat needs him. `StandInSeatCount.CountRetired` takes the retired out of stock's crew count, and `CrewReservationManager.CleanUpReplacement` keeps a stand-in who flew. **How he leaves.** Stock's `KerbalRoster.SackAvailable` makes him an applicant and tells its listeners; the `KerbalSackPatch` postfix then removes him from the roster, before `AstronautComplex.Xbutton_AvailableCrew` refills the applicant list from it and counts the crew, so the open screen never holds a row of his. A date the clock reaches by itself (after a rewind), and a load that finds him still on the roster, are handled by `KerbalsModule.RemoveDismissedStandIns` in the dismissal pass of the recalculation. It removes only the stand-in himself (`IsTheDismissedStandIn`): stock gives every applicant it draws a date to give up waiting (`UTaR`, set by `AddApplicant`, kept when he is hired), and a stand-in, made as crew, has none. A save from before this ruling holds no dismissed stand-in: the block refused every chain member. The rules are the same when the owner is lost (9.5), in every game mode, and after a Re-Fly: a flight it supersedes no longer counts as flown.

**Implementation note: who sits in a ship that comes back (2026-12-22).** The stand-in fills the ROSTER slot, never the owner's seat in the ship his committed flight left. When that ship becomes real at the flight's end (9.1, "ghost-Jeb becomes real"), the kerbals who flew it are aboard, in a flight, in the Tracking Station and at the Space Center alike; the owner stays held until the ship is recovered (9.3), and his open flight log and carried inventory come back with him. Being aboard does not free him early: the hold is derived from the ledger, not from where he sits. The Space Center used to swap in the stand-in of every held kerbal (v1 todo 167), or leave the seat empty when that stand-in was away. A seat a stand-in FLEW is recorded under its owner's name with a `PARSEK_SEATED_STANDINS` record beside it (9.5), and in every scene it goes back to that stand-in (`KerbalsModule.SeatStandInsWhoFlew`): the owner was not aboard, and his own flight may still be ahead. Every spawn does it on its own copy, never in the stored snapshot (`VesselSpawner.SeatRecordedCrew`, called by the Space Center spawn, by `BuildValidatedRespawnSnapshot(Recording, ...)` for a flight and the Tracking Station, and by the chain-tip spawn), and the dead-crew guard judges the same kerbals (todo STAND-IN-FLOWN-SHIP-SEATS-THE-ORIGINAL). A kerbal who is dead or already aboard another real ship leaves his seat empty in every scene. The spawn that seats an owner drops his stand-in mapping and deletes the stand-in only when he is at the complex: one seated in the same ship or aboard any other real ship stays in the roster (`CrewReservationManager.CleanUpReplacement`; the roster status does not tell, because a rewind frees everybody). The crew of every ship Parsek spawns become Assigned at once (`VesselSpawner.AssignSpawnedCrew`), as stock's next save would make them, so no launch dialog offers a kerbal who is aboard a ship. Todo REWIND-CREW-XP-LOST-TO-STAND-IN.

#### 9.4.1 Only for a kerbal who is at home and booked (owner rulings 2026-12-29)

His words: "i fly Jeb on a mission and he's gone indefinitely; without rewinding, the stock game would require me to hire a new kerbal - so parsek should do the same; if I rewind to a moment after that mission launched, and Jeb is out on the ghost (or spawned) mission away from home, then I would also have to hire a new kerbal - this is stock behavior; if I rewind to before that mission - Jeb is basically available at the KSC but he's reserved [...] in this specific case we should offer a new Kerbal as a replacement for reserved Jeb, so we don't disadvantage the player". And, on how long: "stand-in stays until Jeb becomes real (not a ghost)".

**The player's rules.**
1. When you go back to a time when a kerbal is at the Space Center but booked for a later saved flight, a free rookie of his trade stands in for him. Nobody stands in for a kerbal who is away: hire one, as in the stock game. "At home" is every moment outside his flights, not only the time before the first: home on day 20 and booked for day 40 counts.
2. The stand-in stays until the kerbal is real again: aboard his real ship at the end of his saved flights, or home with nothing booked. While the kerbal flies as a replay, the stand-in stays. While his ship cannot appear because something stands on its spot, he stays too.
3. A kerbal who dies on the saved flight gets a stand-in like any other, until his last flight is over. After that the crew is one smaller, as in stock (hire, or his respawn). This replaces the first sentence of 9.5 for the time before the death.
4. A stand-in who is left on a station or dies while the kerbal still waits is not replaced: hire. He was the kerbal's place, and the player used it. This replaces "the chain continues" for a dead stand-in (9.5, 9.11 "Stand-in dies within a temporary chain"). The ruling of 2026-12-23 (9.3) stays: rewind to before the stand-in's OWN flight and he is at home and booked, so he gets a stand-in of his own.
5. Unchanged: he starts as a rookie (9.4), one in flight finishes his flight first, one who flew turns grey and can be dismissed. Tourists, applicants not hired yet and kerbals not rescued yet get nobody.
6. Stand-ins a career already has stay until their kerbal is home, by the old rule; the update takes nobody away.

| Jeb launches on day 10, docks with the station on day 12 and stays there. The player is on | Jeb is | Before this rule | The rule |
| --- | --- | --- | --- |
| day 13, never rewound | on the station | free stand-in | hire |
| day 11, after a rewind | on his way, as a replay | free stand-in | hire, unless one was given on day 9 |
| day 13, after a rewind | on the station | free stand-in | hire |
| day 9, after a rewind | at home, booked for day 10 | stand-in | stand-in, gone on day 12 |

**Why.** On the date the player lands on, he has as many usable kerbals at home as he had on that date the first time. The reservation is Parsek's doing, so Parsek covers it; a kerbal the player parked is the player's doing. It needs no "after a rewind" test, because without going back a kerbal is never at home and booked. The rule it replaces gave free crew without end: three kerbals left on a station made three stand-ins without any rewind, and those, left on a station, three more.

**What was weighed** (an Opus and a Fable analysis on his word, both for his model).
- *Leave at the kerbal's launch* (Fable): exactly the stock number of kerbals at every moment. Not taken: the Rewind button lands 15 seconds before the launch, so the stand-in would be gone 15 seconds later, after every normal rewind. The price of the rule taken: rewinding to the launch of a two year Duna trip gives free rookies for two years, while a rewind to one day later gives none.
- *Cover until the last flight ends wherever the player lands* (the earlier proposal): free kerbals for a crew that was away the first time too.
- *Nobody before a death, as today*: the player lands on a day on which he had that pilot the first time and has no one.
- *A new stand-in for each one used up*: going back to day 1 before a launch on day 100 fills any number of stations with free kerbals.
- *A stand-in with the kerbal's own level* (dropped 2026-12-29): the same veteran twice on the same days, once more with each rewind.

**How it is built** (`KerbalsModule.StandInCover.cs`).
- *Where a kerbal is* (`JudgeWhereabouts`): the crew walk notes a span for each of his saved flights, from its start to what ended its hold (recovery, split, dock, termination, respawn), and the clock says whether he is on one, home with another ahead, or past the last one. Two flights less than 5 s apart are one absence. A kerbal who sits in a real ship under way with a flight ahead is away, also when that ship is held back after a rewind or in a Re-Fly because a saved flight uses it later (`ParsekScenario.ReadCrewOfHeldShips`: such a ship is in no list of vessels); a ship on the pad counts as home. Past the last flight, being aboard a real ship decides, not the date: a ship appears later than its flight ends, or not at all.
- *Who covers him* (`ResolveCover`): the walk goes from the slot's owner to whoever stands in for him, and on to whoever stands in for that stand-in, as long as each is held. A stand-in is given only to a kerbal who is home and booked: the first of the chain who is at home, so a rewind meets the same names, else a new one. A kerbal who gets nobody gets no slot.
- *When he came and went*: `CHAIN_ENTRY` keeps `givenUT` and `endedUT` (additive keys, no format step). An entry with neither was given by an older build and covers his kerbal until that one is home (rule 6). A rewind to before `givenUT` does not count him; the end is dated once his kerbal is real, so he does not come back when that kerbal flies again.
- *Loads*: a Re-Fly start and its discard keep the slots in memory (`LoadReconcilePolicy`, `KerbalSlots`), as a rewind does, because the rewind point's save does not know who was given since.
- *Warp to time*: nobody is given while the jump is pending; the day it ends on decides (`IsCoverRecheckDue`).
- *When it is judged again*: `ComputeNextReleaseUT` also stops where a kerbal comes home with another flight ahead and at the end of the last flight of one who is covered, and the seats are judged once more after a crewed ship appeared.
- *Auto-crew* (`CrewAutoAssignPatch`): the seat of a reserved kerbal without a stand-in goes to the next free kerbal, a pilot first when the crew has none. A kerbal whose next flight closes a Re-Fly comes last (rewind design 1.8, rule 10).
- Log lines: `Stand-in given:`, `Stand-in part over:`. Tests: `StandInAtHomeRuleTests`; lane RF-41.

### 9.5 Replacement system — permanent reservations

When a **slot owner** is permanently reserved (DEAD or MIA), or dead and waiting for the stock crew respawn (S8 note in 9.3), Parsek does **not** auto-generate a replacement from his death on. After a rewind to before it he is at home and booked like any other and has a stand-in until his last saved flight is over (9.4.1 rule 3). A recorded death is a finite respawn-pending hold only when it was stamped with respawn on AND nothing keeps the kerbal committed across the dead window. A death merged with an open-ended co-row of the same kerbal (an un-closed Aboard / Unknown row) that starts BEFORE the respawn UT is a permanent loss even with respawn on (owner decision 2026-09-26; `ResolveOpenEndedRespawnDeaths` on the merged set, comparing the earliest open-ended co-row start carried through the merge). The co-row must belong to a flight still on the committed timeline: a Re-Fly merge retires the replaced flight's `Aboard` / `Unknown` crew rows as loss rows (rewind design 6.13, keyed by the row's end so a crew boarded before the rewind point is retired too), so after a merge made from 0.10.7 on a replaced (superseded) flight's crew row never keeps a kerbal from respawning, and a kerbal killed in a merged Re-Fly with respawn on keeps the respawn (REFLY-MERGED-DEATH-PERMANENT-VIA-SUPERSEDED-CO-ROW; a merge made on an older build keeps its untombstoned row, with no migration). A looped segment in the dead kerbal's chain no longer makes the death permanent (operator ruling 2026-09-27: the loop is visual only), so an overlapping open-ended hold can never hand a dead owner a stand-in. An open-ended co-row that starts at or after the respawn UT is a post-respawn reuse: the respawn stays intact and the later flight is an ordinary hold. Before the respawn instant such a merged hold (open-ended, or finite and ending after the respawn) still reads as a loss, and nobody new is given; one given before the death stays until the last saved flight is over (9.4.1 rule 3), and with none he gets one from the respawn on, once he is at home and booked (G6, 9.3 note). The roster shrinks by one. The player must manually hire a new kerbal at KSC, at standard hiring cost, as a normal spending action on the timeline.

The hired kerbal is their own entity — not part of any replacement chain, just a new roster member. This matches vanilla KSP behavior: death has real consequences, the player pays to rebuild their crew.

**A stand-in who dies is not replaced either** (9.4.1 rule 4, 2026-12-29), nor one who is left on a station while the original kerbal still waits: he was the kerbal's place, and the player used it. Rewind to before the stand-in's own flight and he is at home and booked, so he gets a stand-in of his own (9.3).

```
Slot owner dies -> no replacement from then on, roster shrinks, player hires manually.
Stand-in dies or is left out there -> no replacement, player hires manually.
```

**Implementation note: a crew row names the kerbal who flew (a death since 2026-11-03, every ending since 2026-12-23).** The recorder writes the slot owner's name in a stand-in's seat (`TryBackupSnapshot` reverse-maps it) and leaves a `PARSEK_SEATED_STANDINS` record (`seat = owner|standIn`) in the snapshot. `KerbalsModule.ReadCrewSeats` reads the seats of a recording from it (whose seat, who sat there, whether the recording says so), and the `KerbalAssignment` row names who sat there (`LedgerOrchestrator.ExtractCrewFromRecording`). When he dies, the owner keeps his slot and his committed flights, the stand-in takes the death hold (permanent, or until his stock respawn), and the Re-Fly world clause (rewind design section 2.12 Rule 5) reads the death against the stand-in, so a re-fly whose stand-in crashes is not refused because the owner flies later. Without a seat record the row names the owner (#337), except a death, which names the stand-in the snapshot seats (`ResolveCrewRowName`). Until 2026-12-23 only a death was filed this way, so a kerbal who was home stayed reserved while his stand-in was out, and a stand-in's recovery ended the owner's hold. The crew end states of a recording (`Recording.CrewEndStates`) stay keyed by the owner of the seat, so a place that says who flew asks who sat there (`KerbalsModule.WhoSatInSeatOf`, or `ReadCrewSeats` for the whole crew; 2026-12-23): the Timeline's `Lost:` row and launch hover, the Kerbals window, and the stock respawn read at a death. The Missions window and the Mission Profile name who flew too (2026-12-30): the mission model may not read the crew module, so the window hands it the answer (`MissionStructureBuilder.Build(tree, KerbalsModule.WhoSatInSeatOf)`), and the ending beside a name is the one of the seat they sat in. Loops and routes build the structure without it and read whose seat it is. Todos STAND-IN-DEATH-FILED-UNDER-THE-SLOT-OWNER, DESIGN-REVIEW-2026-12-23 (S4-G1, S4-G5).

**Sandbox mode:** kerbals are free and the player can create new ones at will. Permanent loss has no mechanical cost — the player simply creates a replacement.

**Science mode:** funds don't exist, so hiring cost doesn't apply. Permanent loss behaves like sandbox — the player creates a replacement kerbal for free. The roster shrink is cosmetic until the player acts.

**Career mode:** the full permanent-loss mechanics apply — roster shrinks, player pays hiring cost to replace.

### 9.6 Replacement chains

Temporary replacements form a per-slot chain. An original kerbal gets a roster slot the first time somebody stands in for him. Stand-ins fill the slot while he, or the stand-in before them, is at home and booked (9.4.1).

```
Slot example:
  Owner: Jeb (Pilot)
  Chain: [Hanley, Kirrim]

  Jeb flew recording A, UT=1000→2000 (recovered). Rewind to UT=100.
  Jeb at home and booked: Hanley generated. Free.
  Hanley flies recording B, UT=300→800 (recovered). Rewind to UT=100.
  Hanley at home and booked too: Kirrim generated. Free.

  Active occupant at UT=100: Kirrim (deepest in chain, both above booked).
  At UT=800: Hanley reclaims (Kirrim deleted if unused, retired if used).
  At UT=2000: Jeb reclaims (Hanley deleted if unused, retired if used).
```

**A held stand-in's place is taken in the seat he covers (2026-12-23).** He opens no slot and no chain of his own: the owner's chain names the next one. A slot he already has (an older build's, or the one he had as the player's own kerbal before a rewind to before his hire) sleeps while he is a stand-in: its chain counts as displaced. He is never a key of `CrewReplacements` (owner to active stand-in), because that map is read backwards to find whose seat a kerbal sits in; `KerbalsModule.ResolveHeldStandInReplacement` answers for him instead:
- A saved craft that carries him gets the active stand-in in the launch dialog (`CrewAutoAssignPatch.DecideSlotAction`).
- A ship on the pad that carries him (put back by a revert, then merged) gets the active stand-in (`CrewReservationManager.TryResolveSeatSwap`). A ship under way keeps him: he is the crew of its flight.
- The seat an owner left empty is not filled while a stand-in of his is aboard, or outside on EVA and able to board again.

Chain rules:
- Chains are per-slot, ordered by generation.
- The active occupant is the first free kerbal in the chain after the reserved ones. When the last one was used up (away, left behind or dead), there is none, and the player hires (9.4.1).
- When a kerbal reclaims their slot, all deeper stand-ins are displaced (deleted or retired).
- Chains only exist for temporary reservations. Permanent loss exits the chain system.

### 9.7 Retired pool

Retired kerbals are stand-ins that were used in recordings and then displaced when their predecessor reclaimed the slot. They have status RETIRED:

- Remain in KSP's roster until the player dismisses them (9.4).
- Unassignable to new missions by Parsek.
- Do not count toward active roster size, the crew limit or the next hire's price.

Retired status is **derived, not stored**. On rewind, all kerbal state is recomputed from scratch. A kerbal that was retired at UT=3000 may be reactivated as RESERVED at UT=500 if the timeline still has recordings using them.

The retired pool only grows from temporary-reservation stand-ins that were used in recordings. In practice, this means the pool grows slowly — only when a player uses a stand-in in a mission and the original later returns.

### 9.8 Kerbal action schemas

```
KerbalAssignment (recording-associated action — per kerbal per recording)
  recordingId:    string
  kerbalName:     string
  role:           PILOT | ENGINEER | SCIENTIST
  startUT:        float — mission start
  endUT:          float or NULL — recovery/death/MIA UT, NULL if stranded
  endState:       Aboard | Dead | Recovered | Unknown (see 9.3 for STRANDED and MIA)
  xpGained:       float - unused, always 0; experience is in KerbalExperience rows (9.9)

KerbalHire (spending action — career only)
  ut:             double — frozen KSC time
  sequence:       int — order within that UT
  kerbalName:     string
  cost:           float — funds spent
  role:           PILOT | ENGINEER | SCIENTIST

KerbalDismissal (roster action, Space Center only; owner ruling 2026-10-28, section 9.12.1)
  ut:             double - the dismissal instant (held-through UT inside a lead window)
  sequence:       int - order within that UT
  kerbalName:     string
  role:           PILOT | ENGINEER | SCIENTIST
  effect:         the kerbal leaves the roster (becomes an applicant) once the clock
                  reaches ut, or when he is home when a flight carries him past it;
                  before it he is refused every crew seat and a second dismissal;
                  moves no pool

KerbalRescue (recording-associated action)
  ut:             double - when stock made him crew (the pickup, 9.10)
  recordingId:    string — the recording that rescued this kerbal
  kerbalName:     string — the rescued kerbal's name
  role:           PILOT | ENGINEER | SCIENTIST

KerbalRecovered (ledger action written at a real-vessel recovery; implementation 2026-09-23)
  ut:             double — the recovery instant
  recordingId:    string — the committed recording the recovered vessel continues
  kerbalName:     string — the recovered kerbal, the name his crew row carries (who flew, not whose seat it was)
  role:           PILOT | ENGINEER | SCIENTIST
  effect:         ends the kerbal's STRANDED / Unknown holds from that recording's tree
                  that ended by the recovery, at ut

VesselRecovered (ledger action written at a player recovery of a real vessel; owner rulings 2026-10-03)
  ut:             double - the recovery instant
  recordingId:    string - the committed recording the recovered vessel continues (one row per owning tree)
  vesselName:     string - the recovered vessel's name (diagnostic)
  vesselPid:      uint - the recovered live vessel's persistentId (diagnostic)
  effect:         spawn evidence only: RecoveredRecordingEvidence reads the recording as
                  recovered, so its vessel is never spawned again; moves no pool

VesselDestroyed (ledger action of a flight that destroyed another recording's ship; 2026-12-23)
  ut:              double - the moment the ship was lost
  recordingId:     string - the flight that destroyed it; empty when nothing was recording
  lostRecordingId: string - the committed recording that left the ship in the world (one row per owning tree)
  lostVesselGuid:  string - the lost ship's launch guid
  vesselName:      string - the lost ship's name (diagnostic)
  vesselPid:       uint - the lost live vessel's persistentId (with the guid, finds it in a restored world)
  effect:          spawn evidence only: the lost ship is never spawned again, and after a rewind
                   to before ut it is a ghost until then; moves no pool

ResourceScanUnlocked (ledger action written when a resource scan unlocks a body or biome; owner ruling 2026-10-06)
  ut:             double - the unlock instant
  recordingId:    string - the live recording that made the scan; empty at the Space Center
  scanBody:       string - the scanned body's name (resolved to the stock planet id at patch time)
  scanBiome:      string - the biome a surface scanner unlocked; absent for a whole-body survey
  effect:         the state patcher unlocks the body / biome in ResourceMap once the clock
                  reaches ut, add-only; moves no pool

MilestoneRecordReached (ledger action written when a world record is first reached without pay; owner ruling 2026-12-01)
  ut:                   double - the last improvement of the unpaid record in its recording (stock's date)
  recordingId:          string - the live recording; empty for a pre-recording reach
  milestoneId:          string - RecordsAltitude | RecordsDepth | RecordsSpeed | RecordsDistance
  milestoneRecordReach: double - the unpaid record value, below the first reward threshold
  effect:               the replay restores the record node reached with that value and date
                        while no threshold of it is credited; moves no pool

ScienceLabEarning (ledger action written when the science lab pays out stored science)
  ut:             double - the payout instant
  recordingId:    string - the live recording; empty at the Space Center (a recovery there)
  scienceAwarded: float  - the pool credit (R&D science after minus before the stock call)
  method:         Transmitted | Recovered
  effect:         credits the science pool uncapped when the walk reaches ut

KerbalStandIn (reserved type, never written; stand-ins are saved in KERBAL_SLOTS)
  kerbalName:     string — procedurally generated
  role:           PILOT | ENGINEER | SCIENTIST
  replacesKerbal: string — who this stand-in fills for
  courage:        float — randomized
  stupidity:      float — randomized
```

### 9.9 XP accumulation

KSP's XP system is achievement-based: a kerbal earns XP for flyby, orbit, landing, and flag planting on each celestial body, but only once per body per achievement type. Repeat visits to the same body yield no additional XP. The ledger stores the career-log entries KSP wrote at a recovery as one `KerbalExperience` row (for example "Landed Kerbin, Flight Kerbin, Recovered"), and stock's own rules turn the entries into a level.

**XP banks on recovery only.** A kerbal must return to Kerbin for XP to be credited. A stranded kerbal accumulates achievements during their mission but does not receive the XP until a rescue recording recovers them. Until then he has no `KerbalExperience` row for that flight.

Because the reservation system enforces strictly sequential usage (no overlapping missions), XP accumulates in chronological order with no conflicts. The walk takes the `KerbalExperience` rows up to now and puts the union of their entries back into the kerbal's career log.

### 9.10 Kerbal existence timeline

Not all kerbals exist from UT=0:

- **Default crew** (Jeb, Bill, Val, Bob): exist from UT=0.
- **Hired kerbals**: exist from their hire UT onward.
  - **After a rewind to before the hire (2026-12-23, todo DESIGN-REVIEW-2026-12-23 S4-G4):** nobody stands in for a kerbal who is not on the crew yet. He is held for the flights he flies later, but his seat does not exist, so the roster does not shrink (9.4) and a stand-in there would be a free hired kerbal who fills a crew place and makes the next hire dearer, the reason a tourist and a rescued kerbal get none. From the hire on, ordinary rules. Mechanics: per name the walk keeps the earliest roster row still ahead of the ledger's now; when it is a `KerbalHire`, the hold gets no slot (`KerbalsModule.IsHireStillAhead`). A kerbal dismissed and hired again counts as crew until the dismissal. A slot he has from the later timeline (a plain rewind keeps the slots in memory) keeps its names and offers nobody until then (`KerbalSlot.OwnerNotOnCrewYet`, derived each walk, not saved; the rescued kerbal's slot too). The clock crossing the hire row recalculates, so his stand-in appears then. Log line `Not hired yet: '<name>' held until ...`.
- **Rescued kerbals**: exist from the recovery UT of the recording that rescued them. Rescue contracts spawn a stranded kerbal in orbit or on a surface; completing the rescue and recovering adds them to the roster for free (no hiring cost). This is a recording-associated action — the rescued kerbal's appearance is tied to the recording that brought them home.
  - **After a rewind (owner rulings 2026-11-30, `parsek-rewind-to-separation-design.md` section 1.8 rules 7-8):** a kerbal a committed mission rescued is a ghost until that rescue flight ends: not usable crew, no stand-in. When the rescue flight ends he becomes crew where the flight left him (aboard its end vessel, or at the Astronaut Complex if it was recovered); if the loaded save does not hold him at all (the contract appeared after the rewind point), he is created as crew then, under his name. The stranded vessel he was taken from is a ghost until the rescue, then a real empty derelict where the committed history left it. Mechanics: stock creates the stranded kerbal Unowned at the contract OFFER and flips him to Crew when the player acquires him (decompiled `RecoverAsset.OnParameterStateChange`: `type = Crew` when AcquireCrew completes, again when RecoverKerbal completes; RSQ-5's flight shows AcquireCrew completing at the map Switch-To onto his stranded vessel, before he leaves it), so the `KerbalRescue` row is dated at that switch and tagged to the switch segment the switch starts. The reached-rescue pass (after the reached hires, before the reached dismissals, in every applied patch pass; `KerbalsModule.PromoteReachedCommittedRescues`, todo REWOUND-RESCUE-KERBAL-NEVER-JOINS-ROSTER) acts when the clock reaches the rescue flight's end (`LedgerOrchestrator.ResolveRescueFlightEndUT`: the latest end among the rescue row's recording and his KerbalAssignment rows in that tree) and the rescue is still his name's latest committed roster row (a later dismissal, hire or stand-in of the name hides it: stock can give an expired applicant's name to a new Unowned contract kerbal). It makes an Unowned kerbal of that name Crew under the crew suppression; an Assigned one aboard no vessel also becomes Available (stock's `KerbalRoster.ValidateAssignments` does the same at every load); a missing one is created as Crew with the recorded trait, Available. Dead or Missing in the loaded world: left alone. While the walk clock is before that flight's end, his hold gets no slot and no stand-in, as for a tourist, whatever later flights also hold him (`KerbalsModule.IsStrandedByRescueFlight`; with no readable clock, only a hold whose every row is the rescue tree's, `IsRescueFlightHold`); from the end on, ordinary rules. A rescue no recording owns (no live recorder, no tag) is written to the ledger at once like a hire. The stranded vessel: a rewind holds it as a ghost until the committed pickup and then brings it back empty (rewind design section 10.13, todo REWOUND-RESCUE-POD-STAYS-LIVE).
- **Stand-in kerbals**: exist from the moment they're given (a rewind to a time when their kerbal is at home and booked, 9.4.1).

A kerbal cannot be assigned to a recording that starts before their existence UT. This is naturally enforced: hired kerbals don't appear in the roster until after the hire action, rescued kerbals don't appear until their rescue recording recovers, and stand-ins don't appear until they're generated.

### 9.11 Verified scenarios

Note: a flight holds the kerbal who flew it, a stand-in booked for his own flight gets a stand-in of his own, and one who flew is kept as RETIRED (2026-12-23). A stand-in comes only after a rewind to a time when his kerbal is at home and booked (2026-12-29, 9.4.1); the scenarios were rewritten for it. A death is filed under the stand-in, as shown. Limit: a flight with no seat record (before 2026-11-03) is read as the slot owner's.

**Simple reservation and return:**

```
Starting roster: Jeb (P), Bill (E), Val (P), Bob (S). Size = 4.

COMMIT Recording A: Jeb, UT=1000→2000 (recovered). He is home: nobody stands in.

REWIND to UT=900:
  Jeb at home and booked for UT=1000. Generate Hanley (P, random attrs). Free.
  Active: [Hanley, Bill, Val, Bob] = 4 ✓

FAST-FORWARD to UT=1500:
  Jeb flies as a replay. Hanley stays.

FAST-FORWARD to UT=2100:
  Jeb free. Reclaims slot. Hanley unused → DELETE.
  Active: [Jeb, Bill, Val, Bob] = 4 ✓
```

**Deep chain, all stand-ins used:**

```
COMMIT Recording A: Jeb, UT=1000→3000 (recovered). REWIND to UT=400:
  Jeb booked. Generate Hanley (P).

COMMIT Recording B: Hanley, UT=500→2500 (recovered). REWIND to UT=100:
  Jeb and Hanley booked. Generate Kirrim (P).

COMMIT Recording C: Kirrim, UT=200→2000 (recovered). REWIND to UT=100:
  All three booked. Generate Dunford (P).
  Active: [Dunford, Bill, Val, Bob] = 4 ✓

FAST-FORWARD to UT=2100:
  Kirrim free. Reclaims from Dunford. Dunford unused → DELETE.
  Active: [Kirrim, Bill, Val, Bob] = 4 ✓

FAST-FORWARD to UT=2600:
  Hanley free. Reclaims from Kirrim. Kirrim used → RETIRED.
  Active: [Hanley, Bill, Val, Bob] = 4 ✓

FAST-FORWARD to UT=3100:
  Jeb free. Reclaims from Hanley. Hanley used → RETIRED.
  Active: [Jeb, Bill, Val, Bob] = 4 ✓
  Retired: [Kirrim, Hanley]
```

**Stranded then rescued:**

```
COMMIT Recording A: Jeb, UT=1000→STRANDED on Mun (landed UT=1400).
  Jeb reserved UT=0→INDEFINITE (open-ended temporary). He is away: nobody stands in, hire.
  Active: [Bill, Val, Bob] = 3.

COMMIT Recording B: Rescue mission, picks up Jeb at UT=3000, recovers UT=3500.
  Jeb's reservation updated: UT=0→3500. He is home and free from then on.

REWIND to UT=900:
  Jeb at home and booked. Generate Hanley (P). Free.
  He stays while Jeb is on the Mun as part of A and until B is over at UT=3500.

REWIND to UT=2000 instead, nobody given before:
  Jeb is on the Mun, away. Nobody stands in: hire.
```

**Rewind recomputes everything:**

```
State at UT=3100 from deep chain scenario:
  Active: [Jeb, Bill, Val, Bob] = 4
  Retired: [Kirrim, Hanley]

REWIND to UT=100:
  Recalculate all reservations from ledger:
    Jeb: reserved UT=0→3000 (recording A)
    Hanley: reserved UT=0→2500 (recording B)
    Kirrim: reserved UT=0→2000 (recording C)
  All three at home and booked at UT=100. Need a stand-in.
  Hanley and Kirrim reactivated as RESERVED (were retired).
  Dunford made again (P) for the active slot.
  Active: [Dunford, Bill, Val, Bob] = 4 ✓
  Retired: [] (all reserved, none retired at this UT)
```

**Multi-crew mission:**

```
COMMIT Recording A: Jeb + Bill, UT=1000→2000 (both recovered). REWIND to UT=900:
  Jeb booked. Generate Hanley (P). Bill booked. Generate Derrick (E).
  Active: [Hanley, Derrick, Val, Bob] = 4 ✓

FAST-FORWARD to UT=2100:
  Jeb reclaims from Hanley. Hanley unused → DELETE.
  Bill reclaims from Derrick. Derrick unused → DELETE.
  Active: [Jeb, Bill, Val, Bob] = 4 ✓
```

**Stand-in dies, or is left on a station:**

```
COMMIT Recording A: Jeb, UT=1000→2000 (recovered). REWIND to UT=400:
  Jeb booked. Generate Hanley (P).
  Active: [Hanley, Bill, Val, Bob] = 4 ✓

COMMIT Recording B: Hanley, UT=500→700 (DEAD).
  Jeb still waits, his place was used. Nobody new: hire.
  Active: [Bill, Val, Bob] = 3.

REWIND to UT=400:
  Jeb and Hanley both at home and booked. Generate Kirrim (P).
  He covers Hanley until Hanley's flight is over at UT=700.

FAST-FORWARD to UT=2100:
  Jeb free. Reclaims slot. Hanley is dead.
  Active: [Jeb, Bill, Val, Bob] = 4 ✓
```

**Permanent loss: the kerbal himself dies on the saved flight:**

```
COMMIT Recording A: Jeb, UT=1000→1200 (DEAD).
  Permanent. No replacement. Roster shrinks.
  Active: [_, Bill, Val, Bob] = 3.

REWIND to UT=900:
  Jeb at home and booked. Generate Hanley (P). Free.
  Active: [Hanley, Bill, Val, Bob] = 4 ✓

FAST-FORWARD to UT=1300:
  Jeb is lost, his last flight is over. Hanley unused → DELETE.
  Active: [_, Bill, Val, Bob] = 3.

Player hires Wehrner (P) at KSC. Spending action: -25000 funds.
  Wehrner is independent: not in any chain.
  Active: [Wehrner, Bill, Val, Bob] = 4 ✓
```

### 9.12 Dismissal rules

In vanilla KSP, the Astronaut Complex allows the player to dismiss (fire) kerbals from the roster. With Parsek's reservation and chain system, dismissal interacts with several kerbal categories differently.

**A kerbal can be fired once he is home and no committed flight still ahead of the clock needs him, also when he has flown (owner, 2026-12-29; todo DESIGN-REVIEW-2026-12-23 S4-G3).** The dismissal stays on the timeline on its date, and after a rewind to before that date he is there again (9.12.1). His place in the Astronaut Complex is free at once: stock counts only crew, and a fired kerbal is an applicant. Parsek still refuses to dismiss any kerbal it manages now: a reserved kerbal, and a stand-in who holds or may still hold a seat. Before this ruling a kerbal who had flown one committed flight could never be fired, so a career at the crew limit (5 or 12) could not make room.

One question answers it for every hold: is he managed now (`KerbalsModule.ShouldBlockDismissal`: any hold the crew walk reports, whatever its reason, or a place in a chain), or does a committed flight name him while he is aboard a ship (stock's own status does not tell in the second after a rewind, `KspStatePatcher.ReadCrewAboardAnyVessel`)?

Rationale by category:

- **Reserved kerbals**: a committed flight ahead, or one that is replayed now, would lose its kerbal. A flight that ended with him aboard holds him until that ship is recovered; a kerbal who is lost is held until the stock respawn, or for good.
- **Stand-ins reserved for their own recorded flight**: as any reserved kerbal (9.3).
- **Active stand-ins**: they exist to maintain roster stability. Dismissing one would leave a slot empty, defeating the purpose of the replacement system.
- **Retired kerbals**: not protected (owner ruling 2026-12-22, 9.4). Ghosts are raw GameObjects rendered from sidecar data and don't need live roster entries for playback, and a rewind to before the dismissal has him back. While a committed flight of his still lies ahead, or the ship it left him in is still out, he is reserved, not retired (9.3), and the dismissal is refused.

- **Kerbals who are home again after their flights**: not protected (owner, 2026-12-29). The flights behind the clock replay without him, for the reason given for the retired ones, and a rewind to before one of them is a rewind to before the dismissal, so he is back to fly it. A slot he owns stays saved with his name; nobody stands in for him, because nothing holds him.
- **A tourist** has no dismiss button in stock (`AstronautComplex.AddItem_Available`). A kerbal of a contract who is crew (a rescued one) follows the rules above.

The other protections of a kerbal a committed flight names do not change with this ruling: a crew mod's editor cannot give him another name or profession, and the accept effect of a contract does not touch him (`KerbalsModule.HasPartInTimeline`).

#### 9.12.1 A dismissal stays on the timeline (owner ruling 2026-10-28, option A; todo KERBAL-DISMISSAL-ON-THE-TIMELINE)

A Space Center dismissal is a timeline event, exactly like a hire. Example: fire Bob at 10:00, then Rewind-to-Launch to 9:50. After the rewind Bob is back on the roster (the rewind save has him), but he is marked "dismissed at 10:00": he cannot be put in a crew and cannot be fired again before 10:00. When the clock reaches 10:00 (warp or play past it) he leaves the roster once. A plain Rewind-to-Launch only moves the clock and never undoes the committed firing.

**What stock does (KSP 1.12.5, decompiled).** The Astronaut Complex's dismiss button (`AstronautComplex.Xbutton_AvailableCrew`) calls `KerbalRoster.SackAvailable`, which requires an Available `Crew` kerbal, sets `type = Applicant` and then fires `GameEvents.OnCrewmemberSacked(pcm, activeCrewCount)` (IL order: the `type` setter, then `Fire`), so a listener already sees an applicant; the setter changes neither name nor trait, which is all the capture reads. The kerbal stays in the roster as an applicant; nothing listens to the event for money, so a dismissal moves no funds, science or reputation. `KerbalRoster.Remove` (`onKerbalRemoved`, Parsek's `CrewRemoved` event) is a different thing: stock's applicant expiry (`KerbalRoster.Update` removes an applicant whose `UTaR` passed, which includes a sacked kerbal whose old applicant deadline is gone) and the Lost list's dead removal. `CrewRemoved` is therefore NOT the dismissal and still produces no row.

**The row.** `KerbalDismissal` (an additive `GameActionType`, no schema bump): `ut`, `kerbalName`, `kerbalRole`. Captured from `OnCrewmemberSacked` as a `CrewDismissed` game-state event and written through the Space Center door (`LedgerOrchestrator.OnKscSpending`), so it is untagged, sequenced, and dated through `LedgerHeldWindow.StampKscOriginRow` like every Space Center row (inside a Rewind-to-Launch lead window it is dated at the held-through UT). It moves no pool (identity registry: `NoEconomicEffect`, key "kerbal name + UT"); a kerbal may be dismissed, hired again and dismissed again, each its own row. Not captured: Parsek's own roster writes (`SuppressCrewEvents`) and anything during action replay (`IsReplayingActions`).

**When he leaves.** After every patch pass (after the committed hires the pass makes), each kerbal name whose latest committed roster row (walk order) at or before the ledger's now is a `KerbalDismissal` (a row that puts a kerbal of that name on the roster, `KerbalHire`, `KerbalRescue` or `KerbalStandIn`, ends it: stock reuses an expired applicant's name for a later rescued kerbal or stand-in, who is not demoted) is put back among the applicants the way `SackAvailable` does, minus its event: `type = Applicant` under `SuppressionGuard.Crew`, so no new row is recorded and the dismissal block does not see it. "Now" is the kerbal walk's own clock (`KerbalsModule.WalkClockUT`: the loaded save's UT inside OnLoad, else the walk cutoff, else the pending rewind target, else the live clock) raised to the held-through UT. The pass is idempotent by state: a kerbal already an applicant, or gone from the roster, is left alone, so he leaves once however many passes run. **A dismissal inside a flight takes effect when he is home (owner, 2026-12-29).** A flight can carry him past T although no new crew takes him before it: a Re-Fly of one of his flights can end later than the first one did. While a committed flight still holds him, or he is aboard a ship, the pass leaves him on the roster (`KerbalsModule.MustDismissalWait`, log line `Committed dismissal reached but '<name>' still ...`), and the recalculation at the end of that hold makes the dismissal. A flight he begins only after the timeline hires him again does not delay it. A kerbal who is not Available for any other reason is left on the roster with a Warn and retried on the next pass. Skipped while a rewind's UT adjustment is pending and while the clock is not ready (UT 0). The clock cursor in the Space Center, the Tracking Station and FLIGHT reaches the row like any other row, so a warp past T removes him at T; a flight with a live recording defers that patch and removes him at the next applied pass.

**What is blocked before T.** One predicate, a committed future `KerbalDismissal` entry in `CommittedFutureIndex` (kind `KerbalDismissal`, key kerbal name, future = `row.UT > now`; it replaces the old informational `KerbalRetire` kind and its milestone fallback, which read `CrewRemoved` and so never saw a dismissal):
- crew assignment: `KerbalsModule.ShouldFilterFromCrewDialog` answers true, so the VAB/SPH crew dialog greys his row and every seat path refuses him, and the editor auto-assign clears his seat;
- a second dismissal: `KerbalDismissalPatch.DescribeDismissalRefusal` answers first with the dismissal text, so the Astronaut Complex's dismiss button is greyed and `Xbutton_AvailableCrew` / `SackAvailable` / `Remove` refuse with the Action Blocked dialog. An applicant is not fired (a rewind to before his hire leaves him one, and stock's applicant expiry reaches `Remove`), so neither the refusal nor the mark applies to him.

**The mark** (stock-control annotation rule, D1). On the Astronaut Complex Available row: the row's own stock label reads `Dismissed on <date>`, the dismiss button is in stock's disabled-with-reason state (title `Dismissed later`, caption `Dismissed on <date>, blocked by timeline until then.`), and the same sentence is appended to the stock crew tooltip. In the VAB/SPH crew dialog the greyed row's trait line reads `Dismissed on <date>` and its locked tooltip carries the sentence. In Parsek's Kerbals window his row reads `Dismissed on <date>` with the same sentence as its hover, and is listed above the closed fold also when he never flew (owner, 2026-12-29; S4-G6; `docs/dev/design-gui-kerbals-window.md` ruling 20). Mark and block read the one index predicate, so a mark never sits on a live control and a block never comes without its mark. The Timeline hover of the future row reads `Holds Dismiss and crew assignment for this kerbal until <date>.`

**Re-Fly.** A Re-Fly retires only rows tagged to the superseded flights; a Space Center dismissal belongs to no recording (and `TombstoneEligibility` lists the type as never eligible), so it is never tombstoned and a Re-Fly started before T leaves it committed (the RP quicksave has him on the roster; he leaves at T, or when he is home if the Re-Fly carries him past T, as above).

**Who a dismissal row names.** When it is written: a kerbal who is home and whom no committed flight holds, whether he has flown or not (9.12), or a retired stand-in whose flights are over (9.4). A later rewind or Re-Fly can put a flight across its date; then it waits, as above.

Traced (Jeb flies A, 1000 to 2000, recovered; fired at 3000):
- Rewind to 2500: he is on the roster, marked `Dismissed on <3000>`, not offered for a crew, and leaves at 3000.
- Rewind to 500: he is held for A until 2000 like after any rewind, a stand-in covers his seat meanwhile, then he is marked, and he leaves at 3000. The stand-in leaves when A is over, as always.
- A Re-Fly of a piece of A brings him home at 3500 instead: he is held until 3500 and leaves then.
- The Re-Fly leaves him in orbit: he stays on the crew until that ship is recovered, and leaves then.
- He is hired again at 4000 and flies B from 4100: he leaves at 3000 and joins again at 4000; B does not delay the dismissal.

**A dismissed stand-in before T** (9.4). While he is held for his own recorded flight (9.3) he is refused like any reserved kerbal. While he is the active stand-in the blocks above do not apply to him: his seat needs him, so he reads `Stand-in for <owner>`, may be put in a crew, and his Dismiss is refused with the stand-in text. When his owner is back before T he is retired and carries the `Dismissed on <date>` mark. At T the pass passes him by while a committed flight has him aboard, its ship has still to appear or he is in any ship (`KerbalsModule.MustDismissalWait`; his roster status does not tell, because a rewind frees everybody), and removes him from the roster on the first pass after it.

**Chosen readings** (not answered by the ruling, picked to match how hires behave):
- "Leaves the roster" is stock's own result of a dismissal: he becomes an applicant (stock may later expire him from the applicant list as it does after any dismissal). A dismissed stand-in is the exception: he leaves for good (9.4).
- A dismissal row ends the walk's ownership of a hire (`PurchaseOwnershipBook`), so hiring him again after T is charged, the way a Rebuild ends a facility level.
- Before T the pending dismissal also blocks the editor's automatic crew; the in-flight crew moves (EVA, transfer) are untouched, since only a kerbal a committed flight holds is refused there and a pending-dismissal kerbal is refused every new seat until T. He can be aboard only in a flight that already had him (a rewind to before it, a Re-Fly of it), and that flight holds him.

### 9.13 Astronaut Complex capacity

The Astronaut Complex building level caps how many kerbals the player can hire (Level 1: 5, Level 2: 12, Level 3: unlimited). This cap only restricts player-initiated hiring. In vanilla KSP, rescued kerbals bypass the cap.

Parsek's system-generated kerbals (stand-ins and retired) also bypass the Astronaut Complex cap: a held owner, his stand-ins held for flights of their own and his active stand-in count as one, a retired stand-in not at all. A held kerbal nobody stands in for counts as himself, as in stock (`StandInSeatCount`; log line `Active crew count: raw= seatSharingPairs= result= [retired=] [heldStandIns=]`). They are not player hires - they are Parsek's internal roster management. The cap only governs what the player can do at the hiring screen.

This means the total number of kerbals in KSP's roster can exceed the Astronaut Complex cap due to stand-ins and retired kerbals. This is consistent with vanilla behavior (rescued kerbals already exceed the cap) and should not cause KSP issues.

### 9.14 Open questions

- **Rescue mechanics:** RESOLVED. Stock turns the stranded kerbal into crew when the rescuer takes him aboard; Parsek records that as `KerbalRescue` under his name (9.10).
- **KSP's MIA respawn:** KSP can respawn MIA kerbals after a configurable delay. Should Parsek model this, or treat MIA as permanently gone and let KSP handle the respawn outside the ledger? RESOLVED (owner ruling S8, 2026-09-26): a recorded death follows the stock respawn policy stamped at the death; see the 9.3 implementation note.
- **Stand-in naming:** Should Parsek use KSP's procedural name generator, or maintain its own? KSP's generator avoids name collisions with existing roster members. RESOLVED: stand-in names are persisted in KERBAL_SLOTS ConfigNode and reused across recalculations.
- **Sandbox mode:** The reservation system applies (prevents duplicate kerbals), but replacement is trivial (free, unlimited). Does sandbox need the chain system at all, or just the reservation check? RESOLVED: sandbox uses the full chain system (prevents duplicate kerbals regardless of game mode).
- **Retired kerbal cleanup:** Should there be a mechanism for the player to acknowledge and permanently remove retired kerbals from the roster (beyond blocking dismissal)? The retired pool could grow over a long career. RESOLVED (owner ruling 2026-12-22): the player dismisses them; see 9.4.

### 15.15 Implementation Architecture (Post-Build)

**The kerbals module participates in the unified recalculation walk as a registered first-tier `IResourceModule`.** `KerbalsModule` implements `IResourceModule` and is registered at `RecalculationModuleSet.ModuleTier.FirstTier` in the production module set `LedgerOrchestrator.Initialize` builds (the migration tracked as T42 is complete). Its `ProcessAction` consumes `KerbalAssignment` actions during the walk, and its `PostWalk` builds the replacement chains and computes the retired stand-in set. It also reads crew presence from `RecordingStore.CommittedRecordings` (vessel snapshots) to drive reservation, because kerbal identity is anchored to which crew are on which vessel, not to discrete actions alone.

**Why:** Kerbal reservation depends on crew presence in vessel snapshots (which crew members are on which vessel), not on discrete game actions alone. `KerbalAssignment` actions are generated at commit time via `LedgerOrchestrator.CreateKerbalAssignmentActions` (from crew snapshot data) and are consumed by `KerbalsModule.ProcessAction` in the walk. `KerbalHire` IS produced by `GameStateEventConverter` and consumed by `FundsModule` (for hiring cost deduction). `KerbalRescue` is written when stock turns a stranded kerbal into crew during a flight, and makes him crew again at the rescue flight's end after a rewind (9.10). `KerbalStandIn` exists in the enum but nothing writes it: stand-ins are kept in the `KERBAL_SLOTS` node.

**Chain and reservation system:** Operates as designed (UT=0 reservation, replacement chains, retired pool, dismissal protection). Fully integrated into the engine walk as a first-tier IResourceModule (T42). ProcessAction consumes KerbalAssignment actions; PostWalk builds chains and retired set; ApplyToRoster called by orchestrator after the walk.

---

## 12. Facilities Module

**Status:** Implemented. Covers: spending schemas, visual state management, and the destruction/repair lifecycle.

**Game mode applicability:** Levels and costs exist in Career only. Destruction and repair are recorded and replayed in every mode, at no cost outside Career, unless the difficulty option "Indestructible Facilities" is on.

KSC facilities are buildings with discrete levels that gate player capabilities. The facility module tracks upgrade costs, destruction events, and repair costs for funds accounting, and sets each building's level and damage when the clock reaches its rows.

### 10.1 KSP's facility system

KSP has approximately 9 facilities, each with 3 levels (1 = basic, 2 = upgraded, 3 = fully upgraded). Key facilities and what they gate:

- **Launchpad / Runway**: vessel size and mass limits.
- **VAB / SPH**: part count limits.
- **Tracking Station**: tracking range, patched conics detail.
- **Astronaut Complex**: roster capacity, EVA capability.
- **Mission Control**: active contract slot limits.
- **R&D**: tech node access, science experiment availability.
- **Administration**: strategy slot limits.

Upgrading costs funds. Buildings can also be destroyed (player crashes into KSC) and repaired (costs funds).

### 10.2 Facility action schemas

```
FacilityUpgrade (spending action)
  ut:           double - frozen KSC time
  sequence:     int - order within that UT
  facilityId:   string - "LaunchPad" / "VehicleAssemblyBuilding" / etc.
  toLevel:      int - the facility's level from this UT on (2 or 3; 1 or 2 for a downgrade)
  facilityCost: float - the funds stock deducted for it (code field: FacilityCost)
  facilityDowngrade: bool, sparse - true when the row LOWERS the level (code field: FacilityDowngrade)
  levelIndex:   int, sparse - the building's own 0-based level (code field: FacilityLevelIndex)
  levelCount:   int, sparse - how many levels the building had (code field: FacilityLevelCount)

FacilityDestruction (recording-associated action, or a direct KSC row)
  ut:           double - when the building collapsed (stock OnKSCStructureCollapsing)
  recordingId:  string - the recording live at the collapse; null when none was
  facilityId:   string - the DestructibleBuilding id ("SpaceCenter/LaunchPad/Facility/<part>")

FacilityRepair (spending action)
  ut:           double - frozen KSC time (stock OnKSCStructureRepairing)
  sequence:     int - order within that UT
  facilityId:   string - the DestructibleBuilding id
  facilityCost: float - this building's share of the funds stock deducted (code field: FacilityCost)
```

Upgrades and repairs are KSC spending actions (frozen UT, sequenced). A destruction during a recorded flight is recording-associated: it becomes a ledger row when that recording commits, is dropped with the recording on a revert discard, re-homed as a direct row on a non-revert discard (stock has already saved the building down), and retired by a Re-Fly that supersedes the flight. A destruction with no live recorder (before a flight's recording starts, or the KSC debug Demolish) is a direct row at its UT. A KSP load to before a direct row prunes it like any other KSC action; a Parsek rewind keeps it as a future row that the walk applies only once the clock passes it.

Destruction and repair are keyed by the single DestructibleBuilding id; a facility is several buildings, and it is destroyed while any of them is. One stock repair (`SpaceCenterBuilding.RepairFacility`) repairs every destroyed building of the facility and deducts one `FundsChanged(StructureRepair)` total (`RepairCost` summed over the destroyed buildings, times `Career.FundsLossMultiplier`); Parsek writes one FacilityRepair per building carrying its share, as one batch, so the KSC reconciliation sums them against the single debit. That FundsChanged event is not converted to a funds row by any other path, so the repair row is the one place the spend is counted. Upgrading a destroyed facility repairs it for free (stock `ResetStructures`), recorded as zero-cost repair rows, written in one batch with the upgrade row.

One stock upgrade (`SpaceCenterBuilding.UpgradeFacility`) deducts one `FundsChanged(StructureConstruction)` (`upgradeLevels[level + 1].levelCost` times `Career.FundsLossMultiplier`, nothing in a game without funds) BEFORE `SetLevel` raises the event the upgrade row is recorded from. Parsek reads that debit as the funds handler observes it inside the call, so the row carries what the pool actually lost (net of a strategy discount, whose funds share no strategy row records for this event-derived reason) and the KSC reconciliation pairs it with that one event. A level change no `UpgradeFacility` call observed (the scene-change poll) carries cost 0 rather than a guessed one. Rows written at cost 0 before this capture take their debit on load when the saved `FundsChanged(StructureConstruction)` event of the row's own tag and UT still proves it, and are left as stored otherwise.

A paid downgrade is the same kind of row. Stock's KSC facility menu, opened with Left Ctrl held on an out-of-service facility above level 1 (outside Mission mode), shows a "Rebuild lvl N" button that calls the private `SpaceCenterBuilding.DowngradeFacility(Funding.Instance != null)`: one `FundsChanged(StructureConstruction)` debit of 0.667 times `upgradeLevels[level - 1].levelCost` times `Career.FundsLossMultiplier`, the free `ResetStructures`, then `SetLevel(level - 1)`. The same capture scope, opened in downgrade mode by a prefix on that method, stamps the FacilityDowngraded event with the observed debit, and the event becomes a FacilityUpgrade row to the lower tier marked `facilityDowngrade` (written in one batch with the free repairs, or at commit when tagged). The row type is the upgrade's because every reader of it reads "the facility is at tier `toLevel` from this UT on, for `facilityCost`": the facility walk assigns the level, the funds walk charges the cost, the KSC reconciliation pairs it with the StructureConstruction debit, and the tombstone, patch and slot readers key on the facility and the level. The marker is read where the word "upgrade" would be wrong: the description ("Downgrade X -> Lv.N"), the Timeline's legacy-event twin (FacilityDowngraded), the stock-screen reservation index (a Rebuild row is indexed as a facility level change like an upgrade, its `CommittedFutureEntry.FacilityDowngrade` giving the direction, which the slot forecasts read to set the limit to the lower level's and the reservation text reads to say `Rebuilt to level N`), and the legacy cost-0 upgrade repair and estimate (never applied to a downgrade). A committed Rebuild therefore holds the facility's Upgrade and Rebuild buttons until it passes (owner ruling 2026-10-07, section 14.4); a committed ordinary upgrade holds only the Rebuild, since an upgrade bought earlier makes the later row not counted (owner ruling 2026-12-06). A level drop no `DowngradeFacility` call made (the scene-change poll, another mod, Mission mode's facility limits) stays an informational event with no row.

### 10.3 Funds accounting

All three action types participate in the unified funds walk:

- **Upgrade**: deducts funds at the upgrade UT (a downgrade row the same way, at its UT).
- **Repair**: deducts funds at the repair UT.
- **Destruction**: no direct funds cost (the destruction itself is free; the cost comes from the subsequent repair). A new flight's destruction that makes a committed repair chargeable needs no rule of its own: the repair cost falls under the reserved floor and debt of section 3.13 (owner ruling 2026-10-21).

### 10.4 Visual state management

A building changes for real when the clock reaches its row, at 1x and in warp: at the Space Center, in the Tracking Station and in flight, one recalculation runs when the clock crosses it and patches KSP's own facility state (`CareerLedgerClockCursor`). There is no separate visual-only replay. While a flight records, only destruction and repair rows show at once; a level change waits for the next warp start or the commit (15.3 "Warp cycle", 15.5 AS BUILT).

```
For each facility, walk events in UT order:
  UPGRADE:     set visual to new level
  DESTRUCTION: set visual to destroyed
  REPAIR:      set visual to pre-destruction level
```

Between a destruction and its repair, the building is visually destroyed. This window can be any duration — the player repairs whenever they choose.

```
UT=500:  Upgrade launchpad to level 2       visual: level 2
UT=1000: Destruction (recording A crash)    visual: destroyed
UT=1000 to UT=1100: launchpad visually destroyed
UT=1100: Repair                             visual: level 2
UT=2000: Upgrade to level 3                 visual: level 3
```

Ghost vessels whose recordings include launches during the destroyed window still replay normally — ghosts are rendered from sidecar trajectory data and don't interact with KSP's facility system.

The end of a warp in flight runs one more full patch (see 15.2 "Two-phase pattern").

**Live building patch contract (as built).** Facility LEVELS are patched from the walk. Building destroyed / intact state is not: a walk with no UT cutoff (commit, scene load, a cold load before the clock is ready, warp start) contains rows dated after now. `FacilityStatePatcher.PatchLiveDestructionState` instead folds the effective ledger, per DestructibleBuilding, to the last FacilityDestruction / FacilityRepair row at or before live UT, and acts only where that row contradicts the live building: demolish an intact building whose last row is a destruction, repair a destroyed one whose last row is a repair. A building with no row at or before now is never touched (nothing is restored from the absence of a row: stock's own state travels with every save, rewind and revert, and the ledger cannot tell a building stock restored from one it should restore), a building mid-collapse or mid-repair is left to stock's animation, and nothing is patched while a flight is recording, its tree is uncommitted or pending (that flight's collapses are not in the ledger yet), or before the universe clock is ready, or while `ParsekScenario.OnLoad` is on the stack (it runs before stock loads the save into the buildings, with the pre-load clock); a contradicting row after a scene-change load therefore waits for the next recalc. A building not yet registered with the current `ScenarioDestructibles` is skipped too, since until registration it reads its default intact state.

### 10.5 Derived facility level

The facility level at any UT is derivable by walking the action history: start at default level (1), apply upgrades, destructions, and repairs in order. Every recalculation patches the level derived at the current UT into KSP's state.

**Install level (a career Parsek joined mid-way).** The default a facility starts at is its level at the install, not a fixed 1: the earliest game-state baseline (lowest UT; the first capture of a save, which the rewind baseline prune always keeps) records each facility's normalized level the way stock's own `ProtoUpgradeable.GetLevel` reads it: the registered building's level, else the `lvl` the save's `ScenarioUpgradeableFacilities` node holds (`StockFacilityLevels.TryReadNormalized`, the probes and resolver the uninstall gap takeover reads too). The buildings register only once the scene's facility objects start, after the scenario modules loaded, so the install capture in `ParsekScenario.OnLoad` reads the saved level in every scene; a mid-career install appends ParsekScenario after the facility scenario, so that level is there. When the facility scenario has not loaded yet (a save whose ParsekScenario node comes first), the capture records why and a career's cold load reads the levels again a frame later, then once a second, at most 10 times, then one Warn (`GameStateStore.CaptureInstallBaseline`; todo INSTALL-BASELINE-FACILITY-LEVELS-EMPTY). `FacilitiesModule.ResolveInstallLevels` maps it to a tier with the upgrade converter's formula (`round(norm * 2) + 1`, clamped to 1..3). `LedgerOrchestrator.PrepareRecalculationWalk` hands that set to the module before every walk (`SetInstallLevels`, one Verbose line when it changes). It is read in four places: the walk starts a facility with no row yet at its install level (an upgrade row 2 -> 3 on a pad that was at 2 before the install reads `fromLevel=2`), the module's level queries and the Mission Control / Administration slot limits fall back to it, and the patch (`FacilityStatePatcher.BuildFacilityPatchTargets`) defaults a facility whose rows left the walk (a rewind or clock cutoff before its upgrade row, a Re-Fly tombstone, `ForceDefaultFacilitiesForNextPatch`) to it; the Space Center slot forecast in the Timeline's Contracts and Strategies hovers (`CareerSlotSummary.Build`, through `LedgerOrchestrator.FacilityInstallLevels`) starts Mission Control and Administration there too. So a building the player upgraded before installing Parsek never drops below the level he bought outside the ledger, while a rewind still takes back every upgrade the committed timeline makes later. Only the earliest baseline is read, because a later one holds levels the ledger's own rows made; a facility the earliest baseline does not name (a sandbox or science game has no facility scenario, and a save whose install baseline was written before this read keeps it empty) keeps the default 1. A facility that ANY `FacilityUpgrade` row (any state, tombstoned or superseded included) names at or before the earliest baseline's UT also keeps the default 1: that baseline was read after a ledger-paid upgrade, so its level is not one bought outside the ledger (one Verbose `ledgerPaidFallbacks=N` count on the install-level line). On a new career the earliest baseline holds the start levels, so nothing changes there; a career that starts with upgraded buildings (a mod or a custom start) now defaults to those levels. A facility with no row is still never patched: stock's own level travels with the save.

### 10.6 Open questions

- **Destruction detection:** How does Parsek detect building destruction during a recording? RESOLVED: `GameStateFacilityRecorder` subscribes to the synchronous `GameEvents.OnKSCStructureCollapsing` / `OnKSCStructureRepairing` (fired inside `DestructibleBuilding.Demolish` / `Repair`), plus a Harmony scope on `SpaceCenterBuilding.RepairFacility` for the cost and a `ResetStructures` hook for the free repair inside an upgrade. The scene-load `IsDestroyed` poll remains a same-instance safety net only (a fresh recorder seeds its cache and polls in the same call).
- **Partial destruction:** Can individual buildings be destroyed independently, or does KSP group them? RESOLVED: independently - each `DestructibleBuilding` collapses on its own, and the actions are keyed per building (see 10.2).
- **CustomBarnKit interaction:** CustomBarnKit modifies facility costs and progression tiers. Does the ledger need to account for non-standard level counts or costs, or does it just record what KSP reports? RESOLVED: costs are what stock deducted; a level on a building with its own number of levels is stored exactly (`levelIndex` / `levelCount`, see 10.2).

---

## 13. Strategies Module

**Status:** Implemented. Covers: blocks against the committed timeline, the active-set patch, and conversions booked as their own rows.

**Game mode applicability:** Not applicable in sandbox or Science mode (no Administration building). Active in Career mode only. Strategies are lightly used by most players but affect resource balances when active, so Parsek must track them for correctness.

### 11.1 KSP's strategy system

Strategies are policies set in the Administration building. Stock has three kinds: converters (a share of one resource becomes another), modifiers (a bonus or a discount on some payments, section 11.5) and one-time exchanges. A converter has:

- **Source resource**: the resource being diverted from (funds, science, or reputation).
- **Target resource**: the resource being diverted to.
- **Commitment slider**: controls the diversion percentage; its top is 25% at Administration level 1, 60% at level 2 and 100% at level 3.
- **Setup cost**: a one-time cost in funds, science, reputation or a mix of them, as the strategy's config says, paid at activation.

Strategies act on many stock payments through their currency-modifier query, not on contract rewards alone: contract advances and penalties, milestones, experiment science, part purchases and repairs too (section 11.5).

**Constraints:**
- Limited active strategy slots (Administration building level: 1 at level 1, 3 at level 2, 5 at level 3; a mod's own numbers are read from the game, a later upgrade at its exact level when the mod adds levels, `StrategySlotLimits`).
- Conflicting strategies (they share a group tag) cannot be active simultaneously. KSP enforces this natively.
- Strategies are activated and deactivated at KSC (frozen UT).

### 11.2 Strategy action schemas

```
StrategyActivate (KSC action)
  ut:             double — frozen KSC time
  sequence:       int — order within same UT
  strategyId:     string — e.g. "UnpaidResearch" / "PatentsLicensing"
  sourceResource: enum — FUNDS | SCIENCE | REPUTATION
  targetResource: enum — FUNDS | SCIENCE | REPUTATION
  commitment:     float - the slider share, up to 1.0 at Administration level 3
  setupCost / setupSci / setupRep: float - the one-time funds, science and reputation cost (IMMUTABLE)

StrategyDeactivate (KSC action)
  ut:             double — frozen KSC time
  sequence:       int
  strategyId:     string
```

The funds, science and reputation parts of the setup cost are each deducted by their own module when it processes the `StrategyActivate` row.

### 11.3 Strategy blocks against the committed timeline

**Correction (2026-09-25, stock-UI overlay program PR 5).** An earlier draft specified a UT=0 reservation that blocked every new strategy activation while any strategy was on the timeline. No code ever implemented it (`StrategiesModule.GetAvailableSlots` had no caller), and it is not the rule. The shipped rule lives at the stock control (`StrategyReservationPredicates`, reference `docs/dev/research/stock-ui-reservation-overlays-2026-09-25.md` section 10 step 5):

- **Activation of S is refused** when the committed timeline activates S later, when activating S now leaves no free slot at a committed future activation, or when, with S still active at a committed activation of another strategy, stock's own conflict rule (`StrategySystem.HasConflictingActiveStrategies`, over group tags) would refuse that activation. The slot check is a peak walk: the strategies active in stock now plus S, then the committed future activations and deactivations in UT order (deactivations first at the same UT; a strategy switched on and off at that one UT, as a one-time exchanger is, holds its slot only for that moment), with the limit raised at each committed Administration upgrade and set to the lower level's at a committed Rebuild; refuse when the count exceeds the limit at any committed activation.
- **Deactivation of S by the player is refused** while a committed StrategyActivate or StrategyDeactivate row for S is still ahead. No other committed row depends on S being active: contract rewards and strategy conversions are captured after stock applied the strategy and replay as recorded (section 11.4 note).
- **Stock auto-expiry is never refused.** Expiry exists only with KSPCommunityFixes' StrategyDuration fix; it goes through `Strategy.Deactivate()` gated on `CanBeDeactivated`, which Parsek leaves unpatched, and it is captured as a StrategyDeactivate row like any deactivation, filed under no flight because the clock caused it (section 3.14).

- **A strategy's own Activate and Deactivate at one UT keep the order the player made them in** (the walk's capture order, section 3.15 step 2), and the strategy's state after that UT is the later row's: started and cancelled at one instant reads off, cancelled and restarted reads on. Every reader of "the strategy's latest committed row at or before now" (the state patch, the per-frame expiry hold, the mid-scene activation, the hover) uses that one order; a pair recorded with no capture order reads the deactivation first, so the strategy stays on.

- **Strategia's levels are one strategy** (todo STRATEGIA-SUPPORT, part 3; `StrategiaStrategies`). In Strategia and ReStrategia the levels I, II and III of a strategy replace each other: activating one switches the other off and costs only the difference. So a level is refused while the timeline activates another level of the same strategy later, and while it would replace a running level the timeline ends later. In the slot check a level takes the place of the level it replaces, and the click reservation (section 3.13) asks for the difference only.
- **Strategia's own exclusions count like stock's conflict rule:** one program at a time, and one of Pilot, Engineer and Scientist Focus. A strategy that would make the mod refuse a later activation of the timeline is refused.
- **Strategia keeps one slot of the building free for a level change** (its `CanActivate`: 1, 2 and 3 strategies, not 2, 3 and 4), so the slot check and the Career window use one less.

The original rationale (a new strategy could divert earnings that committed spendings downstream rely on) does not hold for stock strategies: the walk never re-derives a committed reward from the active strategy set, so a present-day activation or deactivation cannot change a committed row's value.

These predicates read the committed-future index shared by every stock-screen block (`StrategyReservationGate` over `CommittedFutureIndex`). How the Administration building shows them (stock's own reason line, greyed Accept / Cancel with a tooltip, stock-first precedence, the shared explanation text) is described with the other stock screens in section 14.

### 11.4 Transforms during recalculation

**Note (as shipped, #439 Phase A):** the walk does not apply this transform. Stock strategies transform a contract reward through `GameEvents.Modifiers.OnCurrencyModifierQuery` before the completion is captured, so the captured reward is already post-transform and `StrategiesModule.TransformContractReward` is a logged identity no-op; strategy currency conversions are captured as their own rows (StrategyScienceDebit / Credit, the StrategyConverter funds and reputation sources). The design below is kept for reference.

**Built (section 3.15 item 7).** A conversion leg captured inside a stock award's currency-modifier query carries that award as its cause (`conversionCause`), and the replay scales the leg by the share of the cause the walk counted: a not-counted duplicate converts nothing, a partly counted record or a capped science row converts its part. A leg with no positive evidence of a cause (a mod paying with a strategy reason) stays as captured. The walk runs a second pass only when some leg moves. Mechanism: section 3.15 item 7.

During the recalculation walk, when a contract reward is processed, the walk checks which strategies are active at that UT. If a matching strategy is active (its source resource matches one of the reward types), the reward is transformed:

```
For each contract reward at this UT:
  For each active strategy at this UT:
    if strategy.sourceResource matches a reward type on this contract:
      diverted = rewardAmount × strategy.commitment
      rewardAmount -= diverted
      targetRewardAmount += diverted × conversionRate
```

**Note (v0.3):** `conversionRate` is hardcoded to 1.0 (deferred item D2). Actual KSP strategy conversion rates need to be extracted from strategy definitions.

The transform happens between the contracts first-tier resolution (which sets the effective flag) and the second-tier crediting (which adds effective values to funds/rep/science running balances). Only effective contract completions are transformed — non-effective duplicates produce zero rewards and therefore zero transforms.

The conversion rate (how much target resource you get per unit of diverted source resource) is defined by KSP's strategy configuration. The coding agent should extract these rates from KSP's strategy definitions.

**Implementation mechanism:** Strategy transforms write to `TransformedFundsReward`, `TransformedScienceReward`, and `TransformedRepReward` derived fields on the `GameAction` object — NOT the persisted fields. The `RecalculationEngine` resets these to the original values before each walk. Second-tier modules (`FundsModule`, `ReputationModule`) read the Transformed fields when processing `ContractComplete` actions.

### 11.5 What strategies affect, and how each effect is booked

**Correction (2026-10-28, PR #2313).** An earlier draft said strategies transform only contract rewards. Stock strategies act through the currency-modifier query of many stock payments, and Parsek books each effect as a conversion leg that belongs to the payment it changed (section 3.15 item 7, `StrategyConversionCapture`, `ConversionLegBinding`):

- **Contract rewards, advances and penalties** - the converters (Appreciation Campaign and Outsourced R&D divert funds, Fundraising Campaign and Unpaid Research Program divert reputation) and Leadership Initiative's multiplier on contract funds, science and reputation.
- **Milestone awards** (reason `Progression`) - Leadership Initiative's multiplier.
- **Science from experiments, transmitted or recovered** - Patents Licensing takes a share and pays it out as funds; the share is the strategy's own row, and the experiment row keeps the subject's value.
- **Part and part upgrade purchases and building repairs** - Aggressive Negotiations' funds discount, a funds leg on the purchase or repair row, plus its reputation cost.

Not converted by a funds leg: a rollout's and a facility upgrade's funds, and an exchanger's output, are booked at what stock charged or paid, already net of the strategy. A vessel recovery is booked at stock's payout (section 15.11); funds a strategy converts from recovered science are that strategy's leg, not part of the recovery.

### 11.6 Verified scenarios

**Basic transform within active window:**

```
Strategy "Unpaid Research" activated at UT=300 (10% REP→SCIENCE, setup cost: -5 rep).

UT=100: Milestone +10k funds, +15 rep.         (no transform — milestone)
UT=300: Strategy activates. Setup: -5 rep.
UT=400: Contract reward +40k funds, +50 rep.    → transformed: +45 rep, +5 science.
UT=600: Contract reward +30k funds, +30 rep.    → transformed: +27 rep, +3 science.
UT=700: Strategy deactivated.
UT=800: Contract reward +20k funds, +40 rep.    (no transform — outside window)
```

**Strategy window and retroactive commit:**

```
Strategy active UT=200 to UT=600.
Contract "Orbit Mun" completed at UT=300 (inside window). +50 rep → 45 rep + 5 science.

Retroactive commit: rec_B completes same contract at UT=100 (BEFORE window).
  UT=100: effective=true. +50 rep (full — outside window). +0 science.
  UT=300: effective=false (duplicate). +0 rep, +0 science.

Result: credit shifted to UT=100. No strategy diversion applied.
Rep goes UP (lost the 5 rep that was diverted). Science goes DOWN (lost the 5 science bonus).
Total resource value redistributed — not a paradox, just a different outcome.
```

**A committed activation holds the slot it needs:**

```
Admin building: 1 slot. Strategy A activated at UT=1000 (committed).

Player rewinds to UT=500. Wants to activate Strategy B.
  Peak walk: {B} at 500, {B, A} at 1000 -> 2 > 1. BLOCKED:
  "A committed activation of 'A' on <date> needs this slot."

With a committed Admin upgrade to level 2 (3 slots) at UT=800, the same
activation is allowed.
```

### 11.7 KSP state patching

After every ledger recalculation that patches KSP state, `KspStatePatcher.PatchStrategies` (`StrategyStatePatcher.cs`) makes `StrategySystem` match the walk's active set:

- A ledger-active, stock-inactive strategy is switched on through `Strategy.Load(ConfigNode)` with the committed activation date and commitment factor: no setup charge (the walk already charged it) and no `Activate()` call, so no capture.
- A stock-active strategy the ledger has inactive is switched off through `Unregister()` plus the private `isActive` flag: no refund, and no `Deactivate()` call (which KSPCF's minimum-duration gate could refuse).
- A strategy the ledger never activated (active before the save had a ledger) is left alone; the walk reads its captured end as unmanaged (`StrategiesModule.IsUnmanagedDeactivate`: one rate-limited Verbose line per strategy), while the end of a strategy the walk did activate and already ended stays a Warn.
- An activation dated after now, or a strategy whose next committed row is a deactivation, is left as is: a recalculation without a current-UT cutoff walks past now, and those rows apply when the clock reaches them. Since 0.10.7 the patcher rebuilds the active set at the current clock from the committed rows first (`ResolveLedgerActiveAtNow`), and `StrategyActivationGate` switches a committed activation on in the frame the clock crosses its UT, so no recalculation has to come first; a one-time currency exchanger is never switched on again (section 3.14).
- Stock fills its strategy list one frame after `StrategySystem.OnLoad` (a coroutine), after the synchronous ksp-load recalculation. A patch that finds the list not loaded waits, and a postfix on the private `StrategySystem.LoadStrategies` runs it with the requesting walk's snapshot once the list exists (Career only; dropped by a newer recalculation, a scene change or another save).
- A strategy switched on gets no saved effect values, as its first activation had none, with three exceptions for Strategia (`StrategiaStrategies.AddEffectMemory`): a monthly payment counts its month from the activation, or a strategy switched off and later on again would pay every month between at once; a level that replaces another at that moment takes over the reputation the other gave (Free Ice Cream takes it back when it ends), which the mod hands over only while both are on; and an advance reads as paid. The Slot Machine's drawn numbers are not kept: contracts finished after a rewind draw new ones, and those already on the timeline keep the reward they paid.
- Nothing is switched while stock's own `Activate()` or `Deactivate()` runs (`StrategyStockCallScope`). Strategia switches the replaced level off from inside the new level's `Activate()`, and that row recalculates before the new level's row is written: the new level would be switched off as unknown, stock would register its effects all the same, and the next patch would register them again.
- A strategy switched on after its `ActivateUT + LongestDuration` expires on stock's next tick (KSPCF) and records a real StrategyDeactivate row at now: benign and one-shot.

Conflict checking (group tags) is KSP-native, and the activation block mirrors it against committed activations. `Strategy.Load` bypasses it, so a ledger state stock's rule would not allow is applied as the ledger has it and warned once, never resolved by switching a strategy off.

### 11.8 Open questions

- **Conversion rates:** RESOLVED. Not needed: what each strategy took and gave is captured as rows of its own (11.4 note).
- **Strategy mods:** RESOLVED (owner, 2026-12-28: full support). Strategia and ReStrategia are supported: contract packs (section 3.15 step 8), direct payments (step 9), levels, exclusions, slots and effect memory (11.3, 11.7).
- **Player usage patterns:** RESOLVED. The module is built.

---

## 14. Stock-Screen Reservation Layer

**Status:** Implemented (0.10.5). Plan, block audit and owner rulings: `docs/dev/research/stock-ui-reservation-overlays-2026-09-25.md`.

**Game mode applicability:** A block applies wherever its stock screen exists and the effective ledger holds a committed future row of its kind; most kinds (contracts, strategies, facility upgrades, hires, part purchases) exist only in Career. Parsek is inert in Mission and Scenario games (section 1.5).

Several reservations in this document protect committed history that lies AFTER the current UT: a tech node, part purchase, hire, facility upgrade or repair, contract accept or resolution, or strategy change that the committed timeline makes later, and a kerbal a committed flight holds. Repeating such an action now would apply or charge it twice when the clock reaches the committed row. Parsek refuses these actions at the stock control the player is about to click, and explains the refusal on that same control.

### 14.1 The committed-future index

Every stock-screen block and mark reads one index, `CommittedFutureIndex` (`CommittedFutureIndex.cs`), built over the effective ledger:

- **Committed.** A row counts when it is in the effective ledger (`EffectiveState.ComputeELS`: not tombstoned) AND either has no recording (a KSC-origin row, written the moment the player acted) or belongs to a recording in the Effective Recording Set (`EffectiveState.ComputeERS`: committed, not superseded, not session-suppressed). A row tagged to the live or pending tree or to a Re-Fly provisional reserves nothing: a flight still in progress never blocks a Space Center action.
- **Future.** A committed row is future when `row.UT > now`, strictly (`CommittedFutureIndex.IsFuture`). A row AT now is already applied, matching the walk's `UT <= cutoff` rule (section 3.8).
- **Keys.** Rows are grouped by kind and key and sorted by UT: tech id, facility id, destructible building id, contract guid (accept, complete, fail, cancel), kerbal name (hire, dismissal), strategy id (activate, deactivate), part name (entry-cost purchase) and part upgrade name (upgrade purchase). The index also keeps every committed `KerbalAssignment`, so a kerbal's explanation can name the flight that holds him (`ResolveHoldAssignment`).
- **Lifetime.** `CommittedFutureIndexCache.Current` rebuilds only when an input changes (the identity of the ELS / ERS lists, a milestone fingerprint, or an explicit `Invalidate` from `LedgerTimelineSignal.OnTimelineDataChanged`). Every query takes `now` explicitly, so a block lifts as soon as the clock passes the last committed row, with no rebuild. When the clock cannot be read, `now` is UT 0, which over-blocks rather than under-blocks.

Kerbal holds themselves are the derived reservations of `KerbalsModule` (section 11); the index only supplies the committed assignments for their text.

### 14.2 The pairing rule and the stock-mechanism rule

- **Pairing.** For every clickable kind, the mark on the control and the click-block behind it read the SAME predicate over the SAME index instance (`StockUiReservationPredicates`, `StrategyReservationPredicates`, `StockUiDecorationQuery`), so they cannot disagree. A mark with no block would mislead; a block with no mark is a surprise. Each block also has a Harmony backstop on the stock method behind the control (for example `RDTech.UnlockTech`, `Contract.Accept` / `Decline` / `Cancel`, `SpaceCenterBuilding.UpgradeFacility`, `KerbalRoster.SackAvailable`, `FlightEVA.spawnEVA`, `CrewTransfer.Create`), so a call from anywhere else, Contract Configurator's Accept included, is refused with the same text.
- **Stock mechanisms only** (owner ruling D1, 2026-09-25; the stock-control annotation exception to the "no new player-facing UI surfaces" rule in `.claude/CLAUDE.md`). An annotation uses only what the stock control already has: its disabled / greyed state, text appended to its existing stock tooltip or description, stock's own reason field (`Strategy.CanBeActivated` reason, `CrewListItem.SetButtonEnabled` caption), the row's own status or label text, or a tint of its existing icon. A greyed button gets its reason on a stock tooltip (`StockUiReasonTooltip`), and gets its exact stock look back when the block lifts (`StockUiGreyedButton`). No Parsek-drawn box, badge, counter or panel appears on a stock screen; an informational mark (a committed completion on an Active contract, a lost or stand-in kerbal) lives only in the row's own label.
- **Stock first.** Where stock itself already refuses the action (no free slot, a strategy conflict, the cost), stock's result and reason stand and Parsek adds at most its dated fact.

### 14.3 One explanation text

`ReservationExplanation` builds one short sentence per reservation kind, and the control's hover, the greyed button's tooltip, the row label and the refused-click dialog (`CommittedActionDialog.ShowBlocked`, titled "Action Blocked") all show that same text. The sentence is the participle, the date and time (`KSPUtil.PrintDateCompact` with hour and minute), then "blocked by timeline until then.", e.g. `Researched on Y1, D06, 14:05, blocked by timeline until then.` or, for a kerbal, `Reserved by timeline for 'Mun Lander' until Y1, D09, 18:40.` It never says "committed" or "your timeline". Block reasons are drawn in stock's own reason orange. The Timeline window's row hover reads the same check to say which stock control a future row holds (`Holds Research in R&D until ...`).

### 14.4 Screen by screen

| Screen | Refused while a committed row is ahead | Mark |
|---|---|---|
| R&D | Research of a node the timeline researches later, and purchase of a part or part upgrade it buys later (with entry purchases on), only while that later row has no capture number; a numbered row, paid or free, leaves the click allowed earlier (owner ruling 2026-12-06, below). Purchase-all skips every part with any committed purchase ahead and names it, and is greyed when only such parts remain | Tinted node icon; the reason in the node tooltip and side-panel description; greyed Research / Purchase-all with a tooltip; the part tooltip greys its purchase button (also in the VAB / SPH part list), and the upgrade tooltip greys its purchase button for an upgrade the timeline buys later |
| Mission Control | Accept and Decline of an offer the timeline accepts later; Cancel of an Active contract it completes, fails or cancels later; Accept of any other offer while the slot forecast says it would starve a committed accept (section 8.2) | Row label `- Accepted on Y1, D03` / `- Completed on Y2, D114`; the reason at the end of the detail panel; greyed buttons with tooltips. The slot block has no row mark by design |
| Administration | Activating a strategy the timeline activates later, one that would take a slot a committed activation needs, or one that would conflict with a committed activation; cancelling one the timeline deactivates or re-activates later (section 11.3) | Stock's own reason line in the description panel; greyed Accept / Cancel with a tooltip |
| Astronaut Complex | Hiring an applicant the timeline hires later; dismissing a reserved kerbal, a stand-in (a retired one whose flights are over may be dismissed, section 9.4), a kerbal who flew a saved flight and is aboard a ship, and any kerbal the timeline dismisses later (section 9.12) | The row's own status label (`Hired on ...`, `Dismissed on ...`, `Reserved until ...`, `Lost`, `Retired`, `Stand-in for Bill Kerman`); stock's locked-with-reason button state. A stand-in's dismissal reads e.g. `Standing in for Bill Kerman, reserved by timeline for 'Mun Lander' until Y1, D09, 18:40.` |
| KSC facility menu | Rebuild (stock's Left Ctrl "Rebuild lvl N", a paid downgrade) of a facility while a later committed level change of it, an upgrade or a Rebuild, is ahead: levels are absolute, so an earlier level change would rewrite the recorded one (owner ruling 2026-10-07; lifts after the last one). Upgrade of a facility only while a committed Rebuild of it, or a committed upgrade row with no capture number (an older save's, which the purchase state rule cannot judge), is ahead; an ordinary committed upgrade no longer holds it (owner ruling 2026-12-06, below). Repair is never held by a committed repair (a covering repair of any cost leaves it allowed earlier, owner ruling 2026-12-06; only the click reservation can grey it). Rebuild of its facility is held while a covering repair of any cost is ahead, Upgrade while a paid one is: both level changes run stock's free `ResetStructures` repair first, so they would repair the building now and rewrite the recorded paid repair; a free covering repair moves no money, so it leaves Upgrade allowed earlier with the note (owner ruling 2026-12-08) | Greyed Upgrade / Rebuild with a tooltip (Rebuild only while stock shows it); the reason in the menu's description, one line per distinct reason. A level change alone reads `Upgraded to level 2 on ...` or `Rebuilt to level 1 on ...`, a covering repair alone `Repaired on ...`; mixed rows are each named with their own participle, earliest first |
| VAB / SPH crew dialog | Seating a kerbal the timeline reserves, has lost, dismisses later, or retired as a stand-in (`KerbalsModule.ShouldFilterFromCrewDialog`) | The kerbal is listed, not hidden, with stock's inactive-crew look, the status in place of his trait (`Reserved until Y1, D07`) and stock's locked-with-reason tooltip |
| Flight | EVA or crew transfer of a kerbal a committed flight holds, aboard a vessel that does not continue a committed flight; stands down during a Re-Fly session (`StockUiFlightCrewDecoration.IsMoveRefused`) | Greyed EVA on the portrait (reason in stock's EVA tooltip); greyed EVA / Transfer in the hatch dialog, with the status on the row's name label |

**Buying a building upgrade earlier (owner ruling 2026-12-06, amends 2026-10-07 for ordinary upgrades only).** After a rewind the player may upgrade a building earlier than the timeline does, if free money pays for it now. The later committed upgrade of a level the player then owns stays on the timeline, reads "Not counted" and is never charged (the purchase state rule, section 3.15 step 6). Money the timeline has reserved for that later upgrade cannot pay for the early one: the reserved floor still counts the later row. Worked example: 200k banked at year 1, a mission pays 400k at year 4, the upgrade costs 150k at year 4. Rewind to year 1 and buy the upgrade now: 50k left. The year 4 mission brings 450k; the old upgrade is not counted, so 450k, the same as the old timeline. Still refused: Rebuild while any committed level change of the facility is ahead; Upgrade while a committed Rebuild of it is ahead (an upgrade now would move the level the Rebuild starts from), while a committed upgrade row with no capture number is ahead (the walk would charge both), and while a committed repair covers the building's current destruction. `StockUiReservationPredicates.HoldsFacilityUpgrade` is the one predicate the menu mark, the `UpgradeFacility` prefix, the `SetLevel` backstop, the refusal text and the Timeline row hover read; the `[FacilityUpgradePatch]` Info line `Allowing facility upgrade: ... left to the purchase state rule` names how many ordinary rows it let pass.

**Buying earlier than the timeline, every purchase (owner ruling 2026-12-06, "free money only").** The upgrade rule above extends to research, part purchase, part upgrade purchase and repair. For each, the control is allowed when every committed row ahead of it is one the walk will not charge once the player has bought now, and a click that is allowed earlier carries a note instead of a block reason.

**A later free action does not block paying earlier (owner ruling 2026-12-06 23:32).** "It doesn't matter if it came for free later, having the freedom to pay for it earlier is more valuable, it should be up to the player." A numbered later row that costs nothing (a free tech unlock, a part bought free beside a paid sibling, a part under bypass-entry-purchase, a repair that came free with a level change) leaves the control allowed like a paid one. The player pays the early price now, the later row reads "Not counted" (`PurchaseAlreadyOwned`, or `FacilityAlreadyIntact` for a repair), and the pool is lower by that price from the early date on for good: the timeline gave the item for free later, and the player chose to have it sooner at a price. Worked example: 100 science, a free unlock of a 45-science node at year 4; rewind to year 1 and research the node: 55 science from year 1 on, and the year 4 gift is not counted. The note says so (below).

| Action | Held by a committed row ahead that | Allowed earlier when the later row is | The later row after the early purchase | Predicate and backstop |
|---|---|---|---|---|
| Research (R&D) | has no capture number | numbered, paid or free (a free unlock) | `PurchaseAlreadyOwned`, not charged | `IsTechResearchBlocked` over `HoldsEarlierPurchase`; `TechResearchPatch` (`ResearchTech`, `UnlockTech`) |
| Part purchase (R&D, VAB / SPH part list) | has no capture number | numbered, paid or free | `PurchaseAlreadyOwned` | `IsPartPurchaseBlocked`; the editor and R&D purchase backstops. Purchase-all: `IsPartPurchaseSkippedInPurchaseAll`, any row ahead |
| Part upgrade purchase | has no capture number | numbered, paid or free | `PurchaseAlreadyOwned` | `IsPartUpgradePurchaseBlocked`; `onPurchaseUpgrade` backstop |
| Facility upgrade | is a Rebuild, has no capture number, or is a paid covering repair | numbered upgrade, or a free covering repair (owner ruling 2026-12-08) | `PurchaseAlreadyOwned`, not applied; a free repair `FacilityAlreadyIntact` | `HoldsFacilityUpgrade` / `FacilityUpgradeBlockers` / `HoldsFacilityUpgradeAsCoveringRepair`; `UpgradeFacility`, `SetLevel` |
| Facility repair | never (only the click reservation refuses it) | any covering repair, paid or free, numbered or not | `FacilityAlreadyIntact`, not charged | `FacilityRepairsLeftToIntactRule` (the note); `RepairFacility` logs the allow line |
| Facility Rebuild | any level change, or a covering repair of any cost (an owned row included) | never | - | `IsFacilityRebuildBlocked`, unchanged |

Still refused, unchanged: hire, contract accept / decline / cancel, strategies, dismissals, rescue and part-recovery completion, the contract and strategy slot forecasts, and every row with no capture number. The click checks of section 3.13 part 3 still apply on top (the funds and science reservation): a purchase allowed earlier is still refused when free money or science cannot pay for it, and that refusal text wins over the note.

**The note.** The slot that would carry the block reason (the node tooltip and side-panel description, the part and upgrade tooltip, the facility menu description and the button's own tooltip) carries a two-sentence note, text only, with no tint and no greyed state: `Researched on <date> on timeline. You can research earlier: the later research is then not charged.`, `Purchased on <date> on timeline. You can purchase earlier: the later purchase is then not charged.` (parts and part upgrades), `Upgraded to level 2 on <date> on timeline. You can upgrade earlier: the later upgrade is then not charged.` (several rows: each level and date, `a later upgrade to a level you already have is then not charged.`), `Repaired on <date> on timeline. You can repair earlier: the later repair is then not charged.` (several repairs: `each later repair`) (`ReservationExplanation.*EarlierNote`). When the later row costs nothing the note says the early purchase is the one that is paid: `Researched on <date> on timeline at no cost. You can research earlier, but you pay for it now.`, `Purchased on <date> on timeline at no cost. You can purchase earlier, but you pay for it now.`, `Repaired on <date> on timeline at no cost. You can repair earlier, but you pay for it now.`; covering repairs some free and some paid read `Repaired on <A> and <B> on timeline. You can repair earlier: you pay for it now, and no later repair is charged.` An Upgrade allowed over a free covering repair names it too: `Upgraded to level 2 on <date> and repaired on <date> on timeline. You can upgrade earlier: it repairs the building now, and the later upgrade and repair are then not charged.`, or with no upgrade ahead `Repaired on <date> on timeline at no cost. You can upgrade earlier: it repairs the building now, and the later repair is then not counted.` R&D purchase-all names a skipped part `Purchased on <date> on timeline, buy it on its own to purchase it earlier.` A note is logged on its own verb (`note screen=... item=... note="..."`), never on `decorate`, so the GUI mirror's pairing rule never reads it as a mark. Every click allowed earlier logs one Info line on its own tag (`Allowing tech research:`, `Allowing part purchase:`, `Allowing part upgrade purchase:`, `Allowing facility upgrade:`, `Allowing facility repair:`) naming the rows left to the rule and, except for the facility upgrade, `laterRowFree=true|false` for the first one; the block lines keep their wording. A research click logs its Info line once: stock runs `UnlockTech` inside the same `ResearchTech` click, and that backstop logs the same line at Verbose.

**Not counted, not named.** After the early purchase only the purchase that counts is named. An owned tech, part or upgrade row leaves the index (section 3.15 step 6); an owned facility upgrade row and a repair the walk finds intact stay in it, marked `OwnedNotCounted`: an owned upgrade row keeps holding the Rebuild until its date (the Rebuild predicate is unchanged), and a repair the walk finds intact holds Upgrade and Rebuild only while its building is destroyed now, but the note and the "left to the rule" count skip them. The Timeline row hover drops its `Holds ...` line on any row the walk does not count, and on a row that itself holds nothing (a numbered research, part or upgrade row, paid or free); its not-counted line says why (`Not counted: already bought earlier on timeline, so nothing was charged.`, `Not counted: already repaired earlier on timeline, so nothing was charged.`).

Worked examples (each after a rewind to year 1; the later row was captured before the rewind, the early one after it):
- Research: 100 science, a 40-science node researched at year 4. Free science now is 60, so the node can be researched now: 60 left; at year 4 the old row is not counted, so 60, the same as the old timeline. Had the node cost 60, free science would be 40 and the science check refuses the click (`TechResearchPatch.IsScienceShort`; the Research button greys over the same predicate).
- Part: 10k, a 1600 part bought at year 4. Buy it now: 8400; at year 4 nothing is charged, 8400.
- Repair: 100k, the VAB destroyed at year 0.5 and repaired for 4000 at year 3. Repair it now: 96k; at year 3 the walk finds it intact and charges nothing, 96k. Before the repair its Upgrade and Rebuild are greyed (stock's free repair inside them would rewrite the recorded repair); once the building is repaired they are held only by what else the timeline has ahead for it.
- Upgrade over its own free repair (owner ruling 2026-12-08): 500k, the VAB destroyed at year 0.5 and upgraded to level 2 for 150k at year 4, whose structure reset repaired it free. Upgrade it now: 350k, and its own reset repairs the building now; at year 4 the free repair reads already intact and the upgrade already owned, 350k, the same as the old timeline. Rebuild stays greyed.
- A second rewind to before the early purchase names the early row only (the old one is still not counted); a career that never rewinds owns nothing early and plays as before.

Strategy legs on a facility upgrade (todo FACILITY-UPGRADE-EARLY-STRATEGY-LEG-CHARGED, fixed 2026-12-08): a reputation or science leg captured under `StructureConstruction` (the funds effect is already inside the upgrade row's observed cost) names its upgrade as its cause (the scope around `UpgradeFacility`), so after an upgrade bought earlier the not-counted old upgrade's leg is not charged either, as for part purchase, part upgrade and repair legs (`ConversionLegFollowsCauseTests`). A leg recorded before that fix names no cause and stays charged as captured.

**Ruled 2026-10-21, narrowed 2026-12-09 (section 3.13 part 3):** Mission Control also greys Decline when its reputation cost would leave a later committed cost unpaid; Accept and Cancel are never greyed for money (decoration kind `ContractReserve`, the reason in the detail panel), and every purchase, strategy setup and launch is greyed with the reason when it would spend reserved money.

The part-purchase and strategy blocks have a state half too: `KspStatePatcher.PatchPurchasedParts` marks a committed purchase purchased when the clock reaches it (no second charge), `KspStatePatcher.PatchUnlockedUpgrades` does the same for a committed part upgrade, and the strategy patch makes stock's active set follow the ledger (section 11.7).

## 15. Gameplay Simulation Findings (v0.4)

Edge cases and gaps discovered by simulating concrete KSP gameplay scenarios against the implementation.

### 15.1 ~~Critical Gaps~~ Resolved

**~~Vessel build cost not captured.~~** FIXED (v0.4). `LedgerOrchestrator.CreateVesselCostActions` injects vessel build cost at commit time from `Recording.PreLaunchFunds` delta as a `FundsSpending` with `source=VESSEL_BUILD` (since then the rollout itself writes the row and the commit takes it over, 15.10; the delta is a leftover check). Only the piece that starts the launch files one: a later piece of a flight the optimizer or a Re-Fly cut carries the same `PreLaunchFunds`, and what the flight lost before the cut is no build cost (`IsLaterChainPiece`).

**~~Vessel recovery funds not captured.~~** FIXED (v0.4). `CreateVesselCostActions` also handles recovery - when `rec.TerminalStateValue == TerminalState.Recovered`, recovery funds are created from trajectory data (since then from stock's own payout, 15.11).

**~~Science and reputation wiped on mid-career Parsek install.~~** FIXED (v0.4). `Ledger.SeedInitialScience` and `Ledger.SeedInitialReputation` are called in `RecalculateAndPatch`, creating `ScienceInitial` and `ReputationInitial` seed actions alongside the existing `FundsInitial`.

**~~Contract science rewards not credited.~~** FIXED. `ScienceModule.ProcessAction` dispatches `ContractComplete` to `ProcessContractScienceReward`, which credits `action.TransformedScienceReward` (the post-strategy-transform value) into effective earnings when `action.Effective == true` (the chronologically first completion gets the credit; later duplicate completions are skipped).

### 15.2 Edge Cases Discovered

**~~Facility destroyed state not patched.~~** FIXED (v0.4). `FacilityStatePatcher.PatchLiveDestructionState` does it: it goes through the `DestructibleBuilding` objects and calls `db.Demolish()` / `db.Repair()` to sync visual state with the ledger's derived destruction state.

**~~Sequence numbers not assigned during event conversion.~~** FIXED. Rows at one frozen UT keep their click order through the capture sequence `cseq` (section 3.15 step 2).

**ContractAccept sorts with spendings, not earnings.** `ContractAccept` is not in `IsEarningType` (it's neither earning nor spending in the classifier). At the same UT, the advance payment processes after explicit earnings. Functionally harmless (the advance still adds to balance before spendings), but semantically inconsistent with "credits before debits."

**~~Multiple strategy transforms stack multiplicatively.~~** Does not apply: Parsek records what stock paid after all strategies acted and never applies a strategy itself (11.4 note).

**~~Recording-associated spending survives reconciliation when recording is pruned.~~** FIXED. `Ledger.Reconcile` prunes a spending tagged to a recording the loaded save does not hold, like an earning (4.3).

**Empty ledger + mid-career = no replay of past events.** When Parsek is installed mid-career, no past event becomes a ledger row: prior tech unlocks, facility upgrades, contract completions and kerbal assignments are NOT in the ledger, and the recalculation walk only knows about events captured by Parsek from this point forward. This is by design (the ledger starts fresh) but means the game actions list will be incomplete for the pre-Parsek period. What the career already holds is kept instead of replayed: the funds, science and reputation seeds; the stock progress already earned (the progress seed); the science each subject already gave (the subject seed, 4.5); each facility's level at the install, which is the default a facility returns to when its later upgrade rows leave the walk (10.5, install level); a researched node no ledger row names, kept rather than re-locked (R&D below); and the contracts Active at that moment, adopted as accepts at the install moment (4.5). Progress made while Parsek was uninstalled and then reinstalled is taken over the same way at the reinstall moment: a cold load whose save UT is past the PARSEK node's `savedAtUT` stamp files rows dated at that moment, tagged `takeover`, that pay nothing (the pools' change is one adjustment row per pool), and the Timeline shows one `Parsek resumed:` row (`docs/dev/design-uninstall-gap-takeover.md`; going back to before the reinstall is refused, owner ruling 7; a result the gap repeated that a committed row dated after the last Parsek save also has keeps the timeline's version, its gap reward removed at the reinstall, owner ruling 8; a tech node, facility level, contract ending or strategy change the timeline repeats after the reinstall keeps the gap's state from the reinstall instead, and the timeline's later row costs and changes nothing, owner ruling 9).

### 15.3 Performance Notes

The recalculation walk is O(n log n) sort + O(n x m) dispatch (n=actions, m=8 modules). For 500 actions, this completes in well under 1ms. The most expensive per-action operation is the reputation curve evaluation (integer-step loop per nominal rep value), but even with 50 rep actions this is trivially fast. LINQ `SortActions` allocates a new list each call - minor GC pressure, could be optimized to sort in-place if needed.

No batching for rapid commits: 10 quick commits = 10 full recalculations. Acceptable for typical gameplay (commits are rare events, not per-frame).

