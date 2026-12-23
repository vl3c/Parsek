# Run sheet: which debug actions can a mod see? (spike S9)

Branch `mp/spike-s9`, never merged, never a pull request; only its report lands. Plan text:
`docs/dev/plans/multiplayer/r0-spikes.md`, task S9. Everything here is armed by the environment
variable `PARSEK_SPIKE=S9` and does nothing without it. No step needs a hand on the mouse.
NOT FLOWN YET: the code builds and its counting passes its unit tests; the first run may still
find a fault in the spike itself.

Total: about 30 minutes on one KSP copy (an estimate), plus 15 minutes to build and provision.

## 1. Build (PowerShell 7, about 5 minutes)

```powershell
Set-Location "<umbrella>\Parsek-mp-s9"       # a worktree of mp/spike-s9 beside the others
dotnet build Source\Parsek\Parsek.csproj -c Debug -p:SkipKspDeploy=true
python harness\missions\bootstrap_venv.py
python spikes\r0\S9\run_s9.py --selftest
python spikes\r0\S9\summarize_s9.py --selftest
```

Expect `0 Error(s)`, then `OK` twice. `SkipKspDeploy` keeps the spike DLL out of the dev game.
The two control lanes fly a rocket, so they need the mission venv.

## 2. Lease one copy (about 5 minutes)

```powershell
Set-Location harness
python tools\ksp_lease.py status
python tools\ksp_lease.py claim --owner spike-s9 --profile stock-tree
python provision\provision.py --profile stock-tree --lease
```

`provision.py` puts this worktree's DLL into the leased copy only. The default cap (2 copies)
stands: if none is free, wait, never raise it.

## 3. Fly (about 30 minutes, unattended)

```powershell
python ..\spikes\r0\S9\run_s9.py
python tools\ksp_lease.py release
```

