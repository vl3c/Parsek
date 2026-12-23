# Spike S9: which debug actions a mod can observe (<YYYY-MM-DD>)

Verdict: OWED (draft). The code, the lanes, the run sheet and the summarizer are ready. Every
measured cell below is OWED until `spikes/r0/S9-RUN.md` has been run on the owner's PC.

This draft becomes `docs/dev/research/mp-spike-S9-<YYYY-MM-DD>/README.md` (plan 6.4). Fill it from
`ANSWERS.md`, which `run_s9.py` writes.

## Question
For every stock debug action and switch, can Parsek see it happen, once per press, with
no false positives from normal play; and for every way a milestone completes outside a
flight, can a mod observe it. Settles the 7.12 tool list, its out-of-reach list and the
disclosure wording; waits: R3E-09, R6-01.

## Decides
- Design 7.12: the tool list, the out-of-reach list, the disclosure wording.
- R3E-09: the save-level debug-completion fact, one per completion this spike shows a
  mod can observe (`DISCLOSURE` rows `DEBUG_COMPLETION`, `Standing.DebugCompletions`).
- R6-01: which completions drop from the board and give the `DebugCompleted` mark
  (owner decision D3, design 13.A, OV-34).

## Build
- `mp/spike-s9` at OWED, on `multiplayer` 777fd0edeb.
- Deployed DLL sha256: OWED (the provision log).
- A leased `stock-tree` copy, KSP 1.12.5, DLCs: OWED, mods: OWED (from the instance manifest).
- Env: `PARSEK_SPIKE=S9`, set by `run_s9.py`.

## Procedure as run
`spikes/r0/S9-RUN.md`: seven harness lanes, one KSP start each, nobody at the PC. Record any change
from the run sheet here.

1. Presses, N = 3 per button and 6 clicks per switch, sent to stock's own controls in stock's own
   debug window (`SPIKE-S9-KSC`, `SPIKE-S9-FLIGHT`).
2. Milestone ways, each on a fresh career in its own process, three presses each: Max Progression
   right click, left click, console `/b4d455` (`SPIKE-S9-MS-*`).
3. Control: two ordinary scripted career sessions with the same hooks armed. A: two contracts
   accepted and completed, a hop, a recovery, a facility upgrade, a tech, a quicksave and
   quickload. B: a hop that transmits a crew report, and a recovery (A's ship has no antenna that
   can transmit).

Changes from the plan:
- **Prefixes on entry, not postfixes.** Each hook logs when its target is entered and a Harmony
  finalizer closes it, so an event fired inside a debug action is tagged with it (`scope=`). They
  run first (`Priority.First`): Parsek itself now stops hack gravity, comet kill and teleports in
  a prefix, and Harmony would then skip a later one.
- **No hands.** The owner presses nothing; a click event is sent by code. What that leaves open
  is listed under "Not proved".
- **The Difficulty screen has no apply.** Its seven switches are compiler-generated lambdas that
  write the game parameters at once (decompile), so they are polled, not hooked.
- **Currency changes are a layer of their own.** The add and set methods log only when the reason
  is `TransactionReasons.Cheating`.
- **Max Progression is two ways.** A right click calls `CheatEarlyProgression` (the home body);
  any other click calls `CheatProgression` (every body).
