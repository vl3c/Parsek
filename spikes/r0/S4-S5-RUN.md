# Run sheet: can the space center move? (spikes S4a, S4b, S5)

Branch `mp/spike-s4-s5`, never merged, never a pull request. Plan text: `r0-spikes.md`, tasks
S4a, S4b and S5. Everything here is armed by the environment variable `PARSEK_SPIKE` and does
nothing without it. No step needs a hand on the mouse. NOT FLOWN YET: the code builds and its
pure parts pass their unit tests; the first run may still find a fault in the spike itself.

Total: about 75 minutes of game time on one KSP copy, plus 15 minutes to build and provision.

## 1. Build (PowerShell 7, about 5 minutes)

```powershell
Set-Location "<umbrella>\Parsek-mp-spike-s4"       # a worktree of mp/spike-s4-s5 beside the others
dotnet build Source\Parsek\Parsek.csproj -c Debug -p:SkipKspDeploy=true
python spikes\r0\S4\run_s4_s5.py --selftest
python spikes\r0\S4\summarize_checks.py --selftest
```

Expect `0 Error(s)`, then `OK` twice. `SkipKspDeploy` keeps the spike DLL out of the dev game.

## 2. Lease one copy (about 5 minutes)

```powershell
Set-Location harness
python tools\ksp_lease.py status
python tools\ksp_lease.py claim --owner spike-s4-s5 --profile stock-tree --ttl-hours 4
python provision\provision.py --profile stock-tree --lease
```

`provision.py` puts this worktree's DLL into the leased copy only. If every copy is taken, wait.

## 3. Fly (about 65 minutes, unattended)

```powershell
python ..\spikes\r0\S4\run_s4_s5.py
```

