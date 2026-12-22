# Run sheet: the Start New window and creating a race (spikes S0, S6)

Branch `mp/spike-s6`, never merged, never a pull request. Plan text: `r0-spikes.md`, tasks S0 and
S6. Everything is armed by the environment variable `PARSEK_SPIKE` and does nothing without it.
No step needs a hand on the mouse. NOT FLOWN YET: the code builds and its pure parts pass their
unit tests; the first run may still find a fault in the spike itself.

Estimate: 25 minutes on a `stock-minimal` copy, 35 on a `stock-tree` copy, 20 to build and provision.

## 1. Build (PowerShell 7)

```powershell
Set-Location "<umbrella>\Parsek-mp-spike-s6"       # a worktree of mp/spike-s6 beside the others
dotnet build Source\Parsek\Parsek.csproj -c Debug -p:SkipKspDeploy=true
python spikes\r0\S6\run_s6.py --selftest
python spikes\r0\S6\summarize_s6.py --selftest
python spikes\r0\S6\content_diff.py --selftest
```

Expect `0 Error(s)`, then `OK`, `OK`, `PASS`. `SkipKspDeploy` keeps the DLL out of the dev game.

## 2. The window and the create lanes

```powershell
Set-Location harness
python tools\ksp_lease.py status
python tools\ksp_lease.py claim --owner spike-s6 --profile stock-minimal --ttl-hours 4
python provision\provision.py --profile stock-minimal --lease
python ..\spikes\r0\S6\run_s6.py
python tools\ksp_lease.py release
```

| # | lane | asks |
|--:|---|---|
| 1 | `SPIKE-S0-UNARMED` | without the variable the DLL writes no spike line and patches nothing |
| 2 | `SPIKE-S6-WINDOW` | the window in place of stock's, mouse, keys, Escape and every way out, stock's difficulty panel (Accept, Cancel, Escape, a preset), UI scale 1.5 and 2 |
| 3 | `SPIKE-S6-WINDOW-1080` | the same at 1920x1080 |
| 4 | `SPIKE-S6-CREATE` | a refused create, a real one with five edited difficulty values, its Space Center, the skin copy, back to the menu, Continue |

Lanes 2 to 6 open their window on the desktop. Do not click in it and do not copy anything
meanwhile: the paste check uses the clipboard and puts its content back.

One lane again: `python ..\spikes\r0\S6\run_s6.py --lanes SPIKE-S6-WINDOW`.

## 3. The content lane

```powershell
python tools\ksp_lease.py claim --owner spike-s6 --profile stock-tree --ttl-hours 4
python provision\provision.py --profile stock-tree --lease
python ..\spikes\r0\S6\run_s6.py --restock-from "<umbrella>\automation\modded-restock\GameData"
python tools\ksp_lease.py release
```

It flies `SPIKE-S6-CONTENT` four times: clean, with the two patch files, with ReStock, with ReStock
and ReStock+. The driver copies the files into the leased copy and takes them out after each run.
Without `--restock-from` it flies the first two. After a power cut or a killed driver, look for
`ParsekSpike-*.cfg`, `ReStock` and `ReStockPlus` in the copy's `GameData` and provision it again.

Then compare. `$d` is the folder of the day; the names end in the time of the run:

```powershell
$d = "<umbrella>\logs\spikes\S6\<date>"
$c = @{}; Get-ChildItem $d -Recurse -Filter content-*.cfg | ForEach-Object { $c[$_.BaseName] = $_.FullName }
$t = "..\spikes\r0\S6\content_diff.py"
python $t rnd  $c["content-clean-mainmenu"] $c["content-clean-rnd"]
python $t diff $c["content-clean-mainmenu"] $c["content-patched-mainmenu"]
python $t diff $c["content-clean-mainmenu"] $c["content-restock-mainmenu"]
python $t diff $c["content-restock-mainmenu"] $c["content-restockplus-mainmenu"]
python $t variants $c["content-restockplus-mainmenu"]
```

| comparison | expected | otherwise |
|---|---|---|
| clean, main menu against R&D | no difference | R1-20 checks at the first Space Center entry |
| clean against patched | `basicRocketry` cost 77 and `liquidEngine` thrust 999, nothing else | the table misses patches, or the hash covers too much |
| clean against ReStock | no gameplay value of a stock part, no moved node | send the list: the owner decides before the table is frozen |
| ReStock against ReStock+ | new parts only | as above |
| variants | the ReStock+ parts whose variants change cost, mass or modules | R1-19 lists them |