It flies the seven lanes in order, one KSP start each, moves each lane's measurements and
`KSP.log` to `<umbrella>\logs\spikes\S9\<date>\<lane>-<time>\` and ends by writing `ANSWERS.md`
there. It stops after lane 1 when a hook is missing, because every count would be wrong.

| # | lane | asks | minutes (estimate) |
|--:|---|---|--:|
| 1 | `SPIKE-S9-KSC` | money, science, reputation, contracts, max buttons, kerbal, physics, difficulty, console | 3 |
| 2 | `SPIKE-S9-FLIGHT` | cheat switches, gravity, comets, teleports, repair, on the launch pad | 4 |
| 3 | `SPIKE-S9-MS-RIGHT` | Max Progression, right click, fresh career | 1.5 |
| 4 | `SPIKE-S9-MS-LEFT` | Max Progression, left click, fresh career | 1.5 |
| 5 | `SPIKE-S9-MS-CONSOLE` | console `/b4d455`, fresh career | 1.5 |
| 6 | `SPIKE-S9-CONTROL-A` | an ordinary career session: no debug line allowed | 7 |
| 7 | `SPIKE-S9-CONTROL-B` | an ordinary flight with a transmission: no debug line allowed | 7 |

One lane again: `python ..\spikes\r0\S9\run_s9.py --lanes SPIKE-S9-KSC`. The newest folder of a
lane wins in `ANSWERS.md`.

## 4. What a press is

The lane opens stock's own debug window on the page that holds the control and sends the control
the same click event the mouse sends, so the listener stock attached runs. The log line of each
press says how it went:

- `route=click`: the control's own click. `route=value`: the slider's value was set.
- `route=method`: the control was hidden or greyed out, so the method its listener calls ran.
- `mouse=reaches`: a mouse at the control's centre would have hit it. Anything else names what
  is in the way; a row below the fold of a list is normal.

## 5. Expected lines, computed before the flight

Counts per press come from the decompiled handlers (KSP 1.12.5) and sit in
`Source/Parsek/InGameTests/Spikes/S9/SpikeS9Table.cs`. A button is pressed 3 times, a switch 6
times (on and off, three times each).

| group | presses | lines from the button's handler, per press | further lines per press |
|---|--:|--:|---|
| funds, science, reputation (12 buttons) | 36 | 1 | funds 1, reputation 1, science 2 (two methods deep) |
| contracts: generate | 9 | 1 | - |
| contracts: accept, complete, cancel, decline, remove | up to 6, 3, 3, 3, 3 by the offers | 1 | `s9.contract-plan` names the numbers |
| contracts: 4 tools | 12 | 1 | - |
| Max Tech, Facilities, XP | 9 | 1 | 1 |
| create kerbal; physics Load | 6 | 1 | - |
| Difficulty page (7 switches) | 42 | 0 | 1 polled change, within about 1 s |
| console `/funds`, `/science`, `/reputation` | 9 | 1 | 1 |
| cheat switches (12), thrower arming, heat, comet colliders | 90 | 1 | 1 polled change for the first 13 |
| hack gravity: switch, slider, reset | 9 | 1 | switch and slider 0 (Parsek refuses), reset 1 |
| comets: 10 spawns, kill | 33 | 1 | - |
| set orbit, rendezvous, set position, console `/rendezvous` | 12 | 1 | 1 Parsek refusal, 0 `PostOrbitSet` |
| the teleport method called directly | 3 | - | 1 `PostOrbitSet` |
| repair | 3 | 1 | 1 per repairable part, 0 on this ship |
| Max Progression right; `/b4d455` | 3 each | 1 | 4 milestone lines on every press, 4 new on the first |
| Max Progression left | 3 | 1 | 1 per milestone stock can reach, counted live |
| both control lanes | 0 | 0 | 0 |

Every lane also writes `[Spike] armed: S9`, `[Spike] patch summary: applied=1 failed=0`,
`[Spike.S9] hooks applied=85 missing=0 failed=0` and one `BATCH_COMPLETE` per category.

## 6. Read the answers

```powershell
python ..\spikes\r0\S9\summarize_s9.py "<umbrella>\logs\spikes\S9\<date>"
```

`PASS` and `FAIL` compare with the counts above, `INFO` is a fact with no limit, `NOT-MEASURED`
means the lane could not ask. **A lane can be green with FAIL lines in it:** a FAIL is an answer.
A red lane means a question was not measured or the game misbehaved: read its console log in
`<umbrella>\logs\console\<date>\`.

| answer | consequence |
|---|---|
| a tool reads `entry point` | it goes on the tool list of design 7.12, seen at the press |
| `entry point, wrong count` | the note names the line; R3E-09 must count per press, not per line |
| `polling only` | seen within about a second; the owner decides if that counts as observed |
| `not observed` | it goes on the out-of-reach list and into the disclosure wording |
| `s9.control-observed` FAIL | the named hook also fires in ordinary play and cannot be used |
| `s9.milestones.observed` PASS | R3E-09 can record one fact per milestone, with id and date |
| the events differ from a real flight's | R6-01 cannot tell a cheated milestone by its event alone |

Pictures for a person, in `harness\results\<runId>_shots\`: `s9-career-page`, `s9-contracts-page`,
`s9-cheats-page`. They only show that stock's own window was open and filled.

## 7. What the run does not prove

- No hardware mouse or keyboard: the click event is sent by code, Alt+F12 is not pressed, the
  gravity slider is not dragged, the console line is submitted by its button and not by Enter.
- A press marked `route=method` says nothing about the control itself, only about its method.
- A thrown object: stock throws it from its frame update on the middle mouse button. No entry point.
- Teleports are seen up to Parsek's refusal, because Parsek refuses them during a test batch. The
  direct call covers `SetShipOrbit` only; the other two share `PostOrbitSet` by the decompile.
- Repair on a broken part, a sentinel comet with a sentinel in place, Physics Save and
  `/targetv` (both hooked, not pressed).
- Another mod that moves a vessel without stock's three teleport methods.