- **Not pressed:** Physics Save (writes the copy's physics file) and the console's `/targetv`
  (targets only); both are hooked.

## Measurements
Paste the tables of `ANSWERS.md`.

| Measure | Value | Pass number | Result |
|---------|-------|-------------|--------|
| Hooks (`s9.hooks`), seven lanes | OWED | 85 applied, 0 missing, 0 failed | OWED |
| Every tool once per press (`s9.press.*`) | OWED | the counts of the run sheet, section 5 | OWED |
| Presses by route: click / value / method | OWED | - | - |
| Presses a real mouse would have reached | OWED | - | - |
| Delay of a polled switch, mean and largest | OWED | - | - |
| Debug lines in ordinary play (`s9.control-observed`) | OWED | 0 in both lanes | OWED |
| Control steps present (`s9.control-steps`) | OWED | all in both lanes | OWED |
| Old cheat window at the Space Center / in flight | OWED / OWED | - | - |
| Gravity after the refused hack (`s9.gravity-unchanged`) | OWED | - | - |

### Classification of each tool
| tool group | expected (decompile) | measured |
|---|---|---|
| funds, science, reputation buttons (12) | entry point | OWED |
| Max Tech, Facilities, XP | entry point | OWED |
| 12 cheat switches | entry point; polled too | OWED |
| object thrower: arming switch; heat; comet colliders | entry point | OWED |
| object thrower: a throw | no entry point | not measured |
| hack gravity: switch, slider, reset | entry point; Parsek refuses the first two | OWED |
| set orbit, rendezvous, set position, `/rendezvous` | entry point; Parsek takes them over | OWED |
| comets (10 spawns, kill) | entry point | OWED |
| contracts: rows, generate, 4 tools | entry point | OWED |
| create kerbal; physics Load | entry point | OWED |
| repair | entry point; `CheatRepair` per repairable part | OWED |
| Difficulty page (7 switches) | polling only | OWED |
| console `/funds`, `/science`, `/reputation`, `/b4d455` | entry point | OWED |
| fill resources | does not exist in 1.12.5 | - |
| teleports by other mods | out of reach unless they use stock's three methods | - |

### Milestones completed outside a flight (R3E-09's list)
| way | entry point | milestones completed | seen with id and date | events fired | Result |
|---|---|---|---|---|---|
| Max Progression, right click | `MaxProgression.OnPointerClick` -> `CheatEarlyProgression` -> `CheatComplete` | OWED (expected 4) | OWED | OWED | OWED |
| Max Progression, left click | -> `CheatProgression` -> `CheatComplete` | OWED | OWED | OWED | OWED |
| console `/b4d455` | `OnBadassCommand` -> `CheatEarlyProgression` | OWED (expected 4) | OWED | OWED | OWED |
| old cheat window | only if present | OWED | OWED | OWED | OWED |

Events of a milestone really reached in flight: OWED (`s9.control-progress-events`).

### Not proved
See `S9-RUN.md`, section 7: the mouse and keyboard themselves, presses that went by the method, a
thrown object, teleports past Parsek's refusal, repair on a broken part, a sentinel comet with a
sentinel, Physics Save, `/targetv`, and mods that move a vessel their own way.

## What the design must change
Known before the run (decompile of KSP 1.12.5 `Assembly-CSharp.dll`):
- **7.12, the tool list.** Hack gravity is the `HackGravity` widget's state, not a
  `CheatOptions` field. There is no stock "fill resources" debug action. Missing from the
  list: `IgnoreEVAConstructionMassLimit`, `IgnoreKerbalInventoryLimits`,
  `IgnoreAgencyMindsetOnContracts`, `MiddleMouseClickSetPosition`, Max Tech, Max
  Facilities, Max XP, Repair, the console's `funds` / `science` / `reputation` /
  `rendezvous` / `b4d455`, the Physics, Difficulty, Kerbal and contract-tool screens,
  comets and the object thrower (plan corrections 1, 3, 4).
- **R3E-09 must key on the debug entry point, not on `CheatTechnology` alone.**
  `ResearchAndDevelopment.CheatTechnology()` has a caller outside the debug tools: the
  Making History mission editor (`<GenerateMissionLaunchSites>d__129` from
  `OnEditorStarted`). A "tech cheated" fact taken from that method alone would mark a
  player who only opened the mission builder.
- **Every stock debug currency change carries `TransactionReasons.Cheating`** (career
  buttons through `AddFunds` / `CheatAddScience` -> `AddScience` / `AddReputation`; the
  console and `b4d455` through `SetFunds` / `SetScience` / `SetReputation`), so
  `GameStateRecorder.IsCheatCurrencyReason` already sees each one. The run confirms
  the counts.
- **Max Progression is one button with two actions** (right click: home body only).
  7.12 names both.
- **`b4d455`** sets funds (31415926), science (1337) and reputation absolutely, researches
  every tech, maxes every facility, completes the home-body progression, maxes kerbal
  experience and adds a KSC waypoint, in one command.
- **The Difficulty screen writes six game parameters and one cheat option with no
  apply**, so a mod sees it only by polling (expected delay: within the poll period).
OWED after the run: one line per tool the run finds "not seen", and the milestone ways
whose completions fire different events than a real completion (the A3 risk of 9.2).

## Fallback taken
OWED. Planned: none beyond the currency layer, which runs in every session (an action with
no entry point is classified by its Cheating currency change or listed as not
observable).

## Raw artifacts
`<umbrella>/logs/spikes/S9/<date>/` on the PC: `ANSWERS.md` and, per lane, `KSP.log` and the CSV
files. They come from copies of a committed test career, not from the owner's own saves. Only
`ANSWERS.md` is copied into the report's folder.

## Follow-ups
OWED. Owner questions raised by the draft:
- Does a switch seen only by the 1 Hz poll (the Difficulty screen) count as observed for
  the disclosure, or as out of reach?
- Should the Making History mission builder's technology unlock be ignored (keyed on the
  debug entry point), as proposed above?
- If no scene builds the legacy cheat window, is it dropped from 7.12 or kept as an
  out-of-reach line?