## 4. Read the answers

Measurements and `KSP.log` are in `<umbrella>\logs\spikes\S6\<date>\<lane>-<time>\`. Start with
`ANSWERS.md` in the folder of the day: one row per question with yes, no or not measured, what
that decides, and under it every check. `python ..\spikes\r0\S6\summarize_s6.py "$d"` prints it.

```
[Parsek][INFO][Spike.S6] CHECK s6.exit-clean PASS label=start-new-escape measured=[...] limit=[...] note=[...]
```

**A lane can be green with FAIL lines in it.** `run.py` says PASS when every question was measured;
a FAIL is an answer. A red lane means a question was not measured or the game misbehaved: read its
console log in `<umbrella>\logs\console\<date>\`.

Expected in KSP.log of lanes 2 to 6, whatever the answers are: `[Spike] armed: S6`,
`[Spike] patch summary: applied=1 failed=0`, `[Spike.S6] start new taken kept=MainMenu.NewGame`.
In lane 1: no line with `[Spike` at all.

## 5. What each outcome decides

| question | yes | no |
|---|---|---|
| our window opens in place of stock's | R1-14 swaps `newGameBtn.onTap` | R1-14 patches `MainMenu.NewGame` |
| made of stock's own sprites and fonts | R1-14 to R1-17 build pages this way | the note names the foreign part |
| Singleplayer is stock's window, unchanged | nothing to do | R1-14 must not ship like this |
| arrow keys and Enter | stock's `MenuNavigation` is enough | R1-14 sets its own order; for Enter on Cancel compare stock's own row first |
| every way out leaves the menu awake | one lock, released by every button and by Escape | the label names the leak |
| a pasted 200 character path is kept | stock's text field | a paste button beside it |
| the panel hands back five edits and no other of the 43 values | R1-15 opens stock's panel | R1-15 offers the four presets |
| Escape on the panel leaves the page up | the page opens inside the callback | it opens a frame later (`s6.page-survives-deferred`) |
| UI scale 1.5 and 2 fit the screen | no work | the label names the page that needs a smaller layout |
| the five edits are in the running game and in the save | R1-10 records what is played | presets replace the panel |
| a refused create leaves no save and says why | R1-15 calls `ParsekRaceSetup.Create` as it is | see the note |
| Continue leads back into the race | R1-26 calls stock's Resume Saved code | R1-26 loads by itself |
| the skin copy: under 50 ms, under 5 MB | R4-09 copies at first use | R4-09 copies fewer styles |

## 6. Pictures a person has to look at

In `harness\results\<runId>_shots\`. Lanes 2 and 3 take the same set at the two sizes.

1. **Does ours look like stock?** `s6-stock-new-game` (stock's own) beside `s6-start-new`,
   `s6-multiplayer`, `s6-create-1`, `s6-create-2`, `s6-join-path`, `s6-continue`.
2. **Which Start New does the owner want?** `s6-start-new` (three buttons) or
   `s6-start-new-pictures-single` and `-multi` (a picture choice like stock's career modes, then
   Next). Both are built and both work the same way.
3. `s6-singleplayer-stock` beside `s6-stock-new-game`: no difference.
4. `s6-panel`, `s6-panel-edited`, `s6-create-1-after-panel`: the panel alone, then the page as it was.
5. `s6-join-empty`, `s6-create-refused`: is it clear what is missing, and why it was refused?
6. `s6-start-new-keyboard`: can one see which button the keys are on?
7. `s6-scale-1-5-*`, `s6-scale-2-*`: nothing cut off, no text over its button.
8. `s6-created-space-center`, `s6-continue-list`: the new career; the race in the list.
9. **The skin copy.** `s6-skin-space-center-100`, `-150`, `s6-skin-flight-100`, `-150`: the copy
   beside a stock window and beside today's Parsek look. Can the copy be told from stock at a
   normal look? Background, borders, the three button states, text colour.

## 7. What the run does not prove

- The copies run at the lowest texture quality. If the skin pictures look soft, judge them again on
  a normal install before blaming the copy.
- Clicks and keys are sent to the game's own handlers, clicks through a raycast. The PC's real
  mouse and keyboard are not used.
- Presets other than Hard and a copy of a Science or Sandbox race are not tried.
- Whether a race mark survives saves (steps a and b of the plan) is answered from the decompile and
  by R1-03's own in-game test. The game without expansions stays with S3.
- Other mods that change the same button were found by a code search only; none is installed here.
  `s6.kept-is-stock` shows who had the button before us.