It flies the six `stock-tree` lanes below in order, one KSP start each, sets `PARSEK_SPIKE` per
lane, and after each lane moves the measurements and `KSP.log` to
`<umbrella>\logs\spikes\S4-S5\<date>\<lane>-<time>\`. It ends by writing `ANSWERS.md` there.

| # | lane | asks | minutes (estimate) |
|--:|---|---|--:|
| 1 | `SPIKE-S4A-WAYS` | where the KSC is; what stock fires on each way into a save; the turned back save | 8 |
| 2 | `SPIKE-S4B-SITE1` | site 1 in full, restore, two more cycles | 25 |
| 3 | `SPIKE-S4B-SITES23` | sites 2 and 3, a revert, a restore armed at the main menu | 14 |
| 4 | `SPIKE-S4B-LIVE` | the move inside a loaded Space Center | 7 |
| 5 | `SPIKE-S5-COPIES` | three copies: cost, solid, inert, removed again | 13 |
| 6 | `SPIKE-S5-HEIGHTS` | the same ground in a second process | 3 |

Lane 5 opens its window on the desktop (`--window normal`), because a hidden window may not be
drawn and would make the copies look free. Leave the PC alone for that lane.

One lane again: `python ..\spikes\r0\S4\run_s4_s5.py --lanes SPIKE-S4B-SITE1`. The plain form is
`$env:PARSEK_SPIKE="S4b"; python run.py --lease --id SPIKE-S4B-SITE1` (for lane 1 also
`$env:PARSEK_SPIKE_S4A_TURNBACK="1"`); clear both variables afterwards.

**The gate.** When lane 1 does not print `CHECK s4a.move-preconditions PASS`, the driver stops:
the move would write fields that do not steer the KSC. Send back the `note=[...]` text.

**Better coordinates.** The sites are the survey's provisional ones. When S1b has its own, set
`$env:PARSEK_SPIKE_SITES="<lat>,<lon>,<ground m>;<lat>,<lon>,<ground m>;<lat>,<lon>,<ground m>"`
before step 3. Each value is the centre of the KSC footprint and the height of the flat ground.

## 4. Second install, for the height gate (about 8 minutes)

```powershell
python tools\ksp_lease.py release
python tools\ksp_lease.py claim --owner spike-s4-s5 --profile stock-minimal
python provision\provision.py --profile stock-minimal --lease
python ..\spikes\r0\S4\run_s4_s5.py
python tools\ksp_lease.py release
```

The driver sees the `stock-minimal` copy and flies only `SPIKE-S5-HEIGHTS-MINIMAL`. On the same
date it lands beside the others and `ANSWERS.md` is written again with every process in it.

## 5. Read the answers

```powershell
python ..\spikes\r0\S4\summarize_checks.py "<umbrella>\logs\spikes\S4-S5\<date>"
python ..\spikes\r0\S4\summarize_s4a.py summarize "<umbrella>\logs\spikes\S4-S5\<date>\SPIKE-S4A-WAYS-<time>\parsek-spike\S4a"
```

Every measurement is one log line and one row of `checks.csv`:

```
[Parsek][INFO][Spike.S4b] CHECK s4b.launch-position.LaunchPad PASS label=site1 measured=[0.4 m] limit=[<= 5 m] note=[...]
```

(the number is an illustration). `PASS` and `FAIL` compare with the plan's limit, `INFO` is a
number with no limit, `NOT-MEASURED` means the lane could not ask the question.

**A lane can be green with FAIL lines in it.** `run.py` says PASS when every question was
measured; a FAIL is an answer, not a broken run. A red lane means a question was not measured
or the game misbehaved: read its console log in `<umbrella>\logs\console\<date>\`.

Expected lines, whatever the answers are:

| lane | line in KSP.log |
|---|---|
| all | `[Spike] armed: S4b build=PARSEK-SPIKE-R0` (or S4a, S5), `[Spike] patch summary: applied=1 failed=0` |
| 1 | `dump done id=... errors=0`, `turn-back scene=MAINMENU folder=SPIKE-REFUSE-1` |
| 2, 3, 4 | `moved to site1 reason=request:SPACECENTER->SPACECENTER ... total=... ms` (lane 4: `reason=live:SPACECENTER`) |
| 2, 3, 4 | `CHECK s4b.restore-heights ... 0 of 20 differ` on a pass |
| 5, 6 | `copy site1 ms=... leftoverScripts=0`, `CHECK s5.height-digest INFO ... measured=[<16 hex digits>]` |

## 6. What each outcome decides

| measured | yes | no |
|---|---|---|
| `s4a.game-at-request` on every way in | R1-04 and R2-04 decide and apply at the scene request | they use the later event named in the way table |
| `s4a.turn-back-stays`, `-file`, `s4a.resume-works` | R2-02 refuses a race save at the main menu. A changed file with the note `PARTIAL: same content` still counts as untouched | R2-02 takes its fallback |
| `s4b.apply-time`, `s4b.city-*`, `s4b.spawn-point.*`, `s4b.ground-shape` | R2-04 moves the KSC at the scene request; stock rebuilds the terrain itself | look at lane 4 (live move); if that fails too, the owner chooses between a configuration mod and a separate launch site |
| `s4b.launch-position.*`, `s4b.launch-intact.*` | the moved KSC is a real home | as above |
| `s4b.recovery-*` | stock recovery needs no change | R2-11 corrects the distance |
| `s4b.camera` | R2-04 only lowers the camera by the height difference (`s4b.camera-unfixed` shows what stock does alone) | the camera needs its own placement |
| `s4b.cache-staleness` over 1 m | R2-04 must read the positions again when the scene is ready | one read at the request is enough |
| `s4b.save-ids`, `s4b.facility-levels` | careers need no conversion | R2 maps the ids |
| `s4b.restore-*` | race and single player can share one game session | the game must restart after a race |
| `s4b.terrain-loops` in lane 4 | a live move is free afterwards | only the scene request hook may be used |
| `s5.clone-time`, `s5.clone-memory`, `s5.frame-p99` | full copies | simpler meshes, or a copy built only within 50 km |
| `s5.copy-inert`, `s5.landed-at`, `s5.crash`, `s5.stock-registries` | R2-06 keeps the spike's component list | the failed row names what survived |
| `s5.crash-control` | the crash check can be believed | the zero damage on the copy proves nothing: fix the test first |
| heights the same in every process | R2-03 clones the stock ground patch | R2-03 ships its own height data |
| `s5.mirror-patch` says the ground is also flat opposite a site | R2-03 must not put a site near another's opposite point, or must patch the height query | nothing to do |

## 7. Pictures a person has to look at

In `harness\results\<runId>_shots\`. No number covers these:

- `s4b-stock-ksc` against `s4b-site1-ksc`, `-half-day-later`, `s4b-site2-*`, `s4b-site3-*`,
  `s4b-restored-ksc`: is the ground at the edge of the KSC a cliff, a wall or a gap; do grass
  and ground colours meet; is anything floating or sunk; is the light right for the hour?
- `s4b-site1-pad`, `s4b-site1-runway`, `s4b-site2-*`, `s4b-site3-*`: the same from the ground.
- `s5-copy-pad-0` to `-3`, `s5-frame-view`, `-top`, `s5-crash-approach`: does the copy look like
  a finished KSC; are there missing or doubled buildings, or level 1 and level 3 parts mixed?
- `s4a-turn-back`: can the message at the main menu be read?
- Not photographed: the map and the Tracking Station still draw the stock KSC in Kerbin's
  texture. Whether that bothers a player is the owner's call.

## 8. What the run does not prove

- The frame time is measured at 1280 x 720 on the copy's low graphics and again on the top
  quality level. A player's own resolution and mods are not covered.
- Recovery 1 km from the pad is computed with stock's own distance call; no vessel is recovered
  there. Recovery on the pad and on the runway is real.
- One PC only. A second machine is a cross-check, not part of the gate.
